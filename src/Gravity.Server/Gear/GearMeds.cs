using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;

namespace Gravity.Gear;

/// <summary>
/// 2.0.2: 치료약 쏠림 고침(외부 제보 #283 "봇마다 스트리머 부목 3개").
/// 의약품 티어는 가격순이라 티어 범위 아래를 빼면 T7에는 AFAK와 비싼 부목 둘, T5에는 구급상자와 수술 키트 둘만 남았다(하네스: T7 봇 63%가 부목).
/// 범위를 거른 뒤에도 구급상자·지혈·부목·수술이 종류마다 두 가지 이상 후보가 되게 가까운 아래 티어부터 되살린다.
/// 진통제(아날긴 등)는 되살리지 않는다 — 고티어에 아날긴이 나온다는 제보(#209)를 지킨다.
/// </summary>
public static class GearMeds
{
    public enum Kind { None, Kit, Bleed, Splint, Surgery }
    internal const int MinPerKind = 2;

    public static Kind KindOf(TemplateItem? t)
    {
        if (t == null) return Kind.None;
        if (t.Parent == BaseClasses.MED_KIT) return Kind.Kit;
        if (t.Parent != BaseClasses.MEDICAL || t.Properties?.EffectsDamage is not { } e) return Kind.None;
        if (e.ContainsKey(DamageEffectType.DestroyedPart)) return Kind.Surgery;
        if (e.ContainsKey(DamageEffectType.Fracture)) return Kind.Splint;
        return e.ContainsKey(DamageEffectType.LightBleeding) || e.ContainsKey(DamageEffectType.HeavyBleeding) ? Kind.Bleed : Kind.None;
    }

    /// <summary>한 종류 묶음(group)에서 범위 바닥(floor) 아래 티어를 뺀다. 전부 빠지게 되면 빼지 않는다. 치료 종류가 모자라면 가까운 아래 티어를 줄인 무게로 남긴다.</summary>
    internal static void Floor(Dictionary<MongoId, double> pool, IReadOnlyCollection<MongoId> group, int floor, int botTier, Func<MongoId, int> tierOf,
        IReadOnlyDictionary<MongoId, TemplateItem>? tpls)
    {
        var under = group.Where(m => tierOf(m) < floor).ToList();
        if (under.Count == 0 || under.Count >= group.Count) return;
        var inside = group.Except(under).ToList();
        double top = inside.Max(m => pool.GetValueOrDefault(m));
        var back = new HashSet<MongoId>();
        if (tpls != null)
        {
            Kind Of(MongoId m) => KindOf(tpls.GetValueOrDefault(m));
            foreach (var kind in under.GroupBy(Of).Where(k => k.Key != Kind.None))
                foreach (var m in kind.OrderByDescending(tierOf).ThenBy(m => m.ToString(), StringComparer.Ordinal).Take(Math.Max(0, MinPerKind - inside.Count(i => Of(i) == kind.Key))))
                    back.Add(m);
        }
        foreach (var m in under)
            if (back.Contains(m)) pool[m] = Math.Min(pool[m], top) * GearApply.Factor(botTier - tierOf(m));
            else pool.Remove(m);
    }

    /// <summary>세트가 약을 골랐거나 사용자가 표에 치료약 목록을 직접 넣었으면 개수를 건드리지 않는다.</summary>
    internal static bool MayTrim(LoadoutSet? worn, bool ownTable) => !ownTable && worn?.Contents.Meds is not { Count: > 0 };

    /// <summary>봇이 같은 부목을 둘 이상 들면 하나만 남긴다(SPT는 같은 약을 되풀이해 뽑을 수 있음). 비밀 보관함(봇 치료용)은 세지 않는다.</summary>
    /// <returns>뺀 수.</returns>
    internal static int OneSplintEach(List<Item> items, IReadOnlyDictionary<MongoId, TemplateItem> tpls)
    {
        var hidden = items.Where(i => i.SlotId == "SecuredContainer").Select(i => i.Id.ToString()).ToHashSet();
        var seen = new HashSet<MongoId>();
        return items.RemoveAll(i => !(i.ParentId is { } p && hidden.Contains(p)) && KindOf(tpls.GetValueOrDefault(i.Template)) == Kind.Splint && !seen.Add(i.Template));
    }
}
