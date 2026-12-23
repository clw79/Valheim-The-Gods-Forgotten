using BepInEx.Configuration;
using HarmonyLib;

namespace TheGodsForgotten
{
    // Feature: building, repairing, hoeing and planting cost no stamina.
    //
    // How vanilla works (Player.UpdatePlacement, which runs every frame while a build tool is out):
    //  - Before a place, remove or repair swing it checks HaveStamina(tool's m_attackStamina). With
    //    too little stamina the swing is refused and the stamina bar flashes.
    //  - After a successful swing it calls UseStamina(GetBuildStamina()). GetBuildStamina is the
    //    tool's attack stamina, cut by skill and status effects. Player.Repair spends the same amount.
    //  - The hammer, hoe and cultivator all go through this same code.
    //
    // What this feature does:
    //  - A prefix/finalizer on UpdatePlacement remembers which kind of tool is in use while it runs.
    //  - A prefix on Player.HaveStamina says "yes" during that window when the tool's switch is on,
    //    so an empty stamina bar never blocks a swing.
    //  - A postfix on GetBuildStamina returns 0 for switched-on tools, and vanilla's UseStamina skips
    //    a cost of 0 entirely, so stamina regen is not interrupted either.
    //  - A prefix/finalizer on Player.Repair marks hammer repairs, so repairing has its own switch.
    // Only the local player's own swings are affected. Switches are read live.
    [Feature(450)]
    internal static class FreeToolStamina
    {
        private const string Section = "FreeToolStamina";

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<bool> Building;
        internal static ConfigEntry<bool> Repairing;
        internal static ConfigEntry<bool> Hoeing;
        internal static ConfigEntry<bool> Planting;

        private enum Tool { None, Build, Hoe, Cultivator }

        private static readonly System.Func<Humanoid, ItemDrop.ItemData> GetRightItem =
            AccessTools.MethodDelegate<System.Func<Humanoid, ItemDrop.ItemData>>(
                AccessTools.Method(typeof(Humanoid), "GetRightItem"));

        private static Tool _activeTool = Tool.None;
        private static bool _inRepair;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Turn the FreeToolStamina feature on or off. When on, the switches below decide which " +
                "tool actions cost no stamina.");
            Building = config.Bind(Section, "Building", true,
                "Placing and removing pieces with the hammer (and other building tools) costs no stamina.");
            Repairing = config.Bind(Section, "Repairing", true,
                "Repairing pieces with the hammer costs no stamina.");
            Hoeing = config.Bind(Section, "Hoeing", true,
                "Levelling, raising, paving and other hoe work costs no stamina.");
            Planting = config.Bind(Section, "Planting", true,
                "Planting and cultivating with the cultivator costs no stamina.");

            Plugin.Harmony.PatchAll(typeof(UpdatePlacementPatch));
            Plugin.Harmony.PatchAll(typeof(RepairPatch));
            Plugin.Harmony.PatchAll(typeof(HaveStaminaPatch));
            Plugin.Harmony.PatchAll(typeof(BuildStaminaPatch));
        }

        private static Tool Classify(Player player)
        {
            ItemDrop.ItemData item = GetRightItem(player);
            if (item == null || item.m_shared == null || item.m_shared.m_buildPieces == null) return Tool.None;
            string name = (item.m_shared.m_name ?? "").ToLowerInvariant();
            string table = item.m_shared.m_buildPieces.name.ToLowerInvariant();
            if (name.Contains("cultivator") || table.Contains("cultivator")) return Tool.Cultivator;
            if (name.Contains("hoe") || table.Contains("hoe")) return Tool.Hoe;
            return Tool.Build;
        }

        // Is the current swing free?
        private static bool IsFree()
        {
            if (!Enabled.Value) return false;
            switch (_activeTool)
            {
                case Tool.Build: return _inRepair ? Repairing.Value : Building.Value;
                case Tool.Hoe: return Hoeing.Value;
                case Tool.Cultivator: return Planting.Value;
                default: return false;
            }
        }

        [HarmonyPatch(typeof(Player), "UpdatePlacement")]
        private static class UpdatePlacementPatch
        {
            private static void Prefix(Player __instance)
            {
                _activeTool = __instance == Player.m_localPlayer ? Classify(__instance) : Tool.None;
            }

            private static void Finalizer()
            {
                _activeTool = Tool.None;
            }
        }

        [HarmonyPatch(typeof(Player), "Repair")]
        private static class RepairPatch
        {
            private static void Prefix() { _inRepair = true; }
            private static void Finalizer() { _inRepair = false; }
        }

        [HarmonyPatch(typeof(Player), nameof(Player.HaveStamina))]
        private static class HaveStaminaPatch
        {
            private static bool Prefix(Player __instance, ref bool __result)
            {
                if (_activeTool == Tool.None || __instance != Player.m_localPlayer) return true;
                // The stamina check happens before Repair is called, so for the hammer look at the
                // selected piece to tell a repair swing from a build swing.
                bool free;
                if (_activeTool == Tool.Build)
                {
                    PieceTable table = GetRightItem(__instance)?.m_shared?.m_buildPieces;
                    Piece selected = table != null ? table.GetSelectedPiece() : null;
                    bool repair = selected != null && selected.m_repairPiece;
                    free = Enabled.Value && (repair ? Repairing.Value : Building.Value);
                }
                else
                {
                    free = IsFree();
                }
                if (!free) return true;
                __result = true;
                return false;
            }
        }

        [HarmonyPatch(typeof(Player), "GetBuildStamina")]
        private static class BuildStaminaPatch
        {
            private static void Postfix(Player __instance, ref float __result)
            {
                if (__instance == Player.m_localPlayer && IsFree()) __result = 0f;
            }
        }
    }
}
