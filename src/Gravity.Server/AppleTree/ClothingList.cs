using System.Globalization;

namespace Gravity.AppleTree;

/// <summary>옷 한 벌: Part = "body"|"feet", Sides = "usec"|"bear"|"savage", Source = 모드 폴더 이름(바닐라는 "").</summary>
public sealed record ClothingEntry(string Id, string Part, string[] Sides, string Ko, string En, string Source);

/// <summary>
/// 옷 칸 목록: 게임 자료의 상의(Body)·하의(Feet) 전부(바닐라 + 모드). Gravity 카탈로그의 옷 목록은 모드 옷만이라 따로 만든다.
/// 진영이 없는 것(상인 전용 등)과 다른 부위(손·머리)는 뺀다.
/// 이름 순서(5차 후기 12-14 — 350벌 중 251벌이 코드로 보였음): 언어 자료 "&lt;id&gt; Name" → 그 옷을 묶는 상인 세트(Suite) 이름
/// → 게임 안 이름을 다듬은 것(wild_Killa_body → Killa, 스캐브·보스 전용 옷) → 진영 + 부위(Scav top / 스캐브 상의).
/// </summary>
public static class ClothingList
{
    public static List<ClothingEntry> Build(IEnumerable<(string Id, string? Part, IEnumerable<string>? Sides)> custom,
        Func<string, string?> ko, Func<string, string?> en, IReadOnlyDictionary<string, string> modSources) =>
        Build(custom.Select(c => (c.Id, c.Part, c.Sides, (string?)null)), ko, en, modSources, null, null);

    public static List<ClothingEntry> Build(IEnumerable<(string Id, string? Part, IEnumerable<string>? Sides, string? Internal)> custom,
        Func<string, string?> ko, Func<string, string?> en, IReadOnlyDictionary<string, string> modSources,
        Func<string, string?>? suiteKo, Func<string, string?>? suiteEn)
    {
        var list = new List<ClothingEntry>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (id0, part0, sides0, internal0) in custom)
        {
            var id = id0.ToLowerInvariant();
            var part = part0 switch { "Body" => "body", "Feet" => "feet", _ => null };
            if (part is null || !seen.Add(id)) continue;
            var sides = (sides0 ?? []).Select(x => x.ToLowerInvariant()).Where(x => x is "usec" or "bear" or "savage").Distinct().ToArray();
            if (sides.Length == 0) continue;
            var e = First(en(id), suiteEn?.Invoke(id), Tidy(internal0), Plain(sides, part, false));
            var k = First(ko(id), suiteKo?.Invoke(id), e == Plain(sides, part, false) ? Plain(sides, part, true) : e);
            list.Add(new ClothingEntry(id, part, sides, k, e, modSources.TryGetValue(id, out var src) ? src : ""));
        }
        return list.OrderBy(c => c.Source.Length > 0).ThenBy(c => c.Source, StringComparer.OrdinalIgnoreCase).ThenBy(c => c.Part, StringComparer.Ordinal)
            .ThenBy(c => c.Id, StringComparer.Ordinal).ToList();
    }

    private static string First(params string?[] xs) => xs.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)) ?? "";

    /// <summary>마지막 대체 이름: 진영 + 부위("Scav top", "USEC 하의"). 진영이 여럿이면 첫 진영.</summary>
    private static string Plain(string[] sides, string part, bool korean)
    {
        var s = sides.FirstOrDefault() switch { "usec" => "USEC", "bear" => "BEAR", _ => korean ? "스캐브" : "Scav" };
        return s + " " + (part == "body" ? (korean ? "상의" : "top") : (korean ? "하의" : "pants"));
    }

    /// <summary>wild_Shturman_body → Shturman, wild_security_feet_1 → Security 1, top_adik → Adik. 다듬을 게 없으면 null.</summary>
    internal static string? Tidy(string? internalName)
    {
        if (string.IsNullOrWhiteSpace(internalName)) return null;
        var drop = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "wild", "body", "feet", "top", "pants", "lower", "upper" };
        var words = internalName.Split(['_', '-', ' '], StringSplitOptions.RemoveEmptyEntries).Where(w => !drop.Contains(w)).ToList();
        if (words.Count == 0) return null;
        return string.Join(' ', words.Select(w => char.ToUpper(w[0], CultureInfo.InvariantCulture) + w[1..]));
    }
}
