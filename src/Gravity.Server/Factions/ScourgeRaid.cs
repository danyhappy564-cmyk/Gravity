using Gravity.Core;
using SPTarkov.Server.Core.Models.Eft.Common;

namespace Gravity.Factions;

/// <summary>
/// 2.0.0 스커지 무리 스폰(팩션 화면 factions.scourge). SPT 5.0 스커지 이벤트는 랩 (연구소)에 보스 bossScourgeEventLab과 호위
/// followerScourgeEventLab "4,4,4"를 레이드 시작(무기고·그린 오피스)에 넣는다(seasonalevents.json eventBossSpawns.scourge).
/// Mode: event = 이벤트대로(이벤트가 넣은 항목의 확률·호위만), gravity = 날짜 상관없이 고른 맵에(이벤트 항목은 빼서 겹치지 않게), off = 무리 없음.
/// 이벤트 켜기·끄기(퀘스트·퀘스트 아이템 포함)는 이벤트 화면(events.scourge.mode, EventControl)이 맡는다.
/// </summary>
public sealed record ScourgeSettings(string Mode = "event", IReadOnlyDictionary<string, bool>? Maps = null, double Chance = 100, int Escort = 4,
    string Style = "start", double TMin = 10, double TMax = 40)
{
    /// <summary>이 맵에 넣는지(gravity 모드용). 블랙아웃 랩 (연구소)은 랩 스위치를 따른다. 기본은 랩만.</summary>
    public bool MapOn(string mapId)
    {
        var id = mapId == ScourgeRaid.DarkLab ? "laboratory" : mapId;
        return Maps != null && Maps.TryGetValue(id, out var on) ? on : id == "laboratory";
    }
}

public static class ScourgeRaid
{
    public const string Boss = "bossScourgeEventLab", Follower = "followerScourgeEventLab", DarkLab = "laboratory_dark";
    /// <summary>SPT 이벤트 항목의 원래 구역(랩 (연구소)).</summary>
    public const string LabZones = "BotZoneArmory,BotZoneGreenOffice";
    private static readonly string[] Modes = ["regular", "pve"];

    public static bool IsScourge(BossLocationSpawn e) => string.Equals(e.BossName, Boss, StringComparison.OrdinalIgnoreCase);

    /// <param name="raidSec">이번 판 남은 레이드 길이(초).</param>
    /// <param name="pmcZones">랩 (연구소)이 아닌 맵에 넣을 때의 구역(맵 PMC 구역).</param>
    /// <returns>로그용 한 줄. 바꾼 것이 없으면 null.</returns>
    public static string? Apply(LocationBase loc, ScourgeSettings s, string mapId, int seed, int raidSec, string[] pmcZones)
    {
        var list = loc.BossLocationSpawn;
        if (list == null) return null;
        var esc = s.Escort.ToString(System.Globalization.CultureInfo.InvariantCulture);
        switch (s.Mode)
        {
            case "off":
            {
                var n = list.RemoveAll(IsScourge);
                return n > 0 ? L.T("스커지 무리 끔", "Scourge squad off") : null;
            }
            case "gravity":
            {
                list.RemoveAll(e => IsScourge(e) && e.SptId != "gravity");
                if (!s.MapOn(mapId) || s.Chance <= 0) return null;
                var lab = mapId is "laboratory" or DarkLab;
                var zones = lab ? LabZones : string.Join(",", pmcZones);
                if (zones.Length == 0) return null;
                var rnd = new Random(seed ^ 0x5C06);
                var frac = (s.TMin + rnd.NextDouble() * (Math.Max(s.TMin, s.TMax) - s.TMin)) / 100.0;
                var time = s.Style == "start" ? -1 : Math.Max(1, Math.Round(raidSec * frac));
                list.Add(new BossLocationSpawn
                {
                    BossName = Boss, BossEscortType = Follower, BossChance = s.Chance, BossEscortAmount = esc,
                    BossDifficulty = "normal", BossEscortDifficulty = "normal", BossZone = zones, Time = time,
                    IsBossPlayer = false, IsRandomTimeSpawn = false, ForceSpawn = false, IgnoreMaxBots = false,
                    TriggerId = "", TriggerName = "", Delay = 0, Supports = null!, SpawnMode = Modes, SptId = "gravity"
                });
                return L.T($"스커지(Gravity) {s.Chance:0}% · 호위 {s.Escort}" + (time < 0 ? " · 시작" : $" · {time / 60:0}분"),
                    $"Scourge (Gravity) {s.Chance:0}% · {s.Escort} escorts" + (time < 0 ? " · start" : $" · {time / 60:0} min"));
            }
            default: // event: 이벤트가 켜져 이 판에 항목이 있을 때만
            {
                var n = 0;
                foreach (var e in list)
                    if (IsScourge(e)) { e.BossChance = s.Chance; e.BossEscortAmount = esc; n++; }
                return n > 0 ? L.T($"스커지(이벤트) {s.Chance:0}% · 호위 {s.Escort}", $"Scourge (event) {s.Chance:0}% · {s.Escort} escorts") : null;
            }
        }
    }
}
