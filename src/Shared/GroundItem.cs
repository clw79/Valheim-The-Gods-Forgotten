using System;
using HarmonyLib;

namespace TheGodsForgotten
{
    // Shared helper: moves an item that lies on the ground into a chest or rack. Chests ([SmartStorage]), the Wood Rack and
    // the Ore Rack all use this one function, so an item can't be lost or doubled in one of them and not in the others.
    internal static class GroundItem
    {
        private static readonly AccessTools.FieldRef<ItemDrop, ZNetView> DropView = AccessTools.FieldRefAccess<ItemDrop, ZNetView>("m_nview");
        private static readonly Action<ItemDrop> SaveDrop =
            AccessTools.MethodDelegate<Action<ItemDrop>>(AccessTools.Method(typeof(ItemDrop), "Save"));

        // Moves the pile, or as much of it as fits. Returns how many went in. The caller has checked that there is room.
        internal static int MoveInto(Inventory inventory, ItemDrop drop)
        {
            // Another player's game looks after this item: ask for it, and take it on a later turn.
            if (!DropView(drop).IsOwner()) { drop.RequestOwn(); return 0; }

            // Another player's game may have looked after it until a moment ago, and taken a part of the pile. Read the saved
            // amount first, as the game does in ItemDrop.Pickup, or that part would be counted twice.
            drop.Load();
            if (drop.m_itemData.m_stack <= 0) return 0;

            // Put a copy in. What is left over in the copy afterwards didn't fit.
            ItemDrop.ItemData item = drop.m_itemData;
            int had = item.m_stack;
            ItemDrop.ItemData copy = item.Clone();
            int left = inventory.AddItem(copy) ? 0 : copy.m_stack;
            if (left >= had) return 0;
            if (left == 0) ZNetScene.instance.Destroy(drop.gameObject);
            else
            {
                item.m_stack = left;
                SaveDrop(drop);
            }
            return had - left;
        }
    }
}
