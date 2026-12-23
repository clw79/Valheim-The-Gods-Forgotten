using System.Collections.Generic;
using System.Reflection.Emit;
using BepInEx.Configuration;
using HarmonyLib;

namespace TheGodsForgotten
{
    // Feature: dig (and optionally raise) terrain further than vanilla's 8 m limit.
    //
    // How the game works (TerrainComp):
    //  - Every terrain edit is stored as an offset from the original ground height (m_levelDelta).
    //  - RaiseTerrain (pickaxe digging, hoe/cultivator raising) and LevelTerrain (hoe levelling)
    //    clamp that offset with Mathf.Clamp(delta, -8, 8).
    //  - ApplyToHeightmap, which turns the stored offsets into the ground you see and walk on,
    //    clamps the final height again to original height -8 / +8.
    //
    // This feature swaps those hard-coded 8s for the configured depth/height. Because the render
    // clamp runs on every client, players without the mod still see deep holes capped at 8 m.
    [Feature(420)]
    internal static class DeepDigging
    {
        private const string Section = "DeepDigging";
        private const float Vanilla = 8f;

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<float> MaxDigDepth;
        internal static ConfigEntry<float> MaxRaiseHeight;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Turn the DeepDigging feature on or off. When off, the vanilla 8 m limits apply " +
                "(deeper holes you already dug are kept in the world and come back when you turn it on again).");
            MaxDigDepth = config.Bind(Section, "MaxDigDepth", 32f,
                new ConfigDescription("How far below the original ground you can dig, in metres (vanilla: 8).",
                    new AcceptableValueRange<float>(1f, 200f)));
            MaxRaiseHeight = config.Bind(Section, "MaxRaiseHeight", 8f,
                new ConfigDescription("How far above the original ground you can raise terrain, in metres (vanilla: 8).",
                    new AcceptableValueRange<float>(1f, 200f)));

            Plugin.Harmony.PatchAll(typeof(EditPatch));
            Plugin.Harmony.PatchAll(typeof(RenderPatch));
        }

        public static float Depth() { return Enabled.Value ? MaxDigDepth.Value : Vanilla; }
        public static float NegDepth() { return -Depth(); }
        public static float Height() { return Enabled.Value ? MaxRaiseHeight.Value : Vanilla; }

        // Replaces each `ldc.r4 8` / `ldc.r4 -8` in a TerrainComp method with a call:
        //   -8            -> -Depth()
        //    8 then sub   ->  Depth()   (original height - 8)
        //    8 otherwise  ->  Height()  (upper bound of the clamp, or original height + 8)
        private static IEnumerable<CodeInstruction> Replace(IEnumerable<CodeInstruction> instructions, string method)
        {
            var codes = new List<CodeInstruction>(instructions);
            int replaced = 0;
            for (int i = 0; i < codes.Count; i++)
            {
                if (codes[i].opcode != OpCodes.Ldc_R4 || !(codes[i].operand is float)) continue;
                float value = (float)codes[i].operand;
                string target;
                if (value == -Vanilla) target = nameof(NegDepth);
                else if (value == Vanilla)
                    target = (i + 1 < codes.Count && codes[i + 1].opcode == OpCodes.Sub) ? nameof(Depth) : nameof(Height);
                else continue;

                codes[i].opcode = OpCodes.Call;
                codes[i].operand = AccessTools.Method(typeof(DeepDigging), target);
                replaced++;
            }
            if (replaced != 2)
                Plugin.Log.LogWarning("DeepDigging: expected 2 limits in TerrainComp." + method + ", found " + replaced +
                    ". The game may have changed; digging depth may not be fully applied.");
            return codes;
        }

        [HarmonyPatch(typeof(TerrainComp))]
        private static class EditPatch
        {
            [HarmonyTranspiler]
            [HarmonyPatch("RaiseTerrain")]
            private static IEnumerable<CodeInstruction> Raise(IEnumerable<CodeInstruction> instructions)
            {
                return Replace(instructions, "RaiseTerrain");
            }

            [HarmonyTranspiler]
            [HarmonyPatch("LevelTerrain")]
            private static IEnumerable<CodeInstruction> Level(IEnumerable<CodeInstruction> instructions)
            {
                return Replace(instructions, "LevelTerrain");
            }
        }

        [HarmonyPatch(typeof(TerrainComp), "ApplyToHeightmap")]
        private static class RenderPatch
        {
            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                return Replace(instructions, "ApplyToHeightmap");
            }
        }
    }
}
