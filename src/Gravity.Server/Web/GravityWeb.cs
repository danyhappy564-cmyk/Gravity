using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gravity.Core;
using Microsoft.AspNetCore.Http;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Servers.Http;

namespace Gravity.Web;

/// <summary>/gravity/ 화면(정적 파일)과 /gravity/api/* JSON. SPT 기본 리스너보다 먼저 묻는다(우선순위 0).</summary>
[Injectable(TypePriority = 0)]
public class GravityWeb : IHttpListener
{
    private const string Prefix = "/gravity";
    private const int MaxBody = 16 * 1024 * 1024; // 원작 에드온 프리셋 적용 상태가 약 2.8MB(봇 27종 × 7티어 표)
    /// <summary>내 프리셋 목록(장비 프리셋은 티어 표를 통째로 담아 커서 따로, Codex 0.6 지적 7).</summary>
    private const int MaxLibrary = 64 * 1024 * 1024; // 원작 프리셋을 바탕으로 만든 내 장비 프리셋 하나가 약 3MB

    /// <summary>본문을 최대 max바이트까지만 읽어 JSON으로. 넘으면 InvalidDataException(Content-Length 없는 요청도 막음).</summary>
    internal static async Task<JsonNode?> ReadJson(HttpRequest req, int max, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        var buf = new byte[81920];
        int n;
        while ((n = await req.Body.ReadAsync(buf, ct)) > 0)
        {
            if (ms.Length + n > max) throw new InvalidDataException("too large");
            ms.Write(buf, 0, n);
        }
        ms.Position = 0;
        return await JsonNode.ParseAsync(ms, cancellationToken: ct);
    }
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    internal static JsonSerializerOptions JsonOptions => Json;

