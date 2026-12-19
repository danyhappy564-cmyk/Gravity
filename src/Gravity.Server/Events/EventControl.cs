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

/// <summary>
/// 0.3 시즌 이벤트 켜고 끄기. SPT는 GameCallbacks 단계(PostDbLoadService)에서 날짜를 보고 이벤트를 DB에 한 번 적용한다.
/// Gravity는 그 직전에 SPT 이벤트 설정(SeasonalEventConfig)만 고친다. DB는 건드리지 않는다.
/// </summary>
public static class EventControl
{
    /// <summary>웹 eventsOwner → 실제 담당(gravity·spt·svm·ppes).</summary>
    public static string ResolveOwner(string owner, bool ppes, SvmEvents? svm) => owner switch
    {
        "auto" => ppes ? "ppes" : svm is { TouchesEvents: true } ? "svm" : "gravity",
        _ => owner
    };

    /// <summary>담당이 Gravity일 때 SPT 이벤트 설정을 고친다. 바꾼 내용을 사람이 읽을 줄로 돌려준다.</summary>
    /// <param name="seasonalOutfits">1.1.0 장비 화면 '계절 외형'(gear.seasonal). 끄면 크리스마스 봇 외형 바꾸기를 하지 않는다.</param>
    public static List<string> Apply(SeasonalEventConfig cfg, EventSettings ev, bool seasonalOutfits = true)
    {
        var log = new List<string>();
        var modes = new Dictionary<SeasonalEventType, string>
        {
            [SeasonalEventType.Halloween] = ev.Halloween,
            [SeasonalEventType.Christmas] = ev.Christmas,
            [SeasonalEventType.NewYears] = ev.NewYears,
            [SeasonalEventType.AprilFools] = ev.AprilFools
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
            if (st != null && e.Type == SeasonalEventType.Halloween)
            {
                st.EnableSummoning = ev.Summon;
                if (st.ZombieSettings != null) st.ZombieSettings.Enabled = ev.Zombies > 0;
            }
            if (st != null && e.Type == SeasonalEventType.Christmas)
            {
                st.EnableSanta = ev.Santa > 0;
                st.EnableChristmasHideout = ev.Gifts;
                st.AdjustBotAppearances = ev.Snow && seasonalOutfits;
            }
            if (st != null && e.Type == SeasonalEventType.NewYears)
            {
                // 1.1.0: 새해도 산타·장식·외형을 웹 칸대로(전에는 크리스마스 칸만 고쳐 새해엔 SPT 값 그대로였다)
                st.EnableSanta = ev.Santa > 0;
                st.EnableChristmasHideout = ev.NewYearsDecor;
                if (!seasonalOutfits) st.AdjustBotAppearances = false;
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

    /// <summary>SVM 폴더의 Loader/loader.json이 고른 프리셋에서 Raids.RaidEvents를 읽는다. 못 읽으면 null.</summary>
    public static SvmEvents? ReadSvm(string? svmDir)
    {
        try
        {
            if (svmDir == null) return null;
            var loader = JsonNode.Parse(File.ReadAllText(Path.Combine(svmDir, "Loader", "loader.json")));
            var preset = loader?["CurrentlySelectedPreset"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(preset) || preset.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
            var p = JsonNode.Parse(File.ReadAllText(Path.Combine(svmDir, "Presets", preset + ".json")));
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
    SPTarkov.Server.Core.Services.Locales.LocaleService locales, SPTarkov.Server.Core.Services.Server.SeasonalEventService seasonalService) : IOnLoad
{
    private static SPTarkov.Server.Core.Services.Server.SeasonalEventService? _service;
    /// <summary>1.3.0 웹: 지금 서버에서 켜진 이벤트(소문자 이름). SPT가 서버 시작 때 한 번 정하므로 켜는 방식을 바꾸면 서버를 다시 켜야 바뀐다.</summary>
    public static string[]? ActiveNow()
    {
        try { return _service?.GetActiveEvents().Select(e => e.Type.ToString().ToLowerInvariant()).Distinct().ToArray(); }
        catch { return null; }
    }

    /// <summary>웹 진단용: 실제 담당과 SVM 이벤트 칸.</summary>
    public static string? ResolvedOwner { get; private set; }
    public static SvmEvents? Svm { get; private set; }
    public static List<string> Applied { get; } = [];

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        _service = seasonalService;
        // 이 로더가 GravityLoader보다 먼저 돈다: 콘솔 언어를 여기서도 정한다(사용자 11-10, 영어 서버에서 이 줄만 한글이던 것)
        try { L.Use(locales.GetDesiredServerLocale()); } catch { /* 윈도우 언어 그대로 */ }
        try
        {
            GravityBoot.Ensure(modHelper);
            var det = GravityBoot.Detect!;
            if (det.SpawnLocked) return Task.CompletedTask;
            var ev = GravityBoot.Store!.Current.Events ?? ConfigModel.Default().Events!;
            Svm = det.SvmFolder == null ? null : EventControl.ReadSvm(Path.Combine(GravityBoot.ModsDir!, det.SvmFolder));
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
