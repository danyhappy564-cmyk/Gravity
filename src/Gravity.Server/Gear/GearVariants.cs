using System.Runtime.CompilerServices;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;

namespace Gravity.Gear;

using GlobalMods = Dictionary<MongoId, Dictionary<string, HashSet<MongoId>>>;
using SlotTable = Dictionary<MongoId, Dictionary<string, BotModSlotWeights>>;

/// <summary>
/// 2.0.2: 봇 무장·옷이 난이도를 타지 않게 한다(사용자 12-25 "무장 = 티어, 실력 = 난이도").
/// SPT 5.0 봇 자료에는 난이도별 장비 목록(difficultyVariants)이 따로 있어, SPT가 장비·탄·부품·전리품·옷을 그 난이도 것으로 통째로 바꾼 뒤
/// Gravity가 티어로 거른다. 그래서 같은 T7이라도 쉬움 봇과 불가능 봇의 총이 하나도 겹치지 않았다(하네스 12-25).
/// 여기서는 보통 + 난이도별 목록을 하나로 합쳐 이 봇의 복제본에 넣는다. SPT 레벨 필터(FilterBotEquipment) 앞에서 하므로 bot.json 제한은 그대로 듣는다.
/// 무게는 목록마다 합이 크게 달라(보통 4만, 불가능 3천) 비율로 맞춘 뒤 큰 쪽을 쓴다. 확률·개수는 보통 것.
/// 합친 표는 역할마다 한 번만 만들고, 봇에게는 안쪽 사전까지 새로 복사해 준다 — 세트(AppleTree)와 티어 거르기가 이 사전을 그 자리에서 지운다.
/// </summary>
public static class GearVariants
{
    internal sealed record Merged(long Print, Dictionary<EquipmentSlots, Dictionary<MongoId, double>> Equipment, Dictionary<string, Dictionary<MongoId, double>> Ammo,
        ItemPools Items, GlobalMods Mods, SlotTable? ModWeights, Appearance? Look);

    private static ConditionalWeakTable<BotType, Merged> _cache = new();
    /// <summary>역할 이름 → 서버 DB의 원본 봇 자료(로더가 채움). 없으면 아무것도 안 바꾼다.</summary>
    public static Func<string, BotType?>? Source { get; set; }

    /// <summary>판이 시작될 때 비운다(계절 이벤트·다른 모드가 그 사이 봇 자료를 고쳤을 수 있음).</summary>
    public static void Reset() => _cache = new();

    /// <param name="bot">이 봇의 복제본(여기만 고친다).</param>
    /// <param name="template">서버 DB 원본(읽기만).</param>
    /// <param name="clothingOnly">Gravity 장비를 끈 봇이 의상 설정만 쓸 때: 옷 후보만 합친다.</param>
    /// <returns>바꿨으면 true. 난이도별 자료가 없는 봇은 false.</returns>
    public static bool ApplyNeutral(BotType bot, BotType? template, bool clothingOnly)
    {
        if (template?.DifficultyVariants is not { Count: > 0 } || template.BotInventory == null) return false;
        var m = For(template);
        if (m.Look is { } look && bot.BotAppearance != null)
            bot.BotAppearance = new Appearance { Body = Copy(look.Body), Feet = Copy(look.Feet), Hands = Copy(look.Hands), Head = Copy(look.Head), Voice = Copy(look.Voice) };
        if (clothingOnly) return true;

        bot.BotInventory = new BotTypeInventory
        {
            Equipment = m.Equipment.ToDictionary(kv => kv.Key, kv => Copy(kv.Value)),
            Ammo = m.Ammo.ToDictionary(kv => kv.Key, kv => Copy(kv.Value)),
            Items = new ItemPools
            {
                Backpack = Copy(m.Items.Backpack), Pockets = Copy(m.Items.Pockets), SecuredContainer = Copy(m.Items.SecuredContainer),
                SpecialLoot = Copy(m.Items.SpecialLoot), TacticalVest = Copy(m.Items.TacticalVest)
            },
            Mods = CopyMods(m.Mods),
            // 기록된 빌드는 Gravity가 떼어 낸다(GearFilterPatch.DropRecordedBuilds). SPT처럼 원본을 가리키기만 한다.
            WeaponBuilds = template.BotInventory.WeaponBuilds, EquipmentBuilds = template.BotInventory.EquipmentBuilds,
            ModWeights = m.ModWeights
        };
        if (template.BotChances is { } ch)
            bot.BotChances = new Chances { EquipmentChances = new(ch.EquipmentChances ?? []), WeaponModsChances = new(ch.WeaponModsChances ?? []), EquipmentModsChances = new(ch.EquipmentModsChances ?? []) };
        if (template.BotGeneration?.Items is { } gen)
            bot.BotGeneration = new Generation { Items = CopyGeneration(gen, template.DifficultyVariants.Values.Select(v => v?.BotGeneration?.Items)) };
        return true;
    }

