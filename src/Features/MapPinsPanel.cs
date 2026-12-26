using System;
using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // The panel on the big map where you pick a map pin (see MapPins.cs).
    // A row of tabs, one per group, with that group's pins below. Only one group shows at a time, so the
    // panel stays small and the mouse wheel keeps zooming the map. Drag the panel to move it.
    internal static class MapPinsPanel
    {
        private const float Side = 32f, Top = 24f, Bottom = 30f, Gap = 3f, TitleHeight = 28f, LineHeight = 22f, Space = 6f, Margin = 24f, SearchHeight = 28f;

        private static readonly Color TextColor = new Color(0.93f, 0.91f, 0.86f, 1f);

        private static RectTransform root, body;
        private static TextMeshProUGUI title, caption, visible, shared;
        private static TMP_InputField searchField;
        private static bool left, low;             // which corner or side it belongs to
        private static bool hadShared;             // built with the "other players' maps" switch
        private static bool refocus;               // put the cursor back in the search box
        private static int typingFrame = -10;
        private static float openHeight, foldedHeight;
        private static string shownGroup, hoveredId, hoveredGroup;
        private static readonly Dictionary<string, Image> cells = new Dictionary<string, Image>();      // by pin id
        private static readonly Dictionary<string, Image> tabs = new Dictionary<string, Image>();       // by group
        private static readonly Dictionary<string, GameObject> grids = new Dictionary<string, GameObject>();

        // The hidden parts of the game's legend, with how each one was before, so it can be put back exactly like that.
        private static readonly Dictionary<CanvasGroup, LegendState> hiddenLegend = new Dictionary<CanvasGroup, LegendState>();
        private struct LegendState { internal float Alpha; internal bool Interactable, BlocksRaycasts; }
        private static bool loggedLegend;

        // Looked up by name, because its type lives in a game file this mod doesn't build against.
        private static readonly System.Reflection.FieldInfo nameInputField = AccessTools.Field(typeof(Minimap), "m_nameInput");

        private static readonly AccessTools.FieldRef<Minimap, bool> showSharedRef =
            AccessTools.FieldRefAccess<Minimap, bool>("m_showSharedMapData");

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
            title = caption = visible = shared = null;
            searchField = null;
            refocus = false;
            MapPins.SetSearch("");
            cells.Clear(); tabs.Clear(); grids.Clear();
            hoveredId = hoveredGroup = null;
            if (map == null || map.m_largeRoot == null) return;
            RestoreLegend();
            if (!MapPins.PanelWanted) return;
            try
            {
                Build(map);
                if (MapPins.HideGameLegend.Value) HideLegend(map);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("MapPins: couldn't build the panel: " + ex);
                if (root != null) UnityEngine.Object.Destroy(root.gameObject);
                root = null;
                RestoreLegend();
            }
        }

        // ---------- the game's own legend ----------

        // Hides everything of the game's legend: pin buttons, the ping button, the switches and the key hints.
        // The game switches some of these on again by itself, so they are made see-through instead of switched off.
        private static void HideLegend(Minimap map)
        {
            Transform large = map.m_largeRoot.transform;
            // Never hide anything that holds one of these.
            var keep = new List<Transform>();
            foreach (Component c in new Component[] { map.m_mapImageLarge, map.m_pinRootLarge, map.m_pinNameRootLarge, map.m_largeMarker,
                         map.m_largeShipMarker, map.m_windMarker, map.m_gamepadCrosshair, map.m_biomeNameLarge, nameInputField.GetValue(map) as Component, root })
                if (c != null) keep.Add(c.transform);

            var parts = new List<Transform>();
            foreach (Component c in new Component[] { map.m_selectedIcon0, map.m_selectedIcon1, map.m_selectedIcon2, map.m_selectedIcon3,
                         map.m_selectedIcon4, map.m_selectedIconDeath, map.m_selectedIconBoss, map.m_selectedIconPing, map.m_publicPosition })
                if (c != null) parts.Add(c.transform);
            if (map.m_sharedMapHint != null) parts.Add(map.m_sharedMapHint.transform);
            if (map.m_hints != null) foreach (GameObject hint in map.m_hints) if (hint != null) parts.Add(hint.transform);
            foreach (Toggle t in large.GetComponentsInChildren<Toggle>(true)) parts.Add(t.transform);
            Transform tip = large.Find("Inventory tip");   // seen in Chris's log; the game's code never uses it
            if (tip != null) parts.Add(tip);

            var names = new List<string>();
            foreach (Transform part in parts)
            {
                if (part == large || part.IsChildOf(root) || Holds(part, keep)) continue;
                // Take the whole panel the part sits on, as long as nothing we keep is on it too.
                Transform top = part;
                if (part.IsChildOf(large)) while (top.parent != large && !Holds(top.parent, keep)) top = top.parent;
                CanvasGroup group = top.GetComponent<CanvasGroup>();
                if (group == null) group = top.gameObject.AddComponent<CanvasGroup>();
                if (hiddenLegend.ContainsKey(group)) continue;
                HideGroup(group);
                names.Add(top.name);
            }
            if (loggedLegend) return;
            loggedLegend = true;
            var stays = new List<string>();
            foreach (Transform t in large)
            {
                CanvasGroup group = t.GetComponent<CanvasGroup>();
                if (group == null || !hiddenLegend.ContainsKey(group)) stays.Add(t.name);
            }
            Plugin.Log.LogInfo("MapPins: hid the game's legend (" + string.Join(", ", names.ToArray()) + "). Still on the big map: " +
                string.Join(", ", stays.ToArray()));
        }

        private static bool Holds(Transform t, List<Transform> keep)
        {
            foreach (Transform k in keep) if (k.IsChildOf(t)) return true;
            return false;
        }

        private static void HideGroup(CanvasGroup group)
        {
            hiddenLegend[group] = new LegendState
            {
                Alpha = group.alpha, Interactable = group.interactable, BlocksRaycasts = group.blocksRaycasts
            };
            group.alpha = 0f;
            group.blocksRaycasts = group.interactable = false;
        }

        // The groups we added stay behind, but a fully visible, clickable group changes nothing. Removing one takes
        // Unity until the end of the frame, and a rebuild would have hidden the legend with it again by then.
        private static void RestoreLegend()
        {
            foreach (KeyValuePair<CanvasGroup, LegendState> hidden in hiddenLegend)
            {
                CanvasGroup group = hidden.Key;
                if (group == null) continue;
                group.alpha = hidden.Value.Alpha;
                group.interactable = hidden.Value.Interactable;
                group.blocksRaycasts = hidden.Value.BlocksRaycasts;
            }
            hiddenLegend.Clear();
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
            left = where == MapPins.PanelSide.Left || where == MapPins.PanelSide.BottomLeft;
            low = where == MapPins.PanelSide.BottomLeft || where == MapPins.PanelSide.BottomRight;
            root.anchorMin = root.anchorMax = new Vector2(left ? 0f : 1f, low ? 0f : 0.5f);
            root.pivot = new Vector2(left ? 0f : 1f, 1f);   // held by its top, so folding it leaves the title where it is
            root.gameObject.AddComponent<Image>();   // the background; also keeps clicks off the map below
            root.gameObject.AddComponent<MapPinsDrag>();
            root.gameObject.AddComponent<MapPinsTicker>();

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

            // The game's two switches are part of the legend we hide.
            hadShared = SharedMapThere(map);
            if (MapPins.HideGameLegend.Value)
            {
                visible = Switch("Visible", font, width, ref y, () =>
                {
                    if (ZNet.instance == null) return;
                    bool on = !ZNet.instance.IsReferencePositionPublic();
                    ZNet.instance.SetPublicReferencePosition(on);
                    if (map.m_publicPosition != null) map.m_publicPosition.SetIsOnWithoutNotify(on);
                });
                if (hadShared) shared = Switch("Shared", font, width, ref y, () =>
                {
                    map.OnToggleSharedMapData();
                    Toggle game = map.m_sharedMapHint.GetComponentInChildren<Toggle>(true);
                    if (game != null) game.SetIsOnWithoutNotify(showSharedRef(map));
                });
            }

            if (MapPins.SearchBox.Value)
            {
                searchField = NewSearchField(body, font, 0f, y + Space, width);
                y += Space + SearchHeight;
            }

            foldedHeight = Top + TitleHeight + Bottom;
            openHeight = foldedHeight + Space + y;
            root.sizeDelta = new Vector2(width + 2f * Side, openHeight);
            if (shownGroup == null || !grids.ContainsKey(shownGroup)) shownGroup = groups[0].Key.Name;
            RefreshSwitches();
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
            if (!open) ClearSearch();
            ApplyPosition();
        }

        // ---------- where it sits ----------

        // Its place when it hasn't been dragged, measured from its anchor to its top corner.
        private static Vector2 Home
        {
            get { return new Vector2(left ? Margin : -Margin, low ? Margin + openHeight : openHeight / 2f); }
        }

        internal static void ApplyPosition()
        {
            if (root != null) root.anchoredPosition = OnScreen(Home + MapPins.PanelOffset.Value);
        }

        internal static Vector2 Position { get { return root != null ? root.anchoredPosition : Vector2.zero; } }
        internal static void MoveTo(Vector2 position) { if (root != null) root.anchoredPosition = OnScreen(position); }
        internal static void SavePosition() { if (root != null) MapPins.PanelOffset.Value = root.anchoredPosition - Home; }

        private static Vector2 OnScreen(Vector2 position)
        {
            return Clamp(position, root.sizeDelta, ((RectTransform)root.parent).rect.size, left, low ? 0f : 0.5f);
        }

        // Keeps the whole panel inside the map. If it doesn't fit, its top left corner stays visible.
        private static Vector2 Clamp(Vector2 position, Vector2 size, Vector2 area, bool left, float anchorY)
        {
            if (area.x < 1f || area.y < 1f) return position;   // the map hasn't been laid out yet
            float room = Mathf.Max(0f, area.x - size.x);
            float x = left ? Mathf.Clamp(position.x, 0f, room) : Mathf.Clamp(position.x, -room, 0f);
            float top = area.y * (1f - anchorY);
            return new Vector2(x, Mathf.Min(Mathf.Max(position.y, size.y - area.y * anchorY), top));
        }

        // ---------- opening the map, searching ----------

        internal static void MapOpened()
        {
            ApplyPosition();   // the screen may have changed size
        }

        private static bool SharedMapThere(Minimap map) { return map.m_sharedMapHint != null && map.m_sharedMapHint.activeSelf; }

        // True while the cursor is in the search box, and one frame longer, so the Escape or Enter that ends it
        // doesn't also close the map or open the chat.
        internal static bool Typing { get { return Time.frameCount - typingFrame <= 1; } }

        internal static void ClearSearch()
        {
            refocus = false;
            if (searchField != null)
            {
                if (searchField.isFocused) searchField.DeactivateInputField();
                searchField.SetTextWithoutNotify("");
            }
            if (!MapPins.Searching) return;
            MapPins.SetSearch("");
            RefreshSelection();
        }

        // Every frame while the map is open.
        internal static void Tick()
        {
            if (searchField == null) return;
            if (refocus)
            {
                refocus = false;
                searchField.ActivateInputField();
                searchField.MoveTextEnd(false);
            }
            if (searchField.isFocused) typingFrame = Time.frameCount;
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
            int found = MapPins.Searching ? MapPins.Matches().Count : 0;
            if (hoveredGroup != null)
                caption.text = hoveredGroup + (MapPins.IsGroupHidden(hoveredGroup) ? " (right-click to show)" : " (right-click to hide)");
            else if (hoveredId != null) caption.text = MapPins.NiceName(hoveredId);
            else if (MapPins.Searching) caption.text = found == 0 ? "No pins found" : found + (found == 1 ? " pin" : " pins") + ": Enter shows the next";
            else if (current != null) caption.text = MapPins.NiceName(current) + ": double-click the map";
            else caption.text = "Pick a pin";
        }

        internal static void RefreshSwitches()
        {
            // You just read a cartography table for the first time: the panel needs one more switch.
            if (root != null && Minimap.instance != null && MapPins.HideGameLegend.Value && !MapPins.Searching && !Typing &&
                SharedMapThere(Minimap.instance) != hadShared)
            {
                Rebuild();
                return;
            }
            if (visible != null)
                SetText(visible, "Visible to other players: ", ZNet.instance != null && ZNet.instance.IsReferencePositionPublic());
            if (shared != null && Minimap.instance != null)
                SetText(shared, "Other players' maps: ", showSharedRef(Minimap.instance));
        }

        private static void SetText(TextMeshProUGUI t, string label, bool on)
        {
            string text = label + (on ? "on" : "off");
            if (t.text != text) t.text = text;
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

        // A line that switches something on or off when clicked.
        private static TextMeshProUGUI Switch(string name, TMP_Text font, float width, ref float y, Action flip)
        {
            TextMeshProUGUI t = NewText(name, body, font, 15f, TextColor, true);
            Place(t.rectTransform, 0f, y, width, LineHeight);
            Clickable(t.gameObject, t, () => { flip(); RefreshSwitches(); });
            y += LineHeight;
            return t;
        }

        private static TMP_InputField NewSearchField(Transform parent, TMP_Text font, float x, float y, float width)
        {
            RectTransform box = NewRect("Search", parent);
            box.gameObject.SetActive(false);   // the field reads its parts when it wakes up, so they have to be there first
            Place(box, x, y, width, SearchHeight);
            var img = box.gameObject.AddComponent<Image>();
            MenuColors.StylePanel(img, false);

            RectTransform view = NewRect("View", box);
            view.anchorMin = Vector2.zero;
            view.anchorMax = Vector2.one;
            view.offsetMin = new Vector2(10f, 2f);
            view.offsetMax = new Vector2(-10f, -2f);
            view.gameObject.AddComponent<RectMask2D>();
            TextMeshProUGUI text = NewText("Text", view, font, 16f, TextColor, false);
            TextMeshProUGUI hint = NewText("Hint", view, font, 16f, new Color(TextColor.r, TextColor.g, TextColor.b, 0.5f), false);
            hint.text = "Search pins...";
            foreach (TextMeshProUGUI t in new[] { text, hint })
            {
                t.rectTransform.anchorMin = Vector2.zero;
                t.rectTransform.anchorMax = Vector2.one;
                t.rectTransform.offsetMin = t.rectTransform.offsetMax = Vector2.zero;
                t.alignment = TextAlignmentOptions.MidlineLeft;
                t.richText = false;
            }
            text.overflowMode = TextOverflowModes.Overflow;

            var field = box.gameObject.AddComponent<TMP_InputField>();
            field.targetGraphic = img;
            field.transition = Selectable.Transition.None;
            field.textViewport = view;
            field.textComponent = text;
            field.placeholder = hint;
            field.fontAsset = text.font;
            field.pointSize = 16f;
            field.richText = false;
            field.characterLimit = 40;
            field.lineType = TMP_InputField.LineType.SingleLine;
            field.restoreOriginalTextOnEscape = false;
            field.customCaretColor = true;
            field.caretColor = Accent;
            field.selectionColor = new Color(Accent.r, Accent.g, Accent.b, 0.35f);
            var nav = field.navigation;
            nav.mode = Navigation.Mode.None;
            field.navigation = nav;
            field.onValueChanged.AddListener(typed => { MapPins.SetSearch(typed); RefreshSelection(); });
            field.onSubmit.AddListener(typed =>
            {
                MapPins.ShowNextMatch();
                refocus = true;   // so Enter again goes to the one after that
            });
            box.gameObject.SetActive(true);
            return field;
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

    // Moves the panel. It sits on the panel itself, and a drag that starts on a pin or the title ends up here too,
    // without counting as a click.
    internal class MapPinsDrag : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        private bool dragging;
        private Vector2 from, start;

        public void OnBeginDrag(PointerEventData e)
        {
            dragging = e.button == PointerEventData.InputButton.Left && Point(e, out from);
            start = MapPinsPanel.Position;
        }

        public void OnDrag(PointerEventData e)
        {
            Vector2 now;
            if (dragging && Point(e, out now)) MapPinsPanel.MoveTo(start + now - from);
        }

        public void OnEndDrag(PointerEventData e) { Stop(); }
        private void OnDisable() { Stop(); }   // the map was closed halfway

        private void Stop()
        {
            if (!dragging) return;
            dragging = false;
            MapPinsPanel.SavePosition();
        }

        private bool Point(PointerEventData e, out Vector2 point)
        {
            return RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)transform.parent, e.position,
                e.pressEventCamera, out point);
        }
    }

    // Runs while the panel is on screen: watches the search box, and keeps the switches right when they change some other way.
    internal class MapPinsTicker : MonoBehaviour
    {
        private float next;
        private void Update()
        {
            MapPinsPanel.Tick();
            if (Time.unscaledTime < next) return;
            next = Time.unscaledTime + 0.5f;
            MapPinsPanel.RefreshSwitches();
        }
    }
}
