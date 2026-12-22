using System.Reflection;
using Gravity.Core;
using HarmonyLib;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Controllers;

namespace Gravity.Spawn;

/// <summary>
/// 2.0.0 블랙아웃 랩 (연구소): 클라가 맵 목록(/client/locations)을 받기 직전에 다음 랩 판의 블랙아웃 여부를 굴린다.
/// 클라는 게임 시작 때와 레이드가 끝날 때마다 목록을 다시 받으므로 랩 (연구소) 판마다 따로 굴린 셈이 된다(kb 11.26).
/// </summary>
public class DarkLabPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(LocationController), nameof(LocationController.GenerateAll));

    [PatchPrefix]
    public static void Prefix() => GravityRuntime.Instance?.RollDarkLab();
}
