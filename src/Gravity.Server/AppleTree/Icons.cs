using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Gravity.AppleTree;

/// <summary>
/// 사진 해시: 아이템 트리의 겉모습(뿌리 tpl + 칸에 꽂힌 부품)만으로 정한다. 격자 안 물건·탄창 속 탄(location 있음)은 사진에 안 보이므로 뺀다.
/// id가 달라도 같은 겉모습이면 같은 해시 → 같은 사진을 다시 쓴다.
/// </summary>
public static partial class IconKeys
{
    [GeneratedRegex("^[0-9a-fA-F]{24}$")] private static partial Regex Tpl();
    private const int MaxItems = 400, MaxDepth = 32;

    /// <summary>보이는 아이템만 뿌리부터 순서대로(뿌리가 [0]). 형식이 틀리면 null.</summary>
    public static List<JsonObject>? Visible(JsonArray? items)
    {
        if (items is null || items.Count == 0 || items.Count > MaxItems) return null;
        var all = new List<JsonObject>();
        foreach (var n in items)
        {
            if (n is not JsonObject o || Str(o["_id"]) is not { Length: > 0 } || Str(o["_tpl"]) is not { } tpl || !Tpl().IsMatch(tpl)) return null;
            all.Add(o);
        }
        var ids = all.Select(o => Str(o["_id"])!).ToHashSet(StringComparer.Ordinal);
        if (ids.Count != all.Count) return null;
        var roots = all.Where(o => Str(o["parentId"]) is not { } p || !ids.Contains(p)).ToList();
        if (roots.Count != 1) return null;
        var kids = all.Where(o => !roots.Contains(o) && o["location"] is null)
            .GroupBy(o => Str(o["parentId"])!, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        var outList = new List<JsonObject>();
        void Walk(JsonObject o, int depth)
        {
            if (depth > MaxDepth) return;
            outList.Add(o);
            if (kids.TryGetValue(Str(o["_id"])!, out var ch))
                foreach (var c in ch.OrderBy(c => Str(c["slotId"]) ?? "", StringComparer.Ordinal).ThenBy(c => Str(c["_tpl"]), StringComparer.OrdinalIgnoreCase)) Walk(c, depth + 1);
        }
        Walk(roots[0], 0);
        return outList;
    }

    public static string? Canonical(JsonArray? items)
    {
        var vis = Visible(items);
        if (vis is null) return null;
        var byParent = vis.Skip(1).GroupBy(o => Str(o["parentId"])!, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        string Of(JsonObject o, int depth)
        {
            var s = Str(o["_tpl"])!.ToLowerInvariant();
            if (depth > MaxDepth || !byParent.TryGetValue(Str(o["_id"])!, out var ch)) return s;
            var parts = ch.Select(c => (Str(c["slotId"]) ?? "") + "=" + Of(c, depth + 1)).OrderBy(x => x, StringComparer.Ordinal);
            return s + "(" + string.Join(",", parts) + ")";
        }
        return Of(vis[0], 0);
    }

    public static string? Hash(JsonArray? items)
    {
        var c = Canonical(items);
        return c is null ? null : Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes(c)))[..16];
    }

    internal static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
}

/// <summary>클라가 그릴 것 하나: 해시, 게임 캐시를 건너뛸지, 새 24자리 id로 바꾼 겉모습 아이템(뿌리가 [0]).</summary>
public sealed record IconJob(string Hash, bool Force, JsonArray Items, string? Cloth = null);

/// <summary>사진 만들기 진행(페이지 진행 팝업). State: running | paused-raid | waiting-game | idle.</summary>
public sealed record IconProgress(int Total, int Done, int Failed, string State);

/// <summary>
/// 사진 저장소·할 일 목록. 시작 때는 아무것도 그리지 않고, 페이지가 요청(Want)한 것만 할 일에 넣는다.
/// 클라는 TakeJobs로 받아 그린 뒤 Put으로 올린다. 실패한 것은 '다시 만들기'(Redo) 전까지 다시 넣지 않는다.
/// </summary>
public sealed partial class IconStore
{
    public static IconStore? Current { get; set; }

