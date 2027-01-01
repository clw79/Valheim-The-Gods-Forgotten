using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Configuration;
using HarmonyLib;

namespace TheGodsForgotten
{
    // Feature: keep your weapons, shields and tools in hand while swimming, and use them there
    // (from Realms Reforged). Works for any item, modded gear included, because we never look at
    // the item: we only stop the game from putting things away.
    //
    // How the game works: in deep water the game asks Character.IsSwimming() in three places:
    //  - Humanoid.UpdateEquipment: "swimming and not on the ground" -> put away what's in both hands.
    //  - Humanoid.EquipItem: "swimming and not on the ground" -> refuse to equip anything.
    //  - Player.Update: the Hide key (R) won't take items back out while swimming.
    // We swap each of those three questions for our own GearBlocked(), which answers "not swimming"
    // for players while this feature is on. Everything else that asks IsSwimming (moving, stamina,
    // drowning) still gets the true answer.
    //
    // The game has no swimming check on attacking or building, so once the item stays in your hand
    // those work by themselves.
    [Feature(570)]
    internal static class SwimGear
    {
        private const string Section = "SwimGear";

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<bool> AllowAttacks;

        private static readonly MethodInfo IsSwimming = AccessTools.Method(typeof(Character), nameof(Character.IsSwimming));
        private static readonly MethodInfo Blocked = AccessTools.Method(typeof(SwimGear), nameof(GearBlocked));

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Keep weapons, shields and tools in your hands while swimming, and allow equipping them in water.");
            AllowAttacks = config.Bind(Section, "AllowAttacks", true,
                "Allow attacking while swimming: swinging weapons, axes and pickaxes, and drawing bows. " +
                "Off = they stay in your hand but can't be used in deep water, also not on the sea floor. " +
                "Building with the hammer, hoe and cultivator works either way.");

            Plugin.Harmony.PatchAll(typeof(KeepPatch));
            Plugin.Harmony.PatchAll(typeof(AttackPatch));
            Plugin.Harmony.PatchAll(typeof(DrawPatch));
        }

        // Stands in for Character.IsSwimming() in the three spots above.
        public static bool GearBlocked(Character c)
        {
            if (Enabled.Value && c is Player) return false;
            return c.IsSwimming();
        }

        // Swimming out of your depth or walking on the sea floor after a dive, with attacks in water switched off.
        private static bool AttackBlocked(Humanoid h)
        {
            return Enabled.Value && !AllowAttacks.Value && h is Player && h.IsSwimming() &&
                   (!h.IsOnGround() || Swimming.UnderWater(h));
        }

        [HarmonyPatch]
        private static class KeepPatch
        {
            private static IEnumerable<MethodBase> TargetMethods()
            {
                yield return AccessTools.Method(typeof(Humanoid), "UpdateEquipment");
                yield return AccessTools.Method(typeof(Humanoid), nameof(Humanoid.EquipItem));
                yield return AccessTools.Method(typeof(Player), "Update");
            }

            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
            {
                int swapped = 0;
                foreach (CodeInstruction ins in instructions)
                {
                    if (ins.Calls(IsSwimming))
                    {
                        // Same thing goes in (the character) and comes out (yes or no), so a straight swap.
                        ins.opcode = OpCodes.Call;
                        ins.operand = Blocked;
                        swapped++;
                    }
                    yield return ins;
                }
                if (swapped == 0)
                    Plugin.Log.LogWarning("SwimGear: no swimming check found in " + original.DeclaringType.Name + "." +
                                          original.Name + " (game update?). Gear may still be put away there.");
            }
        }

        // AllowAttacks off: no swings in water.
        [HarmonyPatch(typeof(Humanoid), nameof(Humanoid.StartAttack))]
        private static class AttackPatch
        {
            private static bool Prefix(Humanoid __instance, ref bool __result)
            {
                if (!AttackBlocked(__instance)) return true;
                __result = false;
                return false;
            }
        }

        // AllowAttacks off: don't start drawing a bow either. Otherwise it would use up stamina
        // and then never fire.
        [HarmonyPatch(typeof(Attack), nameof(Attack.StartDraw))]
        private static class DrawPatch
        {
            private static bool Prefix(Humanoid character, ref bool __result)
            {
                if (!AttackBlocked(character)) return true;
                __result = false;
                return false;
            }
        }
    }
}
