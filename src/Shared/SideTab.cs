using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // Shared helper: a tab on the right edge of an inventory window, with a picture above its name, in the look of the
    // game's armour and weight tabs. The feature that makes it also places it, with Place.
    internal class SideTab
    {
        internal RectTransform Rect;
        internal UITooltip Tip;   // null when the game's tooltip box could not be found

        private Image back;
        private Button button;
        private Vector2 styledSize;

        internal static SideTab Make(InventoryGui gui, RectTransform window, string label, string icon, Action click, Action rightClick)
        {
            var tab = new SideTab();
            var go = new GameObject("TheGodsForgotten_SideTab" + label,
                typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
            go.layer = window.gameObject.layer;
            go.GetComponent<LayoutElement>().ignoreLayout = true;
            RectTransform rt = tab.Rect = (RectTransform)go.transform;
            rt.SetParent(window, false);
            rt.anchorMin = rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0f, 1f);

            tab.back = go.GetComponent<Image>();
            tab.button = go.GetComponent<Button>();
            tab.button.navigation = new Navigation { mode = Navigation.Mode.None };
            ColorBlock colors = tab.button.colors;
            colors.colorMultiplier = 1.6f;   // above 1, so pointing at the tab can light it up
            colors.normalColor = colors.selectedColor = new Color(0.625f, 0.625f, 0.625f, 0.625f);
            colors.highlightedColor = new Color(0.75f, 1f, 1f, 0.7f);
            colors.pressedColor = new Color(0.45f, 0.6f, 0.65f, 0.7f);
            tab.button.colors = colors;
            tab.button.onClick.AddListener(() => click());
            if (rightClick != null) go.AddComponent<RightClick>().Do = rightClick;

            Image picture = Child(rt, "Icon", new Vector2(0f, 0.34f), Vector2.one, new Vector2(6f, 0f), new Vector2(-6f, -5f))
                .AddComponent<Image>();
            picture.sprite = Util.LoadSprite(icon);
            picture.enabled = picture.sprite != null;
            // This start of the name keeps MenuColors from recolouring it.
            if (picture.enabled) picture.sprite.name = picture.sprite.texture.name = "TheGodsForgotten_" + icon;
            picture.preserveAspect = true;
            picture.raycastTarget = false;

            var text = Child(rt, "Label", Vector2.zero, new Vector2(1f, 0.38f), new Vector2(5f, 3f), new Vector2(-5f, 0f))
                .AddComponent<TextMeshProUGUI>();
            text.font = gui.m_containerName.font;
            text.text = label;
            text.alignment = TextAlignmentOptions.Center;
            text.enableAutoSizing = true;
            text.fontSizeMin = 9f;
            text.fontSizeMax = 15f;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.color = MenuColors.PlateLabelColor;
            text.raycastTarget = false;

            // The box that pops up when you point at the tab: borrowed from the item slots.
            InventoryElement slot = gui.m_playerGrid.GetComponentInChildren<InventoryElement>(true);
            if (slot != null && slot.m_tooltip != null && slot.m_tooltip.m_tooltipPrefab != null)
            {
                tab.Tip = go.AddComponent<UITooltip>();
                tab.Tip.m_tooltipPrefab = slot.m_tooltip.m_tooltipPrefab;
            }
            return tab;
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

        // x from the window's right edge, top from its top edge. The plate is redone when the size changed, because the
        // steel frame's corners depend on it.
        internal void Place(InventoryGui gui, float x, float top, Vector2 size)
        {
            Rect.sizeDelta = size;
            Rect.anchoredPosition = new Vector2(x, -top);
            if (styledSize == size) return;
            styledSize = size;
            Image lit = MenuColors.FrameSideTab(back);
            if (lit == null)
            {
                Image game = gui.m_takeAllButton.GetComponent<Image>();
                if (game != null) { back.sprite = game.sprite; back.type = game.type; }
                lit = back;
            }
            button.targetGraphic = lit;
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
