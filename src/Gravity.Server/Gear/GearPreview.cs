using System.Text.Json.Nodes;
using Gravity.Core;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Bot;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Servers;

namespace Gravity.Gear;

/// <summary>미리보기 장비 방식: 실제 레이드처럼 섞기 / Gravity 장비만 / AppleTree 세트만.</summary>
public enum PreviewKit { Mix, Gravity, Sets }

/// <summary>종합 계산에 넣는 봇 하나(아이템 전부, 장비 뿌리 id, 상의·하의 id).</summary>
public sealed record PreviewRow(IReadOnlyList<Item> Items, string EquipmentId, string? Body, string? Feet);

/// <summary>티어 종합: 등급별 수(0 = 없음, 1~6), 종류별 자주 나온 것(많은 순), 탄 [관통, 피해, 수].</summary>
public sealed record PreviewSum(int N, int[] Helmet, int[] Front, int[] Back,
    IReadOnlyDictionary<string, IReadOnlyList<(string Id, int N)>> Top, IReadOnlyList<(int Pen, int Dmg, int N)> Pen);

/// <summary>
/// AppleTree "봇 미리보기"(2.0.6): 저장된 설정 그대로 봇을 여러 티어로 뽑아 입은 것 전부(부품·탄·가방 속·옷)를 보내고,
/// 티어마다 많이 뽑아 등급·관통·자주 나오는 장비를 센다. 봇 만들기는 예시 봇(GearSample)과 같은 SPT 함수라 레이드와 같은 길을 탄다.
/// </summary>
public static class GearPreview
{
    public const int MaxBots = 21, SumBots = 100;
    /// <summary>미리보기 중 장비 방식. 레이드 봇을 만드는 흐름에는 값이 없다(= Mix).</summary>
    public static readonly AsyncLocal<PreviewKit> Kit = new();

    public static PreviewKit KitOf(string? s) => s switch { "gravity" => PreviewKit.Gravity, "sets" => PreviewKit.Sets, _ => PreviewKit.Mix };

    private static readonly Dictionary<string, string> Preferred = new(StringComparer.Ordinal)
        { ["usec"] = "pmcUSEC", ["bear"] = "pmcBEAR", ["scav"] = "assault", ["raider"] = "pmcBot", ["rogue"] = "exUsec" };

    /// <summary>웹 봇 id → 서버에 있는 SPT 봇 종류(호위처럼 갈래가 여럿이면 전부). 없으면 빈 목록.</summary>
    public static IReadOnlyList<string> SptRoles(string webRole, IEnumerable<string> types)
    {
        var all = types as ICollection<string> ?? types.ToList();
        if (Preferred.TryGetValue(webRole, out var one))
            return all.Contains(one, StringComparer.OrdinalIgnoreCase) ? [one] : [];
        return all.Where(t => !t.EndsWith("agro", StringComparison.OrdinalIgnoreCase)
            && GearTier.RoleId(t, false, null) == webRole).OrderBy(t => t, StringComparer.Ordinal).ToList();
    }

    /// <summary>n명을 티어 수로 고르게 나눈다(남는 사람은 앞 티어부터).</summary>
    public static int[] Split(int n, int tiers) => Enumerable.Range(0, tiers).Select(i => n / tiers + (i < n % tiers ? 1 : 0)).ToArray();

    /// <summary>이 봇·티어(0~6, null = 장비 적용이 꺼진 봇)에 입힐 세트가 놓여 있는지.</summary>
    public static bool HasSets(LoadoutConfig cfg, string roleId, int? tier) => LoadoutPick.PlaceOf(cfg, roleId, tier) is { Share: > 0 } p && p.Sets.Any(s => s.W > 0);

    /// <summary>봇이 입은 것을 AppleTree 세트의 slots 모양으로: 칸마다 items[0] = 칸 뿌리(부모 없음), 나머지는 자리·위치·개수 그대로.</summary>
    public static JsonObject Slots(IReadOnlyList<Item> items, string equipmentId)
    {
        var kids = items.Where(i => i.ParentId != null).GroupBy(i => i.ParentId!).ToDictionary(g => g.Key, g => g.ToList());
        var res = new JsonObject();
        foreach (var top in kids.GetValueOrDefault(equipmentId) ?? [])
        {
            if (top.SlotId is not { Length: > 0 } slot || slot is "SecuredContainer" or "Dogtag" || res.ContainsKey(slot)) continue;
            var arr = new JsonArray(Node(top, true));
            var seen = new HashSet<string>(StringComparer.Ordinal) { top.Id.ToString() };
            var queue = new Queue<string>(seen);
            while (queue.Count > 0 && arr.Count < 600)
                foreach (var c in kids.GetValueOrDefault(queue.Dequeue()) ?? [])
                    if (seen.Add(c.Id.ToString())) { arr.Add(Node(c, false)); queue.Enqueue(c.Id.ToString()); }
            res[slot] = new JsonObject { ["items"] = arr };
        }
        return res;
    }

