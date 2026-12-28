using System.Text.Json;
using System.Text.Json.Nodes;

namespace Gravity.Core;

// 0.5 장비 모듈 설정. 기본값은 웹 makeDefaults()·roleDefaults()·tierDataDefaults()·lvDefaults()와 같아야 한다.

/// <summary>티어 하나의 상한·범위(웹 gear.tiers[i]). 확률은 %, 등급은 방탄 등급.</summary>
public sealed record TierCaps(int Min, int Max, double Pen, double Spare, int FMin, int FMax, int Side,
    double AMin, double AMax, double WMin, double WMax, int Mags, double LongScope, double HelmetAcc, int Meds, int Nades)
{
    public int SMin { get; init; } = 1;
    /// <summary>1.1.0: 귀중품·열쇠/카드 하나를 넣을 확률(%). 설정 판 110 전 저장본은 0(지금 결과).</summary>
    public double Valuables { get; init; }
    public double Keycard { get; init; }
}

/// <summary>봇 레벨 기준(웹 gear.lv). Pick: tier(내 티어마다 폭)·flat(단순 폭)·fixed(고정 구간).</summary>
public sealed record LvRules(string Pick, int Below, int Above, int FixMin, int FixMax,
    (int B, int A)[] Deltas, bool ScavSame, (int B, int A)[] ScavDeltas, double[][] Weights);

/// <summary>봇 종류 하나(웹 roles.&lt;id&gt;).</summary>
public sealed record RoleGear(bool On, string Mode, int Tier, int Offset, double FrontPlate, double SidePlate,
    double WDurMin, double WDurMax, double ADurMin, double ADurMax, bool Loot, double Poverty, double[]? Spread = null)
{
    /// <summary>2.0.7 제보(100%인데 판이 빔): 봇별 화면에서 직접 정한 판 확률이면 참 → 장비 프리셋이 티어 표에 넣은 판 확률보다 우선한다.
    /// 기본값과 다르거나 100%면 직접 정한 것으로 본다(화면에 100%로 보이면 언제나 100%). 티어 표의 판 확률은 화면에서 고칠 수 없다.</summary>
    public bool FrontSet { get; init; }
    public bool SideSet { get; init; }
    // 1.1.0 웹 봇별 장비 화면에만 있던 칸. 기본값 = SPT 결과(설정 판 110 전 저장본도 이 값으로 읽는다).
    /// <summary>앞판이 없으면 뒤판도 빼기(SPT SkipBackPlateIfFrontPlateMissing). SPT는 PMC만 켬.</summary>
    public bool SkipBack { get; init; }
    /// <summary>뒤판 등급을 앞판 이하로(SPT LimitPlateClassToFrontPlateClass). SPT는 PMC만 켬.</summary>
    public bool LimitClass { get; init; }
    /// <summary>1.1.5 이 봇의 장비 고르는 범위: global = 장비 티어 화면 설정(gear.tierRange) 따름, 아니면 exact·near·all.</summary>
    public string TierRange { get; init; } = "global";
    /// <summary>1.1.6 TierRange=down: 봇 티어에서 몇 단계 아래 장비까지 쓸지(2~6).</summary>
    public int TierDown { get; init; } = 2;
    /// <summary>1.1.6 Mode=range: 봇 티어를 이 범위(1~7, TierMin≤TierMax)에서 고르게 뽑는다.</summary>
    public int TierMin { get; init; } = 3;
    public int TierMax { get; init; } = 5;
    /// <summary>전리품에 열쇠·키카드를 허용(끄면 목록에서 뺌).</summary>
    public bool Keys { get; init; } = true;
    /// <summary>퀘스트 전용 템 허용(전역 퀘스트 템 금지가 꺼져 있을 때만 의미).</summary>
    public bool Quest { get; init; } = true;
    /// <summary>의료품·음식 남은 양 무작위(SPT 기본). 끄면 가득 찬 채로.</summary>
    public bool Meds { get; init; } = true;
    /// <summary>장비 티어를 한 번 더 굴려 높은 쪽을 쓸 확률(%).</summary>
    public double Reroll { get; init; }
    /// <summary>상탄: 이 확률로 탄창 위쪽 TopPct%를 더 좋은 탄으로.</summary>
    public bool TopOn { get; init; }
    public double TopChance { get; init; }
    public double TopPct { get; init; } = 30;
    /// <summary>1.1.9 무기 최대 내구도(검사 창의 빨간 값) 범위: 아이템 원래 최대치의 %. 100–100 = 예전처럼 깎지 않음(수리로 새것처럼). 무기 내구도(WDur)는 이 최대 기준 비율.</summary>
    public double WMaxMin { get; init; } = 100;
    public double WMaxMax { get; init; } = 100;
    /// <summary>2.0.0 #177 탄약만 최고 관통: 장비 적용과 상관없이(꺼져 있어도) 구경마다 가장 관통이 센 탄 하나만 쓴다. 장비·무기는 건드리지 않는다.</summary>
    public bool BestAmmo { get; init; }
}
// 1.0.6 Spread = 티어 분포(mode "spread"): T1~T7 비중 7칸. 합이 0이면 null(고정 티어로).

