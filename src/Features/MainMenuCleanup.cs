using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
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
    // The links bottom left are three buttons: FejdStartup.m_showChangelogButton ("Changelog", with
    // its "new" notice m_changeLogNotice), m_showEulaButton ("End-user license agreement") and
    // m_showLogButton ("Show Player.log"). Nothing in the game switches them back on after Start.
    //
    // The "You are playing a modded version of Valheim..." notice is FejdStartup.m_moddedText, which
    // Start shows when mods are loaded (Game.isModded).
    //
    // Any keyboard/gamepad "jump to" links from the main menu buttons to something we hid are cleared.
    [Feature(120)]
    internal static class MainMenuCleanup
    {
        private const string Section = "MainMenu";

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<bool> HideMerchStore;
        internal static ConfigEntry<bool> HideModdedNotice;
        internal static ConfigEntry<bool> HideCornerLinks;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Tidy up the main menu (the options below). Takes effect the next time the main menu opens.");
            HideMerchStore = config.Bind(Section, "HideMerchStore", true,
                "Hide the Merch Store button in the bottom right corner.");
            HideModdedNotice = config.Bind(Section, "HideModdedNotice", true,
                "Hide the \"You are playing a modded version of Valheim\" notice on the right.");
            HideCornerLinks = config.Bind(Section, "HideCornerLinks", true,
                "Hide the links in the bottom left corner: Changelog, End-user license agreement and Show Player.log.");
            Plugin.Harmony.PatchAll(typeof(Patches));
        }

        // What we switched off this time the menu opened.
        private static readonly System.Collections.Generic.List<GameObject> _hidden = new System.Collections.Generic.List<GameObject>();

        private static void Hide(GameObject go)
        {
            if (go == null) return;
            go.SetActive(false);
            _hidden.Add(go);
        }

        // A main menu button's "press Left/Right/Up/Down to go to" links: drop any that lead to a
        // button we switched off, so the keys don't select something invisible.
        private static void ClearLinksToHidden(Button b)
        {
            Navigation nav = b.navigation;
            if (nav.mode != Navigation.Mode.Explicit) return;
            bool changed = false;
            if (Hidden(nav.selectOnLeft)) { nav.selectOnLeft = null; changed = true; }
            if (Hidden(nav.selectOnRight)) { nav.selectOnRight = null; changed = true; }
            if (Hidden(nav.selectOnUp)) { nav.selectOnUp = null; changed = true; }
            if (Hidden(nav.selectOnDown)) { nav.selectOnDown = null; changed = true; }
            if (changed) b.navigation = nav;
        }

        private static bool Hidden(Selectable s)
        {
            if (s == null) return false;
            foreach (GameObject go in _hidden)
                if (go != null && s.transform.IsChildOf(go.transform)) return true;
            return false;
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
                    _hidden.Clear();
                    if (HideMerchStore.Value) Hide(__instance.m_merchStoreButtonParent);
                    if (HideModdedNotice.Value) Hide(__instance.m_moddedText);
                    if (HideCornerLinks.Value)
                    {
                        Hide(__instance.m_showChangelogButton);
                        Hide(__instance.m_changeLogNotice);
                        Hide(__instance.m_showEulaButton);
                        Hide(__instance.m_showLogButton);
                    }
                    if (__instance.m_menuList != null)
                        foreach (Button b in __instance.m_menuList.GetComponentsInChildren<Button>(true))
                            ClearLinksToHidden(b);
                }
                catch (System.Exception ex) { Plugin.Log.LogError("MainMenuCleanup: " + ex); }
            }
        }
    }
}
