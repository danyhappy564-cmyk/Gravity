namespace Gravity.Gear;

/// <summary>장비 결정에 쓰는 아이템 한 개의 정보(서버 시작 때 DB에서 한 번 뽑음).</summary>
public sealed record ItemInfo(double Price, int ArmorClass, double Pen, bool Quest, bool Mod,
    bool Thermal = false, bool LongScope = false, bool Weapon = false, bool Plate = false, bool PlateSlots = false, double MaxDurability = 0,
    string Cat = "loot", IReadOnlySet<string>? RequiredSlots = null)
{
    public string Section { get; init; } = Weapon ? "weapons" : Pen > 0 ? "ammo" : Plate ? "plates" : "loot";
    public string Slot { get; init; } = "special";
    public string[] EquipmentSlots { get; init; } = [];
    public string[] PlatePositions { get; init; } = [];
    public string Source { get; init; } = "vanilla";
    public string? Name { get; init; }
    public bool Available { get; init; } = true;
    public string Caliber { get; init; } = "";
    /// <summary>2.0.4 #293: 총의 기본 탄(봇 탄 목록에 그 구경이 없으면 SPT가 이 탄을 그대로 쓴다).</summary>
    public string DefAmmo { get; init; } = "";
    /// <summary>2.0.4 #293: 총이 받는 탄(약실, 약실이 없으면 첫 탄창). SPT가 봇 탄을 고를 때 보는 목록과 같다.</summary>
    public IReadOnlySet<string>? GunAmmo { get; init; }
    /// <summary>1.1.9: 이 아이템을 파는 상인의 가장 낮은 충성도 레벨(1~4). 0 = 상인이 안 판다(모드 상인 포함, Fence 제외).</summary>
    public int TraderLevel { get; init; }
    /// <summary>2.0.9: 탄창에 들어가는 탄 수(탄창이 아니면 0).</summary>
    public int Rounds { get; init; }
    /// <summary>2.0.0 #176: 방어구 방호 지문(장비 칸·등급·최대 내구도·재질·무게·칸 크기). 방호가 없는 아이템은 빈 값.</summary>
    public string Twin { get; init; } = "";
}

/// <summary>
/// 아이템 정보와 자동 티어. 장비 칸 티어 = 모든 봇 목록에 그 칸으로 나오는 아이템을 가격순으로 7등분(판정 43).
/// 모드 아이템 = SPT 원본 items.json에 없는 아이템.
/// </summary>
public sealed class GearItems
{
    public static readonly GearItems Empty = new(new Dictionary<string, ItemInfo>(), []);

    public IReadOnlyDictionary<string, ItemInfo> Info { get; }
    /// <summary>장비 칸 이름 → 아이템 id → 티어(0~6).</summary>
    public IReadOnlyDictionary<string, Dictionary<string, int>> SlotTier { get; }
    /// <summary>자동 티어 근거: 칸마다 가격 순위(0부터)와 그 칸의 아이템 수.</summary>
    public IReadOnlyDictionary<string, Dictionary<string, (int Rank, int Size)>> SlotRank { get; }
    public IReadOnlyDictionary<string,string[]> PoolEquipment { get; }
    public IReadOnlyDictionary<string,IReadOnlyDictionary<string,string[]>> CompatibleMods { get; }
    /// <summary>모드 아이템 묶음(판마다 일부만 고르는 대상).</summary>
    public IReadOnlyList<string> ModWeapons { get; }
    public IReadOnlyList<string> ModEquipment { get; }
    public IReadOnlyList<string> ModAttachments { get; }
    /// <summary>1.1.0(#73): 기타 모드 아이템(의약품·수류탄·음식·전리품). 탄약은 무기를 따라가므로 판마다 고르지 않는다.</summary>
    public IReadOnlyList<string> ModOther { get; } = [];
    /// <summary>1.0.5 의상 탭: 모드 옷(Body·Feet) 목록.</summary>
    public IReadOnlyList<ClothingItem> Clothing { get; init; } = [];
    /// <summary>1.1.5 의상 레벨: SPT 원본 래그맨 의상(suits.json)이 쓰는 Body·Feet id → 그 의상 요구 프로필 레벨(가장 낮은 값). 모드 옷은 없다.</summary>
    public IReadOnlyDictionary<string, int> ClothingLevel { get; init; } = new Dictionary<string, int>();
    /// <summary>1.1.5 모드 옷 티어 규칙(옷 id → 규칙). 상인 판매 자료(모드가 넣은 Suits)로 정한다.</summary>
    public IReadOnlyDictionary<string, ModClothRule> ModClothRules { get; init; } = new Dictionary<string, ModClothRule>();
    /// <summary>1.0.9: 봇 원본 표의 부품 목록(부모 id → 칸 → 후보). USEC·BEAR 표가 먼저, 거기 없는 부모만 나머지 봇 표 합집합.
    /// 봇 표에 없던 총을 넣을 때 "맞는 부품 전부"(CompatibleMods) 대신 쓴다(GearCompatibility.AddMissing).</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string[]>> DonorMods { get; init; } = new Dictionary<string, IReadOnlyDictionary<string, string[]>>();

