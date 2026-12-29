using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using EFT;
using EFT.Game.Spawning;
using Gravity.Shared;
using HarmonyLib;
using SPT.Reflection.Patching;
using UnityEngine;
#if SPT5
// IL2CPP: 게임 함수의 Task·콜백은 Il2CppSystem 형식이라 패치 인자도 그 형식이어야 Harmony가 건다(12-08 실행 시험). 몸체는 관리 Task로 본다(NativeScope.M/G).
using GTask = Il2CppSystem.Threading.Tasks.Task;
using GOwnerCb = Il2CppSystem.Action<EFT.BotOwner>;
using GPoints = Il2CppSystem.Collections.Generic.List<EFT.Game.Spawning.ISpawnPoint>;
#else
using GTask = System.Threading.Tasks.Task;
using GOwnerCb = System.Action<EFT.BotOwner>;
using GPoints = System.Collections.Generic.List<EFT.Game.Spawning.ISpawnPoint>;
#endif

namespace Gravity.Client.Patches
{
    /// <summary>
    /// 게임 자체 상한 검사(BotSpawner.CheckOnMax)를 Gravity 요청에 한해 고치는 범위 표시(1.0, Codex 검토 1번·재검토 1·3번).
    /// Excluded = 뺄 팩션 봇 수(-1이면 Gravity 요청 아님 → 바닐라 검사 그대로), Own = 지금 검사받는 요청의 예약 키(자기 예약은 더하지 않는다).
    /// 게임 스레드에서만 쓴다. 표시를 켜는 패치는 모두 같은 호출 안(동기 구간)에서 켜고 끈다.
    /// </summary>
    internal static class NativeScope
    {
        internal static int Excluded = -1;
        internal static object? Own;

        /// <summary>앞단 예약 없이 들어온 Gravity 분대(서버 계획 분대)면 true: 검사를 통과하는 순간 분대 전체를 예약한다(3차 재검토 1번).</summary>
        internal static bool ReserveOnPass;

        /// <summary>Gravity PMC 분대(근처 보충 제외) 검사면 true: 상한 표 "PMC 동시 무리 최대"에 닿았으면 대기열로 보낸다(1.0).</summary>
        internal static bool PmcWave;
        internal static bool Blocked;

        /// <summary>2.0.0 좀비판(스폰은 게임, 상한만 Gravity): 지금 검사받는 무리. 예약은 RaidContext.CapOnlyHeld.</summary>
        internal static BossLocationSpawn? CapOnlyWave;

        internal static void Set(RaidContext c, object own, bool reserveOnPass = false, bool pmcWave = false)
        {
            Excluded = c.CountCapExcluded();
            Own = own;
            ReserveOnPass = reserveOnPass;
            PmcWave = pmcWave;
        }

        /// <summary>게임 Task ↔ 관리 Task(4.1은 같은 것).</summary>
#if SPT5
        internal static Task? M(GTask? t) => t?.AsManaged();
        internal static GTask G(Task t) => t.ToIl2Cpp();
#else
        internal static Task? M(GTask? t) => t;
        internal static GTask G(Task t) => t;
#endif

        internal static void Clear()
        {
            CapOnlyWave = null;
            Excluded = -1;
            Own = null;
            ReserveOnPass = false;
            PmcWave = false;
            Blocked = false;
        }
    }

    /// <summary>
    /// BotBossSpawn.Spawn(BotBossSpawn.cs:250) 앞뒤: Gravity 분대(PMC 역할 또는 근처 보충 웨이브)의 상한 검사 동안만 범위를 표시한다.
    /// Spawn은 async지만 상한 검사(_spawner.CheckOnMax)는 첫 await(프로필 받기) 전에 같은 호출 안에서 돈다. 그래서 Prefix에서 켜고
    /// Postfix(첫 await에서 돌아온 뒤)에서 끄면 그 검사만 고칠 수 있다. 대기열 재시도(CheckSpawnAfterDelay → Spawn)도 같은 길이다.
    /// </summary>
    internal sealed class BossSpawnScopePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            typeof(BotBossSpawn).GetMethod(nameof(BotBossSpawn.Spawn), BindingFlags.Instance | BindingFlags.Public)!;

