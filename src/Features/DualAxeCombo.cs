using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;

namespace TheGodsForgotten
{
    // Feature: dual axes run their full combo (right, left, right ...) instead of repeating the
    // first right-hand swing over and over.
    //
    // How the game works: every melee weapon's primary attack has a chain of swings
    // (Attack.m_attackChainLevels). Attack.Start picks the next swing from the previous attack,
    // but starts over at swing 1 when:
    //   1. more than 0.2 seconds passed since the last swing finished (timeSinceLastAttack), so
    //      clicking at a normal pace instead of mashing or holding the button always restarts;
    //   2. the last swing hit something on the weapon's "reset chain if hit" list
    //      (Attack.m_resetChainIfHit). Axes have Tree on it, so chopping always restarts.
    // Dual axes are the weapons whose primary attack animation is "dualaxes" (vanilla Berserkir
    // axes and the ValheimArmory / other mod dual axes, which reuse the vanilla animation).
    // We widen the 0.2 s window and clear the reset list for them only.
    [Feature(520)]
    internal static class DualAxeCombo
    {
        private const string Section = "DualAxeCombo";
        private const float VanillaWindow = 0.2f;

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<float> ComboWindow;
        internal static ConfigEntry<bool> KeepComboOnHit;
        internal static ConfigEntry<string> Animations;
        internal static ConfigEntry<bool> AllMeleeWeapons;

        private static HashSet<string> _animations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Dual axes go through their whole combo (right, left, right...) instead of repeating the first swing.");
            ComboWindow = config.Bind(Section, "ComboWindow", 0.8f,
                new ConfigDescription(
                    "Seconds you can wait after a swing ends and still get the next swing of the combo. Vanilla is 0.2.",
                    new AcceptableValueRange<float>(0.2f, 3f)));
            KeepComboOnHit = config.Bind(Section, "KeepComboOnHit", true,
                "Hitting a tree (or anything else) doesn't restart the combo. Vanilla axes restart at the first swing after every tree hit.");
            Animations = config.Bind(Section, "Animations", "dualaxes",
                "Attack animation names that count as dual axes, comma separated. Mod weapons using the vanilla dual axe animation are covered by \"dualaxes\".");
            AllMeleeWeapons = config.Bind(Section, "AllMeleeWeapons", false,
                "Use the same longer combo window and keep-combo-on-hit for every melee weapon with a combo, not only dual axes.");

            ParseAnimations();
            Animations.SettingChanged += (s, e) => ParseAnimations();

            Plugin.Harmony.PatchAll(typeof(StartPatch));
            Plugin.Harmony.PatchAll(typeof(MeleeHitPatch));
        }

        private static void ParseAnimations()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string part in (Animations.Value ?? "").Split(','))
            {
                string name = part.Trim();
                if (name.Length > 0) set.Add(name);
            }
            _animations = set;
        }

        // True for a combo attack this feature should look after.
        private static bool Applies(Attack attack, Humanoid character)
        {
            if (!Enabled.Value || attack == null || character == null) return false;
            if (attack.m_attackChainLevels <= 1) return false;
            if (character != Player.m_localPlayer) return false;
            if (AllMeleeWeapons.Value) return attack.m_attackType == Attack.AttackType.Horizontal ||
                                              attack.m_attackType == Attack.AttackType.Vertical;
            return attack.m_attackAnimation != null && _animations.Contains(attack.m_attackAnimation);
        }

        // Before the game decides which swing to play: a pause shorter than ComboWindow counts as
        // "straight after", so the chain carries on.
        [HarmonyPatch(typeof(Attack), nameof(Attack.Start))]
        private static class StartPatch
        {
            private static void Prefix(Attack __instance, Humanoid character, ref float timeSinceLastAttack)
            {
                if (!Applies(__instance, character)) return;
                if (timeSinceLastAttack > VanillaWindow && timeSinceLastAttack <= ComboWindow.Value)
                    timeSinceLastAttack = 0f;
            }
        }

        // Before a swing deals damage: empty its "restart the combo if you hit this" list.
        // Each swing is its own copy of the weapon's attack, so the weapon itself is untouched.
        [HarmonyPatch(typeof(Attack), "DoMeleeAttack")]
        private static class MeleeHitPatch
        {
            private static void Prefix(Attack __instance, Humanoid ___m_character)
            {
                if (!KeepComboOnHit.Value || !Applies(__instance, ___m_character)) return;
                __instance.m_resetChainIfHit = DestructibleType.None;
            }
        }
    }
}
