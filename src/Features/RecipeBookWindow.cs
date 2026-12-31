using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Entry = TheGodsForgotten.RecipeBook.Entry;
using Group = TheGodsForgotten.RecipeBook.Group;
using Line = TheGodsForgotten.RecipeBook.Line;
using Way = TheGodsForgotten.RecipeBook.Way;

namespace TheGodsForgotten
{
    // Recipe Book, part 3: the window. Left: search box, groups and the field of icons. Right: the page of the item you
    // picked, with "How to make it" and "Used in". Built the first time it opens, because the game's font isn't loaded before.
    internal class RecipeBookWindow : MonoBehaviour
    {
        private const float W = 1290f, H = 850f;       // in the pixels of a 1920x1080 screen
        private const float Left = 40f, Right = 636f, PageW = 614f, Body = 252f, BodyH = 546f;
        private const float RowH = 60f;
        private const float ListSize = 546f;            // the field of pictures is this wide and this high

        private static readonly Color TextColor = new Color(0.93f, 0.91f, 0.86f);
        private static readonly Color Dim = new Color(0.66f, 0.7f, 0.75f);
        private static readonly Color Good = new Color(0.5f, 0.9f, 0.5f);
        private static readonly Color Bad = new Color(1f, 0.42f, 0.4f);

        private static RecipeBookWindow _me;
        private static int _closedFrame = -10;

        internal static bool IsOpen { get { return _me != null && _me._open; } }

        // Also true on the frame it closes, so the Esc or J that closed it does nothing else.
        internal static bool BlocksInput { get { return IsOpen || Time.frameCount - _closedFrame <= 1; } }

        private bool _open, _ornate;
        private float _iconSize;
        private int _focusFrame = -1;
        private float _nextCount;
        private Canvas _canvas;
        private RectTransform _window, _content;
        private TMP_FontAsset _font, _titleFont;
        private TMP_InputField _search;
        private RecipeBookGrid _grid, _usedGrid;
        private TextMeshProUGUI _caption, _name, _about, _hint, _usedCaption;
        private Image _icon;
        private GameObject _page, _makeView, _usedView;
        private Button _back;
        private readonly List<KeyValuePair<Group, Button>> _groups = new List<KeyValuePair<Group, Button>>();
        private Button _makeTab, _usedTab;
        private TextMeshProUGUI _usedTabText;

        private Group _group = Group.All;
        private int _found;
        private Entry _shown;
        private bool _usedOpen;
        private readonly List<string> _trail = new List<string>();   // the pages behind this one, by spawn name

        // The numbers that change while you look: "You have".
        private class Counter { public TextMeshProUGUI Label; public Entry What; public int Need; }
        private readonly List<Counter> _counters = new List<Counter>();

        // The Craft button of one recipe on the page, with its amount.
        private class CraftRow
        {
            public Recipe Recipe;
            public int Amount = 1, Possible;
            public string Why = "";
            public Button Craft, Less, More, Most;
            public TextMeshProUGUI Label, Number, Status;
            public RectTransform Bar;
        }
        private readonly List<CraftRow> _crafts = new List<CraftRow>();

        // ---------------------------------------------------------------- open and close

        internal static void Show(Entry page)
        {
            if (_me != null && (_me._ornate != MenuColors.IsOrnate || _me._iconSize != RecipeBook.IconSize.Value)) Remove();   // the look was changed in the settings
            if (_me == null)
            {
                var go = new GameObject("TheGodsForgotten_RecipeBook", typeof(RectTransform));
                _me = go.AddComponent<RecipeBookWindow>();
                _me.Build();
            }
            _me.Open(page);
        }

        internal static void Remove()
        {
            if (_me != null) Destroy(_me.gameObject);
            _me = null;
        }

        private void Open(Entry page)
        {
            _open = true;
            _window.parent.gameObject.SetActive(true);
            _canvas.sortingOrder = FrontOrder();
            FitScreen();
            UITooltip.HideTooltip();
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
            Search();
            if (page != null) Turn(page, true);
            else if (_shown != null) Draw();     // the page you had open last time, with fresh numbers
            // A moment later, or the J that opened the book would land in the search box.
            _focusFrame = page == null && RecipeBook.StartInSearch.Value ? Time.frameCount + 2 : -1;
        }

