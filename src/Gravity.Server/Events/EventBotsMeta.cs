using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Spt.Config;

namespace Gravity.Events;

/// <summary>
/// 2.0.0(#166) 관리 페이지 타임라인 '이벤트 보기'용: 맵마다 이벤트가 넣는 봇과 원래 값(SPT 이벤트 설정·DB 원본, 읽기 전용).
/// Fixed = 게임이 정함(비명 좀비·의식 보스 — Gravity가 시각을 정하지 않음).
/// </summary>
public static class EventBotsMeta
{
    public sealed record Bot(string Id, string Ev, string Role, double Chance, double Time, string[] Zones, int Count, int StartCount, bool Fixed);

    private static Dictionary<string, List<Bot>> _seasonal = new(StringComparer.OrdinalIgnoreCase);
    private static Dictionary<string, double> _infection = new(StringComparer.OrdinalIgnoreCase);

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
                if (kind is not ("halloweenzombies" or "halloweensummon")) continue;
                foreach (var (m, list) in byMap)
                    foreach (var grp in (list ?? []).GroupBy(e => e.BossName ?? ""))
                    {
                        var first = grp.First();
                        var tag = string.Equals(grp.Key, "infectedTagilla", StringComparison.OrdinalIgnoreCase);
                        var id = kind == "halloweensummon" ? "summon" : tag ? "ztag" : "screamer";
                        At(m.ToLowerInvariant()).Add(new Bot(id, "halloween", grp.Key, first.BossChance ?? 0, first.Time ?? -1, Split(first.BossZone),
                            grp.Count(), grp.Count(e => (e.Time ?? -1) < 0), !tag));
                    }
            }
        var inf = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in s.Events ?? [])
            if (e.Settings?.ZombieSettings?.MapInfectionAmount is { } amounts)
                foreach (var (k, v) in amounts)
                    foreach (var m in InfectedKeyToMaps(k.ToLowerInvariant()))
                        inf[m] = v;
        _seasonal = maps;
        _infection = inf;
    }

    /// <summary>SPT SeasonalEventEffects.GetLocationFromInfectedLocation과 같은 대응.</summary>
    internal static string[] InfectedKeyToMaps(string key) => key switch
    {
        "factory4" => ["factory4_day", "factory4_night"],
        "sandbox" => ["sandbox", "sandbox_high"],
        _ => [key]
    };

    /// <summary>웹 meta: 맵 → 봇 목록 + 감염 비율 + 블랙아웃·좀비판 원래 항목(DB 원본).</summary>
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
                foreach (var t in (zb.BossLocationSpawn ?? []).Where(e => string.Equals(e.BossName, "infectedTagilla", StringComparison.OrdinalIgnoreCase)).Take(1))
                    At(map).Add(new Bot("ztag", "zombiemap", "infectedTagilla", t.BossChance ?? 0, t.Time ?? -1, Split(t.BossZone), 1, 1, false));
        return new
        {
            infection = _infection,
            maps = maps.ToDictionary(kv => kv.Key, kv => kv.Value.Select(b => new
            {
                id = b.Id, ev = b.Ev, role = b.Role, chance = b.Chance, time = b.Time, zones = b.Zones, count = b.Count, start = b.StartCount, @fixed = b.Fixed
            }))
        };
    }

    private static string[] Split(string? z) =>
        (z ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal).ToArray();

    /// <summary>시험용.</summary>
    internal static void Reset() { _seasonal = new(StringComparer.OrdinalIgnoreCase); _infection = new(StringComparer.OrdinalIgnoreCase); }
}
