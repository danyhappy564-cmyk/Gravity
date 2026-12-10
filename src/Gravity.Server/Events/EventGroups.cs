using Gravity.Core;
using Gravity.Spawn;
using SPTarkov.Server.Core.Models.Eft.Common;

namespace Gravity.Events;

/// <summary>
/// 2.0.0(#167) 좀비판 한 줄(일반 좀비·PMC 좀비·PMC) 설정. Mode: default(게임 항목 그대로)·off(넣지 않음)·set(아래 값으로 무리를 다시 만듦).
/// Groups 전체 무리 수, Start 판 시작에 나오는 무리 수, Chance 무리마다 나올 확률(%), Min~Max 한 무리 인원(우두머리 포함),
/// Time 도중 무리의 시각 창·비중·구역(To 0 = 판 길이를 고르게 나눔).
/// </summary>
public sealed record EventGroupRow(string Mode, int Groups, int Start, double Chance, int Min, int Max, EventBotTime Time)
{
    /// <summary>Mode=set일 때 나오는 방식: waves(무리 수만큼)·infinite(Every초마다 판 끝까지, 자리가 나는 대로)·start(판 시작 무리만).</summary>
    public string Style { get; init; } = "waves";
    /// <summary>무한 보충 간격(초).</summary>
    public double Every { get; init; } = 60;
}

/// <summary>좀비판 한 맵의 세 줄. 처음 값은 게임 좀비판 항목(확률 0 제외)을 센 것.</summary>
public sealed record ZombieMapRows(EventGroupRow Zombie, EventGroupRow PmcZombie, EventGroupRow Pmc)
{
    private static EventGroupRow R(int groups, int start, double chance, int min, int max, double from, double to) =>
        new("default", groups, start, chance, min, max, new EventBotTime { From = from, To = to });

    /// <summary>좀비 공장(factory_event): 일반 좀비 9(시작 2)·PMC 좀비 8(시작 1)·PMC 4(50%).</summary>
    public static readonly ZombieMapRows Factory = new(R(9, 2, 100, 6, 7, 2, 14), R(8, 1, 100, 6, 6, 4, 14), R(4, 4, 50, 1, 4, 0, 0));
    /// <summary>좀비 랩(laboratory_event): 일반 좀비 10(시작 2)·PMC 좀비 13(시작 2)·PMC 5(50%).</summary>
    public static readonly ZombieMapRows Lab = new(R(10, 2, 100, 6, 6, 2, 19), R(13, 2, 100, 6, 6, 4, 20), R(5, 5, 50, 1, 4, 0, 0));
}

/// <summary>이벤트 맵 복제본에서 한 종류의 무리를 설정대로 다시 만든다.</summary>
public static class EventGroups
{
    public static readonly string[] Zombie = ["infectedAssault"], PmcZombie = ["infectedPmc"], Pmc = ["pmcBEAR", "pmcUSEC"];

    /// <summary>그 줄에 속하는 봇 종류. 게임 무리에는 두 좀비가 서로 섞여 있다(Supports) — 민간인·연구원 좀비는 일반 좀비 쪽.</summary>
    public static bool Own(string[] roles, string type) =>
        roles.Contains(type, StringComparer.OrdinalIgnoreCase)
        || (ReferenceEquals(roles, Zombie) && (type.Equals("infectedCivil", StringComparison.OrdinalIgnoreCase) || type.Equals("infectedLaborant", StringComparison.OrdinalIgnoreCase)));

    /// <summary>끈 줄의 봇이 다른 줄 무리에 딸려 나오지 않게 뺀다.</summary>
    public static void StripOff(LocationBase loc, string[] roles)
    {
        if (loc.BossLocationSpawn != null) loc.BossLocationSpawn = loc.BossLocationSpawn.Select(e => Escorts.Strip(e, t => Own(roles, t))).ToList();
    }

    /// <summary>맵 동시 상한보다 큰 무리는 자리가 영영 안 나므로(게임은 무리 전체 자리를 요구) 상한에 맞춰 줄인다. 상한 무시 무리는 그대로.</summary>
    public static int FitCap(LocationBase loc, int cap)
    {
        if (cap <= 0 || loc.BossLocationSpawn == null) return 0;
        var n = 0;
        loc.BossLocationSpawn = loc.BossLocationSpawn.Select(e =>
        {
            var (min, max) = Escorts.Size(e);
            if (e.IgnoreMaxBots == true || max <= cap) return e;
            n++;
            return Escorts.Has(e) ? Escorts.Resize(e, cap - 1) : e with { BossEscortAmount = RaidSpawnApplier.Range(Math.Min(min, cap) - 1, cap - 1) };
        }).ToList();
        return n;
    }

