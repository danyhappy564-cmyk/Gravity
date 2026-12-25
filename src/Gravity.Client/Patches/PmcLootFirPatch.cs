#if SPT5
using System;
using System.Collections.Generic;
using System.Reflection;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using SPT.Reflection.Patching;

namespace Gravity.Client.Patches
{
    /// <summary>
    /// 2.0.4 #294: 서버가 PMC 봇의 가방·주머니 물건에 붙인 "레이드에서 발견" 표시를 살린다(웹 gear.pmcLootFir, 기본 끔 → 서버가 표시를 안 붙이므로 아무 일도 없음).
    /// 게임은 봇을 만들 때 Profile.SetSpawnedInSession(진영 == 스캐브)로 모든 물건의 표시를 덮어쓴다 → 지우기 앞에서 표시된 물건을 적어 두고 뒤에서 되돌린다.
    /// </summary>
    internal sealed class PmcLootFirPatch : ModulePatch
    {
        private static readonly EquipmentSlot[] Holders = { EquipmentSlot.Backpack, EquipmentSlot.Pockets };

        protected override MethodBase GetTargetMethod() =>
            typeof(Profile).GetMethod(nameof(Profile.SetSpawnedInSession), BindingFlags.Instance | BindingFlags.Public)!;

        [PatchPrefix]
        private static void Prefix(Profile __instance, bool value, out List<Item>? __state)
        {
            __state = null;
            try
            {
                if (value || Plugin.LastHello?.Compatible != true || __instance?.Info?.Settings?.Role.IsPmcBot() != true) return;
                var main = Singleton<GameWorld>.Instance?.MainPlayer;
                if (main != null && main.ProfileId == __instance.Id) return;
                var eq = __instance.Inventory?.Equipment;
                if (eq == null) return;
                foreach (var slot in Holders)
                {
                    var box = Cast.As<CompoundItem>(eq.GetSlot(slot)?.ContainedItem);
                    if (box == null) continue;
                    foreach (var item in box.GetAllItemsFromCollection())
                        if (item != null && !Cast.Same(item, box) && item.SpawnedInSession) (__state ??= new List<Item>()).Add(item);
                }
            }
            catch (Exception ex) { __state = null; Log.ErrorOnce("PmcLootFir", ex); }
        }

        [PatchPostfix]
        private static void Postfix(List<Item>? __state)
        {
            if (__state == null) return;
            try
            {
                foreach (var item in __state) item.SpawnedInSession = true;
                var c = RaidContext.Current;
                if (c != null) c.Diag["pmcLootFir"] = (c.Diag.TryGetValue("pmcLootFir", out var n) ? n : 0) + __state.Count;
            }
            catch (Exception ex) { Log.ErrorOnce("PmcLootFir2", ex); }
        }
    }
}
#endif
