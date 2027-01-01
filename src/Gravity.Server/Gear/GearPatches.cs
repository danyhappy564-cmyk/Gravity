using System.Collections.Concurrent;
using System.Reflection;
using Gravity.Core;
using HarmonyLib;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Generators.Bot;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Bot;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Bots;
using SPTarkov.Server.Core.Services.Bot;
using SPTarkov.Server.Core.Services.Profile;

namespace Gravity.Gear;

/// <summary>장비 모듈이 공유하는 상태(로더가 채움). 하모니 패치는 정적이라 여기로 접근한다.</summary>
public static class GearRuntime
{
    /// <summary>1.1.7 #108: 야투경 낮밤 전환을 처리하는 클라 플러그인(1.1.7+, 판 호환)이 인사했는지. 없으면 서버는 시작 판정 그대로.</summary>
    public static volatile bool ClientNvg;
    public static GearItems Items { get; set; } = GearItems.Empty;
    /// <summary>SPT 아이템 템플릿(충돌 확인용, 로더가 채움). 없으면 대체 부품 고르기를 건너뛴다.</summary>
    public static IReadOnlyDictionary<MongoId, TemplateItem>? Templates { get; set; }
    /// <summary>게임 의상 표 id(세트 옷 검사용, 로더가 채움). 없으면 옷 검사를 건너뛴다.</summary>
    public static IReadOnlySet<MongoId>? CustomizationIds { get; set; }
    /// <summary>레벨별 경험치(SPT globals). PMC 레벨을 바꿀 때 경험치도 맞춘다.</summary>
    public static int[] ExpTable { get; set; } = [];
    /// <summary>1.1.5 봇 체력·스킬 미리보기용 원래 값(웹 봇 id → 체력·스킬). 웹 meta.botBase.</summary>
    public static IReadOnlyDictionary<string, BotBaseInfo> BotBase { get; set; } = new Dictionary<string, BotBaseInfo>();
    public static ProfileActivityService? Activity { get; set; }