    public static readonly string[] WeaponSlots = ["FirstPrimaryWeapon", "SecondPrimaryWeapon", "Holster"];

    /// <param name="slotPools">(칸 이름, 아이템 id): 모든 봇 종류의 장비 목록. 부품은 칸 이름 "mods".</param>
    public GearItems(IReadOnlyDictionary<string, ItemInfo> info, IEnumerable<(string Slot, string Id)> slotPools,
        IReadOnlyDictionary<string,IReadOnlyDictionary<string,string[]>>? compatibleMods = null)
    {
        Info = info;
        CompatibleMods = compatibleMods ?? new Dictionary<string,IReadOnlyDictionary<string,string[]>>();
        PoolEquipment = info.Values.GroupBy(i=>i.Section+"/"+i.Slot).ToDictionary(g=>g.Key,g=>g.SelectMany(i=>i.EquipmentSlots).Distinct().ToArray());
        var bySlot = slotPools.Where(p => info.ContainsKey(p.Id)).GroupBy(p => p.Slot)
            .ToDictionary(g => g.Key, g => g.Select(p => p.Id).Distinct().ToList());
        var tiers = new Dictionary<string, Dictionary<string, int>>();
        var ranks = new Dictionary<string, Dictionary<string, (int, int)>>();
        foreach (var (slot, ids) in bySlot)
        {
            var (d, r) = RankGroup(slot, ids, info);
            tiers[slot] = d; ranks[slot] = r;
        }
        SlotTier = tiers; SlotRank = ranks;
        TwinOf = Twins(info);
        List<string> Mods(Func<string, bool> slotPick) => bySlot.Where(kv => slotPick(kv.Key)).SelectMany(kv => kv.Value)
            .Where(id => info[id].Mod).Distinct().OrderBy(id => id, StringComparer.Ordinal).ToList();
        ModWeapons = Mods(s => WeaponSlots.Contains(s)).Concat(info.Where(kv=>kv.Value.Available&&kv.Value.Mod&&kv.Value.Section=="weapons").Select(kv=>kv.Key)).Distinct().Order(StringComparer.Ordinal).ToArray();
        // PackNStrap 벨트는 판마다 고르는 모드 장비 묶음에 넣지 않는다(벨트 설정이 따로 정한다, 1.0.7).
        ModEquipment = Mods(s => s != "mods" && !WeaponSlots.Contains(s) && !s.Contains('/')).Concat(info.Where(kv=>kv.Value.Available&&kv.Value.Mod&&kv.Value.Section=="armor").Select(kv=>kv.Key))
            .Where(id => info[id].Slot != "belt").Distinct().Order(StringComparer.Ordinal).ToArray();
        ModAttachments = Mods(s => s == "mods").Concat(info.Where(kv=>kv.Value.Available&&kv.Value.Mod&&kv.Value.Section is "parts" or "plates").Select(kv=>kv.Key)).Distinct().Order(StringComparer.Ordinal).ToArray();
        ModOther = info.Where(kv => kv.Value.Mod && kv.Value.Available && kv.Value.Section is "meds" or "loot").Select(kv => kv.Key).Order(StringComparer.Ordinal).ToArray();
    }

    /// <summary>1.1.9 자동 티어 구간(0부터): 상인 최저 충성도 레벨 → (낮은 티어, 높은 티어). 상인이 안 파는 아이템은 0~6 전체.
    /// Relaxed Leveling 프리셋(직접 티어 1,024개)과 비교해 순위 상관 0.37 → 0.52, 평균 오차 2.22 → 1.57티어(fxh3d 제안).</summary>
    public static (int Lo, int Hi) Band(int traderLevel) => traderLevel switch
    {
        1 => (0, 1), 2 => (1, 3), 3 => (2, 4), >= 4 => (3, 5), _ => (0, 6)
    };

