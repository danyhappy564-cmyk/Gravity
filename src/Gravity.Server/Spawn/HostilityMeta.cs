namespace Gravity.Spawn;

/// <summary>2.0.7 `api/hostility` 응답(적대 관계 화면): 누가 정하는지, 편 목록, 짝마다 지금 기본값(맵 전체의 최저·최고, -1 = 아군).</summary>
public static class HostilityMeta
{
    internal static Func<Dictionary<string, int[]>>? Defaults;

    public static object Build()
    {
        Dictionary<string, int[]> defaults = [];
        string? error = null;
        try { defaults = Defaults?.Invoke() ?? []; }
        catch (Exception ex) { error = (ex.InnerException ?? ex).Message; }
        return new
        {
            owner = HostilityOwner.Current,
            sides = FactionHostility.Sides.Select(s => new { id = s.Id, ko = s.Ko, en = s.En, self = FactionHostility.SelfAllowed(s.Id) }),
            defaults, error,
        };
    }
}