    /// <summary>
    /// 2.0.0: Gravity 지원 맵(ConfigModel.KnownMaps)이 아닌 맵의 봇이면 true — 장비·레벨·체력 스킬을 바꾸지 않는다.
    /// SPT 5.0 쇄빙선·블랙아웃 랩 (연구소)·터미널은 바닐라(사용자 12-09). 맵을 모르는 생성(null·빈 값)은 그대로 적용한다.
    /// </summary>
    public static bool OffMap(string? location) =>
        GearMap(location) is { } m && !Gravity.Core.ConfigModel.KnownMaps.Contains(m, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 장비 설정을 고를 맵 이름(소문자). 블랙아웃 랩 (연구소)(laboratory_dark)은 12-10부터 "평소 랩 설정 + 블랙 디비전·웨지"라
    /// 장비도 평소 랩(laboratory) 것을 쓴다 — 게임 기본 블랙 디비전·웨지는 역할 대응표(GearTier.RoleId)에서 빠져 바닐라 그대로. 빈 값은 null.
    /// </summary>
    public static string? GearMap(string? location)
    {
        if (string.IsNullOrEmpty(location)) return null;
        var m = location.ToLowerInvariant();
        return m == Gravity.Spawn.DarkLabRaid.MapId ? "laboratory" : m;
    }
    /// <summary>봇 수납 칸 목록(SPT 싱글턴, 로더가 채움). 1.0.7 PackNStrap 벨트를 수납 칸으로 등록할 때 쓴다.</summary>
    public static BotInventoryContainerService? Containers { get; set; }
    public static GearRaid Raid { get; private set; } = new(null, 0, 0, 0);
    /// <summary>이번 판 묶음별 티어 개수(웹 진단).</summary>
    public static ConcurrentDictionary<string, int[]> Stats { get; } = new();
    public static int Dressed;
    public static string? LastError { get; set; }
    /// <summary>봇마다 장비 기록 한 줄(diag.botLog, 0.6). 판마다 레이드 시작 때 정한다.</summary>
    public static bool LogBots;

    /// <summary>1.1.0 티어 귀중품(귀중품·정보 아이템)·열쇠/카드 후보 id. 로더가 SPT 템플릿에서 채운다.</summary>
    public static IReadOnlyList<string> ValuableIds { get; set; } = [];
    public static IReadOnlyList<string> KeyIds { get; set; } = [];
    /// <summary>1.1.2 SPT 원본 탄약 한 칸 크기(낱개 탄약 'EFT 기본' 기준). 로더가 items.json에서 채운다.</summary>
    public static VanillaAmmo VanillaAmmo { get; set; } = VanillaAmmo.Empty;

    /// <summary>템플릿 부모 사슬로 귀중품·열쇠 후보를 만든다(퀘스트 템 제외).</summary>
    public static void BuildExtraPools(IReadOnlyDictionary<MongoId, TemplateItem> templates)
    {
        bool IsA(TemplateItem t, string baseId)
        {
            var cur = t;
            for (int d = 0; d < 20 && cur != null; d++)
            {
                if (cur.Id.ToString() == baseId) return true;
                if (cur.Parent.IsEmpty || !templates.TryGetValue(cur.Parent, out cur!)) return false;
            }
            return false;
        }
        var val = new List<string>(); var keys = new List<string>();
        foreach (var (id, t) in templates)
        {
            if (t.Type != "Item" || t.Properties?.QuestItem == true) continue;
            if (IsA(t, GearExtras.Jewelry) || IsA(t, GearExtras.InfoItem)) val.Add(id.ToString());
            else if (IsA(t, GearExtras.MechanicalKey) || IsA(t, GearExtras.Keycard)) keys.Add(id.ToString());
        }
        ValuableIds = val; KeyIds = keys;
    }

    /// <summary>아이템 자료를 다시 만드는 함수(로더가 채움, 웹 "설치된 아이템으로 다시 만들기"). 시험에서는 null.</summary>
    public static Func<GearItems>? Builder { get; set; }

    /// <summary>아이템 가격 티어를 다시 계산한다(LiveFleaPrices처럼 가격이 바뀌는 모드용). 요약 한 줄, 못 하면 null.</summary>
    public static string? RebuildItems()
    {
        if (Builder == null) return null;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var items = Builder();
        Items = items;
        _catalog = null;
        return L.T($"아이템 {items.Info.Count}개, 장비 칸 {items.SlotTier.Count}개, 모드 무기 {items.ModWeapons.Count}·장비 {items.ModEquipment.Count}·부품 {items.ModAttachments.Count}",
            $"{items.Info.Count} items, {items.SlotTier.Count} gear slots, mod {items.ModWeapons.Count} weapons · {items.ModEquipment.Count} gear · {items.ModAttachments.Count} attachments") + $", {sw.ElapsedMilliseconds}ms";
    }

    [ThreadStatic] internal static GearContext? Current;
    /// <summary>이번 봇에게 SPT가 직접 넣는 낱개 탄을 원래 게임 크기로 맞출지(장비 적용을 끈 봇도 맞춘다. 내 스캐브·장비를 끈 맵은 아님).</summary>
    [ThreadStatic] internal static bool CapSptLoose;

    private static IReadOnlyList<EnlargedAmmo>? _enlarged;
    /// <summary>다른 모드가 한 칸 크기를 키운 원본 구경(웹 알림용). 아이템 표는 서버가 켜진 뒤 바뀌지 않으므로 한 번만 센다.</summary>
    public static IReadOnlyList<EnlargedAmmo> EnlargedAmmo() =>
        _enlarged ?? (Templates is { } t ? _enlarged = Gravity.Gear.EnlargedAmmo.Find(t.Values.Select(x => (x.Id.ToString(), x.Properties?.Caliber, x.Properties?.StackMaxSize ?? 0)), VanillaAmmo) : []);
    [ThreadStatic] internal static int? PmcLevel;
    /// <summary>2.0.2: 난이도에 맞춰 레벨과 함께 미리 뽑은 PMC 티어(난이도를 '봇 티어별'로 정할 때만).</summary>
    [ThreadStatic] internal static int? PmcTier;
    /// <summary>이번 판 맵 → 티어별 난이도 표('봇 티어별'일 때만, 레이드 시작 때 넣음).</summary>
    internal static readonly ConcurrentDictionary<string, double[][]> DiffTables = new();
    /// <summary>이 봇을 만들 때 쓸 티어별 난이도 표. 맵 이름이 비어 오면(레이드 정보 없이 만든 봇) 아무 표나 — 표는 모든 맵 공통이다.</summary>
    internal static double[][]? DiffTable(string? location) =>
        GearMap(location) is { } m ? DiffTables.GetValueOrDefault(m) : DiffTables.Values.FirstOrDefault();
    internal static void SetDiffTable(string id, double[][] table) => DiffTables[GearMap(id) ?? id] = table;
    /// <summary>ORBIT 설치 여부(로더가 채움). 봇 가방 '자동'이 씀.</summary>
    public static bool OrbitInstalled { get; set; }
    /// <summary>AppleTree 세트: 이번 봇에 입힌 세트(필터 후처리에서 넣고 봇 생성이 끝나면 비움). 전리품(약·수류탄) 고르기와 예시 봇 표시가 씀.</summary>
    [ThreadStatic] internal static LoadoutSet? CurrentSet;
    // One reference swap (not a 3-field struct) so threads generating bots at once never read a half-written cache entry
    private sealed record LookupCache(Gravity.Core.GearSettings G, GearItems I, GearLoadoutLookup L);
    private static volatile LookupCache? _lk;
    /// <summary>세트 조회(설정·아이템 표가 같으면 다시 씀 — 블랙리스트 캐시 유지).</summary>
    public static GearLoadoutLookup? LoadoutLookup(Gravity.Core.GearSettings g)
    {
        var c = _lk;
        if (c != null && ReferenceEquals(c.G, g) && ReferenceEquals(c.I, Items)) return c.L;
        if (Templates is not { } t) return null;
        var cust = CustomizationIds;
        var l = new GearLoadoutLookup(g, Items, t, cust == null ? null : id => cust.Contains(new MongoId(id)));
        _lk = new LookupCache(g, Items, l);
        return l;
    }
    /// <summary>세트를 골라 템플릿에 입힌다(설정이 꺼져 있으면 아무것도 안 함). tier null = 장비 적용이 꺼진 역할.</summary>
    internal static void DressLoadout(BotType bot, Gravity.Core.GearSettings g, string roleId, int? tier, string? side, Random rnd, GearContext? ctx = null)
    {
        if (!g.Loadouts.Active || LoadoutLookup(g) is not { } lk) return;
        // 봇 미리보기의 "Gravity 장비만"·"세트만"(레이드 봇은 늘 Mix)
        var kit = GearPreview.Kit.Value;
        if (kit == PreviewKit.Gravity) return;
        var sd = (side ?? "").ToLowerInvariant();
        if (LoadoutPick.Decide(g.Loadouts, roleId, tier, sd, lk, rnd, kit == PreviewKit.Sets) is not { } picked) return;
        // AppleTree 칸 후보: 봇마다 가중치로 하나(없는 아이템이 든 후보는 뺌). 격자 넣기(LoadoutGrid)도 같은 결과를 쓴다.
        var set = picked.Resolve(rnd, lk.Exists);
        LoadoutApply.ToTemplate(bot, set, sd, lk, g.Loadouts.AllowClash, ctx == null ? null : gun => GearApply.PrepareParts(bot, gun, ctx));
        CurrentSet = set;
    }

    /// <summary>지금 장비 모듈을 쓸 수 있으면 설정, 아니면 null(꺼짐·APBS 잠금·서버 준비 전).</summary>
    public static GearSettings? Active()
    {
        var rt = GravityRuntime.Instance;
        var g = rt?.Store.Current.Gear;
        if (rt == null || g == null || !g.Module || rt.Detect.GearLocked) return null;
        return g;
    }

    public static void NewRaid(GearSettings g, int seed)
    {
        NvgPhaseStore.Clear();
        GearVariants.Reset();
        Raid = GearRaid.Pick(Items, g.ModSubset, g.ModWeapons, g.ModEquipment, g.ModAttachments, g.ModOther, g.ModClothing, seed);
        Stats.Clear();
        Dressed = 0;
    }

    public static bool Night(MongoId session)
    {
        try { return Activity?.GetProfileActivityRaidData(session)?.RaidConfiguration?.IsNightRaid ?? false; }
        catch { return false; }
    }

    /// <summary>로케일(언어 → id·이름 표). 로더가 채운다. 시험에서는 null.</summary>
    public static Func<string, Dictionary<string, string>>? Locale { get; set; }
    private static IReadOnlyList<GearCatalogEntry>? _catalog;
    private static GearItems? _catalogItems;
    private static readonly object CatalogLock = new();
    public static IReadOnlyList<GearCatalogEntry> Catalog()
    {
        lock (CatalogLock)
        {
            if (_catalog == null || !ReferenceEquals(_catalogItems, Items))
            {
                _catalogItems = Items;
                _catalog = GearCatalog.Build(Items, Locale?.Invoke("kr") ?? [], Locale?.Invoke("en") ?? []);
            }
            return _catalog;
        }
    }

    /// <summary>웹 블랙리스트 검색: 이름(한/영)·id 일부. 봇 목록에 나오는 아이템을 앞에 둔다.</summary>
    public static IEnumerable<object> Search(string q, string cat, int max = 60)
    {
        q=(q??"").Trim();
        return Catalog().Where(x=>(cat=="all"||string.IsNullOrEmpty(cat)||x.Cat==cat)
            && (q.Length==0||x.Id.Contains(q,StringComparison.OrdinalIgnoreCase)||x.Ko.Contains(q,StringComparison.OrdinalIgnoreCase)||x.En.Contains(q,StringComparison.OrdinalIgnoreCase)))
            .Take(Math.Clamp(max,0,1000)).Select(x=>new {id=x.Id,ko=x.Ko,en=x.En,cat=x.Cat,mod=x.Mod,source=x.Source});
    }

    public static string? NameOf(string id)
    {
        var ko = Locale?.Invoke("kr");
        return ko?.GetValueOrDefault(id + " Name") ?? Locale?.Invoke("en")?.GetValueOrDefault(id + " Name");
    }

    public static int ExpFor(int level, Random rnd)
    {
        var t = ExpTable;
        if (t.Length == 0) return 0;
        level = Math.Clamp(level, 1, t.Length);
        int sum = t.Take(level).Sum();
        return sum + (level < t.Length - 1 && t[level] > 1 ? rnd.Next(0, t[level] - 1) : 0);
    }
}

/// <summary>PMC 레벨을 웹 "봇 레벨 기준"으로 다시 뽑는다(장비 모듈 켜짐·PMC 봇 적용일 때).</summary>
public class GearLevelPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotLevelGenerator), nameof(BotLevelGenerator.GenerateBotLevel));

    [PatchPostfix]
    public static void Postfix(BotGenerationDetails botGenerationDetails, ref RandomisedBotLevelResult __result)
    {
        GearRuntime.PmcLevel = null;
        GearRuntime.PmcTier = null;
        try
        {
            var g = GearRuntime.Active();
            if (g == null || !botGenerationDetails.IsPmc || botGenerationDetails.IsPlayerScav || GearRuntime.OffMap(botGenerationDetails.Location)) return;
            var id = GearTier.RoleId(botGenerationDetails.Role, true, botGenerationDetails.Side);
            if (id == null || !g.RoleFor(id).On) return;
            var rnd = Random.Shared;
            // 2.0.2 난이도를 '봇 티어별'로 정했으면 부탁받은 난이도에 맞는 레벨·티어를 함께 뽑는다.
            if (GearSample.PreviewTier.Value == null && GearRuntime.DiffTable(botGenerationDetails.Location) is { } table)
            {
                var (lv, tier) = Gravity.Spawn.SpawnDiff.DrawFor(g, g.RoleFor(id), botGenerationDetails.PlayerLevel ?? 1,
                    GearRuntime.ExpTable.Length > 0 ? GearRuntime.ExpTable.Length : int.MaxValue, botGenerationDetails.BotDifficulty, table, rnd);
                __result = new RandomisedBotLevelResult { Level = lv, Exp = GearRuntime.ExpFor(lv, rnd) };
                GearRuntime.PmcLevel = lv;
                GearRuntime.PmcTier = tier;
                return;
            }
            // 1.1.6 예시 봇: 고정한 티어의 레벨 구간에서 레벨을 고른다.
            int L = GearSample.PreviewTier.Value is int pt ? GearSample.LevelFor(g, pt, rnd) : GearTier.RandomLevel(g, botGenerationDetails.PlayerLevel ?? 1, false, rnd);
            if (GearRuntime.ExpTable.Length > 0) L = Math.Min(L, GearRuntime.ExpTable.Length);
            __result = new RandomisedBotLevelResult { Level = L, Exp = GearRuntime.ExpFor(L, rnd) };
            GearRuntime.PmcLevel = L;
        }
        catch (Exception ex) { GearRuntime.LastError = ex.Message; }
    }
}