    private static readonly Dictionary<string, string> Types = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8", [".js"] = "text/javascript; charset=utf-8", [".css"] = "text/css; charset=utf-8",
        [".json"] = "application/json; charset=utf-8", [".svg"] = "image/svg+xml", [".png"] = "image/png", [".ico"] = "image/x-icon",
        // 애드온 스크립트: SPT는 서버 모드 폴더에 .js·.ts가 있으면 옛 JS 모드로 보고 불러오지 않는다(ModValidator)
        [".gjs"] = "text/javascript; charset=utf-8"
    };

    internal static string ContentTypeFor(string file) => Types.GetValueOrDefault(Path.GetExtension(file), "application/octet-stream");

    public bool CanHandle(HttpContext context)
    {
        var p = context.Request.Path.Value ?? "";
        return p.Equals(Prefix, StringComparison.OrdinalIgnoreCase) || p.StartsWith(Prefix + "/", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith(QuietPrefix + "/", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 페이지가 몇 초마다 부르는 호출(연결 확인·애드온 진행 읽기)용 같은 주소 — SPT 서버 창의 요청 기록(SptLoggerMiddleware)은
    /// "/health"로 시작하는 주소를 적지 않으므로 창이 도배되지 않는다. 처리는 "/gravity/…"와 똑같다.
    /// </summary>
    public const string QuietPrefix = "/health" + Prefix;

    internal static string Unquiet(string path) =>
        path.StartsWith(QuietPrefix + "/", StringComparison.OrdinalIgnoreCase) ? path["/health".Length..] : path;

    public async Task HandleAsync(MongoId sessionId, HttpContext context, CancellationToken cancellationToken = default)
    {
        var req = context.Request;
        var res = context.Response;
        res.Headers.CacheControl = "no-store";
        var path = Unquiet(req.Path.Value ?? "");
        try
        {
            if (path.Equals(Prefix, StringComparison.OrdinalIgnoreCase)) { res.Redirect(Prefix + "/"); return; }
            var rt = GravityRuntime.Instance;
            var api = path[(Prefix.Length + 1)..];
            if (GravityAddons.Route(api) is { } ar)
            {
                await HandleAddon(sessionId, context, ar.Id, ar.IsApi, ar.Tail, cancellationToken);
                return;
            }
            if (api.StartsWith("api/", StringComparison.OrdinalIgnoreCase))
            {
                if (rt is null) { await Send(res, 503, new { error = "Gravity가 아직 준비되지 않았습니다" }); return; }
                switch (api[4..].ToLowerInvariant(), req.Method)
                {
                    case ("state", "GET"):
                        await Send(res, 200, new { state = rt.Store.RawState, loadWarning = rt.Store.LoadWarning, rev = rt.Store.Rev });
                        return;
                    case ("state", "POST"):
                        if (!await WriteAccess.CheckAsync(context)) { await Send(res, 403, Denied); return; }
                        if (req.ContentLength > MaxBody) { await Send(res, 413, new { error = "너무 큽니다" }); return; }
                        JsonNode? node;
                        try { node = await ReadJson(req, MaxBody, cancellationToken); }
                        catch (InvalidDataException) { await Send(res, 413, new { ok = false, error = "너무 큽니다" }); return; }
                        catch (JsonException ex) { await Send(res, 400, new { ok = false, error = "JSON 형식 오류: " + ex.Message }); return; }
                        var state = node?["state"] ?? node;
                        if (state is not JsonObject) { await Send(res, 400, new { ok = false, error = "state 객체가 필요합니다" }); return; }
                        // 저장 판 번호(설계 6.2-6): 화면을 연 뒤 다른 창·AppleTree 이름표 가져오기가 먼저 저장했으면 덮어쓰지 않고 묻게 한다.
                        long? clientRev = node?["state"] != null && node["rev"] is JsonValue rv && rv.TryGetValue<long>(out var rl) ? rl : null;
                        bool force = node?["state"] != null && node["force"] is JsonValue fv && fv.TryGetValue<bool>(out var fb) && fb;
                        if (StateRev.Conflict(clientRev, rt.Store.Rev, force))
                        { await Send(res, 409, new { ok = false, conflict = true, rev = rt.Store.Rev, error = "다른 창에서 먼저 저장했습니다 / Saved from another window first" }); return; }
                        var saved = rt.Store.Save(state);
                        if (saved.Ok) rt.ApplyWeeklyFlag();
                        await Send(res, saved.Ok ? 200 : 400, new { ok = saved.Ok, error = saved.Error, clamped = saved.Clamped, rev = rt.Store.Rev });
                        return;
                    case ("meta", "GET"):
                        await Send(res, 200, new
                        {
                            version = GravityInfo.Version, detect = rt.Detect,
                            write = new { ok = await WriteAccess.CheckAsync(context), login = WriteAccess.LoginUrl },
                            locked = new { spawn = rt.Detect.SpawnLocked, gear = rt.Detect.GearLocked },
                            maps = rt.Catalog.All,
                            addons = GravityAddons.Meta(),
                            automaticVariants = rt.Catalog.AutomaticVariants.OrderBy(id => id).ToArray(),
                            activeVariants = rt.ActiveVariants?.OrderBy(id => id).ToArray(),
                            client = ClientBody(rt),
                            weekly = rt.Weekly == null ? null : new { role = rt.Weekly.Role, map = rt.Weekly.Map },
                            ppes = PpesBody(),
                            events = new
                            {
                                owner = Gravity.Events.GravityEventLoader.ResolvedOwner,
                                svm = Gravity.Events.GravityEventLoader.Svm,
                                svmUse = Gravity.Events.GravityEventLoader.SvmUse,
                                applied = Gravity.Events.GravityEventLoader.Applied,
                                active = Gravity.Events.GravityEventLoader.ActiveNow(),
                                darkTile = Gravity.Spawn.DarkLabGate.OwnTile,
                                zombie = new { factory = rt.LastZombieRoll.Factory, lab = rt.LastZombieRoll.Lab },
                                gameCap = rt.GameBotCap,
                                bots = Gravity.Events.EventBotsMeta.Build(rt.CurrentBase)
                            },
                            factions = new
                            {
                                ruaf = new { installed = rt.Detect.Ruaf, maps = rt.Factions.Ruaf.Keys.ToArray(),
                                    checkpointMaps = rt.Factions.Ruaf.Where(kv => kv.Value.CheckpointZones.Length > 0).Select(kv => kv.Key).ToArray() },
                                untar = new { installed = rt.Detect.Untar, maps = rt.Factions.Untar?.Maps.Keys.ToArray() ?? [],
                                    checkpointMaps = rt.Factions.Untar?.Maps.Where(kv => kv.Value.CheckpointZones.Length > 0).Select(kv => kv.Key).ToArray() ?? [] },
                                blackdiv = new { installed = rt.Detect.BlackDiv, maps = rt.Factions.BlackDivMaps },
                                blackout = new { installed = rt.Factions.BlackoutChance != null, chance = rt.Factions.BlackoutChance, now = rt.Factions.BlackoutNow() },
                                otherPmc = rt.LastOtherPmc, pmcSigMaps = rt.Factions.SptPmc.Count
                            },
                            gear = GearBody(rt),
                            botBase = Gravity.Gear.GearRuntime.BotBase.ToDictionary(kv => kv.Key, kv => new { hp = new[] { kv.Value.HpMin, kv.Value.HpMax }, head = kv.Value.Head, skills = kv.Value.Skills }),
                            orbit = rt.Orbit,
                            lockReason = rt.Detect.SpawnLockReason,
                            hostility = Gravity.Spawn.HostilityOwner.Current,
                            layout = rt.LastLayout,
                            recent = DiagLog.RecentEntries().Select(e => new { at = e.At.ToString("HH:mm:ss"), level = e.Level, text = e.Text }),
                            reports = new { dir = DiagLog.ReportsDir, last = rt.LastReportFile }
                        });
                        return;
                    case ("hostility", "GET"):
                        await Send(res, 200, Gravity.Spawn.HostilityMeta.Build());
                        return;
                    case ("library", "GET"):
                        await Send(res, 200, new { library = rt.Library?.Current, loadWarning = rt.Library?.LoadWarning });
                        return;
                    case ("library", "POST"):
                    {
                        if (!await WriteAccess.CheckAsync(context)) { await Send(res, 403, Denied); return; }
                        if (req.ContentLength > MaxLibrary) { await Send(res, 413, new { ok = false, error = "너무 큽니다" }); return; }
                        if (rt.Library is null) { await Send(res, 503, new { ok = false, error = "프리셋 저장소 없음" }); return; }
                        JsonNode? lib;
                        try { lib = await ReadJson(req, MaxLibrary, cancellationToken); }
                        catch (InvalidDataException) { await Send(res, 413, new { ok = false, error = "너무 큽니다" }); return; }
                        catch (JsonException ex) { await Send(res, 400, new { ok = false, error = "JSON 형식 오류: " + ex.Message }); return; }
                        var r = rt.Library.Save(lib?["library"] ?? lib);
                        await Send(res, r.Ok ? 200 : 400, new { ok = r.Ok, error = r.Error });
                        return;
                    }
                    case ("dev/spawn", "POST"):
                    {
                        // 1.1.0 '지금 넣어 보기': 종류만 대기열에. 레이드 중 클라가 가져간다.
                        if (!await WriteAccess.CheckAsync(context)) { await Send(res, 403, Denied); return; }
                        var kind = (req.Query["kind"].ToString() ?? "").ToLowerInvariant();
                        if (!rt.Detect.SpawnLocked && Gravity.Client.DevCommands.Enqueue(kind))
                            await Send(res, 200, new { ok = true, inRaid = Gravity.Client.DevCommands.InRaid, map = Gravity.Client.DevCommands.PolledMap });
                        else await Send(res, 400, new { ok = false, error = rt.Detect.SpawnLocked ? "스폰 잠금 중" : "모르는 종류이거나 대기열이 찼습니다" });
                        return;
                    }
                    case ("gear/rebuild", "POST"):
                    {
                        if (!await WriteAccess.CheckAsync(context)) { await Send(res, 403, Denied); return; }
                        var sum = Gravity.Gear.GearRuntime.RebuildItems();
                        if (sum != null) rt.Note($"{GravityInfo.Tag} {L.T("장비 아이템 티어 다시 계산", "Gear item tiers recalculated")}: {sum}");
                        await Send(res, sum != null ? 200 : 503, new { ok = sum != null, summary = sum, error = sum == null ? "장비 자료가 준비되지 않았습니다" : null });
                        return;
                    }
                    case ("dev/sim", "GET"):
                    {
                        var map = req.Query["map"].ToString();
                        int.TryParse(req.Query["n"].ToString(), out var n);
                        var sim = rt.Simulate(map, n <= 0 ? 10 : n, Random.Shared.Next(1, int.MaxValue));
                        await Send(res, sim != null ? 200 : 404, sim != null ? new { rows = sim.Rows, skip = sim.Skip, client = sim.Client } : new { error = "모르는 맵" });
                        return;
                    }
                    case ("dev/plan", "GET"):
                    {
                        var map = req.Query["map"].ToString();
                        var plan = rt.PlanPreview(map, int.TryParse(req.Query["seed"].ToString(), out var sd) && sd > 0 ? sd : Random.Shared.Next(1, int.MaxValue));
                        await Send(res, plan != null ? 200 : 404, plan ?? new { error = "모르는 맵" });
                        return;
                    }
                    case ("reports", "GET"):
                        await Send(res, 200, new { dir = DiagLog.ReportsDir, files = DiagLog.ReportFiles(), last = rt.LastReportFile });
                        return;
                    case ("items", "GET"):
                        await Send(res, 200, new { items = Gravity.Gear.GearRuntime.Search(req.Query["q"].ToString(), req.Query["cat"].ToString()) });
                        return;
                    case ("gear/catalog", "GET"):
                        var gear = rt.Store.Current.Gear;
                        await Send(res, 200, new { items = Gravity.Gear.GearRuntime.Catalog().Select(i => i with
                            { ManualTier = gear?.ItemTier.TryGetValue(i.Id, out var t) == true ? t : null }),
                            clothing = Gravity.Gear.GearRuntime.Items.Clothing.Select(c => new { id = c.Id, source = c.Source, part = c.Part, sides = c.Sides,
                                kind = Gravity.Gear.GearRuntime.Items.ModClothRules.TryGetValue(c.Id, out var cr) ? cr.Kind : null, level = cr?.Level }) });
                        return;
                    case ("gear/needs", "POST"):
                        await GearJudge(req, res, NeedsBody, cancellationToken);
                        return;
                    case ("gear/check", "POST"):
                        await GearJudge(req, res, CheckBody, cancellationToken);
                        return;
                    case ("gear/parts", "GET"):
                    {
                        var g = Gravity.Gear.GearRuntime.Active();
                        var pid = req.Query["id"].ToString().ToLowerInvariant();
                        if (g == null) { await Send(res, 200, new { off = true }); return; }
                        if (!System.Text.RegularExpressions.Regex.IsMatch(pid, "^[0-9a-f]{24}$")) { await Send(res, 400, new { error = "id 형식 오류 / Bad id" }); return; }
                        await Send(res, 200, new { parts = Gravity.Gear.GearNeeds.Parts(g, Gravity.Gear.GearRuntime.Items, pid) });
                        return;
                    }
                    case ("gear/compat", "GET"):
                    {
                        // 1.1.9 #10: 아이템 티어 → 부착물에서 "이 총에 맞는 것만". 장비 모듈이 꺼져 있어도 아이템 자료만으로 답한다.
                        var cid = req.Query["id"].ToString().ToLowerInvariant();
                        if (!System.Text.RegularExpressions.Regex.IsMatch(cid, "^[0-9a-f]{24}$")) { await Send(res, 400, new { error = "id 형식 오류 / Bad id" }); return; }
                        await Send(res, 200, new { parts = Gravity.Gear.GearNeeds.Compat(Gravity.Gear.GearRuntime.Items, cid).Select(p => new { id = p.Id, root = p.Root, d = p.Depth }) });
                        return;
                    }
                    case ("gear/sample", "POST"):
                    {
                        JsonNode? sb;
                        try { sb = await ReadJson(req, 4096, cancellationToken); }
                        catch (Exception) { await Send(res, 400, new { error = "JSON 형식 오류 / Bad JSON" }); return; }
                        int Num(string k, int d) => sb?[k] is JsonValue v && v.TryGetValue<int>(out var x) ? x : d;
                        var (st2, ob2) = await Gravity.Gear.GearSample.Run(sb?["role"]?.ToString() ?? "", Num("tier", 0), Num("n", 3));
                        await Send(res, st2, ob2);
                        return;
                    }
                    case ("gear/preview/roles", "GET"):
                        await Send(res, 200, Gravity.Gear.GearPreview.RolesInfo());
                        return;
                    case ("gear/preview", "POST"):
                    case ("gear/preview/sum", "POST"):
                    {
                        // AppleTree 봇 미리보기: 저장된 설정으로 여러 티어를 뽑아 장비 전체를 / 티어 하나를 100명 뽑아 센 종합을
                        JsonNode? pb;
                        try { pb = await ReadJson(req, 4096, cancellationToken); }
                        catch (Exception) { await Send(res, 400, new { error = "JSON 형식 오류 / Bad JSON" }); return; }
                        static int Int(JsonNode? x, int d) => x is JsonValue v && v.TryGetValue<int>(out var i) ? i : d;
                        var kit = Gravity.Gear.GearPreview.KitOf(pb?["kit"]?.ToString());
                        var prole = pb?["role"]?.ToString() ?? "";
                        var (st3, ob3) = api.EndsWith("/sum", StringComparison.Ordinal)
                            ? await Gravity.Gear.GearPreview.RunSum(prole, Int(pb?["tier"], 0), kit)
                            : await Gravity.Gear.GearPreview.Run(prole, (pb?["tiers"] as JsonArray ?? []).Take(7).Select(x => Int(x, 0)).ToList(), Int(pb?["n"], 10), kit);
                        await Send(res, st3, ob3);
                        return;
                    }
                    case ("lang", "GET"):
                        await Send(res, 200, new { langs = GravityWebPaths.Paths is { } lp0 ? LangStore.List(lp0.LangDir) : new List<LangStore.LangInfo>() });
                        return;
                    case ("lang/file", "GET"):
                    {
                        var lf = GravityWebPaths.Paths is { } lp1 ? LangStore.Read(lp1.LangDir, req.Query["code"].ToString()) : null;
                        if (lf == null) { await Send(res, 404, new { error = "없는 언어 파일 / No such language file" }); return; }
                        res.StatusCode = 200;
                        res.ContentType = "application/json; charset=utf-8";
                        await res.WriteAsync(lf.ToJsonString(), Encoding.UTF8, cancellationToken);
                        return;
                    }
                    case ("lang", "POST"):
                    {
                        if (!await WriteAccess.CheckAsync(context)) { await Send(res, 403, Denied); return; }
                        if (GravityWebPaths.Paths is not { } lp) { await Send(res, 503, new { ok = false, error = "모드 폴더를 모릅니다" }); return; }
                        if (req.ContentLength > LangStore.MaxBytes) { await Send(res, 413, new { ok = false, error = "너무 큽니다 / Too large" }); return; }
                        JsonNode? ln;
                        try { ln = await ReadJson(req, LangStore.MaxBytes, cancellationToken); }
                        catch (InvalidDataException) { await Send(res, 413, new { ok = false, error = "너무 큽니다 / Too large" }); return; }
                        catch (JsonException ex) { await Send(res, 400, new { ok = false, error = "JSON 형식 오류 / Bad JSON: " + ex.Message }); return; }
                        var err = LangStore.Save(lp.LangDir, req.Query["code"].ToString().ToLowerInvariant(), ln);
                        await Send(res, err == null ? 200 : 400, new { ok = err == null, error = err });
                        return;
                    }
                    case ("lang/names", "GET"):
                    {
                        var spt = req.Query["spt"].ToString();
                        Dictionary<string, string>? db = null;
                        if (LangStore.ValidSpt(spt)) try { db = Gravity.Gear.GearRuntime.Locale?.Invoke(spt); } catch { /* 없는 언어 */ }
                        await Send(res, db != null ? 200 : 404, new { names = LangStore.ItemNames(db) });
                        return;
                    }
                    case ("lastraid", "GET"):
                        await Send(res, 200, LastRaidBody(rt));
                        return;
                }
                await Send(res, 404, new { error = "없는 API" });
                return;
            }

            var root = GravityWebPaths.Paths?.WwwRoot;
            var file = root is null ? null : ResolveStatic(root, api);
            if (file is null || !File.Exists(file)) { res.StatusCode = 404; return; }
            res.ContentType = ContentTypeFor(file);
            await res.SendFileAsync(file, cancellationToken);
        }
        catch (Exception ex) when (!res.HasStarted)
        {
            await Send(res, 500, new { error = ex.Message });
        }
    }

    /// <summary>1.1.6 판정 API 공통: 본문을 읽어 판정 함수에 넘긴다(쓰기 없음 → 쓰기 권한 검사 없음).</summary>
    private static async Task GearJudge(HttpRequest req, HttpResponse res,
        Func<GearSettings?, Gravity.Gear.GearItems, JsonNode?, (int Status, object Body)> judge, CancellationToken ct)
    {
        JsonNode? nb;
        try { nb = await ReadJson(req, MaxBody, ct); }
        catch (InvalidDataException) { await Send(res, 413, new { error = "너무 큽니다 / Too large" }); return; }
        catch (JsonException ex) { await Send(res, 400, new { error = "JSON 형식 오류 / Bad JSON: " + ex.Message }); return; }
        var (st, ob) = judge(Gravity.Gear.GearRuntime.Active(), Gravity.Gear.GearRuntime.Items, nb);
        await Send(res, st, ob);
    }

    /// <summary>1.1.6 `POST api/gear/needs` {itemTier, change} → 이 티어 변경으로 새로 생기는/풀리는 문제. 읽기 전용.</summary>
    internal static (int Status, object Body) NeedsBody(GearSettings? g, Gravity.Gear.GearItems items, JsonNode? body)
    {
        if (g == null || items.Info.Count == 0) return (200, new { off = true });
        var tiers = Gravity.Gear.GearNeeds.ParseTierMap(body?["itemTier"]);
        var change = Gravity.Gear.GearNeeds.ParseTierMap(body?["change"]);
        if (tiers == null || change == null) return (400, new { error = "itemTier·change 형식 오류 / Bad itemTier or change" });
        var (added, fixd) = Gravity.Gear.GearNeeds.Diff(g, items, tiers, change);
        return (200, new { added, @fixed = fixd });
    }

    /// <summary>1.1.6 `POST api/gear/check` {itemTier} → 프리셋 전체 문제 목록과 종류별 수. 읽기 전용.</summary>
    internal static (int Status, object Body) CheckBody(GearSettings? g, Gravity.Gear.GearItems items, JsonNode? body)
    {
        if (g == null || items.Info.Count == 0) return (200, new { off = true });
        var tiers = Gravity.Gear.GearNeeds.ParseTierMap(body?["itemTier"]);
        if (tiers == null) return (400, new { error = "itemTier 형식 오류 / Bad itemTier" });
        var needs = Gravity.Gear.GearNeeds.Check(g, items, tiers);
        return (200, new
        {
            needs,
            counts = new { scope = needs.Count(n => n.Kind == "scope"), ammo = needs.Count(n => n.Kind == "ammo"),
                required = needs.Count(n => n.Kind == "required"), mount = needs.Count(n => n.Kind == "mount"), optional = needs.Count(n => n.Kind == "optional"), manual = needs.Count(n => n.Manual) }
        });
    }

    /// <summary>`api/meta`의 gear 칸: 장비 모듈 상태·아이템 자료·이번 판 티어 분포.</summary>
    internal static object GearBody(GravityRuntime rt)
    {
        var gi = Gravity.Gear.GearRuntime.Items;
        var raid = Gravity.Gear.GearRuntime.Raid;
        return new
        {
            active = Gravity.Gear.GearRuntime.Active() != null, locked = rt.Detect.GearLocked,
            items = gi.Info.Count, slots = gi.SlotTier.Count,
            mods = new { weapons = gi.ModWeapons.Count, equipment = gi.ModEquipment.Count, attachments = gi.ModAttachments.Count, other = gi.ModOther.Count, clothing = gi.Clothing.Count },
            raid = new { subset = raid.Allowed != null, weapons = raid.Weapons, equipment = raid.Equipment, attachments = raid.Attachments, required = raid.Required, other = raid.Other, clothing = raid.Clothing?.Count },
            bigStacks = Gravity.Gear.GearRuntime.EnlargedAmmo().Select(a => new { cal = a.Caliber, from = a.From, to = a.To }),
            dressed = Gravity.Gear.GearRuntime.Dressed,
            tiers = Gravity.Gear.GearRuntime.Stats.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray()),
            error = Gravity.Gear.GearRuntime.LastError
        };
    }

    /// <summary>`api/meta`의 client 칸: 마지막 Hello 기준. 클라가 한 번도 안 왔으면 version은 null.</summary>
    /// <summary>1.1.3 PPES 설정 요약(웹 보스·특수 봇·팩션 화면 안내용). 요청마다 읽는다(작은 파일, 사용자가 PPES 화면에서 바꾼 것을 바로 보이게).</summary>
    internal static object PpesBody()
    {
        var mods = GravityWebPaths.Paths?.ModDir is { } d ? Path.GetDirectoryName(d) : null;
        var p = Gravity.Core.PpesInfo.Read(mods);
        return new { installed = p.Installed, configRead = p.ConfigRead, events = p.Events, rotation = p.Rotation,
            seasonalRotation = p.SeasonalRotation, spawnEdits = p.SpawnEdits, active = p.Active };
    }

    internal static JsonObject ClientBody(GravityRuntime rt)
    {
        var s = rt.Sessions;
        var v = s.LastVersion;
        return new JsonObject
        {
            ["version"] = v,
            ["compatible"] = v is not null && Gravity.Shared.GravityVersion.Compatible(v, Gravity.Shared.GravityVersion.Current),
            ["abps"] = s.LastAbps,
            ["lastHello"] = s.LastHelloAt
        };
    }

    /// <summary>`api/lastraid` 응답: 마지막 계획과 클라 보고(없으면 report는 null). 둘 다 없으면 null.</summary>
    internal static object? LastRaidBody(GravityRuntime rt)
    {
        var l = rt.Last;
        var r = rt.LastReport;
        if (l is null && r is null) return null;
        object? report = null;
        if (r is not null)
        {
            var p = rt.LastReportPlan;
            report = new
            {
                at = rt.LastReportAt, mapId = r.MapId, seed = r.Seed,
                spawned = r.Spawned, dropped = r.Dropped, sanitized = r.Sanitized, alivePerMinute = r.AlivePerMinute, killed = r.Killed,
                extracted = r.Extracted, extractRefill = r.ExtractRefill, layout = rt.LastReportLayout,
                plan = p is null ? null : new
                {
                    startPmcs = p.StartPmcs, wavePmcs = p.PmcTotal - p.StartPmcs, pmcTotal = p.PmcTotal,
                    usec = p.Groups.Where(g => g.Usec).Sum(g => g.Size), bear = p.Groups.Where(g => !g.Usec).Sum(g => g.Size),
                    droppedPmcs = p.DroppedPmcs
                }
            };
        }
        return new { at = l?.At, summary = l?.Summary, skipped = l?.Skipped, plan = l?.Plan, report };
    }

    /// <summary>/gravity/addon/&lt;id&gt;/… — 애드온 웹 파일, 또는 api/… 를 애드온 처리기로(쓰기 방식은 Gravity와 같은 쓰기 권한 검사).</summary>
    private static async Task HandleAddon(MongoId sessionId, HttpContext context, string id, bool isApi, string rest, CancellationToken ct)
    {
        var req = context.Request;
        var res = context.Response;
        var addon = GravityAddons.Get(id);
        if (addon is null) { await Send(res, 404, new { error = "없는 애드온 / Unknown add-on" }); return; }
        if (!isApi)
        {
            var file = ResolveStatic(addon.WwwRoot, rest);
            if (file is null || !File.Exists(file)) { res.StatusCode = 404; return; }
            res.ContentType = ContentTypeFor(file);
            await res.SendFileAsync(file, ct);
            return;
        }
        if (addon.Api is null) { await Send(res, 404, new { error = "없는 API" }); return; }
        var canWrite = await WriteAccess.CheckAsync(context);
        if (GravityAddons.NeedsWrite(req.Method) && !canWrite) { await Send(res, 403, Denied); return; }
        JsonNode? body = null;
        if (GravityAddons.NeedsWrite(req.Method))
        {
            if (req.ContentLength > MaxBody) { await Send(res, 413, new { ok = false, error = "너무 큽니다" }); return; }
            try { body = await ReadJson(req, MaxBody, ct); }
            catch (InvalidDataException) { await Send(res, 413, new { ok = false, error = "너무 큽니다" }); return; }
            catch (JsonException ex) { await Send(res, 400, new { ok = false, error = "JSON 형식 오류: " + ex.Message }); return; }
        }
        var query = req.Query.ToDictionary(kv => kv.Key, kv => kv.Value.ToString(), StringComparer.Ordinal);
        AddonReply reply;
        try { reply = await addon.Api(new AddonRequest(req.Method.ToUpperInvariant(), rest, body, query, sessionId) { CanWrite = canWrite }); }
        catch (Exception ex) { DiagLog.Remember("WARN", $"{GravityInfo.Tag} 애드온 {id} API 오류 {rest}: {ex.Message}"); reply = new AddonReply(500, new { ok = false, error = ex.Message }); }
        await Send(res, reply.Status, reply.Body);
    }

    /// <summary>wwwroot 안 파일 경로. 빈 경로는 index.html, 밖으로 나가는 경로는 null.</summary>
    internal static string? ResolveStatic(string wwwroot, string relative)
    {
        relative = Uri.UnescapeDataString(relative ?? "").Replace((char)92, '/').TrimStart('/');
        if (relative.Length == 0) relative = "index.html";
        if (relative.Split('/').Any(seg => seg == ".." || seg.Contains(':'))) return null;
        var rootFull = Path.GetFullPath(wwwroot);
        var full = Path.GetFullPath(Path.Combine(rootFull, relative));
        return full.StartsWith(rootFull.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? full : null;
    }

    /// <summary>다른 PC에서 열었고 SPT 웹 관리자로 로그인하지 않은 저장 요청(1.0.5). 웹은 login 주소로 로그인 안내를 띄운다.</summary>
    private static readonly object Denied = new { ok = false, error = "SPT 웹 관리자 로그인이 필요합니다 / SPT web admin login required", login = WriteAccess.LoginUrl };

    private static async Task Send(HttpResponse res, int status, object? body)
    {
        res.StatusCode = status;
        res.ContentType = "application/json; charset=utf-8";
        await res.WriteAsync(JsonSerializer.Serialize(body, Json), Encoding.UTF8);
    }
}
