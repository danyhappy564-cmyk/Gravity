namespace Gravity.Shared
{
    /// <summary>
    /// 1.1.7 #108: 레이드 중 낮밤 전환(야투경만). 봇 프로필은 레이드 시작 때 미리 만들어지므로(EFT BotProfileClient),
    /// 서버는 낮·밤 중 큰 확률로 야투경을 주고 봇마다 유지 표시를 남기며, 클라는 봇이 나오는 순간 지금 쪽 표시가 없으면 뺀다.
    /// 표시: "d" 낮에만 유지, "n" 밤에만 유지, "dn" 둘 다 유지, null 표시 없음(손대지 않음).
    /// </summary>
    public static class NvgPhase
    {
        /// <summary>
        /// 유지 표시. 마운트·장치 두 칸이 같은 확률로 각각 굴려져 실제 착용률 ≈ 확률²이므로, 작은 쪽 유지 비율은 (min/max)².
        /// </summary>
        public static string? Flag(double day, double night, bool hasNvg, double u)
        {
            if (!hasNvg) return null;
            double max = day > night ? day : night, min = day > night ? night : day;
            if (max <= 0) return null;
            double r = min / max;
            if (u < r * r) return "dn";
            return day > night ? "d" : "n";
        }

        /// <summary>SPT WeatherHelper.IsNightTime과 같은 기준: 시 &gt; 21 또는 &lt; 5, PAST는 +12시간, 공장 밤/낮은 고정.</summary>
        public static bool IsNight(string? mapId, int hour, bool past)
        {
            if (string.Equals(mapId, "factory4_night", System.StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(mapId, "factory4_day", System.StringComparison.OrdinalIgnoreCase)) return false;
            if (past) hour = (hour + 12) % 24;
            return hour > 21 || hour < 5;
        }

        /// <summary>봇이 나오는 순간 야투경을 뺄지. 표가 없거나 모르는 봇(플레이어 포함)이면 빼지 않는다(안전 쪽).</summary>
        public static bool ShouldStrip(System.Collections.Generic.IReadOnlyDictionary<string, string>? flags, string? botId, bool night) =>
            flags != null && botId != null && flags.TryGetValue(botId, out var f) && !Keep(f, night);

        /// <summary>지금 쪽에서 야투경을 남길지. 표시를 모르면(null) 남긴다.</summary>
        public static bool Keep(string? flag, bool night) =>
            flag == null || flag == "dn" || (night ? flag == "n" : flag == "d");
    }
}