/// <summary>SPT 레벨 필터 바로 뒤: 티어를 정하고 이 봇의 복제본 목록·확률·개수를 고친다.</summary>
public class GearFilterPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotEquipmentFilterService), nameof(BotEquipmentFilterService.FilterBotEquipment));

    /// <summary>2.0.2: SPT 레벨 필터 바로 앞에서 난이도별 장비·옷 목록을 하나로 합친다(무장은 티어가 정함). Gravity가 안 입히는 봇은 그대로.</summary>
    [PatchPrefix]
    public static void Prefix(BotType baseBotNode, BotGenerationDetails botGenerationDetails)
    {
        try
        {
            var g = GearRuntime.Active();
            if (g == null || GearVariants.Source == null || botGenerationDetails.IsPlayerScav || GearRuntime.OffMap(botGenerationDetails.Location)) return;
            var id = GearTier.RoleId(botGenerationDetails.Role, botGenerationDetails.IsPmc, botGenerationDetails.Side);
            if (id == null) return;
            bool on = g.RoleFor(id).On;
            if (!on && !GearClothing.Touches(g, id)) return;
            GearVariants.ApplyNeutral(baseBotNode, GearVariants.Source(botGenerationDetails.Role), !on);
        }
        catch (Exception ex) { GearRuntime.LastError = ex.Message; }
    }

    [PatchPostfix]
    public static void Postfix(MongoId sessionId, BotType baseBotNode, BotGenerationDetails botGenerationDetails)
    {
        GearRuntime.Current = null;
        GearRuntime.CurrentSet = null;
        GearRuntime.CapSptLoose = false;
        try
        {
            var g = GearRuntime.Active();
            if (g == null || botGenerationDetails.IsPlayerScav || GearRuntime.OffMap(botGenerationDetails.Location)) return;
            GearRuntime.CapSptLoose = g.Weapons.SptLooseCap;
            var id = GearTier.RoleId(botGenerationDetails.Role, botGenerationDetails.IsPmc, botGenerationDetails.Side);
            if (id == null) return;
            var role = g.RoleFor(id);
            // 1.0.5: 장비 스위치가 꺼진 봇(기본 스캐브)도 의상 탭 설정은 따른다.
            if (!role.On)
            {
                GearClothing.Apply(baseBotNode, g, id, GearRuntime.Items, GearRuntime.Raid);
                // 2.0.0 #177: 장비 적용이 꺼진 봇도 '탄약만 최고 관통'은 따른다(장비는 SPT·원작 모드 그대로).
                if (role.BestAmmo)
                    GearApply.BestAmmo(baseBotNode, GearApply.Context(g, new GearPick(id, GearDefaults.GroupOf(id), 6, botGenerationDetails.IsPmc),
                        GearRuntime.Items, GearRuntime.Raid, false, Random.Shared, GearRuntime.GearMap(botGenerationDetails.Location)));
                // AppleTree 세트: 장비 적용이 꺼진 역할도 배치("any")에 넣었으면 세트를 입는다.
                GearRuntime.DressLoadout(baseBotNode, g, id, null, botGenerationDetails.Side, Random.Shared);
                return;
            }
            var group = GearDefaults.GroupOf(id);
            var rnd = Random.Shared;
            int? lvl = botGenerationDetails.IsPmc ? GearRuntime.PmcLevel ?? botGenerationDetails.BotLevel : null;
            // 1.1.6 예시 봇: 미리보기 생성이면 그 티어로 고정한다.
            var preview = GearSample.PreviewTier.Value;
            int? drawn = preview == null && botGenerationDetails.IsPmc ? GearRuntime.PmcTier : null;
            int tier = preview ?? drawn ?? GearTier.Pick(g, role, group, botGenerationDetails.PlayerLevel ?? 1, lvl, rnd);
            // 1.1.0 장비 다시 굴리기: 이 확률로 한 번 더 굴려 높은 쪽을 쓴다.
            if (preview == null && drawn == null && role.Reroll > 0 && rnd.NextDouble() * 100 < role.Reroll) tier = Math.Max(tier, GearTier.Pick(g, role, group, botGenerationDetails.PlayerLevel ?? 1, lvl, rnd));
            var pick = new GearPick(id, group, tier, botGenerationDetails.IsPmc);
            var night = GearRuntime.Night(sessionId);
            var ctx = GearApply.Context(g, pick, GearRuntime.Items, GearRuntime.Raid, night, rnd, GearRuntime.GearMap(botGenerationDetails.Location));
            GearApply.Apply(baseBotNode, ctx, night, rnd);
            DropRecordedBuilds(baseBotNode);
            if (baseBotNode.BotInventory is { } liveInv)
            {
                IEnumerable<KeyValuePair<string, double>> part = g.TableFor(pick.RoleId, pick.Tier).PartChances;
                if (g.ForceDust) part = part.Where(kv => kv.Key != "mod_reciever").Append(new("mod_reciever", 100));
                liveInv.ModWeights = LiveModWeights.Tune(liveInv.ModWeights, part);
            }
            GearRuntime.DressLoadout(baseBotNode, g, id, pick.Tier, botGenerationDetails.Side, rnd, ctx);
            if (GearRuntime.CurrentSet != null) GearApply.AmmoForSet(baseBotNode, ctx);
            GearRuntime.Current = ctx;
            if (preview != null) return; // 미리보기 봇은 이번 판 통계에 넣지 않는다
            GearRuntime.Stats.AddOrUpdate(group, _ => { var a = new int[7]; a[pick.Tier] = 1; return a; }, (_, a) => { Interlocked.Increment(ref a[pick.Tier]); return a; });
            Interlocked.Increment(ref GearRuntime.Dressed);
        }
        catch (Exception ex) { GearRuntime.LastError = ex.Message; GearRuntime.Current = null; }
    }

    /// <summary>
    /// 2.0.0(SPT 5.0): 5.0 봇 형식에는 '기록된 무기·장비 빌드'가 있어, 그 총·방어구를 뽑으면 SPT가 부품을 빌드 그대로 붙이고
    /// 부품 고르기(GetModPoolForSlot·FilterPlateModsForSlotByLevel 등 Gravity 패치)를 거치지 않는다(1차 하네스 12-08: 무기 85%·방어구 49%가 빌드 그대로,
    /// 방탄판 등급 범위 밖 1.0%). Gravity가 장비를 맡은 봇은 4.1처럼 부품을 새로 고르게 이 봇의 복제본에서만 빌드를 뗀다.
    /// 복제본의 목록 칸은 DB 원본 사전을 가리키므로 사전을 고치지 않고 칸만 비운다(다른 봇·장비 꺼진 역할은 그대로 빌드를 씀).
    /// </summary>
    internal static void DropRecordedBuilds(BotType bot)
    {
        if (bot.BotInventory is not { } inv) return;
        inv.WeaponBuilds = null;
        inv.EquipmentBuilds = null;
    }
}

