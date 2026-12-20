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
        internal static ConfigEntry<float> SlotOutline;
        internal static ConfigEntry<bool> AlignSideTabs;
        internal static ConfigEntry<bool> CraftingSections;

        private static void InitInGame(ConfigFile config)
        {
            InventoryEnabled = config.Bind(InGameSection, "Inventory", true,
                "Give the inventory and crafting window the mod's look: black panels instead of wood, and the accent colour " +
                "instead of gold and orange (frames, titles, the selected recipe, item stats). Item icons keep their colours.");
            GameMenuEnabled = config.Bind(InGameSection, "GameMenu", true,
                "Give the in-game menu (Esc), its popups (quit, log out) and the game's message popups the mod's look: black panels and the accent colour.");
            SlotOpacity = config.Bind(InGameSection, "SlotOpacity", 0.3f,
                new ConfigDescription("How solid the inventory slot boxes are (0 = invisible, 1 = solid black). They are see-through so the " +
                    "panel shows between and behind them.", new AcceptableValueRange<float>(0f, 1f)));
            SlotHover = config.Bind(InGameSection, "SlotHoverGlow", 0.35f,
                new ConfigDescription("How strongly an inventory slot lights up in the accent colour when you point at it (0 = no glow).",
                    new AcceptableValueRange<float>(0f, 1f)));
            SlotOutline = config.Bind(InGameSection, "SlotOutline", 0.45f,
                new ConfigDescription("Strength of the thin stone-grey outline around each slot and ingredient box and the lines between " +
                    "recipes, so they stand out from the panel (0 = none).", new AcceptableValueRange<float>(0f, 1f)));
            AlignSideTabs = config.Bind(InGameSection, "AlignSideTabs", true,
                "Line up the armour and weight tabs beside the inventory: flush against its right edge, the same width, one above the other.");
            CraftingSections = config.Bind(InGameSection, "CraftingSectionOutlines", true,
                "Draw a light outline around each part of the crafting panel (recipe list, item details, ingredients).");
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
                StyleSlots(root);
                if (AlignSideTabs.Value) LineUpSideTabs(gui);
                if (CraftingSections.Value) OutlineCraftingSections(gui);
                StyleCraftingDetails(gui);
            }
        }

        // Inventory slots (InventoryElement, one per box in the grid; InventoryGrid makes them when the
        // grid is built). Their background is the slot button's picture: it becomes a small rounded,
        // see-through box. Each slot is done once (our rounded picture marks it).
        private static void StyleSlots(Transform root)
        {
            foreach (InventoryElement el in root.GetComponentsInChildren<InventoryElement>(true))
            {
                Image bg = (el.m_button != null ? el.m_button.targetGraphic as Image : null) ?? el.GetComponent<Image>();
                if (bg == null || (bg.sprite != null && bg.sprite.name == "TheGodsForgotten_Rounded")) continue;
                bg.sprite = RoundedSprite(4f, 0f);
                bg.type = Image.Type.Sliced;
                bg.material = null;
                // The colour now lives in the button's colour block, so pointing at a slot lights it up in
                // the accent colour as the mouse moves across (the button multiplies the picture, which is
                // white, by the colour for its state).
                bg.color = Color.white;
                if (el.m_button != null)
                {
                    Color a = Accent.Value;
                    ColorBlock cb = el.m_button.colors;
                    cb.normalColor = new Color(0f, 0f, 0f, SlotOpacity.Value);
                    cb.highlightedColor = new Color(a.r, a.g, a.b, SlotHover.Value);
                    cb.pressedColor = new Color(a.r, a.g, a.b, Mathf.Min(1f, SlotHover.Value + 0.2f));
                    cb.selectedColor = new Color(a.r, a.g, a.b, SlotHover.Value * 0.7f);
                    cb.disabledColor = cb.normalColor;
                    cb.colorMultiplier = 1f;
                    cb.fadeDuration = 0.06f;
                    el.m_button.colors = cb;
                    el.m_button.targetGraphic = bg;
                    el.m_button.transition = Selectable.Transition.ColorTint;
                }
                else bg.color = new Color(0f, 0f, 0f, SlotOpacity.Value);
                AddSlotRing(bg.transform);
            }
        }

        // Stone grey: the secondary colour for inner outlines (slots, rows), so blue stays for the main edges.
        private static Color Stone(float a) { return new Color(0.62f, 0.67f, 0.72f, a); }

        // A thin stone-grey ring around one box, so each box stands out from the panel.
        private static void AddSlotRing(Transform box)
        {
            const string name = "TheGodsForgotten_SlotRing";
            if (SlotOutline.Value <= 0f || box.Find(name) != null) return;
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            go.GetComponent<LayoutElement>().ignoreLayout = true;
            var rt = (RectTransform)go.transform;
            rt.SetParent(box, false);
            rt.SetAsFirstSibling();
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
            Image img = go.GetComponent<Image>();
            img.sprite = RoundedSprite(4f, 1f);
            img.type = Image.Type.Sliced;
            img.color = Stone(SlotOutline.Value);
            img.raycastTarget = false;
        }

        // Ingredient boxes under the recipe (InventoryGui.m_recipeRequirementList): same box and ring as
        // inventory slots. Recipe list rows (children of m_recipeListRoot): a thin stone line under each.
        private static void StyleCraftingDetails(InventoryGui gui)
        {
            foreach (GameObject req in gui.m_recipeRequirementList)
            {
                if (req == null) continue;
                Image bg = req.GetComponent<Image>();
                if (bg == null || (bg.sprite != null && bg.sprite.name == "TheGodsForgotten_Rounded")) continue;
                bg.sprite = RoundedSprite(4f, 0f);
                bg.type = Image.Type.Sliced;
                bg.material = null;
                bg.color = new Color(0f, 0f, 0f, SlotOpacity.Value);
                AddSlotRing(req.transform);
            }
            if (gui.m_recipeListRoot == null || SlotOutline.Value <= 0f) return;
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
                img.color = Stone(SlotOutline.Value * 0.6f);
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
                if (img != null) MakePanel(img, true);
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
            // line fading out at both ends, with a small diamond in the middle.
            Rect title;
            if (gui.m_craftingStationName != null && BoundsIn(panel, out title, 0f, gui.m_craftingStationName))
                AddTitleDivider(panel, title.center.x, title.yMin - 4f, Mathf.Max(220f, title.width * 2.2f));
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
