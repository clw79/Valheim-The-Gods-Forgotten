using System;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // [InGameColors]: the same look in the game's own windows, starting with the inventory and crafting
    // window (InventoryGui: your inventory grid, the character panel with its tabs, the crafting list and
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

        private static void InitInGame(ConfigFile config)
        {
            InventoryEnabled = config.Bind(InGameSection, "Inventory", true,
                "Give the inventory and crafting window the mod's look: black panels instead of wood, and the accent colour " +
                "instead of gold and orange (frames, titles, the selected recipe, item stats). Item icons keep their colours.");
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

        [HarmonyPatch]
        private static class InGamePatches
        {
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
