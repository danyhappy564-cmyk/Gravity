using System.Text.Json.Nodes;
using Gravity.Gear;
using Gravity.Web;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Servers;

namespace Gravity.AppleTree;

/// <summary>
/// /gravity/addon/appletree/api/… 처리. 쓰기(POST) 권한 검사는 Gravity가 먼저 한다.
/// GET packs · GET profiles · POST import · POST check · POST clash · POST presets · GET options?weapon= · GET kinds · GET pockets · GET clothes?profile= · POST code/encode · POST code/decode
/// </summary>
public static class AppleTreeApi
{
    internal static SaveServer? Saves { get; set; }
    /// <summary>옷 칸 목록(상의·하의 전부). 로더가 게임 자료로 채운다(처음 요청 때 한 번 만들고 기억).</summary>
    internal static Func<IReadOnlyList<ClothingEntry>>? ClothingSource { get; set; }
    /// <summary>옷 id → Gravity 옷 레벨(상인 판매 레벨·모드 옷 규칙), 모르면 0. 5차 후기 옷 티어 거르기.</summary>
    internal static Func<string, int>? ClothLevelSource { get; set; }
    /// <summary>부착물 자리·격자 자료(게임 템플릿). 로더가 처음 요청 때 만든다.</summary>
    internal static Func<TemplateInfo?>? TemplatesSource { get; set; }
    /// <summary>과적 기준 무게(kg): 과적 시작·최대(게임 전역 표). 없으면 null.</summary>
    internal static Func<(double Start, double Max)?>? LimitsSource { get; set; }
    /// <summary>아이템 짧은 정보(이름·크기·가격·출처) — 팝업 카드용. 없으면 null.</summary>
    internal static Func<string, ItemBrief?>? BriefSource { get; set; }
    /// <summary>게임 기본 분류 "Pockets"(주머니 템플릿의 부모).</summary>
    internal const string PocketsNode = "557596e64bdc2dc2118b4571";
    /// <summary>조끼 격자의 게임 화면 배치(Task 5). 없으면 null.</summary>
    internal static Func<string, object?>? LayoutSource { get; set; }
    /// <summary>다른 모드의 세트 묶음(user/mods/*/appletree/*.json). 로더가 채운다, 없으면 빈 목록.</summary>
    internal static Func<IReadOnlyList<SetPack>>? PacksSource { get; set; }
    /// <summary>게임 기본 프리셋 트리(총 = 기본 부품·탄창, 방탄복 = 기본 방탄 부품). 없으면 null. 로더가 채운다.</summary>
    internal static Func<string, IReadOnlyList<PresetItem>?>? PresetSource { get; set; }
    /// <summary>칸 후보 중 세트와 같이 못 입는 것(후보 → 상대). 기본 = Gravity 판정, 시험에서 바꿔 끼움.</summary>
    internal static Func<JsonNode?, string, IEnumerable<string>, Dictionary<string, string>>? ClashSource { get; set; }
    /// <summary>시험에서 프로필을 바꿔 끼울 때.</summary>
    internal static Func<IReadOnlyDictionary<MongoId, SptProfile>>? ProfilesSource { get; set; }
    private static IReadOnlyDictionary<MongoId, SptProfile> Profiles() =>
        ProfilesSource?.Invoke() ?? (IReadOnlyDictionary<MongoId, SptProfile>?)Saves?.GetProfiles() ?? new Dictionary<MongoId, SptProfile>();

    public static Task<AddonReply> Handle(AddonRequest req)
    {
        AddonReply r;
        try { r = Route(req); }
        catch (Exception ex) { r = new AddonReply(500, new { ok = false, error = ex.Message }); }
        return Task.FromResult(r);
    }

