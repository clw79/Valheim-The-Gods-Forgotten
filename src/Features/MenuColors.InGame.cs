using System;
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

        private static void InitInGame(ConfigFile config)
        {
            InventoryEnabled = config.Bind(InGameSection, "Inventory", true,
                "Give the inventory and crafting window the mod's look: black panels instead of wood, and the accent colour " +
                "instead of gold and orange (frames, titles, the selected recipe, item stats). Item icons keep their colours.");
            GameMenuEnabled = config.Bind(InGameSection, "GameMenu", true,
                "Give the in-game menu (Esc), its popups (quit, log out) and the game's message popups the mod's look: black panels and the accent colour.");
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
            }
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
