using System;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // SmartStorage, part 1: the Weight, Sort and Take All tabs on the right side of an open chest. They come from SideTab,
    // like every tab beside the inventory, so they all have the same size and look.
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

        private static InventoryGui tabsOwner;
        private static SideTab weightTab, sortTab, takeTab;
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
                    if (tabsOwner != __instance || sortTab == null || sortTab.Rect == null) MakeTabs(__instance);
                    string weight = __instance.m_containerWeight.text;
                    if (weightTab.Label.text != weight) weightTab.Label.text = weight;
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

        // ---------------------------------------------------------------- the tabs

        private static void MakeTabs(InventoryGui gui)
        {
            tabsOwner = gui;
            nextLayout = 0f;
            weightTab = SideTab.Make(gui, gui.m_container, "Weight", "SideTab_weight.png");
            sortTab = SideTab.Make(gui, gui.m_container, "Sort", "SideTab_sort.png", SortOpenChest, NextSortOrder);
            takeTab = SideTab.Make(gui, gui.m_container, "Take All", "SideTab_takeall.png", () => gui.m_takeAllButton.onClick.Invoke());
            SetTip(weightTab, "Weight", "How much everything in here weighs.");
            SetTip(takeTab, "Take All", "Move everything to your bag.");
            SetSortTip();
        }

        private static void SetSortTip()
        {
            SetTip(sortTab, "Sort", "Click: sort by " + SortBy.Value.ToString().ToLowerInvariant() + "\nRight-click: change the order");
        }

        private static void SetTip(SideTab tab, string topic, string text)
        {
            if (tab == null || tab.Tip == null) return;
            tab.Tip.m_topic = topic;
            tab.Tip.m_text = text;
        }

        private static void PlaceTabs(InventoryGui gui)
        {
            sortTab.Rect.gameObject.SetActive(SortTab.Value);
            takeTab.Rect.gameObject.SetActive(TakeAllTab.Value);
            SideTab.Stack(gui, TabOffset.Value, weightTab, sortTab, takeTab);
            Hide(gui.m_takeAllButton.gameObject, TakeAllTab.Value);
            Hide(WeightBox(gui), true);
        }

        // Invisible and not clickable, but still there: a gamepad's Take All keeps working, and the game keeps
        // writing the weight, which our tab copies.
        private static void Hide(GameObject part, bool hide)
        {
            CanvasGroup group = part.GetComponent<CanvasGroup>();
            if (group == null)
            {
                if (!hide) return;
                group = part.AddComponent<CanvasGroup>();
            }
            group.alpha = hide ? 0f : 1f;
            group.blocksRaycasts = !hide;
        }

        // The game's own weight box: the part directly inside the chest's window that holds the number. If that part
        // also holds the item slots or the buttons, only the number itself.
        private static GameObject WeightBox(InventoryGui gui)
        {
            Transform box = gui.m_containerWeight.transform;
            while (box.parent != null && box.parent != gui.m_container) box = box.parent;
            bool shared = box.parent == null || gui.m_takeAllButton.transform.IsChildOf(box) || gui.ContainerGrid.transform.IsChildOf(box);
            return shared ? gui.m_containerWeight.gameObject : box.gameObject;
        }
    }
}
