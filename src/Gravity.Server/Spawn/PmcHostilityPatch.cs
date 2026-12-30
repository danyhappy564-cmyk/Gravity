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
            list.Add(FactionHostility.Copy(entry));
            added.Add(role);
        }
        if (added.Count > 0) target.AdditionalHostilitySettings = list;
        return added;
    }

    /// <summary>SPT가 비우기 전의 PMC 확률 목록(맵 자료). 역할 이름 → 상대별 확률.</summary>
    public static Dictionary<string, List<ChancedEnemy>> MapChances(LocationBase? location)
    {
        var kept = new Dictionary<string, List<ChancedEnemy>>(StringComparer.OrdinalIgnoreCase);
        if (location?.BotLocationModifier?.AdditionalHostilitySettings is not { } list) return kept;
        foreach (var role in PmcRoles)
            if (Find(list, role)?.ChancedEnemies is { } chances) kept[role] = chances.Select(x => x with { }).ToList();
        return kept;
    }

    /// <summary>
    /// 2.0.6: SPT는 PMC의 확률 목록을 비우고 pmc.json의 PMC 두 줄만 다시 넣는다. 맵 자료에 있던 스캐브(assault·assaultGroup, 맵마다 70~100%)가 사라져
    /// 게임이 봇 기본값인 '경고'로 판정하고, PMC가 스캐브를 먼저 쏘지 않는다. pmc.json이 정하지 않은 상대만 맵 값으로 되돌린다.
    /// pmc.json·다른 모드가 정한 상대(확률·항상 적·항상 친구)는 그대로 둔다. 넣은 상대 이름을 돌려준다.
    /// </summary>
    public static IReadOnlyList<string> RestoreMapChances(LocationBase? location, IReadOnlyDictionary<string, List<ChancedEnemy>>? kept)
    {
        if (kept is null || location?.BotLocationModifier?.AdditionalHostilitySettings is not { } list) return [];
        HashSet<string> back = [];
        foreach (var (role, chances) in kept)
        {
            if (Find(list, role) is not { } entry) continue;
            foreach (var c in chances)
            {
                if (entry.AlwaysEnemies?.Contains(c.Role) == true || entry.AlwaysFriends?.Contains(c.Role) == true) continue;
                if (entry.ChancedEnemies?.Any(x => x.Role == c.Role) == true) continue;
                (entry.ChancedEnemies ??= []).Add(c with { });
                back.Add($"{c.Role} {c.EnemyChance}%");
            }
        }
        return [.. back];
    }

    private static AdditionalHostilitySettings? Find(IEnumerable<AdditionalHostilitySettings> list, string role) =>
        list.FirstOrDefault(x => string.Equals(x?.BotRole, role, StringComparison.OrdinalIgnoreCase));
}

/// <summary>SPT가 pmc.json의 적대 값을 레이드 맵에 넣기 직전에 빠진 PMC 항목을 만들고, 넣은 뒤에 SPT가 지운 상대를 되돌린다. Gravity가 관리하지 않는 맵에도 적용한다.</summary>
public class PmcHostilityPatch : AbstractPatch
{
    internal static Func<LocationBase?>? Donor;
    internal static Action<string>? Info, Warn;
    /// <summary>2.0.7: 지금 쓸 적대 관계 설정(적대 관계 화면).</summary>
    internal static Func<HostilityPlan>? Plan;
    /// <summary>2.0.7: SAIN(5.0.0-rc4 이상)이 봇끼리 관계를 정하는 판이면 true — 게임 자료에서 사라진 값만 되살리고 관계는 건드리지 않는다.</summary>
    internal static Func<bool>? HandedOver;
    /// <summary>화면에 보여 줄 기본값을 셀 때(기록 없이, 사용자가 정한 짝 없이).</summary>
    [ThreadStatic] internal static bool Preview;
    private static HostilityPlan Now => Preview ? HostilityPlan.Default : Plan?.Invoke() ?? HostilityPlan.Default;
    private static void Say(string text) { if (!Preview) Info?.Invoke(text); }

    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(LocationLifecycleService), "AdjustBotHostilitySettings");

    [PatchPrefix]
    public static void Prefix(LocationBase location, out Dictionary<string, List<ChancedEnemy>>? __state)
    {
        __state = null;
        try
        {
            if (Now.Mode == HostilityPlan.Off || Gravity.Core.SeasonBackport.LeftAlone(location?.Id)) return;
            var added = PmcHostility.Fill(location, Donor?.Invoke());
            if (added.Count > 0) Say($"{GravityInfo.Tag} {location.Id}: {L.T("SPT 맵 자료에 없는 PMC 적대 항목을 채움", "added the PMC hostility entries missing from the SPT map data")} ({string.Join(", ", added)})");
            __state = PmcHostility.MapChances(location);
        }
        catch (Exception ex) { Warn?.Invoke($"{GravityInfo.Tag} {L.T("PMC 적대 항목을 채우지 못함", "could not add the PMC hostility entries")}: {ex.Message}"); }
    }

    [PatchPostfix]
    public static void Postfix(LocationBase location, Dictionary<string, List<ChancedEnemy>>? __state)
    {
        try
        {
            var plan = Now;
            if (plan.Mode == HostilityPlan.Off || Gravity.Core.SeasonBackport.LeftAlone(location?.Id)) return;
            var back = PmcHostility.RestoreMapChances(location, __state);
            if (back.Count > 0) Say($"{GravityInfo.Tag} {location.Id}: {L.T("PMC가 스캐브를 적으로 볼 확률을 맵 값으로 되돌림", "restored the map's chance for PMCs to be hostile to scavs")} ({string.Join(", ", back)})");
            if (!Preview && HandedOver?.Invoke() == true) return;
            var filled = FactionHostility.FillGaps(location);
            if (filled.Count > 0) Say($"{GravityInfo.Tag} {location.Id}: {L.T("맵 자료에 안 적힌 적대 관계를 채움", "filled hostility the map data leaves out")} ({string.Join(", ", filled)})");
            var own = Preview ? [] : FactionHostility.Apply(location, plan, () => Random.Shared.Next(100));
            if (own.Count > 0) Say($"{GravityInfo.Tag} {location.Id}: {L.T("직접 정한 적대 관계", "your own bot relations")} ({string.Join(", ", own)})");
        }
        catch (Exception ex) { Warn?.Invoke($"{GravityInfo.Tag} {L.T("봇끼리의 적대 관계를 맞추지 못함", "could not set the relations between bots")}: {ex.Message}"); }
    }
}
