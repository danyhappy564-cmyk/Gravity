using System.Reflection;
using HarmonyLib;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Generators.Loot;
using SPTarkov.Server.Core.Models.Enums;

namespace Gravity.Gear;

/// <summary>
/// 1.3.0 외부 제보 #209(주사기·의약품이 주머니에 정리 안 된 채 들어감): SPT는 소모품을 종류와 상관없이 주머니 → 조끼 → 가방 순서로 넣는다.
/// 실제 게임 봇은 종류마다 넣는 칸이 다르다(PMC 의약품은 조끼, 진통제는 가방, 낱개 탄은 주머니) → 그 비율로 첫 칸을 굴리고 나머지는 예비로 둔다.
/// </summary>
public static class GearPlacement
{
    private const EquipmentSlots V = EquipmentSlots.TacticalVest, P = EquipmentSlots.Pockets, B = EquipmentSlots.Backpack;

    private static readonly Dictionary<string, (EquipmentSlots Slot, double W)[]> Pmc = new(StringComparer.Ordinal)
    {
        ["HealingItems"] = [(V, 99), (B, 1), (P, 0)], ["StimItems"] = [(V, 87), (B, 13), (P, 0)], ["DrugItems"] = [(B, 100), (V, 0), (P, 0)]
    };
    private static readonly Dictionary<string, (EquipmentSlots Slot, double W)[]> Scav = new(StringComparer.Ordinal)
    {
        ["HealingItems"] = [(B, 53), (V, 36), (P, 11)], ["StimItems"] = [(B, 41), (V, 37), (P, 22)], ["DrugItems"] = [(B, 42), (V, 35), (P, 23)],
        ["FoodItems"] = [(V, 45), (B, 40), (P, 15)], ["DrinkItems"] = [(B, 69), (V, 27), (P, 4)]
    };
    private static readonly Dictionary<string, (EquipmentSlots Slot, double W)[]> Raider = new(StringComparer.Ordinal)
    {
        ["HealingItems"] = [(V, 100), (P, 0), (B, 0)], ["StimItems"] = [(B, 100), (V, 0), (P, 0)], ["DrugItems"] = [(B, 100), (V, 0), (P, 0)]
    };
    private static readonly Dictionary<string, (EquipmentSlots Slot, double W)[]> Rogue = new(StringComparer.Ordinal)
    {
        ["HealingItems"] = [(V, 73), (P, 27), (B, 0)], ["StimItems"] = [(P, 83), (B, 17), (V, 0)], ["DrugItems"] = [(B, 100), (V, 0), (P, 0)]
    };

    /// <summary>소모품 종류를 넣을 칸 순서. have = 봇이 가진 칸. 표가 없는 봇·종류이거나 칸이 하나뿐이면 null(SPT 순서 그대로).</summary>
    /// <param name="roll">0~1 난수: 첫 칸을 비율대로 고른다. 나머지는 비율이 큰 순서.</param>
    public static HashSet<EquipmentSlots>? Order(string roleId, string? lootType, IReadOnlyCollection<EquipmentSlots> have, double roll)
    {
        if (lootType == null || have.Count < 2) return null;
        var table = roleId switch { "usec" or "bear" => Pmc, "scav" => Scav, "raider" => Raider, "rogue" => Rogue, _ => null };
        if (table == null || !table.TryGetValue(lootType, out var rows)) return null;
        var can = rows.Where(r => have.Contains(r.Slot)).ToList();
        if (can.Count == 0) return null;
        var left = Math.Clamp(roll, 0, 1) * can.Sum(r => r.W);
        var first = can[0].Slot;
        foreach (var r in can) { first = r.Slot; if (left < r.W) break; left -= r.W; }
        if (can.Sum(r => r.W) <= 0) first = can[0].Slot;
        var order = new HashSet<EquipmentSlots> { first };
        foreach (var r in can.OrderByDescending(r => r.W)) order.Add(r.Slot);
        foreach (var s in have) order.Add(s);
        return order;
    }

    /// <summary>낱개 탄: 스캐브는 조끼, 나머지는 주머니 먼저. 가방은 마지막 예비.</summary>
    public static HashSet<EquipmentSlots> Loose(string roleId) => roleId == "scav" ? [V, P, B] : [P, V, B];

    /// <summary>여분 탄창: 권총 것은 주머니, 나머지는 조끼 먼저. 가방은 마지막 예비.</summary>
    public static HashSet<EquipmentSlots> Mags(bool pistol) => pistol ? [P, V, B] : [V, P, B];

    /// <summary>방금 SPT가 목록을 꺼낸 소모품 종류(GearLootPatch가 적음). SPT는 목록을 꺼낸 바로 다음에 그 목록을 봇에게 넣는다.</summary>
    [ThreadStatic] internal static string? LastLoot;
}

/// <summary>소모품을 봇에게 넣기 직전: Gravity가 장비를 맡은 봇이면 넣을 칸 순서를 종류에 맞게 바꾼다.</summary>
public class GearPlacementPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotLootGenerator), "AddLootFromPool");

    [PatchPrefix]
    public static void Prefix(ref HashSet<EquipmentSlots> equipmentSlots)
    {
        var type = GearPlacement.LastLoot;
        GearPlacement.LastLoot = null;
        if (type == null || GearRuntime.Current is not { } c || equipmentSlots == null) return;
        try
        {
            if (GearPlacement.Order(c.Pick.RoleId, type, equipmentSlots, Random.Shared.NextDouble()) is { } order) equipmentSlots = order;
        }
        catch (Exception ex) { GearRuntime.LastError = ex.Message; }
    }
}
