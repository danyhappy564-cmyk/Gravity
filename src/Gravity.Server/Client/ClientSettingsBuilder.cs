using Gravity.Core;
using Gravity.Shared;
using Gravity.Spawn;

namespace Gravity.Client;

/// <summary>서버 설정·계획 → 클라가 받을 레이드 설정. 비율(%)은 0~1로 바꿔 보낸다. 숫자는 ConfigModel에서 이미 Clamp됨.</summary>
public static class ClientSettingsBuilder
{
    private const int MaxRefill = 200;

    /// <param name="cap">2.0.0 0보다 크면 클라가 맵 동시 상한만 이 값으로 건다(좀비판).</param>
    public static ClientRaidSettings Unmanaged(string mapId, int cap = 0) => new(
        mapId, false, 0, 0, 0, 0, cap, 0, 0, 0, 0, false, 0, 0, "vanilla", 0, new Dictionary<string, double>(), false,
        new GroupCapDto(false, "raid", "split", []), new ScavDto(false, 0, 0, 0, 0, 0, 0, 0, 0, 0), null, [],
        BuildNear(ConfigModel.Default().Near));

    public static ClientRaidSettings Build(GravityConfig cfg, MapInfo map, SpawnPlan plan, bool managed,
        bool ruafInstalled = false, bool blackDivInstalled = false, OrbitInfo? orbit = null, bool untarInstalled = false,
        IReadOnlyDictionary<string, string>? roleCaps = null)
    {
        var s = cfg.SpawnFor(map.Id);
        var ms = cfg.MapFor(map.Id);
        var raid = Math.Max(1, plan.RaidSec);
        // 클라 시계는 실제로 들어간 순간이 0이다. 스캐브 레이드(늦게 시작)는 계획 시각을 simStart만큼 당겨 보낸다.
        var sim = Math.Max(0, plan.SimStartSec);

        var pmcSec = (s.HardStop.Mode == "percent" ? raid * (1 - s.HardStop.PmcPct / 100) : raid - s.HardStop.BeforeEndMin * 60) - sim;
        var scavSec = raid * (1 - s.HardStop.ScavPct / 100) - sim;
        // 클라 스캐브 보충의 첫 시도: 서버 시작 스캐브와 같은 지연(scav.separateStart·scav.delay분).
        var scavStart = Math.Max(0, (s.Scav.SeparateStart ? s.Scav.DelayMin * 60 : 0) - sim);

        var weights = new Dictionary<string, double>();
        foreach (var (z, w) in ms.ZoneWeights)
            if (!ms.Zones.TryGetValue(z, out var on) || on) weights[z] = w;
        var scavWeights = new Dictionary<string, double>();
        foreach (var (z, w) in ms.ScavZoneWeights ?? ms.ZoneWeights)
            if (!ms.Zones.TryGetValue(z, out var on) || on) scavWeights[z] = w;
        // 설정에 없는 켜진 구역은 기본 비중 100(Codex 검토 4번): 원본 배치에서 한 구역만 편집해도 나머지가 1로 떨어지지 않게.
        FillDefaults(weights, map.PmcZones, ms.Zones);
        FillDefaults(scavWeights, map.ScavZones, ms.Zones);
        // 1.1.0 핫스팟 부스트: 구역 비중 차이를 제곱으로 키운다(기본 100은 그대로, 200 → 400, 50 → 25).
        if (s.HotspotBoost && s.Placement != "vanilla") { Boost(weights); Boost(scavWeights); }

        var rules = s.GroupCap.Rules.Select(r => new GroupCapRuleDto(r.Size, r.Cmp == "ge" ? "gte" : "eq", r.Count)).ToList();
        var sc = s.Scav;

        InfDto? inf = null;
        IReadOnlyList<RefillGroup> refill = [];
        if (ms.Style == "infinite")
        {
            // PMC 첫 보충 시각 = 계획의 첫 웨이브 지연(spawn.firstDelaySec)에서 스캐브 레이드 지연을 뺀 값(Codex 검토 3번).
            inf = new InfDto(ms.Inf.DelaySec, ms.Inf.Batch, ms.Inf.PmcShare / 100, ms.Inf.Jitter / 100, Math.Max(0, s.FirstDelaySec - sim));
            // 미궁 PMC가 꺼져 있으면(allowPmcLabyrinth=false, 기본) 보충 PMC 분대도 보내지 않는다(스캐브 보충만).
            if (map.Id != "labyrinth" || s.AllowPmcLabyrinth)
            {
                var n = (int)Math.Min(MaxRefill, Math.Max(1, Math.Ceiling(raid / Math.Max(1.0, ms.Inf.DelaySec))));
                refill = SpawnPlanner.PlanRefill(cfg, plan.Seed, n, plan.DiffMix);
            }
        }

        // 랩 (연구소)은 바닐라에 일반 스캐브가 없다: allowScavLab(기본 false)이 꺼져 있으면 클라 스캐브 관리를 끈다(바닐라 그대로).
        // 1.1.4: 맵별 '스캐브는 바닐라에 맡기기'(scavVanilla)도 같다 — 클라 ScavDirector·스캐브 지점 필터가 꺼진다.
        var scavManaged = managed && cfg.GravityScavs(map.Id);
        // 1.0.6 웨이브 목록: 옛 클라는 Style "start"로 시작 스캐브만(채우기 안 함), 새 클라는 List대로 낸다.
        var isList = ms.ScavStyle == "list";

        return new ClientRaidSettings(
            map.Id, managed, plan.Seed, Math.Max(1, raid - sim), (int)Math.Round(Math.Max(1, pmcSec)), (int)Math.Round(Math.Max(1, scavSec)), plan.BotCap,
            ms.PmcDist, ms.ScavDist, s.Spacing.Player, s.Spacing.Bots,
            s.Protect.On, s.Protect.Sec, s.Protect.Radius,
            s.Placement, s.HotspotShare / 100, weights, s.AllowPmcLabyrinth,
            new GroupCapDto(s.GroupCap.On, s.GroupCap.Scope, s.GroupCap.Over, rules),
            new ScavDto(scavManaged, sc.ActiveMin, sc.ActiveMax, sc.QuietMin, sc.QuietMax, sc.Refill, sc.Pending, sc.SoftCap, sc.PerPlayer, sc.PscavChance / 100, scavStart, isList ? "start" : ms.ScavStyle,
                plan.ScavWaves.Any(w => w.IsStart && w.SlotsMax > 0) ? scavStart + Math.Max(2, sc.Refill) : scavStart, plan.ScavWaves.Where(w => w.IsStart).Sum(w => w.SlotsMax),
                sc.Curve, raid, sim, isList ? ScavListDto(ms, raid) : null, isList ? ms.ScavListJitterSec : 0,
                isList || ms.ScavStyle == "start" ? 0 : sc.LeanWave, isList || ms.ScavStyle == "start" ? 0 : sc.LeanBots),
            // 좁은 맵(공장·미궁)은 ORBIT 수면 거리 밖 지점이 없어 근처 보충이 전부 버려진다(11-09 공장 판 noPoint 5) → 거리 보정 안 함.
            inf, refill, BuildNear(cfg.NearFor(map.Id), ConfigModel.Small(map.Id) ? null : orbit, cfg.OrbitOrDefault.NearAsGhost), Gravity.Factions.FactionRaid.CapExcludeRoles(cfg, ruafInstalled, blackDivInstalled, untarInstalled),
            cfg.OrbitOrDefault.RefillMode != "off" && cfg.OrbitOrDefault.ExtractRefillCap > 0, cfg.ClientOpts.Verbose ? "verbose" : cfg.DiagOrDefault.Log, scavWeights,
            cfg.OrbitOrDefault.RefillMode, cfg.OrbitOrDefault.ExtractRefillCap,
            ExcludedZones(ms.Zones, map.PmcZones, map.ScavZones, map.LairZones, map.Id == SeasonBackport.MapId),
            // 서버 계획이 이미 넣은 PMC 분대 크기: 클라가 "레이드 전체" 그룹 제한을 이어서 센다(Codex 검토 2번).
            plan.Groups.Select(g => g.Size).ToArray(),
            // 계획 분대 웨이브는 TriggerId에 이 표식을 단다(RaidSpawnApplier): 클라가 Gravity 분대만 보정·예약하게(4차 재검토 2번)
            Gravity.Shared.WaveMark.Prefix,
            roleCaps is { Count: > 0 } ? CapsDto(s.CapsOrDefault, ruafInstalled, blackDivInstalled, untarInstalled, cfg) with { Roles = roleCaps } : CapsDto(s.CapsOrDefault, ruafInstalled, blackDivInstalled, untarInstalled, cfg),
            // 1.0.1: 시작 분대 번호(WaveMark 끝 번호)와 "플레이어 시작 지점만" 스위치
            plan.Groups.Select((g, i) => (g, i)).Where(x => x.g.IsStart).Select(x => x.i).ToArray(), s.StartPlayerOnly, s.WavePoints, s.TotalCap,
            s.MaxRespawnPmc > 0 ? s.MaxRespawnPmc : -1, s.MaxRespawnScav > 0 ? s.MaxRespawnScav : -1,
            cfg.ClientOpts.PerFrame, Preload(plan, refill, cfg.ClientOpts.Preload), cfg.ClientOpts.PmcAnywhere,
            cfg.ClientOpts is { Markers: false, Zones: false, Overlay: false } ? null : new DevDto(cfg.ClientOpts.Markers, cfg.ClientOpts.Zones, cfg.ClientOpts.Overlay),
            plan.Groups.Select(g => Math.Max(0, g.TimeSec - sim)).ToArray(), s.KillHoldSec);
    }

