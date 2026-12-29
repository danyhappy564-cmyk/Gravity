using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using EFT;
using EFT.Game.Spawning;
using Gravity.Shared;
using SPT.Reflection.Patching;

namespace Gravity.Client.Patches
{
    /// <summary>
    /// SpawnSystem.GetPmcSpawnPoints 앞(정적 메서드, SpawnSystem.cs:1179): Gravity 분대의 TrySpawn 안에서 불렸으면
    /// 바닐라("사람 PMC에게서 먼 1등 지점 복제", kb 2.33) 대신 PointPicker.PickSquad로 고른 지점을 filteredPoints에 넣고 원래 함수는 건너뛴다.
    /// 후보는 RaidContext.ZonePoints[zone] 중 재사용 대기(IsValid(time))와 진영(IsValid(side))이 맞는 것(바닐라와 같은 두 필터).
    /// 단, 플레이어 시작 지점은 진영 검사를 건너뛴다(PmcPointFilter — 게임이 PMC 보스 웨이브를 Savage로 만들어 Sides=Pmc 지점이 늘 걸림, 1.0.6 로컬 판).
    /// 고른 지점은 10초 예약. 1.0.8: 게임이 몸을 읽는 중인 분대(BotBossSpawn._spawnProcess, 분대장 Active까지)의 지점도 같은 거리로 뺀다
    /// (살아 있는 목록에 아직 없어 10초 뒤 다른 분대가 바로 옆을 고르던 겹침, INBOX #59). 고르지 못하면 아무것도 넣지 않는다 → SelectAISpawnPoints가 빈 목록 → TrySpawn이 다음 구역, 끝나면 대기열.
    /// 근처 보충(F8) PMC 웨이브면 NearDirector가 고른 지점(Tag.PointId) 하나만 같은 두 필터를 거쳐 넣는다(맞지 않으면 아무것도 넣지 않음).
    /// TrySpawn 밖에서 불린 경우(ValidateSpawnPosition 등)와 예외는 바닐라.
    /// 바닐라 TrySpawn은 maxCount=1로 지점 하나만 받고(BotBossSpawn.cs:363·366) SelectAISpawnPoints가 maxCount개만 꺼내므로(SpawnSystem.cs:1009-1013)
    /// 분대 전체 인원만큼 넣어도 실제로는 첫 지점에 리더가 나고 호위는 그 지점 복제(BotBossSpawn.cs:374-381)에 난다(바닐라와 같은 결과).
    /// </summary>
    internal sealed class PmcPointsPatch : ModulePatch
    {
        private const float ReserveSec = 10f;

        protected override MethodBase GetTargetMethod() =>
            typeof(SpawnSystem).GetMethod(nameof(SpawnSystem.GetPmcSpawnPoints), BindingFlags.Static | BindingFlags.Public)!;

        [PatchPrefix]
        private static bool Prefix(SpawnSystem.SpawnPointsFilteredCollection filteredPoints, int maxCount, BotZone zone,
            BotCreationData creationData, float time)
        {
            try
            {
                var ctx = PmcTrySpawnPatch.ActiveFor(creationData);
                if (ctx == null || filteredPoints == null || zone == null) return true;
                var c = RaidContext.Current;
                if (c == null || !Cast.Same(c, ctx.Raid)) return true;
                var profiles = creationData.Profiles;
                if (profiles == null || profiles.Count == 0) return true;
                var role = profiles[0]?.Info?.Settings?.Role;
                if (role == null || !role.Value.IsPmcBot()) return true;
                if (!PmcZones.EnsurePoints(c)) return true;

                if (ctx.Near != null)
                {
                    ctx.PickedAny |= PickNear(c, filteredPoints, ctx.Near.PointId, creationData, time);
                    return false;
                }

                bool waveOnly = c.WavePlayerOnly(ctx.Wave); // 봇 PMC 지점으로 넘어가지 않고, 자리가 없으면 대기열에서 기다린다
                bool only = waveOnly || StartPlayerOnly(c, ctx.Wave);
                var picked = Pick(c, ctx, filteredPoints, zone, creationData, Math.Max(ctx.Size, maxCount), time, only);
                // 1.0.6 로컬 판(세관): 플레이어 시작 지점은 몇 구역에 몰려 있어 PMC 간 거리(80m)에 걸리면 시작 분대 8개 중 3개만 나왔다.
                // 플레이어 지점에서 못 고르면 같은 구역의 PMC 지점으로 한 번 더 고른다(시작 PMC가 늦게·안 나오는 것보다 낫다).
                if (!picked && only && !waveOnly) picked = Pick(c, ctx, filteredPoints, zone, creationData, Math.Max(ctx.Size, maxCount), time, false);
                ctx.PickedAny |= picked;
                return false;
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("PmcPoints", ex);
                return true;
            }
        }

