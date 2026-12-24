using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using Gravity.Shared;
using SPT.Reflection.Patching;
using UnityEngine;

namespace Gravity.Client.Patches
{
    /// <summary>
    /// 1.1.7 #108: 레이드 중 낮밤 전환(야투경만). 봇 프로필은 레이드 시작 때 미리 만들어지므로(EFT BotProfileClient),
    /// 서버는 낮·밤 중 큰 확률로 야투경을 주고 봇마다 유지 표시를 남긴다. 봇이 실제로 나오는 순간(풀에서 꺼낼 때)
    /// 지금 게임 시각에 맞지 않으면 헬멧 mod_nvg 칸 아이템(마운트째)을 뺀다. 싱글·Fika 호스트·헤드리스 공통
    /// (모두 EFT BotProfileClient → ABotProfileCreator.GetNewProfile을 거친다). 표를 모르면 빼지 않는다.
    /// </summary>
    internal sealed class NvgPhasePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            typeof(ABotProfileCreator).GetMethod(nameof(ABotProfileCreator.GetNewProfile),
                BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(BotCreationData), typeof(bool) }, null)!;

        [PatchPostfix]
        private static void Postfix(Profile __result)
        {
            try
            {
                if (__result == null || Plugin.LastHello?.Compatible != true) return;
                var world = Singleton<GameWorld>.Instance;
                if (world == null) return;
                var id = __result.Id;
                var flags = NvgFlagCache.Get(world, id);
                if (flags == null) return;
                var hour = world.GameDateTime?.Calculate().Hour ?? 12;
                // 클라 게임 시계는 PAST 시각을 이미 반영한 실제 표시 시각이라 past=false.
                bool night = NvgPhase.IsNight(world.LocationId, hour, false);
                var c = RaidContext.Current;
                if (!NvgPhase.ShouldStrip(flags, id, night))
                {
                    if (c != null && flags.ContainsKey(id)) Bump(c, "nvgKept");
                    return;
                }
                if (Remove(__result) && c != null) Bump(c, "nvgStripped");
            }
            catch (Exception ex) { Log.InfoOnce("nvgphase", "야투경 낮밤 전환 처리 실패(그대로 둠): " + ex.Message); }
        }

        private static void Bump(RaidContext c, string key) => c.Diag[key] = (c.Diag.TryGetValue(key, out var n) ? n : 0) + 1;

        /// <summary>헬멧(Headwear 칸) 바로 아래 mod_nvg 칸 아이템을 뺀다.</summary>
        internal static bool Remove(Profile p)
        {
            var eq = p.Inventory?.Equipment;
            var helmetC = Cast.As<CompoundItem>(eq?.GetSlot(EquipmentSlot.Headwear)?.ContainedItem);
            var slot = helmetC?.Slots?.FirstOrDefault(s => s.ID == "mod_nvg");
            var item = slot?.ContainedItem;
            if (item?.CurrentAddress == null) return false;
            return !item.CurrentAddress.RemoveWithoutRestrictions(item).Failed;
        }
    }

    /// <summary>이번 레이드 유지 표시 표. 모르는 봇이 나오면 10초에 한 번까지 서버에 다시 묻는다.</summary>
    internal static class NvgFlagCache
    {
        private static GameWorld? _world;
        private static Dictionary<string, string>? _flags;
        private static float _last = -999f;

        /// <summary>레이드 끝: 지난 레이드 물건을 내려놓는다.</summary>
        internal static void Forget() { _world = null; _flags = null; _last = -999f; }

        internal static IReadOnlyDictionary<string, string>? Get(GameWorld world, string botId)
        {
            if (!Cast.Same(world, _world)) { _world = world; _flags = null; _last = -999f; }
            bool known = _flags != null && _flags.ContainsKey(botId);
            if (!known && Time.realtimeSinceStartup - _last >= 10f)
            {
                _last = Time.realtimeSinceStartup;
                var fresh = ClientLink.NvgFlags();
                if (fresh != null) _flags = fresh;
            }
            return _flags;
        }
    }
}
