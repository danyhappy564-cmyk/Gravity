using Gravity.Core;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;

namespace Gravity.Gear;

/// <summary>
/// 봇 하나에 대한 장비 기준. Apply가 만들고, SPT가 나중에 새로 만드는 목록(동적 부품·방탄판·전리품 캐시)도 같은 기준으로 거른다.
/// </summary>
public sealed class GearContext
{
    public required GearPick Pick { get; init; }
    public required GearSettings Settings { get; init; }
    public required TierCaps Caps { get; init; }
    public required GearItems Items { get; init; }
    public required GearRaid Raid { get; init; }
    /// <summary>이 봇에 해당하는 블랙리스트 id.</summary>
    public required HashSet<string> Black { get; init; }
    public bool ThermalOk { get; init; }
    public bool LongOk { get; init; }
    /// <summary>1.1.0: 이번 레이드 맵 id(소문자, 모르면 null)와 밤 여부. 맵별 무기 성향·밤 손전등에 쓴다.</summary>
    public string? Map { get; init; }
    public bool Night { get; init; }
    /// <summary>1.1.7 #108: 이 봇의 야투경 칸 확률(낮·밤)과, 레이드 중 낮밤 전환으로 큰 쪽으로 만들었는지(뒤에서 유지 표시를 남김).</summary>
    public double NvgDay { get; set; }
    public double NvgNight { get; set; }
    public bool NvgFollow { get; set; }
    /// <summary>2.0.5: '조준경 항상'일 때 이 봇의 총에서 조준경까지 이어지는 칸.</summary>
    internal GearScopeRoute? ScopeRoute { get; set; }
    /// <summary>2.0.5: 이 봇 티어의 부품만으로는 조준경까지 갈 수 없는 총에만 쓰는 길.</summary>
    internal GearScopeRoute? ScopeRouteAny { get; set; }
    public RoleGear Role => Settings.RoleFor(Pick.RoleId);
    /// <summary>1.1.5 이 봇의 장비 고르는 범위(봇별 설정이 global이면 전체 설정).</summary>
    public string TierRange => Role.TierRange is "exact" or "near" or "all" or "down" ? Role.TierRange : Settings.TierRange;
    /// <summary>1.0.7 PackNStrap: 벨트 아이템이 있어 완장 칸을 Gravity가 정하는지.</summary>
    public bool BeltManaged { get; set; }
    /// <summary>1.0.7 PackNStrap: 이 봇의 완장 칸 벨트 목록. null = 벨트 안 참.</summary>
    public Dictionary<MongoId, double>? Belts { get; set; }
    /// <summary>1.0.7 PackNStrap: 실제로 찬 벨트 id(수납 칸 등록됨). null = 안 참.</summary>
    public string? BeltWorn { get; set; }

    public ItemInfo? Info(string id)
    {
        if (!Items.Info.TryGetValue(id, out var x)) return null;
        var thermal = (x.Thermal || Settings.ThermalAdd.Contains(id)) && !Settings.ThermalRemove.Contains(id);
        return thermal == x.Thermal ? x : x with { Thermal = thermal };
    }

    /// <summary>부모 아이템의 이 칸이 필수 칸인지(방어구 내장 부품 등). SPT는 필수 칸 후보가 비면 봇 생성 전체가 실패한다.</summary>
    public bool Required(string? parentId, string slotName) =>
        parentId != null && Items.Info.TryGetValue(parentId, out var p) && p.RequiredSlots?.Contains(slotName.ToLowerInvariant()) == true;

    public int TierOf(string slot, string id) => Settings.ItemTier.TryGetValue(id, out var tier) && tier is >= 1 and <= 7
        ? tier - 1 : GearItems.Shifted(Items.TierOf(slot, id, Settings.InheritTier), Items.Info.GetValueOrDefault(id), Settings.PartsShift);

    /// <summary>1.1.0 전리품 목록용: 막힌 것 + 열쇠 넣기를 끈 봇의 열쇠·키카드.</summary>
    public bool LootBlocked(string id) => Blocked(id) || (!Role.Keys && Items.Info.TryGetValue(id, out var x) && x.Cat == "key");

    /// <summary>블랙리스트·퀘스트 템·이번 판 묶음 밖 모드 아이템(1.1.0: 탄약은 무기를 따라가므로 묶음 검사 안 함)·PMC 전용 모드 아이템. 어떤 경우에도 되살리지 않는다.</summary>
    public bool Blocked(string id) => Blocked(id, false, false);

    /// <param name="anySample">참이면 '이번 판에 뽑힌 모드 아이템 묶음'은 따지지 않는다.</param>
    /// <param name="ownPart">참이면 그 모드의 부착물을 꺼 둔 것·모드 아이템 PMC 전용도 따지지 않는다(이미 든 그 모드 총의 자기 부품일 때만 쓴다).</param>
    public bool Blocked(string id, bool anySample, bool ownPart)
    {
        if (Black.Contains(id)) return true;
        if (Info(id) is not { } info) return false;
        // 2.0.0 #209: 봇이 쓸 수 없는 아이템(거치 무기, 게임이 'DO NOT USE'로 막은 것, 파편 템플릿)은 SPT 기본 목록에 있어도 늘 막는다 — 기본 블랙리스트처럼.
        if (!info.Available) return true;
        if (info.Quest && (Settings.NoQuest || Settings.BlockQuest || !Role.Quest)) return true;
        // 1.0.9: 모드 아이템 전체 스위치가 꺼지면 모드 아이템은 막는다. PackNStrap 벨트는 따로 있는 벨트 설정(pns.on)을 따른다.
        if (info.Mod && !Settings.ModsOn && !GearBelts.IsBelt(Items, id)) return true;
        if (info.Mod && ((!ownPart && Settings.ModDisabled(info)) || (!anySample && info.Section != "ammo" && !Raid.ModAllowed(id)) || (!ownPart && Settings.ModPmcOnly && !Pick.Pmc))) return true;
        // 가져온 원작 프리셋 표(only): 모드 아이템은 어느 칸에서도 쓰지 않는다(부착물·탄약·소모품 포함, 모드 설정과 무관).
        // 1.1.6 #106: 모드 자동 끼우기(기본 켬)가 켜져 있으면 목록 전용 표에도 모드 아이템을 끼워 넣는다(그 총의 모드 부품도 허용). 끄면 예전처럼 막는다.
        if (info.Mod && !Settings.ModAutoFill && Settings.TableFor(Pick.RoleId, Pick.Tier).Only) return true;
        return false;
    }
}

/// <summary>
/// 봇 하나의 복제본(BotType)을 티어에 맞게 고친다. SPT가 봇마다 복제하므로 DB 원본은 그대로다.
/// </summary>
public static class GearApply
{
    private static readonly string[] Managed =
        ["Headwear", "Earpiece", "FaceCover", "ArmorVest", "TacticalVest", "Backpack", "FirstPrimaryWeapon", "SecondPrimaryWeapon", "Holster", "Eyewear"];
    private static readonly string[] ClassCapped = ["Headwear", "ArmorVest", "TacticalVest"];

    private static double PenCap(GearContext c) =>
        c.Pick.Group == "scavs" ? Math.Min(c.Settings.Tiers[c.Pick.Tier].Pen, c.Settings.ScavPenCap) : c.Settings.Tiers[c.Pick.Tier].Pen;

    /// <summary>2.0.6: AppleTree 세트는 탄 목록을 고친 뒤에 입혀지므로, 세트가 새로 쥐여 준 총의 구경도 같은 규칙으로 채운다. 세트가 고른 탄은 그대로.</summary>
    internal static void AmmoForSet(BotType bot, GearContext c)
    {
        if (bot.BotInventory is not { Equipment: not null, Ammo: { } ammo } inv) return;
        inv.Ammo = new(ammo);
        AddMissingCalibers(inv, c, c.Settings.TableFor(c.Pick.RoleId, c.Pick.Tier), PenCap(c));
    }

    /// <summary>
    /// 2.0.4 #293: Gravity가 쥐여 준 총의 구경이 봇 탄 목록에 없으면 SPT는 총의 기본 탄을 그대로 쓴다(T1 PMC의 .357 리볼버가 관통 35 FMJ,
    /// 다른 총을 복제해 만든 모드 총은 원본 총의 탄). 그 기본 탄이 봇 티어·관통 상한을 넘거나 총의 구경이 아닐 때만, 같은 구경에서 맞는 탄 목록을 만들어 준다.
    /// 총이 실제로 받는 탄만 넣고, 그 구경 총 가운데 하나라도 맞는 탄이 없으면 손대지 않는다(SPT가 다른 구경을 찾다 오류가 날 수 있음).
    /// </summary>
    private static void AddMissingCalibers(BotTypeInventory inv, GearContext c, GearTable table, double penCap)
    {
        if (inv.Equipment == null || inv.Ammo == null) return;
        var guns = new Dictionary<string, List<ItemInfo>>(StringComparer.Ordinal);
        foreach (var (slot, list) in inv.Equipment)
        {
            if (list == null || !GearItems.WeaponSlots.Contains(slot.ToString())) continue;
            foreach (var (gun, w) in list)
            {
                if (w <= 0 || c.Info(gun.ToString()) is not { Caliber: { Length: > 0 } cal, GunAmmo.Count: > 0 } info) continue;
                if (cal == "Caliber9x18PMM") cal = "Caliber9x18PM"; // SPT도 이렇게 고쳐 읽는다
                if (inv.Ammo.TryGetValue(cal, out var have) && have is { Count: > 0 }) continue;
                if (!guns.TryGetValue(cal, out var g)) guns[cal] = g = [];
                g.Add(info);
            }
        }
        foreach (var (cal, list) in guns)
        {
            bool Bad(ItemInfo gun) => c.Info(gun.DefAmmo) is { } def && (def.Slot != cal || def.Pen > 0 && (def.Pen > penCap || c.TierOf("ammo/" + def.Slot, gun.DefAmmo) > c.Pick.Tier));
            if (!list.Any(Bad)) continue;
            var fit = FittingAmmo(c, table, cal, penCap, false).Select(x => x.Id).ToList();
            if (list.Any(g => !g.GunAmmo!.Overlaps(fit))) fit = FittingAmmo(c, table, cal, penCap, true).Select(x => x.Id).ToList(); // 모드 구경은 모드 탄뿐
            if (fit.Count == 0 || list.Any(g => !g.GunAmmo!.Overlaps(fit))) continue;
            inv.Ammo[cal] = fit.Where(id => list.Any(g => g.GunAmmo!.Contains(id))).ToDictionary(id => (MongoId)id, _ => 1.0);
        }
    }

    /// <summary>2.0.4 #293: 이 구경에서 봇 티어와 관통 상한을 모두 지키는 쓸 수 있는 탄과 그 티어(막힌 탄·표에서 0으로 둔 탄 제외). 없으면 빈 목록.</summary>
    private static List<(string Id, int Tier)> FittingAmmo(GearContext c, GearTable table, string caliber, double penCap, bool mods)
    {
        var res = new List<(string, int)>();
        foreach (var id in c.Items.AmmoByPen(caliber))
        {
            var info = c.Items.Info[id];
            if (info.Pen > penCap || (info.Mod && !mods) || c.Blocked(id) || GearPools.Weight(table, info, id) is <= 0) continue;
            int at = c.TierOf("ammo/" + caliber, id);
            if (at <= c.Pick.Tier) res.Add((id, at));
        }
        return res;
    }

    /// <summary>티어 거리 d(봇 티어 − 아이템 티어, 0 이상)의 무게 배율. 웹 기본 표 max(2, 30 − 6d)와 같은 모양.</summary>
    public static double Factor(int d) => Math.Max(2, 30 - 6 * d) / 30.0;

