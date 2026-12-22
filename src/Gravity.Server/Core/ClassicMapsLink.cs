using System.Reflection;
using SPTarkov.Server.Core.Models.Eft.Common;

namespace Gravity.Core;

/// <summary>
/// 2.0.0 Classic Maps(LennoxP90-ClassicMaps) 연결. 맵 표에는 늘 원본이 걸려 있고, 플레이어가 고른 판에만 새 Base를 끼웠다가 레이드 뒤 되돌린다.
/// Providers.InstalledVariant는 그 모드가 약속한 이름(API.md)이고, VariantRegistry의 ManagedIds·Offered·Install은 약속 밖이라
/// 없거나 오류가 나면 쓰지 않는다(그때는 감지 목록의 맵을 다루는 맵으로 보고, 클래식 판 구역은 그 판을 처음 할 때 계산).
/// </summary>
public static class ClassicMapsLink
{
    public const string Label = "ClassicMaps", Original = "original", Classic = "classic";
    private static object? _providers, _registry;
    private static readonly object Lock = new();
    public static string? Status { get; private set; }

    /// <summary>DI에서 두 객체를 형식 이름으로 찾는다.</summary>
    public static void Bind(IServiceProvider sp)
    {
        try
        {
            object? Find(string name) => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(name, false)).FirstOrDefault(t => t != null) is { } t ? sp.GetService(t) : null;
            Use(Find("ClassicMaps.Server.Variants.Providers"), Find("ClassicMaps.Server.Variants.VariantRegistry"));
        }
        catch (Exception ex) { Use(null, null); Status = ex.Message; }
    }

    /// <summary>시험·Bind용.</summary>
    public static void Use(object? providers, object? registry)
    {
        lock (Lock) { _providers = providers; _registry = registry; }
        Status = providers == null ? "not found" : "ok";
    }

    /// <summary>판을 고를 수 있는 맵 id(소문자). 못 읽으면 null.</summary>
    public static string[]? Managed()
    {
        try
        {
            return _registry?.GetType().GetProperty("ManagedIds")?.GetValue(_registry) is IEnumerable<string> ids
                ? ids.Select(i => i.ToLowerInvariant()).Distinct().ToArray() : null;
        }
        catch (Exception ex) { Status = Why(ex); return null; }
    }

    /// <summary>지금 맵 표에 걸린 판(original·classic·halloween·다른 모드의 id). 못 읽으면 null.</summary>
    public static string? Installed(string id)
    {
        try { return Call(_providers, "InstalledVariant", id) as string; }
        catch (Exception ex) { Status = Why(ex); return null; }
    }

    /// <summary>서버 시작 때 클래식 판 Base를 한 번 읽는다(걸었다가 바로 원본으로 되돌림). 클래식 판이 없거나 못 읽으면 null.</summary>
    public static LocationBase? Peek(string id, Func<string, LocationBase?> current)
    {
        if (_registry == null) return null;
        var before = current(id);
        try
        {
            if (Call(_registry, "Offered", id, Classic) as string != Classic || !HasMethod(_registry, "Install")) return null;
            LocationBase? found;
            try { Call(_registry, "Install", id, Classic); found = current(id); }
            finally { Call(_registry, "Install", id, Original); }
            return ReferenceEquals(found, before) ? null : found;
        }
        catch (Exception ex) { Status = Why(ex); return null; }
    }

    private static bool HasMethod(object target, string name) => target.GetType().GetMethod(name, [typeof(string), typeof(string)]) != null;

    private static object? Call(object? target, string name, params object[] args) =>
        target?.GetType().GetMethod(name, BindingFlags.Public | BindingFlags.Instance, args.Select(a => a.GetType()).ToArray())?.Invoke(target, args);

    private static string Why(Exception ex) => (ex as TargetInvocationException)?.InnerException?.Message ?? ex.Message;
}
