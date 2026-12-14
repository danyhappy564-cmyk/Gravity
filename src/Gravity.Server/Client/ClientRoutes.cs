using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Gravity.Core;
using Gravity.Shared;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Utils;

namespace Gravity.Client;

// SPT 라우터가 받는 요청 형식(IRequestData). 선은 camelCase(클라 플러그인이 같은 규칙으로 보낸다).
public sealed class HelloRequestData : IRequestData
{
    [JsonPropertyName("clientVersion")] public string ClientVersion { get; set; } = "";
    [JsonPropertyName("abpsClient")] public bool AbpsClient { get; set; }
}

public sealed class RaidRequestData : IRequestData
{
    [JsonPropertyName("mapId")] public string MapId { get; set; } = "";
}

public sealed class ReportRequestData : IRequestData
{
    [JsonPropertyName("mapId")] public string MapId { get; set; } = "";
    [JsonPropertyName("seed")] public int Seed { get; set; }
    [JsonPropertyName("spawned")] public Dictionary<string, int> Spawned { get; set; } = [];
    [JsonPropertyName("dropped")] public Dictionary<string, int> Dropped { get; set; } = [];
    [JsonPropertyName("sanitized")] public int Sanitized { get; set; }
    [JsonPropertyName("alivePerMinute")] public List<int[]> AlivePerMinute { get; set; } = [];
    [JsonPropertyName("killed")] public Dictionary<string, int> Killed { get; set; } = [];
    [JsonPropertyName("extracted")] public Dictionary<string, int> Extracted { get; set; } = [];
    [JsonPropertyName("extractRefill")] public int ExtractRefill { get; set; }
    [JsonPropertyName("diag")] public Dictionary<string, int>? Diag { get; set; }

    public RaidReport ToReport() => new(MapId, Seed, Spawned, Dropped, Sanitized, AlivePerMinute, Killed, Extracted, ExtractRefill, Diag);
}

/// <summary>
/// 클라 플러그인용 경로 3개. `/gravity/...`는 웹 리스너가 전부 가져가므로 `/gravity-client/...`를 쓴다.
/// 응답은 camelCase JSON(Gravity.Shared 형식)을 JsonNode로 만들어 NoBody로 내보낸다(SPT 기본 직렬화는 PascalCase).
/// </summary>
[Injectable(TypePriority = OnLoadOrder.Routers + 1)]
public class ClientRoutes : StaticRouter
{
    public const string HelloPath = "/gravity-client/hello";
    public const string RaidPath = "/gravity-client/raid";
    public const string ReportPath = "/gravity-client/report";
    public const string PollPath = "/gravity-client/poll";
    /// <summary>
    /// 레이드 중 5초마다 묻는 poll의 같은 주소 — SPT 서버 창 요청 기록은 "/health"로 시작하는 주소를 적지 않으므로 창이 도배되지 않는다.
    /// 새 클라는 이 주소를 쓰고, 옛 주소(PollPath)도 계속 받는다.
    /// </summary>
    public const string QuietPollPath = "/health/gravity-client/poll";
    /// <summary>1.1.7 #108: 이번 레이드 봇 야투경 유지 표시 전체(봇 프로필 id → "d"·"n"·"dn").</summary>
    public const string NvgPath = "/gravity-client/nvg";

    private static readonly JsonSerializerOptions Wire = new(JsonSerializerDefaults.Web);

    public ClientRoutes(JsonUtil jsonUtil, HttpResponseUtil httpResponseUtil) : base(jsonUtil, Routes(httpResponseUtil)) { }

    internal static JsonNode? ToWire<T>(T value) => JsonSerializer.SerializeToNode(value, Wire);

    private static JsonNode? Poll(RaidRequestData info)
    {
        var rt = GravityRuntime.Instance;
        var cmds = rt is null ? [] : DevCommands.Drain(info.MapId, rt.CurrentBase?.Invoke(info.MapId), rt.Store.Current, rt.Detect.Ruaf, rt.Note);
        return ToWire(new DevPollResponse(cmds));
    }

    private static List<RouteAction> Routes(HttpResponseUtil http) =>
    [
        new RouteAction<HelloRequestData>(HelloPath, (url, info, sessionId, output, token) =>
        {
            var rt = GravityRuntime.Instance;
            var res = rt is null
                ? new HelloResponse(GravityVersion.Current, false, true)
                : rt.OnHello(sessionId.ToString(), new HelloRequest(info.ClientVersion, info.AbpsClient));
            return ValueTask.FromResult(http.NoBody(ToWire(res)));
        }),
        new RouteAction<RaidRequestData>(RaidPath, (url, info, sessionId, output, token) =>
        {
            var res = GravityRuntime.Instance?.ClientRaidFor(info.MapId) ?? ClientSettingsBuilder.Unmanaged(info.MapId);
            return ValueTask.FromResult(http.NoBody(ToWire(res)));
        }),
        // 1.1.0 '지금 넣어 보기': 레이드 중 클라가 몇 초마다 묻는다. 쌓인 명령을 이 맵 기준으로 만들어 준다.
        new RouteAction<RaidRequestData>(PollPath, (url, info, sessionId, output, token) => ValueTask.FromResult(http.NoBody(Poll(info)))),
        new RouteAction<RaidRequestData>(QuietPollPath, (url, info, sessionId, output, token) => ValueTask.FromResult(http.NoBody(Poll(info)))),
        new RouteAction<RaidRequestData>(NvgPath, (url, info, sessionId, output, token) =>
        {
            var flags = new JsonObject();
            foreach (var (id, f) in Gravity.Gear.NvgPhaseStore.Snapshot()) flags[id] = f;
            return ValueTask.FromResult(http.NoBody(new JsonObject { ["flags"] = flags }));
        }),
        new RouteAction<ReportRequestData>(ReportPath, (url, info, sessionId, output, token) =>
        {
            GravityRuntime.Instance?.OnReport(info.ToReport());
            return ValueTask.FromResult(http.NoBody(new JsonObject { ["ok"] = true }));
        })
    ];
}
