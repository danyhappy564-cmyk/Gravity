#if SPT5
using System;
using System.IO;
using System.Reflection;
using Audio.SpatialSystem;
using SPT.Reflection.Patching;
using UnityEngine;

namespace Gravity.Client.Patches
{
    /// <summary>
    /// 블랙아웃 랩 (연구소)이 제 소리 길 파일을 읽게 한다(2.0.1).
    /// 게임 자료의 실수로 블랙아웃 랩과 할로윈 연구소가 소리 길 파일 정보를 함께 쓰는데 거기에 할로윈 파일이 적혀 있다.
    /// 그래서 벽 너머 소리가 다른 지도 기준으로 계산되고, 없는 문을 가리키는 자리에서는 게임이 꺼졌다(SoundPortalPatch가 막음).
    /// 블랙아웃 랩 전용 파일은 게임에 들어 있으므로, 할로윈 연구소에만 있는 문이 장면에 없으면 그 파일로 바꾼다.
    /// 정보가 두 맵 공용이라 들어갈 때마다 다시 정한다.
    /// </summary>
    internal sealed class BlackoutLabSoundPatch : ModulePatch
    {
        private const string EventFile = "AudioBakeData/laboratory_event_sound.audiobakedata";
        private const string DarkFile = "AudioBakeData/laboratory_dark_sound.audiobakedata";
        private const short LastDarkPortal = 471;

        protected override MethodBase GetTargetMethod() =>
            typeof(SpatialAudioSystem).GetMethod(nameof(SpatialAudioSystem.Initialize), BindingFlags.Instance | BindingFlags.Public)!;

        [PatchPrefix]
        private static void Prefix(SpatialAudioSystem __instance)
        {
            try
            {
                var info = __instance._locationInfo;
                // 게임 자료에는 폴더 구분이 역슬래시로 적혀 있다
                var path = info == null ? null : info.relativeBakeDataPath?.Replace('\\', '/');
                if (path != EventFile && path != DarkFile) return;

                int portals = 0, last = 0;
                foreach (var portal in UnityEngine.Object.FindObjectsByType<BaseSpatialAudioPortal>(FindObjectsInactive.Include))
                {
                    portals++;
                    last = Math.Max(last, portal.ID);
                }
                if (portals == 0) return;

                var want = last <= LastDarkPortal ? DarkFile : EventFile;
                if (want == path) return;
                if (!File.Exists(Path.Combine(Application.streamingAssetsPath, want))) { Log.Warn($"소리 길: {want} 파일이 없어 그대로 둠"); return; }
                info!.relativeBakeDataPath = want;
                Log.Info($"소리 길: 이 맵의 파일로 바꿈 {path} → {want} (장면 문 {portals}개, 끝 번호 {last})");
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("BlackoutLabSound", ex);
            }
        }
    }
}
#endif
