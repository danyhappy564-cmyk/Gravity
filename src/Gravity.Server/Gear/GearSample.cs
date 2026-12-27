using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Bot;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Servers;

namespace Gravity.Gear;

/// <summary>예시 봇 한 명 요약(아이템 id는 웹이 카탈로그로 이름을 붙인다).</summary>
public sealed record SampleBot(int Level, string? Weapon, string? Scope, string? Armor, int ArmorClass, string? Helmet, int HelmetClass, string? Rig)
{
    /// <summary>주무기에 든 탄(약실·탄창), 주무기 아래 부품 수, 권총, 헤드셋, 가방.</summary>
    public string? Ammo { get; init; }
    public int Parts { get; init; }
    /// <summary>1.1.6: 주무기 아래 부품 id(화면에서 봇 티어보다 위 부품을 표시).</summary>
    public IReadOnlyList<string> PartIds { get; init; } = [];
    public string? Pistol { get; init; }
    public string? Headset { get; init; }
    public string? Backpack { get; init; }
    /// <summary>2.0.0 #178: 헬멧에 달린 야투경(열화상 포함) 장치. 봇별 표의 야간 투시경 목록 확인용.</summary>
    public string? Nvg { get; init; }
    /// <summary>AppleTree 세트를 입었으면 그 세트 이름.</summary>
    public string? Set { get; init; }
}

