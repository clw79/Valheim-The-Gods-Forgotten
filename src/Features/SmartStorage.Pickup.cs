using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using ItemData = ItemDrop.ItemData;

namespace TheGodsForgotten
{
    // SmartStorage, part 3: things thrown down near a chest go into it.
    //
    // How it works: the game calls ItemDrop.OnPlayerDrop for something a player throws out of their bag. We put a mark
    // on it in its saved data (its ZDO), so it still counts after a reload and other players' games know it too.
    // Marked items carry the small Thrown part below. One shared runner looks at each of them about once a second, and
    // when one has been there long enough it goes into the best chest in reach: one that already holds the item, or
    // else the closest with room.
    internal static partial class SmartStorage
    {
        internal static ConfigEntry<bool> PickUpThrown;
        internal static ConfigEntry<float> PickUpDelay;
        internal static ConfigEntry<float> PickUpRange;
        internal static ConfigEntry<bool> OnlyThrown;
        internal static ConfigEntry<bool> OnlyMatching;
        internal static ConfigEntry<bool> PickUpMessage;

        private static readonly int ThrownKey = "TGF_Thrown".GetStableHashCode();
        private static readonly AccessTools.FieldRef<ItemDrop, ZNetView> dropViewRef =
            AccessTools.FieldRefAccess<ItemDrop, ZNetView>("m_nview");
        private static readonly Action<ItemDrop> saveDrop =
            AccessTools.MethodDelegate<Action<ItemDrop>>(AccessTools.Method(typeof(ItemDrop), "Save"));

        private static void BindPickup(ConfigFile config)
        {
            PickUpThrown = config.Bind(Section, "PickUpThrown", true,
                "Things you throw on the ground near a chest go into it by themselves.");
            PickUpDelay = config.Bind(Section, "PickUpDelay", 5f,
                new ConfigDescription("Seconds before a chest takes something you threw down.", new AcceptableValueRange<float>(0f, 60f)));
            PickUpRange = config.Bind(Section, "PickUpRange", 4f,
                new ConfigDescription("How close (m) to the chest it has to lie, on any side of it.", new AcceptableValueRange<float>(1f, 15f)));
            OnlyThrown = config.Bind(Section, "OnlyThrown", true,
                "Only take what a player threw down. Off: also loot, wood from trees and anything else lying there. " +
                "Things already on the ground follow a change of this the next time you load the area.");
            OnlyMatching = config.Bind(Section, "OnlyMatching", false,
                "Only take things the chest already holds. Off: a chest that holds it goes first, then the closest chest with room.");
            PickUpMessage = config.Bind(Section, "PickUpMessage", true,
                "Show a small message at the top left when a chest near you takes something.");
        }

        [HarmonyPatch]
        private static class PickupPatches
        {
            [HarmonyPatch(typeof(ItemDrop), nameof(ItemDrop.OnPlayerDrop))]
            [HarmonyPostfix]
            private static void PlayerDrop(ItemDrop __instance)
            {
                ZNetView view = dropViewRef(__instance);
                if (view == null || !view.IsValid()) return;
                view.GetZDO().Set(ThrownKey, true);
                Watch(__instance);
            }

            // An item appearing in the world: a new drop, or one from the save or another player's game.
            [HarmonyPatch(typeof(ItemDrop), "Awake")]
            [HarmonyPostfix]
            private static void Appeared(ItemDrop __instance)
            {
                ZNetView view = dropViewRef(__instance);
                if (view == null || !view.IsValid()) return;
                if (!view.GetZDO().GetBool(ThrownKey))
                {
                    // Living fish are items to the game too.
                    if (OnlyThrown.Value || __instance.GetComponent<Fish>() != null) return;
                }
                Watch(__instance);
            }
        }

        private static void Watch(ItemDrop item)
        {
            if (item.GetComponent<Thrown>() == null) item.gameObject.AddComponent<Thrown>();
            if (runner != null) return;
            var go = new GameObject("TheGodsForgotten_ChestPickup");
            UnityEngine.Object.DontDestroyOnLoad(go);
            runner = go.AddComponent<PickupRunner>();
        }

        private static PickupRunner runner;
        private static readonly List<Thrown> watched = new List<Thrown>();

        // Sits on an item a chest may take, and remembers since when it is there.
        private class Thrown : MonoBehaviour
        {
            internal ItemDrop Item;
            internal float Since;

            private void Awake()
            {
                Item = GetComponent<ItemDrop>();
                Since = Time.time;
                watched.Add(this);
            }

            private void OnDestroy() { watched.Remove(this); }
        }

        // Looks at a few items each frame instead of all at once, so each gets its turn about once a second.
        private class PickupRunner : MonoBehaviour
        {
            private int index;
            private float due;
            private bool warned;

            private void Update()
            {
                if (watched.Count == 0 || !PickUpThrown.Value) return;
                due = Mathf.Min(due + watched.Count * Time.deltaTime, watched.Count);
                for (; due >= 1f && watched.Count > 0; due -= 1f)
                {
                    if (index >= watched.Count) index = 0;
                    Thrown thrown = watched[index++];
                    if (Time.time - thrown.Since < PickUpDelay.Value) continue;
                    try { TryPutAway(thrown.Item); }
                    catch (Exception ex)
                    {
                        if (!warned) Plugin.Log.LogWarning("SmartStorage: picking up an item failed (shown once).\n" + ex);
                        warned = true;
                    }
                }
            }
        }

        private static void TryPutAway(ItemDrop drop)
        {
            ZNetView view = dropViewRef(drop);
            if (view == null || !view.IsValid() || drop.IsPiece()) return;
            ItemData item = drop.m_itemData;
            if (item == null || item.m_stack <= 0 || item.m_dropPrefab == null || item.m_shared.m_questItem) return;

            Container chest = BestChest(drop.transform.position, item);
            // An open chest: wait until it is closed. Another player's game looks after it: that game does it.
            if (chest == null || !ChestHelper.Usable(chest)) return;
            if (!view.IsOwner()) { drop.RequestOwn(); return; }   // ask for the item, and take it on a later turn

            // Put a copy in. What is left over in the copy afterwards didn't fit.
            int had = item.m_stack;
            ItemData copy = item.Clone();
            int left = chest.GetInventory().AddItem(copy) ? 0 : copy.m_stack;
            if (left >= had) return;
            if (left == 0) ZNetScene.instance.Destroy(drop.gameObject);
            else
            {
                item.m_stack = left;
                saveDrop(drop);
            }

            Player player = Player.m_localPlayer;
            if (PickUpMessage.Value && Vector3.Distance(player.transform.position, chest.transform.position) < 20f)
                player.Message(MessageHud.MessageType.TopLeft, item.m_shared.m_name + " x" + (had - left) + " > " + chest.m_name);
        }

        private static Container BestChest(Vector3 point, ItemData item)
        {
            Container other = null;
            foreach (Container c in ChestHelper.PlayerChestsNear(point, PickUpRange.Value))   // closest first
            {
                Inventory inv = c.GetInventory();
                if (inv == null || !inv.CanAddItem(item, 1) || !ChestHelper.MayOpen(c) || Destroys(c)) continue;
                if (Holds(c, item)) return c;
                if (other == null && IsOrdinaryChest(c)) other = c;
            }
            return OnlyMatching.Value ? null : other;
        }

        // Special storage, such as the Coal Bin, only gets more of what it already holds. The game's own chests are all
        // named piece_chest, piece_chest_wood and so on.
        private static bool IsOrdinaryChest(Container c)
        {
            return Utils.GetPrefabName(c.gameObject).StartsWith("piece_chest", StringComparison.Ordinal);
        }
    }
}
