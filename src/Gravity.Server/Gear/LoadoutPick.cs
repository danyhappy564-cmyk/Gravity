using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;

namespace Gravity.Gear;

/// <summary>세트 고르기·검사에 쓰는 아이템 조회(실제 = GearLoadoutLookup, 시험 = 가짜).</summary>
public interface ILoadoutLookup
{
    bool Exists(string tpl);
    /// <summary>블랙리스트·꺼진 모드 아이템.</summary>
    bool Blocked(string tpl, string roleId, int tier);
    /// <summary>무기면 쓰는 탄 구경, 탄이면 그 탄 구경(없으면 null).</summary>
    string? CaliberOf(string tpl);
    bool IsMed(string tpl);
    bool IsGrenade(string tpl);
    /// <summary>탄(낱알)인지 — 구경만으로는 총과 탄을 가를 수 없다.</summary>
    bool IsAmmo(string tpl) => false;
    /// <summary>부모 아이템의 이 칸 필터가 자식을 받는지(cartridges·patron_in_weapon*·camora_* 포함, 약실 여러 개 총은 patron_in_weapon_000…).</summary>
    bool Allowed(string parentTpl, string slotId, string childTpl);
    /// <summary>장비 칸(Headwear 등)에 이 아이템이 들어가는지.</summary>
    bool FitsSlot(string equipmentSlot, string tpl);
    /// <summary>세트 옷(상의·하의) id가 게임 의상 표(Customization)에 있는지 — 아이템 표가 아니다.</summary>
    bool ClothingExists(string id) => Exists(id);
    /// <summary>두 아이템이 같이 못 입는지(어느 쪽 충돌 목록에든 있으면).</summary>
    bool Conflicts(string a, string b) => false;
    /// <summary>이 아이템이 그 장비 칸을 막는지(BlocksHeadwear 등).</summary>
    bool BlocksSlot(string tpl, string slot) => false;
    /// <summary>Whether the parent's slot is required (weapon pistol grip etc.).</summary>
    bool RequiredSlot(string parentTpl, string slotId) => false;
}

public static class LoadoutPick
{
    internal static readonly HashSet<string> WeaponSlots = new(StringComparer.Ordinal) { "FirstPrimaryWeapon", "SecondPrimaryWeapon", "Holster" };
    /// <summary>막힘 검사 — 세트의 예외 목록(AllowBlocked)에 든 아이템은 그 세트에서만 통과.</summary>
    private static bool Bl(LoadoutSet set, ILoadoutLookup lk, string tpl, string roleId, int tier) =>
        !set.AllowBlocked.Contains(tpl) && lk.Blocked(tpl, roleId, tier);
    internal static bool IsAmmoSlot(string? slotId) => slotId is "cartridges" || (slotId?.StartsWith("patron_in_weapon", StringComparison.Ordinal) ?? false) || (slotId?.StartsWith("camora_", StringComparison.Ordinal) ?? false);

    /// <summary>
    /// 세트를 못 쓰게 만드는 문제(칸 뿌리가 없음·막힘·칸에 안 맞음, allowClash가 아니면 같이 못 입는 장비 clash:&lt;a&gt;:&lt;b&gt;).
    /// 부속 문제는 Clean이 빼므로 여기 없음.
    /// </summary>
    public static IReadOnlyList<string> Problems(LoadoutSet set, string roleId, int tier, ILoadoutLookup lk, bool allowClash = false)
    {
        var p = new List<string>();
        foreach (var (slot, s) in set.Slots)
        {
            if (s.Root is not { } root) continue;
            if (!lk.Exists(root.Tpl)) p.Add("missing:" + root.Tpl);
            else if (Bl(set, lk, root.Tpl, roleId, tier)) p.Add("blocked:" + root.Tpl);
            else if (!lk.FitsSlot(slot, root.Tpl)) p.Add("slot:" + root.Tpl);
        }
        foreach (var t in new[] { set.Body, set.Feet })
            if (t != null && !lk.ClothingExists(t)) p.Add("missing:" + t);
        if (!allowClash) p.AddRange(Clashes(set, lk));
        return p;
    }

