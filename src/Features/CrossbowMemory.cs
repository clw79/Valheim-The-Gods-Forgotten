using System;
using BepInEx.Configuration;
using HarmonyLib;
using ItemData = ItemDrop.ItemData;

namespace TheGodsForgotten
{
    // Feature: a loaded crossbow stays loaded until you fire it, also after switching weapons, swimming,
    // putting it in a chest or logging out. Copied from Realms Reforged, with the firing check redone.
    //
    // How the game works: the player remembers ONE loaded weapon (Player.m_weaponLoaded). Taking a weapon
    // out of your hands clears it (Humanoid.UnequipItem calls ResetLoadedWeapon), and so does firing. The
    // next time you hold the crossbow, Player.UpdateWeaponLoading sees it isn't loaded and starts a reload.
    // We put a small "loaded" note on the crossbow itself, in the text store every item has
    // (ItemData.m_customData). The game saves that with the item, so the note goes wherever the crossbow goes.
    [Feature(730)]
    internal static class CrossbowMemory
    {
        private const string Section = "CrossbowMemory";
        private const string LoadedKey = "TGF.Loaded";

        internal static ConfigEntry<bool> Enabled;

        private static readonly AccessTools.FieldRef<Player, ItemData> WeaponLoaded =
            AccessTools.FieldRefAccess<Player, ItemData>("m_weaponLoaded");
        private static readonly AccessTools.FieldRef<Attack, ItemData> AttackWeapon =
            AccessTools.FieldRefAccess<Attack, ItemData>("m_weapon");
        private static readonly AccessTools.FieldRef<Attack, Humanoid> AttackCharacter =
            AccessTools.FieldRefAccess<Attack, Humanoid>("m_character");
        private static readonly Action<Player, ItemData> SetWeaponLoaded =
            AccessTools.MethodDelegate<Action<Player, ItemData>>(AccessTools.Method(typeof(Player), "SetWeaponLoaded"));

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "A loaded crossbow stays loaded until you fire it, even after switching weapons, swimming, " +
                "putting it away or logging out. Each crossbow remembers this for itself.");

            Plugin.Harmony.PatchAll(typeof(RememberLoadedPatch));
            Plugin.Harmony.PatchAll(typeof(RestoreLoadedPatch));
            Plugin.Harmony.PatchAll(typeof(ForgetOnFirePatch));
        }

        // Only crossbows. Staffs that reload with eitr keep working as in the normal game.
        private static bool IsCrossbow(ItemData item)
        {
            return item != null && item.m_shared.m_skillType == Skills.SkillType.Crossbows &&
                   item.m_shared.m_attack.m_requiresReload;
        }

        // The game finished loading a crossbow: put the note on it.
        // (The game also calls this with no weapon, to clear its own memory. The note stays then.)
        [HarmonyPatch(typeof(Player), "SetWeaponLoaded")]
        private static class RememberLoadedPatch
        {
            private static void Postfix(ItemData weapon)
            {
                if (Enabled.Value && IsCrossbow(weapon)) weapon.m_customData[LoadedKey] = "1";
            }
        }

        // The game checks the weapon in your hands all the time and starts a reload if it isn't loaded.
        // Just before that check, tell the game that a crossbow with our note is loaded, so no reload starts.
        [HarmonyPatch(typeof(Player), "UpdateWeaponLoading")]
        private static class RestoreLoadedPatch
        {
            private static void Prefix(Player __instance, ItemData weapon)
            {
                if (!Enabled.Value || !IsCrossbow(weapon) || WeaponLoaded(__instance) == weapon) return;
                if (weapon.m_customData.ContainsKey(LoadedKey)) SetWeaponLoaded(__instance, weapon);
            }
        }

        // The shot went off: take the note away. The game can also break off a shot here (while you are
        // staggered, for example) and then keeps the crossbow loaded, so we look at what the game decided.
        // This runs with the feature switched off too, so an old note can't give a free shot later.
        [HarmonyPatch(typeof(Attack), nameof(Attack.OnAttackTrigger))]
        private static class ForgetOnFirePatch
        {
            private static void Postfix(Attack __instance)
            {
                if (!__instance.m_requiresReload) return;
                Player player = AttackCharacter(__instance) as Player;
                ItemData weapon = AttackWeapon(__instance);
                if (player != null && weapon != null && WeaponLoaded(player) != weapon)
                    weapon.m_customData.Remove(LoadedKey);
            }
        }
    }
}
