using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;

namespace Gravity.Gear;

/// <summary>
/// 2.0.4 #294 PMC 전리품에 "레이드에서 발견" 표시(gear.pmcLootFir, 기본 끔): PMC 봇의 가방·주머니 격자 안 물건에 표시를 붙인다.
/// 게임은 봇을 만들 때 스캐브 진영만 표시를 붙이고 PMC는 모두 지우므로(LocalGame → Profile.SetSpawnedInSession), 클라이언트가 여기서 붙인 표시를 되살린다(PmcLootFirPatch).
/// 총·방어구·방탄판·탄창·탄은 봇이 쓰던 장비라 붙이지 않는다.
/// </summary>
public static class LootMark
{
    private static readonly string[] Holders = ["Backpack", "Pockets"];

    public static bool Eligible(ItemInfo? i) =>
        i != null && !i.Weapon && !i.Plate && i.ArmorClass <= 0 && i.Section is not ("weapons" or "armor" or "ammo") && !(i.Section == "parts" && i.Slot == "magazine");

    /// <returns>표시를 붙인 물건 수(그 안의 부품까지).</returns>
    public static int Apply(List<Item> items, string? equipmentId, Func<string, ItemInfo?> info)
    {
        if (string.IsNullOrEmpty(equipmentId)) return 0;
        var kids = items.Where(i => i.ParentId != null).ToLookup(i => i.ParentId!);
        int n = 0;
        foreach (var holder in items.Where(i => i.ParentId == equipmentId && Holders.Contains(i.SlotId)))
        {
            // 격자 안 물건만(위치가 있는 것). 가방·주머니의 부착 자리는 위치가 없다.
            var open = new Stack<Item>(kids[holder.Id.ToString()].Where(i => i.Location != null));
            for (int guard = 0; open.Count > 0 && guard < 2000; guard++)
            {
                var it = open.Pop();
                if (!Eligible(info(it.Template.ToString()))) continue;
                (it.Upd ??= new Upd()).SpawnedInSession = true;
                n++;
                foreach (var k in kids[it.Id.ToString()]) open.Push(k);
            }
        }
        return n;
    }
}
