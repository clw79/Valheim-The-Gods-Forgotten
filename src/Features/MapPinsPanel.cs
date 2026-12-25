using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // The panel on the big map where you pick a map pin (see MapPins.cs).
    // A row of tabs, one per group, with that group's pins below. Only one group shows at a time, so the
    // panel stays small and the mouse wheel keeps zooming the map.
    internal static class MapPinsPanel
    {
        private const float Side = 32f, Top = 24f, Bottom = 30f, Gap = 3f, TitleHeight = 28f, LineHeight = 22f, Space = 6f;

        private static readonly Color TextColor = new Color(0.93f, 0.91f, 0.86f, 1f);

        private static RectTransform root, body;
        private static TextMeshProUGUI title, caption, visible;
        private static float openHeight, foldedHeight;
        private static string shownGroup, hoveredId, hoveredGroup;
        private static readonly Dictionary<string, Image> cells = new Dictionary<string, Image>();      // by pin id
        private static readonly Dictionary<string, Image> tabs = new Dictionary<string, Image>();       // by group
        private static readonly Dictionary<string, GameObject> grids = new Dictionary<string, GameObject>();

        private static readonly List<GameObject> hiddenButtons = new List<GameObject>();
        private static bool hidSwitch;

        private static Color Accent
        {
            get { return MenuColors.Accent != null ? MenuColors.Accent.Value : new Color(0.47f, 0.86f, 1f); }
        }

        // Builds the panel again from scratch (new map, or a setting changed).
        internal static void Rebuild()
        {
            Minimap map = Minimap.instance;
            if (root != null) UnityEngine.Object.Destroy(root.gameObject);
            root = body = null;
            title = caption = visible = null;
            cells.Clear(); tabs.Clear(); grids.Clear();
            hoveredId = hoveredGroup = null;
            if (map == null || map.m_largeRoot == null) return;
            RestoreGameButtons(map);
            if (!MapPins.PanelWanted) return;
            try
            {
                Build(map);
                if (MapPins.HideGameButtons.Value) HideGameButtons(map);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("MapPins: couldn't build the panel: " + ex);
                if (root != null) UnityEngine.Object.Destroy(root.gameObject);
                root = null;
                RestoreGameButtons(map);
            }
        }

        // ---------- the game's own buttons ----------

        private static void HideGameButtons(Minimap map)
        {
            foreach (Image mark in new[] { map.m_selectedIcon0, map.m_selectedIcon1, map.m_selectedIcon2, map.m_selectedIcon3, map.m_selectedIcon4 })
            {
                // The mark that lights up sits on the button or right under it.
                if (mark == null) continue;
                Button button = mark.GetComponent<Button>();
                if (button == null && mark.transform.parent != null) button = mark.transform.parent.GetComponent<Button>();
                if (button == null || !button.gameObject.activeSelf) continue;
                button.gameObject.SetActive(false);
                hiddenButtons.Add(button.gameObject);
            }
        }

        private static void RestoreGameButtons(Minimap map)
        {
            foreach (GameObject go in hiddenButtons) if (go != null) go.SetActive(true);
            hiddenButtons.Clear();
            if (hidSwitch && map.m_publicPosition != null) map.m_publicPosition.gameObject.SetActive(true);
            hidSwitch = false;
        }

        // ---------- building ----------

        private static void Build(Minimap map)
        {
            var groups = new List<KeyValuePair<MapPins.Group, List<string>>>();
            var hidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string part in MapPins.HiddenIcons.Value.Split(',')) hidden.Add(part.Trim());
            int most = 1;
            foreach (MapPins.Group g in MapPins.Groups)
            {
                var ids = new List<string>();
                foreach (string id in g.Ids)
                    if (MapPins.Get(id) != null && !hidden.Contains(id) && !hidden.Contains(MapPins.NiceName(id))) ids.Add(id);
                if (ids.Count == 0) continue;
                groups.Add(new KeyValuePair<MapPins.Group, List<string>>(g, ids));
                most = Mathf.Max(most, ids.Count);
            }
            if (groups.Count == 0) return;

            int cols = MapPins.Columns.Value;
            float size = MapPins.ButtonSize.Value;
            float width = cols * size + (cols - 1) * Gap;
            float tab = Mathf.Min(size, (width - (groups.Count - 1) * Gap) / groups.Count);
            int rows = (most + cols - 1) / cols;   // room for the biggest group, so the panel never changes size

            TMP_Text font = map.m_biomeNameLarge != null ? map.m_biomeNameLarge : map.m_biomeNameSmall;
            root = NewRect("TGF_MapPins", map.m_largeRoot.transform);
            root.SetAsLastSibling();
            MapPins.PanelSide where = MapPins.PanelPosition.Value;
            bool left = where == MapPins.PanelSide.Left || where == MapPins.PanelSide.BottomLeft;
            bool low = where == MapPins.PanelSide.BottomLeft || where == MapPins.PanelSide.BottomRight;
            root.anchorMin = root.anchorMax = root.pivot = new Vector2(left ? 0f : 1f, low ? 0f : 0.5f);
            root.anchoredPosition = new Vector2(left ? 24f : -24f, low ? 24f : 0f) + MapPins.PanelOffset.Value;
            root.gameObject.AddComponent<Image>();   // the background; also keeps clicks off the map below

            title = NewText("Title", root, font, 20f, Accent, true);
            Place(title.rectTransform, Side, Top, width, TitleHeight);
            Clickable(title.gameObject, title, () => MapPins.PanelOpen.Value = !MapPins.PanelOpen.Value);

            body = NewRect("Body", root);
            Place(body, Side, Top + TitleHeight + Space, width, 0f);
            float y = 0f, x = (width - groups.Count * tab - (groups.Count - 1) * Gap) / 2f;
            foreach (KeyValuePair<MapPins.Group, List<string>> g in groups)
            {
                string name = g.Key.Name;
                Image img = NewCell("Tab_" + name, body, x, y, tab, MapPins.Get(g.Key.TabId) ?? MapPins.Get(g.Value[0]));
                Clickable(img.gameObject, img, () => ShowGroup(name));
                var over = img.gameObject.AddComponent<MapPinsPointer>();
                over.Entered = () => { hoveredGroup = name; RefreshSelection(); };
                over.Left = () => { if (hoveredGroup == name) hoveredGroup = null; RefreshSelection(); };
                over.RightClicked = () => MapPins.ToggleGroup(name);
                tabs[name] = img;
                x += tab + Gap;
            }
            y += tab + Space;

            foreach (KeyValuePair<MapPins.Group, List<string>> g in groups)
            {
                RectTransform grid = NewRect("Pins_" + g.Key.Name, body);
                Place(grid, 0f, y, width, rows * size + (rows - 1) * Gap);
                grids[g.Key.Name] = grid.gameObject;
                for (int i = 0; i < g.Value.Count; i++)
                {
                    string id = g.Value[i];
                    Image img = NewCell("Pin_" + id, grid, i % cols * (size + Gap), i / cols * (size + Gap), size, MapPins.Get(id));
                    Clickable(img.gameObject, img, () => MapPins.Select(id));
                    var over = img.gameObject.AddComponent<MapPinsPointer>();
                    over.Entered = () => { hoveredId = id; RefreshSelection(); };
                    over.Left = () => { if (hoveredId == id) hoveredId = null; RefreshSelection(); };
                    cells[id] = img;
                }
            }
            y += rows * size + (rows - 1) * Gap + Space;

            caption = NewText("Caption", body, font, 15f, TextColor, false);
            Place(caption.rectTransform, 0f, y, width, LineHeight);
            y += LineHeight;

            // The game's switch for showing yourself on other players' maps sits where the panel is.
            if (MapPins.VisibleSwitchInPanel.Value && map.m_publicPosition != null)
            {
                Toggle game = map.m_publicPosition;
                if (game.gameObject.activeSelf) { game.gameObject.SetActive(false); hidSwitch = true; }
                visible = NewText("Visible", body, font, 15f, TextColor, true);
                Place(visible.rectTransform, 0f, y, width, LineHeight);
                Clickable(visible.gameObject, visible, () =>
                {
                    if (ZNet.instance == null) return;
                    bool on = !ZNet.instance.IsReferencePositionPublic();
                    ZNet.instance.SetPublicReferencePosition(on);
                    game.SetIsOnWithoutNotify(on);
                    RefreshVisible();
                });
                visible.gameObject.AddComponent<MapPinsVisiblePoll>();
                y += LineHeight;
            }

            foldedHeight = Top + TitleHeight + Bottom;
            openHeight = foldedHeight + Space + y;
            root.sizeDelta = new Vector2(width + 2f * Side, openHeight);
            if (shownGroup == null || !grids.ContainsKey(shownGroup)) shownGroup = groups[0].Key.Name;
            RefreshVisible();
            ApplyOpen();
            ShowGroup(shownGroup);
        }

        // ---------- what it shows ----------

        internal static void ApplyOpen()
        {
            if (root == null) return;
            bool open = MapPins.PanelOpen.Value;
            body.gameObject.SetActive(open);
            title.text = open ? "Map pins" : "Map pins (open)";
            root.sizeDelta = new Vector2(root.sizeDelta.x, open ? openHeight : foldedHeight);
            MenuColors.StylePanel(root.GetComponent<Image>(), true);   // the frame depends on the size
        }

        private static void ShowGroup(string group)
        {
            shownGroup = group;
            foreach (KeyValuePair<string, GameObject> g in grids) g.Value.SetActive(g.Key == group);
            hoveredId = null;
            RefreshSelection();
        }

        internal static void RefreshSelection()
        {
            if (root == null) return;
            Color a = Accent;
            Color plain = new Color(1f, 1f, 1f, 0.06f), over = new Color(a.r, a.g, a.b, 0.2f), on = new Color(a.r, a.g, a.b, 0.5f);
            string current = MapPins.Current;
            foreach (KeyValuePair<string, Image> c in cells)
                c.Value.color = c.Key == current ? on : c.Key == hoveredId ? over : plain;
            foreach (KeyValuePair<string, Image> t in tabs)
            {
                t.Value.color = t.Key == shownGroup ? on : t.Key == hoveredGroup ? over : plain;
                Image picture = t.Value.transform.GetChild(0).GetComponent<Image>();
                picture.color = MapPins.IsGroupHidden(t.Key) ? new Color(1f, 1f, 1f, 0.25f) : Color.white;
            }
            if (hoveredGroup != null)
                caption.text = hoveredGroup + (MapPins.IsGroupHidden(hoveredGroup) ? " (right-click to show)" : " (right-click to hide)");
            else if (hoveredId != null) caption.text = MapPins.NiceName(hoveredId);
            else if (current != null) caption.text = MapPins.NiceName(current) + ": double-click the map";
            else caption.text = "Pick a pin";
        }

        internal static void RefreshVisible()
        {
            if (visible == null) return;
            bool on = ZNet.instance != null && ZNet.instance.IsReferencePositionPublic();
            string text = "Visible to other players: " + (on ? "on" : "off");
            if (visible.text != text) visible.text = text;
        }

        // ---------- small helpers ----------

        private static RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        // Puts something at x, y from the parent's top left corner.
        private static void Place(RectTransform r, float x, float y, float width, float height)
        {
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(0f, 1f);
            r.anchoredPosition = new Vector2(x, -y);
            r.sizeDelta = new Vector2(width, height);
        }

        private static Image NewCell(string name, Transform parent, float x, float y, float size, Sprite picture)
        {
            RectTransform r = NewRect(name, parent);
            Place(r, x, y, size, size);
            var img = r.gameObject.AddComponent<Image>();
            RectTransform p = NewRect("Picture", r);
            p.anchorMin = Vector2.zero;
            p.anchorMax = Vector2.one;
            p.offsetMin = new Vector2(2f, 2f);
            p.offsetMax = new Vector2(-2f, -2f);
            var pic = p.gameObject.AddComponent<Image>();
            pic.sprite = picture;
            pic.raycastTarget = false;
            return img;
        }

        private static TextMeshProUGUI NewText(string name, Transform parent, TMP_Text like, float size, Color color, bool clickable)
        {
            var t = NewRect(name, parent).gameObject.AddComponent<TextMeshProUGUI>();
            if (like != null && like.font != null)
            {
                t.font = like.font;
                t.fontSharedMaterial = like.fontSharedMaterial;
            }
            t.fontSize = size;
            t.color = color;
            t.alignment = TextAlignmentOptions.Center;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.overflowMode = TextOverflowModes.Ellipsis;
            t.raycastTarget = clickable;
            return t;
        }

        private static void Clickable(GameObject go, Graphic target, UnityEngine.Events.UnityAction action)
        {
            var b = go.AddComponent<Button>();
            b.targetGraphic = target;
            b.transition = Selectable.Transition.None;   // RefreshSelection does the colours
            var nav = b.navigation;
            nav.mode = Navigation.Mode.None;
            b.navigation = nav;
            b.onClick.AddListener(action);
        }
    }

    // Tells the panel what the mouse points at, and about right-clicks (a Button only knows left ones).
    internal class MapPinsPointer : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
    {
        internal Action Entered, Left, RightClicked;
        public void OnPointerEnter(PointerEventData e) { if (Entered != null) Entered(); }
        public void OnPointerExit(PointerEventData e) { if (Left != null) Left(); }
        public void OnPointerClick(PointerEventData e)
        {
            if (e.button == PointerEventData.InputButton.Right && RightClicked != null) RightClicked();
        }
    }

    // Keeps the "Visible to other players" line right when the setting changes some other way.
    internal class MapPinsVisiblePoll : MonoBehaviour
    {
        private float next;
        private void Update()
        {
            if (Time.unscaledTime < next) return;
            next = Time.unscaledTime + 0.5f;
            MapPinsPanel.RefreshVisible();
        }
    }
}