    private static JsonObject Node(Item i, bool root)
    {
        var o = new JsonObject { ["_id"] = i.Id.ToString(), ["_tpl"] = i.Template.ToString() };
        if (!root) { o["parentId"] = i.ParentId; o["slotId"] = i.SlotId; }
        if (!root && Place(i) is { } l) o["location"] = new JsonObject { ["x"] = l.X, ["y"] = l.Y, ["r"] = l.R == ItemRotation.Vertical ? 1 : 0 };
        if (i.Upd?.StackObjectsCount is > 1 and var n) o["upd"] = new JsonObject { ["StackObjectsCount"] = (int)n };
        return o;
    }

    /// <summary>격자 안 위치(탄창 속 탄처럼 번호만 있는 것은 null).</summary>
    private static ItemLocation? Place(Item i) => i.Location?.Value as ItemLocation;

    private static readonly (string Key, string Slot)[] Worn =
        [("weapon", "FirstPrimaryWeapon"), ("pistol", "Holster"), ("helm", "Headwear"), ("armor", "ArmorVest"), ("rig", "TacticalVest"), ("bag", "Backpack")];

    /// <summary>티어 종합. facts = 아이템 → (방탄 등급, 관통, 피해).</summary>
    public static PreviewSum Sum(IEnumerable<PreviewRow> bots, Func<string, (int Ac, int Pen, int Dmg)> facts, int top = 12)
    {
        int n = 0;
        int[] helmet = new int[7], front = new int[7], back = new int[7];
        var count = Worn.Select(w => w.Key).Concat(["ammo", "body", "feet"]).ToDictionary(k => k, _ => new Dictionary<string, int>(StringComparer.Ordinal));
        void Add(string key, string? id) { if (!string.IsNullOrEmpty(id)) count[key][id] = count[key].GetValueOrDefault(id) + 1; }
        foreach (var b in bots)
        {
            n++;
            var kids = b.Items.Where(i => i.ParentId != null).GroupBy(i => i.ParentId!).ToDictionary(g => g.Key, g => g.ToList());
            var on = new Dictionary<string, Item>(StringComparer.Ordinal);
            foreach (var i in kids.GetValueOrDefault(b.EquipmentId) ?? []) if (i.SlotId != null) on.TryAdd(i.SlotId, i);
            // 격자 안 물건(조끼 속 방탄판 등)은 입은 것이 아니라 뺀다
            List<Item> Below(Item? root)
            {
                var res = new List<Item>();
                if (root == null) return res;
                res.Add(root);
                for (int k = 0; k < res.Count && res.Count < 600; k++)
                    foreach (var c in kids.GetValueOrDefault(res[k].Id.ToString()) ?? []) if (Place(c) == null) res.Add(c);
                return res;
            }
            int Ac(IEnumerable<Item> l) => Math.Clamp(l.Select(i => facts(i.Template.ToString()).Ac).DefaultIfEmpty(0).Max(), 0, 6);

            foreach (var (key, slot) in Worn) Add(key, on.GetValueOrDefault(slot)?.Template.ToString());
            Add("body", b.Body); Add("feet", b.Feet);
            var ammo = Below(on.GetValueOrDefault("FirstPrimaryWeapon")).FirstOrDefault(i => LoadoutPick.IsAmmoSlot(i.SlotId));
            Add("ammo", ammo?.Template.ToString());
            helmet[Ac(Below(on.GetValueOrDefault("Headwear")))]++;
            var vest = Below(on.GetValueOrDefault("ArmorVest"));
            if (Ac(vest) == 0) vest = Below(on.GetValueOrDefault("TacticalVest"));
            int whole = Ac(vest);
            int Plate(string side) { var p = vest.Where(i => i.SlotId?.StartsWith(side + "_plate", StringComparison.OrdinalIgnoreCase) == true).ToList(); return p.Count > 0 ? Ac(p) : Ac(vest.Where(i => i.SlotId?.Contains("plate", StringComparison.OrdinalIgnoreCase) != true)); }
            front[whole == 0 ? 0 : Plate("Front")]++;
            back[whole == 0 ? 0 : Plate("Back")]++;
        }
        var tops = count.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<(string, int)>)kv.Value.OrderByDescending(x => x.Value).ThenBy(x => x.Key, StringComparer.Ordinal).Take(top).Select(x => (x.Key, x.Value)).ToList());
        var pen = count["ammo"].Select(x => (F: facts(x.Key), x.Value)).GroupBy(x => (x.F.Pen, x.F.Dmg)).Select(g => (g.Key.Pen, g.Key.Dmg, g.Sum(x => x.Value))).OrderBy(x => x.Pen).ToList();
        return new PreviewSum(n, helmet, front, back, tops, pen);
    }

    /// <summary>이 봇이 실제 레이드에서 받는 티어 비율(T1~T7, 합 1). 지금 설정으로 2000번 굴려 본 값.</summary>
    public static double[] RealTiers(GearSettings g, string roleId, int playerLevel, Random rnd)
    {
        const int rolls = 2000;
        var role = g.RoleFor(roleId);
        var group = GearDefaults.GroupOf(roleId);
        bool pmc = roleId is "usec" or "bear";
        var c = new double[7];
        for (int i = 0; i < rolls; i++)
        {
            int? lv = pmc ? GearTier.RandomLevel(g, playerLevel, false, rnd) : null;
            int t = GearTier.Pick(g, role, group, playerLevel, lv, rnd);
            if (role.Reroll > 0 && rnd.NextDouble() * 100 < role.Reroll) t = Math.Max(t, GearTier.Pick(g, role, group, playerLevel, lv, rnd));
            c[t] += 1.0 / rolls;
        }
        return c;
    }

    private static readonly SemaphoreSlim Gate = GearSample.Gate;

    private static (int Ac, int Pen, int Dmg) Facts(string tpl) =>
        GearRuntime.Templates?.GetValueOrDefault(new MongoId(tpl))?.Properties is { } p ? ((int)(p.ArmorClass ?? 0), (int)(p.PenetrationPower ?? 0), (int)(p.Damage ?? 0)) : (0, 0, 0);

    /// <summary>`GET api/gear/preview/roles`: 미리 볼 수 있는 웹 봇 id(서버에 있는 종류만).</summary>
    public static IReadOnlyList<string> Roles() => BotTypes is not { } types ? [] :
        types().Select(t => t.Equals("pmcusec", StringComparison.OrdinalIgnoreCase) ? "usec" : t.Equals("pmcbear", StringComparison.OrdinalIgnoreCase) ? "bear" : GearTier.RoleId(t, false, null))
            .OfType<string>().Distinct().Where(r => SptRoles(r, types()).Count > 0).OrderBy(x => x, StringComparer.Ordinal).ToList();

    /// <summary>미리 볼 수 있는 봇 + 봇마다 지금 레벨에서 실제로 받는 티어 비율(장비가 꺼졌으면 비율 없이).</summary>
    public static object RolesInfo()
    {
        var roles = Roles();
        var real = new Dictionary<string, double[]>();
        if (GearRuntime.Active() is { } g)
        {
            var level = (GearSample.Services?.GetService(typeof(SaveServer)) as SaveServer)?.GetProfiles().Select(kv => kv.Value?.CharacterData?.PmcData?.Info?.Level ?? 0).FirstOrDefault(l => l > 0) ?? 0;
            foreach (var r in roles) real[r] = RealTiers(g, r, Math.Max(1, level), Random.Shared);
        }
        return new { roles, real };
    }

    /// <summary>서버에 있는 봇 종류 이름(로더가 채움).</summary>
    public static Func<IReadOnlyCollection<string>>? BotTypes { get; set; }

    private sealed record Made(BotBase Bot, string? Set, string? SetId);

    private static async Task<List<Made>> Generate(BotController ctl, MongoId sid, IReadOnlyList<string> spt, int tier, int n, PreviewKit kit)
    {
        GearSample.PreviewTier.Value = tier - 1;
        Kit.Value = kit;
        GearSample.ForgetSets();
        try
        {
            var parts = Split(n, spt.Count);
            var bots = await ctl.Generate(sid, new GenerateBotsRequestData
            {
                Conditions = spt.Select((r, i) => new GenerateCondition { Role = r, Limit = parts[i], Difficulty = "normal" }).Where(c => c.Limit > 0).ToList()
            });
            var wave = bots.OfType<BotBase>().Select(b => { var s = b.Id?.ToString() is { } id ? GearSample.TakeSetInfo(id) : null; return new Made(b, s?.Name, s?.Id); });
            // "세트만"에서는 진영이 안 맞는 등으로 세트를 못 입은 봇을 뺀다
            return GearSample.PickShown(wave.Where(m => kit != PreviewKit.Sets || m.Set != null).ToList(), n, Random.Shared);
        }
        finally { GearSample.PreviewTier.Value = null; Kit.Value = PreviewKit.Mix; }
    }

    private static (int Status, object Body)? Ready(string role, IEnumerable<int> tiers, out BotController ctl, out MongoId sid, out int level, out IReadOnlyList<string> spt)
    {
        ctl = null!; sid = default; level = 1; spt = [];
        if (GearRuntime.Active() == null) return (200, new { off = true, locked = GravityRuntime.Instance?.Detect.GearLocked == true });
        spt = SptRoles(role, BotTypes?.Invoke() ?? []);
        if (spt.Count == 0 || tiers.Any(t => t is < 1 or > 7)) return (400, new { error = "봇·티어 형식 오류 / Bad bot or tier" });
        if (GearSample.Services?.GetService(typeof(BotController)) is not BotController c || GearSample.Services.GetService(typeof(SaveServer)) is not SaveServer save)
            return (503, new { error = "봇 생성기를 찾지 못했습니다 / Bot generator not available" });
        var prof = save.GetProfiles().Where(kv => kv.Value?.CharacterData?.PmcData?.Info?.Level is > 0).Select(kv => (Id: kv.Key, Lv: kv.Value.CharacterData!.PmcData!.Info!.Level!.Value)).FirstOrDefault();
        if (prof.Lv <= 0) return (503, new { error = "캐릭터가 있는 프로필이 없습니다 / No profile with a character" });
        ctl = c; sid = prof.Id; level = prof.Lv;
        return null;
    }

    /// <summary>`POST api/gear/preview` {role, tiers:[1~7], n, kit} → 봇마다 티어·레벨·세트·칸·옷.</summary>
    public static async Task<(int Status, object Body)> Run(string role, IReadOnlyList<int> tiers, int n, PreviewKit kit)
    {
        tiers = tiers.Distinct().OrderBy(t => t).ToList();
        if (tiers.Count == 0) return (400, new { error = "티어를 하나 이상 고르십시오 / Pick at least one tier" });
        if (Ready(role, tiers, out var ctl, out var sid, out var level, out var spt) is { } no) return no;
        var g = GearRuntime.Active()!;
        bool on = g.RoleFor(role).On;
        n = Math.Clamp(n, 1, MaxBots);
        await Gate.WaitAsync();
        try
        {
            var bots = new JsonArray();
            var noSets = tiers.Where(t => !g.Loadouts.Active || !HasSets(g.Loadouts, role, on ? t - 1 : null)).ToList();
            var from = kit == PreviewKit.Sets ? tiers.Except(noSets).ToList() : tiers;
            var share = Split(n, Math.Max(1, from.Count));
            for (int i = 0; i < from.Count; i++)
                foreach (var m in share[i] == 0 ? [] : await Generate(ctl, sid, spt, from[i], share[i], kit))
                    bots.Add(new JsonObject
                    {
                        ["tier"] = from[i], ["level"] = m.Bot.Info?.Level ?? 0, ["name"] = m.Bot.Info?.Nickname, ["set"] = m.Set, ["setId"] = m.SetId,
                        ["slots"] = Slots(m.Bot.Inventory?.Items?.ToList() ?? [], m.Bot.Inventory?.Equipment?.ToString() ?? ""),
                        ["clothes"] = new JsonObject { ["body"] = m.Bot.Customization?.Body?.ToString(), ["feet"] = m.Bot.Customization?.Feet?.ToString() },
                    });
            return (200, new { bots, gravity = on, setsOn = g.Loadouts.Active, noSets, real = RealTiers(g, role, level, Random.Shared) });
        }
        catch (Exception ex) { return (500, new { error = ex.Message }); }
        finally { Gate.Release(); }
    }

    /// <summary>`POST api/gear/preview/sum` {role, tier, kit} → 100명을 뽑아 센 티어 종합.</summary>
    public static async Task<(int Status, object Body)> RunSum(string role, int tier, PreviewKit kit)
    {
        if (Ready(role, [tier], out var ctl, out var sid, out _, out var spt) is { } no) return no;
        var g = GearRuntime.Active()!;
        if (kit == PreviewKit.Sets && !(g.Loadouts.Active && HasSets(g.Loadouts, role, g.RoleFor(role).On ? tier - 1 : null))) return (200, new { n = 0 });
        await Gate.WaitAsync();
        try
        {
            var bots = await Generate(ctl, sid, spt, tier, SumBots, kit);
            var s = Sum(bots.Select(m => new PreviewRow(m.Bot.Inventory?.Items?.ToList() ?? [], m.Bot.Inventory?.Equipment?.ToString() ?? "",
                m.Bot.Customization?.Body?.ToString(), m.Bot.Customization?.Feet?.ToString())), Facts);
            return (200, new
            {
                n = s.N, helmet = s.Helmet, front = s.Front, back = s.Back, pen = s.Pen.Select(p => new[] { p.Pen, p.Dmg, p.N }),
                top = s.Top.ToDictionary(kv => kv.Key, kv => kv.Value.Select(x => new object[] { x.Id, x.N })),
            });
        }
        catch (Exception ex) { return (500, new { error = ex.Message }); }
        finally { Gate.Release(); }
    }
}
