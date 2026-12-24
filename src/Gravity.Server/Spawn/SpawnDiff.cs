using Gravity.Core;
using Gravity.Gear;

namespace Gravity.Spawn;

/// <summary>내 레벨 구간 한 줄(spawn.diffLevels): 레벨 From~To에서 쉬움·보통·어려움·불가능 비율.</summary>
public sealed record DiffLevelRow(int From, int To, double[] W);

/// <summary>PMC 난이도 비율(쉬움·보통·어려움·불가능). 진영마다 장비 설정(티어 고정·비중 등)이 달라 따로 든다.</summary>
public sealed record PmcDiffMix(double[] Usec, double[] Bear)
{
    public double[] For(bool usec) => usec ? Usec : Bear;
}

/// <summary>
/// 2.0.2 PMC 난이도 정하는 방법(spawn.diffMode): same = 모두 같게(예전 그대로) / tier = 봇 장비 티어별 / level = 레이드를 연 사람의 레벨별.
/// tier의 순서 문제: 난이도는 스폰을 계획할 때, 티어는 그 봇을 만들 때 정해지고, 클라는 부탁한 난이도의 봇을 찾으므로 만든 뒤에 바꿀 수 없다.
/// 그래서 계획은 티어가 나올 비율 × 표로 난이도 비율을 내고(Resolve), 만들 때는 부탁받은 난이도에 맞는 (레벨, 티어)를 뽑는다(DrawFor).
/// 결과: 티어가 나오는 비율은 same일 때와 같고, 각 티어의 난이도는 표와 같다.
/// </summary>
public static class SpawnDiff
{
    public static readonly string[] Names = ["easy", "normal", "hard", "impossible"];
    /// <summary>추천값(티어·레벨 두 방법 공통). 웹 DIFF_REC와 같은 값.</summary>
    public static readonly double[][] Recommended =
        [[50, 45, 5, 0], [30, 55, 15, 0], [20, 55, 20, 5], [15, 50, 30, 5], [10, 50, 30, 10], [5, 45, 35, 15], [5, 35, 35, 25]];
    private const int Samples = 4000, MaxTries = 2000;

    /// <summary>합이 1인 비율. 합이 0이면 보통 100%.</summary>
    internal static double[] Share(double[] w)
    {
        double sum = w.Sum(x => Math.Max(0, x));
        return sum <= 0 ? [0, 1, 0, 0] : w.Select(x => Math.Max(0, x) / sum).ToArray();
    }

    /// <summary>이 레벨의 줄: 구간에 드는 줄(겹치면 시작이 가장 높은 줄) → 없으면 가까운 아래 줄 → 그것도 없으면 가장 낮은 줄.</summary>
    internal static DiffLevelRow? RowFor(IReadOnlyList<DiffLevelRow> rows, int level) =>
        rows.Where(r => r.From <= level && level <= r.To).MaxBy(r => r.From) ?? rows.Where(r => r.From <= level).MaxBy(r => r.From) ?? rows.MinBy(r => r.From);

    /// <summary>저장한 줄이 없을 때의 레벨 구간: 지금 장비 티어 구간 7줄 + 추천값.</summary>
    internal static IReadOnlyList<DiffLevelRow> LevelsFrom(GearSettings? g) =>
        g == null ? [] : g.Tiers.Select((t, i) => new DiffLevelRow(t.Min, t.Max, Recommended[Math.Min(i, 6)])).ToList();

    /// <summary>tier 방법을 실제로 쓸 수 있는지: Gravity가 이 진영 장비를 입힐 때만(아니면 티어가 없음).</summary>
    private static bool TierLive(GearSettings? g, string roleId, bool gearLive) => gearLive && g is { Module: true } && g.RoleFor(roleId).On;

    /// <param name="gearLive">장비 모듈이 잠기지 않았으면 true(다른 장비 모드가 맡으면 티어가 없다).</param>
    public static PmcDiffMix Resolve(SpawnSettings s, GearSettings? g, int playerLevel, bool gearLive)
    {
        if (s.DiffMode == "level" && RowFor(s.DiffLevels.Count > 0 ? s.DiffLevels : LevelsFrom(g), Math.Clamp(playerLevel, 1, GearTier.LvMax)) is { } row)
        {
            var w = Share(row.W);
            return new(w, w);
        }
        double[] One(string roleId)
        {
            if (s.DiffMode != "tier" || !TierLive(g, roleId, gearLive)) return s.Diff;
            var role = g!.RoleFor(roleId);
            var rnd = new Random(20251225); // 계획 난수 열을 건드리지 않게 따로, 늘 같은 표본
            var mix = new double[4];
            for (int i = 0; i < Samples; i++)
            {
                var row = Share(s.DiffTiers[Roll(g, role, playerLevel, int.MaxValue, rnd).Tier]);
                for (int d = 0; d < 4; d++) mix[d] += row[d];
            }
            return mix;
        }
        return new(One("usec"), One("bear"));
    }

    /// <summary>PMC 하나의 레벨과 장비 티어를 봇 생성과 같은 규칙으로 뽑는다(다시 굴리기 포함).</summary>
    public static (int Level, int Tier) Roll(GearSettings g, RoleGear role, int playerLevel, int maxLevel, Random rnd)
    {
        int level = Math.Min(GearTier.RandomLevel(g, playerLevel, false, rnd), maxLevel);
        int tier = GearTier.Pick(g, role, "pmc", playerLevel, level, rnd);
        if (role.Reroll > 0 && rnd.NextDouble() * 100 < role.Reroll) tier = Math.Max(tier, GearTier.Pick(g, role, "pmc", playerLevel, level, rnd));
        return (level, tier);
    }

    /// <summary>부탁받은 난이도에 맞는 (레벨, 티어): 표에서 그 난이도 비율이 높은 티어일수록 잘 받아들인다. 2,000번 안에 못 고르면 마지막 것.</summary>
    public static (int Level, int Tier) DrawFor(GearSettings g, RoleGear role, int playerLevel, int maxLevel, string? difficulty, double[][] table, Random rnd)
    {
        int d = Array.IndexOf(Names, (difficulty ?? "").ToLowerInvariant());
        if (d < 0) d = 1;
        var accept = table.Select(row => Share(row)[d]).ToArray();
        double top = accept.Max();
        var got = Roll(g, role, playerLevel, maxLevel, rnd);
        for (int i = 0; i < MaxTries && top > 0 && rnd.NextDouble() * top >= accept[got.Tier]; i++) got = Roll(g, role, playerLevel, maxLevel, rnd);
        return got;
    }
}
