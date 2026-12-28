using System.Text.Json.Nodes;
using Gravity.Core;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Server;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;

namespace Gravity.Events;

/// <summary>SVM 프리셋의 이벤트 칸(Raids.RaidEvents).</summary>
public sealed record SvmEvents(bool DisableEvents, bool Christmas, bool Halloween)
{
    public bool TouchesEvents => DisableEvents || Christmas || Halloween;
}

/// <summary>2.0.6 지금 쓰는 SVM 프리셋이 Gravity와 겹치는 것을 바꾸는지(웹 안내용): 보스 확률, PMC, 스캐브 웨이브 교체.</summary>
public sealed record SvmUse(bool Bots, bool Pmc, bool AiOverride);

/// <summary>
/// 0.3 시즌 이벤트 켜고 끄기. SPT는 GameCallbacks 단계(PostDbLoadService)에서 날짜를 보고 이벤트를 DB에 한 번 적용한다.
/// Gravity는 그 직전에 SPT 이벤트 설정(SeasonalEventConfig)만 고친다. DB는 건드리지 않는다.
/// </summary>
public static class EventControl
{
    /// <summary>웹 eventsOwner → 실제 담당(gravity·spt·svm·ppes).</summary>
    /// 2.0.0: PPES는 5.0판이 없어 담당을 맡길 수 없다(저장값 ppes는 Gravity). SVM은 5.0판이 깔려 있고(svm != null — 로더가 5.0판일 때만 읽음)
    /// 프리셋이 이벤트 칸을 쓸 때만 자동·SVM이 SVM으로(4.1과 같은 규칙), 아니면 Gravity. SPT는 그대로.
    public static string ResolveOwner(string owner, bool ppes, SvmEvents? svm) => owner switch
    {
        "spt" => "spt",
        "auto" or "svm" when svm is { TouchesEvents: true } => "svm",
        _ => "gravity"
    };

    /// <summary>2.0.0: 폴더의 DLL이 SPT 5.0 서버를 참조하는지. 4.1판 모드를 5.0에 넣으면 로드되지 않으므로
    /// 그 폴더 설정을 믿고 담당을 넘기면 이벤트가 아무도 안 켜진다 — 5.0판일 때만 SVM 설정을 읽는다.
    /// 2.0.6: 서버 어셈블리 이름은 4.1과 5.0이 같다(SPTarkov.Server.Core). 이름이 아니라 참조한 판(5 이상)으로 가린다.
    /// 전에는 베타 때 이름을 찾아서 정식판용 SVM도 전부 "5.0판 아님"이 되었고, 추가 레이드 시간과 이벤트 칸을 못 읽었다.</summary>
    public static bool IsSpt50Build(string? dir)
    {
        try
        {
            if (dir == null || !Directory.Exists(dir)) return false;
            foreach (var f in Directory.EnumerateFiles(dir, "*.dll", SearchOption.TopDirectoryOnly))
                if (ReferencesSpt50Server(f)) return true;
        }
        catch { /* 못 읽으면 5.0판으로 보지 않음 */ }
        return false;
    }

    private static bool ReferencesSpt50Server(string dll)
    {
        try
        {
            using var stream = File.OpenRead(dll);
            using var pe = new System.Reflection.PortableExecutable.PEReader(stream);
            if (!pe.HasMetadata) return false;
            var md = System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader(pe);
            foreach (var h in md.AssemblyReferences)
            {
                var r = md.GetAssemblyReference(h);
                if (r.Version.Major >= 5 && md.GetString(r.Name) is ("SPTarkov.Server.Core" or "SPTushonka.Server.Core")) return true;
            }
        }
        catch { /* .NET DLL이 아니거나 못 읽음: 다음 파일 */ }
        return false;
    }

    /// <summary>2.0.0 SPT 5.0 베타 버그 우회: 서버는 이름에 "event"가 든 역할을 eventBotMapping으로 기본 역할로 바꾸는데
    /// 스커지 두 역할(자기 봇 자료가 있음)이 표에 없어 역할이 null → BotHelper.GetBotTemplate NRE → 스커지 보스가 안 나온다.
    /// SPT는 58e479e(2026-12-06)에서 "표에 없으면 자기 자신"으로 고침. 여기서는 빠진 칸만 자기 자신으로 채운다(있는 값은 그대로).</summary>
    public static List<string> FixEventBotMapping(SeasonalEventConfig seasonal)
    {
        seasonal.EventBotMapping ??= new Dictionary<string, string>();
        var added = new List<string>();
        foreach (var role in new[] { "bossScourgeEventLab", "followerScourgeEventLab" })
            if (seasonal.EventBotMapping.TryAdd(role, role)) added.Add(role);
        return added;
    }