    private static AddonReply Route(AddonRequest req)
    {
        var path = req.Path.Trim('/').ToLowerInvariant();
        var b = req.Body;
        if (path.StartsWith("game/", StringComparison.Ordinal)) return Ok(GameWindow.Handle(path, req, Profiles()));   // 게임 안 창
        switch (path, req.Method)
        {
            case ("packs", "GET"):
                return Ok(new
                {
                    ok = true,
                    packs = (PacksSource?.Invoke() ?? []).Select(p => new { id = p.Id, mod = p.Mod, file = p.File, name = p.Name, hash = p.Hash, error = p.Error, sets = p.Sets, place = p.Place }),
                });
            case ("profiles", "GET"):
                return Ok(new { ok = true, profiles = ProfileBuilds.List(Profiles()) });
            case ("import", "POST"):
            {
                var set = ProfileBuilds.Import(Profiles(), S(b?["profile"]) ?? "", S(b?["build"]) ?? "", S(b?["slot"]));
                return set is null ? NotFound("빌드를 찾지 못했습니다 / Build not found") : Ok(new { ok = true, set });
            }
            case ("check", "POST"):
            {
                var allow = b?["allowClash"] is JsonValue acv && acv.TryGetValue<bool>(out var acb) && acb;
                var c = LoadoutCheck.Check(b?["set"], S(b?["role"]) ?? "usec", (int)Num(b?["tier"], 6), allow);
                // 2.0.6 칸 제한: 그 칸이 받지 않는 물건은 grid:<장비 칸>:<물건 _id>:<tpl>로 알린다(봇에게 입힐 때 빠짐)
                var misplaced = TemplatesSource?.Invoke() is { } mt && LoadoutConfig.ParseOne(b?["set"]) is { } ms
                    ? mt.Misplaced(ms).Select(m => $"grid:{m.Slot}:{m.Id}:{m.Tpl}") : [];
                return Ok(new { ok = c.Problems.Count == 0, problems = c.Problems, notes = c.Notes.Concat(misplaced).ToList() });
            }
            case ("clash", "POST"):
            {
                // 고르기 창: 이 칸 후보(최대 2000개) 중 지금 세트의 다른 칸과 같이 못 입는 것
                if (S(b?["slot"]) is not { Length: > 0 } slot) return Bad("slot이 필요합니다 / slot is required");
                var ids = (b?["ids"] as JsonArray ?? []).Select(S).OfType<string>().Take(2000).ToList();
                var bad = (ClashSource ?? LoadoutCheck.Clashes)(b?["set"], slot, ids);
                return Ok(new { ok = true, bad });
            }
            case ("presets", "POST"):
            {
                // 기본 프리셋 트리: 고르기 카드 그림(완성형)·고를 때 넣을 트리. 프리셋이 없는 id는 뺀다. 최대 300개.
                var trees = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                foreach (var id in (b?["ids"] as JsonArray ?? []).Select(S).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Take(300))
                    if (PresetSource?.Invoke(id) is { Count: > 0 } items)
                        trees[id] = items.Select(i => new { _id = i.Id, _tpl = i.Tpl, parentId = i.ParentId, slotId = i.SlotId }).ToList();
                return Ok(new { ok = true, trees });
            }
            case ("options", "GET"):
            {
                var o = LoadoutCheck.Options(req.Query.GetValueOrDefault("weapon") ?? "");
                return Ok(new { ok = true, ammo = o.Ammo, mags = o.Mags, items = Briefs(o.Ammo.Concat(o.Mags)) });
            }
            case ("limits", "GET"):
            {
                var l = LimitsSource?.Invoke();
                return Ok(new { ok = true, start = l?.Start ?? 26, max = l?.Max ?? 77, known = l != null });
            }
            case ("kinds", "GET"):
            {
                var k = LoadoutCheck.Kinds();
                return Ok(new { ok = true, meds = k.Meds, grenades = k.Grenades });
            }
            case ("clothing", "GET"):
                return ClothingSource?.Invoke() is { } cl
                    ? Ok(new { ok = true, clothing = cl.Select(c => new { id = c.Id, part = c.Part, sides = c.Sides, ko = c.Ko, en = c.En, source = c.Source, lv = ClothLevelSource?.Invoke(c.Id) ?? 0 }) })
                    : new AddonReply(503, new { ok = false, error = "옷 자료가 준비되지 않았습니다 / Clothing data not ready" });
            case ("slots", "GET"):
            {
                if (TemplatesSource?.Invoke() is not { } ti) return new AddonReply(503, new { ok = false, error = "템플릿 자료가 준비되지 않았습니다 / Item data not ready" });
                var tpl = req.Query.GetValueOrDefault("tpl") ?? "";
                if (ti.Slots(tpl) is not { } slots) return NotFound("아이템을 찾지 못했습니다 / Item not found");
                return Ok(new
                {
                    ok = true,
                    slots = slots.Select(s => new { name = s.Name, required = s.Required, candidates = s.Candidates }),
                    items = Briefs(slots.SelectMany(s => s.Candidates)),
                    // 7차 후기: 같이 못 다는 부품(게임 ConflictingItems) — 후보마다(있는 것만) + 이 아이템 자신
                    cx = slots.SelectMany(s => s.Candidates).Distinct(StringComparer.OrdinalIgnoreCase)
                        .Select(id => (id, c: ti.Get(id)?.Conflicts ?? [])).Where(x => x.c.Length > 0).ToDictionary(x => x.id, x => x.c),
                    self = ti.Get(tpl)?.Conflicts ?? [],
                });
            }
            case ("pockets", "GET"):
            {
                // 4차 후기 9번: 고를 수 있는 주머니(게임 "Pockets" 분류 아래 전부) — 격자 크기·특수 칸 수를 같이(카드에 모양 표시)
                if (TemplatesSource?.Invoke() is not { } ti) return new AddonReply(503, new { ok = false, error = "템플릿 자료가 준비되지 않았습니다 / Item data not ready" });
                var ids = ti.Expand([PocketsNode]);
                return Ok(new
                {
                    ok = true,
                    pockets = ids.Select(id => ti.Get(id)).OfType<TplNode>().Select(n => new { id = n.Id, grids = n.Grids.Select(g => new { h = g.H, v = g.V }), special = n.Slots.Length }),
                    items = Briefs(ids),
                });
            }
            case ("grids", "GET"):
            {
                if (TemplatesSource?.Invoke() is not { } ti) return new AddonReply(503, new { ok = false, error = "템플릿 자료가 준비되지 않았습니다 / Item data not ready" });
                var tpl = req.Query.GetValueOrDefault("tpl") ?? "";
                if (ti.Get(tpl) is not { } n) return NotFound("아이템을 찾지 못했습니다 / Item not found");
                // layout: 게임 화면의 격자 배치(계획 Task 5, 클라가 읽어 보냄) — 아직 없으면 null → 탭이 격자를 차례로 나열
                return Ok(new { ok = true, grids = n.Grids.Select(g => new { name = g.Name, h = g.H, v = g.V, only = Only(ti, g) }), layout = LayoutSource?.Invoke(tpl) });
            }
            case ("briefs", "POST"):
            {
                // 세트 합계·탄 표: 여러 아이템의 짧은 정보를 한 번에(최대 600개)
                var ids = (b?["ids"] as JsonArray ?? []).Select(S).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Take(600);
                return Ok(new { ok = true, items = Briefs(ids) });
            }
            case ("compat", "POST"):
            {
                // 5차 후기: 주머니·조끼·가방에 넣을 때 "세트 무기에 맞는 탄창·탄약만" 거르기
                if (TemplatesSource?.Invoke() is not { } ti) return new AddonReply(503, new { ok = false, error = "템플릿 자료가 준비되지 않았습니다 / Item data not ready" });
                var ws = (b?["w"] as JsonArray ?? []).Select(S).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Take(20);
                var (mags, ammo) = ti.Compat(ws);
                return Ok(new { ok = true, mags, ammo });
            }
            case ("gridsfor", "GET"):
            {
                // 탄창 줄 자동 배치: 이 그릇의 어느 격자에 이 물건을 넣을 수 있나(필터만)
                if (TemplatesSource?.Invoke() is not { } ti) return new AddonReply(503, new { ok = false, error = "템플릿 자료가 준비되지 않았습니다 / Item data not ready" });
                return Ok(new { ok = true, grids = ti.GridsFor(req.Query.GetValueOrDefault("tpl") ?? "", req.Query.GetValueOrDefault("item") ?? "") });
            }
            case ("griditems", "GET"):
            {
                if (TemplatesSource?.Invoke() is not { } ti) return new AddonReply(503, new { ok = false, error = "템플릿 자료가 준비되지 않았습니다 / Item data not ready" });
                var tpl = req.Query.GetValueOrDefault("tpl") ?? "";
                var grid = req.Query.GetValueOrDefault("grid") ?? "";
                if (ti.GridItems(tpl, grid) is not { } ids) return NotFound("격자를 찾지 못했습니다 / Grid not found");
                var limited = ti.Get(tpl)!.Grids.First(g => g.Name == grid);
                return Ok(new { ok = true, items = Briefs(ids), big = ti.OnlyTypes(limited).Length > 0 ? ti.TooBig(limited) : [] });
            }
            case ("clothes", "GET"):
            {
                var c = ProfileBuilds.Clothes(Profiles(), req.Query.GetValueOrDefault("profile") ?? "");
                return c is null ? NotFound("프로필을 찾지 못했습니다 / Profile not found") : Ok(new { ok = true, clothes = c });
            }
            case ("code/encode", "POST"):
            {
                var (code, error) = ShareCode.Encode(b?["sets"] as JsonArray);
                return code is null ? Bad(error!) : Ok(new { ok = true, code });
            }
            case ("code/decode", "POST"):
            {
                var (sets, error) = ShareCode.Decode(S(b?["code"]));
                return sets is null ? Bad(error!) : Ok(new { ok = true, sets });
            }
            // 계획 3 — 사진: 페이지가 보이는 트리의 사진을 묻고(없으면 할 일에 넣음), 다시 만들기·켜고 끄기
            case ("icons/want", "POST"):
                return IconStore.Current is { } st ? Ok(st.Want(b?["trees"] as JsonArray)) : NoStore();
            case ("icons/redo", "POST"):
            {
                if (IconStore.Current is not { } st2) return NoStore();
                var all = b?["all"] is JsonValue av && av.TryGetValue<bool>(out var a) && a;
                var hash = S(b?["hash"]);
                if (!all && hash is null) return Bad("hash 또는 all이 필요합니다 / hash or all is required");
                st2.Redo(all ? null : hash);
                return Ok(new { ok = true });
            }
            case ("icons/settings", "GET"):
            {
                if (IconStore.Current is not { } st3) return NoStore();
                var (files, bytes) = st3.DiskUse();
                var pg = st3.Progress();
                return Ok(new
                {
                    ok = true, photos = st3.Photos, client = st3.ClientConnected, queue = st3.Queued, drawn = st3.Drawn,
                    format = st3.Format, autoPrebuild = st3.AutoPrebuild, clearOnStart = st3.ClearOnStart, files, bytes,
                    prebuild = new { total = pg.Total, done = pg.Done, failed = pg.Failed, state = pg.State },
                });
            }
            case ("icons/settings", "POST"):
            {
                // 준 키만 바꾼다(photos·format·autoPrebuild·clearOnStart) — 틀린 값이 하나라도 있으면 아무것도 안 바꿈
                if (IconStore.Current is not { } st4) return NoStore();
                bool? Flag(string key, out bool bad)
                {
                    bad = false;
                    if (b?[key] is null) return null;
                    if (b[key] is JsonValue v && v.TryGetValue<bool>(out var x)) return x;
                    bad = true; return null;
                }
                var photos = Flag("photos", out var b1);
                var auto = Flag("autoPrebuild", out var b2);
                var clear = Flag("clearOnStart", out var b3);
                var fmt = b?["format"] is null ? null : S(b["format"]);
                if (b1 || b2 || b3) return Bad("photos·autoPrebuild·clearOnStart는 참/거짓 / must be true or false");
                if (b?["format"] is not null && fmt is not ("jpg" or "png")) return Bad("format은 jpg 또는 png / format must be jpg or png");
                if (photos is null && auto is null && clear is null && fmt is null) return Bad("바꿀 값이 없습니다 / Nothing to change");
                if (photos is { } p1) st4.Photos = p1;
                if (fmt is not null) st4.Format = fmt;
                if (auto is { } p2) st4.AutoPrebuild = p2;
                if (clear is { } p3) st4.ClearOnStart = p3;
                return Ok(new { ok = true, photos = st4.Photos, format = st4.Format, autoPrebuild = st4.AutoPrebuild, clearOnStart = st4.ClearOnStart });
            }
            case ("icons/clear", "POST"):
            {
                if (IconStore.Current is not { } st5) return NoStore();
                var off = b?["photosOff"] is JsonValue ov && ov.TryGetValue<bool>(out var o1) && o1;
                return Ok(new { ok = true, removed = st5.Clear(off) });
            }
            case ("icons/rebuild", "POST"):
            {
                if (IconStore.Current is not { } st6) return NoStore();
                return st6.Rebuild() ? Ok(new { ok = true })
                    : new AddonReply(409, new { ok = false, error = "게임을 메인 메뉴에 두세요 / Keep the game at the main menu" });
            }
            case ("icons/prebuild", "POST"):
            {
                if (IconStore.Current is not { } st7) return NoStore();
                var reset = b?["reset"] is JsonValue rv && rv.TryGetValue<bool>(out var r1) && r1;
                return Ok(new { ok = true, queued = st7.Prebuild(b?["trees"] as JsonArray, reset) });
            }
        }
        return NotFound("없는 API / Unknown API: " + path);
    }

