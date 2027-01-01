using System.Collections.Concurrent;
using Gravity.Client;
using Gravity.Shared;
using Gravity.Spawn;
using SPTarkov.Server.Core.Models.Eft.Common;

namespace Gravity.Core;

public sealed record LastRaid(DateTime At, string Summary, SpawnPlan? Plan, string? Skipped);

/// <summary>모드 전체가 공유하는 상태(로더가 한 번 채움). 하모니 패치는 정적이라 여기로 접근한다.</summary>
public sealed class GravityRuntime(GravityConfigStore store, MapCatalog catalog, DetectResult detect, Action<string> warn, Action<string> info)
{
    public static GravityRuntime? Instance { get; set; }

    public GravityConfigStore Store { get; } = store;
    public MapCatalog Catalog { get; } = catalog;
    public DetectResult Detect => detect with { LockWithQuestingBots = Store.Current.CompatOrDefault.LockWithQuestingBots };
    public LastRaid? Last { get; private set; }
    public Dictionary<string, int>? MaxBotCap { get; set; }
    public ClientSessions Sessions { get; } = new();
    /// <summary>이번 판에 클라가 받을 설정(맵 id별). 클라가 있는 세션에서 적용했을 때만 채운다.</summary>
    public ConcurrentDictionary<string, ClientRaidSettings> LastClientSettings { get; } = new(StringComparer.OrdinalIgnoreCase);
    public RaidReport? LastReport { get; private set; }
    /// <summary>보고를 받은 시각과, 그때 비교할 계획(같은 맵의 마지막 적용 계획. 없으면 null).</summary>
    public DateTime? LastReportAt { get; private set; }
    public SpawnPlan? LastReportPlan { get; private set; }
    /// <summary>마지막으로 저장한 보고 파일 이름(diag.report). 없으면 null.</summary>
    public string? LastReportFile { get; private set; }
    /// <summary>보고를 받을 때의 원본/변형(다음 판에 바뀌지 않게 따로 둔다).</summary>
    public string? LastReportLayout { get; private set; }
    /// <summary>내 프리셋 저장소(0.6). 시험에서는 null.</summary>
    public PresetLibrary? Library { get; set; }

    public HelloResponse OnHello(string sessionId, HelloRequest r)
    {
        var first = !Sessions.HasClient(sessionId);
        Sessions.Hello(sessionId, r);
        var ok = GravityVersion.Compatible(r.ClientVersion, GravityVersion.Current);
        if (ok) Gravity.Gear.GearRuntime.ClientNvg = true;
        var locked = Detect.SpawnLocked || r.AbpsClient;
        if (first)
        {
            if (!ok) warn($"{GravityInfo.Tag} " + L.T($"클라 플러그인 판({r.ClientVersion})이 서버({GravityVersion.Current})와 맞지 않음", $"client plugin version ({r.ClientVersion}) does not match the server ({GravityVersion.Current})"));
            else info($"{GravityInfo.Tag} {L.T("클라 플러그인 연결", "Client plugin connected")}: {r.ClientVersion}" + (locked ? L.T($" ({Detect.SpawnLockReason ?? "ABPS"} 감지, 스폰 잠금)", $" ({Detect.SpawnLockReason ?? "ABPS"} detected, spawns locked)") : ""));
        }
        return new HelloResponse(GravityVersion.Current, ok, locked);
    }

    public ClientRaidSettings ClientRaidFor(string mapId) =>
        LastClientSettings.TryGetValue((mapId ?? "").ToLowerInvariant(), out var s) && (s.Managed || s.Cap > 0) ? s : ClientSettingsBuilder.Unmanaged(mapId ?? "");

    public void OnReport(RaidReport r)
    {
        LastReport = r;
        LastReportAt = DateTime.Now;
        var plan = Last?.Plan;
        LastReportPlan = plan is not null && string.Equals(plan.MapId, r.MapId, StringComparison.OrdinalIgnoreCase) ? plan : null;
        DiagLog.FlushGear();
        LastReportLayout = LastLayout.GetValueOrDefault(r.MapId ?? "");
        if (Store.Current.DiagOrDefault.Report)
            LastReportFile = DiagLog.SaveReport(r.MapId ?? "map", new
            {
                format = "gravity-raid-report", version = GravityInfo.Version, at = LastReportAt,
                layout = LastReportLayout, summary = LastReportPlan != null ? Last?.Summary : null,
                plan = LastReportPlan, report = r
            }, LastReportAt);
        info($"{GravityInfo.Tag} {L.T("클라 보고", "Client report")} {r.MapId}: {L.T("생성", "spawned")} {string.Join(" ", r.Spawned.Select(kv => $"{kv.Key} {kv.Value}"))}"
            + (r.Dropped.Count > 0 ? $" / {L.T("버림", "dropped")} {string.Join(" ", r.Dropped.Select(kv => $"{kv.Key} {kv.Value}"))}" : "")
            + (r.Killed is { Count: > 0 } k ? $" / {L.T("사망", "killed")} {string.Join(" ", k.Where(kv => kv.Value > 0).Select(kv => $"{kv.Key} {kv.Value}"))}" : "")
            + (r.Extracted is { } x && x.Values.Sum() > 0 ? $" / {L.T("탈출", "extracted")} {string.Join(" ", x.Where(kv => kv.Value > 0).Select(kv => $"{kv.Key} {kv.Value}"))}" + (r.ExtractRefill > 0 ? $"({L.T("보충", "refilled")} {r.ExtractRefill})" : "") : "")
            + $" / {L.T("정리", "sanitized")} {r.Sanitized}"
            + (r.Diag is { Count: > 0 } d ? $" / {L.T("진단", "diag")} {string.Join(" ", d.Select(kv => $"{kv.Key} {kv.Value}"))}" : ""));
    }

    /// <summary>레이드 맵 복제본에 스폰 계획을 적용한다. 적용했으면 true. 예외는 잡아서 원본 유지.</summary>
    /// <summary>SPT 봇 설정(플레이어 스캐브 이름 확률을 판마다 웹 값으로). 시험에서는 null.</summary>
    public SPTarkov.Server.Core.Models.Spt.Config.BotConfig? BotCfg { get; set; }
    /// <summary>1.0.6 SPT가 서버 시작 때 고른 이번 주 보스(SPT 주간 보스가 꺼져 있으면 null).</summary>
    public WeeklyBoss.Pick? Weekly { get; set; }

