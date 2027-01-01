using System.Text.Json.Nodes;

namespace Gravity.Gear;

/// <summary>
/// AppleTree 세트의 칸 아이템 하나(게임 세트 저장 형식). InGrid = 원본에 location이 있었음(조끼·가방·주머니 격자 안 물건).
/// Loc = 격자 안 위치(x·y·눕힘), Count = upd.StackObjectsCount(탄 등 겹친 수). 둘 다 없을 수 있다(옛 세트).
/// </summary>
public sealed record LoadoutItem(string Id, string Tpl, string? ParentId, string? SlotId, bool InGrid, GridLoc? Loc = null, int? Count = null);

/// <summary>격자 안 위치. R = 눕힘(게임 r: 1·"Vertical").</summary>
public sealed record GridLoc(int X, int Y, bool R);

/// <summary>칸 하나: fixed = 이 아이템 트리, empty = 안 입음, gravity = Gravity 규칙(칸 키가 없을 때와 같음).</summary>
public sealed record LoadoutSlot(string Mode, IReadOnlyList<LoadoutItem> Items)
{
    public static readonly LoadoutSlot Empty = new("empty", []);
    public static readonly LoadoutSlot Gravity = new("gravity", []);
    public LoadoutItem? Root => Mode == "fixed" && Items.Count > 0 ? Items[0] : null;
    /// <summary>이 칸 기본 트리(Items)의 가중치. 후보(Alts)가 있으면 봇마다 가중치로 하나를 고른다(LoadoutSet.Resolve).</summary>
    public double W { get; init; } = 1;
    public IReadOnlyList<LoadoutAlt> Alts { get; init; } = [];
    /// <summary>이 후보만의 탄·탄창 지정(무기 칸). null = 세트 내용물을 따름, "" = 지정 없음(세트 내용물도 쓰지 않음).</summary>
    public string? Ammo { get; init; }
    public string? Mag { get; init; }
    /// <summary>2.0.9: 이 총의 부착물은 정한 조립 대신 Gravity가 봇마다 고른다(총·지정한 탄·탄창은 지킨다). 무기 칸만.</summary>
    public bool FreeParts { get; init; }
}

/// <summary>칸 후보 하나: 다른 아이템 트리와 가중치.</summary>
public sealed record LoadoutAlt(IReadOnlyList<LoadoutItem> Items, double W)
{
    /// <summary>LoadoutSlot.Ammo와 같은 뜻 — 이 후보가 뽑히면 쓴다.</summary>
    public string? Ammo { get; init; }
    public string? Mag { get; init; }
    public bool FreeParts { get; init; }
}

/// <summary>
/// 고른 내용물: 무기 칸마다 탄·탄창, 약·수류탄 목록(가중치). 비어 있으면 Gravity 규칙.
/// Auto = 세트에 contents 칸이 없음 → 세트를 고를 때 가져온 장비 트리에서 자동 인식(LoadoutAuto.Detect).
/// </summary>
public sealed record LoadoutContents(IReadOnlyDictionary<string, string> Ammo, IReadOnlyDictionary<string, string> Mags,
    IReadOnlyList<(string Tpl, double W)> Meds, IReadOnlyList<(string Tpl, double W)> Grenades, bool Auto = false)
{
    public static readonly LoadoutContents Empty = new(new Dictionary<string, string>(), new Dictionary<string, string>(), [], []);
    public static readonly LoadoutContents AutoDetect = Empty with { Auto = true };
}

