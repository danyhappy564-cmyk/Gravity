using SPTarkov.Server.Core.Models.Eft.Common;

namespace Gravity.Spawn;

/// <summary>
/// 2.0.0 SPT 5.0 굿즈 순환(bot.json goonSpawnSystem, 기본 꺼짐). 켜면 SPT(GoonLocationSpawnService)가 몇 시간마다
/// 순환 목록 중 한 맵만 굿즈(bossKnight) 확률을 주고 나머지 순환 맵은 0으로 둔다. Gravity는 판마다 보스 확률을 덮으므로
/// 지금 0으로 꺼진 순환 맵에서는 굿즈를 0 그대로 두고 새로 넣지도 않는다(주간 보스처럼 SPT 결정을 따른다).
/// </summary>
public static class GoonRotation
{
    /// <summary>SPT 굿즈 순환이 켜져 있고 이 맵이 순환 목록에 있는데, 맵 자료의 굿즈 항목이 전부 0%면 이번에는 다른 맵 차례.</summary>
    public static bool AwayHere(bool enabled, IEnumerable<string>? pool, string mapId, LocationBase? loc)
    {
        if (!enabled || pool == null || loc?.BossLocationSpawn == null) return false;
        if (!pool.Any(p => string.Equals(p, mapId, StringComparison.OrdinalIgnoreCase))) return false;
        var knights = loc.BossLocationSpawn.Where(e => e.BossName == "bossKnight").ToList();
        return knights.Count > 0 && knights.All(e => (e.BossChance ?? 0) <= 0);
    }
}