        [PatchPrefix]
        private static bool Prefix(BotBossSpawn __instance, BossLocationSpawn wave, BotSpawnParams spawnParams,
            BotCreationData data, ref GTask __result, ref bool __state)
        {
            NativeScope.Clear();
            __state = wave != null && wave.IgnoreMaxBots;
            try
            {
                var c = RaidContext.Current;
                if (c == null && wave != null && RaidContext.CapOnly > 0)
                {
                    // 상한을 무시하는 무리는 검사 없이 나오므로 여기서 자리만 적어 둔다(뒤에 검사받는 무리가 이 인원을 보게).
                    if (wave.IgnoreMaxBots) RaidContext.CapOnlyHeld.Pass(wave, ActualEscorts(wave) + 1, Time.time);
                    else NativeScope.CapOnlyWave = wave;
                    return true;
                }
                if (c == null || wave == null) return true;
                // 근처 보충 웨이브: 생성 인자를 기억해 두면 ActivateBotPatch가 그 스캐브를 assault로 둔다(RaidContext.NearSpawnParams).
                if (spawnParams != null && c.NearWaves.TryGetValue(wave, out _)) c.NearSpawnParams.GetValue(spawnParams, _ => wave);
                bool owned = c.Owns(wave);
                var kind = c.KindOf(wave.BossType);
                if (!owned && (c.S.Caps == null || Array.IndexOf(CapKinds.Table, kind) < 0)) return true;
                var watch = c.WatchWave(wave, spawnParams);
                if (watch.Life.Terminal) { __result = NativeScope.G(Task.CompletedTask); return false; }
                if (data != null) c.WatchSquad(data, wave);
                c.SyncRequests();
                bool blocked = wave.BossType.IsPmcBot() && c.PmcGroupsFull(wave);
                int escorts = ActualEscorts(wave);
                int max = CapKinds.MaxOf(c.S.Caps, kind);
                if (max > 0)
                {
                    int used = c.CountKind(kind) + c.Requests.Pending(kind, wave);
                    int fit = CapKinds.FitEscorts(max, used, escorts);
                    if (fit < 0) blocked = true;
                    else if (!c.Requests.Contains(wave)) escorts = fit;
                    else if (used + escorts + 1 > max) blocked = true;
                }
                TrimEscorts(wave, escorts);
                if (!blocked) c.Requests.Claim(wave, kind, escorts + 1, wave.BossType.IsPmcBot());
                // 개수/종류 제한은 IgnoreMaxBots와 독립입니다. 차단된 상한 무시 웨이브도 게임의 기존 대기열을 탑니다.
                if (blocked) wave.IgnoreMaxBots = false;
                NativeScope.Set(c, wave, reserveOnPass: !__state);
                NativeScope.Blocked = blocked;
                // 진단(verbose): 게임이 Gravity PMC 분대를 처음 부른 시각(대기열 재시도는 data가 있어 빠짐)
                if (data == null && wave.BossType.IsPmcBot())
                    Log.Verbose($"{c.S.MapId} PMC 분대 호출({wave.Time:0}초 웨이브, {1 + escorts}명): 그룹 제한 막힘 {(blocked ? "예" : "아니오")}, {(c.Started ? "경과 " + c.Elapsed.ToString("0") + "초" : "시작 전")}");
            }
            catch (Exception ex)
            {
                NativeScope.Clear();
                Log.ErrorOnce("BossSpawnScope", ex);
            }
            return true;
        }

        internal static int ActualEscorts(BossLocationSpawn wave)
        {
            var list = wave.GetEscors();
            if (list == null) return Math.Max(0, wave.EscortCount);
            int n = 0;
            for (int i = 0; i < list.Count; i++) n += Math.Max(0, list[i].BossEscortAmount);
            return n;
        }

        private static void TrimEscorts(BossLocationSpawn wave, int budget)
        {
            var list = wave.GetEscors();
            if (list != null)
            {
                budget = EscortBudget.Apply(list, budget, x => x.BossEscortAmount, (x, n) => x.BossEscortAmount = n);
                // Init 이전 자료에도 같은 수를 남깁니다. 실제 생성은 위 _subDatas를 사용합니다.
                if (wave.Supports != null)
                    for (int i = 0; i < wave.Supports.Length; i++) wave.Supports[i].BossEscortAmount = i < list.Count ? list[i].BossEscortAmount : 0;
            }
            wave.EscortCount = budget;
        }

        [PatchPostfix]
        private static void Postfix(BossLocationSpawn wave, GTask __result, bool __state)
        {
            NativeScope.Clear();
            if (wave != null) wave.IgnoreMaxBots = __state;
            var c = RaidContext.Current;
            if (c == null || wave == null || __result == null || !c.Tracks(wave)) return;
            var r = NativeScope.M(__result)!;
            if (r.IsCompleted) { if (r.IsFaulted || r.IsCanceled) c.CancelWave(wave); return; }
            r.ContinueWith(t => { if (t.IsFaulted || t.IsCanceled) c.CancelWave(wave); }, TaskContinuationOptions.ExecuteSynchronously);
        }

