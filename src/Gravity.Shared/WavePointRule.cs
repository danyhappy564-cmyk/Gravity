namespace Gravity.Shared
{
    /// <summary>웨이브 PMC 위치 설정(S.WavePoints): "pmc"(기본) · "player" = 플레이어 시작 지점만 · "spread" = 맵 전체.</summary>
    public static class WavePointRule
    {
        /// <summary>"PMC 아무 데서나"(시작 분대까지 맵 전체)가 켜져 있으면 그쪽이 이긴다.</summary>
        public static bool PlayerOnly(string? wavePoints, bool pmcAnywhere) => wavePoints == "player" && !pmcAnywhere;
    }
}
