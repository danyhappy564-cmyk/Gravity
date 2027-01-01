#if SPT5
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Comfort.Common;
using EFT;
using Gravity.Shared;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using P = Gravity.Client.AppleTree.WindowPaint;

namespace Gravity.Client.AppleTree
{
    /// <summary>
    /// F12에서 여는 AppleTree 창: 내 게임 장비 프리셋이나 이미 만든 세트를 골라 어느 봇이 입을지 체크하고 저장한다.
    /// 부착물·탄약·가방 속 물건 고치기는 웹에서 한다. 닫혀 있으면 아무 일도 하지 않고(그리기 끔), 레이드 중에는 뜨지 않는다.
    /// </summary>
    internal static class GameWindow
    {
        internal const float W = 1320, H = 872, ListW = 360, TitleH = 46, FootH = 60;
        private static readonly string[] Tiers = { "any", "0", "1", "2", "3", "4", "5", "6" };

        public static bool IsOpen { get; private set; }
        public static bool En;
        /// <summary>제목 줄에 보일 단축키 이름(정하지 않았으면 빈 글).</summary>
        public static string KeyName = "";
        /// <summary>확인용: 게임 언어 대신 이 언어로 보인다.</summary>
        internal static bool? Speak;
        internal static void SpeakEnglish(bool on) => Speak = on ? true : null;
        /// <summary>창 자리(0~1, 화면 크기 비율)·크게 보기·접은 묶음 — 설정 파일에 한 줄로 남긴다.</summary>
        public static Action<string>? SaveLook;

        private static readonly P _p = new P();
        private static Rect _win;
        private static Vector2 _at = new Vector2(-1, -1);
        private static bool _big, _moving;
        private static Vector2 _grab;
        private static float _listY, _rightY, _listH = 100, _rightH = 100;
        private static readonly HashSet<string> _shut = new HashSet<string>();
        private static string? _tip, _tipNext;

        private static StateDto? _state;
        private static Task<StateDto>? _stateTask;
        private static string _key = "", _after = "";
        private static string _how = "replace";           // 이미 세트로 만든 프리셋: replace = 그 세트의 장비만, new = 새 세트
        private static DetailDto? _detail, _other;         // _other = 장비만 바꿀 때 그 세트의 지금 값(가방 스위치)
        private static Task<DetailDto>? _detailTask, _otherTask;
        private static float _again; private static int _tries;
        private static readonly Dictionary<(string R, string T), List<PlacePart>> _edits = new Dictionary<(string, string), List<PlacePart>>();
        private static string? _bag, _cloth;
        private static Task<ReplyDto>? _sendTask; private static bool _turningOn;
        private static string _note = ""; private static bool _noteBad; private static float _noteUntil;
        private static string? _ask;                       // 저장 안 한 채 옮기려는 곳: 고를 key, "close" 또는 "reload"

        private static readonly Dictionary<string, Texture2D?> _pics = new Dictionary<string, Texture2D?>();
        private static readonly Dictionary<string, Task<byte[]?>> _loading = new Dictionary<string, Task<byte[]?>>();
        private static readonly Queue<string> _want = new Queue<string>();

        private static string L(string ko, string en) => En ? en : ko;
        private static string L(NameDto? n) => n == null ? "" : En ? n.En : n.Ko;
        private static float _worldAt;
        /// <summary>은신처도 게임 안에서는 "세계" 하나라서 이름으로 가려낸다(은신처에 다녀온 뒤 창이 안 열리는 일을 막음).</summary>
        public static bool InRaid
        {
            get
            {
                if (!Singleton<GameWorld>.Instantiated) return false;
                var w = Singleton<GameWorld>.Instance;
                if (w == null) return false;
                // 5.0은 은신처 세계도 종류가 레이드와 같다(ClientLocalGameWorld). 맵 이름으로 가르고, 이름이 늦게 정해질 수 있어 1초마다 다시 본다.
                var now = Time.realtimeSinceStartup;
                if (w.Pointer != _world || (!_hideout && now > _worldAt)) { _world = w.Pointer; _worldAt = now + 1f; _hideout = string.Equals(w.LocationId, "hideout", StringComparison.OrdinalIgnoreCase); }
                return !_hideout;
            }
        }
        private static IntPtr _world; private static bool _hideout;

        /* ---------- 열기·닫기 ---------- */

        public static void Look(string s)
        {
            try
            {
                var x = (s ?? "").Split('|');
                if (x.Length < 4) return;
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                _at = new Vector2(float.Parse(x[0], inv), float.Parse(x[1], inv)); _big = x[2] == "1";
                _shut.Clear(); foreach (var g in x[3].Split(',')) if (g.Length > 0) _shut.Add(g);
            }
            catch { _at = new Vector2(-1, -1); }
        }

        private static void Keep() => SaveLook?.Invoke(FormattableString.Invariant($"{_at.x:0.####}|{_at.y:0.####}|{(_big ? 1 : 0)}|{string.Join(",", _shut)}"));

        public static void Open()
        {
            if (IsOpen || InRaid) return;
            IsOpen = true; _ask = null; _note = "";
            if (!Dirty || _state == null) { _edits.Clear(); _bag = _cloth = null; Reload(); }
            else if (_detail == null) _detailTask = WindowLink.Detail(_key);   // 체크하던 것이 있으면 그대로 이어서
        }

        private static bool _used, _byKey;             // _used = 마지막으로 들은 AppleTree 켜짐, _byKey = 단축키로 열었음
        private static Task<StateDto>? _askUsed;

        /// <summary>단축키: 켜져 있으면 바로 숨기고, 꺼져 있으면 바로 연다. 저장하지 않은 체크는 버리지 않고 들고 있는다.
        /// AppleTree를 꺼 둔 사람에게는 열리지 않는다: 켜져 있다고 들은 적이 없으면 서버에 먼저 묻고, 열었더라도 그사이 꺼졌으면 바로 닫는다(F12의 여는 단추는 그대로).</summary>
        public static void Toggle()
        {
            if (IsOpen) { Hide(); return; }
            if (InRaid) return;
            if (_used) { Open(); _byKey = true; if (_stateTask == null) _askUsed = WindowLink.State(); }
            else _askUsed ??= WindowLink.State();
        }

        private static void Heard(StateDto s)
        {
            if (!s.Ok) return;
            _used = s.Used;
            if (!_used && _byKey) Hide();
        }

        private static void Hide() { IsOpen = _byKey = false; _moving = false; _ask = null; _tip = null; }

        /// <summary>숨긴 채 레이드에 들어가면 사진만 비운다(체크하던 것은 남긴다).</summary>
        private static void Free()
        {
            foreach (var t in _pics.Values) if (t != null) UnityEngine.Object.Destroy(t);
            _pics.Clear(); _loading.Clear(); _want.Clear(); _detail = null; _detailTask = null; _again = 0;
            _p.Forget();
        }

        public static void Close()
        {
            Hide(); Free();
            _edits.Clear(); _bag = _cloth = null;
            _state = null; _other = null; _stateTask = null; _otherTask = null; _sendTask = null;
        }

        /// <summary>사람이 닫기를 누른 때: 저장 안 한 것이 있으면 먼저 묻는다.</summary>
        public static void AskClose() { if (Dirty) _ask = "close"; else Close(); }

        private static void Reload() { _stateTask = WindowLink.State(); }

        private static void Select(string key, bool force = false)
        {
            if (key == _key && !force) return;
            if (Dirty && !force) { _ask = key; return; }
            _key = key; _how = "replace"; Fresh(); _rightY = 0;
        }

        /// <summary>고른 것의 자료를 다시 읽고 바꾸던 것을 버린다.</summary>
        private static void Fresh()
        {
            _edits.Clear(); _bag = _cloth = null; _ask = null; _detail = _other = null; _otherTask = null; _tries = 0;
            _detailTask = _key.Length > 0 ? WindowLink.Detail(_key) : null;
            if (Mine?.Set is { Length: > 0 } s) _otherTask = WindowLink.Detail("set:" + s);
        }

        /* ---------- 지금 고른 것 ---------- */

