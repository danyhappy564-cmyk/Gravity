using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Spt.Config;

namespace Gravity.Events;

/// <summary>
/// 2.0.0(#166) 관리 페이지 타임라인 '이벤트 보기'용: 맵마다 이벤트가 넣는 봇과 원래 값(SPT 이벤트 설정·DB 원본, 읽기 전용).
/// Fixed = 게임이 정함(의식 보스 — Gravity가 시각을 정하지 않음).
/// </summary>
public static class EventBotsMeta
{
    public sealed record Bot(string Id, string Ev, string Role, double Chance, double Time, string[] Zones, int Count, int StartCount, bool Fixed)
    {
        /// <summary>#167 좀비판 줄: 무리마다의 원래 시각(초, -1 = 판 시작)과 한 무리 인원. 확률 0인 빈 항목은 뺀 것.</summary>
        public double[]? Times { get; init; }
        public int Min { get; init; }
        public int Max { get; init; }
    }

    private static Dictionary<string, List<Bot>> _seasonal = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>SPT 이벤트 설정 원래 값을 적어 둔다(Gravity가 이벤트 설정을 고치기 전에 한 번).</summary>
    public static void Capture(SeasonalEventConfig s)
    {
        var maps = new Dictionary<string, List<Bot>>(StringComparer.OrdinalIgnoreCase);
        List<Bot> At(string m) => maps.TryGetValue(m, out var l) ? l : maps[m] = [];
        foreach (var g in s.GifterSettings ?? [])
            if (g.Map is { Length: > 0 } m)
                At(m.ToLowerInvariant()).Add(new Bot("santa", "christmas", "gifter", g.SpawnChance ?? 0, -1, Split(g.Zones), 1, 1, false));
        if (s.EventBossSpawns != null)
            foreach (var (ev, byMap) in s.EventBossSpawns)
            {
                var kind = ev.ToLowerInvariant();
                if (kind != "halloweensummon") continue; // #167 일반 맵 감염(halloweenzombies)은 쓰지 않는다
                foreach (var (m, list) in byMap)
                    foreach (var grp in (list ?? []).GroupBy(e => e.BossName ?? ""))
                    {
                        var first = grp.First();
                        At(m.ToLowerInvariant()).Add(new Bot("summon", "halloween", grp.Key, first.BossChance ?? 0, first.Time ?? -1, Split(first.BossZone),
                            grp.Count(), grp.Count(e => (e.Time ?? -1) < 0), true));
                    }
            }
        _seasonal = maps;
    }

    /// <summary>웹 meta: 맵 → 봇 목록 + 블랙아웃·좀비판 원래 항목(DB 원본).</summary>
    public static object Build(Func<string, LocationBase?>? baseOf)
    {
        var maps = _seasonal.ToDictionary(kv => kv.Key, kv => new List<Bot>(kv.Value), StringComparer.OrdinalIgnoreCase);
        List<Bot> At(string m) => maps.TryGetValue(m, out var l) ? l : maps[m] = [];
        if (baseOf?.Invoke("laboratory_dark") is { } dark)
        {
            var bd = (dark.BossLocationSpawn ?? []).Where(e => string.Equals(e.BossName, "pmcBotBlackDiv", StringComparison.OrdinalIgnoreCase)).ToList();
            if (bd.Count > 0)
                At("laboratory").Add(new Bot("bd", "blackout", "pmcBotBlackDiv", bd[0].BossChance ?? 0, -1,
                    bd.SelectMany(e => Split(e.BossZone)).Distinct().ToArray(), bd.Count, bd.Count(e => (e.Time ?? -1) < 0), false));
            foreach (var w in (dark.BossLocationSpawn ?? []).Where(e => string.Equals(e.BossName, "bossWedgeLab", StringComparison.OrdinalIgnoreCase)).Take(1))
                At("laboratory").Add(new Bot("wedge", "blackout", "bossWedgeLab", w.BossChance ?? 0, w.Time ?? -1, Split(w.BossZone), 1, 1, false));
        }
        foreach (var (evMap, map) in new[] { ("factory_event", "factory4_day"), ("laboratory_event", "laboratory") })
            if (baseOf?.Invoke(evMap) is { } zb)
            {
                var k = map == "laboratory" ? "L" : "F";
                foreach (var (id, roles) in new[] { ("zas" + k, EventGroups.Zombie), ("zpm" + k, EventGroups.PmcZombie), ("zpc" + k, EventGroups.Pmc) })
                    if (Row(zb, id, roles) is { } row) At(map).Add(row);
                foreach (var t in (zb.BossLocationSpawn ?? []).Where(e => string.Equals(e.BossName, "infectedTagilla", StringComparison.OrdinalIgnoreCase)).Take(1))
                    At(map).Add(new Bot("ztag", "zombiemap", "infectedTagilla", t.BossChance ?? 0, t.Time ?? -1, Split(t.BossZone), 1, 1, false));
            }
        // #167 이벤트 맵 길이(분) — 타임라인이 그 판 길이로 그린다
        var raid = new[] { "laboratory_dark", "factory_event", "laboratory_event" }.Select(id => (id, b: baseOf?.Invoke(id)))
            .Where(x => x.b is { EscapeTimeLimit: > 0 }).ToDictionary(x => x.id, x => Math.Round(x.b!.EscapeTimeLimit));
        return new
        {
            raid,
            maps = maps.ToDictionary(kv => kv.Key, kv => kv.Value.Select(b => new
            {
                id = b.Id, ev = b.Ev, role = b.Role, chance = b.Chance, time = b.Time, zones = b.Zones, count = b.Count, start = b.StartCount, @fixed = b.Fixed,
                times = b.Times, min = b.Min, max = b.Max
            }))
        };
    }

    /// <summary>좀비판 한 줄: 그 역할들의 항목(확률 0 제외)을 세어 시각·인원·구역을 모은다.</summary>
    private static Bot? Row(LocationBase map, string id, string[] roles)
    {
        var list = (map.BossLocationSpawn ?? []).Where(e => e.BossName is { } n && roles.Contains(n, StringComparer.OrdinalIgnoreCase) && (e.BossChance ?? 0) > 0).ToList();
        if (list.Count == 0) return null;
        var sizes = list.SelectMany(e => Split(e.BossEscortAmount)).Select(x => int.TryParse(x, out var n) ? n + 1 : 1).DefaultIfEmpty(1).ToList();
        return new Bot(id, "zombiemap", list[0].BossName!, list[0].BossChance ?? 0, list[0].Time ?? -1, list.SelectMany(e => Split(e.BossZone)).Distinct().ToArray(),
            list.Count, list.Count(e => (e.Time ?? -1) < 0), false)
        {
            Times = list.Select(e => e.Time ?? -1).Order().ToArray(), Min = sizes.Min(), Max = sizes.Max()
        };
    }

    private static string[] Split(string? z) =>
        (z ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal).ToArray();

    /// <summary>시험용.</summary>
    internal static void Reset() { _seasonal = new(StringComparer.OrdinalIgnoreCase); }
}
