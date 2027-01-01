using Gravity.Core;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;

namespace Gravity.Spawn;

/// <summary>
/// 블랙아웃 랩 (연구소)(lab.dark.*). 처음 값 = 게임 블랙아웃판(laboratory_dark) 원래 값: 블랙 디비전 5무리(시작 3)·100%·2~3명, 웨지 100%·호위 3.
/// Chance = 랩 (연구소) 판이 블랙아웃판이 될 확률(%). On 끔 또는 0 = 블랙아웃판 안 나옴(게임 원래대로).
/// </summary>
public sealed record DarkLabSettings(bool On = true, double Chance = 25, int Groups = 5, int Start = 3, double GroupChance = 100,
    int Min = 2, int Max = 3, double WedgeChance = 100, int Guards = 3)
{
    /// <summary>2.0.0(#166) 도중 블랙 디비전 무리 시각 창·비중(To 0 = 판 길이를 고르게 나눔, 구역은 쓰지 않음).</summary>
    public Gravity.Core.EventBotTime Bd { get; init; } = Gravity.Core.EventBotTime.None;
    /// <summary>2.0.0(#166) 웨지 시각 창(To 0 = 원래 시각).</summary>
    public Gravity.Core.EventBotTime WedgeT { get; init; } = Gravity.Core.EventBotTime.None;
}

/// <summary>
/// 랩 (연구소) → 블랙아웃 랩 바꾸기. 일반 랩의 HighLevelLocationId가 laboratory_dark라서(GZ 고레벨판과 같은 장치, kb 11.26)
/// 클라는 랩 (연구소)을 고를 때 레벨이 랩 RequiredPlayerLevelMax를 넘으면 블랙아웃판으로 들어간다. 원래 값(99·100)이면 SPT에선 안 나온다.
/// 클라가 레이드가 끝날 때마다 맵 목록을 다시 받으므로, 목록을 만들기 전에 두 칸을 바꾼다. 주사위 눈은 MapRolls가 랩 판이 시작될 때까지 들고 있는다.
/// </summary>
public static class DarkLabGate
{
    private static int? _labMax, _darkMin;
    private static string? _labHigh;
    private static readonly object Lock = new();

    /// <summary>
    /// 블랙아웃 랩이 지도에 따로 있는지(Classic Maps blackoutLabs = true: 랩의 연결 칸을 비우고 블랙아웃판을 직접 고르게 함).
    /// 이때 랩 최대 레벨을 0으로 내리면 이어질 맵이 없어 랩에 못 들어가므로 굴리지 않는다.
    /// </summary>
    public static bool OwnTile { get { lock (Lock) return _labHigh is { } h && h != DarkLabRaid.MapId; } }

    /// <summary>이번 목록의 블랙아웃 여부. 두 맵 자료 중 하나라도 없으면 아무것도 안 하고 null.</summary>
    public static bool? Roll(LocationBase? lab, LocationBase? dark, DarkLabSettings s, Random rnd) => Roll(lab, dark, s, rnd.NextDouble());

    /// <param name="dice">0 이상 1 미만의 눈. 확률보다 작으면 블랙아웃판.</param>
    public static bool? Roll(LocationBase? lab, LocationBase? dark, DarkLabSettings s, double dice)
    {
        if (lab == null || dark == null) return null;
        lock (Lock)
        {
            _labMax ??= lab.RequiredPlayerLevelMax;
            _darkMin ??= dark.RequiredPlayerLevelMin;
            _labHigh ??= lab.HighLevelLocationId; // 처음 본 값(좀비 랩이 나중에 잠깐 바꾼다)
            var on = !OwnTile && s.On && s.Chance > 0 && dice * 100 < s.Chance;
            lab.RequiredPlayerLevelMax = on ? 0 : _labMax.Value;
            dark.RequiredPlayerLevelMin = on ? 0 : _darkMin.Value;
            return on;
        }
    }

    /// <summary>시험용: 기억한 원래 값을 지운다.</summary>
    internal static void Forget() { lock (Lock) { _labMax = null; _darkMin = null; _labHigh = null; } }
}

/// <summary>블랙아웃판 레이드 복제본의 블랙 디비전(pmcBotBlackDiv)·웨지(bossWedgeLab) 항목만 설정대로 고친다. 나머지 봇은 평소 랩 설정이 맡는다(GravityRuntime.PlanBlackoutAsLab).</summary>
public static class DarkLabRaid
{
    public const string MapId = "laboratory_dark", BlackDiv = "pmcBotBlackDiv", Wedge = "bossWedgeLab";
    private static readonly string[] FallbackZones = ["BotZoneFloor1", "BotZoneFloor2"];

