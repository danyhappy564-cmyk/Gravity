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
}