    /// <summary>맵 선택 화면 해골 표시를 웹 weeklyBoss에 맞춘다(서버 시작·저장 때). 판 확률은 ApplyBosses가 맞춘다.</summary>
    public void ApplyWeeklyFlag()
    {
        try
        {
            if (Weekly is { } w && CurrentBase?.Invoke(w.Map) is { } b) WeeklyBoss.SetFlag(b, w, Store.Current.WeeklyBoss);
        }
        catch (Exception ex) { warn($"{GravityInfo.Tag} weekly boss flag: {ex.Message}"); }
    }

    /// <summary>지금 켜진 SPT 시즌 이벤트(할로윈 계열, 크리스마스 계열). 시험에서는 둘 다 꺼짐.</summary>
    /// <summary>켜진 이벤트. NewYearOnly: 새해만(크리스마스 아님), AprilOnly: 만우절만(할로윈·크리스마스·새해 아님).</summary>
    public Func<(bool Halloween, bool Christmas, bool NewYearOnly, bool AprilOnly)> ActiveEvents { get; set; } = () => (false, false, false, false);

    /// <summary>팩션 모드 설정·SPT 원본 PMC 지문(0.4). 시험에서는 비어 있음.</summary>
    public Gravity.Factions.FactionData Factions { get; set; } = Gravity.Factions.FactionData.Empty;

    /// <summary>마지막 판에 남긴 다른 모드 PMC 항목 수(웹 진단용).</summary>
    public int LastOtherPmc { get; private set; }

    /// <summary>ORBIT 설정에서 읽은 값(0.6). 없으면 None.</summary>
    public OrbitInfo Orbit { get; set; } = OrbitInfo.None;

    /// <summary>지금 맵 표에 걸린 Base(Classic Maps가 판마다 바꿔 끼움). 시험에서는 null.</summary>
    public Func<string, LocationBase?>? CurrentBase { get; set; }
    /// <summary>2.0.0(#167) 게임이 쓰는 맵 동시 봇 상한(globals MaxBotsAliveOnMap). 좀비판 화면에 보여 준다.</summary>
    public int GameBotCap { get; set; }
    /// <summary>1.1.0(#67) SPT BTR 맵 표(templates.locationServices.BTRServerSettings.ServerMapBTRSettings).</summary>
    public Dictionary<string, SPTarkov.Server.Core.Models.Eft.Common.Tables.ServerMapBtrsettings>? BtrTable { get; set; }

    /// <summary>DB Base의 깊은 복제(개발 페이지 시뮬레이션용). 시험에서는 null.</summary>
    public Func<string, LocationBase?>? CloneBase { get; set; }

    /// <summary>자세한 로그(diag.log = verbose일 때만 남음).</summary>
    public Action<string> Verbose { get; set; } = _ => { };

    /// <summary>맵 id → 마지막 판이 원본(original)인지 변형(variant)인지(웹 표시용).</summary>
    public ConcurrentDictionary<string, string> LastLayout { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>이 맵의 지금 판이 변형 배치인지: 변형 모드가 있는 맵이고, 걸린 Base가 변형 쪽임(MapCatalog.IsVariantBase, 판정 54).</summary>
    public bool IsVariant(string id, LocationBase? current) =>
        (ActiveVariants?.Contains(id) ?? Detect.VariantMaps.ContainsKey(id)) && Catalog.IsVariantBase(id, current);

    /// <summary>2.0.0 Classic Maps가 판을 바꿔 끼우는 맵을 등록한다(ClassicMapsLink.Bind 뒤, 서버 시작 때 한 번).</summary>
    public void UseClassicMaps()
    {
        var known = Detect.VariantMaps.Where(kv => kv.Value.Contains(ClassicMapsLink.Label)).Select(kv => kv.Key);
        foreach (var id in (ClassicMapsLink.Managed() ?? known).Where(m => ConfigModel.KnownMaps.Contains(m)))
        {
            Catalog.MarkSwapped(id, CurrentBase == null ? null : ClassicMapsLink.Peek(id, CurrentBase));
            (ActiveVariants ??= new(StringComparer.OrdinalIgnoreCase)).Add(id);
        }
    }

    /// <summary>변형 모드가 실제로 배치를 바꾼 맵(서버 시작 때 SPT 원본과 비교). null이면 감지 목록 그대로(시험).</summary>
    public HashSet<string>? ActiveVariants { get; set; }

    /// <summary>클라 플러그인이 붙어 있고 판이 맞는지(마지막 Hello 기준, 개발 페이지용).</summary>
    public bool AnyCompatibleClient => Sessions.LastVersion is { } v && GravityVersion.Compatible(v, GravityVersion.Current);

    /// <summary>스폰을 건너뛸 이유(레이드·개발 페이지 공통). 적용하면 null.</summary>
    public string? SkipReason(GravityConfig cfg, string id, LocationBase? current, bool abpsClient = false)
    {
        if (!cfg.SpawnModule) return L.T("스폰 모듈 꺼짐", "spawn module off");
        if (Detect.SpawnLocked || abpsClient) return L.T($"{Detect.SpawnLockReason ?? "ABPS"} 감지로 잠김", $"locked ({Detect.SpawnLockReason ?? "ABPS"} detected)");
        if (!Catalog.TryGet(id, out _)) return L.T("모르는 맵(커스텀 맵은 건드리지 않음)", "unknown map (custom maps are left alone)");
        var variant = IsVariant(id, current);
        var ms = cfg.MapFor(id);
        if (variant ? !ms.Variant : !ms.Original)
            return variant
                ? L.T($"변형 맵({string.Join("·", Detect.VariantMaps.GetValueOrDefault(id) ?? ["자동 감지"])})에 Gravity 적용 꺼짐", $"Gravity is off for the map variant ({string.Join("·", Detect.VariantMaps.GetValueOrDefault(id) ?? ["auto-detected"])})")
                : L.T("이 맵은 Gravity 적용 꺼짐", "Gravity is off for this map");
        return null;
    }

    /// <summary>팩션의 웹 관리 선택이 최종값이다. 옛 respectTakeover는 읽기 호환만 유지한다.</summary>
    public GravityConfig EffectiveConfig(GravityConfig cfg) => cfg;

    public GravityConfig ConfigForLayout(GravityConfig cfg, string id, LocationBase? current)
    {
        var variant = IsVariant(id, current);
        // 구역 칸: zones = 서버 시작 때 걸려 있던 배치, zonesAlt = 다른 배치. Classic Maps 맵은 원본이 걸려 있던 배치라 반대로 넘긴다.
        var c = cfg.ForLayout(id, Catalog.IsSwapped(id) ? !variant : variant, ActiveVariants?.Contains(id) ?? Detect.VariantMaps.ContainsKey(id));
        if (!variant || Detect.VariantMaps.GetValueOrDefault(id) is not { } labels) return c;
        // 다른 모드가 Classic Maps에 올린 판이면 그 판의 보스는 Classic Maps가 맡지 않는다.
        if (Catalog.IsSwapped(id) && ClassicMapsLink.Installed(id) is { } word && word != ClassicMapsLink.Classic) return c;
        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (label, map, roles) in ModDetector.VariantBossOwners)
            if (string.Equals(map, id, StringComparison.OrdinalIgnoreCase) && labels.Contains(label)) keep.UnionWith(roles);
        return keep.Count == 0 ? c : c with { BossKeepRoles = keep };
    }

