#if SPT5
using System;
using System.Reflection;
using EFT;
using Gravity.Shared;
using SPT.Reflection.Patching;

namespace Gravity.Client.Patches
{
    /// <summary>
    /// 2.0.3 #286: 같은 분대 PMC는 아군으로 판정한다.
    /// 게임은 무리의 대원 목록에 든 봇만 적 판정에서 빼는데, 대원은 활성화된 뒤에야 목록에 든다. 분대장이 먼저 나오면
    /// 그 사이의 대원이 적대 표(같은 진영 85%)로 적이 되고, 합류해도 풀리지 않아 스폰 직후 서로 쐈다(인게임: 늦게 합류한 9명 모두).
    /// 판정은 규칙을 차례로 물어 처음으로 나온 답을 쓴다. 맨 앞 규칙(죽은 대상인지)이 "결정 없음"일 때 아군이라고 답한다.
    /// 등록 함수(UpdatePlayerHostilityCollection)를 건너뛰면 안 된다: 부른 쪽이 바로 뒤에 판정한 목록에서 그 봇을 다시 꺼내므로
    /// KeyNotFoundException이 나고, 그 무리의 나머지 봇 판정이 통째로 빠진다(인게임 5판 1,023번).
    /// </summary>
    internal sealed class SquadHostilityPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            typeof(CheckDeadTargetHostilityRule).GetMethod(nameof(CheckDeadTargetHostilityRule.EvaluateHostility), new[] { typeof(BotGroupInnerHostilityData), typeof(BotHostilityData) })!;

        [PatchPostfix]
        private static void Postfix(BotGroupInnerHostilityData __0, BotHostilityData __1, ref BotHostilityStatus __result)
        {
            try
            {
                if (__result != BotHostilityStatus.Undefined || !PmcSquadGroupPatch.TryGetWave(__0, out var wave, out var side)) return;
                var bot = Cast.As<Player>(__1?.Player)?.AIData?.BotOwner;
                if (bot != null && IsMate(bot, wave, side)) __result = BotHostilityStatus.Ally;
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("SquadHostility", ex);
            }
        }

        internal static bool IsMate(BotOwner bot, IntPtr wave, WildSpawnType side)
        {
            var squad = bot.SpawnProfileData?.SpawnParams?.ShallBeGroup;
            return squad != null
                && SquadRules.KeepFriendly(wave.ToInt64(), squad.Pointer.ToInt64(), bot.Profile?.Info?.Settings?.Role == side, !bot.IsDead);
        }
    }

    /// <summary>BotsGroup.AddMember 뒤: 무리가 만들어지기 전 등 다른 길로 이미 적이 된 대원을 아군으로 되돌린다.</summary>
    internal sealed class SquadJoinPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            typeof(BotsGroup).GetMethod(nameof(BotsGroup.AddMember), new[] { typeof(BotOwner), typeof(bool) })!;

        [PatchPostfix]
        private static void Postfix(BotsGroup __instance, BotOwner member)
        {
            try
            {
                if (member == null || !PmcSquadGroupPatch.TryGetWave(__instance.BotGroupHostility?.InnerHostilityData, out var wave, out var side)
                    || !SquadHostilityPatch.IsMate(member, wave, side)) return;
                var me = member.GetPlayer?.TryCast<IPlayer>();
                if (me == null || !__instance.IsEnemy(me)) return;
                __instance.BotGroupHostility!.UpdatePlayerHostilityCollection(me, new HostilityEvaluationResult(BotHostilityStatus.Ally, "Gravity squad"));

                var all = __instance._members;
                for (int i = 0; all != null && i < all.Count; i++)
                {
                    var o = all[i];
                    if (o == null || Cast.Same(o, member)) continue;
                    o.Memory?.DeleteInfoAboutEnemy(me);
                    var other = o.GetPlayer?.TryCast<IPlayer>();
                    if (other != null) member.Memory?.DeleteInfoAboutEnemy(other);
                }
                Log.Info($"분대 적대 풀기: {side} {member.Profile?.Nickname}가 자기 분대의 적으로 올라 있어 아군으로 되돌림");
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("SquadJoin", ex);
            }
        }
    }
}
#endif
