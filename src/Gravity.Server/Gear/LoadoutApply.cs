using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;

namespace Gravity.Gear;

/// <summary>
/// 고른 세트를 봇 템플릿 복제본에 입힌다(봇마다 FilterBotEquipment 후처리). 칸 목록·확률은 복제본 것이라 그 자리에서 고치고,
/// 빌드·외형·탄 사전은 DB 원본을 가리킬 수 있어 새 사전으로 바꿔 끼운다(GearFilterPatch.DropRecordedBuilds 주석).
/// </summary>
public static class LoadoutApply
{
    /// <summary>
    /// SPT forces a side armband on PMCs (pmc.json forceArmband) after the set was applied, so a set armband was lost on USEC/BEAR.
    /// Runs on the finished bot: a fixed set armband replaces (or adds) the worn one, an empty armband slot removes it. Returns true when it changed the bot.
    /// </summary>
    public static bool KeepSetArmband(LoadoutSet set, List<Item> items, string equipmentId, Func<MongoId> newId)
    {
        if (!set.Slots.TryGetValue("ArmBand", out var s) || s.Mode == "gravity") return false;
        var worn = items.FirstOrDefault(i => i.SlotId == "ArmBand" && i.ParentId == equipmentId);
        if (s.Mode == "empty")
        {
            if (worn == null) return false;
            var gone = new HashSet<string>(StringComparer.Ordinal) { worn.Id.ToString() };
            for (bool grew = true; grew;) { grew = false; foreach (var x in items) if (x.ParentId != null && gone.Contains(x.ParentId) && gone.Add(x.Id.ToString())) grew = true; }
            items.RemoveAll(x => gone.Contains(x.Id.ToString()));
            return true;
        }
        if (s.Root is not { } root) return false;
        if (worn == null) { items.Add(new Item { Id = newId(), Template = new MongoId(root.Tpl), ParentId = equipmentId, SlotId = "ArmBand" }); return true; }
        if (worn.Template.ToString() == root.Tpl) return false;
        worn.Template = new MongoId(root.Tpl);
        return true;
    }