        /// <summary>맵 전체 후보 중 사람에게서 시작 보호 반경 이상 떨어진 지점이 하나라도 있는지. 없으면(공장처럼 작은 맵) 가장 먼 지점을 허용한다.
        /// 구역 하나가 아니라 맵 전체로 본다: 큰 맵에서 플레이어 가까운 구역이 보호에 다 걸려도 다른 구역으로 넘어가야 하므로.
        /// 2.0.0: 다른 분대가 예약한 지점은 "쓸 수 있는 반경 밖 지점"으로 세지 않는다(PointPicker.AnyFreeOutsideProtect).</summary>
        private static bool AnyOutsideProtect(RaidContext c, List<Actor> actors, List<Vec3> reserved, PickRules r, bool playerOnly = false)
        {
            double reserveDist = r.ReserveDist * r.RelaxFactor;
            foreach (var list in c.ZonePoints.Values)
                if (PointPicker.AnyFreeOutsideProtect(list, actors, reserved, r.ProtectRadius, reserveDist, playerOnly)) return true;
            return false;
        }

        /// <summary>1.0.1: "시작 PMC는 플레이어 시작 지점만"이 켜졌고 이 웨이브가 시작 분대면 true. 맵에 플레이어 지점이 하나도 없으면 false(안 나오는 것 방지).</summary>
        private static bool StartPlayerOnly(RaidContext c, BossLocationSpawn wave)
        {
            var s = c.S;
            if (!s.StartPlayerOnly || s.StartGroups == null || s.StartGroups.Count == 0 || wave == null) return false;
            var id = wave.TriggerId;
            if (!WaveMark.Is(id, wave.TriggerName)) return false;
            int k = id.LastIndexOf(':');
            if (k < 0 || !int.TryParse(id.Substring(k + 1), out var idx) || !s.StartGroups.Contains(idx)) return false;
            foreach (var list in c.ZonePoints.Values)
                foreach (var cd in list)
                    if (cd.PlayerPoint) return true;
            return false;
        }

        /// <summary>게임이 몸을 읽는 중인 다른 분대의 지점을 예약 목록에 더한다(이 분대 자신은 뺌). 더한 수.</summary>
        private static int AddInFlight(RaidContext c, PmcTrySpawnPatch.Ctx ctx, List<Vec3> into, float now)
        {
            var list = ctx.Boss?._spawnProcess;
            if (list == null) return 0;
            int n = 0;
            for (int i = 0; i < list.Count && i < 64; i++)
            {
                var p = list[i];
                if (p == null || Cast.Same(p.Wave, ctx.Wave) || p.PotentialSpawnPoint == null) continue;
                if (c.InFlight.Add(p, PmcZones.V(p.PotentialSpawnPoint.Position), now, SquadRules.InFlightMaxSec, into)) n++;
            }
            return n;
        }

        private static bool PickNear(RaidContext c, SpawnSystem.SpawnPointsFilteredCollection filteredPoints, int id,
            BotCreationData data, float now)
        {
            if (!c.PointById.TryGetValue(id, out var sp) || sp == null) return false;
            if (!sp.IsValid(now) || !sp.IsValid(data.Side)) return false;
            filteredPoints.InsertRange(Il2CppPoints(new List<ISpawnPoint> { sp }));
            c.Reserved.Add((PmcZones.V(sp.Position), now + ReserveSec));
            return true;
        }