        private void Close()
        {
            if (!_open) return;
            RecipeBook.StopCrafting(null);
            _open = false;
            _closedFrame = Time.frameCount;
            _search.DeactivateInputField();
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
            _window.parent.gameObject.SetActive(false);
        }

        private void OnDestroy() { if (_me == this) _me = null; }

        // In front of the inventory and the HUD, whatever numbers the game gave those.
        private static int FrontOrder()
        {
            int order = 0;
            foreach (Component c in new Component[] { Hud.instance, InventoryGui.instance })
            {
                Canvas canvas = c != null ? c.GetComponentInParent<Canvas>() : null;
                if (canvas != null) order = Mathf.Max(order, canvas.rootCanvas.sortingOrder);
            }
            return order + 1;
        }

        private void FitScreen()
        {
            float screen = Mathf.Min(Screen.width / 1920f, Screen.height / 1080f);
            float size = Mathf.Min(screen * RecipeBook.WindowScale.Value, Screen.width / (W + 20f), Screen.height / (H + 20f));
            if (!Mathf.Approximately(_canvas.scaleFactor, size)) _canvas.scaleFactor = size;
        }

        private void Update()
        {
            if (!_open) return;
            Player player = Player.m_localPlayer;
            if (!RecipeBook.Enabled.Value || player == null || player.IsDead() || player.IsTeleporting() || player.InCutscene())
            {
                Close();
                return;
            }
            FitScreen();
            if (global::Console.IsVisible()) return;   // the F5 console is on top

            bool typing = _search.isFocused;
            if (ZInput.GetKeyDown(KeyCode.Escape, false) || ZInput.GetButtonDown("JoyButtonB") ||
                (!typing && _focusFrame < 0 && RecipeBook.OpenKey.Value != KeyCode.None && ZInput.GetKeyDown(RecipeBook.OpenKey.Value, false)))
            {
                Close();
                return;
            }
            if (!typing && ZInput.GetKeyDown(KeyCode.Backspace, false)) GoBack();
            if (_focusFrame >= 0 && Time.frameCount >= _focusFrame)
            {
                _focusFrame = -1;
                _search.ActivateInputField();
            }
            if (RecipeBook.TickCrafting(Time.deltaTime)) _nextCount = 0f;
            if (Time.unscaledTime >= _nextCount) UpdateCounters();
            foreach (CraftRow row in _crafts) DrawCraft(row);
        }

        // ---------------------------------------------------------------- the list on the left

        private void Search()
        {
            bool building = RecipeBook.IncludeBuilding.Value;   // can change while you play
            if (!building && _group == Group.Building) _group = Group.All;
            foreach (KeyValuePair<Group, Button> g in _groups)
                if (g.Key == Group.Building) g.Value.gameObject.SetActive(building);
            List<Entry> found = RecipeBook.Find(_search.text, _group);
            _found = found.Count;
            _grid.Show(found, _search.text.Trim().Length == 0);   // while you type, the best match comes first instead
            Caption(null);
            foreach (KeyValuePair<Group, Button> g in _groups) Mark(g.Value, g.Key == _group);
        }

        private void Caption(Entry pointed)
        {
            _caption.text = pointed != null ? pointed.Name : _found == 0 ? "Nothing found" : _found == 1 ? "1 result" : _found + " results";
            _caption.color = pointed != null ? HudKit.Accent : Dim;
        }

        // ---------------------------------------------------------------- the page on the right

        private void Turn(Entry e, bool remember)
        {
            if (e == null || e.Icon == null) return;
            if (remember && _shown != null && _shown.Prefab != e.Prefab)
            {
                _trail.Add(_shown.Prefab);
                if (_trail.Count > 50) _trail.RemoveAt(0);
            }
            RecipeBook.ForgetResult();
            _shown = e;
            _usedOpen = false;
            Draw();
        }