    internal static Merged For(BotType template)
    {
        long print = Print(template);
        if (_cache.TryGetValue(template, out var hit) && hit.Print == print) return hit;
        var made = Build(template, print);
        _cache.AddOrUpdate(template, made);
        return made;
    }

    /// <summary>자료가 바뀌었는지 보는 값(목록 크기만 센다 — 봇마다 부르므로 가볍게).</summary>
    private static long Print(BotType t)
    {
        long h = 17;
        void Add(BotTypeInventory? inv, Appearance? a)
        {
            foreach (var (k, v) in inv?.Equipment ?? []) h = h * 31 + (int)k * 7 + (v?.Count ?? 0);
            h = h * 31 + (inv?.Ammo?.Count ?? 0);
            h = h * 31 + (inv?.Mods?.Count ?? 0);
            h = h * 31 + (inv?.Items?.Backpack?.Count ?? 0);
            h = h * 31 + (inv?.Items?.Pockets?.Count ?? 0);
            h = h * 31 + (inv?.Items?.TacticalVest?.Count ?? 0);
            h = h * 31 + (a?.Body?.Count ?? 0) * 100 + (a?.Feet?.Count ?? 0);
        }
        Add(t.BotInventory, t.BotAppearance);
        foreach (var v in t.DifficultyVariants!.Values) Add(v?.BotInventory, v?.BotAppearance);
        return h;
    }

    private static Merged Build(BotType t, long print)
    {
        var vars = t.DifficultyVariants!.Values.Where(v => v != null).ToList();
        var invs = new[] { t.BotInventory }.Concat(vars.Select(v => v.BotInventory)).Where(i => i != null).ToList();
        var looks = new[] { t.BotAppearance }.Concat(vars.Select(v => v.BotAppearance)).Where(a => a != null).ToList();

        var equipment = new Dictionary<EquipmentSlots, Dictionary<MongoId, double>>();
        foreach (var slot in invs.SelectMany(i => i.Equipment?.Keys.ToList() ?? []).Distinct())
            equipment[slot] = Pool(invs.Select(i => i.Equipment?.GetValueOrDefault(slot)));
        var ammo = new Dictionary<string, Dictionary<MongoId, double>>();
        foreach (var cal in invs.SelectMany(i => i.Ammo?.Keys.ToList() ?? []).Distinct())
            ammo[cal] = Pool(invs.Select(i => i.Ammo?.GetValueOrDefault(cal)));
        var items = new ItemPools
        {
            Backpack = Pool(invs.Select(i => i.Items?.Backpack)), Pockets = Pool(invs.Select(i => i.Items?.Pockets)),
            SecuredContainer = Pool(invs.Select(i => i.Items?.SecuredContainer)), SpecialLoot = Pool(invs.Select(i => i.Items?.SpecialLoot)),
            TacticalVest = Pool(invs.Select(i => i.Items?.TacticalVest))
        };
        var mods = new GlobalMods();
        foreach (var src in invs.Select(i => i.Mods).Where(x => x != null))
            foreach (var (parent, slots) in src)
            {
                if (slots == null) continue;
                if (!mods.TryGetValue(parent, out var to)) mods[parent] = to = new();
                foreach (var (slot, set) in slots)
                    if (set == null) continue;
                    else if (to.TryGetValue(slot, out var have)) have.UnionWith(set);
                    else to[slot] = new HashSet<MongoId>(set);
            }
        var look = looks.Count == 0 ? null : new Appearance
        {
            Body = Pool(looks.Select(a => a.Body)), Feet = Pool(looks.Select(a => a.Feet)), Hands = Pool(looks.Select(a => a.Hands)),
            Head = Pool(looks.Select(a => a.Head)), Voice = Pool(looks.Select(a => a.Voice))
        };
        return new Merged(print, equipment, ammo, items, mods, Weights(invs.Select(i => i.ModWeights)), look);
    }