    /// <summary>
    /// 1.1.0 봇 미리 만들어 두기: 시작 뒤 계획 분대(시각순)와 무한 보충 분대에서 앞쪽 n명의 진영·난이도를 센다.
    /// 클라는 이 수를 게임 예비 프로필 목표에 넣어 레이드 중 분대가 나올 때 서버에 프로필을 묻는 끊김을 줄인다.
    /// </summary>
    internal static PreloadDto[] Preload(SpawnPlan plan, IReadOnlyList<RefillGroup> refill, int n)
    {
        if (n <= 0) return [];
        var count = new Dictionary<(string, string), int>();
        int left = n;
        void Count(bool usec, string diff, int take)
        {
            var k = (usec ? "pmcUSEC" : "pmcBEAR", string.IsNullOrEmpty(diff) ? "normal" : diff);
            count[k] = count.GetValueOrDefault(k) + take;
            left -= take;
        }
        // 대원마다 난이도(escorts): 분대장은 분대 난이도, 대원은 각자 난이도로 센다. 없으면 분대 전체가 같은 난이도.
        void Add(bool usec, string diff, int size, string[]? escorts)
        {
            if (left <= 0) return;
            if (escorts == null)
            {
                Count(usec, diff, Math.Min(left, Math.Max(1, size)));
                return;
            }
            Count(usec, diff, 1);
            for (var i = 0; i < escorts.Length && i + 1 < Math.Max(1, size) && left > 0; i++) Count(usec, escorts[i], 1);
        }
        foreach (var g in plan.Groups.Where(g => !g.IsStart).OrderBy(g => g.TimeSec)) Add(g.Usec, g.Difficulty, g.Size, g.Escorts);
        foreach (var g in refill) Add(g.Usec, g.Difficulty, g.Size, g.Escorts);
        return count.Select(kv => new PreloadDto(kv.Key.Item1, kv.Key.Item2, kv.Value)).OrderBy(p => p.Role).ThenBy(p => p.Difficulty).ToArray();
    }