        private void GoBack()
        {
            while (_trail.Count > 0)
            {
                string prefab = _trail[_trail.Count - 1];
                _trail.RemoveAt(_trail.Count - 1);
                Entry e = RecipeBook.Entries.Find(x => x.Prefab == prefab);
                if (e == null) continue;
                Turn(e, false);
                return;
            }
        }

        private void Draw()
        {
            // The lists may have been read again since (another world), so look the page up by name.
            Entry e = RecipeBook.Entries.Find(x => x.Prefab == _shown.Prefab);
            _shown = e;
            _page.SetActive(e != null);
            _hint.gameObject.SetActive(e == null);
            _back.interactable = _trail.Count > 0;
            if (e == null) return;

            _icon.sprite = e.Icon;
            _name.text = e.Name;
            _about.text = e.Text;

            List<Entry> used = RecipeBook.UsedIn(e);
            _usedTabText.text = (IsStation(e) ? "Made here" : "Used in") + " (" + used.Count + ")";
            _usedTab.gameObject.SetActive(used.Count > 0);
            if (used.Count == 0) _usedOpen = false;
            _usedCaption.text = "";
            _usedGrid.Show(used, true);
            _makeView.SetActive(!_usedOpen);
            _usedView.SetActive(_usedOpen);
            Mark(_makeTab, !_usedOpen);
            Mark(_usedTab, _usedOpen);
            DrawWays(e);
        }

        private static bool IsStation(Entry e) { return e.Piece != null; }

        private void DrawWays(Entry e)
        {
            _counters.Clear();
            _crafts.Clear();
            for (int i = _content.childCount - 1; i >= 0; i--)
            {
                GameObject old = _content.GetChild(i).gameObject;
                old.SetActive(false);   // Destroy waits until the end of the frame
                Destroy(old);
            }
            float y = 6f;
            List<Way> ways = RecipeBook.WaysToMake(e);
            if (ways.Count == 0)
            {
                Label(_content, 14f, y + 8f, PageW - 40f, 60f, 19f, _font, Dim, TextAlignmentOptions.TopLeft).text =
                    "You can't make this. You find it in the world, get it from creatures or buy it.";
                y += 70f;
            }
            foreach (Way way in ways) y = DrawWay(way, y) + 22f;
            _content.sizeDelta = new Vector2(0f, y);
            _content.anchoredPosition = Vector2.zero;
            _nextCount = 0f;
        }

