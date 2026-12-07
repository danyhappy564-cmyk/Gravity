using EFT;

namespace Gravity.Client.Directors
{
    /// <summary>
    /// 게임 대기열(BotSpawner.SpawnDelaysService) 읽기·정리. 게임은 저격(marksman) 항목만 시간으로 버린다(SpawnDelaysService.ShallRemove).
    /// - 생성이 멈춘 자료(BotCreationData.SpawnStopped: 늦은 대원 버림·폐기 분대)의 항목은 재시도(CheckSpawnOnFreeAfterDelay)가 지우지 않고
    ///   돌아가므로 레이드 끝까지 WaitCount에 남는다. 점유에서 빼고(Live) 게임 대기열에서 지운다(Prune).
    /// - PMC 분대·대원 항목은 자리·지점이 날 때까지 만료 없이 남는다(대원이 분대장보다 900초 늦게 나온 판). PMC 웨이브는 대기열을 보지 않으므로
    ///   스캐브 "대기 수" 판정(ScavPending)에서는 뺀다. 빼지 않으면 기다리는 PMC가 스캐브 보충만 레이드 끝까지 막았다.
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

        private static bool IsPmc(BotCreationData data)
        {
            var profiles = data.Profiles;
            if (profiles == null || profiles.Count == 0) return false;
            var settings = profiles[0]?.Info?.Settings;
            return settings != null && settings.Role.IsPmcBot();
        }
    }
}
