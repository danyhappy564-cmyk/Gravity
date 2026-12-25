using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using EFT;
using SPT.Reflection.Patching;

namespace Gravity.Client.Patches
{
    /// <summary>
    /// BotSpawner.GetGroupAndSetEnemies 앞: PMC 분대 웨이브 하나 = BotsGroup 하나.
    /// 게임은 PMC 역할(pmcUSEC·pmcBEAR, 보스·호위 둘 다로 표시)을 같은 구역·같은 진영의 첫 보스 무리에 넣는다.
    /// 그 무리의 IsFull은 대원이 Active가 될 때(BotsGroup.AddMember)만 갱신되고, 분대장의 IamBoss도 무리 배정 뒤
    /// (BotSpawner.ActivateBotCallback의 SetBoss)에 켜진다. 그래서 몸을 읽는 중인 분대가 있는 구역에 같은 진영 분대가 나오면
    /// 두 분대가 한 무리로 합쳐졌다(5명 이상 무리, 동시 그룹 제한은 웨이브 크기만 봐서 막지 못함).
    /// SpawnBossAndFollowers가 웨이브마다 새로 만드는 ShallBeGroupParams를 열쇠로, 처음 온 봇이 새 무리를 만들고
    /// 같은 웨이브의 나머지 봇만 그 무리에 넣는다. 무리 생성은 원래 함수의 보스 경로와 같다(EFT 0.16.9.40743).
    /// </summary>
    internal sealed class PmcSquadGroupPatch : ModulePatch
    {
#if !SPT5
        /// <summary>웨이브(ShallBeGroupParams) → 그 웨이브의 무리. 웨이브 자료가 사라지면 항목도 사라진다.</summary>
        private static readonly ConditionalWeakTable<ShallBeGroupParams, BotsGroup> Squads = new ConditionalWeakTable<ShallBeGroupParams, BotsGroup>();
#endif

        protected override MethodBase GetTargetMethod() =>
            typeof(BotSpawner).GetMethod(nameof(BotSpawner.GetGroupAndSetEnemies), BindingFlags.Instance | BindingFlags.Public)!;

#if SPT5
        /// <summary>
        /// 5.0: 웨이브(ShallBeGroupParams 네이티브 포인터) → (그 웨이브 래퍼, 무리). 래퍼를 붙잡아 두어야 네이티브 객체가 살아 있어 포인터가 다른 웨이브에 재사용되지 않는다.
        /// ConditionalWeakTable은 관리 래퍼가 열쇠라 래퍼가 GC되면(interop 캐시는 약한 참조) 같은 웨이브를 못 찾는다 → 레이드마다 새로 쓰는 사전.
        /// </summary>
        private static readonly Dictionary<IntPtr, (ShallBeGroupParams Key, BotsGroup Group, int No, WildSpawnType Side)> Squads5 =
            new Dictionary<IntPtr, (ShallBeGroupParams, BotsGroup, int, WildSpawnType)>();
        /// <summary>무리의 적대 판정 자료(네이티브 포인터) → 그 무리를 만든 웨이브와 진영(2.0.3 분대 적대). 무리를 붙잡아 포인터가 다시 쓰이지 않는다.</summary>
        private static readonly Dictionary<IntPtr, (IntPtr Wave, WildSpawnType Side, BotsGroup Hold)> Waves5 =
            new Dictionary<IntPtr, (IntPtr, WildSpawnType, BotsGroup)>();
        private static RaidContext? _squadsRaid;
        private static int _squadNo;

        /// <summary>레이드 끝: 지난 레이드 물건을 내려놓는다.</summary>
        internal static void Forget() { Squads5.Clear(); Waves5.Clear(); _squadsRaid = null; _squadNo = 0; }

        /// <summary>Gravity가 묶은 PMC 분대 무리면 그 웨이브와 진영.</summary>
        internal static bool TryGetWave(BotGroupInnerHostilityData? data, out IntPtr wave, out WildSpawnType side)
        {
            wave = IntPtr.Zero; side = default;
            if (data == null || Waves5.Count == 0 || !Waves5.TryGetValue(data.Pointer, out var e)) return false;
            wave = e.Wave; side = e.Side;
            return true;
        }

