using System;
using System.Collections.Generic;
using HarmonyLib;
using ItemData = ItemDrop.ItemData;
using ItemType = ItemDrop.ItemData.ItemType;

namespace TheGodsForgotten
{
    // Part of ExtraSlots: what fits where, and what happens when the game looks for room in your bag.
    internal static partial class ExtraSlots
    {
        private static bool IsWorn(Kind kind) { return kind >= Kind.Head && kind <= Kind.Utility; }

        private static bool SlotOn(int slot)
        {
            int number = Numbers[slot];
            switch (Slots[slot])
            {
                case Kind.None: return false;
                case Kind.Utility: return WornSlots.Value && (number == 0 || SecondUtility.Value);
                case Kind.Mead: return number < MeadSlots.Value;
                case Kind.Food: return number < FoodSlots.Value;
                case Kind.Arrows: return number < ArrowSlots.Value;
                case Kind.Item: return number < ItemSlots.Value;
                case Kind.Key: return number < KeySlots.Value;
                default: return WornSlots.Value;
            }
        }

        // A slot that was switched off, but still holds something, can be used until it is empty.
        private static bool SlotUsable(Inventory inv, int slot) { return SlotOn(slot) || ItemIn(inv, slot) != null; }

        private static bool Fits(int slot, ItemData item)
        {
            if (item == null || item.m_shared == null) return false;
            ItemType type = item.m_shared.m_itemType;
            switch (Slots[slot])
            {
                case Kind.Head: return type == ItemType.Helmet;
                case Kind.Back: return type == ItemType.Shoulder;
                case Kind.Chest: return type == ItemType.Chest;
                case Kind.Legs: return type == ItemType.Legs;
                case Kind.Utility: return type == ItemType.Utility;
                case Kind.Mead: return type == ItemType.Consumable && !IsFood(item);
                case Kind.Food: return type == ItemType.Consumable && IsFood(item);
                case Kind.Arrows: return IsArrow(item);
                case Kind.Item: return true;
                case Kind.Key: return IsKey(item);
                default: return false;
            }
        }

        private static bool IsFood(ItemData item)
        {
            ItemData.SharedData s = item.m_shared;
            return s.m_food > 0f || s.m_foodStamina > 0f || s.m_foodEitr > 0f;
        }

        private static bool IsArrow(ItemData item)
        {
            return item.m_shared.m_itemType == ItemType.Ammo || item.m_shared.m_itemType == ItemType.AmmoNonEquipable;
        }

        private static readonly HashSet<string> moreKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static string moreKeysText;

        private static bool IsKey(ItemData item)
        {
            if (item.m_dropPrefab == null) return false;
            string name = item.m_dropPrefab.name;
            if (name.Contains("Key")) return true;
            if (moreKeysText != KeyItems.Value)
            {
                moreKeysText = KeyItems.Value;
                moreKeys.Clear();
                foreach (string part in moreKeysText.Split(',')) if (part.Trim() != "") moreKeys.Add(part.Trim());
            }
            return moreKeys.Contains(name);
        }

        private static bool GoesToSlotFirst(ItemData item)
        {
            return (ArrowsToSlots.Value && IsArrow(item)) || (KeysToSlots.Value && IsKey(item));
        }

        // A free slot for a loose item. Worn slots only fill by wearing, and the "any item" slots come last.
        private static Vector2i FreeSlotFor(Inventory inv, ItemData item, bool anyItemSlots = true)
        {
            for (int pass = 0; pass < (anyItemSlots ? 2 : 1); pass++)
                for (int i = 0; i < Slots.Length; i++)
                    if (!IsWorn(Slots[i]) && (Slots[i] == Kind.Item) == (pass == 1) && SlotOn(i) && Fits(i, item) && ItemIn(inv, i) == null)
                        return CellOf(inv, i);
            return Nowhere;
        }

        private static int CountFreeSlotsFor(Inventory inv, ItemData item)
        {
            int count = 0;
            for (int i = 0; i < Slots.Length; i++)
                if (!IsWorn(Slots[i]) && SlotOn(i) && Fits(i, item) && ItemIn(inv, i) == null) count++;
            return count;
        }

        private static int FreeBagCells(Inventory inv)
        {
            int used = 0;
            foreach (ItemData item in inv.GetAllItems()) if (item.m_gridPos.y < bagRows) used++;
            return Math.Max(0, bagRows * inv.GetWidth() - used);
        }