    [GeneratedRegex("^[0-9a-f]{16}$")] private static partial Regex HashRx();
    [GeneratedRegex("^[0-9a-fA-F]{24}$")] private static partial Regex ClothRx();
    // MaxKey: 페이지 키 = 겉모습 글(부품마다 "자리=tpl"). 부품 16개 총도 512자를 넘으므로(12-14 인게임) 아이템 400개 트리까지 받는다
    private const int MaxPng = 2 * 1024 * 1024, MaxTrees = 200, MaxKey = 32768;
    private static readonly TimeSpan Retry = TimeSpan.FromSeconds(20), Seen = TimeSpan.FromSeconds(30);

    private sealed class Pending { public required List<JsonObject> Items; public string? Cloth; public bool Force; public DateTime? Taken; public bool Low; }

    private readonly string _dir, _settings, _failedFile;
    private readonly Func<DateTime> _now;
    /// <summary>tpl → 참이면 게임이 그리지 못하는 부품(내장 방탄 조각 등) — 할 일에 넣지 않는다.</summary>
    private readonly Func<string, bool> _hidden;
    private readonly object _lock = new();
    private readonly Dictionary<string, Pending> _queue = new(StringComparer.Ordinal);
    private readonly List<string> _order = [];
    private readonly Dictionary<string, string> _failed = new(StringComparer.Ordinal);
    private readonly HashSet<string> _force = new(StringComparer.Ordinal);
    private DateTime? _seen;
    private int _drawn;
    /// <summary>서버가 켜진 뒤 게임이 올려 저장한 사진 수(페이지 진행 표시).</summary>
    public int Drawn { get { lock (_lock) return _drawn; } }
    public int Queued { get { lock (_lock) return _queue.Count; } }
    private bool _photos = true;
    private string _format = "jpg";

    /// <summary>뿌리 tpl → 그 아이템의 게임 기본 조립품(기본 프리셋) 트리, 없으면 null — 조립 사진이 없을 때 대신 보일 사진.</summary>
    private readonly Func<string, JsonArray?> _preset;

    public IconStore(string dir, string settingsFile, Func<DateTime>? now = null, Func<string, bool>? hidden = null, Func<string, JsonArray?>? preset = null)
    {
        _dir = dir; _settings = settingsFile; _now = now ?? (() => DateTime.UtcNow);
        _hidden = hidden ?? (_ => false);
        _preset = preset ?? (_ => null);
        _failedFile = Path.Combine(Path.GetDirectoryName(settingsFile) ?? ".", "icon-failed.json");
        try
        {
            if (File.Exists(_failedFile) && JsonNode.Parse(File.ReadAllText(_failedFile)) is JsonObject fo)
                foreach (var (h, v) in fo)
                    if (HashRx().IsMatch(h) && IconKeys.Str(v) is { } why) _failed[h] = why;
        }
        catch { /* 실패 기록이 깨졌으면 비운 채로 */ }
        string? fmt = null;
        try
        {
            if (File.Exists(_settings) && JsonNode.Parse(File.ReadAllText(_settings)) is JsonObject o)
            {
                if (o["photos"] is JsonValue v && v.TryGetValue<bool>(out var b)) _photos = b;
                if (o["autoPrebuild"] is JsonValue av && av.TryGetValue<bool>(out var ab)) _autoPrebuild = ab;
                if (o["clearOnStart"] is JsonValue cv && cv.TryGetValue<bool>(out var cb)) _clearOnStart = cb;
                if (IconKeys.Str(o["format"]) is "jpg" or "png") fmt = IconKeys.Str(o["format"]);
            }
        }
        catch { /* 설정 파일이 깨졌으면 기본값(켜짐) */ }
        // 형식 값이 없으면: 옛 png 사진이 있으면 png(업데이트만으로 전부 다시 그리지 않게), 새 설치면 jpg
        _format = fmt ?? (Directory.Exists(_dir) && Directory.EnumerateFiles(_dir, "*.png").Any() ? "png" : "jpg");
        _prebuildFile = Path.Combine(Path.GetDirectoryName(settingsFile) ?? ".", "icon-prebuild.json");
        try
        {
            if (File.Exists(_prebuildFile) && JsonNode.Parse(File.ReadAllText(_prebuildFile)) is JsonArray pa)
                foreach (var n in pa) if (n is JsonObject po) AddPrebuild(po);
        }
        catch { /* 목록이 깨졌으면 빈 채로 — 페이지에서 다시 누르면 됨 */ }
        // 서버 켤 때 비우기(사진을 쌓아 두고 싶지 않은 사람용)
        if (_clearOnStart) { DeletePhotos(); _failed.Clear(); SaveFailed(); }
    }