    /// <summary>
    /// 2.0.0 #177(외부 제보 12-12) 탄약만 최고 관통: 봇의 구경마다 그 구경에서 가장 관통이 센 탄 하나만 남긴다.
    /// 장비 적용이 꺼진 봇(보스 기본값)도 쓸 수 있게 장비·무기 목록은 건드리지 않는다. 막힌 탄(블랙리스트·꺼진 모드·퀘스트)은 건너뛴다.
    /// 관통이 같으면 비싼 탄. 쓸 탄이 없는 구경은 그대로 둔다. 바꾼 구경 수를 돌려준다.
    /// </summary>
    public static int BestAmmo(BotType bot, GearContext c)
    {
        var ammo = bot.BotInventory?.Ammo;
        if (ammo == null) return 0;
        int n = 0;
        foreach (var (caliber, pool) in ammo)
        {
            if (pool == null) continue;
            var best = c.Items.AmmoByPen(caliber).FirstOrDefault(id => !c.Blocked(id));
            if (best == null) continue;
            pool.Clear();
            pool[new MongoId(best)] = 1;
            n++;
        }
        return n;
    }

    /// <summary>관통력 → 탄약 티어: 관통 상한이 그 값 이상인 첫 티어.</summary>
    public static int AmmoTier(IReadOnlyList<TierCaps> tiers, double pen)
    {
        for (int i = 0; i < tiers.Count; i++) if (pen <= tiers[i].Pen) return i;
        return tiers.Count - 1;
    }

    public static HashSet<string> BlackFor(GearSettings g, GearPick pick) =>
        g.Blacklist.Where(e => (e.Tiers is null || e.Tiers.Contains(pick.Tier + 1))
                && e.Bots.Any(b => b == "all" || b == pick.Group || b == pick.RoleId || (b == "scav" && pick.Group == "scavs")))
            .Select(e => e.Id).ToHashSet();

    public static GearContext Context(GearSettings g, GearPick pick, GearItems items, GearRaid raid, bool night, Random rnd, string? map = null)
    {
        var caps = g.Tiers[pick.Tier];
        return new GearContext
        {
            Pick = pick, Settings = g, Caps = caps, Items = items, Raid = raid, Black = BlackFor(g, pick),
            ThermalOk = (g.ThermalsT7 && pick.Tier == 6) || (night && rnd.NextDouble() * 100 < g.NightThermal),
            LongOk = rnd.NextDouble() * 100 < caps.LongScope,
            Map = string.IsNullOrEmpty(map) ? null : map.ToLowerInvariant(), Night = night
        };
    }

    /// <summary>결과 요약(시험·로그용).</summary>
    public sealed record Result(int Removed, int Restored);

    public static Result Apply(BotType bot, GearSettings g, GearPick pick, GearItems items, GearRaid raid, bool night, Random rnd) =>
        Apply(bot, Context(g, pick, items, raid, night, rnd), night, rnd);