    /// <summary>입는 아이템(격자 안 물건·탄·무기 칸 제외): 칸마다 기본 트리와 후보 전부. (칸, tpl) 중복 없음.</summary>
    private static List<(string Slot, string Tpl)> Worn(LoadoutSet set)
    {
        var res = new List<(string, string)>();
        var seen = new HashSet<(string, string)>();
        foreach (var (slot, s) in set.Slots)
        {
            if (s.Mode != "fixed" || WeaponSlots.Contains(slot)) continue;
            foreach (var items in s.Alts.Select(a => a.Items).Prepend(s.Items))
                foreach (var it in items)
                    if (!it.InGrid && !IsAmmoSlot(it.SlotId) && seen.Add((slot, it.Tpl))) res.Add((slot, it.Tpl));
        }
        return res;
    }

    private static bool Clash(ILoadoutLookup lk, string slotA, string a, string slotB, string b) =>
        lk.Conflicts(a, b) || lk.BlocksSlot(a, slotB) || lk.BlocksSlot(b, slotA);

    /// <summary>12-14 후기: 세트 안 다른 칸끼리 같이 못 입는 짝(충돌 목록·칸 막기). "clash:&lt;앞 칸 tpl&gt;:&lt;뒤 칸 tpl&gt;", 짝마다 한 번.</summary>
    internal static IEnumerable<string> Clashes(LoadoutSet set, ILoadoutLookup lk)
    {
        var worn = Worn(set);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < worn.Count; i++)
            for (int j = i + 1; j < worn.Count; j++)
                if (worn[i].Slot != worn[j].Slot && Clash(lk, worn[i].Slot, worn[i].Tpl, worn[j].Slot, worn[j].Tpl)
                    && seen.Add("clash:" + worn[i].Tpl + ":" + worn[j].Tpl))
                    yield return "clash:" + worn[i].Tpl + ":" + worn[j].Tpl;
    }

    /// <summary>이 칸에 tpl을 넣으면 같이 못 입게 되는 세트 아이템(다른 칸, 없으면 null) — 고르기 창이 흐리게 보일 카드.</summary>
    public static string? ClashWith(LoadoutSet set, string slot, string tpl, ILoadoutLookup lk)
    {
        foreach (var (s, t) in Worn(set))
            if (s != slot && Clash(lk, slot, tpl, s, t)) return t;
        return null;
    }

    /// <summary>
    /// 호환 안 되는 것을 뺀 세트: 부속(야투경·마운트 포함)은 부모 칸 필터에 안 맞거나 없거나 막히면 그 부속과 아래를 뺀다.
    /// 탄은 그 무기 구경, 탄창은 그 무기 mod_magazine 칸, 약·수류탄은 종류가 맞는 것만 남긴다. notes = "dropped:&lt;tpl&gt;".
    /// </summary>
    public static (LoadoutSet Set, List<string> Notes) Clean(LoadoutSet set, string roleId, int tier, ILoadoutLookup lk)
    {
        if (set.Contents.Auto) set = set with { Contents = LoadoutAuto.Detect(set, lk) };
        var notes = new List<string>();
        var slots = new Dictionary<string, LoadoutSlot>(StringComparer.Ordinal);
        foreach (var (k, s) in set.Slots)
        {
            if (s.Root is not { } root) { slots[k] = s; continue; }
            var tplOf = new Dictionary<string, string>(StringComparer.Ordinal) { [root.Id] = root.Tpl };
            var kept = new List<LoadoutItem> { root };
            // 항목이 부모보다 앞에 올 수도 있어 바뀌지 않을 때까지 되풀이(최대 항목 수만큼)
            var rest = s.Items.Skip(1).ToList();
            var dropped = new HashSet<string>(StringComparer.Ordinal);
            for (int pass = 0; pass < s.Items.Count && rest.Count > 0; pass++)
            {
                var next = new List<LoadoutItem>();
                foreach (var it in rest)
                {
                    if (it.ParentId == null || dropped.Contains(it.ParentId)) { dropped.Add(it.Id); continue; }
                    if (!tplOf.TryGetValue(it.ParentId, out var parentTpl)) { next.Add(it); continue; }
                    bool ok = lk.Exists(it.Tpl) && !Bl(set, lk, it.Tpl, roleId, tier)
                        && (it.InGrid || it.SlotId == null || lk.Allowed(parentTpl, it.SlotId, it.Tpl));
                    // AppleTree 7th feedback: parts the game marks as conflicting (ConflictingItems) cannot share one tree — keep the first
                    // If the newcomer sits in a required slot (AS VAL pistol grip) and none of the clashing parts do, drop those instead
                    if (ok && !it.InGrid && kept.Where(k2 => !k2.InGrid && lk.Conflicts(k2.Tpl, it.Tpl)).ToList() is { Count: > 0 } clash)
                    {
                        bool Req(LoadoutItem x) => x.ParentId != null && x.SlotId != null && tplOf.TryGetValue(x.ParentId, out var pt) && lk.RequiredSlot(pt, x.SlotId);
                        if (it.SlotId != null && lk.RequiredSlot(parentTpl, it.SlotId) && !clash.Any(x => x == root || Req(x)))
                        {
                            var gone = new HashSet<string>(clash.Select(x => x.Id), StringComparer.Ordinal);
                            for (bool grew = true; grew;) { grew = false; foreach (var x in kept) if (x.ParentId != null && gone.Contains(x.ParentId) && gone.Add(x.Id)) grew = true; }
                            foreach (var x in kept.Where(x => gone.Contains(x.Id)).ToList()) { kept.Remove(x); tplOf.Remove(x.Id); dropped.Add(x.Id); if (!IsAmmoSlot(x.SlotId)) notes.Add("dropped:" + x.Tpl); }
                        }
                        else ok = false;
                    }
                    if (!ok) { dropped.Add(it.Id); if (!IsAmmoSlot(it.SlotId)) notes.Add("dropped:" + it.Tpl); continue; }
                    tplOf[it.Id] = it.Tpl;
                    kept.Add(it);
                }
                if (next.Count == rest.Count) { foreach (var it in next) dropped.Add(it.Id); break; }
                rest = next;
            }
            slots[k] = kept.Count == s.Items.Count ? s : new LoadoutSlot("fixed", kept) { Ammo = s.Ammo, Mag = s.Mag, FreeParts = s.FreeParts };
        }
        var c = OwnContents(set.Contents, slots);
        var ammo = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (slot, tpl) in c.Ammo)
            if (WeaponTpl(slots, slot) is { } w && lk.Exists(tpl) && !Bl(set, lk, tpl, roleId, tier) && lk.CaliberOf(w) is { } cal && cal == lk.CaliberOf(tpl)) ammo[slot] = tpl;
            else notes.Add("dropped:" + tpl);
        var mags = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (slot, tpl) in c.Mags)
            if (WeaponTpl(slots, slot) is { } w && lk.Exists(tpl) && !Bl(set, lk, tpl, roleId, tier) && lk.Allowed(w, "mod_magazine", tpl)) mags[slot] = tpl;
            else notes.Add("dropped:" + tpl);
        List<(string, double)> Keep(IReadOnlyList<(string Tpl, double W)> l, Func<string, bool> kind)
        {
            var o = new List<(string, double)>();
            foreach (var (t, w) in l)
                if (lk.Exists(t) && kind(t) && !Bl(set, lk, t, roleId, tier)) o.Add((t, w)); else notes.Add("dropped:" + t);
            return o;
        }
        var contents = new LoadoutContents(ammo, mags, Keep(c.Meds, lk.IsMed), Keep(c.Grenades, lk.IsGrenade));
        return (set with { Slots = slots, Contents = contents }, notes);
    }

    /// <summary>무기 칸이 따로 가진 탄·탄창 지정(가져온 후보)을 세트 내용물 위에 덮는다. ""면 그 칸의 지정을 지운다.</summary>
    private static LoadoutContents OwnContents(LoadoutContents c, IReadOnlyDictionary<string, LoadoutSlot> slots)
    {
        static IReadOnlyDictionary<string, string> Over(IReadOnlyDictionary<string, string> of, IEnumerable<(string Slot, string? Own)> own)
        {
            var d = new Dictionary<string, string>(of, StringComparer.Ordinal);
            foreach (var (slot, t) in own) { if (t == null) continue; if (t.Length == 0) d.Remove(slot); else d[slot] = t; }
            return d;
        }
        var w = slots.Where(s => WeaponSlots.Contains(s.Key) && s.Value.Mode == "fixed").ToList();
        if (w.All(s => s.Value.Ammo == null && s.Value.Mag == null)) return c;
        return c with { Ammo = Over(c.Ammo, w.Select(s => (s.Key, s.Value.Ammo))), Mags = Over(c.Mags, w.Select(s => (s.Key, s.Value.Mag))) };
    }

    /// <summary>
    /// 후보가 여럿인 무기: 뽑히지 않은 총에만 맞는 예비 탄창·탄을 그릇(조끼·주머니·가방)에서 뺀다. 남겨 두면 봇의 원래 예비 탄창이 버려져
    /// (LoadoutGrid.Place) 안 맞는 탄창만 들고 나온다. 뽑힌 총이나 그릇 안 다른 총에 맞거나, 어느 총에도 안 맞는 것(일부러 담은 것)은 둔다.
    /// </summary>
    private static LoadoutSet DropUnpickedSpares(LoadoutSet chosen, LoadoutSet picked, ILoadoutLookup lk)
    {
        if (!chosen.Slots.Any(s => WeaponSlots.Contains(s.Key) && s.Value.Alts.Count > 0)) return picked;
        // 탄창은 총의 탄창 자리로, 낱개 탄은 구경으로 본다(쌍열총처럼 탄창이 없는 총도 맞게)
        bool Takes(string gun, string tpl) => lk.Allowed(gun, "mod_magazine", tpl) || (lk.IsAmmo(tpl) && lk.CaliberOf(tpl) is { } cal && cal == lk.CaliberOf(gun));
        bool Fits(LoadoutSet s, bool alts, string tpl) => s.Slots.Any(x => WeaponSlots.Contains(x.Key) && x.Value.Root != null
            && (alts ? x.Value.Alts.Select(a => a.Items).Prepend(x.Value.Items) : [x.Value.Items]).Any(g => Takes(g[0].Tpl, tpl)));
        // 그릇 안에 따로 넣어 둔 총(구경이 있고 탄이 아닌 것)에 맞는 것도 둔다
        bool FitsInside(string tpl) => picked.Slots.Any(x => !WeaponSlots.Contains(x.Key) && x.Value.Root != null
            && x.Value.Items.Any(g => g.InGrid && lk.CaliberOf(g.Tpl) != null && !lk.IsAmmo(g.Tpl) && Takes(g.Tpl, tpl)));
        Dictionary<string, LoadoutSlot>? slots = null;
        foreach (var (k, s) in picked.Slots)
        {
            if (WeaponSlots.Contains(k) || s.Root is not { } root) continue;
            var gone = new HashSet<string>(s.Items.Where(i => i.ParentId == root.Id && i.InGrid
                && Fits(chosen, true, i.Tpl) && !Fits(picked, false, i.Tpl) && !FitsInside(i.Tpl)).Select(i => i.Id), StringComparer.Ordinal);
            if (gone.Count == 0) continue;
            for (var grew = true; grew;) { grew = false; foreach (var i in s.Items) if (i.ParentId != null && gone.Contains(i.ParentId) && gone.Add(i.Id)) grew = true; }
            (slots ??= new Dictionary<string, LoadoutSlot>(picked.Slots, StringComparer.Ordinal))[k] = s with { Items = s.Items.Where(i => !gone.Contains(i.Id)).ToList() };
        }
        return slots == null ? picked : picked with { Slots = slots };
    }

    private static string? WeaponTpl(IReadOnlyDictionary<string, LoadoutSlot> slots, string slot) =>
        WeaponSlots.Contains(slot) && slots.TryGetValue(slot, out var s) ? s.Root?.Tpl : null;

    /// <summary>이 봇·티어가 보는 배치 칸: 티어 칸이 있으면 그것, 없으면 "모든 티어".</summary>
    public static LoadoutPlace? PlaceOf(LoadoutConfig cfg, string roleId, int? tier) =>
        !cfg.Place.TryGetValue(roleId, out var byTier) ? null
        : tier is { } t && byTier.TryGetValue(t.ToString(), out var pt) ? pt : byTier.GetValueOrDefault("any");

    /// <summary>
    /// 이 봇에 입힐 세트(없으면 null = Gravity 조립). tier null = 장비 적용이 꺼진 역할 → place["any"]만 본다.
    /// 순서: 배치 찾기 → 세트 비율 굴리기 → 진영·문제 없는 세트만 → 가중치 뽑기 → 호환 안 되는 부분 뺀 세트.
    /// </summary>
    /// <param name="force">미리보기 "세트만": 비율을 굴리지 않는다(0%로 끈 자리는 그대로 안 입음).</param>
    public static LoadoutSet? Decide(LoadoutConfig cfg, string roleId, int? tier, string side, ILoadoutLookup lk, Random rnd, bool force = false)
    {
        var place = cfg.Active ? PlaceOf(cfg, roleId, tier) : null;
        if (place == null || place.Share <= 0 || place.Sets.Count == 0) return null;
        if (!force && rnd.NextDouble() * 100 >= place.Share) return null;
        int tierForChecks = tier ?? 6;
        var cands = new List<(LoadoutSet Set, double W)>();
        foreach (var (id, w) in place.Sets)
        {
            if (w <= 0 || cfg.Find(id) is not { } s) continue;
            if (s.Side != "any" && !string.Equals(s.Side, side, StringComparison.OrdinalIgnoreCase)) continue;
            if (Problems(s, roleId, tierForChecks, lk, cfg.AllowClash).Count > 0) continue;
            cands.Add((s, w));
        }
        if (cands.Count == 0) return null;
        double sum = cands.Sum(c => c.W), roll = rnd.NextDouble() * sum;
        var chosen = cands[^1].Set;
        foreach (var (s, w) in cands) { if (roll < w) { chosen = s; break; } roll -= w; }
        // Pick slot alternatives first, then clean the picked trees: Clean rebuilds a slot when it drops a part and that dropped
        // the alternatives (a weapon alt never showed), and alternative trees were never checked at all.
        return Clean(DropUnpickedSpares(chosen, chosen.Resolve(rnd, lk.Exists), lk), roleId, tierForChecks, lk).Set;
    }
}