        private static MineDto? Mine => _key.StartsWith("build:", StringComparison.Ordinal) ? _state?.Mine.FirstOrDefault(m => "build:" + m.Id == _key) : null;
        private static SetDto? Chosen => _key.StartsWith("set:", StringComparison.Ordinal) ? _state?.Sets.FirstOrDefault(m => "set:" + m.Id == _key) : null;
        private static bool Replacing => Mine?.Set is { Length: > 0 } && _how == "replace";
        /// <summary>배치 칸에서 "이 세트"로 칠 id. 아직 세트가 아니면 "@"(서버가 저장할 때 진짜 id로 바꿈).</summary>
        private static string Me => Chosen?.Id ?? (Replacing ? Mine!.Set! : "@");
        private static bool Dirty => _edits.Count > 0 || _bag != null || _cloth != null;
        private static bool CanEdit => _state is { Ok: true } && _state.Block.Length == 0 && _sendTask == null;
        private static string BagNow => _bag ?? (Replacing ? _other?.Bag : _detail?.Bag) ?? "set";

        private static List<PlacePart> Cell(string role, string tier) =>
            _edits.TryGetValue((role, tier), out var e) ? e : Saved(role, tier);
        private static List<PlacePart> Saved(string role, string tier) =>
            _state != null && _state.Place.TryGetValue(role, out var by) && by.TryGetValue(tier, out var c) ? c : None;
        private static readonly List<PlacePart> None = new List<PlacePart>();

        private static void Put(string role, string tier, List<PlacePart> cell)
        {
            var old = Saved(role, tier);
            bool same = old.Count == cell.Count;
            for (int i = 0; same && i < cell.Count; i++) same = Math.Abs(PlaceShare.Of(old, cell[i].Id) - cell[i].P) < 0.05;
            if (same) _edits.Remove((role, tier)); else _edits[(role, tier)] = cell;
        }

        private static string TierName(string t) => t == "any" ? L("모든 티어", "All tiers") : "T" + (int.Parse(t) + 1);
        private static string SetName(string id) => id == "@" ? Mine?.Name ?? "" : _state?.Sets.FirstOrDefault(s => s.Id == id)?.Name ?? id;

        /// <summary>"USEC T4 · BEAR T4, T5가 입음".</summary>
        private static string Wearers(string id)
        {
            var l = new List<string>(); char last = 'a';
            foreach (var g in _state!.Groups)
                foreach (var b in g.Bots)
                {
                    var t = Tiers.Where(x => PlaceShare.Of(Saved(b.Id, x), id) >= 0).ToList();
                    if (t.Count == 0) continue;
                    l.Add((En ? b.En : b.Ko) + " " + string.Join(", ", t.Select(TierName))); last = t[t.Count - 1][0];
                }
            if (l.Count == 0) return L("아직 입는 봇 없음", "No bot wears it yet");
            var s = string.Join(" · ", l.Take(4)) + (l.Count > 4 ? L($" 외 {l.Count - 4}곳", $" +{l.Count - 4} more") : "");
            // T1 일·T3 삼·T6 육·T7 칠은 받침이 있어 "이", 나머지는 "가"
            return En ? "Worn by " + s : s + (l.Count > 4 || last is '0' or '2' or '5' or '6' ? "이 입음" : "가 입음");
        }

        /* ---------- 매 프레임: 받은 것 넣기 ---------- */

        public static void Tick()
        {
            if (_askUsed is { IsCompleted: true })
            {
                var s = _askUsed.Result; _askUsed = null; bool shut = !IsOpen;
                Heard(s);
                if (shut && s is { Ok: true, Used: true }) { Open(); _byKey = true; }
            }
            if (!IsOpen) { if (_pics.Count > 0 && InRaid) Free(); return; }
            if (InRaid) { Hide(); Free(); return; }
            var now = Time.realtimeSinceStartup;
            if (_stateTask is { IsCompleted: true })
            {
                _state = _stateTask.Result; _stateTask = null;
                Heard(_state); if (!IsOpen) return;
                if (!_state.Ok) Log.WarnOnce("atstate", "[AppleTree] 창이 서버 답을 못 읽음 / window could not read the server: " + (_state.Error ?? _state.Code));
                if (_state.Ok)
                {
                    if (_after.Length > 0) { _key = _after; _after = ""; }
                    bool known = Chosen != null || Mine != null;
                    if (!known)
                    {
                        if (_key.Length > 0 && Dirty) Say(L("고른 세트가 웹에서 지워졌습니다.", "The selected set was deleted on the web page."), true);
                        _key = _state.Sets.Count > 0 ? "set:" + _state.Sets[0].Id : _state.Mine.Count > 0 ? "build:" + _state.Mine[0].Id : "";
                    }
                    _how = "replace"; Fresh();
                }
            }
            if (_detailTask is { IsCompleted: true })
            {
                var d = _detailTask.Result; _detailTask = null;
                if (d.Ok && d.Key == _key)
                {
                    _detail = d;
                    foreach (var s in d.Slots) { Ask(s.Img); Ask(s.Set?.Img); Ask(s.Own?.Img); }
                    // 게임이 사진을 그리는 중이면 조금 뒤 다시 묻는다(주머니는 사진 대신 칸 모양을 그린다)
                    if (_tries < 25 && d.Slots.Any(s => s.K != "Pockets" && (s.Wait || s.Set?.Wait == true || s.Own?.Wait == true))) { _again = now + 1.5f; _tries++; } else _again = 0;
                }
                else if (!d.Ok && d.Code is "gone" or "nobuild") Reload();
                else if (!d.Ok) { _detail = d; _again = 0; }
            }
            if (_again > 0 && now > _again && _detailTask == null) { _again = 0; _detailTask = WindowLink.Detail(_key); }
            if (_otherTask is { IsCompleted: true }) { _other = _otherTask.Result; _otherTask = null; }
            if (_sendTask is { IsCompleted: true }) Sent(_sendTask.Result);
            Pictures();
            _tip = _tipNext;
        }

        private static void Ask(string? img)
        {
            if (string.IsNullOrEmpty(img) || _pics.ContainsKey(img!) || _loading.ContainsKey(img!)) return;
            _pics[img!] = null; _want.Enqueue(img!);
        }

        private static void Pictures()
        {
            while (_loading.Count < 4 && _want.Count > 0) { var i = _want.Dequeue(); _loading[i] = WindowLink.Image(i); }
            string? done = null;
            foreach (var x in _loading) if (x.Value.IsCompleted) { done = x.Key; break; }
            if (done == null) return;
            var data = _loading[done].Result; _loading.Remove(done);
            if (data == null || data.Length < 60) return;
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            if (ImageConversion.LoadImage(t, new Il2CppStructArray<byte>(data))) _pics[done] = t; else UnityEngine.Object.Destroy(t);
        }

        /* ---------- 저장 ---------- */

        private static void Say(string text, bool bad = false) { _note = text; _noteBad = bad; _noteUntil = Time.realtimeSinceStartup + (bad ? 14 : 7); }

        private static void Send()
        {
            if (!CanEdit || _detail is not { Ok: true }) return;
            var cloth = _cloth ?? (Mine != null && !Replacing && _detail.Slots.Any(s => s.Own != null) ? "own" : null);
            var b = new SaveDto { Rev = _state!.Rev, Key = _key, How = Mine == null ? "" : _how, Bag = _bag, Cloth = cloth == "keep" ? null : cloth };
            foreach (var e in _edits) b.Cells.Add(new CellDto { R = e.Key.R, T = e.Key.T, L = e.Value });
            _turningOn = false; _sendTask = WindowLink.Save(b);
        }

