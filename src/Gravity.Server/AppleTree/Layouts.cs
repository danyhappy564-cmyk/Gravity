using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Gravity.AppleTree;

/// <summary>격자 하나의 화면 위치(칸 단위, 배치 왼쪽 위가 0,0). 소수 가능(격자 사이 틈).</summary>
public sealed record GridPos(
    [property: JsonPropertyName("x")] double X,
    [property: JsonPropertyName("y")] double Y);

/// <summary>
/// 조끼 격자의 게임 화면 배치(템플릿 GridLayoutName → 격자 순서대로 위치).
/// 클라가 메인 메뉴에서 게임 배치 프리팹을 펴서 재고 보낸다. 서버가 켜질 때마다 한 번씩 다시 묻는다(게임 판이 오르면 바뀔 수 있음),
/// 받은 것은 config/layouts.json에 남겨 클라가 없을 때도 쓴다. 이름·부모 id를 박아 넣지 않는다(모드 조끼·벨트도 같은 길).
/// </summary>
public sealed partial class LayoutStore
{
    public static LayoutStore? Current { get; set; }

    [GeneratedRegex(@"^[\w .\-()\[\]#+]{1,80}$")] private static partial Regex NameRx();
    private const int MaxGrids = 64, PerAsk = 8;
    private const double MaxPos = 200;
    private static readonly TimeSpan Retry = TimeSpan.FromSeconds(30);

    private readonly object _lock = new();
    private readonly string _path;
    private readonly Func<IReadOnlyDictionary<string, (int H, int V)[]>> _names;
    private readonly Dictionary<string, GridPos[]> _known = new(StringComparer.Ordinal);
    // 이번 서버 실행에서 클라가 답한 이름(성공·실패 모두) — 다시 묻지 않는다
    private readonly HashSet<string> _answered = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTime> _handed = new(StringComparer.Ordinal);

    public LayoutStore(string path, Func<IReadOnlyDictionary<string, (int H, int V)[]>> names)
    {
        _path = path;
        _names = names;
        Load();
    }

    public sealed record Job(string Name, (int H, int V)[] Sizes);

    /// <summary>아직 이번 실행에서 안 잰 배치 이름(최대 8개). 30초 안에 준 것은 빼고 준다.</summary>
    public IReadOnlyList<Job> TakeJobs(DateTime? now = null)
    {
        var t = now ?? DateTime.UtcNow;
        IReadOnlyDictionary<string, (int H, int V)[]> names;
        try { names = _names(); } catch { return []; }
        lock (_lock)
        {
            var list = new List<Job>();
            foreach (var (name, sizes) in names.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                if (list.Count >= PerAsk) break;
                if (_answered.Contains(name) || !NameRx().IsMatch(name)) continue;
                if (_handed.TryGetValue(name, out var at) && t - at < Retry) continue;
                _handed[name] = t;
                list.Add(new Job(name, sizes));
            }
            return list;
        }
    }

    /// <summary>클라 답. grids가 null이면 실패(이번 실행에서는 다시 안 물음, 저장된 옛 값은 그대로).</summary>
    public (bool Ok, string? Why) Put(string? name, IReadOnlyList<GridPos>? grids)
    {
        if (string.IsNullOrEmpty(name) || !NameRx().IsMatch(name)) return (false, "name");
        if (grids is not null && (grids.Count == 0 || grids.Count > MaxGrids || grids.Any(g => !Ok(g.X) || !Ok(g.Y)))) return (false, "grids");
        // 게임 아이템이 쓰는 배치 이름만(클라 입구는 세션만 있으면 부를 수 있음 — 아무 이름이나 받으면 파일이 끝없이 커짐)
        IReadOnlyDictionary<string, (int H, int V)[]> names;
        try { names = _names(); } catch { return (false, "unknown"); }
        if (!names.ContainsKey(name)) return (false, "unknown");
        lock (_lock)
        {
            _answered.Add(name);
            _handed.Remove(name);
            if (grids is null) return (true, null);
            var clean = grids.Select(g => new GridPos(Math.Round(g.X, 2), Math.Round(g.Y, 2))).ToArray();
            if (_known.TryGetValue(name, out var old) && old.SequenceEqual(clean)) return (true, null);
            _known[name] = clean;
            Save();
            return (true, null);
        }

        static bool Ok(double v) => double.IsFinite(v) && v >= 0 && v <= MaxPos;
    }

    public GridPos[]? Get(string name)
    {
        lock (_lock) return _known.TryGetValue(name, out var g) ? g : null;
    }

    /// <summary>
    /// 아이템의 격자 배치: [{name, x, y}] (템플릿 격자 순서). 배치 이름이 없거나, 아직 안 쟀거나, 격자 수가 다르면 null(탭이 차례로 나열).
    /// </summary>
    public object? For(TplNode? node)
    {
        if (node?.Layout is not { } layout || node.Grids.Length == 0 || Get(layout) is not { } pos || pos.Length != node.Grids.Length) return null;
        return node.Grids.Select((g, i) => new { name = g.Name, x = pos[i].X, y = pos[i].Y }).ToArray();
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_path)) return;
            if (JsonNode.Parse(File.ReadAllText(_path)) is not JsonObject o || o["layouts"] is not JsonObject ls) return;
            foreach (var (name, v) in ls)
            {
                if (v is not JsonArray arr || !NameRx().IsMatch(name)) continue;
                var g = arr.OfType<JsonObject>().Select(p => new GridPos(Num(p["x"]), Num(p["y"]))).ToArray();
                if (g.Length == arr.Count && g.Length is > 0 and <= MaxGrids) _known[name] = g;
            }
        }
        catch { /* 깨진 파일: 비우고 클라가 다시 잼 */ }

        static double Num(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var d) ? d : -1;
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var o = new JsonObject
            {
                ["note"] = "AppleTree: 게임 화면 조끼 격자 배치(클라가 자동으로 채움) / rig grid layouts read from the game (filled automatically)",
                ["layouts"] = new JsonObject(_known.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k =>
                    KeyValuePair.Create(k.Key, (JsonNode?)new JsonArray(k.Value.Select(p => (JsonNode)new JsonObject { ["x"] = p.X, ["y"] = p.Y }).ToArray())))),
            };
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, o.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, _path, true);
        }
        catch { /* 저장 실패해도 이번 실행에서는 메모리 값으로 동작 */ }
    }
}
