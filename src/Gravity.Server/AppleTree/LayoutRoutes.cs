using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Utils;

namespace Gravity.AppleTree;

public sealed class LayoutJobsRequest : IRequestData { }

public sealed class LayoutGridDto
{
    [JsonPropertyName("x")] public double X { get; set; }
    [JsonPropertyName("y")] public double Y { get; set; }
}

public sealed class LayoutPutRequest : IRequestData
{
    [JsonPropertyName("name")] public string? Name { get; set; }
    /// <summary>격자 위치(템플릿 격자 순서). 못 쟀으면 비우고 Error에 이유.</summary>
    [JsonPropertyName("grids")] public List<LayoutGridDto>? Grids { get; set; }
    [JsonPropertyName("error")] public string? Error { get; set; }
}

/// <summary>
/// AppleTree 클라가 조끼 격자 화면 배치를 재서 보내는 경로(사진 경로와 같은 방식).
/// jobs: 잴 배치 이름과 격자 크기. put: 잰 위치 또는 실패 이유.
/// </summary>
[Injectable(TypePriority = OnLoadOrder.Routers + 1)]
public class LayoutRoutes : StaticRouter
{
    /// <summary>"/health/…" = SPT 서버 창 요청 기록에 안 찍히는 주소(IconRoutes와 같은 이유).</summary>
    public const string JobsPath = "/health/appletree/layouts/jobs";
    public const string PutPath = "/health/appletree/layouts/put";

    public LayoutRoutes(JsonUtil jsonUtil, HttpResponseUtil http) : base(jsonUtil,
    [
        new RouteAction<LayoutJobsRequest>(JobsPath, (url, info, sessionId, output, token) => ValueTask.FromResult(http.NoBody(Jobs(AppleTreeInfo.On ? LayoutStore.Current : null)))),
        new RouteAction<LayoutPutRequest>(PutPath, (url, info, sessionId, output, token) => ValueTask.FromResult(http.NoBody(Put(LayoutStore.Current, info)))),
    ]) { }

    public static JsonNode Jobs(LayoutStore? store)
    {
        if (store is null) return new JsonObject { ["jobs"] = new JsonArray() };
        var jobs = store.TakeJobs().Select(j => (JsonNode)new JsonObject
        {
            ["name"] = j.Name,
            ["sizes"] = new JsonArray(j.Sizes.Select(s => (JsonNode)new JsonArray(s.H, s.V)).ToArray()),
        }).ToArray();
        return new JsonObject { ["jobs"] = new JsonArray(jobs) };
    }

    public static JsonNode Put(LayoutStore? store, LayoutPutRequest req)
    {
        if (store is null) return new JsonObject { ["ok"] = false, ["why"] = "nostore" };
        var grids = req.Grids is { Count: > 0 } g && string.IsNullOrEmpty(req.Error) ? g.Select(p => new GridPos(p.X, p.Y)).ToList() : null;
        var (ok, why) = store.Put(req.Name, grids);
        return why is null ? new JsonObject { ["ok"] = ok } : new JsonObject { ["ok"] = ok, ["why"] = why };
    }
}