        private float DrawWay(Way way, float y)
        {
            // Where: "Forge, level 2". Click it to see how to build that station.
            Entry station = RecipeBook.StationEntry(way.Station);
            string where = way.Station != null ? RecipeBook.Shown(way.Station) : "By hand";
            if (way.Levels != null && way.Levels[0] > 1) where += ", level " + way.Levels[0];
            RectTransform head = NewUi("Station", _content);
            Put(head, 6f, y, PageW - 34f, 52f);
            float x = 10f;
            if (station != null)
            {
                Picture(head, 6f, 2f, 48f, station.Icon);
                x = 64f;
                Clickable(head, station);
            }
            Label(head, x, 0f, PageW - 206f, 52f, 23f, _titleFont, HudKit.Accent, TextAlignmentOptions.MidlineLeft).text = where;
            if (way.Makes > 1)
                Label(head, PageW - 190f, 0f, 146f, 52f, 18f, _font, TextColor, TextAlignmentOptions.MidlineRight).text = "Makes " + way.Makes;
            y += 54f;
            Rule(y);
            y += 4f;

            if (RecipeBook.MayCraft(way.Recipe)) y = MakeCraftRow(way.Recipe, y);

            // The column names. Making comes first, then every upgrade.
            int n = way.Columns.Length;
            float column = n < 4 ? 66f : n == 4 ? 58f : 52f;   // five columns still leave room for the names
            float first = PageW - 40f - n * column, have = first - 84f;
            if (way.AnyOne) Label(_content, 14f, y, have - 20f, 24f, 16f, _font, TextColor, TextAlignmentOptions.MidlineLeft).text = "Any one of these:";
            Label(_content, have, y, 80f, 24f, 15f, _font, Dim, TextAlignmentOptions.Midline).text = "You have";
            for (int i = 0; i < n; i++)
                Label(_content, first + i * column, y, column, 24f, 15f, _font, Dim, TextAlignmentOptions.Midline).text = way.Columns[i];
            y += 26f;

            foreach (Line line in way.Lines)
            {
                RectTransform row = NewUi("Material", _content);
                Put(row, 6f, y, PageW - 34f, RowH - 2f);
                Clickable(row, line.What);
                Picture(row, 4f, 2f, 54f, line.What.Icon);
                TextMeshProUGUI name = Label(row, 66f, 0f, have - 80f, RowH - 2f, 18f, _font, TextColor, TextAlignmentOptions.MidlineLeft);
                name.enableAutoSizing = true;
                name.fontSizeMin = 11f;
                name.fontSizeMax = 18f;
                name.text = line.What.Name;
                var c = new Counter { What = line.What };
                foreach (int a in line.Amounts) if (a > 0) { c.Need = a; break; }   // the first level that takes any
                c.Label = Label(row, have - 6f, 0f, 80f, RowH - 2f, 18f, _font, TextColor, TextAlignmentOptions.Midline);
                _counters.Add(c);
                for (int i = 0; i < n; i++)
                    Label(row, first - 6f + i * column, 0f, column, RowH - 2f, 18f, _font, line.Amounts[i] > 0 ? TextColor : Dim,
                        TextAlignmentOptions.Midline).text = line.Amounts[i] > 0 ? line.Amounts[i].ToString() : "-";
                y += RowH;
            }

            // Upgrades need a better station each time.
            if (way.Levels != null && n > 1)
            {
                Label(_content, 14f, y, have + 60f, 28f, 16f, _font, Dim, TextAlignmentOptions.MidlineLeft).text = "Station level";
                for (int i = 0; i < n; i++)
                    Label(_content, first + i * column, y, column, 28f, 16f, _font, Dim, TextAlignmentOptions.Midline).text =
                        way.Levels[i] > 0 ? way.Levels[i].ToString() : "-";
                y += 30f;
            }
            if (!string.IsNullOrEmpty(way.Note))
            {
                TextMeshProUGUI note = Label(_content, 14f, y + 2f, PageW - 50f, 44f, 16f, _font, Dim, TextAlignmentOptions.TopLeft);
                note.textWrappingMode = TextWrappingModes.Normal;
                note.text = way.Note;
                y += Mathf.Clamp(note.GetPreferredValues(way.Note, PageW - 50f, 0f).y, 20f, 66f) + 4f;
            }
            return y;
        }

        // [Craft]  [-] 5 / 37 [+] [Max]  and beside it why you can't, or how many were made.
        private float MakeCraftRow(Recipe recipe, float y)
        {
            var row = new CraftRow { Recipe = recipe };
            const float h = 36f;
            row.Craft = SmallButton(_content, "Craft", 10f, y + 4f, 130f, h, 19f, () =>
            {
                if (RecipeBook.Making == row.Recipe) RecipeBook.StopCrafting(null);
                else RecipeBook.StartCrafting(row.Recipe, row.Amount);
                _nextCount = 0f;
            });
            row.Label = row.Craft.GetComponentInChildren<TextMeshProUGUI>();
            row.Bar = NewUi("Bar", row.Craft.transform);
            Image bar = row.Bar.gameObject.AddComponent<Image>();
            Color a = HudKit.Accent;
            bar.color = new Color(a.r, a.g, a.b, 0.8f);
            bar.raycastTarget = false;
            row.Less = SmallButton(_content, "-", 148f, y + 4f, 34f, h, 20f, () => Change(row, -1));
            row.Number = Label(_content, 184f, y + 4f, 82f, h, 18f, _font, TextColor, TextAlignmentOptions.Midline);
            row.More = SmallButton(_content, "+", 268f, y + 4f, 34f, h, 20f, () => Change(row, 1));
            row.Most = SmallButton(_content, "Max", 306f, y + 4f, 54f, h, 17f, () => row.Amount = Mathf.Max(1, row.Possible));
            row.Status = Label(_content, 370f, y + 4f, PageW - 400f, h, 16f, _font, Dim, TextAlignmentOptions.MidlineLeft);
            row.Status.textWrappingMode = TextWrappingModes.Normal;
            row.Status.enableAutoSizing = true;
            row.Status.fontSizeMin = 11f;
            row.Status.fontSizeMax = 16f;
            _crafts.Add(row);
            DrawCraft(row);
            return y + h + 10f;
        }