    public static Result Apply(BotType bot, GearContext c, bool night, Random rnd)
    {
        int removed = 0, restored = 0;
        var emptySlots = new List<string>();
        var g = c.Settings;
        var pick = c.Pick;
        var caps = c.Caps;
        var inv = bot.BotInventory;
        var addedEquipment = new HashSet<string>();

        var table = WithoutDeadGuns(g.TableFor(pick.RoleId, pick.Tier), c);
        bool allowArmouredRig = rnd.NextDouble() * 100 < table.Chance.GetValueOrDefault("armouredRig", 100);

        // 1) 장비 목록
        if (inv?.Equipment != null)
        {
            foreach(var slot in Enum.GetValues<SPTarkov.Server.Core.Models.Enums.EquipmentSlots>())
                if(!inv.Equipment.ContainsKey(slot)&&GearPools.Controls(table,slot.ToString(),c.Items))inv.Equipment[slot]=new();
            foreach (var (slotEnum, pool) in inv.Equipment)
            {
                if (pool == null) continue;
                var slot = slotEnum.ToString();
                var orig = pool.ToList();
                bool controls = GearPools.Controls(table, slot, c.Items), userSlot = false;
                bool managed = Managed.Contains(slot);
                // 1.1.6: 첫 판은 봇별 표대로. 표에 무게를 준 아이템이 하나도 남지 않으면(모드 삭제·블랙리스트·위 티어 직접 지정)
                // 그 칸을 비우지 않고 표 없이(아이템 티어 규칙으로) 한 번 더 거른다. 0%만 넣은 칸(Wants 거짓)은 일부러 끈 것이라 그대로 비운다.
                for (int pass = 0; pass < 2; pass++)
                {
                bool useTable = pass == 0;
                userSlot = useTable && controls;
                if (useTable)
                {
                    // 실제 DB에 있고 이 장비 칸에 맞는 아이템만 추가한다. DB 원본은 SPT가 만든 봇 복제본과 분리되어 있다.
                    // 1.1.6 #106: 중괄호가 없어 아래 else가 안쪽 if(TryAdd)에 붙어, 원래 목록에 이미 있는 표 아이템을 만나면 목록을 원래대로 되돌려 앞서 넣은 표 아이템이 사라졌다.
                    foreach (var id in GearPools.Seeds(table,c.Items,slot))
                        if(pool.TryAdd(id,1))addedEquipment.Add(id);
                }
                else { pool.Clear(); foreach (var (k, v) in orig) pool[k] = v; }
                var candidates = pool.ToList();
                foreach (var (mid, w) in candidates)
                {
                    var id = mid.ToString();
                    var info = c.Info(id);
                    var manualWeight = info == null || !useTable ? null : GearPools.Weight(table, info, id, slot, controls);
                    if (manualWeight.HasValue) userSlot = true;
                    bool drop = c.Blocked(id);
                    if (manualWeight is <= 0) drop = true;
                    if(!managed&&!drop&&manualWeight.HasValue)pool[mid]=manualWeight.Value;
                    if (!drop && managed)
                    {
                        int t = c.TierOf(slot, id);
                        if (g.ItemTier.ContainsKey(id) ? t > pick.Tier : !manualWeight.HasValue && t > pick.Tier) drop = true;
                        else if (info != null && ClassCapped.Contains(slot) && info.ArmorClass > caps.FMax) drop = true;
                        else if (slot == "TacticalVest" && !allowArmouredRig && info != null && (info.ArmorClass > 0 || info.PlateSlots)) drop = true;
                        else pool[mid] = manualWeight ?? w * Factor(pick.Tier - t) * (info?.Mod == true ? g.ModMult / 100.0 : 1);
                    }
                    if (drop) { pool.Remove(mid); removed++; }
                }
                if (managed && useTable && controls) TableShare(pool, orig, slot, table, c);
                // 1.1.5 장비 후보 범위(gear.tierRange): 자동 티어 아이템 중 봇 티어(near는 한 단계 아래까지)보다 낮은 것은 뺀다.
                // 사람이 표에 무게를 직접 준 아이템은 그대로 둔다. 다 빠지면 남은 것 중 가장 가까운 아래 티어만 남긴다(스캐브처럼 원래 목록이 낮은 봇).
                // 1.1.6 #106 모드 자동 끼우기: 원래 목록·표에 없는 모드 아이템을 아이템 티어대로 더한다(이번 판 모드 묶음·블랙리스트·PMC 전용 등은 Blocked가 거름).
                // 표의 이 칸에 모드 아이템이 하나라도 있으면(0% 포함) 사람이 고른 것이라 건너뛰고, 0%만 넣어 끈 칸도 건너뛴다.
                if (managed && g.ModAutoFill && g.ModsOn && !(useTable && controls && !GearPools.Wants(table, slot, c.Items)) && !TableHasMod(table, slot, c.Items))
                {
                    var pos = pool.Where(kv => kv.Value > 0).Select(kv => kv.Value).ToList();
                    double baseW = pos.Count > 0 ? pos.Average() : 1;
                    foreach (var id in c.Items.ModFor(slot))
                    {
                        var mid = new MongoId(id);
                        if (pool.ContainsKey(mid) || c.Blocked(id)) continue;
                        int t = c.TierOf(slot, id);
                        if (t > pick.Tier) continue;
                        var inf = c.Info(id);
                        if (inf != null && ClassCapped.Contains(slot) && inf.ArmorClass > caps.FMax) continue;
                        if (slot == "TacticalVest" && !allowArmouredRig && inf != null && (inf.ArmorClass > 0 || inf.PlateSlots)) continue;
                        pool[mid] = baseW * Factor(pick.Tier - t) * g.ModMult / 100.0;
                        addedEquipment.Add(id);
                    }
                }
                if (managed && slot == "ArmorVest" && pick.Pmc && pick.Tier < 3 && !(useTable && controls)) FillVests(pool, slot, c, addedEquipment);
                if (managed && c.TierRange != "all") RangeFilter(pool, slot, table, c, useTable && controls);
                // 1.1.5(1차 하네스 F-plate): 앞·뒤판 칸에 이 티어 등급 범위([FMin,FMax]) 판이 하나도 안 들어가는 방탄복·리그는 뺀다.
                // 그대로 두면 판 거르기가 '가장 가까운 등급'으로 대체해 T5에 3급 판, T1에 5급 옆판이 들어간다. 다른 후보가 남을 때만 뺀다.
                if (slot is "ArmorVest" or "TacticalVest" && GearRuntime.Templates is { } tp)
                {
                    var bad = pool.Where(kv => kv.Value > 0 && !PlateRangeFits(kv.Key, caps, tp, c)).Select(kv => kv.Key).ToList();
                    if (bad.Count > 0 && bad.Count < pool.Count(kv => kv.Value > 0))
                        foreach (var m in bad) { pool.Remove(m); removed++; }
                }
                if (useTable && userSlot && !pool.Any(kv => kv.Value > 0) && GearPools.Wants(table, slot, c.Items))
                {
                    var line = $"봇별 표 칸 비어 아이템 티어로 / Table slot empty, item tiers used: {pick.RoleId} T{pick.Tier + 1} slot={slot}";
                    DiagLog.GearLine(line);
                    restored++;
                    continue;
                }
                break;
                }
                if (!userSlot && (pool.Count == 0 || pool.Values.All(v => v <= 0)))
                {
                    // 다 빠졌으면: 막히지 않은 것 중 가장 낮은 티어만 원래 무게로 되살린다.
                    // 막힌 것은 되살리지 않는다. 주무기만은 봇이 맨손이 되지 않게 원래 목록으로 둔다(판정 50).
                    var keep = orig.Where(kv => !c.Blocked(kv.Key.ToString())).ToList();
                    if (keep.Count == 0 && slot == "FirstPrimaryWeapon") keep = orig;
                    pool.Clear();
                    if (keep.Count > 0)
                    {
                        int minT = keep.Min(kv => c.TierOf(slot, kv.Key.ToString()));
                        foreach (var (k, v) in keep.Where(kv => c.TierOf(slot, kv.Key.ToString()) == minT)) pool[k] = Math.Max(1, v);
                    }
                    restored++;
                }
                if (userSlot && pool.Count == 0) emptySlots.Add(slot);
            }
        }

        // 1-1) 1.1.0 맵별 무기 성향: 맵 기본값보다 원거리로 옮기면 지정사수·저격총 무게를, 근거리로 옮기면 기관단총·산탄총 무게를 키운다.
        // 기본값 그대로면 바꾸지 않는다. 무게가 모두 0이 되면 그 칸은 손대지 않는다(맨손 방지).
        if (inv?.Equipment != null) ApplyRange(inv.Equipment, c);

        // 2) 탄약: 관통 상한(스캐브는 블랙리스트 스캐브 상한도), 티어 거리 무게. 칼리버마다 최소 한 개는 남긴다(총은 있는데 탄이 없으면 안 됨).
        double penCap = PenCap(c);
        if (inv?.Ammo != null)
        {
            foreach(var key in table.Pools.Keys.Where(k=>k.StartsWith("ammo/")))inv.Ammo.TryAdd(key[5..],new());
            AddMissingCalibers(inv, c, table, penCap);
            foreach (var (caliber, pool) in inv.Ammo)
            {
                if (pool == null) continue;
                var orig = pool.ToList();
                if(table.Pools.TryGetValue("ammo/"+caliber,out var chosenAmmo))
                    foreach (var (id,w) in chosenAmmo)
                        if(w>0&&c.Items.Info.TryGetValue(id,out var info)&&info.Section=="ammo"&&info.Slot==caliber)pool.TryAdd(id,1);
                bool explicitAmmo = chosenAmmo != null;
                foreach (var (mid, w) in pool.ToList())
                {
                    var id = mid.ToString();
                    var info = c.Info(id);
                    var weight = info == null ? null : GearPools.Weight(table, info, id);
                    explicitAmmo |= weight.HasValue;
                    var pen = info?.Pen ?? 0;
                    // 탄약 티어 = 같은 구경 안 가격 순위 7등분(직접 지정 우선). 관통 상한은 따로 막는다.
                    // 표에 직접 넣은 탄(무게 있음)은 직접 티어를 정한 경우에만 티어로 막는다(장비 칸과 같은 규칙).
                    int at = c.TierOf("ammo/" + (info?.Slot ?? caliber), id);
                    bool overTier = g.ItemTier.ContainsKey(id) ? at > pick.Tier : !weight.HasValue && at > pick.Tier;
                    if (c.Blocked(id) || weight is <= 0 || pen > penCap || overTier) { pool.Remove(mid); removed++; continue; }
                    pool[mid] = weight ?? w * Factor(Math.Max(0, pick.Tier - at)) * (info?.Mod == true ? g.ModMult / 100.0 : 1);
                }
                if (pool.Count == 0 && !explicitAmmo && orig.Count>0)
                {
                    var keep = orig.Where(kv => !c.Blocked(kv.Key.ToString())).ToList();
                    if (keep.Count == 0) keep = orig;
                    // 티어 위만 남았으면 가장 낮은 티어(같으면 관통 낮은 것) 하나를 되살린다.
                    var low = keep.OrderBy(kv => c.TierOf("ammo/" + caliber, kv.Key.ToString())).ThenBy(kv => c.Info(kv.Key.ToString())?.Pen ?? 0).First();
                    // 2.0.4 #293: 게임 기본 목록에 티어 위 탄뿐인 구경(USEC 4.6x30은 FMJ SX 하나)은 되살리기 전에 같은 구경에서 티어·상한에 맞는 탄을 넣는다.
                    // 관통이 0인 탄(신호탄)은 순위에 뜻이 없어 바꾸지 않는다. 모드 탄은 원래 목록에 모드 탄이 있던 구경만.
                    var fit = (c.Info(low.Key.ToString())?.Pen ?? 0) > 0 ? FittingAmmo(c, table, caliber, penCap, orig.Any(kv => c.Info(kv.Key.ToString())?.Mod == true)) : [];
                    foreach (var (id, at) in fit) pool[id] = Factor(pick.Tier - at);
                    if (fit.Count == 0) pool[low.Key] = Math.Max(1, low.Value);
                    restored++;
                }
                // 탄약을 모두 0으로 정한 구경은 그 탄을 쓰는 총도 빼서 빈 탄약 목록으로 봇 생성이 실패하지 않게 한다.
                if(pool.Count==0&&explicitAmmo&&inv.Equipment!=null)
                    foreach(var(slot,weapons) in inv.Equipment)
                    {
                        if(!GearItems.WeaponSlots.Contains(slot.ToString()))continue;
                        foreach(var mid in weapons.Keys.Where(m=>c.Info(m.ToString())?.Caliber==caliber).ToArray())weapons.Remove(mid);
                        if(weapons.Count==0)emptySlots.Add(slot.ToString());
                    }
            }
        }

        // 2-1) 2.0.0 #177 탄약만 최고 관통: 위에서 고른 탄 대신 구경마다 가장 관통이 센 탄 하나(장비·무기는 그대로).
        if (c.Role.BestAmmo) BestAmmo(bot, c);

        // 3) 부품 목록
        // 원래 목록에 있던 장비도 부품 표가 통째로 없으면 채운다. SPT 원본의 일반 스캐브 TT 플레이트 캐리어처럼
        // 표가 없으면 SPT가 "lacks a mod slot pool" 경고만 남기고 판·내장재를 하나도 안 단다. 표가 있는 장비는 원래 규칙 그대로 둔다.
        var noPool = inv?.Equipment == null ? [] : inv.Equipment.Values.Where(p => p != null).SelectMany(p => p.Keys)
            .Select(m => m.ToString()).Where(id => !addedEquipment.Contains(id) && c.Items.CompatibleMods.ContainsKey(id)
                && (inv.Mods == null || !inv.Mods.ContainsKey(id))).ToHashSet();
        if(inv!=null && (addedEquipment.Count>0 || noPool.Count>0))
        {
            inv.Mods??=new();
            GearCompatibility.AddMissing(inv.Mods,addedEquipment.Concat(noPool).Where(id=>!c.Blocked(id)),c.Items);
        }
        // 1.1.0: 표 안 부품 중 칸 표가 없는 것은 다른 봇 표로 메운다(TRG M10 조준경 마운트 등).
        if(inv?.Mods!=null)GearCompatibility.FillHoles(inv.Mods,c.Items,c.Blocked);
        // 2.0.0 외부 제보 #209: 빌려 온 봇 표에 그 총의 개머리판 칸이 아예 없으면 '개머리판 항상'이 닿지 않는다 → 총이 받는 개머리판 목록으로 칸을 만든다.
        if (c.Settings.ForceStock && inv?.Mods != null && inv.Equipment != null)
            GearCompatibility.AddStockSlots(inv.Mods, inv.Equipment.Where(kv => kv.Key is EquipmentSlots.FirstPrimaryWeapon or EquipmentSlots.SecondPrimaryWeapon && kv.Value != null)
                .SelectMany(kv => kv.Value.Keys).Select(m => m.ToString()), c.Items);
        // 2.0.7: SPT 봇 표에는 옆판 자리가 있는 방탄복인데 표에 그 칸이 없는 것이 많다(레이더·로그 Gen4 HMK·THOR CRV 등) → 확률이 100%여도 비었다. 칸을 더한다.
        if (inv?.Mods != null && inv.Equipment != null)
            GearCompatibility.AddPlateSlots(inv.Mods, inv.Equipment.Where(kv => kv.Key is EquipmentSlots.ArmorVest or EquipmentSlots.TacticalVest && kv.Value != null)
                .SelectMany(kv => kv.Value.Keys).Select(m => m.ToString()), c.Items);
        // 1.1.5(1차 하네스 F-plate): 봇 원래 표의 판 칸에 이 티어 등급 범위 판이 하나도 없으면(SPT 레이더 Kirasa-N 앞판 = AR500 LP 3급뿐 등),
        // 그 방탄복이 실제로 받는 판 중 범위 안 것을 더한다. 안 그러면 거르기가 '가장 가까운 등급'으로 대체해 T5 레이더가 3급 판을 단다.
        if (inv?.Mods != null)
            foreach (var (parentId, slots) in inv.Mods)
            {
                if (slots == null || !c.Items.CompatibleMods.TryGetValue(parentId.ToString(), out var compat)) continue;
                foreach (var (slotName, set) in slots)
                {
                    var n = slotName.ToLowerInvariant();
                    bool front = n is "front_plate" or "back_plate", side = n is "left_side_plate" or "right_side_plate";
                    if ((!front && !side) || set == null || !compat.TryGetValue(slotName, out var all)) continue;
                    int lo = front ? caps.FMin : caps.SMin, hi = front ? caps.FMax : caps.Side;
                    bool In(string id) => c.Info(id) is { Plate: true } i && i.ArmorClass >= lo && i.ArmorClass <= hi;
                    if (set.Any(m => In(m.ToString()))) continue;
                    foreach (var id in all.Where(id => In(id) && !c.Blocked(id))) set.Add(new MongoId(id));
                }
            }
        if (inv?.Mods != null)
            foreach (var (parentId, slots) in inv.Mods)
            {
                if (slots == null) continue;
                var parent = parentId.ToString();
                foreach (var (slotName, set) in slots)
                {
                    if (set == null || set.Count == 0) continue;
                    var (r, back) = FilterModSet(set, slotName, c, c.Required(parent, slotName), parent);
                    removed += r;
                    if (back) restored++;
                }
            }

        // 4) 전리품 목록: 막힌 것만 뺀다(보안 컨테이너는 그대로). PMC 가방·주머니·리그는 SPT가 캐시에서 새로 만들므로 GearLootPatch가 한 번 더 거른다.
        var ip = inv?.Items;
        if (ip != null)
            foreach (var pool in new[] { ip.Backpack, ip.Pockets, ip.TacticalVest, ip.SpecialLoot })
            {
                if (pool == null) continue;
                foreach (var mid in pool.Keys.ToList())
                    if (c.LootBlocked(mid.ToString())) { pool.Remove(mid); removed++; }
            }

        // 5) 1.0.7 PackNStrap 벨트: 완장 칸을 만들 때(GearBeltEquipPatch) 쓸 목록을 정한다. 완장 칸이 없는 봇 종류면 만들어 둔다.
        (c.BeltManaged, c.Belts) = GearBelts.Decide(c, table, rnd);
        if (c.Belts != null && inv?.Equipment != null) inv.Equipment.TryAdd(EquipmentSlots.ArmBand, new());

        (c.NvgDay, c.NvgNight, c.NvgFollow) = ApplyChances(bot, g, caps, c.Role, table, night);
        if (bot.BotChances?.EquipmentChances != null)
            foreach(var slot in emptySlots)bot.BotChances.EquipmentChances[slot]=0;
        ApplyGeneration(bot, caps, c.Role, table, c);
        // 1.0.5 의상 탭: 허용한 모드의 옷만 PMC·스캐브 외형 목록에(설정 전이면 그대로).
        GearClothing.Apply(bot, c, rnd);
        return new Result(removed, restored);
    }

    /// <summary>
    /// 2.0.9: AppleTree 세트의 총에 부착물을 Gravity가 고르게 할 때, 그 총의 부품 목록을 이 봇의 표에 준비한다(Apply 3단계와 같은 규칙).
    /// 봇이 원래 안 드는 총이면 표가 없어 맨몸 총이 된다. 준비하지 못하면 거짓 = 세트의 조립을 그대로 쓴다.
    /// </summary>
    internal static bool PrepareParts(BotType bot, string gun, GearContext c)
    {
        if (bot.BotInventory is not { } inv) return false;
        var mods = inv.Mods ??= new();
        if (!mods.ContainsKey(new MongoId(gun)))
        {
            var had = mods.Keys.ToHashSet();
            GearCompatibility.AddMissing(mods, [gun], c.Items);
            GearCompatibility.FillHoles(mods, c.Items, c.Blocked);
            if (c.Settings.ForceStock) GearCompatibility.AddStockSlots(mods, [gun], c.Items);
            foreach (var (parent, slots) in mods)
                if (slots != null && !had.Contains(parent))
                    foreach (var (slot, set) in slots)
                        if (set is { Count: > 0 }) FilterModSet(set, slot, c, c.Required(parent.ToString(), slot), parent.ToString());
        }
        if (!mods.TryGetValue(new MongoId(gun), out var own) || own == null || !own.Values.Any(v => v is { Count: > 0 })) return false;
        bool Empty(string slot) => own.GetValueOrDefault(slot) is not { Count: > 0 };
        return !(c.Items.CompatibleMods.GetValueOrDefault(gun)?.ContainsKey("mod_magazine") == true && Empty("mod_magazine"))
            && c.Info(gun)?.RequiredSlots?.Any(Empty) != true;
    }