    /// <param name="allowClash">참이면 세트 밖 칸의 충돌 후보를 빼지 않는다(사용자가 같이 입기를 허용).</param>
    /// <param name="partsReady">2.0.9 부착물을 Gravity가 고르는 총: 이 봇의 부품 목록에 그 총을 준비하고, 쓸 수 있으면 참. null(장비 적용이 꺼진 봇)이거나 거짓이면 정한 조립 그대로.</param>
    public static void ToTemplate(BotType bot, LoadoutSet set, string botSide, ILoadoutLookup lk, bool allowClash = false, Func<string, bool>? partsReady = null)
    {
        var inv = bot.BotInventory;
        if (inv == null) return;
        var chances = bot.BotChances?.EquipmentChances;
        Dictionary<MongoId, List<BotItemBuild>>? wb = null, eb = null;
        foreach (var (slot, s) in set.Slots)
        {
            if (s.Mode == "gravity") continue;
            if (s.Mode == "empty") { if (chances != null) chances[slot] = 0; continue; }
            if (s.Root is not { } root || !Enum.TryParse<EquipmentSlots>(slot, out var es)) continue;
            inv.Equipment ??= new();
            if (inv.Equipment.TryGetValue(es, out var pool) && pool != null) pool.Clear(); else inv.Equipment[es] = pool = new();
            pool[new MongoId(root.Tpl)] = 1;
            if (chances != null) chances[slot] = 100;
            bool weapon = LoadoutPick.WeaponSlots.Contains(slot);
            if (weapon && s.FreeParts && partsReady?.Invoke(root.Tpl) == true)
            {
                if (set.Contents.Mags.TryGetValue(slot, out var pin) && inv.Mods?.GetValueOrDefault(new MongoId(root.Tpl)) is { } own) own["mod_magazine"] = [new MongoId(pin)];
                continue;
            }
            var build = Build(s.Items, weapon ? set.Contents.Mags.GetValueOrDefault(slot) : null);
            // 부품 없는 빌드는 넣지 않는다(빌드가 있으면 SPT가 부품 고르기를 건너뛰어 맨몸 총·헬멧이 된다). 총은 탄창이 있어야 빌드로 쓴다.
            if (build.Count < 2 || (weapon && !build.Any(i => i.SlotId == "mod_magazine"))) continue;
            var dict = weapon ? (wb ??= new Dictionary<MongoId, List<BotItemBuild>>(inv.WeaponBuilds ?? [])) : (eb ??= new Dictionary<MongoId, List<BotItemBuild>>(inv.EquipmentBuilds ?? []));
            dict[new MongoId(root.Tpl)] = [new BotItemBuild { Weight = 1, Items = build }];
        }
        if (wb != null) inv.WeaponBuilds = wb;
        if (eb != null) inv.EquipmentBuilds = eb;
        if (!allowClash) DropClashes(inv, chances, set, lk);
        // 2.0.2 세트가 방탄 리그만 정했으면 방탄복은 안 입힌다. SPT는 방탄복을 먼저 고르고, 입혔으면 방탄 리그를 후보에서 빼므로 세트 리그가 사라졌다.
        // '같이 입기 허용'이어도 SPT가 둘을 같이 입히지 않으니 똑같이 막는다.
        if (chances != null && set.Slots.TryGetValue("TacticalVest", out var rig) && rig.Mode != "gravity" && rig.Root is { } rigRoot
            && (!set.Slots.TryGetValue("ArmorVest", out var armor) || armor.Mode == "gravity") && lk.BlocksSlot(rigRoot.Tpl, "ArmorVest"))
            chances["ArmorVest"] = 0;

        if (bot.BotAppearance is { } app && (set.Side == "any" || string.Equals(set.Side, botSide, StringComparison.OrdinalIgnoreCase)))
        {
            if (set.Body != null) app.Body = new() { [new MongoId(set.Body)] = 1 };
            if (set.Feet != null) app.Feet = new() { [new MongoId(set.Feet)] = 1 };
        }

        if (set.Contents.Ammo.Count > 0)
        {
            var ammo = new Dictionary<string, Dictionary<MongoId, double>>(inv.Ammo ?? []);
            foreach (var (_, tpl) in set.Contents.Ammo)
                if (lk.CaliberOf(tpl) is { } cal) ammo[cal] = new() { [new MongoId(tpl)] = 1 };
            inv.Ammo = ammo;
        }
    }

    /// <summary>
    /// 12-13 전수조사: 세트가 안 정한 칸(Gravity·SPT 몫)의 후보 중 세트 아이템과 같이 못 입는 것을 뺀다. SPT는 얼굴 가리개를 머리보다 먼저 고르므로
    /// (타길라 용접 마스크 ↔ 세트 헬멧) 안 빼면 세트 쪽이 빠진다. 후보가 다 빠진 칸은 확률 0.
    /// </summary>
    internal static void DropClashes(BotTypeInventory inv, Dictionary<string, double>? chances, LoadoutSet set, ILoadoutLookup lk)
    {
        if (inv.Equipment == null) return;
        var mine = new List<(string Slot, string Tpl)>();
        foreach (var (slot, s) in set.Slots)
            if (s.Mode != "gravity" && s.Mode != "empty")
                foreach (var it in s.Items) if (!it.InGrid) mine.Add((slot, it.Tpl));
        if (mine.Count == 0) return;
        foreach (var (es, pool) in inv.Equipment)
        {
            var name = es.ToString();
            if (pool == null || pool.Count == 0 || (set.Slots.TryGetValue(name, out var own) && own.Mode != "gravity")) continue;
            var bad = pool.Keys.Where(k => { var t = k.ToString(); return mine.Any(m => lk.Conflicts(t, m.Tpl) || lk.BlocksSlot(t, m.Slot) || lk.BlocksSlot(m.Tpl, name)); }).ToList();
            if (bad.Count == 0) continue;
            foreach (var k in bad) pool.Remove(k);
            if (pool.Count == 0 && chances != null) chances[name] = 0;
        }
    }

