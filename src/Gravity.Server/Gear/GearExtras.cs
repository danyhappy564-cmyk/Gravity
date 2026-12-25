using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;

namespace Gravity.Gear;

/// <summary>
/// 1.1.0 봇별 장비·티어 화면에만 있던 칸의 실제 동작: 상탄/하탄, 상탄 따로 넣기, 귀중품·열쇠/카드, 의료품 남은 양.
/// SPT 객체에 손대는 부분은 패치가 부르고, 고르는 규칙은 시험할 수 있게 여기 둔다.
/// </summary>
public static class GearExtras
{
    // SPT 부모 클래스: 귀중품(Jewelry)·정보(Info)·기계 열쇠·키카드
    public const string Jewelry = "57864a3d24597754843f8721", InfoItem = "5448ecbe4bdc2d60728b4568",
        MechanicalKey = "5c99f98d86f7745c314214b3", Keycard = "5c164d2286f774194c5e69fa";

    /// <summary>같은 구경 탄 후보(막히지 않음·관통 상한 이하·티어 이하), 관통 낮은 순.</summary>
    public static List<(string Id, double Pen)> AmmoOptions(GearContext c, string caliber, double penCap)
    {
        var o = new List<(string, double)>();
        foreach (var (id, info) in c.Items.Info)
        {
            if (info.Section != "ammo" || info.Slot != caliber || info.Pen > penCap || c.Blocked(id)) continue;
            if (c.TierOf("ammo/" + caliber, id) > c.Pick.Tier) continue;   // 2.0.4: 직접 정한 티어도 지킨다(전에는 높은 티어로 정해 둔 탄이 상탄으로 들어갈 수 있었음)
            o.Add((id, info.Pen));
        }
        return o.OrderBy(x => x.Item2).ThenBy(x => x.Item1, StringComparer.Ordinal).ToList();
    }

    /// <summary>예비 탄: 지금 탄이 예비 탄 상한 이하면 그대로, 넘으면 상한 안에서 관통이 가장 높은 탄(없으면 null = 그대로).</summary>
    public static string? SpareAmmo(GearContext c, string current)
    {
        if (!c.Settings.SplitAmmo || LoadoutApply.AmmoPinned(GearRuntime.CurrentSet, current) || c.Info(current) is not { Section: "ammo" } info) return null;
        double cap = c.Caps.Spare;
        if (info.Pen <= cap) return null;
        var opts = AmmoOptions(c, info.Slot, cap);
        return opts.Count == 0 ? null : opts[^1].Id;
    }

    /// <summary>상탄: 지금 탄보다 관통이 높은 같은 구경 탄 중 가장 좋은 것(장전 탄 상한 안). 없으면 null.</summary>
    public static string? TopAmmo(GearContext c, string current)
    {
        if (LoadoutApply.AmmoPinned(GearRuntime.CurrentSet, current) || c.Info(current) is not { Section: "ammo" } info) return null;
        var opts = AmmoOptions(c, info.Slot, c.Caps.Pen);
        return opts.Count > 0 && opts[^1].Pen > info.Pen ? opts[^1].Id : null;
    }

    /// <summary>탄창 한 묶음을 아래(원래 탄)·위(상탄)로 나눌 발 수. 2발 미만이면 0.</summary>
    public static int TopCount(int rounds, double pct) =>
        rounds < 2 ? 0 : Math.Clamp((int)Math.Round(rounds * pct / 100.0), 1, rounds - 1);

    /// <summary>
    /// 봇 인벤토리의 탄창(cartridges 칸)마다 위쪽 일부를 상탄으로 바꾼다. 위쪽 = 같은 탄창 안 마지막 묶음 다음 칸(location이 큰 쪽, 먼저 나감).
    /// 바꾼 탄창 수를 돌려준다.
    /// </summary>
    public static int TopLoad(List<Item> items, GearContext c, Random rnd)
    {
        var role = c.Role;
        if (!role.TopOn || rnd.NextDouble() * 100 >= role.TopChance) return 0;
        int done = 0;
        foreach (var mag in items.Where(i => i.SlotId != null).GroupBy(i => i.ParentId).ToList())
        {
            var carts = mag.Where(i => i.SlotId == "cartridges").ToList();
            if (carts.Count != 1 || mag.Key == null) continue;   // 이미 여러 묶음이면 건드리지 않음
            var bottom = carts[0];
            int n = (int)(bottom.Upd?.StackObjectsCount ?? 0);
            int top = TopCount(n, role.TopPct);
            if (top == 0 || TopAmmo(c, bottom.Template.ToString()) is not { } better) continue;
            bottom.Upd!.StackObjectsCount = n - top;
            bottom.Location = 0;
            items.Add(new Item { Id = new MongoId(), Template = better, ParentId = mag.Key, SlotId = "cartridges", Location = 1, Upd = new Upd { StackObjectsCount = top } });
            done++;
        }
        return done;
    }

