using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // Part of InventoryTabs: the column of tabs on the bag's right edge, from top to bottom: armour, Trash, weight, Sort,
    // Store. Trash sits away from Sort and Store, so a click that misses them doesn't land on it.
    //
    // InventoryGui.UpdateInventory runs every frame while the window is up. Ours runs right after it, makes the tabs the
    // first time and keeps the column in place. The game's two tabs keep their size. Ours share the height that is left.
    internal static partial class InventoryTabs
    {
        internal static ConfigEntry<Vector2> TabOffset;

        private const float Gap = 3f, MinHeight = 40f, MaxHeight = 58f;

        private static InventoryGui owner;
        private static SideTab trashTab, sortTab, storeTab;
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
            trashTab = SideTab.Make(gui, gui.m_player, "Trash", "Tab_trash.png", Trash, null);
            sortTab = SideTab.Make(gui, gui.m_player, "Sort", "Tab_sort.png", SortBag, NextSortOrder);
            storeTab = SideTab.Make(gui, gui.m_player, "Store", "Tab_store.png", Store, null);
            SetTips();
        }

        private static void SetTips()
        {
            SetTip(sortTab, "Sort", "Click: sort by " + SortBy.Value.ToString().ToLowerInvariant() + "\nRight-click: change the order");
            SetTip(storeTab, "Quick stack", "Puts your items into nearby chests that already hold them." +
                (Favourites.Value ? "\nFavourites stay with you: " + KeyName(FavouriteKey.Value) + "+click an item to mark it." : ""));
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
            int ours = (TrashTab.Value ? 1 : 0) + (SortTab.Value ? 1 : 0) + (StoreTab.Value ? 1 : 0);
            if (ours == 0) return;   // the game's tabs stay where they are

            RectTransform armor = GameTab(gui.m_armor, gui.m_player), weight = GameTab(gui.m_weight, gui.m_player);
            if (armor == weight) weight = null;
            float width = 72f, taken = 0f;
            foreach (RectTransform tab in new[] { armor, weight })
            {
                if (tab == null) continue;
                width = tab.rect.width;
                taken += Above(tab) + tab.rect.height + Gap;
            }
            float height = Mathf.Clamp((gui.m_player.rect.height - taken - Gap * ours) / ours, MinHeight, MaxHeight);

            float top = TabOffset.Value.y;
            PlaceGameTab(armor, ref top);
            PlaceOurs(gui, trashTab, ref top, new Vector2(width, height));
            PlaceGameTab(weight, ref top);
            PlaceOurs(gui, sortTab, ref top, new Vector2(width, height));
            PlaceOurs(gui, storeTab, ref top, new Vector2(width, height));
        }

        private static void PlaceOurs(InventoryGui gui, SideTab tab, ref float top, Vector2 size)
        {
            if (!tab.Rect.gameObject.activeSelf) return;
            tab.Place(gui, TabOffset.Value.x - 1f, top, size);   // over the bag's edge by a pixel, so it reads as attached
            top += size.y + Gap;
        }

        private static void PlaceGameTab(RectTransform tab, ref float top)
        {
            if (tab == null) return;
            var size = new Vector2(tab.rect.width, tab.rect.height);
            top += Above(tab);
            tab.anchorMin = tab.anchorMax = new Vector2(1f, 1f);
            tab.pivot = new Vector2(0f, 1f);
            tab.sizeDelta = size;
            tab.anchoredPosition = new Vector2(TabOffset.Value.x - 1f, -top);
            top += size.y + Gap;
        }

        private static readonly Vector3[] corners = new Vector3[4];

        // How far the shield or the weight picture sticks out above its tab.
        private static float Above(RectTransform tab)
        {
            float above = 0f;
            foreach (Image picture in tab.GetComponentsInChildren<Image>())
            {
                if (picture.transform == tab || !picture.enabled) continue;
                picture.rectTransform.GetWorldCorners(corners);
                above = Mathf.Max(above, tab.InverseTransformPoint(corners[1]).y - tab.rect.yMax);
            }
            return Mathf.Min(above, 30f);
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