public sealed record LoadoutSet(string Id, string Name, string Side, IReadOnlyDictionary<string, LoadoutSlot> Slots,
    string? Body, string? Feet, LoadoutContents Contents)
{
    /// <summary>이 세트에서만 블랙리스트(막힘)를 넘기는 아이템(AppleTree에서 "예외로 쓰기"를 고른 것). 다른 세트는 그대로 막힌다.</summary>
    public IReadOnlySet<string> AllowBlocked { get; init; } = new HashSet<string>(StringComparer.Ordinal);
    /// <summary>가방 물건: "set" = 세트에 담은 것(담은 게 없으면 Gravity 규칙), "empty" = 늘 비움, "gravity" = 세트에 담은 것 대신 Gravity 규칙.</summary>
    public string Bag { get; init; } = "set";

    /// <summary>
    /// 후보가 있는 칸마다 가중치로 하나를 골라 후보 없는 세트로 만든다(봇 하나당 한 번). 없는 아이템이 든 후보는 뺀다.
    /// 후보가 하나도 없으면 같은 세트를 그대로 돌려준다.
    /// </summary>
    public LoadoutSet Resolve(Random rnd, Func<string, bool> exists)
    {
        if (!Slots.Values.Any(s => s.Alts.Count > 0)) return this;
        var slots = new Dictionary<string, LoadoutSlot>(StringComparer.Ordinal);
        foreach (var (k, s) in Slots)
        {
            if (s.Alts.Count == 0) { slots[k] = s; continue; }
            var opts = new List<LoadoutAlt>();
            if (s.W > 0) opts.Add(new LoadoutAlt(s.Items, s.W) { Ammo = s.Ammo, Mag = s.Mag, FreeParts = s.FreeParts });
            foreach (var a in s.Alts) if (a.W > 0 && a.Items.All(i => exists(i.Tpl))) opts.Add(a);
            if (opts.Count == 0) { slots[k] = s with { Alts = [] }; continue; }
            var roll = rnd.NextDouble() * opts.Sum(o => o.W);
            var pick = opts[^1];
            foreach (var o in opts) { if (roll < o.W) { pick = o; break; } roll -= o.W; }
            slots[k] = new LoadoutSlot("fixed", pick.Items) { Ammo = pick.Ammo, Mag = pick.Mag, FreeParts = pick.FreeParts };
        }
        return this with { Slots = slots };
    }
}

public sealed record LoadoutPlace(double Share, IReadOnlyList<(string Id, double W)> Sets);

/// <summary>
/// AppleTree 세트 설정(설정·장비 프리셋의 appletree 칸). Gravity 본체가 읽어 봇에 입힌다 — AppleTree 애드온이 없어도 동작.
/// place: 봇 역할 키 → 티어 "0"~"6" 또는 "any" → 세트 비율·세트 목록.
/// </summary>
public sealed record LoadoutConfig(bool On, IReadOnlyList<LoadoutSet> Sets, IReadOnlyDictionary<string, IReadOnlyDictionary<string, LoadoutPlace>> Place)
{
    public const int MaxSets = 200, MaxItems = 300, MaxName = 40;
    internal static readonly string[] Sides = ["any", "usec", "bear", "savage"];
    /// <summary>세트가 다루지 않는 칸: 비밀 보관함(봇 예비 탄)·인식표.</summary>
    internal static readonly HashSet<string> SkipSlots = new(StringComparer.Ordinal) { "SecuredContainer", "Dogtag" };

    public static LoadoutConfig Off { get; } = new(false, [], new Dictionary<string, IReadOnlyDictionary<string, LoadoutPlace>>());
    public bool Active => On && Sets.Count > 0;
    /// <summary>12-14 후기: 참이면 세트 안 장비끼리 충돌(같이 못 입음)을 막지 않는다(SVM 등으로 혼용을 허용한 사용자). 기본 거짓.</summary>
    public bool AllowClash { get; init; }

    /// <summary>세트 id로 찾기(없으면 null).</summary>
    public LoadoutSet? Find(string id)
    {
        foreach (var s in Sets) if (s.Id == id) return s;
        return null;
    }