/// <summary>호환 찾기(계획 2의 고르기 창도 씀).</summary>
public static class LoadoutCompat
{
    public sealed record NvgChain(string Nvg, IReadOnlyList<string> Mounts);

    /// <summary>이 헬멧(또는 얼굴 장비)에 맞는 야투경과 필요한 마운트 사슬(마운트는 최대 2단). 헬멧 mod_nvg → 야투경 바로, 또는 마운트(→ 마운트) → 야투경.</summary>
    public static IReadOnlyList<NvgChain> NvgChains(string helmetTpl, IReadOnlyCollection<string> nvgs, IReadOnlyCollection<string> mounts, ILoadoutLookup lk)
    {
        var res = new List<NvgChain>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Walk(string parent, List<string> path, int depth)
        {
            foreach (var n in nvgs)
                if (lk.Allowed(parent, "mod_nvg", n) && seen.Add(n)) res.Add(new NvgChain(n, path.ToList()));
            if (depth >= 2) return;
            foreach (var m in mounts)
                if (!path.Contains(m) && lk.Allowed(parent, "mod_nvg", m)) { path.Add(m); Walk(m, path, depth + 1); path.RemoveAt(path.Count - 1); }
        }
        Walk(helmetTpl, [], 0);
        return res;
    }
}

/// <summary>실제 조회: 게임 템플릿·Gravity 아이템 표·블랙리스트·꺼진 모드.</summary>
public sealed class GearLoadoutLookup(Gravity.Core.GearSettings g, GearItems items, IReadOnlyDictionary<MongoId, TemplateItem> tpls, Func<string, bool>? clothing = null) : ILoadoutLookup
{
    /// <summary>옷은 의상 표에서(12-13 전수조사: 아이템 표에서 찾아 옷 든 세트가 늘 건너뛰어지던 것). 의상 표를 못 받았으면 막지 않는다.</summary>
    public bool ClothingExists(string id) => MongoId.IsValidMongoId(id) && (clothing?.Invoke(id) ?? true);
    private const string MedsParent = "543be5664bdc2dd4348b4569", GrenadeParent = "543be6564bdc2df4348b4568";
    // Bot waves are generated on several threads at once — a plain Dictionary here got corrupted and dropped sets from some bots
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, HashSet<string>> _black = new(StringComparer.Ordinal);