        // 1.3.5 GetGroupAndSetEnemies(bot, zone, BotSpawnBossAndGroupParams): 네이티브 호출 목록(interop MethodXrefScanCache, 2026-12-08)은
        // IsBoss/IsFollower → Groups.TryGetValue → new BotsGroup(zone, BotGame, bot, _deadBodiesController, forBoss) → Groups.Add/AddNoKey 뿐.
        // 4.1의 GetBotEnemiesList·SetBotAsEnemy(무리 배정 때 적 등록)는 1.3.5에 없다 → 원래 함수와 같게 무리만 고른다.
        // 새 무리는 같은 생성 경로를 떼어 낸 CreateNewGroup(bot, zone, isBossOrFollower)로 만든다.
        [PatchPrefix]
        private static bool Prefix(BotSpawner __instance, BotOwner bot, BotZone zone, ref BotsGroup __result)
        {
            try
            {
                var c = RaidContext.Current;
                if (c == null || bot == null || zone == null) return true;
                if (!Cast.Same(_squadsRaid, c)) { Squads5.Clear(); Waves5.Clear(); _squadsRaid = c; _squadNo = 0; }
                var role = bot.Profile?.Info?.Settings?.Role;
                if (role == null || !role.Value.IsPmcBot()) return true;
                var squad = bot.SpawnProfileData?.SpawnParams?.ShallBeGroup;
                if (squad == null || !squad.Group) return true;

                IntPtr key = squad.Pointer;
                var side = role.Value; // 1.3.5 PMC 봇의 Info.Side는 모두 Savage(3판 기록) → 역할(pmcUSEC·pmcBEAR)로 진영을 가른다
                if (Squads5.TryGetValue(key, out var entry) && Cast.Same(entry.Group.BotZone, zone))
                {
                    if (entry.Side == side)
                    {
                        __result = entry.Group;
                        // 5.0 분대 무리 기록(verbose)
                        Log.Verbose($"분대 무리 합류: {role} {bot.Profile?.Nickname} → 무리#{entry.No}({entry.Side}, {zone.NameZone}, 목표 {squad.StartCount}, 웨이브 {key.ToInt64():X})");
                        return false;
                    }
                    // 방어: 같은 웨이브 열쇠인데 진영이 다르면(웨이브 자료 공유 등) 다른 진영 무리에 넣지 않고 새 무리.
                    Log.WarnOnce("squad-side:" + key, $"분대 무리: 웨이브 열쇠 {key.ToInt64():X}가 {entry.Side} 무리#{entry.No}와 겹침 — {side} {bot.Profile?.Nickname}는 새 무리로");
                }

                var group = __instance.CreateNewGroup(bot, zone, true);
                if (group == null) return true;
                group.TargetMembersCount = squad.StartCount;
                int no = ++_squadNo;
                Squads5[key] = (squad, group, no, side);
                var hostility = group.BotGroupHostility?.InnerHostilityData;
                if (hostility != null) Waves5[hostility.Pointer] = (key, side, group);
                else Log.WarnOnce("squad-hostility", "분대 무리: 적대 판정 자료가 없어 분대 아군 판정을 못 겁니다");
                Log.Verbose($"분대 무리 새로: {role} {bot.Profile?.Nickname} → 무리#{no}({side}, {zone.NameZone}, 목표 {squad.StartCount}, 웨이브 {key.ToInt64():X})");
                __result = group;
                return false;
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("PmcSquadGroup", ex);
                return true;
            }
        }
#else
        [PatchPrefix]
        private static bool Prefix(BotSpawner __instance, BotOwner bot, BotZone zone, ref BotsGroup __result)
        {
            try
            {
                if (RaidContext.Current == null || bot == null || zone == null) return true;
                var role = bot.Profile?.Info?.Settings?.Role;
                if (role == null || !role.Value.IsPmcBot()) return true;
                // 보스 웨이브(SpawnBossAndFollowers)로 나온 분대만. 그 밖의 PMC 생성 경로는 원래 규칙 그대로.
                var squad = bot.SpawnProfileData?.SpawnParams?.ShallBeGroup;
                if (squad == null || !squad.Group) return true;

                if (Squads.TryGetValue(squad, out var group) && Cast.Same(group.BotZone, zone))
                {
                    __instance.SetBotAsEnemy(bot);
                    __result = group;
                    return false;
                }

                // 원래 함수와 같은 순서: 적 목록을 먼저 모으고 자신을 적으로 등록한 뒤 무리를 만든다.
                var enemies = new List<BotOwner>(__instance.GetBotEnemiesList(bot));
                __instance.SetBotAsEnemy(bot);
                group = new BotsGroup(zone, __instance.BotGame, bot, enemies, __instance._deadBodiesController, __instance._allPlayers, forBoss: true);
                group.TargetMembersCount = squad.StartCount;
                __instance.Groups.Add(zone, bot.Profile!.Info.Side, group, isBossOrFollower: true);
                Squads.Remove(squad);
                Squads.Add(squad, group);
                __result = group;
                return false;
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("PmcSquadGroup", ex);
                return true;
            }
        }
#endif
    }
}
