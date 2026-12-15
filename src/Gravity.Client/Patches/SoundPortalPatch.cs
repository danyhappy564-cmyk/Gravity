#if SPT5
using System;
using System.Reflection;
using System.Runtime.InteropServices;
using Audio.SpatialSystem;
using Il2CppInterop.Runtime;
using SPT.Reflection.Patching;
using Unity.Mathematics;

namespace Gravity.Client.Patches
{
    /// <summary>
    /// 블랙아웃 랩 (연구소) 게임 튕김 막기(INBOX #207, 2026-12-15 인게임 확인).
    /// 게임의 공간 음향은 레이드를 불러올 때 "방과 방 사이 소리 길"이 지나는 문 번호를 목록 자리로 바꿔 둔다
    /// (SpatialAudioDataContainer.FinalizePortalIndicesData → PortalDataBufferService.GetIndex). 맵에 없는 문이면 자리가 -1인데
    /// 게임이 그대로 둔다 → 그 방 쌍에서 소리가 나면 PropagationJob이 문 자료[-1]을 읽어 게임이 통째로 꺼진다
    /// (lib_burst_generated.dll+0x2E568, 읽은 주소 - 목록 주소 = -1 × 80바이트, 네 번 모두 같음).
    /// 고침: 목록을 다 만든 뒤 -1이 있으면 "완전히 막힌 문" 하나를 문 목록에 넣고 -1을 그 자리로 바꾼다.
    /// 그 길은 비용이 최대(1)가 되어 성한 길이 있으면 그쪽이 뽑힌다. -1이 없는 맵에서는 아무것도 바꾸지 않는다.
    /// </summary>
    internal sealed class SoundPortalPatch : ModulePatch
    {
        private const short BlockedPortalId = short.MinValue;

        protected override MethodBase GetTargetMethod() =>
            typeof(SpatialAudioDataContainer).GetMethod(nameof(SpatialAudioDataContainer.FinalizePortalIndicesData), BindingFlags.Instance | BindingFlags.Public)!;

        [PatchPostfix]
        private static void Postfix(SpatialAudioDataContainer __instance)
        {
            try
            {
                // NativeArray<int> = { void* 버퍼; int 길이; … }. 제네릭 구조체를 interop으로 감싸지 않고 필드 자리에서 바로 읽는다.
                var field = IL2CPP.GetIl2CppField(Il2CppClassPointerStore<SpatialAudioDataContainer>.NativeClassPtr, "_allRoutesPortalIndices");
                if (field == IntPtr.Zero) return;
                var array = IL2CPP.Il2CppObjectBaseToPtrNotNull(__instance) + (int)IL2CPP.il2cpp_field_get_offset(field);
                var buffer = Marshal.ReadIntPtr(array);
                var length = Marshal.ReadInt32(array, IntPtr.Size);
                if (buffer == IntPtr.Zero || length <= 0) return;

                var missing = 0;
                for (var i = 0; i < length; i++) if (Marshal.ReadInt32(buffer, i * 4) < 0) missing++;
                if (missing == 0) return;

                var service = __instance._portalDataBufferService;
                service.AddPortal(BlockedPortalId, BlockedPortal(__instance));
                var blocked = service.GetIndex(BlockedPortalId);
                if (blocked < 0) { Log.Warn($"소리 길: 없는 문 {missing}곳을 막힌 문으로 바꾸지 못함"); return; }

                for (var i = 0; i < length; i++) if (Marshal.ReadInt32(buffer, i * 4) < 0) Marshal.WriteInt32(buffer, i * 4, blocked);
                Log.Info($"소리 길: 맵에 없는 문을 가리키던 {missing}/{length}곳을 막힌 문으로 바꿈(게임 튕김 막기)");
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("SoundPortal", ex);
            }
        }

        /// <summary>완전히 닫힌 문. 자리는 (0,0,0)이면 게임이 그 점을 건너뛰어 막힘이 사라지므로 아무 문의 자리를 쓴다. 깊이는 나눗셈에 쓰여 0이면 안 된다.</summary>
        private static RoomPair.AudioPortalData BlockedPortal(SpatialAudioDataContainer container)
        {
            var center = new float3(0f, 1f, 0f);
            foreach (var pair in container.PortalsByID)
            {
                if (pair.Value == null) continue;
                var p = pair.Value.transform.position;
                center = new float3(p.x, p.y, p.z);
                break;
            }
            return new RoomPair.AudioPortalData
            {
                center = center,
                closureLevel = 1f,
                traversalMaxCost = 1f,
                depth = 1f,
                frontRoomWallOcclusion = 1f,
                backRoomWallOcclusion = 1f,
            };
        }
    }
}
#endif
