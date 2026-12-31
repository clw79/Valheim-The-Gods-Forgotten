using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // The shared parts of a crafting station's own window: the steel frame, stone sections, item boxes and text. The Runic
    // Imbuing Table uses it. The Reforging Station has its own older copy of these helpers (ReforgingStation.Window.cs), and
    // this window looks the same on purpose; a next station should use this one.
    //
    // Everything is placed from the top left corner: x to the right, y down.
    internal class StationWindow
    {
        internal static readonly Color Text = new Color(0.93f, 0.91f, 0.86f);
        internal static readonly Color Dim = new Color(0.66f, 0.7f, 0.75f);
        internal static readonly Color Bad = new Color(1f, 0.42f, 0.4f);

        private const float BagWidth = 700f;          // room kept free on the left for the inventory
        private const float Edge = 30f;               // gap to the right side of the screen

        internal readonly RectTransform Root;
        internal RectTransform Into;                  // where sections, lines and buttons go: the window, or one of its pages
        private readonly TMP_FontAsset _titleFont, _font;
        private readonly float _w, _h;

        internal StationWindow(InventoryGui gui, string name, string title, float w, float h)
        {
            _w = w;
            _h = h;
            _titleFont = gui.m_craftingStationName.font;
            _font = gui.m_recipeDecription.font;

            // Beside the inventory's own panels, not inside them: their colour pass would turn orange names blue.
            Root = Into = NewUi("TheGodsForgotten_" + name, gui.transform);
            Root.anchorMin = Root.anchorMax = Root.pivot = new Vector2(0.5f, 0.5f);
            Root.sizeDelta = new Vector2(w, h);
            if (gui.m_inventoryRoot.parent == gui.transform) Root.SetSiblingIndex(gui.m_inventoryRoot.GetSiblingIndex() + 1);
            Image board = Root.gameObject.AddComponent<Image>();   // also catches clicks, so they don't drop items
            MenuColors.StylePanel(board, true);
            Title("Title", Root, 0f, 18f, w, 50f, 40f).text = title;
            MenuColors.AddTitleDivider(Root, 0f, h / 2f - 84f, 520f);
        }

        // Right side of the screen, in the middle, and small enough to leave the inventory free.
        internal void Place(float size)
        {
            Canvas canvas = Root.GetComponentInParent<Canvas>();
            if (canvas == null) return;
            var screen = (RectTransform)canvas.rootCanvas.transform;
            Rect r = screen.rect;
            float fit = Mathf.Max(0.4f, Mathf.Min(size, (r.width - BagWidth - Edge) / _w, (r.height - 40f) / _h));
            Root.position = screen.TransformPoint(new Vector3(r.xMax - Edge - _w * fit / 2f, r.center.y, 0f));
            float parent = Mathf.Max(0.0001f, Root.parent.lossyScale.x);
            Root.localScale = Vector3.one * (fit * screen.lossyScale.x / parent);
        }

        // Makes the game's crafting panel and the character panel above it invisible and unclickable. They keep running,
        // so nothing in the game notices.
        internal static void HideGamePanels(InventoryGui gui, bool hide)
        {
            foreach (RectTransform panel in new[] { gui.m_crafting, gui.m_info })
            {
                if (panel == null) continue;
                CanvasGroup group = panel.GetComponent<CanvasGroup>();
                if (group == null)
                {
                    if (!hide) continue;
                    group = panel.gameObject.AddComponent<CanvasGroup>();
                }
                group.alpha = hide ? 0f : 1f;
                group.blocksRaycasts = !hide;
            }
        }

        // A page: a see-through sheet over the whole window, moved down to leave room for tabs. What you add next lands on
        // it. Switch pages by switching their objects on and off.
        internal RectTransform Page(string name, float down)
        {
            Into = NewUi(name, Root);
            Into.anchorMin = Into.anchorMax = Into.pivot = new Vector2(0.5f, 0.5f);
            Into.sizeDelta = new Vector2(_w, _h);
            Into.anchoredPosition = new Vector2(0f, -down);
            return Into;
        }

        // A stone section with its title and a thin line under it.
        internal void Section(string name, string title, float x, float y, float w, float h)
        {
            MenuColors.AddSectionOutline(Into, "TheGodsForgotten_Section" + name, new Rect(x - _w / 2f, _h / 2f - y - h, w, h));
            Title(name + "Title", Into, x, y + 8f, w, 32f, 24f).text = title;
            Line(x + 18f, y + 43f, w - 36f);
        }

        internal void Line(float x, float y, float w)
        {
            Image line = Picture("Line", Into, x, y, w, 1f);
            Color c = MenuColors.Accent.Value;
            c.a = 0.25f;
            line.color = c;
        }

        internal TMP_Text Title(string name, Transform parent, float x, float y, float w, float h, float size)
        {
            return Make(name, parent, x, y, w, h, size, _titleFont, MenuColors.Accent.Value, TextAlignmentOptions.Center);
        }

        internal TMP_Text Label(string name, Transform parent, float x, float y, float w, float h, float size, Color colour,
            TextAlignmentOptions align)
        {
            return Make(name, parent, x, y, w, h, size, _font, colour, align);
        }

        // One line of text that shrinks until it fits.
        internal static void Shrink(TMP_Text t, float smallest)
        {
            t.enableAutoSizing = true;
            t.fontSizeMin = smallest;
            t.fontSizeMax = t.fontSize;
            t.textWrappingMode = TextWrappingModes.NoWrap;
        }

        internal static Image Picture(string name, Transform parent, float x, float y, float w, float h)
        {
            Image img = NewUi(name, parent).gameObject.AddComponent<Image>();
            Put(img.rectTransform, x, y, w, h);
            img.raycastTarget = false;
            return img;
        }

        // A slot with an icon and a coloured edge. With an action, clicking the slot runs it.
        internal Image ItemBox(Transform parent, float x, float y, float size, float margin, Action click, out Image ring)
        {
            Image box = Picture("Slot", parent, x, y, size, size);
            MenuColors.StyleSlotBox(box);
            if (click != null) Clickable(box, click);
            Image icon = Picture("Icon", box.transform, margin, margin, size - margin * 2f, size - margin * 2f);
            icon.preserveAspect = true;
            ring = Picture("Ring", box.transform, 0f, 0f, size, size);
            MenuColors.StyleRing(ring, Color.clear);   // without a style it would be a solid white square over the icon
            return icon;
        }

        internal Button ActionButton(float x, float y, float w, float h, Action click, out TMP_Text label)
        {
            Image plate = Picture("Button", Into, x, y, w, h);
            plate.raycastTarget = true;
            Button button = plate.gameObject.AddComponent<Button>();
            button.targetGraphic = plate;
            NoKeys(button);
            MenuColors.StyleActionButton(button);
            button.onClick.AddListener(() => click());
            label = Title("Label", plate.transform, 0f, 0f, w, h - 2f, 36f);
            return button;
        }

        // A smaller, plain button: a stone plate with a coloured edge. For tabs and for + and -.
        internal Button SmallButton(float x, float y, float w, float h, string text, float size, Action click, out TMP_Text label, out Image ring)
        {
            Image plate = Picture("SmallButton", Into, x, y, w, h);
            MenuColors.StyleSlotBox(plate);
            Button button = Clickable(plate, click);
            ring = Picture("Ring", plate.transform, 0f, 0f, w, h);
            MenuColors.StyleRing(ring, MenuColors.Accent.Value);
            label = Title("Label", plate.transform, 0f, 0f, w, h - 2f, size);
            label.text = text;
            return button;
        }

        // Makes a picture react to a click, and to nothing else.
        internal static Button Clickable(Image picture, Action click)
        {
            picture.raycastTarget = true;
            var button = picture.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            NoKeys(button);
            button.onClick.AddListener(() => click());
            return button;
        }

        private static void NoKeys(Button button)
        {
            Navigation none = button.navigation;
            none.mode = Navigation.Mode.None;
            button.navigation = none;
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
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(w, h);
        }

        private static TMP_Text Make(string name, Transform parent, float x, float y, float w, float h, float size,
            TMP_FontAsset font, Color colour, TextAlignmentOptions align)
        {
            RectTransform rt = NewUi(name, parent);
            var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            Put(rt, x, y, w, h);
            if (font != null) t.font = font;
            t.fontSize = size;
            t.color = colour;
            t.alignment = align;
            t.raycastTarget = false;
            t.richText = true;
            return t;
        }
    }
}
