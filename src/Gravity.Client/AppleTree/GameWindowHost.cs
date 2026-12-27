#if SPT5
using System;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using Comfort.Common;
using UnityEngine;
using UnityEngine.UI;
using KeyboardShortcut = BepInEx.Unity.IL2CPP.Configuration.KeyboardShortcut;

namespace Gravity.Client.AppleTree
{
    /// <summary>F12 항목(창 열기 단추·단축키)과 창을 화면에 붙이는 일. 창이 닫혀 있으면 그리기는 꺼져 있다.</summary>
    public sealed class GameWindowRunner : MonoBehaviour
    {
        public GameWindowRunner(IntPtr pointer) : base(pointer) { }

        private const string ManagerGuid = "com.bepis.bepinex.configurationmanager";
        private static ConfigEntry<KeyboardShortcut>? _key;
        private static readonly ConfigurationManagerAttributes _openLook = new ConfigurationManagerAttributes { Order = 2, HideDefaultButton = true, HideSettingName = false }, _keyLook = new ConfigurationManagerAttributes { Order = 1 };
        private static bool _ask;          // F12에서 눌렀음 → 다음 프레임에 F12 창을 닫고 연다
        private static float _langAt;
        private GameWindowView? _view;
        private GameObject? _shield;
        private RectTransform? _shieldArea;

        internal static void Bind(ConfigFile config)
        {
            _openLook.CustomDrawer = DrawOpen;
            config.Bind("AppleTree", "Window", "", new ConfigDescription("Opens the AppleTree window in the main menu: put your own equipment presets on bots.", null, _openLook));
            _key = config.Bind("AppleTree", "Window key", KeyboardShortcut.Empty, new ConfigDescription("Opens and closes the AppleTree window in the main menu and hideout. Ticks you have not saved are kept while it is closed. Does nothing while AppleTree is off. Empty = no key.", null, _keyLook));
            var look = config.Bind("AppleTree", "Window look", "", new ConfigDescription("Window position, view and folded groups (kept automatically).", null, new ConfigurationManagerAttributes { Browsable = false }));
            GameWindow.Look(look.Value);
            GameWindow.SaveLook = s => look.Value = s;
            Names();
        }

        private static void Names()
        {
            _openLook.DispName = GameWindow.En ? "AppleTree window" : "AppleTree 창";
            _keyLook.DispName = GameWindow.En ? "AppleTree window key" : "AppleTree 창 켜고 끄는 단축키";
            _openLook.Description = GameWindow.En ? "Put your own equipment presets on bots, from the main menu or hideout." : "메인 메뉴나 은신처에서 내 장비 프리셋을 봇에게 입힙니다.";
            _keyLook.Description = GameWindow.En ? "Opens and closes the window at once. Ticks you have not saved are kept while it is closed. Does nothing while AppleTree is off." : "누르면 창이 바로 켜지고, 다시 누르면 바로 꺼집니다. 저장하지 않은 체크는 꺼져 있는 동안에도 남습니다. AppleTree를 꺼 두었으면 눌러도 아무 일도 일어나지 않습니다.";
        }

        private static void DrawOpen(ConfigEntryBase entry)
        {
            bool can = !GameWindow.InRaid, old = GUI.enabled;
            GUI.enabled = can;
            if (GUILayout.Button(can ? GameWindow.En ? "Open: put my gear on bots" : "열기: 내 장비를 봇에게 입히기" : GameWindow.En ? "Open it from the main menu" : "메인 메뉴에서 열 수 있습니다", GUILayout.ExpandWidth(true))) _ask = true;
            GUI.enabled = old;
        }

        private void Update()
        {
            try
            {
                var now = Time.realtimeSinceStartup;
                if (now > _langAt) { _langAt = now + 2; Language(); }
                if (_ask) { _ask = false; CloseManager(); GameWindow.Open(); }
                else if (_key != null && _key.Value.IsDown() && !Typing()) GameWindow.Toggle();
                GameWindow.Tick();
                Show(GameWindow.IsOpen);
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("AppleTreeWindow", ex);
                GameWindow.Close(); Show(false);
            }
        }

