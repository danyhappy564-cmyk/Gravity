using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Gravity.AppleTree;

/// <summary>
/// 세트 나눔 코드: "APT1:" + base64url(gzip(JSON {v:1, sets:[…]})).
/// 채팅·디스코드에 붙여 나눈다. 받는 쪽은 압축 폭탄·형식 오류를 막고, 오류는 던지지 않고 문구로 돌려준다.
/// </summary>
public static class ShareCode
{
    public const string Prefix = "APT1:";
    private const int MaxCode = 1 << 20;          // base64 1MB
    private const int MaxJson = 4 << 20;          // 푼 JSON 4MB
    private const int MaxSets = 200;

    public static (string? Code, string? Error) Encode(JsonArray? sets)
    {
        if (sets is null || sets.Count == 0) return (null, "보낼 세트가 없습니다 / No sets to share");
        if (sets.Count > MaxSets) return (null, $"세트는 {MaxSets}개까지 / Up to {MaxSets} sets");
        var json = new JsonObject { ["v"] = 1, ["sets"] = sets.DeepClone() }.ToJsonString();
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.SmallestSize, true)) gz.Write(Encoding.UTF8.GetBytes(json));
        var code = Prefix + Convert.ToBase64String(ms.ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return code.Length > MaxCode ? (null, "세트가 너무 큽니다 / Too large to share") : (code, null);
    }

    public static (JsonArray? Sets, string? Error) Decode(string? code)
    {
        const string bad = "나눔 코드가 아닙니다(APT1:로 시작) / Not an AppleTree share code (starts with APT1:)";
        code = code?.Trim();
        if (string.IsNullOrEmpty(code) || !code.StartsWith(Prefix, StringComparison.Ordinal) || code.Length <= Prefix.Length) return (null, bad);
        if (code.Length > MaxCode) return (null, "코드가 너무 깁니다 / Code too long");
        byte[] zipped;
        try
        {
            var b64 = code[Prefix.Length..].Replace('-', '+').Replace('_', '/');
            b64 = b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=');
            zipped = Convert.FromBase64String(b64);
        }
        catch (FormatException) { return (null, bad); }
        string json;
        try
        {
            using var gz = new GZipStream(new MemoryStream(zipped), CompressionMode.Decompress);
            using var outMs = new MemoryStream();
            var buf = new byte[81920];
            int n;
            while ((n = gz.Read(buf, 0, buf.Length)) > 0)
            {
                if (outMs.Length + n > MaxJson) return (null, "코드를 풀면 너무 큽니다 / Code expands too large");
                outMs.Write(buf, 0, n);
            }
            json = Encoding.UTF8.GetString(outMs.ToArray());
        }
        catch (InvalidDataException) { return (null, "코드가 깨졌습니다 / Code is damaged"); }
        try
        {
            if (JsonNode.Parse(json) is not JsonObject o || o["v"] is not JsonValue v || !v.TryGetValue<int>(out var ver) || ver != 1 || o["sets"] is not JsonArray sets)
                return (null, "모르는 코드 형식입니다(더 새 AppleTree에서 만든 코드일 수 있음) / Unknown code format (made by a newer AppleTree?)");
            if (sets.Count == 0 || sets.Count > MaxSets) return (null, $"세트 수가 맞지 않습니다(1~{MaxSets}) / Set count out of range");
            foreach (var s in sets)
                if (s is not JsonObject so || so["id"] is not JsonValue idv || !idv.TryGetValue<string>(out var id) || id.Length == 0 || so["slots"] is not JsonObject)
                    return (null, "세트 형식이 맞지 않습니다 / A set is malformed");
            return ((JsonArray)sets.DeepClone(), null);
        }
        catch (JsonException) { return (null, "코드가 깨졌습니다 / Code is damaged"); }
    }
}