    /// <summary>가격 순 7등분 중 봇 티어 이하 칸에서 하나(후보 없으면 null).</summary>
    public static string? PickByBand(IReadOnlyList<(string Id, double Price)> pool, int tier, Random rnd)
    {
        if (pool.Count == 0) return null;
        var sorted = pool.OrderBy(x => x.Price).ThenBy(x => x.Id, StringComparer.Ordinal).ToList();
        int upto = Math.Max(1, (int)Math.Ceiling(sorted.Count * (Math.Clamp(tier, 0, 6) + 1) / 7.0));
        return sorted[rnd.Next(0, upto)].Id;
    }

    /// <summary>귀중품·열쇠/카드 후보: 부모 클래스로 고른 뒤 막힌 것(블랙리스트·퀘스트·꺼진 모드)을 뺀다.</summary>
    public static List<(string Id, double Price)> Pool(GearContext c, IEnumerable<string> ids) =>
        ids.Where(id => !c.Blocked(id)).Select(id => (id, c.Items.Info.TryGetValue(id, out var i) ? i.Price : 0)).ToList();

    /// <summary>의료품·음식 남은 양 무작위를 끈 봇: 가득 채운다.</summary>
    public static int FillConsumables(IEnumerable<Item> items, Func<MongoId, TemplateItem?> tpl)
    {
        int n = 0;
        foreach (var it in items)
        {
            if (it.Upd == null || tpl(it.Template) is not { Properties: { } p }) continue;
            if (it.Upd.MedKit != null && p.MaxHpResource is > 0) { it.Upd.MedKit.HpResource = p.MaxHpResource.Value; n++; }
            if (it.Upd.FoodDrink != null && p.MaxResource is > 0) { it.Upd.FoodDrink.HpPercent = p.MaxResource.Value; n++; }
        }
        return n;
    }

    /// <summary>
    /// 1.1.5(1차 하네스 2026-11-27): SPT는 헤드셋·안경·얼굴 가리개를 고를 때 헬멧 본체만 보고, 헬멧에 달린 귀 보호대·바이저는 보지 않는다.
    /// 그래서 FAST Ears + ComTac, 바이저(안경 막음) + 안경 같은 조합이 나온다. 머리 장비끼리 막거나(Blocks*) 충돌(ConflictingItems)하면
    /// 헤드셋·안경·얼굴 가리개 쪽을 통째로(달린 것까지) 뺀다. 뺀 칸 이름을 돌려준다.
    /// </summary>
    public static List<string> DropHeadClashes(List<Item> items, string? equipmentId, Func<MongoId, WearRule?> rule)
    {
        var dropped = new List<string>();
        if (string.IsNullOrEmpty(equipmentId)) return dropped;
        Item? Top(string slot) => items.FirstOrDefault(i => i.ParentId == equipmentId && i.SlotId == slot);
        bool Clash(IEnumerable<Item> a, IEnumerable<Item> b, string targetSlot)
        {
            var bl = b.ToList();
            foreach (var o in a)
            {
                var r = rule(o.Template);
                if (r != null && r.Blocks(targetSlot)) return true;
                foreach (var m in bl)
                    if (r?.Conflicts.Contains(m.Template) == true || rule(m.Template)?.Conflicts.Contains(o.Template) == true) return true;
            }
            return false;
        }
        List<Item> Tree(Item top) { var ids = Subtree(items, top.Id.ToString()); return items.Where(x => ids.Contains(x.Id.ToString())).ToList(); }

        foreach (var slot in HeadTargets)
        {
            var root = Top(slot);
            if (root == null) continue;
            var mine = Tree(root);
            var otherTops = HeadSlots.Where(s => s != slot).Select(Top).Where(t => t != null).Select(t => t!).ToList();
            var others = otherTops.SelectMany(Tree).ToList();
            // 남이 이 칸을 막거나, 이쪽이 이미 차 있는 다른 머리 칸을 막거나(CQCM 마스크 → 헬멧), 서로 충돌하면 이쪽을 뺀다
            bool blocksOther = mine.Any(m => rule(m.Template) is { } r && otherTops.Any(t => r.Blocks(t.SlotId!)));
            if (!blocksOther && !Clash(others, mine, slot)) continue;
            items.RemoveAll(i => mine.Contains(i));
            dropped.Add(slot);
        }
        // 헬멧 안 부품끼리 충돌(FAST 안면 보호대 ↔ SLAAP 판 등): 나중 부품을 통째로 뺀다. 헬멧 기본 방탄 칸(Helmet_*)은 건드리지 않는다.
        if (Top("Headwear") is { } hw)
        {
            var parts = Tree(hw).Where(x => x != hw && x.SlotId?.StartsWith("Helmet_", StringComparison.OrdinalIgnoreCase) != true).ToList();
            for (int i = 0; i < parts.Count; i++)
                for (int j = i + 1; j < parts.Count; j++)
                {
                    var (x, y) = (parts[i], parts[j]);
                    if (!items.Contains(x) || !items.Contains(y)) continue;
                    if (rule(x.Template)?.Conflicts.Contains(y.Template) != true && rule(y.Template)?.Conflicts.Contains(x.Template) != true) continue;
                    var yt = Tree(y);
                    items.RemoveAll(k => yt.Contains(k));
                    dropped.Add("Headwear/" + y.SlotId);
                }
        }
        // 방탄 리그가 막거나 충돌하는 방탄복(SVM EquipRigsWithArmors 대비): 방탄복 쪽을 뺀다(리그에는 탄창·약이 들어 있음).
        if (Top("ArmorVest") is { } vest && Top("TacticalVest") is { } rig)
        {
            var vt = Tree(vest);
            if (Clash(Tree(rig), vt, "ArmorVest")) { items.RemoveAll(i => vt.Contains(i)); dropped.Add("ArmorVest"); }
        }
        return dropped;
    }

