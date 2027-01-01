#if SPT5
using System;
using System.Reflection;
using Comfort.Common;
using EFT;
using EFT.Game.Spawning;
using SPT.Reflection.Patching;

namespace Gravity.Client.Patches
{
    /// <summary>
    /// 산 사람이 없는 레이드(Fika 관전 호스트: 호스트 몸은 죽어 있음)의 스캐브 지점. 게임의 SpawnPoint.IsInPlayersIndividualLimits는
    /// 지점에서 가장 가까운 산 사람을 찾아 그 사람의 한도를 보는데, 사람이 없으면 한도를 보기 전에 false라 모든 지점이 떨어지고
    /// 스캐브 웨이브가 대기열에 남는다(2.0.5에서 푼 플레이어당 한도까지 가지 못함). SPT 4.1은 SPT.Custom이 AI PMC를 사람처럼 세어
    /// 나왔는데 5.0에는 그 패치가 없다. Gravity가 스캐브를 관리하는 레이드에서 산 사람이 하나도 없을 때만 통과시킨다. 사람이 있으면 그대로다.
    /// 대기 중이던 인원은 게임의 SpawnDelaysService가 3초마다 다시 넣어 알아서 빠진다. 사람이 없으면 게임은 나온 인원을 누구의 한도에도
    /// 더하지 않는다(IncreaseUsedPlayerSpawnsForNearestPlayer·CalcMultiSpawnDelay는 null이면 그냥 지나감).
    /// </summary>
    internal sealed class SpectatorScavPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            typeof(SpawnPoint).GetMethod(nameof(SpawnPoint.IsInPlayersIndividualLimits), BindingFlags.Instance | BindingFlags.Public, null,
                new[] { typeof(BotCreationData) }, null)!;

        [PatchPostfix]
        private static void Postfix(BotCreationData creationData, ref bool __result)
        {
            try
            {
                if (__result) return;
                var c = RaidContext.Current;
                if (c == null || c.S.Scav == null || !c.S.Scav.Managed || AnyHumanAlive()) return;
                var profile = creationData?._profileData;
                if (profile == null || !profile.TryGetRole(out var role, out _) || !ScavPointFilter.ScavRole(role)) return;
                __result = true;
                Log.InfoOnce("SpectatorScav", "산 사람이 없음: 게임이 스캐브 지점을 플레이어당 한도에서 거르지 않게 함");
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("SpectatorScav", ex);
            }
        }

        private static bool AnyHumanAlive()
        {
            var alive = Singleton<GameWorld>.Instance?.AllAlivePlayersList;
            if (alive == null) return true; // 알 수 없으면 게임 판단 그대로
            for (int i = 0; i < alive.Count; i++)
            {
                var p = alive[i];
                if (p != null && !p.IsAI) return true;
            }
            return false;
        }
    }
}
#endif
