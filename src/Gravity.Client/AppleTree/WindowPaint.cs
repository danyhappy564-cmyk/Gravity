#if SPT5
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gravity.Client.AppleTree
{
    /// <summary>
    /// 게임 안 창을 그리는 붓: 색 상자(둥근 모서리)·글·단추·스크롤. 좌표는 모두 화면 좌표(왼쪽 위 0,0)이고 크기는 S배로 키운다.
    /// 누르기도 여기서 처리한다(누른 자리에서 떼어야 눌린 것). 매 프레임 새로 만드는 물체가 없도록 글꼴·상자는 처음 한 번만 만든다.
    /// </summary>
    internal sealed class WindowPaint
    {
        public static readonly Color Bg = H(0x17191d), Side = H(0x131518), Head = H(0x20242a), Title = H(0x22262c), Line = H(0x3c424c), Soft = H(0x2b3038), Panel = H(0x111316),
            Card = H(0x1b1d21), CardHead = H(0x25282d), CardLine = H(0x4a515d), Text = H(0xe4e7ec), Dim = H(0xa3abb7), Pick = H(0x24405f), Blue = H(0x3f7fd0), BlueLine = H(0x6ea8ff),
            Go = H(0x2f63a8), Btn = H(0x2b3038), BtnLine = H(0x474e5a), BtnHot = H(0x3a414c), GoldText = H(0xffd98a), GoldLine = H(0x8d6c28), GoldBg = H(0x2c2411),
            WebText = H(0xa9d3ff), WebLine = H(0x3f6d9f), WebBg = H(0x132439), Group = H(0x1b1e23), Box = H(0x101215), BoxLine = H(0x5d6573), Rest = H(0x333943), Hot = H(0x1f242b),
            Warn = H(0xffb86b), WarnBg = H(0x33240f), WarnLine = H(0x8a5a1e), Bad = H(0xff9a94), Good = H(0x9fdcb4), Track = H(0x1d2026), Thumb = H(0x5a6474),
            H2 = H(0xc3cad4), OnDim = H(0xd3e2f5), Info = H(0xf0c98a);

        private static Color H(int rgb) => new Color((rgb >> 16 & 255) / 255f, (rgb >> 8 & 255) / 255f, (rgb & 255) / 255f, 1f);

        /// <summary>화면 배율.</summary>
        public float S { get; private set; } = 1f;
        public Vector2 Mouse;
        /// <summary>창 위에 떠서 아래 단추를 막는 것(풍선 글 등) 없이, 지금 그리는 구역(스크롤 안)만 눌리게 하는 테두리.</summary>
        private Rect _clip;
        private Vector2 _org;
        private readonly Stack<(Rect Clip, Vector2 Org)> _stack = new Stack<(Rect, Vector2)>();
        private readonly Dictionary<(int, int, bool), GUIStyle> _boxes = new Dictionary<(int, int, bool), GUIStyle>();
        private readonly Dictionary<(int, bool, TextAnchor, bool), GUIStyle> _texts = new Dictionary<(int, bool, TextAnchor, bool), GUIStyle>();
        private readonly Dictionary<(string, int, int, int, int), (int Size, string Text, bool Cut)> _fits = new Dictionary<(string, int, int, int, int), (int, string, bool)>();
        private readonly Dictionary<(string, int, bool, int), string> _breaks = new Dictionary<(string, int, bool, int), string>();
        private readonly Dictionary<(string, int, bool, int), float> _heights = new Dictionary<(string, int, bool, int), float>();
        private readonly GUIContent _c = new GUIContent();
        private readonly Dictionary<(int, int), Texture2D> _empty = new Dictionary<(int, int), Texture2D>();
        private readonly List<UnityEngine.Object> _made = new List<UnityEngine.Object>();
        private GUIStyle? _none;
        private Font? _font;
        private bool _fontTried;
        private string? _press;
        private Vector2 _pressAt;

        public EventType Ev;
        public bool Painting => Ev == EventType.Repaint;

        private bool _acted;   // 마우스 대신 자리로 누르는 확인용 차례(진짜 이벤트를 먹지 않음)

        public void Start(float scale, Rect window, (EventType Ev, Vector2 At)? act = null)
        {
            if (Math.Abs(scale - S) > 0.001f) Forget();
            S = scale;
            var e = Event.current; Ev = act?.Ev ?? e.type; Mouse = act?.At ?? e.mousePosition; _acted = act != null;
            _clip = window; _org = Vector2.zero; _stack.Clear();
        }

        /// <summary>만들어 둔 그림을 버린다(배율이 바뀌거나 창을 닫을 때).</summary>
        public void Forget()
        {
            foreach (var o in _made) if (o != null) UnityEngine.Object.Destroy(o);
            _made.Clear(); _boxes.Clear(); _texts.Clear(); _fits.Clear(); _heights.Clear(); _breaks.Clear(); _empty.Clear();
        }

        public float U(float v) => Mathf.Round(v * S);
        private Rect Local(Rect r) => new Rect(r.x - _org.x, r.y - _org.y, r.width, r.height);
        public bool Seen(Rect r) => r.yMax > _clip.y && r.y < _clip.yMax;
        public bool Over(Rect r) => r.Contains(Mouse) && _clip.Contains(Mouse);

        /* ---------- 상자·글·그림 ---------- */

        private static int Rgb(Color c) => ((int)(c.r * 255) << 16) | ((int)(c.g * 255) << 8) | (int)(c.b * 255);

        public void Fill(Rect r, Color c)
        {
            if (!Painting || !Seen(r)) return;
            var old = GUI.color; GUI.color = c;
            GUI.DrawTexture(Local(r), Texture2D.whiteTexture);
            GUI.color = old;
        }

        public void Frame(Rect r, Color fill, Color line, bool round = true)
        {
            if (!Painting || !Seen(r)) return;
            if (!round)
            {
                float t = Math.Max(1, Mathf.RoundToInt(S));
                Fill(r, line); Fill(new Rect(r.x + t, r.y + t, r.width - t * 2, r.height - t * 2), fill);
                return;
            }
            var key = (Rgb(fill), Rgb(line), round);
            if (!_boxes.TryGetValue(key, out var st) || st == null) _boxes[key] = st = MakeBox(fill, line, round);
            st.Draw(Local(r), false, false, false, false);
        }

        private GUIStyle MakeBox(Color fill, Color line, bool round)
        {
            int w = Math.Max(1, Mathf.RoundToInt(S)), rad = round ? Mathf.RoundToInt(4 * S) : 0, n = 2 * (rad + w) + 2;
            var t = New(n, n);
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    // 모서리는 원까지의 거리로 부드럽게
                    float cx = Mathf.Clamp(x + .5f, rad, n - rad), cy = Mathf.Clamp(y + .5f, rad, n - rad);
                    float d = rad == 0 ? Math.Max(Math.Max(w - x - .5f, x + .5f - (n - w)), Math.Max(w - y - .5f, y + .5f - (n - w))) + 0f
                        : Mathf.Sqrt((x + .5f - cx) * (x + .5f - cx) + (y + .5f - cy) * (y + .5f - cy)) - (rad - w);
                    bool edge = x < w || y < w || x >= n - w || y >= n - w;
                    float a = rad == 0 ? 1f : Mathf.Clamp01(rad - (d + rad - w) + .5f);
                    float k = rad == 0 ? (edge ? 1f : 0f) : Math.Max(Mathf.Clamp01(d + .5f), 0f);
                    var c = Color.Lerp(fill, line, k); c.a = a;
                    t.SetPixel(x, y, c);
                }
            t.Apply(false, false);
            var st = new GUIStyle();
            st.normal.background = t;
            int b = rad + w; st.border = new RectOffset(b, b, b, b);
            return st;
        }

        private Texture2D New(int w, int h)
        {
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            _made.Add(t);
            return t;
        }

        /// <summary>빈 칸: 점선 테두리 + 옅은 빗금 + 글.</summary>
        public void Empty(Rect r, string text, float size, Color color)
        {
            if (!Painting || !Seen(r)) return;
            int w = (int)r.width, h = (int)r.height;
            if (w < 8 || h < 8) return;
            if (!_empty.TryGetValue((w, h), out var t) || t == null)
            {
                t = New(w, h);
                int dash = Math.Max(3, Mathf.RoundToInt(4 * S)), step = Math.Max(6, Mathf.RoundToInt(9 * S)), line = Math.Max(1, Mathf.RoundToInt(S));
                Color a = new Color(1, 1, 1, .015f), b = new Color(1, 1, 1, .05f), e = CardLine;
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        bool ex = x < line || x >= w - line, ey = y < line || y >= h - line;
                        t.SetPixel(x, y, ex && y / dash % 2 == 0 || ey && x / dash % 2 == 0 ? e : (x + y) / step % 2 == 0 ? a : b);
                    }
                t.Apply(false, false);
                _empty[(w, h)] = t;
            }
            GUI.DrawTexture(Local(r), t);
            Fit(new Rect(r.x + U(4), r.y + U(4), r.width - U(8), r.height - U(8)), text, size, color, 4, true);
        }

        public void Image(Rect r, Texture t)
        {
            if (Painting && Seen(r)) GUI.DrawTexture(Local(r), t, ScaleMode.ScaleToFit, true);
        }

        /// <summary>체크 표시(글꼴에 없을 수 있어 그림으로 그린다).</summary>
        public void Check(Rect r, Color color)
        {
            if (!Painting || !Seen(r)) return;
            int n = (int)r.width;
            if (n < 6) return;
            if (!_empty.TryGetValue((-n, 0), out var t) || t == null)
            {
                t = New(n, n);
                float a = Math.Max(1f, n * .065f);
                float Far(float px, float py, float x1, float y1, float x2, float y2)
                {
                    float dx = x2 - x1, dy = y2 - y1, k = Mathf.Clamp01(((px - x1) * dx + (py - y1) * dy) / (dx * dx + dy * dy));
                    return Mathf.Sqrt((px - x1 - k * dx) * (px - x1 - k * dx) + (py - y1 - k * dy) * (py - y1 - k * dy));
                }
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        float d = Math.Min(Far(x + .5f, y + .5f, n * .27f, n * .50f, n * .43f, n * .33f), Far(x + .5f, y + .5f, n * .43f, n * .33f, n * .74f, n * .68f));
                        t.SetPixel(x, y, new Color(1, 1, 1, Mathf.Clamp01(a - d + .5f)));
                    }
                t.Apply(false, false);
                _empty[(-n, 0)] = t;
            }
            var old = GUI.color; GUI.color = color;
            GUI.DrawTexture(Local(r), t);
            GUI.color = old;
        }

        private GUIStyle Style(int px, bool bold, TextAnchor at, bool wrap)
        {
            var key = (px, bold, at, wrap);
            if (_texts.TryGetValue(key, out var st) && st != null) return st;
            if (!_fontTried)
            {
                _fontTried = true;
                try { _font = Font.CreateDynamicFontFromOSFont("Malgun Gothic", 16); if (_font != null) _font.hideFlags = HideFlags.HideAndDontSave; }
                catch (Exception ex) { Log.InfoOnce("atfont", "[AppleTree] 글꼴을 못 불러 게임 기본 글꼴로 그립니다 / using the default font: " + ex.Message); }
            }
            st = new GUIStyle { fontSize = px, fontStyle = bold ? FontStyle.Bold : FontStyle.Normal, alignment = at, wordWrap = wrap, richText = false, clipping = TextClipping.Clip };
            st.font = _font != null ? _font : GUI.skin.font;
            _texts[key] = st;
            return st;
        }

        public void Write(Rect r, string text, float size, Color color, TextAnchor at = TextAnchor.MiddleLeft, bool bold = false, bool wrap = false) =>
            WritePx(r, text, Math.Max(8, Mathf.RoundToInt(size * S)), color, at, bold, wrap);

        private void WritePx(Rect r, string text, int px, Color color, TextAnchor at, bool bold, bool wrap)
        {
            if (!Painting || !Seen(r) || string.IsNullOrEmpty(text)) return;
            var st = Style(px, bold, at, wrap);
            st.normal.textColor = color;
            GUI.Label(Local(r), wrap ? Break(text, px, bold, r.width) : text, st);
        }

        /// <summary>
        /// 줄은 낱말 사이에서만 바꾼다. 게임 그리기는 한글을 글자 가운데서 끊고("헤/드셋") 다음 줄 앞에 빈칸을 남긴다.
        /// 낱말 하나가 상자보다 넓을 때만 글자 가운데서 끊기게 둔다.
        /// </summary>
        private string Break(string text, int px, bool bold, float width)
        {
            var key = (text, px, bold, (int)width);
            if (_breaks.TryGetValue(key, out var done)) return done;
            var st = Style(px, bold, TextAnchor.UpperLeft, false);
            float Of(string x) { _c.text = x; return st.CalcSize(_c).x; }
            var o = new System.Text.StringBuilder(text.Length + 8);
            foreach (var para in text.Split('\n'))
            {
                if (o.Length > 0) o.Append('\n');
                var line = "";
                foreach (var word in para.Split(' '))
                {
                    var next = line.Length == 0 ? word : line + " " + word;
                    if (line.Length > 0 && Of(next) > width - 1) { o.Append(line).Append('\n'); line = word; } else line = next;
                }
                o.Append(line);
            }
            if (_breaks.Count > 4000) _breaks.Clear();
            return _breaks[key] = o.ToString();
        }

        public float Width(string text, float size, bool bold = false)
        {
            var px = Math.Max(8, Mathf.RoundToInt(size * S));
            var key = (text, px, bold, -1);
            if (_heights.TryGetValue(key, out var w)) return w;
            _c.text = text;
            return _heights[key] = Mathf.Ceil(Style(px, bold, TextAnchor.MiddleLeft, false).CalcSize(_c).x) + 1;
        }

        public float Height(string text, float size, float width, bool bold = false)
        {
            var px = Math.Max(8, Mathf.RoundToInt(size * S));
            var key = (text, px, bold, (int)width);
            if (_heights.TryGetValue(key, out var h)) return h;
            var broken = Break(text, px, bold, width); _c.text = broken;
            return _heights[key] = Mathf.Ceil(Style(px, bold, TextAnchor.UpperLeft, true).CalcHeight(_c, width));
        }

        /// <summary>
        /// 긴 이름: 상자와 줄 수에 들어갈 때까지 글씨를 줄이고(가장 작게는 11), 그래도 넘치면 끝을 …로 자른다. 잘렸으면 true(풍선 글로 전체를 보임).
        /// </summary>
        public bool Fit(Rect r, string text, float size, Color color, int lines, bool bold = false, TextAnchor at = TextAnchor.MiddleCenter)
        {
            if (string.IsNullOrEmpty(text) || r.width < 4) return false;
            int px = Math.Max(8, Mathf.RoundToInt(size * S)), min = Math.Min(px, Math.Max(8, Mathf.RoundToInt(11 * S)));
            var key = (text, (int)r.width, (int)r.height, px * 10 + lines, bold ? 1 : 0);
            if (!_fits.TryGetValue(key, out var f))
            {
                bool Ok(string s, int p)
                {
                    var st = Style(p, bold, TextAnchor.UpperLeft, true);
                    _c.text = "가"; var one = st.CalcHeight(_c, 1000);
                    var broken = Break(s, p, bold, r.width); _c.text = broken; var h = st.CalcHeight(_c, r.width);
                    if (h > Math.Min(r.height, one * lines) + 1) return false;
                    foreach (var word in s.Split(' '))   // 한 낱말이 상자보다 넓으면 글자 가운데서 끊긴다 → 글씨를 더 줄여 본다
                    {
                        _c.text = word;
                        if (lines <= 1 ? st.CalcSize(_c).x > r.width * 4 : Style(p, bold, TextAnchor.UpperLeft, false).CalcSize(_c).x > r.width) return p <= min;
                    }
                    return true;
                }
                int q = px; while (q > min && !Ok(text, q)) q--;
                f = (q, text, false);
                if (!Ok(text, q))
                {
                    int lo = 1, hi = text.Length;
                    while (lo < hi) { int m = (lo + hi + 1) / 2; if (Ok(text.Substring(0, m).TrimEnd() + "…", q)) lo = m; else hi = m - 1; }
                    f = (q, text.Substring(0, lo).TrimEnd() + "…", true);
                }
                _fits[key] = f;
            }
            WritePx(r, f.Text, f.Size, color, at, bold, true);
            return f.Cut;
        }

        /* ---------- 누르기 ---------- */

        /// <summary>이 자리를 눌렀다 뗐으면 true.</summary>
        public bool Click(Rect r, string id)
        {
            if (Ev == EventType.MouseDown && Event.current.button == 0 && Over(r)) { _press = id; _pressAt = Mouse; Eat(); return false; }
            if (Ev != EventType.MouseUp || _press != id || !Over(r)) return false;
            _press = null; Eat();
            return (Mouse - _pressAt).sqrMagnitude < 900 * S * S;
        }

        public void Eat() { if (!_acted) Event.current.Use(); Ev = EventType.Used; }
        public void EndPress() { if (Ev == EventType.MouseUp) _press = null; }

        public enum Kind { Plain, On, Go, Web, Quiet }

        public bool Button(Rect r, string text, string id, Kind kind = Kind.Plain, bool enabled = true, float size = 13, bool bold = false)
        {
            if (Painting && Seen(r))
            {
                bool hot = enabled && Over(r);
                var (bg, line, fg) = kind switch
                {
                    Kind.On => (Pick, BlueLine, Color.white),
                    Kind.Go => (Go, BlueLine, Color.white),
                    Kind.Web => (WebBg, WebLine, WebText),
                    Kind.Quiet => (Title, BtnLine, H(0xc3cad4)),
                    _ => (Btn, BtnLine, Text),
                };
                if (hot) bg = Color.Lerp(bg, Color.white, .1f);
                if (!enabled) { bg = Color.Lerp(bg, Bg, .65f); line = Color.Lerp(line, Bg, .5f); fg = Color.Lerp(fg, Bg, .55f); }
                Frame(r, bg, line);
                Fit(new Rect(r.x + U(4), r.y, r.width - U(8), r.height), text, size, fg, 1, bold || kind == Kind.On || kind == Kind.Go);
            }
            return enabled && Click(r, id);
        }

        /// <summary>테두리 있는 꼬리표. 폭을 돌려준다.</summary>
        public float Tag(float right, float midY, string text, Color bg, Color line, Color fg, float size = 12.5f, float height = 24)
        {
            var w = Width(text, size) + U(18);
            var r = new Rect(right - w, midY - U(height) / 2, w, U(height));
            Frame(r, bg, line);
            Write(r, text, size, fg, TextAnchor.MiddleCenter);
            return w;
        }

        /* ---------- 스크롤 ---------- */

        private string? _dragBar;
        private float _dragOff;

        /// <summary>스크롤 구역 열기. content = 안쪽 전체 높이, y = 지금 내린 만큼(고쳐서 돌려줌).</summary>
        public void Begin(Rect view, float content, ref float y, string id)
        {
            float max = Math.Max(0, content - view.height);
            if (Ev == EventType.ScrollWheel && Over(view)) { y += Event.current.delta.y * U(24); Eat(); }
            if (max > 0)
            {
                var track = new Rect(view.xMax - U(10), view.y + U(2), U(8), view.height - U(4));
                float th = Math.Max(U(36), track.height * view.height / content), run = Math.Max(1, track.height - th);
                var thumb = new Rect(track.x, track.y + run * Mathf.Clamp01(y / max), track.width, th);
                if (Ev == EventType.MouseDown && Event.current.button == 0 && Over(new Rect(track.x - U(3), track.y, track.width + U(6), track.height)))
                { _dragBar = id; _dragOff = thumb.Contains(new Vector2(thumb.center.x, Mouse.y)) ? Mouse.y - thumb.y : th / 2; y = (Mouse.y - _dragOff - track.y) / run * max; Eat(); }
                else if (Ev == EventType.MouseDrag && _dragBar == id) { y = (Mouse.y - _dragOff - track.y) / run * max; Eat(); }
                Fill(track, Track); Fill(new Rect(thumb.x + U(1), thumb.y, thumb.width - U(2), thumb.height), _dragBar == id ? BlueLine : Thumb);
            }
            y = Mathf.Clamp(y, 0, max);
            _stack.Push((_clip, _org));
            GUI.BeginGroup(Local(view), GUIContent.none, _none ??= new GUIStyle());
            _clip = Rect.MinMaxRect(Math.Max(_clip.x, view.x), Math.Max(_clip.y, view.y), Math.Min(_clip.xMax, view.xMax), Math.Min(_clip.yMax, view.yMax));
            _org = new Vector2(view.x, view.y);
        }

        public void End() { GUI.EndGroup(); (_clip, _org) = _stack.Pop(); }
        public void EndDrag() { if (Ev == EventType.MouseUp || Ev == EventType.Used && Event.current.rawType == EventType.MouseUp) _dragBar = null; }
    }
}
#endif
