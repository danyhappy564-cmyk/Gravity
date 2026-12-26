using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Comfort.Common;
using EFT;
using EFT.UI;
using Gravity.Shared;
using JsonType;
using SPT.Reflection.Patching;

namespace Gravity.Client.Patches
{
    /// <summary>메뉴 화면이 열릴 때마다 서버에 Hello(기다리지 않음). 결과는 Plugin.LastHello.</summary>
    internal sealed class MenuHelloPatch : ModulePatch
    {
        private static Task? _inFlight;
        private static string _lastState = "";

#if SPT5
        // 1.3.5: Show(MatchmakerPlayersController, ExpansionsPlayerInfo, GameModeDescriptor, Profile, SeasonalRewardController) — 인자 5개
        protected override MethodBase GetTargetMethod() =>
            typeof(MenuScreen).GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .First(m => m.Name == "Show" && m.GetParameters().Length == 5);
#else
        protected override MethodBase GetTargetMethod() =>
            typeof(MenuScreen).GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .First(m => m.Name == "Show" && m.GetParameters().Length == 3);
#endif

        [PatchPostfix]
        private static void Postfix()
        {
            try
            {
                if (_inFlight != null && !_inFlight.IsCompleted) return;
                _inFlight = Run();
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("MenuHello", ex);
            }
        }

        /// <summary>메뉴에서 연결이 안 되면 다시 묻는 간격(초). 한 번 실패로 스폰 설정이 통째로 빠지지 않게 한다.</summary>
        private static readonly int[] RetrySeconds = { 3, 10, 30 };

        private static async Task Run()
        {
            var h = await ClientLink.HelloAsync();
            Plugin.LastHello = h;
            for (int i = 0; Plugin.LastHello == null && i < RetrySeconds.Length; i++)
            {
                await Task.Delay(TimeSpan.FromSeconds(RetrySeconds[i]));
                if (Plugin.LastHello != null) break; // 레이드 생성 직전 확인(EnsureHello)이 먼저 붙었다
                h = await ClientLink.HelloAsync();
                if (h != null) Plugin.LastHello = h;
            }
            h = Plugin.LastHello;
            var state = h == null ? "fail"
                : $"{h.ServerVersion}|{h.Compatible}|{h.SpawnLocked}|{Plugin.AbpsPresent}";
            if (state == _lastState) return; // 같은 결과는 한 번만 알린다
            _lastState = state;
            if (h == null) return; // 경고는 ClientLink가 남김
            if (!h.Compatible)
                Log.Warn($"서버 판({h.ServerVersion})과 클라 판({GravityVersion.Current})이 맞지 않음: 클라 스폰 끔");
            else if (h.SpawnLocked)
                Log.Info($"서버 연결 성공({h.ServerVersion}), 서버가 스폰 잠금(ABPS 등): 클라 스폰 끔");
            else
                Log.Info($"서버 연결 성공({h.ServerVersion})");
        }
    }

    /// <summary>LocalGame.Create 뒤: 이 레이드의 서버 설정 받기를 시작한다(BotsController.SetSettings보다 먼저 돈다). Fika 레이드는 FikaHostCreatePatch.</summary>
    internal sealed class RaidCreatePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            typeof(LocalGame).GetMethod(nameof(LocalGame.Create), BindingFlags.Static | BindingFlags.Public)!;

#if SPT5
        /// <summary>
        /// 2.0.0(SPT 5.0): 1.3.5 게임은 레이드를 메뉴에서 받은 맵 자료(location)로 만들고, 레이드 시작 응답의 맵 자료(raidSettings.selectedLocation)
        /// 웨이브는 쓰지 않는다(12-08 인게임: 응답엔 Gravity 웨이브 6개, 레이드엔 바닐라 PMC 4개). 그래서 서버가 이번 레이드에 맞춰 바꾼 세 항목
        /// (보스·PMC 웨이브, 스캐브 웨이브, 역할별 최소·최대)을 레이드 생성 직전에 응답 쪽으로 맞춘다. Gravity 서버와 판이 맞을 때만.
        /// </summary>
        [PatchPrefix]
        private static void Prefix(LocationSettings.Location location, LocalRaidSettings raidSettings)
        {
            try
            {
                var srv = raidSettings?.selectedLocation;
                if (location == null || srv == null || Cast.Same(srv, location) || !EnsureHello()) return;
                int before = location.BossLocationSpawn?.Length ?? 0;
                if (srv.BossLocationSpawn != null) location.BossLocationSpawn = srv.BossLocationSpawn;
                if (srv.waves != null) location.waves = srv.waves;
                if (srv.MinMaxBots != null) location.MinMaxBots = srv.MinMaxBots;
                // 2.0.1: 봇끼리 적대 표도 서버 것으로. 메뉴 자료의 표는 USEC와 BEAR가 네 번에 한 번만 싸운다.
                var hostility = srv.BotLocationModifier?.AdditionalHostilitySettings;
                bool taken = hostility != null && hostility.Length > 0 && location.BotLocationModifier != null;
                if (taken) location.BotLocationModifier!.AdditionalHostilitySettings = hostility;
                Log.Info($"SPT 5.0: 레이드 시작 응답의 웨이브를 레이드에 넣음(보스·PMC 웨이브 {before}→{location.BossLocationSpawn?.Length ?? 0}개, 스캐브 웨이브 {location.waves?.Length ?? 0}개, 봇끼리 적대 표 {(taken ? hostility!.Length + "종" : "없음")})");
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("RaidCreate.Sync", ex);
            }
        }
#endif

