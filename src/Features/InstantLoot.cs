using BepInEx.Configuration;
using HarmonyLib;

namespace TheGodsForgotten
{
    // Feature: creatures drop their loot the moment they die, instead of a few seconds later
    // when the body vanishes. Copied from Realms Reforged.
    //
    // How the game works: Character.OnDeath spawns a ragdoll (the floppy body) and calls
    // Ragdoll.Setup on it. If the ragdoll has m_dropItems set, Setup saves the loot list onto the
    // body and OnDeath switches off the creature's own drops. The loot then appears when the body
    // is removed, wherever it has rolled to by then.
    // We clear m_dropItems on the new body just before Setup runs. The game then leaves the
    // creature's own drops on, and CharacterDrop.OnDeath drops them right away where it died.
    // The loot list is still made once, by the same game function, so amounts and chances are the same.
    [Feature(720)]
    internal static class InstantLoot
    {
        private const string Section = "InstantLoot";

        internal static ConfigEntry<bool> Enabled;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Creatures drop their loot the moment they die, at the spot where they died, instead of when the " +
                "body vanishes. In multiplayer, the player whose game runs the creature (usually the closest one) " +
                "needs this on.");

            Plugin.Harmony.PatchAll(typeof(RagdollSetupPatch));
        }

        [HarmonyPatch(typeof(Ragdoll), nameof(Ragdoll.Setup))]
        private static class RagdollSetupPatch
        {
            private static void Prefix(Ragdoll __instance, CharacterDrop characterDrop)
            {
                // A body without a loot list (a player's, for example) is left alone.
                // Only this one spawned body is changed, never the original template.
                if (Enabled.Value && characterDrop) __instance.m_dropItems = false;
            }
        }
    }
}
