using System.Reflection;
using HarmonyLib;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Services.Bot;

namespace Gravity.Gear;

/// <summary>
/// 조끼·가방·벨트의 칸마다 정해진 "들어가는 물건"을 게임과 같은 규칙으로 지킨다.
/// SPT는 첫 칸의 규칙을 모든 칸에 쓰고(BotInventoryContainerService "Assume all grids have same limitations") 바로 위 분류만 본다.
/// 그래서 ① 약 칸·수류탄 칸에 탄창이 들어가고 ② 첫 칸이 전용이면 다른 칸까지 못 쓰고 ③ 의약품 가방에 구급상자가 못 들어간다.
/// 장비 이름을 적어 두지 않고 아이템 자료의 칸 제한을 그대로 읽으므로 어느 모드 장비든 같다.
/// </summary>
public static class GridLimits
{
    /// <summary>아이템 자료(부모 줄기를 따라 올라갈 때 쓴다). 패치를 켤 때 넣는다.</summary>
    public static IReadOnlyDictionary<MongoId, TemplateItem>? Templates { get; set; }

    /// <summary>봇이 겉에 걸치는 수납 칸만. 보안 컨테이너는 SPT가 봇 탄약 창고로 쓰므로 손대지 않는다.</summary>
    public static bool Covers(string? slot) => slot is "TacticalVest" or "Backpack" or "Pockets" or "ArmBand";

    /// <summary>아이템 자신과 그 위 분류 전부.</summary>
    public static HashSet<MongoId> Chain(MongoId tpl, IReadOnlyDictionary<MongoId, TemplateItem> templates)
    {
        var chain = new HashSet<MongoId>();
        for (var id = tpl; chain.Count < 20 && chain.Add(id) && templates.TryGetValue(id, out var t) && !string.IsNullOrEmpty(t.Parent.ToString()); id = t.Parent) { }
        return chain;
    }

    /// <summary>이 칸이 이 아이템을 받는가. 게임과 같은 규칙: 아이템 자신이나 위 분류 중 하나가 목록에 있으면 해당. 목록이 비면 제한 없음.</summary>
    public static bool Accepts(Grid? grid, HashSet<MongoId> chain)
    {
        foreach (var f in grid?.Properties?.Filters ?? [])
        {
            if (f.ExcludedFilter is { Count: > 0 } no && no.Any(chain.Contains)) return false;
            if (f.Filter is { Count: > 0 } yes && !yes.Any(chain.Contains)) return false;
        }
        return true;
    }

    public static bool Accepts(Grid? grid, MongoId tpl, IReadOnlyDictionary<MongoId, TemplateItem> templates) => Accepts(grid, Chain(tpl, templates));
}

/// <summary>봇 수납 칸이 이 물건을 받는지: 첫 칸이 아니라 칸 중 하나라도 받으면 된다.</summary>
public class GridAllowedPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotInventoryContainerService), "ItemAllowedInContainer");

    [PatchPostfix]
    public static void Postfix(BotInventoryContainerService.ContainerDetails containerDetails, List<Item>? itemAndChildren, ref bool __result)
    {
        if (GridLimits.Templates is not { } t || GearRuntime.Active() == null || itemAndChildren is not { Count: > 0 }
            || containerDetails?.ContainerDbItem?.Properties?.Grids is not { } grids || !GridLimits.Covers(containerDetails.ContainerInventoryItem?.SlotId)) return;
        var chain = GridLimits.Chain(itemAndChildren[0].Template, t);
        __result = grids.Any(g => GridLimits.Accepts(g, chain));
    }
}

/// <summary>물건을 넣는 동안만, 그 물건을 받지 않는 칸을 '찬 칸'으로 보이게 해서 건너뛰게 한다.</summary>
public class GridSkipPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotInventoryContainerService), nameof(BotInventoryContainerService.TryAddItemToBotContainer));

    [PatchPrefix]
    public static void Prefix(BotInventoryContainerService __instance, MongoId botId, EquipmentSlots containerName, List<Item> itemAndChildren,
        out List<BotInventoryContainerService.ContainerMapDetails>? __state)
    {
        __state = null;
        if (GridLimits.Templates is not { } t || GearRuntime.Active() == null || itemAndChildren is not { Count: > 0 } || !GridLimits.Covers(containerName.ToString())) return;
        if (__instance.GetBotContainer(botId)?.GetValueOrDefault(containerName) is not { ContainerDbItem.Properties.Grids: { } grids } box) return;
        var chain = GridLimits.Chain(itemAndChildren[0].Template, t);
        int n = 0;
        foreach (var grid in grids)
        {
            if (n >= box.ContainerGridDetails.Count) break;
            var room = box.ContainerGridDetails[n++];
            if (room.GridFull || GridLimits.Accepts(grid, chain)) continue;
            room.GridFull = true;
            (__state ??= []).Add(room);
        }
    }

    [PatchFinalizer]
    public static void Finalizer(List<BotInventoryContainerService.ContainerMapDetails>? __state)
    {
        foreach (var room in __state ?? []) room.GridFull = false;
    }
}
