using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // Shared helper: the tabs on the right edge of the inventory windows, with a picture above a name or a number.
    // Every tab in the mod is made here and has the same size, colours and spacing, so they all look alike: armour,
    // Trash, weight, Sort and Store beside the bag, and those beside a chest or the backpack.
    //
    // Make the tabs once, then call Stack to put them under each other. A tab that is switched off (its Rect's
    // gameObject is inactive) is skipped.
    internal class SideTab
    {
        // In UI pixels. The height is worked out from the bag, so that five of them always fit beside it (see FitHeight).
        internal const float Width = 86f, MaxHeight = 64f, Gap = 3f;
        private const int MostTabs = 5;   // beside the bag: armour, Trash, weight, Sort, Store
        private const float Inset = 6f;   // how far the column stays inside the window's top and bottom
        private const float Under = 6f;   // how much of a tab hides under the window's frame

        internal RectTransform Rect;
        internal TMP_Text Label;
        internal UITooltip Tip;   // null when the game's tooltip box could not be found

        private Image back;
        private Button button;    // null on a tab that only shows something
        private float styledHeight;

        // icon is a file in src/Assets. Without a click, the tab only shows something and doesn't light up.
        internal static SideTab Make(InventoryGui gui, RectTransform window, string label, string icon, Action click = null,
                                     Action rightClick = null)
        {
            var tab = new SideTab();
            var go = new GameObject("TheGodsForgotten_SideTab" + label,
                typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            go.layer = window.gameObject.layer;
            go.GetComponent<LayoutElement>().ignoreLayout = true;
            RectTransform rt = tab.Rect = (RectTransform)go.transform;
            rt.SetParent(window, false);
            rt.anchorMin = rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.sizeDelta = new Vector2(Width, MaxHeight);
            rt.SetAsFirstSibling();   // behind the window's own frame, so the tab comes out from under its edge

            tab.back = go.GetComponent<Image>();
            if (click != null) tab.MakeButton(go, click);
            if (rightClick != null) go.AddComponent<RightClick>().Do = rightClick;

            // Picture and name are placed as shares of the tab's height, so they shrink along with it.
            Image picture = Child(rt, "Icon", new Vector2(0f, 0.5f), new Vector2(1f, 0.9f), new Vector2(Under, 0f), Vector2.zero)
                .AddComponent<Image>();
            picture.sprite = Util.LoadSprite(icon);
            picture.enabled = picture.sprite != null;
            // This start of the name keeps MenuColors from recolouring it.
            if (picture.enabled) picture.sprite.name = picture.sprite.texture.name = "TheGodsForgotten_" + icon;
            picture.preserveAspect = true;
            picture.raycastTarget = false;

            var text = Child(rt, "Label", new Vector2(0f, 0.22f), new Vector2(1f, 0.52f), new Vector2(Under + 5f, 0f), new Vector2(-5f, 0f))
                .AddComponent<TextMeshProUGUI>();
            // The lettering of the game's own weight number.
            text.font = gui.m_weight.font;
            text.fontSharedMaterial = gui.m_weight.fontSharedMaterial;
            text.color = gui.m_weight.color;
            text.fontStyle = gui.m_weight.fontStyle;
            text.text = label;
            text.alignment = TextAlignmentOptions.Center;
            text.enableAutoSizing = true;
            text.fontSizeMin = 9f;
            text.fontSizeMax = 17f;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.raycastTarget = false;
            tab.Label = text;

            // The box that pops up when you point at the tab: borrowed from the item slots.
            InventoryElement slot = gui.m_playerGrid.GetComponentInChildren<InventoryElement>(true);
            if (slot != null && slot.m_tooltip != null && slot.m_tooltip.m_tooltipPrefab != null)
            {
                tab.Tip = go.AddComponent<UITooltip>();
                tab.Tip.m_tooltipPrefab = slot.m_tooltip.m_tooltipPrefab;
            }
            return tab;
        }

        private void MakeButton(GameObject go, Action click)
        {
            button = go.AddComponent<Button>();
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            ColorBlock colors = button.colors;
            colors.colorMultiplier = 1.6f;   // above 1, so pointing at the tab can light it up
            colors.normalColor = colors.selectedColor = new Color(0.625f, 0.625f, 0.625f, 0.625f);
            colors.highlightedColor = new Color(0.75f, 1f, 1f, 0.7f);
            colors.pressedColor = new Color(0.45f, 0.6f, 0.65f, 0.7f);
            button.colors = colors;
            button.onClick.AddListener(() => click());
        }

        private static GameObject Child(RectTransform parent, string name, Vector2 anchorMin, Vector2 anchorMax,
                                        Vector2 offsetMin, Vector2 offsetMax)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = offsetMin;
            rt.offsetMax = offsetMax;
            return go;
        }

        // Puts the tabs under each other on the window's right edge. offset moves the whole column (x right, y down).
        // Call it again now and then while the window is open, so the tabs follow when a window changes size.
        internal static void Stack(InventoryGui gui, Vector2 offset, params SideTab[] tabs)
        {
            int count = 0;
            RectTransform window = null;
            foreach (SideTab tab in tabs)
            {
                if (tab == null || !tab.Rect.gameObject.activeSelf) continue;
                count++;
                window = (RectTransform)tab.Rect.parent;
            }
            if (count == 0) return;

            UnityEngine.Rect board = Board(window), bag = Board(gui.m_player);
            if (board.height < 1f || bag.height < 1f) return;   // not laid out yet
            // Every tab in the mod gets the height that fits the bag. Only a window too low for that gets lower tabs.
            float height = Mathf.Min(FitHeight(bag, MostTabs), FitHeight(board, count));
            float x = board.xMax - window.rect.xMax - Under + offset.x;
            float y = board.yMax - window.rect.yMax - Inset - offset.y;
            foreach (SideTab tab in tabs)
            {
                if (tab == null || !tab.Rect.gameObject.activeSelf) continue;
                tab.Rect.anchoredPosition = new Vector2(x, y);
                y -= height + Gap;
                if (tab.Label.color != gui.m_weight.color) tab.Label.color = gui.m_weight.color;
                if (tab.styledHeight == height) continue;
                tab.styledHeight = height;
                tab.Rect.sizeDelta = new Vector2(Width, height);
                tab.Style(gui);   // the frame's corners and the knot are drawn to fit the size
            }
        }

        // The height at which this many tabs, with the gaps between them, stay between the board's top and bottom.
        internal static float FitHeight(UnityEngine.Rect board, int count)
        {
            return Mathf.Min(MaxHeight, Mathf.Floor((board.height - 2f * Inset - (count - 1) * Gap) / count));
        }

        private static readonly Vector3[] corners = new Vector3[4];

        // The visible window, in the window's own space. The game lays its windows out in a different area than the one
        // it draws: what you see is a child named Bkg.
        private static UnityEngine.Rect Board(RectTransform window) { return Board(window, window); }

        // The same, measured in another window's space, so two windows can be lined up with each other.
        internal static UnityEngine.Rect Board(RectTransform window, RectTransform space)
        {
            var board = window.Find("Bkg") as RectTransform;
            return RectIn(board != null ? board : window, space);
        }

        // Where a part of the screen sits, in the space of a window.
        internal static UnityEngine.Rect RectIn(RectTransform part, RectTransform space)
        {
            part.GetWorldCorners(corners);
            Vector3 low = space.InverseTransformPoint(corners[0]), high = space.InverseTransformPoint(corners[2]);
            return UnityEngine.Rect.MinMaxRect(low.x, low.y, high.x, high.y);
        }

        private void Style(InventoryGui gui)
        {
            Image lit = MenuColors.FrameSideTab(back);
            if (lit == null)
            {
                // The steel look is switched off: one of the game's own pictures.
                Image game = gui.m_takeAllButton.GetComponent<Image>();
                if (game != null) { back.sprite = game.sprite; back.type = game.type; }
                lit = back;
            }
            if (button != null) button.targetGraphic = lit;
        }

        // The game's Button only listens to the left mouse button.
        private class RightClick : MonoBehaviour, IPointerClickHandler
        {
            internal Action Do;

            public void OnPointerClick(PointerEventData e)
            {
                if (e.button == PointerEventData.InputButton.Right && Do != null) Do();
            }
        }
    }
}