        [PatchPostfix]
        private static void Postfix(LocationSettings.Location location) => Begin(location, "RaidCreate");

        private static DateTime _askedAt;

        /// <summary>레이드를 만들기 직전: 메뉴에서 연결이 안 된 채면 한 번 더 묻는다(로딩 중, 최대 5초). 그래도 없으면 게임 기본 스폰이라고 알린다.</summary>
        private static bool EnsureHello()
        {
            if (Plugin.LastHello == null && (DateTime.UtcNow - _askedAt).TotalSeconds > 30) // 한 레이드에서 두 번 기다리지 않는다
            {
                _askedAt = DateTime.UtcNow;
                var ask = Task.Run(ClientLink.HelloAsync);
                if (ask.Wait(TimeSpan.FromSeconds(5)) && ask.Result != null) Plugin.LastHello = ask.Result;
                if (Plugin.LastHello == null) Log.Warn("서버와 연결되지 않아 이번 레이드는 게임 기본 스폰으로 진행");
            }
            return Plugin.LastHello is { Compatible: true };
        }

        /// <summary>레이드 생성 지점(바닐라 LocalGame.Create, Fika HostGameController 생성자)에서 부른다.</summary>
        internal static void Begin(LocationSettings.Location? location, string where)
        {
            try
            {
                // 웹에서 QB 잠금을 풀면 메뉴의 마지막 Hello는 잠금 상태일 수 있다.
                // 호환·클라 ABPS만 여기서 확인하고, 현재 서버의 Managed 응답으로 최종 결정한다.
                if (Plugin.AbpsPresent || location == null || !EnsureHello()) return;
                RaidContext.BeginFetch(location.Id);
            }
            catch (Exception ex)
            {
                Log.ErrorOnce(where, ex);
            }
        }
    }

    /// <summary>GameWorld.OnGameStarted 뒤: 늦게 온 설정을 붙이고, 그때도 없으면 그 레이드는 바닐라.</summary>
    internal sealed class GameStartedPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            typeof(GameWorld).GetMethod(nameof(GameWorld.OnGameStarted), BindingFlags.Instance | BindingFlags.Public)!;

        [PatchPostfix]
        private static void Postfix()
        {
            try
            {
                RaidContext.OnGameStarted();
                var c = RaidContext.Current;
                if (c != null && !c.CapApplied && !Plugin.AbpsPresent && Singleton<IBotGame>.Instantiated)
                    CapPatch.Apply(Singleton<IBotGame>.Instance.BotsController, c);
                if (c == null && RaidContext.CapOnly > 0 && !Plugin.AbpsPresent && Singleton<IBotGame>.Instantiated)
                    CapPatch.ApplyCapOnly(Singleton<IBotGame>.Instance.BotsController);
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("GameStarted", ex);
            }
        }
    }

    /// <summary>GameWorld.Dispose 앞: 레이드 보고를 보내고 RaidContext를 지운다.</summary>
    internal sealed class GameWorldDisposePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            typeof(GameWorld).GetMethod(nameof(GameWorld.Dispose), BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null)!;

        [PatchPrefix]
        private static void Prefix()
        {
            try
            {
                RaidContext.End();
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("GameWorldDispose", ex);
            }
            try
            {
                // 지난 레이드 물건을 하나라도 정적 칸에 들고 있으면 게임이 그 맵을 메모리에서 못 내린다(다음 레이드까지 남음)
                PointNav.Forget();
                ScavPointFilter.Forget();
                PmcZones.Forget();
                NvgFlagCache.Forget();
                PmcTrySpawnPatch.Forget();
                PmcCapDelayPatch.Forget();
#if SPT5
                PmcSquadGroupPatch.Forget();
#endif
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("RaidForget", ex);
            }
        }
    }
}
