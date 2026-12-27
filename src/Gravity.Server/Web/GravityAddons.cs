using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using SPTarkov.Server.Core.Models.Common;

namespace Gravity.Web;

/// <summary>애드온 API 요청(경로는 addon/&lt;id&gt;/api/ 뒤).</summary>
public sealed record AddonRequest(string Method, string Path, JsonNode? Body, IReadOnlyDictionary<string, string> Query, MongoId Session)
{
    /// <summary>이 요청이 설정을 바꿔도 되는지(이 PC 또는 웹 관리자). 읽기 요청에서 화면이 미리 알리는 데 쓴다.</summary>
    public bool CanWrite { get; init; } = true;
}

/// <summary>애드온 API 응답: 상태 코드와 JSON으로 보낼 본문.</summary>
public sealed record AddonReply(int Status, object? Body);

/// <summary>
/// Gravity에 붙는 애드온. BuiltIn = Gravity에 들어 있는 것(AppleTree) — 같은 Id의 다른 모드가 바꿔 끼우지 못한다. WwwRoot = 애드온 웹 파일 폴더(/gravity/addon/&lt;id&gt;/…로 나감),
/// Script·Style = 관리 페이지가 불러 붙일 파일 이름, Api = /gravity/addon/&lt;id&gt;/api/… 처리(없으면 404).
/// </summary>
public sealed record GravityAddon(string Id, string Name, string Version, string WwwRoot, string? Script, string? Style,
    Func<AddonRequest, Task<AddonReply>>? Api, bool BuiltIn = false);

/// <summary>애드온 등록부. 애드온 서버 모드가 IOnLoad에서 Register를 부른다. 애드온이 없으면 목록이 비고 Gravity는 그대로.</summary>
public static class GravityAddons
{
    private static readonly ConcurrentDictionary<string, GravityAddon> Map = new(StringComparer.Ordinal);
    private static readonly Regex IdRule = new("^[a-z0-9-]{1,32}$", RegexOptions.Compiled);

    /// <summary>등록(같은 Id면 바꿈). Id가 규칙(소문자·숫자·-, 32자까지)에 안 맞으면 거부하고 false.</summary>
    public static bool Register(GravityAddon addon)
    {
        if (addon == null || !IdRule.IsMatch(addon.Id ?? "")) return false;
        if (!addon.BuiltIn && Map.TryGetValue(addon.Id!, out var cur) && cur.BuiltIn) return false;
        Map[addon.Id!] = addon;
        return true;
    }

    public static IReadOnlyList<GravityAddon> All => Map.Values.OrderBy(a => a.Id, StringComparer.Ordinal).ToList();
    public static GravityAddon? Get(string id) => Map.TryGetValue(id, out var a) ? a : null;
    internal static void Clear() => Map.Clear();

    /// <summary>api/meta의 addons 칸.</summary>
    public static object Meta() => All.Select(a => new { id = a.Id, name = a.Name, version = a.Version, script = a.Script, style = a.Style }).ToArray();

    /// <summary>"addon/&lt;id&gt;/…" 경로를 (Id, API인지, 나머지)로. 다른 경로면 null.</summary>
    public static (string Id, bool IsApi, string Tail)? Route(string api)
    {
        if (!api.StartsWith("addon/", StringComparison.OrdinalIgnoreCase)) return null;
        var rest = api[6..];
        var cut = rest.IndexOf('/');
        if (cut <= 0) return null;
        var id = rest[..cut];
        var tail = rest[(cut + 1)..];
        if (tail.StartsWith("api/", StringComparison.OrdinalIgnoreCase)) return (id, true, tail[4..]);
        return (id, false, tail);
    }

    /// <summary>쓰기 권한(SPT 웹 관리자 로그인 또는 로컬)이 필요한 방식.</summary>
    public static bool NeedsWrite(string method) => !HttpMethodsGet.Contains(method);
    private static readonly HashSet<string> HttpMethodsGet = new(StringComparer.OrdinalIgnoreCase) { "GET", "HEAD" };
}
