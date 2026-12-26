using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Brick kiln and wood rack, part 3: which rack feeds which kiln, and moving the wood.
    //
    // In the game's code a kiln is a "Smelter" that turns wood into coal and needs no fuel. Once a second its
    // UpdateSmelter works on the wood, on the computer of the player who "owns" it (in multiplayer the game gives every
    // object to one player's computer). RPC_AddOre puts in one wood.
    internal static partial class CharcoalKiln
    {
        private const int MaxFeedPerTick = 5;

        // Added to every kiln in the world.
        internal class Kiln : MonoBehaviour
        {
            internal Smelter Smelter;
            internal ZNetView View;
            internal bool Ours;

            private void OnDestroy() { Kilns.Remove(this); }
        }

        internal static readonly List<Kiln> Kilns = new List<Kiln>();
        internal static readonly List<WoodRackBox> Racks = new List<WoodRackBox>();

        private static readonly AccessTools.FieldRef<Smelter, ZNetView> SmelterView =
            AccessTools.FieldRefAccess<Smelter, ZNetView>("m_nview");
        private static readonly Func<Smelter, int> GetQueueSize =
            AccessTools.MethodDelegate<Func<Smelter, int>>(AccessTools.Method(typeof(Smelter), "GetQueueSize"));
        private static readonly Action<Smelter, long, string, bool> AddOre =
            AccessTools.MethodDelegate<Action<Smelter, long, string, bool>>(AccessTools.Method(typeof(Smelter), "RPC_AddOre"));

        // ---------------------------------------------------------------- who feeds whom

        private struct Pair { internal int Rack, Kiln; internal float Distance; }

        // Gives every rack one kiln: the closest pairs first, until a kiln has its racks. A rack whose closest kiln is
        // taken gets the next one in range. Returns for each rack the number of its kiln, or -1.
        internal static int[] Assign(List<Vector3> racks, List<Vector3> kilns, float range, int racksPerKiln)
        {
            var pairs = new List<Pair>();
            for (int r = 0; r < racks.Count; r++)
                for (int k = 0; k < kilns.Count; k++)
                {
                    float d = (racks[r] - kilns[k]).sqrMagnitude;
                    if (d <= range * range) pairs.Add(new Pair { Rack = r, Kiln = k, Distance = d });
                }
            // Exactly as far away: the place in the world decides, so the choice is the same on every computer.
            pairs.Sort((a, b) =>
            {
                int c = a.Distance.CompareTo(b.Distance);
                if (c == 0) c = Compare(racks[a.Rack], racks[b.Rack]);
                return c != 0 ? c : Compare(kilns[a.Kiln], kilns[b.Kiln]);
            });
            var kilnOf = new int[racks.Count];
            for (int r = 0; r < kilnOf.Length; r++) kilnOf[r] = -1;
            var count = new int[kilns.Count];
            foreach (Pair p in pairs)
            {
                if (kilnOf[p.Rack] >= 0 || count[p.Kiln] >= racksPerKiln) continue;
                kilnOf[p.Rack] = p.Kiln;
                count[p.Kiln]++;
            }
            return kilnOf;
        }

        private static int Compare(Vector3 a, Vector3 b)
        {
            int c = a.x.CompareTo(b.x);
            if (c == 0) c = a.z.CompareTo(b.z);
            return c != 0 ? c : a.y.CompareTo(b.y);
        }

        private static float _nextLinks;

        // Works out again who feeds whom, at most twice a second. The answer is kept in WoodRackBox.Kiln.
        internal static void UpdateLinks()
        {
            if (Time.time < _nextLinks) return;
            _nextLinks = Time.time + 0.5f;
            List<Kiln> kilns = UsableKilns();
            int[] kilnOf = Assign(Racks.ConvertAll(r => r.transform.position), kilns.ConvertAll(k => k.transform.position),
                LinkRange.Value, RacksPerKiln.Value);
            for (int r = 0; r < kilnOf.Length; r++) Racks[r].Kiln = kilnOf[r] >= 0 ? kilns[kilnOf[r]] : null;
        }

        // The kiln that a rack would feed if it were built here. For the see-through rack while placing one.
        internal static Kiln KilnFor(Vector3 spot)
        {
            List<Kiln> kilns = UsableKilns();
            List<Vector3> racks = Racks.ConvertAll(r => r.transform.position);
            racks.Add(spot);
            int k = Assign(racks, kilns.ConvertAll(x => x.transform.position), LinkRange.Value, RacksPerKiln.Value)[racks.Count - 1];
            return k >= 0 ? kilns[k] : null;
        }

        private static List<Kiln> UsableKilns()
        {
            return Feeds ? Kilns.FindAll(k => k.Ours || FeedGameKiln.Value) : new List<Kiln>();
        }

        // The racks that feed this kiln, nearest first.
        private static List<WoodRackBox> RacksOf(Kiln kiln)
        {
            UpdateLinks();
            List<WoodRackBox> list = Feeds ? Racks.FindAll(r => r.Kiln == kiln) : new List<WoodRackBox>();
            Vector3 pos = kiln.transform.position;
            list.Sort((a, b) => (a.transform.position - pos).sqrMagnitude.CompareTo((b.transform.position - pos).sqrMagnitude));
            return list;
        }

        // ---------------------------------------------------------------- moving the wood

        // Puts one wood into the kiln: from the closest rack that has something it burns, the top left slot first.
        private static bool FeedOne(Smelter smelter, List<WoodRackBox> racks)
        {
            foreach (WoodRackBox rack in racks)
            {
                if (!rack.Usable || rack.Container.IsInUse()) continue;   // in use: someone is moving things around in it
                Inventory inventory = rack.Container.GetInventory();
                ItemDrop.ItemData best = null;
                string wood = null;
                foreach (ItemDrop.ItemData item in inventory.GetAllItems())
                {
                    if (best != null && Order(item) >= Order(best) || !IsAccepted(item)) continue;
                    foreach (Smelter.ItemConversion c in smelter.m_conversion)
                        if (c.m_from != null && c.m_from.m_itemData.m_shared.m_name == item.m_shared.m_name)
                        {
                            best = item;
                            wood = c.m_from.gameObject.name;
                            break;
                        }
                }
                if (best == null) continue;
                bool cheated = best.m_cheated;
                if (!inventory.RemoveItem(best, 1)) continue;
                AddOre(smelter, 0L, wood, cheated);
                return true;
            }
            return false;
        }

        private static int Order(ItemDrop.ItemData item) { return item.m_gridPos.y * 100 + item.m_gridPos.x; }

        // ---------------------------------------------------------------- the hooks

        [HarmonyPatch]
        private static class FeedPatches
        {
            private static bool MakesCoal(Smelter smelter)
            {
                if (smelter.m_conversion == null) return false;
                foreach (Smelter.ItemConversion c in smelter.m_conversion)
                    if (c.m_from != null && c.m_to != null && c.m_to.gameObject.name == "Coal") return true;
                return false;
            }

            // A kiln appears in the world. The see-through one you are placing has no saved data (ZDO) yet, and is left out.
            [HarmonyPatch(typeof(Smelter), "Awake")]
            [HarmonyPostfix]
            private static void Appear(Smelter __instance)
            {
                ZNetView view = SmelterView(__instance);
                if (view == null || view.GetZDO() == null || !MakesCoal(__instance)) return;
                var k = __instance.gameObject.AddComponent<Kiln>();
                k.Smelter = __instance;
                k.View = view;
                k.Ours = view.GetZDO().GetPrefab() == KilnPrefab.GetStableHashCode();
                Kilns.Add(k);
            }

            // After a kiln did its work for this second.
            [HarmonyPatch(typeof(Smelter), "UpdateSmelter")]
            [HarmonyPostfix]
            private static void Work(Smelter __instance)
            {
                if (!Feeds) return;
                Kiln k = __instance.GetComponent<Kiln>();
                if (k == null || !k.View.IsValid() || !k.View.IsOwner() || GetQueueSize(__instance) >= __instance.m_maxOre) return;
                try
                {
                    List<WoodRackBox> racks = RacksOf(k);
                    for (int i = 0; i < MaxFeedPerTick && GetQueueSize(__instance) < __instance.m_maxOre; i++)
                        if (!FeedOne(__instance, racks)) break;
                }
                catch (Exception ex) { Warn("feeding a kiln", ex); }
            }

            [HarmonyPatch(typeof(Smelter), "OnHoverAddOre")]
            [HarmonyPostfix]
            private static void KilnText(Smelter __instance, ref string __result)
            {
                Kiln k = __instance.GetComponent<Kiln>();
                if (k == null) return;
                int racks = RacksOf(k).Count;
                if (racks > 0) __result += "\n" + Colored("Wood is fed from " + (racks == 1 ? "a rack" : racks + " racks"));
            }

            [HarmonyPatch(typeof(Container), nameof(Container.GetHoverText))]
            [HarmonyPostfix]
            private static void RackText(Container __instance, ref string __result)
            {
                WoodRackBox rack = __instance.GetComponent<WoodRackBox>();
                if (rack == null || !RackEnabled.Value) return;
                if (__instance.m_checkGuardStone && !PrivateArea.CheckAccess(rack.transform.position, 0f, false)) return;   // someone's ward
                if (FeedKilns.Value)
                {
                    UpdateLinks();
                    __result += "\n" + (rack.Kiln != null ? Colored("Feeding a kiln")
                        : "<color=grey>No kiln with room for this rack within " + LinkRange.Value.ToString("0.#") + " m</color>");
                }
                __result += "\nFilled: " + Mathf.CeilToInt(rack.Filled() * 100f - 0.001f) + "%";
            }
        }
    }
}
