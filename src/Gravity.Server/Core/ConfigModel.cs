using System.Text.Json;
using System.Text.Json.Nodes;

namespace Gravity.Core;

// 서버가 실제로 쓰는 설정(범위 A). 웹 state 중 이 칸들만 읽고, 나머지는 저장소가 원문 그대로 보존한다.
// 기본값은 웹 목업 makeDefaults()와 같아야 한다(미리보기와 실제가 같은 숫자를 내도록).

public sealed record HardStop(string Mode, double PmcPct, double ScavPct, double BeforeEndMin);
public sealed record Intensity(double Early, double Mid, double Late);
public sealed record GroupCapRule(int Size, string Cmp, int Count);
public sealed record GroupCap(bool On, string Scope, string Over, IReadOnlyList<GroupCapRule> Rules);
public sealed record ScavSettings(
    bool SeparateStart, double DelayMin, double ActiveMin, double ActiveMax, double QuietMin, double QuietMax,
    double Refill, int Pending, int SoftCap, int PerPlayer, double PscavChance, bool StartMarksman, double PlayerScavRemain = 60,
    bool StartOn = true, double StartPct = 20,
    string StartMode = "pct", int StartMin = 3, int StartMax = 6,
    string RemainMode = "pct", int RemainMin = 2, int RemainMax = 4, double[]? Curve = null,
    double LeanWave = 0, double LeanBots = 0);
// 1.0.8: LeanWave·LeanBots = 스캐브 웨이브 몰림·인원 몰림(-100 앞 ~ 100 뒤, 0 = 1.0.7과 같음). PMC 칸(spawn.dist.wave·bots)과 같은 방향.
// 클라는 보충 빈도·살아 있는 스캐브 상한에, 서버(클라 없을 때)는 웨이브 시각·인원에 쓴다. 목록·시작만 방식에는 쓰지 않는다.
// 1.0.6: Curve = 레이드 초반·중반·후반 스캐브 강도 배수(null = 1.0.5와 같음). 클라는 살아 있는 스캐브 상한·보충 속도에,
// 서버(클라 없을 때)는 레이드 중 웨이브 인원에 곱한다. 시작 스캐브에는 곱하지 않는다.
// 1.0.2: StartMode "count"면 시작 스캐브를 StartMin~Max 사이에서 판마다 굴린다("pct"는 바닐라 스캐브 수 × StartPct).
// RemainMode "count"면 스캐브 레이드 때 PMC 무리를 RemainMin~Max개 남긴다("pct"는 PlayerScavRemain %, 1.0.9 "time"은 남은 레이드 시간 비율).

public sealed record ProtectSettings(bool On, double Sec, double Radius);
public sealed record SpacingSettings(double Player, double Bots);

public sealed record SpawnSettings(
    double StartPmcPct, double FirstDelaySec, double IntervalMin, double RandomPct, double MinGapSec,
    double DistWave, double DistBots, bool Smooth, int WaveMin, int WaveMax, HardStop HardStop,
    bool IgnoreCapStart, bool IgnoreCapWaves, Intensity Intensity, double UsecPct,
    double[] Squad, GroupCap GroupCap, double[] Diff, ScavSettings Scav,
    ProtectSettings Protect, SpacingSettings Spacing, string Placement, double HotspotShare, bool HotspotBoost, bool AllowPmcLabyrinth, bool AllowScavLab,
    CapTable? Caps = null, string StartMode = "pct", int StartPmcMin = 8, int StartPmcMax = 12, bool StartPlayerOnly = false,
    string WavePoints = "pmc", int TotalCap = 0)
{
    // 1.1.0 시작 분대(spawn.startGroup.*): 시작 PMC가 분대(2명 이상)로 나올 확률·최대 인원·최대 분대 수(0 = 제한 없음).
    // 100·5·0이면 1.0.9와 같다(분대 크기 비율 그대로). 설정 판 110 전 저장본은 이 값으로 읽는다.
    public double StartGroupChance { get; init; } = 100;
    /// <summary>1.3.0 봇이 죽은 뒤 그 자리를 비워 두는 시간(초, spawn.killHold). 0이면 1.2.x처럼 바로 다시 채운다.</summary>
    public double KillHoldSec { get; init; } = 45;
    public int StartGroupMaxSize { get; init; } = 5;
    public int StartGroupMaxCount { get; init; }
    // 2.0.0(#184) 시작 PMC 분대 비율(spawn.startSquad.s1~s5, own이 켜졌을 때): 시작 PMC는 분대 크기를 이 비율로 한 번만 굴린다.
    // own이 꺼져 있으면 옛 '시작 분대 확률'을 결과가 같은 비율로 바꿔 쓰고(StartFromChance), 확률 100이면 null = 분대 크기 비율 그대로.
    public double[]? StartSquad { get; init; }
    // 1.1.0 보충 상한(spawn.maxRespawn.*): 시작 봇 뒤 Gravity가 레이드 중 다시 넣는 PMC·스캐브 최대 인원(0 = 제한 없음).
    public int MaxRespawnPmc { get; init; }
    public int MaxRespawnScav { get; init; }
    // 1.1.4(PR #5) 대원마다 난이도(spawn.diffPerMember, 모든 맵 공통): 켜면 분대장은 분대 난이도, 대원은 난이도 비율에서 따로 뽑는다. 꺼짐 = 분대 전체가 같은 난이도.
    public bool DiffPerMember { get; init; }
    /// <summary>2.0.2 PMC 난이도 정하는 방법(spawn.diffMode): same = 모두 같게(Diff), tier = 봇 장비 티어별(DiffTiers), level = 내 레벨별(DiffLevels).</summary>
    public string DiffMode { get; init; } = "same";
    /// <summary>티어 1~7마다 쉬움·보통·어려움·불가능 비율. 레벨 구간은 여기 두지 않는다(장비 티어의 구간을 그대로 따라감).</summary>
    public double[][] DiffTiers { get; init; } = Gravity.Spawn.SpawnDiff.Recommended;
    /// <summary>내 레벨 구간마다의 비율. 비어 있으면 장비 티어 구간 7줄 + 추천값.</summary>
    public IReadOnlyList<Gravity.Spawn.DiffLevelRow> DiffLevels { get; init; } = [];

    // 1.0.8 TotalCap(INBOX #61): 레이드 전체에서 활성화되는 봇 누적 수 상한(0 = 끔). 닿으면 Gravity가 내는 스폰만 멈춘다.
    // 보스·트리거·이벤트·다른 모드 봇은 세기만 하고 막지 않으며, 이미 생성 중인 분대의 대원도 막지 않는다. 사람은 세지 않는다.
    // 1.0.8 WavePoints(INBOX #60): "pmc" = 1.0.7과 같음(PMC 구역의 PMC·플레이어 지점, 플레이어 시작 지점 먼저),
    // "spread" = 웨이브 분대(시작 분대·근처 보충 제외)를 맵의 모든 봇 구역(저격 구역 제외)에 고르게, 플레이어 시작 지점 우선 없이.
    // "player" = 웨이브 분대를 플레이어 시작 지점에서만(봇 PMC 지점으로 안 넘어가고 자리가 날 때까지 기다림, 플레이어 지점이 없는 맵은 "pmc"와 같음).
    // 1.0.1: StartMode "count"면 시작 PMC를 StartPmcMin~Max 사이에서 판마다 굴린다(맵별 덮어쓰기 가능, "pct"는 예전처럼 바닐라 PMC 수 × 비율).
    // StartPlayerOnly: 시작 분대는 플레이어 시작 지점 먼저(고른 구역에서 못 고르면 같은 구역의 봇 PMC 지점, 공장 같은 작은 맵은 그중 가장 먼 지점).
    public CapTable CapsOrDefault => Caps ?? CapTable.Default;
}

/// <summary>상한 표의 한 줄(보스·특수·팩션·이벤트). Mode: separate·vanilla·respect(Gravity.Shared.CapKinds), Max 0 = 제한 없음.</summary>
public sealed record CapKindSettings(string Mode, int Max);

/// <summary>종류별 상한 표(1.0, 사용자 11-10). "limits" 카드라 맵별로도 정할 수 있다.</summary>
public sealed record CapTable(int PmcReserve, int PmcGroups, IReadOnlyDictionary<string, CapKindSettings> Kinds)
{
    public static readonly CapTable Default = new(0, 0, Gravity.Shared.CapKinds.Table.ToDictionary(k => k, _ => new CapKindSettings(Gravity.Shared.CapKinds.Separate, 0)));

    public CapKindSettings For(string kind) => Kinds.TryGetValue(kind, out var k) ? k : new CapKindSettings(Gravity.Shared.CapKinds.Separate, 0);
}

/// <summary>근처 보충(0.2 클라). 값은 웹 단위 그대로(초·m·%).</summary>
public sealed record NearSettings(
    bool On, double FirstDelay, double Interval, double MinDist, double MaxDist, double Spacing,
    int WaveMin, int WaveMax, double SlotChance, double PmcChance, int Attempts, bool Sight, bool StopAtCap,
    bool GroupScavOff, double GroupChance, int GroupMin, int GroupMax,
    bool CustomOn, string CustomT1, int CustomCap1, string CustomT2, int CustomCap2, double CustomRatio2, bool UseDefault = true)
{
    // 1.1.0: Sight = 웹 '시야 안에도 스폰 허용'(켜면 허용). SightPriority = 허용했을 때 시야 검사를 건너뛸 확률 %.
    public double SightPriority { get; init; } = 70;
    /// <summary>한 차례 자리 사이 간격(초). 0 = 한꺼번에(1.0.9). 판 110 전 저장본은 0.</summary>
    public double BotDelay { get; init; }
    /// <summary>직접 고른 종류의 난이도(easy·normal·hard·impossible·random).</summary>
    public string CustomDiff { get; init; } = "normal";
}

/// <summary>
/// 2.0.0(#166) 이벤트 봇 시각·구역(관리 페이지 타임라인의 이벤트 보기). 확률은 따로(기존 칸).
/// To 0 = 원래 시각, Curve = 시각 창 초반·중반·후반 비중(null = 고르게), Zones에 그 맵이 없으면 원래 구역.
/// </summary>
public sealed record EventBotTime(double From = 0, double To = 0, double[]? Curve = null, IReadOnlyDictionary<string, string[]>? Zones = null)
{
    public static readonly EventBotTime None = new();
    /// <summary>2.0.0(#167) 맵 동시 상한: table(상한 표대로, 좀비판은 게임 값)·ignore(무시하고 나옴)·respect(자리가 날 때까지 기다림).</summary>
    public string Cap { get; init; } = "table";
}