        private static void Sent(ReplyDto r)
        {
            _sendTask = null;
            if (r.Ok)
            {
                if (!_turningOn) { Say(L("저장했습니다. 다음 레이드부터 입습니다.", "Saved. Bots wear it from the next raid.")); if (!string.IsNullOrEmpty(r.Id)) _after = "set:" + r.Id; }
                else Say(L("AppleTree를 켰습니다.", "AppleTree is on."));
                _edits.Clear(); _bag = _cloth = null; Reload();
                return;
            }
            switch (r.Code)
            {
                case "changed":
                    Say(L("그사이 웹에서 설정이 바뀌어 저장하지 않았습니다. 바뀐 내용을 다시 읽었으니 한 번 더 체크해 주세요.", "Not saved: settings changed on the web page meanwhile. They are reloaded now, so please tick again."), true);
                    _edits.Clear(); _bag = _cloth = null; Reload(); break;
                case "gone": Say(L("이 세트는 웹에서 지워졌습니다.", "This set was deleted on the web page."), true); _edits.Clear(); _bag = _cloth = null; Reload(); break;
                case "nobuild": Say(L("게임에서 이 프리셋을 찾지 못했습니다.", "This preset no longer exists in the game."), true); _edits.Clear(); _bag = _cloth = null; Reload(); break;
                case "full": Say(L("세트를 더 만들 수 없습니다. 웹에서 안 쓰는 세트를 지워 주세요.", "No room for more sets. Delete unused ones on the web page."), true); break;
                case "locked": case "gear": case "login": case "off": Reload(); break;
                case "server": Say(L("서버와 연결하지 못해 저장하지 않았습니다.", "Not saved: could not reach the server."), true); break;
                default: Say(L("저장하지 못했습니다: ", "Could not save: ") + (r.Error ?? r.Code), true); break;
            }
        }

        /* ---------- 그리기 ---------- */

        /// <summary>창 자리(화면 좌표, 왼쪽 위 0,0). 클릭 막이가 같은 자리를 덮는다.</summary>
        public static Rect Area => _win;

        public static void Draw()
        {
            while (IsOpen && _acts.Count > 0 && Event.current.type == EventType.Repaint) { var a = _acts.Dequeue(); Pass((EventType.MouseDown, a)); Pass((EventType.MouseUp, a)); }
            Pass(null);
        }

        private static void Pass((EventType, Vector2)? act)
        {
            if (!IsOpen) return;
            float s = Mathf.Max(0.62f, Mathf.Min(Screen.width / 1696f, Screen.height / 934f));
            float w = Mathf.Round(W * s), h = Mathf.Round(H * s);
            float roomX = Mathf.Max(0, Screen.width - w), roomY = Mathf.Max(0, Screen.height - h);
            if (_at.x < 0) _at = new Vector2(.5f, .36f);
            _win = new Rect(Mathf.Round(roomX * Mathf.Clamp01(_at.x)), Mathf.Round(roomY * Mathf.Clamp01(_at.y)), w, h);
            GUI.depth = -900;
            _p.Start(s, _win, act);
            if (_p.Painting) _tipNext = null;
            _p.Fill(new Rect(_win.x - _p.U(5), _win.y - _p.U(3), w + _p.U(10), h + _p.U(11)), new Color(0, 0, 0, .35f));
            _p.Frame(_win, P.Bg, P.Line);
            Title(roomX, roomY);
            var body = new Rect(_win.x + 1, _win.y + _p.U(TitleH), w - 2, h - _p.U(TitleH) - 1);
            if (_state == null) Message(body, L("서버에서 읽는 중입니다…", "Reading from the server…"), null);
            else if (!_state.Ok) Message(body, L("서버의 Gravity와 연결하지 못했습니다. 서버의 Gravity 판이 이 게임과 같은지 확인해 주세요.", "Could not reach Gravity on the server. Check that the server runs the same Gravity version."), L("다시 읽기", "Try again"));
            else
            {
                var list = new Rect(body.x, body.y, _p.U(ListW), body.height);
                _p.Fill(list, P.Side); _p.Fill(new Rect(list.xMax, list.y, 1, list.height), P.Line);
                List(list);
                Right(new Rect(list.xMax + 1, body.y, body.xMax - list.xMax - 1, body.height));
            }
            if (_tip is { Length: > 0 } && _p.Painting) Tip(_tip);
            // 창 안을 누른 것이 뒤의 다른 화면 그리기로 넘어가지 않게
            if (_p.Ev is EventType.MouseDown or EventType.ScrollWheel && _win.Contains(_p.Mouse)) _p.Eat();
            _p.EndPress(); _p.EndDrag();
        }

        private static void Title(float roomX, float roomY)
        {
            var r = new Rect(_win.x + 1, _win.y + 1, _win.width - 2, _p.U(TitleH) - 1);
            _p.Fill(r, P.Title); _p.Fill(new Rect(r.x, r.yMax - 1, r.width, 1), P.Line);
            float x = r.x + _p.U(18);
            _p.Write(new Rect(x, r.y, _p.U(200), r.height), "AppleTree", 16, P.Text, bold: true);
            x += _p.Width("AppleTree", 16, true) + _p.U(12);
            _p.Write(new Rect(x, r.y, _p.U(500), r.height), L("내 장비를 봇에게 입히기", "Dress bots in my gear"), 16, P.H2);
            x += _p.Width(L("내 장비를 봇에게 입히기", "Dress bots in my gear"), 16) + _p.U(18);
            _p.Write(new Rect(x, r.y, _p.U(420), r.height), KeyName.Length > 0 ? L("켜고 끄기: " + KeyName, "Toggle: " + KeyName) : L("F12에서 켜고 끄는 단축키를 정할 수 있습니다", "Set a key for this window in F12"), 13, P.Dim);
            float bh = _p.U(28), by = r.y + (r.height - bh) / 2, right = r.xMax - _p.U(9);
            var c = new Rect(right - _p.U(58), by, _p.U(58), bh);
            if (_p.Button(c, L("닫기", "Close"), "close", P.Kind.Quiet)) { AskClose(); return; }
            var b = new Rect(c.x - _p.U(14) - _p.U(82), by, _p.U(82), bh); var a = new Rect(b.x - _p.U(82), by, _p.U(82), bh);
            if (_p.Button(a, L("작게 보기", "Compact"), "small", _big ? P.Kind.Quiet : P.Kind.On)) { _big = false; _rightY = 0; Keep(); }
            if (_p.Button(b, L("크게 보기", "Large"), "big", _big ? P.Kind.On : P.Kind.Quiet)) { _big = true; _rightY = 0; Keep(); }
            _p.Write(new Rect(a.x - _p.U(70), r.y, _p.U(60), r.height), L("보기", "View"), 13, P.Dim, TextAnchor.MiddleRight);
            // 제목 줄을 끌어 옮기기
            if (_p.Ev == EventType.MouseDown && Event.current.button == 0 && r.Contains(_p.Mouse)) { _moving = true; _grab = _p.Mouse - new Vector2(_win.x, _win.y); _p.Eat(); }
            else if (_moving && _p.Ev == EventType.MouseDrag)
            {
                _at = new Vector2(roomX > 0 ? Mathf.Clamp01((_p.Mouse.x - _grab.x) / roomX) : 0, roomY > 0 ? Mathf.Clamp01((_p.Mouse.y - _grab.y) / roomY) : 0);
                _p.Eat();
            }
            else if (_moving && Event.current.rawType == EventType.MouseUp) { _moving = false; Keep(); }
        }

        private static void Message(Rect r, string text, string? button)
        {
            var w = _p.U(620); var h = _p.Height(text, 15, w);
            _p.Write(new Rect(r.center.x - w / 2, r.center.y - h - _p.U(10), w, h), text, 15, P.Text, TextAnchor.UpperCenter, wrap: true);
            if (button != null && _p.Button(new Rect(r.center.x - _p.U(70), r.center.y + _p.U(12), _p.U(140), _p.U(36)), button, "retry")) { _state = null; Reload(); }
        }

        /* ---------- 왼쪽 목록 ---------- */

