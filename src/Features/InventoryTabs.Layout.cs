using System;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace TheGodsForgotten
{
    // Part of InventoryTabs: the column of tabs on the bag's right edge, from top to bottom: armour, Trash, weight, Sort,
    // Store. Trash sits away from Sort and Store, so a click that misses them doesn't land on it.
    //
    // InventoryGui.UpdateInventory runs every frame while the window is up. Ours runs right after it, makes the tabs the
    // first time and keeps the column in place. The game's own armour and weight tabs can't be given exactly the same shape,
    // so we hide them and show their numbers on tabs of ours. That way all five are made by SideTab and look alike.
    internal static partial class InventoryTabs
    {
        internal static ConfigEntry<Vector2> TabOffset;

        private static InventoryGui owner;
        private static SideTab armorTab, weightTab, trashTab, sortTab, storeTab;
        private static float nextLayout;

        private static void BindLayout(ConfigFile config)
        {
            TabOffset = config.Bind(Section, "TabOffset", Vector2.zero,
                "Move the column of tabs from its place on the bag's right edge (x right, y down, in UI pixels).");
        }

        [HarmonyPatch]
        private static class TabPatches
        {
            private static bool failed;

            [HarmonyPatch(typeof(InventoryGui), "UpdateInventory")]
            [HarmonyPostfix]
            private static void AfterInventory(InventoryGui __instance)
            {
                if (failed || __instance.m_player == null) return;
                try
                {
                    if (owner != __instance || sortTab == null || sortTab.Rect == null) MakeTabs(__instance);
                    CopyNumber(armorTab, __instance.m_armor);
                    CopyNumber(weightTab, __instance.m_weight);
                    if (Time.unscaledTime >= nextLayout)
                    {
                        nextLayout = Time.unscaledTime + 0.25f;
                        PlaceTabs(__instance);
                    }
                    if (Util.Typing() || UnifiedPopup.IsVisible()) return;
                    if (SortKey.Value.IsDown()) SortBag();
                    if (StoreKey.Value.IsDown()) Store();
                }
                catch (Exception ex)
                {
                    failed = true;   // this runs every frame, so report it once and stop
                    Plugin.Log.LogError("InventoryTabs: the tabs failed\n" + ex);
                }
            }

            [HarmonyPatch(typeof(InventoryGui), "Hide")]
            [HarmonyPostfix]
            private static void Closed() { ForgetTrash(); }
        }

        private static void MakeTabs(InventoryGui gui)
        {
            owner = gui;
            nextLayout = 0f;
            armorTab = SideTab.Make(gui, gui.m_player, "Armor", "SideTab_armor.png");
            trashTab = SideTab.Make(gui, gui.m_player, "Trash", "SideTab_trash.png", Trash);
            weightTab = SideTab.Make(gui, gui.m_player, "Weight", "SideTab_weight.png");
            sortTab = SideTab.Make(gui, gui.m_player, "Sort", "SideTab_sort.png", SortBag, NextSortOrder);
            storeTab = SideTab.Make(gui, gui.m_player, "Store", "SideTab_store.png", Store);
            SetTips();
        }

        private static void SetTips()
        {
            SetTip(sortTab, "Sort", "Click: sort by " + SortBy.Value.ToString().ToLowerInvariant() + "\nRight-click: change the order");
            SetTip(storeTab, "Quick stack", "Puts your items into nearby chests that already hold them." +
                (Favourites.Value ? "\nFavourites stay with you: " + KeyName(FavouriteKey.Value) + "+click an item to mark it." : ""));
            SetTip(armorTab, "Armour", "How well what you wear protects you.");
            SetTip(weightTab, "Weight", "What you carry, and the most you can carry.");
            SetTip(trashTab, "Trash", lastTrashed != null && TrashUndo.Value
                ? "Click to get back: " + NameOf(lastTrashed, lastTrashed.m_stack)
                : "Click while you hold an item to destroy it.");
        }

        private static string KeyName(KeyCode key) { return key == KeyCode.LeftAlt ? "Alt" : key.ToString(); }

        private static void SetTip(SideTab tab, string topic, string text)
        {
            if (tab == null || tab.Tip == null) return;
            tab.Tip.m_topic = topic;
            tab.Tip.m_text = text;
        }

        // ---------------------------------------------------------------- placing them

        private static void PlaceTabs(InventoryGui gui)
        {
            trashTab.Rect.gameObject.SetActive(TrashTab.Value);
            sortTab.Rect.gameObject.SetActive(SortTab.Value);
            storeTab.Rect.gameObject.SetActive(StoreTab.Value);
            SideTab.Stack(gui, TabOffset.Value, armorTab, trashTab, weightTab, sortTab, storeTab);
            HideGameTab(GameTab(gui.m_armor, gui.m_player), armorTab);
            HideGameTab(GameTab(gui.m_weight, gui.m_player), weightTab);
        }

        // The game writes the number, with its own colour when you carry too much. We only repeat it.
        private static void CopyNumber(SideTab tab, TMP_Text number)
        {
            if (number != null && tab.Label.text != number.text) tab.Label.text = number.text;
        }

        // Invisible, but still there and exactly behind our tab, because the extra slots panel measures it.
        private static void HideGameTab(RectTransform game, SideTab ours)
        {
            if (game == null) return;
            CanvasGroup group = game.GetComponent<CanvasGroup>();
            if (group == null) group = game.gameObject.AddComponent<CanvasGroup>();
            group.alpha = 0f;
            group.blocksRaycasts = false;
            game.anchorMin = game.anchorMax = ours.Rect.anchorMin;
            game.pivot = ours.Rect.pivot;
            game.sizeDelta = ours.Rect.sizeDelta;
            game.anchoredPosition = ours.Rect.anchoredPosition;
        }

        // The part directly inside the bag's window that holds this text.
        private static RectTransform GameTab(TMP_Text text, Transform window)
        {
            Transform t = text != null ? text.transform : null;
            while (t != null && t.parent != window) t = t.parent;
            return t != null && t.gameObject.activeInHierarchy ? t as RectTransform : null;
        }
    }
}