    /// <summary>핫스팟 부스트: 비중 w → w²/기본(100). 0은 0.</summary>
    internal static void Boost(Dictionary<string, double> w)
    {
        foreach (var k in w.Keys.ToList()) w[k] = w[k] * w[k] / ZoneWeight.Default;
    }

    /// <summary>웨이브 목록 → 클라 자료(원래 레이드 기준 초). 레이드 길이 밖 웨이브는 뺀다.</summary>
    internal static ScavWaveDto[] ScavListDto(MapSettings ms, double raidSec) =>
        ms.ScavList.Where(w => w.TMin * 60 < raidSec).Select(w => new ScavWaveDto(w.TMin * 60, w.Min, w.Max)).ToArray();

    /// <summary>상한 표 → 클라 자료(1.0).</summary>
    internal static Gravity.Shared.CapTableDto CapsDto(CapTable t, bool ruafInstalled, bool blackDivInstalled, bool untarInstalled = false, GravityConfig? cfg = null) =>
        new(t.PmcReserve, t.PmcGroups,
            Gravity.Shared.CapKinds.Table.ToDictionary(k => k, k => new Gravity.Shared.CapKindDto(t.For(k).Mode, t.For(k).Max)),
            Gravity.Factions.FactionRaid.FactionRoleSet(ruafInstalled, blackDivInstalled, untarInstalled, cfg).ToArray());

