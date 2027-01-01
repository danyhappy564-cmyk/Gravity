#if SPT5
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;
using Gravity.Shared;
using SPT.Common.Http;

namespace Gravity.Client.AppleTree
{
    /// <summary>게임 안 창이 서버와 주고받는 것(서버 짝: Gravity.Server/AppleTree/GameWindow.cs). 답은 늘 {ok, code}.</summary>
    internal static class WindowLink
    {
        private const string Base = "/gravity/addon/appletree/";
        public static string Host => RequestHandler.Host ?? "";

        public static Task<StateDto> State() => Get<StateDto>("state");
        public static Task<DetailDto> Detail(string key) => Get<DetailDto>("detail?key=" + Uri.EscapeDataString(key));
        public static Task<ReplyDto> TurnOn() => Post(new { });
        public static Task<ReplyDto> Save(SaveDto body) => Post(body, "save");

        /// <summary>
        /// 웹용 주소라서 SPT의 GetAsync·PostAsync를 쓰지 않는다: 그쪽은 게임용 답(섞기·압축)으로 알고 풀다가 실패한다.
        /// 주소·쿠키만 SPT 것을 쓰고 본문은 있는 그대로 주고받는다.
        /// </summary>
        private static async Task<byte[]> Send(HttpMethod method, string path, byte[]? body = null)
        {
            var client = RequestHandler.HttpClient;
            using var request = client.CreateNewHttpRequest(method, path);
            if (body != null) { request.Content = new ByteArrayContent(body); request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json"); }
            using var response = await client.HttpClient.SendAsync(request).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) throw new HttpRequestException("HTTP " + (int)response.StatusCode);
            return await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
        }

        /// <summary>"/health"로 시작하는 주소는 서버 창에 요청 기록이 찍히지 않는다.</summary>
        private static async Task<T> Get<T>(string path) where T : ReplyDto, new()
        {
            try
            {
                var data = await Send(HttpMethod.Get, "/health" + Base + "api/game/" + path).ConfigureAwait(false);
                return ClientLink.Deserialize<T>(Encoding.UTF8.GetString(data)) ?? new T { Code = "server" };
            }
            catch (Exception ex) { return new T { Code = "server", Error = ex.Message }; }
        }

        private static async Task<ReplyDto> Post(object body, string path = "on")
        {
            try
            {
                var data = await Send(HttpMethod.Post, Base + "api/game/" + path, Encoding.UTF8.GetBytes(ClientLink.Serialize(body))).ConfigureAwait(false);
                return ClientLink.Deserialize<ReplyDto>(Encoding.UTF8.GetString(data)) ?? new ReplyDto { Code = "server" };
            }
            catch (Exception ex) { return new ReplyDto { Code = "server", Error = ex.Message }; }
        }

        public static async Task<byte[]?> Image(string img)
        {
            try { return await Send(HttpMethod.Get, Base + "icons/" + img).ConfigureAwait(false); }
            catch { return null; }
        }
    }

    public class ReplyDto { public bool Ok { get; set; } public string? Code { get; set; } public string? Error { get; set; } public string? Id { get; set; } public long Rev { get; set; } }

    public sealed class NameDto { public string Ko { get; set; } = ""; public string En { get; set; } = ""; }

    public sealed class StateDto : ReplyDto
    {
        public string Block { get; set; } = "";
        public bool Belts { get; set; }
        /// <summary>AppleTree를 켜 두었는지. 꺼 두었으면 단축키가 듣지 않는다.</summary>
        public bool Used { get; set; }
        public List<SetDto> Sets { get; set; } = new List<SetDto>();
        public List<MineDto> Mine { get; set; } = new List<MineDto>();
        public List<GroupDto> Groups { get; set; } = new List<GroupDto>();
        public Dictionary<string, Dictionary<string, List<PlacePart>>> Place { get; set; } = new Dictionary<string, Dictionary<string, List<PlacePart>>>();
    }
    public sealed class SetDto { public string Id { get; set; } = ""; public string Name { get; set; } = ""; public string From { get; set; } = "web"; }
    public sealed class MineDto { public string Id { get; set; } = ""; public string Name { get; set; } = ""; public string? Set { get; set; } }
    public sealed class GroupDto { public string Ko { get; set; } = ""; public string En { get; set; } = ""; public List<BotDto> Bots { get; set; } = new List<BotDto>(); }
    public sealed class BotDto { public string Id { get; set; } = ""; public string Ko { get; set; } = ""; public string En { get; set; } = ""; public bool On { get; set; } }

    public sealed class DetailDto : ReplyDto
    {
        public string Key { get; set; } = "";
        public string? Name { get; set; }
        public string Bag { get; set; } = "set";
        public List<NameDto> Warn { get; set; } = new List<NameDto>();
        public List<SlotDto> Slots { get; set; } = new List<SlotDto>();
    }
    public sealed class SlotDto
    {
        public string K { get; set; } = ""; public string Ko { get; set; } = ""; public string En { get; set; } = ""; public string Mode { get; set; } = "gravity";
        public NameDto? Name { get; set; } public NameDto? Ammo { get; set; }
        public int Parts { get; set; } public int Ac { get; set; } public int Inside { get; set; } public int Alts { get; set; } public bool FreeParts { get; set; }
        public List<int[]>? Grids { get; set; }
        public string? Img { get; set; } public bool Wait { get; set; }
        public ClothDto? Set { get; set; } public ClothDto? Own { get; set; }
    }
    public sealed class ClothDto { public string Id { get; set; } = ""; public NameDto Name { get; set; } = new NameDto(); public string? Img { get; set; } public bool Wait { get; set; } }

    public sealed class SaveDto
    {
        public long Rev { get; set; } public string Key { get; set; } = ""; public string How { get; set; } = "";
        public string? Bag { get; set; } public string? Cloth { get; set; }
        public List<CellDto> Cells { get; set; } = new List<CellDto>();
    }
    public sealed class CellDto { public string R { get; set; } = ""; public string T { get; set; } = ""; public List<PlacePart> L { get; set; } = new List<PlacePart>(); }
}
#endif
