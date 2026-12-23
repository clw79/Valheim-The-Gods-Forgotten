using BepInEx.Configuration;
using HarmonyLib;

namespace TheGodsForgotten
{
    // Feature: workbenches, forges and every other crafting station work without a roof.
    //
    // How vanilla works:
    //  - Crafting stations (workbench, forge, artisan table, black forge, galdr table, etc.)
    //    have m_craftRequireRoof. When you use one, CraftingStation.CheckUsable measures cover
    //    at the station's roof check point. No roof gives "Needs a roof", and too little cover
    //    (open walls) gives "Too exposed". Both stop you crafting.
    //  - The fermenter checks cover every few seconds in Fermenter.UpdateCover. If it is
    //    exposed or has no roof, it stops and its timer resets.
    //  - Smelter-type stations have m_requiresRoof, checked in Smelter.UpdateRoof. Most vanilla
    //    ones have it switched off, so this switch is a safety net for any that do.
    //  - Station extensions (chopping block, tanning rack, anvils, etc.) can't be placed too close
    //    to another extension. That is the "Needs more space" message
    //    (StationExtension.OtherExtensionInRange, used only while placing).
    //
    // What this feature does:
    //  - A prefix on CraftingStation.CheckUsable switches the station's roof rule off for the
    //    duration of the check, and a postfix puts it back. The fire rule still applies.
    //  - A prefix on Fermenter.UpdateCover marks the fermenter as covered and roofed.
    //  - A postfix on Smelter.UpdateRoof marks roof-requiring smelters as roofed.
    //  - Optionally, a postfix on StationExtension.OtherExtensionInRange says no other extension
    //    is nearby, so extensions can be placed close together.
    // Each switch is read live, so you can change them in the config manager without restarting.
    [Feature(410)]
    internal static class NoRoofStations
    {
        private const string Section = "NoRoofStations";

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<bool> CraftingStations;
        internal static ConfigEntry<bool> Fermenter;
        internal static ConfigEntry<bool> Smelters;
        internal static ConfigEntry<bool> IgnoreExtensionSpacing;

        private static readonly AccessTools.FieldRef<global::Fermenter, bool> ExposedRef =
            AccessTools.FieldRefAccess<global::Fermenter, bool>("m_exposed");
        private static readonly AccessTools.FieldRef<global::Fermenter, bool> HasRoofRef =
            AccessTools.FieldRefAccess<global::Fermenter, bool>("m_hasRoof");
        private static readonly AccessTools.FieldRef<Smelter, bool> SmelterHaveRoofRef =
            AccessTools.FieldRefAccess<Smelter, bool>("m_haveRoof");

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Turn the NoRoofStations feature on or off. When on, crafting stations work " +
                "without a roof and out in the open.");
            CraftingStations = config.Bind(Section, "CraftingStations", true,
                "Workbench, forge, artisan table, black forge, galdr table and every other crafting " +
                "station work without a roof and are never 'too exposed'. They still need a fire " +
                "where vanilla asks for one.");
            Fermenter = config.Bind(Section, "Fermenter", true,
                "The fermenter works without a roof and out in the open.");
            Smelters = config.Bind(Section, "Smelters", true,
                "Smelters, kilns and other ore stations that need a roof work without one. " +
                "Vanilla stations of this kind rarely need a roof, so this mostly matters for " +
                "stations added by other mods.");
            IgnoreExtensionSpacing = config.Bind(Section, "IgnoreExtensionSpacing", false,
                "Let you place station extensions (chopping block, tanning rack, anvils, etc.) " +
                "right next to each other, skipping the 'Needs more space' rule.");

            Plugin.Harmony.PatchAll(typeof(CraftingStationPatch));
            Plugin.Harmony.PatchAll(typeof(FermenterPatch));
            Plugin.Harmony.PatchAll(typeof(SmelterPatch));
            Plugin.Harmony.PatchAll(typeof(ExtensionSpacingPatch));
        }

        [HarmonyPatch(typeof(CraftingStation), nameof(CraftingStation.CheckUsable))]
        private static class CraftingStationPatch
        {
            private static void Prefix(CraftingStation __instance, out bool __state)
            {
                __state = __instance.m_craftRequireRoof;
                if (Enabled.Value && CraftingStations.Value) __instance.m_craftRequireRoof = false;
            }

            private static void Postfix(CraftingStation __instance, bool __state)
            {
                __instance.m_craftRequireRoof = __state;
            }
        }

        [HarmonyPatch(typeof(global::Fermenter), "UpdateCover")]
        private static class FermenterPatch
        {
            private static bool Prefix(global::Fermenter __instance)
            {
                if (!Enabled.Value || !Fermenter.Value) return true;
                ExposedRef(__instance) = false;
                HasRoofRef(__instance) = true;
                return false;
            }
        }

        [HarmonyPatch(typeof(Smelter), "UpdateRoof")]
        private static class SmelterPatch
        {
            private static void Postfix(Smelter __instance)
            {
                if (Enabled.Value && Smelters.Value && __instance.m_requiresRoof)
                    SmelterHaveRoofRef(__instance) = true;
            }
        }

        [HarmonyPatch(typeof(StationExtension), nameof(StationExtension.OtherExtensionInRange))]
        private static class ExtensionSpacingPatch
        {
            private static void Postfix(ref bool __result)
            {
                if (Enabled.Value && IgnoreExtensionSpacing.Value) __result = false;
            }
        }
    }
}