    /// <summary>2.0.0(#167) 일반 맵 감염(2024년 할로윈 방식) 빼기: 좀비는 좀비 공장·좀비 랩 (연구소)에만. SPT가 이벤트를 적용하기 전에
    /// 일반 맵 감염 비율을 0으로 하면 비명 좀비·좀비 무리·보스 확률 줄이기(ScaleBossChancesByInfection)가 모두 없어진다.
    /// 칸을 지우지 않고 0으로 두는 이유: SPT가 이 표를 globals.LocationInfection(맵 화면의 감염 표시)에도 옮긴다. 몇 칸 바꿨는지 돌려준다.</summary>
    public static int DropMapInfection(SeasonalEventConfig cfg)
    {
        var n = 0;
        foreach (var e in cfg.Events ?? [])
            if (e.Settings?.ZombieSettings?.MapInfectionAmount is { } m)
                foreach (var k in m.Keys.ToList())
                    if (!k.EndsWith("_event", StringComparison.OrdinalIgnoreCase) && m[k] > 0) { m[k] = 0; n++; }
        return n;
    }

    /// <summary>담당이 Gravity일 때 SPT 이벤트 설정을 고친다. 바꾼 내용을 사람이 읽을 줄로 돌려준다.</summary>
    /// <param name="seasonalOutfits">1.1.0 장비 화면 '계절 외형'(gear.seasonal). 끄면 크리스마스 봇 외형 바꾸기를 하지 않는다.</param>
    public static List<string> Apply(SeasonalEventConfig cfg, EventSettings ev, bool seasonalOutfits = true)
    {
        var log = new List<string>();
        var modes = new Dictionary<SeasonalEventType, string>
        {
            [SeasonalEventType.Halloween] = ev.Halloween,
            [SeasonalEventType.Christmas] = ev.Christmas,
            // 5.0: 할로윈 소환이 설정 칸(EnableSummoning)에서 따로 된 이벤트로 바뀌었다 — 소환 끔이면 이벤트를 끈다.
            // 새해(NewYears)·만우절(AprilFools) 이벤트는 5.0에 없다.
            [SeasonalEventType.HalloweenSummon] = ev.Summon ? ev.Halloween : "off",
            // 2.0.0 스커지(5.0 새 이벤트): 켜면 랩 (연구소) 보스·호위와 스커지 퀘스트·퀘스트 아이템이 같이 켜진다.
            [SeasonalEventType.Scourge] = ev.Scourge
        };
        bool anyOn = modes.Values.Any(m => m == "on");
        cfg.EnableSeasonalEventDetection = ev.Detect || anyOn;
        log.Add(L.T($"감지 {(cfg.EnableSeasonalEventDetection ? "켬" : "끔")}", $"detection {(cfg.EnableSeasonalEventDetection ? "on" : "off")}"));

        foreach (var e in cfg.Events)
        {
            if (!modes.TryGetValue(e.Type, out var mode)) continue;
            if (mode == "off") e.Enabled = false;
            else if (mode == "on")
            {
                e.Enabled = true;
                e.StartMonth = 1; e.StartDay = 1; e.EndMonth = 12; e.EndDay = 31;
            }
            var st = e.Settings;
            if (st != null && e.Type == SeasonalEventType.Christmas)
            {
                st.EnableSanta = ev.Santa > 0;
                st.EnableChristmasHideout = ev.Gifts;
                st.AdjustBotAppearances = ev.Snow && seasonalOutfits;
            }
            log.Add($"{e.Name} {mode}{(e.Enabled ? "" : L.T("(꺼짐)", " (off)"))}");
        }

        if (!ev.HalloweenGear && cfg.EventGear.Remove(SeasonalEventType.Halloween)) log.Add(L.T("할로윈 이벤트 장비 끔", "Halloween event gear off"));
        if (!ev.ChristmasGear && cfg.EventGear.Remove(SeasonalEventType.Christmas)) log.Add(L.T("크리스마스 이벤트 장비 끔", "Christmas event gear off"));
        return log;
    }