/// <summary>
/// Gravity가 입히는 봇이면 SPT의 레벨별 방탄판 무게 대신 티어 등급으로 거른 판 목록을 쓴다.
/// SPT가 방어구 부품을 DB에서 새로 뽑는 경우(무작위 방어구 칸)도 여기서 걸러진다.
/// </summary>
public class GearPlatePatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotEquipmentModGenerator), nameof(BotEquipmentModGenerator.FilterPlateModsForSlotByLevel));

    [PatchPrefix]
    public static bool Prefix(string modSlot, HashSet<MongoId> existingPlateTplPool, int? maxArmorLevel, ref FilterPlateModsForSlotByLevelResult __result)
    {
        var c = GearRuntime.Current;
        if (c == null || existingPlateTplPool == null || existingPlateTplPool.Count == 0) return true;
        var set = new HashSet<MongoId>(existingPlateTplPool);
        GearApply.FilterModSet(set, modSlot ?? "", c);
        if (set.Count == 0) return true;
        // 1.1.0: 뒤판 등급을 앞판 이하로(SPT가 앞판 등급을 maxArmorLevel로 넘김). 다 빠지면 가장 낮은 등급 하나를 남긴다.
        if (maxArmorLevel is { } max) GearApply.CapPlateClass(set, max, c.Items);
        __result = new FilterPlateModsForSlotByLevelResult { Result = Result.SUCCESS, PlateModTemplates = set };
        return false;
    }
}

/// <summary>무기 부품을 SPT가 DB 호환 목록에서 뽑을 때(무작위 부품 칸)도 같은 기준으로 거른다.</summary>
public class GearDynamicModPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotEquipmentModGenerator), nameof(BotEquipmentModGenerator.GetDynamicModPool));

    [PatchPostfix]
    public static void Postfix(string parentItemId, string modSlot, ref HashSet<MongoId> __result)
    {
        var c = GearRuntime.Current;
        if (c == null || __result == null || __result.Count == 0) return;
        try
        {
            var set = new HashSet<MongoId>(__result);
            GearApply.FilterModSet(set, modSlot ?? "", c, c.Required(parentItemId, modSlot ?? ""), parentItemId);
            __result = set;
        }
        catch (Exception ex) { GearRuntime.LastError = ex.Message; }
    }
}

/// <summary>
/// 무기 부품 칸 하나를 고를 때 SPT가 쓰는 최종 목록. 봇 목록 밖에서 새로 만든 목록(새로 고른 부품의 하위 칸:
/// GetRequiredModsForWeaponSlot·GetModsForWeaponSlot, 조준경 마운트의 DB 호환 목록, 기본 프리셋 부품)도 여기를 지나므로
/// 같은 기준으로 거른다(1.0 점검: 원작 프리셋 판에 모드 가늠자·총열이 섞임). SPT 캐시 집합을 건드리지 않게 복사본을 돌려준다.
/// </summary>
public class GearModPoolPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotEquipmentModGenerator), nameof(BotEquipmentModGenerator.GetModPoolForSlot));

    [PatchPostfix]
    public static void Postfix(ModToSpawnRequest request, ref HashSet<MongoId>? __result)
    {
        var c = GearRuntime.Current;
        if (c == null || request?.ParentTemplate == null) return;
        try
        {
            var slot = request.ModSlot ?? "";
            var parent = request.ParentTemplate.Id.ToString();
            // 2.0.5: '조준경 항상'이면 조준경까지 이어지는 칸에서 이어지지 않는 부품(레일 없는 덮개·빈 마운트)을 먼저 뺀다.
            if (c.ScopeRoute != null && request.Weapon?.ToList() is { } parts && GearScopeRoute.For(c, null, parts) is { } route
                && parts.FindLast(i => i.Template == request.ParentTemplate.Id) is { } part && route.Open(parts, part))
            {
                var way = new HashSet<MongoId>(__result ?? []);
                if (route.Relaxed || way.Count > 0) GearApply.FilterModSet(way, slot, c, c.Required(parent, slot), parent);
                if (route.Keep(request.ParentTemplate.Id, slot, way)) { __result = way; if (route.Relaxed) return; }
            }
            var have = request.Weapon?.Select(i => i.Template).ToList() ?? [];
            bool gunMag = slot.Equals("mod_magazine", StringComparison.OrdinalIgnoreCase) && have.Count > 0 && have[0] == request.ParentTemplate.Id;
            if (gunMag && LoadoutApply.PinnedMag(GearRuntime.CurrentSet, parent) is { } pin) __result = [new MongoId(pin)];
            if (__result == null || (__result.Count == 0 && !gunMag)) return;
            var set = new HashSet<MongoId>(__result);
            var req = c.Required(parent, slot);
            GearApply.FilterModSet(set, slot, c, req, parent);
            if (request.Weapon?.FirstOrDefault()?.Template.ToString() is { } gun && GearRuntime.Templates is { } tp)
                GearApply.DropGunDeadEnds(set, gun, c.Items, (a, b) => GearApply.Clash(tp, a, b),
                    () => GearApply.DbSlotCandidates(parent, slot).Where(m => tp.ContainsKey(m) && !c.Blocked(m.ToString())));
            // 총에 이미 단 부품(M700 Archangel 개머리판)이 탄창 후보를 모두 막으면 SPT는 탄창을 비워 둔다 → 그 총에 맞는 다른 탄창으로.
            // 아래 DropOddWeaponParts가 못 다는 것을 모두 지워 빈 목록이 되므로 반드시 그 앞에서 한다.
            // 후보가 앞에서 이미 비었을 때, 후보가 모두 고른 탄을 못 받을 때도 같다. M60·RPD처럼 약실 정보가 없는 총은 구경 검사(DropWrongCaliberMags)를
            // 건너뛰어 7.62 총에 5.56 탄창이 끼워졌다 → 여기서 고른 탄으로 직접 본다. 표에서 0%가 아닌 것을 먼저 쓴다.
            if (gunMag && GearRuntime.Templates is { } all)
            {
                var table = c.Settings.TableFor(c.Pick.RoleId, c.Pick.Tier);
                bool Takes(MongoId m) => request.AmmoTpl is not { } ammo || !all.TryGetValue(m, out var mt) || GearMagPatch.TakesAmmo(mt, ammo);
                GearApply.SwapClashingMags(set, m => !Takes(m) || request.ConflictingItemTpls?.Contains(m) == true || have.Any(h => GearApply.Clash(all, h.ToString(), m.ToString())),
                    () => GearApply.DbSlotCandidates(parent, slot).Where(m => all.ContainsKey(m) && !c.Blocked(m.ToString())),
                    m => c.Info(m.ToString()) is not { } i || GearPools.Weight(table, i, m.ToString()) is not <= 0);
                if (set.Any(Takes)) set.RemoveWhere(m => !Takes(m));
            }
            // 2.0.9: 세트에서 직접 고른 탄창을 막는 부착물은 고르지 않는다(G36 기본 탄창 삽입구 + STANAG 탄창 → 탄창이 밀려났음)
            if (!gunMag && have.Count > 0 && LoadoutApply.PinnedMag(GearRuntime.CurrentSet, have[0].ToString()) is { } keep && GearRuntime.Templates is { } tm)
                GearApply.DropPinClash(set, req, m => GearApply.Clash(tm, m.ToString(), keep),
                    () => GearApply.DbSlotCandidates(parent, slot).Where(m => tm.ContainsKey(m) && !c.Blocked(m.ToString())));
            GearApply.DropOddWeaponParts(set, req, request.Weapon?.Select(i => i.Template.ToString()) ?? [],
                request.ConflictingItemTpls?.Select(m => m.ToString()) ?? [], GearApply.IsDotSight);
            __result = set;
        }
        catch (Exception ex) { GearRuntime.LastError = ex.Message; }
    }
}