        private static void List(Rect v)
        {
            _p.Begin(v, _listH, ref _listY, "list");
            float x = v.x, w = v.width - (_listH > v.height ? _p.U(11) : 0), y = v.y - _listY, top = y;
            var st = _state!;
            Section(ref y, x, w, "sets", L("이미 만든 세트", "Sets"), st.Sets.Count, L("봇이 입을 수 있는 장비입니다.", "Gear that bots can wear."));
            if (!_shut.Contains("sets"))
            {
                foreach (var s in st.Sets) Row(ref y, x, w, "set:" + s.Id, s.Name, Wearers(s.Id), s.From);
                if (st.Sets.Count == 0) Nothing(ref y, x, w, L("아직 없습니다. 아래에서 내 프리셋을 고르고 저장하면 여기에 생깁니다.", "None yet. Pick one of your presets below and save it."));
            }
            Section(ref y, x, w, "mine", L("내 게임 프리셋", "My game presets"), st.Mine.Count, L("아직 세트가 아닙니다. 고른 뒤 봇에 체크하고 저장하면 위의 세트로 올라갑니다.", "Not sets yet. Pick one, tick bots and save to turn it into a set."));
            if (!_shut.Contains("mine"))
            {
                foreach (var m in st.Mine) Row(ref y, x, w, "build:" + m.Id, m.Name, m.Set is { Length: > 0 } ? L("세트로 만듦: ", "Made into: ") + SetName(m.Set!) : null, null);
                if (st.Mine.Count == 0) Nothing(ref y, x, w, L("게임의 캐릭터 화면에서 장비 프리셋을 저장하면 여기에 보입니다.", "Save an equipment preset on the character screen and it shows up here."));
            }
            _listH = y - top;
            _p.End();
        }

        private static void Section(ref float y, float x, float w, string id, string name, int n, string sub)
        {
            float pad = _p.U(16), iw = w - pad * 2, sh = _p.Height(sub, 13, iw), h = _p.U(40) + sh + _p.U(10);
            var r = new Rect(x, y, w, h);
            _p.Fill(r, P.Head); _p.Fill(new Rect(x, y, w, 1), P.Line); _p.Fill(new Rect(x, r.yMax - 1, w, 1), P.Line);
            _p.Write(new Rect(x + pad, y + _p.U(9), iw, _p.U(26)), name, _big ? 16.5f : 15, P.Text, bold: true);
            var b = new Rect(x + w - pad - _p.U(58), y + _p.U(9), _p.U(58), _p.U(24));
            Fold(b, id);
            _p.Write(new Rect(b.x - _p.U(80), b.y, _p.U(70), b.height), L(n + "개", n.ToString()), 13, P.Dim, TextAnchor.MiddleRight);
            _p.Write(new Rect(x + pad, y + _p.U(38), iw, sh + 2), sub, 13, P.Dim, TextAnchor.UpperLeft, wrap: true);
            y += h;
        }

        private static void Fold(Rect r, string id)
        {
            if (!_p.Button(r, _shut.Contains(id) ? L("펼치기", "Show") : L("접기", "Hide"), "fold:" + id, P.Kind.Quiet)) return;
            if (!_shut.Remove(id)) _shut.Add(id);
            Keep();
        }

        private static void Nothing(ref float y, float x, float w, string text)
        {
            float pad = _p.U(16), h = _p.Height(text, 13, w - pad * 2);
            _p.Write(new Rect(x + pad, y + _p.U(12), w - pad * 2, h + 2), text, 13, P.Dim, TextAnchor.UpperLeft, wrap: true);
            y += h + _p.U(24);
        }

        private static void Row(ref float y, float x, float w, string key, string name, string? sub, string? from)
        {
            float pad = _p.U(16), fs = _big ? 16.5f : 15;
            var tag = from == null ? L("프리셋", "Preset") : FromText(from);
            float tw = from == null ? _p.Width(tag, 13) : _p.Width(tag, 12.5f) + _p.U(18), nw = w - pad * 2 - tw - _p.U(10);
            float nh = Mathf.Min(_p.Height(name, fs, nw, true), _p.U(fs * 1.4f * 3)), gap = _p.U(_big ? 13 : 10);
            float h = gap + nh + (sub != null ? _p.U(22) : 0) + gap;
            var r = new Rect(x, y, w, h); bool on = key == _key;
            if (_p.Seen(r))
            {
                _p.Fill(r, on ? P.Pick : _p.Over(r) ? P.Hot : P.Side); _p.Fill(new Rect(x, r.yMax - 1, w, 1), P.Soft);
                Tipped(new Rect(x + pad, y + gap, nw, nh), _p.Fit(new Rect(x + pad, y + gap, nw, nh + 1), name, fs, P.Text, 3, true, TextAnchor.MiddleLeft), name);
                if (from == null) _p.Write(new Rect(x + w - pad - tw, y + gap, tw + 2, nh), tag, 13, P.Dim);
                else FromTag(x + w - pad, y + gap + nh / 2, from);
                if (sub != null) { var sr = new Rect(x + pad, r.yMax - gap - _p.U(20), w - pad * 2, _p.U(20)); Tipped(sr, _p.Fit(sr, sub, _big ? 14 : 13, on ? P.OnDim : P.Dim, 1, false, TextAnchor.MiddleLeft), sub); }
                if (_p.Click(r, "row:" + key)) Select(key);
            }
            y += h;
        }

        private static string FromText(string from) => from switch { "game" => L("게임에서 만듦", "Made in game"), "pack" => L("받은 세트", "Shared set"), "preview" => L("봇 미리보기", "Bot preview"), _ => L("웹에서 만듦", "Made on web") };
        private static float FromTag(float right, float mid, string from) =>
            from == "game" ? _p.Tag(right, mid, FromText(from), P.GoldBg, P.GoldLine, P.GoldText) : _p.Tag(right, mid, FromText(from), P.WebBg, P.WebLine, P.WebText);
        private static void Tipped(Rect r, bool cut, string text) { if (cut && _p.Painting && _p.Over(r)) _tipNext = text; }

        /* ---------- 오른쪽 ---------- */

        private static void Right(Rect r)
        {
            var foot = new Rect(r.x, r.yMax - _p.U(FootH), r.width, _p.U(FootH));
            var v = new Rect(r.x, r.y, r.width, r.height - foot.height);
            Notices(ref v);
            _p.Begin(v, _rightH, ref _rightY, "right");
            float x = v.x + _p.U(18), w = v.width - _p.U(18) - _p.U(28), y = v.y - _rightY, top = y;
            if (_key.Length == 0) Nothing(ref y, v.x, w, L("입힐 장비가 없습니다. 게임의 캐릭터 화면에서 장비 프리셋을 저장하거나 웹에서 세트를 만들어 주세요.", "Nothing to put on bots yet. Save an equipment preset in the game or make a set on the web page."));
            else if (_detail == null) Nothing(ref y, v.x, w, L("장비를 읽는 중입니다…", "Reading gear…"));
            else if (!_detail.Ok) Nothing(ref y, v.x, w, L("이 장비를 읽지 못했습니다.", "Could not read this gear."));
            else
            {
                Head(ref y, x, w);
                Cards(ref y, x, w);
                Switches(ref y, x, w);
                Places(ref y, x, w, v);
                Now(ref y, x, w);
                y += _p.U(18);
            }
            _rightH = y - top;
            _p.End();
            Foot(foot);
        }

        /// <summary>창을 못 쓰는 이유는 맨 위에 늘 보인다(스크롤 밖).</summary>
        private static void Notices(ref Rect v)
        {
            string? t = null; var b = _state!.Block;
            if (b == "locked") t = L("다른 모드가 봇 장비를 맡고 있어 AppleTree 세트를 입지 않습니다. 보기만 됩니다.", "Another mod is handling bot gear, so AppleTree sets are not worn. View only.");
            else if (b == "gear") t = L("Gravity의 장비 기능이 꺼져 있어 세트를 입지 않습니다. 웹의 '한눈에' 화면에서 켜 주세요.", "Gravity's gear feature is off, so sets are not worn. Turn it on from the Overview page on the web.");
            else if (b == "login") t = L("이 서버의 설정은 웹에서 관리자로 로그인해야 바꿀 수 있습니다. 여기서는 보기만 됩니다.", "Settings on this server need an admin login on the web page. View only here.");
            else if (b == "off") t = L("AppleTree가 꺼져 있어 모든 봇이 Gravity 장비를 입습니다.", "AppleTree is off, so every bot wears Gravity gear.");
            if (t == null) return;
            float h = _p.U(42); var r = new Rect(v.x, v.y, v.width, h);
            _p.Fill(r, P.WarnBg); _p.Fill(new Rect(r.x, r.yMax - 1, r.width, 1), P.WarnLine);
            float bw = b == "off" ? _p.U(86) : 0;
            _p.Fit(new Rect(r.x + _p.U(18), r.y, r.width - _p.U(40) - bw, h), t, 13.5f, P.Warn, 2, false, TextAnchor.MiddleLeft);
            if (b == "off" && _p.Button(new Rect(r.xMax - _p.U(16) - bw, r.y + _p.U(7), bw, _p.U(28)), L("켜기", "Turn on"), "on", P.Kind.Go, _sendTask == null)) { _turningOn = true; _sendTask = WindowLink.TurnOn(); }
            v.yMin += h;
        }