        // Shift+click goes ten at a time, as beside the game's own Craft button.
        private static void Change(CraftRow row, int step)
        {
            if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) step *= 10;
            row.Amount = Mathf.Clamp(row.Amount + step, 1, Mathf.Max(1, row.Possible));
        }

        private static void DrawCraft(CraftRow row)
        {
            bool mine = RecipeBook.Making == row.Recipe;
            bool busy = RecipeBook.Making != null || RecipeBook.GameIsCrafting;
            Write(row.Label, mine ? "Stop" : "Craft");
            Write(row.Number, mine ? (RecipeBook.Done + 1) + " / " + RecipeBook.Wanted : row.Amount + " / " + row.Possible);
            Write(row.Status, mine ? "Crafting..." : busy ? "Busy crafting something else." :
                (RecipeBook.LastRecipe == row.Recipe ? RecipeBook.LastResult + " " : "") + (row.Possible < 1 ? row.Why : ""));
            row.Craft.interactable = mine || (!busy && row.Possible > 0);
            row.Less.interactable = !busy && row.Amount > 1;
            row.More.interactable = row.Most.interactable = !busy && row.Amount < row.Possible;
            Put(row.Bar, 5f, 29f, mine ? 120f * RecipeBook.Progress : 0f, 3f);
        }

        // Setting a text makes the game lay out its letters again, so only when it changed.
        private static void Write(TextMeshProUGUI label, string text) { if (label.text != text) label.text = text; }

        private void UpdateCounters()
        {
            _nextCount = Time.unscaledTime + 1f;
            if (_usedOpen) return;
            foreach (CraftRow row in _crafts)
            {
                CraftingStation station;
                row.Possible = RecipeBook.Possible(row.Recipe, out station, out row.Why);
                row.Amount = Mathf.Clamp(row.Amount, 1, Mathf.Max(1, row.Possible));
            }
            if (_counters.Count == 0) return;
            RecipeBook.CountAll();
            foreach (Counter c in _counters)
            {
                int have = RecipeBook.CountOf(c.What);
                c.Label.text = have.ToString();
                c.Label.color = have >= c.Need ? Good : Bad;
            }
        }

        // ---------------------------------------------------------------- building the window