    /// <summary>
    /// 2.0.9: 모드 아이템은 상인 구간을 쓰지 않는다. 모드는 거의 다 상인 1레벨에서 팔아서, 수천만 루블짜리도 T2가 상한이었다.
    /// 모드 아이템의 상인 레벨은 세기가 아니라 '어디서 사나'일 뿐이라 가격만 본다.
    /// </summary>
    public static (int Lo, int Hi) Band(ItemInfo i) => Band(i.Mod ? 0 : i.TraderLevel);

    /// <summary>가격을 믿을 수 있는가: 0 이하나 99999·999999처럼 9로만 된 자리표시 값은 모르는 가격으로 본다.</summary>
    public static bool PriceKnown(double price)
    {
        if (price <= 0) return false;
        if (price < 99999) return true;
        var s = Math.Round(price).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return s.Any(ch => ch != '9');
    }

    /// <summary>자동 티어 근거 종류: pen(탄, 관통력순) · noprice(가격 모름, 가운데) · trader(상인 레벨 구간 안 가격순) · price(가격순 7등분).
    /// 벨트는 따로 다루지 않는다: GearBelts가 "봇 티어 이하, 가까울수록 자주"로 티어를 쓰므로 다른 장비와 같은 규칙.</summary>
    public static string WhyOf(string group, ItemInfo i) =>
        group.StartsWith("ammo/", StringComparison.Ordinal) ? "pen"
        : !PriceKnown(i.Price) ? "noprice" : i.TraderLevel > 0 && !i.Mod ? "trader" : "price";

    /// <summary>1.1.9 부착물 티어 보정(웹 gear.partsShift, −3~+3): 직접 티어가 없는 부착물의 자동 티어만 옮긴다.</summary>
    public static int Shifted(int tier, ItemInfo? i, int shift) =>
        shift != 0 && i is { Section: "parts" } ? Math.Clamp(tier + shift, 0, 6) : tier;

    /// <summary>한 비교 묶음의 자동 티어와 순위.
    /// 탄은 관통력 → 가격순(가격이 비싸도 관통이 낮으면 아래로).
    /// 나머지는 가격을 아는 것만 가격순으로 줄 세우고, 상인이 파는 아이템은 그 상인 레벨 구간 안에서만 움직인다.
    /// 가격을 모르는 아이템은 줄에서 빼고 구간 가운데(상인 미판매면 T4).</summary>
    public static (Dictionary<string, int> Tier, Dictionary<string, (int Rank, int Size)> Rank) RankGroup(string group, IReadOnlyList<string> ids, IReadOnlyDictionary<string, ItemInfo> info)
    {
        var d = new Dictionary<string, int>();
        var r = new Dictionary<string, (int, int)>();
        bool ammo = group.StartsWith("ammo/", StringComparison.Ordinal);
        var sorted = (ammo
                ? ids.OrderBy(id => info[id].Pen).ThenBy(id => PriceKnown(info[id].Price) ? info[id].Price : 0)
                : ids.Where(id => PriceKnown(info[id].Price)).OrderBy(id => info[id].Price))
            .ThenBy(id => id, StringComparer.Ordinal).ToList();
        int n = Math.Max(1, sorted.Count);
        for (int i = 0; i < sorted.Count; i++)
        {
            var (lo, hi) = ammo ? (0, 6) : Band(info[sorted[i]]);
            d[sorted[i]] = lo + Math.Min(hi - lo, i * (hi - lo + 1) / n);
            r[sorted[i]] = (i, sorted.Count);
        }
        foreach (var id in ids)
        {
            if (d.ContainsKey(id)) continue;
            var (lo, hi) = Band(info[id]);
            d[id] = (lo + hi) / 2;
            r[id] = (-1, sorted.Count);
        }
        return (d, r);
    }

