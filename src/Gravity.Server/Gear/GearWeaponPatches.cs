using System.Reflection;
using HarmonyLib;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Generators.Bot;
using SPTarkov.Server.Core.Helpers.Bot;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Bots;
using SPTarkov.Server.Core.Services.Bot;

namespace Gravity.Gear;

/// <summary>1.1.0: 조준경·전술 장치 최대 개수. 스위치(weapons.modLimit)를 켰을 때만 SPT 역할별 값 대신 쓴다.</summary>
public class GearModLimitPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotWeaponModLimitService), nameof(BotWeaponModLimitService.GetWeaponModLimits));

    [PatchPostfix]
    public static void Postfix(ref BotModLimits __result)
    {
        var w = GearRuntime.Current?.Settings.Weapons;
        if (w is not { ModLimitOn: true } || __result == null) return;
        __result.ScopeMax = w.ScopeLimit;
        __result.FlashlightLaserMax = w.TacLimit;
    }
}

/// <summary>
/// 1.1.0 봇별 장비 '앞판이 없으면 뒤판도 빼기'·'뒤판 등급을 앞판 이하로': SPT 역할 설정(EquipmentFilters)을 이 봇 장비 생성에만 바꾼 복사본으로.
/// 등급 제한은 SPT가 판 등급 거르기(FilterPlatesByLevel)를 켠 경우에만 앞판 등급을 넘기므로 함께 켠다(판 목록은 GearPlatePatch가 티어로 거름).
/// </summary>
public class GearEquipModPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotEquipmentModGenerator), nameof(BotEquipmentModGenerator.GenerateModsForEquipment));

    [PatchPrefix]
    public static void Prefix(ref GenerateEquipmentProperties settings)
    {
        var c = GearRuntime.Current;
        if (c == null || settings?.BotEquipmentConfig is not { } cfg) return;
        var r = c.Role;
        if ((cfg.SkipBackPlateIfFrontPlateMissing ?? false) == r.SkipBack && (cfg.LimitPlateClassToFrontPlateClass ?? false) == r.LimitClass
            && (!r.LimitClass || (cfg.FilterPlatesByLevel ?? false))) return;
        settings = settings with
        {
            BotEquipmentConfig = cfg with
            {
                SkipBackPlateIfFrontPlateMissing = r.SkipBack, LimitPlateClassToFrontPlateClass = r.LimitClass,
                FilterPlatesByLevel = (cfg.FilterPlatesByLevel ?? false) || r.LimitClass
            }
        };
    }
}

/// <summary>1.1.0: 밤 레이드 손전등·레이저 켬 확률. 스위치(weapons.night.lightOn)를 켰을 때만, 밤에만 SPT 역할별 값 대신 쓴다.</summary>
public class GearLightPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotGeneratorHelper), nameof(BotGeneratorHelper.GenerateExtraPropertiesForItem));

    [PatchPostfix]
    public static void Postfix(ref Upd? __result)
    {
        var c = GearRuntime.Current;
        if (c is not { Night: true } || __result?.Light == null) return;
        var w = c.Settings.Weapons;
        if (!w.NightLightOn) return;
        __result.Light.IsActive = Random.Shared.NextDouble() * 100 < w.NightLight;
    }
}