/// <summary>티어 편집기 "개수·확률" 표 한 칸(웹 tierData.&lt;키&gt;[티어]의 gen·chance·mods).</summary>
public sealed record GearTable(IReadOnlyDictionary<string, (int Min, int Max)> Gen,
    IReadOnlyDictionary<string, double> Chance, IReadOnlyDictionary<string, double> Mods)
{
    public IReadOnlyDictionary<string,IReadOnlyDictionary<string,double>> Pools { get; init; } = new Dictionary<string,IReadOnlyDictionary<string,double>>();
    public IReadOnlyDictionary<string,double> SlotChances { get; init; } = new Dictionary<string,double>();
    public IReadOnlyDictionary<string,double> PartChances { get; init; } = new Dictionary<string,double>();
    public IReadOnlyDictionary<string,IReadOnlyDictionary<int,double>> GenWeights { get; init; } = new Dictionary<string,IReadOnlyDictionary<int,double>>();
    /// <summary>목록 전용 표(가져온 프리셋): 무기·방어구 장비 칸에서 표에 없는 아이템은 쓰지 않는다(모드 아이템이 끼어들지 않게).</summary>
    public bool Only { get; init; }
}

/// <summary>블랙리스트 항목. Tiers는 1부터(화면 T1=1), null이면 모든 티어(1.2.0 #12).</summary>
public sealed record BlacklistEntry(string Id, IReadOnlyList<string> Bots, IReadOnlySet<int>? Tiers = null);

/// <summary>
/// 1.0.7 WTT PackNStrap 벨트(웹 gear.pns). PackNStrap이 깔렸을 때만 의미가 있다.
/// On: 봇에 벨트를 입힘. PmcOnly: PMC만. Unlootable: 봇 완장 칸 벨트를 못 줍게(서버 시작 때 적용).
/// 확률은 티어 표 chance.belt(티어마다).
/// </summary>
public sealed record BeltSettings(bool On = true, bool PmcOnly = true, bool Unlootable = true);

