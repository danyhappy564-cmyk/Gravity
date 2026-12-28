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
    /// 퍼센트로 정한 짝은 무리마다 주사위를 새로 굴린다. 게임은 (무리 난수 + 봇 난수) % 100을 쓰는데 두 난수가 모든 봇에게 같은 값이라(5.0, 무리 309개가 모두 86620)
    /// 78%를 넘으면 늘 적, 아니면 절대 적이 아니었다. 사용자가 퍼센트를 정하지 않은 무리의 난수는 건드리지 않는다.
    /// 서버가 사용자가 정한 줄에만 표시(중립 목록의 test)를 넣고, 여기서는 그 줄의 무리만 고친다. 목록은 무리마다 따로라 다른 봇에 번지지 않는다.
    /// </summary>
    internal sealed class OwnRelationsPatch : ModulePatch
    {
        private static readonly System.Random Dice = new();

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
                bool roll = false;
                for (int i = 0; chances != null && i < chances.Length; i++)
                {
                    if (chances[i] == null) continue;
                    __instance.EnemiesByDefault?.Remove(chances[i].Role);
                    for (int n = 0; n < neutral.Length && !roll; n++) roll = chances[i].EnemyChance > 0 && neutral[n] == chances[i].Role;
                }
                if (roll) __instance._seed = Dice.Next(100, 100000);
            }
            catch (Exception ex) { Log.ErrorOnce("OwnRelations", ex); }
        }
    }
}
#endif
