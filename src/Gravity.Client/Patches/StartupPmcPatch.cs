using System;
using System.Diagnostics;
using System.Collections.Generic;
using UnityEngine;
using System.Reflection;
using System.Threading.Tasks;
using Comfort.Common;
using EFT;
using EFT.Bots;
using EFT.Game.Spawning;
using Gravity.Shared;
using SPT.Reflection.Patching;

namespace Gravity.Client.Patches
{
    /// <summary>시작 분대의 몸체 준비를 로딩 단계에서 기다립니다. 상한·지점 규칙을 완화하거나 봇을 강제 생성하지 않습니다.</summary>
    internal sealed class StartupPmcPatch : ModulePatch
    {
#if SPT5
        // 1.3.5 IL2CPP names it (same parameters as 4.1 vmethod_1).
        protected override MethodBase GetTargetMethod() => typeof(LocalGame).GetMethod(nameof(LocalGame.LocalBotsControllerInitialization),
            BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(BotControllerSettings), typeof(ISpawnSystem) }, null)!;
#else
        protected override MethodBase GetTargetMethod() => typeof(LocalGame).GetMethod("vmethod_1",
            BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(BotControllerSettings), typeof(ISpawnSystem) }, null)!;
#endif

        [PatchPostfix]
#if SPT5
        // IL2CPP: the game returns Il2CppSystem Task → wrap ours around the managed view and hand an IL2CPP Task back.
        private static void Postfix(LocalGame __instance, BotControllerSettings controllerSettings, ref Il2CppSystem.Threading.Tasks.Task __result)
        {
            if (__result == null || !controllerSettings.IsEnabled || !Plugin.SpawnActive) return;
            __result = WaitForStarts(__result.AsManaged(), __instance, typeof(LocalGame)).ToIl2Cpp();
        }
#else
        private static void Postfix(LocalGame __instance, BotControllerSettings controllerSettings, ref Task __result)
        {
            if (__result == null || !controllerSettings.IsEnabled || !Plugin.SpawnActive) return;
            __result = WaitForStarts(__result, __instance, typeof(LocalGame));
        }
#endif

        /// <summary>
        /// native(봇 시스템 초기화·시나리오 Run)가 끝난 뒤 시작 분대 준비를 기다린다. owner는 _wavesSpawnScenario·_bossSpawnScenario
        /// 필드를 선언한 형식: 바닐라는 LocalGame, Fika 호스트는 HostGameController(FikaHostPatches).
        /// </summary>
        internal static async Task WaitForStarts(Task native, object game, Type owner)
        {
            await native; // 원래 초기화의 실패·취소는 그대로 전달합니다.
            var c = RaidContext.Current;
            if (c == null || c.Started) return;
            var timer = Stopwatch.StartNew();
            int polls = 0;
            try
            {
                // 로딩을 더 기다리는 동안 후속 웨이브 시계가 흘러 먼저 생성되지 않도록 보존합니다.
                c.ResumeSpawnTimers = HoldLaterTimers(game, owner, c);
                if (c.Startup.Expected == 0) return;
#if SPT5
                // 1.3.5: 이 초기화가 끝난 시점엔 보스 시나리오 타이머가 아직 0개(시작 PMC 타이머 등록이 이 단계 뒤로 옮겨짐, 12-08 진단).
                // 기다려도 시작 PMC가 생길 수 없어 60초만 늘어나므로 건너뛴다. 시작 PMC는 레이드 시작 직후 기존 대기열로 생성된다.
                if (BossTimersAtWait == 0)
                {
                    Log.InfoOnce("startwait5", $"SPT 5.0: 시작 PMC 로딩 중 준비 건너뜀(1.3.5는 이 단계에 시작 타이머가 없음) — 레이드 시작 뒤 생성");
                    return;
                }
#endif
                int scavs = c.S.Scav.StartDelaySec <= 0 ? c.S.Scav.InitialCount : 0;
                if (c.S.Cap > 0 && c.Startup.Expected + scavs > c.S.Cap) return;
                if (c.S.GroupCap.On && c.S.GroupCap.Scope == "alive") return;
                if (c.S.Caps?.PmcGroups > 0 && (c.S.StartGroups?.Count ?? 0) > c.S.Caps.PmcGroups) return;
                while (c.Startup.ShouldWait(timer.Elapsed.TotalSeconds, polls,
                    ReferenceEquals(RaidContext.Current, c), c.Started, Full(c)))
                {
                    polls++;
                    await Task.Delay(StartupPreparation.PollMilliseconds);
                }
                if (!ReferenceEquals(RaidContext.Current, c)) return;
                if (c.Startup.Prepared >= c.Startup.Expected)
                    Log.Info($"{c.S.MapId} 시작 PMC 준비 {c.Startup.Prepared}/{c.Startup.Expected}명: 추가 로딩 {timer.Elapsed.TotalSeconds:0.0}초");
                else Log.Warn($"{c.S.MapId} 시작 PMC 준비 대기 종료 {c.Startup.Prepared}/{c.Startup.Expected}명({timer.Elapsed.TotalSeconds:0.0}초): 남은 생성은 기존 대기열로 진행");
            }
            catch (Exception ex)
            {
                c.ResumeSpawnTimers?.Invoke();
                c.ResumeSpawnTimers = null;
                Log.ErrorOnce("StartupPmc", ex); // 추가 대기 실패가 레이드 진입을 막지 않게 합니다.
            }
        }

