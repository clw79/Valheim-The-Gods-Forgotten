using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using ItemData = ItemDrop.ItemData;
using ItemType = ItemDrop.ItemData.ItemType;

namespace TheGodsForgotten
{
    internal enum SortMode { Type, Name, Weight, Value }

    // Shared helper: puts the items of any inventory (a chest, a bag) in order. Adapted from Realms Reforged's
    // InventoryTools. In the game an item's place is just its m_gridPos (column, row), so sorting means
    // giving every item a new m_gridPos and then telling the inventory it changed, which also saves a chest.
    internal static class InventorySort
    {
        // Saves the inventory and updates its weight. The game keeps it private.
        private static readonly MethodInfo changed = AccessTools.Method(typeof(Inventory), "Changed");

        // Sorts the rows from firstRow up to, but not including, lastRow. Items for which keep says yes stay where
        // they are, and the rest is filled in around them. keep may be null.
        internal static void Sort(Inventory inv, SortMode mode, bool joinStacks, int firstRow, int lastRow,
                                  Func<ItemData, bool> keep = null)
        {
            int width = inv.GetWidth();
            List<ItemData> all = inv.GetAllItems();   // the inventory's own list, not a copy
            var items = new List<ItemData>();
            var taken = new HashSet<int>();
            foreach (ItemData item in all)
            {
                int row = item.m_gridPos.y;
                if (row < firstRow || row >= lastRow) continue;
                if (keep != null && keep(item)) taken.Add(row * width + item.m_gridPos.x);
                else items.Add(item);
            }
            if (items.Count == 0) return;

            if (joinStacks) Join(items, all);
            items.Sort((a, b) => Compare(a, b, mode));

            int slot = firstRow * width;
            foreach (ItemData item in items)
            {
                while (taken.Contains(slot)) slot++;
                item.m_gridPos = new Vector2i(slot % width, slot / width);
                slot++;
            }
            changed.Invoke(inv, new object[] { false, false });
        }

        // Three piles of 20 wood become 50 and 10.
        private static void Join(List<ItemData> items, List<ItemData> all)
        {
            for (int i = 0; i < items.Count; i++)
            {
                ItemData into = items[i];
                int max = into.m_shared.m_maxStackSize;
                for (int j = i + 1; j < items.Count && into.m_stack < max; j++)
                {
                    ItemData from = items[j];
                    if (from.m_equipped || !SameKind(into, from)) continue;
                    int move = Math.Min(max - into.m_stack, from.m_stack);
                    into.m_stack += move;
                    from.m_stack -= move;
                    if (from.m_stack > 0) continue;
                    all.Remove(from);
                    items.RemoveAt(j--);
                }
            }
        }

        // Only join what is truly the same. The game marks things made with cheats, and mods can store extra data on
        // an item; neither may be lost or spread by sorting.
        private static bool SameKind(ItemData a, ItemData b)
        {
            return a.m_shared.m_name == b.m_shared.m_name && a.m_quality == b.m_quality && a.m_variant == b.m_variant &&
                   a.m_worldLevel == b.m_worldLevel && a.m_cheated == b.m_cheated &&
                   a.m_customData.Count == 0 && b.m_customData.Count == 0;
        }

        // Below zero = a comes first. Ties go by name, then best quality, then biggest pile.
        private static int Compare(ItemData a, ItemData b, SortMode mode)
        {
            int c = 0;
            if (mode == SortMode.Type) c = TypeRank(a).CompareTo(TypeRank(b));
            else if (mode == SortMode.Weight) c = b.GetWeight().CompareTo(a.GetWeight());
            else if (mode == SortMode.Value) c = b.GetValue().CompareTo(a.GetValue());
            if (c == 0) c = string.Compare(DisplayName(a), DisplayName(b), StringComparison.CurrentCultureIgnoreCase);
            if (c == 0) c = b.m_quality.CompareTo(a.m_quality);
            if (c == 0) c = b.m_stack.CompareTo(a.m_stack);
            return c;
        }

        private static string DisplayName(ItemData item)
        {
            string name = item.m_shared.m_name;
            return Localization.instance != null ? Localization.instance.Localize(name) : name;
        }

        // Weapons, shields and ammo, tools, armour, food, potions, materials, fish, trophies, the rest.
        private static int TypeRank(ItemData item)
        {
            switch (item.m_shared.m_itemType)
            {
                case ItemType.OneHandedWeapon: return 0;
                case ItemType.TwoHandedWeapon: return 1;
                case ItemType.TwoHandedWeaponLeft: return 2;
                case ItemType.Bow: return 3;
                case ItemType.Shield: return 4;
                case ItemType.Ammo: return 5;
                case ItemType.AmmoNonEquipable: return 6;
                case ItemType.Torch: return 7;
                case ItemType.Tool: return 8;
                case ItemType.Helmet: return 9;
                case ItemType.Chest: return 10;
                case ItemType.Legs: return 11;
                case ItemType.Hands: return 12;
                case ItemType.Shoulder: return 13;
                case ItemType.Utility: return 14;
                case ItemType.Trinket: return 15;
                case ItemType.Consumable: return item.m_shared.m_food > 0f || item.m_shared.m_foodStamina > 0f ? 16 : 17;
                case ItemType.Material: return 18;
                case ItemType.Fish: return 19;
                case ItemType.Trophy: return 20;
                default: return 21;
            }
        }
    }
}
