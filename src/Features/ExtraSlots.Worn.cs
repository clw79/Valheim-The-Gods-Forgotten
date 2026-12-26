using System;
using HarmonyLib;
using UnityEngine;
using ItemData = ItemDrop.ItemData;

namespace TheGodsForgotten
{
    // Part of ExtraSlots: worn armour sits in its slot. Putting it on moves it there, taking it off moves it back to
    // the bag, dropping it on the slot puts it on. Also dragging in general, and getting your things from your grave.
    internal static partial class ExtraSlots
    {
        private static bool dying;     // the game takes everything off to fill the grave: leave the items where they are
        private static int equipping;  // inside EquipItem: the piece being replaced is swapped, not sent to the bag

        // The slot a piece of armour is worn in, or -1. Of the two utility slots: the one it is already in, else
        // one without a worn item in it.
        private static int WornSlotFor(Inventory inv, ItemData item)
        {
            int best = -1;
            for (int i = 0; i < Slots.Length; i++)
            {
                if (!IsWorn(Slots[i]) || !SlotOn(i) || !Fits(i, item)) continue;
                ItemData there = ItemIn(inv, i);
                if (there == item) return i;
                if (best < 0 || (IsWornIn(inv, best) && (there == null || !there.m_equipped))) best = i;
            }
            return best;
        }

        private static bool IsWornIn(Inventory inv, int slot)
        {
            ItemData item = ItemIn(inv, slot);
            return item != null && item.m_equipped;
        }

        private static void WornIntoSlots(Player player)
        {
            Inventory inv = player.GetInventory();
            foreach (ItemData item in inv.GetEquippedItems())
            {
                int slot = WornSlotFor(inv, item);
                if (slot >= 0) MoveInto(inv, item, slot);
            }
        }

        [HarmonyPatch]
        private static class WornPatches
        {
            [HarmonyPatch(typeof(Humanoid), "EquipItem")]
            [HarmonyPrefix]
            private static void Equipping(out bool __state)
            {
                __state = true;
                equipping++;
            }

            [HarmonyPatch(typeof(Humanoid), "EquipItem")]
            [HarmonyFinalizer]
            private static void Equipped(Humanoid __instance, ItemData item, bool __result, bool __state)
            {
                if (__state) equipping--;
                if (!__result || loading || busy > 0 || dying || __instance != Player.m_localPlayer) return;
                Inventory inv = __instance.GetInventory();
                int slot = item != null && inv.ContainsItem(item) ? WornSlotFor(inv, item) : -1;
                if (slot >= 0) MoveInto(inv, item, slot);
            }

            [HarmonyPatch(typeof(Humanoid), "UnequipItem")]
            [HarmonyPostfix]
            private static void TakenOff(Humanoid __instance, ItemData item)
            {
                if (item == null || item.m_equipped || loading || busy > 0 || equipping > 0 || dying) return;
                if (__instance != Player.m_localPlayer || __instance.IsDead()) return;
                Inventory inv = __instance.GetInventory();
                int slot = inv.ContainsItem(item) ? SlotAt(inv, item.m_gridPos) : -1;
                if (slot < 0 || !IsWorn(Slots[slot])) return;
                Vector2i cell = FreeBagCell(inv, true);
                if (!IsCell(cell)) return;   // bag full: it stays in its slot, not worn
                item.m_gridPos = cell;
                Changed(inv);
            }

            [HarmonyPatch(typeof(Player), "CreateTombStone")]
            [HarmonyPrefix]
            private static void Dying() { dying = true; }

            [HarmonyPatch(typeof(Player), "CreateTombStone")]
            [HarmonyFinalizer]
            private static void Died() { dying = false; }
        }

        // ---------------------------------------------------------------- dragging

        private static readonly AccessTools.FieldRef<InventoryGui, GameObject> dragRef =
            AccessTools.FieldRefAccess<InventoryGui, GameObject>("m_dragGo");
        private static readonly AccessTools.FieldRef<InventoryGui, ItemData> dragItemRef =
            AccessTools.FieldRefAccess<InventoryGui, ItemData>("m_dragItem");
        private static readonly AccessTools.FieldRef<InventoryGui, Inventory> dragFromRef =
            AccessTools.FieldRefAccess<InventoryGui, Inventory>("m_dragInventory");

        // May item be put on this cell? Dropping on another item swaps the two, so that one must fit where item
        // comes from. We check before the game starts moving anything: halfway through a swap is too late to refuse.
        private static bool MayDrop(Inventory to, Inventory from, ItemData item, Vector2i pos)
        {
            if (IsBag(to) && pos.y >= bagRows)
            {
                int target = SlotAt(to, pos);
                if (target < 0 || !SlotUsable(to, target)) return false;
                if (!Fits(target, item) && to.GetItemAt(pos.x, pos.y) != item) return false;
            }
            if (!IsBag(from)) return true;
            int source = SlotAt(from, item.m_gridPos);
            ItemData other = to.GetItemAt(pos.x, pos.y);
            if (source < 0 || other == null || other == item) return true;
            bool joins = other.m_shared.m_name == item.m_shared.m_name && other.m_shared.m_maxStackSize > 1
                && (item.m_shared.m_maxQuality <= 1 || other.m_quality == item.m_quality);
            return joins || Fits(source, other);
        }

