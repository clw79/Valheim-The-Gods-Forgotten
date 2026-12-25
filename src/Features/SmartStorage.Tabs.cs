using System;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // SmartStorage, part 1: the Sort and Take All tabs on the right side of an open chest, in the look of the armour
    // and weight tabs beside the inventory.
    //
    // InventoryGui.UpdateContainer runs every frame while the window is up and shows the chest panel (m_container).
    // Our patch runs right after it, makes the tabs the first time, and keeps them in place.
    internal static partial class SmartStorage
    {
        internal static ConfigEntry<bool> SortTab;
        internal static ConfigEntry<bool> TakeAllTab;
        internal static ConfigEntry<SortMode> SortBy;
        internal static ConfigEntry<bool> JoinStacks;
        internal static ConfigEntry<Vector2> TabOffset;

        private const float TabHeight = 58f, TabGap = 3f, TabTop = 14f;

        private static InventoryGui tabsOwner;
        private static RectTransform sortTab, takeTab;
        private static UITooltip sortTip;
        private static float nextLayout;

        private static void BindTabs(ConfigFile config)
        {
            SortTab = config.Bind(Section, "SortTab", true, "Show a Sort tab on the right side of an open chest.");
            TakeAllTab = config.Bind(Section, "TakeAllTab", true,
                "Show Take All as a tab under Sort, instead of the game's Take All button.");
            SortBy = config.Bind(Section, "SortBy", SortMode.Type,
                "The order Sort uses: Type (weapons, tools, armour, food, materials...), Name, Weight (heaviest pile first) " +
                "or Value (most valuable pile first). Right-click the Sort tab to change it in the game.");
            JoinStacks = config.Bind(Section, "JoinStacks", true,
                "Sorting also joins piles of the same item: three piles of 20 wood become 50 and 10.");
            TabOffset = config.Bind(Section, "TabOffset", Vector2.zero,
                "Move the tabs from their place on the chest's right edge (x right, y down, in UI pixels).");
        }

        [HarmonyPatch(typeof(InventoryGui), "UpdateContainer")]
        private static class TabPatch
        {
            private static bool failed;

            private static void Postfix(InventoryGui __instance)
            {
                if (failed || __instance.m_container == null || !__instance.m_container.gameObject.activeInHierarchy) return;
                try
                {
                    if (tabsOwner != __instance || sortTab == null) MakeTabs(__instance);
                    if (Time.unscaledTime < nextLayout) return;
                    nextLayout = Time.unscaledTime + 0.25f;
                    PlaceTabs(__instance);
                }
                catch (Exception ex)
                {
                    failed = true;   // this runs every frame, so report it once and stop
                    Plugin.Log.LogError("SmartStorage: the chest tabs failed\n" + ex);
                }
            }
        }

        private static void SortOpenChest()
        {
            InventoryGui gui = InventoryGui.instance;
            Container chest = gui != null ? openChestRef(gui) : null;
            // Not while you hold an item: joining piles could remove the one you picked up.
            if (chest == null || !chest.IsOwner() || dragRef(gui) != null) return;
            Inventory inv = chest.GetInventory();
            InventorySort.Sort(inv, SortBy.Value, JoinStacks.Value, 0, inv.GetHeight());
            gui.m_moveItemEffects.Create(gui.transform.position, Quaternion.identity);
        }

        private static void NextSortOrder()
        {
            SortBy.Value = (SortMode)(((int)SortBy.Value + 1) % 4);
            SetSortTip();
            if (Player.m_localPlayer != null)
                Player.m_localPlayer.Message(MessageHud.MessageType.Center, "Sort by " + SortBy.Value.ToString().ToLowerInvariant());
        }

        private static void SetSortTip()
        {
            if (sortTip != null)
                sortTip.m_text = "Click: sort by " + SortBy.Value.ToString().ToLowerInvariant() + "\nRight-click: change the order";
        }

        // ---------------------------------------------------------------- making the tabs

        private static void MakeTabs(InventoryGui gui)
        {
            tabsOwner = gui;
            nextLayout = 0f;
            sortTab = MakeTab(gui, "Sort", "Tab_sort.png", SortOpenChest, NextSortOrder);
            takeTab = MakeTab(gui, "Take All", "Tab_takeall.png", () => gui.m_takeAllButton.onClick.Invoke(), null);

            // The box that pops up when you point at the tab: borrowed from the item slots.
            InventoryElement slot = gui.m_playerGrid.GetComponentInChildren<InventoryElement>(true);
            if (slot != null && slot.m_tooltip != null && slot.m_tooltip.m_tooltipPrefab != null)
            {
                sortTip = sortTab.gameObject.AddComponent<UITooltip>();
                sortTip.m_tooltipPrefab = slot.m_tooltip.m_tooltipPrefab;
                sortTip.m_topic = "Sort";
                SetSortTip();
            }
        }

        private static RectTransform MakeTab(InventoryGui gui, string label, string icon, Action click, Action rightClick)
        {
            var go = new GameObject("TheGodsForgotten_Tab" + label.Replace(" ", ""),
                typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
            go.layer = gui.m_container.gameObject.layer;
            go.GetComponent<LayoutElement>().ignoreLayout = true;
            var rt = (RectTransform)go.transform;
            rt.SetParent(gui.m_container, false);
            rt.anchorMin = rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.sizeDelta = new Vector2(72f, TabHeight);

            Image back = go.GetComponent<Image>();
            if (!MenuColors.StyleSideTab(back))
            {
                Image game = gui.m_takeAllButton.GetComponent<Image>();
                if (game != null) { back.sprite = game.sprite; back.type = game.type; }
            }
            Button button = go.GetComponent<Button>();
            button.targetGraphic = back;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            ColorBlock colors = button.colors;
            colors.colorMultiplier = 1.6f;   // above 1, so pointing at the tab can light it up
            colors.normalColor = colors.selectedColor = new Color(0.625f, 0.625f, 0.625f, 0.625f);
            colors.highlightedColor = new Color(0.75f, 1f, 1f, 0.7f);
            colors.pressedColor = new Color(0.45f, 0.6f, 0.65f, 0.7f);
            button.colors = colors;
            button.onClick.AddListener(() => click());
            if (rightClick != null) go.AddComponent<RightClick>().Do = rightClick;

            var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
            iconGo.layer = go.layer;
            var irt = (RectTransform)iconGo.transform;
            irt.SetParent(rt, false);
            irt.anchorMin = new Vector2(0f, 0.36f);
            irt.anchorMax = Vector2.one;
            irt.offsetMin = new Vector2(6f, 0f);
            irt.offsetMax = new Vector2(-6f, -6f);
            Image picture = iconGo.GetComponent<Image>();
            picture.sprite = TabIcon(icon);
            picture.enabled = picture.sprite != null;
            picture.preserveAspect = true;
            picture.raycastTarget = false;

            var textGo = new GameObject("Label", typeof(RectTransform));
            textGo.layer = go.layer;
            var trt = (RectTransform)textGo.transform;
            trt.SetParent(rt, false);
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = new Vector2(1f, 0.38f);
            trt.offsetMin = new Vector2(4f, 4f);
            trt.offsetMax = new Vector2(-4f, 0f);
            var text = textGo.AddComponent<TextMeshProUGUI>();
            text.font = gui.m_containerName.font;
            text.text = label;
            text.alignment = TextAlignmentOptions.Center;
            text.enableAutoSizing = true;
            text.fontSizeMin = 9f;
            text.fontSizeMax = 15f;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.color = MenuColors.PlateLabelColor;
            text.raycastTarget = false;
            return rt;
        }

        private static Sprite TabIcon(string file)
        {
            Sprite sprite = Util.LoadSprite(file);
            // This start of the name keeps MenuColors from recolouring it.
            if (sprite != null) sprite.name = sprite.texture.name = "TheGodsForgotten_" + file;
            return sprite;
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

        // ---------------------------------------------------------------- placing them

        private static readonly Vector3[] corners = new Vector3[4];

        private static void PlaceTabs(InventoryGui gui)
        {
            sortTab.gameObject.SetActive(SortTab.Value);
            takeTab.gameObject.SetActive(TakeAllTab.Value);
            HideGameButton(gui.m_takeAllButton, TakeAllTab.Value);

            // The chest's own weight box can sit on the same edge. Go around it.
            Rect panel = gui.m_container.rect;
            float top = TabTop + TabOffset.Value.y, width = sortTab.sizeDelta.x;
            float boxTop = 0f, boxBottom = 0f;
            RectTransform box = ChildHolding(gui.m_containerWeight, gui.m_container);
            if (box != null && box.gameObject.activeInHierarchy)
            {
                box.GetWorldCorners(corners);
                Vector3 low = gui.m_container.InverseTransformPoint(corners[0]), high = gui.m_container.InverseTransformPoint(corners[2]);
                if (high.x > panel.xMax + 4f && low.x < panel.xMax + width)
                {
                    boxTop = panel.yMax - high.y;
                    boxBottom = panel.yMax - low.y;
                }
            }
            foreach (RectTransform tab in new[] { sortTab, takeTab })
            {
                if (!tab.gameObject.activeSelf) continue;
                if (top < boxBottom && top + TabHeight > boxTop) top = boxBottom + TabGap;
                tab.anchoredPosition = new Vector2(TabOffset.Value.x - 1f, -top);
                top += TabHeight + TabGap;
            }
        }

        // Invisible and not clickable, but still there, so a gamepad's Take All button keeps working.
        private static void HideGameButton(Button button, bool hide)
        {
            CanvasGroup group = button.GetComponent<CanvasGroup>();
            if (group == null)
            {
                if (!hide) return;
                group = button.gameObject.AddComponent<CanvasGroup>();
            }
            group.alpha = hide ? 0f : 1f;
            group.blocksRaycasts = !hide;
        }

        // The part directly inside panel that holds this text.
        private static RectTransform ChildHolding(TMP_Text text, Transform panel)
        {
            Transform t = text != null ? text.transform : null;
            while (t != null && t.parent != panel) t = t.parent;
            return t as RectTransform;
        }
    }
}