        private static bool Pick(RaidContext c, PmcTrySpawnPatch.Ctx ctx, SpawnSystem.SpawnPointsFilteredCollection filteredPoints, BotZone z,
            BotCreationData data, int size, float now, bool playerOnly = false)
        {
            bool spread = c.Spreads(ctx.Wave);
            if (!(spread ? c.SpreadPoints : c.ZonePoints).TryGetValue(z, out var all) || all.Count == 0) return false;

            var side = data.Side;
            var cands = new List<Candidate>(all.Count);
            for (int i = 0; i < all.Count; i++)
            {
                var sp = c.PointById[all[i].Id];
                if (PmcPointFilter.Usable(sp.IsValid(now), sp.IsValid(side), all[i].PlayerPoint, playerOnly)) cands.Add(all[i]);
            }
            if (cands.Count == 0) { PickDiag.Fail(c, z, all.Count, cands, null, now); return false; }

            c.Reserved.RemoveAll(r => r.until <= now);
            var reserved = new List<Vec3>(c.Reserved.Count);
            for (int i = 0; i < c.Reserved.Count; i++) reserved.Add(c.Reserved[i].pos);
            int inFlight = AddInFlight(c, ctx, reserved, now);
            // 12-19: PMC가 방금 죽은 자리 둘레(PMC 사이 거리)는 잠깐 비워 둔다. 전에는 죽는 순간 거리 규칙이 풀려 기다리던 분대가 3초 안에 나왔다.
            if (c.Started) c.Deaths.PmcSpots(UnityEngine.Time.time, c.S.KillHoldSec, reserved);

            var s = c.S;
            var actors = PmcZones.Actors();
            bool protect = s.ProtectOn && (!c.Started || c.Elapsed < s.ProtectSec);
            var rules = new PickRules(
                PmcDist: s.PmcDist, BotDist: s.SpacingBots, ReserveDist: s.PmcDist,
                ProtectActive: protect, ProtectRadius: s.ProtectRadius, PlayerFirst: !spread,
                // 레이드 중에는 사람 눈에 보이는 지점을 피한다. 1분 넘게 기다린 분대만 보이는 지점도 쓴다(안 나오는 것 방지).
                Visible: c.Started ? ScavPointFilter.SeenByHuman : (Func<Vec3, bool>?)null,
                AllowVisible: c.FirstFail.TryGetValue(ctx.Wave, out var waited) && UnityEngine.Time.time - waited.Value >= 60f);
            if (protect && !AnyOutsideProtect(c, actors, reserved, rules, playerOnly)) rules = rules with { ProtectFallback = true };
            var r = PointPicker.PickSquad(cands, actors, reserved, size, rules, c.Rng);
            if (r.Ids.Count == 0) { PickDiag.Fail(c, z, all.Count, cands, (actors, reserved, rules), now); return false; }
            if (r.Reason == "farthest")
                Log.InfoOnce("PmcPoints.Farthest:" + s.Seed, $"{s.MapId} 맵 전체가 시작 보호 반경({s.ProtectRadius:0}m) 안: 시작 PMC는 플레이어에게서 가장 먼 지점에 냄");

            if (Log.Level == "verbose") PickDiag.Picked(c, ctx, z, c.PointById[r.Ids[0]], actors, reserved, inFlight, r.Reason, now,
                cands.Exists(x => x.Id == r.Ids[0] && x.PlayerPoint));

            var pts = new List<ISpawnPoint>(r.Ids.Count);
            var seen = new HashSet<int>();
            for (int i = 0; i < r.Ids.Count; i++)
            {
                var sp = c.PointById[r.Ids[i]];
                pts.Add(sp);
                if (seen.Add(r.Ids[i])) c.Reserved.Add((PmcZones.V(sp.Position), now + ReserveSec));
            }
            filteredPoints.InsertRange(Il2CppPoints(pts));
            return true;
        }

#if SPT5
        // IL2CPP: the game takes Il2CppSystem IEnumerable<T>; interop interfaces are not C# interfaces → copy + Cast.
        private static Il2CppSystem.Collections.Generic.IEnumerable<ISpawnPoint> Il2CppPoints(List<ISpawnPoint> pts) =>
            pts.ToIl2CppList().Cast<Il2CppSystem.Collections.Generic.IEnumerable<ISpawnPoint>>();
#else
        private static List<ISpawnPoint> Il2CppPoints(List<ISpawnPoint> pts) => pts;
#endif
    }

    /// <summary>
    /// 진단(diag.log = verbose일 때만): PMC 분대가 지점을 못 고른 이유를 구역별로 20초에 한 줄. 후보마다 처음 걸린 규칙을 센다
    /// (PointPicker.FirstOk와 같은 순서·같은 엄격한 거리). 1.0 점검: 감염 판 세관에서 시작 PMC가 시작 보호 90초 뒤에야 나온 원인 확인용.
    /// </summary>
    internal static class PickDiag
    {
        private static readonly Dictionary<string, float> Last = new Dictionary<string, float>();