/// <summary>시즌 이벤트(0.3). Mode: auto(날짜)·on(항상)·off. 확률은 %.</summary>
public sealed record EventSettings(
    string Owner, bool Detect,
    string Halloween, double NightCult, bool Summon, bool HalloweenGear,
    string Christmas, double Santa, bool Gifts, bool Snow, bool ChristmasGear,
    string NewYears, string AprilFools)
{
    /// <summary>1.1.0 새해 '은신처 장식 · 춤추는 트리'(events.newyears.fireworks). 끄면 새해에 은신처 장식·호로보드를 넣지 않는다.</summary>
    public bool NewYearsDecor { get; init; } = true;
    /// <summary>1.1.0 만우절 이벤트 보스(events.aprilfools.gnomes): 산타·밤 컬티스트·즈랴치 소환 이벤트. 끄면 만우절에만 확률 0.</summary>
    public bool AprilBots { get; init; } = true;
    /// <summary>1.1.6 좀비 타길라(infectedTagilla, 2.0.0부터 좀비판에만): default(게임 확률 그대로)·off·set.</summary>
    public string ZTagilla { get; init; } = "default";
    /// <summary>1.1.6 ZTagilla=set일 때 좀비 타길라 확률(%).</summary>
    public double ZTagillaChance { get; init; } = 25;
    /// <summary>2.0.0 스커지 이벤트(SPT 5.0 새 이벤트) 켜기: auto(날짜 10/16~10/20)·on·off. 퀘스트·퀘스트 아이템도 이것을 따른다.
    /// 무리 스폰(확률·호위·맵)은 팩션 화면(factions.scourge → GravityConfig.Scourge).</summary>
    public string Scourge { get; init; } = "auto";
    /// <summary>2.0.0 할로윈 좀비판(#164): 공장을 고를 때 좀비판(factory_event)으로 들어갈 확률(%). 할로윈이 켜졌을 때만.</summary>
    public double ZFactory { get; init; } = 25;
    /// <summary>2.0.0 할로윈 좀비판(#164): 랩 (연구소)을 고를 때 좀비판(laboratory_event)으로 들어갈 확률(%). 블랙아웃판을 먼저 굴린다.</summary>
    public double ZLab { get; init; } = 25;
    /// <summary>2.0.0(#166) 산타 시각·구역(events.christmas.santaT).</summary>
    public EventBotTime SantaT { get; init; } = EventBotTime.None;
    /// <summary>2.0.0(#166) 좀비 타길라 시각·구역(events.halloween.ztagT) — 좀비판에서만.</summary>
    public EventBotTime ZTagT { get; init; } = EventBotTime.None;
    /// <summary>2.0.0(#167) 좀비 공장·좀비 랩 (연구소)의 일반 좀비·PMC 좀비·PMC 줄(events.halloween.zmap.*). 처음은 게임 값.</summary>
    public Gravity.Events.ZombieMapRows ZFactoryRows { get; init; } = Gravity.Events.ZombieMapRows.Factory;
    public Gravity.Events.ZombieMapRows ZLabRows { get; init; } = Gravity.Events.ZombieMapRows.Lab;
    /// <summary>2.0.0(#167) 좀비판 맵 동시 상한(0 = 게임 값). 클라 플러그인이 건다.</summary>
    public int ZFactoryCap { get; init; }
    public int ZLabCap { get; init; }
    /// <summary>2.0.0(#167) 할로윈 의식 봇의 상한 방식(평화로운 즈랴치·의식 컬티스트·복수의 즈랴치): table·ignore·respect.</summary>
    public string RitualPeace { get; init; } = "table";
    public string RitualCult { get; init; } = "table";
    public string RitualRevenge { get; init; } = "table";
}

public sealed record InfSettings(double DelaySec, int Batch, double PmcShare, double Jitter);
public sealed record ZoneLayout(IReadOnlyDictionary<string, bool> On,
    IReadOnlyDictionary<string, double> Pmc, IReadOnlyDictionary<string, double> Scav);
public sealed record CardOverrides(bool Scav, bool Near, bool Dist, bool Hotspot, bool Limits);

public sealed record MapSettings(
    bool Override, string Style, InfSettings Inf, double StartPmcPct, double IntervalMin, int WaveMin, int WaveMax,
    Intensity Intensity, bool Original, int Cap, IReadOnlyDictionary<string, bool> Zones,
    double PmcDist, double ScavDist, bool StartScav, IReadOnlyDictionary<string, double> ZoneWeights, bool Variant = true,
    string ScavStyle = "waves", IReadOnlyDictionary<string, double>? ScavZoneWeights = null, ZoneLayout? ZonesAlt = null,
    CardOverrides? Cards = null, SpawnSettings? CardSpawn = null, NearSettings? CardNear = null,
    IReadOnlyList<ScavListWave>? ScavWaves = null, double ScavListJitterSec = 20, bool ScavVanilla = false)
{
    /// <summary>1.0.6 스캐브 웨이브 목록(scavStyle=list). 시각순, 최대 60개. 없으면 빈 목록.</summary>
    public IReadOnlyList<ScavListWave> ScavList => ScavWaves ?? [];
}

/// <summary>스캐브 웨이브 목록 한 칸: 레이드 시작 뒤 분, 인원 최소~최대(0~20).</summary>
public sealed record ScavListWave(double TMin, int Min, int Max);

/// <summary>ORBIT 연동(0.6). ORBIT 설정은 읽기만 한다.</summary>
public sealed record OrbitSettings(bool RefillAfterExtract, bool NearAsGhost, bool RespectTakeover,
    string? ExtractRefillMode = null, int ExtractRefillCap = 20)
{
    public string RefillMode => ExtractRefillMode ?? (RefillAfterExtract ? "infinite" : "off");
}

public sealed record CompatSettings(bool LockWithQuestingBots, IReadOnlyList<string> VariantMods);

/// <summary>진단(0.6). Log: off·summary·verbose.</summary>
public sealed record DiagSettings(string Log, bool Report, bool BotLog);

/// <summary>보스 하나. EscMin·EscMax 둘 다 0, TFrom·TTo 둘 다 0, Diff 빈 값, 구역 없음 = 바닐라 유지(0.3).</summary>
public sealed record BossSettings(bool On, double Chance, IReadOnlyDictionary<string, bool> Maps,
    bool Followers = true, int EscMin = 0, int EscMax = 0, double TFrom = 0, double TTo = 0, string Diff = "",
    bool Extra = false, IReadOnlyDictionary<string, string[]>? Zones = null,
    IReadOnlyDictionary<string, double>? MapChance = null)
{
    /// <summary>1.1.6 #106 군즈 구성원: 빅 파이프·버드아이가 나이트와 같이 나오는지(게임 Supports 1/0). 다른 보스는 안 씀.</summary>
    public bool BigPipe { get; init; } = true;
    public bool BirdEye { get; init; } = true;
    /// <summary>1.1.0: 게임 기본 보스 항목을 지우고 Gravity 항목(이 맵 보스 구역 전체, 트리거 없음)만 쓴다.</summary>
    public bool NoVanilla { get; init; }
    /// <summary>SeasonBackport 포보디르만: 시작 때 서 있는 경비 무리(부하만 있는 줄)를 내보내는지. 사건으로 나오는 무리는 트리거 카드가 정한다.</summary>
    public bool Guards { get; init; } = true;
}

/// <summary>특수 봇 무리(레이더·로그·컬티스트·블러드하운드). Chance는 맵별(없는 맵은 바닐라 확률 유지), Min·Max는 무리 전체 인원.</summary>
/// <summary>특수 봇 설정. 레이더·로그(ExtraModel)는 ABPS식(사용자 결정 11-10): 원래 항목(레버·탈출구 이벤트 포함)은 Vanilla면 확률·인원 그대로 두고,
/// Extra(맵별 확률)·ExtraMin~ExtraMax(인원)는 따로 넣는 "추가 스폰"에만 쓴다. 컬티스트·블러드하운드는 예전처럼 Chance·Min·Max가 원래 항목을 바꾼다.</summary>
public sealed record SpecialSettings(bool On, IReadOnlyDictionary<string, double> Chance, int Min, int Max,
    bool Vanilla = true, IReadOnlyDictionary<string, double>? Extra = null, int ExtraMin = 0, int ExtraMax = 0,
    IReadOnlyDictionary<string, bool>? Keep = null, double TFrom = 0, double TTo = 0, double XFrom = 0, double XTo = 0,
    int VanillaMax = 0, int ExtraCount = 1, double[]? ExtraCurve = null, double[]? ExtraSquad = null)
{
    // 1.0.6: ExtraCount = 추가 무리 수(1~6), ExtraCurve = 시각 창 초반·중반·후반 가중치(null = 고르게),
    // ExtraSquad = 무리 크기 1~8명 비율(null = ExtraMin~ExtraMax 고르게).
    // VanillaMax: 레이더·로그 원래 항목(이벤트 제외)의 한 판 총인원 상한, 0 = 그대로(1.0.1).
    /// <summary>레이더·로그 원래 항목을 이 맵에서 남기는지(맵별 등장 목록, 1.0). 없으면 남긴다.</summary>
    public bool KeepOn(string mapId) => Vanilla && (Keep == null || !Keep.TryGetValue(mapId, out var k) || k);

    /// <summary>원래 항목을 건드리지 않고 추가 스폰만 따로 넣는 역할(레이더 pmcBot·로그 exUsec).</summary>
    public static bool ExtraModel(string id) => id is "raiders" or "rogues";
}

