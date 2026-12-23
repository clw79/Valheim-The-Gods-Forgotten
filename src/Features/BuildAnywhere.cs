using BepInEx.Configuration;
using HarmonyLib;

namespace TheGodsForgotten
{
    // Feature: build inside dungeons, troll caves, crypts and other interiors, and inside
    // the no-build zones around locations (villages, trader, dungeon entrances, etc.).
    //
    // How the game works (Player.UpdatePlacementGhost):
    //  - Interiors: a piece is blocked ("not in dungeon") unless EnvMan.CheckInteriorBuildingOverride()
    //    returns true (or the DungeonBuild world key is set).
    //  - No-build zones: Location.IsInsideNoBuildLocation(point) returns true. The same check also
    //    blocks removing pieces and using the hoe/pickaxe on terrain there.
    [Feature(400)]
    internal static class BuildAnywhere
    {
        private const string Section = "BuildAnywhere";

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<bool> AllowInDungeons;
        internal static ConfigEntry<bool> AllowInNoBuildZones;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Turn the BuildAnywhere feature on or off.");
            AllowInDungeons = config.Bind(Section, "AllowInDungeons", true,
                "Allow building inside dungeons, troll caves, crypts and other interiors.");
            AllowInNoBuildZones = config.Bind(Section, "AllowInNoBuildZones", true,
                "Allow building, removing pieces and editing terrain inside no-build zones " +
                "(villages, trader, dungeon entrances and other locations).");

            Plugin.Harmony.PatchAll(typeof(InteriorPatch));
            Plugin.Harmony.PatchAll(typeof(NoBuildZonePatch));
        }

        [HarmonyPatch(typeof(EnvMan), nameof(EnvMan.CheckInteriorBuildingOverride))]
        private static class InteriorPatch
        {
            private static void Postfix(ref bool __result)
            {
                if (Enabled.Value && AllowInDungeons.Value) __result = true;
            }
        }

        [HarmonyPatch(typeof(Location), nameof(Location.IsInsideNoBuildLocation))]
        private static class NoBuildZonePatch
        {
            private static void Postfix(ref bool __result)
            {
                if (Enabled.Value && AllowInNoBuildZones.Value) __result = false;
            }
        }
    }
}
