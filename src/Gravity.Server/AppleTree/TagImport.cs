using System.Text.Json.Nodes;

namespace Gravity.AppleTree;

/// <summary>
/// 게임 장비 화면에서 이름표(기본 "AT ")를 붙여 저장한 빌드를 Gravity 설정의 AppleTree 세트로 넣거나 바꾼다.
/// 같은 이름표 빌드를 다시 저장하면 장비(slots)·이름만 바꾸고, 사용자가 페이지에서 정한 id(=배치)·진영·옷·내용은 그대로 둔다.
/// </summary>
public static class TagImport
{
    public const string DefaultTag = "AT ";
    private const int MaxSets = 200;

    /// <summary>바뀌었으면 true(그때만 저장). state = Gravity 웹 state 전체(JsonObject).</summary>
    public static bool Apply(JsonObject state, string? buildName, JsonObject? built)
    {
        if (built is null || string.IsNullOrEmpty(buildName)) return false;
        var at = state["appletree"] as JsonObject;
        if (!Enabled(at)) return false;
        var tag = at?["tag"] is JsonValue tv && tv.TryGetValue<string>(out var t) ? t : DefaultTag;
        if (tag.Length == 0 || !buildName.StartsWith(tag, StringComparison.Ordinal)) return false;
        var (name, roles, tiers) = ParseWords(buildName[tag.Length..].Trim());
        if (name.Length == 0) return false;
        if (name.Length > 64) name = name[..64];
        var source = "tag:" + name;

        if (at is null) state["appletree"] = at = new JsonObject { ["on"] = false, ["sets"] = new JsonArray(), ["place"] = new JsonObject() };
        if (at["sets"] is not JsonArray sets) at["sets"] = sets = new JsonArray();
        if (at["place"] is not JsonObject) at["place"] = new JsonObject();

        var existing = sets.OfType<JsonObject>().FirstOrDefault(s => s["source"] is JsonValue sv && sv.TryGetValue<string>(out var src) && src == source);
        if (existing != null)
        {
            existing["name"] = name;
            existing["slots"] = built["slots"]?.DeepClone() ?? new JsonObject();
            PlaceSet((JsonObject)at["place"]!, existing["id"]?.ToString() ?? "", roles, tiers);
            return true;
        }
        if (sets.Count >= MaxSets) return false;
        var id = BuildImport.IdFor(name, source);
        var ids = sets.OfType<JsonObject>().Select(s => s["id"]?.ToString()).ToHashSet();
        for (int i = 2; ids.Contains(id); i++) id = BuildImport.IdFor(name + "#" + i, source);
        sets.Add(new JsonObject
        {
            ["id"] = id,
            ["name"] = name,
            ["side"] = "any",
            ["source"] = source,
            ["slots"] = built["slots"]?.DeepClone() ?? new JsonObject(),
        });
        PlaceSet((JsonObject)at["place"]!, id, roles, tiers);
        return true;
    }

    /// <summary>이름표로 넣기를 쓰는지(2.0.6부터 기본 꺼짐). 정한 적이 없으면, 이름표를 직접 바꿔 두었거나 전에 이름표로 들어온 세트가 있을 때만 켜진 것으로 본다(이미 쓰던 사람은 그대로).</summary>
    public static bool Enabled(JsonObject? at) =>
        at?["tagOn"] is JsonValue v && v.TryGetValue<bool>(out var on) ? on
        : at?["tag"] is JsonValue tv && tv.TryGetValue<string>(out var tag) && tag.Length > 0 && tag != DefaultTag
        || at?["sets"] is JsonArray sets && sets.OfType<JsonObject>().Any(s => s["source"]?.ToString().StartsWith("tag:", StringComparison.Ordinal) == true);

    /// <summary>새 배치 칸을 만들 때의 세트 입는 비율(%). 있던 배치는 비율을 바꾸지 않는다.</summary>
    public const int NewPlaceShare = 50;

    private static readonly System.Text.RegularExpressions.Regex RoleWord = new(
        "^(usec|bear|scav|marksman|pscav|raider|rogue|bloodhound|ruaf|untar|blackdiv|wedge|(boss|f|cult)_[a-z0-9]{2,24})$",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// 이름 앞 낱말에서 배치를 읽는다: 봇(PMC = usec+bear, USEC, BEAR, SCAV, boss_killa 같은 Gravity 역할 id)과 티어(T1~T7).
    /// 봇 낱말이 하나도 없거나 남는 이름이 없으면 낱말을 전부 이름으로 둔다.
    /// </summary>
    public static (string Name, List<string> Roles, List<string> Tiers) ParseWords(string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var roles = new List<string>(); var tiers = new List<string>();
        int i = 0;
        for (; i < words.Length; i++)
        {
            var w = words[i].ToLowerInvariant();
            if (w == "pmc") { Add(roles, "usec"); Add(roles, "bear"); }
            else if (RoleWord.IsMatch(w)) Add(roles, w);
            else if (w.Length == 2 && w[0] == 't' && w[1] is >= '1' and <= '7') Add(tiers, ((char)(w[1] - 1)).ToString());
            else break;
        }
        var name = string.Join(' ', words.Skip(i));
        if (roles.Count == 0 || name.Length == 0) return (string.Join(' ', words), new(), new());
        return (name, roles, tiers);
        static void Add(List<string> l, string v) { if (!l.Contains(v)) l.Add(v); }
    }

    /// <summary>봇×티어(티어가 없으면 'any') 배치에 세트를 넣는다(이미 있으면 그대로).</summary>
    private static void PlaceSet(JsonObject place, string id, List<string> roles, List<string> tiers)
    {
        if (id.Length == 0) return;
        foreach (var role in roles)
        {
            if (place[role] is not JsonObject byTier) place[role] = byTier = new JsonObject();
            foreach (var t in tiers.Count == 0 ? new List<string> { "any" } : tiers)
            {
                if (byTier[t] is not JsonObject p) byTier[t] = p = new JsonObject { ["share"] = NewPlaceShare, ["sets"] = new JsonArray() };
                if (p["sets"] is not JsonArray list) p["sets"] = list = new JsonArray();
                if (list.OfType<JsonObject>().Any(e => e["id"]?.ToString() == id)) continue;
                list.Add(new JsonObject { ["id"] = id, ["w"] = 1 });
            }
        }
    }
}