    /// <summary>TierOf가 실제로 쓴 비교 묶음과 그 안의 가격 순위. 없으면 null.</summary>
    public (string Group, int Rank, int Size)? TierBasis(string slot, string id)
    {
        if (SlotRank.TryGetValue(slot, out var d) && d.TryGetValue(id, out var r)) return (slot, r.Rank, r.Size);
        if (Info.TryGetValue(id, out var i) && SlotRank.TryGetValue(i.Section + "/" + i.Slot, out var byKind) && byKind.TryGetValue(id, out r)) return (i.Section + "/" + i.Slot, r.Rank, r.Size);
        return null;
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string[]> _modFor = new();
    /// <summary>1.1.6 #106: 이 장비 칸에 들어가는 쓸 수 있는 모드 아이템(모드 자동 끼우기 후보).</summary>
    public string[] ModFor(string slot) => _modFor.GetOrAdd(slot, s => Info.Where(kv => kv.Value.Mod && kv.Value.Available && kv.Value.Section != "ammo" && kv.Value.EquipmentSlots.Contains(s)).Select(kv => kv.Key).Order(StringComparer.Ordinal).ToArray());

    private string[]? _soldVests;
    /// <summary>2.0.9: 상인이 파는 게임 기본 방탄복(모드 제외). PMC 낮은 티어 후보가 모자랄 때 더한다.</summary>
    public string[] SoldVests => _soldVests ??= Info.Where(kv => kv.Value is { Mod: false, Available: true, Quest: false, TraderLevel: > 0, Section: "armor" } && kv.Value.EquipmentSlots.Contains("ArmorVest"))
        .Select(kv => kv.Key).Order(StringComparer.Ordinal).ToArray();

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string[]> _ammoByPen = new();
    /// <summary>2.0.0 #177: 이 구경의 쓸 수 있는 탄(관통 높은 순, 같으면 비싼 순, 그다음 id).</summary>
    public string[] AmmoByPen(string caliber) => _ammoByPen.GetOrAdd(caliber, k => Info.Where(kv => kv.Value is { Section: "ammo", Available: true } && kv.Value.Slot == k)
        .OrderByDescending(kv => kv.Value.Pen).ThenByDescending(kv => PriceKnown(kv.Value.Price) ? kv.Value.Price : 0).ThenBy(kv => kv.Key, StringComparer.Ordinal)
        .Select(kv => kv.Key).ToArray());

    /// <summary>2.0.0 #176: 모드 방어구 id → 방호 지문이 같은 바닐라 아이템 id. 직접 티어가 없을 때 gear.inheritTier가 켜져 있으면 이 짝의 자동 티어를 쓴다.</summary>
    public IReadOnlyDictionary<string, string> TwinOf { get; }

    /// <summary>짝 고르기: 지문이 같은 바닐라 후보 중 이름 낱말이 가장 많이 겹치는 것 → 자동 티어가 낮은 것 → id 순.
    /// 12-12 가능성 시험(바닐라 방어구 하나 빼고 맞히기): 이름만 비교하면 82% 등급 일치, 지문이 같은 짝은 100%.</summary>
    private Dictionary<string, string> Twins(IReadOnlyDictionary<string, ItemInfo> info)
    {
        var res = new Dictionary<string, string>(StringComparer.Ordinal);
        var vanilla = info.Where(kv => !kv.Value.Mod && kv.Value.Available && kv.Value.Twin != "")
            .GroupBy(kv => kv.Value.Twin).ToDictionary(g => g.Key, g => g.Select(kv => kv.Key).ToArray());
        foreach (var (id, i) in info)
        {
            if (!i.Mod || i.Twin == "" || !vanilla.TryGetValue(i.Twin, out var cands)) continue;
            var mine = Words(i.Name);
            res[id] = cands.OrderByDescending(v => Overlap(mine, Words(info[v].Name)))
                .ThenBy(v => TierOf(info[v].EquipmentSlots.FirstOrDefault() ?? "", v)).ThenBy(v => v, StringComparer.Ordinal).First();
        }
        return res;
    }
    private static HashSet<string> Words(string? name) =>
        System.Text.RegularExpressions.Regex.Matches((name ?? "").ToLowerInvariant(), "[a-z0-9]+").Select(m => m.Value).Where(w => w.Length > 1).ToHashSet();
    private static double Overlap(HashSet<string> a, HashSet<string> b) => a.Count + b.Count == 0 ? 0 : (double)a.Intersect(b).Count() / a.Union(b).Count();

    /// <summary>2.0.0 #176: inherit이면 바닐라 짝이 있는 모드 아이템은 짝의 자동 티어.</summary>
    public int TierOf(string slot, string id, bool inherit) => inherit && TwinOf.TryGetValue(id, out var v) ? TierOf(slot, v) : TierOf(slot, id);

    public int TierOf(string slot, string id)
    {
        if(SlotTier.TryGetValue(slot,out var d)&&d.TryGetValue(id,out var t))return t;
        return Info.TryGetValue(id,out var i)&&SlotTier.TryGetValue(i.Section+"/"+i.Slot,out var byKind)&&byKind.TryGetValue(id,out t)?t:0;
    }
}

/// <summary>판마다 정하는 장비 상태: 이번 판 모드 아이템 묶음. 같은 판 봇은 같은 묶음을 쓴다.</summary>
public sealed class GearRaid
{
    /// <summary>null = 묶음 제한 없음(모든 모드 아이템 허용).</summary>
    public HashSet<string>? Allowed { get; }
    public int Weapons { get; }
    public int Equipment { get; }
    public int Attachments { get; }
    /// <summary>1.1.0: 뽑은 모드 무기가 꼭 달아야 하는 모드 부품(필수 칸)으로 자동 포함한 수.</summary>
    public int Required { get; init; }
    public int Other { get; init; }
    /// <summary>1.1.0: 이번 판 모드 의상(id). null = 의상 수 제한 없음.</summary>
    public HashSet<string>? Clothing { get; init; }