        private static void Head(ref float y, float x, float w)
        {
            float h = _p.U(_big ? 48 : 42), fs = _big ? 18 : 15;
            var name = Chosen?.Name ?? Mine?.Name ?? ""; var from = Chosen?.From;
            var tag = from != null ? FromText(from) : L("아직 세트가 아님", "Not a set yet"); float tw = _p.Width(tag, 12.5f) + _p.U(18);
            var t = L($"\"{name}\"에 든 장비", $"Gear in \"{name}\"");
            float nw = Mathf.Min(_p.Width(t, fs, true), w - tw - _p.U(12)); var r = new Rect(x, y, nw + 2, h);
            Tipped(r, _p.Fit(r, t, fs, P.Text, 1, true, TextAnchor.MiddleLeft), name);
            if (from != null) FromTag(x + nw + _p.U(12) + tw, y + h / 2, from);
            else _p.Tag(x + nw + _p.U(12) + tw, y + h / 2, tag, P.Title, P.BtnLine, P.Dim);
            y += h;
            if (Mine?.Set is { Length: > 0 } old)
            {
                float bh = _p.U(38); var b = new Rect(x, y, w, bh);
                _p.Frame(b, P.Panel, P.Line);
                float bw = _p.U(En ? 150 : 132);
                var c2 = new Rect(b.xMax - _p.U(8) - bw, b.y + _p.U(6), bw, bh - _p.U(12)); var c1 = new Rect(c2.x - _p.U(8) - bw, c2.y, bw, c2.height);
                _p.Fit(new Rect(b.x + _p.U(12), b.y, c1.x - b.x - _p.U(24), bh), L($"이 프리셋으로 만든 세트가 있습니다: {SetName(old)}", $"Already made into a set: {SetName(old)}"), 13.5f, P.Text, 2, false, TextAnchor.MiddleLeft);
                if (_p.Button(c1, L("그 세트의 장비만 바꾸기", "Update its gear"), "how1", _how == "replace" ? P.Kind.On : P.Kind.Quiet)) { _how = "replace"; _edits.Clear(); _bag = _cloth = null; }
                if (_p.Button(c2, L("새 세트로 만들기", "Make a new set"), "how2", _how == "new" ? P.Kind.On : P.Kind.Quiet)) { _how = "new"; _edits.Clear(); _bag = _cloth = null; }
                y += bh + _p.U(8);
            }
            foreach (var n in _detail!.Warn)
            {
                var s = L(n); float th = _p.Height(s, 13, w - _p.U(24)); var b = new Rect(x, y, w, th + _p.U(12));
                _p.Frame(b, P.WarnBg, P.WarnLine); _p.Write(new Rect(x + _p.U(12), y + _p.U(6), w - _p.U(24), th + 2), s, 13, P.Warn, TextAnchor.UpperLeft, wrap: true);
                y += b.height + _p.U(6);
            }
        }

        private static string ClothNow
        {
            get
            {
                if (_cloth != null) return _cloth;
                var c = _detail!.Slots.FirstOrDefault(s => s.K == "Body"); var f = _detail.Slots.FirstOrDefault(s => s.K == "Feet");
                if (Replacing) return "keep";
                if (Mine != null) return c?.Own != null || f?.Own != null ? "own" : "gravity";
                if (c?.Set == null && f?.Set == null) return "gravity";
                return c?.Set?.Id == c?.Own?.Id && f?.Set?.Id == f?.Own?.Id ? "own" : "keep";
            }
        }

        private static void Cards(ref float y, float x, float w)
        {
            var slots = _detail!.Slots.Where(s => s.K != "Belt" || _state!.Belts).ToList();
            int cols = _big ? 4 : 8, rows = (slots.Count + cols - 1) / cols;
            float pad = _p.U(_big ? 12 : 8), gap = _p.U(_big ? 10 : 7), cw = Mathf.Floor((w - pad * 2 - gap * (cols - 1)) / cols), ch = _p.U(_big ? 260 : 177);
            var box = new Rect(x, y, w, pad * 2 + rows * ch + (rows - 1) * gap);
            _p.Frame(box, P.Panel, P.Line);
            for (int i = 0; i < slots.Count; i++) Card(new Rect(x + pad + i % cols * (cw + gap), y + pad + i / cols * (ch + gap), cw, ch), slots[i]);
            y += box.height;
        }

        private static void Card(Rect r, SlotDto s)
        {
            if (!_p.Seen(r)) return;
            var name = L(s.Name); var img = s.Img; bool wait = s.Wait, empty = s.Mode is "empty" or "gravity"; var none = s.Mode == "empty" ? L("없음", "Empty") : L("Gravity 장비", "Gravity gear");
            if (s.Mode == "cloth")
            {
                var which = ClothNow; var c = which == "own" ? s.Own : which == "keep" ? s.Set : null;
                empty = c == null; none = which == "keep" && Replacing ? L("세트 옷 그대로", "Set's outfit") : L("Gravity 옷", "Gravity outfit");
                name = L(c?.Name); img = c?.Img; wait = c?.Wait == true;
            }
            float hh = _p.U(_big ? 33 : 26), ph = _p.U(_big ? 122 : 57), one = 1, fs = _big ? 15 : 12.5f;
            _p.Frame(r, P.Card, P.CardLine);
            _p.Fill(new Rect(r.x + 1, r.y + 1, r.width - 2, hh - 1), P.CardHead); _p.Fill(new Rect(r.x, r.y + hh, r.width, one), P.CardLine);
            _p.Fit(new Rect(r.x + _p.U(3), r.y, r.width - _p.U(6), hh), En ? s.En : s.Ko, fs, empty ? P.Dim : P.Text, 1, true);
            if (empty) { float m = _p.U(_big ? 10 : 7); _p.Empty(new Rect(r.x + m, r.y + hh + m, r.width - m * 2, r.height - hh - m * 2), none, fs, P.Dim); return; }
            var pic = new Rect(r.x + _p.U(5), r.y + hh + _p.U(4), r.width - _p.U(10), ph - _p.U(6));
            _p.Fill(new Rect(r.x, r.y + hh + ph, r.width, one), P.CardLine);
            if (s.K == "Pockets") Grids(pic, s.Grids);
            else if (img != null && _pics.TryGetValue(img, out var t) && t != null) _p.Image(pic, t);
            else _p.Fit(pic, wait || img != null ? L("사진 그리는 중", "Drawing…") : L("사진 없음", "No picture"), 12, P.Dim, 2);
            // 아래 칸: 이름 → (크게 보기) 탄약·부착물·든 것 → 방탄 등급
            var extra = new List<string>();
            if (s.K == "Pockets" && s.Grids is { Count: > 0 }) name = string.Join(" · ", s.Grids.GroupBy(g => g[0] + "×" + g[1]).Select(g => L($"{g.Key} 칸 {g.Count()}개", $"{g.Count()} × [{g.Key}]")));
            if (_big)
            {
                if (s.Ammo != null) extra.Add(L("탄약 ", "Ammo ") + L(s.Ammo));
                if (s.FreeParts) extra.Add(L("부착물은 Gravity가 고름", "Gravity picks attachments"));
                else if (s.Parts > 0) extra.Add(L($"부착물 {s.Parts}개", s.Parts == 1 ? "1 attachment" : s.Parts + " attachments"));
                if (s.Inside > 0) extra.Add(L($"안에 든 것 {s.Inside}개", s.Inside == 1 ? "1 item inside" : s.Inside + " items inside"));
                if (s.Alts > 0) extra.Add(L($"바꿔 입는 후보 {s.Alts}개", s.Alts == 1 ? "1 alternative" : s.Alts + " alternatives"));
            }
            float py = r.y + hh + ph + _p.U(4), bottom = r.yMax - _p.U(5), iw = r.width - _p.U(10);
            if (s.Ac > 0)
            {
                var tag = L($"방탄 {s.Ac}클래스", $"Class {s.Ac}"); float tw = Mathf.Min(_p.Width(tag, _big ? 13.5f : 12) + _p.U(14), iw), th = _p.U(_big ? 22 : 19);
                var tr = new Rect(r.center.x - tw / 2, bottom - th, tw, th);
                _p.Frame(tr, P.WebBg, P.WebLine); _p.Fit(tr, tag, _big ? 13.5f : 12, P.WebText, 1); bottom -= th + _p.U(3);
            }
            float lh = _p.U(_big ? 18 : 16), eh = 0;
            foreach (var e in extra) eh += lh * (_big && _p.Width(e, 13.5f) > iw ? 2 : 1);
            float free = bottom - py, nh = Mathf.Min(_p.Height(name, fs, iw), free - eh), ny = py + Mathf.Max(0, (free - eh - nh) / 2);
            var nr = new Rect(r.x + _p.U(5), ny, iw, nh + 1);
            Tipped(new Rect(nr.x, py, iw, free), _p.Fit(nr, name, fs, P.Text, _big ? 3 : 5), name);
            ny += nh;
            foreach (var e in extra)
            {
                float h = lh * (_big && _p.Width(e, 13.5f) > iw ? 2 : 1); var er = new Rect(r.x + _p.U(5), ny, iw, h);
                Tipped(er, _p.Fit(er, e, _big ? 13.5f : 12, P.Info, 2), e); ny += h;
            }
        }

