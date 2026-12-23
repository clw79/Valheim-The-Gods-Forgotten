using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: opening a crafting station repairs everything it can repair.
    //
    // How vanilla works:
    //  - CraftingStation.Interact makes it your current station and opens the crafting menu.
    //  - The Repair button calls InventoryGui.RepairOneItem, which repairs ONE worn item per click.
    //    It takes your worn items (Inventory.GetWornItems: everything below full durability, equipped
    //    or in your bags) and the first one InventoryGui.CanRepair accepts gets full durability.
    //  - CanRepair needs the item's recipe to be crafted or repaired at this kind of station, and
    //    the station's level (capped at 4) to be at least the recipe's minimum station level.
    //  - Each repair raises the Crafting skill a little, plays the station's repair effect and shows
    //    "Repaired <item>".
    //
    // What this feature does:
    //  - A postfix on CraftingStation.Interact, once the station is open for the local player, runs
    //    vanilla's own CanRepair on every worn item and repairs all those it accepts, with the same
    //    skill gain. The repair effect plays once and one message lists how many items were fixed.
    //  - OnlyEquipped limits it to items you are wearing or holding.
    [Feature(440)]
    internal static class StationRepair
    {
        private const string Section = "StationRepair";

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<bool> OnlyEquipped;
        internal static ConfigEntry<bool> RaiseSkill;
        internal static ConfigEntry<bool> ShowMessage;

        private static readonly Func<InventoryGui, ItemDrop.ItemData, bool> CanRepair =
            AccessTools.MethodDelegate<Func<InventoryGui, ItemDrop.ItemData, bool>>(
                AccessTools.Method(typeof(InventoryGui), "CanRepair"));

        private static readonly List<ItemDrop.ItemData> Worn = new List<ItemDrop.ItemData>();

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Turn the StationRepair feature on or off. When on, opening a workbench, forge or " +
                "other crafting station repairs every item that station can repair.");
            OnlyEquipped = config.Bind(Section, "OnlyEquipped", false,
                "Only repair items you are wearing or holding, not ones in your bags.");
            RaiseSkill = config.Bind(Section, "RaiseSkill", true,
                "Give the same Crafting skill gain as repairing each item by hand.");
            ShowMessage = config.Bind(Section, "ShowMessage", true,
                "Show a message saying how many items were repaired.");

            Plugin.Harmony.PatchAll(typeof(InteractPatch));
        }

        [HarmonyPatch(typeof(CraftingStation), nameof(CraftingStation.Interact))]
        private static class InteractPatch
        {
            private static void Postfix(CraftingStation __instance, Humanoid user, bool repeat)
            {
                if (!Enabled.Value || repeat) return;
                Player player = Player.m_localPlayer;
                if (player == null || user != player) return;
                if (player.GetCurrentCraftingStation() != __instance) return; // didn't open
                if (InventoryGui.instance == null) return;
                try
                {
                    RepairAll(player, __instance);
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError("StationRepair failed.\n" + ex);
                }
            }
        }

        private static void RepairAll(Player player, CraftingStation station)
        {
            Worn.Clear();
            player.GetInventory().GetWornItems(Worn);

            int repaired = 0;
            string lastName = null;
            foreach (ItemDrop.ItemData item in Worn)
            {
                if (OnlyEquipped.Value && !item.m_equipped) continue;
                if (!CanRepair(InventoryGui.instance, item)) continue;
                float max = item.GetMaxDurability();
                if (RaiseSkill.Value)
                    player.RaiseSkill(Skills.SkillType.Crafting, 1f - item.m_durability / max);
                item.m_durability = max;
                repaired++;
                lastName = item.m_shared.m_name;
            }
            Worn.Clear();
            if (repaired == 0) return;

            station.m_repairItemDoneEffects.Create(station.transform.position, Quaternion.identity,
                null, 1f, -1);
            if (ShowMessage.Value)
            {
                string msg = repaired == 1
                    ? Localization.instance.Localize("$msg_repaired", lastName)
                    : "Repaired " + repaired + " items";
                player.Message(MessageHud.MessageType.Center, msg);
            }
        }
    }
}