    public static LoadoutConfig Parse(JsonNode? node, List<string> clamped)
    {
        if (node is not JsonObject o) return Off;
        bool on = o["on"] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
        var sets = new List<LoadoutSet>();
        if (o["sets"] is JsonArray arr)
        {
            foreach (var n in arr)
            {
                if (sets.Count >= MaxSets) { clamped.Add($"appletree.sets: {arr.Count} → {MaxSets}"); break; }
                if (ParseSet(n, clamped) is { } s) sets.Add(s);
            }
        }
        var place = new Dictionary<string, IReadOnlyDictionary<string, LoadoutPlace>>(StringComparer.Ordinal);
        if (o["place"] is JsonObject po)
            foreach (var (role, rn) in po)
            {
                if (rn is not JsonObject ro) continue;
                var tiers = new Dictionary<string, LoadoutPlace>(StringComparer.Ordinal);
                foreach (var (tk, tn) in ro)
                {
                    if (tn is not JsonObject to || !(tk == "any" || (tk.Length == 1 && tk[0] is >= '0' and <= '6'))) continue;
                    double raw = Num(to["share"], 0), share = Math.Clamp(raw, 0, 100);
                    if (share != raw) clamped.Add($"appletree.place.{role}.{tk}.share: {raw} → {share}");
                    var list = new List<(string, double)>();
                    if (to["sets"] is JsonArray sa)
                        foreach (var e in sa)
                            if (e is JsonObject eo && Str(eo["id"]) is { Length: > 0 } id)
                                list.Add((id, Math.Max(0, Num(eo["w"], 1))));
                    tiers[tk] = new LoadoutPlace(share, list);
                }
                place[role] = tiers;
            }
        bool allowClash = o["allowClash"] is JsonValue av && av.TryGetValue<bool>(out var ab) && ab;
        return new LoadoutConfig(on, sets, place) { AllowClash = allowClash };
    }

    /// <summary>세트 하나 해석(애드온 검사용). 형식이 틀리면 null.</summary>
    public static LoadoutSet? ParseOne(JsonNode? n) => ParseSet(n, []);

    private static LoadoutSet? ParseSet(JsonNode? n, List<string> clamped)
    {
        if (n is not JsonObject o || Str(o["id"]) is not { Length: > 0 } id) return null;
        var name = Str(o["name"]) ?? id;
        if (name.Length > MaxName) name = name[..MaxName];
        var side = Str(o["side"]) is { } sd && Sides.Contains(sd) ? sd : "any";
        var slots = new Dictionary<string, LoadoutSlot>(StringComparer.Ordinal);
        if (o["slots"] is JsonObject so)
            foreach (var (k, sn) in so)
            {
                if (SkipSlots.Contains(k)) continue;
                if (sn is JsonValue sv && sv.TryGetValue<string>(out var mode)) { if (mode == "empty") slots[k] = LoadoutSlot.Empty; else if (mode == "gravity") slots[k] = LoadoutSlot.Gravity; continue; }
                if (sn is JsonObject io && io["items"] is JsonArray ia)
                {
                    var items = ParseItems(ia, $"appletree.sets.{id}.slots.{k}", clamped);
                    if (items.Count == 0) continue;
                    // 후보: alt [{items, w}] — 빈 후보는 버림, 칸마다 최대 8개
                    var alts = new List<LoadoutAlt>();
                    if (io["alt"] is JsonArray aa)
                        foreach (var an in aa.Take(8))
                            if (an is JsonObject ao && ao["items"] is JsonArray ai && ParseItems(ai, $"appletree.sets.{id}.slots.{k}.alt", clamped) is { Count: > 0 } altItems)
                                alts.Add(new LoadoutAlt(altItems, Math.Clamp(Num(ao["w"], 1), 0, 1000)) { Ammo = Str(ao["ammo"]), Mag = Str(ao["mag"]), FreeParts = Free(k, ao) });
                    slots[k] = new LoadoutSlot("fixed", items) { W = Math.Clamp(Num(io["w"], 1), 0, 1000), Alts = alts, Ammo = Str(io["ammo"]), Mag = Str(io["mag"]), FreeParts = Free(k, io) };
                }
            }
        string? body = null, feet = null;
        if (o["clothes"] is JsonObject co) { body = Str(co["body"]); feet = Str(co["feet"]); }
        var contents = o["contents"] is JsonObject cn ? ParseContents(cn) : LoadoutContents.AutoDetect;
        var allow = new HashSet<string>(StringComparer.Ordinal);
        if (o["allowBlocked"] is JsonArray ab)
            foreach (var x in ab.Take(MaxItems))
                if (Str(x) is { } t && SPTarkov.Server.Core.Models.Common.MongoId.IsValidMongoId(t)) allow.Add(t);
        return new LoadoutSet(id, name, side, slots, body, feet, contents) { AllowBlocked = allow, Bag = Str(o["bag"]) is "empty" or "gravity" ? Str(o["bag"])! : "set" };
    }