    /// <summary>
    /// 부품 칸 하나 거르기(봇 목록과 SPT 동적 목록 공통). 막힌 것·방탄판 등급·열화상·배율 조준경을 뺀다.
    /// 다 빠지면: 막힌 것은 빼고 방탄판은 가장 가까운 등급, 조준경·야투경은 열화상 아닌 것만 되살린다(판정 51). 되살릴 게 없으면 비워 둔다. 반환: (뺀 수, 되살림 여부).
    /// 단 필수 칸(required)은 절대 비우지 않는다(1.0 인게임: 묶음 밖 모드 방어구 내장 부품이 다 막혀 SPT가 "Nullable object must have a value"로 봇 생성 실패).
    /// 그때는 사용자 블랙리스트에 없는 것을, 그것도 없으면 원래 목록을 되살린다.
    /// </summary>
    /// <param name="known">아이템이 게임 DB에 있는지(기본: <see cref="GearRuntime.Templates"/>, 없으면 거르지 않음). 시험용으로 따로 줄 수 있다.</param>
    /// <param name="dbSlot">부모 아이템 칸의 게임 DB 호환 목록(기본: <see cref="DbSlotCandidates"/>). 시험용으로 따로 줄 수 있다.</param>
    public static (int Removed, bool Restored) FilterModSet(HashSet<MongoId> set, string slotName, GearContext c, bool required = false, string? parentId = null,
        Func<MongoId, bool>? known = null, Func<string, string, IEnumerable<MongoId>>? dbSlot = null)
    {
        // 1.2.1: 다른 모드 아이템의 칸 필터에 게임 DB에 없는 ID가 있으면 먼저 뺀다(아래 필수 칸 되살리기에서도 돌아오지 않음).
        // c11-tn-4 Type97 탄창 칸: 모드 아이템을 켜면 SPT가 탄창 후보를 크기로 거르다(GetFilteredMagazinePoolByCapacity) 없는 ID를 읽어
        // NullReference → 그 봇 생성이 통째로 실패했다. 다 빠져 비면 SPT가 DB 호환 목록에서 대신 고른다(GearItemDbModPatch).
        known ??= GearRuntime.Templates is { } all ? all.ContainsKey : null;
        // 회전식 탄창의 약실(camora_*)은 비우지 않는다: 비면 SPT가 약실을 안 만들고 고른 탄도 못 넣어 봇이 빈 총을 든다.
        // 다른 봇 표에서 빌린 후보에 이 티어 탄 표의 탄이 하나도 없으면 다 빠졌다(T7 PMC의 9mm 라이노).
        required |= slotName.StartsWith("camora", StringComparison.OrdinalIgnoreCase);
        int unknown = known == null ? 0 : set.RemoveWhere(m => !known(m));
        if (unknown > 0) NoteUnknown(parentId, slotName, unknown);
        // 1.1.5(1차 하네스 A-slot): 총의 약실이 받는 탄과 하나도 겹치지 않는 탄창은 뺀다(다른 후보가 남을 때만).
        // 어떤 무기 모드는 .300 BLK AK 탄창을 5.45 AK 탄창 칸에도 넣어, 봇이 .300 탄창에 5.45 탄을 채운 채 들고 나왔다.
        if (slotName == "mod_magazine" && parentId != null && GearRuntime.Templates is { } tp) DropWrongCaliberMags(set, parentId, tp);
        // 1.2.2(#209): 그 칸 필터가 받지 않는 후보는 뺀다. SPT는 봇 표만 믿고 칸 필터를 다시 보지 않는다.
        // 다른 봇 표에서 빌려 온 칸(BlackDiv 표의 Wilcox L4G24 (Coyote) → PVS-31A 등)이 그대로 달려 게임에서 빨간(맞지 않는) 부품으로 보였다.
        int outside = parentId == null ? 0 : DropOutsideSlotFilter(set, parentId, slotName, c, required);
        unknown += outside;
        // 1.2.2(#209): 헬멧 패치 칸은 스위치를 켰을 때만 채운다(c11-tn-4 패치 아이콘·겉모습이 빨강·하양으로 보여 제보됨).
        if (!c.Settings.HelmetPatches && !required && slotName.StartsWith("mod_patch", StringComparison.OrdinalIgnoreCase) && set.Count > 0)
        {
            int n = set.Count; set.Clear();
            return (n + unknown, false);
        }
        // 1.2.2(#209): 고르면 다른 필수 칸에 맞는 부품이 하나도 없게 되는 후보(막다른 핸드가드 등)는 뺀다. SPT는 그 필수 칸을 충돌 부품으로라도 채운다.
        if (parentId != null && GearRuntime.Templates is { } tpd) unknown += DropDeadEnds(set, parentId, slotName, c.Items, (a, b) => Clash(tpd, a, b));
        var before = set.ToList();
        var res = FilterCore(set, slotName, c);
        if (unknown > 0) res = (res.Removed + unknown, res.Restored);
        // 2.0.0 외부 제보 #209(모드 아이템을 켜면 개머리판 없는 총): 다른 모드 총의 전용 개머리판이 이번 판에 안 뽑혔거나 그 모드의 부착물을 꺼 두면
        // 칸이 통째로 비었다. '개머리판 항상'이 켜져 있으면 뽑기에서 빠진 것과 그 총과 같은 모드의 개머리판을 되살린다(블랙리스트·모드 아이템 끔은 그대로 막음).
        // 탄창도 같다(늘): 총은 뽑혔는데 전용 탄창이 안 뽑히면 탄창 없는 총이 나왔다(모드 총을 많이 쓰는 구성에서 PMC 6,000명 중 107자루).
        if (set.Count == 0 && !required && ((c.Settings.ForceStock && slotName.StartsWith("mod_stock", StringComparison.OrdinalIgnoreCase))
            || slotName.Equals("mod_magazine", StringComparison.OrdinalIgnoreCase)))
        {
            var table = c.Settings.TableFor(c.Pick.RoleId, c.Pick.Tier);
            var gun = parentId == null ? null : c.Info(parentId);
            bool Own(MongoId m) => gun is { Mod: true } && c.Info(m.ToString())?.Source == gun.Source;
            foreach (var m in before)
                if (!c.Blocked(m.ToString(), true, Own(m)) && (c.Info(m.ToString()) is not { } i || GearPools.Weight(table, i, m.ToString()) is not <= 0)) set.Add(m);
            return set.Count > 0 ? (before.Count - set.Count + unknown, true) : res;
        }
        if (set.Count > 0 || !required || before.Count == 0) return res;
        // 2.0.0(SPT 5.0): 5.0 봇 종류의 부품 후보가 좁아(예: 스캐브 AK 손잡이 후보 1개) 그 하나를 블랙리스트에 넣으면
        // 예전엔 블랙리스트 예외로 되살아났다(1차 하네스 bl-grip F-black 12.4%). 먼저 부모 칸의 게임 DB 호환 목록에서
        // 막히지 않은 것을 같은 거르기로 찾아 채운다. 그것도 없을 때만 아래처럼 원래 목록을 되살린다.
        if (parentId != null)
        {
            var alt = (dbSlot ?? DbSlotCandidates)(parentId, slotName)
                .Where(m => !before.Contains(m) && (known == null || known(m)) && !c.Blocked(m.ToString())).ToHashSet();
            if (alt.Count > 0) FilterCore(alt, slotName, c);
            if (alt.Count > 0)
            {
                set.UnionWith(alt);
                var dbLine = $"필수 칸을 호환 부품으로 채움 / Required slot filled from compatible parts: {c.Pick.RoleId} T{c.Pick.Tier + 1} parent={parentId} slot={slotName} items={string.Join(",", set)}";
                DiagLog.GearLine(dbLine);
                return (before.Count + unknown, true);
            }
        }
        // 게임이 막은 아이템(DO NOT USE 등)은 되살리지 않는다 — AXMC .338의 노리쇠 칸에서 막힌 7.62 노리쇠가 함께 살아나 총열과 충돌했다.
        var soft = before.Where(m => !c.Black.Contains(m.ToString()) && c.Info(m.ToString())?.Available != false).ToList();
        foreach (var m in soft.Count > 0 ? soft : before) set.Add(m);
        var line = $"필수 칸 복원 / Required slot restored: {c.Pick.RoleId} T{c.Pick.Tier + 1} parent={parentId ?? "?"} slot={slotName} items={string.Join(",", set)} blacklistException={soft.Count == 0}";
        DiagLog.Remember("WARN", line);
        DiagLog.GearLine(line);
        return (before.Count - set.Count + unknown, true);
    }

    /// <summary>
    /// 어색한 무기 부품 후보를 뺀다(Realistic 표본 521정 검사): ① 이미 빨간 점(도트) 조준경이 달린 총에 두 번째 도트(AKS-74UN에 MRS + 코브라)
    /// ② SPT가 기억한 '같이 못 다는 부품'(ConflictingItemTpls) — SPT는 기본 부품 하나뿐인 칸에서 이 검사를 건너뛰어 나사 보호캡과 소음기가 같이 달렸다.
    /// 배율 조준경 위 보조 도트는 그대로 둔다. 필수 칸은 다 빠지면 손대지 않는다. 반환: 뺀 수.
    /// </summary>
    public static int DropOddWeaponParts(HashSet<MongoId> set, bool required, IEnumerable<string> weaponTpls, IEnumerable<string> conflicting, Func<string, bool> isDot)
    {
        var cx = conflicting.ToHashSet();
        var hasDot = weaponTpls.Any(isDot);
        var drop = set.Where(m => { var t = m.ToString(); return cx.Contains(t) || (hasDot && isDot(t)); }).ToList();
        if (drop.Count == 0 || (required && drop.Count == set.Count)) return 0;
        foreach (var m in drop) set.Remove(m);
        return drop.Count;
    }

    private static readonly MongoId DotBase = new("55818ad54bdc2ddc698b4569"), CompactDotBase = new("55818acf4bdc2dde698b456b");

    /// <summary>템플릿이 도트 조준경(Reflex sight·Compact reflex sight 밑)인지. 템플릿이 없으면 false.</summary>
    internal static bool IsDotSight(string tpl)
    {
        if (GearRuntime.Templates is not { } tp || !MongoId.IsValidMongoId(tpl)) return false;
        var id = new MongoId(tpl);
        for (var i = 0; i < 12 && tp.TryGetValue(id, out var t); i++)
        {
            if (t.Parent == DotBase || t.Parent == CompactDotBase) return true;
            id = t.Parent;
        }
        return false;
    }

