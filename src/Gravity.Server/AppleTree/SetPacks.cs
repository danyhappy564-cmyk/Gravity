using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Gravity.AppleTree;

/// <summary>다른 모드가 넣어 둔 세트 묶음 하나. Error가 있으면 Sets는 비어 있다.</summary>
public sealed record SetPack(string Id, string Mod, string File, JsonObject? Name, JsonArray Sets, JsonObject? Place, string Hash, string? Error);

/// <summary>
/// 세트 묶음: 다른 모드가 자기 폴더 <c>appletree/*.json</c>에 둔 파일 = 묶음 하나.
/// 형식 <c>{"v":1, "name":"이름" | {"ko","en"}, "sets":[세트…], "place":{봇:{티어:{share, sets:[{id,w}]}}}?}</c>(세트 모양은 나눔 코드와 같음).
/// 읽기만 한다 — 켜기(세트를 설정에 넣기)는 사용자가 탭에서. 세트 id는 묶음 id와 원래 id로 새로 만들어(같은 파일이면 늘 같은 id) 사용자 세트와 겹치지 않게 한다.
/// </summary>
public static class SetPacks
{
    public const string Folder = "appletree";
    public const int MaxFileBytes = 4 << 20;
    private const int MaxSets = 200;
    private const int MaxFilesPerMod = 20;
    private const int MaxPacks = 100;

    public static List<SetPack> Scan(string modsRoot, string? selfFolder)
    {
        var list = new List<SetPack>();
        if (!Directory.Exists(modsRoot)) return list;
        foreach (var modDir in Directory.GetDirectories(modsRoot).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            var mod = Path.GetFileName(modDir);
            if (selfFolder != null && string.Equals(mod, selfFolder, StringComparison.OrdinalIgnoreCase)) continue;
            var dir = Path.Combine(modDir, Folder);
            if (!Directory.Exists(dir)) continue;
            foreach (var f in Directory.GetFiles(dir, "*.json").OrderBy(x => x, StringComparer.OrdinalIgnoreCase).Take(MaxFilesPerMod))
            {
                if (list.Count >= MaxPacks) return list;
                list.Add(Read(mod, f));
            }
        }
        return list;
    }

    private static SetPack Read(string mod, string path)
    {
        var file = Path.GetFileNameWithoutExtension(path);
        var id = mod + "/" + file;
        SetPack Fail(string e, string hash = "") => new(id, mod, file, new JsonObject { ["ko"] = file, ["en"] = file }, new JsonArray(), null, hash, e);
        byte[] bytes;
        try
        {
            if (new FileInfo(path).Length > MaxFileBytes) return Fail("파일이 너무 큽니다(4MB까지) / File too large (4MB max)");
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return Fail("파일을 읽지 못했습니다 / Could not read the file"); }
        var hash = Convert.ToHexString(SHA1.HashData(bytes), 0, 8).ToLowerInvariant();
        JsonObject root;
        try
        {
            if (JsonNode.Parse(bytes) is not JsonObject o) return Fail("JSON 객체가 아닙니다 / Not a JSON object", hash);
            root = o;
        }
        catch (JsonException) { return Fail("JSON이 깨졌습니다 / Broken JSON", hash); }
        if (root["v"] is not JsonValue v || !v.TryGetValue<int>(out var ver) || ver != 1)
            return Fail("모르는 묶음 형식입니다(v:1만) / Unknown pack format (v:1 only)", hash);
        if (root["sets"] is not JsonArray sets || sets.Count == 0 || sets.Count > MaxSets)
            return Fail($"세트 수가 맞지 않습니다(1~{MaxSets}) / Set count out of range", hash);

        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        var outSets = new JsonArray();
        foreach (var s in sets)
        {
            if (s is not JsonObject so || so["id"] is not JsonValue iv || !iv.TryGetValue<string>(out var sid) || sid.Length == 0 || sid.Length > 64 || so["slots"] is not JsonObject)
                return Fail("세트 형식이 맞지 않습니다(id·slots) / A set is malformed (id, slots)", hash);
            if (map.ContainsKey(sid)) return Fail("세트 id가 겹칩니다 / Duplicate set id", hash);
            var nid = "k" + Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(id + "\n" + sid)), 0, 5).ToLowerInvariant();
            map[sid] = nid;
            var c = (JsonObject)so.DeepClone();
            c["id"] = nid;
            if (c["name"] is not JsonValue nv || !nv.TryGetValue<string>(out var nm) || nm.Length == 0) c["name"] = sid;
            else if (nm.Length > 64) c["name"] = nm[..64];
            c["source"] = "pack:" + id;
            c["packHash"] = hash;
            outSets.Add(c);
        }
        return new SetPack(id, mod, file, NameOf(root["name"], file), outSets, Place(root["place"], map), hash, null);
    }

    private static JsonObject NameOf(JsonNode? n, string file)
    {
        static string? S(JsonNode? x) => x is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 ? (s.Length > 80 ? s[..80] : s) : null;
        if (S(n) is { } one) return new JsonObject { ["ko"] = one, ["en"] = one };
        if (n is JsonObject o && (S(o["ko"]) ?? S(o["en"])) is { } any)
            return new JsonObject { ["ko"] = S(o["ko"]) ?? any, ["en"] = S(o["en"]) ?? any };
        return new JsonObject { ["ko"] = file, ["en"] = file };
    }

    /// <summary>배치의 세트 id를 새 id로 바꾸고, 모르는 세트는 빼고, 비율 0~100·가중치 0~100으로 자른다. 남는 것이 없으면 null.</summary>
    private static JsonObject? Place(JsonNode? n, Dictionary<string, string> map)
    {
        if (n is not JsonObject roles) return null;
        var res = new JsonObject();
        foreach (var (role, tn) in roles)
        {
            if (role.Length is 0 or > 40 || tn is not JsonObject tiers) continue;
            var outT = new JsonObject();
            foreach (var (tier, pn) in tiers)
            {
                if (!(tier == "any" || (tier.Length == 1 && tier[0] is >= '0' and <= '6')) || pn is not JsonObject p) continue;
                var list = new JsonArray();
                if (p["sets"] is JsonArray ps)
                    foreach (var e in ps)
                        if (e is JsonObject eo && eo["id"] is JsonValue ev && ev.TryGetValue<string>(out var eid) && map.TryGetValue(eid, out var nid))
                            list.Add(new JsonObject { ["id"] = nid, ["w"] = (int)Math.Clamp(Num(eo["w"], 1), 0, 100) });
                if (list.Count == 0) continue;
                outT[tier] = new JsonObject { ["share"] = (int)Math.Clamp(Num(p["share"], 0), 0, 100), ["sets"] = list };
            }
            if (outT.Count > 0) res[role] = outT;
        }
        return res.Count > 0 ? res : null;
    }

    private static double Num(JsonNode? n, double def) =>
        n is JsonValue v ? (v.TryGetValue<double>(out var d) ? d : v.TryGetValue<long>(out var l) ? l : def) : def;
}