public sealed record GearSettings(
    bool Module, string TierMode, int FixedTier, int StartTier, LvRules Lv, IReadOnlyList<TierCaps> Tiers,
    IReadOnlyDictionary<string, RoleGear> Roles,
    bool ThermalsT7, bool NoQuest,
    bool ForceStock, bool ForceDust, bool ForceScope, bool ForceMuzzle, double NightNvg, double NightThermal,
    bool ModSubset, int ModWeapons, int ModAttachments, int ModEquipment, double ModMult, bool ModPmcOnly,
    IReadOnlyList<BlacklistEntry> Blacklist, double ScavPenCap, bool BlockQuest,
    IReadOnlyDictionary<string, GearTable[]> Tables)
{
    public IReadOnlyDictionary<string, int> ItemTier { get; init; } = new Dictionary<string, int>();
    /// <summary>1.1.7 #108: 낮 레이드 야투경 칸 확률. null = 게임 값(SPT 레벨별 값) 따름.</summary>
    public double? DayNvg { get; init; }
    /// <summary>1.1.7 #108: 레이드 중 밤·낮이 바뀌면 그 뒤 나오는 봇의 야투경이 그 시각 확률을 따른다.</summary>
    public bool FollowClock { get; init; } = true;
    public IReadOnlySet<string> ThermalAdd { get; init; } = new HashSet<string>();
    public IReadOnlySet<string> ThermalRemove { get; init; } = new HashSet<string>();
    public IReadOnlySet<string> DisabledSources { get; init; } = new HashSet<string>();
    /// <summary>
    /// 1.1.0(#69): 모드 아이템 탭(무기·장구류·부착물·기타)마다 따로 끈 모드. null = 옛 설정(mods.disabledBy 없음) → DisabledSources를 모든 탭에 쓴다.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlySet<string>>? DisabledBy { get; init; }
    public static readonly string[] ModTabs = ["weapons", "equipment", "attachments", "other"];
    /// <summary>아이템 분류 → 모드 아이템 탭(웹 MOD_TABS와 같은 규칙).</summary>
    public static string ModTab(string section) => section switch
    {
        "weapons" => "weapons",
        "armor" or "plates" => "equipment",
        "parts" => "attachments",
        _ => "other"
    };
    /// <summary>이 모드 아이템의 출처를 그 아이템 탭에서 껐는지.</summary>
    public bool ModDisabled(Gravity.Gear.ItemInfo info) => info.Mod && (DisabledBy is { } by
        ? by.TryGetValue(ModTab(info.Section), out var set) && set.Contains(info.Source)
        : DisabledSources.Contains(info.Source));
    /// <summary>1.0.9 모드 아이템 전체 스위치(mods.on). 기존 설정 파일에 값이 없으면 켜짐, 새 설치(ConfigModel.Default)는 꺼짐.</summary>
    public bool ModsOn { get; init; } = true;
    /// <summary>1.1.6 #106: 봇 원래 목록·봇별 표에 없는 모드 아이템을 아이템 티어대로 장비 칸에 끼워 넣는다(mods.autoFill, 기본 켬). 표의 그 칸에 모드 아이템을 직접 넣었으면 안 함.</summary>
    public bool ModAutoFill { get; init; } = true;
    /// <summary>1.2.2(#209): 모드 헬멧의 패치 칸(mod_patch_*, c11-tn-4 등)을 봇이 채울지(mods.helmetPatches, 기본 끔). 패치 아이템 자체 모습이 빨강·하양으로 보여 제보됨.</summary>
    public bool HelmetPatches { get; init; }
    /// <summary>1.0.5 의상 탭: 옷을 허용한 모드 출처. null = 한 번도 저장 안 함 → 봇 외형을 바꾸지 않음.</summary>
    public IReadOnlySet<string>? ClothingOn { get; init; }
    /// <summary>1.1.0(#73) 레이드마다 일부만: 기타 모드 아이템(의약품·수류탄·음식·전리품) 수와 모드 의상 수(음수 = 제한 없음).</summary>
    public int ModOther { get; init; } = 0;
    public int ModClothing { get; init; } = -1;
    /// <summary>부착물에도 가격 티어 적용(웹 weapons.partTiers, 기본 켬).</summary>
    public bool PartTiers { get; init; } = true;
    /// <summary>1.0.7 PackNStrap 벨트 설정.</summary>
    public BeltSettings Belts { get; init; } = new();
    /// <summary>1.1.0 상탄/하탄 분리: 여분 탄창·낱개·보안 컨테이너 탄은 티어 예비 탄 관통 상한(Spare) 안에서 따로 고른다.</summary>
    public bool SplitAmmo { get; init; }
    /// <summary>1.1.0 계절 외형: 끄면 SPT 크리스마스 봇 외형 바꾸기를 하지 않는다.</summary>
    public bool Seasonal { get; init; } = true;
    /// <summary>1.1.5 의상 레벨 티어(웹 gear.clothingLevel, 기본 켬): PMC 상의·하의를 래그맨 의상 요구 레벨이 속한 티어로 나눠, 봇 티어 이하 옷만 입힌다.</summary>
    public bool ClothingLevel { get; init; } = true;
    /// <summary>1.1.5 의상 고르는 범위(웹 gear.clothingRange): exact = 봇 티어 옷만, near = 한 티어 아래까지(기본), all = 아래 티어 전부.
    /// 어느 쪽이든 아래 티어 옷일수록 무게를 낮추고(장비와 같은 Factor), 래그맨 옷이 3벌도 안 되면 바로 아래 티어를 보탠다.</summary>
    public string ClothingRange { get; init; } = "near";
    /// <summary>1.1.5 업적·퀘스트로 푸는 모드 옷(레벨 1·값 거의 없음)을 몇 티어 옷으로 볼지(웹 gear.modClothUnlockTier, 1~7, 기본 4).</summary>
    public int ModClothUnlockTier { get; init; } = 4;
    /// <summary>1.1.5 레벨 1·값 거의 없는 모드 옷과 상인 판매 자료가 없는 모드 옷도 입힐지(웹 gear.modClothCheap, 기본 끔). 켜면 티어 없이 입는다.</summary>
    public bool ModClothCheap { get; init; }
    /// <summary>1.1.5 자동 티어 장비 후보 범위: exact = 봇 티어 아이템만, near = 봇 티어와 한 단계 아래, all = 봇 티어 이하 전부(낮을수록 적게, 1.1.4까지).
    /// 표에 사람이 직접 넣은 아이템(무게 지정)은 이 범위와 상관없이 그대로 쓴다.</summary>
    public string TierRange { get; init; } = "near";
    /// <summary>1.1.9 부착물 티어 보정(−3~+3, 기본 0): 직접 티어를 안 정한 부착물의 자동 티어를 이만큼 옮긴다. 음수면 낮은 티어 봇도 좋은 부착물.</summary>
    public int PartsShift { get; init; }
    /// <summary>2.0.2 봇 가방의 무작위 전리품(gear.bagLoot): auto = ORBIT이 있으면 PMC 가방을 비움, empty = 모두 비움, loot = 모두 넣음.</summary>
    public string BagLoot { get; init; } = "auto";
    /// <summary>2.0.4 #294 PMC 가방·주머니 물건에 "레이드에서 발견" 표시(gear.pmcLootFir, 기본 끔 = 게임 규칙 그대로).</summary>
    public bool PmcLootFir { get; init; }
    /// <summary>2.0.0 #176 모드 아이템 등급 물려받기(웹 gear.inheritTier, 기본 끔): 직접 티어가 없는 모드 방어구가 방호 수치(등급·내구도·재질·무게·칸)가 같은 바닐라 아이템의 자동 티어를 쓴다.</summary>
    public bool InheritTier { get; init; }
    /// <summary>AppleTree를 쓰는지(addons.appletree, 기본 꺼짐). 이 칸이 없는 저장본은 세트가 들어 있을 때만 켜진 것으로 본다.</summary>
    public bool AppleTreeOn { get; init; }
    /// <summary>AppleTree 세트(설정·장비 프리셋의 appletree 칸). 꺼져 있거나 세트가 없으면 지금 Gravity와 같음.</summary>
    public Gravity.Gear.LoadoutConfig Loadouts { get; init; } = Gravity.Gear.LoadoutConfig.Off;
    /// <summary>1.1.0 무기 화면의 낱개 탄약·대용량 탄창·부품 개수·밤 손전등·맵별 무기 성향.</summary>
    public Gravity.Gear.WeaponExtras Weapons { get; init; } = new();
    public RoleGear RoleFor(string id) => Roles.TryGetValue(id, out var r) ? r : GearDefaults.Role(id);

    /// <summary>봇의 표: 그 봇 전용 표가 켜져 있으면 그것, 아니면 묶음 표, 없으면 기본식.</summary>
    public GearTable TableFor(string roleId, int tier)
    {
        if (Tables.TryGetValue(roleId, out var own) && tier < own.Length) return own[tier];
        var g = GearDefaults.GroupOf(roleId);
        return Tables.TryGetValue(g, out var gt) && tier < gt.Length ? gt[tier] : GearDefaults.Table(g, tier);
    }
}

