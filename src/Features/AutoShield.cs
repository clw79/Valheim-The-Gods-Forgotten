using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using ItemData = ItemDrop.ItemData;
using ItemType = ItemDrop.ItemData.ItemType;

namespace TheGodsForgotten
{
    // Feature: when you take out a one-handed weapon and your off hand is empty, a shield from
    // your hotbar goes on your arm too.
    //
    // How the game works: everything you equip goes through Humanoid.EquipItem. A one-handed
    // weapon takes the right hand and keeps whatever shield or torch is in the left. We run
    // after that: if the left hand is still empty, we pick a shield and call EquipItem on it.
    // Equipping a shield never re-triggers us (it isn't a one-handed weapon).
    [Feature(530)]
    internal static class AutoShield
    {
        private const string Section = "AutoShield";
        private const string LastShieldKey = "TheGodsForgotten.LastShield";
        private const int HotbarSlots = 8;

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<bool> SearchWholeInventory;
        internal static ConfigEntry<bool> PreferLastShield;
        internal static ConfigEntry<bool> KeepTorch;
        internal static ConfigEntry<bool> SkipBrokenShields;

        private static readonly AccessTools.FieldRef<Humanoid, ItemData> leftItemRef =
            AccessTools.FieldRefAccess<Humanoid, ItemData>("m_leftItem");

        // >0 while the game re-equips gear on its own (loading the character, un-sheathing).
        // Then we leave the hands exactly as the player had them.
        private static int _gameEquipping;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "When you equip a one-handed weapon and your off hand is empty, also equip a shield from your hotbar.");
            SearchWholeInventory = config.Bind(Section, "SearchWholeInventory", false,
                "Also look for a shield anywhere in your bag and the extra slots, not just the hotbar.");
            PreferLastShield = config.Bind(Section, "PreferLastShield", true,
                "Pick the shield you used last if it's there. Otherwise the leftmost shield on the hotbar is used.");
            KeepTorch = config.Bind(Section, "KeepTorch", true,
                "Leave a torch in your off hand alone instead of swapping it for a shield. " +
                "(With an empty off hand a shield still goes on.)");
            SkipBrokenShields = config.Bind(Section, "SkipBrokenShields", true,
                "Pass over a shield with 0 durability and pick the next one. When off, a broken shield can be picked, " +
                "but the game won't let you raise it, so your off hand stays empty.");

            Plugin.Harmony.PatchAll(typeof(EquipPatch));
            Plugin.Harmony.PatchAll(typeof(GameEquipGuard));
        }

        private static bool IsType(ItemData item, ItemType type)
        {
            return item != null && item.m_shared != null && item.m_shared.m_itemType == type;
        }

        // How we remember a shield: its prefab name and quality. Saved with your character.
        private static string Key(ItemData item)
        {
            if (item == null) return "";
            string prefab = item.m_dropPrefab != null ? item.m_dropPrefab.name : item.m_shared.m_name;
            return prefab + "|" + item.m_quality;
        }

        [HarmonyPatch(typeof(Humanoid), nameof(Humanoid.EquipItem))]
        private static class EquipPatch
        {
            private static void Postfix(Humanoid __instance, ItemData item, bool __result)
            {
                if (!__result || !Enabled.Value) return;
                var player = __instance as Player;
                if (player == null || player != Player.m_localPlayer || player.IsDead()) return;

                if (IsType(item, ItemType.Shield))
                {
                    player.m_customData[LastShieldKey] = Key(item);
                    return;
                }
                if (!IsType(item, ItemType.OneHandedWeapon) || _gameEquipping > 0) return;

                ItemData left = leftItemRef(__instance);
                if (left != null)
                {
                    // Shield already up, or a torch the player wants to keep.
                    if (IsType(left, ItemType.Shield) || KeepTorch.Value) return;
                }

                ItemData shield = PickShield(player);
                if (shield == null) return;
                try { __instance.EquipItem(shield, true); }
                catch (System.Exception e) { Plugin.Log.LogWarning("AutoShield: " + e.Message); }
            }
        }

        private static ItemData PickShield(Player player)
        {
            var inv = player.GetInventory();
            if (inv == null) return null;

            // Hotbar first (left to right), then optionally the rest of the bag.
            var found = new List<ItemData>();
            int width = System.Math.Min(HotbarSlots, inv.GetWidth());
            for (int x = 0; x < width; x++) Add(found, inv.GetItemAt(x, 0));
            if (SearchWholeInventory.Value)
                foreach (var it in inv.GetAllItems()) Add(found, it);
            if (found.Count == 0) return null;

            if (PreferLastShield.Value)
            {
                string last;
                if (player.m_customData.TryGetValue(LastShieldKey, out last) && !string.IsNullOrEmpty(last))
                    foreach (var it in found)
                        if (Key(it) == last) return it;
            }
            return found[0];
        }

        private static void Add(List<ItemData> list, ItemData item)
        {
            if (!IsType(item, ItemType.Shield) || list.Contains(item)) return;
            if (SkipBrokenShields.Value && item.m_shared.m_useDurability && item.m_durability <= 0f) return;
            list.Add(item);
        }

        // The game re-equips saved gear on load and puts sheathed items back in your hands.
        // Don't add a shield in the middle of those, or a sheathed torch would knock the weapon out.
        [HarmonyPatch]
        private static class GameEquipGuard
        {
            [HarmonyPatch(typeof(Humanoid), "ShowHandItems")]
            [HarmonyPrefix]
            private static void ShowPrefix() { _gameEquipping++; }

            [HarmonyPatch(typeof(Humanoid), "ShowHandItems")]
            [HarmonyFinalizer]
            private static void ShowFinalizer() { if (_gameEquipping > 0) _gameEquipping--; }

            [HarmonyPatch(typeof(Player), "EquipInventoryItems")]
            [HarmonyPrefix]
            private static void LoadPrefix() { _gameEquipping++; }

            [HarmonyPatch(typeof(Player), "EquipInventoryItems")]
            [HarmonyFinalizer]
            private static void LoadFinalizer() { if (_gameEquipping > 0) _gameEquipping--; }
        }
    }
}