    /// <summary>한 판 계산 결과(복제본에 이미 적용됨).</summary>
    public sealed record RaidBuild(SpawnPlan Plan, MapInfo Info, string? PmcWhy, string? ScavNote, int OtherPmc, string? FacNote, string? EvNote);

    /// <summary>
    /// 복제본 loc에 스폰 계획·팩션·보스·이벤트를 적용한다(바깥 상태는 안 바꿈 — 레이드와 개발 페이지 시뮬레이션이 같이 쓴다).
    /// </summary>
    /// <summary>1.1.0 보스 점증·점감 상태(config/boss-progress.json, 로더가 읽음).</summary>
    public Gravity.Spawn.BossProgress BossProgress { get; set; } = new();

    /// <param name="realRaid">실제 레이드 시작이면 true: 보스 점증·점감을 굴리고 저장한다(미리 보기·시뮬레이션은 false).</param>
    public RaidBuild BuildRaid(string id, LocationBase loc, GravityConfig cfg, MapInfo info, int raidSec, int simStart, int s, bool hasClient, bool scavRaid, bool realRaid = false, int? playerLevel = null)
    {
        // 2.0.2 PMC 난이도 정하는 방법: 레벨을 모르면(미리 보기) 가장 최근 레이드의 레벨, 그것도 없으면 1.
        var diff = Gravity.Spawn.SpawnDiff.Resolve(cfg.SpawnFor(id), cfg.Gear, playerLevel ?? LastPlayerLevel, !Detect.GearLocked);
        var plan = SpawnPlanner.Plan(cfg, info, raidSec, simStart, s, clientAliveCap: hasClient, diff: diff) with { DiffMix = diff };
        // 스캐브: 클라 플러그인이 없으면 바닐라 그대로(웨이브 밖 자동 스폰이 있어 웨이브만 바꿔서는 통제가 안 된다).
        // 클라가 있으면 시작 스캐브(설정한 지연 시각의 묶음)만 서버가 넣고 이후는 클라의 ScavDirector가 맡는다.
        plan = plan with { ScavWaves = hasClient && cfg.MapFor(id).StartScav ? plan.ScavWaves.Where(w => w.IsStart).ToList() : [] };
        // 공장·미궁은 PMC 구역이 없어 클라가 지점을 골라야 한다: 클라가 없으면(미궁은 allowPmcLabyrinth 꺼짐도) Gravity PMC를 넣지 않는다.
        string? pmcWhy = null;
        if (id.StartsWith("factory4") && !hasClient) pmcWhy = L.T("클라 플러그인 없음", "no client plugin");
        else if (id == "labyrinth" && !hasClient) pmcWhy = L.T("클라 플러그인 없음", "no client plugin");
        else if (id == "labyrinth" && !cfg.Spawn.AllowPmcLabyrinth) pmcWhy = L.T("미궁 PMC 꺼짐", "Labyrinth PMCs off");
        if (realRaid && pmcWhy == null && cfg.SpawnFor(id) is { DiffMode: "tier" } ds) Gravity.Gear.GearRuntime.SetDiffTable(id, ds.DiffTiers);
        if (pmcWhy != null) plan = plan with { Groups = [] };
        // 무한 방식: 클라가 있으면 0.1의 촘촘한 PMC 웨이브 대신 시작 분대만 넣고, 이후 PMC는 클라가 RefillGroups로 보충한다(spec 4.6).
        else if (hasClient && cfg.MapFor(id).Style == "infinite") plan = plan with { Groups = plan.Groups.Where(g => g.IsStart).ToList() };
        string? scavNote = null;
        if (scavRaid && plan.Groups.Count > 0)
        {
            var sc = cfg.SpawnFor(id).Scav;
            var frac = raidSec > 0 ? Math.Clamp((raidSec - simStart) / (double)raidSec, 0, 1) : 1;
            var keep = KeepForScavRaid(plan.Groups, sc, s, frac);
            var how = sc.RemainMode switch
            {
                "count" => $"{sc.RemainMin}–{sc.RemainMax}",
                "time" => L.T($"남은 시간 {frac * 100:0}%", $"time left {frac * 100:0}%"),
                _ => $"{sc.PlayerScavRemain:0}%"
            };
            scavNote = " / " + L.T($"스캐브 레이드: PMC 무리 {plan.Groups.Count}개 중 {keep.Count}개 남김({how})",
                $"scav raid: kept {keep.Count} of {plan.Groups.Count} PMC groups ({how})");
            plan = plan with { Groups = keep };
        }
        if (hasClient && cfg.MapFor(id).ScavStyle == "list" && cfg.GravityScavs(id))
        {
            var wl = Client.ClientSettingsBuilder.ScavListDto(cfg.MapFor(id), raidSec);
            scavNote += " / " + L.T($"스캐브 웨이브 목록 {wl.Length}개(총 {wl.Sum(w => w.Min)}~{wl.Sum(w => w.Max)}마리)",
                $"scav wave list {wl.Length} ({wl.Sum(w => w.Min)}–{wl.Sum(w => w.Max)})");
        }
        // 2.0.0: 미궁에 Gravity PMC를 넣지 않는 판(pmcWhy)은 원본 PMC를 남긴다 — SPT 5.0 미궁은 게임 기본 이벤트 PMC가 있다.
        // 공장(클라 없음)은 4.1과 같이 PMC를 비운다.
        // 2.0.0 Classic Maps: 클래식 판에는 그 시절 PMC 줄이 따로 들어 있다 → 원본 목록은 지금 걸린 판에서 읽는다(안 그러면 다른 모드 것으로 남아 겹쳐 나옴).
        var ownPmc = Factions.SptPmc.GetValueOrDefault(id);
        if (ownPmc != null && Catalog.IsSwapped(id) && CurrentBase?.Invoke(id) is { } worn && IsVariant(id, worn))
            ownPmc = Gravity.Factions.FactionData.PmcSigs(worn.BossLocationSpawn);
        var otherPmc = RaidSpawnApplier.Apply(loc, plan, cfg, info, hasClient, ownPmc,
            keepVanillaPmc: pmcWhy != null && id == "labyrinth");
        // 팩션을 보스보다 먼저: 되살린 랩 (연구소) 게이트 레이더도 특수 봇 설정을 받게 한다.
        // 2.0.0: 팩션·스커지 대체 구역은 보스 지점이 있는 PMC 구역만(보스형 봇은 Boss 지점에서만 나온다).
        var bossPmcZones = MapCatalog.BossCapable(loc, info.PmcZones);
        var facNote = Gravity.Factions.FactionRaid.Apply(loc, cfg, id, s, raidSec - simStart, Factions, Detect.Ruaf, Detect.BlackDiv, bossPmcZones, Detect.Untar);
        // 2.0.0 스커지 무리(팩션 화면): 이벤트대로·Gravity 설정·끄기
        if (Gravity.Factions.ScourgeRaid.Apply(loc, cfg.Scourge, id, s, raidSec - simStart, bossPmcZones) is { } scNote)
            facNote = (facNote != null ? facNote + " / " : "") + scNote;
        var gs = BotCfg?.GoonSpawnSystem;
        var goonsAway = GoonRotation.AwayHere(gs?.Enabled ?? false, gs?.LocationPool, id, loc);
        RaidSpawnApplier.ApplyBosses(loc, cfg, id, s, raidSec - simStart, Catalog.BossTemplates, Weekly, realRaid ? BossProgress : null, goonsAway, hasClient);
        if (realRaid && cfg.BossProg.On) BossProgress.Save();
        // 1.0.6: 트리거 스폰(레버·탈출구·게임 이벤트) 조절은 BlackDiv 게이트·특수 봇 처리 뒤에 남은 항목에만.
        var trigChanged = RaidSpawnApplier.ApplyTriggers(loc, cfg, id, Detect.BlackDiv, new Random(s ^ 0x7A19));
        var (hw, xm, ny, af) = ActiveEvents();
        var evNote = Gravity.Events.EventRaid.Apply(loc, cfg, id, s, hw, xm, ny, af, raidSec - simStart);
        if (trigChanged > 0)
            evNote = (evNote != null ? evNote + " / " : "") + L.T($"트리거 스폰 {trigChanged}개 조절", $"adjusted {trigChanged} trigger spawns");
        // 1.0.6 진단: Gravity가 넣은 특수 봇 무리(추가 스폰·원래 없는 맵 복제) 수
        var specAdded = loc.BossLocationSpawn.Count(e => e.SptId == "gravity" && e.BossName is { } bn
            && ConfigModel.SpecialRoles.Values.Contains(bn, StringComparer.OrdinalIgnoreCase));
        if (specAdded > 0)
            evNote = (evNote != null ? evNote + " / " : "") + L.T($"특수 봇 무리 {specAdded}개 넣음", $"added {specAdded} special-bot groups");
        // 상한 표(1.0): 모든 항목을 다 고친 뒤 종류별 상한 무시 표시를 맞춘다(팩션·이벤트·다른 모드 항목 포함)
        Gravity.Spawn.CapApplier.Apply(loc, cfg.SpawnFor(id).CapsOrDefault, Gravity.Factions.FactionRaid.FactionRoleSet(Detect.Ruaf, Detect.BlackDiv, Detect.Untar, cfg));
        return new RaidBuild(plan, info, pmcWhy, scavNote, otherPmc, facNote, evNote);
    }