public static class GearDefaults
{
    public static readonly string[] Groups = ["pmc", "scavs", "boss", "goons", "follower", "cultists", "special", "faction"];

    public static string GroupOf(string roleId) => roleId switch
    {
        "usec" or "bear" => "pmc",
        "scav" or "marksman" or "pscav" => "scavs",
        "boss_knight" or "boss_bigpipe" or "boss_birdeye" => "goons", // 1.1.6 #106
        "f_zryachiy" => "cultists",
        _ when roleId.StartsWith("cult_") => "cultists",
        _ when roleId.StartsWith("boss_") => "boss",
        _ when roleId.StartsWith("f_") => "follower",
        "ruaf" or "untar" or "blackdiv" or "wedge" => "faction",
        _ => "special"
    };

    public static RoleGear Role(string id)
    {
        bool pmc = id is "usec" or "bear", boss = id.StartsWith("boss_"), fol = id.StartsWith("f_"),
            fac = id is "ruaf" or "untar" or "blackdiv" or "wedge";
        int tier = boss ? 6 : fol ? 5 : fac ? 5 : id is "scav" or "marksman" ? 2 : id == "pscav" ? 3 : 4;
        return new RoleGear(pmc, pmc ? "follow" : "fixed", tier, 0,
            pmc ? 100 : boss ? 100 : fol ? 85 : 40, pmc ? 35 : boss ? 60 : fol ? 30 : 10,
            pmc ? 75 : 60, 100, pmc ? 70 : 50, 100, true, pmc ? 5 : 0);
    }

    /// <summary>1.1.0 티어별 귀중품·열쇠/카드 확률 기본값(웹 tiers 표의 마지막 두 칸).</summary>
    internal static readonly (double Val, double Key)[] TierExtra = [(5, 0), (8, 1), (12, 2), (16, 4), (20, 6), (25, 8), (30, 12)];

    private static readonly int[][] TierRows =
    [
        [1, 10, 20, 15, 2, 3, 2, 60, 85, 2, 20, 1, 1], [11, 20, 28, 22, 3, 3, 2, 65, 90, 3, 30, 2, 1],
        [21, 30, 35, 28, 3, 4, 3, 70, 95, 3, 40, 2, 2], [31, 40, 42, 35, 4, 5, 3, 75, 100, 4, 50, 3, 2],
        [41, 50, 50, 42, 4, 5, 4, 80, 100, 4, 60, 3, 3], [51, 65, 58, 50, 5, 6, 4, 85, 100, 5, 70, 4, 3],
        [66, 100, 65, 58, 5, 6, 5, 90, 100, 5, 80, 4, 4]
    ];

    public static TierCaps Tier(int i)
    {
        var t = TierRows[i];
        return new TierCaps(t[0], t[1], t[2], t[3], t[4], t[5], t[6], t[7], t[8], t[7] - 5, t[8], t[9], t[10], Math.Min(90, t[10] + 10), t[11], t[12]);
    }

    public static double[][] MixWeights(double n1, double n2) =>
        Enumerable.Range(0, 7).Select(i => Enumerable.Range(0, 7).Select(j => Math.Abs(i - j) switch { 0 => 100.0, 1 => n1, 2 => n2, _ => 0.0 }).ToArray()).ToArray();

    public static LvRules Lv() => new("tier", 10, 5, 15, 45,
        [(8, 4), (10, 5), (12, 6), (15, 8), (20, 10), (25, 12), (30, 15)], false,
        new[] { 10, 12, 15, 18, 20, 25, 30 }.Select(b => (b, 0)).ToArray(), MixWeights(35, 10));