        /// <summary>분대 지점을 골랐을 때 한 줄: 위치, 가장 가까운 사람·PMC·예약(생성 중 분대 포함) 거리.</summary>
        internal static void Picked(RaidContext c, PmcTrySpawnPatch.Ctx ctx, BotZone z, ISpawnPoint sp, List<Actor> actors,
            List<Vec3> reserved, int inFlight, string reason, float now, bool playerPoint)
        {
            var p = PmcZones.V(sp.Position);
            double human = double.MaxValue, pmc = double.MaxValue, res = double.MaxValue;
            foreach (var a in actors)
            {
                double d = Vec3.Dist(p, a.Pos);
                if (a.Kind == ActorKind.Human) human = Math.Min(human, d);
                else if (a.Kind == ActorKind.Pmc) pmc = Math.Min(pmc, d);
            }
            foreach (var r in reserved) res = Math.Min(res, Vec3.Dist(p, r));
            string M(double d) => d == double.MaxValue ? "-" : d.ToString("0");
            Log.Verbose($"{c.S.MapId} PMC 분대 지점: {ctx.Wave.BossType} {ctx.Size}명, {ctx.Wave.Time:0}초 웨이브{(c.IsStartupWave(ctx.Wave) ? "(시작)" : "")}, 구역 {z.NameZone}, "
                + $"({p.X:0},{p.Z:0}){(playerPoint ? " 플레이어 시작 지점" : "")}, 방식 {reason}, 가장 가까운 사람 {M(human)}m·PMC {M(pmc)}m·예약 {M(res)}m(생성 중 분대 {inFlight}), "
                + (c.Started ? $"경과 {c.Elapsed:0}초" : "시작 전"));
        }

        internal static void Fail(RaidContext c, BotZone z, int total, List<Candidate> cands,
            (List<Actor> actors, List<Vec3> reserved, PickRules r)? why, float now)
        {
            if (Log.Level != "verbose") return;
            string key = c.S.Seed + ":" + z.NameZone;
            if (Last.TryGetValue(key, out var t) && now - t < 20f) return;
            Last[key] = now;
            int occ = 0, near = 0, bot = 0, prot = 0, res = 0, ok = 0;
            double humanMin = double.MaxValue;
            if (why is { } w)
            {
                foreach (var cd in cands)
                {
                    string? hit = null;
                    foreach (var a in w.actors)
                    {
                        double d = Vec3.Dist(cd.Pos, a.Pos);
                        bool hp = a.Kind == ActorKind.Human || a.Kind == ActorKind.Pmc;
                        if (a.Kind == ActorKind.Human && d < humanMin) humanMin = d;
                        if (hit != null) continue;
                        if (d < w.r.OccupiedRadius) hit = "occ";
                        else if (d < (hp ? w.r.PmcDist : w.r.BotDist)) hit = hp ? "near" : "bot";
                        else if (w.r.ProtectActive && a.Kind == ActorKind.Human && d < w.r.ProtectRadius) hit = "prot";
                    }
                    if (hit == null)
                        foreach (var rv in w.reserved)
                            if (Vec3.Dist(cd.Pos, rv) < w.r.ReserveDist) { hit = "res"; break; }
                    switch (hit) { case "occ": occ++; break; case "near": near++; break; case "bot": bot++; break; case "prot": prot++; break; case "res": res++; break; default: ok++; break; }
                }
            }
            Log.Verbose($"{c.S.MapId} PMC 지점 못 고름: 구역 {z.NameZone} 지점 {total}개 중 사용 가능 {cands.Count}개"
                + (why is { } w2 ? $" — 자리 겹침 {occ}·사람/PMC 거리 {near}·봇 거리 {bot}·시작 보호 {prot}·예약 {res}·통과 {ok}(완화 전), 가장 가까운 사람 {(humanMin == double.MaxValue ? "-" : humanMin.ToString("0"))}m, 보호 {(w2.r.ProtectActive ? "켬" : "끔")}" : " — 재사용 대기·진영 필터에 다 걸림")
                + $", 경과 {(c.Started ? c.Elapsed.ToString("0") + "초" : "시작 전")}");
        }
    }
}