    /// <param name="mapId">구역을 저장한 원래 맵 id(factory4_day·laboratory).</param>
    /// <returns>로그 조각. 게임 값이면 null.</returns>
    public static string? Apply(LocationBase loc, string[] roles, string ko, string en, EventGroupRow row, string mapId, Random rnd, double raidSec)
    {
        bool Mine(BossLocationSpawn e) => e.BossName is { } n && roles.Contains(n, StringComparer.OrdinalIgnoreCase);
        var cap = row.Time.Cap;
        var capNote = cap == EventCaps.Ignore ? L.T("·상한 무시", ", ignores cap") : cap == EventCaps.Respect ? L.T("·상한 지킴", ", respects cap") : "";
        if (row.Mode == "default") return SetCap(loc, Mine, cap) > 0 ? L.T($"{ko} 게임 값{capNote}", $"{en} game values{capNote}") : null;
        var list = loc.BossLocationSpawn ??= [];
        // 게임에는 확률 0인 빈 항목이 섞여 있다 — 본보기로 쓰지 않는다.
        var orig = list.Where(e => Mine(e) && (e.BossChance ?? 0) > 0).ToList();
        if (orig.Count == 0) orig = list.Where(Mine).ToList();
        var endless = row.Style == "infinite";
        var midAt = endless && row.Mode != "off" ? EndlessTimes(row, raidSec, loc.EscapeTimeLimitPVE ?? 0) : null;
        var groups = row.Mode == "off" ? 0 : row.Style == "start" ? Math.Clamp(row.Start, 0, 30)
            : midAt != null ? Math.Clamp(row.Start, 0, 30) + midAt.Length : Math.Clamp(row.Groups, 0, 30);
        if (orig.Count == 0) return L.T($"{ko} 항목 없음", $"no {en} entry");
        list.RemoveAll(Mine);
        if (groups == 0) return L.T($"{ko} 끔", $"{en} off");

        var start = Math.Clamp(row.Start, 0, midAt != null ? groups - midAt.Length : groups);
        var mid = groups - start;
        var min = Math.Clamp(row.Min, 1, 10);
        var max = Math.Clamp(Math.Max(row.Max, min), 1, 10);
        var escorts = RaidSpawnApplier.Range(min - 1, max - 1);
        var pick = EventRaid.PickZones(loc, row.Time, mapId)?.Split(',');
        // 시작 무리는 시작 항목을, 도중 무리는 도중 항목을 본뜬다(게임 시작 무리만 상한을 무시한다).
        var atStart = orig.Where(e => (e.Time ?? -1) < 0).ToList();
        var later = orig.Where(e => (e.Time ?? -1) >= 0).ToList();
        if (atStart.Count == 0) atStart = orig;
        if (later.Count == 0) later = orig;
        var times = new List<double>();
        for (var i = 0; i < groups; i++)
        {
            var first = i < start;
            var k = first ? i : i - start;
            var t = first ? atStart[k % atStart.Count] : later[k % later.Count];
            var time = first ? -1
                : midAt != null ? midAt[k]
                : row.Time.To > 0 ? RaidSpawnApplier.CurveTime(row.Time.From, row.Time.To, row.Time.Curve ?? [1, 1, 1], rnd, raidSec)
                : Math.Round(raidSec * (k + 1) / (mid + 1));
            if (!first) times.Add(time);
            // 좀비 무리는 딸린 봇 목록이 인원을 정한다(Escorts) → 정한 인원만큼, 이 줄의 봇만 남긴다.
            var g = Escorts.Has(t) ? Escorts.Resize(t, rnd.Next(min, max + 1) - 1, type => Own(roles, type)) : t with { BossEscortAmount = escorts };
            list.Add(g with
            {
                BossChance = Math.Clamp(row.Chance, 0, 100), Time = time, SptId = "gravity",
                // 무한 보충의 도중 무리는 늘 상한을 지킨다(무시하면 끝없이 쌓인다)
                IgnoreMaxBots = endless && !first ? false : cap == EventCaps.Ignore || (cap != EventCaps.Respect && first && t.IgnoreMaxBots == true),
                BossZone = pick != null ? pick[i % pick.Length] : t.BossZone
            });
        }
        if (endless)
            return L.T($"{ko} 무한 보충(시작 {start}무리, {row.Every:0}초마다 {midAt!.Length}번) {row.Chance:0}% {min}~{max}명{capNote}",
                $"{en} endless ({start} groups at start, every {row.Every:0}s x{midAt!.Length}) {row.Chance:0}% x{min}-{max}{capNote}");
        var at = times.Count == 0 ? "" : L.T($"(도중 {string.Join("·", times.Order().Select(x => x.ToString("0")))}초)", $" (later at {string.Join(", ", times.Order().Select(x => x.ToString("0")))}s)");
        return L.T($"{ko} {groups}무리(시작 {start}){at} {row.Chance:0}% {min}~{max}명{capNote}", $"{en} {groups} groups ({start} at start){at} {row.Chance:0}% x{min}-{max}{capNote}");
    }

    private const int MaxEndless = 60;

    /// <summary>무한 보충 시각(초). 시각 창이 있으면 그 안, 끝이 0이면 판 끝까지(PvE 판 길이가 더 길면 그쪽). 상한이 차 있으면 게임 대기열이 자리를 기다린다.</summary>
    internal static double[] EndlessTimes(EventGroupRow row, double raidSec, double pveMin)
    {
        var every = Math.Clamp(row.Every, 30, 600);
        var end = row.Time.To > 0 ? Math.Min(row.Time.To * 60, Math.Max(raidSec, pveMin * 60)) : Math.Max(raidSec, pveMin * 60);
        var t = row.Time.From > 0 ? row.Time.From * 60 : every;
        var r = new List<double>();
        for (; t < end && r.Count < MaxEndless; t += every) r.Add(Math.Round(t));
        return [.. r];
    }

    /// <summary>고른 항목의 상한 무시 표시를 맞춘다. table이면 손대지 않는다. 해당 항목 수(table이면 0).</summary>
    internal static int SetCap(LocationBase loc, Func<BossLocationSpawn, bool> mine, string cap)
    {
        if (cap is not (EventCaps.Ignore or EventCaps.Respect) || loc.BossLocationSpawn == null) return 0;
        var n = 0;
        loc.BossLocationSpawn = loc.BossLocationSpawn.Select(e =>
        {
            if (!mine(e)) return e;
            n++;
            return e with { IgnoreMaxBots = cap == EventCaps.Ignore };
        }).ToList();
        return n;
    }
}
