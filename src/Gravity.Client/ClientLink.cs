using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Gravity.Shared;
#if SPT5
// SPT 5.0: the game's Newtonsoft is an IL2CPP interop assembly (takes Il2CppSystem.Object) → use System.Text.Json like Fika 5.0.
using System.Text.Json;
using System.Text.Json.Nodes;
#else
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
#endif
using SPT.Common.Http;

namespace Gravity.Client
{
    /// <summary>
    /// 서버 Gravity와 주고받기(SPT RequestHandler). 선은 camelCase JSON, 퍼센트는 0~1 비율.
    /// 실패하면 null을 돌려주고 경고 한 줄. 게임 스레드에서는 Async 판만 부른다(동기 판은 응답을 기다린다).
    /// </summary>
    public static class ClientLink
    {
        public const string HelloPath = "/gravity-client/hello";
        public const string RaidPath = "/gravity-client/raid";
        public const string ReportPath = "/gravity-client/report";
        public const string PollPath = "/gravity-client/poll";
        /// <summary>같은 poll — SPT 서버 창 요청 기록은 "/health"로 시작하는 주소를 적지 않아 레이드 중 5초마다 도배되지 않는다.</summary>
        public const string QuietPollPath = "/health/gravity-client/poll";
        public const string NvgPath = "/gravity-client/nvg";

        /// <summary>
        /// 되풀이 요청용: SPT RequestHandler.PostJsonAsync는 부를 때마다 BepInEx 콘솔에 [REQUEST]·[REQUEST SUCCESSFUL] 두 줄을 찍는다.
        /// 5.0은 같은 전송 객체(RequestHandler.HttpClient — 세션·압축·재시도 같음)로 직접 보내 그 두 줄만 뺀다. 4.1 빌드는 원래대로.
        /// </summary>
        internal static async Task<string> QuietPostAsync(string path, string json)
        {
#if SPT5
            var data = await RequestHandler.HttpClient.PostAsync(path, System.Text.Encoding.UTF8.GetBytes(json)).ConfigureAwait(false);
            return System.Text.Encoding.UTF8.GetString(data);
#else
            return await RequestHandler.PostJsonAsync(path, json).ConfigureAwait(false);
#endif
        }

        /// <summary>조용한 주소가 없는 옛 서버면 한 번 실패한 뒤 옛 주소로 돌아간다.</summary>
        private static volatile bool _quietPollFailed;

        /// <summary>1.1.0 '지금 넣어 보기' 명령 묻기(옛 서버는 경로가 없어 실패 → 경고 없이 null).</summary>
        public static async Task<DevPollResponse?> PollAsync(string mapId)
        {
            if (!_quietPollFailed)
            {
                try
                {
                    var q = await QuietPostAsync(QuietPollPath, RaidBody(mapId)).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(q)) return Deserialize<DevPollResponse>(q);
                }
                catch { /* 옛 서버: 아래 옛 주소로 */ }
                _quietPollFailed = true;
            }
            try
            {
                var json = await RequestHandler.PostJsonAsync(PollPath, RaidBody(mapId)).ConfigureAwait(false);
                return string.IsNullOrWhiteSpace(json) ? null : Deserialize<DevPollResponse>(json);
            }
            catch { return null; }
        }

        /// <summary>속성 이름만 camelCase. 사전 키(구역 이름, pmcUSEC 등)는 그대로 둔다.
        /// 레코드는 매개변수 있는 public 생성자가 하나뿐이라 Newtonsoft가 그 생성자로 만든다(이름은 대소문자 무시로 맞춤).</summary>
#if SPT5
        // Same wire rules with System.Text.Json: camelCase properties, dictionary keys as-is (DictionaryKeyPolicy null),
        // case-insensitive read, unknown members ignored and nulls written (both STJ defaults), records via their constructor.
        internal static readonly JsonSerializerOptions Wire = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString
        };
#else
        internal static readonly JsonSerializerSettings Wire = new JsonSerializerSettings
        {
            ContractResolver = new DefaultContractResolver
            {
                NamingStrategy = new CamelCaseNamingStrategy { ProcessDictionaryKeys = false, OverrideSpecifiedNames = true }
            },
            MissingMemberHandling = MissingMemberHandling.Ignore,
            NullValueHandling = NullValueHandling.Include
        };