    public GearRaid(HashSet<string>? allowed, int w, int e, int a) { Allowed = allowed; Weapons = w; Equipment = e; Attachments = a; }

    /// <summary>1.0.x 호출 모양: 기타 0개, 의상 제한 없음.</summary>
    public static GearRaid Pick(GearItems items, bool subset, int weapons, int equipment, int attachments, int seed)
        => Pick(items, subset, weapons, equipment, attachments, 0, -1, seed);

    /// <param name="clothing">이번 판 모드 의상 수. 음수 = 제한 없음.</param>
    public static GearRaid Pick(GearItems items, bool subset, int weapons, int equipment, int attachments, int other, int clothing, int seed)
    {
        if (!subset) return new GearRaid(null, items.ModWeapons.Count, items.ModEquipment.Count, items.ModAttachments.Count) { Other = items.ModOther.Count };
        var rnd = new Random(seed ^ 0x6EA2);
        IEnumerable<string> Take(IReadOnlyList<string> all, int n) => all.OrderBy(_ => rnd.Next()).Take(Math.Max(0, n));
        var w = Take(items.ModWeapons, weapons).ToList();
        var e = Take(items.ModEquipment, equipment).ToList();
        // 1.1.0(#73): 뽑은 모드 무기·장비의 필수 칸 모드 부품은 개수와 별도로 넣는다 — 없으면 수신기·총열이 빠진 총이 되거나 총이 빠졌다.
        var need = RequiredMods(items, w.Concat(e), rnd);
        var a = Take(items.ModAttachments.Where(x => !need.Contains(x)).ToList(), attachments).ToList();
        var o = Take(items.ModOther, other).ToList();
        HashSet<string>? cl = clothing < 0 ? null : Take(items.Clothing.Select(x => x.Id).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToList(), clothing).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new GearRaid([.. w, .. e, .. need, .. a, .. o], w.Count, e.Count, a.Count) { Required = need.Count, Other = o.Count, Clothing = cl };
    }

    /// <summary>
    /// 부모들의 필수 칸(RequiredSlots)을 채울 모드 부품을 모은다(봇 표 → 호환 목록 순). 바닐라 후보가 있는 칸은 바닐라로 채워지므로 넣지 않고,
    /// 모드 후보만 있는 칸은 칸마다 최대 <paramref name="perSlot"/>개를 골라 그 부품의 필수 칸도 따라간다(1.1.0 실측: 다 넣으면 무기 15개에 446개).
    /// </summary>
    public static HashSet<string> RequiredMods(GearItems items, IEnumerable<string> roots, Random? rnd = null, int perSlot = 2)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var q = new Queue<string>(roots);
        while (q.Count > 0 && found.Count < 2000)
        {
            var id = q.Dequeue();
            if (!seen.Add(id)) continue;
            var req = items.Info.GetValueOrDefault(id)?.RequiredSlots;
            if (req == null || req.Count == 0) continue;
            items.DonorMods.TryGetValue(id, out var donor);
            items.CompatibleMods.TryGetValue(id, out var compat);
            foreach (var slot in req)
            {
                string[]? cands = donor != null && donor.TryGetValue(slot, out var d) && d.Length > 0 ? d : compat != null && compat.TryGetValue(slot, out var c) ? c : null;
                if (cands == null || cands.Any(x => items.Info.TryGetValue(x, out var vi) && !vi.Mod)) continue;
                var mods = cands.Where(x => items.Info.TryGetValue(x, out var xi) && xi.Mod).ToList();
                if (mods.Any(found.Contains)) continue; // 다른 부모가 이미 이 칸 후보를 넣음
                foreach (var x in (rnd == null ? mods : mods.OrderBy(_ => rnd.Next()).ToList()).Take(perSlot))
                    if (found.Add(x)) q.Enqueue(x);
            }
        }
        return found;
    }

    public bool ModAllowed(string id) => Allowed == null || Allowed.Contains(id);
}
