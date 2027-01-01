using Gravity.Core;
using SPTarkov.Server.Core.Models.Eft.Common;

namespace Gravity.Events;

/// <summary>
/// 2.0.0 할로윈 좀비판(#164, 사용자 12-09 "랩 (연구소)/공장 따로 비율"). SPT 5.0 게임 자료에는 좀비판 맵 factory_event·laboratory_event가
/// 따로 있지만 꺼져 있다(Enabled:false). 블랙아웃 랩 (연구소)(DarkLabGate)와 같은 장치로 잇는다: 클라는 맵을 고를 때 레벨이 그 맵의
/// RequiredPlayerLevelMax를 넘으면 HighLevelLocationId 맵으로 들어간다(kb 11.26). 그래서 맵 목록을 보내기 전에 굴려
/// 공장·랩 (연구소)의 연결 칸을 좀비판으로 바꾸거나 원래대로 되돌린다.
/// 랩 (연구소)은 블랙아웃판을 먼저 굴리고, 블랙아웃이 걸리면 좀비판은 굴리지 않는다(두 판이 겹치지 않음).
/// </summary>
public static class ZombieMapGate
{
    public const string Factory = "factory4_day", FactoryEvent = "factory_event", Lab = "laboratory", LabEvent = "laboratory_event";
    private sealed record Orig(string? High, int? Max, bool? EventEnabled);
    private static Orig? _fac, _lab;
    private static readonly object Lock = new();

    /// <param name="active">Gravity가 굴릴 때인지(할로윈 켜짐). 아니면 두 맵을 원래대로 되돌린다.</param>
    /// <param name="darkOn">이번 랩 (연구소) 굴림이 블랙아웃판이면 true — 랩 좀비판은 굴리지 않는다.</param>
    /// <returns>(공장 좀비판, 랩 (연구소) 좀비판). 맵 자료가 없으면 그 칸은 null.</returns>
    public static (bool? Factory, bool? Lab) Roll(LocationBase? fac, LocationBase? facEv, LocationBase? lab, LocationBase? labEv,
        double facChance, double labChance, bool active, bool darkOn, Random rnd) =>
        Roll(fac, facEv, lab, labEv, facChance, labChance, active, darkOn, rnd.NextDouble(), rnd.NextDouble());

    /// <param name="facDice">공장 눈(0 이상 1 미만).</param>
    /// <param name="labDice">랩 (연구소) 눈(0 이상 1 미만).</param>
    public static (bool? Factory, bool? Lab) Roll(LocationBase? fac, LocationBase? facEv, LocationBase? lab, LocationBase? labEv,
        double facChance, double labChance, bool active, bool darkOn, double facDice, double labDice)
    {
        lock (Lock)
        {
            bool? f = null, l = null;
            if (fac != null && facEv != null)
            {
                _fac ??= new Orig(fac.HighLevelLocationId, fac.RequiredPlayerLevelMax, facEv.Enabled);
                var on = active && facChance > 0 && facDice * 100 < facChance;
                Set(fac, facEv, _fac, on, null);
                f = on;
            }
            if (lab != null && labEv != null)
            {
                // 랩 (연구소)의 원래 연결은 블랙아웃판(laboratory_dark). 최대 레벨은 DarkLabGate가 방금 정했으므로 손대지 않는다(좀비판일 때만 0).
                _lab ??= new Orig(lab.HighLevelLocationId, null, labEv.Enabled);
                var on = active && !darkOn && labChance > 0 && labDice * 100 < labChance;
                Set(lab, labEv, _lab, on, darkOn ? 0 : null);
                l = on;
            }
            return (f, l);
        }
    }

