using System.Reflection;
using Gravity.Spawn;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Server;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Profile;
using SPTarkov.Server.Core.Services.Server;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Utils;

namespace Gravity.Core;

/// <summary>서버 데이터가 다 올라온 뒤 한 번: 설정·감지·맵 정보 준비, 패치 켜기.</summary>
[Injectable(TypePriority = OnLoadOrder.PostLoad + 1)]
public class GravityLoader(
    ISptLogger<GravityLoader> logger, ModHelper modHelper, LocationTable locations,
    PmcConfig pmcConfig, BotConfig botConfig, ProfileActivityService activity, SeasonalEventService seasonal, JsonUtil json,
    TemplateTable templates, BotTable bots, GlobalTable globals, SPTarkov.Server.Core.Models.Spt.Tables.TradersTable traders, SPTarkov.Server.Core.Services.Locales.LocaleService locales,
    SPTarkov.Server.Core.Utils.Cloners.ICloner cloner, SPTarkov.Server.Core.Services.Bot.BotInventoryContainerService containers,
    SPTarkov.Server.Core.Helpers.Bot.BotGeneratorHelper botHelper, SPTarkov.Server.Core.Helpers.Bot.BotWeaponGeneratorHelper weaponHelper, IServiceProvider services,
    SPTarkov.Server.Core.Helpers.Profile.ProfileHelper profiles, IReadOnlyList<SPTarkov.Server.Core.Models.Spt.Mod.SptMod> mods) : IOnLoad
{
    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        try { L.Use(locales.GetDesiredServerLocale()); } catch { /* 윈도우 언어 그대로 */ }
        GravityBoot.Ensure(modHelper, mods);
        Gravity.Gear.GearSample.Services = services;
        var paths = GravityBoot.Paths!;
        GravityWebPaths.Paths = paths;
        var store = GravityBoot.Store!;
        var load = GravityBoot.Load!;
        if (!load.Ok) logger.Warning($"{GravityInfo.Tag} {load.Error}");
        var detect = GravityBoot.Detect!;

        var catalog = new MapCatalog();
        catalog.Build(locations, pmcConfig, botConfig);

        // 0.6 진단: 로그 수준(diag.log)은 저장된 설정을 그때그때 읽는다. 경고·알림은 최근 목록(웹)에도 남긴다.
        DiagLog.Level = () => store.Current.DiagOrDefault.Log;
        DiagLog.ReportsDir = paths.ReportsDir;
        var library = new PresetLibrary(paths.PresetsFile, paths.BackupDir);
        library.Load();
        if (library.LoadWarning != null) logger.Warning($"{GravityInfo.Tag} {library.LoadWarning}");
        var orbitVer = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name is "Orbit.Server" or "ORBIT.Server")?.GetName().Version?.ToString(3);
        string? orbitJson = null;
        if (detect.Orbit && detect.OrbitFolder != null)
            try
            {
                var f = Path.Combine(GravityBoot.ModsDir!, detect.OrbitFolder, "config.json");
                if (File.Exists(f)) orbitJson = File.ReadAllText(f);
            }
            catch (Exception ex) { logger.Warning($"{GravityInfo.Tag} {L.T("ORBIT 설정을 못 읽음(기본값으로 맞춤)", "Could not read the ORBIT config (using defaults)")}: {ex.Message}"); }
        var orbit = OrbitInfo.Parse(detect.Orbit, orbitVer, orbitJson);

        GravityRuntime.Instance = new GravityRuntime(store, catalog, detect, DiagLog.Warn(m => logger.Warning(m)), DiagLog.Info(m => logger.Info(m)))
        {
            Orbit = orbit,
            Library = library,
            BossProgress = Gravity.Spawn.BossProgress.Load(Path.Combine(paths.ConfigDir, "boss-progress.json")),
            Verbose = DiagLog.Verbose(m => logger.Info(m)),
            CurrentBase = id => locations.GetLocation(id)?.Base,
            GameBotCap = (int)globals.Configuration.MaxBotsAliveOnMap,
            LevelOf = sid => profiles.GetPmcProfile(FikaMatchPatch.LevelSession(sid))?.Info?.Level,
            BtrTable = templates.LocationServices?.BtrServerSettings?.ServerMapBTRSettings,
            CloneBase = id => locations.GetLocation(id)?.Base is { } b ? cloner.Clone(b) : null,
            MaxBotCap = botConfig.MaxBotCap,
            BotCfg = botConfig,
            ActiveEvents = () =>
            {
                var types = seasonal.GetActiveEvents().Select(e => e.Type).ToHashSet();
                // 5.0: 새해·만우절 이벤트 종류가 없어졌다(크리스마스가 12/31까지) → 항상 꺼진 것으로 본다.
                bool af = false, ny = false;
                bool hw = types.Contains(SeasonalEventType.Halloween), xm = types.Contains(SeasonalEventType.Christmas);
                return (af || hw, af || xm || ny, ny && !xm, af && !hw && !xm && !ny);
            }
        };
        // 0.4: 팩션 모드 설정·SPT 원본 PMC 지문(읽기 전용). SPT_Data는 user/mods에서 두 단계 위.
        var sptData = new[] { Path.Combine(GravityBoot.ModsDir!, "..", "..", "SPT_Data"), Path.Combine(AppContext.BaseDirectory, "SPT_Data") }
            .Select(Path.GetFullPath).FirstOrDefault(Directory.Exists);
        // 1.0.6 주간 보스: SPT(PostDbLoadService, 이 모드보다 먼저 실행)가 고른 보스를 같은 공식으로 알아 두고 해골 표시를 설정에 맞춘다.
        if (botConfig.WeeklyBoss is { } wb)
        {
            GravityRuntime.Instance.Weekly = Gravity.Spawn.WeeklyBoss.Detect(wb.Enabled, wb.BossPool, wb.ResetDay, DateTime.Today, id => locations.GetLocation(id)?.Base);
            GravityRuntime.Instance.ApplyWeeklyFlag();
            if (GravityRuntime.Instance.Weekly is { } wk)
                logger.Info($"{GravityInfo.Tag} " + L.T($"이번 주 보스 {wk.Role} · {wk.Map} — Gravity 주간 보스 {(store.Current.WeeklyBoss ? "켜짐(100%)" : "꺼짐(Gravity 확률, 해골 표시 끔)")}",
                    $"weekly boss {wk.Role} · {wk.Map} — Gravity weekly boss {(store.Current.WeeklyBoss ? "on (100%)" : "off (Gravity chance, skull hidden)")}"));
        }
        GravityRuntime.Instance.Factions = Gravity.Factions.FactionData.Load(GravityBoot.ModsDir!, sptData, ConfigModel.KnownMaps,
            t => json.Deserialize<List<SPTarkov.Server.Core.Models.Eft.Common.BossLocationSpawn>>(t), m => logger.Warning($"{GravityInfo.Tag} {m}"),
            id => SeasonBackport.ShippedBase(sptData, id));
        var fd = GravityRuntime.Instance.Factions;
        var active = catalog.DiscoverVariants(detect,
            id => SeasonBackport.ShippedBase(sptData, id),
            raw => json.Deserialize<SPTarkov.Server.Core.Models.Eft.Common.LocationBase>(raw));
        GravityRuntime.Instance.ActiveVariants = active;
        // 2.0.0 Classic Maps: 원본이 걸린 채 시작하므로 위 비교로는 안 잡힌다 → 그 모드에 물어 판을 고를 수 있는 맵을 더한다(등록은 PostLoad, 여기는 그 다음).
        if (detect.ClassicMaps)
        {
            ClassicMapsLink.Bind(services);
            GravityRuntime.Instance.UseClassicMaps();
            if (ClassicMapsLink.Status != "ok")
                logger.Warning($"{GravityInfo.Tag} {L.T("Classic Maps 연결이 완전하지 않음(원본·클래식 구분은 됨)", "Classic Maps link is incomplete (shipped/classic is still told apart)")}: {ClassicMapsLink.Status}");
        }
        // 1.0: SVM 추가 레이드 시간(사용 중인 프리셋)을 웹 맵 정보에 반영
        // 2.0.0: 5.0판 SVM일 때만(4.1판 폴더는 로드되지 않아 레이드 시간을 안 늘림)
        var svmDir = detect.SvmFolder == null ? null : Path.Combine(GravityBoot.ModsDir!, detect.SvmFolder);
        var svm50 = Gravity.Events.EventControl.IsSpt50Build(svmDir);
        var svmAdd = svm50 ? Gravity.Events.EventControl.ReadSvmRaidMinutes(svmDir) : 0;
        Gravity.Events.GravityEventLoader.SvmUse = svm50 ? Gravity.Events.EventControl.ReadSvmUse(svmDir) : null;
        if (svmAdd > 0)
        {
            catalog.ApplySvmRaidTime(svmAdd, id =>
            {
                if (SeasonBackport.ShippedBase(sptData, id) is not { } text) return null;
                var b = json.Deserialize<SPTarkov.Server.Core.Models.Eft.Common.LocationBase>(text);
                return b?.EscapeTimeLimit is { } e ? (int)Math.Round(e) : null;
            });
            logger.Info($"{GravityInfo.Tag} " + L.T($"SVM 추가 레이드 시간 +{svmAdd}분 반영", $"SVM extra raid time +{svmAdd} min applied"));
        }
        if (catalog.AutomaticVariants.Count > 0)
            logger.Info($"{GravityInfo.Tag} {L.T("자동 감지된 변형 맵", "Auto-detected map variants")}: {string.Join(", ", catalog.AutomaticVariants)}");
        foreach (var m in catalog.All.Where(m => m.HasVariant && m.OriginalPmcZones == null))
            logger.Warning($"{GravityInfo.Tag} {m.Id}: {L.T("SPT 원본 구역을 못 읽어 웹의 원본 배치 편집을 비활성화합니다", "could not read the SPT original zones; original-layout zone editing is disabled in the web UI")}");
        if (sptData == null) logger.Warning($"{GravityInfo.Tag} {L.T("SPT_Data 폴더를 못 찾아 다른 모드 PMC 구분·랩 (연구소) 게이트 복원을 끕니다", "SPT_Data folder not found; other-mod PMC detection and Labs gate restore are off")}");
        // 1.1.0(#67) BTR 빈도: 켠 경우 서버 시작 때도 한 번(레이드마다 다시 맞춘다).
        if (store.Current.SpawnModule && !detect.SpawnLocked) Gravity.Spawn.BtrControl.Apply(GravityRuntime.Instance.BtrTable, store.Current.Btr);
        RaidStartPatch.Activity = activity;
        // 1.1.0 RUAF 검문소 반경: RUAF가 클라에 보내는 메모리 설정을 레이드 시작 때 웹 값으로(0 = RUAF 값).
        if (detect.Ruaf)
        {
            Gravity.Factions.RuafLink.Bind(services);
            if (Gravity.Factions.RuafLink.Status != "ok")
                logger.Info($"{GravityInfo.Tag} {L.T("RUAF 검문소 반경은 RUAF 값 그대로", "RUAF checkpoint radius left to RUAF")}: {Gravity.Factions.RuafLink.Status}");
        }
        new RaidStartPatch().Enable();
        if (FikaMatchPatch.FindType() != null)
            try { new FikaMatchPatch().Enable(); }
            catch (Exception ex) { logger.Warning($"{GravityInfo.Tag} {L.T("Fika 매치 정보를 못 읽음(지난 판 진영을 쓸 수 있음)", "Could not hook Fika match creation")}: {ex.Message}"); }
        PmcHostilityPatch.Donor = () => locations.GetLocation(PmcHostility.DonorMap)?.Base;
        PmcHostilityPatch.Info = DiagLog.Info(m => logger.Info(m));
        PmcHostilityPatch.Warn = DiagLog.Warn(m => logger.Warning(m));
        // 2.0.7: 같은 설정 화면을 가진 SAIN zzap이 있으면 봇끼리의 관계는 SAIN이 정한다. 원작 SAIN(5.0.0-rc4 이상)이면 사용자가 고를 때만 Gravity가 정한다.
        HostilityOwner.Current = HostilityOwner.Detect(AppDomain.CurrentDomain.GetAssemblies());
        PmcHostilityPatch.Plan = () => store.Current.Hostility;
        PmcHostilityPatch.HandedOver = () => HostilityOwner.Current == HostilityOwner.Sain && !store.Current.HostilityOverSain;
        if (HostilityOwner.Current != HostilityOwner.Zzap) new PmcHostilityPatch().Enable();
        HostilityMeta.Defaults = () =>
        {
            if (services.GetService(typeof(SPTarkov.Server.Core.Services.InRaid.LocationLifecycleService)) is not { } life) return [];
            var step = life.GetType().GetMethod("AdjustBotHostilitySettings", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            PmcHostilityPatch.Preview = true;
            try { return FactionHostility.Defaults(catalog.All.Select(m => locations.GetLocation(m.Id)?.Base), l => step?.Invoke(life, [l]), bots); }
            finally { PmcHostilityPatch.Preview = false; }
        };
        new DarkLabPatch().Enable();
        GravityRuntime.Instance?.RollDarkLab(); // 서버 시작 직후 첫 목록도 설정을 따르게

        // 0.5 장비: 아이템 정보·자동 티어(읽기만)와 봇 생성 패치. APBS가 있으면 패치를 걸지 않는다(GearRuntime.Active도 잠금).
        try
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var (vanilla, vanillaAmmo) = Gravity.Gear.GearItemsBuilder.ReadVanilla(sptData);
            Gravity.Gear.GearRuntime.VanillaAmmo = vanillaAmmo;
            var vanillaCustom = Gravity.Gear.GearItemsBuilder.VanillaCustomizationIds(sptData);
            var suitLevels = Gravity.Gear.GearItemsBuilder.VanillaSuitLevels(sptData);
            var suitPrices = Gravity.Gear.GearItemsBuilder.VanillaSuitPrices(sptData);
            // 이름표는 아이템 목록보다 먼저: 목록을 만들 때 'DO NOT USE' 이름을 읽어 막는다(나중에 넣으면 첫 목록에서 하나도 안 막힘)
            Gravity.Gear.GearRuntime.Locale = lang => locales.GetLocaleDb(lang);
            Gravity.Gear.GearRuntime.Builder = () => Gravity.Gear.GearItemsBuilder.Build(templates, bots, vanilla, GravityBoot.ModsDir,
                globals.ItemPresets.Values.Where(x => x.Encyclopedia.HasValue && x.Items != null).Select(x => (x.Encyclopedia!.Value.ToString(), x.Items!.Select(i => i.Template.ToString()))),
                vanillaCustom, suitLevels, Gravity.Gear.GearItemsBuilder.SuitOffers(traders.Values, templates), suitPrices,
                Gravity.Gear.GearItemsBuilder.TraderLevels(traders.Values));
            Gravity.Gear.GearRuntime.Items = Gravity.Gear.GearRuntime.Builder();
            Gravity.Gear.GearRuntime.ExpTable = Gravity.Gear.GearItemsBuilder.ExpTable(globals);
            try { Gravity.Gear.GearRuntime.BotBase = Gravity.Gear.BotBaseCatalog.Build(bots.Types.Select(kv => new KeyValuePair<string, SPTarkov.Server.Core.Models.Eft.Common.Tables.BotType?>(kv.Key.ToString(), kv.Value))); }
            catch (Exception ex) { logger.Warning($"{GravityInfo.Tag} bot base preview: {ex.Message}"); }
            Gravity.Gear.GearRuntime.Activity = activity;
            Gravity.Gear.GearRuntime.OrbitInstalled = orbit.Installed;
            Gravity.Gear.GearPreview.BotTypes = () => bots.Types.Keys.ToList();
            Gravity.Gear.GearVariants.Source = role => bots.Types.GetValueOrDefault(role.ToLowerInvariant());
            Gravity.Gear.GearRuntime.Templates = templates.Items;
            Gravity.Gear.GearRuntime.CustomizationIds = (templates.Customization ?? new()).Keys.ToHashSet();
            Gravity.Gear.GearRuntime.BuildExtraPools(templates.Items);
            Gravity.Gear.GearRuntime.Containers = containers;
            // APBS가 있으면 장비 패치를 아예 걸지 않는다. 걸어만 둬도 Harmony_Profiles(PBT)가 봇 레벨 함수에
            // 다른 모드 패치가 있다고 보고 APBS 커리어 연동을 끈다(1.0.1).
            if (!detect.GearLocked)
            {
                new Gravity.Gear.GearLevelPatch().Enable();
                new Gravity.Gear.GearFilterPatch().Enable();
                new Gravity.Gear.GearPlatePatch().Enable();
                new Gravity.Gear.GearBotPatch().Enable();
                new Gravity.Gear.GearDynamicModPatch().Enable();
                new Gravity.Gear.GearModPoolPatch().Enable();
                new Gravity.Gear.GearScopeRoutePatch().Enable();
                new Gravity.Gear.GearItemDbModPatch().Enable();
                new Gravity.Gear.GearDynamicGearPatch().Enable();
                new Gravity.Gear.GearLootPatch().Enable();
                new Gravity.Gear.GearUnheardPatch().Enable();
                // 1.1.0 무기 화면: 부품 개수 제한·밤 손전등·대용량 탄창·낱개 탄약(설정이 꺼져 있으면 패치는 아무것도 안 바꿈)
                Gravity.Gear.GearMagPatch.Helper = botHelper;
                Gravity.Gear.GearMagPatch.MagHelper = weaponHelper;
                new Gravity.Gear.GearModLimitPatch().Enable();
                new Gravity.Gear.GearEquipModPatch().Enable();
                new Gravity.Gear.GearLightPatch().Enable();
                new Gravity.Gear.GearMagPatch().Enable();
                // 2.0.6 칸마다 받는 물건이 다른 조끼·가방·벨트(약 칸·수류탄 칸)를 게임 규칙대로 채운다
                Gravity.Gear.GridLimits.Templates = templates.Items;
                new Gravity.Gear.GridAllowedPatch().Enable();
                new Gravity.Gear.GridSkipPatch().Enable();
                // 1.0.7 PackNStrap 벨트: 벨트 아이템이 있을 때만 건다(없으면 완장·탄창 칸은 SPT 그대로).
                var belts = Gravity.Gear.GearBelts.All(Gravity.Gear.GearRuntime.Items).Count();
                if (belts > 0)
                {
                    new Gravity.Gear.GearBeltEquipPatch().Enable();
                    new Gravity.Gear.GearBeltSlotsPatch().Enable();
                    var bs = store.Current.Gear;
                    int locked = bs is { Module: true, Belts: { On: true, Unlootable: true } }
                        ? Gravity.Gear.GearBelts.MarkUnlootable(templates.Items, Gravity.Gear.GearRuntime.Items) : 0;
                    logger.Info($"{GravityInfo.Tag} " + L.T($"PackNStrap 벨트 {belts}개: 봇 완장 칸·탄창 칸 연동" + (locked > 0 ? $", 봇 벨트 줍기 막음 {locked}개" : ""),
                        $"PackNStrap belts {belts}: bot armband slot + magazine storage" + (locked > 0 ? $", bot belts unlootable ({locked})" : "")));
                }
            }
            var gi = Gravity.Gear.GearRuntime.Items;
            logger.Info($"{GravityInfo.Tag} " + L.T($"장비 자료: 아이템 {gi.Info.Count}개, 장비 칸 {gi.SlotTier.Count}개, 모드 아이템 무기 {gi.ModWeapons.Count}·장비 {gi.ModEquipment.Count}·부품 {gi.ModAttachments.Count}·옷 {gi.Clothing.Count}",
                $"Gear data: {gi.Info.Count} items, {gi.SlotTier.Count} gear slots, mod items: {gi.ModWeapons.Count} weapons · {gi.ModEquipment.Count} gear · {gi.ModAttachments.Count} attachments · {gi.Clothing.Count} clothes") + $""
                + (vanilla == null ? L.T(" (SPT 원본 목록 없음: 모드 구분 끔)", " (no SPT original list: mod-item split off)") : "") + $", {sw.ElapsedMilliseconds}ms"
                + (detect.GearLocked ? L.T(" / APBS 감지로 장비 모듈 잠금", " / gear module locked (APBS detected)") : ""));
        }
        catch (Exception ex) { logger.Warning($"{GravityInfo.Tag} {L.T("장비 모듈 준비 실패, 장비는 SPT 기본", "Gear module failed to start; gear stays SPT default")}: {ex.Message}"); }

        logger.Info($"{GravityInfo.Tag} {GravityInfo.Version} " + L.T($"로드: 맵 {catalog.All.Count}개, 설정 {(store.RawState == null ? "기본값" : "저장본")}, 웹 /gravity/",
            $"loaded: {catalog.All.Count} maps, settings {(store.RawState == null ? "default" : "saved")}, web /gravity/"));
        var found = new List<string>();
        if (detect.Abps) found.Add(L.T("ABPS(스폰 모듈 잠금)", "ABPS (spawn module locked)"));
        if (detect.Apbs) found.Add("APBS");
        if (detect.Svm) found.Add("SVM");
        if (detect.Orbit) found.Add(orbit.ConfigRead
            ? $"ORBIT{(orbit.Version != null ? " " + orbit.Version : "")}" + (orbit.Limiter
                ? L.T($"(봇 재우기 켬, 깨우는 거리 {orbit.WakeDistance:0}m)", $"(bot sleeping on, wake distance {orbit.WakeDistance:0}m)")
                : L.T("(봇 재우기 끔)", "(bot sleeping off)"))
            : L.T("ORBIT(설정 파일 못 읽음)", "ORBIT (config not readable)"));
        if (detect.Sain) found.Add(HostilityOwner.Current == HostilityOwner.Gravity || PmcHostilityPatch.HandedOver?.Invoke() == false && HostilityOwner.Current == HostilityOwner.Sain
            ? "SAIN" : L.T("SAIN(봇끼리의 적대 관계는 SAIN이 정함)", "SAIN (decides who bots fight)"));
        if (detect.Ruaf) found.Add("RUAF");
        if (detect.Untar) found.Add("UNTAR");
        if (detect.BlackDiv) found.Add("BlackDiv");
        if (detect.QuestingBots)
        {
            found.Add(detect.SpawnLocked ? L.T("QuestingBots(설정에 따라 스폰 잠금)", "QuestingBots (spawns locked by setting)") : L.T("QuestingBots(중복 스폰 주의)", "QuestingBots (watch for double spawns)"));
            DiagLog.Warn(m => logger.Warning(m))($"{GravityInfo.Tag} {L.T("Questing Bots의 PMC/플레이어 스캐브 스폰을 끄지 않으면 봇이 두 배로 나올 수 있습니다", "Turn off Questing Bots' PMC/player-scav spawning or bots may spawn twice")}");
        }
        if (detect.PackNStrap) found.Add(detect.GearLocked ? "PackNStrap" : L.T("PackNStrap(봇 벨트 연동)", "PackNStrap (bot belts)"));
        if (SeasonBackport.Installed)
        {
            found.Add(L.T("Season Backport(End of the Line·포보디르)", "Season Backport (End of the Line, Povadyr)"));
            if (SeasonBackport.ShippedBase(sptData, SeasonBackport.MapId) == null)
                logger.Warning($"{GravityInfo.Tag} {L.T("Season Backport의 맵 자료를 못 읽음: 일부 맵이 다른 배치로 잘못 보일 수 있습니다", "Could not read Season Backport's map files; some maps may be shown as changed by another mod")}");
        }
        else if (SeasonBackport.Present)
            found.Add(L.T("Season Backport(End of the Line과 포보디르는 이 판에서 손대지 않음)", "Season Backport (End of the Line and Povadyr are left alone in this version)"));
        if (detect.VariantMaps.Count > 0) found.Add(L.T("변형 맵 ", "map variants ") + string.Join(", ", detect.VariantMaps.Select(kv => $"{kv.Key}({string.Join("·", kv.Value)})")));
        if (found.Count > 0) { logger.Info($"{GravityInfo.Tag} {L.T("감지", "Detected")}: {string.Join(", ", found)}"); DiagLog.Remember("INFO", L.T("감지: ", "Detected: ") + string.Join(", ", found)); }
        if (detect.Ruaf || detect.BlackDiv)
            logger.Info($"{GravityInfo.Tag} " + L.T($"팩션 자료: RUAF 맵 {fd.Ruaf.Count}개, BlackDiv 맵 {fd.BlackDivMaps.Count}개, 랩 (연구소) 게이트 원본 {fd.LabGateVanilla.Values.Sum(v => v.Count)}개, PMC 지문 맵 {fd.SptPmc.Count}개",
                $"Faction data: RUAF {fd.Ruaf.Count} maps, BlackDiv {fd.BlackDivMaps.Count} maps, {fd.LabGateVanilla.Values.Sum(v => v.Count)} original Labs gate entries, PMC fingerprints {fd.SptPmc.Count} maps"));
        return Task.CompletedTask;
    }
}

/// <summary>웹 리스너가 쓸 경로(로더가 채움).</summary>
public static class GravityWebPaths
{
    public static GravityPaths? Paths { get; set; }
}