/// <summary>
/// 트리거 스폰 하나(1.0.6): 맵 → "트리거id|원래 역할" → 규칙. Chance null = 원래 확률, Max 0 = 원래 호위 인원,
/// Role 빈 값 = 원래 역할(플레이어 조작 트리거의 레이더만 exUsec·blackDivAssault로 바꿀 수 있음).
/// 트리거·구역·Delay·Time은 바꾸지 않는다.
/// </summary>
/// <summary>1.0.6 트리거 규칙. Delay = 작동 뒤 나오기까지 초(null = 원래 값), RolePct = Role로 바꿀 확률(무리마다 판 시작 때 굴림, 100 = 늘 바꿈).</summary>
/// <remarks>1.2.0 Mix = 레버가 부르는 무리 비중(역할 → 0~100, 예: pmcBot 30·exUsec 10·blackDivAssault 60). 합이 0보다 크면 Role/RolePct 대신 이 비중으로 무리마다 하나를 고른다.</remarks>
public sealed record TriggerRule(double? Chance, int Min, int Max, string Role, double? Delay = null, double RolePct = 100, IReadOnlyDictionary<string, double>? Mix = null);

/// <summary>팩션 무리 종류 하나(순찰·검문소·사냥조, 0.4). TMin·TMax는 분(검문소·사냥조는 안 씀).</summary>
public sealed record FactionKind(bool On, double Chance, int Count, int Min, int Max, double TMin, double TMax, double[]? Curve = null);
// Curve(1.0.6, 순찰만): 등장 시각 창 초반·중반·후반 가중치. null = 고르게(1.0.5와 같은 난수 순서).

/// <summary>RUAF·UNTAR 같은 순찰형 팩션(0.4). Maps에는 웹에서 정한 맵만 있다(없는 맵 = 모드 설정 기본).</summary>
public sealed record FactionSettings(bool Managed, bool ShareCap, IReadOnlyDictionary<string, bool> Maps,
    FactionKind Patrol, FactionKind Checkpoint, FactionKind Hunt, string Style = "waves")
{
    /// <summary>1.1.0 검문소 지키는 반경(m, RUAF 클라가 받는 값). 0 = RUAF 설정 값 그대로. 설정 판 110 전 저장본은 0.</summary>
    public double CheckpointRadius { get; init; }
    /// <summary>2.0.0 모드가 없을 때 게임 기본 봇(러시아군 vsRF·평화유지군 peacemaker)으로 무리를 넣는다. 기본 꺼짐 — 모드가 있으면 안 씀.</summary>
    public bool Native { get; init; }
}

/// <summary>블랙 디비전(0.4). TMin·TMax는 레이드 %, 랩 (연구소) 웨지·게이트, 블랙아웃 연동.</summary>
public sealed record BlackDivSettings(bool Managed, bool ShareCap, IReadOnlyDictionary<string, bool> Maps,
    double Chance, double TMin, double TMax, int HuntMin, int HuntMax, double LabsGate, bool Wedge, double WedgeChance,
    string BlackoutLink, double BlackoutMult, string Style = "waves")
{
    /// <summary>2.0.0 BlackDiv 모드가 없을 때 게임 기본 블랙 디비전(blackDivision·pmcBotBlackDiv·웨지)으로 넣는다. 기본 꺼짐.</summary>
    public bool Native { get; init; }
}

/// <summary>1.1.0 클라이언트 화면(client.perFrame·preload·pmcAnywhere)과 개발자 화면 게임 표시(dev.*).</summary>
public sealed record ClientOptions(int PerFrame = 1, int Preload = 0, bool PmcAnywhere = false,
    bool Markers = false, bool Zones = false, bool Overlay = false, bool Verbose = false);

public sealed record GravityConfig(
    bool SpawnModule, SpawnSettings Spawn, IReadOnlyDictionary<string, MapSettings> Maps,
    IReadOnlyDictionary<string, BossSettings> Bosses, bool BossCommonOn, double BossCommonChance, NearSettings Near,
    IReadOnlyDictionary<string, SpecialSettings>? Specials = null, EventSettings? Events = null,
    FactionSettings? Ruaf = null, BlackDivSettings? BlackDiv = null, string OtherPmc = "keep", GearSettings? Gear = null,
    OrbitSettings? Orbit = null, DiagSettings? Diag = null, CompatSettings? Compat = null,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, TriggerRule>>? Triggers = null, bool WeeklyBoss = true,
    Gravity.Gear.BotStatsSettings? StatsRaw = null)
{
    /// <summary>1.1.0 보스 점증·점감·공통 난이도 분포·SVM 보스 확률 담당(svmOwn.boss = "svm"이면 맵에 들어 있는 확률을 그대로 둠).</summary>
    public Gravity.Spawn.BossProgSettings BossProg { get; init; } = new();
    /// <summary>1.1.0 클라이언트·개발자 화면(client.*, dev.*).</summary>
    public ClientOptions ClientOpts { get; init; } = new();
    /// <summary>1.1.3 UNTAR 관리(RUAF와 같은 모양). 설정 판 113 전 저장본은 관리 끔(그 전에는 웹 값이 적용되지 않았음).</summary>
    public FactionSettings? Untar { get; init; }
    /// <summary>1.1.0 이번 판에서 다른 모드(변형 맵)가 맡는 보스 역할. Gravity는 이 역할 항목을 건드리지 않고 새로 넣지도 않는다.</summary>
    public IReadOnlySet<string> BossKeepRoles { get; init; } = new HashSet<string>();
    /// <summary>2.0.7 봇끼리의 적대 관계(적대 관계 화면 hostility.*). OverSain = 원작 SAIN이 있어도 Gravity가 정한다.</summary>
    public Gravity.Spawn.HostilityPlan Hostility { get; init; } = Gravity.Spawn.HostilityPlan.Default;
    public bool HostilityOverSain { get; init; }
    /// <summary>1.1.0(#67) BTR 빈도(삼림·스트리트, 2.0.0 등대, 꺼짐 = SPT 그대로).</summary>
    public Gravity.Spawn.BtrSettings Btr { get; init; } = new();
    /// <summary>2.0.0 블랙아웃 랩 (연구소)(lab.dark.*): 랩 판마다 확률로 게임 블랙아웃판, 블랙아웃판 블랙 디비전·웨지 값.</summary>
    public Gravity.Spawn.DarkLabSettings DarkLab { get; init; } = new();
    /// <summary>2.0.0 스커지 무리(factions.scourge): 이벤트대로·Gravity 설정(맵·시각)·끄기.</summary>
    public Gravity.Factions.ScourgeSettings Scourge { get; init; } = new();
    public Gravity.Spawn.BossDiffDist BossDiff { get; init; } = new();
    public bool SvmBossKeep { get; init; }

    /// <summary>1.0.6 봇 체력·스킬(묶음별). 없으면 모두 원래대로.</summary>
    public Gravity.Gear.BotStatsSettings Stats => StatsRaw ?? Gravity.Gear.BotStatsSettings.Default;

    public OrbitSettings OrbitOrDefault => Orbit ?? new OrbitSettings(true, false, true);
    public DiagSettings DiagOrDefault => Diag ?? new DiagSettings("summary", true, false);
    public CompatSettings CompatOrDefault => Compat ?? new CompatSettings(false, []);

    public MapSettings MapFor(string id) => Maps.TryGetValue(id, out var m) ? m : ConfigModel.DefaultMap(id);

    /// <summary>Gravity가 이 맵 스캐브를 내는지: 랩 (연구소)은 allowScavLab일 때만, 1.1.4 maps.&lt;맵&gt;.scavVanilla면 안 냄(바닐라 웨이브·자동 스폰 그대로).
    /// End of the Line은 스캐브가 나올 자리가 없어 늘 안 낸다.</summary>
    public bool GravityScavs(string id) => id != SeasonBackport.MapId && (id != "laboratory" || Spawn.AllowScavLab) && !MapFor(id).ScavVanilla;

    /// <summary>켜진 카드만 맵 값으로 합친다. 다른 카드는 항상 최신 공통 값을 따른다.</summary>
    public SpawnSettings SpawnFor(string id)
    {
        var m = MapFor(id);
        var s = Spawn;
        var v = m.CardSpawn;
        if (m.Override)
            s = v == null ? s with { StartPmcPct = m.StartPmcPct, IntervalMin = m.IntervalMin,
                WaveMin = m.WaveMin, WaveMax = m.WaveMax, Intensity = m.Intensity } : s with
            {
                StartPmcPct = m.StartPmcPct, FirstDelaySec = v.FirstDelaySec, IntervalMin = m.IntervalMin,
                RandomPct = v.RandomPct, MinGapSec = v.MinGapSec, DistWave = v.DistWave, DistBots = v.DistBots,
                Smooth = v.Smooth, WaveMin = m.WaveMin, WaveMax = m.WaveMax, Intensity = m.Intensity,
                IgnoreCapStart = v.IgnoreCapStart, IgnoreCapWaves = v.IgnoreCapWaves,
                StartMode = v.StartMode, StartPmcMin = v.StartPmcMin, StartPmcMax = v.StartPmcMax, StartPlayerOnly = v.StartPlayerOnly,
                HardStop = s.HardStop with { Mode = v.HardStop.Mode, PmcPct = v.HardStop.PmcPct, BeforeEndMin = v.HardStop.BeforeEndMin }
            };
        if (v != null)
        {
            if (m.Cards?.Scav == true) s = s with { Scav = v.Scav, HardStop = s.HardStop with { ScavPct = v.HardStop.ScavPct } };
            if (m.Cards?.Dist == true) s = s with { Protect = v.Protect, Spacing = v.Spacing, KillHoldSec = v.KillHoldSec };
            if (m.Cards?.Hotspot == true) s = s with { Placement = v.Placement, HotspotShare = v.HotspotShare, HotspotBoost = v.HotspotBoost, WavePoints = v.WavePoints };
            if (m.Cards?.Limits == true) s = s with { GroupCap = v.GroupCap, Caps = v.Caps, TotalCap = v.TotalCap };
        }
        return s;
    }

    public NearSettings NearFor(string id) => MapFor(id) is { Cards.Near: true, CardNear: { } n } ? n : Near;

    /// <summary>변형이 있는 맵의 원본 판에는 zonesAlt만 쓴다. 없는 설정은 기본 구역·비중이다.</summary>
    public GravityConfig ForLayout(string id, bool variant, bool hasVariant)
    {
        if (variant || !hasVariant) return this;
        var m = MapFor(id);
        var z = m.ZonesAlt ?? new ZoneLayout(new Dictionary<string, bool>(), new Dictionary<string, double>(), new Dictionary<string, double>());
        var maps = Maps.ToDictionary(kv => kv.Key, kv => kv.Value);
        maps[id] = m with { Zones = z.On, ZoneWeights = z.Pmc, ScavZoneWeights = z.Scav };
        return this with { Maps = maps };
    }
}