    /// <summary>
    /// SVM이 지금 쓰는 프리셋(Loader/loader.json의 CurrentlySelectedPreset)의 추가 레이드 시간(Raids.RaidTime, 분).
    /// Raids.EnableRaids가 꺼져 있으면 SVM은 레이드 칸을 적용하지 않으므로 0. 못 읽으면 0.
    /// </summary>
    public static int ReadSvmRaidMinutes(string? svmDir)
    {
        try
        {
            if (svmDir == null) return 0;
            var loader = JsonNode.Parse(File.ReadAllText(Path.Combine(svmDir, "Loader", "loader.json")));
            var preset = loader?["CurrentlySelectedPreset"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(preset) || preset.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return 0;
            var raids = JsonNode.Parse(File.ReadAllText(Path.Combine(svmDir, "Presets", preset + ".json")))?["Raids"];
            if (raids == null) return 0;
            if (raids["EnableRaids"] is JsonValue en && en.TryGetValue<bool>(out var on) && !on) return 0;
            return raids["RaidTime"] is JsonValue v && v.TryGetValue<double>(out var t) ? Math.Max(0, (int)Math.Round(t)) : 0;
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>2.0.6 지금 쓰는 프리셋에서 켜진 구역. 못 읽으면 null. 전에는 웹이 이 값을 받지 못해 SVM 안내(보스 확률·PMC·스캐브 교체)가 늘 "꺼짐"이었다.</summary>
    public static SvmUse? ReadSvmUse(string? svmDir)
    {
        try
        {
            if (svmDir == null || !Directory.Exists(svmDir)) return null;
            var loader = JsonNode.Parse(File.ReadAllText(Path.Combine(svmDir, "Loader", "loader.json")));
            var preset = loader?["CurrentlySelectedPreset"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(preset) || preset.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
            var p = JsonNode.Parse(File.ReadAllText(Path.Combine(svmDir, "Presets", preset + ".json")));
            static bool On(JsonNode? n) => n is JsonValue v && v.TryGetValue<bool>(out var b) && b;
            return new SvmUse(On(p?["Bots"]?["EnableBots"]), On(p?["PMC"]?["EnablePMC"]),
                On(p?["Raids"]?["EnableRaids"]) && On(p?["Raids"]?["RaidEvents"]?["AITypeOverride"]));
        }
        catch { return null; }
    }

    /// <summary>SVM 폴더의 Loader/loader.json이 고른 프리셋에서 Raids.RaidEvents를 읽는다. 못 읽으면 null.
    /// 2.0.6: Raids.EnableRaids가 꺼져 있으면 SVM은 이벤트 칸도 적용하지 않으므로 null(담당을 넘기면 아무도 이벤트를 안 맡는다).</summary>
    public static SvmEvents? ReadSvm(string? svmDir)
    {
        try
        {
            if (svmDir == null) return null;
            var loader = JsonNode.Parse(File.ReadAllText(Path.Combine(svmDir, "Loader", "loader.json")));
            var preset = loader?["CurrentlySelectedPreset"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(preset) || preset.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
            var p = JsonNode.Parse(File.ReadAllText(Path.Combine(svmDir, "Presets", preset + ".json")));
            if (p?["Raids"]?["EnableRaids"] is JsonValue en && en.TryGetValue<bool>(out var on) && !on) return null;
            var re = p?["Raids"]?["RaidEvents"];
            if (re == null) return null;
            bool B(string k) => re[k] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
            return new SvmEvents(B("DisableEvents"), B("Christmas"), B("Halloween"));
        }
        catch
        {
            return null;
        }
    }
}

/// <summary>SPT가 시즌 이벤트를 적용하기(GameCallbacks) 직전에 한 번.</summary>
[Injectable(TypePriority = OnLoadOrder.GameCallbacks - 1)]
public class GravityEventLoader(ISptLogger<GravityEventLoader> logger, ModHelper modHelper, SeasonalEventConfig seasonal,
    SPTarkov.Server.Core.Services.Locales.LocaleService locales, SPTarkov.Server.Core.Services.Server.SeasonalEventService seasonalService,
    IReadOnlyList<SPTarkov.Server.Core.Models.Spt.Mod.SptMod> mods) : IOnLoad
{
    private static SPTarkov.Server.Core.Services.Server.SeasonalEventService? _service;
    /// <summary>#165 웹: 지금 서버에서 켜진 이벤트(소문자 이름). SPT가 서버 시작 때 한 번 정하므로 켜는 방식을 바꾸면 서버를 다시 켜야 바뀐다.</summary>
    public static string[]? ActiveNow()
    {
        try { return _service?.GetActiveEvents().Select(e => e.Type.ToString().ToLowerInvariant()).Distinct().ToArray(); }
        catch { return null; }
    }

    /// <summary>웹 진단용: 실제 담당과 SVM 이벤트 칸.</summary>
    public static string? ResolvedOwner { get; private set; }
    public static SvmEvents? Svm { get; private set; }
    public static SvmUse? SvmUse { get; internal set; }
    public static List<string> Applied { get; } = [];

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        // 이 로더가 GravityLoader보다 먼저 돈다: 콘솔 언어를 여기서도 정한다(사용자 11-10, 영어 서버에서 이 줄만 한글이던 것)
        try { L.Use(locales.GetDesiredServerLocale()); } catch { /* 윈도우 언어 그대로 */ }
        _service = seasonalService;
        try
        {
            GravityBoot.Ensure(modHelper, mods);
            var det = GravityBoot.Detect!;
            // 2.0.0(#166) 타임라인 이벤트 보기용 원래 값(이벤트 설정을 고치기 전에)
            try { EventBotsMeta.Capture(seasonal); } catch (Exception ex) { logger.Warning($"{GravityInfo.Tag} event bots meta: {ex.Message}"); }
            // SPT 버그 우회는 담당·스폰 잠금과 상관없이(빠진 칸만 채움, 이미 고쳐진 SPT에서는 아무것도 안 함)
            if (EventControl.FixEventBotMapping(seasonal) is { Count: > 0 } fixedRoles)
                logger.Info($"{GravityInfo.Tag} {L.T("스커지 봇 생성 오류 우회(SPT 이벤트 역할 표에 추가)", "Scourge bot generation fix (added to SPT event role table)")}: {string.Join(", ", fixedRoles)}");
            if (det.SpawnLocked) return Task.CompletedTask;
            // 2.0.7: 스폰 기능을 껐으면 시즌 이벤트도 SPT·다른 모드에 맡긴다(서버를 켤 때 한 번 정하므로 바꾸면 서버를 다시 켜야 한다).
            if (!GravityBoot.Store!.Current.SpawnModule)
            {
                logger.Info($"{GravityInfo.Tag} {L.T("스폰 기능이 꺼져 있어 시즌 이벤트도 건드리지 않음", "Spawn module is off, seasonal events left alone")}");
                return Task.CompletedTask;
            }
            // #167 담당이 누구든(스폰을 Gravity가 맡을 때): 일반 맵 감염은 쓰지 않는다
            if (GravityBoot.Store!.Current.SpawnModule && EventControl.DropMapInfection(seasonal) is > 0 and var dropped)
                logger.Info($"{GravityInfo.Tag} {L.T($"할로윈 일반 맵 감염 끔({dropped}칸) — 좀비는 좀비 공장·좀비 랩 (연구소)에만", $"Halloween infection on normal maps off ({dropped} entries) — zombies only on the infected Factory and Labs")}");
            var ev = GravityBoot.Store!.Current.Events ?? ConfigModel.Default().Events!;
            var svmDir = det.SvmFolder == null ? null : Path.Combine(GravityBoot.ModsDir!, det.SvmFolder);
            Svm = EventControl.IsSpt50Build(svmDir) ? EventControl.ReadSvm(svmDir) : null;
            ResolvedOwner = EventControl.ResolveOwner(ev.Owner, det.Ppes, Svm);
            if (ResolvedOwner != "gravity")
            {
                logger.Info($"{GravityInfo.Tag} {L.T("시즌 이벤트 담당", "Seasonal events handled by")}: {ResolvedOwner} {L.T("(Gravity는 이벤트 봇 확률만)", "(Gravity only sets event bot chances)")}");
                return Task.CompletedTask;
            }
            Applied.AddRange(EventControl.Apply(seasonal, ev, GravityBoot.Store!.Current.Gear?.Seasonal ?? true));
            logger.Info($"{GravityInfo.Tag} {L.T("시즌 이벤트 담당", "Seasonal events handled by")}: Gravity — {string.Join(", ", Applied)}");
        }
        catch (Exception ex)
        {
            logger.Warning($"{GravityInfo.Tag} {L.T("시즌 이벤트 설정 실패(SPT 기본 그대로)", "Seasonal event setup failed (SPT defaults kept)")}: {ex.Message}");
        }
        return Task.CompletedTask;
    }
}