        private void Build()
        {
            TMP_Text source = Minimap.instance != null ? Minimap.instance.m_biomeNameSmall : null;
            if (source == null && Hud.instance != null) source = Hud.instance.m_healthText;
            if (source == null || source.font == null) throw new Exception("the game's font isn't there");
            _font = source.font;
            _titleFont = _font;
            foreach (TMP_FontAsset f in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
                if (f.name.IndexOf("Norse", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    _titleFont = f;
                    if (f.name.IndexOf("Bold", StringComparison.OrdinalIgnoreCase) >= 0) break;
                }
            _ornate = MenuColors.IsOrnate;
            _iconSize = RecipeBook.IconSize.Value;
            Color accent = HudKit.Accent;

            // A canvas of its own, so it doesn't matter whether the inventory is open behind it.
            gameObject.layer = Hud.instance.gameObject.layer;
            _canvas = gameObject.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            // TextMeshPro needs these to draw its letters.
            _canvas.additionalShaderChannels = AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.Normal |
                AdditionalCanvasShaderChannels.Tangent;
            gameObject.AddComponent<GraphicRaycaster>();

            // A dark layer over the game. It also catches clicks beside the window, or they would drop items from your bag.
            RectTransform shade = NewUi("Shade", transform);
            Fill(shade, 0f);
            shade.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.45f);

            _window = NewUi("Window", shade);
            _window.anchorMin = _window.anchorMax = _window.pivot = new Vector2(0.5f, 0.5f);
            _window.sizeDelta = new Vector2(W, H);
            MenuColors.StylePanel(_window.gameObject.AddComponent<Image>(), true);
            Label(_window, 0f, 18f, W, 50f, 40f, _titleFont, accent, TextAlignmentOptions.Center).text = "Recipe Book";
            MenuColors.AddTitleDivider(_window, 0f, H / 2f - 84f, 520f);
            MenuColors.AddSectionOutline(_window, "TheGodsForgotten_SectionList", Section(28f, 106f, 588f, 706f));
            MenuColors.AddSectionOutline(_window, "TheGodsForgotten_SectionPage", Section(626f, 106f, 636f, 706f));

            // Left.
            _search = MakeSearch(Left, 118f, 520f, 36f);
            SmallButton(_window, "X", Left + 526f, 118f, 38f, 36f, 18f, () => { _search.text = ""; _search.ActivateInputField(); });
            float x = Left;
            foreach (Group g in new[] { Group.All, Group.Weapons, Group.Armour, Group.Tools, Group.Food, Group.Materials, Group.Building })
            {
                Group mine = g;
                float w = g == Group.All ? 44f : 84f;
                _groups.Add(new KeyValuePair<Group, Button>(g, SmallButton(_window, g.ToString(), x, 162f, w, 32f, 15f, () =>
                {
                    _group = mine;
                    Search();
                })));
                x += w + 2f;
            }
            _grid = MakeGrid(_window, Left, 204f, ListSize);
            _grid.Clicked = e => Turn(e, true);
            _grid.Pointed = Caption;
            _caption = Label(_window, Left, 758f, 560f, 40f, 20f, _font, Dim, TextAlignmentOptions.Center);

            // Right, top: which item it is.
            _hint = Label(_window, Right + 40f, 360f, PageW - 80f, 120f, 20f, _font, Dim, TextAlignmentOptions.Center);
            _hint.textWrappingMode = TextWrappingModes.Normal;
            _hint.text = "Pick an item on the left to see how to make it and what it is used in.";
            RectTransform page = NewUi("Page", _window);
            Fill(page, 0f);
            _page = page.gameObject;
            RectTransform slot = NewUi("Slot", page);
            Put(slot, Right + 2f, 118f, 80f, 80f);
            Image box = slot.gameObject.AddComponent<Image>();
            MenuColors.StyleSlotBox(box);
            box.raycastTarget = false;
            _icon = Picture(slot, 3f, 3f, 74f, null);
            _name = Label(page, Right + 96f, 114f, 390f, 40f, 30f, _titleFont, accent, TextAlignmentOptions.MidlineLeft);
            _name.enableAutoSizing = true;
            _name.fontSizeMin = 16f;
            _name.fontSizeMax = 30f;
            _about = Label(page, Right + 96f, 154f, 512f, 44f, 16f, _font, Dim, TextAlignmentOptions.TopLeft);
            _about.textWrappingMode = TextWrappingModes.Normal;
            _back = SmallButton(page, "Back", Right + 508f, 118f, 100f, 32f, 17f, GoBack);
            SmallButton(_window, "X", W - 68f, 30f, 38f, 38f, 20f, Close);

            _makeTab = SmallButton(page, "How to make it", Right + 2f, 208f, 200f, 34f, 17f, () => { _usedOpen = false; Draw(); });
            _usedTab = SmallButton(page, "Used in", Right + 206f, 208f, 200f, 34f, 17f, () => { _usedOpen = true; Draw(); });
            _usedTabText = _usedTab.GetComponentInChildren<TextMeshProUGUI>();

            // Right, first tab: a scrolling page.
            RectTransform view = NewUi("Make", page);
            Put(view, Right, Body, PageW, BodyH);
            _makeView = view.gameObject;
            view.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0f);   // catches the mouse wheel
            view.gameObject.AddComponent<RectMask2D>();
            _content = NewUi("Content", view);
            _content.anchorMin = new Vector2(0f, 1f);
            _content.anchorMax = Vector2.one;
            _content.pivot = new Vector2(0f, 1f);
            ScrollRect scroll = view.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 30f;
            scroll.viewport = view;
            scroll.content = _content;
            scroll.verticalScrollbar = MakeScrollbar(view, PageW - 14f, 2f, 8f, BodyH - 4f);
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;

            // Right, second tab: icons again.
            RectTransform used = NewUi("Used", page);
            Put(used, Right, Body, PageW, BodyH);
            _usedView = used.gameObject;
            _usedGrid = MakeGrid(used, 22f, 6f, BodyH - 54f);
            _usedGrid.Clicked = e => Turn(e, true);
            _usedGrid.Pointed = e => _usedCaption.text = e != null ? e.Name : "";
            _usedCaption = Label(used, 0f, BodyH - 44f, PageW, 40f, 20f, _font, accent, TextAlignmentOptions.Center);

            _page.SetActive(false);
        }

