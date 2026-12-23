using System.Collections.Generic;
using BepInEx.Configuration;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // The "Ornate" panel look ([PanelStyle] Look = Ornate): carved steel frames with knotwork corners
    // over dark stone, cut from Chris's UI sprite sheet (src/Assets/Ornate_*.png). It replaces the plain
    // black rounded panels wherever MakePanel is used (start screens, Settings, popups, Esc menu,
    // inventory, the mod's own saga card and character list), and adds matching pieces:
    //  - buttons using the game's stone "button" picture get a dark steel plate, blue when pointed at;
    //  - tabs ("button_tab") get the same plate, red for the active tab;
    //  - inventory slots and ingredient boxes get the stone grid cell;
    //  - the selected recipe gets the blue plate, the Craft button the blue knotwork button;
    //  - red blood drips hang under the inventory.
    //
    // How the pictures are drawn: Unity "sliced" pictures keep their ends/corners at a fixed size and
    // stretch only the middle, so one small picture fits any size of panel or button. Image's
    // pixelsPerUnitMultiplier sets how big those corners are drawn (higher = smaller).
    internal static partial class MenuColors
    {
        internal static ConfigEntry<string> Look;
        internal static ConfigEntry<float> OrnateScale;
        internal static ConfigEntry<float> OrnateInnerOpacity;
        internal static ConfigEntry<bool> OrnateButtons;
        internal static ConfigEntry<bool> BloodDrips;

        private static void InitOrnate(ConfigFile config)
        {
            Look = config.Bind(PanelSection, "Look", "Ornate",
                new ConfigDescription("Ornate = carved steel frames with knotwork corners over dark stone (from the mod's UI art). " +
                    "Modern = plain see-through black panels with rounded corners and a thin accent edge.",
                    new AcceptableValueList<string>("Ornate", "Modern")));
            OrnateScale = config.Bind(PanelSection, "OrnateFrameScale", 1.6f,
                new ConfigDescription("How small the ornate frame's corners and edges are drawn (higher = smaller, finer frame). " +
                    "Small panels shrink it further on their own so the corners always fit.", new AcceptableValueRange<float>(0.5f, 5f)));
            OrnateInnerOpacity = config.Bind(PanelSection, "OrnateInnerOpacity", 0.9f,
                new ConfigDescription("How solid inner stone panels are in the Ornate look (a page inside a window, crafting sections).",
                    new AcceptableValueRange<float>(0f, 1f)));
            OrnateButtons = config.Bind(PanelSection, "OrnateButtons", true,
                "Ornate look only: buttons and tabs become steel plates (blue when pointed at, red for the active tab), " +
                "and the Craft button gets the blue knotwork button.");
            BloodDrips = config.Bind(PanelSection, "BloodDrips", true,
                "Ornate look only: red blood drips hanging under the inventory.");
        }

        internal static bool IsOrnate { get { return PanelsEnabled.Value && Look.Value == "Ornate"; } }

        // ---------- pictures ----------
        // Each picture with the size of its fixed edges in pixels (left, bottom, right, top).
        private static readonly Dictionary<string, Sprite> _ornate = new Dictionary<string, Sprite>();

        private static Sprite Ornate(string name)
        {
            Sprite sp;
            if (_ornate.TryGetValue(name, out sp)) return sp;
            Vector4 border;
            switch (name)
            {
                case "Frame": border = new Vector4(100, 95, 100, 70); break;
                case "Inner": border = new Vector4(16, 16, 16, 16); break;
                case "Slot": border = new Vector4(7, 7, 7, 7); break;
                case "PlateDark":
                case "PlateBlue": border = new Vector4(26, 0, 26, 0); break;
                case "PlateRed": border = new Vector4(28, 0, 28, 0); break;
                case "CraftButton": border = new Vector4(92, 0, 92, 0); break;
                default: border = Vector4.zero; break;
            }
            Texture2D tex = Util.LoadTexture("Ornate_" + name + ".png");
            if (tex == null)
            {
                Plugin.Log.LogWarning("PanelStyle: picture Ornate_" + name + ".png is missing.");
                _ornate[name] = null;
                return null;
            }
            // Our textures start with "TheGodsForgotten_" so the gold recolouring leaves them alone.
            tex.name = "TheGodsForgotten_Ornate_" + name;
            tex.wrapMode = name == "Stone" ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
            sp = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f, 0,
                SpriteMeshType.FullRect, border);
            sp.name = "TheGodsForgotten_Ornate_" + name;
            _ornate[name] = sp;
            return sp;
        }

        // For other features: one of the steel plates ("PlateDark", "PlateBlue", "PlateRed") when the
        // Ornate look and its buttons are on, otherwise null.
        internal static Sprite PlateSprite(string name) { return IsOrnate && OrnateButtons.Value ? Ornate(name) : null; }
        internal static Color PlateLabelColor { get { return LabelColor; } }

        private static bool IsOrnateSprite(Sprite sp) { return sp != null && sp.name.StartsWith("TheGodsForgotten_Ornate"); }

        // ---------- panels ----------
        private const string StoneName = "TheGodsForgotten_StoneFill";
        private const string FrameName = "TheGodsForgotten_Frame";
        private const string KnotName = "TheGodsForgotten_Knot";

        // A window: the board itself turns invisible (it still catches clicks), with three children
        // behind its contents: the stone fill (inset so it stays inside the frame's cut corners), the
        // steel frame, and the knot at the bottom middle.
        private static void MakeOrnatePanel(Image img, bool main)
        {
            img.overrideSprite = null;
            img.material = null;
            if (!main)
            {
                // Inner panel: one stone picture with a thin frame of its own.
                img.sprite = Ornate("Inner");
                img.type = Image.Type.Sliced;
                img.pixelsPerUnitMultiplier = 1.4f;
                img.color = new Color(1f, 1f, 1f, OrnateInnerOpacity.Value);
                return;
            }
            img.sprite = RoundedSprite(CornerRadius.Value, 0f);   // keeps the "already a panel" mark
            img.type = Image.Type.Sliced;
            img.color = new Color(0f, 0f, 0f, 0f);
            var rt = (RectTransform)img.transform;
            float mult = FrameMultiplier(rt.rect.size);

            Image stone = Child(img.transform, StoneName, 0);
            var srt = (RectTransform)stone.transform;
            srt.anchorMin = Vector2.zero; srt.anchorMax = Vector2.one;
            float inset = 10f / mult;
            srt.offsetMin = new Vector2(inset, inset); srt.offsetMax = new Vector2(-inset, -inset);
            stone.sprite = Ornate("Stone");
            stone.type = Image.Type.Tiled;
            stone.pixelsPerUnitMultiplier = 1.3f;
            stone.color = new Color(1f, 1f, 1f, PanelOpacity.Value);

            Image frame = Child(img.transform, FrameName, 1);
            var frt = (RectTransform)frame.transform;
            frt.anchorMin = Vector2.zero; frt.anchorMax = Vector2.one;
            frt.offsetMin = Vector2.zero; frt.offsetMax = Vector2.zero;
            frame.sprite = Ornate("Frame");
            frame.type = Image.Type.Sliced;
            frame.fillCenter = false;
            frame.pixelsPerUnitMultiplier = mult;

            Image knot = Child(img.transform, KnotName, 2);
            var krt = (RectTransform)knot.transform;
            krt.anchorMin = krt.anchorMax = new Vector2(0.5f, 0f);
            krt.pivot = new Vector2(0.5f, 0f);
            krt.anchoredPosition = Vector2.zero;
            krt.sizeDelta = new Vector2(82f, 52f) / mult;
            knot.sprite = Ornate("Knot");
            knot.type = Image.Type.Simple;
        }

        // The frame's corners are 200 px wide and 165 px tall together in the picture: shrink them
        // (bigger multiplier) until they take at most 80% of the panel, so small popups still fit.
        private static float FrameMultiplier(Vector2 size)
        {
            float m = OrnateScale.Value;
            if (size.x > 1f) m = Mathf.Max(m, 200f / (size.x * 0.8f));
            if (size.y > 1f) m = Mathf.Max(m, 165f / (size.y * 0.8f));
            return m;
        }

        // Our own child picture under parent (found again by name), at the given position among the
        // children so it draws behind the parent's own contents. Never moved by layout groups.
        private static Image Child(Transform parent, string name, int index)
        {
            Transform t = parent.Find(name);
            Image img;
            if (t == null)
            {
                var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(LayoutElement));
                go.GetComponent<LayoutElement>().ignoreLayout = true;
                go.layer = parent.gameObject.layer;
                go.transform.SetParent(parent, false);
                img = go.GetComponent<Image>();
                img.raycastTarget = false;
            }
            else img = t.GetComponent<Image>();
            img.transform.SetSiblingIndex(Mathf.Min(index, parent.childCount - 1));
            return img;
        }

        // ---------- buttons and tabs ----------
        private static readonly HashSet<string> ButtonPictures = new HashSet<string> { "button", "button_highlight", "button_pressed" };
        private static readonly HashSet<string> TabPictures = new HashSet<string> { "button_tab", "button_tab_hover" };
        private static readonly Color LabelColor = new Color(0.93f, 0.91f, 0.86f, 1f);   // bone white, like the art's lettering

        // Every button under root still showing one of the game's stone button or tab pictures gets a
        // steel plate. A plate already given is skipped, so this is cheap to run again.
        private static void ApplyOrnateButtons(Transform root, Transform skip)
        {
            if (root == null || !IsOrnate || !OrnateButtons.Value) return;
            foreach (Selectable sel in root.GetComponentsInChildren<Selectable>(true))
            {
                if (skip != null && sel.transform.IsChildOf(skip)) continue;
                Image img = sel.targetGraphic as Image;
                if (img == null || img.sprite == null || IsOrnateSprite(img.sprite)) continue;
                string n = img.sprite.name;
                bool tab = TabPictures.Contains(n);
                if (!tab && !ButtonPictures.Contains(n)) continue;
                if (sel.transition == Selectable.Transition.Animation) continue;   // the game animates these itself
                MakePlate(img, "PlateDark", 44f);
                SpriteState ss = new SpriteState();
                ss.highlightedSprite = Ornate("PlateBlue");
                ss.pressedSprite = Ornate("PlateBlue");
                ss.selectedSprite = Ornate("PlateDark");     // stays dark after a click with the mouse
                ss.disabledSprite = tab ? Ornate("PlateRed") : Ornate("PlateDark");   // the open tab can't be clicked
                sel.spriteState = ss;
                sel.transition = Selectable.Transition.SpriteSwap;
                // Light lettering, readable on the dark and the blue plate.
                foreach (ButtonTextColor btc in sel.GetComponentsInChildren<ButtonTextColor>(true))
                {
                    TextDefault(btc) = LabelColor;
                    TextMeshDefault(btc) = LabelColor;
                }
                foreach (TMP_Text t in sel.GetComponentsInChildren<TMP_Text>(true)) t.color = LabelColor;
            }
        }

        // A plate picture sized to the button: its pointed ends keep their shape at any button height.
        private static void MakePlate(Image img, string plate, float pictureHeight)
        {
            img.sprite = Ornate(plate);
            img.overrideSprite = null;
            img.material = null;
            img.type = Image.Type.Sliced;
            float h = ((RectTransform)img.transform).rect.height;
            img.pixelsPerUnitMultiplier = h > 1f ? pictureHeight / h : 1f;
            img.color = Color.white;
        }

        // ---------- inventory pieces ----------
        // The Craft button: the blue knotwork button. Hover brightens it a little.
        private static void StyleCraftButton(InventoryGui gui)
        {
            if (gui.m_craftButton != null) StyleKnotButton(gui.m_craftButton);
        }

        // The blue knotwork look for one button, also for the mod's own windows (the Reforge button).
        private static void StyleKnotButton(Button button)
        {
            if (!OrnateButtons.Value) return;
            Image img = button.targetGraphic as Image;
            if (img == null || img.sprite == Ornate("CraftButton")) return;
            MakePlate(img, "CraftButton", 78f);
            ColorBlock cb = button.colors;
            cb.colorMultiplier = 1.25f;
            cb.normalColor = new Color(0.8f, 0.8f, 0.8f, 1f);
            cb.highlightedColor = Color.white;
            cb.pressedColor = new Color(0.65f, 0.65f, 0.65f, 1f);
            cb.selectedColor = cb.normalColor;
            cb.disabledColor = new Color(0.45f, 0.45f, 0.45f, 0.8f);
            button.colors = cb;
            button.transition = Selectable.Transition.ColorTint;
            foreach (TMP_Text t in button.GetComponentsInChildren<TMP_Text>(true)) t.color = LabelColor;
        }

        // ---------- pieces for the mod's own windows ----------
        // The big action button: the Craft button's look, or a plain accent-edged one in the Modern look.
        internal static void StyleActionButton(Button button)
        {
            if (IsOrnate && OrnateButtons.Value) { StyleKnotButton(button); return; }
            Image img = (Image)button.targetGraphic;
            StylePanel(img, true);
            // Neither look gives this panel a colour of its own to tint, so make it a solid dark blue.
            img.color = Color.Lerp(Color.black, Accent.Value, 0.35f);
        }

        // The box behind an item icon, like an inventory slot.
        internal static void StyleSlotBox(Image img)
        {
            Sprite stone = IsOrnate ? Ornate("Slot") : null;
            if (stone != null) { MakeStoneBox(img, stone); return; }
            img.sprite = RoundedSprite(6f, 0f);
            img.type = Image.Type.Sliced;
            img.color = new Color(1f, 1f, 1f, 0.12f);
        }

        // A thin ring in any colour (a tier's edge around an icon or a box).
        internal static void StyleRing(Image img, Color colour)
        {
            img.sprite = RoundedSprite(6f, 2f);
            img.type = Image.Type.Sliced;
            img.color = colour;
        }

        // The selected recipe's highlight (a child picture named "selected" in each recipe row) becomes
        // the blue plate.
        private static void StyleSelectedRecipe(InventoryGui gui)
        {
            if (gui.m_recipeListRoot == null) return;
            foreach (Image img in gui.m_recipeListRoot.GetComponentsInChildren<Image>(true))
            {
                if (IsOrnateSprite(img.sprite) || img.name.ToLowerInvariant().IndexOf("selected") < 0) continue;
                MakePlate(img, "PlateBlue", 45f);
            }
        }

        // Two red drips hanging under the inventory panel (InventoryGui.m_player), like the art.
        private static void AddBloodDrips(InventoryGui gui)
        {
            if (!BloodDrips.Value || gui.m_player == null || gui.m_player.Find("TheGodsForgotten_Drip1") != null) return;
            float scale = 1f / OrnateScale.Value;
            AddDrip(gui.m_player, "Drip1", 0.22f, new Vector2(224f, 139f) * scale);
            AddDrip(gui.m_player, "Drip2", 0.76f, new Vector2(229f, 138f) * scale);
        }

        private static void AddDrip(RectTransform panel, string name, float x, Vector2 size)
        {
            var go = new GameObject("TheGodsForgotten_" + name, typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            go.GetComponent<LayoutElement>().ignoreLayout = true;
            go.layer = panel.gameObject.layer;
            var rt = (RectTransform)go.transform;
            rt.SetParent(panel, false);
            rt.SetAsFirstSibling();   // tucked behind the frame where they meet it
            rt.anchorMin = rt.anchorMax = new Vector2(x, 0f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, 6f);
            rt.sizeDelta = size;
            Image img = go.GetComponent<Image>();
            img.sprite = Ornate(name);
            img.raycastTarget = false;
        }
    }
}