        /// <summary>주머니: 사진 대신 칸 모양.</summary>
        private static void Grids(Rect r, List<int[]>? g)
        {
            if (g == null || g.Count == 0) { _p.Fit(r, L("칸 없음", "No cells"), 12, P.Dim, 1); return; }
            int wide = g.Sum(x => x[0]), tall = g.Max(x => x[1]); float gap = _p.U(4);
            float c = Mathf.Floor(Mathf.Min(_p.U(_big ? 30 : 21), Mathf.Min((r.width - gap * (g.Count - 1)) / wide, r.height / tall)));
            float x0 = r.center.x - (wide * c + gap * (g.Count - 1)) / 2;
            foreach (var x in g)
            {
                for (int i = 0; i < x[0]; i++) for (int j = 0; j < x[1]; j++) _p.Frame(new Rect(x0 + i * c, r.center.y - x[1] * c / 2 + j * c, c, c), P.Box, P.BoxLine, false);
                x0 += x[0] * c + gap;
            }
        }

        /// <summary>가방 물건·옷 고르기 줄.</summary>
        private static void Switches(ref float y, float x, float w)
        {
            float h = _p.U(_big ? 54 : 42), bh = _p.U(_big ? 32 : 26), fs = _big ? 15 : 13;
            _p.Frame(new Rect(x, y, w, h), P.Panel, P.Line, false);
            var bag = new List<(string, string)> { ("set", L("세트대로 넣기", "As in the set")), ("empty", L("비우고 나옴", "Empty")), ("gravity", L("Gravity 설정대로", "Gravity decides")) };
            var cl = new List<(string, string)>();
            var body = _detail!.Slots.FirstOrDefault(s => s.K == "Body"); var feet = _detail.Slots.FirstOrDefault(s => s.K == "Feet");
            bool own = body?.Own != null || feet?.Own != null, set = body?.Set != null || feet?.Set != null, same = body?.Set?.Id == body?.Own?.Id && feet?.Set?.Id == feet?.Own?.Id;
            if (Replacing || set && !same) cl.Add(("keep", L("세트 옷", "Set outfit")));
            if (own) cl.Add(("own", L("내 캐릭터 옷", "My outfit")));
            cl.Add(("gravity", L("Gravity 옷", "Gravity outfit")));
            float Need(List<(string, string)> l, string head) => _p.Width(head, fs, true) + _p.U(12) + l.Sum(o => _p.Width(o.Item2, fs, true) + _p.U(20)) + _p.U(7) * (l.Count - 1);
            string h1 = L("가방 물건", "Backpack items"), h2 = L("옷", "Outfit"); float a = Need(bag, h1), b = Need(cl, h2), space = Mathf.Max(_p.U(8), (w - a - b) / 3);
            float cx = x + space;
            var p1 = Choice(ref cx, y, h, bh, fs, h1, bag, BagNow, "bag:"); if (p1 != null) _bag = p1 == ((Replacing ? _other?.Bag : _detail.Bag) ?? "set") ? null : p1;
            cx = x + space * 2 + a;
            var now = ClothNow; var p2 = Choice(ref cx, y, h, bh, fs, h2, cl, now, "cloth:");
            if (p2 != null && p2 != now) { _cloth = null; if (ClothNow != p2) _cloth = p2; }
            y += h;
        }

        private static string? Choice(ref float cx, float y, float h, float bh, float fs, string head, List<(string Id, string Text)> l, string now, string id)
        {
            string? hit = null; float hw = _p.Width(head, fs, true);
            _p.Write(new Rect(cx, y, hw + 2, h), head, fs, P.Text, bold: true); cx += hw + _p.U(12);
            foreach (var o in l)
            {
                float bw = _p.Width(o.Text, fs, true) + _p.U(20);
                if (_p.Button(new Rect(cx, y + (h - bh) / 2, bw, bh), o.Text, id + o.Id, o.Id == now ? P.Kind.On : P.Kind.Quiet, CanEdit, fs)) hit = o.Id;
                cx += bw + _p.U(7);
            }
            return hit;
        }

        /* ---------- 입을 봇 표 ---------- */