        // AddSectionOutline measures from the middle of the window.
        private static Rect Section(float x, float y, float w, float h) { return new Rect(x - W / 2f, H / 2f - y - h, w, h); }

        private TMP_InputField MakeSearch(float x, float y, float w, float h)
        {
            RectTransform box = NewUi("Search", _window);
            box.gameObject.SetActive(false);   // the field reads its parts when it wakes up, so they have to be there first
            Put(box, x, y, w, h);
            Image plate = box.gameObject.AddComponent<Image>();
            MenuColors.StyleSmallBox(plate);
            RectTransform view = NewUi("View", box);
            Fill(view, 0f);
            view.offsetMin = new Vector2(12f, 2f);
            view.offsetMax = new Vector2(-12f, -2f);
            view.gameObject.AddComponent<RectMask2D>();
            TextMeshProUGUI text = Label(view, 0f, 0f, 10f, 10f, 19f, _font, TextColor, TextAlignmentOptions.MidlineLeft);
            TextMeshProUGUI hint = Label(view, 0f, 0f, 10f, 10f, 19f, _font, Dim, TextAlignmentOptions.MidlineLeft);
            foreach (TextMeshProUGUI t in new[] { text, hint })
            {
                Fill(t.rectTransform, 0f);
                t.richText = false;
                t.overflowMode = TextOverflowModes.Overflow;
            }
            hint.text = "Search...";
            Color a = HudKit.Accent;
            var field = box.gameObject.AddComponent<TMP_InputField>();
            field.targetGraphic = plate;
            field.transition = Selectable.Transition.None;
            field.textViewport = view;
            field.textComponent = text;
            field.placeholder = hint;
            field.fontAsset = _font;
            field.pointSize = 19f;
            field.richText = false;
            field.characterLimit = 40;
            field.lineType = TMP_InputField.LineType.SingleLine;
            field.restoreOriginalTextOnEscape = false;
            field.customCaretColor = true;
            field.caretColor = a;
            field.selectionColor = new Color(a.r, a.g, a.b, 0.35f);
            NoKeys(field);
            field.onValueChanged.AddListener(typed => Search());
            box.gameObject.SetActive(true);
            return field;
        }

        private RecipeBookGrid MakeGrid(Transform parent, float x, float y, float height)
        {
            RectTransform rt = NewUi("Grid", parent);
            Put(rt, x, y, ListSize + 14f, height);
            var grid = rt.gameObject.AddComponent<RecipeBookGrid>();
            grid.Build(ListSize, height, t => Label(t, 0f, 0f, 10f, 10f, 21f, _titleFont, HudKit.Accent, TextAlignmentOptions.MidlineLeft));
            return grid;
        }

