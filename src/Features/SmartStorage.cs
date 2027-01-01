using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using ItemData = ItemDrop.ItemData;

namespace TheGodsForgotten
{
    // Feature: less work with chests. Three parts, each with its own switch:
    //  - Sort and Take All tabs on the right side of an open chest (SmartStorage.Tabs.cs);
    //  - Shift+click an item in your bag to send it to a chest that already holds that item (this file);
    //  - things you throw on the ground near a chest go into it after 5 seconds (SmartStorage.Pickup.cs).
    //
    // Shift+click: the game's slots call InventoryGui.OnSelectedItem with what kind of click it was. Shift is its
    // "split the stack" click. We look first: if a chest holds the item we move it and skip the game's function,
    // otherwise the game splits the stack as usual. Alt+Shift+click always splits.
    [Feature(810)]
    internal static partial class SmartStorage
    {
        private const string Section = "SmartStorage";

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<bool> ShiftClick;
        internal static ConfigEntry<float> ShiftClickRange;

        private static readonly AccessTools.FieldRef<InventoryGui, GameObject> dragRef =
            AccessTools.FieldRefAccess<InventoryGui, GameObject>("m_dragGo");
        private static readonly AccessTools.FieldRef<InventoryGui, Container> openChestRef =
            AccessTools.FieldRefAccess<InventoryGui, Container>("m_currentContainer");

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "A Sort tab on chests, Shift+click to store an item, and chests that take in what you throw down beside them.");
            BindTabs(config);
            ShiftClick = config.Bind(Section, "ShiftClick", true,
                "Shift+click an item in your bag to send it to a chest that already holds that item: the open chest first, " +
                "then the closest one. If no chest holds it, the click splits the stack as usual. Alt+Shift+click always splits.");
            ShiftClickRange = config.Bind(Section, "ShiftClickRange", 15f,
                new ConfigDescription("How far away (m) a closed chest can be for Shift+click. 0 = only the open chest.",
                    new AcceptableValueRange<float>(0f, 50f)));
            BindPickup(config);
            if (!Enabled.Value) return;

            ChestHelper.EnsurePatched();
            Plugin.Harmony.PatchAll(typeof(TabPatch));
            Plugin.Harmony.PatchAll(typeof(ShiftClickPatch));
            Plugin.Harmony.PatchAll(typeof(PickupPatches));
        }

        // The Obliterator is a chest to the game, but it destroys what is in it. Never send anything there.
        private static bool Destroys(Container chest)
        {
            return chest.GetComponentInParent<Incinerator>() != null;
        }

        private static bool Holds(Container chest, ItemData item)
        {
            Inventory inv = chest.GetInventory();
            return inv != null && inv.ContainsItemByName(item.m_shared.m_name);
        }

        [HarmonyPatch(typeof(InventoryGui), "OnSelectedItem")]
        private static class ShiftClickPatch
        {
            private static bool Prefix(InventoryGui __instance, InventoryGrid grid, ItemData item, InventoryGrid.Modifier mod)
            {
                if (!ShiftClick.Value || item == null || mod != InventoryGrid.Modifier.Split) return true;
                // A gamepad's split button arrives here as the same kind of click, so look at the keys themselves.
                if (!ZInput.GetKey(KeyCode.LeftShift) && !ZInput.GetKey(KeyCode.RightShift)) return true;
                if (ZInput.GetKey(KeyCode.LeftAlt) || ZInput.GetKey(KeyCode.RightAlt)) return true;
                Player player = Player.m_localPlayer;
                if (player == null || player.IsTeleporting() || dragRef(__instance) != null) return true;
                if (grid.GetInventory() != player.GetInventory()) return true;
                if (item.m_shared.m_questItem || player.IsItemEquiped(item)) return true;
                return !StoreInMatching(__instance, player, item);
            }
        }

        // False when no chest holds this item.
        private static bool StoreInMatching(InventoryGui gui, Player player, ItemData item)
        {
            var chests = new List<Container>();
            Container open = openChestRef(gui);
            if (open != null && open.IsOwner() && !Destroys(open) && Holds(open, item)) chests.Add(open);
            foreach (Container c in ChestHelper.PlayerChestsNear(player.transform.position, ShiftClickRange.Value))
                if (c != open && ChestHelper.Usable(c) && ChestHelper.MayOpen(c) && !Destroys(c) && Holds(c, item)) chests.Add(c);
            if (chests.Count == 0) return false;

            string name = item.m_shared.m_name;
            string where = null;
            int stored = 0;
            player.RemoveEquipAction(item);
            foreach (Container c in chests)
            {
                if (!c.GetInventory().CanAddItem(item, 1)) continue;
                int before = item.m_stack;
                stored += before - MoveInto(c.GetInventory(), player.GetInventory(), item);
                if (where == null) where = c.m_name;
                if (!player.GetInventory().ContainsItem(item)) break;
            }
            if (stored > 0)
            {
                gui.m_moveItemEffects.Create(gui.transform.position, Quaternion.identity);
                player.Message(MessageHud.MessageType.TopLeft, name + " x" + stored + " > " + where);
            }
            else player.Message(MessageHud.MessageType.Center, "No room: every chest with " + name + " is full");
            return true;
        }

        // Moves as much as fits and returns how many stayed behind. The game's AddItem fills up piles first and, when
        // the chest is full, leaves the number that didn't fit in item.m_stack.
        private static int MoveInto(Inventory to, Inventory from, ItemData item)
        {
            to.MoveItemToThis(from, item);
            return from.ContainsItem(item) ? item.m_stack : 0;
        }
    }
}
