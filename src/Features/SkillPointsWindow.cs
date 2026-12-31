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

    // The Skills window, after ChatGPT's design (workshop issue 57). Top: the experience bar and your points. Left: the skills,
    // in groups. Right: the chosen skill, its rank now and after, and what that costs. +1 and +5 only plan ranks: nothing is
    // spent until you press Confirm, because points don't come back.
    internal class SkillPointsWindow : MonoBehaviour
    {
        private const float W = 1600f, H = 970f;        // in the pixels of a 1920x1080 screen
        private const float ListX = 74f, ListY = 408f, ListW = 818f, ListH = 382f, RowH = 55f;
        private const float SideX = 953f, SideW = 556f;

        private static readonly Color TextColor = new Color(0.93f, 0.94f, 0.95f);
        private static readonly Color Dim = new Color(0.66f, 0.7f, 0.75f);
        private static readonly Color BarColor = new Color(0.36f, 0.49f, 0.6f);

        private static SkillPointsWindow _me;
        private static int _closedFrame = -10;

        internal static bool IsOpen { get { return _me != null && _me._open; } }
        internal static bool BlocksInput { get { return IsOpen || Time.frameCount - _closedFrame <= 1; } }

        // The groups are only for finding a skill quickly. Skills from other mods are under All.
        private enum Group { All, Combat, Survival, Crafting, Magic }

        private static Group GroupOf(Skills.SkillType type)
        {
            switch (type)
            {
                case Skills.SkillType.ElementalMagic: case Skills.SkillType.BloodMagic: return Group.Magic;
                case Skills.SkillType.Crafting: case Skills.SkillType.Cooking: case Skills.SkillType.Farming:
                case Skills.SkillType.WoodCutting: case Skills.SkillType.Pickaxes: return Group.Crafting;
                case Skills.SkillType.Run: case Skills.SkillType.Jump: case Skills.SkillType.Sneak: case Skills.SkillType.Swim:
                case Skills.SkillType.Fishing: case Skills.SkillType.Dodge: case Skills.SkillType.Ride: return Group.Survival;
                case Skills.SkillType.Swords: case Skills.SkillType.Knives: case Skills.SkillType.Clubs: case Skills.SkillType.Polearms:
                case Skills.SkillType.Spears: case Skills.SkillType.Blocking: case Skills.SkillType.Axes: case Skills.SkillType.Bows:
                case Skills.SkillType.Crossbows: case Skills.SkillType.Unarmed: return Group.Combat;
                default: return Group.All;
            }
        }

        private class Row
        {
            public Skills.SkillDef Def;
            public Button Button;
            public TextMeshProUGUI Name, Rank;
            public RectTransform Bar;
            public GameObject Mark;
        }

        // One of the two big buttons, "+1 rank" and "+5 ranks".
        private class Step
        {
            public int Ranks;
            public Button Button;
            public TextMeshProUGUI Title, Price;
        }

        private class Tier
        {
            public Image Plate;
            public TextMeshProUGUI Ranks, Price;
        }

        private bool _open, _ornate;
        private float _nextDraw;
        private string _answer = "";
        private Canvas _canvas;
        private RectTransform _window, _content;
        private TMP_FontAsset _font, _titleFont;
        private TextMeshProUGUI _who, _xpText, _xpLeft, _points, _name, _kind, _now, _then, _about, _effect, _result, _rune;
        private RectTransform _xpBar;
        private Image _icon;
        private Button _confirm, _cancel;
        private Group _group = Group.All;
        private Skills.SkillType _chosen = Skills.SkillType.None;
        private int _plan;                               // ranks planned for the chosen skill
        private int _shownRank, _shownCost;              // what the window says the plan starts from and costs
        private readonly List<Row> _rows = new List<Row>();
        private readonly List<Step> _steps = new List<Step>();
        private readonly List<Tier> _tiers = new List<Tier>();
        private readonly List<KeyValuePair<Group, Button>> _groups = new List<KeyValuePair<Group, Button>>();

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
            Forget();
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
            Forget();
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
            _window.parent.gameObject.SetActive(false);
        }

        // Drops what was planned. Nothing was spent yet.
        private void Forget() { _plan = 0; _answer = ""; }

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
            // Controller: up and down choose a skill, left and right plan ranks, X confirms, the shoulder buttons change group.
            if (ZInput.GetButtonDown("JoyDPadUp")) Move(-1);
            if (ZInput.GetButtonDown("JoyDPadDown")) Move(1);
            if (ZInput.GetButtonDown("JoyDPadLeft") && _plan > 0) { _plan--; _answer = ""; Draw(); }
            if (ZInput.GetButtonDown("JoyDPadRight")) Plan(1);
            if (ZInput.GetButtonDown("JoyTabLeft")) ShowGroup((Group)(((int)_group + 4) % 5));
            if (ZInput.GetButtonDown("JoyTabRight")) ShowGroup((Group)(((int)_group + 1) % 5));
            if (ZInput.GetButtonDown("JoyButtonX")) Confirm();
            if (Time.unscaledTime >= _nextDraw) Draw();   // experience can still come in, from a ship under way for example
        }

        // ---------------------------------------------------------------- choosing and planning

        private void ShowGroup(Group group)
        {
            _group = group;
            Forget();
            MakeRows();
            Draw();
        }

        private void Choose(Skills.SkillType type)
        {
            if (_chosen != type) Forget();
            _chosen = type;
            Draw();
        }

        private void Move(int step)
        {
            if (_rows.Count == 0) return;
            int i = Mathf.Clamp(_rows.FindIndex(r => r.Def.m_skill == _chosen) + step, 0, _rows.Count - 1);
            float top = i * RowH;
            _content.anchoredPosition = new Vector2(0f, Mathf.Clamp(_content.anchoredPosition.y, top + RowH - ListH, top));
            Choose(_rows[i].Def.m_skill);
        }

        // Why this many more ranks can't be planned now, or null. Never quietly fewer than the button says.
        private string WhyNot(Player p, int more)
        {
            float level = SkillPoints.Level(p, _chosen);
            if (SkillPoints.RanksLeft(level) < _plan + more) return SkillPoints.RanksLeft(level) <= _plan ? "highest rank" : "too close to 100";
            return SkillPoints.Cost(level, _plan + more) > SkillPoints.Read(p).Points ? "not enough" : null;
        }

        private void Plan(int more)
        {
            Player p = Player.m_localPlayer;
            if (p == null || _rows.Count == 0 || WhyNot(p, more) != null) return;
            _plan += more;
            _answer = "";
            Draw();
        }

        private void Confirm()
        {
            Player p = Player.m_localPlayer;
            if (p == null || _plan == 0) return;
            float level = SkillPoints.Level(p, _chosen);
            if (Mathf.FloorToInt(level) != _shownRank || SkillPoints.Cost(level, _plan) != _shownCost)
            {
                // The rank or the prices changed since the window was drawn. Never spend another amount than it showed.
                _plan = 0;
                _answer = "The price changed. Please choose again.";
                Draw();
                return;
            }
            string why = SkillPoints.Buy(p, new Dictionary<Skills.SkillType, int> { { _chosen, _plan } });
            if (why == null) p.OnSkillLevelup(_chosen, 0f);   // the game's level-up glow and sound
            _plan = 0;
            _answer = why ?? "Done!";
            Draw();
        }

        // ---------------------------------------------------------------- drawing

        private void Draw()
        {
            _nextDraw = Time.unscaledTime + 0.5f;
            Player p = Player.m_localPlayer;
            if (p == null) return;
            Color accent = HudKit.Accent;
            SkillPoints.Purse purse = SkillPoints.Read(p);
            float full = SkillPoints.XpPerPoint.Value;
            Write(_who, p.GetPlayerName());
            Write(_xpText, Mathf.FloorToInt(purse.Xp) + " / " + Mathf.RoundToInt(full) + " XP");
            Write(_xpLeft, Mathf.Max(1, Mathf.CeilToInt(full - purse.Xp)) + " XP to next point");
            Put(_xpBar, 3f, 3f, 940f * Mathf.Clamp01(purse.Xp / full), 18f);
            Write(_points, purse.Points.ToString());
            int gift = Runestones.PointsNow;
            Write(_rune, gift > 0 ? "A new runestone gives " + SkillPoints.PointsText(gift) + ", once per character. Stones you have read stay read." :
                "Runestones give no skill points with your settings.");

            foreach (KeyValuePair<Group, Button> g in _groups)
                g.Value.GetComponentInChildren<TextMeshProUGUI>().color = g.Key == _group ? accent : TextColor;
            foreach (Row row in _rows)
            {
                bool on = row.Def.m_skill == _chosen;
                float level = SkillPoints.Level(p, row.Def.m_skill);
                Write(row.Rank, Mathf.FloorToInt(level).ToString());
                row.Rank.color = on ? accent : TextColor;
                Put(row.Bar, 0f, 0f, 250f * Mathf.Clamp01(level / 100f), 11f);
                row.Bar.GetComponent<Image>().color = on ? accent : BarColor;
                if (row.Mark.activeSelf != on) row.Mark.SetActive(on);
                ColorBlock cb = row.Button.colors;
                cb.normalColor = cb.selectedColor = on ? new Color(accent.r, accent.g, accent.b, 0.2f) : new Color(1f, 1f, 1f, 0.05f);
                cb.highlightedColor = on ? new Color(accent.r, accent.g, accent.b, 0.28f) : new Color(1f, 1f, 1f, 0.13f);
                cb.pressedColor = cb.highlightedColor;
                row.Button.colors = cb;
            }
            DrawSide(p, purse.Points);
        }

        private void DrawSide(Player p, int points)
        {
            Row row = _rows.Find(r => r.Def.m_skill == _chosen);
            if (row == null) return;
            Color accent = HudKit.Accent;
            float level = SkillPoints.Level(p, _chosen);
            int rank = Mathf.FloorToInt(level), left = SkillPoints.RanksLeft(level);
            int then = rank + Mathf.Min(left, Mathf.Max(1, _plan));
            _icon.sprite = row.Def.m_icon;
            _icon.enabled = row.Def.m_icon != null;
            Write(_name, row.Name.text);
            Group kind = GroupOf(_chosen);
            int bonus = Mathf.RoundToInt(p.GetSkills().GetSkillLevel(_chosen)) - rank;
            Write(_kind, (kind == Group.All ? "Skill from another mod" : kind + " skill") +
                (bonus != 0 ? ", " + bonus.ToString("+0;-0") + " now from gear and effects" : ""));
            Write(_now, rank + "<size=22><color=#A8B3BF> / 100</color></size>");
            Write(_then, left == 0 ? "max" : then + "<size=22><color=#A8B3BF> / 100</color></size>");
            Write(_about, Localization.instance.Localize(row.Def.m_description));
            string effect = Effect(_chosen, rank);
            Write(_effect, effect == null ? "" : left == 0 ? effect + "." : effect + " now, " + Effect(_chosen, then) + " at rank " + then + ".");

            foreach (Step step in _steps)
            {
                string why = WhyNot(p, step.Ranks);
                step.Button.interactable = why == null;
                step.Title.color = why == null ? TextColor : Dim;
                step.Price.color = why == null ? accent : Dim;
                bool fits = left >= _plan + step.Ranks;
                int price = fits ? SkillPoints.Cost(level, _plan + step.Ranks) - SkillPoints.Cost(level, _plan) : 0;
                Write(step.Price, !fits ? why : (price == 1 ? "1 point" : price + " points") + (why != null ? ", " + why : ""));
            }

            int cost = SkillPoints.Cost(level, _plan);
            _shownRank = rank;
            _shownCost = cost;
            _confirm.interactable = _plan > 0 && cost <= points;
            _cancel.interactable = _plan > 0;
            Write(_result, _plan > 0 ? "Rank " + rank + " to " + then + " for " + (cost == 1 ? "1 point" : cost + " points") : _answer.Length > 0 ? _answer :
                points > 0 ? "Points you spend don't come back." : "Everything you do gives experience.");

            // The price list, with the part you are in lit up.
            int low = Mathf.Min(100, SkillPoints.LowUntil.Value), middle = Mathf.Clamp(SkillPoints.MiddleUntil.Value, low, 100);
            int next = Mathf.Min(100, rank + _plan + 1);
            DrawTier(_tiers[0], 1, low, SkillPoints.LowCost.Value, next);
            DrawTier(_tiers[1], low + 1, middle, SkillPoints.MiddleCost.Value, next);
            DrawTier(_tiers[2], middle + 1, 100, SkillPoints.HighCost.Value, next);
        }

        private static void DrawTier(Tier tier, int from, int to, int price, int next)
        {
            bool any = from <= to, on = any && next >= from && next <= to;
            Color a = HudKit.Accent;
            tier.Plate.color = on ? new Color(a.r, a.g, a.b, 0.25f) : new Color(1f, 1f, 1f, 0.05f);
            tier.Ranks.color = on ? a : TextColor;
            Write(tier.Ranks, any ? from + " to " + to : "-");
            Write(tier.Price, !any ? "" : price == 1 ? "1 point" : price + " points");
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
            Outline("Xp", 58f, 138f, 1022f, 138f);
            Outline("Points", 1099f, 138f, 440f, 138f);
            Outline("List", 58f, 298f, 849f, 530f);
            Outline("Skill", 923f, 298f, 616f, 530f);
            Outline("Rune", 58f, 848f, 1481f, 70f);

            // The title line, with the character's name at its end.
            Label(_window, 62f, 48f, 300f, 24f, 16f, _font, Dim, TextAlignmentOptions.MidlineLeft).text = "The Gods Forgotten";
            Label(_window, 62f, 70f, 200f, 56f, 48f, _titleFont, TextColor, TextAlignmentOptions.MidlineLeft).text = "Skills";
            RectTransform line = NewUi("Line", _window);
            Put(line, 262f, 98f, 940f, 2f);
            Plain(line, new Color(accent.r, accent.g, accent.b, 0.4f));
            Diamond(_window, 262f, 99f, 10f, accent);
            Diamond(_window, 1202f, 99f, 10f, accent);
            _who = Label(_window, 1220f, 80f, 250f, 38f, 20f, _font, Dim, TextAlignmentOptions.MidlineLeft);
            SmallButton(_window, "X", 1488f, 62f, 48f, 48f, 24f, Close);

            // Experience and points.
            Label(_window, 93f, 154f, 500f, 36f, 26f, _titleFont, TextColor, TextAlignmentOptions.MidlineLeft).text = "Adventurer experience";
            _xpText = Label(_window, 740f, 154f, 300f, 36f, 21f, _font, accent, TextAlignmentOptions.MidlineRight);
            RectTransform bar = NewUi("Experience", _window);
            Put(bar, 93f, 197f, 946f, 24f);
            Plain(bar, new Color(0f, 0f, 0f, 0.65f));
            _xpBar = NewUi("Fill", bar);
            Plain(_xpBar, accent);
            Label(_window, 93f, 228f, 600f, 32f, 18f, _font, Dim, TextAlignmentOptions.MidlineLeft).text = "Everything you do in the world gives experience.";
            _xpLeft = Label(_window, 740f, 228f, 300f, 32f, 18f, _font, Dim, TextAlignmentOptions.MidlineRight);
            Diamond(_window, 1170f, 207f, 48f, accent);
            Diamond(_window, 1170f, 207f, 40f, new Color(0.08f, 0.11f, 0.14f));
            Diamond(_window, 1170f, 207f, 18f, accent);
            Label(_window, 1226f, 154f, 300f, 34f, 20f, _font, Dim, TextAlignmentOptions.MidlineLeft).text = "Skill points to spend";
            _points = Label(_window, 1226f, 190f, 290f, 62f, 52f, _font, accent, TextAlignmentOptions.MidlineLeft);

            // The list.
            Label(_window, 80f, 310f, 400f, 36f, 24f, _titleFont, TextColor, TextAlignmentOptions.MidlineLeft).text = "Your skills";
            Label(_window, 700f, 310f, 180f, 36f, 17f, _font, Dim, TextAlignmentOptions.MidlineRight).text = "Rank / 100";
            float x = ListX;
            foreach (Group g in new[] { Group.All, Group.Combat, Group.Survival, Group.Crafting, Group.Magic })
            {
                Group mine = g;
                float w = g == Group.All ? 108f : 146f;
                _groups.Add(new KeyValuePair<Group, Button>(g, SmallButton(_window, g.ToString(), x, 352f, w, 42f, 18f, () => ShowGroup(mine))));
                x += w + 7f;
            }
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
            scroll.verticalScrollbar = MakeScrollbar(view, ListW - 8f, 2f, 8f, ListH - 4f);
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            Label(_window, 80f, 794f, 800f, 28f, 16f, _font, Dim, TextAlignmentOptions.MidlineLeft).text = "All skills share the experience above.";

            // The chosen skill.
            RectTransform slot = NewUi("Slot", _window);
            Put(slot, SideX, 316f, 72f, 72f);
            Image box = slot.gameObject.AddComponent<Image>();
            MenuColors.StyleSlotBox(box);
            box.raycastTarget = false;
            _icon = Picture(slot, 8f, 8f, 56f);
            _name = Label(_window, SideX + 88f, 314f, SideW - 88f, 44f, 34f, _titleFont, TextColor, TextAlignmentOptions.MidlineLeft);
            _name.enableAutoSizing = true;
            _name.fontSizeMin = 16f;
            _name.fontSizeMax = 34f;
            _kind = Label(_window, SideX + 88f, 358f, SideW - 88f, 28f, 17f, _font, Dim, TextAlignmentOptions.MidlineLeft);
            RectTransform rule = NewUi("Line", _window);
            Put(rule, SideX, 400f, SideW, 1f);
            Plain(rule, new Color(accent.r, accent.g, accent.b, 0.35f));
            Label(_window, SideX, 410f, 200f, 26f, 17f, _font, Dim, TextAlignmentOptions.MidlineLeft).text = "Rank now";
            Label(_window, SideX + 340f, 410f, 200f, 26f, 17f, _font, Dim, TextAlignmentOptions.MidlineLeft).text = "Rank after";
            _now = Label(_window, SideX, 436f, 210f, 58f, 50f, _font, TextColor, TextAlignmentOptions.MidlineLeft);
            _then = Label(_window, SideX + 340f, 436f, 216f, 58f, 50f, _font, accent, TextAlignmentOptions.MidlineLeft);
            Arrow(SideX + 234f, 466f, accent);
            _about = Label(_window, SideX, 500f, SideW, 48f, 18f, _font, TextColor, TextAlignmentOptions.TopLeft);
            _about.textWrappingMode = TextWrappingModes.Normal;
            _about.enableAutoSizing = true;
            _about.fontSizeMin = 12f;
            _about.fontSizeMax = 18f;
            _effect = Label(_window, SideX, 550f, SideW, 26f, 17f, _font, Dim, TextAlignmentOptions.MidlineLeft);

            MakeStep("+1 rank", 1, SideX);
            MakeStep("+5 ranks", 5, SideX + 283f);
            _result = Label(_window, SideX, 662f, 286f, 42f, 17f, _font, TextColor, TextAlignmentOptions.MidlineLeft);
            _result.enableAutoSizing = true;
            _result.fontSizeMin = 11f;
            _result.fontSizeMax = 17f;
            _result.textWrappingMode = TextWrappingModes.Normal;
            _cancel = SmallButton(_window, "Cancel", SideX + 292f, 662f, 104f, 42f, 18f, () => { Forget(); Draw(); });
            _confirm = SmallButton(_window, "Confirm", SideX + 402f, 662f, 154f, 42f, 20f, Confirm);

            Label(_window, SideX, 716f, SideW, 28f, 17f, _font, Dim, TextAlignmentOptions.MidlineLeft).text = "Cost of each rank";
            for (int i = 0; i < 3; i++)
            {
                RectTransform rt = NewUi("Tier", _window);
                Put(rt, SideX + i * 188f, 746f, 180f, 60f);
                var tier = new Tier { Plate = rt.gameObject.AddComponent<Image>() };
                tier.Plate.raycastTarget = false;
                tier.Ranks = Label(rt, 14f, 5f, 160f, 28f, 19f, _font, TextColor, TextAlignmentOptions.MidlineLeft);
                tier.Price = Label(rt, 14f, 31f, 160f, 24f, 16f, _font, Dim, TextAlignmentOptions.MidlineLeft);
                _tiers.Add(tier);
            }

            // Runestones.
            Diamond(_window, 98f, 883f, 26f, accent);
            Diamond(_window, 98f, 883f, 20f, new Color(0.08f, 0.11f, 0.14f));
            Label(_window, 130f, 852f, 500f, 32f, 20f, _titleFont, TextColor, TextAlignmentOptions.MidlineLeft).text = "Runestones";
            _rune = Label(_window, 130f, 880f, 1100f, 30f, 17f, _font, Dim, TextAlignmentOptions.MidlineLeft);
            Label(_window, 1320f, 866f, 196f, 34f, 18f, _font, Dim, TextAlignmentOptions.MidlineRight).text = "Esc: close";
        }

        private void MakeStep(string title, int ranks, float x)
        {
            Button button = SmallButton(_window, "", x, 584f, 273f, 68f, 20f, () => Plan(ranks));
            _steps.Add(new Step
            {
                Ranks = ranks,
                Button = button,
                Title = Label(button.transform, 18f, 7f, 240f, 32f, 23f, _font, TextColor, TextAlignmentOptions.MidlineLeft),
                Price = Label(button.transform, 18f, 37f, 240f, 24f, 16f, _font, HudKit.Accent, TextAlignmentOptions.MidlineLeft)
            });
            _steps[_steps.Count - 1].Title.text = title;
        }

        private void Outline(string name, float x, float y, float w, float h)
        {
            MenuColors.AddSectionOutline(_window, "TheGodsForgotten_Section" + name, Section(x, y, w, h));
        }

        // A square on its point, placed by its middle.
        private static void Diamond(Transform parent, float x, float y, float size, Color colour)
        {
            RectTransform rt = NewUi("Diamond", parent);
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(size, size);
            rt.localRotation = Quaternion.Euler(0f, 0f, 45f);
            Plain(rt, colour);
        }

        // Drawn from three lines, because the game's font may not have an arrow in it.
        private void Arrow(float x, float y, Color colour)
        {
            Stroke(x + 20f, y, 40f, 0f, colour);
            Stroke(x + 34f, y - 5f, 17f, -45f, colour);
            Stroke(x + 34f, y + 5f, 17f, 45f, colour);
        }

        private void Stroke(float x, float y, float length, float turn, Color colour)
        {
            RectTransform rt = NewUi("Stroke", _window);
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(length, 3f);
            rt.localRotation = Quaternion.Euler(0f, 0f, turn);
            Plain(rt, colour);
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
                if (_group != Group.All && GroupOf(def.m_skill) != _group) continue;
                Skills.SkillType type = def.m_skill;
                RectTransform rt = NewUi("Skill", _content);
                Put(rt, 0f, _rows.Count * RowH, ListW - 14f, RowH - 5f);
                var row = new Row { Def = def };
                Image plate = rt.gameObject.AddComponent<Image>();
                row.Button = rt.gameObject.AddComponent<Button>();
                row.Button.targetGraphic = plate;
                OnClick(row.Button, () => Choose(type));
                RectTransform mark = NewUi("Mark", rt);
                Put(mark, 0f, 0f, 4f, RowH - 5f);
                Plain(mark, HudKit.Accent);
                row.Mark = mark.gameObject;
                Image icon = Picture(rt, 12f, 5f, 40f);
                icon.sprite = def.m_icon;
                icon.enabled = def.m_icon != null;
                row.Name = Label(rt, 64f, 0f, 330f, RowH - 5f, 21f, _font, TextColor, TextAlignmentOptions.MidlineLeft);
                row.Name.text = Localization.instance.Localize("$skill_" + type.ToString().ToLower());   // as the game does it
                RectTransform bar = NewUi("Bar", rt);
                Put(bar, 410f, 20f, 250f, 11f);
                Plain(bar, new Color(0f, 0f, 0f, 0.55f));
                row.Bar = NewUi("Fill", bar);
                Plain(row.Bar, BarColor);
                row.Rank = Label(rt, 680f, 0f, 100f, RowH - 5f, 25f, _font, TextColor, TextAlignmentOptions.MidlineRight);
                _rows.Add(row);
            }
            _content.sizeDelta = new Vector2(0f, _rows.Count * RowH);
            _content.anchoredPosition = Vector2.zero;
            if (_rows.Count > 0 && !_rows.Exists(r => r.Def.m_skill == _chosen)) _chosen = _rows[0].Def.m_skill;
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