        private static bool IsWornSlot(Inventory inv, Vector2i cell)
        {
            int slot = IsCell(cell) ? SlotAt(inv, cell) : -1;
            return slot >= 0 && IsWorn(Slots[slot]);
        }

        private struct Drag
        {
            public bool On;
            public Vector2i From, To;   // cells of your bag, or Nowhere for a chest
        }

        [HarmonyPatch]
        private static class DragPatches
        {
            // A click on a slot while you hold an item. The game takes both items off, swaps them and puts them back on,
            // wherever they are now. We let it, and sort out afterwards what should be worn.
            [HarmonyPatch(typeof(InventoryGui), "OnSelectedItem")]
            [HarmonyPrefix]
            private static bool BeforeDrop(InventoryGui __instance, InventoryGrid grid, Vector2i pos, out Drag __state)
            {
                __state = new Drag();
                ItemData item = dragItemRef(__instance);
                Inventory from = dragFromRef(__instance);
                if (dragRef(__instance) == null || item == null || from == null) return true;
                if (!MayDrop(grid.GetInventory(), from, item, pos)) return false;
                __state.On = true;
                __state.From = IsBag(from) ? item.m_gridPos : Nowhere;
                __state.To = IsBag(grid.GetInventory()) ? pos : Nowhere;
                busy++;
                return true;
            }

            [HarmonyPatch(typeof(InventoryGui), "OnSelectedItem")]
            [HarmonyFinalizer]
            private static void AfterDrop(Drag __state)
            {
                if (!__state.On) return;
                busy--;
                Player player = Player.m_localPlayer;
                if (player == null) return;
                Inventory inv = player.GetInventory();
                // Armour dragged out of its slot comes off. We only look at the two cells of this drag: something worn that
                // lies elsewhere in the bag stays on.
                bool wornSlot = IsWornSlot(inv, __state.From) || IsWornSlot(inv, __state.To);
                foreach (ItemData item in inv.GetEquippedItems())
                {
                    if (!wornSlot || (item.m_gridPos != __state.From && item.m_gridPos != __state.To)) continue;
                    int slot = WornSlotFor(inv, item);
                    if (slot >= 0 && SlotAt(inv, item.m_gridPos) != slot) player.UnequipItem(item);
                }
                // Armour dragged into its slot goes on.
                WearFrom(player, __state.To);
                if (__state.From != __state.To) WearFrom(player, __state.From);
            }

            // On a touch screen the game can also drop items without the click above.
            [HarmonyPatch(typeof(InventoryGrid), "DropItem")]
            [HarmonyPrefix]
            private static bool AllowDrop(InventoryGrid __instance, Inventory fromInventory, ItemData item, Vector2i pos,
                ref bool __result, out bool __state)
            {
                __state = MayDrop(__instance.GetInventory(), fromInventory, item, pos);
                if (__state) slotDrop++;
                else __result = false;
                return __state;
            }

            [HarmonyPatch(typeof(InventoryGrid), "DropItem")]
            [HarmonyFinalizer]
            private static void Dropped(bool __state)
            {
                if (__state) slotDrop--;
            }
        }

        // Puts on what lies in a worn slot, if it isn't worn yet.
        private static void WearFrom(Player player, Vector2i cell)
        {
            Inventory inv = player.GetInventory();
            int slot = IsCell(cell) ? SlotAt(inv, cell) : -1;
            if (slot < 0 || !IsWorn(Slots[slot])) return;
            ItemData item = ItemIn(inv, slot);
            if (item != null && !item.m_equipped && !player.IsEquipActionQueued(item)) player.UseItem(inv, item, true);
        }

        // ---------------------------------------------------------------- your grave

        [HarmonyPatch]
        private static class GravePatches
        {
            // Taking everything from a grave puts each item back in the cell it had when you died, slots included.
            [HarmonyPatch(typeof(Container), "RPC_TakeAllResponse")]
            [HarmonyPrefix]
            private static void BeforeTakeAll(Container __instance, bool granted, out bool __state)
            {
                __state = granted && __instance.GetComponent<TombStone>() != null;
                if (__state) slotDrop++;
            }

            [HarmonyPatch(typeof(Container), "RPC_TakeAllResponse")]
            [HarmonyFinalizer]
            private static void AfterTakeAll(bool __state)
            {
                if (!__state) return;
                slotDrop--;
                Player player = Player.m_localPlayer;
                if (player == null) return;
                for (int i = 0; i < Slots.Length; i++) WearFrom(player, CellOf(player.GetInventory(), i));
            }

            // The game takes everything at once only if your bag has a free cell for each item. Items that go straight
            // back to an empty slot don't need one.
            [HarmonyPatch(typeof(TombStone), "EasyFitInInventory")]
            [HarmonyPostfix]
            private static void CountSlots(TombStone __instance, Player player, ref bool __result)
            {
                if (__result || player == null || player != Player.m_localPlayer) return;
                Inventory grave = __instance.GetComponent<Container>().GetInventory(), inv = player.GetInventory();
                int needed = 0;
                foreach (ItemData item in grave.GetAllItems())
                {
                    int slot = SlotAt(inv, item.m_gridPos);
                    if (slot < 0 || !SlotOn(slot) || !Fits(slot, item) || ItemIn(inv, slot) != null) needed++;
                }
                __result = needed <= FreeBagCells(inv)
                    && inv.GetTotalWeight() + grave.GetTotalWeight() <= player.GetMaxCarryWeight();
            }
        }
    }
}