    /// <summary>
    /// 1.1.5(1차 하네스 F-cap): SPT는 예비 탄창 수 가중치를 총마다 적용해(AddWeaponAndMagazinesToInventory) 총이 둘이면 상한의 두 배까지 나온다.
    /// 화면 설명대로 '봇 전체' 상한에 맞춰 넘친 예비 탄창(탄 포함)을 뺀다. 주무기에 맞지 않는 탄창부터 빼고, 총에 꽂힌 탄창·보안 컨테이너는 건드리지 않는다.
    /// </summary>
    public static int TrimSpareMags(List<Item> items, string? equipmentId, int cap, Func<string, bool> isMag, Func<MongoId, TemplateItem?> tpl)
    {
        if (string.IsNullOrEmpty(equipmentId) || cap < 0) return 0;
        var spare = SpareMags(items, equipmentId, isMag);
        if (spare.Count <= cap) return 0;
        var primary = items.FirstOrDefault(i => i.ParentId == equipmentId && i.SlotId == "FirstPrimaryWeapon");
        var fits = new HashSet<MongoId>();
        if (primary != null && tpl(primary.Template)?.Properties?.Slots is { } ps)
            foreach (var sl in ps.Where(x => x.Name == "mod_magazine"))
                foreach (var f in sl.Properties?.Filters ?? []) foreach (var m in f.Filter ?? []) fits.Add(m);
        var drop = spare.OrderBy(m => fits.Contains(m.Template) ? 1 : 0).Take(spare.Count - cap).ToList();
        foreach (var m in drop) { var ids = Subtree(items, m.Id.ToString()); items.RemoveAll(i => ids.Contains(i.Id.ToString())); }
        return drop.Count;
    }

    /// <summary>예비 탄창: 총에 꽂힌 탄창(mod_magazine)·보안 컨테이너 안을 뺀 탄창. 여분 탄창 최소 1개와 상한 자르기가 같은 기준을 쓴다.</summary>
    public static List<Item> SpareMags(List<Item> items, string? equipmentId, Func<string, bool> isMag)
    {
        if (string.IsNullOrEmpty(equipmentId)) return [];
        var sc = items.FirstOrDefault(i => i.ParentId == equipmentId && i.SlotId == "SecuredContainer");
        var hidden = sc == null ? new HashSet<string>() : Subtree(items, sc.Id.ToString());
        return items.Where(i => i.SlotId != "mod_magazine" && !hidden.Contains(i.Id.ToString()) && isMag(i.Template.ToString())).ToList();
    }

    private static readonly string[] HeadTargets = ["Earpiece", "Eyewear", "FaceCover"];
    private static readonly HashSet<string> HeadSlots = ["Headwear", "Earpiece", "Eyewear", "FaceCover"];


    /// <summary>id와 그 아래 모든 아이템 id.</summary>
    private static HashSet<string> Subtree(List<Item> items, string id)
    {
        var set = new HashSet<string> { id };
        for (bool grew = true; grew;)
        {
            grew = false;
            foreach (var i in items)
                if (i.ParentId != null && set.Contains(i.ParentId) && set.Add(i.Id.ToString())) grew = true;
        }
        return set;
    }
}