/// <summary>
/// 1.1.0(#66) 여분 탄창·낱개 탄약. 앞: 대용량 탄창(기준 발 수 이상, 기본 60)이면 여분 수를 최대치로 줄인다(스위치 켰을 때).
/// 뒤: 여분 탄창 최소 1개(스위치 켰을 때), 주무기 탄을 낱개 묶음으로 조끼·주머니·가방에 넣는다(확률·최대 묶음). 자리가 없으면 넣지 않는다.
/// </summary>
public class GearMagPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotWeaponGenerator), nameof(BotWeaponGenerator.AddExtraMagazinesToInventory));

    /// <summary>봇 아이템 넣기(로더가 채움). 없으면 낱개 탄약을 건너뛴다.</summary>
    public static BotGeneratorHelper? Helper { get; set; }
    /// <summary>탄을 채운 탄창 만들기(로더가 채움). 없으면 여분 탄창 최소 1개를 건너뛴다.</summary>
    public static BotWeaponGeneratorHelper? MagHelper { get; set; }
    public static int LooseAdded;
    public static int SpareMagAdded;

    [PatchPrefix]
    public static void Prefix(ref GenerateWeaponResult generatedWeaponResult, ref GenerationData magWeights, ref LooseAmmoGeneration? looseAmmo)
    {
        try
        {
            // 1.1.0 상탄/하탄 분리: 여분 탄창·보안 컨테이너·낱개 탄은 티어 예비 탄 관통 상한 안에서(총에 꽂힌 탄창은 그대로).
            var ctx = GearRuntime.Current;
            if (ctx != null && generatedWeaponResult != null && GearExtras.SpareAmmo(ctx, generatedWeaponResult.ChosenAmmoTemplate.ToString()) is { } spare)
                generatedWeaponResult = generatedWeaponResult with { ChosenAmmoTemplate = spare };
            if (GearRuntime.CapSptLoose && looseAmmo != null && generatedWeaponResult != null)
                looseAmmo = CapSptLoose(looseAmmo, generatedWeaponResult.ChosenAmmoTemplate);
            // SPT는 꽂힌 탄창이 조끼에 안 들어가면 총의 기본 탄창으로 바꿔 넣는데, 그 탄창이 이 탄을 받는지는 보지 않는다.
            if (ctx != null && generatedWeaponResult is { WeaponTemplate: { Properties: { } gun } wt } && GearRuntime.Templates is { } all
                && FittingDefault(wt, generatedWeaponResult.Weapon?.FirstOrDefault(i => i.SlotId == "mod_magazine")?.Template, generatedWeaponResult.ChosenAmmoTemplate, all, ctx) is { } def)
                generatedWeaponResult = generatedWeaponResult with { WeaponTemplate = wt with { Properties = gun with { DefMagType = def } } };
            var w = ctx?.Settings.Weapons;
            if (w is not { BigMagOn: true } || magWeights?.Weights == null || generatedWeaponResult?.Weapon == null) return;
            var root = generatedWeaponResult.Weapon.FirstOrDefault();
            var mag = generatedWeaponResult.Weapon.FirstOrDefault(i => i.SlotId == "mod_magazine" && root != null && i.ParentId == root.Id.ToString());
            if (mag == null || GearRuntime.Templates?.GetValueOrDefault(mag.Template) is not { } t) return;
            var cap = t.Properties?.Cartridges?.FirstOrDefault()?.MaxCount ?? 0;
            if (cap < w.BigMagMin) return;
            magWeights = magWeights with { Weights = WeaponExtras.ClampMagWeights(magWeights.Weights, w.BigMagCount) };
        }
        catch (Exception ex) { GearRuntime.LastError = ex.Message; }
    }

    [PatchPostfix]
    public static void Postfix(MongoId botId, GenerateWeaponResult generatedWeaponResult, GenerationData magWeights, BotBaseInventory inventory,
        HashSet<EquipmentSlots>? magazineContainers, LooseAmmoGeneration? looseAmmo)
    {
        try
        {
            var ctx = GearRuntime.Current;
            var w = ctx?.Settings.Weapons;
            var helper = Helper;
            if (ctx == null || w == null || helper == null || inventory?.Items == null || generatedWeaponResult?.Weapon == null) return;
            MagSlots = PlacementOrder(magazineContainers, [EquipmentSlots.TacticalVest, EquipmentSlots.Pockets]);
            LooseSlots = PlacementOrder(looseAmmo?.Containers, [EquipmentSlots.Pockets, EquipmentSlots.TacticalVest]);
            // 여분 탄창 최소 1개: 총마다(주무기 → 보조무기 → 권총 순서) 불리므로, 앞 총에서 못 넣었으면 다음 탄창식 총 차례에 넣는다.
            // 12-19: 이 봇의 예비 탄창 수에 0개가 없으면(늘 1개 이상이어야 하면) 스위치와 상관없이 주무기에 하나는 넣는다.
            // SPT는 조끼·주머니에 안 들어가는 100~200발 상자 탄창을 그냥 버려, 기관총 봇이 여분 탄 없이 나왔다(PMC 1800명 중 2%).
            bool must = AlwaysSpare(magWeights?.Weights) && ctx.Caps.Mags > 0 && generatedWeaponResult.Weapon.FirstOrDefault()?.SlotId == "FirstPrimaryWeapon";
            bool instead = (w.SpareMagOn || must) && MagHelper is { } magHelper && !EnsureSpareMag(helper, magHelper, botId, generatedWeaponResult, inventory, ctx);
            // 2.0.4(12-26 전수조사): 2x2 드럼만 맞는 총(RPDN)에 작은 칸 조끼·가방 없음이면 탄창이 어디에도 안 들어가 여분이 0이었다 → 낱탄으로 대신한다.
            if (instead) AddLoose(helper, botId, generatedWeaponResult.ChosenAmmoTemplate, inventory, w, stack => [stack, stack]);
            if (generatedWeaponResult.Weapon.FirstOrDefault()?.SlotId != "FirstPrimaryWeapon") return;
            // 1.1.0 상탄 따로 넣기: 총·여분 탄창 위쪽 일부를 더 좋은 탄으로(주무기 차례에 한 번).
            GearExtras.TopLoad(inventory.Items, ctx, Random.Shared);
            // 1.1.0 티어 귀중품·열쇠/카드: 확률에 걸리면 하나를 가방·주머니·조끼 빈자리에.
            AddOne(helper, botId, inventory, ctx, ctx.Caps.Valuables, GearRuntime.ValuableIds);
            if (ctx.Role.Keys) AddOne(helper, botId, inventory, ctx, ctx.Caps.Keycard, GearRuntime.KeyIds);
            if (!w.LooseOn || instead) return;
            AddLoose(helper, botId, generatedWeaponResult.ChosenAmmoTemplate, inventory, w, stack => w.LooseStacks(Random.Shared, stack));
        }
        catch (Exception ex) { GearRuntime.LastError = ex.Message; }
    }

    /// <summary>SPT가 직접 넣는 낱개 탄의 묶음 크기를 원래 게임의 한 칸 크기에 맞춘다(장비 적용을 끈 봇 포함).</summary>
    internal static LooseAmmoGeneration CapSptLoose(LooseAmmoGeneration loose, MongoId ammo)
    {
        if (GearRuntime.Templates?.GetValueOrDefault(ammo)?.Properties is not { } p) return loose;
        var (vs, vc) = GearRuntime.VanillaAmmo.Lookup(ammo.ToString(), p.Caliber);
        return WeaponExtras.SptLooseShare(loose.StackSize.Min, loose.StackSize.Max, p.StackMaxSize, vs, vc) is { } s
            ? loose with { StackSize = new MinMax<double>(s.Min, s.Max) } : loose;
    }

    /// <summary>낱개 탄 묶음을 주머니·조끼·가방 빈자리에 넣는다. 묶음 수·크기는 stacks가 한 칸 크기를 받아 정한다.</summary>
    private static void AddLoose(BotGeneratorHelper helper, MongoId botId, MongoId ammo, BotBaseInventory inventory, WeaponExtras w, Func<int, List<int>> stacks)
    {
        if (GearRuntime.Templates?.GetValueOrDefault(ammo) is not { } t) return;
        var slots = LooseSlots;
        // 1.1.2: 한 칸 크기 기준 = EFT 기본(원본 items.json, 기본값) 또는 게임 값(SVM 등이 바꾼 값 그대로).
        var (vs, vc) = GearRuntime.VanillaAmmo.Lookup(ammo.ToString(), t.Properties?.Caliber);
        var stack = w.LooseStackBase(t.Properties?.StackMaxSize ?? 0, vs, vc);
        if (stack <= 0) return;
        foreach (var n in stacks(stack))
        {
            var id = new MongoId();
            var r = helper.AddItemWithChildrenToEquipmentSlot(botId, slots, id, ammo,
                [new Item { Id = id, Template = ammo, Upd = new Upd { StackObjectsCount = n } }], inventory);
            if (r != ItemAddedResult.SUCCESS) break;
            Interlocked.Increment(ref LooseAdded);
        }
    }

    /// <summary>예비 탄창 수 가중치에 0개가 없는지(비었으면 거짓).</summary>
    public static bool AlwaysSpare(IReadOnlyDictionary<double, double>? weights) =>
        weights != null && weights.Any(kv => kv.Key >= 1 && kv.Value > 0) && !weights.Any(kv => kv.Key < 1 && kv.Value > 0);

    public static int ExtrasAdded;

    // 2.0.0 외부 제보 #209(주사기·의약품이 정리 안 된 채 들어감): 예전엔 낱개 탄·여분 탄창을 늘 조끼 → 주머니 → 가방 순서로 넣었다.
    // 총은 소모품보다 먼저 만들어지므로 1칸짜리 탄 묶음이 PMC 조끼의 의약품 자리를 먼저 차지했다(게임 자료: PMC 낱개 탄은 주머니, 의약품은 조끼).
    // SPT 5.0이 게임 자료(generation.items.placement) 비율로 굴려 넘기는 칸 순서를 그대로 쓰고, 가방은 마지막 예비로만 붙인다.
    [ThreadStatic] private static HashSet<EquipmentSlots>? _magSlots, _looseSlots;
    private static HashSet<EquipmentSlots> MagSlots { get => _magSlots ?? [EquipmentSlots.TacticalVest, EquipmentSlots.Pockets, EquipmentSlots.Backpack]; set => _magSlots = value; }
    private static HashSet<EquipmentSlots> LooseSlots { get => _looseSlots ?? [EquipmentSlots.Pockets, EquipmentSlots.TacticalVest, EquipmentSlots.Backpack]; set => _looseSlots = value; }

    /// <summary>SPT가 넘긴 칸 순서(없으면 기본) 뒤에 나머지 칸·가방을 예비로 붙인다. 순서가 곧 우선순위(HashSet은 넣은 순서를 지킨다).</summary>
    internal static HashSet<EquipmentSlots> PlacementOrder(IEnumerable<EquipmentSlots>? given, EquipmentSlots[] fallback)
    {
        var order = new HashSet<EquipmentSlots>(given is { } g && g.Any() ? g : fallback);
        foreach (var s in fallback) order.Add(s);
        order.Add(EquipmentSlots.Backpack);
        return order;
    }

    private static void AddOne(BotGeneratorHelper helper, MongoId botId, BotBaseInventory inventory, GearContext c, double chance, IReadOnlyList<string> ids)
    {
        if (chance <= 0 || ids.Count == 0 || Random.Shared.NextDouble() * 100 >= chance) return;
        if (GearExtras.PickByBand(GearExtras.Pool(c, ids), c.Pick.Tier, Random.Shared) is not { } tpl) return;
        var id = new MongoId();
        // 2.0.2: 가방을 비우고 나오는 봇은 귀중품·열쇠도 가방이 아니라 주머니·조끼에
        HashSet<EquipmentSlots> into = BagLoot.Empty(c) ? [EquipmentSlots.Pockets, EquipmentSlots.TacticalVest] : [EquipmentSlots.Backpack, EquipmentSlots.Pockets, EquipmentSlots.TacticalVest];
        var r = helper.AddItemWithChildrenToEquipmentSlot(botId, into, id, tpl,
            [new Item { Id = id, Template = tpl, Upd = new Upd { StackObjectsCount = 1 } }], inventory);
        if (r == ItemAddedResult.SUCCESS) Interlocked.Increment(ref ExtrasAdded);
    }

    /// <summary>
    /// 여분 탄창 최소 1개: 이 총이 탈착식 탄창을 쓰는데 봇(보안 컨테이너 밖)에 예비 탄창이 하나도 없으면, 예비 탄(상탄/하탄 분리 반영)을 채운 탄창 하나를
    /// 조끼·주머니·가방 빈자리에 넣는다. SPT는 예비 탄창을 조끼·주머니에만 넣고 수 가중치에 0개가 있을 수 있다(티어 탄창 상한 0·대용량 탄창 최대 0 포함).
    /// 탄창 후보: 꽂힌 탄창 → 총 기본 탄창 → 맞는 다른 탈착식 탄창(작은 칸부터, 막힌 아이템 제외). 어디에도 안 들어가면 거짓(부른 쪽이 낱탄으로 대신한다).
    /// </summary>
    private static bool EnsureSpareMag(BotGeneratorHelper helper, BotWeaponGeneratorHelper magHelper, MongoId botId, GenerateWeaponResult result, BotBaseInventory inventory, GearContext c)
    {
        var tpls = GearRuntime.Templates;
        if (tpls == null || result.Weapon is not { } weapon || weapon.FirstOrDefault() is not { } root || result.WeaponTemplate == null || inventory.Items is not { } items) return true;
        var loaded = weapon.FirstOrDefault(i => i.SlotId == "mod_magazine" && i.ParentId == root.Id.ToString());
        if (loaded == null || tpls.GetValueOrDefault(loaded.Template) is not { } loadedTpl || !Detachable(loadedTpl)) return true;
        if (GearExtras.SpareMags(items, inventory.Equipment?.ToString(), IsMag).Count > 0) return true;
        foreach (var mag in SpareMagCandidates(result.WeaponTemplate, loadedTpl, tpls, c, result.ChosenAmmoTemplate))
        {
            var withAmmo = magHelper.CreateMagazineWithAmmo(mag.Id, result.ChosenAmmoTemplate, mag);
            var r = helper.AddItemWithChildrenToEquipmentSlot(botId, MagSlots, withAmmo[0].Id, mag.Id, withAmmo, inventory);
            if (r == ItemAddedResult.SUCCESS) { Interlocked.Increment(ref SpareMagAdded); return true; }
            if (r == ItemAddedResult.NO_CONTAINERS) break;
        }
        return false;
    }

    /// <summary>탈착식 탄창(내장 탄창·총열 장전이 아님). 탈착식인데 내부 장전도 되는 탄창 포함.</summary>
    private static bool Detachable(TemplateItem mag) =>
        mag.Properties?.ReloadMagType is ReloadMode.ExternalMagazine or ReloadMode.ExternalMagazineWithInternalReloadSupport;

    /// <summary>예비 탄창 상한 자르기(<see cref="GearExtras.TrimSpareMags"/>)와 같은 탄창 판정.</summary>
    internal static bool IsMag(string id) => GearRuntime.Items.Info.GetValueOrDefault(id) is { Section: "parts", Slot: "magazine" };

    /// <summary>총의 기본 탄창이 이 탄을 못 받으면 대신 쓸 탄창(그 총에 맞고 탄을 받는 것 중 가장 작은 것, 없으면 꽂힌 탄창). 문제없으면 null.
    /// 아이템 자료는 고치지 않고 이 봇에게 넘기는 사본만 바꾼다.</summary>
    internal static MongoId? FittingDefault(TemplateItem weapon, MongoId? loaded, MongoId ammo, IReadOnlyDictionary<MongoId, TemplateItem> tpls, GearContext c)
    {
        if (weapon.Properties?.DefMagType is not { } def || tpls.GetValueOrDefault(def) is not { } d || TakesAmmo(d, ammo)) return null;
        // 탄창 없이 만들어진 총도 SPT가 기본 탄창을 예비로 넣으므로 같이 본다(그때는 loaded가 없음).
        var l = loaded is { } id ? tpls.GetValueOrDefault(id) : null;
        return SpareMagCandidates(weapon, l, tpls, c, ammo).FirstOrDefault(m => m.Id != l?.Id)?.Id ?? loaded;
    }

    /// <summary>탄창이 이 탄을 받는지. 총을 복제해 구경만 바꾼 모드 총은 기본 탄창이 원래 구경 그대로일 수 있다(WTT-Armory X95 9mm의 5.56 탄창).</summary>
    internal static bool TakesAmmo(TemplateItem mag, MongoId ammo) =>
        mag.Properties?.Cartridges?.FirstOrDefault()?.Properties?.Filters?.FirstOrDefault()?.Filter is not { Count: > 0 } takes || takes.Contains(ammo);

    /// <summary>넣어 볼 탄창 순서: 꽂힌 탄창, 총 기본 탄창, 총에 맞는 나머지 탄창(칸 넓이 작은 순). 꽂힌 탄창 말고는 이 봇에 막힌 아이템을 뺀다.</summary>
    private static List<TemplateItem> SpareMagCandidates(TemplateItem weapon, TemplateItem? loaded, IReadOnlyDictionary<MongoId, TemplateItem> tpls, GearContext c, MongoId ammo)
    {
        var o = new List<TemplateItem>();
        if (loaded != null) o.Add(loaded);
        void Add(MongoId id)
        {
            if (tpls.GetValueOrDefault(id) is { } t && Detachable(t) && TakesAmmo(t, ammo) && !o.Contains(t) && !c.Blocked(id.ToString())) o.Add(t);
        }
        if (weapon.Properties?.DefMagType is { } def) Add(def);
        var fits = new List<MongoId>();
        foreach (var sl in weapon.Properties?.Slots ?? [])
            if (sl.Name == "mod_magazine")
                foreach (var f in sl.Properties?.Filters ?? []) fits.AddRange(f.Filter ?? []);
        foreach (var id in fits.OrderBy(m => tpls.GetValueOrDefault(m)?.Properties is { } p ? p.Width * p.Height : int.MaxValue))
            Add(id);
        return o;
    }
}
