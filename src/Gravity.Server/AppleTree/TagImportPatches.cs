using System.Reflection;
using System.Text.Json.Nodes;
using Gravity.Core;
using HarmonyLib;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.PresetBuild;
using SPTarkov.Server.Core.Models.Enums;

namespace Gravity.AppleTree;

/// <summary>
/// 게임 장비 화면에서 빌드를 저장할 때(client/builds/equipment/save · client/builds/weapon/save):
/// 이름이 이름표("AT ")로 시작하면 AppleTree 세트로 Gravity 설정에 넣고 저장한다. 이름표가 없으면 아무것도 안 한다.
/// </summary>
public static class TagImportPatches
{
    internal static Action<string>? Log { get; set; }
    private static bool _on;

    public static void Enable()
    {
        if (_on) return;
        new SaveEquipmentPatch().Enable();
        new SaveWeaponPatch().Enable();
        _on = true;
    }

    /// <summary>저장된 빌드 하나 처리. 바뀌어서 Gravity 설정을 저장했으면 true.</summary>
    internal static bool OnBuildSaved(string? name, IEnumerable<Item>? items, bool weapon)
    {
        if (string.IsNullOrEmpty(name) || items is null || !AppleTreeInfo.On) return false;
        var rt = GravityRuntime.Instance;
        if (rt is null) return false;
        var state = rt.Store.RawState?.DeepClone() as JsonObject ?? new JsonObject();
        // 이름표 확인을 먼저(대부분의 저장은 이름표가 없음 → 변환 없이 끝)
        var tag = state["appletree"]?["tag"] is JsonValue tv && tv.TryGetValue<string>(out var t) ? t : TagImport.DefaultTag;
        if (tag.Length == 0 || !name.StartsWith(tag, StringComparison.Ordinal)) return false;
        var list = items.ToList();
        var json = ProfileBuilds.ToJson(list);
        var built = weapon
            ? BuildImport.FromWeapon(json, name, SlotFor(list.FirstOrDefault()?.Template.ToString()), "tag")
            : BuildImport.FromEquipment(json, name, "tag");
        if (!TagImport.Apply(state, name, built)) return false;
        var saved = rt.Store.Save(state);
        Log?.Invoke(saved.Ok
            ? $"{AppleTreeInfo.Tag} " + Gravity.L.T($"게임에서 저장한 '{name}'을(를) 세트로 넣었습니다", $"imported '{name}' as a set")
            : $"{AppleTreeInfo.Tag} " + Gravity.L.T($"'{name}' 세트 저장 실패", $"failed to save set '{name}'") + $": {saved.Error}");
        return saved.Ok;
    }

    /// <summary>무기 빌드가 들어갈 칸: 권총·리볼버면 Holster, 아니면 FirstPrimaryWeapon.</summary>
    internal static string SlotFor(string? tpl)
    {
        var tpls = Gravity.Gear.GearRuntime.Templates;
        if (tpls is null || tpl is null || !MongoId.IsValidMongoId(tpl)) return "FirstPrimaryWeapon";
        var id = new MongoId(tpl);
        for (int i = 0; i < 16 && tpls.TryGetValue(id, out var t); i++)
        {
            if (t.Parent == BaseClasses.PISTOL || t.Parent == BaseClasses.REVOLVER || t.Parent == BaseClasses.REVOLVER_PISTOL) return "Holster";
            id = t.Parent;
        }
        return "FirstPrimaryWeapon";
    }

    public class SaveEquipmentPatch : AbstractPatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BuildController), nameof(BuildController.SaveEquipmentBuild));

        [PatchPostfix]
        public static void Postfix(PresetBuildActionRequestData request)
        {
            try { OnBuildSaved(request?.Name, request?.Items, false); }
            catch (Exception ex) { Log?.Invoke($"{AppleTreeInfo.Tag} " + Gravity.L.T("장비 빌드 가져오기 오류", "equipment import error") + $": {ex.Message}"); }
        }
    }

    public class SaveWeaponPatch : AbstractPatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BuildController), nameof(BuildController.SaveWeaponBuild));

        [PatchPostfix]
        public static void Postfix(PresetBuildActionRequestData request)
        {
            try { OnBuildSaved(request?.Name, request?.Items, true); }
            catch (Exception ex) { Log?.Invoke($"{AppleTreeInfo.Tag} " + Gravity.L.T("무기 빌드 가져오기 오류", "weapon import error") + $": {ex.Message}"); }
        }
    }
}
