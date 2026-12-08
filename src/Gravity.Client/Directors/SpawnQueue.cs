using EFT;

namespace Gravity.Client.Directors
{
    /// <summary>
    /// 게임 대기열(BotSpawner.SpawnDelaysService) 읽기·정리. 게임은 저격(marksman) 항목만 시간으로 버린다(SpawnDelaysService.ShallRemove).
    /// - 생성이 멈춘 자료(BotCreationData.SpawnStopped: 늦은 대원 버림·폐기 분대)의 항목은 재시도(CheckSpawnOnFreeAfterDelay)가 지우지 않고
    ///   돌아가므로 레이드 끝까지 WaitCount에 남는다. 점유에서 빼고(Live) 게임 대기열에서 지운다(Prune).
    /// - PMC 분대·대원 항목은 자리·지점이 날 때까지 만료 없이 남는다(대원이 분대장보다 900초 늦게 나온 판). PMC 웨이브는 대기열을 보지 않으므로
    ///   스캐브 "대기 수" 판정(ScavPending)에서는 뺀다. 빼지 않으면 기다리는 PMC가 스캐브 보충만 레이드 끝까지 막았다.
    ///   맵 상한 점유(Live)에는 남되, Gravity 대원 항목은 3분(분대장이 죽었으면 30초) 기다리면 포기한다(DropStaleEscorts).
    /// 게임 스레드에서만 부른다(대기열 루프도 게임 스레드). 할당 없음.
    /// </summary>
    internal static class SpawnQueue
    {
        /// <summary>생성이 멈춘 자료를 뺀 대기 인원(맵 상한 점유용).</summary>
        internal static int Live(BotSpawner sp) => Count(sp, false);

        /// <summary>스캐브 대기 수 판정용 대기 인원: 생성이 멈춘 자료와 PMC 항목을 뺀다.</summary>
        internal static int ScavPending(BotSpawner sp) => Count(sp, true);

        private static int Count(BotSpawner sp, bool withoutPmc)
        {
            var models = sp.SpawnDelaysService?.DelaysModels;
            if (models == null) return 0;
            int n = 0;
            for (int i = 0; i < models.Count; i++)
            {
                var m = models[i];
                var data = m?.Data;
                if (data == null || data.SpawnStopped) continue;
                if (withoutPmc && IsPmc(data)) continue;
                n += m!.Count;
            }
            return n;
        }

        /// <summary>생성이 멈춘 자료의 항목을 게임 대기열에서 지운다(게임 Remove: 다음 대기열 차례에 빠짐). 새로 넘긴 인원을 돌려준다.</summary>
        internal static int Prune(BotSpawner sp)
        {
            var svc = sp.SpawnDelaysService;
            var models = svc?.DelaysModels;
            if (svc == null || models == null) return 0;
            int n = 0;
            for (int i = 0; i < models.Count; i++)
            {
                var m = models[i];
                if (m?.Data == null || !m.Data.SpawnStopped || svc._toRemove.Contains(m)) continue;
                svc.Remove(m, SpawnDelaysService.ERemoveDelayReason.NoOneToSpawn);
                n += m.Count;
            }
            return n;
        }

        /// <summary>
        /// 오래 기다린 Gravity PMC 대원 항목을 포기한다(SquadRules.QueuedEscortExpired). 대원 항목(SimpleBotSpawnDelayModel)은 재시도
        /// 결과가 같으면 그대로 남아 CreatedTime이 첫 대기 시각이다(BotSpawner.CheckSpawnOnFreeAfterDelay·IsSame). 분대 항목(BossSpawnDelayModel)은
        /// 3초마다 새로 만들어지므로 여기서 보지 않고 PmcCapDelayPatch가 웨이브 시계로 만료시킨다. 생성 자료를 멈추면(StopSpawn: 요청 장부는
        /// StopCreationPatch가 정리) 점유(Live)에서 바로 빠지고 이어지는 Prune이 게임 대기열에서 지운다. 포기한 인원을 돌려준다.
        /// </summary>
        internal static int DropStaleEscorts(RaidContext c, BotSpawner sp)
        {
            var models = sp.SpawnDelaysService?.DelaysModels;
            if (models == null) return 0;
            float now = UnityEngine.Time.time;
            int n = 0;
            for (int i = 0; i < models.Count; i++)
            {
                if (Cast.As<SimpleBotSpawnDelayModel>(models[i]) is not { } m) continue;
                var data = m.Data;
                if (data == null || data.SpawnStopped || !c.DataOf.TryGetValue(data, out var w)) continue;
                if (ReferenceEquals(w.LeaderData, data) || !w.Wave.BossType.IsPmcBot()) continue;
                var lp = w.Leader != null ? w.Leader.GetPlayer : null;
                bool leaderAlive = w.Leader == null || (lp != null && lp.HealthController != null && lp.HealthController.IsAlive);
                float waited = now - m.CreatedTime;
                if (!Gravity.Shared.SquadRules.QueuedEscortExpired(waited, leaderAlive)) continue;
                int lost = m.Count;
                c.Dropped["lateEscort"] += lost;
                var key = w.Wave.BossType == WildSpawnType.pmcBEAR ? "pmcBEAR" : "pmcUSEC";
                c.Spawned[key] = System.Math.Max(0, c.Spawned[key] - lost);
                Log.Info($"{c.S.MapId} 대기열에서 {waited:0}초 기다린 PMC 대원 {lost}명을 포기함(분대장 {(leaderAlive ? "생존" : "사망")}, 경과 {c.Elapsed:0}초)");
                data.StopSpawn();
                n += lost;
            }
            return n;
        }

        private static bool IsPmc(BotCreationData data)
        {
            var profiles = data.Profiles;
            if (profiles == null || profiles.Count == 0) return false;
            var settings = profiles[0]?.Info?.Settings;
            return settings != null && settings.Role.IsPmcBot();
        }
    }
}
