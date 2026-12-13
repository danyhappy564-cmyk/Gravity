using System.Text.Json.Nodes;

namespace Gravity.Gear;

/// <summary>세트 검사 결과. Problems = 세트를 못 쓰게 하는 것(missing:/blocked:/slot:/clash:a:b/format/notready), Notes = 빠지는 부품(dropped:&lt;tpl&gt;).</summary>
public sealed record LoadoutCheckResult(IReadOnlyList<string> Problems, IReadOnlyList<string> Notes);
/// <summary>무기 하나에 고를 수 있는 탄(같은 구경)·탄창(mod_magazine 칸에 맞는 것).</summary>
public sealed record LoadoutOptions(IReadOnlyList<string> Ammo, IReadOnlyList<string> Mags);
/// <summary>세트 내용에 고를 수 있는 회복약(SPT 회복약 기준)·수류탄.</summary>
public sealed record LoadoutKinds(IReadOnlyList<string> Meds, IReadOnlyList<string> Grenades);

/// <summary>
/// 애드온(AppleTree)이 부르는 공개 검사 함수. 봇에 입힐 때와 같은 판정(LoadoutPick)을 그대로 쓴다.
/// 인자 없는 판은 지금 서버 설정·DB로, lk 판은 시험용.
/// </summary>
public static class LoadoutCheck
{
    private static ILoadoutLookup? Live() => GearRuntime.Active() is { } g ? GearRuntime.LoadoutLookup(g) : null;
    private static readonly LoadoutCheckResult NotReady = new(["notready"], []);

    public static LoadoutCheckResult Check(JsonNode? set, string roleId = "usec", int tier = 6, bool allowClash = false) => Live() is { } lk ? Check(set, roleId, tier, lk, allowClash) : NotReady;
    /// <summary>12-14 후기: 이 칸 후보(ids) 중 지금 세트의 다른 칸과 같이 못 입는 것 → 상대 tpl. 세트 형식이 틀리면 빈 사전.</summary>
    public static Dictionary<string, string> Clashes(JsonNode? set, string slot, IEnumerable<string> ids) =>
        Live() is { } lk ? Clashes(set, slot, ids, lk) : new(StringComparer.Ordinal);

    public static Dictionary<string, string> Clashes(JsonNode? set, string slot, IEnumerable<string> ids, ILoadoutLookup lk)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        if (LoadoutConfig.ParseOne(set) is not { } s) return d;
        foreach (var id in ids.Distinct(StringComparer.Ordinal).Take(2000))
            if (LoadoutPick.ClashWith(s, slot, id, lk) is { } other) d[id] = other;
        return d;
    }
    public static LoadoutOptions Options(string weaponTpl) => Live() is GearLoadoutLookup lk ? Options(lk, weaponTpl) : new([], []);
    public static LoadoutKinds Kinds() => Live() is GearLoadoutLookup lk ? Kinds(lk) : new([], []);

    public static LoadoutCheckResult Check(JsonNode? set, string roleId, int tier, ILoadoutLookup lk, bool allowClash = false)
    {
        if (LoadoutConfig.ParseOne(set) is not { } s) return new(["format"], []);
        tier = Math.Clamp(tier, 0, 6);
        var problems = LoadoutPick.Problems(s, roleId, tier, lk, allowClash);
        var (_, notes) = LoadoutPick.Clean(s, roleId, tier, lk);
        return new(problems, notes.Distinct(StringComparer.Ordinal).ToList());
    }

    public static LoadoutOptions Options(GearLoadoutLookup lk, string weaponTpl)
    {
        if (!lk.Exists(weaponTpl) || lk.CaliberOf(weaponTpl) is not { } cal) return new([], []);
        var ammo = new List<string>();
        var mags = new List<string>();
        foreach (var id in lk.ItemIds())
        {
            if (lk.IsAmmo(id)) { if (lk.CaliberOf(id) == cal) ammo.Add(id); }
            else if (lk.Allowed(weaponTpl, "mod_magazine", id)) mags.Add(id);
        }
        ammo.Sort(StringComparer.Ordinal);
        mags.Sort(StringComparer.Ordinal);
        return new(ammo, mags);
    }

    public static LoadoutKinds Kinds(GearLoadoutLookup lk)
    {
        var meds = new List<string>();
        var nades = new List<string>();
        foreach (var id in lk.ItemIds())
        {
            if (lk.IsMed(id)) meds.Add(id);
            else if (lk.IsGrenade(id)) nades.Add(id);
        }
        meds.Sort(StringComparer.Ordinal);
        nades.Sort(StringComparer.Ordinal);
        return new(meds, nades);
    }
}
