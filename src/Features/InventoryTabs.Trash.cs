using System;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using ItemData = ItemDrop.ItemData;

namespace TheGodsForgotten
{
    // Part of InventoryTabs: the Trash tab. Pick up an item, click Trash, answer Yes. Until you close the inventory, a
    // click on Trash with empty hands brings the last item back.
    internal static partial class InventoryTabs
    {
        internal static ConfigEntry<bool> AskBeforeTrash, TrashUndo;

        private static readonly AccessTools.FieldRef<InventoryGui, ItemData> dragItemRef =
            AccessTools.FieldRefAccess<InventoryGui, ItemData>("m_dragItem");
        private static readonly AccessTools.FieldRef<InventoryGui, Inventory> dragFromRef =
            AccessTools.FieldRefAccess<InventoryGui, Inventory>("m_dragInventory");
        private static readonly AccessTools.FieldRef<InventoryGui, int> dragAmountRef =
            AccessTools.FieldRefAccess<InventoryGui, int>("m_dragAmount");
        private static readonly MethodInfo setupDrag = AccessTools.Method(typeof(InventoryGui), "SetupDragItem");
        private static readonly MethodInfo updateCrafting = AccessTools.Method(typeof(InventoryGui), "UpdateCraftingPanel");

        private static ItemData lastTrashed;

        private static void BindTrash(ConfigFile config)
        {
            TrashTab = config.Bind(Section, "TrashTab", true,
                "Show the Trash tab: click it while you hold an item to destroy that item. Worn and favourite items are refused.");
            AskBeforeTrash = config.Bind(Section, "AskBeforeTrash", true, "Ask Yes or No before an item is destroyed.");
            TrashUndo = config.Bind(Section, "TrashUndo", true,
                "Clicking Trash with empty hands brings back the last item you threw away, until you close the inventory.");
        }

        private static void Trash()
        {
            InventoryGui gui = InventoryGui.instance;
            Player player = Player.m_localPlayer;
            if (gui == null || player == null || player.IsTeleporting()) return;
            ItemData item = dragRef(gui) != null ? dragItemRef(gui) : null;
            if (item == null)
            {
                if (lastTrashed != null && TrashUndo.Value) BringBack(player);
                else Say("Pick up an item first, then click Trash");
                return;
            }
            Inventory from = dragFromRef(gui);
            if (from == null || !from.ContainsItem(item)) return;
            if (item.m_shared.m_questItem) { Say("You can't throw this away"); return; }
            if (item.m_equipped || player.IsItemEquiped(item)) { Say("Take it off first"); return; }
            if (IsFavourite(item)) { Say("This is a favourite, so it can't be thrown away"); return; }

            int amount = Mathf.Clamp(dragAmountRef(gui), 1, item.m_stack);
            if (!AskBeforeTrash.Value) { Destroy(gui, player, item, from, amount); return; }
            // Without the question box we don't destroy anything: better no trash than a slip.
            if (!UnifiedPopup.IsAvailable() || UnifiedPopup.IsVisible()) return;
            UnifiedPopup.Push(new YesNoPopup("Trash", "Destroy " + NameOf(item, amount) + "?",
                () => { UnifiedPopup.Pop(); Destroy(gui, player, item, from, amount); },
                () => UnifiedPopup.Pop(), false));
        }

        private static void Destroy(InventoryGui gui, Player player, ItemData item, Inventory from, int amount)
        {
            // The inventory can close, or the item be put down, while the question is open. Then it stays.
            if (gui == null || player == null || dragRef(gui) == null || dragItemRef(gui) != item || !from.ContainsItem(item)
                || item.m_stack < amount)
            {
                Say("You are no longer holding it, so nothing was thrown away");
                return;
            }
            ItemData gone = item.Clone();
            gone.m_stack = amount;
            player.RemoveEquipAction(item);
            from.RemoveItem(item, amount);
            lastTrashed = gone;
            setupDrag.Invoke(gui, new object[] { null, null, 1 });
            updateCrafting.Invoke(gui, new object[] { false });
            SetTips();
            Say("Threw away " + NameOf(gone, amount) + (TrashUndo.Value ? ". Click Trash again to get it back" : ""));
        }

        private static void BringBack(Player player)
        {
            Inventory bag = player.GetInventory();
            int amount = lastTrashed.m_stack;
            if (!bag.CanAddItem(lastTrashed, amount)) { Say("No room to bring it back"); return; }
            ItemData item = lastTrashed;
            if (!bag.AddItem(item))
            {
                // Only part of it fitted: AddItem leaves the rest in m_stack.
                SetTips();
                Say("No room to bring all of it back");
                return;
            }
            lastTrashed = null;
            SetTips();
            Say("Got back " + NameOf(item, amount));
        }

        private static void ForgetTrash()
        {
            if (lastTrashed == null) return;
            lastTrashed = null;
            SetTips();
        }
    }
}