    private const string Lab = "laboratory";
    private sealed record BlackoutPlan(List<BossLocationSpawn> Bots, LocationBase Base, bool Variant, GravityConfig Cfg);

    /// <summary>
    /// 2.0.0(#167) 블랙아웃판 복제본을 평소 랩 (연구소)처럼 계획할 준비: 블랙 디비전·웨지 항목을 따로 빼 두고, 나머지 항목·웨이브를 평소 랩 DB 것으로 바꾼다
    /// (이벤트가 랩에 넣은 산타·스커지도 같이 온다). 랩이 Gravity 적용 꺼짐이거나 랩 자료가 없으면 null(복제본은 그대로).
    /// </summary>
    private BlackoutPlan? PlanBlackoutAsLab(LocationBase loc, bool abpsClient)
    {
        var now = CurrentBase?.Invoke(Lab);
        var cfg = ConfigForLayout(EffectiveConfig(Store.Current), Lab, now);
        if (now == null || SkipReason(cfg, Lab, now, abpsClient) != null || CloneBase?.Invoke(Lab) is not { } lab) return null;
        var dark = (loc.BossLocationSpawn ?? []).Where(Gravity.Spawn.DarkLabRaid.IsBlackoutBot).ToList();
        loc.BossLocationSpawn = lab.BossLocationSpawn ?? [];
        loc.Waves = lab.Waves;
        return new BlackoutPlan(dark, now, IsVariant(Lab, now), cfg);
    }

    /// <summary>평소 랩 계획이 끝난 블랙아웃판 복제본에 블랙 디비전·웨지를 설정대로 더한다. 로그 한 줄.</summary>
    private string AddBlackoutBots(LocationBase loc, List<BossLocationSpawn> dark, GravityConfig cfg, int raidSec, int seed)
    {
        var normal = loc.BossLocationSpawn ?? [];
        loc.BossLocationSpawn = dark;
        var note = Gravity.Spawn.DarkLabRaid.Apply(loc, cfg.DarkLab, raidSec, seed);
        // 블랙 디비전 팩션이 평소 랩에 넣은 웨지와 겹치면 블랙아웃 웨지만 남긴다
        if (loc.BossLocationSpawn.Any(Gravity.Spawn.DarkLabRaid.IsWedge)) normal = normal.Where(e => !Gravity.Spawn.DarkLabRaid.IsWedge(e)).ToList();
        loc.BossLocationSpawn = [.. normal, .. loc.BossLocationSpawn];
        Gravity.Spawn.CapApplier.Apply(loc, cfg.SpawnFor(Lab).CapsOrDefault, Gravity.Factions.FactionRaid.FactionRoleSet(Detect.Ruaf, Detect.BlackDiv, Detect.Untar, cfg));
        return note;
    }

    /// <summary>2.0.2: 세션 → PMC 레벨(로더가 채움). 난이도를 '내 레벨별'·'봇 티어별'로 정할 때 씀.</summary>
    public Func<string, int?>? LevelOf { get; init; }
    public int LastPlayerLevel { get; private set; } = 1;