    /// <summary>
    /// 전리품 고르기(GetLootFromCache) 결과를 세트가 고른 약·수류탄으로 바꾼다. 고른 게 없거나 다른 종류면 null(= Gravity 규칙).
    /// 개수는 바꾸지 않는다 — 몇 개 넣을지는 봇 생성 표(Healing·Grenades 가중치)를 따른다.
    /// </summary>
    public static Dictionary<MongoId, double>? LootFor(LoadoutSet? set, string lootType)
    {
        var list = lootType switch { "HealingItems" => set?.Contents.Meds, "GrenadeItems" => set?.Contents.Grenades, _ => null };
        if (list is not { Count: > 0 }) return null;
        var d = new Dictionary<MongoId, double>();
        foreach (var (tpl, w) in list)
            if (w > 0 && MongoId.IsValidMongoId(tpl)) d[new MongoId(tpl)] = d.GetValueOrDefault(new MongoId(tpl)) + w;
        return d.Count > 0 ? d : null;
    }

    /// <summary>부착물을 Gravity에 맡긴 총에 따로 지정한 탄창(없으면 null). SPT가 후보를 게임 자료에서 새로 만들 때도 지키게 한다.</summary>
    public static string? PinnedMag(LoadoutSet? set, string gunTpl) => set?.Slots.Where(s => s.Value.FreeParts && s.Value.Root?.Tpl == gunTpl)
        .Select(s => set.Contents.Mags.GetValueOrDefault(s.Key)).FirstOrDefault(m => m != null);

    /// <summary>세트가 이 탄을 골랐는지(그러면 Gravity 예비 탄·상탄 바꾸기가 손대지 않는다).</summary>
    public static bool AmmoPinned(LoadoutSet? set, string ammoTpl) => set != null && set.Contents.Ammo.Values.Contains(ammoTpl);

    /// <summary>칸 트리 → SPT 빌드 항목(새 id). 격자 안 물건·탄은 뺀다(탄은 봇 탄 목록으로). magTpl이 있으면 무기 탄창 부품을 그것으로.</summary>
    internal static List<Item> Build(IReadOnlyList<LoadoutItem> items, string? magTpl)
    {
        var res = new List<Item>();
        if (items.Count == 0) return res;
        var ids = new Dictionary<string, MongoId>(StringComparer.Ordinal);
        var skip = new HashSet<string>(StringComparer.Ordinal);
        var root = items[0];
        string? magId = null;
        foreach (var it in items)
        {
            bool isRoot = ReferenceEquals(it, root);
            if (!isRoot && (it.ParentId == null || skip.Contains(it.ParentId) || !ids.ContainsKey(it.ParentId) || it.InGrid || LoadoutPick.IsAmmoSlot(it.SlotId)))
            { skip.Add(it.Id); continue; }
            var tpl = it.Tpl;
            if (magTpl != null && it.ParentId == root.Id && it.SlotId == "mod_magazine") { tpl = magTpl; magId = it.Id; }
            else if (magId != null && it.ParentId == magId) { skip.Add(it.Id); continue; } // 바꾼 탄창의 아래(탄창 부품)는 버림
            var id = new MongoId();
            ids[it.Id] = id;
            res.Add(new Item { Id = id, Template = new MongoId(tpl), ParentId = isRoot ? null : ids[it.ParentId!].ToString(), SlotId = isRoot ? null : it.SlotId });
        }
        if (magTpl != null && magId == null)
            res.Add(new Item { Id = new MongoId(), Template = new MongoId(magTpl), ParentId = res[0].Id.ToString(), SlotId = "mod_magazine" });
        return res;
    }
}