    private static void Set(LocationBase map, LocationBase ev, Orig o, bool on, int? keepMax)
    {
        if (on)
        {
            map.HighLevelLocationId = ev.Id;
            map.RequiredPlayerLevelMax = 0;
            ev.Enabled = true;
            ev.RequiredPlayerLevelMin = 0;
            return;
        }
        map.HighLevelLocationId = o.High!; // 원래 값 되돌리기(원래 null이면 null)
        if (o.Max != null) map.RequiredPlayerLevelMax = o.Max.Value;
        else if (keepMax != null) map.RequiredPlayerLevelMax = keepMax.Value;
        ev.Enabled = o.EventEnabled ?? false;
    }

    /// <summary>시험용: 기억한 원래 값을 지운다.</summary>
    internal static void Forget() { lock (Lock) { _fac = null; _lab = null; } }

    /// <summary>좀비판 레이드: Gravity 맵 계획은 쓰지 않는다. 줄마다 게임 값이면 게임 항목 그대로, 끔·직접 정하기면 그 줄만 바꾼다. 로그 한 줄.</summary>
    /// <param name="mapId">관리 페이지가 구역을 저장하는 원래 맵 id(factory4_day·laboratory).</param>
    public static string ApplyRaid(LocationBase loc, EventSettings ev, int seed = 1, double raidSec = 0, string? mapId = null)
    {
        var map = mapId ?? loc.Id ?? "";
        var notes = new List<string>();
        var rows = string.Equals(map, Lab, StringComparison.OrdinalIgnoreCase) ? ev.ZLabRows : ev.ZFactoryRows;
        var rnd = new Random(seed ^ 0x20B1);
        if (EventGroups.Apply(loc, EventGroups.Zombie, "일반 좀비", "zombies", rows.Zombie, map, rnd, raidSec) is { } z) notes.Add(z);
        if (EventGroups.Apply(loc, EventGroups.PmcZombie, "PMC 좀비", "PMC zombies", rows.PmcZombie, map, rnd, raidSec) is { } pz) notes.Add(pz);
        if (EventGroups.Apply(loc, EventGroups.Pmc, "PMC", "PMCs", rows.Pmc, map, rnd, raidSec) is { } pm) notes.Add(pm);
        if (rows.Zombie.Mode == "off") EventGroups.StripOff(loc, EventGroups.Zombie);
        if (rows.PmcZombie.Mode == "off") EventGroups.StripOff(loc, EventGroups.PmcZombie);
        EventRaid.RetimeAll(loc, "infectedTagilla", ev.ZTagT, map, new Random(seed ^ 0x2A61), raidSec);
        if (EventGroups.SetCap(loc, b => string.Equals(b.BossName, "infectedTagilla", StringComparison.OrdinalIgnoreCase), ev.ZTagT.Cap) > 0)
            notes.Add(ev.ZTagT.Cap == EventCaps.Ignore ? L.T("좀비 타길라 상한 무시", "zombie Tagilla ignores cap") : L.T("좀비 타길라 상한 지킴", "zombie Tagilla respects cap"));
        if (ev.ZTagilla != "default")
        {
            var chance = ev.ZTagilla == "off" ? 0 : ev.ZTagillaChance;
            var n = 0;
            foreach (var b in loc.BossLocationSpawn ?? [])
                if (string.Equals(b.BossName, "infectedTagilla", StringComparison.OrdinalIgnoreCase)) { b.BossChance = chance; n++; }
            if (n > 0) notes.Add(L.T($"좀비 타길라 {chance:0}%", $"zombie Tagilla {chance:0}%"));
        }
        var cap = string.Equals(map, Lab, StringComparison.OrdinalIgnoreCase) ? ev.ZLabCap : ev.ZFactoryCap;
        if (EventGroups.FitCap(loc, cap) is > 0 and var cut) notes.Add(L.T($"상한 {cap}명보다 큰 무리 {cut}개 줄임", $"{cut} groups trimmed to fit the cap of {cap}"));
        return notes.Count == 0 ? L.T("좀비판(게임 기본 봇)", "infected map (game bots)") : L.T("좀비판: ", "infected map: ") + string.Join(" / ", notes);
    }
}