        private static void Language()
        {
            string? l = null;
            try { l = Singleton<EFT.Settings.SettingsManager>.Instance?.Game?.Settings?.Language?.Value; } catch { /* 아직 게임 설정이 없음 */ }
            bool en = l != null ? l != "kr" : System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "ko";
            en = GameWindow.Speak ?? en;
            GameWindow.KeyName = _key == null || _key.Value.MainKey == KeyCode.None ? "" : _key.Value.ToString();
            if (en != GameWindow.En || _openLook.DispName == null) { GameWindow.En = en; Names(); }
        }

        /// <summary>찾기 칸·채팅에 글자를 치는 중이면 단축키로 보지 않는다.</summary>
        private static bool Typing()
        {
            var go = UnityEngine.EventSystems.EventSystem.current?.currentSelectedGameObject;
            if (go == null) return false;
            var tmp = go.GetComponent<TMPro.TMP_InputField>();
            if (tmp != null) return tmp.isFocused;
            var old = go.GetComponent<InputField>();
            return old != null && old.isFocused;
        }

        internal static object? Manager() => IL2CPPChainloader.Instance.Plugins.TryGetValue(ManagerGuid, out var m) ? m.Instance : null;

        /// <summary>F12 창이 위에 겹쳐 있지 않게 닫는다(없거나 모양이 다르면 그대로 둠).</summary>
        private static void CloseManager()
        {
            try
            {
                var m = Manager();
                m?.GetType().GetProperty("DisplayingWindow")?.SetValue(m, false);
            }
            catch (Exception ex) { Log.WarnOnce("atf12", "[AppleTree] F12 창을 닫지 못함 / could not close F12: " + ex.Message); }
        }

        private void Show(bool on)
        {
            if (!on)
            {
                if (_view != null && _view.enabled) _view.enabled = false;
                if (_shield != null && _shield.activeSelf) _shield.SetActive(false);
                return;
            }
            if (_view == null) { _view = gameObject.AddComponent<GameWindowView>(); _view.useGUILayout = false; }
            if (!_view.enabled) _view.enabled = true;
            if (_shield == null) MakeShield();
            if (!_shield!.activeSelf) _shield.SetActive(true);
            var r = GameWindow.Area;
            _shieldArea!.anchoredPosition = new Vector2(r.x, -r.y); _shieldArea.sizeDelta = new Vector2(r.width, r.height);
        }

        /// <summary>창 크기만 한 투명한 판을 맨 위에 둔다 → 창을 누른 것이 뒤의 게임 단추에 닿지 않는다.</summary>
        private void MakeShield()
        {
            _shield = new GameObject("Gravity AppleTree window shield") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(_shield);
            var canvas = _shield.AddComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 32000;
            _shield.AddComponent<GraphicRaycaster>();
            var area = new GameObject("area") { hideFlags = HideFlags.HideAndDontSave };
            area.transform.SetParent(_shield.transform, false);
            var img = area.AddComponent<Image>(); img.color = new Color(0, 0, 0, 0); img.raycastTarget = true;
            _shieldArea = area.GetComponent<RectTransform>();
            _shieldArea.anchorMin = _shieldArea.anchorMax = _shieldArea.pivot = new Vector2(0, 1);
        }
    }

    /// <summary>창이 열려 있을 때만 켜지는 그리기.</summary>
    public sealed class GameWindowView : MonoBehaviour
    {
        public GameWindowView(IntPtr pointer) : base(pointer) { }

        private void OnGUI()
        {
            try { GameWindow.Draw(); }
            catch (Exception ex) { Log.ErrorOnce("AppleTreeWindowDraw", ex); GameWindow.Close(); }
        }
    }

    /// <summary>F12(ConfigurationManager)가 이름으로 읽는 표시 방법 — 쓰는 칸만 둔다.</summary>
    internal sealed class ConfigurationManagerAttributes
    {
#pragma warning disable CS0649
        public Action<ConfigEntryBase>? CustomDrawer;
        public bool? Browsable;
        public string? DispName;
        public string? Description;
        public int? Order;
        public bool? HideDefaultButton;
        public bool? HideSettingName;
#pragma warning restore CS0649
    }
}
#endif
