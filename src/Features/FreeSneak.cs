using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: sneaking (crouch-walking) costs no stamina when no enemy is around.
    //
    // How vanilla works:
    //  - Every physics step, Character.UpdateWalking calls OnSneaking(dt) while you are crouched and
    //    moving. Player.OnSneaking works out the drain (5 per second, less with Sneak skill and gear),
    //    calls UseStamina with it, flashes the stamina bar if it is empty, and once a second raises the
    //    Sneak skill (full rate near unalerted enemies, a tenth otherwise).
    //  - Player.UpdateCrouch stands you up when stamina runs out.
    //
    // What this feature does:
    //  - A prefix on Player.OnSneaking checks (at most twice a second) whether any living creature
    //    that is hostile to you is within Radius. If none is, it opens a "free" window until the
    //    method ends (finalizer closes it).
    //  - During that window, Player.UseStamina does nothing (so stamina also keeps regenerating) and
    //    Player.HaveStamina says yes (so the empty-bar flash doesn't show). Skill gain is untouched.
    // Only the local player is affected. Settings are read live.
    [Feature(460)]
    internal static class FreeSneak
    {
        private const string Section = "FreeSneak";

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<float> Radius;
        internal static ConfigEntry<bool> AnimalsCount;

        private static bool _free;
        private static float _nextCheck;
        private static bool _enemyNear;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Sneaking (crouch-walking) costs no stamina when no enemy is within Radius. With an enemy " +
                "nearby it drains stamina like vanilla.");
            Radius = config.Bind(Section, "Radius", 30f,
                new ConfigDescription("How close (metres) a hostile creature has to be for sneaking to cost " +
                    "stamina again. Most creatures can see about 20-30 m.",
                    new AcceptableValueRange<float>(5f, 100f)));
            AnimalsCount = config.Bind(Section, "AnimalsCount", true,
                "Wild animals you can hunt (deer, boars, hares...) count as 'someone nearby', so stalking " +
                "prey still costs stamina. Off: only creatures that fight back count. Tamed animals never count.");

            Plugin.Harmony.PatchAll(typeof(OnSneakingPatch));
            Plugin.Harmony.PatchAll(typeof(UseStaminaPatch));
            Plugin.Harmony.PatchAll(typeof(HaveStaminaPatch));
        }

        private static bool EnemyNear(Player player)
        {
            if (Time.time < _nextCheck) return _enemyNear;
            _nextCheck = Time.time + 0.5f;

            Vector3 pos = player.transform.position;
            float range = Radius.Value;
            float rangeSq = range * range;
            bool found = false;
            foreach (Character c in Character.GetAllCharacters())
            {
                if (c == null || c == player || c.IsDead()) continue;
                if ((c.transform.position - pos).sqrMagnitude > rangeSq) continue;
                if (!BaseAI.IsEnemy(player, c)) continue;
                if (!AnimalsCount.Value && c.GetFaction() == Character.Faction.AnimalsVeg) continue;
                found = true;
                break;
            }
            _enemyNear = found;
            return found;
        }

        [HarmonyPatch(typeof(Player), "OnSneaking")]
        private static class OnSneakingPatch
        {
            private static void Prefix(Player __instance)
            {
                _free = Enabled.Value && __instance == Player.m_localPlayer && !EnemyNear(__instance);
            }

            private static void Finalizer()
            {
                _free = false;
            }
        }

        [HarmonyPatch(typeof(Player), nameof(Player.UseStamina))]
        private static class UseStaminaPatch
        {
            private static bool Prefix(Player __instance)
            {
                return !(_free && __instance == Player.m_localPlayer);
            }
        }

        [HarmonyPatch(typeof(Player), nameof(Player.HaveStamina))]
        private static class HaveStaminaPatch
        {
            private static bool Prefix(Player __instance, ref bool __result)
            {
                if (!_free || __instance != Player.m_localPlayer) return true;
                __result = true;
                return false;
            }
        }
    }
}
