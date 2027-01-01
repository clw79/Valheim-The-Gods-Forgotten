using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Shared helper: keeps a list of player-built chests and finds the ones near a point.
    // Copied from Realms Reforged (cooking automation, Store, craft-from-chests use it there).
    internal static class ChestHelper
    {
        private static readonly List<Container> chests = new List<Container>();
        private static bool patched;

        private static readonly AccessTools.FieldRef<Container, ZNetView> nviewRef =
            AccessTools.FieldRefAccess<Container, ZNetView>("m_nview");

        internal static ConfigEntry<float> SearchInterval;

        // Bound once, the first time a feature asks for chests.
        internal static void BindConfig(ConfigFile config)
        {
            if (SearchInterval != null) return;
            SearchInterval = config.Bind("Chests", "ChestSearchInterval", 5f,
                new ConfigDescription("Seconds a cooking station remembers which chests are around it before looking again. " +
                    "A newly built chest is noticed within this time. " +
                    "0 = look through every chest in the area each second, like before 1.26.",
                    new AcceptableValueRange<float>(0f, 60f)));
        }

        // Chests near each station, remembered for SearchInterval seconds. Stations don't move, so the
        // station's position and range make the key.
        private class Cached { public float Time; public List<Container> Chests; }
        private static readonly Dictionary<long, Cached> cache = new Dictionary<long, Cached>();

        private static long Key(Vector3 p, float range)
        {
            unchecked
            {
                long k = Mathf.RoundToInt(p.x * 4f);
                k = k * 1000003L + Mathf.RoundToInt(p.y * 4f);
                k = k * 1000003L + Mathf.RoundToInt(p.z * 4f);
                return k * 1000003L + Mathf.RoundToInt(range * 10f);
            }
        }

        internal static void EnsurePatched()
        {
            if (patched) return;
            Plugin.Harmony.PatchAll(typeof(ContainerAwakePatch));
            patched = true;
        }

        [HarmonyPatch(typeof(Container), "Awake")]
        private static class ContainerAwakePatch
        {
            private static void Postfix(Container __instance)
            {
                chests.Add(__instance);
            }
        }

        // Chests we can safely change: built by a player, not a cart or ship,
        // owned by this game client, and not open by anyone right now.
        internal static List<Container> FindNearby(Vector3 point, float range)
        {
            float interval = SearchInterval != null ? SearchInterval.Value : 0f;
            List<Container> candidates;
            if (interval <= 0f)
            {
                candidates = PlayerChestsNear(point, range);
            }
            else
            {
                long key = Key(point, range);
                Cached entry;
                if (!cache.TryGetValue(key, out entry) || Time.time - entry.Time >= interval)
                {
                    if (cache.Count > 1024) cache.Clear();
                    entry = new Cached { Time = Time.time, Chests = PlayerChestsNear(point, range) };
                    cache[key] = entry;
                }
                candidates = entry.Chests;
            }

            // Things that change from second to second are checked every time.
            var result = new List<Container>(candidates.Count);
            foreach (Container c in candidates)
                if (Usable(c)) result.Add(c);
            return result;
        }

        // Owned by this game client and not open by anyone right now.
        internal static bool Usable(Container c)
        {
            if (c == null) return false;
            ZNetView nview = nviewRef(c);
            if (nview == null || !nview.IsValid() || !nview.IsOwner()) return false;
            return !c.IsInUse();
        }

        private static readonly System.Func<Container, long, bool> checkAccess =
            AccessTools.MethodDelegate<System.Func<Container, long, bool>>(AccessTools.Method(typeof(Container), "CheckAccess"));

        // Would the game let you open it? Not someone else's personal chest, and not behind a ward you're not on.
        internal static bool MayOpen(Container c)
        {
            if (Player.m_localPlayer == null) return false;
            if (c.m_checkGuardStone && !PrivateArea.CheckAccess(c.transform.position, 0f, false)) return false;
            return checkAccess(c, Player.m_localPlayer.GetPlayerID());
        }

        // Player-built chests within range, closest first. Carts and ships only when vehicles is true.
        internal static List<Container> PlayerChestsNear(Vector3 point, float range, bool vehicles = false)
        {
            var result = new List<Container>();
            float rangeSqr = range * range;

            for (int i = chests.Count - 1; i >= 0; i--)
            {
                Container c = chests[i];
                if (c == null) { chests.RemoveAt(i); continue; }

                if ((c.transform.position - point).sqrMagnitude > rangeSqr) continue;
                if (!vehicles && c.GetComponentInParent<Rigidbody>() != null) continue;   // carts, ships

                // On carts and ships the storage is a part of the piece.
                Piece piece = vehicles ? c.GetComponentInParent<Piece>() : c.GetComponent<Piece>();
                if (piece == null || !piece.IsPlacedByPlayer()) continue;

                result.Add(c);
            }

            // Closest first
            result.Sort((a, b) =>
                (a.transform.position - point).sqrMagnitude.CompareTo((b.transform.position - point).sqrMagnitude));
            return result;
        }

        // Take one of an item (by its display name, e.g. "$item_wood") from the nearby chests.
        internal static bool TakeOne(List<Container> nearby, string itemName)
        {
            foreach (Container c in nearby)
            {
                Inventory inv = c.GetInventory();
                if (inv.CountItems(itemName) > 0)
                {
                    inv.RemoveItem(itemName, 1);
                    return true;
                }
            }
            return false;
        }

        // Put items into chests. First chests that already hold that item; then, if allowed,
        // any chest with room. Returns how many could NOT be stored.
        internal static int Store(List<Container> nearby, GameObject prefab, int amount, bool allowAnyChest)
        {
            ItemDrop drop = prefab.GetComponent<ItemDrop>();
            if (drop == null) return amount;
            string itemName = drop.m_itemData.m_shared.m_name;

            amount = StorePass(nearby, prefab, amount, c => c.GetInventory().CountItems(itemName) > 0);
            if (amount > 0 && allowAnyChest)
                amount = StorePass(nearby, prefab, amount, c => true);
            return amount;
        }

        private static int StorePass(List<Container> nearby, GameObject prefab, int amount,
                                     System.Func<Container, bool> accept)
        {
            foreach (Container c in nearby)
            {
                if (amount <= 0) break;
                if (!accept(c)) continue;

                Inventory inv = c.GetInventory();
                // Add as many as fit, largest batch first
                for (int n = amount; n > 0; n--)
                {
                    if (!inv.CanAddItem(prefab, n)) continue;
                    if (inv.AddItem(prefab, n)) amount -= n;
                    break;
                }
            }
            return amount;
        }
    }
}