        [PatchFinalizer]
        private static void Finalizer(BossLocationSpawn wave, bool __state, Exception __exception)
        {
            NativeScope.Clear();
            if (wave != null) wave.IgnoreMaxBots = __state;
            if (__exception != null && wave != null) RaidContext.Current?.CancelWave(wave);
        }
    }

    /// <summary>
    /// BotSpawner.CheckOnMax(BotSpawner.cs:424) 앞: NativeScope가 켜진 Gravity 요청 검사일 때만
    /// 점유 = max(생존+생성 중, 생존+로딩) − 상한 제외 팩션 + 다른 Gravity 요청의 "진행 중" 예약(분대 대원 생성 대기 등)으로 다시 계산한다.
    /// 그 밖(서버 계획 웨이브·보스·다른 모드)은 바닐라 그대로. 대기열과 "대기 중" 예약은 세지 않는다: 이 검사는 대기열에서 다시 나온
    /// 요청 자신에게도 불리므로, 대기 몫을 세면 대기 요청끼리 서로를 막아 영영 못 나올 수 있다(앞단 검사 RaidContext.TryReserve는 센다).
    /// </summary>
    internal sealed class CheckOnMaxPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            typeof(BotSpawner).GetMethod(nameof(BotSpawner.CheckOnMax), BindingFlags.Instance | BindingFlags.Public)!;

        /// <summary>
        /// 좀비판 상한 검사. 게임 검사는 이미 만들고 있는 봇만 세는데, 판 시작 무리는 같은 순간에 검사받아 서로를 못 보고 모두 통과한다
        /// (12-10 좀비 공장: 상한 14에 37명). 방금 통과한 무리의 인원을 잠깐 같이 센다. 막힌 무리는 게임 대기열이 다시 부른다.
        /// </summary>
        private static bool CapOnly(BotSpawner spawner, BossLocationSpawn wave, int want, ref int toDelay, ref int toSpawn)
        {
            try
            {
                int size = BossSpawnScopePatch.ActualEscorts(wave) + 1; // 게임이 넘긴 want에는 만들지 않는 호위 수가 더해져 있다
                int alive = Math.Max(spawner.AllBotsWithLoaded, spawner.AliveAndLoadingBotsCount);
                if (RaidContext.CapOnlyHeld.TryPass(wave, size, RaidContext.CapOnly, alive, Time.time)) { toDelay = 0; toSpawn = want; }
                else
                {
                    toDelay = want; toSpawn = 0;
                    Log.Verbose($"좀비판 무리 대기({wave.BossName} {size}명): 지금 {alive}, 상한 {RaidContext.CapOnly}");
                }
                return false;
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("CapOnly", ex);
                return true;
            }
        }

        [PatchPrefix]
        private static bool Prefix(BotSpawner __instance, int wantSpawn, ref int toDelay, ref int toSpawn, bool calcOnlySimpleBots)
        {
            if (NativeScope.CapOnlyWave is { } zw && !calcOnlySimpleBots && __instance != null) return CapOnly(__instance, zw, wantSpawn, ref toDelay, ref toSpawn);
            int excluded = NativeScope.Excluded;
            if (excluded < 0 || calcOnlySimpleBots || __instance == null) return true;
            try
            {
                var c = RaidContext.Current;
                int others = c?.Ledger.HeldInFlight(Time.time, NativeScope.Own) ?? 0;
                int occupied = Math.Max(0, Math.Max(__instance.AllBotsWithLoaded, __instance.AliveAndLoadingBotsCount) - excluded) + others + (c?.DeadSeats() ?? 0);
                int room = __instance.MaxBots <= 0 ? int.MaxValue : __instance.MaxBots - occupied;
                // 상한 표 "PMC 동시 무리 최대"(1.0): 서버 계획 분대도 꽉 찼으면 게임 대기열에서 기다린다
                if (NativeScope.Blocked) room = 0;
                if (room <= 0) { toDelay = wantSpawn; toSpawn = 0; }
                else if (room < wantSpawn) { toDelay = wantSpawn - room; toSpawn = room; }
                else { toDelay = 0; toSpawn = wantSpawn; }
                // 서버 계획 분대: 통과하면 분대 전체를 지금 예약(프로필 받는 동안·대원 생성 전까지 다른 요청이 이 자리를 못 쓰게)
                if (toDelay == 0 && NativeScope.ReserveOnPass && c != null && NativeScope.Own != null)
                {
                    c.Ledger.Hold(NativeScope.Own, wantSpawn, false, Time.time);
                    NativeScope.ReserveOnPass = false;
                }
                return false;
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("CheckOnMax", ex);
                return true;
            }
        }
    }

    /// <summary>
    /// BotBossSpawn.SpawnBossSupports(BotBossSpawn.cs:509) 뒤: 분대장이 활성화된 뒤 대원 생성을 시작하는 함수다. 이 Task가 끝나면
    /// 대원도 게임 집계(생성 중 또는 대기열)에 잡혔으므로 그 분대의 남은 예약을 푼다(재검토 1번). 대원 생성은 상한 검사를 하지 않으므로
    /// (withCheckMinMax:false, BotSpawner.cs:506) 그 전까지 예약으로 자리를 잡아 둬야 다른 요청이 그 자리를 쓰지 않는다.
    /// 앞에서는 Gravity가 낸 분대의 대원을 분대장 자리에 바로 내게 한다(forceSpawn, JoinsLeader — rootdarkarchon의 PR #10).
    /// </summary>
    internal sealed class BossSupportsPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            typeof(BotBossSpawn).GetMethod(nameof(BotBossSpawn.SpawnBossSupports), BindingFlags.Instance | BindingFlags.Public)!;

        // Season Backport도 이 함수 앞에서 forceSpawn을 바꾼다: 게임이 준 값을 봐야 하므로 먼저 돈다.
        [PatchPrefix, HarmonyPriority(Priority.First)]
        private static bool Prefix(BossLocationSpawn wave, GPoints pointsToSpawn, ref bool forceSpawn, ref GTask __result, out bool __state)
        {
            __state = false;
            var c = RaidContext.Current;
            if (c == null || wave == null || !c.WatchOf.TryGetValue(wave, out var w)) return true;
            if (SquadLifecycle.AnsweredWithoutSpawning(Plugin.SeasonBackportPresent, wave.IsStartWave(), forceSpawn)) return true;
            if (w.Life.StartSupports())
            {
                __state = true;
                if (!forceSpawn) forceSpawn = JoinsLeader(c, wave, pointsToSpawn);
                return true;
            }
            __result = NativeScope.G(Task.CompletedTask);
            return false;
        }

        /// <summary>
        /// 게임은 시작 뒤 웨이브의 대원을 forceSpawn:false로 낸다. 대원 지점은 분대장 지점의 복제라 재사용 대기(SpawnSystem.IsValidSpawn →
        /// NextBornTime, 분대장을 고른 때부터 14초 이상)에 걸리고, 게임은 지점을 버린 채 대기열에 넣어 구역 아무 곳에 따로 낸다.
        /// Gravity가 낸 분대(PMC·근처 보충)는 시작 분대처럼 분대장 자리에 낸다. 그 사이 사람이 분대장 지점의 사람 거리 안으로 왔으면 게임대로 둔다.
        /// </summary>
        private static bool JoinsLeader(RaidContext c, BossLocationSpawn wave, GPoints points)
        {
            try
            {
                if (points == null || points.Count == 0 || !c.Owns(wave)) return false;
                // 분대장 지점을 고를 때의 사람 거리: 근처 보충은 최소 거리, PMC 분대는 완화된 PMC 거리(늦은 대원 판정과 같음).
                double min = c.NearWaves.TryGetValue(wave, out _) ? c.S.Near.MinDist : c.S.PmcDist * 0.75;
                double human = NearestHuman(points[0].Position);
                if (human >= min) return true;
                Log.Verbose($"{c.S.MapId} 분대 대원을 분대장 자리에 내지 않음(게임대로): {wave.BossType}, {wave.Time:0}초 웨이브, 사람 {human:0}m < {min:0}m");
                return false;
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("JoinsLeader", ex);
                return false;
            }
        }

        /// <summary>pos에서 가장 가까운 사람까지 거리(사람이 없으면 double.MaxValue).</summary>
        internal static double NearestHuman(Vector3 pos)
        {
            double best = double.MaxValue;
            var gw = Comfort.Common.Singleton<GameWorld>.Instance;
            if (gw == null) return best;
            var alive = gw.AllAlivePlayersList;
            for (int i = 0; i < alive.Count && i < 256; i++)
            {
                var p = alive[i];
                if (p != null && !p.IsAI) best = Math.Min(best, Vector3.Distance(p.Position, pos));
            }
            return best;
        }

        [PatchPostfix]
        private static void Postfix(BossLocationSpawn wave, GTask __result, bool __state)
        {
            if (!__state) return; // 중복 호출을 건너뛴 Task로 진행 중인 예약을 풀지 않습니다.
            var c = RaidContext.Current;
            if (c == null || wave == null || !c.WatchOf.TryGetValue(wave, out var w) || w.EscortTask) return;
            Finish(c, w, NativeScope.M(__result));
        }

        internal static void Finish(RaidContext c, RaidContext.SquadWatch w, Task? task)
        {
            if (task == null || task.IsCompleted) { c.FinishSubmission(w); return; }
            task.ContinueWith(_ => c.FinishSubmission(w), TaskContinuationOptions.ExecuteSynchronously);
        }
    }

    /// <summary>Supports 경로는 SpawnBossSupports가 기다리지 않는 별도 Task입니다. 이 실제 작업 끝에서 예약을 정리합니다.</summary>
    internal sealed class SpawnEscortPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => typeof(BotBossSpawn).GetMethod(nameof(BotBossSpawn.SpawnEscort))!;
        [PatchPrefix]
        private static void Prefix(BossLocationSpawn wave)
        {
            var c = RaidContext.Current;
            if (c != null && c.WatchOf.TryGetValue(wave, out var w)) w.EscortTask = true;
        }
        [PatchPostfix]
        private static void Postfix(BossLocationSpawn wave, GTask __result)
        {
            var c = RaidContext.Current;
            if (c != null && c.WatchOf.TryGetValue(wave, out var w)) BossSupportsPatch.Finish(c, w, NativeScope.M(__result));
        }
    }

    /// <summary>
    /// BotBossSpawn.SpawnBossMain(BotBossSpawn.cs:555) 앞: 추적 중인 분대(RaidContext.SquadOf)의 분대장 생성 콜백을 감싸,
    /// 분대장이 실제로 만들어졌는지 표시하고 활성화 실패(ActiveFail)를 지켜본다(4차 재검토 1번). 게임 콜백은 그대로 부른다.
    /// </summary>
    internal sealed class SpawnBossMainPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            typeof(BotBossSpawn).GetMethod(nameof(BotBossSpawn.SpawnBossMain), BindingFlags.Instance | BindingFlags.Public)!;

        [PatchPrefix]
        private static void Prefix(BotCreationData creationData, ref GOwnerCb callback)
        {
            try
            {
                var c = RaidContext.Current;
                if (c == null || creationData == null || !c.SquadOf.TryGetValue(creationData, out var w)) return;
                var inner = callback;
                // 관리 람다 → GOwnerCb(5.0은 Il2CppSystem.Action 변환 연산자)
                callback = (Action<BotOwner>)(owner =>
                {
                    try
                    {
                        if (!w.Life.SeeLeader()) return;
                        if (owner != null && !c.LeaderOf.TryGetValue(owner, out _))
                        {
                            c.LeaderOf.Add(owner, w);
                            Action? unsubscribe = null;
                            Action<EBotState> onState = state =>
                            {
                                if (state == EBotState.Active) unsubscribe?.Invoke();
                                else if (state == EBotState.ActiveFail) { unsubscribe?.Invoke(); c.SquadFailed(w, "활성화 실패"); }
                            };
                            if (owner.BotState == EBotState.ActiveFail) c.SquadFailed(w, "활성화 실패");
                            else if (owner.BotState != EBotState.Active) unsubscribe = BotStateEvents.Subscribe(owner, onState);
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.ErrorOnce("SpawnBossMain.Watch", ex);
                    }
                    inner?.Invoke(owner!);
                    // 로딩 중에는 분대장 Active 이벤트가 오지 않습니다. 몸체가 준비되면 같은 네이티브 대원 경로를 한 번 시작합니다.
                    if (owner != null && !c.Started && Cast.Same(RaidContext.Current, c) && !w.Life.Terminal)
                    {
                        var prepare = w.PrepareStarts;
                        w.PrepareStarts = null;
                        prepare?.Invoke();
                    }
                });
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("SpawnBossMain", ex);
            }
        }
    }

    /// <summary>
    /// BotCreatorClient.ActivateBot(BotCreationData, …)(BotCreatorClient.cs:165) 뒤: 봇 하나를 만드는 Task. 분대장 생성 자료의 Task가 끝났는데
    /// 분대장 콜백이 없었으면(프로필·플레이어 생성 null·취소) 분대장은 만들어지지 않았다 → 남은 대원 예약을 푼다(4차 재검토 1번).
    /// 성공이면 콜백이 이 Task 안에서 먼저 불린다(method_0 → method_3 → callback).
    /// </summary>
    internal sealed class ActivateBotPatch : ModulePatch
    {
#if SPT5
        // 1.3.5: bool shallBeGroup → BotSpawnBossAndGroupParams(IsBoss·ShallBeGroup 구조체), 그룹 함수 Func`4, 콜백·취소 토큰은 Il2CppSystem 형식
        protected override MethodBase GetTargetMethod() =>
            typeof(BotCreatorClient).GetMethod(nameof(BotCreatorClient.ActivateBot), BindingFlags.Instance | BindingFlags.Public, null,
                new[] { typeof(BotCreationData), typeof(BotZone), typeof(BotSpawnBossAndGroupParams), typeof(Il2CppSystem.Func<BotOwner, BotZone, BotSpawnBossAndGroupParams, BotsGroup>),
                    typeof(Il2CppSystem.Action<BotOwner>), typeof(Il2CppSystem.Threading.CancellationToken) }, null)!;
#else
        protected override MethodBase GetTargetMethod() =>
            typeof(BotCreatorClient).GetMethod(nameof(BotCreatorClient.ActivateBot), BindingFlags.Instance | BindingFlags.Public, null,
                new[] { typeof(BotCreationData), typeof(BotZone), typeof(bool), typeof(Func<BotOwner, BotZone, BotsGroup>), typeof(Action<BotOwner>), typeof(System.Threading.CancellationToken) }, null)!;
#endif

        internal sealed class Activation
        {
            internal RaidContext Raid = null!;
            internal RaidContext.SquadWatch Watch = null!;
            internal bool Callback;
            /// <summary>이 생성 자료로 이미 나온 몸 수(늦은 대원을 버릴 때 남은 인원 계산).</summary>
            internal int Made;
        }

        [PatchPrefix]
#if SPT5
        private static bool Prefix(BotCreationData data, ref BotSpawnBossAndGroupParams groupParams, ref GOwnerCb callback, ref Activation? __state)
        {
            bool shallBeGroup = groupParams.ShallBeGroup;
            bool run = Core(data, ref shallBeGroup, ref callback, ref __state);
            groupParams.ShallBeGroup = shallBeGroup;
            return run;
        }

        private static bool Core(BotCreationData data, ref bool shallBeGroup, ref GOwnerCb callback, ref Activation? __state)
#else
        private static bool Prefix(BotCreationData data, ref bool shallBeGroup, ref GOwnerCb callback, ref Task __result, ref Activation? __state)
#endif
        {
            var c = RaidContext.Current;
            if (c == null || data == null) return true;
            // 근처 보충 스캐브 한 마리는 assault 그대로: 이 경로의 shallBeGroup은 역할 바꾸기(assault → assaultGroup)에만 쓰이고 무리 묶기는 groupAction이 한다.
            // 2명 이상 무리(StartCount = 호위 + 1)는 바닐라 무리 웨이브(BotSpawner의 ChanceGroup)처럼 assaultGroup으로 둔다.
            if (shallBeGroup && c.IsNearData(data) && (data.SpawnParams?.ShallBeGroup?.StartCount ?? 1) <= 1) shallBeGroup = false;
            if (!c.DataOf.TryGetValue(data, out var w)) return true;
            bool leader = Cast.Same(w.LeaderData, data);
            if (w.Life.Terminal && (leader || !w.SupportsStarted)) data.StopSpawn();
            var state = __state = new Activation { Raid = c, Watch = w };
            var inner = callback;
            callback = (Action<BotOwner>)(owner =>
            {
                if (owner == null) return;
                if (w.Life.Terminal && (leader || !w.SupportsStarted))
                {
                    // 네이티브 완료 콜백은 취소 상태에서 카운터·플레이어를 정리하며 분대장 콜백은 호출하지 않습니다.
                    data.StopSpawn();
                    inner?.Invoke(owner);
                    return;
                }
                if (!leader && LateEscort(c, w, data, owner, state))
                {
                    // 버린 대원: 게임 완료 콜백이 취소 상태에서 몸을 맵에서 빼고 카운터를 정리한다(BotSpawner.ActivateBotCallback).
                    state.Callback = true;
                    inner?.Invoke(owner);
                    return;
                }
                state.Made++;
                state.Callback = true;
                c.Requests.Register(w.Wave, owner.Profile.Id);
                c.MarkStartBody(w.Wave, owner.Profile.Id);
                if (leader && !c.LeaderOf.TryGetValue(owner, out _)) c.LeaderOf.Add(owner, w);
                Action? unsubscribe = null;
                Action<EBotState> onState = value =>
                {
                    if (value == EBotState.Active)
                    {
                        unsubscribe?.Invoke();
                        ReportActive(c, w, owner, leader);
                    }
                    else if (value == EBotState.ActiveFail)
                    {
                        unsubscribe?.Invoke();
                        c.Requests.Retire(owner.Profile.Id);
                        if (leader) c.SquadFailed(w, "활성화 실패");
                    }
                };
                if (owner.BotState == EBotState.ActiveFail)
                {
                    c.Requests.Retire(owner.Profile.Id);
                    if (leader) c.SquadFailed(w, "활성화 실패");
                }
                else if (owner.BotState != EBotState.Active) unsubscribe = BotStateEvents.Subscribe(owner, onState);
                else ReportActive(c, w, owner, leader);
                if (WaveMark.IsExtraSpecial(w.Wave.TriggerId, w.Wave.TriggerName)) c.ExtraSpecialProfiles.Add(owner.Profile.Id);
                inner?.Invoke(owner);
                if (w.Wave.EscortCount == 0 && leader) c.FinishSubmission(w);
            });
            return true;
        }

        private static void ReportActive(RaidContext c, RaidContext.SquadWatch w, BotOwner owner, bool leader)
        {
            try
            {
                if (!w.Wave.BossType.IsPmcBot() || !Cast.Same(RaidContext.Current, c)) return;
                if (c.IsStartupWave(w.Wave)) c.Diag["startActive"]++;
                double other = double.MaxValue;
                if (leader)
                {
                    w.Leader = owner;
                    w.LeaderActiveAt = Time.time;
                    other = NearestOtherPmc(owner);
                    if (SquadRules.Overlaps(other)) c.Diag["overlap"]++;
                }
                if (Log.Level != "verbose") return;
                var pos = owner.GetPlayer != null ? owner.GetPlayer.Position : Vector3.zero;
                Log.Verbose($"{c.S.MapId} PMC 활성화 완료: {w.Wave.BossType} {(leader ? "분대장" : "대원")}, {w.Wave.Time:0}초 웨이브, ({pos.x:0},{pos.z:0})"
                    + (leader ? $", 다른 PMC 무리 {(other == double.MaxValue ? "-" : other.ToString("0"))}m" : w.LeaderActiveAt >= 0 ? $", 분대장보다 {Time.time - w.LeaderActiveAt:0}초 늦음" : "")
                    + ", " + (c.Started ? $"경과 {c.Elapsed:0.00}초" : "시작 전"));
            }
            catch (Exception ex) { Log.ErrorOnce("ReportActive", ex); }
        }

        /// <summary>이 봇과 다른 무리인 살아 있는 PMC 봇까지 가장 가까운 거리(활성화 때 한 번).</summary>
        private static double NearestOtherPmc(BotOwner owner)
        {
            var gw = Comfort.Common.Singleton<GameWorld>.Instance;
            var me = owner.GetPlayer;
            if (gw == null || me == null) return double.MaxValue;
            var group = owner.BotsGroup;
            double best = double.MaxValue;
            var alive = gw.AllAlivePlayersList;
            for (int i = 0; i < alive.Count && i < 256; i++)
            {
                var p = alive[i];
                if (p == null || !p.IsAI || Cast.Same(p, me)) continue;
                var role = p.Profile?.Info?.Settings?.Role;
                if (role == null || !role.Value.IsPmcBot()) continue;
                var o = p.AIData?.BotOwner;
                if (o != null && group != null && Cast.Same(o.BotsGroup, group)) continue;
                best = Math.Min(best, Vector3.Distance(p.Position, me.Position));
            }
            return best;
        }

        /// <summary>
        /// 1.0.8 늦은 대원(INBOX #59 ④): 대원 몸이 놓인 순간 분대장보다 30초 이상 늦었고, 분대장이 죽었거나 그 자리가 사람에게서
        /// 완화된 PMC 거리(지점 고르기와 같은 PmcDist×0.75) 안이면 그 생성 자료의 남은 대원을 버린다. 시작 전(로딩 중 준비)은 보지 않는다.
        /// </summary>
        private static bool LateEscort(RaidContext c, RaidContext.SquadWatch w, BotCreationData data, BotOwner owner, Activation state)
        {
            try
            {
                if (!c.Started || w.LeaderActiveAt < 0 || !w.Wave.BossType.IsPmcBot() || !Cast.Same(RaidContext.Current, c)) return false;
                var me = owner.GetPlayer;
                if (me == null) return false;
                float late = Time.time - w.LeaderActiveAt;
                if (SquadRules.IsLate(late)) c.Diag["lateEscort"]++;
                var lp = w.Leader != null ? w.Leader.GetPlayer : null;
                bool leaderAlive = lp != null && lp.HealthController != null && lp.HealthController.IsAlive;
                double human = BossSupportsPatch.NearestHuman(me.Position);
                var verdict = SquadRules.JudgeEscort(late, leaderAlive, human, c.S.PmcDist * 0.75);
                if (late >= SquadRules.LateJudgeSec)
                    Log.Verbose($"{c.S.MapId} PMC 대원 늦게 등장: {w.Wave.BossType}, 분대장보다 {late:0}초 늦음, 분대장 {(leaderAlive ? "생존" : "사망")}, "
                        + $"사람 {(human == double.MaxValue ? "-" : human.ToString("0"))}m → {(verdict == EscortVerdict.Keep ? "유지" : "버림")}, 경과 {c.Elapsed:0}초");
                if (verdict == EscortVerdict.Keep) return false;
                int lost = Math.Max(1, (data.Profiles?.Count ?? 1) - state.Made);
                c.Dropped["lateEscort"] += lost;
                var key = w.Wave.BossType == WildSpawnType.pmcBEAR ? "pmcBEAR" : "pmcUSEC";
                c.Spawned[key] = Math.Max(0, c.Spawned[key] - lost);
                Log.Info($"{c.S.MapId} 늦게 나온 PMC 대원 {lost}명을 버림: {(verdict == EscortVerdict.DropLeaderDead ? "분대장 사망" : "사람 근처")}, 분대장보다 {late:0}초 늦음");
                data.StopSpawn();
                return true;
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("LateEscort", ex);
                return false;
            }
        }

        [PatchPostfix]
        private static void Postfix(BotCreationData data, GTask __result, Activation? __state)
        {
            if (__state == null) return;
            var a = __state;
            void Done(Task t)
            {
                if (a.Callback) return;
                a.Raid.Requests.Fail(a.Watch.Wave, 1);
                if (Cast.Same(data, a.Watch.LeaderData)) a.Raid.SquadFailed(a.Watch, "생성 실패·취소");
            }
            var r = NativeScope.M(__result);
            if (r == null || r.IsCompleted) Done(r!);
            else r.ContinueWith(Done, TaskContinuationOptions.ExecuteSynchronously);
        }
    }

    /// <summary>
    /// BotSpawner.ActivateBotsByWave(SpawnWave)(BotSpawner.cs:383) 앞뒤: ScavDirector가 넣은 스캐브 웨이브면, 그 동기 구간에서
    /// 만들어지는 BotCreationData(아래 CreationDataMarkPatch)에 그 웨이브를 붙인다(재검토 3번). 첫 await 전에 BotCreationData.Create가
    /// 불리고, Create는 맨 앞에서 생성자를 부르므로 이 범위 안에서 잡힌다.
    /// </summary>
    internal sealed class ScavWaveScopePatch : ModulePatch
    {
        internal static SpawnWave? Current;

        protected override MethodBase GetTargetMethod() =>
            typeof(BotSpawner).GetMethod(nameof(BotSpawner.ActivateBotsByWave), BindingFlags.Instance | BindingFlags.Public,
                null, new[] { typeof(SpawnWave) }, null)!;

        [PatchPrefix]
        private static void Prefix(SpawnWave wave)
        {
            Current = null;
            var c = RaidContext.Current;
            if (c != null && wave != null && c.ScavWaves.TryGetValue(wave, out _)) Current = wave;
        }

        [PatchPostfix]
        private static void Postfix() => Current = null;

        [PatchFinalizer]
        private static void Finalizer() => Current = null;
    }

    /// <summary>BotCreationData(IGetProfileData) 생성자 뒤: ScavWaveScopePatch 범위 안이면 그 생성 자료를 Gravity 스캐브 요청으로 기억한다.</summary>
    internal sealed class CreationDataMarkPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            typeof(BotCreationData).GetConstructor(BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(IGetProfileData) }, null)!;

        [PatchPostfix]
        private static void Postfix(BotCreationData __instance)
        {
            if (__instance == null) return;
            try
            {
                var c = RaidContext.Current;
                if (c == null) return;
                var wave = ScavWaveScopePatch.Current;
                if (wave != null && !c.ScavData.TryGetValue(__instance, out _)) c.ScavData.Add(__instance, wave);
                var parameters = __instance.SpawnParams;
                if (parameters == null || !c.ParamsOf.TryGetValue(parameters, out var w)) return;
                if (!c.DataOf.TryGetValue(__instance, out _)) c.DataOf.Add(__instance, w);
                if (w.LeaderData == null) c.WatchSquad(__instance, w.Wave);
            }
            catch (Exception ex) { Log.ErrorOnce("CreationDataMark", ex); }
        }
    }

    /// <summary>
    /// BotSpawner.TryToSpawnInZoneInner(BotSpawner.cs:476) 앞뒤: Gravity 스캐브 요청 또는 저격 스캐브(marksman)의 생성 자료면
    /// 그 안의 상한 검사(CheckOnMax)에 팩션 제외를 적용한다(재검토 3번, 저격은 11-10). 대기열 재시도(CheckSpawnOnFreeAfterDelay)도 같은 생성 자료로 이 함수를 다시 부른다. 동기 함수다.
    /// </summary>
    internal sealed class SpawnInZoneScopePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            typeof(BotSpawner).GetMethod(nameof(BotSpawner.TryToSpawnInZoneInner), BindingFlags.Instance | BindingFlags.Public)!;

        [PatchPrefix]
        private static void Prefix(BotCreationData data, ref bool __state)
        {
            __state = false;
            try
            {
                var c = RaidContext.Current;
                if (c == null || data == null) return;
                if (c.ScavData.TryGetValue(data, out var wave)) NativeScope.Set(c, wave);
                // 저격 스캐브(서버 계획 marksman 웨이브)도 같은 점유 계산을 쓴다(11-10 세관 판): 바닐라 검사는 상한 제외 팩션까지 세서,
                // 시각 창을 준 저격이 Gravity가 채운 상한(팩션 제외 기준)에 막혀 대기열에서 못 나왔다.
                else if (data.IsValidSpawnType(WildSpawnType.marksman)) NativeScope.Set(c, data);
                else return;
                __state = true;
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("SpawnInZoneScope", ex);
            }
        }

        [PatchPostfix]
        private static void Postfix(bool __state)
        {
            if (__state) NativeScope.Clear();
        }

        [PatchFinalizer]
        private static void Finalizer(bool __state)
        {
            if (__state) NativeScope.Clear();
        }
    }
}
