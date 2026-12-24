namespace Gravity.Gear;

/// <summary>
/// 2.0.2 봇 가방(gear.bagLoot): 봇이 가방에 무작위 전리품을 넣고 나올지. 사용자 12-25 "실제 플레이어는 가방에 물건을 들고 안 온다".
/// auto = ORBIT이 있으면 PMC 가방을 비움(직접 파밍하는 봇이 처음부터 찬 가방이면 어색함), 없으면 넣음 / empty = 모두 비움 / loot = 모두 넣음.
/// 가방의 무작위 전리품만 다룬다 — 주머니·리그 전리품, 탄약, 약, AppleTree 세트의 가방 속 물건은 그대로.
/// </summary>
public static class BagLoot
{
    public static bool Empty(string mode, bool orbitInstalled, string group) =>
        mode == "empty" || (mode != "loot" && orbitInstalled && group == "pmc");

    internal static bool Empty(GearContext c) => Empty(c.Settings.BagLoot, GearRuntime.OrbitInstalled, c.Pick.Group);
}