    /// <summary>parts: "gravity" = 부착물은 Gravity가 고름(무기 칸만). 없으면 정한 그대로.</summary>
    private static bool Free(string slot, JsonObject o) => LoadoutPick.WeaponSlots.Contains(slot) && Str(o["parts"]) == "gravity";

    private static LoadoutContents ParseContents(JsonObject c)
    {
        static Dictionary<string, string> Map(JsonNode? n)
        {
            var d = new Dictionary<string, string>(StringComparer.Ordinal);
            if (n is JsonObject o) foreach (var (k, v) in o) if (Str(v) is { Length: > 0 } s) d[k] = s;
            return d;
        }
        static List<(string, double)> List(JsonNode? n)
        {
            var l = new List<(string, double)>();
            if (n is JsonArray a) foreach (var e in a) if (e is JsonObject o && Str(o["tpl"]) is { Length: > 0 } t) l.Add((t, Math.Max(0, Num(o["w"], 1))));
            return l;
        }
        return new LoadoutContents(Map(c["ammo"]), Map(c["mags"]), List(c["meds"]), List(c["grenades"]));
    }

    private static List<LoadoutItem> ParseItems(JsonArray ia, string where, List<string> clamped)
    {
        var items = new List<LoadoutItem>();
        foreach (var it in ia)
        {
            if (items.Count >= MaxItems) { clamped.Add($"{where}: {ia.Count} → {MaxItems}"); break; }
            if (it is JsonObject x && Str(x["_id"]) is { Length: > 0 } iid && Str(x["_tpl"]) is { Length: > 0 } tpl)
                items.Add(new LoadoutItem(iid, tpl, Str(x["parentId"]), Str(x["slotId"]), x["location"] is not null, ParseLoc(x["location"]), ParseCount(x["upd"])));
        }
        return items;
    }

    /// <summary>location {x, y, r}: r는 0/1 또는 "Horizontal"/"Vertical". 숫자 칸이 아니면(옛 세트·주머니 번호) null.</summary>
    private static GridLoc? ParseLoc(JsonNode? n)
    {
        if (n is not JsonObject o) return null;
        var x = Num(o["x"], -1); var y = Num(o["y"], -1);
        if (x < 0 || y < 0 || x > 100 || y > 100) return null;
        var r = o["r"] is JsonValue rv && (rv.TryGetValue<string>(out var rs) ? string.Equals(rs, "Vertical", StringComparison.OrdinalIgnoreCase) || rs == "1" : Num(rv, 0) >= 1);
        return new GridLoc((int)x, (int)y, r);
    }

    private static int? ParseCount(JsonNode? upd) =>
        upd is JsonObject u && Num(u["StackObjectsCount"], -1) is var c and >= 1 ? (int)Math.Min(c, 100000) : null;

    internal static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    /// <summary>숫자 칸(코드로 만든 JsonValue는 int로 들어 있어 double로 바로 안 읽힌다 → long도 본다).</summary>
    internal static double Num(JsonNode? n, double def)
    {
        if (n is not JsonValue v) return def;
        if (v.TryGetValue<double>(out var d)) return double.IsFinite(d) ? d : def;
        if (v.TryGetValue<long>(out var l)) return l;
        if (v.TryGetValue<int>(out var i)) return i;
        return def;
    }
}