#if SPT5
        /// <summary>대기 시작 때 본 보스 시나리오 타이머 수(HoldLaterTimers가 채움).</summary>
        private static int BossTimersAtWait = -1;
#endif

        private static Action HoldLaterTimers(object game, Type owner, RaidContext c)
        {
            var held = new List<(TimerManager.ITimer timer, float remaining)>();
#if SPT5
            void Hold(Il2CppSystem.Collections.Generic.List<TimerManager.ITimer>? list, bool keepInitial)
#else
            void Hold(List<TimerManager.ITimer>? list, bool keepInitial)
#endif
            {
                if (list == null) return;
                for (int i = 0; i < list.Count && i < 1024; i++)
                {
                    var timer = list[i];
                    if (timer == null || !timer.IsActive || keepInitial && timer.Duration <= 5f) continue;
                    held.Add((timer, Math.Max(0, timer.TimeLeft)));
                    // Restart는 네이티브 타이머 정렬 목록에도 새 종료 시각을 반영합니다.
                    timer.Restart(float.MaxValue);
                }
            }
            void Resume()
            {
                bool same = ReferenceEquals(RaidContext.Current, c);
                for (int i = 0; i < held.Count; i++)
                {
                    var entry = held[i];
                    if (!entry.timer.IsActive) continue;
                    if (same) entry.timer.Restart(Time.time + entry.remaining);
                    else entry.timer.Stop();
                }
                held.Clear();
            }
            try
            {
#if SPT5
                // IL2CPP interop: every game field is a public instance property (GetField finds nothing).
                const BindingFlags props = BindingFlags.Instance | BindingFlags.Public;
                var scavs = owner.GetProperty("_wavesSpawnScenario", props)?.GetValue(game) as WavesSpawnScenario;
                var list = typeof(WavesSpawnScenario).GetProperty("Timers", props)?.GetValue(scavs)
                    as Il2CppSystem.Collections.Generic.List<TimerManager.ITimer>;
                if (scavs == null) Log.WarnOnce("holdtimers-spt5", "SPT 5.0: _wavesSpawnScenario를 못 찾음 — 시작 준비 중 스캐브 타이머 보류 안 함");
                Hold(list, false);
                var bosses = owner.GetProperty("_bossSpawnScenario", props)?.GetValue(game) as BossSpawnScenario;
#else
                const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
                var scavs = owner.GetField("_wavesSpawnScenario", fields)?.GetValue(game) as WavesSpawnScenario;
                var list = typeof(WavesSpawnScenario).GetField("Timers", fields)?.GetValue(scavs) as List<TimerManager.ITimer>;
                Hold(list, false);
                var bosses = owner.GetField("_bossSpawnScenario", fields)?.GetValue(game) as BossSpawnScenario;
#endif
#if SPT5
                // 진단(12-08): 1.3.5에서 시작 PMC가 대기 중에 안 만들어짐 — 보스 타이머 길이·남은 시간·활성 여부
                try
                {
                    var bt = bosses?.Timers;
                    var sb = new System.Text.StringBuilder();
                    for (int i = 0; bt != null && i < bt.Count && i < 40; i++)
                    {
                        var t = bt[i];
                        if (t != null) sb.Append($"{t.Duration:0.#}/{t.TimeLeft:0.#}{(t.IsActive ? "" : "x")} ");
                    }
                    BossTimersAtWait = bt?.Count ?? 0;
                    Log.Verbose($"{c.S.MapId} 진단: 보스 시나리오 {(bosses == null ? "없음" : "있음")}, 타이머 {(bt == null ? "없음" : bt.Count + "개")} [길이/남음] {sb}, 시작 분대 예상 {c.Startup.Expected}, Time.time {Time.time:0.0}");
                }
                catch (Exception ex) { Log.Warn("진단 실패: " + ex.Message); }
#endif
                Hold(bosses?.Timers, true); // 시작 PMC 1~5초 타이머는 준비를 진행하게 둡니다.
                return Resume;
            }
            catch { Resume(); throw; }
        }

        private static bool Full(RaidContext c)
        {
            if (c.S.Cap <= 0) return false;
            var world = Singleton<GameWorld>.Instance;
            if (world == null) return false;
            int occupied = 0;
            var alive = world.AllAlivePlayersList;
            for (int i = 0; i < alive.Count && i < 256; i++)
            {
                var p = alive[i];
                if (p == null || !p.IsAI) continue;
                var role = p.Profile?.Info?.Settings?.Role;
                if (role == null || !c.IsCapExcluded(role.Value)) occupied++;
            }
            return occupied >= c.S.Cap;
        }
    }
}