    // 웹 GEN·CHSLOTS·MODCH: [티어1 값, 티어7 값]. GEN은 [최소, 최대] 쌍.
    public static readonly (string Key, int LoMin, int LoMax, int HiMin, int HiMax)[] Gen =
    [
        ("magazines", 1, 3, 3, 5), ("meds", 0, 1, 2, 4), ("stims", 0, 0, 1, 2), ("grenades", 0, 1, 2, 4), ("food", 0, 1, 1, 2),
        ("drink", 0, 1, 1, 2), ("backpackLoot", 0, 3, 4, 10), ("pocketLoot", 0, 2, 1, 4), ("vestLoot", 0, 2, 2, 5)
    ];
    public static readonly (string Key, double Lo, double Hi)[] Chance =
    [
        ("headwear", 50, 95), ("earpiece", 15, 85), ("faceCover", 30, 70), ("armorVest", 40, 95),
        ("armouredRig", 10, 60), ("backpack", 40, 90), ("holster", 20, 60), ("eyewear", 20, 60),
        // 1.0.7 PackNStrap 벨트를 찰 확률(PackNStrap이 없으면 쓰지 않음).
        ("belt", 30, 80)
    ];
    /// <summary>1.0.5: PMC 묶음만 T1 하한을 SPT 원본 usec/bear 수준으로(방탄복 75·헤드셋 50). T7 값은 Chance 그대로.</summary>
    public static readonly IReadOnlyDictionary<string, double> PmcChanceLo = new Dictionary<string, double> { ["armorVest"] = 75, ["earpiece"] = 50 };

    /// <summary>1.0.4까지의 PMC 기본값(gear.chanceVer &lt; 2로 저장된 설정에서 "손대지 않은 옛 기본"을 알아보는 데만 쓴다).</summary>
    public static double LegacyChance(string key, int tier0)
    {
        var c = Chance.First(x => x.Key == key);
        return Lerp(c.Lo, c.Hi, Eff("pmc", tier0));
    }

    public static readonly (string Key, double Lo, double Hi)[] ModChance =
    [
        ("scope", 40, 95), ("muzzle", 20, 80), ("tactical", 10, 70), ("foregrip", 20, 75), ("stock", 70, 100), ("mount", 30, 90)
    ];

    /// <summary>묶음의 티어 → 표에 쓰는 실효 티어(1~7). 스캐브는 두 단계 아래, 보스는 한 단계 위.</summary>
    public static int Eff(string group, int tier0) => group switch
    {
        "scavs" => Math.Max(1, tier0 + 1 - 2),
        "boss" or "goons" => Math.Min(7, tier0 + 1 + 1),
        _ => tier0 + 1
    };

    private static double Lerp(double a, double z, int eff) => Math.Round(a + (z - a) * (eff - 1) / 6.0, MidpointRounding.AwayFromZero);

    public static GearTable Table(string group, int tier0)
    {
        var eff = Eff(group, tier0);
        return new GearTable(
            Gen.ToDictionary(g => g.Key, g => ((int)Lerp(g.LoMin, g.HiMin, eff), (int)Lerp(g.LoMax, g.HiMax, eff))),
            Chance.ToDictionary(c => c.Key, c => Lerp(group == "pmc" && PmcChanceLo.TryGetValue(c.Key, out var lo) ? lo : c.Lo, c.Hi, eff)),
            ModChance.ToDictionary(c => c.Key, c => Lerp(c.Lo, c.Hi, eff)));
    }
}

public static partial class ConfigModel
{
    /// <summary>블랙리스트 tiers에 받는 가장 큰 수(장비 티어는 늘 7개).</summary>
    private const int BlTierMax = 7;

    private static readonly string[] BaseGearRoles =
    [
        "usec", "bear", "scav", "marksman", "pscav",
        "boss_reshala", "boss_shturman", "boss_tagilla", "boss_glukhar", "boss_sanitar", "boss_killa", "boss_kaban",
        "boss_kollontay", "boss_zryachiy", "boss_partisan", "boss_knight", "boss_bigpipe", "boss_birdeye",
        "f_reshala", "f_glukhar", "f_sanitar", "f_shturman", "f_kaban", "f_kollontay", "f_zryachiy",
        "cult_priest", "cult_warrior", "cult_predvestnik", "cult_prizrak", "cult_oni", "raider", "rogue", "bloodhound", "ruaf", "untar", "blackdiv", "wedge"
    ];
    private static readonly string[] SeasonGearRoles = [.. BaseGearRoles, .. SeasonBackport.GearIds];
    public static string[] GearRoleIds => SeasonBackport.Installed ? SeasonGearRoles : BaseGearRoles;

    /// <summary>roles.&lt;id&gt;.spread.t1..t7(0~100). 칸이 없거나 합이 0이면 null.</summary>
    private static double[]? ReadSpread(Reader r, string p)
    {
        if (r.Node(p + "spread") is not JsonObject) return null;
        var w = new double[7];
        for (var i = 0; i < 7; i++) w[i] = r.Num($"{p}spread.t{i + 1}", 0, 0, 100);
        return w.Sum() > 0 ? w : null;
    }