    private TemplateItem? T(string tpl) => MongoId.IsValidMongoId(tpl) && tpls.TryGetValue(new MongoId(tpl), out var t) ? t : null;
    public bool Exists(string tpl) => T(tpl) != null;
    // 12-14 후기: 입는 제한은 모드가 고치기 전 원래 제한 ∪ 지금 제한(WearRules) — SVM 등이 지운 제한도 봇 세트에는 남긴다(허용은 allowClash로).
    // 봇 생성은 여러 스레드에서 돌 수 있어 동시 사전
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, WearRule?> _wear = new(StringComparer.Ordinal);
    private WearRule? Wear(string tpl) =>
        _wear.GetOrAdd(tpl, t => MongoId.IsValidMongoId(t) ? WearRules.For(new MongoId(t), id => tpls.GetValueOrDefault(id)) : null);
    public bool Conflicts(string a, string b) =>
        MongoId.IsValidMongoId(a) && MongoId.IsValidMongoId(b)
        && (Wear(a)?.Conflicts.Contains(new MongoId(b)) == true || Wear(b)?.Conflicts.Contains(new MongoId(a)) == true);
    public bool BlocksSlot(string tpl, string slot) => Wear(tpl)?.Blocks(slot) == true;
    public bool RequiredSlot(string parentTpl, string slotId) =>
        T(parentTpl)?.Properties?.Slots?.FirstOrDefault(s => s is not null && string.Equals(s.Name, slotId, StringComparison.Ordinal))?.Required == true;

