namespace Gravity.Client
{
    /// <summary>
    /// 게임 객체 형변환. 4.1(Mono)은 C# `as`, 5.0(IL2CPP)은 interop 래퍼라 `as`가 실제 형식을 못 보므로 TryCast.
    /// 예: BotBossSpawn._spawnSystem은 ISpawnSystem(인터페이스 프록시)로 오고 실제는 SpawnSystem.
    /// </summary>
    internal static class Cast
    {
#if SPT5
        internal static T? As<T>(object? o) where T : Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase =>
            (o as Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase)?.TryCast<T>();
#else
        internal static T? As<T>(object? o) where T : class => o as T;
#endif
    }

    /// <summary>
    /// 봇 상태 이벤트 구독. 돌려받은 Action을 부르면 같은 델리게이트를 해제한다.
    /// 5.0(IL2CPP) interop 이벤트의 +=/-=는 부를 때마다 관리 델리게이트를 새 Il2CppSystem.Action으로 바꾸므로 -=가 아무것도 못 지운다
    /// (2026-12-08 SAIN 이식 중 발견, kb 11.21) → 한 번 바꾼 것을 들고 add_/remove_를 직접 부른다.
    /// </summary>
    internal static class BotStateEvents
    {
        internal static System.Action Subscribe(EFT.BotOwner owner, System.Action<EFT.EBotState> handler)
        {
#if SPT5
            Il2CppSystem.Action<EFT.EBotState> native = handler;
            owner.add_OnBotStateChange(native);
            return () => owner.remove_OnBotStateChange(native);
#else
            owner.OnBotStateChange += handler;
            return () => owner.OnBotStateChange -= handler;
#endif
        }
    }
}
