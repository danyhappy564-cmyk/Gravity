using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Utils;

namespace Gravity.AppleTree;

public sealed class IconJobsRequest : IRequestData
{
    /// <summary>게임이 레이드 중이라 그리지 않는다는 알림(10초마다) — 할 일을 주지 않고 진행을 "레이드 중"으로.</summary>
    [JsonPropertyName("raid")] public bool Raid { get; set; }
}

public sealed class IconPutRequest : IRequestData
{
    [JsonPropertyName("hash")] public string? Hash { get; set; }
    /// <summary>PNG base64. 실패면 비우고 Error에 이유.</summary>
    [JsonPropertyName("png")] public string? Png { get; set; }
    [JsonPropertyName("error")] public string? Error { get; set; }
}

/// <summary>
/// AppleTree 클라 플러그인용 경로. Gravity 웹(/gravity/…)이 아니라 SPT 라우터라서 클라가 자기 세션으로 바로 부른다.
/// jobs: 메인 메뉴에 있는 클라가 몇 초마다 묻는다 → 그릴 것. put: 그린 PNG(base64) 또는 실패 이유.
/// 응답은 camelCase JSON을 JsonNode로 만들어 NoBody로(SPT 기본 직렬화는 PascalCase).
/// </summary>
[Injectable(TypePriority = OnLoadOrder.Routers + 1)]
public class IconRoutes : StaticRouter
{
    /// <summary>
    /// 게임이 몇 초마다 묻는 주소 — SPT 서버 창 요청 기록(SptLoggerMiddleware)은 "/health"로 시작하는 주소를 적지 않으므로 창이 도배되지 않는다.
    /// </summary>
    public const string JobsPath = "/health/appletree/icons/jobs";
    public const string PutPath = "/health/appletree/icons/put";
    private const int PerAsk = 4;
    /// <summary>롱폴링: 할 일이 없으면 이만큼 기다렸다가 빈 목록(그 사이 일이 생기면 바로).</summary>
    private static readonly TimeSpan LongPoll = TimeSpan.FromSeconds(10);

    public IconRoutes(JsonUtil jsonUtil, HttpResponseUtil http) : base(jsonUtil,
    [
        new RouteAction<IconJobsRequest>(JobsPath, async (url, info, sessionId, output, token) => http.NoBody(await JobsAsync(IconStore.Current, info, LongPoll, token))),
        new RouteAction<IconPutRequest>(PutPath, (url, info, sessionId, output, token) => ValueTask.FromResult(http.NoBody(Put(IconStore.Current, info)))),
    ]) { }

    public static JsonNode Jobs(IconStore? store) => Shape(store, store?.TakeJobs(PerAsk) ?? []);

    /// <summary>게임 요청: 레이드 중이면 알림만, 아니면 할 일이 생길 때까지 최대 wait 기다림.</summary>
    public static async Task<JsonNode> JobsAsync(IconStore? store, IconJobsRequest? req, TimeSpan wait, CancellationToken ct = default)
    {
        if (store is null) return Shape(null, []);
        // 꺼져 있으면 기다리지 않고 바로 알린다 → 클라는 30초 뒤에 다시 묻는다
        if (!AppleTreeInfo.On) return new JsonObject { ["off"] = true, ["photos"] = false, ["jobs"] = new JsonArray() };
        if (req?.Raid == true) { store.NoteRaid(); return Shape(store, []); }
        return Shape(store, await store.WaitJobsAsync(PerAsk, wait, ct));
    }

    private static JsonNode Shape(IconStore? store, IReadOnlyList<IconJob> list)
    {
        if (store is null) return new JsonObject { ["photos"] = false, ["jobs"] = new JsonArray() };
        var jobs = new JsonArray(list.Select(j => (JsonNode)new JsonObject { ["hash"] = j.Hash, ["force"] = j.Force, ["items"] = j.Items, ["cloth"] = j.Cloth }).ToArray());
        return new JsonObject { ["photos"] = store.Photos, ["fmt"] = store.Format, ["jobs"] = jobs };
    }

    public static JsonNode Put(IconStore? store, IconPutRequest req)
    {
        if (store is null) return Result(false, "nostore");
        byte[]? png = null;
        if (!string.IsNullOrEmpty(req.Png))
        {
            try { png = Convert.FromBase64String(req.Png); }
            catch (FormatException) { return Result(false, "base64"); }
        }
        var (ok, why) = store.Put(req.Hash, png, png is null ? req.Error ?? "empty" : req.Error);
        return Result(ok, why);
    }

    private static JsonObject Result(bool ok, string? why) => why is null ? new() { ["ok"] = ok } : new() { ["ok"] = ok, ["why"] = why };
}