    /// <param name="raidSec">레이드 길이(초). 도중 무리는 이 길이를 (도중 수 + 1)로 나눈 시각마다.</param>
    /// <returns>로그 한 줄.</returns>
    public static string Apply(LocationBase loc, DarkLabSettings s, int raidSec, int seed = 1)
    {
        var rnd = new Random(seed ^ 0xDA4C);
        var list = loc.BossLocationSpawn ??= [];
        var orig = list.Where(IsBlackDiv).ToList();
        var zones = orig.Select(e => e.BossZone).Where(z => !string.IsNullOrEmpty(z)).Distinct().ToArray();
        if (zones.Length == 0) zones = FallbackZones;
        // #166 타임라인 블랙아웃 보기에서 고른 구역(관리 페이지는 원래 맵 id "laboratory"로 저장). 이 맵 지점에 없는 구역은 빠지고, 다 빠지면 원래 구역.
        if (Gravity.Events.EventRaid.PickZones(loc, s.Bd, "laboratory") is { } bdPick) zones = bdPick.Split(',');
        var wedgePick = Gravity.Events.EventRaid.PickZones(loc, s.WedgeT, "laboratory");
        list.RemoveAll(IsBlackDiv);

        var groups = Math.Clamp(s.Groups, 0, 10);
        var start = Math.Min(Math.Clamp(s.Start, 0, 10), groups);
        var mid = groups - start;
        var min = Math.Clamp(s.Min, 1, 6);
        var max = Math.Clamp(Math.Max(s.Max, min), 1, 6);
        var escorts = RaidSpawnApplier.Range(min - 1, max - 1);
        var midTimes = new List<double>();
        for (var i = 0; i < groups; i++)
        {
            var time = i < start ? -1
                : s.Bd.To > 0 ? RaidSpawnApplier.CurveTime(s.Bd.From, s.Bd.To, s.Bd.Curve ?? [1, 1, 1], rnd, raidSec)
                : Math.Round(raidSec * (double)(i - start + 1) / (mid + 1));
            if (time >= 0) midTimes.Add(time);
            var zone = zones[i % zones.Length];
            var baseEntry = orig.Count > 0 ? orig[i % orig.Count] : null;
            list.Add(baseEntry != null
                ? baseEntry with { BossChance = Math.Clamp(s.GroupChance, 0, 100), BossEscortAmount = escorts, BossZone = zone, Time = time, SptId = "gravity" }
                : new BossLocationSpawn
                {
                    BossName = BlackDiv, BossEscortType = BlackDiv, BossChance = Math.Clamp(s.GroupChance, 0, 100), BossEscortAmount = escorts,
                    BossDifficulty = "normal", BossEscortDifficulty = "normal", BossZone = zone, Time = time,
                    IsBossPlayer = false, IsRandomTimeSpawn = false, ForceSpawn = false, IgnoreMaxBots = true,
                    TriggerId = "", TriggerName = "", Delay = 0, Supports = [], SpawnMode = ["regular", "pve"], SptId = "gravity"
                });
        }

        var wedgeChance = Math.Clamp(s.WedgeChance, 0, 100);
        var guards = Math.Clamp(s.Guards, 0, 6);
        string wedgeNote;
        if (wedgeChance <= 0)
        {
            list.RemoveAll(IsWedge);
            wedgeNote = L.T("웨지 없음", "no Wedge");
        }
        else
        {
            for (var i = 0; i < list.Count; i++)
                if (IsWedge(list[i]))
                    list[i] = list[i] with
                    {
                        BossChance = wedgeChance, BossEscortAmount = guards.ToString(), SptId = "gravity", BossZone = wedgePick ?? list[i].BossZone,
                        Time = s.WedgeT.To > 0 ? RaidSpawnApplier.CurveTime(s.WedgeT.From, s.WedgeT.To, s.WedgeT.Curve ?? [1, 1, 1], rnd, raidSec) : list[i].Time
                    };
            var wt = list.FirstOrDefault(IsWedge)?.Time;
            var wtNote = wt is > 0 ? L.T($"·{wt:0}초", $" at {wt:0}s") : L.T("·시작", " at start");
            wedgeNote = list.Any(IsWedge) ? L.T($"웨지 {wedgeChance:0}%·호위 {guards}{wtNote}", $"Wedge {wedgeChance:0}% +{guards}{wtNote}") : L.T("웨지 항목 없음", "no Wedge entry");
        }
        // 12-10 인게임 12차: 도중 무리·웨지가 몇 초로 정해졌는지 기록에 없어 '안 나옴'과 '아직 안 나옴'을 가를 수 없었음 → 시각을 적는다
        var midNote = midTimes.Count == 0 ? "" : L.T($"(도중 {string.Join("·", midTimes.Order().Select(t => t.ToString("0")))}초)", $" (later at {string.Join(", ", midTimes.Order().Select(t => t.ToString("0")))}s)");
        return L.T($"블랙아웃 랩 (연구소): 블랙 디비전 {groups}무리(시작 {start}){midNote} {s.GroupChance:0}% {min}~{max}명, {wedgeNote}",
            $"dark Lab: Black Division {groups} squads ({start} at start){midNote} {s.GroupChance:0}% x{min}-{max}, {wedgeNote}");
    }

    /// <summary>블랙아웃판에만 있는 봇(블랙 디비전·웨지). 나머지(PMC·레이더)는 평소 랩 설정으로 바꾼다.</summary>
    internal static bool IsBlackoutBot(BossLocationSpawn e) => IsBlackDiv(e) || IsWedge(e);
    private static bool IsBlackDiv(BossLocationSpawn e) => string.Equals(e.BossName, BlackDiv, StringComparison.OrdinalIgnoreCase);
    internal static bool IsWedge(BossLocationSpawn e) => string.Equals(e.BossName, Wedge, StringComparison.OrdinalIgnoreCase);
}