    public bool TryApplyToRaid(string name, LocationBase loc, double? simulatedStartSeconds, string? sessionId, int? seed = null, bool scavRaid = false)
    {
        var id = name.ToLowerInvariant();
        var (orgBosses, orgWaves, swapped) = (loc.BossLocationSpawn, loc.Waves, false); // 블랙아웃판 적용이 실패하면 되돌릴 게임 항목
        try
        {
            var cfg = EffectiveConfig(Store.Current);
            LastClientSettings.TryRemove(id, out _);
            if (cfg.SpawnFor(id).DiffMode != "tier") Gravity.Gear.GearRuntime.DiffTables.Clear(); // 방법을 바꿨으면 앞 판의 표를 남기지 않는다
            else if (Gravity.Gear.GearRuntime.GearMap(id) is { } gm) Gravity.Gear.GearRuntime.DiffTables.TryRemove(gm, out _);
            int? playerLevel = null;
            try { playerLevel = sessionId == null ? null : LevelOf?.Invoke(sessionId); } catch { /* 레벨을 못 읽으면 가장 최근 값 */ }
            if (playerLevel is { } pl) LastPlayerLevel = pl;
            // 장비는 스폰 모듈과 따로: 스폰이 잠기거나 꺼진 판에도 이번 판 모드 아이템 묶음을 새로 고른다.
            var gearNote = PrepareGear(seed ?? Random.Shared.Next(1, int.MaxValue), id);
            var abpsClient = Sessions.AbpsClient(sessionId);
            var hasClient = Sessions.HasClient(sessionId);
            // 0.6 맵 변형: 지금 걸린 Base로 원본/변형을 가르고, 맵 정보(구역)도 그 Base에서 다시 계산한다(판정 54·55).
            var current = CurrentBase?.Invoke(id);
            var variant = IsVariant(id, current);
            cfg = ConfigForLayout(cfg, id, current);
            if (Catalog.TryGet(id, out _)) LastLayout[id] = variant ? "variant" : "original";
            // 2.0.0 블랙아웃 랩 (연구소)(#167, 사용자 12-10 "평소 값 + 블랙아웃판"): 평소 랩 설정을 그대로 쓰고 그 위에 블랙 디비전·웨지를 더한다.
            // 구역·지점 이름이 랩과 같아(kb 11.30) 랩의 항목·맵 정보로 계획하고, 레이드 길이(35분)는 블랙아웃판 것을 쓴다.
            var key = id; // 클라가 설정을 묻는 맵 이름(블랙아웃판이면 laboratory_dark)
            List<BossLocationSpawn>? darkBots = null;
            var blackout = id == Gravity.Spawn.DarkLabRaid.MapId && cfg.DarkLab.On && cfg.SpawnModule && !Detect.SpawnLocked && !abpsClient;
            if (blackout && PlanBlackoutAsLab(loc, abpsClient) is { } lab)
            {
                (darkBots, current, variant, cfg) = (lab.Bots, lab.Base, lab.Variant, lab.Cfg);
                swapped = true;
                id = Lab;
            }
            else if (blackout)
            {
                // 랩 (연구소)에 Gravity를 쓰지 않으면 게임 블랙아웃판 그대로 두고 블랙 디비전·웨지 값만.
                var note = Gravity.Spawn.DarkLabRaid.Apply(loc, cfg.DarkLab, (int)Math.Round(loc.EscapeTimeLimit * 60), seed ?? Random.Shared.Next(1, int.MaxValue));
                Gravity.Events.EventCaps.Apply(loc, Gravity.Events.EventCaps.ForRaid(cfg, true));
                // 2.0.0 스커지(Gravity 설정·랩 (연구소) 켬): 블랙아웃판에도 원래 구역으로
                if (Gravity.Factions.ScourgeRaid.Apply(loc, cfg.Scourge, id, seed ?? Random.Shared.Next(1, int.MaxValue),
                        (int)Math.Round(loc.EscapeTimeLimit * 60), []) is { } scNote) note += " / " + scNote;
                info_($"{GravityInfo.Tag} {id}: {note}" + (gearNote != null ? " / " + gearNote : ""));
                Last = new LastRaid(DateTime.Now, $"{id}: {note}", null, null);
                return false; // 클라는 관리하지 않는 레이드로 받는다(레이드 시작 응답의 항목은 그대로 들어감)
            }
            // 2.0.0 할로윈 좀비판: 평소 맵 계획은 쓰지 않고 게임 좀비판 그대로, 타임라인에서 정한 줄만 바꾼다(#167).
            if ((id is Gravity.Events.ZombieMapGate.FactoryEvent or Gravity.Events.ZombieMapGate.LabEvent) && cfg.Events != null && cfg.SpawnModule && !Detect.SpawnLocked && !abpsClient)
            {
                var note = Gravity.Events.ZombieMapGate.ApplyRaid(loc, cfg.Events, seed ?? Random.Shared.Next(1, int.MaxValue), (int)Math.Round(loc.EscapeTimeLimit * 60),
                    id == Gravity.Events.ZombieMapGate.FactoryEvent ? "factory4_day" : "laboratory");
                var zcap = id == Gravity.Events.ZombieMapGate.FactoryEvent ? cfg.Events.ZFactoryCap : cfg.Events.ZLabCap;
                if (zcap > 0)
                {
                    if (hasClient) LastClientSettings[id] = ClientSettingsBuilder.Unmanaged(id, zcap);
                    note += hasClient ? L.T($" / 맵 동시 상한 {zcap}", $" / map bot cap {zcap}") : L.T(" / 맵 동시 상한은 게임 값(클라 플러그인 없음)", " / game bot cap (no client plugin)");
                }
                info_($"{GravityInfo.Tag} {id}: {note}" + (gearNote != null ? " / " + gearNote : ""));
                Last = new LastRaid(DateTime.Now, $"{id}: {note}", null, null);
                return false;
            }
            if (SkipReason(cfg, id, current, abpsClient) is { } why)
            {
                LeaveSpawns(cfg.SpawnModule && !Detect.SpawnLocked);
                return Skip(id, why, gearNote);
            }
            Catalog.TryGet(id, out var info);
            if (current != null && Catalog.InfoFor(id, current) is { } curInfo) info = curInfo;
            _playerScavChance ??= BotCfg?.ChanceAssaultScavHasPlayerScavName;
            if (BotCfg != null) BotCfg.ChanceAssaultScavHasPlayerScavName = (int)Math.Round(cfg.SpawnFor(id).Scav.PscavChance);

            // 복제본의 EscapeTimeLimit(분)는 SVM·스캐브 단축까지 반영된 "남은" 길이다.
            // 스캐브 레이드는 원래 길이(남은 시간 + 시작 지연)로 계획한 뒤 지연보다 이른 항목을 빼고 당긴다(Codex 검토 반영).
            var simStart = (int)Math.Max(0, simulatedStartSeconds ?? 0);
            var raidSec = (int)Math.Round(loc.EscapeTimeLimit * 60) + simStart; // 5.0: double? → double
            var s = seed ?? Random.Shared.Next(1, int.MaxValue);
            var b = BuildRaid(id, loc, cfg, info, raidSec, simStart, s, hasClient, scavRaid, realRaid: true, playerLevel: playerLevel);
            var darkNote = darkBots != null ? AddBlackoutBots(loc, darkBots, cfg, raidSec - simStart, s) : null;
            // 2.0.0(#167) 이벤트 봇마다 정한 상한 방식(상한 표보다 나중에)
            var roleCaps = Gravity.Events.EventCaps.ForRaid(cfg, darkBots != null);
            Gravity.Events.EventCaps.Apply(loc, roleCaps);
            if (Detect.Ruaf) Gravity.Factions.RuafLink.ApplyRadius(cfg.Ruaf is { Managed: true } ru ? ru.CheckpointRadius : 0);
            // 1.1.0(#67) BTR: 레이드 시작 응답이 이 표를 그대로 싣는다(삼림·스트리트·등대).
            Gravity.Spawn.BtrControl.Apply(BtrTable, cfg.Btr);
            var plan = b.Plan;
            LastOtherPmc = b.OtherPmc;
            if (hasClient) LastClientSettings[key] = ClientSettingsBuilder.Build(cfg, info, plan, true, Detect.Ruaf, Detect.BlackDiv, Orbit, Detect.Untar, roleCaps);
            var summary = plan.Summary + (darkNote != null ? " / " + darkNote : "") + (variant ? L.T(" / 변형 맵", " / map variant") : "") + (b.PmcWhy != null ? L.T($" / PMC 항목 안 넣음({b.PmcWhy})", $" / no PMC entries ({b.PmcWhy})") : "") + b.ScavNote
                + (b.OtherPmc > 0 ? L.T($" / 다른 모드 PMC 항목 {b.OtherPmc}개 유지", $" / kept {b.OtherPmc} other-mod PMC entries") : "")
                + (b.FacNote != null ? " / " + b.FacNote : "") + (b.EvNote != null ? " / " + b.EvNote : "") + (gearNote != null ? " / " + gearNote : "");
            Last = new LastRaid(DateTime.Now, summary, plan, null);
            info_($"{GravityInfo.Tag} {summary}");
            foreach (var g in plan.Groups)
                Verbose($"{GravityInfo.Tag} {id} PMC " + L.T($"{(g.IsStart ? "시작" : "웨이브")} {g.TimeSec}초 {(g.Usec ? "USEC" : "BEAR")} {g.Size}명 {g.DifficultyText()}",
                    $"{(g.IsStart ? "start" : "wave")} {g.TimeSec}s {(g.Usec ? "USEC" : "BEAR")} x{g.Size} {g.DifficultyText()}"));
            foreach (var e in loc.BossLocationSpawn ?? [])
                if (e.BossName is { } bn && !MapCatalog.IsPmc(e))
                    Verbose($"{GravityInfo.Tag} {id} " + L.T($"보스·특수 {bn} 확률 {e.BossChance ?? 0:0}% 구역 {(string.IsNullOrEmpty(e.BossZone) ? "(아무 데)" : e.BossZone)} 시각 {e.Time ?? -1:0}",
                        $"boss/special {bn} chance {e.BossChance ?? 0:0}% zone {(string.IsNullOrEmpty(e.BossZone) ? "(any)" : e.BossZone)} time {e.Time ?? -1:0}"));
            return true;
        }
        catch (Exception ex)
        {
            if (swapped) (loc.BossLocationSpawn, loc.Waves) = (orgBosses, orgWaves);
            warn($"{GravityInfo.Tag} {id} {L.T("스폰 적용 실패, 바닐라로 진행", "failed to apply spawns, raid runs vanilla")}: {ex.Message}");
            Last = new LastRaid(DateTime.Now, L.T("실패: ", "Failed: ") + ex.Message, null, ex.ToString());
            return false;
        }
    }

