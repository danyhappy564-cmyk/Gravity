using System.Collections.Concurrent;
using Gravity.Shared;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;

namespace Gravity.Gear;

/// <summary>1.1.7 #108: 이번 레이드 봇 프로필 id → 야투경 유지 표시("d"·"n"·"dn"). 클라가 /gravity-client/nvg로 받아 간다.</summary>
public static class NvgPhaseStore
{
    private static readonly ConcurrentDictionary<string, string> Flags = new(StringComparer.Ordinal);
    public static void Set(string botId, string flag) => Flags[botId] = flag;
    public static Dictionary<string, string> Snapshot() => new(Flags, StringComparer.Ordinal);
    public static void Clear() => Flags.Clear();
}

/// <summary>1.1.7 #108: 생성된 봇의 헬멧 야투경을 보고 유지 표시를 남긴다.</summary>
public static class GearNvg
{
    /// <summary>헬멧(Headwear 칸) 바로 아래 mod_nvg 칸에 아이템(마운트 또는 장치)이 있는지.</summary>
    public static bool HasHelmetNvg(IEnumerable<Item>? items)
    {
        if (items == null) return false;
        var list = items as IList<Item> ?? items.ToList();
        var helmets = list.Where(i => i.SlotId == "Headwear").Select(i => i.Id.ToString()).ToHashSet(StringComparer.Ordinal);
        return helmets.Count > 0 && list.Any(i => i.SlotId == "mod_nvg" && i.ParentId != null && helmets.Contains(i.ParentId));
    }

    /// <summary>표시를 정해 저장한다(야투경 없음·확률 0이면 저장 안 함). AppleTree 세트가 헬멧을 정한 봇은 세트 그대로 두려고 남기지 않는다.</summary>
    public static void Record(string botId, double day, double night, IEnumerable<Item>? items, double u, LoadoutSet? worn = null)
    {
        if (worn != null && worn.Slots.TryGetValue("Headwear", out var head) && head.Mode != "gravity") return;
        var flag = NvgPhase.Flag(day, night, HasHelmetNvg(items), u);
        if (flag != null) NvgPhaseStore.Set(botId, flag);
    }
}