/// <summary>
/// 필수 칸에 맞는 부품을 못 찾으면 SPT는 DB 호환 목록 전체에서 아무거나 고른다. 고른 것이 이 봇에 막힌 아이템(모드 묶음 밖·원작 표 등)이면
/// 같은 칸의 허용 부품 중 지금 무기와 충돌하지 않는 것으로 바꾼다. 그런 게 없으면 SPT 선택을 그대로 둔다(총이 깨지는 것보다 낫다).
/// </summary>
public class GearItemDbModPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotEquipmentModGenerator), nameof(BotEquipmentModGenerator.GetRandomModTplFromItemDb));

    [PatchPostfix]
    public static void Postfix(Slot parentSlot, string modSlot, IEnumerable<Item> items, ref MongoId? __result)
    {
        var c = GearRuntime.Current;
        var tpls = GearRuntime.Templates;
        if (c == null || tpls == null || __result == null) return;
        try
        {
            // 봇 표에 칸이 비어 SPT가 DB에서 고른 부품도 총의 필수 칸을 막는지 본다(AXMC .338 + .300WM 위 총몸).
            var gun = items?.FirstOrDefault()?.Template.ToString();
            bool Dead(MongoId m) => gun != null && GearApply.GunDead(gun, m.ToString(), c.Items, (a, b) => GearApply.Clash(tpls, a, b));
            if (!c.Blocked(__result.Value.ToString()) && !Dead(__result.Value)) return;
            var filter = parentSlot?.Properties?.Filters?.FirstOrDefault()?.Filter;
            if (filter == null || filter.Count == 0) return;
            var set = new HashSet<MongoId>(filter.Where(m => !c.Blocked(m.ToString())));
            if (set.Count == 0) return;
            GearApply.FilterModSet(set, modSlot ?? "", c, true);
            var have = items?.Select(i => i.Template).ToList() ?? [];
            bool Fits(MongoId m) => !c.Blocked(m.ToString()) && tpls.TryGetValue(m, out var t) && !Conflicts(t, have, tpls) && !Dead(m);
            var ok = set.Where(Fits).ToList();
            if (ok.Count == 0) ok = filter.Where(Fits).ToList(); // 티어 거르기에 맞는 부품이 다 빠졌으면 티어보다 쏠 수 있는 총이 먼저
            if (ok.Count > 0) __result = ok[Random.Shared.Next(ok.Count)];
        }
        catch (Exception ex) { GearRuntime.LastError = ex.Message; }
    }

    private static bool Conflicts(TemplateItem t, List<MongoId> have, IReadOnlyDictionary<MongoId, TemplateItem> tpls)
    {
        var mine = t.Properties?.ConflictingItems;
        foreach (var h in have)
        {
            if (mine != null && mine.Contains(h)) return true;
            if (tpls.TryGetValue(h, out var ht) && ht.Properties?.ConflictingItems?.Contains(t.Id) == true) return true;
        }
        return false;
    }
}

/// <summary>무작위 방어구 칸의 부품 목록(SPT가 DB에서 새로 만듦)을 복제해 거른다.</summary>
public class GearDynamicGearPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotInventoryGenerator), nameof(BotInventoryGenerator.GetFilteredDynamicModsForItem));

    [PatchPostfix]
    public static void Postfix(MongoId itemTpl, ref Dictionary<string, HashSet<MongoId>> __result)
    {
        var c = GearRuntime.Current;
        if (c == null || __result == null) return;
        try
        {
            var parent = itemTpl.ToString();
            var copy = new Dictionary<string, HashSet<MongoId>>();
            foreach (var (slot, set) in __result)
            {
                var s = set == null ? new HashSet<MongoId>() : new HashSet<MongoId>(set);
                if (s.Count > 0) GearApply.FilterModSet(s, slot, c, c.Required(parent, slot), parent);
                copy[slot] = s;
            }
            __result = copy;
        }
        catch (Exception ex) { GearRuntime.LastError = ex.Message; }
    }
}

