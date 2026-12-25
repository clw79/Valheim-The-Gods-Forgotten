using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using ItemData = ItemDrop.ItemData;

namespace TheGodsForgotten
{
    // Part of Backpack: its window, under your inventory, or under the chest while one is open.
    //
    // The slots are a copy of the game's own inventory grid (InventoryGrid) that shows our storage instead of your bag.
    // Clicks go to the same game functions, so it feels the same. With a gamepad you can't walk into this window.
    internal static partial class Backpack
    {
        internal static ConfigEntry<Vector2> PanelOffset;
        internal static ConfigEntry<float> PanelScale;
        internal static ConfigEntry<SortMode> SortBy;

        private const string Ours = "TheGodsForgotten_";   // MenuColors leaves pictures with this start alone
        private const float Pad = 26f;                     // room for the steel frame
        private const float TitleHeight = 40f, Gap = 10f, TabHeight = 58f;

        private static InventoryGui owner;
        private static RectTransform panel;
        private static InventoryGrid grid;
        private static SideTab sortTab, weightTab;
        private static TMP_Text weightText;
        private static Vector2 styledSize;

        private static void BindPanel(ConfigFile config)
        {
            PanelOffset = config.Bind(Section, "PanelOffset", Vector2.zero, "Move the backpack window (x right, y down).");
            PanelScale = config.Bind(Section, "PanelScale", 1f, new ConfigDescription(
                "Size of the backpack window. It also shrinks by itself when it would not fit on the screen.",
                new AcceptableValueRange<float>(0.5f, 1.5f)));
            SortBy = config.Bind(Section, "SortBy", SortMode.Type,
                "The order of the Sort tab: Type, Name, Weight (heaviest pile first) or Value (most valuable pile first). " +
                "Right-click the tab to change it in the game.");
        }

        private static bool PanelShown { get { return panel != null && panel.gameObject.activeInHierarchy; } }

        // ---------------------------------------------------------------- making it

        private static void MakePanel(InventoryGui gui)
        {
            if (panel != null) UnityEngine.Object.Destroy(panel.gameObject);
            owner = gui;
            styledSize = Vector2.zero;

            var go = new GameObject(Ours + "Backpack", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            go.layer = gui.m_player.gameObject.layer;
            go.GetComponent<LayoutElement>().ignoreLayout = true;
            panel = (RectTransform)go.transform;
            panel.SetParent(gui.m_player, false);
            panel.anchorMin = panel.anchorMax = Vector2.zero;   // the bag's bottom left corner
            panel.pivot = new Vector2(0f, 1f);

            var title = new GameObject("Title", typeof(RectTransform)) { layer = go.layer }.AddComponent<TextMeshProUGUI>();
            RectTransform rt = title.rectTransform;
            rt.SetParent(panel, false);
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 1f);
            rt.offsetMin = new Vector2(Pad, -Pad - TitleHeight + 10f);
            rt.offsetMax = new Vector2(-Pad, -14f);
            title.font = gui.m_containerName.font;
            title.fontSharedMaterial = gui.m_containerName.fontSharedMaterial;
            title.fontSize = Mathf.Min(gui.m_containerName.fontSize, 28f);
            title.color = gui.m_containerName.color;
            title.alignment = TextAlignmentOptions.Center;
            title.text = ItemName;
            title.raycastTarget = false;

            // Switched off while we empty it, so nothing in the copy starts running with your bag's slots.
            bool on = gui.m_playerGrid.gameObject.activeSelf;
            gui.m_playerGrid.gameObject.SetActive(false);
            GameObject copy;
            try { copy = UnityEngine.Object.Instantiate(gui.m_playerGrid.gameObject, panel, false); }
            finally { gui.m_playerGrid.gameObject.SetActive(on); }
            copy.name = Ours + "BackpackGrid";
            grid = copy.GetComponent<InventoryGrid>();
            for (int i = grid.m_gridRoot.childCount - 1; i >= 0; i--)
                UnityEngine.Object.DestroyImmediate(grid.m_gridRoot.GetChild(i).gameObject);
            var place = (RectTransform)copy.transform;
            place.anchorMin = place.anchorMax = place.pivot = new Vector2(0f, 1f);
            place.anchoredPosition = new Vector2(Pad, -Pad - TitleHeight + 10f);

            // What a click does isn't part of the copy. Take it from your bag's grid.
            InventoryGrid bag = gui.m_playerGrid;
            grid.m_onSelected = bag.m_onSelected;
            grid.m_onRightClick = bag.m_onRightClick;
            grid.m_onReleased = bag.m_onReleased;
            grid.m_onEnter = bag.m_onEnter;
            grid.OnSetTouchSelection = bag.OnSetTouchSelection;
            grid.CanDropDragOntoItem = bag.CanDropDragOntoItem;
            // Its own gamepad group that is never the active one. Sharing the bag's would move both selections at once.
            UIGroupHandler group = go.AddComponent<UIGroupHandler>();
            group.m_groupPriority = int.MinValue;
            group.SetActive(false);
            grid.m_uiGroup = group;
            copy.SetActive(true);

            sortTab = SideTab.Make(gui, panel, "Sort", "Tab_sort.png", SortStorage, NextOrder);
            weightTab = SideTab.Make(gui, panel, "Weight", "Tab_weight.png", () => { }, null);
            Transform label = weightTab.Rect.Find("Label");
            weightText = label != null ? label.GetComponent<TMP_Text>() : null;
            if (weightTab.Tip != null) weightTab.Tip.m_topic = "Weight";
            SetSortTip();
            AddWings(title);
        }