    public bool Blocked(string tpl, string roleId, int tier)
    {
        var set = _black.GetOrAdd(roleId + "|" + tier, _ =>
            GearApply.BlackFor(g, new GearPick(roleId, Gravity.Core.GearDefaults.GroupOf(roleId), Math.Clamp(tier, 0, 6), roleId is "usec" or "bear")));
        if (set.Contains(tpl)) return true;
        return items.Info.TryGetValue(tpl, out var info) && info.Mod && (!g.ModsOn || g.ModDisabled(info));
    }

    public string? CaliberOf(string tpl)
    {
        var p = T(tpl)?.Properties;
        var c = p?.AmmoCaliber ?? p?.Caliber;
        return string.IsNullOrEmpty(c) ? null : c;
    }

    private bool IsA(string tpl, string parent)
    {
        var t = T(tpl);
        for (int i = 0; t != null && i < 16; i++)
        {
            if (t.Parent.ToString() == parent) return true;
            t = T(t.Parent.ToString());
        }
        return false;
    }
    /// <summary>SPT 회복약 목록(HealingItems)과 같은 기준: 약 계열이되 자극제·진통제는 뺀다(BotLootCacheService).</summary>
    public bool IsMed(string tpl) => IsA(tpl, MedsParent) && T(tpl) is { } t
        && t.Parent != SPTarkov.Server.Core.Models.Enums.BaseClasses.STIMULATOR && t.Parent != SPTarkov.Server.Core.Models.Enums.BaseClasses.DRUGS;
    public bool IsGrenade(string tpl) => IsA(tpl, GrenadeParent);