/// <summary>SPT 전리품 캐시(역할별)가 돌려준 목록에서 이 봇에 막힌 아이템을 뺀다. 보안 컨테이너는 그대로.</summary>
public class GearLootPatch : AbstractPatch
{
    /// <summary>소모품 캐시 종류 → 웹 소모품 종류(진통제 DrugItems는 표 목록 없이 티어만).</summary>
    private static readonly Dictionary<string, string?> MedKinds = new()
    {
        ["HealingItems"] = "meds", ["StimItems"] = "stims", ["GrenadeItems"] = "grenades", ["FoodItems"] = "food", ["DrinkItems"] = "drink", ["DrugItems"] = null,
    };

    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotLootCacheService), nameof(BotLootCacheService.GetLootFromCache));

    [PatchPostfix]
    public static void Postfix(string lootType, BotType botJsonTemplate, ref Dictionary<MongoId, double> __result)
    {
        // AppleTree 세트가 약·수류탄을 골랐으면 그것만(장비 적용이 꺼진 역할도 — Current가 없어도 세트는 있을 수 있음).
        if (__result != null && LoadoutApply.LootFor(GearRuntime.CurrentSet, lootType) is { } picked) { __result = picked; return; }
        var c = GearRuntime.Current;
        if (c == null || __result == null || lootType == "SecuredContainer") return;
        try
        {
            if (MedKinds.TryGetValue(lootType, out var kind))
            {
                var it = botJsonTemplate?.BotGeneration?.Items;
                var gen = lootType switch
                {
                    "HealingItems" => it?.Healing, "StimItems" => it?.Stims, "GrenadeItems" => it?.Grenades,
                    "FoodItems" => it?.Food, "DrinkItems" => it?.Drink, _ => it?.Drugs
                };
                __result = GearApply.ConsumablesFor(__result, gen, kind, c);
                return;
            }
            if (__result.Count > 0) __result = __result.Where(kv => !c.LootBlocked(kv.Key.ToString())).ToDictionary(kv => kv.Key, kv => kv.Value);
        }
        catch (Exception ex) { GearRuntime.LastError = ex.Message; }
    }
}

/// <summary>Unheard 판 PMC에 SPT가 주머니 전리품 개수를 더하는데, 전리품을 끈 봇이면 다시 0으로.</summary>
public class GearUnheardPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotGenerator), "AddAdditionalPocketLootWeightsForUnheardBot");

    [PatchPostfix]
    public static void Postfix(BotType botJsonTemplate)
    {
        var c = GearRuntime.Current;
        var pl = botJsonTemplate?.BotGeneration?.Items?.PocketLoot;
        if (c == null || c.Role.Loot || pl == null) return;
        pl.Weights = GearApply.Uniform(0, 0);
    }
}

