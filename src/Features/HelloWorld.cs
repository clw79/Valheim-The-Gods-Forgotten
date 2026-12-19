using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Example feature, kept small on purpose so it shows every part a feature has:
    //  1. a config section with an Enabled switch and an option,
    //  2. a Harmony patch on a game function (Player.OnSpawned runs when you enter the world),
    //  3. a hotkey checked every frame (Player.Update).
    // Copy this file to start a new feature, then delete it once the mod has real features.
    [Feature(10)]
    internal static class HelloWorld
    {
        private const string Section = "HelloWorld";

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<string> Greeting;
        internal static ConfigEntry<KeyboardShortcut> Hotkey;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Say hello when you enter the world, and again when you press the hotkey.");
            Greeting = config.Bind(Section, "Greeting", "Hello from The Gods Forgotten!",
                "The message shown in the middle of the screen.");
            Hotkey = config.Bind(Section, "Hotkey", new KeyboardShortcut(KeyCode.F9),
                "Press to show the greeting again.");

            // Patch the nested classes below. Each feature patches only its own classes, so a
            // feature that fails to load leaves the others alone.
            Plugin.Harmony.PatchAll(typeof(SpawnPatch));
            Plugin.Harmony.PatchAll(typeof(UpdatePatch));
        }

        private static void Say(Player player)
        {
            player.Message(MessageHud.MessageType.Center, Greeting.Value);
        }

        // Postfix = runs right after the game's own Player.OnSpawned.
        [HarmonyPatch(typeof(Player), "OnSpawned")]
        private static class SpawnPatch
        {
            private static void Postfix(Player __instance)
            {
                if (!Enabled.Value || __instance != Player.m_localPlayer) return;
                Say(__instance);
            }
        }

        [HarmonyPatch(typeof(Player), "Update")]
        private static class UpdatePatch
        {
            private static void Postfix(Player __instance)
            {
                if (!Enabled.Value || __instance != Player.m_localPlayer) return;
                if (Hotkey.Value.IsDown() && Util.CanUseHotkeys()) Say(__instance);
            }
        }
    }
}
