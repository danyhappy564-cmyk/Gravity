#if SPT5
using System;
using System.Reflection;
using EFT;
using HarmonyLib;
using SPT.Reflection.Patching;

namespace Gravity.Client.Patches
{
    /// <summary>
    /// 2.0.7: 적대 관계 화면에서 정한 "중립"이 봇의 타고난 적 목록보다 먼저 통하게 한다.
    /// 게임은 서버 표에 답이 없으면(중립 칸을 읽지 않고, 확률에 실패해도 답이 없다) 봇의 기본 목록으로 판정하므로, 스캐브를 러시아군과 중립으로 두어도 서로 쏜다.
    /// 서버가 사용자가 정한 줄에만 표시(중립 목록의 test)를 넣고, 여기서는 그 줄의 무리만 고친다. 목록은 무리마다 따로라 다른 봇에 번지지 않는다.
    /// </summary>
    internal sealed class OwnRelationsPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Constructor(typeof(BotGroupInnerHostilityData),
            new[] { typeof(IBotsGroup), typeof(BotSettingsComponents), typeof(AdditionalHostilitySettings), typeof(int) })!;

        [PatchPostfix]
        private static void Postfix(BotGroupInnerHostilityData __instance, AdditionalHostilitySettings __2)
        {
            try
            {
                var neutral = __2?.Neutral;
                if (__instance == null || neutral == null) return;
                bool own = false;
                for (int i = 0; i < neutral.Length && !own; i++) own = neutral[i] == WildSpawnType.test;
                if (!own) return;
                for (int i = 0; i < neutral.Length; i++)
                {
                    __instance.EnemiesByDefault?.Remove(neutral[i]);
                    __instance.WarnByDefault?.Remove(neutral[i]);
                }
                var chances = __2!.ChancedEnemies;
                for (int i = 0; chances != null && i < chances.Length; i++)
                    if (chances[i] != null) __instance.EnemiesByDefault?.Remove(chances[i].Role);
            }
            catch (Exception ex) { Log.ErrorOnce("OwnRelations", ex); }
        }
    }
}
#endif