    /// <summary>개발 페이지 한 줄: PMC·스캐브 계획 수와 나올 보스·특수 봇(확률 굴림).</summary>
    public sealed record SimRow(int Pmc, int Scav, string[] Bosses, string[] Specials, string Layout, string[]? Conditional = null);

    /// <summary>시뮬레이션 결과: 줄들과, 실제 레이드라면 건너뛸 이유(없으면 null).</summary>
    public sealed record SimResult(List<SimRow> Rows, string? Skip, bool Client);

    /// <summary>
    /// 이 맵 DB 복제본에 지금 설정을 n번(다른 시드) 적용해 본다(바깥 상태 안 바꿈, 판정 60). 일반 보스·특수 봇은 항목 확률을 굴리고, 이벤트 조건부 항목은 별도 후보로만 표시한다.
    /// 스캐브는 서버 계획 웨이브 인원(최대) + 클라가 있으면 보충 한도(소프트 캡). 맵을 못 찾으면 null.
    /// </summary>
    public SimResult? Simulate(string mapId, int n, int seed0)
    {
        var id = (mapId ?? "").ToLowerInvariant();
        if (CloneBase == null || !Catalog.TryGet(id, out var info)) return null;
        var cfg = EffectiveConfig(Store.Current);
        var hasClient = AnyCompatibleClient;
        var current = CurrentBase?.Invoke(id);
        cfg = ConfigForLayout(cfg, id, current);
        var layout = IsVariant(id, current) ? "variant" : "original";
        var mi = current != null && Catalog.InfoFor(id, current) is { } ci ? ci : info;
        var rows = new List<SimRow>();
        var rnd = new Random(seed0);
        for (int i = 0; i < Math.Clamp(n, 1, 50); i++)
        {
            var loc = CloneBase(id);
            if (loc == null) return null;
            var raidSec = (int)Math.Round(loc.EscapeTimeLimit * 60);
            var b = BuildRaid(id, loc, cfg, mi, raidSec, 0, rnd.Next(1, int.MaxValue), hasClient, false);
            rows.Add(Roll(loc, b, cfg, id, hasClient, layout, rnd));
        }
        return new SimResult(rows, SkipReason(cfg, id, current), hasClient);
    }