    /// <summary>
    /// 클라에 보낼 끈 구역. 서버 웨이브(RaidSpawnApplier.Zones·PmcZoneFor)와 같은 규칙: 한 종류(PMC·스캐브)의 구역을
    /// 전부 껐으면 그 종류는 전부 켠 것으로 본다 — 안 그러면 클라가 그 종류를 넣을 구역이 하나도 없어 전부 버린다.
    /// </summary>
    internal static string[] ExcludedZones(IReadOnlyDictionary<string, bool> zones, string[]? pmc, string[]? scav, string[]? lairs = null, bool lairsLocked = false)
    {
        var off = zones.Where(kv => !kv.Value).Select(kv => kv.Key).ToHashSet(StringComparer.Ordinal);
        // 2.0.0 보스 소굴(MapCatalog.LairZonesOf): 설정에 칸이 없으면 끈 것으로 본다 — 웹에서 켠 것(true)만 쓴다.
        foreach (var z in lairs ?? [])
            if (lairsLocked || !zones.ContainsKey(z)) off.Add(z); // lairsLocked: End of the Line의 매복·보스 자리는 켤 수 없다
        bool pmcAll = pmc is { Length: > 0 } && pmc.All(off.Contains), scavAll = scav is { Length: > 0 } && scav.All(off.Contains);
        if (pmcAll) off.ExceptWith(pmc!);
        if (scavAll) off.ExceptWith(scav!);
        return off.Order(StringComparer.Ordinal).ToArray();
    }

    private static void FillDefaults(Dictionary<string, double> weights, string[]? zones, IReadOnlyDictionary<string, bool> on)
    {
        foreach (var z in zones ?? [])
            if (!string.IsNullOrEmpty(z) && !weights.ContainsKey(z) && (!on.TryGetValue(z, out var o) || o)) weights[z] = ZoneWeight.Default;
    }

    /// <summary>근처 보충 설정. ORBIT 봇 재우기와 맞추기(orbit.nearAsGhost)가 켜져 있으면 깨우는 거리 밖에서 시작(0.6).</summary>
    private static NearDto BuildNear(NearSettings n, OrbitInfo? orbit = null, bool nearAsGhost = false)
    {
        var (min, max) = (orbit ?? OrbitInfo.None).NearRange(n.MinDist, n.MaxDist, nearAsGhost);
        return BuildNear(n, min, max);
    }

    private static NearDto BuildNear(NearSettings n, double min, double max) => new(
        n.On, n.FirstDelay, n.Interval, min, max, n.Spacing, n.WaveMin, n.WaveMax,
        n.SlotChance / 100, n.PmcChance / 100, n.Attempts, n.Sight ? n.SightPriority < 100 : true, n.StopAtCap, n.GroupScavOff,
        n.GroupChance / 100, n.GroupMin, n.GroupMax, n.CustomOn, NearRole(n.CustomT1), n.CustomCap1, NearRole(n.CustomT2), n.CustomCap2, n.CustomRatio2 / 100, n.UseDefault,
        // 1.1.0: 웹 '시야 안에도 스폰 허용'(n.Sight)을 클라 '시야 검사'로 뒤집어 보낸다 — 1.0.9까지는 그대로 보내 끄면(권장) 시야 검사를 안 했다.
        n.Sight ? n.SightPriority / 100 : 0, n.BotDelay, n.CustomDiff);

    /// <summary>
    /// 웹 화면 이름(near.custom.t1/t2) → 클라 WildSpawnType 이름. pmc는 클라가 자리마다 USEC/BEAR를 고른다.
    /// 컬티스트는 바닐라 보스 생성이 상한일 때 맵 전체 구역을 막는 특수 처리를 타므로 0.2에서는 막고,
    /// 감염자·보스·팩션(ruaf·untar·blackdiv)은 0.3 전까지 스캐브(assault)로 넣는다.
    /// </summary>
    public static string NearRole(string? web) => (web ?? "").ToLowerInvariant() switch
    {
        "pmc" => "pmc",
        "usec" => "pmcUSEC",
        "bear" => "pmcBEAR",
        "marksman" => "marksman",
        "raider" => "pmcBot",
        "rogue" => "exUsec",
        _ => "assault",
    };
}