public static partial class ConfigModel
{
    private static readonly string[] BaseMaps =
    [
        "bigmap", "woods", "factory4_day", "factory4_night", "rezervbase", "shoreline", "interchange",
        "laboratory", "lighthouse", "tarkovstreets", "sandbox", "sandbox_high", "labyrinth"
    ];
    private static readonly string[] SeasonMaps = [.. BaseMaps, SeasonBackport.MapId];
    /// <summary>Gravity가 다루는 맵: 기본 13개 + SeasonBackport가 깔렸으면 그 모드의 맵.</summary>
    public static string[] KnownMaps => SeasonBackport.Installed ? SeasonMaps : BaseMaps;

    // 웹 보스 id → 기본 확률(목업 BOSSES와 같은 값)
    /// <summary>특수 봇 무리 id → 우두머리 역할(BossLocationSpawn.BossName). 저격 스캐브·감염자는 0.4.</summary>
    public static readonly IReadOnlyDictionary<string, string> SpecialRoles = new Dictionary<string, string>
    {
        ["raiders"] = "pmcBot", ["rogues"] = "exUsec", ["cultists"] = "sectantPriest", ["bloodhounds"] = "arenaFighterEvent"
    };

    private static readonly Dictionary<string, double> BaseBosses = new()
    {
        ["reshala"] = 38, ["shturman"] = 35, ["tagilla"] = 35, ["glukhar"] = 35, ["sanitar"] = 35, ["killa"] = 38,
        ["kaban"] = 35, ["kollontay"] = 30, ["zryachiy"] = 100, ["goons"] = 30, ["partisan"] = 25
    };
    private static readonly Dictionary<string, double> SeasonBosses = new(BaseBosses) { [SeasonBackport.BossId] = 100 };
    public static IReadOnlyDictionary<string, double> BossDefaultChance => SeasonBackport.Installed ? SeasonBosses : BaseBosses;

    public static int DefaultCap(string map) =>
        map == "labyrinth" ? 10 : map.StartsWith("factory") ? 14 : map == "tarkovstreets" ? 30 : map == SeasonBackport.MapId ? 25 : 24;

    // 공장·미궁은 좁아서 큰 맵 거리(120·80m)로는 지점이 남지 않는다(11-09 미궁 판: 스캐브 지점 9개 전부 80m 안).
    public static bool Small(string map) => map.StartsWith("factory") || map == "labyrinth";
    // 랩 (연구소)은 중간 크기라 120m면 시작 분대가 지점을 못 찾아 만료된다(11-09 0.3 판: 7분에 만료 2) → 80m.
    public static double DefaultPmcDist(string map) => Small(map) ? 40 : map is "laboratory" or SeasonBackport.MapId ? 80 : 120;
    public static double DefaultScavDist(string map) => Small(map) ? 30 : 80;

    public static MapSettings DefaultMap(string id) => new(
        false, id == "labyrinth" ? "infinite" : "waves", new InfSettings(45, 2, 50, 30), 35, 6, 2, 4,
        new Intensity(1.2, 1, 0.6), true, DefaultCap(id), new Dictionary<string, bool>(),
        DefaultPmcDist(id), DefaultScavDist(id), true, new Dictionary<string, double>(), true);

    /// <summary>설정 파일이 없을 때(새 설치). 1.0.9: 모드 아이템은 새 설치만 꺼짐으로 시작한다(기존 파일은 값이 없으면 켜짐).</summary>
    public static GravityConfig Default()
    {
        var c = FromState(null, []);
        return c.Gear is { } g ? c with { Gear = g with { ModsOn = false } } : c;
    }

