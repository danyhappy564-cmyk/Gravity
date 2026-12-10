using Gravity.Core;
using SPTarkov.Server.Core.Models.Eft.Common;

namespace Gravity.Events;

/// <summary>
/// 0.3 판마다 이벤트 봇 확률. 이벤트가 실제로 켜져 레이드 복제본에 이벤트 항목이 있을 때만 바꾼다(담당이 누구든).
/// 밤 컬티스트 의식(sectantPredvestnik)·산타(gifter): 그 이벤트가 켜졌을 때만 항목 확률을 웹 값으로.
/// DB에는 이벤트가 아닐 때도 확률 0인 gifter 항목이 여러 맵에 있어, 이벤트 확인 없이 바꾸면 산타가 나온다(인게임 11-09).
/// </summary>
public static class EventRaid
{
    /// <summary>SPT 만우절이 넣는 이벤트 보스(seasonalevents.json halloweensummon·halloweennightcult, 산타). 랩 (연구소) 태길라는 원래 보스와 이름이 같아 뺀다.</summary>
    public static readonly HashSet<string> AprilBosses = new(StringComparer.OrdinalIgnoreCase)
        { "peacefullZryachiyEvent", "ravangeZryachiyEvent", "sectactPriestEvent", "sectantPredvestnik", "gifter" };

    /// <summary>
    /// 2.0.0(#167) 일반 맵 감염 끄기(안전장치 — 보통은 서버 시작 때 EventControl.DropMapInfection이 이미 0으로 만든다.
    /// 서버를 켠 뒤 스폰 모듈을 켠 경우 등에 남는다). 감염 비율 0, 감염자 항목 확률 0. 바꿨으면 true.
    /// </summary>
    public static bool ClearInfection(LocationBase loc)
    {
        if (loc.Events?.Halloween2024 is not { InfectionPercentage: > 0 } h) return false;
        h.InfectionPercentage = 0;
        foreach (var b in loc.BossLocationSpawn ?? [])
            if (b.BossName?.StartsWith("infected", StringComparison.OrdinalIgnoreCase) == true) b.BossChance = 0;
        return true;
    }

    /// <summary>
    /// 2.0.0(#166) 이 역할 항목들의 시각·구역을 타임라인 이벤트 설정대로. To 0이면 시각 그대로, 구역은 맵 지점에 있는 것만(지점 자료가 없으면 그대로)
    /// — 남는 구역이 없으면 원래 구역. 몇 개 바꿨는지.
    /// </summary>
    public static int RetimeAll(LocationBase loc, string role, EventBotTime t, string mapId, Random rnd, double raidSec)
    {
        if (t.To <= 0 && t.Zones == null) return 0;
        var zone = PickZones(loc, t, mapId);
        var n = 0;
        foreach (var b in loc.BossLocationSpawn ?? [])
        {
            if (!string.Equals(b.BossName, role, StringComparison.OrdinalIgnoreCase)) continue;
            if (t.To > 0) b.Time = Gravity.Spawn.RaidSpawnApplier.CurveTime(t.From, t.To, t.Curve ?? [1, 1, 1], rnd, raidSec);
            if (zone != null) b.BossZone = zone;
            n++;
        }
        return n;
    }

    /// <summary>고른 구역 중 이 맵 지점에 있는 것(쉼표로 이음). 고른 게 없거나 다 빠지면 null.</summary>
    internal static string? PickZones(LocationBase loc, EventBotTime t, string mapId)
    {
        if (t.Zones == null || !t.Zones.TryGetValue(mapId, out var z) || z.Length == 0) return null;
        var known = loc.SpawnPointParams?.Select(p => p.BotZoneName).Where(n => !string.IsNullOrEmpty(n)).ToHashSet(StringComparer.Ordinal);
        var keep = known is { Count: > 0 } ? z.Where(known.Contains).ToArray() : z;
        return keep.Length > 0 ? string.Join(",", keep) : null;
    }

    /// <param name="halloween">할로윈 또는 만우절이 켜짐(밤 컬티스트 의식이 들어감)</param>
    /// <param name="christmas">크리스마스·새해 또는 만우절이 켜짐(산타가 들어감)</param>
    /// <param name="newYearOnly">새해만 켜짐: 장식 칸을 끄면 춤추는 트리(호로보드) 확률 0(평소 DB 값)</param>
    /// <param name="aprilOnly">만우절만 켜짐: 만우절 봇 칸을 끄면 만우절이 넣은 이벤트 보스 확률 0</param>
    public static string? Apply(LocationBase loc, GravityConfig cfg, string mapId, int seed, bool halloween = false, bool christmas = false,
        bool newYearOnly = false, bool aprilOnly = false, double raidSec = 0)
    {
        var ev = cfg.Events;
        if (ev == null) return null;
        var notes = new List<string>();
        if (ClearInfection(loc)) notes.Add(L.T("일반 맵 감염 끔", "normal-map infection off"));

        if (newYearOnly && !ev.NewYearsDecor && loc.Events?.Khorovod is { Chance: > 0 } kh)
        {
            kh.Chance = 0;
            if (loc.BotLocationModifier != null) loc.BotLocationModifier.KhorovodChance = 0;
            notes.Add(L.T("춤추는 트리 끔", "dancing tree off"));
        }

        int cult = 0, santa = 0, april = 0;
        foreach (var b in loc.BossLocationSpawn ?? [])
        {
            if (aprilOnly && !ev.AprilBots && b.BossName is { } bn && AprilBosses.Contains(bn))
            {
                b.BossChance = 0; april++;
                continue;
            }
            if (halloween && string.Equals(b.BossName, "sectantPredvestnik", StringComparison.OrdinalIgnoreCase)) { b.BossChance = ev.NightCult; cult++; }
            else if (christmas && string.Equals(b.BossName, "gifter", StringComparison.OrdinalIgnoreCase)) { b.BossChance = ev.Santa; santa++; }
        }
        if (christmas && santa > 0) RetimeAll(loc, "gifter", ev.SantaT, mapId, new Random(seed ^ 0x5A7A), raidSec);
        if (april > 0) notes.Add(L.T($"만우절 이벤트 보스 {april}개 끔", $"April Fools event bosses off ({april})"));
        if (cult > 0) notes.Add(L.T($"밤 컬티스트 {ev.NightCult:0}%", $"night cultists {ev.NightCult:0}%"));
        if (santa > 0) notes.Add(L.T($"산타 {ev.Santa:0}%", $"Santa {ev.Santa:0}%"));
        return notes.Count == 0 ? null : L.T("이벤트: ", "events: ") + string.Join(", ", notes);
    }
}