        // ---------------------------------------------------------------- finding room

        private static ItemData adding;          // the item the game is looking for room for
        private static Vector2i addingAt = Nowhere;   // the cell it is meant for, when an upgraded item goes back
        private static int slotDrop;             // items may be put straight into slots: dragging, or emptying your grave

        private struct Adding
        {
            public ItemData Item;
            public Vector2i At;
        }

        [HarmonyPatch]
        private static class RoomPatches
        {
            // The game asks FindEmptySlot for a cell without saying for which item, so note it down first.
            [HarmonyPatch(typeof(Inventory), "AddItem", typeof(ItemData))]
            [HarmonyPrefix]
            private static void NoteItem(ItemData item, out ItemData __state)
            {
                __state = adding;
                adding = item;
            }

            [HarmonyPatch(typeof(Inventory), "AddItem", typeof(ItemData))]
            [HarmonyFinalizer]
            private static void ForgetItem(ItemData __state) { adding = __state; }

            // Crafting and upgrading add items by name. An upgrade first removes the old item and then asks for a free
            // cell; with a full bag and the item in a slot there would be none, and the item would be gone.
            [HarmonyPatch(typeof(Inventory), "AddItem", typeof(string), typeof(int), typeof(int), typeof(int), typeof(long),
                typeof(string), typeof(Vector2i), typeof(bool), typeof(bool), typeof(bool))]
            [HarmonyPrefix]
            private static void NoteCrafted(Inventory __instance, string name, Vector2i position, out Adding __state)
            {
                __state = new Adding { Item = adding, At = addingAt };
                if (loading || !IsBag(__instance)) return;
                var prefab = ObjectDB.instance.GetItemPrefab(name);
                ItemDrop drop = prefab != null ? prefab.GetComponent<ItemDrop>() : null;
                if (drop == null) return;
                adding = drop.m_itemData;
                addingAt = position;
            }

            [HarmonyPatch(typeof(Inventory), "AddItem", typeof(string), typeof(int), typeof(int), typeof(int), typeof(long),
                typeof(string), typeof(Vector2i), typeof(bool), typeof(bool), typeof(bool))]
            [HarmonyFinalizer]
            private static void ForgetCrafted(Inventory __instance, ItemData __result, Adding __state)
            {
                adding = __state.Item;
                addingAt = __state.At;
                // An upgraded helmet that went back to the Head slot goes back on your head.
                if (__result == null || loading || !IsBag(__instance) || !__instance.ContainsItem(__result)) return;
                int slot = SlotAt(__instance, __result.m_gridPos);
                if (slot >= 0 && IsWorn(Slots[slot]) && !__result.m_equipped) Player.m_localPlayer.EquipItem(__result);
            }

            // Free cells come from the visible bag only. Slots are for what fits: first for arrows and keys, otherwise
            // when the bag is full.
            [HarmonyPatch(typeof(Inventory), "FindEmptySlot")]
            [HarmonyPrefix]
            private static bool OnlyTheBag(Inventory __instance, ref Vector2i __result, out int __state)
            {
                __state = -1;
                if (loading || !IsBag(__instance)) return true;
                int meant = IsCell(addingAt) ? SlotAt(__instance, addingAt) : -1;
                if (meant >= 0 && Fits(meant, adding) && ItemIn(__instance, meant) == null)
                {
                    __result = addingAt;
                    return false;
                }
                if (adding != null && GoesToSlotFirst(adding))
                {
                    __result = FreeSlotFor(__instance, adding, false);
                    if (IsCell(__result)) return false;
                }
                __state = __instance.GetHeight();
                __instance.SetHeight(bagRows);
                return true;
            }

            [HarmonyPatch(typeof(Inventory), "FindEmptySlot")]
            [HarmonyFinalizer]
            private static void ThenTheSlots(Inventory __instance, ref Vector2i __result, int __state)
            {
                if (__state < 0) return;
                __instance.SetHeight(__state);
                if (!IsCell(__result) && adding != null && UseWhenFull.Value) __result = FreeSlotFor(__instance, adding);
            }

            [HarmonyPatch(typeof(Inventory), "GetEmptySlots")]
            [HarmonyPostfix]
            private static void CountBagOnly(Inventory __instance, ref int __result)
            {
                if (!loading && IsBag(__instance)) __result = FreeBagCells(__instance);
            }