        private static void Places(ref float y, float x, float w, Rect view)
        {
            float rh = _p.U(_big ? 42 : 31), fs = _big ? 16 : 14, c0 = _p.U(210), c1 = _p.U(104), ct = (w - c0 - c1) / 7;
            _p.Write(new Rect(x, y, w, _p.U(_big ? 52 : 44)), L("입을 봇에 체크", "Tick the bots that wear it"), _big ? 18 : 15, P.Text, bold: true);
            y += _p.U(_big ? 52 : 44);
            float top = y, rowsH = rh; foreach (var g in _state!.Groups) rowsH += rh * (1 + (Opened(g) ? g.Bots.Count : 0));
            float hy = Mathf.Max(top, Mathf.Min(view.y, top + rowsH - rh)); var hr = new Rect(x, hy, w, rh);
            // 붙어 있는 머리 줄 밑에 가려진 체크칸이 눌리지 않게 먼저 먹는다
            if (_p.Ev == EventType.MouseDown && hy > top && _p.Over(hr)) _p.Eat();
            y += rh;
            var others = false; var apart = new List<string>();
            foreach (var g in _state.Groups)
            {
                bool open = Opened(g); var gr = new Rect(x, y, w, rh);
                _p.Fill(gr, P.Group); _p.Fill(new Rect(x, gr.yMax - 1, w, 1), P.Line);
                var many = g.En is "PMC" or "BOSSES" or "GOONS" ? "명" : "종";
                _p.Write(new Rect(x + _p.U(14), y, _p.U(400), rh), open ? (En ? g.En : g.Ko) : L($"{g.Ko} {g.Bots.Count}{many}", $"{g.En} ({g.Bots.Count})"), fs, P.Text, bold: true);
                var fb = new Rect(gr.xMax - _p.U(14) - _p.U(58), y + (rh - _p.U(23)) / 2, _p.U(58), _p.U(23));
                if (_p.Button(fb, open ? L("접기", "Hide") : L("펼치기", "Show"), "g:" + g.En, P.Kind.Quiet)) { Flip(g); }
                y += rh;
                if (!open) continue;
                foreach (var b in g.Bots)
                {
                    var row = new Rect(x, y, w, rh);
                    if (_p.Seen(row))
                    {
                        _p.Fill(new Rect(x, row.yMax - 1, w, 1), P.Soft);
                        _p.Fit(new Rect(x + _p.U(6), y, c0 - _p.U(12), rh), En ? b.En : b.Ko, fs, P.Text, 1);
                        for (int i = 0; i < Tiers.Length; i++)
                        {
                            var cr = new Rect(i == 0 ? x + c0 : x + c0 + c1 + (i - 1) * ct, y, i == 0 ? c1 : ct, rh);
                            others |= Tick(cr, b, Tiers[i]);
                        }
                    }
                    if (PlaceShare.Of(Cell(b.Id, "any"), Me) >= 0)
                        foreach (var t in Tiers.Skip(1)) if (Cell(b.Id, t).Count > 0 && PlaceShare.Of(Cell(b.Id, t), Me) < 0) apart.Add((En ? b.En : b.Ko) + " " + TierName(t));
                    y += rh;
                }
            }
            _p.Fill(new Rect(x, top, 1, y - top), P.Line);
            float vy = top + rh;
            foreach (var g in _state.Groups)   // 펼친 묶음의 세로 줄
            {
                vy += rh;
                if (!Opened(g)) continue;
                for (int i = 0; i < Tiers.Length; i++) _p.Fill(new Rect(Mathf.Round(i == 0 ? x + c0 : x + c0 + c1 + (i - 1) * ct), vy, 1, g.Bots.Count * rh - 1), P.Soft);
                vy += g.Bots.Count * rh;
            }
            _p.Fill(new Rect(x + w - 1, top, 1, y - top), P.Line);
            // 머리 줄(스크롤해도 위에 남음)
            _p.Fill(hr, P.Head); _p.Fill(new Rect(x, hr.y, w, 1), P.Line); _p.Fill(new Rect(x, hr.yMax - 1, w, 1), P.Line); _p.Fill(new Rect(x, hr.y, 1, rh), P.Line); _p.Fill(new Rect(x + w - 1, hr.y, 1, rh), P.Line);
            _p.Write(new Rect(x, hr.y, c0, rh), L("봇", "Bot"), _big ? 15 : 13, P.Dim, TextAnchor.MiddleCenter);
            for (int i = 0; i < Tiers.Length; i++)
            {
                var cr = new Rect(i == 0 ? x + c0 : x + c0 + c1 + (i - 1) * ct, hr.y, i == 0 ? c1 : ct, rh);
                _p.Fill(new Rect(Mathf.Round(cr.x), hr.y, 1, rh), P.Line); _p.Write(cr, TierName(Tiers[i]), _big ? 15 : 13, P.Dim, TextAnchor.MiddleCenter);
            }
            y += _p.U(8);
            if (others) Line(ref y, x, w, L("주황 점: 다른 세트가 이미 들어 있는 칸입니다. 체크하면 몫을 나눠 갖습니다.", "Orange dot: another set is already there. Ticking it splits the share."), P.Dim, true);
            if (apart.Count > 0) Line(ref y, x, w, L($"따로 정한 티어에는 '모든 티어' 체크가 닿지 않습니다: {string.Join(", ", apart.Take(6))}", $"'All tiers' does not reach tiers that have their own sets: {string.Join(", ", apart.Take(6))}"), P.Warn, false);
            if (_state.Block.Length == 0 && _state.Groups.Any(g => Opened(g) && g.Bots.Any(b => !b.On)))
                Line(ref y, x, w, L("흐린 칸: 웹에서 Gravity 장비 적용을 끈 봇입니다. 티어가 없어 '모든 티어'만 고를 수 있습니다.", "Dimmed: bots with Gravity gear turned off on the web page. They have no tiers, so only 'All tiers' works."), P.Dim, false);
        }

        private static void Line(ref float y, float x, float w, string t, Color c, bool dot)
        {
            float h = _p.Height(t, 13, w - _p.U(16)); if (dot) _p.Fill(new Rect(x + _p.U(2), y + _p.U(7), _p.U(6), _p.U(6)), P.Warn);
            _p.Write(new Rect(x + (dot ? _p.U(14) : 0), y, w - _p.U(16), h + 2), t, 13, c, TextAnchor.UpperLeft, wrap: true); y += h + _p.U(4);
        }

        // PMC는 처음부터 펼쳐 두고 나머지는 접어 둔다: 저장하는 이름은 "처음과 다르게 둔 묶음"
        private static bool Opened(GroupDto g) => (g.En == "PMC") != _shut.Contains("g:" + g.En);
        private static void Flip(GroupDto g) { if (!_shut.Remove("g:" + g.En)) _shut.Add("g:" + g.En); Keep(); }

        /// <summary>체크칸 하나. 다른 세트가 든 칸이면 true.</summary>
        private static bool Tick(Rect r, BotDto b, string tier)
        {
            var cell = Cell(b.Id, tier); bool on = PlaceShare.Of(cell, Me) >= 0, can = CanEdit && _detail is { Ok: true } && (b.On || tier == "any" || on), other = cell.Any(c => c.Id != Me);
            float s = _p.U(_big ? 25 : 20); var q = new Rect(Mathf.Round(r.center.x - s / 2), Mathf.Round(r.center.y - s / 2), s, s);
            if (can && _p.Over(r)) _p.Fill(new Rect(r.x + 1, r.y, r.width - 1, r.height - 1), P.Hot);
            var bg = on ? P.Blue : P.Box; var ln = on ? P.BlueLine : P.BoxLine;
            if (!can) { bg = Color.Lerp(bg, P.Bg, .6f); ln = Color.Lerp(ln, P.Bg, .6f); }
            _p.Frame(q, bg, ln);
            if (on) _p.Check(q, can ? Color.white : P.Dim);
            if (other)
            {
                _p.Fill(new Rect(q.xMax + _p.U(6), q.center.y - _p.U(3), _p.U(6), _p.U(6)), P.Warn);
                if (_p.Painting && _p.Over(r)) _tipNext = string.Join("\n", cell.Where(c => c.Id != Me).Select(c => $"{SetName(c.Id)} {c.P:0.#}%"));
            }
            if (can && _p.Click(r, "c:" + b.Id + tier)) Put(b.Id, tier, on ? PlaceShare.Remove(cell, Me) : PlaceShare.Add(cell, Me));
            return other;
        }

        /* ---------- 지금 들어간 곳 ---------- */