    internal static GearSettings ParseGear(Reader r)
    {
        const string g = "gear.";
        // 1.1.0: 이 판 전에 저장된 설정에는 그때 화면 기본값(서버가 안 읽던 칸)이 들어 있다 → 새로 구현한 칸은 지금 결과 값으로 읽는다.
        bool v110 = r.Num("settingsVer", 0, 0, 999) >= 110;
        var tiers = new List<TierCaps>();
        for (int i = 0; i < 7; i++)
        {
            var d = GearDefaults.Tier(i);
            var p = $"{g}tiers.{i}.";
            int fMin = (int)r.Num(p + "fMin", d.FMin, 1, 6);
            int sMin = (int)r.Num(p + "sMin", 1, 1, 6);
            double aMin = r.Num(p + "aMin", d.AMin, 1, 100), wMin = r.Num(p + "wMin", d.WMin, 1, 100);
            int lvMin = (int)r.Num(p + "min", d.Min, 1, 100);
            tiers.Add(new TierCaps(lvMin, (int)Math.Max(lvMin, r.Num(p + "max", d.Max, 1, 100)),
                r.Num(p + "pen", d.Pen, 1, 100), r.Num(p + "spare", d.Spare, 1, 100),
                fMin, (int)Math.Max(fMin, r.Num(p + "fMax", d.FMax, 1, 6)), (int)Math.Max(sMin, r.Num(p + "side", d.Side, 1, 6)),
                aMin, Math.Max(aMin, r.Num(p + "aMax", d.AMax, 1, 100)), wMin, Math.Max(wMin, r.Num(p + "wMax", d.WMax, 1, 100)),
                (int)r.Num(p + "mags", d.Mags, 0, 10), r.Num(p + "longScope", d.LongScope, 0, 100),
                r.Num(p + "helmetAcc", d.HelmetAcc, 0, 100), (int)r.Num(p + "meds", d.Meds, 0, 10), (int)r.Num(p + "nades", d.Nades, 0, 10))
            { SMin = sMin, Valuables = v110 ? r.Num(p + "valuables", GearDefaults.TierExtra[i].Val, 0, 100) : 0, Keycard = v110 ? r.Num(p + "keycard", GearDefaults.TierExtra[i].Key, 0, 100) : 0 });
        }

        var ld = GearDefaults.Lv();
        (int, int)[] Deltas(string p, (int B, int A)[] def) =>
            def.Select((x, i) => ((int)r.Num($"{p}.{i}.b", x.B, 0, 100), (int)r.Num($"{p}.{i}.a", x.A, -30, 100))).ToArray();
        var weights = ld.Weights.Select((row, i) => row.Select((w, j) => r.Num($"{g}lv.weights.{i}.{j}", w, 0, 1000)).ToArray()).ToArray();
        var fixMin = (int)r.Num(g + "lv.fixMin", ld.FixMin, 1, 100);
        var lv = new LvRules(r.Str(g + "lv.pick", "tier", "tier", "flat", "fixed"),
            (int)r.Num(g + "lv.below", ld.Below, 0, 100), (int)r.Num(g + "lv.above", ld.Above, -30, 100),
            fixMin, (int)Math.Max(fixMin, r.Num(g + "lv.fixMax", ld.FixMax, 1, 100)),
            Deltas(g + "lv.deltas", ld.Deltas), r.Bool(g + "lv.scavSame", false), Deltas(g + "lv.scavDeltas", ld.ScavDeltas), weights);

        // 1.0.5: chanceVer < 2(1.0.4 이하 웹이 저장)면 손대지 않은 옛 PMC 기본값(방탄복·헤드셋 표, 앞뒤판 90)을 새 기본으로 읽는다.
        bool legacyChance = r.Num(g + "chanceVer", 0, 0, 99) < 2;
        var roles = new Dictionary<string, RoleGear>();
        foreach (var id in GearRoleIds)
        {
            var d = GearDefaults.Role(id);
            var p = $"roles.{id}.";
            double wd = r.Num(p + "wDurMin", d.WDurMin, 1, 100), ad = r.Num(p + "aDurMin", d.ADurMin, 1, 100);
            double front = r.Num(p + "frontPlate", d.FrontPlate, 0, 100), side = r.Num(p + "sidePlate", d.SidePlate, 0, 100);
            if (legacyChance && d.On && front == 90) front = d.FrontPlate;
            roles[id] = new RoleGear(r.Bool(p + "on", d.On), r.Str(p + "mode", d.Mode, "follow", "fixed", "offset", "spread", "range"),
                (int)r.Num(p + "tier", d.Tier, 1, 7), (int)r.Num(p + "offset", 0, -3, 3),
                front, side,
                wd, Math.Max(wd, r.Num(p + "wDurMax", d.WDurMax, 1, 100)), ad, Math.Max(ad, r.Num(p + "aDurMax", d.ADurMax, 1, 100)),
                r.Bool(p + "loot", true), r.Num(p + "poverty", d.Poverty, 0, 100), ReadSpread(r, p))
            {
                FrontSet = front >= 100 || front != d.FrontPlate, SideSet = side >= 100 || side != d.SidePlate,
                SkipBack = v110 ? r.Bool(p + "skipBack", true) : d.On, LimitClass = v110 ? r.Bool(p + "limitClass", true) : d.On,
                Keys = !v110 || r.Bool(p + "keys", id == "scav"), Quest = !v110 || r.Bool(p + "quest", d.On),
                Meds = r.Bool(p + "meds", true), BestAmmo = r.Bool(p + "bestAmmo", false), Reroll = v110 ? r.Num(p + "reroll", d.On ? 20 : 0, 0, 100) : 0,
                TopOn = v110 && r.Bool(p + "topload.on", d.On || id.StartsWith("boss_") || id.StartsWith("f_")),
                WMaxMin = r.Num(p + "wMaxMin", 100, 1, 100),
                WMaxMax = Math.Max(r.Num(p + "wMaxMin", 100, 1, 100), r.Num(p + "wMaxMax", 100, 1, 100)),
                TopChance = r.Num(p + "topload.chance", d.On ? 40 : 30, 0, 100), TopPct = r.Num(p + "topload.pct", 30, 1, 100),
                TierRange = r.Str(p + "tierRange", "global", "global", "exact", "near", "all", "down"),
                TierDown = (int)r.Num(p + "tierDown", 2, 2, 6),
                TierMin = Math.Min((int)r.Num(p + "tierMin", 3, 1, 7), (int)r.Num(p + "tierMax", 5, 1, 7)),
                TierMax = Math.Max((int)r.Num(p + "tierMin", 3, 1, 7), (int)r.Num(p + "tierMax", 5, 1, 7))
            };
        }

        // 티어 편집기 개수·확률 표: 묶음 표는 늘, 봇 전용 표는 tierOwn.<봇>이 켜졌을 때만.
        var tables = new Dictionary<string, GearTable[]>();
        var keys = GearDefaults.Groups.Concat(GearRoleIds.Where(id => r.Bool("tierOwn." + id, false)));
        foreach (var key in keys)
        {
            if (r.Node("tierData." + key) is not JsonArray) continue;
            var group = GearDefaults.GroupOf(key) is var gg && GearDefaults.Groups.Contains(key) ? key : gg;
            tables[key] = Enumerable.Range(0, 7).Select(t =>
            {
                var d = GearDefaults.Table(group, t);
                var p = $"tierData.{key}.{t}.";
                var gen = d.Gen.ToDictionary(kv => kv.Key, kv =>
                {
                    var mn = (int)r.Num($"{p}gen.{kv.Key}.min", kv.Value.Min, 0, 30);
                    return (mn, (int)Math.Max(mn, r.Num($"{p}gen.{kv.Key}.max", kv.Value.Max, 0, 30)));
                });
                return new GearTable(gen,
                    d.Chance.ToDictionary(kv => kv.Key, kv => r.Num($"{p}chance.{kv.Key}", kv.Value, 0, 100) is var v && legacyChance && key == "pmc"
                        && GearDefaults.PmcChanceLo.ContainsKey(kv.Key) && v == GearDefaults.LegacyChance(kv.Key, t) ? kv.Value : v),
                    d.Mods.ToDictionary(kv => kv.Key, kv => r.Num($"{p}mods.{kv.Key}", kv.Value, 0, 100)))
                    { Pools = r.Num("gear.poolVer", 0, 0, 99) >= 2 ? Gravity.Gear.GearPools.Read(r, p) : new Dictionary<string, IReadOnlyDictionary<string, double>>(), SlotChances = Gravity.Gear.GearPools.Chances(r,p+"slotChances"),
                      PartChances = Gravity.Gear.GearPools.Chances(r,p+"partChances"), GenWeights = Gravity.Gear.GearPools.Generation(r,p+"genWeights"), Only = r.Num("gear.poolVer", 0, 0, 99) >= 2 && r.Bool(p + "only", false) };
            }).ToArray();
        }

        var bl = new List<BlacklistEntry>();
        // 칸이 아예 없으면 웹 기본 목록(스캐브 M995, 모두 T-7 열화상 고글·랩 (연구소) 빨간 카드). 사용자가 비운 배열은 그대로 둔다.
        if (r.Node("blacklist.entries") is null)
            bl.AddRange([new("59e690b686f7746c9f75e848", ["scavs"]), new("5c110624d174af029e69734c", ["all"]), new("5c1d0efb86f7744baf2e7b7b", ["all"])]);
        else if (r.Node("blacklist.entries") is JsonArray ea)
            for (int i = 0; i < ea.Count; i++)
            {
                if (r.Node($"blacklist.entries.{i}.id") is not JsonValue iv || iv.GetValueKind() != JsonValueKind.String) continue;
                var id = iv.GetValue<string>();
                if (id.Length != 24 || !id.All(char.IsAsciiHexDigit)) continue; // 웹 예시 아이템(가짜 id)은 건너뜀
                var bots = r.Node($"blacklist.entries.{i}.bots") is JsonArray ba
                    ? ba.OfType<JsonValue>().Where(v => v.GetValueKind() == JsonValueKind.String).Select(v => v.GetValue<string>()).ToList()
                    : ["all"];
                HashSet<int>? blTiers = null;
                if (r.Node($"blacklist.entries.{i}.tiers") is JsonArray ta)
                {
                    blTiers = [];
                    foreach (var v in ta.OfType<JsonValue>())
                        if (v.GetValueKind() == JsonValueKind.Number && v.TryGetValue<double>(out var d) && d == Math.Floor(d) && d >= 1 && d <= BlTierMax) blTiers.Add((int)d);
                    if (blTiers.Count == 0) blTiers = null; // 쓸 수 있는 수가 없으면 모든 티어
                }
                bl.Add(new BlacklistEntry(id.ToLowerInvariant(), bots.Count > 0 ? bots : ["all"], blTiers));
            }

        var itemTier = new Dictionary<string, int>();
        if (r.Node(g + "itemTier") is JsonObject manual)
            foreach (var (id, v) in manual)
                if (id.Length == 24 && id.All(char.IsAsciiHexDigit) && v is JsonValue jv && jv.TryGetValue<int>(out var tier) && tier is >= 1 and <= 7)
                    itemTier[id.ToLowerInvariant()] = tier;
        HashSet<string> Ids(string path) => r.StringList(path).Where(id => id.Length == 24 && id.All(char.IsAsciiHexDigit))
            .Select(id => id.ToLowerInvariant()).ToHashSet();
        int fixedTier = (int)r.Num(g + "fixedTier", 4, 1, 7);
        return new GearSettings(r.Bool("modules.gear", true), r.Str(g + "tierMode", "level", "level", "mixed", "fixed"),
            fixedTier, (int)r.Num(g + "startTier", 1, 1, 7), lv, tiers, roles,
            r.Bool(g + "thermalsT7", true), r.Bool(g + "noQuest", true),
            r.Bool("weapons.stock", true), r.Bool("weapons.dust", true), r.Bool("weapons.scope", true), r.Bool("weapons.muzzle.force", false),
            r.Num("weapons.night.nvg", 60, 0, 100), r.Num("weapons.night.thermal", 8, 0, 100),
            r.Bool("mods.subset", true), (int)r.Num("mods.weapons", 30, 0, 1000), (int)r.Num("mods.attachments", 150, 0, 5000),
            (int)r.Num("mods.equipment", 30, 0, 1000), r.Num("mods.mult", 100, 0, 200), r.Bool("mods.pmcOnly", true),
            bl, r.Num("blacklist.scavPenCap", 40, 1, 100), r.Bool("blacklist.blockQuest", true), tables)
        { ItemTier = itemTier, DayNvg = r.Node("weapons.day.nvg") is System.Text.Json.Nodes.JsonValue && (r.Node("weapons.day.on") is not System.Text.Json.Nodes.JsonValue || r.Bool("weapons.day.on", false)) ? r.Num("weapons.day.nvg", 0, 0, 100) : null, FollowClock = r.Bool("weapons.night.followClock", true), ThermalAdd = Ids(g + "thermalAdd"), ThermalRemove = Ids(g + "thermalRemove"), DisabledSources = r.StringList("mods.disabledSources").ToHashSet(StringComparer.Ordinal),
            DisabledBy = r.Node("mods.disabledBy") is JsonObject ? GearSettings.ModTabs.ToDictionary(t => t, t => (IReadOnlySet<string>)r.StringList("mods.disabledBy." + t).ToHashSet(StringComparer.Ordinal)) : null, ModsOn = r.Bool("mods.on", true), ModAutoFill = r.Bool("mods.autoFill", true), HelmetPatches = r.Bool("mods.helmetPatches", false),
            ModOther = (int)r.Num("mods.other", 0, 0, 1000), ModClothing = (int)r.Num("mods.clothingCount", -1, -1, 500),
            ClothingOn = r.Node("mods.clothingOn") is System.Text.Json.Nodes.JsonArray ? r.StringList("mods.clothingOn").ToHashSet(StringComparer.Ordinal) : null, PartTiers = r.Bool("weapons.partTiers", true),
            Belts = new BeltSettings(r.Bool(g + "pns.on", true), r.Bool(g + "pns.pmcOnly", true), r.Bool(g + "pns.unlootable", true)),
            Weapons = Gravity.Gear.WeaponExtras.Read(r), SplitAmmo = v110 && r.Bool(g + "splitAmmo", true), Seasonal = r.Bool(g + "seasonal", true), ClothingLevel = r.Bool(g + "clothingLevel", true), ClothingRange = r.Str(g + "clothingRange", "near", "exact", "near", "all"), ModClothUnlockTier = (int)r.Num(g + "modClothUnlockTier", 4, 1, 7), ModClothCheap = r.Bool(g + "modClothCheap", false),
            TierRange = r.Str(g + "tierRange", "near", "exact", "near", "all"), PartsShift = (int)Math.Round(r.Num(g + "partsShift", 0, -3, 3)), BagLoot = r.Str(g + "bagLoot", "auto", "auto", "empty", "loot"), PmcLootFir = r.Bool(g + "pmcLootFir", false), InheritTier = r.Bool(g + "inheritTier", false),
            AppleTreeOn = AppleTreeFlag(r), Loadouts = AppleTreeFlag(r) ? Gravity.Gear.LoadoutConfig.Parse(r.Node("appletree"), r.Clamped) : Gravity.Gear.LoadoutConfig.Off };
    }

    private static bool AppleTreeFlag(ConfigModel.Reader r) =>
        r.Bool("addons.appletree", r.Node("appletree.sets") is JsonArray { Count: > 0 });
}
