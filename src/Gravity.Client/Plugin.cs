using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Logging;
using Gravity.Client.Patches;
using Gravity.Shared;
using SPT.Reflection.Patching;
#if SPT5
using BepInEx.Unity.IL2CPP;
#endif
// SPT 5.0's BasePlugin has its own "Log" property, so the plugin class reaches our Log class through this alias.
using GLog = Gravity.Client.Log;

namespace Gravity.Client
{
    /// <summary>
    /// Gravity 클라 플러그인. 서버 Gravity와 판을 맞추고(Hello), 레이드마다 서버 설정을 받아 맵 상한을 걸고,
    /// 봇 프로필의 깨진 외형·장비를 정리한다. ABPS가 깔려 있으면 스폰·정리 패치를 걸지 않는다.
    /// </summary>
    [BepInPlugin(Guid, "Gravity", GravityVersion.Current)]
    [BepInDependency(AbpsGuid, BepInDependency.DependencyFlags.SoftDependency)]
    // Fika가 먼저 올라와야 FikaHostPatches가 HostGameController 형식을 찾는다.
    [BepInDependency(FikaHost.Guid, BepInDependency.DependencyFlags.SoftDependency)]
#if SPT5
    public sealed class Plugin : BasePlugin
#else
    public sealed class Plugin : BaseUnityPlugin
#endif
    {
        public const string Guid = "com.realfeels.gravity"; // same as the server ModGuid and the GUID registered on the Forge
        public const string AbpsGuid = "com.acidphantasm.botplacementsystem";

        /// <summary>ABPS 플러그인이 같이 깔려 있으면 true(Awake에서 정함).</summary>
        public static bool AbpsPresent { get; private set; }

        /// <summary>Season Backport(새 맵·새 보스)가 깔려 있으면 true: 시작 보스의 부하를 그 모드가 다른 순서로 낸다(BossSupportsPatch).</summary>
        public const string SeasonBackportGuid = "com.sptushonka.seasonbackport.client";
        /// <remarks>Gravity가 먼저 켜져서 Load 때 보면 늘 없음으로 나온다(12-29). 모두 켜진 뒤 처음 물을 때(레이드) 정한다.</remarks>
#if SPT5
        public static bool SeasonBackportPresent => _seasonBackport ??= IL2CPPChainloader.Instance.Plugins.ContainsKey(SeasonBackportGuid);
        private static bool? _seasonBackport;
#else
        public static bool SeasonBackportPresent => false; // 5.0 전용 모드
#endif

        /// <summary>Fika가 깔려 있으면 true: 레이드는 LocalGame 대신 Fika HostGameController로 만들어진다.</summary>
        public static bool FikaPresent { get; private set; }

        /// <summary>마지막 Hello 응답. 실패했거나 아직 안 받았으면 null.</summary>
        public static HelloResponse? LastHello { get; internal set; }

        /// <summary>클라 스폰 기능을 켜도 되는지: Hello 성공, 판 호환, 서버가 잠그지 않음, ABPS 없음.</summary>
        public static bool SpawnActive
        {
            get
            {
                var h = LastHello;
                return h != null && h.Compatible && !h.SpawnLocked && !AbpsPresent;
            }
        }

#if SPT5
        // SPT 5.0 (IL2CPP): Unity calls Update/OnGUI only on injected MonoBehaviours → DevViewRunner forwards them.
        public override void Load()
        {
            GLog.Init(base.Log);
            AbpsPresent = IL2CPPChainloader.Instance.Plugins.ContainsKey(AbpsGuid);
            FikaPresent = IL2CPPChainloader.Instance.Plugins.ContainsKey(FikaHost.Guid);
            AddComponent<DevViewRunner>();
            // AppleTree: 탭이 부탁한 아이템 사진 그리기·조끼 격자 재기(메인 메뉴에서만, 꺼져 있으면 30초마다 묻기만)
            AddComponent<AppleTree.IconRunner>();
            AddComponent<AppleTree.LayoutRunner>();
            // AppleTree 게임 안 창(F12에서 열기): 닫혀 있으면 그리지 않는다
            AppleTree.GameWindowRunner.Bind(Config);
            AddComponent<AppleTree.GameWindowRunner>();
            EnablePatches();
        }
#else
        // 1.1.0 클라이언트·개발자 화면: 봇 미리 만들어 두기·지금 넣어 보기(매 프레임), 게임 화면 표시(OnGUI)
        private void Update() => Gravity.Client.Directors.DevView.Update();
        private void OnGUI() => Gravity.Client.Directors.DevView.OnGUI();

        private void Awake()
        {
            GLog.Init(Logger);
            AbpsPresent = Chainloader.PluginInfos.ContainsKey(AbpsGuid);
            FikaPresent = Chainloader.PluginInfos.ContainsKey(FikaHost.Guid);
            gameObject.AddComponent<AppleTree.IconRunner>();
            gameObject.AddComponent<AppleTree.LayoutRunner>();
            EnablePatches();
        }
#endif

        private static void EnablePatches()
        {

            // 메뉴 진입 때 Hello, 레이드 시작·끝, 맵 상한. ABPS 유무와 무관하게 연결은 한다(서버에 ABPS를 알리려고).
            Enable(new MenuHelloPatch());
            Enable(new RaidCreatePatch());
            if (FikaPresent) Enable(new FikaHostCreatePatch());
            Enable(new GameStartedPatch());
            Enable(new GameWorldDisposePatch());
#if SPT5
            Enable(new BlackoutLabSoundPatch()); // 블랙아웃 랩 (연구소)이 할로윈 연구소 소리 파일을 읽던 것
            Enable(new SoundPortalPatch()); // 블랙아웃 랩 (연구소) 소리 자료의 없는 문 → 게임 튕김 막기, 스폰과 무관
            Enable(new PmcLootFirPatch()); // 2.0.4: PMC 전리품 "레이드에서 발견" 표시(설정 기본 끔), 스폰과 무관
#endif
            Enable(new NvgPhasePatch()); // 1.1.7 #108: 스폰 잠금·ABPS와 무관(장비 쪽), 인사 판 호환일 때만 동작
#if SPT5
            Enable(new OwnRelationsPatch()); // 2.0.7: 적대 관계 화면에서 정한 중립·확률(스폰 잠금·ABPS와 무관)
#endif

            if (AbpsPresent)
            {
                GLog.Info("ABPS 감지: 클라 스폰 패치와 프로필 정리를 걸지 않음");
            }
            else
            {
                Enable(new CapPatch());
                Enable(new ScavWaveSettingsPatch());
                Enable(new StartupPmcPatch());
                if (FikaPresent) Enable(new FikaStartupPmcPatch());
                Enable(new StartupSquadPatch());
                Enable(new ProfileSanitizerPatch());
                // PMC 지점 고르기(방식 A): 구역 0개 맵 보충·구역 가중 순서·지점 고르기·동시 그룹 제한·대기열 만료
                Enable(new PmcZonesPatch());
                Enable(new PmcZoneOrderPatch());
                Enable(new PmcZoneOrderPerfectPosPatch());
                Enable(new PmcPointsPatch());
                // 1.1.1 스캐브류 지점: 길 검사·사람 거리·시야로 다시 거름(INBOX #84·#85)
                Enable(new ScavPointFilterPatch());
#if SPT5
                // 2.0.9: 산 사람이 없는 레이드(Fika 관전 호스트)에서 게임이 스캐브 지점을 모두 떨어뜨리던 것
                Enable(new SpectatorScavPatch());
#endif
                Enable(new PmcTrySpawnPatch());
                Enable(new PmcCapDelayPatch());
                // 웨이브 하나 = 무리 하나: 같은 구역·같은 진영 분대가 게임 무리 배정에서 한 무리로 합쳐지지 않게
                Enable(new PmcSquadGroupPatch());
#if SPT5
                // 2.0.3: 같은 분대 PMC가 합류하기 전에 자기 분대의 적으로 오르던 것
                Enable(new SquadHostilityPatch());
                Enable(new SquadJoinPatch());
#endif
                // 게임 자체 상한 검사(BotBossSpawn.Spawn 안 CheckOnMax)도 Gravity 분대는 상한 제외 팩션을 빼고 본다(1.0, Codex 검토 1번)
                Enable(new BossSpawnScopePatch());
                Enable(new CheckOnMaxPatch());
                // 분대 대원 생성이 끝날 때 남은 예약 풀기, Gravity 스캐브 요청의 생성 자료 표시(게임 상한 검사에 팩션 제외, 재검토 1·3번)
                Enable(new BossSupportsPatch());
                Enable(new SpawnEscortPatch());
                Enable(new CreateProfilesPatch());
                Enable(new BotOwnerDisposePatch());
                Enable(new StopCreationPatch());
                Enable(new SpawnBossMainPatch());
                Enable(new ActivateBotPatch());
                Enable(new ScavWaveScopePatch());
                Enable(new CreationDataMarkPatch());
                Enable(new SpawnInZoneScopePatch());
                // 1분마다 살아 있는 봇 수 기록(보고용), 서버가 스캐브를 관리하면 바닐라 자동 스폰 대신 ScavDirector(F6·F7)
                Enable(new NonWavesPatch());
            }

            GLog.Info($"클라 플러그인 {GravityVersion.Current} 준비");
        }

#if SPT5
        // 5.0 이식 시험 전용: BepInEx\config\gravity-skip.txt 에 적힌 패치 이름(한 줄에 하나)은 걸지 않는다 — 충돌 원인 좁히기(12-08)
        private static readonly HashSet<string> Skip = LoadSkip();
        private static HashSet<string> LoadSkip()
        {
            try
            {
                var f = System.IO.Path.Combine(BepInEx.Paths.ConfigPath, "gravity-skip.txt");
                if (System.IO.File.Exists(f)) return new HashSet<string>(System.Linq.Enumerable.Where(System.Linq.Enumerable.Select(System.IO.File.ReadAllLines(f), l => l.Trim()), l => l.Length > 0 && !l.StartsWith("#")));
            }
            catch { }
            return new HashSet<string>();
        }
#endif

        private static void Enable(ModulePatch patch)
        {
#if SPT5
            if (Skip.Contains(patch.GetType().Name)) { GLog.Warn($"시험: 패치 {patch.GetType().Name} 건너뜀(gravity-skip.txt)"); return; }
#endif
            try
            {
                patch.Enable();
            }
            catch (Exception ex)
            {
                GLog.Warn($"패치 {patch.GetType().Name}를 걸지 못함: {ex.Message}");
            }
        }
    }