    /// <summary>목록 합치기: 첫 목록(보통)의 무게 합에 맞춰 나머지를 늘리고, 같은 아이템은 큰 쪽.</summary>
    internal static Dictionary<MongoId, double> Pool(IEnumerable<Dictionary<MongoId, double>?> lists)
    {
        var all = lists.Where(l => l is { Count: > 0 }).Select(l => l!).ToList();
        var res = new Dictionary<MongoId, double>();
        if (all.Count == 0) return res;
        double target = Total(all[0]);
        if (target <= 0) target = all.Max(Total);
        foreach (var l in all)
        {
            double sum = Total(l), k = sum > 0 ? target / sum : 1;
            foreach (var (id, w) in l) res[id] = Math.Max(res.GetValueOrDefault(id), w * k);
        }
        return res;
    }

    private static double Total(Dictionary<MongoId, double> l)
    {
        double s = 0;
        foreach (var w in l.Values) if (w > 0) s += w;
        return s;
    }

    /// <summary>칸별 실제 비율 표(modWeights): 같은 칸은 채워진 몫을 비율로 맞춰 합치고, 비는 몫은 앞 목록(보통) 것.</summary>
    private static SlotTable? Weights(IEnumerable<SlotTable?> tables)
    {
        var all = tables.Where(t => t is { Count: > 0 }).Select(t => t!).ToList();
        if (all.Count == 0) return null;
        var res = new SlotTable();
        foreach (var parent in all.SelectMany(t => t.Keys).Distinct())
        {
            var slots = new Dictionary<string, BotModSlotWeights>();
            var with = all.Select(t => t.GetValueOrDefault(parent)).Where(s => s != null).Select(s => s!).ToList();
            foreach (var slot in with.SelectMany(s => s.Keys).Distinct())
            {
                var cells = with.Select(s => s.GetValueOrDefault(slot)).Where(c => c != null).Select(c => c!).ToList();
                var first = cells.FirstOrDefault(c => c.Items is { Count: > 0 }) ?? cells[0];
                var filled = Pool(cells.Select(c => c.Items));
                double before = first.Items == null ? 0 : Total(first.Items), after = Total(filled);
                slots[slot] = new BotModSlotWeights { Items = filled, Empty = before > 0 ? first.Empty * after / before : first.Empty };
            }
            res[parent] = slots;
        }
        return res;
    }

    private static Dictionary<MongoId, double> Copy(Dictionary<MongoId, double>? d) => d == null ? [] : new(d);

    private static GlobalMods CopyMods(GlobalMods src)
    {
        var res = new GlobalMods();
        foreach (var (parent, slots) in src)
        {
            var to = new Dictionary<string, HashSet<MongoId>>(slots.Count);
            foreach (var (slot, set) in slots) to[slot] = new HashSet<MongoId>(set);
            res[parent] = to;
        }
        return res;
    }

    private static GenerationData? Copy(GenerationData? g) => g == null ? null : g with
    {
        Weights = g.Weights == null ? null! : new(g.Weights), Whitelist = g.Whitelist == null ? null! : new(g.Whitelist)
    };

    /// <summary>개수 표는 보통 것. 탄 구경·총마다 따로 적힌 칸은 다른 난이도에만 있는 줄을 보탠다(합친 총이 그 줄을 찾으므로).</summary>
    private static GenerationWeightingItems CopyGeneration(GenerationWeightingItems g, IEnumerable<GenerationWeightingItems?> others)
    {
        var rest = others.Where(o => o != null).Select(o => o!).ToList();
        Dictionary<string, GenerationData>? Union(Func<GenerationWeightingItems, Dictionary<string, GenerationData>?> pick)
        {
            Dictionary<string, GenerationData>? res = null;
            foreach (var d in rest.Prepend(g).Select(pick))
                foreach (var (k, v) in d ?? [])
                    if (v != null) (res ??= new()).TryAdd(k, Copy(v)!);
            return res;
        }
        return g with
        {
            Grenades = Copy(g.Grenades)!, Healing = Copy(g.Healing)!, Drugs = Copy(g.Drugs)!, Food = Copy(g.Food)!, Drink = Copy(g.Drink)!,
            Currency = Copy(g.Currency)!, Stims = Copy(g.Stims)!, BackpackLoot = Copy(g.BackpackLoot)!, PocketLoot = Copy(g.PocketLoot)!,
            VestLoot = Copy(g.VestLoot)!, Magazines = Copy(g.Magazines)!, SpecialItems = Copy(g.SpecialItems)!, LooseLoot = Copy(g.LooseLoot)!,
            SecureLoot = Copy(g.SecureLoot), SecureAmmoStacks = Union(x => x.SecureAmmoStacks), ChamberedRounds = Union(x => x.ChamberedRounds),
            LooseAmmoStacks = Union(x => x.LooseAmmoStacks)
        };
    }
}
