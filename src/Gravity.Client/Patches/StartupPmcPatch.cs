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
        // 1.3.5는 4.1 vmethod_1을 둘로 나눴다: LocalBotsControllerInitialization(봇 시스템) 다음에 LocalBotsSpawnInitialization
        // (WavesSpawnScenario.Run → BossSpawnScenario.Run = 시작 PMC 타이머 등록; interop MethodXrefScanCache·Fika 5.0 HostGameController.StartBotsSystem 순서, 12-08).
        // 앞 단계 끝에서 기다리면 뒤 단계가 막혀 타이머가 0개 → 60초 헛대기였다. 그래서 뒤 단계 끝에서 기다린다.
        protected override MethodBase GetTargetMethod() => typeof(LocalGame).GetMethod(nameof(LocalGame.LocalBotsSpawnInitialization),
            BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null)!;
#else
        protected override MethodBase GetTargetMethod() => typeof(LocalGame).GetMethod("vmethod_1",
            BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(BotControllerSettings), typeof(ISpawnSystem) }, null)!;
#endif

        [PatchPostfix]
#if SPT5
        // IL2CPP: the game returns Il2CppSystem Task → wrap ours around the managed view and hand an IL2CPP Task back.
        // 봇이 꺼진 레이드는 BossSpawnScenario.Run이 안 돌아 보스 타이머 0개 → WaitForStarts의 안전장치가 바로 건너뛴다.
        private static void Postfix(LocalGame __instance, ref Il2CppSystem.Threading.Tasks.Task __result)
        {
            if (__result == null || !Plugin.SpawnActive) return;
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
                // 12-08: "0/2명, 60초"의 진짜 원인은 레이드가 바닐라 웨이브(Time -1, 타이머 없음)로 만들어진 것이었다 → RaidCreatePatch.Prefix가 고침
                // (이제 Gravity 시작 분대는 1~5초 타이머, 2/2·6/6·5/5명 3~7초). 바닐라 PMC 웨이브(Time -1)는 타이머 없이 바로 실행되므로 "타이머 0개"만으로 건너뛰지 않는다.
                // 안전장치: 실행된 PMC 웨이브도, 보스 타이머도 없으면(봇 꺼짐 등) 기다려도 생길 게 없어 60초만 늘어난다 → 건너뜀.
                if (BossTimersAtWait == 0 && StartWavesActivated == 0)
                {
                    Log.WarnOnce("startwait5", $"SPT 5.0: 시작 PMC 로딩 중 준비 건너뜀(실행된 PMC 웨이브·보스 타이머 0개) — 레이드 시작 뒤 생성");
                    return;
                }
#endif
                int scavs = c.S.Scav.StartDelaySec <= 0 ? c.S.Scav.InitialCount : 0;
                if (c.S.Cap > 0 && c.Startup.Expected + scavs > c.S.Cap) return;
                if (c.S.GroupCap.On && c.S.GroupCap.Scope == "alive") return;
                if (c.S.Caps?.PmcGroups > 0 && (c.S.StartGroups?.Count ?? 0) > c.S.Caps.PmcGroups) return;
                while (c.Startup.ShouldWait(timer.Elapsed.TotalSeconds, polls,
                    Cast.Same(RaidContext.Current, c), c.Started, Full(c)))
                {
                    polls++;
                    await Task.Delay(StartupPreparation.PollMilliseconds);
                }
                if (!Cast.Same(RaidContext.Current, c)) return;
                if (c.Startup.Prepared >= c.Startup.Expected)
                    Log.Info($"{c.S.MapId} 시작 PMC 준비 {c.Startup.Prepared}/{c.Startup.Expected}명: 추가 로딩 {timer.Elapsed.TotalSeconds:0.0}초");
                else if (c.Startup.Prepared + c.Startup.NoPlace >= c.Startup.Expected)
                    Log.Info($"{c.S.MapId} 시작 PMC 준비 {c.Startup.Prepared}/{c.Startup.Expected}명, 지금 설 자리가 없는 {c.Startup.NoPlace}명은 레이드 시작 뒤에 나옴: 추가 로딩 {timer.Elapsed.TotalSeconds:0.0}초");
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
        /// <summary>대기 시작 때 이미 실행된 PMC 웨이브 수(1.3.5 즉시 웨이브).</summary>
        private static int StartWavesActivated = -1;

        private static object? Member(Type owner, string name, object game) =>
            owner.GetProperty(name, BindingFlags.Instance | BindingFlags.Public)?.GetValue(game)
            ?? owner.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(game);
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
                bool same = Cast.Same(RaidContext.Current, c);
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
                // Fika's HostGameController is a C# class: there the same names are protected fields.
                const BindingFlags props = BindingFlags.Instance | BindingFlags.Public;
                var scavs = Member(owner, "_wavesSpawnScenario", game) as WavesSpawnScenario;
                var list = typeof(WavesSpawnScenario).GetProperty("Timers", props)?.GetValue(scavs)
                    as Il2CppSystem.Collections.Generic.List<TimerManager.ITimer>;
                if (scavs == null) Log.WarnOnce("holdtimers-spt5", "SPT 5.0: _wavesSpawnScenario를 못 찾음 — 시작 준비 중 스캐브 타이머 보류 안 함");
                Hold(list, false);
                var bosses = Member(owner, "_bossSpawnScenario", game) as BossSpawnScenario;
#else
                const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
                var scavs = owner.GetField("_wavesSpawnScenario", fields)?.GetValue(game) as WavesSpawnScenario;
                var list = typeof(WavesSpawnScenario).GetField("Timers", fields)?.GetValue(scavs) as List<TimerManager.ITimer>;
                Hold(list, false);
                var bosses = owner.GetField("_bossSpawnScenario", fields)?.GetValue(game) as BossSpawnScenario;
#endif
#if SPT5
                // 5.0 진단(verbose) + 위 안전장치 값: 보스 타이머 길이·남은 시간·활성 여부, 실행된 PMC 웨이브 수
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
                    var waves = bosses?.BossSpawnWaves;
                    int pmcWaves = 0, activated = 0, startTimes = 0;
                    var wt = new System.Text.StringBuilder();
                    for (int i = 0; waves != null && i < waves.Length && i < 64; i++)
                    {
                        var w = waves[i];
                        if (w == null || !w.BossType.IsPmcBot()) continue;
                        pmcWaves++;
                        if (w.Activated) activated++;
                        if (w.Time > 0 && w.Time <= 5) startTimes++;
                        if (pmcWaves <= 12) wt.Append($"{w.Time:0.#}{(w.ShallSpawn ? "" : "n")}{(w.Activated ? "a" : "")} ");
                    }
                    StartWavesActivated = activated;
                    Log.Verbose($"{c.S.MapId} 진단(5.0): 보스 시나리오 {(bosses == null ? "없음" : "있음")}, 타이머 {(bt == null ? "없음" : bt.Count + "개")} [길이/남음] {sb}, PMC 웨이브 {pmcWaves}(실행됨 {activated}, 5초 안 {startTimes}) [시각] {wt}, 시작 분대 예상 {c.Startup.Expected}, Time.time {Time.time:0.0}");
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
