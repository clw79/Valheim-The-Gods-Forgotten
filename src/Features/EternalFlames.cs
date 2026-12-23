using BepInEx.Configuration;
using HarmonyLib;

namespace TheGodsForgotten
{
    // Feature: campfires, hearths, torches, sconces, braziers and every other fire
    // never run out of fuel.
    //
    // How the game works: every fire is a Fireplace. A few times a second the owner runs
    // Fireplace.UpdateFireplace(), which burns some of the fuel stored on the object (ZDO "fuel").
    // We fill the fuel back up to max just before that runs, so it never empties.
    // Hover text, turning fires on/off, and everything else keep working as normal.
    [Feature(480)]
    internal static class EternalFlames
    {
        private const string Section = "EternalFlames";

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<bool> OnlyPlayerBuilt;

        private static readonly AccessTools.FieldRef<Fireplace, ZNetView> nviewRef =
            AccessTools.FieldRefAccess<Fireplace, ZNetView>("m_nview");
        private static readonly AccessTools.FieldRef<Fireplace, Piece> pieceRef =
            AccessTools.FieldRefAccess<Fireplace, Piece>("m_piece");

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Turn the EternalFlames feature on or off. When on, fires never run out of fuel.");
            OnlyPlayerBuilt = config.Bind(Section, "OnlyPlayerBuilt", true,
                "If true, only fires that players built are affected (not ones that spawn in the world).");

            Plugin.Harmony.PatchAll(typeof(KeepFueledPatch));
        }

        [HarmonyPatch(typeof(Fireplace), "UpdateFireplace")]
        private static class KeepFueledPatch
        {
            private static void Prefix(Fireplace __instance)
            {
                if (!Enabled.Value || __instance.m_infiniteFuel) return;

                ZNetView nview = nviewRef(__instance);
                if (nview == null || !nview.IsValid() || !nview.IsOwner()) return;

                if (OnlyPlayerBuilt.Value)
                {
                    Piece piece = pieceRef(__instance);
                    if (piece == null || !piece.IsPlacedByPlayer()) return;
                }

                ZDO zdo = nview.GetZDO();
                if (zdo.GetFloat(ZDOVars.s_fuel, 0f) < __instance.m_maxFuel)
                    zdo.Set(ZDOVars.s_fuel, __instance.m_maxFuel);
            }
        }
    }
}