/// <summary>
/// 1.1.6 티어별 예시 봇: 서버 안에서 SPT 봇 생성(BotController.Generate, 하네스가 HTTP로 부르는 것과 같은 함수)으로
/// 지금 저장된 설정 그대로 봇을 몇 명 뽑아 주무기·조준경·방탄복·헬멧·리그를 돌려준다. 티어는 PreviewTier로 고정하고,
/// 미리보기 봇은 이번 판 티어 통계·입힌 수에 넣지 않는다.
/// </summary>
public static class GearSample
{
    /// <summary>미리보기 생성 중이면 고정할 티어(0~6). 비동기 호출 사슬을 따라간다.</summary>
    public static readonly AsyncLocal<int?> PreviewTier = new();
    public static IServiceProvider? Services { get; set; }
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string Name, string? Id)> SetNames = new();
    /// <summary>미리보기 요청은 한 번에 하나씩: 두 화면이 같이 뽑아도 세트 이름 기록이 섞이지 않고 서버가 몰리지 않는다.</summary>
    internal static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>봇 생성 뒤처리(GearBotPatch)가 부른다: 미리보기 봇이면 입은 세트 이름을 적어 두고 Summarize가 꺼내 간다(레이드 봇은 적지 않음).</summary>
    public static void RememberSet(string botId, string setName, bool preview, string? setId = null)
    {
        if (!preview) return;
        // One preview request can generate a whole SPT wave (45 scavs) — the old 64 cap wiped names of the bots about to be shown.
        // Run() clears this before each request, so the cap only guards against leftovers.
        if (SetNames.Count > 2000) SetNames.Clear();
        SetNames[botId] = (setName, setId);
    }

    /// <summary>Takes (and forgets) the set name remembered for a preview bot.</summary>
    public static string? TakeSet(string botId) => TakeSetInfo(botId)?.Name;

    /// <summary>Same, with the set id (the bot preview links back to the set).</summary>
    public static (string Name, string? Id)? TakeSetInfo(string botId) => SetNames.TryRemove(botId, out var n) ? n : null;

    /// <summary>
    /// Picks n bots evenly from the whole generated wave. SPT returns the wave in finishing order, so the first n were the fastest
    /// to generate — heavy sets (many parts, filled rigs) finished late and almost never showed (50:50 placement looked 10:90).
    /// </summary>
    public static List<T> PickShown<T>(IReadOnlyList<T> wave, int n, Random rnd)
    {
        var idx = Enumerable.Range(0, wave.Count).ToArray();
        int take = Math.Min(n, idx.Length);
        for (int i = 0; i < take; i++) { int j = rnd.Next(i, idx.Length); (idx[i], idx[j]) = (idx[j], idx[i]); }
        return idx.Take(take).Select(i => wave[i]).ToList();
    }

    /// <summary>Forgets all remembered preview set names (start of each preview request).</summary>
    public static void ForgetSets() => SetNames.Clear();

    /// <summary>예시 봇 레벨: 그 티어의 레벨 구간(장비 티어 › 레벨 · 상한)에서 고른다. 티어만 고정하고 레벨을 따로 뽑으면 "레벨 21인 T5 봇"처럼 실제 레이드와 다른 예시가 나온다.</summary>
    public static int LevelFor(Gravity.Core.GearSettings g, int tier0, Random rnd)
    {
        var c = g.Tiers[Math.Clamp(tier0, 0, g.Tiers.Count - 1)];
        int lo = Math.Max(1, c.Min), hi = Math.Max(lo, c.Max);
        return rnd.Next(lo, hi + 1);
    }

    /// <summary>웹 역할 키 → Gravity 역할 id(장비 스위치 확인용).</summary>
    public static string? GravityRole(string key) => RoleOf(key) is { } spt
        ? GearTier.RoleId(spt, key is "usec" or "bear", key == "bear" ? "Bear" : key == "usec" ? "Usec" : null) : null;

    /// <summary>웹 역할 키 → SPT 봇 종류.</summary>
    public static string? RoleOf(string key) => key switch
    {
        "usec" => "pmcUSEC", "bear" => "pmcBEAR", "scav" => "assault", "raider" => "pmcBot", "rogue" => "exUsec", _ => null
    };

    public static SampleBot Summarize(BotBase bot, GearItems items)
    {
        var all = bot.Inventory?.Items?.ToList() ?? [];
        ItemInfo? Info(Item i) => items.Info.GetValueOrDefault(i.Template.ToString());
        Item? Slot(string s) => all.FirstOrDefault(i => i.SlotId == s);
        IEnumerable<Item> Below(Item root)
        {
            var ids = new HashSet<string> { root.Id.ToString() };
            for (bool grew = true; grew;)
            {
                grew = false;
                foreach (var i in all)
                    if (i.ParentId is { } p && ids.Contains(p) && ids.Add(i.Id.ToString())) { grew = true; yield return i; }
            }
        }
        int Class(Item? root) => root == null ? 0 : Below(root).Prepend(root).Select(i => Info(i)?.ArmorClass ?? 0).DefaultIfEmpty(0).Max();

        var weapon = Slot("FirstPrimaryWeapon");
        var under = weapon == null ? [] : Below(weapon).ToList();
        var scope = under.FirstOrDefault(i => Info(i) is { Section: "parts", Slot: "scope" });
        var ammo = under.FirstOrDefault(i => Info(i) is { Section: "ammo" });
        var rig = Slot("TacticalVest");
        var armor = Slot("ArmorVest") ?? (rig != null && Class(rig) > 0 ? rig : null);
        var helmet = Slot("Headwear");
        // 헬멧에 달린 헤드셋(RAC·ComTac 등, BlocksEarpiece)은 귀 슬롯을 막지만 실제로 쓴 헤드셋이다(#151).
        var tpls = GearRuntime.Templates;
        var helmEar = helmet == null ? null : Below(helmet).FirstOrDefault(i =>
            i.SlotId?.StartsWith("mod_equipment", StringComparison.OrdinalIgnoreCase) == true
            && tpls?.GetValueOrDefault(i.Template)?.Properties?.BlocksEarpiece == true);
        return new SampleBot(bot.Info?.Level ?? 0, weapon?.Template.ToString(), scope?.Template.ToString(),
            armor?.Template.ToString(), Class(armor), helmet?.Template.ToString(), Class(helmet), rig?.Template.ToString())
        {
            Ammo = ammo?.Template.ToString(), Parts = under.Count(i => Info(i) is { Section: "parts" }),
            PartIds = under.Where(i => Info(i) is { Section: "parts" }).Select(i => i.Template.ToString()).Distinct().ToList(),
            Pistol = Slot("Holster")?.Template.ToString(), Headset = (Slot("Earpiece") ?? helmEar)?.Template.ToString(), Backpack = Slot("Backpack")?.Template.ToString(),
            Nvg = helmet == null ? null : Below(helmet).FirstOrDefault(i => Info(i) is { Section: "parts", Slot: "nvg" })?.Template.ToString(),
            Set = bot.Id?.ToString() is { } bid ? TakeSet(bid) : null
        };
    }

    /// <summary>`POST api/gear/sample` {role, tier(1~7), n(1~5)}.</summary>
    public static async Task<(int Status, object Body)> Run(string role, int tier, int n)
    {
        if (GearRuntime.Active() == null) return (200, new { off = true });
        var spt = RoleOf(role);
        if (spt == null || tier is < 1 or > 7) return (400, new { error = "role·tier 형식 오류 / Bad role or tier" });
        n = Math.Clamp(n, 1, 5);
        if (Services?.GetService(typeof(BotController)) is not BotController ctl || Services.GetService(typeof(SaveServer)) is not SaveServer save)
            return (503, new { error = "봇 생성기를 찾지 못했습니다 / Bot generator not available" });
        // 봇 레벨 기준이 되는 프로필(레벨만 읽음). 레벨이 있는 첫 프로필.
        MongoId? sid = save.GetProfiles().Where(kv => kv.Value?.CharacterData?.PmcData?.Info?.Level is > 0).Select(kv => (MongoId?)kv.Key).FirstOrDefault();
        if (sid == null) return (503, new { error = "캐릭터가 있는 프로필이 없습니다 / No profile with a character" });
        await Gate.WaitAsync();
        PreviewTier.Value = tier - 1;
        ForgetSets();
        try
        {
            var bots = await ctl.Generate(sid.Value, new GenerateBotsRequestData
            {
                Conditions = [new GenerateCondition { Role = spt, Limit = n, Difficulty = "normal" }]
            });
            // 장비 스위치가 꺼진 역할은 Gravity가 입히지 않아 티어와 상관없이 원래 장비로 나온다 → 웹이 알린다.
            bool on = GravityRole(role) is { } rid && GearRuntime.Active()!.RoleFor(rid).On;
            return (200, new { bots = PickShown(bots.OfType<BotBase>().ToList(), n, Random.Shared).Select(b => Summarize(b, GearRuntime.Items)).ToList(), gravity = on });
        }
        catch (Exception ex) { return (500, new { error = ex.Message }); }
        finally { PreviewTier.Value = null; Gate.Release(); }
    }
}