        // The red wings beside window titles are in a version that may not be here, so ask for them by name.
        private static void AddWings(TMP_Text title)
        {
            MethodInfo wings = typeof(MenuColors).GetMethod("WingTitle", BindingFlags.Static | BindingFlags.NonPublic);
            if (wings == null || wings.GetParameters().Length != 4) return;
            try { wings.Invoke(null, new object[] { title, panel, false, new Component[0] }); }
            catch (Exception ex) { Plugin.Log.LogWarning("Backpack: the title wings failed.\n" + ex); }
        }

        private static void SetSortTip()
        {
            if (sortTab == null || sortTab.Tip == null) return;
            sortTab.Tip.m_topic = "Sort";
            sortTab.Tip.m_text = "Click: sort by " + SortBy.Value.ToString().ToLowerInvariant() + "\nRight-click: change the order";
        }

        private static void SortStorage()
        {
            // Not while you hold an item: joining piles could remove the one you picked up.
            if (storage == null || owner == null || dragRef(owner) != null) return;
            InventorySort.Sort(storage, SortBy.Value, true, 0, storage.GetHeight());
            owner.m_moveItemEffects.Create(owner.transform.position, Quaternion.identity);
        }

        private static void NextOrder()
        {
            SortBy.Value = (SortMode)(((int)SortBy.Value + 1) % 4);
            SetSortTip();
            Say("Sort by " + SortBy.Value.ToString().ToLowerInvariant());
        }

        // ---------------------------------------------------------------- every frame while the inventory is open

        private static readonly MethodInfo setupDrag = AccessTools.Method(typeof(InventoryGui), "SetupDragItem");

        private static void UpdatePanel(InventoryGui gui, Player player)
        {
            Inventory before = storage;
            // Took it off while holding something from it: let go, it is still in there.
            if (Follow(player) && before != null && dragFromRef(gui) == before)
                setupDrag.Invoke(gui, new object[] { null, null, 1 });
            if (storage == null)
            {
                if (panel != null && panel.gameObject.activeSelf) panel.gameObject.SetActive(false);
                return;
            }
            if (owner != gui || panel == null) MakePanel(gui);
            if (!panel.gameObject.activeSelf) panel.gameObject.SetActive(true);

            float cell = grid.m_elementSpace;
            var slots = new Vector2(Columns * cell, storage.GetHeight() * cell);
            var size = new Vector2(slots.x + Pad * 2f, slots.y + Pad * 2f + TitleHeight - 10f);
            if (styledSize != size)
            {
                // The grid places its boxes by its own width, so the size comes first.
                styledSize = size;
                panel.sizeDelta = size;
                ((RectTransform)grid.transform).sizeDelta = slots;
                MenuColors.StylePanel(panel.GetComponent<Image>(), true);
                var tab = new Vector2(78f, TabHeight);
                sortTab.Place(gui, -1f, Pad, tab);
                weightTab.Place(gui, -1f, Pad + TabHeight + 3f, tab);
            }
            Place(gui);
            grid.UpdateInventory(storage, null, dragRef(gui) != null ? dragItemRef(gui) : null);

            float all = storage.GetTotalWeight(), felt = Carried(all);
            string text = Mathf.CeilToInt(felt).ToString();
            if (weightText != null && weightText.text != text) weightText.text = text;
            if (weightTab.Tip != null)
                weightTab.Tip.m_text = "What is in here weighs " + all.ToString("0.#") + ".\nOn your back it counts as " + felt.ToString("0.#") + ".";
        }

        private static readonly Vector3[] corners = new Vector3[4];

        // Below the bag, or below the open chest, and smaller when the screen ends before the window does.
        private static void Place(InventoryGui gui)
        {
            RectTransform bag = gui.m_player;
            float top = bag.rect.yMin;
            if (gui.m_container != null && gui.m_container.gameObject.activeInHierarchy)
            {
                gui.m_container.GetWorldCorners(corners);
                top = Mathf.Min(top, bag.InverseTransformPoint(corners[0]).y);
            }
            top -= Gap + PanelOffset.Value.y;

            float scale = PanelScale.Value;
            Canvas canvas = gui.GetComponentInParent<Canvas>();
            if (canvas != null)
            {
                ((RectTransform)canvas.rootCanvas.transform).GetWorldCorners(corners);
                float room = top - bag.InverseTransformPoint(corners[0]).y - 4f;
                scale = Mathf.Clamp(room / panel.sizeDelta.y, 0.4f, scale);
            }
            panel.localScale = new Vector3(scale, scale, 1f);
            panel.anchoredPosition = new Vector2(PanelOffset.Value.x, top - bag.rect.yMin);
        }

        [HarmonyPatch]
        private static class PanelPatches
        {
            private static bool failed;

            [HarmonyPatch(typeof(InventoryGui), "UpdateInventory")]
            [HarmonyPostfix]
            private static void AfterInventory(InventoryGui __instance, Player player)
            {
                if (failed) return;
                try { UpdatePanel(__instance, player); }
                catch (Exception ex)
                {
                    failed = true;   // this runs every frame, so report it once and stop
                    if (panel != null) panel.gameObject.SetActive(false);
                    Plugin.Log.LogError("Backpack: the window failed. What is in the backpack is safe.\n" + ex);
                }
            }
        }
    }
}
