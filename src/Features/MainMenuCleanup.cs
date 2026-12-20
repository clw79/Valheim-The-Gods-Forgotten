using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // Feature: tidy up the main menu.
    //
    // The Merch Store button (bottom right, with the T-shirt and mug) is FejdStartup.m_merchStoreButtonParent.
    // In FejdStartup.Start the game finds the button inside it and makes it the target when you press
    // Right on any main menu item (keyboard or gamepad). After Start we switch the whole thing off and
    // clear that "Right goes to Merch Store" link, so the keys don't jump to a hidden button.
    //
    // The "You are playing a modded version of Valheim..." notice is FejdStartup.m_moddedText, which
    // Start shows when mods are loaded (Game.isModded). It can be hidden too, but stays by default.
    [Feature(120)]
    internal static class MainMenuCleanup
    {
        private const string Section = "MainMenu";

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<bool> HideMerchStore;
        internal static ConfigEntry<bool> HideModdedNotice;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Tidy up the main menu (the options below). Takes effect the next time the main menu opens.");
            HideMerchStore = config.Bind(Section, "HideMerchStore", true,
                "Hide the Merch Store button in the bottom right corner.");
            HideModdedNotice = config.Bind(Section, "HideModdedNotice", false,
                "Hide the \"You are playing a modded version of Valheim\" notice on the right.");
            Plugin.Harmony.PatchAll(typeof(Patches));
        }

        [HarmonyPatch]
        private static class Patches
        {
            [HarmonyPostfix]
            [HarmonyPatch(typeof(FejdStartup), "Start")]
            private static void FejdStart(FejdStartup __instance)
            {
                if (!Enabled.Value) return;
                try
                {
                    if (HideMerchStore.Value && __instance.m_merchStoreButtonParent != null)
                    {
                        __instance.m_merchStoreButtonParent.SetActive(false);
                        if (__instance.m_menuList != null)
                            foreach (Button b in __instance.m_menuList.GetComponentsInChildren<Button>(true))
                            {
                                Navigation nav = b.navigation;
                                if (nav.mode == Navigation.Mode.Explicit && nav.selectOnRight != null &&
                                    nav.selectOnRight.transform.IsChildOf(__instance.m_merchStoreButtonParent.transform))
                                {
                                    nav.selectOnRight = null;
                                    b.navigation = nav;
                                }
                            }
                    }
                    if (HideModdedNotice.Value && __instance.m_moddedText != null)
                        __instance.m_moddedText.SetActive(false);
                }
                catch (System.Exception ex) { Plugin.Log.LogError("MainMenuCleanup: " + ex); }
            }
        }
    }
}