        internal static Scrollbar MakeScrollbar(Transform parent, float x, float y, float w, float h)
        {
            RectTransform bar = NewUi("Scrollbar", parent);
            Put(bar, x, y, w, h);
            bar.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.45f);
            RectTransform handle = NewUi("Handle", bar);
            Fill(handle, 0f);
            Image img = handle.gameObject.AddComponent<Image>();
            Color a = HudKit.Accent;
            img.color = new Color(a.r, a.g, a.b, 0.85f);
            Scrollbar scrollbar = bar.gameObject.AddComponent<Scrollbar>();
            scrollbar.direction = Scrollbar.Direction.BottomToTop;
            scrollbar.handleRect = handle;
            scrollbar.targetGraphic = img;
            NoKeys(scrollbar);
            return scrollbar;
        }

        private Button SmallButton(Transform parent, string text, float x, float y, float w, float h, float size, Action click)
        {
            RectTransform rt = NewUi("Button", parent);
            Put(rt, x, y, w, h);
            Button button = rt.gameObject.AddComponent<Button>();
            button.targetGraphic = rt.gameObject.AddComponent<Image>();
            MenuColors.StyleSmallButton(button);
            OnClick(button, click);
            Label(rt, 0f, 0f, w, h, size, _font, TextColor, TextAlignmentOptions.Midline).text = text;
            return button;
        }

        // The chosen group or tab has blue letters.
        private static void Mark(Button button, bool on)
        {
            button.GetComponentInChildren<TextMeshProUGUI>().color = on ? HudKit.Accent : TextColor;
        }

        // A row that opens another page, and lights up when you point at it.
        private void Clickable(RectTransform row, Entry goes)
        {
            Image plate = row.gameObject.AddComponent<Image>();
            plate.color = Color.white;
            if (goes.Icon == null) { plate.color = new Color(0f, 0f, 0f, 0f); return; }   // it has no page
            Button button = row.gameObject.AddComponent<Button>();
            button.targetGraphic = plate;
            Color a = HudKit.Accent;
            ColorBlock cb = button.colors;
            cb.normalColor = cb.selectedColor = new Color(1f, 1f, 1f, 0.03f);
            cb.highlightedColor = new Color(a.r, a.g, a.b, 0.22f);
            cb.pressedColor = new Color(a.r, a.g, a.b, 0.4f);
            cb.fadeDuration = 0.06f;
            button.colors = cb;
            OnClick(button, () => Turn(goes, true));
        }

        // After a click nothing stays selected, or Space and Enter would press the same button again.
        internal static void OnClick(Button button, Action click)
        {
            NoKeys(button);
            button.onClick.AddListener(() =>
            {
                if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
                click();
            });
        }

        private static void NoKeys(Selectable s)
        {
            Navigation none = s.navigation;
            none.mode = Navigation.Mode.None;
            s.navigation = none;
        }

        private void Rule(float y)
        {
            RectTransform line = NewUi("Line", _content);
            Put(line, 10f, y, PageW - 42f, 1f);
            Image img = line.gameObject.AddComponent<Image>();
            Color c = HudKit.Accent;
            c.a = 0.3f;
            img.color = c;
            img.raycastTarget = false;
        }

        private static Image Picture(Transform parent, float x, float y, float size, Sprite sprite)
        {
            RectTransform rt = NewUi("Icon", parent);
            Put(rt, x, y, size, size);
            Image img = rt.gameObject.AddComponent<Image>();
            img.sprite = sprite;
            img.enabled = sprite != null || parent.name == "Slot";
            img.preserveAspect = true;
            img.raycastTarget = false;
            return img;
        }

        internal static RectTransform NewUi(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            return rt;
        }

        // Places a part by its top left corner, measured from its parent's top left corner.
        internal static void Put(RectTransform rt, float x, float y, float w, float h)
        {
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(w, h);
        }

        private static void Fill(RectTransform rt, float inset)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(inset, inset);
            rt.offsetMax = new Vector2(-inset, -inset);
        }

        private static TextMeshProUGUI Label(Transform parent, float x, float y, float w, float h, float size, TMP_FontAsset font,
            Color colour, TextAlignmentOptions align)
        {
            RectTransform rt = NewUi("Text", parent);
            var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            Put(rt, x, y, w, h);
            t.font = font;
            t.fontSize = size;
            t.color = colour;
            t.alignment = align;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.overflowMode = TextOverflowModes.Ellipsis;
            t.raycastTarget = false;
            return t;
        }
    }
}
