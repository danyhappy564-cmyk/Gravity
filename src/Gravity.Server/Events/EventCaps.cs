using Gravity.Core;
using Gravity.Shared;
using SPTarkov.Server.Core.Models.Eft.Common;

namespace Gravity.Events;

/// <summary>
/// 2.0.0(#167) 이벤트 봇마다 맵 동시 상한을 따를지(산타·할로윈 의식·블랙아웃 봇). 상한 표(spawn.caps)의 종류별 방식을 그 봇만 덮어쓴다.
/// table = 상한 표대로(처음 값), ignore = 상한이 차도 나오고 셈에서 뺌, respect = 자리가 날 때까지 기다림(게임 대기열, 버려지지 않음).
/// 좀비판은 상한 표를 쓰지 않으므로 줄마다의 값(EventBotTime.Cap)을 EventGroups가 직접 쓴다.
/// </summary>
public static class EventCaps
{
    public const string Table = "table", Ignore = "ignore", Respect = "respect";
    public const string Peace = "peacefullZryachiyEvent", Cult = "sectactPriestEvent", Revenge = "ravangeZryachiyEvent", Santa = "gifter";

    /// <summary>이번 레이드에서 상한 표와 다르게 다룰 역할 → 방식(CapKinds.Separate·Respect). 블랙아웃 봇은 블랙아웃판에서만(평소 랩의 레버 무리와 역할이 같다).</summary>
    public static Dictionary<string, string> ForRaid(GravityConfig cfg, bool blackout)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Put(string cap, params string[] roles)
        {
            if (cap is not (Ignore or Respect)) return;
            foreach (var r in roles) d[r] = cap == Ignore ? CapKinds.Separate : CapKinds.Respect;
        }
        if (cfg.Events is { } ev)
        {
            Put(ev.SantaT.Cap, Santa);
            Put(ev.RitualPeace, Peace);
            Put(ev.RitualCult, Cult);
            Put(ev.RitualRevenge, Revenge);
        }
        if (blackout)
        {
            Put(cfg.DarkLab.Bd.Cap, Gravity.Spawn.DarkLabRaid.BlackDiv);
            Put(cfg.DarkLab.WedgeT.Cap, Gravity.Spawn.DarkLabRaid.Wedge, "followerWedgeLab");
        }
        return d;
    }

    /// <summary>맵 항목의 상한 무시 표시를 맞춘다(CapApplier 다음에 부름). 바꾼 수.</summary>
    public static int Apply(LocationBase loc, IReadOnlyDictionary<string, string> modes)
    {
        if (modes.Count == 0 || loc.BossLocationSpawn == null) return 0;
        var list = loc.BossLocationSpawn.ToList();
        var n = 0;
        for (var i = 0; i < list.Count; i++)
        {
            var e = list[i];
            if (e.BossName is not { Length: > 0 } role || !modes.TryGetValue(role, out var mode) || WaveMark.IsExtraSpecial(e.TriggerId, e.TriggerName)) continue;
            var want = mode == CapKinds.Separate;
            if (e.IgnoreMaxBots == want) continue;
            list[i] = e with { IgnoreMaxBots = want };
            n++;
        }
        if (n > 0) loc.BossLocationSpawn = list;
        return n;
    }
}
