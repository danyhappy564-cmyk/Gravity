using System.Runtime.CompilerServices;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;

namespace Gravity.Gear;

using SlotTable = Dictionary<MongoId, Dictionary<string, BotModSlotWeights>>;

/// <summary>
/// 2.0.0(SPT 5.0): 봇 자료의 칸별 실제 비율 표(modWeights)가 있는 칸은 SPT가 확률표(WeaponModsChances)를 보지 않는다.
/// - 사용자가 확률을 정하는 칸(조준경·소염기·전술 장치·손잡이·개머리판·마운트)은 표에서 빼 Gravity 확률과 '항상'이 그대로 듣게 한다.
/// - 총열·핸드가드·총몸 같은 뼈대 칸은 남긴다. 서로 맞는 조합으로 고르게 하는 정보라, 다 빼면 안 맞는 총열이 들어간다(12-19: PMC 240명에 충돌 37).
/// 봇 복제본은 DB 표를 함께 가리키므로 원본은 고치지 않고 새 표로 바꿔 끼운다.
/// </summary>
public static class LiveModWeights
{
    private static readonly string[] Managed = ["mod_scope", "mod_muzzle", "mod_tactical", "mod_foregrip", "mod_stock", "mod_mount"];
    private static readonly ConditionalWeakTable<SlotTable, SlotTable> Cache = new();

    internal static bool IsManaged(string slot) => Managed.Any(p => slot.StartsWith(p, StringComparison.OrdinalIgnoreCase));

    /// <param name="chances">뼈대 칸 중 사용자가 확률을 정한 것(칸 이름 → %). 그 칸은 고르는 무게는 두고 채우는 비율만 바꾼다.</param>
    public static SlotTable? Tune(SlotTable? live, IEnumerable<KeyValuePair<string, double>>? chances = null)
    {
        if (live == null) return null;
        var kept = Cache.GetValue(live, static src => src.ToDictionary(kv => kv.Key, kv => kv.Value.Where(s => !IsManaged(s.Key)).ToDictionary(s => s.Key, s => s.Value)));
        var set = chances?.Where(kv => kv.Key.StartsWith("mod_", StringComparison.Ordinal) && !IsManaged(kv.Key)).ToList();
        if (set is not { Count: > 0 }) return kept;
        var res = new SlotTable(kept);
        foreach (var (parent, slots) in kept)
        {
            Dictionary<string, BotModSlotWeights>? copy = null;
            foreach (var (slot, p) in set)
            {
                if (!slots.TryGetValue(slot, out var w)) continue;
                copy ??= new(slots);
                var filled = w.Items.Values.Sum();
                if (filled <= 0) copy.Remove(slot);   // 실제로 채워진 적 없는 칸 → 확률표로
                else copy[slot] = p <= 0 ? new BotModSlotWeights { Empty = 1 } : new BotModSlotWeights { Items = w.Items, Empty = p >= 100 ? 0 : filled * (100 - p) / p };
            }
            if (copy != null) res[parent] = copy;
        }
        return res;
    }
}
