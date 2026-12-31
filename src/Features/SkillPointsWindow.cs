using System;
using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // Skill points, part 3: the hooks for the Skills window. The window itself is SkillPointsWindow, below.
    internal static partial class SkillPoints
    {
        private static bool _windowFailed;

        internal static bool OpenWindow()
        {
            if (_windowFailed) return false;
            try
            {
                SkillPointsWindow.Show();
                return true;
            }
            catch (Exception ex)
            {
                _windowFailed = true;   // don't leave half a window over the game
                SkillPointsWindow.Remove();
                Plugin.Log.LogError("SkillPoints: the window couldn't open, the game's own list is back until you restart.\n" + ex);
                return false;
            }
        }

        private static bool MayOpen()
        {
            Player p = Player.m_localPlayer;
            if (p == null || p.IsDead() || p.InCutscene() || p.IsTeleporting()) return false;
            if (Util.Typing() || Menu.IsVisible() || Minimap.IsOpen() || StoreGui.IsVisible()) return false;
            if (Hud.InRadial() || Hud.IsPieceSelectionVisible() || UnifiedPopup.IsVisible()) return false;
            if (TextViewer.instance != null && TextViewer.instance.IsVisible()) return false;
            // The cursor is in some other text box, like another mod's search field.
            GameObject on = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            TMP_InputField box = on != null ? on.GetComponent<TMP_InputField>() : null;
            return box == null || !box.isFocused;
        }

        [HarmonyPatch]
        private static class WindowPatches
        {
            private static readonly AccessTools.FieldRef<InventoryGui, float> CraftTimer =
                AccessTools.FieldRefAccess<InventoryGui, float>("m_craftTimer");

            // Runs every frame in a world, and does nothing unless the key was pressed.
            [HarmonyPatch(typeof(Hud), "Update")]
            [HarmonyPostfix]
            private static void CheckKey()
            {
                if (!Active || OpenKey.Value == KeyCode.None || !ZInput.GetKeyDown(OpenKey.Value, false)) return;
                if (SkillPointsWindow.BlocksInput || !MayOpen()) return;   // open already: the window handles the key itself
                OpenWindow();
            }

            // The Skills button in the inventory.
            [HarmonyPatch(typeof(InventoryGui), nameof(InventoryGui.OnOpenSkills))]
            [HarmonyPrefix]
            private static bool SkillsButton()
            {
                if (!Active || !ReplaceSkillsWindow.Value || Player.m_localPlayer == null) return true;
                return !OpenWindow();
            }

            // While the window is open the game must not react to keys. Walking, the hotbar, the map, the chat and the Esc menu
            // all ask this first ("is the player typing?"), so yes keeps them quiet. Also on the frame it closes.
            [HarmonyPatch(typeof(TextInput), nameof(TextInput.IsVisible))]
            [HarmonyPostfix]
            private static void Typing(ref bool __result) { if (SkillPointsWindow.BlocksInput) __result = true; }

            // The inventory doesn't ask, and would close on E, Tab and Esc. A craft that is running carries on.
            [HarmonyPatch(typeof(InventoryGui), "Update")]
            [HarmonyPrefix]
            private static bool InventoryWaits(InventoryGui __instance)
            {
                return !SkillPointsWindow.BlocksInput || CraftTimer(__instance) >= 0f;
            }

            // The mouse wheel scrolls the list, so the camera must not zoom with it.
            [HarmonyPatch(typeof(GameCamera), "UpdateCamera")]
            [HarmonyPrefix]
            private static void NoZoom(GameCamera __instance, out float __state)
            {
                __state = __instance.m_zoomSens;
                if (SkillPointsWindow.BlocksInput) __instance.m_zoomSens = 0f;
            }

            [HarmonyPatch(typeof(GameCamera), "UpdateCamera")]
            [HarmonyFinalizer]
            private static void ZoomBack(GameCamera __instance, float __state) { __instance.m_zoomSens = __state; }
        }
    }

    // The Skills window. Left: every skill with - and + buttons. Right: what the chosen skill does. Clicking + only plans a
    // rank: nothing is spent until you press Confirm, because points don't come back.
    internal class SkillPointsWindow : MonoBehaviour
    {
        private const float W = 1160f, H = 860f;        // in the pixels of a 1920x1080 screen
        private const float ListX = 44f, ListY = 206f, ListW = 690f, ListH = 536f, RowH = 50f;
        private const float SideX = 782f, SideW = 334f;

        private static readonly Color TextColor = new Color(0.93f, 0.91f, 0.86f);
        private static readonly Color Dim = new Color(0.66f, 0.7f, 0.75f);
        private static readonly Color Bad = new Color(1f, 0.42f, 0.4f);

        private static SkillPointsWindow _me;
        private static int _closedFrame = -10;

        internal static bool IsOpen { get { return _me != null && _me._open; } }
        internal static bool BlocksInput { get { return IsOpen || Time.frameCount - _closedFrame <= 1; } }

        private class Row
        {
            public Skills.SkillDef Def;
            public string Name;
            public Image Plate;
            public TextMeshProUGUI Rank, Price;
            public RectTransform Now, Planned;
            public Button Less, More, Five;
        }

        private bool _open, _ornate;
        private float _nextDraw;
        private string _answer = "";
        private Canvas _canvas;
        private RectTransform _window, _content;
        private TMP_FontAsset _font, _titleFont;
        private TextMeshProUGUI _points, _xpText, _total, _name, _ranks, _about, _effect;
        private RectTransform _xpBar;
        private Image _icon;
        private Button _confirm, _clear;
        private int _chosen;
        private readonly List<Row> _rows = new List<Row>();
        private readonly Dictionary<Skills.SkillType, int> _plan = new Dictionary<Skills.SkillType, int>();

        // ---------------------------------------------------------------- open and close

        internal static void Show()
        {
            if (_me != null && _me._ornate != MenuColors.IsOrnate) Remove();   // the look was changed in the settings
            if (_me == null)
            {
                _me = new GameObject("TheGodsForgotten_SkillPoints", typeof(RectTransform)).AddComponent<SkillPointsWindow>();
                _me.Build();
            }
            _me.Open();
        }

        internal static void Remove()
        {
            if (_me != null) Destroy(_me.gameObject);
            _me = null;
        }

        private void Open()
        {
            _plan.Clear();
            _answer = "";
            MakeRows();
            _window.parent.gameObject.SetActive(true);
            _canvas.sortingOrder = FrontOrder();
            FitScreen();
            UITooltip.HideTooltip();
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
            Draw();
            _open = true;
        }

        private void Close()
        {
            if (!_open) return;
            _open = false;
            _closedFrame = Time.frameCount;
            _plan.Clear();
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
            float size = Mathf.Min(screen * SkillPoints.WindowScale.Value, Screen.width / (W + 20f), Screen.height / (H + 20f));
            if (!Mathf.Approximately(_canvas.scaleFactor, size)) _canvas.scaleFactor = size;
        }

        private void Update()
        {
            if (!_open) return;
            Player p = Player.m_localPlayer;
            if (!SkillPoints.Active || p == null || p.IsDead() || p.IsTeleporting() || p.InCutscene()) { Close(); return; }
            FitScreen();
            if (global::Console.IsVisible()) return;   // the F5 console is on top
            if (ZInput.GetKeyDown(KeyCode.Escape, false) || ZInput.GetButtonDown("JoyButtonB") ||
                (SkillPoints.OpenKey.Value != KeyCode.None && ZInput.GetKeyDown(SkillPoints.OpenKey.Value, false)))
            {
                Close();
                return;
            }
            // Controller: up and down choose a skill, left and right plan ranks, X confirms.
            if (ZInput.GetButtonDown("JoyDPadUp")) Choose(_chosen - 1, true);
            if (ZInput.GetButtonDown("JoyDPadDown")) Choose(_chosen + 1, true);
            if (ZInput.GetButtonDown("JoyDPadLeft")) Plan(_chosen, -1);
            if (ZInput.GetButtonDown("JoyDPadRight")) Plan(_chosen, 1);
            if (ZInput.GetButtonDown("JoyButtonX")) Confirm();
            if (Time.unscaledTime >= _nextDraw) Draw();   // experience can still come in, from a ship under way for example
        }

        // ---------------------------------------------------------------- choosing and planning

        private void Choose(int row, bool scroll)
        {
            if (_rows.Count == 0) return;
            _chosen = Mathf.Clamp(row, 0, _rows.Count - 1);
            if (scroll)
            {
                float top = _chosen * RowH, y = _content.anchoredPosition.y;
                _content.anchoredPosition = new Vector2(0f, Mathf.Clamp(y, top + RowH - ListH, top));
            }
            Draw();
        }

        private int Planned(Skills.SkillType type)
        {
            int n;
            return _plan.TryGetValue(type, out n) ? n : 0;
        }

        private int PlannedCost(Player p)
        {
            int sum = 0;
            foreach (KeyValuePair<Skills.SkillType, int> r in _plan) sum += SkillPoints.Cost(SkillPoints.Level(p, r.Key), r.Value);
            return sum;
        }

        // Plans up to "step" more ranks: as many as the points and the skill's maximum allow.
        private void Plan(int index, int step)
        {
            Player p = Player.m_localPlayer;
            if (p == null || index < 0 || index >= _rows.Count) return;
            _chosen = index;
            _answer = "";
            Skills.SkillType type = _rows[index].Def.m_skill;
            float level = SkillPoints.Level(p, type);
            int have = SkillPoints.Read(p).Points, n = Planned(type);
            if (step < 0) n = Mathf.Max(0, n + step);
            else
            {
                int left = have - PlannedCost(p);
                for (; step > 0 && n < SkillPoints.RanksLeft(level); step--)
                {
                    int price = SkillPoints.Cost(level, n + 1) - SkillPoints.Cost(level, n);
                    if (price > left) { _answer = "Not enough points."; break; }
                    left -= price;
                    n++;
                }
            }
            if (n == 0) _plan.Remove(type);
            else _plan[type] = n;
            Draw();
        }

        private void Confirm()
        {
            Player p = Player.m_localPlayer;
            if (p == null || _plan.Count == 0) return;
            string why = SkillPoints.Buy(p, _plan);
            if (why == null)
            {
                _plan.Clear();
                p.OnSkillLevelup(Skills.SkillType.None, 0f);   // the game's level-up glow and sound
            }
            _answer = why ?? "Done!";
            Draw();
        }

        // ---------------------------------------------------------------- drawing

        private void Draw()
        {
            _nextDraw = Time.unscaledTime + 0.5f;
            Player p = Player.m_localPlayer;
            if (p == null) return;
            SkillPoints.Purse purse = SkillPoints.Read(p);
            float full = SkillPoints.XpPerPoint.Value;
            int cost = PlannedCost(p), left = purse.Points - cost;
            Write(_points, "Skill points: " + purse.Points);
            Write(_xpText, "Experience  " + Mathf.FloorToInt(purse.Xp) + " / " + Mathf.RoundToInt(full));
            Put(_xpBar, 2f, 2f, (ListW - 4f) * Mathf.Clamp01(purse.Xp / full), 14f);

            for (int i = 0; i < _rows.Count; i++)
            {
                Row row = _rows[i];
                Skills.SkillType type = row.Def.m_skill;
                float level = SkillPoints.Level(p, type);
                int plan = Planned(type), rank = Mathf.FloorToInt(level);
                bool max = SkillPoints.RanksLeft(level) <= plan;
                int price = max ? 0 : SkillPoints.Cost(level, plan + 1) - SkillPoints.Cost(level, plan);
                Write(row.Rank, plan > 0 ? rank + " > " + (rank + plan) : rank.ToString());
                row.Rank.color = plan > 0 ? HudKit.Accent : TextColor;
                Write(row.Price, max ? "max" : price == 1 ? "1 point" : price + " points");
                row.Price.color = !max && price > left ? Bad : Dim;
                Put(row.Now, 0f, 0f, 190f * level / 100f, 6f);
                Put(row.Planned, 0f, 0f, 190f * Mathf.Min(100f, level + plan) / 100f, 6f);
                row.Less.interactable = plan > 0;
                row.More.interactable = row.Five.interactable = !max && price <= left;
                Color a = HudKit.Accent;
                row.Plate.color = i == _chosen ? new Color(a.r, a.g, a.b, 0.16f) : new Color(1f, 1f, 1f, i % 2 == 0 ? 0.04f : 0f);
            }

            _confirm.interactable = cost > 0 && left >= 0;
            _clear.interactable = _plan.Count > 0;
            Write(_total, cost > 0 ? "Cost: " + SkillPoints.PointsText(cost) + ", " + left + " left. " + _answer :
                _answer.Length > 0 ? _answer : purse.Points > 0 ? "Click + to plan ranks, then Confirm." : "Everything you do gives experience.");
            DrawSide(p);
        }

        private void DrawSide(Player p)
        {
            if (_chosen >= _rows.Count) return;
            Row row = _rows[_chosen];
            float level = SkillPoints.Level(p, row.Def.m_skill);
            int rank = Mathf.FloorToInt(level), plan = Planned(row.Def.m_skill);
            int then = Mathf.Min((int)Skills.c_MaxSkillLevel, rank + Mathf.Max(1, plan));
            _icon.sprite = row.Def.m_icon;
            _icon.enabled = row.Def.m_icon != null;
            Write(_name, row.Name);
            int bonus = Mathf.RoundToInt(p.GetSkills().GetSkillLevel(row.Def.m_skill)) - rank;
            Write(_ranks, "Rank " + rank + " of " + (int)Skills.c_MaxSkillLevel + (bonus != 0 ? " (" + bonus.ToString("+0;-0") + " from gear and effects)" : ""));
            Write(_about, Localization.instance.Localize(row.Def.m_description));
            string effect = Effect(row.Def.m_skill, rank);
            string text = "";
            if (then > rank)
            {
                text = "To rank " + then + ": " + SkillPoints.PointsText(SkillPoints.Cost(level, then - rank)) + ".";
                if (effect != null) text += "\n\n" + effect + " now, " + Effect(row.Def.m_skill, then) + " at rank " + then + ".";
            }
            else text = "This skill is at its highest rank." + (effect != null ? "\n\n" + effect + "." : "");
            Write(_effect, text);
        }

        // Weapons: a hit does a random part of the weapon's damage, and skill moves that range up (Skills.GetRandomSkillRange).
        private static string Effect(Skills.SkillType type, int rank)
        {
            switch (type)
            {
                case Skills.SkillType.Swords: case Skills.SkillType.Knives: case Skills.SkillType.Clubs: case Skills.SkillType.Polearms:
                case Skills.SkillType.Spears: case Skills.SkillType.Axes: case Skills.SkillType.Bows: case Skills.SkillType.Crossbows:
                case Skills.SkillType.Unarmed: case Skills.SkillType.ElementalMagic: case Skills.SkillType.Pickaxes: case Skills.SkillType.WoodCutting:
                    float middle = Mathf.Lerp(0.4f, 1f, rank / 100f);
                    return Mathf.RoundToInt(Mathf.Clamp01(middle - 0.15f) * 100f) + " to " + Mathf.RoundToInt(Mathf.Clamp01(middle + 0.15f) * 100f) + "% damage";
                default: return null;
            }
        }

        // Setting a text makes the game lay out its letters again, so only when it changed.
        private static void Write(TextMeshProUGUI label, string text) { if (label.text != text) label.text = text; }

        // ---------------------------------------------------------------- building the window

        private void Build()
        {
            TMP_Text source = Minimap.instance != null ? Minimap.instance.m_biomeNameSmall : null;
            if (source == null && Hud.instance != null) source = Hud.instance.m_healthText;
            if (source == null || source.font == null) throw new Exception("the game's font isn't there");
            _font = _titleFont = source.font;
            foreach (TMP_FontAsset f in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
                if (f.name.IndexOf("Norse", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    _titleFont = f;
                    if (f.name.IndexOf("Bold", StringComparison.OrdinalIgnoreCase) >= 0) break;
                }
            _ornate = MenuColors.IsOrnate;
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
            shade.anchorMin = Vector2.zero;
            shade.anchorMax = Vector2.one;
            shade.offsetMin = shade.offsetMax = Vector2.zero;
            shade.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.45f);

            _window = NewUi("Window", shade);
            _window.anchorMin = _window.anchorMax = _window.pivot = new Vector2(0.5f, 0.5f);
            _window.sizeDelta = new Vector2(W, H);
            MenuColors.StylePanel(_window.gameObject.AddComponent<Image>(), true);
            Label(_window, 0f, 18f, W, 50f, 40f, _titleFont, accent, TextAlignmentOptions.Center).text = "Skills";
            MenuColors.AddTitleDivider(_window, 0f, H / 2f - 84f, 520f);
            MenuColors.AddSectionOutline(_window, "TheGodsForgotten_SectionList", Section(32f, 194f, 720f, 560f));
            MenuColors.AddSectionOutline(_window, "TheGodsForgotten_SectionSkill", Section(764f, 194f, 364f, 560f));
            SmallButton(_window, "X", W - 68f, 30f, 38f, 38f, 20f, Close);

            // The experience bar.
            _points = Label(_window, ListX, 108f, 400f, 40f, 28f, _titleFont, accent, TextAlignmentOptions.MidlineLeft);
            _xpText = Label(_window, ListX + 390f, 112f, 300f, 34f, 19f, _font, TextColor, TextAlignmentOptions.MidlineRight);
            RectTransform bar = NewUi("Experience", _window);
            Put(bar, ListX, 154f, ListW, 18f);
            Plain(bar, new Color(0f, 0f, 0f, 0.6f));
            _xpBar = NewUi("Fill", bar);
            Plain(_xpBar, accent);

            // The list.
            RectTransform view = NewUi("List", _window);
            Put(view, ListX, ListY, ListW, ListH);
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
            scroll.verticalScrollbar = MakeScrollbar(view, ListW - 10f, 2f, 8f, ListH - 4f);
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;

            // The chosen skill.
            RectTransform slot = NewUi("Slot", _window);
            Put(slot, SideX, 212f, 80f, 80f);
            Image box = slot.gameObject.AddComponent<Image>();
            MenuColors.StyleSlotBox(box);
            box.raycastTarget = false;
            _icon = Picture(slot, 8f, 8f, 64f);
            _name = Label(_window, SideX + 92f, 212f, SideW - 92f, 44f, 28f, _titleFont, accent, TextAlignmentOptions.MidlineLeft);
            _name.enableAutoSizing = true;
            _name.fontSizeMin = 15f;
            _name.fontSizeMax = 28f;
            _ranks = Label(_window, SideX + 92f, 256f, SideW - 92f, 40f, 16f, _font, TextColor, TextAlignmentOptions.TopLeft);
            _about = Label(_window, SideX, 312f, SideW, 200f, 18f, _font, Dim, TextAlignmentOptions.TopLeft);
            _effect = Label(_window, SideX, 520f, SideW, 220f, 18f, _font, TextColor, TextAlignmentOptions.TopLeft);
            foreach (TextMeshProUGUI t in new[] { _ranks, _about, _effect }) t.textWrappingMode = TextWrappingModes.Normal;

            // Below: what it costs, and yes or no.
            _total = Label(_window, ListX, 774f, 600f, 44f, 20f, _font, TextColor, TextAlignmentOptions.MidlineLeft);
            _clear = SmallButton(_window, "Clear", W - 444f, 774f, 130f, 44f, 20f, () => { _plan.Clear(); _answer = ""; Draw(); });
            _confirm = SmallButton(_window, "Confirm", W - 304f, 774f, 260f, 44f, 22f, Confirm);
        }

        private void MakeRows()
        {
            _rows.Clear();
            for (int i = _content.childCount - 1; i >= 0; i--)
            {
                GameObject old = _content.GetChild(i).gameObject;
                old.SetActive(false);   // Destroy waits until the end of the frame
                Destroy(old);
            }
            foreach (Skills.SkillDef def in SkillPoints.AllSkills(Player.m_localPlayer))
            {
                int index = _rows.Count;
                var row = new Row { Def = def };
                row.Name = Localization.instance.Localize("$skill_" + def.m_skill.ToString().ToLower());   // as the game does it
                RectTransform rt = NewUi("Skill", _content);
                Put(rt, 0f, index * RowH, ListW - 16f, RowH - 2f);
                row.Plate = rt.gameObject.AddComponent<Image>();
                Button pick = rt.gameObject.AddComponent<Button>();
                pick.transition = Selectable.Transition.None;
                OnClick(pick, () => Choose(index, false));
                Image icon = Picture(rt, 6f, 4f, 40f);
                icon.sprite = def.m_icon;
                icon.enabled = def.m_icon != null;
                Label(rt, 56f, 4f, 200f, 28f, 19f, _font, TextColor, TextAlignmentOptions.MidlineLeft).text = row.Name;
                RectTransform bar = NewUi("Bar", rt);
                Put(bar, 56f, 35f, 190f, 6f);
                Plain(bar, new Color(0f, 0f, 0f, 0.6f));
                row.Planned = NewUi("Planned", bar);
                Plain(row.Planned, Color.white);
                row.Now = NewUi("Now", bar);
                Plain(row.Now, HudKit.Accent);
                row.Rank = Label(rt, 262f, 0f, 120f, RowH - 2f, 21f, _font, TextColor, TextAlignmentOptions.Midline);
                row.Price = Label(rt, 386f, 0f, 92f, RowH - 2f, 16f, _font, Dim, TextAlignmentOptions.MidlineRight);
                row.Less = SmallButton(rt, "-", 494f, 7f, 48f, 34f, 22f, () => Plan(index, -1));
                row.More = SmallButton(rt, "+", 548f, 7f, 48f, 34f, 22f, () => Plan(index, 1));
                row.Five = SmallButton(rt, "+5", 602f, 7f, 56f, 34f, 19f, () => Plan(index, 5));
                _rows.Add(row);
            }
            _content.sizeDelta = new Vector2(0f, _rows.Count * RowH);
            _chosen = Mathf.Clamp(_chosen, 0, Mathf.Max(0, _rows.Count - 1));
        }

        // AddSectionOutline measures from the middle of the window.
        private static Rect Section(float x, float y, float w, float h) { return new Rect(x - W / 2f, H / 2f - y - h, w, h); }

        private static void Plain(RectTransform rt, Color colour)
        {
            Image img = rt.gameObject.AddComponent<Image>();
            img.color = colour;
            img.raycastTarget = false;
        }

        private static Scrollbar MakeScrollbar(Transform parent, float x, float y, float w, float h)
        {
            RectTransform bar = NewUi("Scrollbar", parent);
            Put(bar, x, y, w, h);
            bar.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.45f);
            RectTransform handle = NewUi("Handle", bar);
            handle.offsetMin = handle.offsetMax = Vector2.zero;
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

        // After a click nothing stays selected, or Space and Enter would press the same button again.
        private static void OnClick(Button button, Action click)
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

        private static Image Picture(Transform parent, float x, float y, float size)
        {
            RectTransform rt = NewUi("Icon", parent);
            Put(rt, x, y, size, size);
            Image img = rt.gameObject.AddComponent<Image>();
            img.preserveAspect = true;
            img.raycastTarget = false;
            return img;
        }

        private static RectTransform NewUi(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            return rt;
        }

        // Places a part by its top left corner, measured from its parent's top left corner.
        private static void Put(RectTransform rt, float x, float y, float w, float h)
        {
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(w, h);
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