    // ---------- 미리 만들기 목록·비우기·다시 만들기·진행 ----------
    private readonly string _prebuildFile;
    private readonly List<(string Hash, JsonObject Tree)> _pre = [];
    private readonly HashSet<string> _preSeen = new(StringComparer.Ordinal);
    private const int MaxPrebuild = 20000;
    private bool _autoPrebuild, _clearOnStart;
    private int _bDone, _bFailed;

    /// <summary>트리 하나 {k?, items} 또는 {cloth}의 해시와 내용.</summary>
    private static (string? Hash, JsonArray? Items, string? Cloth) KeyOf(JsonObject o)
    {
        var items = o["items"] as JsonArray;
        var cloth = IconKeys.Str(o["cloth"]) is { } c0 ? (ClothRx().IsMatch(c0) ? c0.ToLowerInvariant() : "") : null;
        var hash = cloth is null ? IconKeys.Hash(items)
            : cloth.Length == 0 ? null : Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes("cloth:" + cloth)))[..16];
        return (hash, items, cloth);
    }

    /// <summary>목록에 넣는다(같은 해시는 한 번). 넣었으면 해시.</summary>
    private string? AddPrebuild(JsonObject o)
    {
        if (_pre.Count >= MaxPrebuild) return null;
        var (hash, items, cloth) = KeyOf(o);
        if (hash is null || !_preSeen.Add(hash)) return null;
        var keep = cloth is null ? new JsonObject { ["items"] = items!.DeepClone() } : new JsonObject { ["cloth"] = cloth };
        _pre.Add((hash, keep));
        return hash;
    }

    private void SavePrebuild()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_prebuildFile)!);
            File.WriteAllText(_prebuildFile, new JsonArray(_pre.Select(p => (JsonNode)p.Tree.DeepClone()).ToArray()).ToJsonString());
        }
        catch { /* 쓰기 실패 — 메모리에는 남음 */ }
    }

    /// <summary>목록에서 사진이 없거나 지금 형식이 아닌 것을 낮은 순위로 넣는다. _lock 안에서. 넣은 수.</summary>
    private int QueuePrebuild(IEnumerable<(string Hash, JsonObject Tree)> list)
    {
        if (!_photos) return 0;
        var n = 0;
        foreach (var (hash, tree) in list)
        {
            if (_queue.ContainsKey(hash) || _failed.ContainsKey(hash)) continue;
            var (_, items, cloth) = KeyOf(tree);
            if (cloth is null && IsHidden(items)) continue;
            if (ExistingFile(hash) is { } f && f.EndsWith("." + _format, StringComparison.Ordinal)) continue;
            Enqueue(hash, items, cloth, low: true);
            n++;
        }
        return n;
    }

    /// <summary>미리 만들기: 페이지가 장비 전체를 200개씩 보낸다. reset이면 목록을 새로 시작. 새로 할 일에 넣은 수.</summary>
    public int Prebuild(JsonArray? trees, bool reset)
    {
        lock (_lock)
        {
            if (reset) { _pre.Clear(); _preSeen.Clear(); }
            var added = new List<(string, JsonObject)>();
            foreach (var t in (trees ?? []).Take(MaxTrees))
                if (t is JsonObject o && AddPrebuild(o) is { } h) added.Add(_pre[^1]);
            SavePrebuild();
            return QueuePrebuild(added);
        }
    }

    private int DeletePhotos()
    {
        var n = 0;
        foreach (var f in PhotoFiles().ToList())
            try { File.Delete(f); n++; } catch { /* 잠긴 파일 — 다음에 */ }
        return n;
    }

    /// <summary>모두 비우기: 사진·할 일·실패 기록을 지운다. photosOff면 사진 그리기도 끈다. 지운 파일 수.</summary>
    public int Clear(bool photosOff)
    {
        lock (_lock)
        {
            var n = DeletePhotos();
            _queue.Clear(); _order.Clear(); _force.Clear(); _failed.Clear();
            _bDone = _bFailed = 0;
            SaveFailed();
            if (photosOff) { _photos = false; SaveSetting("photos", false); }
            return n;
        }
    }

    /// <summary>지우고 다시 만들기: 게임이 연결돼 있을 때만(꺼진 채 지우면 사진이 비어 남음 — 12-14 사고).
    /// 사진을 지우고 미리 만들기 목록 전체를 낮은 순위로, 목록 밖 사진은 페이지가 물을 때 다시 그린다.</summary>
    public bool Rebuild()
    {
        lock (_lock)
        {
            if (!(_seen is { } s && _now() - s <= Seen)) return false;
            foreach (var f in PhotoFiles().ToList())
                if (Path.GetFileNameWithoutExtension(f) is { } h && HashRx().IsMatch(h)) _force.Add(h);
            DeletePhotos();
            _failed.Clear(); SaveFailed();
            foreach (var p in _queue.Values) { p.Force = true; p.Taken = null; }
            foreach (var (hash, _) in _pre) if (!_queue.ContainsKey(hash)) _force.Add(hash);
            QueuePrebuild(_pre);
            Wake();
            return true;
        }
    }

    /// <summary>게임이 다시 보이면 미리 만들기 목록에서 없는 것을 넣는다(기본 꺼짐).</summary>
    public bool AutoPrebuild
    {
        get { lock (_lock) return _autoPrebuild; }
        set { lock (_lock) { _autoPrebuild = value; SaveSetting("autoPrebuild", value); } }
    }

    /// <summary>서버를 켤 때마다 사진 폴더를 비운다(기본 꺼짐).</summary>
    public bool ClearOnStart
    {
        get { lock (_lock) return _clearOnStart; }
        set { lock (_lock) { _clearOnStart = value; SaveSetting("clearOnStart", value); } }
    }

    /// <summary>사진 폴더의 장수와 바이트.</summary>
    public (int Files, long Bytes) DiskUse()
    {
        lock (_lock)
        {
            int n = 0; long b = 0;
            foreach (var f in PhotoFiles()) { n++; try { b += new FileInfo(f).Length; } catch { } }
            return (n, b);
        }
    }

    /// <summary>할 일이 비었다가 새로 생긴 때부터 센 진행. State: running | paused-raid | waiting-game | idle.</summary>
    public IconProgress Progress()
    {
        lock (_lock)
        {
            var state = _queue.Count == 0 ? "idle"
                : _raid is { } r && _now() - r <= RaidHold ? "paused-raid"
                : !(_seen is { } s && _now() - s <= Seen) ? "waiting-game" : "running";
            return new IconProgress(_bDone + _bFailed + _queue.Count, _bDone, _bFailed, state);
        }
    }

    private DateTime? _raid;
    private static readonly TimeSpan RaidHold = TimeSpan.FromSeconds(60);

    /// <summary>게임이 레이드 중이라 그리지 않는다고 알림(10초마다). 진행은 "레이드 중", 연결은 살아 있음.</summary>
    public void NoteRaid()
    {
        lock (_lock) { _raid = _now(); _seen = _raid; }
    }

    // 할 일이 생기면 기다리던 게임 요청을 깨운다
    private TaskCompletionSource _wake = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private void Wake() { var w = _wake; _wake = new(TaskCreationOptions.RunContinuationsAsynchronously); w.TrySetResult(); }

    /// <summary>롱폴링: 할 일이 있으면 바로, 없으면 생기는 순간 또는 wait가 지나면 빈 목록.</summary>
    public async Task<IReadOnlyList<IconJob>> WaitJobsAsync(int max, TimeSpan wait, CancellationToken ct)
    {
        var end = DateTime.UtcNow + wait;
        while (true)
        {
            Task signal;
            lock (_lock) signal = _wake.Task;
            var jobs = TakeJobs(max);
            var left = end - DateTime.UtcNow;
            if (jobs.Count > 0 || left <= TimeSpan.Zero || ct.IsCancellationRequested) return jobs;
            try { await Task.WhenAny(signal, Task.Delay(left, ct)); }
            catch (OperationCanceledException) { return jobs; }
        }
    }

    /// <summary>사진 켜기·끄기(설정 파일에 남김).</summary>
    public bool Photos
    {
        get { lock (_lock) return _photos; }
        set
        {
            lock (_lock) { _photos = value; SaveSetting("photos", value); }
        }
    }

    /// <summary>클라가 30초 안에 할 일을 물었으면 연결된 것으로 본다.</summary>
    public bool ClientConnected { get { lock (_lock) return _seen is { } s && _now() - s <= Seen; } }

    private string PathOf(string hash, string ext) => Path.Combine(_dir, hash + "." + ext);
    private static string Other(string ext) => ext == "jpg" ? "png" : "jpg";
    /// <summary>사진 폴더의 사진 파일(png·jpg) 전부.</summary>
    private IEnumerable<string> PhotoFiles() => !Directory.Exists(_dir) ? [] : Directory.EnumerateFiles(_dir, "*.png").Concat(Directory.EnumerateFiles(_dir, "*.jpg"));

    /// <summary>있는 사진 파일(지금 형식 먼저, 없으면 다른 형식). 없으면 null.</summary>
    private string? ExistingFile(string hash)
    {
        var a = PathOf(hash, _format);
        if (File.Exists(a)) return a;
        var b = PathOf(hash, Other(_format));
        return File.Exists(b) ? b : null;
    }

    /// <summary>할 일에 넣는다. 이미 있으면 그대로(낮은 순위였는데 페이지가 기다리면 높은 순위로).
    /// low = 페이지가 기다리지 않는 일(형식 변환·기본 사진·미리 만들기).</summary>
    private void Enqueue(string hash, JsonArray? items, string? cloth, bool low)
    {
        if (_queue.TryGetValue(hash, out var have)) { if (!low) have.Low = false; return; }
        var vis = cloth is null ? IconKeys.Visible(items) : null;
        if (cloth is null && vis is null) return;
        if (_queue.Count == 0) _bDone = _bFailed = 0; // 새 묶음

        _queue[hash] = new Pending { Items = vis?.Select(x => (JsonObject)x.DeepClone()).ToList() ?? [], Cloth = cloth, Force = _force.Remove(hash), Low = low };
        _order.Add(hash);
        Wake();
    }

    /// <summary>뿌리 아이템이 게임이 그리지 못하는 부품인가.</summary>
    private bool IsHidden(JsonArray? items) =>
        IconKeys.Visible(items) is { Count: > 0 } v && IconKeys.Str(v[0]["_tpl"]) is { } tpl && _hidden(tpl.ToLowerInvariant());

    /// <summary>조립품(보이는 부품 2개 이상)의 기본 사진 항목. 기본 사진이 없으면 낮은 순위로 넣는다. _lock 안에서.</summary>
    private object? BaseEntry(JsonArray? items)
    {
        if (IconKeys.Visible(items) is not { Count: >= 2 } vis) return null;
        var root = new JsonArray(new JsonObject { ["_id"] = IconKeys.Str(vis[0]["_id"]), ["_tpl"] = IconKeys.Str(vis[0]["_tpl"]) });
        if (IconKeys.Hash(root) is not { } hash) return null;
        // 8차(12-15): 총은 뿌리만 그리면 몸통(리시버)만 보임 → 게임 기본 조립품이 있으면 그 사진. 아직 없으면 있던 뿌리 사진을 쓰며 기본 조립품을 낮은 순위로.
        string? pre = null;
        try { if (_preset(IconKeys.Str(vis[0]["_tpl"])!) is { } p && IconKeys.Visible(p) is { Count: >= 2 } && IconKeys.Hash(p) is { } ph) pre = ph; } catch { /* 프리셋을 못 읽으면 뿌리만 */ }
        if (pre != null)
        {
            if (ExistingFile(pre) is { } pf) return new { hash = pre, state = "ready", f = Path.GetFileName(pf) };
            var p = _preset(IconKeys.Str(vis[0]["_tpl"])!)!;
            var rootFile = ExistingFile(hash);
            if (_photos && !_failed.ContainsKey(pre)) Enqueue(pre, p, null, low: true);
            if (rootFile != null) return new { hash, state = "ready", f = Path.GetFileName(rootFile) };
            hash = pre;
            if (!_photos) return new { hash, state = "off" };
            return _failed.ContainsKey(hash) ? new { hash, state = "failed" } : new { hash, state = "queued" };
        }
        if (ExistingFile(hash) is { } f) return new { hash, state = "ready", f = Path.GetFileName(f) };
        if (_hidden(IconKeys.Str(vis[0]["_tpl"])!.ToLowerInvariant())) return new { hash, state = "none" };
        if (!_photos) return new { hash, state = "off" };
        if (_failed.ContainsKey(hash)) return new { hash, state = "failed" };
        Enqueue(hash, root, null, low: true);
        return new { hash, state = "queued" };
    }

    /// <summary>실패 기록을 config/icon-failed.json에 쓴다(서버를 다시 켜도 같은 사진을 또 기다리지 않게). _lock 안에서.</summary>
    private void SaveFailed()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_failedFile)!);
            var o = new JsonObject();
            foreach (var (h, why) in _failed) o[h] = why;
            File.WriteAllText(_failedFile, o.ToJsonString());
        }
        catch { /* 쓰기 실패 — 메모리에는 남음 */ }
    }

    /// <summary>사진 형식: "jpg"(가벼움, 바탕색 합성) 또는 "png"(원본). 설정 파일에 남김.</summary>
    public string Format
    {
        get { lock (_lock) return _format; }
        set
        {
            if (value is not ("jpg" or "png")) throw new ArgumentException("format must be jpg or png", nameof(value));
            lock (_lock)
            {
                var changed = _format != value;
                _format = value; SaveSetting("format", value);
                // 미리 만들기 목록이 있으면 새 형식으로 낮은 순위 변환(옛 사진은 새 그림이 올 때까지 그대로)
                if (changed) QueuePrebuild(_pre);
            }
        }
    }

    /// <summary>설정 파일(config/appletree.json)의 키 하나를 바꾼다(다른 키는 그대로). _lock 안에서 부른다.</summary>
    private void SaveSetting(string key, JsonNode? value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_settings)!);
        JsonObject o;
        try { o = File.Exists(_settings) && JsonNode.Parse(File.ReadAllText(_settings)) is JsonObject x ? x : []; } catch { o = []; }
        o[key] = value;
        File.WriteAllText(_settings, o.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>페이지 요청: trees = [{k, items}]. 키마다 {hash, state(ready|queued|failed|off|bad), v(파일 시각), why}.</summary>
    public object Want(JsonArray? trees)
    {
        var map = new Dictionary<string, object>(StringComparer.Ordinal);
        lock (_lock)
        {
            foreach (var t in (trees ?? []).Take(MaxTrees))
            {
                if (t is not JsonObject o || IconKeys.Str(o["k"]) is not { Length: > 0 and <= MaxKey } k) continue;
                var items = o["items"] as JsonArray;
                // 옷: {k, cloth:"24자리 id"} — 아이템 트리 대신 옷 id로 해시
                var cloth = IconKeys.Str(o["cloth"]) is { } c0 ? (ClothRx().IsMatch(c0) ? c0.ToLowerInvariant() : "") : null;
                var hash = cloth is null ? IconKeys.Hash(items)
                    : cloth.Length == 0 ? null : Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes("cloth:" + cloth)))[..16];
                if (hash is null) { map[k] = new { state = "bad" }; continue; }
                var bse = cloth is null ? BaseEntry(items) : null;
                if (ExistingFile(hash) is { } f)
                {
                    var v = new DateTimeOffset(File.GetLastWriteTimeUtc(f)).ToUnixTimeSeconds();
                    var fname = Path.GetFileName(f);
                    // 다시 그리기를 눌렀어도 옛 사진은 새 그림이 올 때까지 둔다(게임이 꺼져 있으면 그대로 보임)
                    var redo = _force.Contains(hash) || (_queue.TryGetValue(hash, out var q) && q.Force);
                    if (_photos && redo)
                    {
                        Enqueue(hash, items, cloth, low: false);
                        map[k] = new { hash, state = "ready", v, f = fname, redo = true, @base = bse };
                    }
                    else
                    {
                        // 형식을 바꿨으면 옛 형식 사진은 그대로 보이고, 게임이 켜져 있을 때 낮은 순위로 새 형식으로 다시 그린다
                        if (_photos && !fname.EndsWith("." + _format, StringComparison.Ordinal) && !_failed.ContainsKey(hash)) Enqueue(hash, items, cloth, low: true);
                        map[k] = new { hash, state = "ready", v, f = fname, @base = bse };
                    }
                    continue;
                }
                if (cloth is null && IsHidden(items)) { map[k] = new { hash, state = "none" }; continue; }
                if (!_photos) { map[k] = new { hash, state = "off", @base = bse }; continue; }
                if (_failed.TryGetValue(hash, out var why)) { map[k] = new { hash, state = "failed", why, @base = bse }; continue; }
                Enqueue(hash, items, cloth, low: false);
                map[k] = new { hash, state = "queued", @base = bse };
            }
            return new { ok = true, photos = _photos, client = _seen is { } s && _now() - s <= Seen, queue = _queue.Count, drawn = _drawn, map };
        }
    }

    /// <summary>클라: 그릴 것 최대 max개. 넘긴 것은 20초 동안 다시 주지 않는다(클라가 죽으면 다시 줌).</summary>
    public IReadOnlyList<IconJob> TakeJobs(int max)
    {
        var jobs = new List<IconJob>();
        lock (_lock)
        {
            var now = _now();
            var back = !(_seen is { } was && now - was <= Seen);
            _seen = now;
            if (!_photos) return jobs;
            // 게임이 (다시) 보임: 자동 미리 만들기가 켜져 있으면 목록에서 없는 것을 낮은 순위로
            if (back && _autoPrebuild) QueuePrebuild(_pre);
            // 페이지가 기다리는 일(높음) 먼저, 그다음 낮은 순위(기본 사진·형식 변환·미리 만들기)
            foreach (var hash in _order.Where(h => !_queue[h].Low).Concat(_order.Where(h => _queue[h].Low)).ToList())
            {
                if (jobs.Count >= max) break;
                var p = _queue[hash];
                if (p.Taken is { } t && now - t < Retry) continue;
                p.Taken = now;
                jobs.Add(p.Cloth is { } cl ? new IconJob(hash, p.Force, [], cl) : new IconJob(hash, p.Force, FreshIds(p.Items)));
            }
        }
        return jobs;
    }

    private static JsonArray FreshIds(List<JsonObject> items)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var o in items) map[IconKeys.Str(o["_id"])!] = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(12));
        var arr = new JsonArray();
        foreach (var o in items)
        {
            var n = new JsonObject { ["_id"] = map[IconKeys.Str(o["_id"])!], ["_tpl"] = IconKeys.Str(o["_tpl"]) };
            if (IconKeys.Str(o["parentId"]) is { } p && map.TryGetValue(p, out var np)) { n["parentId"] = np; n["slotId"] = IconKeys.Str(o["slotId"]) ?? ""; }
            arr.Add(n);
        }
        return arr;
    }

    /// <summary>클라가 올림: png(성공) 또는 error(실패 이유). 요청한 적 없는 해시·PNG가 아닌 것·너무 작거나 큰 그림은 거부.</summary>
    public (bool Ok, string? Why) Put(string? hash, byte[]? png, string? error)
    {
        if (hash is null || !HashRx().IsMatch(hash)) return (false, "hash");
        lock (_lock)
        {
            if (!_queue.ContainsKey(hash)) return (false, "unknown");
            if (png is null || error is not null)
            {
                _failed[hash] = string.IsNullOrWhiteSpace(error) ? "empty" : error.Length > 80 ? error[..80] : error;
                SaveFailed();
                _bFailed++;
                Drop(hash);
                return (true, null);
            }
            string ext;
            if (IsPng(png)) { if (!PngOk(png, out var why)) return (false, why); ext = "png"; }
            else if (IsJpeg(png)) { if (!JpegOk(png, out var why)) return (false, why); ext = "jpg"; }
            else return (false, "notimage");
            Directory.CreateDirectory(_dir);
            var dest = PathOf(hash, ext);
            var tmp = dest + ".tmp";
            File.WriteAllBytes(tmp, png);
            File.Move(tmp, dest, true);
            // 새 형식이 들어온 뒤에만 옛 형식 한 장을 지운다
            try { File.Delete(PathOf(hash, Other(ext))); } catch { /* 없거나 잠김 — 다음 Put에서 다시 */ }
            _drawn++;
            _bDone++;
            if (_failed.Remove(hash)) SaveFailed();
            Drop(hash);
            return (true, null);
        }
    }

    private void Drop(string hash) { _queue.Remove(hash); _order.Remove(hash); }

    private static bool IsPng(byte[] b) => b.Length >= 8 && b.AsSpan(0, 8).SequenceEqual((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
    private static bool IsJpeg(byte[] b) => b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF;

    /// <summary>JPEG: 머리(FF D8 FF)·끝(FF D9)·크기만 본다(픽셀 크기는 게임이 PNG와 같은 그림에서 만듦).</summary>
    private static bool JpegOk(byte[] b, out string? why)
    {
        why = null;
        if (b.Length > MaxPng) { why = "big"; return false; }
        if (b.Length < 100 || b[^2] != 0xFF || b[^1] != 0xD9) { why = "notjpeg"; return false; }
        return true;
    }

    private static bool PngOk(byte[] b, out string? why)
    {
        why = null;
        if (b.Length > MaxPng) { why = "big"; return false; }
        ReadOnlySpan<byte> sig = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        if (b.Length < 33 || !b.AsSpan(0, 8).SequenceEqual(sig) || Encoding.ASCII.GetString(b, 12, 4) != "IHDR") { why = "notpng"; return false; }
        int w = b[16] << 24 | b[17] << 16 | b[18] << 8 | b[19], h = b[20] << 24 | b[21] << 16 | b[22] << 8 | b[23];
        if (w < 8 || h < 8 || w > 4096 || h > 4096) { why = "size"; return false; }
        return true;
    }

    /// <summary>다시 만들기: hash 하나, null이면 전부. 실패 표시를 지우고 다음에 그릴 때 게임 캐시를 건너뛴다.
    /// 옛 사진은 지우지 않는다 — 새 그림이 Put으로 오면 덮어쓴다(12-14: 게임이 꺼진 채 눌러 854장이 사라진 사고).</summary>
    public void Redo(string? hash)
    {
        lock (_lock)
        {
            var targets = new List<string>();
            if (hash is null)
            {
                if (Directory.Exists(_dir)) targets.AddRange(PhotoFiles().Select(f => Path.GetFileNameWithoutExtension(f)!).Where(h => HashRx().IsMatch(h)));
                targets.AddRange(_failed.Keys);
            }
            else if (HashRx().IsMatch(hash)) targets.Add(hash);
            foreach (var h in targets.Distinct())
            {
                _failed.Remove(h);
                _force.Add(h);
                if (_queue.TryGetValue(h, out var p)) { p.Force = true; p.Taken = null; _force.Remove(h); }
            }
            SaveFailed();
            Wake();
        }
    }
}
