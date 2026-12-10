using Gravity.Core;
using Gravity.Spawn;
using SPTarkov.Server.Core.Models.Eft.Common;

namespace Gravity.Events;

/// <summary>
/// 2.0.0(#167) 좀비판 한 줄(일반 좀비·PMC 좀비·PMC) 설정. Mode: default(게임 항목 그대로)·off(넣지 않음)·set(아래 값으로 무리를 다시 만듦).
/// Groups 전체 무리 수, Start 판 시작에 나오는 무리 수, Chance 무리마다 나올 확률(%), Min~Max 한 무리 인원(우두머리 포함),
/// Time 도중 무리의 시각 창·비중·구역(To 0 = 판 길이를 고르게 나눔).
/// </summary>
public sealed record EventGroupRow(string Mode, int Groups, int Start, double Chance, int Min, int Max, EventBotTime Time);

/// <summary>좀비판 한 맵의 세 줄. 처음 값은 게임 좀비판 항목(확률 0 제외)을 센 것.</summary>
public sealed record ZombieMapRows(EventGroupRow Zombie, EventGroupRow PmcZombie, EventGroupRow Pmc)
{
    private static EventGroupRow R(int groups, int start, double chance, int min, int max, double from, double to) =>
        new("default", groups, start, chance, min, max, new EventBotTime { From = from, To = to });

    /// <summary>좀비 공장(factory_event): 일반 좀비 9(시작 2)·PMC 좀비 8(시작 1)·PMC 4(50%).</summary>
    public static readonly ZombieMapRows Factory = new(R(9, 2, 100, 4, 6, 2, 14), R(8, 1, 100, 4, 6, 4, 14), R(4, 4, 50, 1, 4, 0, 0));
    /// <summary>좀비 랩(laboratory_event): 일반 좀비 10(시작 2)·PMC 좀비 13(시작 2)·PMC 5(50%).</summary>
    public static readonly ZombieMapRows Lab = new(R(10, 2, 100, 4, 6, 2, 19), R(13, 2, 100, 4, 6, 4, 20), R(5, 5, 50, 1, 4, 0, 0));
}

/// <summary>이벤트 맵 복제본에서 한 종류의 무리를 설정대로 다시 만든다.</summary>
public static class EventGroups
{
    public static readonly string[] Zombie = ["infectedAssault"], PmcZombie = ["infectedPmc"], Pmc = ["pmcBEAR", "pmcUSEC"];

    /// <param name="mapId">구역을 저장한 원래 맵 id(factory4_day·laboratory).</param>
    /// <returns>로그 조각. 게임 값이면 null.</returns>
    public static string? Apply(LocationBase loc, string[] roles, string ko, string en, EventGroupRow row, string mapId, Random rnd, double raidSec)
    {
        if (row.Mode == "default") return null;
        var list = loc.BossLocationSpawn ??= [];
        bool Mine(BossLocationSpawn e) => e.BossName is { } n && roles.Contains(n, StringComparer.OrdinalIgnoreCase);
        // 게임에는 확률 0인 빈 항목이 섞여 있다 — 본보기로 쓰지 않는다.
        var orig = list.Where(e => Mine(e) && (e.BossChance ?? 0) > 0).ToList();
        if (orig.Count == 0) orig = list.Where(Mine).ToList();
        var groups = row.Mode == "off" ? 0 : Math.Clamp(row.Groups, 0, 30);
        if (orig.Count == 0) return L.T($"{ko} 항목 없음", $"no {en} entry");
        list.RemoveAll(Mine);
        if (groups == 0) return L.T($"{ko} 끔", $"{en} off");

        var start = Math.Clamp(row.Start, 0, groups);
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
                : row.Time.To > 0 ? RaidSpawnApplier.CurveTime(row.Time.From, row.Time.To, row.Time.Curve ?? [1, 1, 1], rnd, raidSec)
                : Math.Round(raidSec * (k + 1) / (mid + 1));
            if (!first) times.Add(time);
            list.Add(t with
            {
                BossChance = Math.Clamp(row.Chance, 0, 100), BossEscortAmount = escorts, Time = time, SptId = "gravity",
                IgnoreMaxBots = first && t.IgnoreMaxBots == true, BossZone = pick != null ? pick[i % pick.Length] : t.BossZone
            });
        }
        var at = times.Count == 0 ? "" : L.T($"(도중 {string.Join("·", times.Order().Select(x => x.ToString("0")))}초)", $" (later at {string.Join(", ", times.Order().Select(x => x.ToString("0")))}s)");
        return L.T($"{ko} {groups}무리(시작 {start}){at} {row.Chance:0}% {min}~{max}명", $"{en} {groups} groups ({start} at start){at} {row.Chance:0}% x{min}-{max}");
    }
}
