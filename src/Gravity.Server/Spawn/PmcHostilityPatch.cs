using System.Reflection;
using Gravity.Core;
using HarmonyLib;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Services.InRaid;

namespace Gravity.Spawn;

/// <summary>
/// 2.0.5(#300): SPT 5.0의 20레벨 이하 그라운드 제로(sandbox) 맵 자료에는 PMC 적대 표가 없다. SPT는 이미 있는 항목에만
/// pmc.json 값을 넣으므로(AdjustBotHostilitySettings) 그 맵의 USEC와 BEAR는 적대 값을 받지 못한다.
/// 빠진 PMC 항목만 같은 지형(sandbox_high)에서 복제해 두면 바로 뒤에 SPT가 사용자의 pmc.json 값을 채운다.
/// </summary>
public static class PmcHostility
{
    public const string DonorMap = "sandbox_high";
    private static readonly string[] PmcRoles = ["pmcUSEC", "pmcBEAR"];

    /// <summary>빠진 PMC 항목을 넣고 넣은 이름을 돌려준다. 있는 항목과 원본(donor)은 건드리지 않는다.</summary>
    public static IReadOnlyList<string> Fill(LocationBase? location, LocationBase? donor)
    {
        if (location?.BotLocationModifier is not { } target || donor?.BotLocationModifier?.AdditionalHostilitySettings is not { } source) return [];
        var list = target.AdditionalHostilitySettings?.ToList() ?? [];
        List<string> added = [];
        foreach (var role in PmcRoles)
        {
            if (Find(list, role) is not null || Find(source, role) is not { } entry) continue;
            list.Add(entry with
            {
                AlwaysEnemies = [.. entry.AlwaysEnemies ?? []], // SPT가 null 검사 없이 여기에 더한다
                AlwaysFriends = entry.AlwaysFriends is null ? null : [.. entry.AlwaysFriends],
                Neutral = entry.Neutral is null ? null : [.. entry.Neutral],
                Warn = entry.Warn?.ToList(),
                ChancedEnemies = entry.ChancedEnemies?.Select(x => x with { }).ToList(),
            });
            added.Add(role);
        }
        if (added.Count > 0) target.AdditionalHostilitySettings = list;
        return added;
    }

    private static AdditionalHostilitySettings? Find(IEnumerable<AdditionalHostilitySettings> list, string role) =>
        list.FirstOrDefault(x => string.Equals(x?.BotRole, role, StringComparison.OrdinalIgnoreCase));
}

/// <summary>SPT가 pmc.json의 적대 값을 레이드 맵에 넣기 직전에 빠진 PMC 항목을 만든다. Gravity가 관리하지 않는 맵에도 적용한다.</summary>
public class PmcHostilityPatch : AbstractPatch
{
    internal static Func<LocationBase?>? Donor;
    internal static Action<string>? Info, Warn;

    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(LocationLifecycleService), "AdjustBotHostilitySettings");

    [PatchPrefix]
    public static void Prefix(LocationBase location)
    {
        try
        {
            var added = PmcHostility.Fill(location, Donor?.Invoke());
            if (added.Count > 0) Info?.Invoke($"{GravityInfo.Tag} {location.Id}: {L.T("SPT 맵 자료에 없는 PMC 적대 항목을 채움", "added the PMC hostility entries missing from the SPT map data")} ({string.Join(", ", added)})");
        }
        catch (Exception ex) { Warn?.Invoke($"{GravityInfo.Tag} {L.T("PMC 적대 항목을 채우지 못함", "could not add the PMC hostility entries")}: {ex.Message}"); }
    }
}