    /// <summary>부모 아이템 칸(이름은 대소문자 무시)의 게임 DB 호환 목록. 템플릿이 없거나 칸이 없으면 빈 목록.</summary>
    internal static IEnumerable<MongoId> DbSlotCandidates(string parentId, string slotName)
    {
        if (GearRuntime.Templates is not { } tp || !MongoId.IsValidMongoId(parentId) || !tp.TryGetValue(new MongoId(parentId), out var p)) return [];
        var slot = p.Properties?.Slots?.FirstOrDefault(x => string.Equals(x.Name, slotName, StringComparison.OrdinalIgnoreCase));
        return slot?.Properties?.Filters?.SelectMany(f => f.Filter ?? []) ?? [];
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<string[], HashSet<string>> AllowedSets = new();

    /// <summary>
    /// 1.2.2(#209): 칸 필터(부모 클래스 필터는 실제 아이템으로 펼친 CompatibleMods) 밖 후보를 뺀다. 부모나 칸을 모르면 그대로 둔다.
    /// 다 빠지면: 필수 칸은 그 칸이 받는 막히지 않은 아이템으로 바꾸고(빈 필수 칸은 SPT가 null로 멈춤), 그런 것도 없으면 원래대로 둔다.
    /// </summary>
    internal static int DropOutsideSlotFilter(HashSet<MongoId> set, string parentId, string slotName, GearContext c, bool required)
    {
        if (set.Count == 0 || !c.Items.CompatibleMods.TryGetValue(parentId, out var compat)) return 0;
        if (!compat.TryGetValue(slotName, out var allowed))
        {
            var key = compat.Keys.FirstOrDefault(k => string.Equals(k, slotName, StringComparison.OrdinalIgnoreCase));
            if (key == null) return 0;
            allowed = compat[key];
        }
        if (allowed.Length == 0) return 0;
        var ok = AllowedSets.GetValue(allowed, a => new HashSet<string>(a, StringComparer.Ordinal));
        var bad = set.Where(m => !ok.Contains(m.ToString())).ToList();
        if (bad.Count == 0) return 0;
        if (bad.Count == set.Count && required)
        {
            var repl = allowed.Where(id => !c.Blocked(id)).ToList();
            if (repl.Count == 0) return 0;
            set.Clear();
            foreach (var id in repl) set.Add(new MongoId(id));
        }
        else set.ExceptWith(bad);
        NoteOutside(parentId, slotName, bad);
        return bad.Count;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GearItems, System.Collections.Concurrent.ConcurrentDictionary<string, Dictionary<string, HashSet<string>>?>> DeadEndCache = new();

    internal static bool Clash(IReadOnlyDictionary<MongoId, TemplateItem> tp, string a, string b)
    {
        MongoId ma = new(a), mb = new(b);
        return tp.TryGetValue(ma, out var ta) && ta.Properties?.ConflictingItems?.Contains(mb) == true
            || tp.TryGetValue(mb, out var tb) && tb.Properties?.ConflictingItems?.Contains(ma) == true;
    }

    /// <summary>
    /// 1.2.2(#209): 부모의 칸 S 후보 X가 그 부모의 다른 필수 칸 R이 받는 부품 전부와 충돌하면 X를 뺀다(다른 후보가 남을 때만).
    /// SPT는 필수 칸에 맞는 부품이 없으면 DB에서 아무거나(충돌해도) 끼운다 — NL545 상부 + DD RIS II 핸드가드 → 충돌 총열(4.1 게임 DB 35건·부모 8개,
    /// 바닐라 STM-9 + Lone Star Ion Lite는 SPT가 코드로 따로 막음). 부모마다 한 번 계산해 둔다.
    /// </summary>
    internal static int DropDeadEnds(HashSet<MongoId> set, string parentId, string slotName, GearItems items, Func<string, string, bool> clash)
    {
        if (set.Count < 2) return 0;
        var cache = DeadEndCache.GetValue(items, _ => new());
        var dead = cache.GetOrAdd(parentId, p => FindDeadEnds(p, items, clash));
        if (dead == null) return 0;
        var key = dead.Keys.FirstOrDefault(k => string.Equals(k, slotName, StringComparison.OrdinalIgnoreCase));
        if (key == null) return 0;
        var drop = set.Where(m => dead[key].Contains(m.ToString())).ToList();
        if (drop.Count == 0 || drop.Count == set.Count) return 0;
        set.ExceptWith(drop);
        if (OutsideNoted.Count <= 500 && OutsideNoted.TryAdd("dead/" + parentId + "/" + slotName, 0))
        {
            var line = $"맞는 필수 부품이 없게 되는 후보를 뺌 / Dropped parts that leave a required slot with no compatible part: parent={parentId} slot={slotName} items={string.Join(",", drop.Take(8))}";
            DiagLog.Remember("WARN", line);
            DiagLog.GearLine(line);
        }
        return drop.Count;
    }

    private static Dictionary<string, HashSet<string>>? FindDeadEnds(string parentId, GearItems items, Func<string, string, bool> clash)
    {
        if (!items.CompatibleMods.TryGetValue(parentId, out var compat) || items.Info.GetValueOrDefault(parentId)?.RequiredSlots is not { Count: > 0 } req) return null;
        var reqSlots = compat.Where(kv => req.Contains(kv.Key.ToLowerInvariant()) && kv.Value.Length > 0).ToList();
        if (reqSlots.Count == 0) return null;
        Dictionary<string, HashSet<string>>? res = null;
        foreach (var (slot, cands) in compat)
            foreach (var x in cands)
                foreach (var (rName, rCands) in reqSlots)
                {
                    if (string.Equals(rName, slot, StringComparison.OrdinalIgnoreCase) || !rCands.All(y => clash(x, y))) continue;
                    res ??= new(StringComparer.OrdinalIgnoreCase);
                    if (!res.TryGetValue(slot, out var hs)) res[slot] = hs = new(StringComparer.Ordinal);
                    hs.Add(x);
                    break;
                }
        return res;
    }

    /// <summary>탄창 후보가 비었거나 모두 총에 단 부품과 같이 못 다는 것이면, 그 칸이 받는 것 가운데 달 수 있는 탄창으로 바꾼다. 하나라도 달 수 있거나 대신할 것이 없으면 그대로.</summary>
    /// <param name="others">그 칸이 받는, 이 봇에 막히지 않은 탄창 전부(후보가 비었거나 다 막혔을 때만 부른다).</param>
    /// <param name="prefer">차례로 좁히는 조건(고른 탄이 들어감 등). 좁혀서 남는 것이 없는 조건은 건너뛴다.</param>
    internal static bool SwapClashingMags(HashSet<MongoId> set, Func<MongoId, bool> clash, Func<IEnumerable<MongoId>> others, params Func<MongoId, bool>[] prefer)
    {
        if (set.Count > 0 && !set.All(clash)) return false;
        var alt = others().Where(m => !clash(m)).ToList();
        if (alt.Count == 0) return false;
        foreach (var p in prefer) if (alt.Where(p).ToList() is { Count: > 0 } some) alt = some;
        set.Clear(); set.UnionWith(alt);
        return true;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GearItems, System.Collections.Concurrent.ConcurrentDictionary<(string Gun, string Part), bool>> GunDeadCache = new();

    /// <summary>2.0.9: 직접 고른 탄창과 같이 못 다는 부품(clash)을 뺀다. 다 걸리면 그 칸이 받는 다른 부품(others)으로, 그것도 없으면 필수 칸만 그대로 둔다.</summary>
    internal static void DropPinClash(HashSet<MongoId> set, bool required, Func<MongoId, bool> clash, Func<IEnumerable<MongoId>> others)
    {
        var bad = set.Where(clash).ToList();
        if (bad.Count == 0) return;
        if (bad.Count == set.Count)
        {
            var alt = others().Where(m => !clash(m)).ToList();
            if (alt.Count == 0 && required) return;   // 필수 칸을 비우면 총이 깨진다 → 탄창이 밀려나는 쪽이 낫다
            set.UnionWith(alt);
        }
        set.ExceptWith(bad);
    }

    /// <summary>
    /// 2.0.0: 총 안쪽 부품 X(위 총몸 등)를 고르면 총의 필수 칸(노리쇠 등)에 맞는 부품이 하나도 없게 되는 경우 X를 뺀다.
    /// 남은 후보가 전부 막다른 것이면(티어 거르기 뒤 .300WM 총몸만 남은 경우) 그 칸이 받는 맞는 부품으로 바꾸고, 그것도 없으면 그대로 둔다.
    /// AXMC .338에 .300WM 위 총몸이 끼면 그 총열이 정상 노리쇠와 모두 충돌해, 게임이 막은 노리쇠가 들어가고 탄창도 빠졌다(PMC AXMC 12정 중 8정).
    /// DropDeadEnds는 같은 부모의 칸끼리만 보므로 여기서는 총 뿌리의 필수 칸과 X의 필수 칸을 견준다.
    /// </summary>
    /// <param name="others">그 칸이 받는, 이 봇에 막히지 않은 부품 전부(전부 막다른 부품일 때만 부른다).</param>
    internal static int DropGunDeadEnds(HashSet<MongoId> set, string gun, GearItems items, Func<string, string, bool> clash, Func<IEnumerable<MongoId>>? others = null)
    {
        if (set.Count == 0 || !items.CompatibleMods.ContainsKey(gun)) return 0;
        bool Dead(MongoId m) => GunDead(gun, m.ToString(), items, clash);
        var drop = set.Where(Dead).ToList();
        if (drop.Count == 0) return 0;
        if (drop.Count == set.Count)
        {
            var alt = others?.Invoke().Where(m => !Dead(m)).ToList() ?? [];
            if (alt.Count == 0) return 0;
            set.UnionWith(alt);
        }
        set.ExceptWith(drop);
        return drop.Count;
    }

    /// <summary>이 총에 이 부품을 달면 총의 필수 칸 하나가 맞는 부품 없이 남는지(총·부품마다 한 번 계산).</summary>
    internal static bool GunDead(string gun, string part, GearItems items, Func<string, string, bool> clash) =>
        GunDeadCache.GetValue(items, _ => new()).GetOrAdd((gun, part), k => IsGunDeadEnd(k.Gun, k.Part, items, clash));

    private static bool IsGunDeadEnd(string gun, string part, GearItems items, Func<string, string, bool> clash)
    {
        var need = RequiredLists(gun, items);
        // 부품 y가 총의 필수 칸 하나를 통째로 막는지. 부품 자신이 그 칸의 후보면(노리쇠끼리) 따지지 않는다.
        bool Kills(string y) => need.Any(list => !list.Contains(y) && list.All(z => clash(y, z)));
        // 부품 자신이 막거나(.300WM 총열), 부품의 필수 칸에 무엇을 달아도 막으면(.300WM 위 총몸) 막다른 부품
        return need.Count > 0 && (Kills(part) || RequiredLists(part, items).Any(own => own.All(Kills)));
    }

    private static List<string[]> RequiredLists(string id, GearItems items) =>
        items.CompatibleMods.TryGetValue(id, out var compat) && items.Info.GetValueOrDefault(id)?.RequiredSlots is { Count: > 0 } req
            ? compat.Where(kv => kv.Value.Length > 0 && req.Contains(kv.Key.ToLowerInvariant())).Select(kv => kv.Value).ToList() : [];

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> OutsideNoted = new();

    private static void NoteOutside(string parentId, string slotName, List<MongoId> bad)
    {
        if (OutsideNoted.Count > 500 || !OutsideNoted.TryAdd(parentId + "/" + slotName, 0)) return;
        var line = $"칸 필터 밖 부품을 후보에서 뺌 / Dropped parts the slot does not accept: parent={parentId} slot={slotName} items={string.Join(",", bad.Take(8))}";
        DiagLog.Remember("WARN", line);
        DiagLog.GearLine(line);
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> UnknownNoted = new();

    /// <summary>DB에 없는 ID를 뺀 칸을 부모·칸마다 한 번만 진단 기록에 남긴다(봇마다 쌓이지 않게).</summary>
    private static void NoteUnknown(string? parentId, string slotName, int n)
    {
        if (UnknownNoted.Count > 500 || !UnknownNoted.TryAdd((parentId ?? "?") + "/" + slotName, 0)) return;
        var line = $"없는 아이템 ID를 부품 후보에서 뺌 / Dropped item IDs missing from the database: parent={parentId ?? "?"} slot={slotName} count={n}";
        DiagLog.Remember("WARN", line);
        DiagLog.GearLine(line);
    }

    /// <summary>
    /// 소모품 캐시 결과를 이 봇 것으로 바꾼다(Codex 6차 2~4번). SPT 역할 캐시는 그 역할의 첫 봇 생성 목록(화이트리스트)으로 한 번만 만들어져,
    /// 첫 봇이 T1이면 뒤의 T7도 T1 목록만 받는다. 이 봇의 생성 목록(ApplyGeneration이 티어·직접 목록으로 거른 것)이 있으면 SPT처럼 그 목록을
    /// 그대로 쓰고(캐시가 비어 있어도), 없으면(SPT가 가방 목록에서 종류로 채우는 경우) 캐시를 티어로 거른다.
    /// </summary>
    public static Dictionary<MongoId, double> ConsumablesFor(Dictionary<MongoId, double> cache, GenerationData? gen, string? kind, GearContext c)
    {
        if (gen?.Whitelist is { Count: > 0 } wl)
            return wl.Where(kv => kv.Value > 0 && !c.Blocked(kv.Key.ToString())).ToDictionary(kv => kv.Key, kv => kv.Value);
        return FilterConsumables(cache.Where(kv => !c.Blocked(kv.Key.ToString())).ToDictionary(kv => kv.Key, kv => kv.Value), kind, c);
    }

    /// <summary>
    /// SPT 소모품 캐시(역할별 공용, 그 역할의 첫 봇 목록으로 한 번만 만들어짐)를 이 봇 티어에 맞춘다(1.0 점검: T1 봇에 AFAK가 쏟아짐).
    /// kind 종류에 표 직접 목록이 있으면 그 종류는 그 목록(무게&gt;0, 막힌 것·직접 티어 위 제외)으로 바꾸고,
    /// 없으면 의약품류마다 같은 종류 안 가격 티어가 봇 티어 위인 것을 뺀다(그 종류가 다 빠지면 가장 낮은 티어만 남김). 의약품류가 아닌 것은 그대로.
    /// </summary>
    public static Dictionary<MongoId, double> FilterConsumables(Dictionary<MongoId, double> pool, string? kind, GearContext c)
    {
        var table = c.Settings.TableFor(c.Pick.RoleId, c.Pick.Tier);
        string? KindOf(MongoId m) => c.Info(m.ToString()) is { Section: "meds" } i ? i.Slot : null;
        int TierOf(MongoId m) => c.TierOf("meds/" + KindOf(m), m.ToString());
        var res = new Dictionary<MongoId, double>(pool);
        if (kind != null && table.Pools.TryGetValue("meds/" + kind, out var own))
        {
            // 직접 목록이면 캐시 전체를 그 목록으로 바꾼다(SPT 음료 캐시는 음식 목록으로 만들어져 다른 종류가 섞인다, Codex 6차 3번).
            res.Clear();
            foreach (var (id, w) in own)
                if (w > 0 && !c.Blocked(id) && c.Info(id) is { Section: "meds" } i && i.Slot == kind
                    && !(c.Settings.ItemTier.ContainsKey(id) && c.TierOf("meds/" + kind, id) > c.Pick.Tier))
                    res[id] = w;
            return res;
        }
        foreach (var grp in res.Keys.Where(m => KindOf(m) != null).GroupBy(KindOf).ToList())
        {
            var list = grp.ToList();
            var over = list.Where(m => TierOf(m) > c.Pick.Tier).ToList();
            if (over.Count < list.Count)
            {
                foreach (var m in over) { res.Remove(m); list.Remove(m); }
                // 2.0.0 외부 제보 #209(고티어에도 아날긴): 장비 고르기 범위(바로 아래까지·정확히·몇 단계 아래)를 소모품에도 — 범위 아래 티어는 뺀다.
                // '아래 전부'면 그대로, 그 종류가 다 빠지게 되면 빼지 않는다(소모품이 통째로 사라지지 않게).
                if (c.TierRange != "all")
                    GearMeds.Floor(res, list, RangeLow(c.TierRange, c.Pick.Tier, c.Role.TierDown), c.Pick.Tier, TierOf, GearRuntime.Templates);
                continue;
            }
            int lo = list.Min(TierOf);
            foreach (var m in list.Where(m => TierOf(m) > lo)) res.Remove(m);
        }
        return res;
    }

    /// <summary>부착물 티어(같은 종류 안 가격 순위, 직접 지정 우선). 부착물이 아니면 0.</summary>
    internal static int PartTier(string id, GearContext c) => c.Info(id) is { Section: "parts" } i ? c.TierOf("parts/" + i.Slot, id) : 0;

    /// <summary>2.0.9: 티어를 지켜야 하는 대용량 탄창(드럼·4열 등, 60발 이상).</summary>
    internal static bool BigMag(ItemInfo info) => info.Rounds >= WeaponExtras.BigMagRounds;

    /// <summary>부착물 티어 규칙: 봇 티어보다 높은 부착물은 뺀다. 부착물 표에 직접 허용(무게&gt;0)한 것은 직접 티어를 정한 경우에만 티어로 막는다.</summary>
    private static bool AboveTier(ItemInfo info, string id, double? weight, GearContext c)
    {
        if (!c.Settings.PartTiers || info.Section != "parts") return false;
        // 1.1.0(#74): 보통 탄창은 가격 티어로 빼지 않는다. 비싼 전용 탄창만 빠지면
        // 그 탄창만 맞는 개머리판(M700 Hogue → Wyatt, 모신 Archangel → Promag)이 골라졌을 때 총이 탄창 없이 나왔다.
        // 2.0.9(#402): 60발 이상(D-60 등)은 티어를 본다. 그 총·개머리판에 맞는 탄창이 대용량뿐이면 아래 되살리기가 남겨 빈 총은 나오지 않는다.
        if (info.Slot == "magazine" && !BigMag(info) && !c.Settings.ItemTier.ContainsKey(id)) return false;
        if (weight is > 0 && !c.Settings.ItemTier.ContainsKey(id)) return false;
        return c.TierOf("parts/" + info.Slot, id) > c.Pick.Tier;
    }

    /// <summary>2.0.5: 티어만 빼고 이 봇이 쓸 수 있는 부착물인가(블랙리스트, 표의 0%, 열화상·배율 조준경 굴림).</summary>
    internal static bool PartUsable(string id, GearContext c) => !c.Blocked(id) && (c.Info(id) is not { } i
        || (GearPools.Weight(c.Settings.TableFor(c.Pick.RoleId, c.Pick.Tier), i, id) is not <= 0 && (c.ThermalOk || !i.Thermal) && (c.LongOk || !i.LongScope || i.Thermal)));

    private static (int Removed, bool Restored) FilterCore(HashSet<MongoId> set, string slotName, GearContext c)
    {
        var s = slotName.ToLowerInvariant();
        bool front = s is "front_plate" or "back_plate", side = s is "left_side_plate" or "right_side_plate";
        bool optic = s.StartsWith("mod_scope") || s.StartsWith("mod_nvg");
        var caps = c.Caps;
        var orig = set.ToList();
        set.RemoveWhere(mid =>
        {
            var id = mid.ToString();
            if (c.Blocked(id)) return true;
            var info = c.Info(id);
            if (info == null) return false;
            var pw = GearPools.Weight(c.Settings.TableFor(c.Pick.RoleId,c.Pick.Tier),info,id);
            if (pw is <=0) return true;
            if (AboveTier(info, id, pw, c)) return true;
            if (front && info.Plate && (info.ArmorClass < caps.FMin || info.ArmorClass > caps.FMax)) return true;
            if (side && info.Plate && (info.ArmorClass < caps.SMin || info.ArmorClass > caps.Side)) return true;
            if (optic && info.Thermal && !c.ThermalOk) return true;
            if (optic && info.LongScope && !info.Thermal && !c.LongOk) return true;
            return false;
        });
        int removed = orig.Count - set.Count;
        if (set.Count > 0) return (removed, false);
        var ok = orig.Where(m => !c.Blocked(m.ToString()) && (c.Info(m.ToString()) is not {} i || GearPools.Weight(c.Settings.TableFor(c.Pick.RoleId,c.Pick.Tier),i,m.ToString()) is not <=0)).ToList();
        if (ok.Count == 0) return (removed, false); // 전부 막힘: 비워 둔다
        if (front || side)
        {
            int lo = front ? caps.FMin : caps.SMin, hi = front ? caps.FMax : caps.Side;
            int Dist(MongoId m) { var cl = c.Info(m.ToString())?.ArmorClass ?? 0; return cl < lo ? lo - cl : cl > hi ? cl - hi : 0; }
            int best = ok.Min(Dist);
            foreach (var m in ok.Where(m => Dist(m) == best)) set.Add(m);
        }
        else
        {
            // 조준경·야투경: 열화상은 되살리지 않는다(남는 게 열화상뿐이면 칸을 비움). 배율 조준경만 되살릴 수 있다.
            var cand = optic && !c.ThermalOk ? ok.Where(m => c.Info(m.ToString())?.Thermal != true).ToList() : ok;
            if (cand.Count == 0) return (removed, false);
            // 부착물 티어로 다 빠졌으면 맞는 것 중 가장 낮은 티어만 되살린다(부착물이 아예 안 달리는 일 방지).
            if (c.Settings.PartTiers && cand.Any(m => c.Info(m.ToString())?.Section == "parts"))
            {
                int lo = cand.Min(m => PartTier(m.ToString(), c));
                cand = cand.Where(m => PartTier(m.ToString(), c) == lo).ToList();
            }
            foreach (var m in cand) set.Add(m);
        }
        return (orig.Count - set.Count, true);
    }

    /// <summary>범위가 좁아 후보가 이만큼보다 적으면 바로 아래 티어를 하나씩 더한다(스캐브·레이더처럼 원래 목록이 작은 봇이 한 총만 드는 일 방지, 1차 하네스).</summary>
    internal static int MinRangeCandidates = 3;

    /// <summary>장비 고르는 범위의 가장 낮은 티어(0기반): exact = 봇 티어, near = 한 단계 아래, down = TierDown 단계 아래(1.1.6).</summary>
    public static int RangeLow(string tierRange, int tier, int down) =>
        Math.Max(0, tierRange switch { "near" => tier - 1, "down" => tier - down, _ => tier });

    /// <summary>1.1.6 #106: 표의 이 장비 칸 목록에 모드 아이템이 하나라도 있는지(무게 0 포함).</summary>
    internal static bool TableHasMod(GearTable table, string slot, GearItems items) =>
        table.Pools.Values.Any(p => p.Keys.Any(id => items.Info.TryGetValue(id, out var i) && i.Mod && i.EquipmentSlots.Contains(slot)));

    /// <summary>
    /// 2.0.9(#380): T1~T3 PMC의 방탄복 후보가 이 티어 근처에 MinVests보다 적으면 상인이 파는 같은 티어 방탄복을 더한다.
    /// 5.0 게임 자료의 USEC 목록은 여덟 벌이 모두 T3 이상이라, 낮은 티어 USEC는 쉬움 난이도 목록에서 온 PACA와 MF-UNTAR만 입었다(T1~T3의 59~72%가 PACA).
    /// 보스 전용·기념판처럼 상인이 안 파는 것은 더하지 않는다. 봇별 표에 방탄복을 직접 정한 봇은 부르지 않는다.
    /// </summary>
    internal const int MinVests = 5;

    internal static void FillVests(Dictionary<MongoId, double> pool, string slot, GearContext c, HashSet<string> added)
    {
        int lo = c.TierRange == "all" ? Math.Max(0, c.Pick.Tier - 1) : RangeLow(c.TierRange, c.Pick.Tier, c.Role.TierDown);
        bool Near(string id) { int t = c.TierOf(slot, id); return t >= lo && t <= c.Pick.Tier; }
        if (pool.Count == 0 || pool.Count(kv => kv.Value > 0 && Near(kv.Key.ToString())) >= MinVests) return;
        var w = pool.Where(kv => kv.Value > 0).Select(kv => kv.Value).DefaultIfEmpty(1).Average();
        foreach (var id in c.Items.SoldVests)
        {
            if (!Near(id) || c.Blocked(id) || c.Info(id)!.ArmorClass > c.Caps.FMax) continue;
            if (pool.TryAdd(new MongoId(id), w * Factor(c.Pick.Tier - c.TierOf(slot, id)))) added.Add(id);
        }
    }

    internal static void RangeFilter(Dictionary<MongoId, double> pool, string slot, GearTable table, GearContext c, bool onlyHere = true)
    {
        int lo = RangeLow(c.TierRange, c.Pick.Tier, c.Role.TierDown);
        // 12-19: 표를 쓰는 칸에서 표에 없는 아이템의 무게는 null이 아니라 0이다. 여기 남은 0은 자동으로 끼운 모드 아이템이므로 범위를 지켜야 한다
        // (전에는 '사람이 정한 값'으로 보고 건너뛰어 T7 봇 열에 넷이 T1~T5 모드 총을 들었다, 1.1.6부터).
        var below = pool.Where(kv => kv.Value > 0).Select(kv => kv.Key)
            .Where(m => c.Info(m.ToString()) is { } inf && GearPools.Weight(table, inf, m.ToString(), slot, onlyHere) is not > 0 && c.TierOf(slot, m.ToString()) < lo).ToList();
        if (below.Count == 0) return;
        int kept = pool.Count(kv => kv.Value > 0) - below.Count;
        // 아래 티어를 가까운 것부터 묶음째 되살려 후보가 MinRangeCandidates 이상(또는 하나라도 있게) 되게 한다.
        var back = new HashSet<MongoId>();
        foreach (var grp in below.GroupBy(m => c.TierOf(slot, m.ToString())).OrderByDescending(gp => gp.Key))
        {
            if (kept >= MinRangeCandidates) break;
            foreach (var m in grp) back.Add(m);
            kept += grp.Count();
        }
        foreach (var m in below) if (!back.Contains(m)) pool.Remove(m);
    }

    /// <summary>
    /// 2.0.2: 무게를 준 총을 하나도 못 쓰는 무기 종류(모드 삭제·블랙리스트·위 티어로 직접 지정)는 표에 없는 것으로 보고 티어대로 고른다.
    /// 전에는 다른 종류가 남아 있으면 그 종류가 통째로 사라졌다(인게임 시험: 돌격소총 0정). 0만 넣어 끈 종류와 목록 전용 표는 그대로.
    /// </summary>
    internal static GearTable WithoutDeadGuns(GearTable table, GearContext c)
    {
        if (table.Only) return table;
        bool Usable(string id) => c.Items.Info.TryGetValue(id, out var i) && !c.Blocked(id)
            && !(c.Settings.ItemTier.ContainsKey(id) && c.TierOf(i.EquipmentSlots.FirstOrDefault() ?? "FirstPrimaryWeapon", id) > c.Pick.Tier);
        var dead = table.Pools.Where(kv => kv.Key.StartsWith("weapons/", StringComparison.Ordinal) && kv.Value.Any(x => x.Value > 0) && !kv.Value.Any(x => x.Value > 0 && Usable(x.Key))).Select(kv => kv.Key).ToHashSet();
        if (dead.Count == 0) return table;
        if (GearRuntime.LogBots) DiagLog.GearLine($"못 쓰는 총만 든 표는 아이템 티어로 / No usable gun in table, item tiers used: {c.Pick.RoleId} T{c.Pick.Tier + 1} {string.Join(",", dead)}");
        return table with { Pools = table.Pools.Where(kv => !dead.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value) };
    }

    /// <summary>
    /// 2.0.2: 표에서 한 종류(예: 돌격소총)만 채우고 다른 종류는 비워 자동으로 둔 칸. 표 무게(10 안팎)는 5.0 게임 자료의 무게(합이 수만)와 자가 달라
    /// 그대로 섞으면 직접 넣은 총이 거의 안 나왔다(인게임 시험: 125명 중 1명). 직접 채운 종류마다, 그 종류가 원래 차지하던 몫만큼 무게를 맞춘다.
    /// 종류 안 비율은 표 그대로. 자동인 종류가 하나도 없으면(모두 채움·목록 전용 표) 건드리지 않는다.
    /// </summary>
    internal static void TableShare(Dictionary<MongoId, double> pool, List<KeyValuePair<MongoId, double>> orig, string slot, GearTable table, GearContext c)
    {
        double? Own(MongoId m) => c.Info(m.ToString()) is { } i ? GearPools.Weight(table, i, m.ToString(), slot) : null;
        string Kind(MongoId m) => c.Info(m.ToString())?.Slot ?? "";
        var auto = pool.Where(kv => kv.Value > 0 && Own(kv.Key) == null).Select(kv => kv.Value).ToList();
        if (auto.Count == 0) return;
        int lo = c.TierRange == "all" ? 0 : RangeLow(c.TierRange, c.Pick.Tier, c.Role.TierDown);
        foreach (var grp in pool.Where(kv => kv.Value > 0 && Own(kv.Key) is > 0).GroupBy(kv => Kind(kv.Key)).ToList())
        {
            var had = orig.Where(kv => kv.Value > 0 && Kind(kv.Key) == grp.Key && !c.Blocked(kv.Key.ToString()))
                .Select(kv => (W: kv.Value, T: c.TierOf(slot, kv.Key.ToString()))).Where(x => x.T <= c.Pick.Tier).ToList();
            if (had.Any(x => x.T >= lo)) had = had.Where(x => x.T >= lo).ToList();
            double share = had.Sum(x => x.W * Factor(c.Pick.Tier - x.T));
            if (share <= 0) share = auto.Average() * grp.Count(); // 원래 목록에 없던 종류: 다른 아이템 하나만큼씩
            double k = share / grp.Sum(kv => kv.Value);
            foreach (var (m, w) in grp.ToList()) pool[m] = w * k;
        }
    }

    internal static void DropWrongCaliberMags(HashSet<MongoId> set, string weaponId, IReadOnlyDictionary<MongoId, TemplateItem> tpls)
    {
        if (!tpls.TryGetValue(new MongoId(weaponId), out var w) || w.Properties?.Chambers is not { } ch) return;
        var ok = ch.SelectMany(x => x.Properties?.Filters ?? []).SelectMany(f => f.Filter ?? []).ToHashSet();
        if (ok.Count == 0) return;
        bool Fits(MongoId m) => !tpls.TryGetValue(m, out var mt) || mt.Properties?.Cartridges is not { } cs
            || cs.SelectMany(x => x.Properties?.Filters ?? []).SelectMany(f => f.Filter ?? []).Any(ok.Contains)
            || !cs.SelectMany(x => x.Properties?.Filters ?? []).SelectMany(f => f.Filter ?? []).Any();
        var bad = set.Where(m => !Fits(m)).ToList();
        if (bad.Count > 0 && bad.Count < set.Count) foreach (var m in bad) set.Remove(m);
    }

    /// <summary>판 칸이 없거나(소프트 방탄·일반 리그), 앞·뒤판 칸마다 [FMin,FMax] 안 판을 하나 이상 받고 옆판 칸마다 [SMin,Side] 안 판을 받으면 true.</summary>
    internal static bool PlateRangeFits(MongoId carrier, TierCaps caps, IReadOnlyDictionary<MongoId, TemplateItem> tpls, GearContext c)
    {
        if (!tpls.TryGetValue(carrier, out var t) || t.Properties?.Slots == null) return true;
        bool plates = false;
        foreach (var slot in t.Properties.Slots)
        {
            var n = slot.Name?.ToLowerInvariant();
            bool front = n is "front_plate" or "back_plate", side = n is "left_side_plate" or "right_side_plate";
            if (!front && !side) continue;
            int lo = front ? caps.FMin : caps.SMin, hi = front ? caps.FMax : caps.Side;
            bool any = false, anyPlate = false;
            foreach (var f in slot.Properties?.Filters ?? [])
                foreach (var p in f.Filter ?? [])
                {
                    var info = c.Info(p.ToString());
                    if (info == null || !info.Plate) continue;
                    anyPlate = true;
                    if (info.ArmorClass >= lo && info.ArmorClass <= hi) { any = true; break; }
                }
            if (anyPlate) plates = true;
            if (anyPlate && !any) return false;
        }
        // 12-19: 판 칸이 하나도 없는 연질 방탄복(LVS OVERT·PACA 등)은 높은 티어에서 뺀다. 등급은 본체가 아니라 안감(soft_armor_*)에 있다.
        if (plates) return true;
        double soft = t.Properties.Slots.Where(s => s.Name?.StartsWith("soft_armor", StringComparison.OrdinalIgnoreCase) == true)
            .SelectMany(s => s.Properties?.Filters ?? []).SelectMany(f => f.Filter ?? []).Select(m => (double)(c.Info(m.ToString())?.ArmorClass ?? 0)).DefaultIfEmpty(-1).Max();
        return soft < 0 || SoftVestFits(c.Pick.Tier, soft, caps.FMin);
    }

    /// <summary>판 칸 없는 방탄복을 이 티어가 입어도 되는지: T1~T3은 그대로, T4부터는 안감 등급이 그 티어 앞판 최소 등급 이상일 때만.</summary>
    public static bool SoftVestFits(int tier, double softClass, double fMin) => tier < 3 || softClass >= fMin;

    /// <summary>1.1.0: 판 목록을 이 등급 이하로. 다 빠지면 가장 낮은 등급 판만 남긴다.</summary>
    internal static void CapPlateClass(HashSet<MongoId> set, double max, GearItems items)
    {
        double Cls(MongoId m) => items.Info.TryGetValue(m.ToString(), out var i) ? i.ArmorClass : 0;
        var keep = set.Where(m => Cls(m) <= max).ToList();
        if (keep.Count == 0) { var low = set.Min(Cls); keep = set.Where(m => Cls(m) == low).ToList(); }
        set.IntersectWith(keep);
    }

    internal static void ApplyRange(Dictionary<EquipmentSlots, Dictionary<MongoId, double>> equipment, GearContext c)
    {
        var (fl, fs) = c.Settings.Weapons.RangeFactors(c.Map);
        if (fl == 1 && fs == 1) return;
        foreach (var slot in new[] { EquipmentSlots.FirstPrimaryWeapon, EquipmentSlots.SecondPrimaryWeapon })
        {
            if (!equipment.TryGetValue(slot, out var pool) || pool == null || pool.Count == 0) continue;
            var next = pool.ToDictionary(kv => kv.Key, kv => kv.Value * (WeaponExtras.RangeKind(c.Info(kv.Key.ToString())?.Slot) switch
            {
                "long" => fl,
                "short" => fs,
                _ => 1.0
            }));
            if (next.Values.All(v => v <= 0)) continue;
            pool.Clear();
            foreach (var (k, v) in next) if (v > 0) pool[k] = v;
        }
    }

    /// <summary>
    /// 1.1.7 #108: 이 봇의 야투경 칸 확률(낮, 밤). 낮 = 봇별 표 partChances.mod_nvg → weapons.day.nvg → 지금 값(SPT 레벨별),
    /// 밤 = weapons.night.nvg(표보다 우선). ApplyChances가 mod_nvg를 쓰기 전에 부른다.
    /// </summary>
    public static (double Day, double Night) NvgChances(BotType bot, GearSettings g, GearTable table)
    {
        var em = bot.BotChances?.EquipmentModsChances;
        double day = table.PartChances.TryGetValue("mod_nvg", out var t) ? t
            : g.DayNvg ?? (em != null && em.TryGetValue("mod_nvg", out var cur) ? cur : 0);
        return (day, g.NightNvg);
    }

    private static string[] _slotNames = [];
    private static object? _slotSrc;
    /// <summary>게임 DB(모드 아이템 포함)에 있는 부품 칸 이름 전부(소문자). 템플릿이 바뀌면 다시 만든다.</summary>
    internal static string[] AllSlotNames()
    {
        var t = GearRuntime.Templates;
        if (t == null) return [];
        if (!ReferenceEquals(_slotSrc, t))
        {
            _slotNames = t.Values.SelectMany(x => x.Properties?.Slots ?? []).Select(s => s.Name?.ToLowerInvariant() ?? "")
                .Where(n => n.StartsWith("mod_", StringComparison.Ordinal)).Distinct().ToArray();
            _slotSrc = t;
        }
        return _slotNames;
    }

    private static (double Day, double Night, bool Follow) ApplyChances(BotType bot, GearSettings g, TierCaps caps, RoleGear role, GearTable table, bool night)
    {
        var ch = bot.BotChances;
        if (ch == null) return (0, 0, false);
        double dayNvg = 0, nightNvg = 0;
        bool follow = false;
        if(ch.EquipmentChances != null)
            foreach(var(k,v) in table.SlotChances)ch.EquipmentChances[k]=v;
        if (ch.EquipmentChances != null)
            foreach (var (k, key) in new[] { ("headwear", "Headwear"), ("earpiece", "Earpiece"), ("faceCover", "FaceCover"), ("armorVest", "ArmorVest"),
                         ("backpack", "Backpack"), ("holster", "Holster"), ("eyewear", "Eyewear") })
                if (table.Chance.TryGetValue(k, out var v)) ch.EquipmentChances[key] = v;
        if (ch.EquipmentModsChances != null)
        {
            var em = ch.EquipmentModsChances;
            em["front_plate"] = em["back_plate"] = role.FrontPlate;
            em["left_side_plate"] = em["right_side_plate"] = role.SidePlate;
            foreach (var k in new[] { "mod_equipment_000", "mod_equipment_001", "mod_equipment_002" }) em[k] = caps.HelmetAcc;
            (dayNvg, nightNvg) = NvgChances(bot, g, table);
            // 2.0.7: 판 확률은 봇별 화면에서 직접 정한 값이 이긴다. 손대지 않은 값일 때만 프리셋이 티어 표에 넣은 확률을 쓴다.
            bool Own(string k) => k.Contains("side_plate",StringComparison.OrdinalIgnoreCase) ? role.SideSet : k.Contains("plate",StringComparison.OrdinalIgnoreCase) && role.FrontSet;
            foreach(var(k,v) in table.PartChances)
                if(k.Contains("plate",StringComparison.OrdinalIgnoreCase) && !Own(k) || k is "mod_equipment" or "mod_equipment_000" or "mod_equipment_001" or "mod_equipment_002")em[k]=v;
            // 1.1.7 #108: 낮 = 표 → 낮 칸 → SPT 값, 밤 = 밤 칸(표보다 우선).
            // 레이드 중 낮밤 전환(클라 1.1.7+가 연결됐을 때만): 큰 쪽으로 만들고 클라가 나오는 순간 지금 쪽에 맞게 뺀다.
            follow = g.FollowClock && GearRuntime.ClientNvg;
            em["mod_nvg"] = follow ? Math.Max(dayNvg, nightNvg) : night ? nightNvg : dayNvg;
        }
        var wm = ch.WeaponModsChances;
        if (wm != null)
        {
            double Of(string k) => table.Mods.GetValueOrDefault(k, 50);
            var rules = new (string Prefix, double Value)[]
            {
                ("mod_scope", g.ForceScope ? 100 : Of("scope")), ("mod_muzzle", g.ForceMuzzle ? 100 : Of("muzzle")),
                ("mod_tactical", Of("tactical")), ("mod_foregrip", Of("foregrip")),
                ("mod_stock", g.ForceStock ? 100 : Of("stock")), ("mod_mount", Of("mount"))
            };
            foreach (var (prefix, v) in rules)
            {
                bool force=prefix=="mod_scope"&&g.ForceScope||prefix=="mod_muzzle"&&g.ForceMuzzle||prefix=="mod_stock"&&g.ForceStock;
                foreach (var key in wm.Keys.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList()) wm[key] = force ? v : table.PartChances.GetValueOrDefault(key,v);
                wm[prefix] = v;
                // 2.0.0 외부 제보 #209(개머리판 없는 총): SPT는 확률표에 칸 이름이 없으면 0%로 보고 건너뛴다(ShouldModBeSpawned → GetValueOrDefault).
                // 봇 표마다 있는 칸이 달라(BEAR에는 mod_stock_002·003·akms·axis 없음, 모드 총은 제 칸 이름) '항상'이어도 빠졌다 → 게임 DB의 같은 종류 칸을 모두 채운다.
                if (force) foreach (var key in AllSlotNames().Where(k => k.StartsWith(prefix, StringComparison.Ordinal))) wm[key] = v;
            }
            // 1.1.0(#64): SPT는 마운트 칸(mod_mount·mod_mount_000)에 마운트가 붙어야 그 아래 조준경 칸을 100%로 올린다.
            // 마운트 굴림이 조준경 확률보다 낮으면 AK·볼트액션처럼 마운트가 있어야 조준경을 다는 총에서 조준경이 빠지므로
            // 조준경을 받을 수 있는 두 칸(SPT _scopeIds)은 조준경 확률 이상으로 굴린다.
            double scopeChance = g.ForceScope ? 100 : Of("scope");
            foreach (var key in new[] { "mod_mount", "mod_mount_000" })
                wm[key] = Math.Max(wm.GetValueOrDefault(key, Of("mount")), scopeChance);
            if (g.ForceDust) wm["mod_reciever"] = 100;
            foreach(var(k,v) in table.PartChances)
                if(k.StartsWith("mod_")&&!rules.Any(r=>k.StartsWith(r.Prefix,StringComparison.OrdinalIgnoreCase))&&!(g.ForceDust&&k=="mod_reciever"))wm[k]=v;
        }
        return (dayNvg, nightNvg, follow);
    }

    /// <summary>개수 표 → SPT 개수 무게(최소~최대 고르게). 티어 상한이 최대를 자른다(판정 44).</summary>
    public static Dictionary<double, double> Uniform(int min, int max)
    {
        if (max < min) min = max;
        var d = new Dictionary<double, double>();
        for (int n = Math.Max(0, min); n <= Math.Max(0, max); n++) d[n] = 1;
        return d;
    }

    private static void ApplyGeneration(BotType bot, TierCaps caps, RoleGear role, GearTable table, GearContext c)
    {
        var items = bot.BotGeneration?.Items;
        if (items == null) return;
        void Set(GenerationData? gd, string key, int? cap = null, bool zero = false)
        {
            if (gd == null) return;
            if(table.Pools.TryGetValue("meds/"+key,out var custom))
                gd.Whitelist=custom.Where(kv=>kv.Value>0&&!c.Blocked(kv.Key)&&c.Info(kv.Key)?.Section=="meds").ToDictionary(kv=>(MongoId)kv.Key,kv=>kv.Value);
            // SPT AdjustGenerationChances는 bot.json 설정의 화이트리스트를 봇 복제본에 참조째 넣고, 전리품 캐시도 첫 봇의 목록을 참조로 보관한다.
            // 병렬 봇 생성에서 공용 사전을 고치면 사전이 깨져(Count 음수) 그 역할 봇 생성이 서버 재시작까지 모두 실패하므로 이 봇 전용 사본만 고친다.
            else if (gd.Whitelist != null)
                gd.Whitelist = new Dictionary<MongoId, double>(gd.Whitelist);
            // 개수별 고정 목록(화이트리스트)에서도 막힌 것을 뺀다.
            if (gd.Whitelist != null)
                foreach (var mid in gd.Whitelist.Keys.ToList())
                    if (c.Blocked(mid.ToString())) gd.Whitelist.Remove(mid);
            // 소모품 티어(같은 종류 안 가격 순위, 직접 지정 우선): 표에 직접 넣은 목록은 직접 티어를 정한 것만, SPT 기본 목록은 티어 위 아이템을 뺀다.
            // 전부 빠지면 가장 낮은 티어만 남긴다(봇 소모품이 통째로 사라지지 않게).
            if (gd.Whitelist is { Count: > 0 } wl && key is "meds" or "stims" or "grenades" or "food" or "drink")
            {
                bool ownList = table.Pools.ContainsKey("meds/" + key);
                int TierOfMed(MongoId m) => c.TierOf("meds/" + key, m.ToString());
                var over = wl.Keys.Where(m => (!ownList || c.Settings.ItemTier.ContainsKey(m.ToString())) && TierOfMed(m) > c.Pick.Tier).ToList();
                if (over.Count < wl.Count) foreach (var m in over) wl.Remove(m);
                else if (!ownList)
                {
                    int lo = wl.Keys.Min(TierOfMed);
                    foreach (var m in wl.Keys.Where(m => TierOfMed(m) > lo).ToList()) wl.Remove(m);
                }
                // 2.0.0 외부 제보 #209(고티어에도 아날긴): 장비 고르기 범위(바로 아래까지·정확히·몇 단계 아래)를 소모품에도 적용한다 — 범위 아래 티어는 뺀다.
                // '아래 전부'면 그대로, 표에 직접 넣은 목록은 사용자가 고른 것이라 그대로, 전부 빠지게 되면 빼지 않는다(소모품이 통째로 사라지지 않게).
                if (!ownList && c.TierRange != "all" && wl.Count > 0)
                    GearMeds.Floor(wl, wl.Keys.ToList(), RangeLow(c.TierRange, c.Pick.Tier, c.Role.TierDown), c.Pick.Tier, TierOfMed, GearRuntime.Templates);
            }
            if (!table.Gen.TryGetValue(key, out var mm)) return;
            int mx = cap.HasValue ? Math.Min(mm.Max, cap.Value) : mm.Max;
            gd.Weights = zero ? Uniform(0, 0) : Uniform(Math.Min(mm.Min, mx), mx);
            if(!zero && table.GenWeights.TryGetValue(key,out var countWeights))
            {
                gd.Weights=new Dictionary<double,double>();
                foreach(var(count,weight) in countWeights)
                {
                    var n=Math.Clamp(count,Math.Min(mm.Min,mx),mx);gd.Weights[n]=gd.Weights.GetValueOrDefault(n)+weight;
                }
            }
            if(table.Pools.TryGetValue("meds/"+key,out _) && gd.Whitelist?.Count==0)gd.Weights=Uniform(0,0);
        }
        Set(items.Magazines, "magazines", caps.Mags);
        Set(items.Healing, "meds", caps.Meds);
        Set(items.Stims, "stims");
        Set(items.Grenades, "grenades", caps.Nades);
        Set(items.Food, "food");
        Set(items.Drink, "drink");
        Set(items.BackpackLoot, "backpackLoot", zero: !role.Loot);
        // 2.0.2 봇 가방 비우기: 무작위 가방 전리품(가방 속 예비 총 포함)만 0개. 표에 개수가 없어도 비운다.
        if (BagLoot.Empty(c) && items.BackpackLoot is { } bag) bag.Weights = Uniform(0, 0);
        Set(items.PocketLoot, "pocketLoot", zero: !role.Loot);
        Set(items.VestLoot, "vestLoot", zero: !role.Loot);
        Set(items.Drugs, "-");
        Set(items.SpecialItems, "-");
    }

    /// <summary>
    /// 1.1.9 최대 내구도·현재 내구도(검사 창의 빨간 값·흰 값). 최대 = 원래 최대치 × (maxLo~maxHi 중 roll 위치)%,
    /// 현재 = 그 최대 × pct%(내구도 칸은 최대 내구도 기준 비율 — 최대 100%면 예전과 같음). 둘 다 소수 첫째 자리.
    /// 원래 최대치 기준으로 자르면 최대를 낮췄을 때 거의 모든 총이 '최대까지 수리된' 상태로 몰려서(시험 12-04) 비율로 바꿈.
    /// </summary>
    public static (double Max, double Cur) WeaponWear(double full, double pct, double maxLo, double maxHi, double roll)
    {
        double lo = Math.Clamp(Math.Min(maxLo, maxHi), 1, 100), hi = Math.Clamp(Math.Max(maxLo, maxHi), 1, 100);
        double max = Math.Round(full * (lo + roll * (hi - lo)) / 100.0, 1);
        double cur = Math.Min(Math.Round(max * Math.Clamp(pct, 0, 100) / 100.0, 1), max);
        return (max, cur);
    }

    /// <summary>내구도 범위(%): 티어 범위와 봇 범위가 겹치는 구간, 안 겹치면 티어 범위(판정 45).</summary>
    public static (double Lo, double Hi) Durability(double tLo, double tHi, double rLo, double rHi)
    {
        double lo = Math.Max(tLo, rLo), hi = Math.Min(tHi, rHi);
        return lo <= hi ? (lo, hi) : (tLo, tHi);
    }
}
