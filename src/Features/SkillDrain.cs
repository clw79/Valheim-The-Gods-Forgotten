using BepInEx.Configuration;
using HarmonyLib;

namespace TheGodsForgotten
{
    // Feature: no skill drain when you die.
    //
    // How the game does it: when you die, Player.OnDeath asks the private Player.HardDeath() whether this death
    // "counts". It counts if you haven't died in the last few minutes (m_hardDeathCooldown). A death that counts
    // calls Skills.OnDeath, which takes a share of every skill level away (Skills.LowerAllSkills, normally 5%
    // with the default world settings) and shows "Your skills have been lowered". After a death the game shows
    // the "No skill drain" timer (the soft death status effect) until the next death would count again.
    //
    // What we do:
    //  - Skills.OnDeath (prefix): lose only SkillLossPercent % of what the game would take. At 0 nothing is lost
    //    and there's no "skills lowered" message.
    //  - Player.HardDeath (prefix): with no loss at all, every death "counts", so the game never starts the
    //    "No skill drain" timer or its message (there's nothing to protect you from any more).
    // The world modifier that resets ALL skills on death (DeathSkillsReset) is left as the world owner set it.
    [Feature(330)]
    internal static class SkillDrain
    {
        private const string Section = "SkillDrain";

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<float> SkillLossPercent;
        internal static ConfigEntry<bool> HideNoDrainTimer;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Change how much skill you lose when you die (the options below). Only the player needs this.");
            SkillLossPercent = config.Bind(Section, "SkillLossPercent", 0f, new ConfigDescription(
                "How much of the game's normal skill loss on death you still take, in %. 0 = no skill drain at all, " +
                "100 = the game's normal loss.", new AcceptableValueRange<float>(0f, 100f)));
            HideNoDrainTimer = config.Bind(Section, "HideNoDrainTimer", true,
                "When SkillLossPercent is 0, don't show the \"No skill drain\" timer after a death (it means nothing then).");

            if (!Enabled.Value) return;
            Plugin.Harmony.PatchAll(typeof(Patches));
        }

        private static bool NoLoss
        {
            get { return Enabled.Value && SkillLossPercent.Value <= 0f; }
        }

        [HarmonyPatch]
        private static class Patches
        {
            [HarmonyPatch(typeof(Skills), nameof(Skills.OnDeath))]
            [HarmonyPrefix]
            private static bool LessLoss(Skills __instance)
            {
                if (!Enabled.Value) return true;
                float pct = SkillLossPercent.Value;
                if (pct >= 100f) return true;              // the game's own loss
                if (pct <= 0f) return false;               // nothing lost, no message
                __instance.LowerAllSkills(__instance.m_DeathLowerFactor * Game.m_skillReductionRate * pct / 100f);
                return false;
            }

            [HarmonyPatch(typeof(Player), "HardDeath")]
            [HarmonyPrefix]
            private static bool AlwaysCounts(ref bool __result)
            {
                if (!NoLoss || !HideNoDrainTimer.Value) return true;
                __result = true;
                return false;
            }
        }
    }
}