/// <summary>봇 하나 생성 앞뒤: 앞에서 지난 봇 상태를 지우고, 뒤에서 내구도를 티어 범위로 맞춘다.</summary>
public class GearBotPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotGenerator), "GenerateBot");

    [PatchPrefix]
    public static void Prefix()
    {
        GearRuntime.Current = null;
        GearRuntime.CurrentSet = null;
        GearRuntime.CapSptLoose = false;
        GearRuntime.PmcLevel = null;
        GearRuntime.PmcTier = null;
    }

    [PatchPostfix]
    public static void Postfix(BotGenerationDetails botGenerationDetails, BotBase __result)
    {
        var ctx = GearRuntime.Current;
        GearRuntime.Current = null;
        GearRuntime.PmcLevel = null;
        GearRuntime.PmcTier = null;
        var worn = GearRuntime.CurrentSet;
        GearRuntime.CurrentSet = null;
        if (worn != null && __result?.Id?.ToString() is { Length: > 0 } wornId) GearSample.RememberSet(wornId, worn.Name, GearSample.PreviewTier.Value != null, worn.Id);
        var pick = ctx?.Pick;
        ApplyStats(botGenerationDetails, __result, pick?.Tier);
        // 1.1.7 #108: 큰 쪽 확률로 만든 봇이면 야투경 유지 표시(클라가 나오는 순간 지금 시각에 맞게 뺌).
        if (ctx is { NvgFollow: true } && __result?.Inventory?.Items != null && __result.Id?.ToString() is { Length: > 0 } nvgBotId)
            try { GearNvg.Record(nvgBotId, ctx.NvgDay, ctx.NvgNight, __result.Inventory.Items, Random.Shared.NextDouble(), worn); }
            catch (Exception ex) { GearRuntime.LastError = ex.Message; }
        if (__result?.Inventory?.Items == null) return;
        // 2.0.2: Gravity 장비를 끈 봇도 세트를 입으면 세트의 가방·조끼 속 물건까지 그대로(예전에는 티어가 없어 여기서 끝나 무작위 전리품이 남음).
        if (pick == null)
        {
            try { FinishSet(worn, __result.Inventory.Items, __result.Inventory.Equipment?.ToString(), GearRuntime.Templates); MarkPmcLoot(botGenerationDetails, __result); }
            catch (Exception ex) { GearRuntime.LastError = ex.Message; }
            return;
        }
        try
        {
            var g = GearRuntime.Active();
            if (g == null) return;
            var caps = g.Tiers[pick.Tier];
            var role = g.RoleFor(pick.RoleId);
            var w = GearApply.Durability(caps.WMin, caps.WMax, role.WDurMin, role.WDurMax);
            var a = GearApply.Durability(caps.AMin, caps.AMax, role.ADurMin, role.ADurMax);
            var rnd = Random.Shared;
            foreach (var it in __result.Inventory.Items)
            {
                var rep = it.Upd?.Repairable;
                if (rep == null || !GearRuntime.Items.Info.TryGetValue(it.Template.ToString(), out var info) || info.MaxDurability <= 0) continue;
                (double Lo, double Hi)? range = info.Weapon ? w : info.ArmorClass > 0 || info.Plate ? a : null;
                if (range is not { } r) continue;
                double pct = r.Lo + rnd.NextDouble() * (r.Hi - r.Lo);
                var (max, cur) = GearApply.WeaponWear(info.MaxDurability, pct, info.Weapon ? role.WMaxMin : 100, info.Weapon ? role.WMaxMax : 100, rnd.NextDouble());
                rep.MaxDurability = max;
                rep.Durability = cur;
            }
            // 1.1.0: 의료품·음식 남은 양 무작위를 끈 봇은 가득 채운다.
            if (!role.Meds && GearRuntime.Templates is { } tpls) GearExtras.FillConsumables(__result.Inventory.Items, t => tpls.GetValueOrDefault(t));
            // 1.1.5: 헬멧 부품이 막거나 충돌하는 헤드셋·안경·얼굴 가리개, 리그가 막는 방탄복 빼기 — 모드가 지운 원래 제한도 봇에는 적용(WearRules, #93)
            if (GearRuntime.Templates is { } ht)
                GearExtras.DropHeadClashes(__result.Inventory.Items, __result.Inventory.Equipment?.ToString(), t => WearRules.For(t, x => ht.GetValueOrDefault(x)));
            // 1.1.5: 예비 탄창은 봇 전체 기준 티어 상한(SPT는 총마다 적용). 여분 탄창 최소 1개를 켜면 상한 0이어도 하나는 남긴다(주무기에 맞는 탄창부터 남김).
            if (GearRuntime.Templates is { } mt)
                GearExtras.TrimSpareMags(__result.Inventory.Items, __result.Inventory.Equipment?.ToString(), g.Weapons.SpareMagOn ? Math.Max(caps.Mags, 1) : caps.Mags,
                    GearMagPatch.IsMag, t => mt.GetValueOrDefault(t));
            // 2.0.2: 같은 부목은 봇마다 하나(세트 격자 물건을 넣기 전에 — 세트가 담은 것은 세지 않는다)
            if (GearRuntime.Templates is { } st && GearMeds.MayTrim(worn, g.TableFor(pick.RoleId, pick.Tier).Pools.ContainsKey("meds/meds")))
                GearMeds.OneSplintEach(__result.Inventory.Items, st);
            // AppleTree 세트의 격자 물건·완장은 예비 탄창 자르기 뒤에(세트 탄창이 잘리지 않게)
            FinishSet(worn, __result.Inventory.Items, __result.Inventory.Equipment?.ToString(), GearRuntime.Templates);
            MarkPmcLoot(botGenerationDetails, __result);
            if (GearRuntime.LogBots) Gravity.Core.DiagLog.GearLine(BotLine(pick, __result));
        }
        catch (Exception ex) { GearRuntime.LastError = ex.Message; }
    }

    /// <summary>2.0.4 #294: 켜 두었으면 PMC 가방·주머니 물건에 "레이드에서 발견" 표시(세트 물건까지 넣은 뒤 마지막에).</summary>
    private static void MarkPmcLoot(BotGenerationDetails? d, BotBase bot)
    {
        if (d is { IsPmc: true } && GearRuntime.Active() is { PmcLootFir: true } && bot.Inventory?.Items is { } items)
            LootMark.Apply(items, bot.Inventory.Equipment?.ToString(), t => GearRuntime.Items.Info.GetValueOrDefault(t));
    }

    /// <summary>
    /// AppleTree 세트 마무리: 조끼·가방·벨트 등 격자 안 물건을 저장한 칸 위치 그대로 넣고(봇이 그 칸에 세트와 같은 물건을 입었을 때만), SPT가 바꾼 완장을 되돌린다.
    /// </summary>
    internal static void FinishSet(LoadoutSet? worn, List<Item> items, string? equipmentId, IReadOnlyDictionary<MongoId, TemplateItem>? tpls)
    {
        if (worn == null || tpls == null || string.IsNullOrEmpty(equipmentId)) return;
        // SPT forces a side armband on PMCs after the set was applied (pmc.json forceArmband) — put the set armband back
        if (LoadoutApply.KeepSetArmband(worn, items, equipmentId, () => new MongoId()) && GearRuntime.LogBots)
            Gravity.Core.DiagLog.GearLine($"AppleTree armband {worn.Name}: set armband kept");
        var (placed, dropped) = LoadoutGrid.Place(worn, items, equipmentId,
            t => tpls.TryGetValue(new MongoId(t), out var ti) && ti?.Properties is { } p ? (Math.Max(1, p.Width), Math.Max(1, p.Height)) : null,
            (t, n) => tpls.TryGetValue(new MongoId(t), out var ti) && ti?.Properties?.Grids?.FirstOrDefault(x => x?.Name == n) is { Properties: { } gp }
                ? (gp.CellsH ?? 0, gp.CellsV ?? 0) : null,
            () => new MongoId(), GearMagPatch.IsMag,
            t => tpls.TryGetValue(new MongoId(t), out var ti) && ti?.Properties?.Grids is { } gs
                ? gs.Where(g => g?.Name != null && g.Properties != null).Select(g => (g.Name!, g.Properties!.CellsH ?? 0, g.Properties.CellsV ?? 0)).ToList() : [],
            t => GearRuntime.Items.Info.GetValueOrDefault(t) is { Section: "ammo" },
            (box, g, item) => !tpls.TryGetValue(new MongoId(box), out var bi) || bi?.Properties?.Grids?.FirstOrDefault(x => x?.Name == g) is not { } gd || GridLimits.Accepts(gd, new MongoId(item), tpls));
        if (dropped > 0) GearRuntime.LastError = $"AppleTree '{worn.Name}': 격자 물건 {dropped}개를 못 넣음(겹침·밖·없는 격자·받지 않는 칸) / {dropped} grid item(s) did not fit";
        if (GearRuntime.LogBots && placed + dropped > 0) Gravity.Core.DiagLog.GearLine($"AppleTree grid {worn.Name}: placed {placed}, dropped {dropped}");
    }

    /// <summary>
    /// 1.0.6 봇 체력·스킬(Forge #2): 그 봇 티어(입힌 장비 티어, 없으면 봇별 장비 티어 방식)의 규칙대로 고친다.
    /// 장비 모듈이 꺼져 있어도 동작한다. 플레이어 자신의 스캐브는 건드리지 않는다.
    /// </summary>
    internal static void ApplyStats(BotGenerationDetails? d, BotBase? bot, int? dressedTier)
    {
        try
        {
            var cfg = Gravity.Core.GravityRuntime.Instance?.Store.Current;
            var st = cfg?.Stats;
            if (st == null || !st.Any || bot == null || d == null || d.IsPlayerScav || cfg!.Gear == null || GearRuntime.OffMap(d.Location)) return;
            var id = GearTier.RoleId(d.Role, d.IsPmc, d.Side);
            if (id == null) return;
            var rule = st.RuleFor(BotStats.GroupOfId(id), BotStats.TierOf(cfg.Gear, id, dressedTier, bot.Info?.Level ?? 1));
            if (rule != null) BotStats.Apply(bot, rule);
            BotStats.ApplyMult(bot, st.MultFor(id)); // 1.1.4 봇 종류별 체력 배율: 티어 체력 뒤에 곱함(1이면 그대로)
        }
        catch (Exception ex) { GearRuntime.LastError = ex.Message; }
    }

    /// <summary>장비 기록 한 줄: 역할 티어 레벨 주무기 방탄 최고 등급(조끼·리그·헬멧·판), 방탄복(조끼 또는 방탄 리그)·헤드셋·앞뒤판 있음(O/-), 옷 출처(상의/하의, 1.0.5), 조준경·부품 수(1.0.9), 머리 칸 장비 있음(1.1.0 #68).</summary>
    internal static string BotLine(GearPick pick, BotBase bot, GearItems? items = null, IReadOnlyDictionary<MongoId, TemplateItem>? tpls = null)
    {
        items ??= GearRuntime.Items;
        tpls ??= GearRuntime.Templates;
        string? weapon = null, weaponItem = null;
        double armor = 0;
        bool vest = false, ear = false, plate = false, helmEar = false;
        // 가방 바로 안에 든 물건 수(-1 = 가방 없음): 봇 가방 설정이 레이드에서 지켜졌는지 확인용
        var bagId = bot.Inventory?.Items?.FirstOrDefault(i => i.SlotId == "Backpack")?.Id.ToString();
        var inBag = bagId == null ? [] : bot.Inventory!.Items!.Where(i => i.ParentId == bagId).Select(i => GearRuntime.NameOf(i.Template.ToString()) ?? i.Template.ToString()).ToList();
        var bag = bagId == null ? "-1" : inBag.Count == 0 ? "0" : $"{inBag.Count} ({string.Join(", ", inBag)})";
        string head = "-"; string? headId = null;
        foreach (var it in bot.Inventory?.Items ?? [])
        {
            var tpl = it.Template.ToString();
            if (it.SlotId == "FirstPrimaryWeapon") { weapon = tpl; weaponItem = it.Id.ToString(); }
            var info = items.Info.GetValueOrDefault(tpl);
            if (info is { ArmorClass: > 0 }) armor = Math.Max(armor, info.ArmorClass);
            if (it.SlotId == "ArmorVest" || (it.SlotId == "TacticalVest" && info is { ArmorClass: > 0 })) vest = true;
            if (it.SlotId == "Earpiece") ear = true;
            // 2.0.0 #151: 헬멧에 단 헤드셋(RAC·ComTac V/VI)은 귀 칸을 막지만 헤드셋이다 → Oh
            if (it.SlotId?.StartsWith("mod_equipment", StringComparison.OrdinalIgnoreCase) == true && tpls?.GetValueOrDefault(it.Template)?.Properties?.BlocksEarpiece == true) helmEar = true;
            if (it.SlotId == "Headwear") { headId = it.Id.ToString(); head = info is { ArmorClass: > 0 } ? "O" : "c"; } // O=방탄 헬멧, c=모자 등
            if (string.Equals(it.SlotId, "front_plate", StringComparison.OrdinalIgnoreCase) || string.Equals(it.SlotId, "back_plate", StringComparison.OrdinalIgnoreCase)) plate = true;
        }
        // 4.x 헬멧은 방탄 등급이 자식 삽입물(Helmet_top 등)에 있다
        if (head == "c" && headId != null && (bot.Inventory?.Items ?? []).Any(i => i.ParentId == headId && items.Info.GetValueOrDefault(i.Template.ToString()) is { ArmorClass: > 0 })) head = "O";
        var wname = weapon == null ? "-" : (GearRuntime.NameOf(weapon) ?? weapon) + (items.Info.GetValueOrDefault(weapon)?.Mod == true ? "*" : "");
        // 1.0.9 측정: 주무기 아래(부모 사슬) 부품 수와 조준경 여부(마운트 위 조준경 포함)
        var (parts, scope) = WeaponParts(bot.Inventory?.Items, weaponItem, items);
        // 1.1.5 래그맨 원본 옷이면 요구 레벨(Lv18)을 함께 남겨 의상 레벨 티어를 레이드 기록으로 확인할 수 있게 한다.
        // 모드 옷은 출처 + 티어 규칙(Lv12·unlock·cheap·none)도 남긴다.
        string Src(MongoId? id) => id is { } m ? items.Clothing.FirstOrDefault(c => c.Id == m.ToString())?.Source is { } src
                ? src + (items.ModClothRules.TryGetValue(m.ToString(), out var r) ? " " + (r.Kind is "level" or "price" ? "Lv" + r.Level : r.Kind) : "")
            : (items.ClothingLevel.TryGetValue(m.ToString(), out var lv) ? "vanilla Lv" + lv : "vanilla") : "-";
        string On(bool b) => b ? "O" : "-";
        return $"{pick.RoleId}\tT{pick.Tier + 1}\tLv{bot.Info?.Level ?? 0}\t{wname}\t{L.T("방탄", "armor")} {armor:0}"
            + $"\t{L.T("방탄복", "vest")} {On(vest)}\t{L.T("헤드셋", "ear")} {(ear ? "O" : helmEar ? "Oh" : "-")}\t{L.T("앞뒤판", "plate")} {On(plate)}"
            + $"\t{L.T("옷", "outfit")} {Src(bot.Customization?.Body)}/{Src(bot.Customization?.Feet)}"
            + $"\t{L.T("조준경", "scope")} {On(scope)}\t{L.T("부품", "parts")} {parts}"
            + $"\t{L.T("머리", "head")} {head}"
            + Belt(bot, items)
            + (ear || helmEar ? "" : EarDiag(pick, bot, tpls))
            + $"\t{L.T("난이도", "difficulty")} {bot.Info?.Settings?.BotDifficulty ?? "-"}\t{L.T("가방", "bag")} {bag}";
    }

    /// <summary>
    /// 2.0.0 #151 진단: 헤드셋이 없는 봇만 — 머리·얼굴 칸 장비가 헤드셋을 막는지(BlocksEarpiece)와 Gravity 표의 헤드셋 확률.
    /// 레이드 기록(86명 66%, 기대 ~79%)과 견본 API(T5 70%)가 달라 어느 쪽 탓인지 가르려고 남긴다.
    /// </summary>
    internal static string EarDiag(GearPick pick, BotBase bot, IReadOnlyDictionary<MongoId, TemplateItem>? tpls)
    {
        var items = bot.Inventory?.Items ?? [];
        // SPT는 장착된 모든 아이템(헬멧 부품 포함)의 BlocksEarpiece를 본다(BotGeneratorHelper.IsItemIncompatibleWithCurrentItems).
        bool blocked = tpls != null && items.Any(i => i.SlotId != "Earpiece" && tpls.GetValueOrDefault(i.Template)?.Properties?.BlocksEarpiece == true);
        var table = GearRuntime.Active()?.TableFor(pick.RoleId, pick.Tier);
        var chance = table != null && table.Chance.TryGetValue("earpiece", out var c) ? c.ToString("0") : "spt";
        return $"\t{L.T("헤드셋없음", "noEar")} {(blocked ? L.T("머리장비가막음", "blockedByHead") : L.T("확률", "roll"))} {chance}%";
    }

    private static (int Parts, bool Scope) WeaponParts(IEnumerable<SPTarkov.Server.Core.Models.Eft.Common.Tables.Item>? all, string? weaponItem, GearItems items)
    {
        if (all == null || weaponItem == null) return (0, false);
        var list = all.ToList();
        var parent = list.Where(i => i.ParentId != null).GroupBy(i => i.Id.ToString()).ToDictionary(g => g.Key, g => g.First().ParentId!);
        bool Under(string id)
        {
            for (int d = 0; d < 20 && parent.TryGetValue(id, out var p); d++) { if (p == weaponItem) return true; id = p; }
            return false;
        }
        int n = 0; bool scope = false;
        foreach (var it in list)
        {
            if (!Under(it.Id.ToString())) continue;
            n++;
            // 1.1.0: 마운트 칸에 바로 달린 조준기(도브테일 EKP-8-02, P90 링 사이트 등)도 조준경. 가늠자·가늠쇠 칸(mod_sight_*)은 뺀다.
            var slot = it.SlotId ?? "";
            if (slot.StartsWith("mod_scope", StringComparison.OrdinalIgnoreCase)
                || (!slot.StartsWith("mod_sight", StringComparison.OrdinalIgnoreCase) && items.Info.GetValueOrDefault(it.Template.ToString()) is { Section: "parts", Slot: "scope" })) scope = true;
        }
        return (n, scope);
    }

    /// <summary>1.0.7 PackNStrap: 벨트를 찬 봇이면 벨트 이름과 벨트 안 탄창 수(안 찼으면 빈 글자라 기록 모양 그대로).</summary>
    private static string Belt(BotBase bot, GearItems items)
    {
        var inv = bot.Inventory?.Items;
        var belt = inv?.FirstOrDefault(i => i.SlotId == "ArmBand" && GearBelts.IsBelt(items, i.Template.ToString()));
        if (belt == null) return "";
        int mags = inv!.Count(i => i.ParentId == belt.Id.ToString() && items.Info.GetValueOrDefault(i.Template.ToString()) is { Section: "parts", Slot: "magazine" });
        var name = GearRuntime.NameOf(belt.Template.ToString()) ?? belt.Template.ToString();
        return $"\t{L.T("벨트", "belt")} {name} ({L.T("탄창", "mags")} {mags})";
    }
}