    /// <summary>팝업 카드에 쓸 짧은 정보 묶음(id → {ko,en,w,h,price,source}). 정보를 못 구한 id는 뺀다(탭이 "아이템 …id"로 보임).</summary>
    /// <summary>자주 나오는 분류는 관리 페이지와 같은 쉬운 말로, 게임 언어 자료에 이름이 없는 분류는 여기서. 나머지는 게임이 붙인 이름.</summary>
    private static readonly Dictionary<string, (string Ko, string En)> TypeNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["543be6564bdc2df4348b4568"] = ("수류탄", "Grenades"), ["5448f39d4bdc2d0a728b4568"] = ("구급상자", "Medkits"),
        ["5448f3ac4bdc2dce718b4569"] = ("붕대·부목·지혈대", "Bandages & splints"), ["5448f3a64bdc2d60728b456a"] = ("주사기", "Stims"),
        ["5448f3a14bdc2d27728b4569"] = ("진통제·알약", "Painkillers & pills"), ["543be6674bdc2df1348b4569"] = ("음식·음료", "Food & drink"),
        ["5c99f98d86f7745c314214b3"] = ("열쇠", "Mechanical key"), ["5c164d2286f774194c5e69fa"] = ("키카드", "Keycard"),
        ["644120aa86ffbe10ee032b6f"] = ("방탄판", "Armor plate"), ["6ae86bbbcaa9da06590fca6d"] = ("방탄판", "Armor plate"),
        ["67446d4f04141c10630604e7"] = ("로켓 발사기", "Rocket launcher"), ["677ae5df4be46b83620bf055"] = ("로켓", "Rocket"),
        ["617f1ef5e8b54b0998387733"] = ("리볼버", "Revolver"), ["610720f290b75a49ff2e5e25"] = ("리볼버 탄창", "Cylinder magazine"),
        ["5f4fbaaca5573a5ac31db429"] = ("나침반", "Compass"), ["66abb0743f4d8b145b1612c1"] = ("멀티툴", "Multitool"),
        ["61605ddea09d851a0a0c1bbc"] = ("거리 측정기", "Rangefinder"), ["616eb7aea207f41933308f46"] = ("수리 키트", "Repair kit"),
        ["5d650c3e815116009f6201d2"] = ("연료", "Fuel"), ["6759673c76e93d8eb20b2080"] = ("전단지", "Flyer"),
        ["6aa06bf4e9b836a3a30e7616"] = ("비밀 탈출구 물건", "Secret exit item"), ["6a96adbd3d3dd4f0d102a724"] = ("퀘스트 아이템", "Quest item"),
        ["6aa0113024680d57d406b661"] = ("인식표", "Dogtag"),
    };

    /// <summary>격자가 정해진 종류만 받으면 그 이름(분류 넷까지, 낱개 아이템은 셋 이상이면 하나만)과 남은 수. 아무거나 받으면 null.</summary>
    private static object? Only(TemplateInfo ti, TplGrid g)
    {
        var ids = ti.OnlyTypes(g);
        if (ids.Length == 0) return null;
        var kinds = ids.Count(id => ti.Get(id)!.IsNode); var single = ids.Length - kinds;
        var shown = ids.Take(Math.Min(kinds, 4)).Concat(kinds > 4 ? [] : ids.Skip(kinds).Take(single <= 2 ? single : kinds == 0 ? 3 : 1)).ToArray();
        var names = shown.Select(id => TypeNames.TryGetValue(id, out var n) ? n : BriefSource?.Invoke(id) is { } b ? (b.Ko, b.En) : (id, id))
            .Distinct().Select(n => new { ko = n.Item1, en = n.Item2 }).ToArray();
        return new { names, more = ids.Length - shown.Length };
    }

    private static Dictionary<string, object> Briefs(IEnumerable<string> ids)
    {
        var d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in ids)
            if (!d.ContainsKey(id) && BriefSource?.Invoke(id) is { } b)
                d[id] = new { ko = b.Ko, en = b.En, w = b.W, h = b.H, price = b.Price, source = b.Source, cap = b.Cap, kg = b.Weight, ergo = b.Ergo, recoil = b.Recoil, pen = b.Pen, dmg = b.Dmg, ac = b.ArmorClass, blind = b.Blind,
                    kind = TemplatesSource?.Invoke()?.Kind(id), rup = b.RecoilUp, rback = b.RecoilBack, coi = b.Coi, acc = b.Acc, vel = b.Vel, rof = b.Rof,
                    mat = b.Material, dur = b.Durability, zones = b.Zones };
        return d;
    }

    private static AddonReply Ok(object body) => new(200, body);
    private static AddonReply NotFound(string e) => new(404, new { ok = false, error = e });
    private static AddonReply Bad(string e) => new(400, new { ok = false, error = e });
    private static AddonReply NoStore() => new(503, new { ok = false, error = "사진 저장소가 준비되지 않았습니다 / Photo store not ready" });
    private static string? S(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    private static double Num(JsonNode? n, double def) =>
        n is JsonValue v ? (v.TryGetValue<double>(out var d) ? d : v.TryGetValue<long>(out var l) ? l : v.TryGetValue<int>(out var i) ? i : def) : def;
}