    /// <summary>적용한 복제본에서 보스·특수 봇 항목 확률을 굴려 한 줄을 만든다.</summary>
    internal static SimRow Roll(LocationBase loc, RaidBuild b, GravityConfig cfg, string id, bool hasClient, string layout, Random rnd)
    {
        var bosses = new List<string>();
        var specials = new List<string>();
        var conditional = new List<string>();
        foreach (var e in loc.BossLocationSpawn ?? [])
        {
            if (e.BossName is not { } bn || MapCatalog.IsPmc(e)) continue;
            // 이벤트 발동은 계산하지 않습니다. 발동 조건이 붙은100%를 매 레이드 출현으로 세지 않습니다.
            if (!string.IsNullOrWhiteSpace(e.TriggerName) && !e.TriggerName.Trim().Equals("none", StringComparison.OrdinalIgnoreCase))
            {
                if ((e.BossChance ?? 0) > 0) conditional.Add(SimRoleName(bn));
                continue;
            }
            if (rnd.NextDouble() * 100 >= (e.BossChance ?? 0)) continue;
            if (RaidSpawnApplier.BossRoleToId.TryGetValue(bn, out var bid)) bosses.Add(bid);
            else if (ConfigModel.SpecialRoles.FirstOrDefault(kv => kv.Value == bn).Key is { } sid) specials.Add(sid);
            else if (Gravity.Factions.FactionRaid.RuafRoles.Contains(bn)) specials.Add("ruaf");
            else if (Gravity.Factions.FactionRaid.UntarRoles.Contains(bn)) specials.Add("untar");
            else if (Gravity.Factions.FactionRaid.BlackDivRoles.Contains(bn)) specials.Add(bn.Contains("Wedge", StringComparison.OrdinalIgnoreCase) ? "wedge" : "blackdiv");
            else specials.Add(bn);
        }
        // 클라 스캐브 관리 조건은 ClientSettingsBuilder와 같다(랩 (연구소)은 allowScavLab일 때만, 방식과 상관없이).
        var scavManaged = hasClient && cfg.GravityScavs(id);
        var scav = b.Plan.ScavWaves.Sum(w => w.SlotsMax)
            + (!scavManaged ? 0 : cfg.MapFor(id).ScavStyle switch
            {
                "start" => 0,
                "list" => Client.ClientSettingsBuilder.ScavListDto(cfg.MapFor(id), b.Plan.RaidSec).Sum(w => (w.Min + w.Max + 1) / 2),
                _ => cfg.SpawnFor(id).Scav.SoftCap
            });
        return new SimRow(b.Plan.PmcTotal, scav, bosses.Distinct().ToArray(), specials.Distinct().ToArray(), layout, conditional.Distinct().ToArray());
    }

    private static string SimRoleName(string role)
    {
        if (RaidSpawnApplier.BossRoleToId.TryGetValue(role, out var boss)) return boss;
        var special = ConfigModel.SpecialRoles.FirstOrDefault(kv => kv.Value == role).Key;
        if (special is not null) return special;
        if (Gravity.Factions.FactionRaid.RuafRoles.Contains(role)) return "ruaf";
        if (Gravity.Factions.FactionRaid.UntarRoles.Contains(role)) return "untar";
        if (Gravity.Factions.FactionRaid.BlackDivRoles.Contains(role)) return role.Contains("Wedge", StringComparison.OrdinalIgnoreCase) ? "wedge" : "blackdiv";
        return role;
    }

    /// <summary>개발 페이지 "웨이브 표": DB 복제본에 한 번 적용한 계획과 BossLocationSpawn 항목(바깥 상태 안 바꿈).</summary>
    public object? PlanPreview(string mapId, int seed)
    {
        var id = (mapId ?? "").ToLowerInvariant();
        if (CloneBase == null || !Catalog.TryGet(id, out var info)) return null;
        var loc = CloneBase(id);
        if (loc == null) return null;
        var cfg = EffectiveConfig(Store.Current);
        var current = CurrentBase?.Invoke(id);
        cfg = ConfigForLayout(cfg, id, current);
        var mi = current != null && Catalog.InfoFor(id, current) is { } ci ? ci : info;
        var raidSec = (int)Math.Round(loc.EscapeTimeLimit * 60);
        var b = BuildRaid(id, loc, cfg, mi, raidSec, 0, seed, AnyCompatibleClient, false);
        return new
        {
            map = id, layout = IsVariant(id, current) ? "variant" : "original", seed, summary = b.Plan.Summary,
            skip = SkipReason(cfg, id, current), client = AnyCompatibleClient,
            pmcZones = mi.PmcZones, scavZones = mi.ScavZones,
            pmc = b.Plan.Groups, scavWaves = b.Plan.ScavWaves,
            entries = (loc.BossLocationSpawn ?? []).Select(e => new
            {
                role = e.BossName, chance = e.BossChance, zone = e.BossZone, time = e.Time, escorts = e.BossEscortAmount,
                escortType = e.BossEscortType, difficulty = e.BossDifficulty, trigger = e.TriggerName, triggerId = e.TriggerId,
                supports = e.Supports?.Select(sp => new { type = sp.BossEscortType, amount = sp.BossEscortAmount, difficulty = sp.BossEscortDifficulty })
            }).ToList()
        };
    }

    /// <summary>스캐브 레이드: 계획 PMC 무리 중 pct%만 무작위로 남긴다(시드 고정, 반올림, 원래 순서 유지).</summary>
    public static List<PmcGroup> KeepForScavRaid(List<PmcGroup> groups, double pct, int seed) =>
        Keep(groups, (int)Math.Round(groups.Count * Math.Clamp(pct, 0, 100) / 100.0, MidpointRounding.AwayFromZero), new Random(seed ^ 0x5CA7));

    /// <summary>1.0.2: 남김 방식이 "count"면 무리 수를 RemainMin~Max에서 굴린다(있는 무리 수를 넘지 않음).
    /// 1.0.9: "time"이면 남은 레이드 시간 비율(remainFrac, 0~1)만큼 남긴다.</summary>
    public static List<PmcGroup> KeepForScavRaid(List<PmcGroup> groups, ScavSettings sc, int seed, double remainFrac = 1)
    {
        if (sc.RemainMode == "time") return KeepForScavRaid(groups, Math.Clamp(remainFrac, 0, 1) * 100, seed);
        if (sc.RemainMode != "count") return KeepForScavRaid(groups, sc.PlayerScavRemain, seed);
        var rnd = new Random(seed ^ 0x5CA7);
        var n = rnd.Next(Math.Min(sc.RemainMin, sc.RemainMax), Math.Max(sc.RemainMin, sc.RemainMax) + 1);
        return Keep(groups, Math.Min(n, groups.Count), rnd);
    }

