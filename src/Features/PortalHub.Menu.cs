using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // The portal list window: the mod's steel and stone panel with one steel plate per portal, rune
    // blue for the chosen one. It follows [PanelStyle], so the Modern look works too.
    // Built the first time it opens, because the game's font isn't loaded before that.
    internal class PortalHubMenu : MonoBehaviour
    {
        internal static PortalHubMenu Instance;
        internal static bool IsOpen { get { return Instance != null && Instance._open; } }
        // Also true on the frame the window closed, so the key that closed it doesn't do anything else.
        internal static bool BlocksInput
        {
            get { return Instance != null && (Instance._open || Instance._closedFrame == Time.frameCount); }
        }

        private const float Width = 560f, Height = 660f, RowHeight = 40f, RowGap = 6f;
        private const float CloseDistance = 6f;   // metres you can be pushed away before the window closes
        private const int PageRows = 8;

        private static readonly Color TextColor = new Color(0.93f, 0.91f, 0.86f, 1f);
        private static readonly Color DimColor = new Color(0.72f, 0.76f, 0.8f, 1f);

        private bool _open, _ornate;
        private bool _complete;   // the list came from the server (or our own world), not the fallback
        private bool _checking;   // a picked portal is being looked up again
        private int _closedFrame = -1;
        private TeleportWorld _portal;
        private Vector3 _openPos;

        private RectTransform _panel, _content;
        private ScrollRect _scroll;
        private TextMeshProUGUI _from, _count, _status, _footer;
        private TMP_FontAsset _font;
        private Material _fontMat;

        private readonly List<PortalHub.Entry> _entries = new List<PortalHub.Entry>();
        private readonly List<Image> _rows = new List<Image>();
        private int _selected;

        private void Awake() { Instance = this; }
        private void OnDestroy() { if (Instance == this) Instance = null; }

        internal bool IsOpenFor(TeleportWorld portal) { return _open && _portal == portal; }

        // ---------- opening and closing ----------

        internal bool Open(TeleportWorld portal, string hereName)
        {
            if (!Build()) return false;
            _portal = portal;
            _openPos = Player.m_localPlayer.transform.position;
            // Never taller than the screen, whatever the game's GUI scale is.
            float room = ((RectTransform)transform).rect.height;
            _panel.sizeDelta = new Vector2(Width, room > 1f ? Mathf.Min(Height, room * 0.92f) : Height);
            MenuColors.StylePanel(_panel.GetComponent<Image>(), true);
            ClearRows();
            _from.text = "From: " + (hereName.Length > 0 ? Plain(hereName) : "unnamed portal");
            _count.text = "";
            ShowStatus("Looking for portals...");
            _checking = false;
            ShowKeys();
            _open = true;
            _panel.gameObject.SetActive(true);
            return true;
        }

        private void ShowKeys()
        {
            _footer.text = ZInput.IsGamepadActive()
                ? "D-pad to choose, A to travel, B to cancel"
                : "Click, or Up/Down and Enter. 1-9 picks one of the first nine. Esc cancels.";
        }

        internal void Close()
        {
            if (!_open) return;
            _open = false;
            _checking = false;
            _closedFrame = Time.frameCount;
            _portal = null;
            PortalHub.CancelPending();
            _panel.gameObject.SetActive(false);
        }

        // complete is false when the server didn't answer and these are only the portals our game knows.
        internal void SetEntries(List<PortalHub.Entry> list, Vector3 from, bool complete)
        {
            ClearRows();
            _complete = complete;
            _checking = false;
            _count.text = "";
            if (complete) ShowKeys();
            else _footer.text = "The server didn't answer, so far-away portals may be missing. Esc cancels.";
            if (list.Count == 0)
            {
                ShowStatus("No other named portals yet.\nPress E on a portal to give it a name.");
                return;
            }
            ShowStatus(null);
            _entries.AddRange(list);
            _count.text = list.Count == 1 ? "1 destination" : list.Count + " destinations";
            for (int i = 0; i < list.Count; i++) AddRow(i, list[i], from);
            _selected = 0;
            StyleRows();
            _content.anchoredPosition = Vector2.zero;
        }

        private void ShowStatus(string text)
        {
            _status.gameObject.SetActive(text != null);
            if (text != null) _status.text = text;
        }

        private void ClearRows()
        {
            _entries.Clear();
            foreach (Image row in _rows) if (row != null) Destroy(row.gameObject);
            _rows.Clear();
        }

        private void Pick(int index)
        {
            if (!_open || _checking || index < 0 || index >= _entries.Count) return;
            _checking = true;
            _selected = index;
            StyleRows();
            _footer.text = "Checking that portal...";
            PortalHub.Travel(this, _portal, _entries[index], _complete);
        }

        // The picked portal can't be used: say why and leave the list open for another pick.
        internal void CheckFailed(string why)
        {
            _checking = false;
            _footer.text = why;
        }

        // ---------- keys ----------

        private void Update()
        {
            if (!_open) return;
            Player player = Player.m_localPlayer;
            if (!PortalHub.IsOn || player == null || player.IsDead() || player.IsTeleporting() || _portal == null ||
                InventoryGui.IsVisible() || Minimap.IsOpen() ||
                Vector3.Distance(player.transform.position, _openPos) > CloseDistance)
            {
                Close();
                return;
            }
            PortalHub.CheckTimeout();
            if (Util.Typing()) return;   // the console may be open on top

            if (ZInput.GetKeyDown(KeyCode.Escape, false) || ZInput.GetButtonDown("JoyButtonB"))
            {
                Close();
                return;
            }
            if (_entries.Count == 0) return;

            if (ZInput.GetKeyDown(KeyCode.DownArrow, false) || ZInput.GetButtonDown("JoyDPadDown") ||
                ZInput.GetButtonDown("JoyLStickDown")) Select(_selected + 1);
            if (ZInput.GetKeyDown(KeyCode.UpArrow, false) || ZInput.GetButtonDown("JoyDPadUp") ||
                ZInput.GetButtonDown("JoyLStickUp")) Select(_selected - 1);
            if (ZInput.GetKeyDown(KeyCode.PageDown, false)) Select(_selected + PageRows);
            if (ZInput.GetKeyDown(KeyCode.PageUp, false)) Select(_selected - PageRows);
            if (ZInput.GetKeyDown(KeyCode.Return, false) || ZInput.GetKeyDown(KeyCode.KeypadEnter, false) ||
                ZInput.GetButtonDown("JoyButtonA"))
            {
                Pick(_selected);
                return;
            }
            for (int n = 0; n < 9; n++)
            {
                if (!ZInput.GetKeyDown(KeyCode.Alpha1 + n, false) && !ZInput.GetKeyDown(KeyCode.Keypad1 + n, false)) continue;
                Pick(n);
                return;
            }
        }

        private void Select(int index)
        {
            _selected = Mathf.Clamp(index, 0, _entries.Count - 1);
            StyleRows();
            // Scroll just far enough to show the whole row.
            float top = _selected * (RowHeight + RowGap), bottom = top + RowHeight;
            float view = _scroll.viewport.rect.height;
            float total = _entries.Count * (RowHeight + RowGap) - RowGap;
            Vector2 pos = _content.anchoredPosition;
            if (top < pos.y) pos.y = top;
            else if (bottom > pos.y + view) pos.y = bottom - view;
            pos.y = Mathf.Clamp(pos.y, 0f, Mathf.Max(0f, total - view));
            _scroll.velocity = Vector2.zero;
            _content.anchoredPosition = pos;
        }

        internal void OnRowHover(int index)
        {
            if (!_open || index >= _rows.Count) return;
            _selected = index;
            StyleRows();
        }

        // ---------- rows ----------

        private static Color Accent
        {
            get { return MenuColors.Accent != null ? MenuColors.Accent.Value : new Color(0.47f, 0.86f, 1f); }
        }

        private void StyleRows()
        {
            Sprite dark = MenuColors.PlateSprite("PlateDark"), blue = MenuColors.PlateSprite("PlateBlue");
            Color a = Accent;
            for (int i = 0; i < _rows.Count; i++)
            {
                bool on = i == _selected;
                Image img = _rows[i];
                if (dark != null && blue != null)
                {
                    img.sprite = on ? blue : dark;
                    img.type = Image.Type.Sliced;
                    img.pixelsPerUnitMultiplier = 44f / RowHeight;   // the plate pictures are 44 px tall
                    img.color = Color.white;
                }
                else img.color = on ? new Color(a.r, a.g, a.b, 0.35f) : new Color(1f, 1f, 1f, 0.06f);
            }
        }

        private void AddRow(int index, PortalHub.Entry e, Vector3 from)
        {
            RectTransform row = NewRect("Row" + index, _content);
            var img = row.gameObject.AddComponent<Image>();
            var size = row.gameObject.AddComponent<LayoutElement>();
            size.minHeight = size.preferredHeight = RowHeight;
            var button = row.gameObject.AddComponent<Button>();
            button.targetGraphic = img;
            button.transition = Selectable.Transition.None;   // StyleRows does the colours
            var nav = button.navigation;
            nav.mode = Navigation.Mode.None;                  // the arrow keys are ours
            button.navigation = nav;
            button.onClick.AddListener(() => Pick(index));
            var hover = row.gameObject.AddComponent<PortalHubRowHover>();
            hover.Menu = this;
            hover.Index = index;

            if (index < 9)
            {
                TextMeshProUGUI number = NewText("Number", row, 16f, DimColor, TextAlignmentOptions.Midline);
                number.text = (index + 1).ToString();
                Inset(number, 20f, 0f, 0f, 0f);
                number.rectTransform.anchorMax = new Vector2(0f, 1f);
                number.rectTransform.offsetMax = new Vector2(42f, 0f);
            }
            bool distance = PortalHub.ShowDistance.Value;
            TextMeshProUGUI name = NewText("Name", row, 19f, TextColor, TextAlignmentOptions.MidlineLeft);
            name.overflowMode = TextOverflowModes.Ellipsis;
            name.text = Plain(e.Name);
            Inset(name, 52f, 0f, distance ? 116f : 24f, 0f);
            if (distance)
            {
                TextMeshProUGUI far = NewText("Distance", row, 17f, DimColor, TextAlignmentOptions.MidlineRight);
                far.text = FormatDistance(Vector3.Distance(from, e.Pos));
                Inset(far, 0f, 0f, 24f, 0f);
                far.rectTransform.anchorMin = new Vector2(1f, 0f);
                far.rectTransform.offsetMin = new Vector2(-112f, 0f);
            }
            _rows.Add(img);
        }

        private static string FormatDistance(float m)
        {
            if (m >= 1000f) return (m / 1000f).ToString("0.0") + " km";
            return Mathf.RoundToInt(m) + " m";
        }

        // Shows a player's text exactly as typed, so "<size=200>" in a name can't change our window.
        private static string Plain(string s)
        {
            return "<noparse>" + s.Replace("</noparse>", "") + "</noparse>";
        }

        // ---------- building the window ----------

        private bool Build()
        {
            if (_panel != null && _ornate == MenuColors.IsOrnate) return true;
            if (_panel != null)
            {
                // The look was changed in the settings: start over.
                ClearRows();
                Destroy(_panel.gameObject);
                _panel = null;
            }
            TMP_Text source = Minimap.instance != null ? Minimap.instance.m_biomeNameSmall : null;
            if (source == null && Hud.instance != null) source = Hud.instance.GetComponentInChildren<TMP_Text>(true);
            if (source == null || source.font == null) return false;
            _font = source.font;
            _fontMat = source.fontSharedMaterial;
            _ornate = MenuColors.IsOrnate;

            var root = (RectTransform)transform;
            Stretch(root);
            if (GetComponent<Canvas>() == null)
            {
                // Our own canvas on top of the HUD, with its own raycaster so rows can be clicked.
                var canvas = gameObject.AddComponent<Canvas>();
                canvas.overrideSorting = true;
                canvas.sortingOrder = 30000;
                gameObject.AddComponent<GraphicRaycaster>();
            }

            _panel = NewRect("Panel", root);
            _panel.anchorMin = _panel.anchorMax = _panel.pivot = new Vector2(0.5f, 0.5f);
            _panel.sizeDelta = new Vector2(Width, Height);
            MenuColors.StylePanel(_panel.gameObject.AddComponent<Image>(), true);

            Color accent = Accent;
            TextMeshProUGUI title = NewText("Title", _panel, 32f, accent, TextAlignmentOptions.Center);
            TMP_FontAsset norse = NorseFont();
            if (norse != null) { title.font = norse; title.fontSharedMaterial = norse.material; }
            title.text = "PORTALS";
            Top(title, 60f, 26f, 60f, 40f);

            _from = NewText("From", _panel, 17f, TextColor, TextAlignmentOptions.MidlineLeft);
            _from.overflowMode = TextOverflowModes.Ellipsis;
            Top(_from, 40f, 76f, 200f, 26f);
            _count = NewText("Count", _panel, 16f, DimColor, TextAlignmentOptions.MidlineRight);
            Top(_count, 360f, 76f, 40f, 26f);

            RectTransform list = NewRect("Scroll", _panel);
            Stretch(list);
            list.offsetMin = new Vector2(34f, 72f);
            list.offsetMax = new Vector2(-34f, -110f);
            MenuColors.StylePanel(list.gameObject.AddComponent<Image>(), false);
            _scroll = list.gameObject.AddComponent<ScrollRect>();
            _scroll.horizontal = false;
            _scroll.movementType = ScrollRect.MovementType.Clamped;
            _scroll.scrollSensitivity = 30f;

            RectTransform viewport = NewRect("Viewport", list);
            Stretch(viewport);
            viewport.offsetMin = new Vector2(8f, 8f);
            viewport.offsetMax = new Vector2(-20f, -8f);
            viewport.gameObject.AddComponent<RectMask2D>();
            _scroll.viewport = viewport;

            _content = NewRect("Content", viewport);
            _content.anchorMin = new Vector2(0f, 1f);
            _content.anchorMax = _content.pivot = new Vector2(1f, 1f);
            _content.offsetMin = _content.offsetMax = Vector2.zero;
            var layout = _content.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = RowGap;
            layout.childControlHeight = layout.childControlWidth = true;
            layout.childForceExpandHeight = false;
            layout.childForceExpandWidth = true;
            _content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _scroll.content = _content;

            RectTransform bar = NewRect("Scrollbar", list);
            bar.anchorMin = new Vector2(1f, 0f);
            bar.anchorMax = new Vector2(1f, 1f);
            bar.offsetMin = new Vector2(-15f, 10f);
            bar.offsetMax = new Vector2(-9f, -10f);
            bar.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.45f);
            RectTransform handle = NewRect("Handle", bar);
            Stretch(handle);
            var handleImg = handle.gameObject.AddComponent<Image>();
            handleImg.color = new Color(accent.r, accent.g, accent.b, 0.85f);
            var scrollbar = bar.gameObject.AddComponent<Scrollbar>();
            scrollbar.direction = Scrollbar.Direction.BottomToTop;
            scrollbar.handleRect = handle;
            scrollbar.targetGraphic = handleImg;
            var barNav = scrollbar.navigation;
            barNav.mode = Navigation.Mode.None;
            scrollbar.navigation = barNav;
            _scroll.verticalScrollbar = scrollbar;
            _scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;

            _status = NewText("Status", list, 18f, DimColor, TextAlignmentOptions.Center);
            _status.textWrappingMode = TextWrappingModes.Normal;
            Inset(_status, 20f, 10f, 20f, 10f);

            _footer = NewText("Footer", _panel, 14f, DimColor, TextAlignmentOptions.Center);
            Inset(_footer, 30f, 40f, 30f, 0f);
            _footer.rectTransform.anchorMax = new Vector2(1f, 0f);
            _footer.rectTransform.offsetMax = new Vector2(-30f, 66f);

            _panel.gameObject.SetActive(false);
            return true;
        }

        private static TMP_FontAsset _norse;

        // The game's rune-style title font.
        private static TMP_FontAsset NorseFont()
        {
            if (_norse != null) return _norse;
            foreach (TMP_FontAsset f in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
            {
                if (f.name.IndexOf("Norse", StringComparison.OrdinalIgnoreCase) < 0) continue;
                _norse = f;
                if (f.name.IndexOf("Bold", StringComparison.OrdinalIgnoreCase) >= 0) break;
            }
            return _norse;
        }

        private static RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        private TextMeshProUGUI NewText(string name, Transform parent, float size, Color color, TextAlignmentOptions align)
        {
            var t = NewRect(name, parent).gameObject.AddComponent<TextMeshProUGUI>();
            t.font = _font;
            t.fontSharedMaterial = _fontMat;
            t.fontSize = size;
            t.color = color;
            t.alignment = align;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.raycastTarget = false;
            return t;
        }

        private static void Stretch(RectTransform r)
        {
            r.anchorMin = Vector2.zero;
            r.anchorMax = Vector2.one;
            r.offsetMin = r.offsetMax = Vector2.zero;
        }

        // Fills the parent, minus these margins.
        private static void Inset(TextMeshProUGUI t, float left, float bottom, float right, float top)
        {
            Stretch(t.rectTransform);
            t.rectTransform.offsetMin = new Vector2(left, bottom);
            t.rectTransform.offsetMax = new Vector2(-right, -top);
        }

        // A line of the given height, measured from the top of the parent.
        private static void Top(TextMeshProUGUI t, float left, float top, float right, float height)
        {
            RectTransform r = t.rectTransform;
            r.anchorMin = new Vector2(0f, 1f);
            r.anchorMax = new Vector2(1f, 1f);
            r.offsetMin = new Vector2(left, -top - height);
            r.offsetMax = new Vector2(-right, -top);
        }
    }

    // Pointing at a row chooses it. Rows sliding under a still mouse (arrow keys scrolling) don't count.
    internal class PortalHubRowHover : MonoBehaviour, IPointerEnterHandler
    {
        internal PortalHubMenu Menu;
        internal int Index;

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (eventData.delta.sqrMagnitude > 0f) Menu.OnRowHover(Index);
        }
    }
}