    /// <summary>로그 머리 [Gravity]. 같은 키의 예외는 한 번만 남긴다.</summary>
    internal static class Log
    {
        private static ManualLogSource? _src;
        private static readonly HashSet<string> Once = new HashSet<string>();

        public static void Init(ManualLogSource src) => _src = src;

        /// <summary>서버 diag.log(off·summary·verbose, 0.6). off면 알림은 안 남기고 경고·오류만.</summary>
        public static string Level = "summary";

        public static void Info(string msg) { if (Level != "off") _src?.LogInfo("[Gravity] " + msg); }

        public static void Verbose(string msg) { if (Level == "verbose") _src?.LogInfo("[Gravity] " + msg); }

        public static void Warn(string msg) => _src?.LogWarning("[Gravity] " + msg);

        /// <summary>key가 처음일 때만 남긴다. 처음이면 true.</summary>
        public static bool InfoOnce(string key, string msg)
        {
            if (!FirstTime(key)) return false;
            Info(msg);
            return true;
        }

        public static void WarnOnce(string key, string msg)
        {
            if (FirstTime(key)) Warn(msg);
        }

        public static void ErrorOnce(string where, Exception ex)
        {
            if (FirstTime("ex:" + where + ":" + ex.GetType().FullName + ":" + ex.Message))
                _src?.LogError($"[Gravity] {where} 예외(바닐라로 진행): {ex}");
        }

        private static bool FirstTime(string key)
        {
            lock (Once) return Once.Add(key);
        }
    }
}
