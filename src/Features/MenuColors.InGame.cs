using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // [InGameColors]: the same look in the game's own windows: the in-game menu (Esc) with its popups, and
    // the inventory and crafting window (InventoryGui: your inventory grid, the character panel with its tabs, the crafting list and
    // the recipe details, chests).
    //
    //  - Wood boards become the shared black panels ([PanelStyle]).
    //  - Gold frames on buttons and tabs, gold titles and the orange selected-recipe bar become the accent.
    //  - Item stats the game writes as "<color=orange>15</color>" turn accent blue.
    //  - Item icons are never touched (gold coins, amber, honey stay as they are): only pictures whose
    //    name says they are part of the interface are recoloured.
    //
    // When: InventoryGui.Show (the window opening) and then twice a second from InventoryGui.Update while
    // it is open, for rows the game adds later (recipe list, chest contents).
    internal static partial class MenuColors
    {
        private const string InGameSection = "InGameColors";

        internal static ConfigEntry<bool> InventoryEnabled;
        internal static ConfigEntry<bool> GameMenuEnabled;
        internal static ConfigEntry<float> SlotOpacity;
        internal static ConfigEntry<float> SlotHover;
        internal static ConfigEntry<float> BoxBorderScale;
        internal static ConfigEntry<bool> AlignSideTabs;
        internal static ConfigEntry<bool> CraftingSections;
        internal static ConfigEntry<bool> GameMenuPanel;
        internal static ConfigEntry<Vector2> GameMenuPadding;

        private static void InitInGame(ConfigFile config)
        {
            InventoryEnabled = config.Bind(InGameSection, "Inventory", true,
                "Give the inventory and crafting window the mod's look: black panels instead of wood, and the accent colour " +
                "instead of gold and orange (frames, titles, the selected recipe, item stats). Item icons keep their colours.");
            GameMenuEnabled = config.Bind(InGameSection, "GameMenu", true,
                "Give the in-game menu (Esc), its popups (quit, log out) and the game's message popups the mod's look: black panels and the accent colour.");
            SlotOpacity = config.Bind(InGameSection, "StoneBoxOpacity", 0.8f,
                new ConfigDescription("How solid the inventory slots and ingredient boxes are. They use the game's stone button " +
                    "picture (like the Expand and Back buttons): 1 = solid stone, lower lets the panel show through.",
                    new AcceptableValueRange<float>(0f, 1f)));
            SlotHover = config.Bind(InGameSection, "SlotHoverGlow", 0.35f,
                new ConfigDescription("How strongly an inventory slot lights up in the accent colour when you point at it (0 = no glow).",
                    new AcceptableValueRange<float>(0f, 1f)));
            BoxBorderScale = config.Bind(InGameSection, "StoneBoxBorderScale", 2f,
                new ConfigDescription("How thin the stone boxes' carved frame is drawn. Higher = thinner frame (the button picture's " +
                    "frame is made for big buttons, so small slots need it scaled down).", new AcceptableValueRange<float>(0.5f, 6f)));
            AlignSideTabs = config.Bind(InGameSection, "AlignSideTabs", true,
                "Line up the armour and weight tabs beside the inventory: flush against its right edge, the same width, one above the other.");
            CraftingSections = config.Bind(InGameSection, "CraftingSectionOutlines", true,
                "Draw a light outline around each part of the crafting panel (recipe list, item details, ingredients).");
            GameMenuPanel = config.Bind(InGameSection, "GameMenuPanel", true,
                "Put the shared panel (steel frame over stone in the Ornate look) behind the in-game menu's buttons " +
                "(Continue, Save, Settings, Log out, Quit), like the main menu.");
            GameMenuPadding = config.Bind(InGameSection, "GameMenuPadding", new Vector2(70f, 60f),
                "How far the in-game menu panel reaches past the buttons, left/right and top/bottom, in UI pixels. " +
                "Takes effect the next time the game starts.");
            InitNotices(config);
            InitTooltips(config);
            InitTitles(config);
            Plugin.Harmony.PatchAll(typeof(InGamePatches));
        }

        private static float _nextInvScan;

        private static void ApplyInventory(InventoryGui gui)
        {
            if (!Enabled.Value || !InventoryEnabled.Value || gui == null || gui.m_inventoryRoot == null) return;
            Transform root = gui.m_inventoryRoot;
            ApplyTo(root, null, null, SettingsGoldShare.Value, true);
            foreach (TMP_Text text in root.GetComponentsInChildren<TMP_Text>(true))
            {
                GoldGuard g = text.GetComponent<GoldGuard>() ?? text.gameObject.AddComponent<GoldGuard>();
                g.RewriteTags = true;
            }
            if (PanelsEnabled.Value)
            {
                Image[] images = root.GetComponentsInChildren<Image>(true);
                LogBoards("inventory", images);
                ReplaceBoards(images, null);
                Sprite stone = IsOrnate ? Ornate("Slot") : StoneButton(gui);
                StyleSlots(root, stone);
                if (AlignSideTabs.Value) LineUpSideTabs(gui);
                if (CraftingSections.Value) OutlineCraftingSections(gui);
                StyleCraftingDetails(gui, stone);
                if (IsOrnate)
                {
                    StyleCraftButton(gui);
                    StyleSelectedRecipe(gui);
                    AddBloodDrips(gui);
                    ApplyOrnateButtons(root, null);
                    AddInventoryWings(gui);
                }
            }
            StyleTabIcons(gui);
        }

        // Inventory slots (InventoryElement, one per box in the grid; InventoryGrid makes them when the
        // grid is built). Their background becomes the game's stone button picture (the one on Expand and
        // Back, frame already recoloured), a little see-through. Each slot is done once.
        private static void StyleSlots(Transform root, Sprite stone)
        {
            if (stone == null) return;
            foreach (InventoryElement el in root.GetComponentsInChildren<InventoryElement>(true))
            {
                Image bg = (el.m_button != null ? el.m_button.targetGraphic as Image : null) ?? el.GetComponent<Image>();
                if (bg == null || bg.sprite == stone) continue;
                MakeStoneBox(bg, stone);
                if (el.m_button == null) continue;
                // The button multiplies the picture by the colour for its state, times colorMultiplier.
                // A multiplier above 1 lets the hover colour brighten the stone (a plain colour could only
                // darken it), so pointing at a slot lights it up in the accent colour as the mouse moves.
                Color a = Accent.Value;
                float m = 1f + 2f * SlotHover.Value;
                ColorBlock cb = el.m_button.colors;
                cb.colorMultiplier = m;
                cb.normalColor = new Color(1f / m, 1f / m, 1f / m, SlotOpacity.Value / m);
                Color hover = Color.Lerp(Color.white, a, 0.7f); hover.a = 1f;
                cb.highlightedColor = SlotHover.Value > 0f ? hover : cb.normalColor;
                cb.pressedColor = new Color(a.r, a.g, a.b, 1f);
                Color sel = Color.Lerp(Color.white, a, 0.4f) / m; sel.a = 1f;
                cb.selectedColor = sel;
                cb.disabledColor = cb.normalColor;
                cb.fadeDuration = 0.06f;
                el.m_button.colors = cb;
                el.m_button.targetGraphic = bg;
                el.m_button.transition = Selectable.Transition.ColorTint;
            }
        }

        private static void MakeStoneBox(Image bg, Sprite stone)
        {
            bg.sprite = stone;
            bg.overrideSprite = null;
            bg.type = Image.Type.Sliced;
            bg.material = null;
            bg.pixelsPerUnitMultiplier = IsOrnateSprite(stone) ? 1f : BoxBorderScale.Value;
            bg.color = new Color(1f, 1f, 1f, SlotOpacity.Value);
        }

        private static Sprite _stoneButton;
        private static bool _stoneSearched;

        // The stone button picture: the Craft button's own picture if it is the game's "button" (already
        // recoloured by ApplyTo), otherwise the game's "button" sprite looked up once among loaded sprites.
        private static Sprite StoneButton(InventoryGui gui)
        {
            if (_stoneButton != null) return _stoneButton;
            Sprite sp = null;
            Image craft = gui.m_craftButton != null ? gui.m_craftButton.targetGraphic as Image : null;
            if (craft != null && craft.sprite != null && craft.sprite.name == "button") sp = craft.sprite;
            if (sp == null && !_stoneSearched)
            {
                _stoneSearched = true;
                foreach (Sprite s in Resources.FindObjectsOfTypeAll<Sprite>())
                    if (s.name == "button") { sp = s; break; }
            }
            if (sp == null) return null;
            _stoneButton = RecolorSprite(sp, SettingsGoldShare.Value) ?? sp;
            Plugin.Log.LogInfo("InGameColors: stone boxes use '" + sp.name + "' " + sp.rect.width + "x" + sp.rect.height +
                " border " + sp.border);
            return _stoneButton;
        }

        // Ingredient boxes under the recipe (InventoryGui.m_recipeRequirementList): the same stone box as
        // inventory slots. Recipe list rows (children of m_recipeListRoot): a faint accent line under each.
        private static void StyleCraftingDetails(InventoryGui gui, Sprite stone)
        {
            if (stone != null)
                foreach (GameObject req in gui.m_recipeRequirementList)
                {
                    if (req == null) continue;
                    Image bg = req.GetComponent<Image>();
                    if (bg == null || bg.sprite == stone) continue;
                    MakeStoneBox(bg, stone);
                }
            if (gui.m_recipeListRoot == null || SectionEdge.Value <= 0f) return;
            foreach (Transform row in gui.m_recipeListRoot)
            {
                if (row.Find("TheGodsForgotten_RowLine") != null) continue;
                var go = new GameObject("TheGodsForgotten_RowLine", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
                go.GetComponent<LayoutElement>().ignoreLayout = true;
                var rt = (RectTransform)go.transform;
                rt.SetParent(row, false);
                rt.anchorMin = new Vector2(0.03f, 0f); rt.anchorMax = new Vector2(0.97f, 0f);
                rt.pivot = new Vector2(0.5f, 0f);
                rt.sizeDelta = new Vector2(0f, 1f);
                Image img = go.GetComponent<Image>();
                Color c = Accent.Value; c.a = SectionEdge.Value * 0.35f;
                img.color = c;
                img.raycastTarget = false;
            }
        }

        // The armour and weight tabs stick out of the inventory's right side (their texts are
        // InventoryGui.m_armor and m_weight). We find the tab holding each text (its ancestor directly
        // inside the player panel, m_player), pin both to the panel's right edge with the same width,
        // and give them the panel look. Once per tab.
        private static void LineUpSideTabs(InventoryGui gui)
        {
            if (gui.m_player == null) return;
            RectTransform armor = TabOf(gui.m_armor, gui.m_player), weight = TabOf(gui.m_weight, gui.m_player);
            if (armor == null || weight == null || armor == weight) return;
            if (armor.Find(TabMark) != null) return;
            float width = Mathf.Max(armor.rect.width, weight.rect.width);
            foreach (RectTransform tab in new[] { armor, weight })
            {
                Vector2 size = new Vector2(width, tab.rect.height);
                Vector3 worldTop = tab.TransformPoint(new Vector3(0f, tab.rect.yMax, 0f));
                tab.anchorMin = tab.anchorMax = new Vector2(1f, 1f);
                tab.pivot = new Vector2(0f, 1f);
                tab.sizeDelta = size;
                // Same top as before, measured from the panel's top edge.
                float top = gui.m_player.InverseTransformPoint(worldTop).y - gui.m_player.rect.yMax;
                tab.anchoredPosition = new Vector2(-1f, top);   // overlap the panel's edge by a pixel so they read as attached
                Image img = tab.GetComponent<Image>();
                if (img != null) MakePanel(img, !IsOrnate);   // ornate: a small stone plate, not a full window frame
                new GameObject(TabMark).transform.SetParent(tab, false);
            }
        }

        private const string TabMark = "TheGodsForgotten_TabDone";

        private static RectTransform TabOf(TMP_Text text, RectTransform panel)
        {
            if (text == null) return null;
            Transform t = text.transform;
            while (t.parent != null && t.parent != panel) t = t.parent;
            return t.parent == panel ? t as RectTransform : null;
        }

        // Light outlines around the crafting panel's parts: the recipe list, the selected item (icon,
        // name, description) and the ingredients row with the Craft button. Worked out from where the
        // game's own parts sit, in the crafting panel's space. Once per window.
        private static void OutlineCraftingSections(InventoryGui gui)
        {
            RectTransform panel = gui.m_crafting;
            if (panel == null || !panel.gameObject.activeInHierarchy || panel.Find("TheGodsForgotten_SectionList") != null) return;
            const float pad = 6f;
            Rect list;
            if (BoundsIn(panel, out list, pad, ScrollAreaOf(gui.m_recipeListRoot)))
                AddSectionOutline(panel, "TheGodsForgotten_SectionList", list);
            Rect item;
            if (BoundsIn(panel, out item, pad, gui.m_recipeIcon, gui.m_recipeName, gui.m_recipeDecription))
                AddSectionOutline(panel, "TheGodsForgotten_SectionItem", item);
            var parts = new List<Component>();
            foreach (GameObject r in gui.m_recipeRequirementList) if (r != null) parts.Add(r.transform);
            if (gui.m_craftButton != null) parts.Add(gui.m_craftButton);
            Rect req;
            if (BoundsIn(panel, out req, pad, parts.ToArray()))
                AddSectionOutline(panel, "TheGodsForgotten_SectionCraft", req);

            // A divider under the window's title (the crafting station's name, e.g. "CRAFTING"): an accent
            // line fading out at both ends, with a small diamond in the middle. The title's text box is far wider
            // than the word in it, so the size comes from the panel: about half its width, which also keeps the
            // Ornate knot small enough to fit between the title and the Craft tab.
            Rect title;
            if (gui.m_craftingStationName != null && BoundsIn(panel, out title, 0f, gui.m_craftingStationName))
            {
                float width = Mathf.Min(panel.rect.width * 0.52f, title.width * 0.9f);
                float drop = IsOrnate ? width * 37f / 463f / 2f - 2f : 4f;   // Ornate: the knot's top just under the title
                AddTitleDivider(panel, title.center.x, title.yMin - drop, width);
            }
        }

        // The recipe list's visible area: the first parent with a scroll mask (the list itself is taller).
        private static Component ScrollAreaOf(RectTransform listRoot)
        {
            if (listRoot == null) return null;
            ScrollRect sr = listRoot.GetComponentInParent<ScrollRect>(true);
            return sr != null ? (Component)sr.transform : listRoot.parent;
        }

        // The box around several UI parts, in panel's space, grown by pad on every side.
        private static bool BoundsIn(RectTransform panel, out Rect rect, float pad, params Component[] parts)
        {
            rect = new Rect();
            bool any = false;
            var corners = new Vector3[4];
            float x0 = 0, y0 = 0, x1 = 0, y1 = 0;
            foreach (Component c in parts)
            {
                var rt = c != null ? c.transform as RectTransform : null;
                if (rt == null) continue;
                rt.GetWorldCorners(corners);
                foreach (Vector3 w in corners)
                {
                    Vector3 p = panel.InverseTransformPoint(w);
                    if (!any) { x0 = x1 = p.x; y0 = y1 = p.y; any = true; }
                    x0 = Mathf.Min(x0, p.x); x1 = Mathf.Max(x1, p.x);
                    y0 = Mathf.Min(y0, p.y); y1 = Mathf.Max(y1, p.y);
                }
            }
            if (!any) return false;
            rect = Rect.MinMaxRect(x0 - pad, y0 - pad, x1 + pad, y1 + pad);
            return rect.width > 10f && rect.height > 10f;
        }

        // The in-game menu (Menu: the Esc menu, and the quit / log out popups under Menu.m_root). No item
        // icons here, so every gold picture may be recoloured. The Settings window it opens has its own pass.
        private static float _nextMenuScan;

        private static void ApplyGameMenu(Menu menu)
        {
            if (!Enabled.Value || !GameMenuEnabled.Value || menu == null || menu.m_root == null) return;
            Transform root = menu.m_root;
            Transform skip = Settings.instance != null ? Settings.instance.transform : null;
            ApplyTo(root, skip, null, SettingsGoldShare.Value, false);
            GuardAllText(root, skip);
            if (PanelsEnabled.Value)
            {
                Image[] images = root.GetComponentsInChildren<Image>(true);
                LogBoards("game menu", images);
                ReplaceBoards(images, skip);
                ApplyOrnateButtons(root, skip);
            }
            // A panel behind the buttons, like the main menu's (the game draws them straight on the world).
            if (menu.menuEntriesParent != null) ApplyGameMenuPanel(menu);
        }

        private static RectTransform _gameMenuPanel;
        private static readonly List<Image> _gameMenuLines = new List<Image>();

        // The Esc menu panel. The divider line with its knot above Continue is not inside the button list
        // (menuEntriesParent) but beside it, so a panel inside the list drew over the line and hid it. So the
        // panel moves up to the first parent that holds both the list and the line, placed before both of
        // them: everything of the menu then draws in front of it.
        private static void ApplyGameMenuPanel(Menu menu)
        {
            bool want = PanelsEnabled.Value && GameMenuPanel.Value;
            if (_gameMenuPanel == null)
            {
                if (!want) return;
                AddPanelBehind(menu.menuEntriesParent, GameMenuPadding.Value, true);
                _gameMenuPanel = menu.menuEntriesParent.Find(MenuPanelName) as RectTransform;
                if (_gameMenuPanel == null) return;
                _gameMenuPanel.name = MenuPanelName + "_GameMenu";

                _gameMenuLines.Clear();
                Transform common = menu.menuEntriesParent.parent;
                Transform top = menu.m_menuDialog != null ? menu.m_menuDialog : menu.m_root;
                foreach (Image img in top.GetComponentsInChildren<Image>(true))
                    if (img.sprite != null && img.sprite.name.StartsWith("BraidLine") && !img.transform.IsChildOf(menu.menuEntriesParent))
                    {
                        _gameMenuLines.Add(img);
                        while (common != null && !img.transform.IsChildOf(common)) common = common.parent;
                    }
                if (common == null) common = menu.menuEntriesParent.parent;
                int index = int.MaxValue;
                for (int i = 0; i < common.childCount; i++)
                {
                    Transform c = common.GetChild(i);
                    bool holds = menu.menuEntriesParent.IsChildOf(c);
                    foreach (Image line in _gameMenuLines) holds |= line.transform.IsChildOf(c);
                    if (holds) { index = i; break; }
                }
                _gameMenuPanel.SetParent(common, false);
                _gameMenuPanel.SetSiblingIndex(index == int.MaxValue ? 0 : index);
                _gameMenuPanel.sizeDelta = Vector2.zero;   // makes the fit below redraw the frame
            }
            if (_gameMenuPanel.gameObject.activeSelf != want) _gameMenuPanel.gameObject.SetActive(want);
            if (want) FitPanelToButtons(menu.menuEntriesParent, _gameMenuPanel, GameMenuPadding.Value);
        }

        // The Esc menu's list box is smaller than its buttons (they spill out below it), so the panel is
        // sized to the buttons that are showing instead: their outline in the panel's parent's coordinates,
        // plus the padding. Re-done on each scan, so it follows buttons the game shows or hides. The divider
        // line is then shortened to fit inside the panel, like on the main menu.
        private static void FitPanelToButtons(Transform list, RectTransform panel, Vector2 pad)
        {
            var space = (RectTransform)panel.parent;
            var corners = new Vector3[4];
            bool any = false;
            Vector2 min = Vector2.zero, max = Vector2.zero;
            foreach (Selectable sel in list.GetComponentsInChildren<Selectable>(false))
            {
                var rt = sel.transform as RectTransform;
                if (rt == null || rt.rect.height < 1f) continue;
                rt.GetWorldCorners(corners);
                for (int i = 0; i < 4; i++)
                {
                    Vector2 p = space.InverseTransformPoint(corners[i]);
                    if (!any) { min = max = p; any = true; }
                    else { min = Vector2.Min(min, p); max = Vector2.Max(max, p); }
                }
            }
            if (!any) return;
            // Anchored at the parent's pivot, which is the parent's own (0,0), so positions are the same numbers.
            panel.anchorMin = panel.anchorMax = space.pivot;
            panel.pivot = new Vector2(0.5f, 0.5f);
            panel.anchoredPosition = (min + max) / 2f;
            Vector2 size = (max - min) + 2f * pad;
            if ((panel.sizeDelta - size).sqrMagnitude > 1f)
            {
                panel.sizeDelta = size;
                MakePanel(panel.GetComponent<Image>(), true);   // again, so the frame's corners suit the new size
            }

            // The line: as wide as the panel minus a margin, measured in the line's own scale.
            foreach (Image line in _gameMenuLines)
            {
                if (line == null) continue;
                var lrt = line.rectTransform;
                float scale = Mathf.Max(0.0001f, lrt.lossyScale.x / Mathf.Max(0.0001f, space.lossyScale.x));
                float want = (size.x - 60f) / scale;
                if (lrt.rect.width > want + 1f) lrt.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, want);
                // Centred on the panel, wherever the line's own pivot is.
                lrt.GetWorldCorners(corners);
                float mid = (space.InverseTransformPoint(corners[0]).x + space.InverseTransformPoint(corners[2]).x) / 2f;
                float shift = panel.anchoredPosition.x - mid;
                if (Mathf.Abs(shift) > 0.5f) lrt.position += space.TransformVector(new Vector3(shift, 0f, 0f));
            }
        }

        [HarmonyPatch]
        private static class InGamePatches
        {
            // The game's shared popup box (UnifiedPopup: warnings and questions, in the menus and in game):
            // recoloured each time it shows a message.
            [HarmonyPostfix]
            [HarmonyPatch(typeof(UnifiedPopup), "ShowTopmost")]
            private static void PopupShow(UnifiedPopup __instance)
            {
                if (!Enabled.Value || !GameMenuEnabled.Value) return;
                try
                {
                    ApplyTo(__instance.transform, null, null, SettingsGoldShare.Value, false);
                    GuardAllText(__instance.transform, null);
                    if (PanelsEnabled.Value)
                    {
                        Image[] images = __instance.GetComponentsInChildren<Image>(true);
                        LogBoards("popup", images);
                        ReplaceBoards(images, null);
                        ApplyOrnateButtons(__instance.transform, null);
                    }
                }
                catch (Exception ex) { Plugin.Log.LogError("InGameColors: " + ex); }
            }

            // Twice a second while the Esc menu or one of its popups is open.
            [HarmonyPostfix]
            [HarmonyPatch(typeof(Menu), "Update")]
            private static void MenuUpdate(Menu __instance)
            {
                if (Time.unscaledTime < _nextMenuScan || !Menu.IsVisible()) return;
                _nextMenuScan = Time.unscaledTime + 0.5f;
                try { ApplyGameMenu(__instance); }
                catch (Exception ex) { Plugin.Log.LogError("InGameColors: " + ex); }
            }

            [HarmonyPostfix]
            [HarmonyPatch(typeof(InventoryGui), "Show")]
            private static void InventoryShow(InventoryGui __instance)
            {
                try { ApplyInventory(__instance); }
                catch (Exception ex) { Plugin.Log.LogError("InGameColors: " + ex); }
                _nextInvScan = Time.unscaledTime + 0.5f;
            }

            [HarmonyPostfix]
            [HarmonyPatch(typeof(InventoryGui), "Update")]
            private static void InventoryUpdate(InventoryGui __instance)
            {
                if (Time.unscaledTime < _nextInvScan || !InventoryGui.IsVisible()) return;
                _nextInvScan = Time.unscaledTime + 0.5f;
                try { ApplyInventory(__instance); }
                catch (Exception ex) { Plugin.Log.LogError("InGameColors: " + ex); }
            }
        }
    }
}
