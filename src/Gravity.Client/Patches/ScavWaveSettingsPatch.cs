using System;
using System.Reflection;
using EFT;
using Gravity.Shared;
using SPT.Reflection.Patching;

namespace Gravity.Client.Patches
{
    /// <summary>게임의 봇 양 변환 뒤 Gravity 표식이 있는 시작 스캐브·저격 스캐브만 원래 인원과 단일 구역으로 돌립니다.</summary>
    internal sealed class ScavWaveSettingsPatch : ModulePatch
    {
#if SPT5
        // 2.0.3 #287: 5.0 게임은 봇 양 변환(LocalGame.ModifySettings)을 LocalGame.Create 안에 합쳐 놓아 그 함수에 건 패치가 불리지 않았다.
        // 변환 바로 뒤에 부르는 WavesSpawnScenario.Create 앞에서 푼다. Fika 호스트도 같은 순서로 부른다.
        protected override MethodBase GetTargetMethod() =>
            typeof(WavesSpawnScenario).GetMethod(nameof(WavesSpawnScenario.Create), BindingFlags.Static | BindingFlags.Public)!;

        // IL2CPP: 게임 배열은 Il2CppReferenceArray(관리 배열로 받으면 Harmony가 패치를 거부)
        [PatchPrefix]
        private static void Prefix(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<WildSpawnWave> waves)
        {
            try
            {
                Restore(waves);
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("ScavWaveSettings", ex);
            }
        }

        private static void Restore(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<WildSpawnWave> list)
#else
        protected override MethodBase GetTargetMethod() =>
            typeof(LocalGame).GetMethod(nameof(LocalGame.ModifySettings), BindingFlags.Static | BindingFlags.Public)!;

        [PatchPostfix]
        private static void Postfix(WildSpawnWave[] __result) => Restore(__result);

        private static void Restore(WildSpawnWave[] list)
#endif
        {
            if (list == null) return;
            int count = 0, waves = 0, snipers = 0;
            foreach (var wave in list)
            {
                if (wave == null || !ScavWaveMark.TryDecode(wave.SpawnPoints, out var min, out var max, out var zone)) continue;
                wave.slots_min = min;
                wave.slots_max = max;
                wave.SpawnPoints = zone;
                if (wave.WildSpawnType == WildSpawnType.marksman) { snipers++; continue; }
                count += max;
                waves++;
            }
            if (waves > 0) Log.Info($"시작 스캐브 {count}명({waves}개 웨이브): 설정 인원·단일 구역 유지");
            if (snipers > 0) Log.Info($"저격 스캐브 자리 {snipers}곳: 설정 인원 유지");
        }
    }
}
