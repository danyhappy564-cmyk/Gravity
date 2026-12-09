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

    /// <summary>좀비판 담당: gravity(굴림)·mapvariants(맡기고 손대지 않음). auto는 MapVariants 5.0판이 있으면 mapvariants.</summary>
    public static string ResolveOwner(string owner, bool mapVariants50) => owner switch
    {
        "gravity" => "gravity",
        "mapvariants" => "mapvariants",
        _ => mapVariants50 ? "mapvariants" : "gravity"
    };

    /// <param name="active">Gravity가 굴릴 때인지(할로윈 켜짐 + 담당 Gravity). 아니면 두 맵을 원래대로 되돌린다.</param>
    /// <param name="darkOn">이번 랩 (연구소) 굴림이 블랙아웃판이면 true — 랩 좀비판은 굴리지 않는다.</param>
    /// <returns>(공장 좀비판, 랩 (연구소) 좀비판). 맵 자료가 없으면 그 칸은 null.</returns>
    public static (bool? Factory, bool? Lab) Roll(LocationBase? fac, LocationBase? facEv, LocationBase? lab, LocationBase? labEv,
        double facChance, double labChance, bool active, bool darkOn, Random rnd)
    {
        lock (Lock)
        {
            bool? f = null, l = null;
            if (fac != null && facEv != null)
            {
                _fac ??= new Orig(fac.HighLevelLocationId, fac.RequiredPlayerLevelMax, facEv.Enabled);
                var on = active && facChance > 0 && rnd.NextDouble() * 100 < facChance;
                Set(fac, facEv, _fac, on, null);
                f = on;
            }
            if (lab != null && labEv != null)
            {
                // 랩 (연구소)의 원래 연결은 블랙아웃판(laboratory_dark). 최대 레벨은 DarkLabGate가 방금 정했으므로 손대지 않는다(좀비판일 때만 0).
                _lab ??= new Orig(lab.HighLevelLocationId, null, labEv.Enabled);
                var on = active && !darkOn && labChance > 0 && rnd.NextDouble() * 100 < labChance;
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
        map.HighLevelLocationId = o.High;
        if (o.Max != null) map.RequiredPlayerLevelMax = o.Max.Value;
        else if (keepMax != null) map.RequiredPlayerLevelMax = keepMax.Value;
        ev.Enabled = o.EventEnabled ?? false;
    }

    /// <summary>시험용: 기억한 원래 값을 지운다.</summary>
    internal static void Forget() { lock (Lock) { _fac = null; _lab = null; } }

    /// <summary>좀비판 레이드: Gravity 맵 계획은 쓰지 않고(게임 좀비판 그대로) 좀비 타길라 칸만 설정대로. 로그 한 줄.</summary>
    public static string ApplyRaid(LocationBase loc, EventSettings ev, int seed = 1, double raidSec = 0, string? mapId = null)
    {
        var note = L.T("좀비판(게임 기본 봇)", "infected map (game bots)");
        // 구역은 관리 페이지가 원래 맵 id(factory4_day·laboratory)로 저장한다.
        EventRaid.RetimeAll(loc, "infectedTagilla", ev.ZTagT, mapId ?? loc.Id ?? "", new Random(seed ^ 0x2A61), raidSec);
        if (ev.ZTagilla == "default") return note;
        var n = 0;
        foreach (var b in loc.BossLocationSpawn ?? [])
            if (string.Equals(b.BossName, "infectedTagilla", StringComparison.OrdinalIgnoreCase))
            {
                b.BossChance = ev.ZTagilla == "off" ? 0 : ev.ZTagillaChance;
                n++;
            }
        return n > 0 ? note + " / " + L.T($"좀비 타길라 {(ev.ZTagilla == "off" ? 0 : ev.ZTagillaChance):0}%", $"zombie Tagilla {(ev.ZTagilla == "off" ? 0 : ev.ZTagillaChance):0}%") : note;
    }
}
