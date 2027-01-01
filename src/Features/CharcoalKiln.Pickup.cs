using System;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Brick kiln and wood rack, part 5: wood thrown on the ground in front of a rack goes onto it.
    //
    // The game calls ItemDrop.OnPlayerDrop for something a player throws out of their bag. We put a mark on it in its saved
    // data (its ZDO), so it still counts after a reload and other players' games know it too. Every rack looks at the ground
    // in front of it once a second and takes the marked wood it finds.
    internal static partial class CharcoalKiln
    {
        private const float HalfWidth = 1.35f, HalfDepth = 0.6f;   // the rack, in metres from its middle
        private const float BesideIt = 1f;                         // how far past its sides wood still counts as in front

        // The same mark that chests use for thrown items ([SmartStorage]). Both may set it. Nothing is ever taken twice: an
        // item that one of them took is gone from the world at once.
        private static readonly int ThrownKey = "TGF_Thrown".GetStableHashCode();

        private static readonly AccessTools.FieldRef<ItemDrop, ZNetView> DropView = AccessTools.FieldRefAccess<ItemDrop, ZNetView>("m_nview");
        private static readonly Action<ItemDrop> SaveDrop =
            AccessTools.MethodDelegate<Action<ItemDrop>>(AccessTools.Method(typeof(ItemDrop), "Save"));
        private static readonly Func<ItemDrop, double> SecondsOnGround =
            AccessTools.MethodDelegate<Func<ItemDrop, double>>(AccessTools.Method(typeof(ItemDrop), "GetTimeSinceSpawned"));

        private static readonly Collider[] Hits = new Collider[256];
        private static int _itemMask;

        // The box a rack looks in, seen from the rack: its own shelves and the ground in front (its front is +z). It goes
        // down 2 m, for racks on a slope or a floor.
        internal static void PickupBox(float range, out Vector3 center, out Vector3 half)
        {
            half = new Vector3(HalfWidth + BesideIt, 2.5f, HalfDepth + range / 2f);
            center = new Vector3(0f, 0.5f, range / 2f);
        }

        internal static void PickUpWood(WoodRackBox rack)
        {
            // In use: someone has it open and is moving things around in it.
            if (!RackEnabled.Value || !PickUpThrown.Value || !rack.Usable || rack.Container.IsInUse() || !rack.Allowed) return;
            if (_itemMask == 0) _itemMask = LayerMask.GetMask("item");
            Vector3 center, half;
            PickupBox(PickUpRange.Value, out center, out half);
            Transform t = rack.transform;
            int count = Physics.OverlapBoxNonAlloc(t.position + t.rotation * center, half, Hits, t.rotation, _itemMask);
            for (int i = 0; i < count; i++)
            {
                ItemDrop drop = Hits[i] != null ? Hits[i].GetComponentInParent<ItemDrop>() : null;
                Hits[i] = null;
                if (drop != null) Take(rack, drop);
            }
        }

        // Puts one pile from the ground on the rack, or as much of it as fits.
        internal static void Take(WoodRackBox rack, ItemDrop drop)
        {
            ZNetView view = DropView(drop);
            // IsPiece: placed as decoration with the hammer.
            if (view == null || !view.IsValid() || drop.IsPiece()) return;
            ItemDrop.ItemData item = drop.m_itemData;
            if (item == null || item.m_stack <= 0 || item.m_dropPrefab == null || !IsAccepted(item)) return;
            if (OnlyThrown.Value && !view.GetZDO().GetBool(ThrownKey) || SecondsOnGround(drop) < PickUpDelay.Value) return;
            Inventory inventory = rack.Container.GetInventory();
            if (!inventory.CanAddItem(item, 1)) return;
            // Another player's game looks after this item: ask for it, and take it on a later turn.
            if (!view.IsOwner()) { drop.RequestOwn(); return; }

            // Put a copy in. What is left over in the copy afterwards didn't fit.
            int had = item.m_stack;
            ItemDrop.ItemData copy = item.Clone();
            int left = inventory.AddItem(copy) ? 0 : copy.m_stack;
            if (left >= had) return;
            if (left == 0) ZNetScene.instance.Destroy(drop.gameObject);
            else
            {
                item.m_stack = left;
                SaveDrop(drop);
            }

            Player player = Player.m_localPlayer;
            if (PickUpMessage.Value && player != null && Vector3.Distance(player.transform.position, rack.transform.position) < 20f)
                player.Message(MessageHud.MessageType.TopLeft, item.m_shared.m_name + " x" + (had - left) + " > " + rack.Container.m_name);
        }

        [HarmonyPatch(typeof(ItemDrop), nameof(ItemDrop.OnPlayerDrop))]
        private static class ThrowPatch
        {
            private static void Postfix(ItemDrop __instance)
            {
                ZNetView view = DropView(__instance);
                if (view != null && view.IsValid()) view.GetZDO().Set(ThrownKey, true);
            }
        }
    }
}