    public static GravityConfig FromState(JsonNode? state, List<string> clamped)
    {
        var r = new Reader(RoleSplit.Migrate(state), clamped);
        var spawn = ReadSpawn(r);

        var maps = new Dictionary<string, MapSettings>();
        foreach (var id in KnownMaps)
        {
            var d = DefaultMap(id);
            var p = $"maps.{id}.";
            var zones = new Dictionary<string, bool>();
            var zoneW = new Dictionary<string, double>();
            var scavZoneW = new Dictionary<string, double>();
            if (r.Node(p + "zones") is JsonObject zo)
                foreach (var (k, v) in zo)
                {
                    zones[k] = v is JsonObject o && o["on"] is JsonValue jv && jv.TryGetValue<bool>(out var on) ? on : true;
                    var legacy = r.Num($"{p}zones.{k}.w", 100, 0, 1000);
                    zoneW[k] = r.Node($"{p}zones.{k}.wPmc") == null ? legacy : r.Num($"{p}zones.{k}.wPmc", legacy, 0, 200);
                    scavZoneW[k] = r.Node($"{p}zones.{k}.wScav") == null ? legacy : r.Num($"{p}zones.{k}.wScav", legacy, 0, 200);
                }
            var altOn = new Dictionary<string, bool>();
            var altPmc = new Dictionary<string, double>();
            var altScav = new Dictionary<string, double>();
            if (r.Node(p + "zonesAlt") is JsonObject alt)
                foreach (var (k, v) in alt)
                {
                    altOn[k] = v is JsonObject o && o["on"] is JsonValue jv && jv.TryGetValue<bool>(out var on) ? on : true;
                    var legacy = r.Num($"{p}zonesAlt.{k}.w", 100, 0, 1000);
                    altPmc[k] = r.Node($"{p}zonesAlt.{k}.wPmc") == null ? legacy : r.Num($"{p}zonesAlt.{k}.wPmc", legacy, 0, 200);
                    altScav[k] = r.Node($"{p}zonesAlt.{k}.wScav") == null ? legacy : r.Num($"{p}zonesAlt.{k}.wScav", legacy, 0, 200);
                }
            var mr = r.ForMap(id);
            var effective = ReadSpawn(mr);
            maps[id] = new MapSettings(
                mr.CardOn("flow"), r.Str(p + "style", d.Style, "waves", "infinite", "start"),
                new InfSettings(r.Num(p + "inf.delay", 45, 10, 600), (int)r.Num(p + "inf.batch", 2, 1, 10),
                    r.Num(p + "inf.pmcShare", 50, 0, 100), r.Num(p + "inf.jitter", 30, 0, 100)),
                effective.StartPmcPct, effective.IntervalMin, effective.WaveMin, effective.WaveMax,
                effective.Intensity,
                r.Bool(p + "original", true), EffectiveCap(r, p, d.Cap), zones,
                mr.Num("spawn.pmcDist", d.PmcDist, 5, 1000), mr.Num("spawn.scavDist", d.ScavDist, 5, 1000),
                mr.Bool("spawn.scav.startOn", true), zoneW, r.Bool(p + "variant", true),
                r.Str(p + "scavStyle", "waves", "waves", "infinite", "start", "list"), scavZoneW, new ZoneLayout(altOn, altPmc, altScav),
                new CardOverrides(mr.CardOn("scav"), mr.CardOn("near"), mr.CardOn("dist"), mr.CardOn("hotspot"), mr.CardOn("limits")),
                effective, ReadNear(mr), ReadScavList(r, p), r.Num(p + "scavListJitter", 20, 0, 120),
                r.Bool(p + "scavVanilla", false)); // 1.1.4 이 맵 스캐브는 바닐라에 맡김
        }

        var bosses = new Dictionary<string, BossSettings>();
        foreach (var (id, ch) in BossDefaultChance)
        {
            var p = $"bosses.{id}.";
            var bm = new Dictionary<string, bool>();
            if (r.Node(p + "maps") is JsonObject mo)
                foreach (var (k, v) in mo)
                    bm[k] = v is JsonValue jv && jv.TryGetValue<bool>(out var b) && b;
            var zones = new Dictionary<string, string[]>();
            if (r.Node(p + "zones") is JsonObject zo)
                foreach (var (k, v) in zo)
                    if (v is JsonArray za)
                        zones[k] = za.OfType<JsonValue>().Select(x => x.TryGetValue<string>(out var sv) ? sv : null)
                            .Where(sv => sv is { Length: > 0 and <= 60 }).Select(sv => sv!).ToArray();
            // 1.0.5: 맵별 등장 확률(없는 맵 = 보스 기본/공통 확률). 0이면 그 맵에서 안 나온다.
            var mapChance = new Dictionary<string, double>();
            if (r.Node(p + "mapChance") is JsonObject mco)
                foreach (var (k, v) in mco)
                    if (k.Length is > 0 and <= 40 && v is JsonValue mv && mv.GetValueKind() == JsonValueKind.Number)
                        mapChance[k] = r.Num(p + "mapChance." + k, 0, 0, 100);
            var eMin = (int)r.Num(p + "escMin", 0, 0, 10);
            var tFrom = r.Num(p + "tFrom", 0, 0, 600);
            bosses[id] = new BossSettings(r.Bool(p + "on", true), r.Num(p + "chance", ch, 0, 100), bm,
                r.Bool(p + "followers", true), eMin, (int)Math.Max(eMin, r.Num(p + "escMax", 0, 0, 10)),
                tFrom, Math.Max(tFrom, r.Num(p + "tTo", 0, 0, 600)),
                r.Str(p + "diff", "", "easy", "normal", "hard", "impossible", "random", "dist"), r.Bool(p + "extra", false), zones, mapChance)
            { NoVanilla = r.Bool(p + "noVanilla", false), BigPipe = r.Bool(p + "members.bigpipe", true), BirdEye = r.Bool(p + "members.birdeye", true),
                Guards = r.Bool(p + "guards", true) };
        }

        var specials = new Dictionary<string, SpecialSettings>();
        foreach (var id in SpecialRoles.Keys.Append("snipers"))
        {
            var p = $"specials.{id}.";
            var chance = new Dictionary<string, double>();
            if (r.Node(p + "chance") is JsonObject co)
                foreach (var (k, _) in co)
                    chance[k] = r.Num(p + "chance." + k, 0, 0, 100);
            var sMin = (int)r.Num(p + "min", 0, 0, 10);
            var extra = new Dictionary<string, double>();
            if (r.Node(p + "extra") is JsonObject eo)
                foreach (var (k, _) in eo)
                    extra[k] = r.Num(p + "extra." + k, 0, 0, 100);
            var eMin = (int)r.Num(p + "extraMin", 1, 0, 10);
            double tFrom = r.Num(p + "tFrom", 0, 0, 240), tTo = r.Num(p + "tTo", 0, 0, 240), xFrom = r.Num(p + "xFrom", 0, 0, 240), xTo = r.Num(p + "xTo", 0, 0, 240);
            var keep = new Dictionary<string, bool>();
            if (r.Node(p + "keep") is JsonObject ko)
                foreach (var (k, _) in ko)
                    keep[k] = r.Bool(p + "keep." + k, true);
            specials[id] = new SpecialSettings(r.Bool(p + "on", true), chance, sMin, (int)Math.Max(sMin, r.Num(p + "max", 0, 0, 10)),
                r.Bool(p + "vanilla", true), extra, eMin, (int)Math.Max(eMin, r.Num(p + "extraMax", eMin, 0, 10)), keep,
                tFrom, Math.Max(tFrom, tTo), xFrom, Math.Max(xFrom, xTo), (int)r.Num(p + "vanillaMax", 0, 0, 40),
                (int)r.Num(p + "extraCount", 1, 1, 6), Curve(r, p + "extraCurve."), Squad(r, p + "extraSquad.", 8));
        }

        var near = ReadNear(r);

        string[] modes = ["auto", "on", "off"];
        var events = new EventSettings(
            r.Str("eventsOwner", "auto", "auto", "ppes", "svm", "gravity", "spt"), r.Bool("events.detect", true),
            r.Str("events.halloween.mode", "auto", modes),
            r.Num("events.halloween.nightCult", 40, 0, 100), r.Bool("events.halloween.summon", true), r.Bool("events.halloween.gear", true),
            r.Str("events.christmas.mode", "auto", modes), r.Num("events.christmas.santa", 25, 0, 100),
            r.Bool("events.christmas.gifts", true), r.Bool("events.christmas.snow", true), r.Bool("events.christmas.gear", true),
            r.Str("events.newyears.mode", "auto", modes), r.Str("events.aprilfools.mode", "off", modes))
        {
            NewYearsDecor = r.Bool("events.newyears.fireworks", true), AprilBots = r.Bool("events.aprilfools.gnomes", true),
            ZTagilla = r.Str("events.halloween.zTagilla", "default", "default", "off", "set"), ZTagillaChance = r.Num("events.halloween.zTagillaChance", 25, 0, 100),
            Scourge = r.Str("events.scourge.mode", "auto", modes),
            ZFactory = r.Num("events.halloween.zFactory", 25, 0, 100), ZLab = r.Num("events.halloween.zLab", 25, 0, 100),
            SantaT = ReadEventTime(r, "events.christmas.santaT."), ZTagT = ReadEventTime(r, "events.halloween.ztagT."),
            ZFactoryRows = ReadZombieMap(r, "events.halloween.zmap.factory.", Gravity.Events.ZombieMapRows.Factory),
            ZLabRows = ReadZombieMap(r, "events.halloween.zmap.lab.", Gravity.Events.ZombieMapRows.Lab),
            ZFactoryCap = (int)r.Num("events.halloween.zmap.factory.botCap", 0, 0, 60), ZLabCap = (int)r.Num("events.halloween.zmap.lab.botCap", 0, 0, 60),
            RitualPeace = ReadCap(r, "events.halloween.ritual.peace"), RitualCult = ReadCap(r, "events.halloween.ritual.cult"),
            RitualRevenge = ReadCap(r, "events.halloween.ritual.revenge")
        };

        FactionKind Kind(string p, double chance, int count, int min, int max, double tMin, double tMax)
        {
            var kMin = (int)r.Num(p + "min", min, 1, 10);
            var t0 = r.Num(p + "tMin", tMin, 0, 180);
            return new FactionKind(r.Bool(p + "on", true), r.Num(p + "chance", chance, 0, 100), (int)r.Num(p + "count", count, 0, 10),
                kMin, (int)Math.Max(kMin, r.Num(p + "max", max, 1, 10)), t0, Math.Max(t0, r.Num(p + "tMax", tMax, 0, 180)), Curve(r, p + "curve."));
        }
        Dictionary<string, bool> FacMaps(string p)
        {
            var d = new Dictionary<string, bool>();
            if (r.Node(p) is JsonObject mo)
                foreach (var (k, _) in mo)
                    if (r.Node(p + "." + k) is JsonValue jv && jv.GetValueKind() is JsonValueKind.True or JsonValueKind.False) d[k] = jv.GetValue<bool>();
            return d;
        }
        const string fr = "factions.ruaf.";
        var ruaf = new FactionSettings(r.Bool(fr + "managed", false), r.Bool(fr + "shareCap", false), FacMaps(fr + "maps"),
            Kind(fr + "patrol.", 45, 2, 3, 6, 5, 28), Kind(fr + "checkpoint.", 45, 2, 3, 4, 0, 0), Kind(fr + "hunt.", 20, 1, 3, 4, 0, 0),
            r.Str(fr + "style", "waves", "waves", "start"))
        { CheckpointRadius = r.Num("settingsVer", 0, 0, 999) >= 110 ? r.Num(fr + "checkpoint.radius", 0, 0, 60) : 0, Native = r.Bool(fr + "native", false) };
        // 1.1.3: UNTAR. 판 113 전 저장본의 관리·값은 서버가 읽지 않던 것이라 관리 끔으로 시작(업데이트하자마자 옛 값이 적용되지 않게).
        const string fu = "factions.untar.";
        var ver113 = r.Num("settingsVer", 0, 0, 999) >= 113;
        var untar = new FactionSettings(ver113 && r.Bool(fu + "managed", false), r.Bool(fu + "shareCap", false), FacMaps(fu + "maps"),
            Kind(fu + "patrol.", 45, 2, 3, 6, 5, 28), Kind(fu + "checkpoint.", 45, 2, 3, 4, 0, 0), Kind(fu + "hunt.", 20, 1, 3, 4, 0, 0),
            r.Str(fu + "style", "waves", "waves", "start")) { Native = r.Bool(fu + "native", false) };
        const string fb = "factions.blackdiv.";
        var bdT0 = r.Num(fb + "bd.tMin", 10, 0, 100);
        var bdMin = (int)r.Num(fb + "bd.huntMin", 3, 1, 10);
        var blackDiv = new BlackDivSettings(r.Bool(fb + "managed", false), r.Bool(fb + "shareCap", false), FacMaps(fb + "maps"),
            r.Num(fb + "bd.chance", 25, 0, 100), bdT0, Math.Max(bdT0, r.Num(fb + "bd.tMax", 80, 0, 100)),
            bdMin, (int)Math.Max(bdMin, r.Num(fb + "bd.huntMax", 5, 1, 10)), r.Num(fb + "bd.labsGate", 20, 0, 100),
            r.Bool(fb + "bd.wedge", true), r.Num(fb + "bd.wedgeChance", 15, 0, 100),
            r.Str("lab.blackoutLink", "boost", "always", "only", "boost"), r.Num("lab.blackoutMult", 3, 1, 5),
            r.Str(fb + "style", "waves", "waves", "start")) { Native = r.Bool(fb + "native", false) };

        return new GravityConfig(r.Bool("modules.spawn", true), spawn, maps, bosses,
            r.Bool("bossCommon.on", false), r.Num("bossCommon.chance", 35, 0, 100), near, specials, events,
            ruaf, blackDiv, r.Str("compat.otherPmc", "keep", "keep", "remove"), ParseGear(r),
            new OrbitSettings(r.Bool("orbit.refillAfterExtract", true), r.Bool("orbit.nearAsGhost", false), r.Bool("orbit.respectTakeover", true),
                r.Node("orbit.extractRefillMode") == null ? null : r.Str("orbit.extractRefillMode", r.Bool("orbit.refillAfterExtract", true) ? "infinite" : "off", "off", "infinite", "all"),
                (int)r.Num("orbit.extractRefillCap", 20, 0, 100)),
            new DiagSettings(r.Str("diag.log", "summary", "off", "summary", "verbose"), r.Bool("diag.report", true), r.Bool("diag.botLog", false)),
            new CompatSettings(r.Bool("compat.lockWithQuestingBots", false), r.StringList("compat.variantMods")),
            ReadTriggers(r), r.Bool("weeklyBoss", true), ReadStats(r))
        {
            // 1.1.0: 판 110 전 저장본의 bossProg.on(화면 기본 켜짐)은 서버가 안 읽던 값 → 꺼짐으로.
            // 1.1.3: 기본 꺼짐. 판 113 전 저장본은 한 번 꺼짐(켜진 줄 모르고 쓰던 사람이 대부분, 사용자 11-25).
            BossProg = new Gravity.Spawn.BossProgSettings(ver113 && r.Bool("bossProg.on", false),
                r.Num("bossProg.step", 10, 1, 50), r.Num("bossProg.min", 20, 0, 100), r.Num("bossProg.max", 100, 0, 100), r.Bool("bossProg.regressive", false)),
            BossDiff = new Gravity.Spawn.BossDiffDist(r.Num("bossDiff.easy", 0, 0, 100), r.Num("bossDiff.normal", 60, 0, 100), r.Num("bossDiff.hard", 30, 0, 100), r.Num("bossDiff.imp", 10, 0, 100)),
            SvmBossKeep = r.Str("svmOwn.boss", "gravity", "gravity", "svm") == "svm",
            Untar = untar,
            // 1.1.0: 봇 미리 만들어 두기는 판 110 전 저장본(화면 기본 6)이면 0(1.0.9처럼 안 함).
            Btr = new Gravity.Spawn.BtrSettings(r.Bool("btr.on", false), Btr(r, "btr.woods.", Gravity.Spawn.BtrSettings.WoodsDefault), Btr(r, "btr.streets.", Gravity.Spawn.BtrSettings.StreetsDefault),
                Btr(r, "btr.lighthouse.", Gravity.Spawn.BtrSettings.LighthouseDefault)),
            DarkLab = ReadDarkLab(r),
            Scourge = ReadScourge(r, FacMaps("factions.scourge.maps")),
            Hostility = Gravity.Spawn.HostilityPlan.Read(r.Node("hostility")),
            HostilityOverSain = r.Bool("hostility.overSain", false),
            ClientOpts = new ClientOptions((int)r.Num("client.perFrame", 1, 1, 5),
                r.Num("settingsVer", 0, 0, 999) >= 110 ? (int)r.Num("client.preload", 6, 0, 20) : 0, r.Bool("client.pmcAnywhere", false),
                r.Bool("dev.markers", false), r.Bool("dev.zones", false), r.Bool("dev.overlay", false), r.Bool("dev.verbose", false))
        };
    }

