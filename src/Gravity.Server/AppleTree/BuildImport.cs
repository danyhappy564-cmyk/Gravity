using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Gravity.AppleTree;

/// <summary>
/// 게임 장비 빌드·무기 빌드(SPT 아이템 목록)를 AppleTree 세트 JSON으로 바꾼다.
/// 세트 형식은 Gravity가 읽는 그대로(state.appletree.sets): 칸마다 items[0] = 칸 뿌리(부모 없음), 나머지는 부모 아래.
/// contents는 넣지 않는다 → Gravity가 세트 안 장비에서 탄·탄창·약·수류탄을 자동으로 읽음.
/// </summary>
public static class BuildImport
{
    /// <summary>세트가 다루지 않는 칸(Gravity와 같음): 비밀 보관함·인식표.</summary>
    private static readonly HashSet<string> Skip = new(StringComparer.Ordinal) { "SecuredContainer", "Dogtag" };
    internal static readonly HashSet<string> WeaponSlots = new(StringComparer.Ordinal) { "FirstPrimaryWeapon", "SecondPrimaryWeapon", "Holster" };
    private const int MaxItems = 400;

    /// <summary>장비 빌드: 뿌리(기본 인벤토리) 아래 장비 칸마다 한 칸. 뿌리가 없으면 null.</summary>
    public static JsonObject? FromEquipment(JsonArray items, string name, string source)
    {
        var list = Items(items);
        var ids = list.Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
        var root = list.FirstOrDefault(i => i.Parent == null || !ids.Contains(i.Parent));
        if (root == null || root.Slot != null && root.Parent != null) return null;
        var slots = new JsonObject();
        foreach (var top in list.Where(i => i.Parent == root.Id && i.Slot is { } s && !Skip.Contains(s)))
            if (!slots.ContainsKey(top.Slot!)) slots[top.Slot!] = Tree(list, top);
        return slots.Count == 0 ? null : Set(name, source, slots);
    }

    /// <summary>무기 빌드: 뿌리 = 무기. slot은 FirstPrimaryWeapon·SecondPrimaryWeapon·Holster 중 하나.</summary>
    public static JsonObject? FromWeapon(JsonArray items, string name, string slot, string source)
    {
        if (!WeaponSlots.Contains(slot)) return null;
        var list = Items(items);
        var ids = list.Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
        var root = list.FirstOrDefault(i => i.Parent == null || !ids.Contains(i.Parent));
        if (root == null) return null;
        return Set(name, source, new JsonObject { [slot] = Tree(list, root) });
    }

    /// <summary>세트 id = "g" + (이름·출처)의 SHA-1 앞 8자리: 같은 빌드를 다시 가져오면 같은 id.</summary>
    public static string IdFor(string name, string source)
    {
        var h = SHA1.HashData(Encoding.UTF8.GetBytes(source + "\n" + name));
        return "g" + Convert.ToHexString(h, 0, 4).ToLowerInvariant();
    }

    private static JsonObject Set(string name, string source, JsonObject slots) => new()
    {
        ["id"] = IdFor(name, source),
        ["name"] = name.Length > 64 ? name[..64] : name,
        ["side"] = "any",
        ["source"] = source,
        ["slots"] = slots,
    };

    private sealed record It(string Id, string Tpl, string? Parent, string? Slot, JsonNode? Location);

    private static List<It> Items(JsonArray items)
    {
        var l = new List<It>();
        foreach (var n in items)
            if (n is JsonObject o && S(o["_id"]) is { Length: > 0 } id && S(o["_tpl"]) is { Length: > 0 } tpl)
                l.Add(new It(id, tpl, S(o["parentId"]), S(o["slotId"]), o["location"]));
        return l;
    }

    /// <summary>top과 그 아래 전부(너비 우선, 최대 400개). top은 부모·칸 없이.</summary>
    private static JsonObject Tree(List<It> all, It top)
    {
        var arr = new JsonArray { new JsonObject { ["_id"] = top.Id, ["_tpl"] = top.Tpl } };
        var seen = new HashSet<string>(StringComparer.Ordinal) { top.Id };
        var queue = new Queue<string>();
        queue.Enqueue(top.Id);
        while (queue.Count > 0 && arr.Count < MaxItems)
        {
            var p = queue.Dequeue();
            foreach (var c in all)
            {
                if (c.Parent != p || !seen.Add(c.Id)) continue;
                var o = new JsonObject { ["_id"] = c.Id, ["_tpl"] = c.Tpl, ["parentId"] = c.Parent, ["slotId"] = c.Slot };
                if (c.Location is JsonObject loc) o["location"] = loc.DeepClone();
                else if (c.Location is JsonValue lv) o["location"] = lv.DeepClone();
                arr.Add(o);
                queue.Enqueue(c.Id);
                if (arr.Count >= MaxItems) break;
            }
        }
        return new JsonObject { ["items"] = arr };
    }

    private static string? S(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
}
