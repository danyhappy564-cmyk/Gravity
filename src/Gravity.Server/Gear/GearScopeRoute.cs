using System.Reflection;
using HarmonyLib;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Generators.Bot;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Bots;

namespace Gravity.Gear;

/// <summary>
/// 2.0.5: '조준경 항상'인데도 조준경이 빠지던 것(1,500명 중 146명). SPT는 칸마다 부품을 따로 뽑아서
/// 레일 없는 덮개(AKM·SA58·MP5K)나 위에 얹을 조준경이 없는 마운트가 뽑히면, 또는 봇 표에 조준경 칸이 없으면(M16A1 몸통) 조준경 자리가 사라진다.
/// 총을 조립하는 동안 부품마다 '조준경까지 이어지는 칸' 하나를 정하고, 그 칸의 후보에서 이어지지 않는 부품만 뺀다. 다른 칸은 그대로 둔다.
/// </summary>
/// <param name="mods">이 봇의 부품 표(총을 조립하며 SPT가 쓰는 것과 같은 표).</param>
/// <param name="isScope">조준경 자체인가(가늠자·가늠쇠는 아님).</param>
/// <param name="filter">표에 없어 호환 목록에서 가져온 후보를 이 봇 기준(블랙리스트·티어·배율)으로 거른다: (부모, 칸, 후보).</param>
/// <param name="tier">주면 '티어 밖 길'이다: 봇 표 대신 호환 목록 전체에서 찾고, 칸마다 가장 낮은 티어 부품만 쓴다.</param>
public sealed class GearScopeRoute(Dictionary<MongoId, Dictionary<string, HashSet<MongoId>>> mods, GearItems items, Func<string, bool> isScope,
    Action<string, string, HashSet<MongoId>>? filter = null, Func<string, int>? tier = null)
{
    private readonly Dictionary<MongoId, Dictionary<string, HashSet<MongoId>>> _slots = [];
    private readonly Dictionary<MongoId, bool> _can = [];
    private readonly HashSet<MongoId> _own = [.. mods.Keys]; // 봇 표에 원래 있던 부품(이미 이 봇 기준으로 거름)

    public Dictionary<MongoId, Dictionary<string, HashSet<MongoId>>> Mods => mods;

    /// <summary>티어 밖에서 찾은 길인가.</summary>
    public bool Relaxed => tier != null;

    /// <summary>길을 고르는 순서: 조준경 칸 → 옆 레일 → 덮개·몸통 → 그 밖 → 핸드가드. 조준경 길로 쓰지 않는 칸은 -1.</summary>
    private static int Order(string slot)
    {
        var s = slot.ToLowerInvariant();
        if (s.StartsWith("mod_scope")) return 0;
        if (s is "mod_mount" or "mod_mount_000") return 1;
        if (s == "mod_reciever") return 2;
        if (s.StartsWith("mod_handguard")) return 4;
        return s.StartsWith("mod_mount") || s is "mod_gas_block" or "mod_barrel" ? 3 : -1;
    }

    /// <summary>부품의 칸: 봇 표, 없으면 다른 봇 표나 호환 목록. 표에 조준경 칸이 빠졌으면 호환 목록으로 더한다.</summary>
    private Dictionary<string, HashSet<MongoId>> Slots(MongoId id)
    {
        if (_slots.TryGetValue(id, out var known)) return known;
        var res = new Dictionary<string, HashSet<MongoId>>(StringComparer.OrdinalIgnoreCase);
        var key = id.ToString();
        bool inTable = mods.TryGetValue(id, out var table) && table != null && _own.Contains(id) && tier == null;
        if (inTable) foreach (var (slot, set) in table!) { if (set is { Count: > 0 } && Order(slot) >= 0) res[slot] = set; }
        items.CompatibleMods.TryGetValue(key, out var compat);
        var fill = inTable ? null : tier == null && items.DonorMods.TryGetValue(key, out var donor) && donor.Count > 0 ? donor : compat;
        void Add(string slot, string[] ids)
        {
            var set = ids.Where(x => x != key).Select(x => (MongoId)x).ToHashSet();
            if (set.Count > 0) filter?.Invoke(key, slot, set);
            if (set.Count > 0) res[slot] = set;
        }
        if (fill != null) foreach (var (slot, ids) in fill) if (Order(slot) >= 0) Add(slot, ids);
        if (compat != null) foreach (var (slot, ids) in compat) if (Order(slot) == 0 && !res.ContainsKey(slot)) Add(slot, ids);
        return _slots[id] = res;
    }

    /// <summary>이 부품이 조준경이거나, 그 위 어딘가에 조준경을 달 수 있는가.</summary>
    public bool Can(MongoId id, int depth = 0)
    {
        if (isScope(id.ToString())) return true;
        if (_can.TryGetValue(id, out var known)) return known;
        if (depth >= GearCompatibility.MaxDepth) return false;
        _can[id] = false; // 돌고 도는 표에서 멈춘다
        return _can[id] = Slots(id).Values.Any(set => set.Any(m => Can(m, depth + 1)));
    }

    /// <summary>이 부품에서 조준경까지 이어지는 칸 이름. 없으면 null.</summary>
    public string? Way(MongoId id) => isScope(id.ToString()) ? null : Slots(id).Where(kv => kv.Value.Any(m => Can(m)))
        .OrderBy(kv => Order(kv.Key)).ThenBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key).FirstOrDefault();

    /// <summary>길에서 쓸 후보: 이어지는 것만. '티어 밖 길'이면 그중 가장 낮은 티어만.</summary>
    private HashSet<MongoId> Pick(MongoId id, string way)
    {
        var set = Slots(id)[way].Where(m => Can(m)).ToHashSet();
        if (tier == null) return set;
        int low = set.Min(m => tier(m.ToString()));
        set.RemoveWhere(m => tier(m.ToString()) > low);
        return set;
    }

    /// <summary>
    /// 부품의 칸을 채우기 직전: 조준경으로 가는 칸이 표에 있고 반드시 채워지게 한다. 그 칸 후보의 표가 없으면 함께 채워 빈 마운트로 끝나지 않게 한다.
    /// 무게 표는 DB와 함께 쓰므로 고치지 않고 새 표를 돌려준다.
    /// </summary>
    public Dictionary<MongoId, Dictionary<string, BotModSlotWeights>>? Open(MongoId id, Dictionary<string, double>? chances, Dictionary<MongoId, Dictionary<string, BotModSlotWeights>>? weights)
    {
        if (Way(id) is not { } way) return weights;
        var set = tier == null ? Slots(id)[way] : Pick(id, way);
        if (!mods.TryGetValue(id, out var table) || table == null) mods[id] = table = new();
        if (tier != null || !table.Keys.Any(k => string.Equals(k, way, StringComparison.OrdinalIgnoreCase))) table[way] = set;
        var bare = set.Where(m => !isScope(m.ToString()) && Can(m) && !mods.ContainsKey(m)).Select(m => m.ToString()).ToList();
        if (bare.Count > 0) GearCompatibility.AddMissing(mods, bare, items);
        if (chances != null) chances[way.ToLowerInvariant()] = 100;
        if (weights == null || !weights.TryGetValue(id, out var slots) || !slots.TryGetValue(way, out var w) || w.Empty <= 0) return weights;
        var copy = new Dictionary<string, BotModSlotWeights>(slots);
        if (w.Items.Values.Sum() > 0) copy[way] = w with { Empty = 0 }; else copy.Remove(way);
        return new(weights) { [id] = copy };
    }

    /// <summary>조준경으로 가는 칸이면 이어지지 않는 후보를 뺀다. 이어지는 후보가 하나도 없으면 길에서 쓸 후보로 바꾼다. 바꿨으면 true.</summary>
    public bool Keep(MongoId parent, string slot, HashSet<MongoId> set)
    {
        if (Way(parent) is not { } way || !string.Equals(way, slot, StringComparison.OrdinalIgnoreCase)) return false;
        if (tier == null && set.Any(m => Can(m))) return set.RemoveWhere(m => !Can(m)) > 0;
        set.Clear(); set.UnionWith(Pick(parent, way));
        return true;
    }

    /// <summary>총에서 이 부품까지 모두 조준경으로 가는 칸으로 이어졌고, 아직 조준경이 없는가.</summary>
    public bool Open(IReadOnlyList<Item> weapon, Item part)
    {
        static bool Sight(string? slot) => slot?.StartsWith("mod_sight", StringComparison.OrdinalIgnoreCase) == true;
        if (weapon.Skip(1).Any(i => !Sight(i.SlotId) && isScope(i.Template.ToString()))) return false;
        for (int n = 0; n < GearCompatibility.MaxDepth; n++)
        {
            if (part.Id == weapon[0].Id) return true;
            if (weapon.FirstOrDefault(i => i.Id.ToString() == part.ParentId) is not { } up || !string.Equals(Way(up.Template), part.SlotId, StringComparison.OrdinalIgnoreCase)) return false;
            part = up;
        }
        return false;
    }

    private const string IronSight = "55818ac54bdc2d5b648b456e";

    /// <summary>주무기이고 '조준경 항상'이면 이 봇의 길. 아니면 null.</summary>
    internal static GearScopeRoute? For(GearContext? c, Dictionary<MongoId, Dictionary<string, HashSet<MongoId>>>? mods, IReadOnlyList<Item>? weapon)
    {
        if (c is not { Settings.ForceScope: true } || weapon is not { Count: > 0 } || weapon[0].SlotId is not ("FirstPrimaryWeapon" or "SecondPrimaryWeapon")) return null;
        if (mods != null && !ReferenceEquals(c.ScopeRoute?.Mods, mods))
        {
            bool Scope(string id) => c.Items.Info.GetValueOrDefault(id) is { Section: "parts", Slot: "scope" } && !(GearRuntime.Templates?.TryGetValue(id, out var t) == true && t.Parent.ToString() == IronSight);
            c.ScopeRoute = new(mods, c.Items, Scope, (parent, slot, set) => GearApply.FilterModSet(set, slot, c, false, parent));
            c.ScopeRouteAny = new(mods, c.Items, Scope, (_, _, set) => set.RemoveWhere(m => !GearApply.PartUsable(m.ToString(), c) || GearRuntime.Templates?.ContainsKey(m) == false), id => GearApply.PartTier(id, c));
        }
        // 이 봇 티어의 부품만으로 길이 없는 총(레일 덮개가 모두 높은 티어인 AKM·SA58 등)만 티어 밖에서 찾는다. 블랙리스트·표의 0%·막은 모드는 그대로 막는다.
        return c.ScopeRoute?.Way(weapon[0].Template) != null || c.ScopeRouteAny?.Way(weapon[0].Template) == null ? c.ScopeRoute : c.ScopeRouteAny;
    }
}

/// <summary>2.0.5: 총이나 부품의 칸을 채우기 직전에 조준경으로 가는 칸을 열어 둔다(<see cref="GearScopeRoute"/>). 후보 거르기는 GearModPoolPatch.</summary>
public class GearScopeRoutePatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotEquipmentModGenerator), nameof(BotEquipmentModGenerator.GenerateModsForWeapon));

    [PatchPrefix]
    public static void Prefix(GenerateWeaponRequest request)
    {
        try
        {
            if (request?.ParentTemplate == null || request.ModPool == null || GearScopeRoute.For(GearRuntime.Current, request.ModPool, request.Weapon) is not { } route) return;
            var part = request.Weapon!.Count == 1 ? request.Weapon[0] : request.Weapon.LastOrDefault(i => i.Id.ToString() == request.WeaponId);
            if (part != null && route.Open(request.Weapon, part)) request.ModWeights = route.Open(request.ParentTemplate.Id, request.ModSpawnChances, request.ModWeights);
        }
        catch (Exception ex) { GearRuntime.LastError = ex.Message; }
    }
}
