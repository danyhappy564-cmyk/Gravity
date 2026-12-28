using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Utils.Json;

namespace Gravity.Spawn;

/// <summary>
/// 무리 인원 계산 한 곳. 게임(BossLocationSpawn.Init · BotBossSpawn.SpawnBossSupports)은 Supports(딸린 봇 목록)가 있으면
/// 그 목록의 봇만 만들고 BossEscortAmount(호위 수)는 만들지 않는다 — 상한 검사 인원에만 더한다(12-10 좀비 공장 실측: 일반 13·PMC 13·민간인 5 = 목록 합).
/// 그래서 글루하르·카반·콜론타이·좀비 무리는 호위 수 칸만 바꾸면 아무 일도 일어나지 않는다. 인원을 정할 때는 여기를 거친다.
/// </summary>
public static class Escorts
{
    public static bool Has(BossLocationSpawn e) => e.Supports != null && e.Supports.Any();

    private static int N(BossSupport s) => int.TryParse(s.BossEscortAmount, out var n) ? Math.Max(0, n) : 0;

    /// <summary>한 무리 인원(우두머리 포함)의 최소·최대.</summary>
    public static (int Min, int Max) Size(BossLocationSpawn e)
    {
        if (Has(e)) { var n = 1 + e.Supports!.Sum(N); return (n, n); }
        var opts = (e.BossEscortAmount ?? "0").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(x => int.TryParse(x, out var v) ? Math.Max(0, v) : 0).DefaultIfEmpty(0).ToList();
        return (1 + opts.Min(), 1 + opts.Max());
    }

    /// <summary>호위를 정확히 n명으로. 딸린 봇 목록이 있으면 원래 섞인 비율대로 나누고(keep에 맞는 종류만), 없으면 호위 수 칸을 쓴다.</summary>
    public static BossLocationSpawn Resize(BossLocationSpawn e, int n, Func<string, bool>? keep = null)
    {
        n = Math.Max(0, n);
        if (!Has(e)) return e with { BossEscortAmount = n.ToString() };
        var pool = e.Supports!.Where(s => N(s) > 0 && (keep == null || keep(s.BossEscortType ?? ""))).ToList();
        if (pool.Count == 0 || n == 0) return e with { BossEscortAmount = n.ToString(), Supports = [] };
        var total = pool.Sum(N);
        var share = pool.Select((s, i) => (i, whole: n * N(s) / total, rest: n * N(s) % total)).ToList();
        var amount = share.Select(x => x.whole).ToArray();
        var left = n - amount.Sum();
        foreach (var x in share.OrderByDescending(x => x.rest).ThenBy(x => x.i).Take(left)) amount[x.i]++;
        return e with { BossEscortAmount = "0", Supports = pool.Select((s, i) => s with { BossEscortAmount = amount[i].ToString() }).Where(s => s.BossEscortAmount != "0").ToList() };
    }

    /// <summary>호위를 n명으로 하되 fixedRole은 원래 인원 그대로 둔다(포보디르 환영은 호위가 아니라 보스전의 일부).</summary>
    public static BossLocationSpawn ResizeExcept(BossLocationSpawn e, int n, string fixedRole)
    {
        var stay = (e.Supports ?? []).Where(s => s.BossEscortType == fixedRole).ToList();
        if (stay.Count == 0) return Resize(e, n);
        var r = Resize(e with { Supports = e.Supports!.Where(s => s.BossEscortType != fixedRole).ToList() }, n);
        return r with { Supports = [.. r.Supports ?? [], .. stay] };
    }

    /// <summary>딸린 봇 목록에서 drop에 맞는 종류를 뺀다. 목록이 없거나 해당 종류가 없으면 그대로.</summary>
    public static BossLocationSpawn Strip(BossLocationSpawn e, Func<string, bool> drop)
    {
        if (!Has(e) || !e.Supports!.Any(s => drop(s.BossEscortType ?? ""))) return e;
        var rest = e.Supports!.Where(s => !drop(s.BossEscortType ?? "")).ToList();
        return e with { Supports = rest, BossEscortAmount = rest.Count == 0 ? "0" : e.BossEscortAmount };
    }

    /// <summary>딸린 봇 난이도도 우두머리와 같게.</summary>
    public static BossLocationSpawn Difficulty(BossLocationSpawn e, string d) =>
        Has(e) ? e with { Supports = e.Supports!.Select(s => s with { BossEscortDifficulty = new ListOrT<string>([d], null) }).ToList() } : e;
}