    public bool Allowed(string parentTpl, string slotId, string childTpl)
    {
        var p = T(parentTpl)?.Properties;
        if (p == null) return false;
        IEnumerable<Slot>? group = slotId == "cartridges" ? p.Cartridges : slotId.StartsWith("patron_in_weapon", StringComparison.Ordinal) ? p.Chambers : p.Slots;
        var slot = group?.FirstOrDefault(s => s.Name == slotId) ?? (slotId.StartsWith("camora_", StringComparison.Ordinal) ? p.Slots?.FirstOrDefault(s => s.Name == slotId) : null);
        if (slot?.Properties?.Filters == null) return false;
        foreach (var f in slot.Properties.Filters)
        {
            if (f.Filter == null) continue;
            bool inc = false;
            var t = T(childTpl);
            for (int i = 0; t != null && i < 16 && !inc; i++)
            {
                if (f.Filter.Contains(t.Id)) inc = true;
                else t = T(t.Parent.ToString());
            }
            if (inc) return true; // 5.0 SlotFilter에는 ExcludedFilter가 없다
        }
        return false;
    }

    /// <summary>DB의 실제 아이템 id 전부(분류 Node 제외) — 애드온의 고르기 목록용.</summary>
    public IEnumerable<string> ItemIds() => tpls.Values.Where(t => t.Type != "Node").Select(t => t.Id.ToString());
    private const string AmmoParent = "5485a8684bdc2da71d8b4567";
    public bool IsAmmo(string tpl) => IsA(tpl, AmmoParent);