        private static void Now(ref float y, float x, float w)
        {
            var l = new List<(BotDto B, string T, List<PlacePart> C)>();
            foreach (var g in _state!.Groups) foreach (var b in g.Bots) foreach (var t in Tiers) { var c = Cell(b.Id, t); if (PlaceShare.Of(c, Me) >= 0) l.Add((b, t, c)); }
            float hh = _p.U(_big ? 52 : 44), fs = _big ? 15 : 13;
            _p.Write(new Rect(x, y, w, hh), L("지금 들어간 곳", "Where it is now"), _big ? 18 : 15, P.Text, bold: true);
            float tx = x + _p.Width(L("지금 들어간 곳", "Where it is now"), _big ? 18 : 15, true) + _p.U(10);
            _p.Fit(new Rect(tx, y, x + w - tx - _p.U(68), hh), L("그 자리의 봇이 무엇을 얼마나 입는지입니다.", "What the bots in each spot wear, and how often."), 13, P.Dim, 1, false, TextAnchor.MiddleLeft);
            Fold(new Rect(x + w - _p.U(58), y + (hh - _p.U(24)) / 2, _p.U(58), _p.U(24)), "now");
            y += hh;
            if (_shut.Contains("now")) return;
            if (l.Count == 0) { var t = L("아직 없습니다. 위 표에서 입을 봇에 체크해 주세요.", "Nowhere yet. Tick bots in the table above."); _p.Frame(new Rect(x, y, w, _p.U(40)), P.Panel, P.Line); _p.Write(new Rect(x, y, w, _p.U(40)), t, 13, P.Dim, TextAnchor.MiddleCenter); y += _p.U(40); return; }
            float rh = _p.U(_big ? 58 : 38), bh = _p.U(_big ? 34 : 25), c0 = _p.U(En ? 178 : 150), cq = _p.U(150), cd = _p.U(_big ? 80 : 66), gap = _p.U(14), pad = _p.U(12);
            _p.Frame(new Rect(x, y, w, rh * l.Count), P.Panel, P.Line);
            foreach (var (b, t, c) in l)
            {
                float my = y + (rh - bh) / 2, cx = x + pad;
                if (l[0].B != b || l[0].T != t) _p.Fill(new Rect(x + 1, y, w - 2, 1), P.Soft);
                _p.Fit(new Rect(cx, y, c0, rh), (En ? b.En : b.Ko) + " " + TierName(t), fs + .5f, P.Text, 1, true, TextAnchor.MiddleLeft); cx += c0 + gap;
                var bar = new Rect(cx, my, w - pad * 2 - c0 - cq - cd - gap * 3, bh); double me = PlaceShare.Of(c, Me), rest = 100 - PlaceShare.Total(c); float px = bar.x;
                Part(ref px, bar, me, P.Blue, L("이 세트", "This set"), Color.white);
                foreach (var o in c) if (o.Id != Me) Part(ref px, bar, o.P, P.GoldLine, SetName(o.Id), Color.white);
                Part(ref px, bar, rest, P.Rest, L("Gravity 장비", "Gravity gear"), P.H2);
                cx = bar.xMax + gap;
                var q = new Rect(cx, my, cq, bh); float sw = _p.U(34); var id = b.Id + t;
                if (_p.Button(new Rect(q.x, my, sw, bh), "−", "-" + id, enabled: CanEdit && me > 0, size: 16)) Put(b.Id, t, PlaceShare.Set(c, Me, Math.Max(0, Step(me, -1))));
                _p.Write(new Rect(q.x + sw, my, cq - sw * 2, bh), me.ToString("0.#") + "%", fs + 1, P.Text, TextAnchor.MiddleCenter, true);
                if (_p.Button(new Rect(q.xMax - sw, my, sw, bh), "+", "+" + id, enabled: CanEdit && me < 100, size: 16)) Put(b.Id, t, PlaceShare.Set(c, Me, Math.Min(100, Step(me, 1))));
                if (_p.Button(new Rect(q.xMax + gap, my, cd, bh), L("빼기", "Remove"), "x" + id, P.Kind.Quiet, CanEdit)) Put(b.Id, t, PlaceShare.Remove(c, Me));
                y += rh;
            }
        }

        /// <summary>5% 눈금으로 옮긴다(33.3% → 35% 또는 30%).</summary>
        private static double Step(double p, int d) => d > 0 ? Math.Floor(p / 5 + 1.0001) * 5 : Math.Ceiling(p / 5 - 1.0001) * 5;

        private static void Part(ref float x, Rect bar, double p, Color c, string name, Color ink)
        {
            if (p <= 0) return;
            var r = new Rect(x, bar.y, Mathf.Min(bar.width * (float)p / 100, bar.xMax - x), bar.height); x += r.width;
            _p.Fill(r, c);
            var t = $"{name} {p:0.#}%"; float need = _p.Width(t, 12.5f) + _p.U(8);
            if (need <= r.width) _p.Write(r, t, 12.5f, ink, TextAnchor.MiddleCenter);
            else { var s = $"{p:0.#}%"; if (_p.Width(s, 12.5f) + _p.U(4) <= r.width) _p.Write(r, s, 12.5f, ink, TextAnchor.MiddleCenter); Tipped(r, true, t); }
        }

        /* ---------- 아래 줄 ---------- */

        private static void Foot(Rect r)
        {
            _p.Fill(r, P.Group); _p.Fill(new Rect(r.x, r.y, r.width, 1), P.Line);
            float bh = _p.U(38), by = r.y + (r.height - bh) / 2, pad = _p.U(18), right = r.xMax - pad;
            if (_ask != null)
            {
                var no = new Rect(right - _p.U(92), by, _p.U(92), bh); var drop = new Rect(no.x - _p.U(10) - _p.U(110), by, _p.U(110), bh);
                _p.Fit(new Rect(r.x + pad, r.y, drop.x - r.x - pad * 2, r.height), L("저장하지 않은 변경이 있습니다. 버리고 옮길까요?", "You have unsaved changes. Discard them?"), 14, P.Warn, 2, false, TextAnchor.MiddleLeft);
                if (_p.Button(no, L("취소", "Cancel"), "askno", P.Kind.Quiet)) _ask = null;
                else if (_p.Button(drop, L("버리기", "Discard"), "askyes", P.Kind.Go)) { var a = _ask; _edits.Clear(); _bag = _cloth = null; _ask = null; if (a == "close") Close(); else Select(a, true); }
                return;
            }
            bool ready = CanEdit && _detail is { Ok: true } && (Dirty || Mine != null);
            var save = new Rect(right - _p.U(112), by, _p.U(112), bh); var web = new Rect(save.x - _p.U(10) - _p.U(174), by, _p.U(174), bh);
            var text = L("저장하면 웹의 AppleTree에도 똑같이 보입니다. 다음 레이드부터 입습니다.\n부착물·탄약·가방 속 물건까지 보려면 웹 페이지에서 확인하세요.", "Saved sets also show in AppleTree on the web page, and are worn from the next raid.\nOpen the web page to see attachments, ammo and backpack items.");
            var color = P.Dim;
            if (_note.Length > 0 && Time.realtimeSinceStartup < _noteUntil) { text = _note; color = _noteBad ? P.Warn : P.Good; }
            else if (_sendTask != null) text = L("저장하는 중입니다…", "Saving…");
            else if (Dirty && CanEdit) { text = L("아직 저장하지 않은 변경이 있습니다.", "You have unsaved changes."); color = P.Info; }
            _p.Fit(new Rect(r.x + pad, r.y, web.x - r.x - pad * 2, r.height), text, 13, color, 3, false, TextAnchor.MiddleLeft);
            if (_p.Button(web, L("웹에서 자세히 보기", "Details on the web"), "web", P.Kind.Web, size: 14, bold: true)) OpenWeb();
            if (_p.Button(save, L("저장", "Save"), "save", P.Kind.Go, ready, 15)) Send();
        }

        private static void OpenWeb()
        {
            var id = Chosen?.Id ?? Mine?.Set;
            if (id == null) Say(L("아직 세트가 아니라 웹에는 없습니다. 먼저 저장해 주세요.", "Not a set yet, so the web page does not have it. Save it first."), true);
            Application.OpenURL(WindowLink.Host.TrimEnd('/') + "/gravity/" + (id == null ? "" : "?atset=" + Uri.EscapeDataString(id)) + "#appletree");
        }

        private static void Tip(string t)
        {
            float w = Mathf.Min(_p.U(360), t.Split('\n').Max(x => _p.Width(x, 13)) + 4), h = _p.Height(t, 13, w), px = _p.U(10), py = _p.U(7);
            var r = new Rect(Mathf.Min(_p.Mouse.x + _p.U(14), _win.xMax - w - px * 2 - 4), Mathf.Min(_p.Mouse.y + _p.U(18), _win.yMax - h - py * 2 - 4), w + px * 2, h + py * 2);
            _p.Frame(r, P.Title, P.BoxLine); _p.Write(new Rect(r.x + px, r.y + py, w, h + 2), t, 13, P.Text, TextAnchor.UpperLeft, wrap: true);
        }

        /* ---------- 확인용: 진짜 마우스 없이 같은 길로 눌러 보고 상태를 읽는다 ---------- */

        private static readonly Queue<Vector2> _acts = new Queue<Vector2>();
        /// <summary>창 왼쪽 위에서 잰 자리(1320×872 기준)를 누른다.</summary>
        internal static void Press(float x, float y) => _acts.Enqueue(new Vector2(_win.x + _p.U(x), _win.y + _p.U(y)));
        internal static void Scroll(float list, float right) { _listY = _p.U(list); _rightY = _p.U(right); }

        internal static string Status() => $"open={IsOpen}|key={_key}|block={_state?.Block}|ok={_state?.Ok}|err={_state?.Error ?? _detail?.Error}|sets={_state?.Sets.Count}|mine={_state?.Mine.Count}|detail={_detail?.Ok}|slots={_detail?.Slots.Count}|pics={_pics.Values.Count(t => t != null)}/{_pics.Count}|dirty={Dirty}|edits={_edits.Count}|note={_note}|big={_big}|win={_win}";
    }
}
#endif
