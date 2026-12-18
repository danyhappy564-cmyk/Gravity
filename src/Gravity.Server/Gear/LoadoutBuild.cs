using System.Reflection;
using HarmonyLib;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Generators.Bot;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Bots;

namespace Gravity.Gear;

/// <summary>
/// AppleTree 세트의 조립품을 봇에게 그대로 붙인다. SPT는 칸마다 부품을 새로 고르므로, 세트가 정한 칸이면 그 고르기를 건너뛰고
/// 세트에 저장된 부품 나무를 새 id로 달아 준다. 칸 이름으로 찾으므로 주무기 두 칸에 같은 총을 다르게 조립해도 섞이지 않는다.
/// </summary>
public static class LoadoutBuild
{
    /// <summary>이번 봇의 칸별 조립품(뿌리가 [0]). 세트를 입힐 때 채우고 봇 생성이 끝나면 비운다.</summary>
    [ThreadStatic] internal static Dictionary<string, List<Item>>? Current;

    /// <summary>이 칸에 쓸 조립품. 세트가 정한 칸이 아니거나 뿌리 아이템이 다르면 null.</summary>
    internal static List<Item>? For(string? slot, MongoId rootTpl) =>
        slot != null && Current?.GetValueOrDefault(slot) is { Count: > 1 } b && b[0].Template == rootTpl ? b : null;

    /// <summary>조립품의 부품을 rootId 아래에 새 id로 붙인다. 게임 자료에 없는 부품과 그 아래는 건너뛴다.</summary>
    /// <param name="upd">부품의 내구도 등 추가 값.</param>
    /// <param name="added">부품을 하나 붙인 뒤 부른다(원통 탄창의 탄 채우기).</param>
    internal static void Attach(List<Item> build, string rootId, List<Item> items, Func<MongoId, TemplateItem?> template,
        Func<TemplateItem, Upd?> upd, Action<MongoId, TemplateItem>? added = null)
    {
        var ids = new Dictionary<string, string>(StringComparer.Ordinal) { [build[0].Id.ToString()] = rootId };
        foreach (var part in build.Skip(1))
        {
            if (part.ParentId == null || !ids.TryGetValue(part.ParentId, out var parent) || template(part.Template) is not { } t) continue;
            var id = new MongoId();
            ids[part.Id.ToString()] = id.ToString();
            items.Add(new Item { Id = id, Template = part.Template, ParentId = parent, SlotId = part.SlotId, Upd = upd(t) });
            added?.Invoke(id, t);
        }
    }

    internal static TemplateItem? Template(MongoId id) => GearRuntime.Templates?.GetValueOrDefault(id);
}

/// <summary>방어구·헬멧 등: 세트가 정한 칸이면 부품 고르기 대신 세트 조립품.</summary>
public class LoadoutEquipBuildPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(BotEquipmentModGenerator), nameof(BotEquipmentModGenerator.GenerateModsForEquipment));

    [PatchPrefix]
    public static bool Prefix(List<Item> equipment, string parentId, TemplateItem parentTemplate, GenerateEquipmentProperties settings, ref List<Item> __result)
    {
        // 이 함수는 부품마다 자신을 다시 부른다 → 뿌리 아이템 하나만 있는 첫 호출만 바꾼다
        if (LoadoutBuild.Current == null || equipment is not [var root] || root.Id.ToString() != parentId || GearMagPatch.Helper is not { } helper) return true;
        try
        {
            if (LoadoutBuild.For(settings.RootEquipmentSlot.ToString(), parentTemplate.Id) is not { } build) return true;
            // 이미 입은 것과 같이 못 다는 부품이 있으면 SPT가 새로 고르게 둔다
            if (settings.Inventory?.Items is { } worn && build.Skip(1).Any(p => helper.IsItemIncompatibleWithCurrentItems(worn, p.Template, p.SlotId ?? "").Incompatible == true)) return true;
            LoadoutBuild.Attach(build, parentId, equipment, LoadoutBuild.Template, t => helper.GenerateExtraPropertiesForItem(t, settings.BotData?.Role));
            __result = equipment;
            return false;
        }
        catch (Exception ex) { GearRuntime.LastError = ex.Message; if (equipment.Count > 1) equipment.RemoveRange(1, equipment.Count - 1); return true; }
    }
}

/// <summary>총: 세트가 정한 칸이면 부품 고르기 대신 세트 조립품. 탄창 채우기·약실 탄은 SPT가 이어서 한다.</summary>
public class LoadoutWeaponBuildPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(BotEquipmentModGenerator), nameof(BotEquipmentModGenerator.GenerateModsForWeapon));

    [PatchPrefix]
    public static bool Prefix(BotEquipmentModGenerator __instance, GenerateWeaponRequest request, ref List<Item> __result)
    {
        if (LoadoutBuild.Current == null || request?.Weapon is not [var root] || root.Id.ToString() != request.WeaponId || request.ParentTemplate == null
            || GearMagPatch.Helper is not { } helper) return true;
        var items = request.Weapon;
        try
        {
            if (LoadoutBuild.For(root.SlotId, request.ParentTemplate.Id) is not { } build) return true;
            LoadoutBuild.Attach(build, request.WeaponId!, items, LoadoutBuild.Template, t => helper.GenerateExtraPropertiesForItem(t, request.BotData?.Role),
                (id, t) =>
                {
                    // 원통 탄창(리볼버 등)은 탄이 camora 칸에 들어가 탄창 채우기가 닿지 않는다
                    if (GearMagPatch.MagHelper is { } mh && LoadoutBuild.Template(t.Parent)?.Name is { } kind && mh.MagazineIsCylinderRelated(kind) && request.ModPool != null)
                        __instance.FillCamora(items, request.ModPool, id.ToString(), t);
                });
            __result = items;
            return false;
        }
        catch (Exception ex) { GearRuntime.LastError = ex.Message; if (items.Count > 1) items.RemoveRange(1, items.Count - 1); return true; }
    }
}