    private static List<PmcGroup> Keep(List<PmcGroup> groups, int keep, Random rnd)
    {
        var pick = Enumerable.Range(0, groups.Count).OrderBy(_ => rnd.Next()).Take(keep).ToHashSet();
        return groups.Where((_, i) => pick.Contains(i)).ToList();
    }

    private void info_(string m) => info(m);

    /// <summary>바깥(웹 등)에서 남기는 알림(로그 수준·최근 목록을 따름).</summary>
    public void Note(string m) => info(m);

    /// <summary>장비 모듈이 켜져 있으면 이번 판 상태(모드 아이템 묶음·통계)를 새로 만든다. 요약 한 줄 또는 null.</summary>
    private string? PrepareGear(int seed, string mapId)
    {
        if (Gravity.Gear.GearRuntime.Active() is not { } gear) return null;
        Gravity.Gear.GearRuntime.NewRaid(gear, seed);
        Gravity.Gear.GearRuntime.LogBots = Store.Current.DiagOrDefault.BotLog;
        if (Gravity.Gear.GearRuntime.LogBots) DiagLog.NewGearRaid($"{DateTime.Now:s} {mapId} " + L.T("봇 장비 기록(역할 티어 레벨 주무기 방탄)", "bot gear log (role tier level primary armor)"));
        var gr = Gravity.Gear.GearRuntime.Raid;
        if (!gear.ModsOn) return L.T("장비: Gravity(모드 아이템 꺼짐)", "gear: Gravity (mod items off)");
        return gr.Allowed != null ? L.T($"장비: 모드 아이템 무기 {gr.Weapons}·장비 {gr.Equipment}·부품 {gr.Attachments}", $"gear: mod items {gr.Weapons} weapons · {gr.Equipment} gear · {gr.Attachments} attachments") : L.T("장비: Gravity", "gear: Gravity");
    }

    /// <summary>2.0.9 블랙아웃 랩·좀비판 주사위 눈. 그 맵의 레이드가 시작되면 새로 굴린다(RaidStartPatch).</summary>
    public Gravity.Spawn.MapRolls Rolls { get; init; } = new(Random.Shared);

    /// <summary>2.0.0 맵 목록을 보내기 전에 블랙아웃 랩 (연구소) 여부를 정한다(DarkLabPatch). 바꾼 것은 서버 DB의 랩·블랙아웃판 레벨 칸 두 개뿐.</summary>
    public bool? RollDarkLab()
    {
        try
        {
            var s = Store.Current.DarkLab;
            var r = Gravity.Spawn.DarkLabGate.Roll(CurrentBase?.Invoke("laboratory"), CurrentBase?.Invoke(Gravity.Spawn.DarkLabRaid.MapId), s, Rolls.Now.Dark);
            if (r != null && s.On && s.Chance > 0)
                Verbose($"{GravityInfo.Tag} " + (r.Value ? L.T($"다음 랩 (연구소) 판: 블랙아웃({s.Chance:0}%)", $"next Lab raid: blackout ({s.Chance:0}%)") : L.T($"다음 랩 (연구소) 판: 평소({s.Chance:0}%)", $"next Lab raid: normal ({s.Chance:0}%)")));
            RollZombieMaps(r == true);
            return r;
        }
        catch (Exception ex) { warn($"{GravityInfo.Tag} dark lab roll: {ex.Message}"); return null; }
    }

    /// <summary>웹 진단용: 좀비판 마지막 굴림.</summary>
    public (bool? Factory, bool? Lab) LastZombieRoll { get; private set; }

    /// <summary>2.0.0 할로윈 좀비판(#164): 블랙아웃 굴림 다음에 공장·랩 (연구소) 좀비판을 굴린다. 할로윈이 꺼졌으면 원래대로.</summary>
    private void RollZombieMaps(bool darkOn)
    {
        try
        {
            var ev = Store.Current.Events;
            if (ev == null) return;
            var active = ActiveEvents().Halloween && !Detect.SpawnLocked;
            var r = Gravity.Events.ZombieMapGate.Roll(CurrentBase?.Invoke(Gravity.Events.ZombieMapGate.Factory), CurrentBase?.Invoke(Gravity.Events.ZombieMapGate.FactoryEvent),
                CurrentBase?.Invoke(Gravity.Events.ZombieMapGate.Lab), CurrentBase?.Invoke(Gravity.Events.ZombieMapGate.LabEvent), ev.ZFactory, ev.ZLab, active, darkOn, Rolls.Now.FactoryZombie, Rolls.Now.LabZombie);
            LastZombieRoll = r;
            if (active)
                Verbose($"{GravityInfo.Tag} " + L.T($"다음 판 좀비판: 공장 {(r.Factory == true ? "좀비" : "평소")}({ev.ZFactory:0}%), 랩 (연구소) {(r.Lab == true ? "좀비" : darkOn ? "블랙아웃" : "평소")}({ev.ZLab:0}%)",
                    $"next infected maps: Factory {(r.Factory == true ? "infected" : "normal")} ({ev.ZFactory:0}%), Lab {(r.Lab == true ? "infected" : darkOn ? "blackout" : "normal")} ({ev.ZLab:0}%)"));
        }
        catch (Exception ex) { warn($"{GravityInfo.Tag} infected map roll: {ex.Message}"); }
    }

    /// <summary>서버를 켰을 때의 플레이어 스캐브 이름 확률(Gravity가 처음 바꾸기 전 값).</summary>
    private int? _playerScavChance;

    /// <summary>
    /// 2.0.7: 스폰을 적용하지 않는 판에는 앞 판에서 바꿔 둔 서버 값도 원래대로 돌린다(플레이어 스캐브 이름 확률, RUAF 검문소 반경).
    /// 스폰 기능 자체를 껐거나 잠겼으면 BTR도 SPT 값으로.
    /// </summary>
    private void LeaveSpawns(bool moduleOn)
    {
        if (BotCfg != null && _playerScavChance is { } chance) BotCfg.ChanceAssaultScavHasPlayerScavName = chance;
        if (Detect.Ruaf) Gravity.Factions.RuafLink.ApplyRadius(0);
        if (!moduleOn) Gravity.Spawn.BtrControl.Apply(BtrTable, new Gravity.Spawn.BtrSettings());
    }

    private bool Skip(string id, string why, string? gearNote = null)
    {
        if (gearNote != null) info($"{GravityInfo.Tag} {id}: " + L.T($"스폰 적용 안 함({why})", $"spawns not applied ({why})") + $" / {gearNote}");
        Last = new LastRaid(DateTime.Now, $"{id}: " + L.T($"적용 안 함({why})", $"not applied ({why})") + (gearNote != null ? " / " + gearNote : ""), null, why);
        return false;
    }
}