    /// <summary>stats.tiers.&lt;1~7&gt;.health·healthMult·skills·skillLevel·skillPct + stats.groups.&lt;묶음&gt;(기본 켬, 1.0.6) + stats.roleMult.&lt;봇 id&gt;(0.5~3, 1.1.4). 모르는 값은 원래대로.</summary>
    private static Gravity.Gear.BotStatsSettings ReadStats(Reader r) => new(Enumerable.Range(1, 7).Select(t =>
    {
        var p = $"stats.tiers.{t}.";
        return new Gravity.Gear.StatRule(r.Str(p + "health", "orig", "orig", "pmc", "mult"), r.Num(p + "healthMult", 1, 0.5, 3),
            r.Str(p + "skills", "orig", "orig", "level", "pct"), (int)r.Num(p + "skillLevel", 1, 0, 51), r.Num(p + "skillPct", 100, 0, 200));
    }).ToArray(), Gravity.Gear.BotStats.Groups.ToDictionary(g => g, g => r.Bool("stats.groups." + g, true)), ReadRoleMult(r));

    /// <summary>1.1.4: stats.roleMult.&lt;봇 id&gt; — 1이 아닌 것만 담는다(범위 밖은 0.5~3으로 자름).</summary>
    private static IReadOnlyDictionary<string, double> ReadRoleMult(Reader r)
    {
        var d = new Dictionary<string, double>(StringComparer.Ordinal);
        if (r.Node("stats.roleMult") is not JsonObject o) return d;
        foreach (var (id, _) in o)
        {
            if (id.Length is 0 or > 64 || id.Contains('.')) continue;
            var m = r.Num("stats.roleMult." + id, 1, 0.5, 3);
            if (Math.Abs(m - 1) > 1e-9) d[id] = m;
        }
        return d;
    }

    /// <summary>2.0.0(#167) 좀비판 세 줄(zas 일반 좀비·zpm PMC 좀비·zpc PMC). 칸이 없으면 그 맵 처음 값.</summary>
    internal static Gravity.Events.ZombieMapRows ReadZombieMap(Reader r, string p, Gravity.Events.ZombieMapRows d)
    {
        Gravity.Events.EventGroupRow Row(string q, Gravity.Events.EventGroupRow def)
        {
            var min = (int)r.Num(q + "min", def.Min, 1, 10);
            var t = ReadEventTime(r, q);
            var from = r.Num(q + "from", def.Time.From, 0, 180);
            var to = r.Num(q + "to", def.Time.To, 0, 180);
            return new(r.Str(q + "mode", "default", "default", "off", "set"), (int)r.Num(q + "groups", def.Groups, 0, 30), (int)r.Num(q + "start", def.Start, 0, 30),
                r.Num(q + "chance", def.Chance, 0, 100), min, (int)Math.Max(min, r.Num(q + "max", def.Max, 1, 10)), t with { From = from, To = to > 0 ? Math.Max(from, to) : to })
            {
                Style = r.Str(q + "style", "waves", "waves", "infinite", "start"), Every = r.Num(q + "every", 60, 30, 600)
            };
        }
        return new(Row(p + "zas.", d.Zombie), Row(p + "zpm.", d.PmcZombie), Row(p + "zpc.", d.Pmc));
    }

    /// <summary>2.0.0(#166) 이벤트 봇 시각 창(분)·비중·맵별 구역. 칸이 없으면 EventBotTime.None과 같은 값.</summary>
    internal static EventBotTime ReadEventTime(Reader r, string p)
    {
        var from = r.Num(p + "from", 0, 0, 180);
        var to = r.Num(p + "to", 0, 0, 180);
        if (to > 0 && to < from) to = from;
        var zones = new Dictionary<string, string[]>();
        if (r.Node(p + "zones") is JsonObject zo)
            foreach (var (k, v) in zo)
                if (k.Length is > 0 and <= 40 && v is JsonArray za)
                {
                    var list = za.OfType<JsonValue>().Select(x => x.TryGetValue<string>(out var sv) ? sv : null)
                        .Where(sv => sv is { Length: > 0 and <= 60 } && sv != "default").Select(sv => sv!).Distinct(StringComparer.Ordinal).ToArray();
                    if (list.Length > 0) zones[k] = list;
                }
        return new EventBotTime(from, to, Curve(r, p + "curve."), zones.Count > 0 ? zones : null) { Cap = ReadCap(r, p + "cap") };
    }

    private static string ReadCap(Reader r, string path) => r.Str(path, "table", "table", "ignore", "respect");

    /// <summary>초반·중반·후반 배수(0~3). 칸이 하나도 없거나 모두 1이면 null(= 1.0.5와 같게 고르게).</summary>
    internal static double[]? Curve(Reader r, string p)
    {
        if (r.Node(p + "early") == null && r.Node(p + "mid") == null && r.Node(p + "late") == null) return null;
        var c = new[] { r.Num(p + "early", 1, 0, 3), r.Num(p + "mid", 1, 0, 3), r.Num(p + "late", 1, 0, 3) };
        return c.All(x => Math.Abs(x - 1) < 1e-9) ? null : c;
    }

    /// <summary>무리 크기 1~n명 비율(s1~sn, 0~100). 칸이 없거나 합이 0이면 null.</summary>
    internal static double[]? Squad(Reader r, string p, int n)
    {
        if (r.Node(p.TrimEnd('.')) is not JsonObject) return null;
        var w = Enumerable.Range(1, n).Select(k => r.Num(p + "s" + k, 0, 0, 100)).ToArray();
        return w.Sum() > 0 ? w : null;
    }

