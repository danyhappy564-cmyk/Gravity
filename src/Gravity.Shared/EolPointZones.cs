using System;
using System.Collections.Generic;

namespace Gravity.Shared
{
    /// <summary>
    /// End of the Line(SeasonBackport)의 PMC 출발 자리가 어느 구역 것인지. 다른 맵은 게임의 "가장 가까운 구역"을 쓰지만 이 맵은 구역이
    /// 겹쳐 있어, 그렇게 하면 PMC 구역 1~4의 자리가 다른 구역으로 넘어가고 사다리 매복조 자리가 PMC 자리가 된다(2026-12-29 게임 시험).
    /// 봇 자리는 맵 자료에 적힌 자기 구역만 믿고(PMC 구역이 아니면 후보에서 뺌), 플레이어 시작 자리는 가장 가까운 PMC 구역 자리에 붙인다.
    /// </summary>
    public sealed class EolPointZones
    {
        private const string MapId = "end_of_line", PmcPrefix = "BotZonePmc";
        private readonly List<KeyValuePair<string, Vec3>> _own = new List<KeyValuePair<string, Vec3>>();

        /// <param name="botPoints">봇 PMC 자리 전부: 맵 자료에 적힌 구역 이름과 위치.</param>
        public EolPointZones(IEnumerable<(string? Zone, Vec3 Pos)> botPoints)
        {
            foreach (var (zone, pos) in botPoints)
                if (IsPmc(zone)) _own.Add(new KeyValuePair<string, Vec3>(zone!, pos));
        }

        public static bool IsMap(string? map) => string.Equals(map, MapId, StringComparison.OrdinalIgnoreCase);

        private static bool IsPmc(string? zone) => zone != null && zone.StartsWith(PmcPrefix, StringComparison.Ordinal);

        /// <summary>이 자리를 맡을 구역 이름. null이면 PMC 자리로 쓰지 않는다.</summary>
        public string? For(string? zone, Vec3 pos, bool player)
        {
            if (IsPmc(zone)) return zone;
            if (!player) return null;
            string? best = null;
            double min = double.MaxValue;
            foreach (var kv in _own)
            {
                double d = Vec3.Dist(pos, kv.Value);
                if (d < min) { min = d; best = kv.Key; }
            }
            return best;
        }
    }
}