    public bool FitsSlot(string equipmentSlot, string tpl) =>
        items.Info.TryGetValue(tpl, out var info) ? info.EquipmentSlots.Length == 0 || info.EquipmentSlots.Contains(equipmentSlot) : Exists(tpl);
}

/// <summary>contents 칸이 없는 세트(게임에서 저장한 장비 그대로)의 탄·탄창·약·수류탄을 장비 트리에서 읽는다.</summary>
public static class LoadoutAuto
{
    public static LoadoutContents Detect(LoadoutSet set, ILoadoutLookup lk)
    {
        var ammo = new Dictionary<string, string>(StringComparer.Ordinal);
        var mags = new Dictionary<string, string>(StringComparer.Ordinal);
        var meds = new List<(string Tpl, double W)>();
        var nades = new List<(string Tpl, double W)>();
        void Count(List<(string Tpl, double W)> l, string tpl)
        {
            int i = l.FindIndex(x => x.Tpl == tpl);
            if (i < 0) l.Add((tpl, 1)); else l[i] = (tpl, l[i].W + 1);
        }
        foreach (var (slot, s) in set.Slots)
        {
            if (s.Root is not { } root) continue;
            if (LoadoutPick.WeaponSlots.Contains(slot))
            {
                // 부착물을 Gravity에 맡긴 총은 끼워 둔 탄창도 지정으로 보지 않는다(탄창을 따로 고르면 지킨다)
                if (!s.FreeParts && s.Items.FirstOrDefault(i => i.ParentId == root.Id && i.SlotId == "mod_magazine") is { } mag) mags[slot] = mag.Tpl;
                // 약실 탄 → 탄창 탄 순서로 첫 탄
                var round = s.Items.FirstOrDefault(i => i.SlotId?.StartsWith("patron_in_weapon", StringComparison.Ordinal) == true) ?? s.Items.FirstOrDefault(i => LoadoutPick.IsAmmoSlot(i.SlotId));
                if (round != null) ammo[slot] = round.Tpl;
            }
            foreach (var it in s.Items)
            {
                if (!it.InGrid) continue;
                if (lk.IsMed(it.Tpl)) Count(meds, it.Tpl);
                else if (lk.IsGrenade(it.Tpl)) Count(nades, it.Tpl);
            }
        }
        return new LoadoutContents(ammo, mags, meds, nades);
    }
}
