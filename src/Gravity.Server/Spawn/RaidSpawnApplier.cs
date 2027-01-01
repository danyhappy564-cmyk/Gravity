using Gravity.Core;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Utils.Json;

namespace Gravity.Spawn;

/// <summary>계획을 레이드용 맵 복제본에 쓴다. 새 목록을 다 만든 뒤 마지막에 한 번에 바꿔 넣는다(중간 예외 시 원본 유지).</summary>
public static class RaidSpawnApplier
{
    // SPT 보스 역할 → 웹 보스 id
    private static readonly Dictionary<string, string> BaseBossRoles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["bossBully"] = "reshala", ["bossKojaniy"] = "shturman", ["bossTagilla"] = "tagilla", ["bossGluhar"] = "glukhar",
        ["bossSanitar"] = "sanitar", ["bossKilla"] = "killa", ["bossBoar"] = "kaban", ["bossKolontay"] = "kollontay",
        ["bossZryachiy"] = "zryachiy", ["bossKnight"] = "goons", ["bossPartisan"] = "partisan"
    };
    private static readonly Dictionary<string, string> SeasonBossRoles = new(BaseBossRoles, StringComparer.OrdinalIgnoreCase) { [SeasonBackport.BossRole] = SeasonBackport.BossId };
    public static IReadOnlyDictionary<string, string> BossRoleToId => SeasonBackport.Installed ? SeasonBossRoles : BaseBossRoles;

    /// <summary>자기 맵에서만 나오는 보스(등대 섬의 즈랴치, End of the Line의 포보디르): 다른 맵에 넣지 않고, 원래 항목을 갈아 끼우지 않고, 보스 공통 확률을 따르지 않는다.</summary>
    private static bool OwnMapOnly(string id) => id is "zryachiy" or SeasonBackport.BossId;

    private static readonly string[] Modes = ["regular", "pve"];

    /// <param name="hasClient">클라 플러그인이 있는 세션이면 true: 스캐브 웨이브(assault)를 계획의 시작 스캐브로 바꾸고,
    /// 저격(marksman)은 scav.startMarksman이 꺼졌을 때만 지운다. 없으면 스캐브·저격 웨이브는 바닐라 그대로.</param>
    /// <param name="sptPmc">SPT 원본 PMC 항목 지문(맵 단위, 0.4). 있으면 지문이 안 맞는 PMC 항목을 다른 모드 것으로 보고
    /// <c>compat.otherPmc=keep</c>일 때 남긴다. null이면 0.3처럼 PMC 항목을 다 지운다.</param>
    /// <param name="keepVanillaPmc">2.0.0: Gravity가 이 판에 PMC를 넣지 않으면(미궁 PMC 꺼짐·클라 없음) true — 원본 PMC 항목을 지우지 않는다.
    /// SPT 5.0 미궁은 원본 이벤트 PMC(botEvent·pmcEvent)가 있어 지우면 미궁에 PMC가 아예 없어진다(4.1 미궁은 원본 PMC 없음).</param>
    /// <returns>남긴 다른 모드 PMC 항목 수.</returns>
    public static int Apply(LocationBase loc, SpawnPlan plan, GravityConfig cfg, MapInfo info, bool hasClient = false,
        IReadOnlyDictionary<string, int>? sptPmc = null, bool keepVanillaPmc = false)
    {
        var ms = cfg.MapFor(info.Id);
        var scavZones = Zones(info.ScavZones, ms);
        var s = cfg.SpawnFor(info.Id);

        var keepOther = sptPmc != null && cfg.OtherPmc == "keep";
        var left = keepOther ? new Dictionary<string, int>(sptPmc!) : null;
        // 확률을 뺀 지문 묶음: SPT 할로윈이 원본 PMC 확률을 바꿔도 원본으로 알아본다(FactionData.PmcLooseSig).
        Dictionary<string, int>? loose = null;
        if (left != null)
        {
            loose = new Dictionary<string, int>();
            foreach (var (k, v) in left) { var lk = Gravity.Factions.FactionData.PmcLooseSig(k); loose[lk] = (loose.TryGetValue(lk, out var c) ? c : 0) + v; }
        }
        var otherKept = 0;
        bool KeepPmc(BossLocationSpawn e)
        {
            if (left == null || loose == null) return false;
            var sig = Gravity.Factions.FactionData.PmcSig(e);
            var lsig = Gravity.Factions.FactionData.PmcLooseSig(sig);
            if (left.TryGetValue(sig, out var n) && n > 0)
            {
                left[sig] = n - 1;
                if (loose.TryGetValue(lsig, out var ln) && ln > 0) loose[lsig] = ln - 1;
                return false;
            }
            if (loose.TryGetValue(lsig, out var m) && m > 0) { loose[lsig] = m - 1; return false; }
            otherKept++;
            return true;
        }
        var bosses = loc.BossLocationSpawn.Where(e => keepVanillaPmc || !MapCatalog.IsPmc(e) || KeepPmc(e)).ToList();
        for (var i = 0; i < plan.Groups.Count; i++)
        {
            var g = plan.Groups[i];
            var side = g.Usec ? "pmcUSEC" : "pmcBEAR";
            var supports = PmcSupports(g, side);
            bosses.Add(new BossLocationSpawn
            {
                BossName = side, BossEscortType = side, BossChance = 100,
                BossDifficulty = g.Difficulty, BossEscortDifficulty = g.Difficulty,
                // 대원마다 난이도: 대원은 전부 Supports 항목이 맡으므로 기본 호위 수는 0(게임은 둘을 더해 EscortCount를 만든다).
                BossEscortAmount = supports == null ? (g.Size - 1).ToString() : "0", BossZone = PmcZoneFor(info.PmcZones, ms, i, !hasClient && info.Id == SeasonBackport.MapId),
                IsBossPlayer = false, IsRandomTimeSpawn = false, Time = Math.Max(1, g.TimeSec),
                // TriggerName이 비어 있으면 게임은 TriggerId를 보지 않는다(타이머 웨이브): Gravity 분대 표식으로 쓴다(4차 재검토 2번)
                TriggerId = Gravity.Shared.WaveMark.For(info.Id, plan.Seed, i), TriggerName = "", Delay = 0, ForceSpawn = false,
                IgnoreMaxBots = g.IsStart ? s.IgnoreCapStart : s.IgnoreCapWaves,
                Supports = supports!, SpawnMode = Modes, SptId = "gravity"
            });
        }

        // 스캐브 웨이브: 클라가 있을 때만 갈아 끼운다(시작 스캐브가 0개여도 바닐라 assault는 지운다).
        // 1.1.4: 이 맵 스캐브를 바닐라에 맡기면(scavVanilla) 원래 웨이브·최소 인원을 그대로 둔다.
        var manageScavs = hasClient && !ms.ScavVanilla;
        var waves = (loc.Waves ?? []).Where(w => !manageScavs
            || (w.WildSpawnType != WildSpawnType.assault && (s.Scav.StartMarksman || w.WildSpawnType != WildSpawnType.marksman))).ToList();
        var startZones = scavZones.Split(',', StringSplitOptions.RemoveEmptyEntries);
        var startIndex = 0;
        foreach (var w in plan.ScavWaves)
        {
            if (manageScavs && w.IsStart)
            {
                // 일반 웨이브는 쉼표 목록을 해석하지 않습니다. 한 명씩 허용 구역에 분산하고 인원을 표식에 보존합니다.
                // 지연 0은 게임의 BeforeGameStarted 경로에서 프로필·모델을 준비하게 합니다.
                var time = w.TimeMinSec == 0 ? -1 : w.TimeMinSec;
                for (var n = 0; n < w.SlotsMax; n++)
                {
                    var zone = startZones.Length == 0 ? "" : startZones[startIndex++ % startZones.Length];
                    waves.Add(new Wave
                    {
                        BotPreset = "normal", BotSide = "Savage", WildSpawnType = WildSpawnType.assault, IsPlayers = false,
                        KeepZoneOnSpawn = false, SpawnPoints = Gravity.Shared.ScavWaveMark.Encode(1, 1, zone), SlotsMin = 1, SlotsMax = 1,
                        TimeMin = time, TimeMax = time, SpawnMode = [.. Modes], SptId = "gravity", Number = 0 // 5.0: Number 필수 — 아래에서 다시 매김
                    });
                }
            }
            else waves.Add(new Wave
            {
                BotPreset = "normal", BotSide = "Savage", WildSpawnType = WildSpawnType.assault, IsPlayers = false,
                KeepZoneOnSpawn = false, SpawnPoints = scavZones, SlotsMin = w.SlotsMin, SlotsMax = w.SlotsMax,
                TimeMin = w.TimeMinSec, TimeMax = w.TimeMaxSec, SpawnMode = [.. Modes], SptId = "gravity", Number = 0
            });
        }
        if (manageScavs) for (var i = 0; i < waves.Count; i++) waves[i].Number = i;

        // BotMax는 웨이브 밖 자동 스폰의 목표치라 건드리지 않는다(4.1 클라 전체 상한은 클라 설정 — 2-2에서 클라 플러그인으로).
        loc.BossLocationSpawn = bosses;
        if (manageScavs)
        {
            // 네이티브 CheckMinCounts는 종류별 최소 인원이 모자라면 다른 종류의 웨이브까지 늘립니다.
            // 저격을 끈 세관(원본 marksman 최소 2)에서 시작 assault 1명이 2명이 되는 것을 방지합니다.
            // 레이드 복제본만 바꾸고, 클라가 없거나 유지한 저격·다른 역할의 범위는 보존합니다.
            if (loc.MinMaxBots != null) loc.MinMaxBots = loc.MinMaxBots.Select(b => b.WildSpawnType == "assault"
                || !s.Scav.StartMarksman && b.WildSpawnType == "marksman" ? b with { Min = 0 } : b).ToList();
            loc.Waves = waves;
        }
        return otherKept;
    }

    /// <summary>
    /// 대원마다 난이도(PmcGroup.Escorts): 대원을 난이도별로 묶어 게임의 Supports 항목(역할·난이도 하나·인원)으로 만든다.
    /// 게임은 항목마다 BotCreationData 하나를 같은 spawnParams로 만들어 한 분대로 묶는다. 대원 난이도가 없으면(꺼짐·1인) null = 예전 BossEscortAmount 경로.
    /// </summary>
    internal static List<BossSupport>? PmcSupports(PmcGroup g, string side) =>
        g.Escorts is not { Length: > 0 } escorts ? null
        : escorts.GroupBy(d => d).Select(d => new BossSupport
        {
            BossEscortType = side, BossEscortAmount = d.Count().ToString(), BossEscortDifficulty = new ListOrT<string>([d.Key], null)
        }).ToList();

    /// <summary>보스 켜기·확률·맵 끄기. 설정에 없는 역할(팩션·이벤트·모드 보스)은 건드리지 않는다.</summary>
    private static readonly string[] Diffs = ["easy", "normal", "hard", "impossible"];

    /// <summary>
    /// 보스·특수 봇 항목을 웹 설정대로 고친다(0.3). 새 항목을 먼저 다 만든 뒤 한 번에 바꿔 넣는다(중간 예외 시 원본 유지).
    /// 보스: 확률(0.1), 호위 데려오기·호위 수·등장 시간·난이도·구역·추가 스폰. 특수 봇: 켜기·맵별 확률·무리 크기.
    /// 구역은 이 맵 보스 항목에 실제로 있는 이름만 남기고(웹 목업 id 등 모르는 이름은 버림), 다 버려지면 바닐라 구역.
    /// </summary>
    /// <param name="templates">보스 역할 → 다른 맵 DB 항목(MapCatalog.BossTemplates). 웹에서 원래 없던 맵을 켠 보스는 이걸 복제해 넣는다(0.4).</param>
    /// <summary>
    /// 2.0.9 #412: 저격 웨이브 인원. 게임은 레이드 설정의 봇 양으로 인원을 다시 셈해(AsOnline: 0.5 + 1.4 × (최대 - 최소) / 2, 버림)
    /// 최소와 최대가 같으면 늘 0명이 된다 → 시작 스캐브와 같은 표식에 인원을 적고 클라가 되돌린다. 클라가 없으면 0명이 안 되게 폭만 벌린다.
    /// 확률로 뽑힌 웨이브는 최소 1명, 한 구역에는 실제 저격 자리 수까지만(게임은 모자란 자리를 겹쳐 쓴다).
    /// </summary>
    internal static Wave SniperSlots(LocationBase loc, Wave w, SpecialSettings sn, bool chosen, bool hasClient)
    {
        if (!chosen && sn.Max == 0) return w; // 정한 것이 없으면 원래 게임 그대로
        int min = Math.Max(1, sn.Max > 0 ? sn.Min : w.SlotsMin), max = Math.Max(min, sn.Max > 0 ? sn.Max : w.SlotsMax);
        var zone = w.SpawnPoints ?? "";
        if (zone.Length > 0 && loc.SpawnPointParams is { } all && all.Any())
        {
            var spots = SniperSpots(all, zone);
            if (spots == 0) return w; // 맵 자료에 자리가 없는 구역(등대 꼭대기·세관 검문소 3): 게임도 못 세운다
            max = Math.Min(max, spots); min = Math.Min(min, max);
        }
        if (!hasClient) return w with { SlotsMin = Math.Min(min, max - 1), SlotsMax = max };
        return w with { SlotsMin = min, SlotsMax = max, SpawnPoints = Gravity.Shared.ScavWaveMark.Encode(min, max, zone) };
    }

    /// <summary>구역의 저격 자리 수. 3m 안에 붙은 지점은 한 자리로 센다(해안선 벙커는 1m 옆 두 지점).</summary>
    private static int SniperSpots(IEnumerable<SpawnPointParam> points, string zone)
    {
        var spots = new List<Vector3>();
        foreach (var p in points)
        {
            if (p.BotZoneName != zone || p.Categories?.Contains("Bot") != true) continue;
            var at = p.Position;
            if (!spots.Any(s => Math.Pow(s.X - at.X, 2) + Math.Pow(s.Y - at.Y, 2) + Math.Pow(s.Z - at.Z, 2) < 9)) spots.Add(at);
        }
        return spots.Count;
    }

    /// <summary>1.0.5: 이 맵에서 보스 등장 확률. 꺼짐·맵 꺼짐 = 0, 맵별 값 > 보스 공통(즈랴치 제외) > 보스 기본.</summary>
    internal static double BossChanceFor(GravityConfig cfg, string id, BossSettings b, string mapId)
    {
        if (!b.On || (b.Maps.TryGetValue(mapId, out var on) && !on)) return 0;
        if (b.MapChance != null && b.MapChance.TryGetValue(mapId, out var mc)) return mc;
        return cfg.BossCommonOn && !OwnMapOnly(id) ? cfg.BossCommonChance : b.Chance;
    }

    /// <param name="progress">1.1.0 보스 점증·점감 상태. 실제 레이드 시작 때만 넘긴다(그 판 출현을 미리 굴려 기록). null = 원래 확률 그대로(미리 보기).</param>
    public static void ApplyBosses(LocationBase loc, GravityConfig cfg, string mapId, int seed = 1, int raidSec = 0,
        IReadOnlyDictionary<string, BossLocationSpawn>? templates = null, WeeklyBoss.Pick? weekly = null, BossProgress? progress = null,
        bool goonsAway = false, bool hasClient = false)
    {
        var rolled = new HashSet<string>(StringComparer.Ordinal);
        var replaced = new HashSet<string>(StringComparer.Ordinal);
        var weeklyHere = weekly != null && weekly.Map == mapId;
        var rnd = new Random(seed ^ 0x5B055);
        var valid = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in loc.BossLocationSpawn)
            foreach (var z in (e.BossZone ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                valid.Add(z);
        // 2.0.0: 원래 항목이 없는 보스·특수 봇을 새로 넣을 구역 = 이 맵 보스형 항목(PMC·Gravity가 넣은 항목 빼고)의 구역 중 Boss 지점이 있는 곳.
        // SPT 5.0 자료는 바닐라 PMC 항목에도 구역이 있어(인터체인지 ZoneBearCamp·세관 ZoneWade·해안선 ZoneRailWays 등, Boss 지점 없음)
        // 다 모으면 보스가 PMC 출발 구역에서 오류 기록과 함께 나온다. 등대 Zone_Helicopter처럼 게임에 없는 이름도 여기서 빠진다.
        // 포보디르 무대도 뺀다. 즈랴치 항목 구역(등대 섬, 게임은 저격 구역)도 뺀다 — 5.0 등대는 보스 구역이 셋뿐이라 섬이 1/3로 뽑혔다(12-09 인게임).
        // 스폰 지점 자료가 없거나 남는 게 없으면 예전 목록(맵 모든 항목 구역).
        var bossPoints = MapCatalog.BossPointZones(loc);
        var auto = bossPoints == null ? valid.ToArray()
            : MapCatalog.Split(loc.BossLocationSpawn.Where(e => !MapCatalog.IsPmc(e) && e.SptId != "gravity"
                    && e.BossName?.Contains("Zryachiy", StringComparison.OrdinalIgnoreCase) != true
                    && e.BossName != SeasonBackport.BossRole).Select(e => e.BossZone))
                .Where(bossPoints.Contains).ToArray();
        if (auto.Length == 0) auto = MapCatalog.BossCapable(loc, valid.ToArray());
        var specialByRole = (cfg.Specials ?? new Dictionary<string, SpecialSettings>())
            .Where(kv => ConfigModel.SpecialRoles.ContainsKey(kv.Key))
            .ToDictionary(kv => ConfigModel.SpecialRoles[kv.Key], kv => kv.Value, StringComparer.OrdinalIgnoreCase);

        var extraRoles = new HashSet<string>((cfg.Specials ?? new Dictionary<string, SpecialSettings>()).Keys
            .Where(SpecialSettings.ExtraModel).Select(k => ConfigModel.SpecialRoles[k]), StringComparer.OrdinalIgnoreCase);
        var result = new List<BossLocationSpawn>(loc.BossLocationSpawn.Count);
        var extra = new List<BossLocationSpawn>();
        var keep = cfg.BossKeepRoles;
        foreach (var e in loc.BossLocationSpawn)
        {
            // 1.1.0 다른 모드가 이 판 보스를 맡음(세관 클래식 config/bosses.json): 그대로 둔다.
            if (keep.Count > 0 && e.BossName is { } kr && keep.Contains(kr)) { result.Add(e); continue; }
            // 2.0.0 SPT 5.0 굿즈 순환이 이 맵을 끈 차례(GoonRotation): 굿즈는 0% 그대로.
            if (goonsAway && e.BossName == "bossKnight") { result.Add(e with { BossChance = 0 }); continue; }
            if (e.BossName is { } role && BossRoleToId.TryGetValue(role, out var id) && cfg.Bosses.TryGetValue(id, out var b))
            {
                // 1.1.0 바닐라 보스 지우기: 원래 항목은 빼고, 아래 '원래 항목이 없는 보스' 단계에서 Gravity 항목을 새로 넣는다(즈랴치는 섬 전용이라 제외).
                if (b.NoVanilla && b.On && !OwnMapOnly(id) && templates != null && templates.ContainsKey(role)) { replaced.Add(id); continue; }
                // 1.1.0 SVM 보스 확률 담당: 보스를 켠 맵이면 맵에 들어 있는 확률(SVM이 먼저 바꾼 값)을 그대로.
                var chance = cfg.SvmBossKeep && b.On && (!b.Maps.TryGetValue(mapId, out var mon) || mon) ? e.BossChance ?? 0 : BossChanceFor(cfg, id, b, mapId);
                var isWeekly = weeklyHere && role == weekly!.Role;
                // 1.0.6 주간 보스: SPT가 표시한 첫 항목만. 켜짐 = 100%(보스·맵을 끈 경우는 0 그대로), 꺼짐 = Gravity 확률 + 해골 끔.
                if (isWeekly) weeklyHere = false;
                if (isWeekly && cfg.WeeklyBoss && chance > 0) chance = 100;
                else if (progress != null && cfg.BossProg.On && chance > 0 && rolled.Add(id)) chance = Progress(progress, cfg.BossProg, id, mapId, chance, rnd);
                var n = Detail(e with { BossChance = chance }, b);
                if (isWeekly && !cfg.WeeklyBoss) n = n with { ShowOnTarkovMap = false, ShowOnTarkovMapPvE = false };
                result.Add(n);
                if (b.Extra && chance > 0 && id != SeasonBackport.BossId) extra.Add(n with { SptId = "gravity" });
                continue;
            }
            // 포보디르 경비: 시작 때 서 있는 부하 무리만. 사건으로 나오는 무리는 트리거 카드(ApplyTriggers)가 정한다.
            if (e.BossName == SeasonBackport.GuardRole && string.IsNullOrEmpty(e.TriggerName) && cfg.Bosses.TryGetValue(SeasonBackport.BossId, out var pov) && !pov.Guards)
            {
                result.Add(e with { BossChance = 0 });
                continue;
            }
            if (e.BossName is { } sr && specialByRole.TryGetValue(sr, out var sp))
            {
                if (extraRoles.Contains(sr))
                {
                    // 레이더·로그: 원래 항목(이벤트 포함)은 확률·인원·트리거 그대로. 끄거나 "원래 스폰 유지"를 끄면 그 항목만 0%.
                    // 시각 창은 트리거 없는(판 시작·시각) 항목에만. 레버·탈출구 같은 이벤트 항목은 그대로.
                    var o = !sp.On || !sp.KeepOn(mapId) ? e with { BossChance = 0 } : e;
                    if (sp.On && sp.TTo > 0 && string.IsNullOrEmpty(o.TriggerName)) o = o with { Time = SpecialTime(sp.TFrom, sp.TTo, rnd, raidSec, o.Time ?? -1) };
                    result.Add(o);
                    continue;
                }
                var n = e;
                if (!sp.On) n = n with { BossChance = 0 };
                else
                {
                    if (sp.Chance.TryGetValue(mapId, out var c)) n = n with { BossChance = c };
                    if (sp.Max > 0) n = n with { BossEscortAmount = Range(Math.Max(0, sp.Min - 1), Math.Max(0, sp.Max - 1)) };
                    if (sp.TTo > 0 && string.IsNullOrEmpty(n.TriggerName)) n = n with { Time = SpecialTime(sp.TFrom, sp.TTo, rnd, raidSec, n.Time ?? -1) };
                }
                result.Add(n);
                continue;
            }
            result.Add(e);
        }
        foreach (var (sr, sp) in specialByRole)
            if (extraRoles.Contains(sr) && sp.On && sp.VanillaMax > 0) CapVanillaGroups(result, sr, sp.VanillaMax, rnd);
        // 0.4: 웹에서 이 맵을 켰는데 바닐라 항목이 없는 보스는 다른 맵 항목을 본보기로 새로 넣는다(즈랴치는 등대 섬 전용이라 제외).
        if (templates != null)
            foreach (var (role, id) in BossRoleToId)
            {
                if (OwnMapOnly(id) || keep.Contains(role) || (goonsAway && role == "bossKnight") || !cfg.Bosses.TryGetValue(id, out var b) || !b.On) continue;
                if ((!b.Maps.TryGetValue(mapId, out var on) || !on) && !replaced.Contains(id)) continue;
                if (result.Any(x => string.Equals(x.BossName, role, StringComparison.OrdinalIgnoreCase))) continue;
                if (!templates.TryGetValue(role, out var tpl)) continue;
                var chance = BossChanceFor(cfg, id, b, mapId);
                if (chance <= 0) continue;
                if (progress != null && cfg.BossProg.On && rolled.Add(id)) { chance = Progress(progress, cfg.BossProg, id, mapId, chance, rnd); if (chance <= 0) continue; }
                var zones = auto.Where(z => !z.StartsWith("ZoneSniper", StringComparison.OrdinalIgnoreCase)).ToArray();
                var n = Detail(tpl with { BossChance = chance, BossZone = string.Join(",", zones.Length > 0 ? zones : auto), TriggerId = "", TriggerName = "", SptId = "gravity" }, b);
                result.Add(n);
                if (b.Extra) result.Add(n with { });
            }
        result.AddRange(extra);
        // 1.0.6 #39: 원래 무리가 없는 맵에 켠 특수 봇은 다른 맵 항목을 본보기로 넣는다(구역 = 이 맵 보스 구역, 저격 구역 제외).
        var newZones = auto.Where(z => !z.StartsWith("ZoneSniper", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (newZones.Length == 0) newZones = auto;
        if (templates != null)
            foreach (var (sr, sp) in specialByRole)
            {
                if (extraRoles.Contains(sr) || keep.Contains(sr) || !sp.On || !sp.Chance.TryGetValue(mapId, out var c) || c <= 0) continue;
                if (result.Any(x => string.Equals(x.BossName, sr, StringComparison.OrdinalIgnoreCase))) continue;
                if (!templates.TryGetValue(sr, out var tpl)) continue;
                var n = tpl with
                {
                    BossChance = c, BossZone = string.Join(",", newZones), TriggerId = "", TriggerName = "", Delay = 0,
                    Time = SpecialTime(sp.TFrom, sp.TTo, rnd, raidSec, tpl.Time ?? -1), IgnoreMaxBots = false, ForceSpawn = false, SptId = "gravity"
                };
                if (sp.Max > 0) n = n with { BossEscortAmount = Range(Math.Max(0, sp.Min - 1), Math.Max(0, sp.Max - 1)) };
                result.Add(n);
            }
        AddExtraSpecials(loc.BossLocationSpawn, result, cfg, mapId, rnd, raidSec, templates, newZones, bossPoints);
        loc.BossLocationSpawn = result;

        // 0.4: 저격 스캐브(바닐라 marksman 웨이브). 끄면 지우고, 맵 확률이 있으면 웨이브마다 그 확률로 남기며, 인원 칸이 있으면 바꾼다.
        if (cfg.Specials != null && cfg.Specials.TryGetValue("snipers", out var sn) && loc.Waves != null)
        {
            var waves = new List<Wave>(loc.Waves.Count);
            foreach (var w in loc.Waves)
            {
                if (w.WildSpawnType != WildSpawnType.marksman) { waves.Add(w); continue; }
                if (!sn.On) continue;
                var chosen = sn.Chance.TryGetValue(mapId, out var sc);
                if (chosen && rnd.NextDouble() * 100 >= sc) continue;
                var nw = SniperSlots(loc, w, sn, chosen, hasClient);
                if (sn.TTo > 0)
                {
                    int lo = (int)Math.Round(sn.TFrom * 60), hi = (int)Math.Round(sn.TTo * 60);
                    if (raidSec > 0) { lo = (int)Math.Min(lo, raidSec * 0.9); hi = (int)Math.Min(hi, raidSec * 0.9); }
                    nw = nw with { TimeMin = lo, TimeMax = Math.Max(lo, hi) };
                }
                waves.Add(nw);
            }
            loc.Waves = waves;
        }

        BossLocationSpawn Detail(BossLocationSpawn e, BossSettings b)
        {
            // 포보디르는 부하 수만 바꾼다. 난이도는 보통밖에 없고, 시각·구역은 보스전 무대에 맞춰져 있으며, 환영은 보스전의 일부다.
            if (e.BossName == SeasonBackport.BossRole)
                return !b.Followers ? Escorts.ResizeExcept(e, 0, SeasonBackport.PhantomRole)
                    : b.EscMax > 0 ? Escorts.ResizeExcept(e, rnd.Next(b.EscMin, b.EscMax + 1), SeasonBackport.PhantomRole) : e;
            var n = e;
            // 글루하르·카반·콜론타이는 호위가 Supports 목록이라 호위 수 칸만 바꾸면 아무 일도 없다(Escorts). 나이트의 목록은 빅 파이프·버드아이(구성원)라 아래에서 따로.
            bool listed = Escorts.Has(n), knight = string.Equals(e.BossName, "bossKnight", StringComparison.OrdinalIgnoreCase);
            if (listed && !knight)
            {
                if (!b.Followers) n = Escorts.Resize(n, 0);
                else if (b.EscMax > 0) n = Escorts.Resize(n, rnd.Next(b.EscMin, b.EscMax + 1));
            }
            else if (!b.Followers) n = n with { BossEscortAmount = "0" };
            else if (b.EscMax > 0) n = n with { BossEscortAmount = Range(b.EscMin, b.EscMax) };
            // 1.1.6 #106: 군즈 빅 파이프·버드아이는 호위(BossEscortAmount, 로그)가 아니라 Supports 항목이다 → 구성원 스위치로 1/0.
            if (string.Equals(e.BossName, "bossKnight", StringComparison.OrdinalIgnoreCase) && n.Supports is { } sup && sup.Any() && (!b.BigPipe || !b.BirdEye))
                n = n with { Supports = sup.Select(s => (s.BossEscortType ?? "").ToLowerInvariant() switch
                {
                    "followerbigpipe" => new BossSupport { BossEscortType = s.BossEscortType!, BossEscortDifficulty = s.BossEscortDifficulty!, BossEscortAmount = b.BigPipe ? s.BossEscortAmount : "0" },
                    "followerbirdeye" => new BossSupport { BossEscortType = s.BossEscortType!, BossEscortDifficulty = s.BossEscortDifficulty!, BossEscortAmount = b.BirdEye ? s.BossEscortAmount : "0" },
                    _ => s
                }).ToList() };
            // 나이트와 같이 오는 로그(exUsec): 게임은 목록(구성원)이 있으면 호위 수 칸의 로그를 만들지 않는다 → 목록에 더한다.
            if (listed && knight && b.Followers && b.EscMax > 0 && rnd.Next(b.EscMin, b.EscMax + 1) is > 0 and var rogues)
                n = n with { BossEscortAmount = "0", Supports = [.. n.Supports!, new BossSupport { BossEscortType = string.IsNullOrEmpty(e.BossEscortType) ? "exUsec" : e.BossEscortType,
                    BossEscortAmount = rogues.ToString(), BossEscortDifficulty = new ListOrT<string>(["normal"], null) }] };
            if (b.TTo > 0)
            {
                var t = (b.TFrom + rnd.NextDouble() * (b.TTo - b.TFrom)) * 60;
                if (raidSec > 0) t = Math.Min(t, raidSec * 0.9);
                n = n with { Time = Math.Max(1, Math.Round(t)) };
            }
            if (b.Diff is { Length: > 0 })
            {
                var d = b.Diff == "random" ? Diffs[rnd.Next(Diffs.Length)] : b.Diff == "dist" ? cfg.BossDiff.Pick(rnd) : b.Diff;
                n = Escorts.Difficulty(n with { BossDifficulty = d, BossEscortDifficulty = d }, d);
            }
            if (b.Zones != null && b.Zones.TryGetValue(mapId, out var zs))
            {
                var keep = zs.Where(valid.Contains).Distinct().ToArray();
                if (keep.Length > 0) n = n with { BossZone = string.Join(",", keep) };
            }
            return n;
        }
    }

    /// <summary>1.1.0 점증·점감: 이번 판 확률로 미리 굴려 나옴(100)/안 나옴(0)을 정하고 결과를 기록한다.</summary>
    internal static double Progress(BossProgress progress, BossProgSettings p, string id, string mapId, double baseChance, Random rnd)
    {
        var key = BossProgress.Key(id, mapId);
        var eff = progress.Effective(p, key, baseChance);
        bool spawn = rnd.NextDouble() * 100 < eff;
        progress.Record(p, key, spawn);
        return spawn ? 100 : 0;
    }

    /// <summary>바닐라 호위 수 형식: 가능한 수를 쉼표로(클라가 하나를 고름). 예: 2~4 → "2,3,4".</summary>
    /// <summary>
    /// 1.0.6 트리거 스폰 조절(레버·스위치·탈출구·게임 이벤트). 보스·특수 봇·팩션 처리가 끝난 뒤 마지막에 부른다.
    /// 규칙(맵 → "트리거id|원래 역할")이 있는 트리거 항목의 확률·호위 인원·(플레이어 조작 트리거의 레이더만) 역할을 바꾼다.
    /// 트리거·구역·Time은 그대로 둔다(Delay는 규칙에 값이 있을 때만). 이미 0%인 항목(원래 스폰 유지 끔·보스 끔)은 0%로 둔다.
    /// 역할 바꾸기는 RolePct 확률로 무리마다 굴린다(100 = 늘 바꿈, 1.0.6 처음과 같음).
    /// 파르티잔처럼 보스 설정이 확률을 정하는 역할(BossRoleToId)과 Gravity가 바꿔 넣은 항목(BlackDiv 게이트 등)은 건드리지 않는다.
    /// </summary>
    /// <returns>바꾼 항목 수(로그용).</returns>
    public static int ApplyTriggers(LocationBase loc, GravityConfig cfg, string mapId, bool blackDivInstalled, Random? rnd = null)
    {
        if (cfg.Triggers == null || !cfg.Triggers.TryGetValue(mapId, out var rules) || loc.BossLocationSpawn == null) return 0;
        var changed = 0;
        var list = loc.BossLocationSpawn.ToList();
        for (var i = 0; i < list.Count; i++)
        {
            var e = list[i];
            if (string.IsNullOrEmpty(e.TriggerName) || string.IsNullOrEmpty(e.TriggerId) || e.BossName is not { Length: > 0 } role) continue;
            if (e.SptId == "gravity" || BossRoleToId.ContainsKey(role)) continue;
            if (!rules.TryGetValue($"{e.TriggerId}|{role}", out var rule)) continue;
            var n = e;
            if ((e.BossChance ?? 0) > 0 && rule.Chance is { } c) n = n with { BossChance = c };
            if (rule.Max > 0) n = n with { BossEscortAmount = Range(Math.Max(0, rule.Min - 1), Math.Max(0, rule.Max - 1)) };
            if (rule.Delay is { } d) n = n with { Delay = d };
            if (rule.Mix != null)
            {
                // 1.2.0: 비중대로 무리마다 하나를 고른다(바꿀 수 없는 역할 — 블랙 디비전 미설치 등 — 은 빼고 나머지 비중으로).
                var pick = PickMixRole(rule.Mix, e, role, blackDivInstalled, rnd ?? Random.Shared);
                if (pick != null && !string.Equals(pick, role, StringComparison.OrdinalIgnoreCase))
                {
                    var actual = BlackDivSwapRole(pick, blackDivInstalled);
                    n = n with { BossName = actual, BossEscortType = actual };
                }
            }
            else if (rule.Role.Length > 0 && !string.Equals(rule.Role, role, StringComparison.OrdinalIgnoreCase)
                && CanSwapRole(e, role, rule.Role, blackDivInstalled)
                && (rule.RolePct >= 100 || (rule.RolePct > 0 && (rnd ?? Random.Shared).NextDouble() * 100 < rule.RolePct)))
            {
                var actual = BlackDivSwapRole(rule.Role, blackDivInstalled);
                n = n with { BossName = actual, BossEscortType = actual };
            }
            if (n == e) continue;
            list[i] = n;
            changed++;
        }
        if (changed > 0) loc.BossLocationSpawn = list;
        return changed;
    }

    /// <summary>1.2.0 레버 무리 비중에서 하나 고르기. 원래 역할(from)은 늘 후보, 바꿀 수 없는 역할은 뺀다. 후보 비중 합이 0이면 null(원래대로).</summary>
    internal static string? PickMixRole(IReadOnlyDictionary<string, double> mix, BossLocationSpawn e, string from, bool blackDivInstalled, Random rnd)
    {
        var cand = mix.Where(kv => kv.Value > 0 && (string.Equals(kv.Key, from, StringComparison.OrdinalIgnoreCase) || CanSwapRole(e, from, kv.Key, blackDivInstalled)))
            .ToList();
        var sum = cand.Sum(kv => kv.Value);
        if (sum <= 0) return null;
        var x = rnd.NextDouble() * sum;
        foreach (var (k, w) in cand)
        {
            if (x < w) return k;
            x -= w;
        }
        return cand[^1].Key;
    }

    /// <summary>게임 기본 블랙 디비전(레이더형) 역할. BlackDiv 모드가 없을 때 레버 무리를 이것으로 바꾼다.</summary>
    internal const string NativeBlackDiv = "pmcBotBlackDiv";

    /// <summary>
    /// 역할 바꾸기는 플레이어 조작 트리거(interactObject)의 레이더만. 블랙 디비전은 늘 고를 수 있다 —
    /// BlackDiv 모드가 있으면 모드 역할(blackDivAssault), 없으면 게임 기본 역할(pmcBotBlackDiv)로 바뀐다(BlackDivSwapRole).
    /// </summary>
    internal static bool CanSwapRole(BossLocationSpawn e, string from, string to, bool blackDivInstalled) =>
        string.Equals(e.TriggerName, "interactObject", StringComparison.OrdinalIgnoreCase)
        && string.Equals(from, "pmcBot", StringComparison.OrdinalIgnoreCase)
        && to is "exUsec" or "pmcBot" or "blackDivAssault";

    /// <summary>설정의 "블랙 디비전"(blackDivAssault) → 실제로 넣을 역할. 모드가 없으면 게임 기본 pmcBotBlackDiv.</summary>
    internal static string BlackDivSwapRole(string role, bool blackDivInstalled) =>
        role == "blackDivAssault" && !blackDivInstalled ? NativeBlackDiv : role;

    /// <summary>특수 봇 시각 창(분) → 게임 Time(초). 끝이 0이면 원래대로(-1 = 판 시작).</summary>
    internal static double SpecialTime(double from, double to, Random rnd, double raidSec, double original = -1)
    {
        if (to <= 0) return original;
        var t = (from + rnd.NextDouble() * Math.Max(0, to - from)) * 60;
        if (raidSec > 0) t = Math.Min(t, raidSec * 0.9);
        return Math.Max(1, Math.Round(t));
    }

    /// <summary>
    /// 레이더·로그 "추가 스폰"(ABPS식, 사용자 결정 11-10): 원래 항목과 별개로 한 무리를 이 맵 확률로 더 넣는다.
    /// 본보기·구역은 이 맵의 원래 항목(이벤트 항목 포함)에서 가져온다. 원래 항목이 없는 맵(1.0.6 #39)은 다른 맵의
    /// 트리거 없는 항목(templates)을 본보기로, 구역은 이 맵 보스 구역(newZones)으로 넣는다.
    /// 추가분은 맵 상한을 지킨다(IgnoreMaxBots=false). 트리거는 비운다(타이머 웨이브).
    /// </summary>
    /// <summary>
    /// 2.0.0 원래 항목에 구역이 없을 때 쓰는 특수 봇 본거지 구역. 등대 로그 = 4.1 원본 정수장 구역 중 5.0 게임에 남은 것
    /// (지붕 Zone_Roof* 3개는 5.0 게임·자료 모두에서 없어짐 — 게임은 없는 이름을 뽑으면 맵 아무 보스 구역에서 낸다).
    /// 쓸 때 그 판 맵 자료의 Boss 지점 구역으로 한 번 더 거른다(HomeFor).
    /// </summary>
    internal static readonly IReadOnlyDictionary<(string Map, string Role), string[]> HomeZones = new Dictionary<(string, string), string[]>
    {
        [("lighthouse", "exUsec")] = ["Zone_Blockpost", "Zone_TreatmentRocks", "Zone_TreatmentBeach", "Zone_TreatmentContainers"]
    };

    /// <summary>본거지 구역 중 Boss 지점이 있는 것. 지점 자료가 없으면(null) 그대로, 다 빠지면 null(호출 쪽이 맵 보스 구역을 쓴다).</summary>
    internal static string[]? HomeFor(string mapId, string role, ISet<string>? bossPoints)
    {
        if (!HomeZones.TryGetValue((mapId, role), out var h)) return null;
        if (bossPoints == null) return h;
        var keep = h.Where(bossPoints.Contains).ToArray();
        return keep.Length > 0 ? keep : null;
    }

    internal static void AddExtraSpecials(IReadOnlyList<BossLocationSpawn> original, List<BossLocationSpawn> result, GravityConfig cfg, string mapId,
        Random? random = null, double raidSec = 0, IReadOnlyDictionary<string, BossLocationSpawn>? templates = null, string[]? newZones = null,
        ISet<string>? bossPoints = null)
    {
        var rnd = random ?? new Random(1);
        if (cfg.Specials == null) return;
        foreach (var (id, sp) in cfg.Specials)
        {
            if (!SpecialSettings.ExtraModel(id) || !sp.On || sp.Extra == null || sp.ExtraMax <= 0) continue;
            if (!sp.Extra.TryGetValue(mapId, out var chance) || chance <= 0) continue;
            var role = ConfigModel.SpecialRoles[id];
            var own = original.Where(e => string.Equals(e.BossName, role, StringComparison.OrdinalIgnoreCase) && e.SptId != "gravity").ToList();
            BossLocationSpawn tpl;
            string[] zones;
            if (own.Count > 0)
            {
                tpl = own.FirstOrDefault(e => string.IsNullOrEmpty(e.TriggerName)) ?? own[0];
                zones = own.SelectMany(e => (e.BossZone ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                    .Distinct(StringComparer.Ordinal).ToArray();
                // 2.0.0: 원래 항목에 구역이 없으면(SPT 5.0 등대 로그 = 0%·구역 없음) 그 역할 본거지 구역, 없으면 이 맵 보스 구역.
                if (zones.Length == 0) zones = HomeFor(mapId, role, bossPoints) ?? newZones ?? [];
            }
            else if (templates != null && templates.TryGetValue(role, out var t)) { tpl = t; zones = newZones ?? []; }
            else continue;
            // 1.0.6: 무리 수만큼. 첫 무리 TriggerId는 1.0.5와 같고(클라·상한 표가 접두사로 알아봄), 둘째부터 ":2" 같은 번호를 붙인다.
            var count = Math.Clamp(sp.ExtraCount, 1, 6);
            for (var k = 0; k < count; k++)
            {
                var time = sp.ExtraCurve == null ? SpecialTime(sp.XFrom, sp.XTo, rnd, raidSec) : CurveTime(sp.XFrom, sp.XTo, sp.ExtraCurve, rnd, raidSec);
                var mark = Gravity.Shared.WaveMark.ExtraSpecial(mapId, role) + (k == 0 ? "" : ":" + (k + 1));
                result.Add(tpl with
                {
                    BossChance = chance, BossZone = string.Join(",", zones),
                    BossEscortAmount = sp.ExtraSquad is { } w ? SquadEscorts(w)
                        : Range(Math.Max(0, sp.ExtraMin - 1), Math.Max(0, Math.Max(sp.ExtraMin, sp.ExtraMax) - 1)),
                    TriggerId = mark, TriggerName = "", Time = time, Delay = 0, IgnoreMaxBots = false, ForceSpawn = false, SptId = "gravity"
                });
            }
        }
    }

    /// <summary>시각 창(분)을 3등분해 가중치(초반·중반·후반)로 한 칸을 고르고 그 안에서 고르게. 창 끝이 0이면 판 시작(-1).</summary>
    internal static double CurveTime(double from, double to, double[] curve, Random rnd, double raidSec)
    {
        if (to <= 0) return -1;
        var lo = Math.Max(0, from);
        var span = Math.Max(0, to - lo);
        var w = curve.Length >= 3 ? curve.Take(3).Select(x => Math.Max(0, x)).ToArray() : [1, 1, 1];
        var total = w.Sum();
        var part = 0;
        if (total > 0)
        {
            var x = rnd.NextDouble() * total;
            while (part < 2 && (x -= w[part]) >= 0) part++;
        }
        else part = rnd.Next(3);
        var t = (lo + span * (part + rnd.NextDouble()) / 3) * 60;
        if (raidSec > 0) t = Math.Min(t, raidSec * 0.9);
        return Math.Max(1, Math.Round(t));
    }

    /// <summary>무리 크기 비율(1~n명) → 바닐라 호위 수 목록(값이 여러 번 나오면 그만큼 잘 뽑힘). 최대 20칸.</summary>
    internal static string SquadEscorts(double[] weights)
    {
        var total = weights.Sum();
        if (total <= 0) return "0";
        var slots = new List<int>();
        for (var i = 0; i < weights.Length; i++)
        {
            var n = (int)Math.Round(weights[i] / total * 20);
            if (weights[i] > 0 && n == 0) n = 1;
            for (var j = 0; j < n; j++) slots.Add(i);
        }
        return string.Join(",", slots.Take(20));
    }

    /// <summary>
    /// 레이더·로그 원래 항목(트리거 없는 것)의 한 판 총인원을 max로 자른다(1.0.1). 서버에서 확률을 미리 굴려 나올 무리는 100%,
    /// 안 나올 무리는 0%로 정하고, 인원(우두머리 1 + 호위)이 넘치면 마지막 무리 호위를 줄이거나 뺀다. 순서는 섞어서 앞 항목만 유리하지 않게.
    /// 레버·탈출구 같은 이벤트 항목은 플레이어가 일으키는 것이라 세지 않고 그대로 둔다.
    /// </summary>
    internal static void CapVanillaGroups(List<BossLocationSpawn> list, string role, int max, Random rnd)
    {
        var idx = Enumerable.Range(0, list.Count).Where(i => string.Equals(list[i].BossName, role, StringComparison.OrdinalIgnoreCase)
            && string.IsNullOrEmpty(list[i].TriggerName) && (list[i].BossChance ?? 0) > 0 && list[i].SptId != "gravity").OrderBy(_ => rnd.Next()).ToList();
        int total = 0;
        foreach (var i in idx)
        {
            var e = list[i];
            if (rnd.NextDouble() * 100 >= (e.BossChance ?? 0) || total >= max) { list[i] = e with { BossChance = 0 }; continue; }
            var opts = (e.BossEscortAmount ?? "0").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(x => int.TryParse(x, out var n) ? Math.Max(0, n) : 0).DefaultIfEmpty(0).ToArray();
            int escorts = Math.Min(opts[rnd.Next(opts.Length)], max - total - 1);
            total += 1 + escorts;
            list[i] = e with { BossChance = 100, BossEscortAmount = escorts.ToString() };
        }
    }

    internal static string Range(int min, int max) =>
        string.Join(",", Enumerable.Range(min, Math.Max(0, max - min) + 1));

    /// <summary>
    /// PMC 분대 하나의 BossZone. 쉼표 목록은 쓰지 않는다: 클라는 목록에서 구역 하나를 무작위로 골라 레이드 끝까지
    /// 그 구역만 재시도한다(kb 2.62).
    /// - 구역을 다 켰으면(다 껐으면 다 켠 것으로 봄) "" = 클라가 자기 PMC 구역(HasPmcBotSpawns) 전부를 섞어 차례로 시도
    ///   (11-09 세관 확인 판 18/18). 클라에 PMC 구역이 없는 맵(공장: BotZone 지점이 전부 일반 Bot)은 대기열에 쌓이지 않고 바로 버려진다
    ///   — 이름을 직접 넣으면 같은 구역을 3초마다 영원히 재시도하므로 그보다 낫다(11-09 공장 시험). 그런 맵의 PMC는 0.2 클라 플러그인 몫.
    /// - 일부만 켰으면 켠 구역 이름 하나씩을 분대 순서대로 돌려 준다(all은 BotPmc 지점이 있는 구역 목록, MapCatalog).
    /// </summary>
    /// <param name="named">구역을 다 켰어도 이름을 적는다: End of the Line은 매복 자리도 게임이 PMC 구역으로 보므로, 그 자리를 거르는 클라 플러그인이 없으면 비워 둘 수 없다.</param>
    internal static string PmcZoneFor(string[] all, MapSettings ms, int groupIndex, bool named = false)
    {
        var on = all.Where(z => !ms.Zones.TryGetValue(z, out var v) || v).ToArray();
        if (named && all.Length > 0) return (on.Length > 0 ? on : all) is var use ? use[groupIndex % use.Length] : "";
        if (on.Length == 0 || on.Length == all.Length) return "";
        return on[groupIndex % on.Length];
    }

    /// <summary>맵 구역 중 웹에서 끈 것을 뺀다. 다 꺼지면 전부 쓴다.</summary>
    internal static string Zones(string[] all, MapSettings ms)
    {
        var on = all.Where(z => !ms.Zones.TryGetValue(z, out var v) || v).ToArray();
        return string.Join(",", on.Length > 0 ? on : all);
    }
}