    /// <summary>1.2.0 레버 무리 비중 mix.{pmcBot,exUsec,blackDivAssault}(0~100). 합이 0이면 null(예전 role/rolePct 그대로).</summary>
    private static IReadOnlyDictionary<string, double>? ReadMix(Reader r, string p)
    {
        if (r.Node(p.TrimEnd('.')) is not JsonObject) return null;
        var mix = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var k in new[] { "pmcBot", "exUsec", "blackDivAssault" })
        {
            var v = r.Num(p + k, 0, 0, 100);
            if (v > 0) mix[k] = v;
        }
        return mix.Count > 0 ? mix : null;
    }

    /// <summary>웹 triggers.&lt;맵&gt;.&lt;트리거id&gt;.&lt;역할&gt;.{chance,min,max,role}(1.0.6). 이름이 이상한 키는 버린다.</summary>
    private static Dictionary<string, IReadOnlyDictionary<string, TriggerRule>>? ReadTriggers(Reader r)
    {
        if (r.Node("triggers") is not JsonObject root) return null;
        static bool Key(string k) => k.Length is > 0 and <= 60 && k.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');
        var maps = new Dictionary<string, IReadOnlyDictionary<string, TriggerRule>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (map, mn) in root)
        {
            if (!Key(map) || mn is not JsonObject mo) continue;
            var rules = new Dictionary<string, TriggerRule>(StringComparer.OrdinalIgnoreCase);
            foreach (var (trig, tn) in mo)
            {
                if (!Key(trig) || tn is not JsonObject to) continue;
                foreach (var (role, rn) in to)
                {
                    if (!Key(role) || rn is not JsonObject) continue;
                    var p = $"triggers.{map}.{trig}.{role}.";
                    double? chance = r.Node(p + "chance") is JsonValue cv && cv.GetValueKind() == JsonValueKind.Number ? r.Num(p + "chance", 0, 0, 100) : null;
                    var min = (int)r.Num(p + "min", 0, 0, 10);
                    var max = (int)Math.Max(min, r.Num(p + "max", 0, 0, 10));
                    double? delay = r.Node(p + "delay") is JsonValue dv && dv.GetValueKind() == JsonValueKind.Number ? r.Num(p + "delay", 0, 0, 600) : null;
                    var rule = new TriggerRule(chance, min, max, r.Str(p + "role", "", "", "pmcBot", "exUsec", "blackDivAssault"),
                        delay, r.Num(p + "rolePct", 100, 0, 100), ReadMix(r, p + "mix."));
                    if (rule.Chance != null || rule.Max > 0 || rule.Role.Length > 0 || rule.Delay != null || rule.Mix != null) rules[$"{trig}|{role}"] = rule;
                }
            }
            if (rules.Count > 0) maps[map] = rules;
        }
        return maps.Count > 0 ? maps : null;
    }

    /// <summary>
    /// <summary>
    /// 1.0 동시 봇 상한: maps.&lt;id&gt;.capOn이면 그 맵 값, 아니면 spawn.botCap(0이면 맵 기본값).
    /// capOn이 없는 옛 설정은 맵 값이 기본값과 다르면 따로 정한 것으로 본다.
    /// </summary>
    internal static int EffectiveCap(Reader r, string p, int mapDefault)
    {
        var own = (int)r.Num(p + "cap", mapDefault, 1, 60);
        bool on = r.Node(p + "capOn") is JsonValue ? r.Bool(p + "capOn", false) : r.Node(p + "cap") is JsonValue && own != mapDefault;
        if (on) return own;
        var shared = (int)r.Num("spawn.botCap", 0, 0, 60);
        return shared > 0 ? shared : mapDefault;
    }

    /// 상한 표(spawn.caps.*). 팩션 줄 기본값은 옛 "PMC 동시 상한을 같이 씀"(팩션별 shareCap)에서 이어받는다:
    /// 하나라도 켜져 있었으면 respect, 아니면 separate(옛 기본과 같은 동작).
    /// </summary>
    private static CapTable ReadCaps(Reader r, string sp)
    {
        var c = sp + "caps.";
        bool oldShare = r.Bool("factions.ruaf.shareCap", false) || r.Bool("factions.blackdiv.shareCap", false) || r.Bool("factions.untar.shareCap", false);
        var kinds = new Dictionary<string, CapKindSettings>();
        foreach (var k in Gravity.Shared.CapKinds.Table)
        {
            var def = k == Gravity.Shared.CapKinds.Faction && oldShare ? Gravity.Shared.CapKinds.Respect : Gravity.Shared.CapKinds.Separate;
            kinds[k] = new CapKindSettings(
                r.Str(c + k + ".mode", def, Gravity.Shared.CapKinds.Separate, Gravity.Shared.CapKinds.Vanilla, Gravity.Shared.CapKinds.Respect),
                (int)r.Num(c + k + ".max", 0, 0, 60));
        }
        return new CapTable((int)r.Num(c + "pmcReserve", 0, 0, 60), (int)r.Num(c + "pmcGroups", 0, 0, 30), kinds);
    }

    private static SpawnSettings ReadSpawn(Reader r)
    {
        var sp = "spawn.";
        var squad = new[]
        {
            r.Num(sp + "squad.s1", 40, 0, 100), r.Num(sp + "squad.s2", 30, 0, 100), r.Num(sp + "squad.s3", 20, 0, 100),
            r.Num(sp + "squad.s4", 10, 0, 100), r.Num(sp + "squad.s5", 0, 0, 100)
        };
        if (squad.Sum() <= 0) squad = [100, 0, 0, 0, 0];
        var diff = new[]
        {
            r.Num(sp + "diff.easy", 10, 0, 100), r.Num(sp + "diff.normal", 50, 0, 100),
            r.Num(sp + "diff.hard", 30, 0, 100), r.Num(sp + "diff.imp", 10, 0, 100)
        };
        if (diff.Sum() <= 0) diff = [0, 100, 0, 0];

        var rules = new List<GroupCapRule>();
        if (r.Node(sp + "groupCap.rules") is JsonArray arr)
            for (var i = 0; i < arr.Count && i < 20; i++)
                rules.Add(new GroupCapRule(
                    (int)r.Num($"{sp}groupCap.rules.{i}.size", 4, 1, 5),
                    r.Str($"{sp}groupCap.rules.{i}.cmp", "eq", "eq", "ge"),
                    (int)r.Num($"{sp}groupCap.rules.{i}.count", 1, 0, 20)));
        else
            rules.AddRange([new GroupCapRule(5, "eq", 1), new GroupCapRule(3, "eq", 1)]);

        var waveMin = (int)r.Num(sp + "waveMin", 2, 0, 20);
        var startMin = (int)r.Num(sp + "startPmcMin", 8, 0, 40);
        var scavStartMin = (int)r.Num(sp + "scav.startMin", 3, 0, 40);
        var remainMin = (int)r.Num(sp + "scav.remainMin", 2, 0, 30);
        var spawn = new SpawnSettings(
            r.Num(sp + "startPmcPct", 35, 0, 100), r.Num(sp + "firstDelay", 120, 0, 1800),
            r.Num(sp + "interval", 6, 0.5, 60), r.Num(sp + "randomPct", 30, 0, 100), r.Num(sp + "minGap", 60, 0, 1800),
            r.Num(sp + "dist.wave", 0, -100, 100), r.Num(sp + "dist.bots", 0, -100, 100), r.Bool(sp + "dist.smooth", true),
            waveMin, (int)Math.Max(waveMin, r.Num(sp + "waveMax", 4, 0, 20)),
            new HardStop(r.Str(sp + "hardStop.mode", "percent", "percent", "time"), r.Num(sp + "hardStop.pmcPct", 15, 0, 90),
                r.Num(sp + "hardStop.scavPct", 5, 0, 90), r.Num(sp + "stopBeforeEnd", 10, 0, 120)),
            r.Bool(sp + "ignoreCap.start", false), r.Bool(sp + "ignoreCap.waves", false),
            new Intensity(r.Num(sp + "intensity.early", 1.2, 0, 3), r.Num(sp + "intensity.mid", 1, 0, 3), r.Num(sp + "intensity.late", 0.6, 0, 3)),
            r.Num(sp + "usecPct", 50, 0, 100), squad,
            new GroupCap(r.Bool(sp + "groupCap.on", false), r.Str(sp + "groupCap.scope", "raid", "raid", "alive"),
                r.Str(sp + "groupCap.over", "split", "split", "drop"), rules),
            diff,
            new ScavSettings(r.Bool(sp + "scav.separateStart", true), r.Num(sp + "scav.delay", 4, 0, 60),
                r.Num(sp + "scav.activeMin", 3, 1, 60), r.Num(sp + "scav.activeMax", 7, 1, 60),
                r.Num(sp + "scav.quietMin", 1, 0, 60), r.Num(sp + "scav.quietMax", 3, 0, 60),
                r.Num(sp + "scav.refill", 45, 0, 3600), (int)r.Num(sp + "scav.pending", 3, 0, 20),
                (int)r.Num(sp + "scav.softCap", 18, 0, 60), (int)r.Num(sp + "scav.perPlayer", 20, 0, 100),
                r.Num(sp + "scav.pscavChance", 10, 0, 100), r.Bool(sp + "scav.startMarksman", true),
                r.Num(sp + "scav.playerScavRemain", 60, 0, 100), r.Bool(sp + "scav.startOn", true), r.Num(sp + "scav.startPct", 20, 0, 100),
                r.Str(sp + "scav.startMode", "pct", "pct", "count"), scavStartMin, (int)Math.Max(scavStartMin, r.Num(sp + "scav.startMax", 6, 0, 40)),
                r.Str(sp + "scav.remainMode", "pct", "pct", "count", "time"), remainMin, (int)Math.Max(remainMin, r.Num(sp + "scav.remainMax", 4, 0, 30)),
                Curve(r, sp + "scav.curve."), r.Num(sp + "scav.dist.wave", 0, -100, 100), r.Num(sp + "scav.dist.bots", 0, -100, 100)),
            new ProtectSettings(r.Bool(sp + "protect.on", true), r.Num(sp + "protect.sec", 90, 0, 3600), r.Num(sp + "protect.radius", 120, 5, 1000)),
            new SpacingSettings(r.Num(sp + "spacing.player", 80, 5, 1000), r.Num(sp + "spacing.bots", 25, 5, 1000)),
            r.Str(sp + "placement", "mixed", "mixed", "hotspot", "vanilla"), r.Num(sp + "hotspotShare", 60, 0, 100),
            r.Bool(sp + "hotspotBoost", true), r.Bool(sp + "allowPmcLabyrinth", false),
            r.Bool(sp + "allowScavLab", false), ReadCaps(r, sp),
            r.Str(sp + "startMode", "pct", "pct", "count"), startMin, (int)Math.Max(startMin, r.Num(sp + "startPmcMax", 12, 0, 40)),
            r.Bool(sp + "startPlayerOnly", false), r.Str(sp + "wavePoints", "pmc", "pmc", "spread", "player"), (int)r.Num(sp + "totalCap", 0, 0, 500));
        // 1.1.0: 화면에만 있던 칸. 핫스팟 부스트·시작 분대는 옛 저장본(판 110 전)의 화면 기본값이 지금 결과와 달라 판 110부터 읽는다.
        bool v110 = r.Num("settingsVer", 0, 0, 999) >= 110;
        spawn = spawn with
        {
            HotspotBoost = v110 && spawn.HotspotBoost,
            StartGroupChance = v110 ? r.Num(sp + "startGroup.chance", 100, 0, 100) : 100,
            StartGroupMaxSize = v110 ? (int)r.Num(sp + "startGroup.maxSize", 5, 1, 5) : 5,
            StartGroupMaxCount = v110 ? (int)r.Num(sp + "startGroup.maxCount", 0, 0, 10) : 0,
            MaxRespawnPmc = (int)r.Num(sp + "maxRespawn.pmc", 0, 0, 200),
            MaxRespawnScav = (int)r.Num(sp + "maxRespawn.scav", 0, 0, 500),
            DiffPerMember = r.Bool(sp + "diffPerMember", false),
            DiffMode = r.Str(sp + "diffMode", "same", "same", "tier", "level"),
            DiffTiers = Gravity.Spawn.SpawnDiff.Recommended.Select((row, t) => row.Select((def, d) => r.Num($"{sp}diffTiers.{t}.{d}", def, 0, 100)).ToArray()).ToArray(),
            DiffLevels = ReadDiffLevels(r, sp + "diffLevels"),
            KillHoldSec = r.Num(sp + "killHold", 45, 0, 300)
        };
        var startSquad = Squad(r, sp + "startSquad.", 5);
        spawn = spawn with { StartSquad = r.Bool(sp + "startSquad.own", false) && startSquad != null ? startSquad : StartFromChance(spawn.Squad, spawn.StartGroupChance) };
        return spawn;
    }

    /// <summary>2.0.2 내 레벨별 난이도 줄(spawn.diffLevels = [{from,to,easy,normal,hard,imp}], 최대 20줄).</summary>
    private static List<Gravity.Spawn.DiffLevelRow> ReadDiffLevels(Reader r, string path)
    {
        var rows = new List<Gravity.Spawn.DiffLevelRow>();
        int n = r.Node(path) is JsonArray a ? Math.Min(a.Count, 20) : 0;
        for (int i = 0; i < n; i++)
        {
            string p = $"{path}.{i}.";
            int from = (int)r.Num(p + "from", 1, 1, 79), to = (int)r.Num(p + "to", 79, 1, 79);
            rows.Add(new(from, Math.Max(from, to), [r.Num(p + "easy", 0, 0, 100), r.Num(p + "normal", 0, 0, 100), r.Num(p + "hard", 0, 0, 100), r.Num(p + "imp", 0, 0, 100)]));
        }
        return rows;
    }

    /// <summary>2.0.0(#184): 옛 '시작 분대 확률'(분대 크기를 뽑은 뒤 2명 이상이면 한 번 더 굴려 실패하면 솔로)을 결과가 같은 비율 한 벌로.
    /// 솔로 = s1 + (100 − 확률)% × (s2~s5), k명 = 확률% × sk. 확률 100 이상이면 null(분대 크기 비율 그대로).</summary>
    internal static double[]? StartFromChance(double[] squad, double chance)
    {
        if (chance >= 100) return null;
        var c = Math.Clamp(chance, 0, 100) / 100;
        var rest = squad.Skip(1).Sum();
        return [squad[0] + (1 - c) * rest, .. squad.Skip(1).Select(x => x * c)];
    }

    private static Gravity.Spawn.DarkLabSettings ReadDarkLab(Reader r)
    {
        const string p = "lab.dark.";
        var d = new Gravity.Spawn.DarkLabSettings();
        var min = (int)r.Num(p + "bd.min", d.Min, 1, 6);
        return new Gravity.Spawn.DarkLabSettings(r.Bool(p + "on", d.On), r.Num(p + "chance", d.Chance, 0, 100),
            (int)r.Num(p + "bd.groups", d.Groups, 0, 10), (int)r.Num(p + "bd.start", d.Start, 0, 10), r.Num(p + "bd.chance", d.GroupChance, 0, 100),
            min, (int)Math.Max(min, r.Num(p + "bd.max", d.Max, 1, 6)), r.Num(p + "wedge.chance", d.WedgeChance, 0, 100), (int)r.Num(p + "wedge.guards", d.Guards, 0, 6))
        {
            // 2.0.0(#166) 타임라인 블랙아웃 보기: 도중 무리 시각 창·비중, 웨지 시각 창(0/0 = 원래대로)
            Bd = ReadEventTime(r, p + "bd."), WedgeT = ReadEventTime(r, p + "wedge.")
        };
    }

    private static Gravity.Factions.ScourgeSettings ReadScourge(Reader r, Dictionary<string, bool> maps)
    {
        const string p = "factions.scourge.";
        var t0 = r.Num(p + "tMin", 10, 0, 100);
        return new Gravity.Factions.ScourgeSettings(r.Str(p + "mode", "event", "event", "gravity", "off"), maps.Count > 0 ? maps : null,
            r.Num(p + "chance", 100, 0, 100), (int)Math.Round(r.Num(p + "escort", 4, 0, 4)), r.Str(p + "style", "start", "start", "window"),
            t0, Math.Max(t0, r.Num(p + "tMax", 40, 0, 100)));
    }

    private static Gravity.Spawn.BtrMap Btr(Reader r, string p, Gravity.Spawn.BtrMap d)
    {
        var min = r.Num(p + "min", d.MinSec, 0, 3600);
        return new Gravity.Spawn.BtrMap(r.Num(p + "chance", d.Chance, 0, 100), min, Math.Max(min, r.Num(p + "max", d.MaxSec, 0, 3600)));
    }

    private static NearSettings ReadNear(Reader r)
    {
        var nMin = r.Num("near.minDist", 200, 5, 1000);
        var nWaveMin = (int)r.Num("near.waveMin", 3, 0, 20);
        var gMin = (int)r.Num("near.group.min", 2, 1, 10);
        var near = new NearSettings(
            r.Bool("near.on", false), r.Num("near.firstDelay", 15, 0, 3600), r.Num("near.interval", 180, 5, 3600),
            nMin, Math.Max(nMin, r.Num("near.maxDist", 300, 5, 1000)), r.Num("near.spacing", 15, 5, 1000),
            nWaveMin, (int)Math.Max(nWaveMin, r.Num("near.waveMax", 8, 0, 20)),
            r.Num("near.slotChance", 50, 0, 100), r.Num("near.pmcChance", 30, 0, 100), (int)r.Num("near.attempts", 3, 1, 20),
            r.Bool("near.sight", false), r.Bool("near.stopAtCap", true),
            r.Bool("near.group.scavOff", false), r.Num("near.group.chance", 25, 0, 100), gMin, (int)Math.Max(gMin, r.Num("near.group.max", 5, 1, 10)),
            r.Bool("near.custom.on", false), r.Role("near.custom.t1", "raider"), (int)r.Num("near.custom.cap1", 5, 0, 60),
            r.Role("near.custom.t2", "rogue"), (int)r.Num("near.custom.cap2", 5, 0, 60), r.Num("near.custom.ratio2", 50, 0, 100),
            r.Bool("near.useDefault", true))
        {
            SightPriority = r.Num("near.sightPriority", 70, 0, 100),
            BotDelay = r.Num("settingsVer", 0, 0, 999) >= 110 ? r.Num("near.botDelay", 5, 0, 30) : 0,
            CustomDiff = r.Str("near.custom.diff", "normal", "normal", "easy", "hard", "impossible", "random")
        };
        return near;
    }

    /// <summary>JSON 경로를 읽는다. 형식이 틀리면 기본값, 범위를 넘으면 고정하고 경로를 기록.</summary>
    /// <summary>maps.&lt;id&gt;.scavList — 배열의 {t,min,max}. t가 숫자가 아닌 칸은 건너뜀, 최대 60개, 시각순.</summary>
    private static IReadOnlyList<ScavListWave> ReadScavList(Reader r, string p)
    {
        var list = new List<ScavListWave>();
        if (r.Node(p + "scavList") is not JsonArray arr) return list;
        for (var i = 0; i < arr.Count && list.Count < 60; i++)
        {
            var q = $"{p}scavList.{i}.";
            if (arr[i] is not JsonObject || r.Node(q + "t") is not JsonValue tv || tv.GetValueKind() != JsonValueKind.Number) continue;
            var min = (int)r.Num(q + "min", 1, 0, 20);
            list.Add(new ScavListWave(r.Num(q + "t", 0, 0, 600), min, (int)Math.Max(min, r.Num(q + "max", min, 0, 20))));
        }
        return list.OrderBy(w => w.TMin).ToList();
    }

    internal sealed class Reader(JsonNode? root, List<string> clamped, string? mapId = null)
    {
        public string[] StringList(string path) => Node(path) is JsonArray a
            ? a.OfType<JsonValue>().Where(v => v.GetValueKind() == JsonValueKind.String)
                .Select(v => v.GetValue<string>().Trim()).Where(v => v.Length is > 0 and <= 120)
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(1000).ToArray() : [];

        public Reader ForMap(string id) => new(root, clamped, id);

        public bool CardOn(string card)
        {
            var key = $"maps.{mapId}.ovr.{card}";
            if (RawNode(key) is JsonValue jv && jv.TryGetValue<bool>(out var on)) return on;
            return card == "flow" && RawNode($"maps.{mapId}.override") is JsonValue old && old.TryGetValue<bool>(out var legacy) && legacy;
        }

        public string MapPath(string path)
        {
            if (mapId == null) return path;
            var card = CardFor(path);
            if (card == "common") return path;
            var prefix = $"maps.{mapId}.";
            var legacyDistance = path is "spawn.pmcDist" or "spawn.scavDist";
            var legacyStart = path == "spawn.scav.startOn";
            if (!CardOn(card) && !(RawNode(prefix + "ovr." + card) == null && (legacyDistance || legacyStart))) return path;
            var suffix = path.StartsWith("spawn.", StringComparison.Ordinal) ? path[6..] : path;
            var canonical = prefix + suffix;
            if (RawNode(canonical) != null) return canonical;
            var alias = suffix.StartsWith("intensity.", StringComparison.Ordinal) ? prefix + suffix[10..]
                : legacyStart ? prefix + "start.scav" : canonical;
            return RawNode(alias) != null ? alias : path;
        }

        private static string CardFor(string path) => path switch
        {
            var p when p.StartsWith("near.", StringComparison.Ordinal) => "near",
            var p when p.StartsWith("spawn.scav.", StringComparison.Ordinal) || p == "spawn.hardStop.scavPct" => "scav",
            var p when p.StartsWith("spawn.protect.", StringComparison.Ordinal) || p.StartsWith("spawn.spacing.", StringComparison.Ordinal) || p is "spawn.pmcDist" or "spawn.scavDist" or "spawn.killHold" => "dist",
            "spawn.placement" or "spawn.hotspotShare" or "spawn.hotspotBoost" or "spawn.wavePoints" => "hotspot",
            var p when p.StartsWith("spawn.groupCap.", StringComparison.Ordinal) || p.StartsWith("spawn.caps.", StringComparison.Ordinal) || p == "spawn.totalCap" => "limits",
            var p when p.StartsWith("spawn.squad.", StringComparison.Ordinal) || p.StartsWith("spawn.startSquad.", StringComparison.Ordinal) || p.StartsWith("spawn.diff.", StringComparison.Ordinal) || p.StartsWith("spawn.diffTiers", StringComparison.Ordinal) || p.StartsWith("spawn.diffLevels", StringComparison.Ordinal) || p == "spawn.diffMode" || p is "spawn.usecPct" or "spawn.diffPerMember" or "spawn.allowPmcLabyrinth" or "spawn.allowScavLab" => "common",
            _ => "flow"
        };

        public JsonNode? Node(string path) => RawNode(MapPath(path));
        /// <summary>범위 밖이라 고친 값 기록(AppleTree 세트 읽기 등 다른 파서가 같은 목록에 보탬).</summary>
        public List<string> Clamped => clamped;

        /// <summary>시험용: 읽은 설정 경로를 모은다(웹 칸 ↔ 서버 읽기 전수 점검). 평소에는 null.</summary>
        internal static System.Collections.Concurrent.ConcurrentBag<string>? Trace;

        private JsonNode? RawNode(string path)
        {
            Trace?.Add(path);
            var n = root;
            foreach (var part in path.Split('.'))
            {
                if (n is null) return null;
                n = n switch
                {
                    JsonObject o => o.TryGetPropertyValue(part, out var c) ? c : null,
                    JsonArray a when int.TryParse(part, out var i) && i >= 0 && i < a.Count => a[i],
                    _ => null
                };
            }
            return n;
        }

        public double Num(string path, double def, double min, double max)
        {
            var v = def;
            if (Node(path) is JsonValue jv && jv.GetValueKind() == JsonValueKind.Number) v = jv.GetValue<double>();
            if (double.IsNaN(v) || double.IsInfinity(v)) v = def;
            if (v < min || v > max) { clamped.Add(MapPath(path)); v = Math.Clamp(v, min, max); }
            return v;
        }

        public bool Bool(string path, bool def) =>
            Node(path) is JsonValue jv && jv.GetValueKind() is JsonValueKind.True or JsonValueKind.False ? jv.GetValue<bool>() : def;

        /// <summary>역할 이름(영문·숫자·밑줄 40자까지). 그 밖은 기본값.</summary>
        public string Role(string path, string def) =>
            Node(path) is JsonValue jv && jv.GetValueKind() == JsonValueKind.String
            && jv.GetValue<string>() is { Length: > 0 and <= 40 } v && v.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') ? v : def;

        public string Str(string path, string def, params string[] allowed) =>
            Node(path) is JsonValue jv && jv.GetValueKind() == JsonValueKind.String && allowed.Contains(jv.GetValue<string>())
                ? jv.GetValue<string>() : def;
    }
}