#endif

        public static HelloResponse? Hello()
        {
            try { return ParseHello(RequestHandler.PostJson(HelloPath, HelloBody())); }
            catch (Exception ex) { return Fail<HelloResponse>("hello", ex); }
        }

        public static async Task<HelloResponse?> HelloAsync()
        {
            try { return ParseHello(await RequestHandler.PostJsonAsync(HelloPath, HelloBody()).ConfigureAwait(false)); }
            catch (Exception ex) { return Fail<HelloResponse>("hello", ex); }
        }

        public static ClientRaidSettings? FetchRaid(string mapId)
        {
            try { return ParseRaid(RequestHandler.PostJson(RaidPath, RaidBody(mapId))); }
            catch (Exception ex) { return Fail<ClientRaidSettings>("raid", ex); }
        }

        public static async Task<ClientRaidSettings?> FetchRaidAsync(string mapId)
        {
            try { return ParseRaid(await RequestHandler.PostJsonAsync(RaidPath, RaidBody(mapId)).ConfigureAwait(false)); }
            catch (Exception ex) { return Fail<ClientRaidSettings>("raid", ex); }
        }

        /// <summary>보고는 기다리지 않고 보낸다(레이드 끝 화면을 막지 않으려고).</summary>
        public static void SendReport(RaidReport r)
        {
            string body;
            try { body = Serialize(r); }
            catch (Exception ex) { Fail<object>("report", ex); return; }
            _ = SendReportAsync(body);
        }

        private static async Task SendReportAsync(string body)
        {
            try { await RequestHandler.PostJsonAsync(ReportPath, body).ConfigureAwait(false); }
            catch (Exception ex) { Fail<object>("report", ex); }
        }

#if SPT5
        internal static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Wire);
#else
        internal static string Serialize<T>(T value) => JsonConvert.SerializeObject(value, Wire);
#endif

        /// <summary>1.1.7 #108: 이번 레이드 봇 야투경 유지 표시(봇 id → "d"·"n"·"dn"). 실패하면 null(빼지 않음).</summary>
        public static Dictionary<string, string>? NvgFlags()
        {
            try
            {
                var json = RequestHandler.PostJson(NvgPath, "{}");
                if (string.IsNullOrWhiteSpace(json)) return null;
#if SPT5
                if (JsonNode.Parse(json)?["flags"] is not JsonObject o) return null;
                var d = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var kv in o)
                    if (kv.Value is JsonValue v && v.GetValueKind() == JsonValueKind.String) d[kv.Key] = v.GetValue<string>();
                return d;
#else
                var o = Newtonsoft.Json.Linq.JObject.Parse(json)["flags"] as Newtonsoft.Json.Linq.JObject;
                if (o == null) return null;
                var d = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var kv in o) if (kv.Value?.Type == Newtonsoft.Json.Linq.JTokenType.String) d[kv.Key] = (string)kv.Value!;
                return d;
#endif
            }
            catch (Exception ex) { Log.InfoOnce("nvgflags", "야투경 표 받기 실패: " + ex.Message); return null; }
        }

#if SPT5
        internal static T? Deserialize<T>(string json) where T : class => JsonSerializer.Deserialize<T>(json, Wire);
#else
        internal static T? Deserialize<T>(string json) where T : class => JsonConvert.DeserializeObject<T>(json, Wire);
#endif

        private static string HelloBody() => Serialize(new HelloRequest(GravityVersion.Current, Plugin.AbpsPresent));

        private static string RaidBody(string mapId) => Serialize(new { mapId });

        private static HelloResponse? ParseHello(string json)
        {
            var r = string.IsNullOrWhiteSpace(json) ? null : Deserialize<HelloResponse>(json);
            if (r == null || string.IsNullOrEmpty(r.ServerVersion))
            {
                Log.Warn("서버 연결 실패: hello 응답이 비었음(서버 Gravity 0.2가 없거나 꺼짐)");
                return null;
            }
            return GravityVersion.ValidateHello(r);
        }

        private static ClientRaidSettings? ParseRaid(string json)
        {
            var r = string.IsNullOrWhiteSpace(json) ? null : Deserialize<ClientRaidSettings>(json);
            if (r == null)
            {
                Log.Warn("서버 연결 실패: raid 응답이 비었음");
                return null;
            }
            return r;
        }

        private static T? Fail<T>(string what, Exception ex) where T : class
        {
            Log.Warn($"서버 연결 실패({what}): {ex.GetBaseException().Message}");
            return null;
        }
    }
}
