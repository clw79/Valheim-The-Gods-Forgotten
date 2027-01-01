using System;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Racks, part 4: the Ore Rack picks up ore and scrap that lies on the ground around it (workshop issue 59).
    //
    // Once a second every Ore Rack asks the game's physics which items lie in a box around it (Physics.OverlapBox). Ore that
    // has been there long enough goes onto the rack, whether you mined it there or threw it down.
    internal static partial class Racks
    {
        internal static ConfigEntry<bool> PickUpOre, OnlyThrown, PickUpMessage;
        internal static ConfigEntry<float> PickUpRange, PickUpDelay;

        private const float OreHalfWidth = 1.35f, OreHalfDepth = 0.6f;   // the rack, in metres from its middle

        // The same mark that chests ([SmartStorage]) and the Wood Rack put on things a player throws down.
        private static readonly int ThrownKey = "TGF_Thrown".GetStableHashCode();

        private static readonly AccessTools.FieldRef<ItemDrop, ZNetView> DropView = AccessTools.FieldRefAccess<ItemDrop, ZNetView>("m_nview");
        private static readonly Func<ItemDrop, double> SecondsOnGround =
            AccessTools.MethodDelegate<Func<ItemDrop, double>>(AccessTools.Method(typeof(ItemDrop), "GetTimeSinceSpawned"));

        private static Collider[] _hits = new Collider[256];
        private static int _itemMask;

        private static void BindPickup(ConfigFile config, string section)
        {
            PickUpOre = config.Bind(section, "PickUpOre", true,
                "The rack takes ore and scrap lying on the ground around it. Only what a smelter or blast furnace can melt, and the items in AlsoAccepts.");
            PickUpRange = config.Bind(section, "PickUpRange", 4f,
                new ConfigDescription("How far (m) from the sides of the rack it picks up ore.", new AcceptableValueRange<float>(1f, 15f)));
            PickUpDelay = config.Bind(section, "PickUpDelay", 2f,
                new ConfigDescription("Seconds ore lies on the ground before the rack takes it.", new AcceptableValueRange<float>(0f, 60f)));
            OnlyThrown = config.Bind(section, "OnlyThrown", false,
                "Only take ore that a player threw down. Off: also ore you mined and anything else lying there.");
            PickUpMessage = config.Bind(section, "PickUpMessage", true,
                "Show a small message at the top left when a rack near you takes something.");
            Plugin.Harmony.PatchAll(typeof(ThrowPatch));
        }

        // The box a rack looks in: from 2 m below its foot to 3 m above it, for racks on a slope or a floor.
        private static readonly Vector3 BoxMiddle = new Vector3(0f, 0.5f, 0f);
        private static Vector3 HalfBox() { return new Vector3(OreHalfWidth + PickUpRange.Value, 2.5f, OreHalfDepth + PickUpRange.Value); }

        private static bool Reaches(RackBox box, Vector3 spot)
        {
            Transform t = box.transform;
            Vector3 from = Quaternion.Inverse(t.rotation) * (spot - t.position - BoxMiddle), half = HalfBox();
            return Mathf.Abs(from.x) <= half.x && Mathf.Abs(from.y) <= half.y && Mathf.Abs(from.z) <= half.z;
        }

        // This rack may take things now: it is on, nobody has it open, and it isn't under someone else's ward.
        private static bool MayPickUp(RackBox box)
        {
            return box.Usable && !box.Container.IsInUse() && ChestHelper.MayOpen(box.Container);
        }

        internal static void PickUpAround(RackBox box)
        {
            if (!Ore.Enabled.Value || !PickUpOre.Value || !MayPickUp(box)) return;
            if (_itemMask == 0) _itemMask = LayerMask.GetMask("item");
            Transform t = box.transform;
            Vector3 center = t.position + BoxMiddle, half = HalfBox();
            int count = Physics.OverlapBoxNonAlloc(center, half, _hits, t.rotation, _itemMask);
            // The list was full, so there may be more. Make it bigger, or ore under a heap of stone would never be found.
            while (count == _hits.Length && count < 8192)
            {
                _hits = new Collider[count * 2];
                count = Physics.OverlapBoxNonAlloc(center, half, _hits, t.rotation, _itemMask);
            }
            for (int i = 0; i < count; i++)
            {
                ItemDrop drop = _hits[i] != null ? _hits[i].GetComponentInParent<ItemDrop>() : null;
                _hits[i] = null;
                if (drop != null) Take(box, drop);
            }
        }

        // Puts one pile from the ground on the rack, or as much of it as fits. The rest stays on the ground.
        internal static void Take(RackBox box, ItemDrop drop)
        {
            ZNetView view = DropView(drop);
            // IsPiece: placed as decoration with the hammer.
            if (view == null || !view.IsValid() || drop.IsPiece()) return;
            ItemDrop.ItemData item = drop.m_itemData;
            if (item == null || item.m_stack <= 0 || item.m_dropPrefab == null || item.m_shared.m_questItem || !Ore.Accepts(item)) return;
            if (OnlyThrown.Value && !view.GetZDO().GetBool(ThrownKey) || SecondsOnGround(drop) < PickUpDelay.Value) return;
            if (!box.Container.GetInventory().CanAddItem(item, 1) || CloserRackTakes(box, drop, item)) return;

            string name = item.m_shared.m_name;
            int moved = GroundItem.MoveInto(box.Container.GetInventory(), drop);
            Player player = Player.m_localPlayer;
            if (moved > 0 && PickUpMessage.Value && player != null && Vector3.Distance(player.transform.position, box.transform.position) < 20f)
                player.Message(MessageHud.MessageType.TopLeft, name + " x" + moved + " > " + box.Container.m_name);
        }

        // With several racks around the same ore, the closest one that can reach it and has room gets it.
        private static bool CloserRackTakes(RackBox box, ItemDrop drop, ItemDrop.ItemData item)
        {
            Vector3 spot = drop.transform.position;
            float own = DistanceSqr(spot, box);
            foreach (RackBox other in Ore.Boxes)
                if (other != box && DistanceSqr(spot, other) < own && Reaches(other, spot) && MayPickUp(other) && other.Container.GetInventory().CanAddItem(item, 1))
                    return true;
            return false;
        }

        // The game calls ItemDrop.OnPlayerDrop for something a player throws out of their bag.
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