            [HarmonyPatch(typeof(Inventory), "HaveEmptySlot")]
            [HarmonyPostfix]
            private static void AnyBagOnly(Inventory __instance, ref bool __result)
            {
                if (!loading && IsBag(__instance)) __result = FreeBagCells(__instance) > 0;
            }

            // "Is there room for this?", asked before picking something up or crafting it. The game counts every
            // cell of the grid, so it would say yes because of an empty Head slot.
            [HarmonyPatch(typeof(Inventory), "CanAddItem", typeof(ItemData), typeof(int))]
            [HarmonyPostfix]
            private static void RoomFor(Inventory __instance, ItemData item, int stack, ref bool __result)
            {
                if (loading || !IsBag(__instance)) return;
                if (stack <= 0) stack = item.m_stack;
                int cells = FreeBagCells(__instance);
                if (UseWhenFull.Value) cells += CountFreeSlotsFor(__instance, item);
                else if (GoesToSlotFirst(item) && IsCell(FreeSlotFor(__instance, item, false))) cells++;
                __result = __instance.FindFreeStackSpace(item.m_shared.m_name, item.m_worldLevel)
                    + cells * item.m_shared.m_maxStackSize >= stack;
            }

            // Items sent to an exact cell, such as Take All from a chest, which keeps each item's place. Our cells only
            // take what fits, and only when you drag it there or empty your grave. Refused items get a normal cell.
            [HarmonyPatch(typeof(Inventory), "AddItem", typeof(ItemData), typeof(int), typeof(int), typeof(int), typeof(bool))]
            [HarmonyPrefix]
            private static bool GuardCell(Inventory __instance, ItemData item, int x, int y, ref bool __result)
            {
                if (loading || busy > 0 || y < bagRows || !IsBag(__instance)) return true;
                int slot = SlotAt(__instance, new Vector2i(x, y));
                if (slotDrop > 0 && slot >= 0 && SlotUsable(__instance, slot) && Fits(slot, item)) return true;
                __result = false;
                return false;
            }

            [HarmonyPatch(typeof(Inventory), "AddItem", typeof(ItemData), typeof(Vector2i))]
            [HarmonyPrefix]
            private static bool GuardCellAgain(Inventory __instance, ItemData item, Vector2i pos, ref bool __result)
            {
                if (loading || busy > 0 || pos.y < bagRows || !IsBag(__instance)) return true;
                int slot = SlotAt(__instance, pos);
                if (slot >= 0 && Fits(slot, item) && ItemIn(__instance, slot) == null) return true;
                __result = __instance.AddItem(item);
                return false;
            }

            // "Place stacks" puts everything a chest already holds into it. Your slots stay as they are: we take their
            // items out of the list while the game does it.
            [HarmonyPatch(typeof(Inventory), "StackAll")]
            [HarmonyPrefix]
            private static void HideSlots(Inventory fromInventory, out List<ItemData> __state)
            {
                __state = null;
                if (!IsBag(fromInventory)) return;
                List<ItemData> items = fromInventory.GetAllItems();
                __state = items.FindAll(item => item.m_gridPos.y >= bagRows);
                items.RemoveAll(item => item.m_gridPos.y >= bagRows);
            }

            [HarmonyPatch(typeof(Inventory), "StackAll")]
            [HarmonyFinalizer]
            private static void ShowSlots(Inventory fromInventory, List<ItemData> __state)
            {
                if (__state == null || __state.Count == 0) return;
                fromInventory.GetAllItems().AddRange(__state);
                Changed(fromInventory);
            }

            // Which arrow a bow uses when you haven't chosen one: the arrow slots from top to bottom, then the bag.
            [HarmonyPatch(typeof(Inventory), "GetAmmoItem")]
            [HarmonyPostfix]
            private static void ArrowSlotsFirst(Inventory __instance, string ammoName, string matchPrefabName, ref ItemData __result)
            {
                if (__result == null || !IsBag(__instance)) return;
                for (int i = 0; i < Slots.Length; i++)
                {
                    if (Slots[i] != Kind.Arrows) continue;
                    ItemData item = ItemIn(__instance, i);
                    if (item == null || !IsArrow(item) || item.m_shared.m_ammoType != ammoName) continue;
                    if (matchPrefabName != null && item.m_dropPrefab.name != matchPrefabName) continue;
                    __result = item;
                    return;
                }
            }
        }
    }
}
