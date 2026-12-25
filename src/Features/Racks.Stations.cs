using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Racks, part 2: what smelters and blast furnaces do when a rack is near.
    //
    // In the game's code a smelter and a blast furnace are both a "Smelter" (so are kilns and windmills, which we leave
    // alone). Once a second its UpdateSmelter burns coal and works on the ore, on the computer of the player who "owns"
    // it (in multiplayer the game gives every object to one player's computer). RPC_AddOre puts in one ore, and a
    // finished bar is made by Spawn.
    internal static partial class Racks
    {
        private const int MaxFeedPerTick = 5;

        // Added to every smelter and blast furnace in the world.
        internal class Station : MonoBehaviour
        {
            internal Smelter Smelter;
            internal ZNetView View;

            private void OnDestroy() { Stations.Remove(this); }
        }

        internal static readonly List<Station> Stations = new List<Station>();

        private static readonly AccessTools.FieldRef<Smelter, ZNetView> SmelterView =
            AccessTools.FieldRefAccess<Smelter, ZNetView>("m_nview");
        private static readonly Func<Smelter, int> GetQueueSize =
            AccessTools.MethodDelegate<Func<Smelter, int>>(AccessTools.Method(typeof(Smelter), "GetQueueSize"));
        private static readonly Action<Smelter, long, string, bool> AddOre =
            AccessTools.MethodDelegate<Action<Smelter, long, string, bool>>(AccessTools.Method(typeof(Smelter), "RPC_AddOre"));
        private static readonly Func<Smelter, int> GetPileSize =
            AccessTools.MethodDelegate<Func<Smelter, int>>(AccessTools.Method(typeof(Smelter), "GetProcessedQueueSize"));
        private static readonly Action<Smelter> DropPile =
            AccessTools.MethodDelegate<Action<Smelter>>(AccessTools.Method(typeof(Smelter), "SpawnProcessed"));
        private static readonly Func<Smelter, string, Smelter.ItemConversion> GetConversion =
            AccessTools.MethodDelegate<Func<Smelter, string, Smelter.ItemConversion>>(AccessTools.Method(typeof(Smelter), "GetItemConversion"));
        private static readonly Func<ZDO, bool> IsCheated =
            AccessTools.MethodDelegate<Func<ZDO, bool>>(AccessTools.Method("CheatUtils:IsCheated", new[] { typeof(ZDO) }));

        // ---------------------------------------------------------------- who is linked to whom

        private static float DistanceSqr(Vector3 a, Component b) { return (b.transform.position - a).sqrMagnitude; }

        // True when the station is one of the closest few in range of this spot.
        internal static bool Links(Rack rack, Vector3 spot, Station station)
        {
            float range = rack.LinkRange.Value * rack.LinkRange.Value, own = DistanceSqr(spot, station);
            if (!rack.Works || own > range) return false;
            int closer = 0;
            foreach (Station other in Stations)
            {
                if (other == station) continue;
                float d = DistanceSqr(spot, other);
                // Exactly as far away: the station's number decides, so the choice doesn't flicker.
                bool first = d < own || d == own && other.GetInstanceID() < station.GetInstanceID();
                if (first && ++closer >= rack.MaxStations.Value) return false;
            }
            return true;
        }

        internal static List<Station> Linked(Rack rack, Vector3 spot)
        {
            var list = new List<Station>();
            foreach (Station s in Stations)
                if (Links(rack, spot, s)) list.Add(s);
            return list;
        }

        private static bool HasRack(Rack rack, Station s)
        {
            foreach (RackBox box in rack.Boxes)
                if (Links(rack, box.transform.position, s)) return true;
            return false;
        }

        // The racks linked to this station that this computer may change, nearest first.
        private static List<Container> UsableRacks(Rack rack, Station s)
        {
            var list = new List<Container>();
            foreach (RackBox box in rack.Boxes)
                if (box.Usable && Links(rack, box.transform.position, s)) list.Add(box.Container);
            Vector3 pos = s.transform.position;
            list.Sort((a, b) => DistanceSqr(pos, a).CompareTo(DistanceSqr(pos, b)));
            return list;
        }

        // ---------------------------------------------------------------- moving ore and bars

        // Puts one ore into the smelter: from the closest rack that has something it can melt, the top left slot first.
        private static bool FeedOne(Smelter smelter, List<Container> racks)
        {
            foreach (Container rack in racks)
            {
                if (rack.IsInUse()) continue;   // someone is moving things around in it
                Inventory inventory = rack.GetInventory();
                ItemDrop.ItemData best = null;
                string ore = null;
                foreach (ItemDrop.ItemData item in inventory.GetAllItems())
                {
                    if (best != null && Order(item) >= Order(best)) continue;
                    foreach (Smelter.ItemConversion c in smelter.m_conversion)
                        if (c.m_from != null && c.m_from.m_itemData.m_shared.m_name == item.m_shared.m_name)
                        {
                            best = item;
                            ore = c.m_from.gameObject.name;
                            break;
                        }
                }
                if (best == null) continue;
                bool cheated = best.m_cheated;
                if (!inventory.RemoveItem(best, 1)) continue;
                AddOre(smelter, 0L, ore, cheated);
                return true;
            }
            return false;
        }

        private static int Order(ItemDrop.ItemData item) { return item.m_gridPos.y * 100 + item.m_gridPos.x; }

        // Puts bars on the racks. Returns how many didn't fit.
        private static int StoreBars(List<Container> racks, ItemDrop bar, int amount, bool cheated)
        {
            for (int pass = 0; pass < 2; pass++)   // first the racks that already hold this metal
                foreach (Container rack in racks)
                {
                    if (amount <= 0) return 0;
                    Inventory inventory = rack.GetInventory();
                    bool holds = inventory.ContainsItemByName(bar.m_itemData.m_shared.m_name);
                    if (pass == 0 && !holds || !HasRoom(rack, bar)) continue;
                    ItemDrop.ItemData copy = bar.m_itemData.Clone();
                    copy.m_dropPrefab = bar.gameObject;
                    copy.m_stack = amount;
                    copy.m_worldLevel = (byte)Game.m_worldLevel;
                    copy.m_cheated = cheated;
                    // When only a part fits, the game leaves the rest in copy.m_stack.
                    amount = inventory.AddItem(copy) ? 0 : copy.m_stack;
                }
            return amount;
        }

        private static bool HasRoom(Container rack, ItemDrop bar)
        {
            ItemDrop.ItemData one = bar.m_itemData.Clone();
            one.m_worldLevel = (byte)Game.m_worldLevel;
            return rack.GetInventory().CanAddItem(one, 1);
        }

        // ---------------------------------------------------------------- the hooks

        [HarmonyPatch]
        private static class StationPatches
        {
            // Smelters and blast furnaces burn coal and don't make it. Kilns make it, and windmills, spinning wheels
            // and eitr refineries don't burn it.
            private static bool Melts(Smelter smelter)
            {
                if (smelter.m_conversion == null || smelter.m_fuelItem == null || smelter.m_fuelItem.gameObject.name != "Coal") return false;
                foreach (Smelter.ItemConversion c in smelter.m_conversion)
                    if (c.m_to != null && c.m_to.gameObject.name == "Coal") return false;
                return true;
            }

            private static void Learn(Smelter smelter)
            {
                foreach (Smelter.ItemConversion c in smelter.m_conversion)
                {
                    if (c.m_from != null) Ore.Learned.Add(c.m_from.m_itemData.m_shared.m_name);
                    if (c.m_to != null) Ingots.Learned.Add(c.m_to.m_itemData.m_shared.m_name);
                }
            }

            // The world is loading: learn what ore and bars there are from every kind of smelter in the game.
            [HarmonyPatch(typeof(ZNetScene), "Awake")]
            [HarmonyPostfix]
            private static void SceneReady(ZNetScene __instance)
            {
                foreach (GameObject p in __instance.m_prefabs)
                {
                    Smelter smelter = p != null ? p.GetComponent<Smelter>() : null;
                    if (smelter != null && Melts(smelter)) Learn(smelter);
                }
            }

            // A smelter appears in the world. The see-through one you are placing has no saved data (ZDO) yet, and is
            // left out.
            [HarmonyPatch(typeof(Smelter), "Awake")]
            [HarmonyPostfix]
            private static void Appear(Smelter __instance)
            {
                ZNetView view = SmelterView(__instance);
                if (view == null || view.GetZDO() == null || !Melts(__instance)) return;
                Learn(__instance);
                var s = __instance.gameObject.AddComponent<Station>();
                s.Smelter = __instance;
                s.View = view;
                Stations.Add(s);
            }

            // After a smelter did its work for this second.
            [HarmonyPatch(typeof(Smelter), "UpdateSmelter")]
            [HarmonyPostfix]
            private static void Work(Smelter __instance)
            {
                Station s = __instance.GetComponent<Station>();
                if (s == null || !s.View.IsValid() || !s.View.IsOwner()) return;
                try
                {
                    if (Ore.Works && GetQueueSize(__instance) < __instance.m_maxOre)
                    {
                        List<Container> racks = UsableRacks(Ore, s);
                        for (int i = 0; i < MaxFeedPerTick && GetQueueSize(__instance) < __instance.m_maxOre; i++)
                            if (!FeedOne(__instance, racks)) break;
                    }
                    // A smelter that saves up its bars: have it hand them over now. That ends up in Collect below.
                    if (Ingots.Works && __instance.m_spawnStack && GetPileSize(__instance) > 0)
                    {
                        Smelter.ItemConversion made = GetConversion(__instance, s.View.GetZDO().GetString(ZDOVars.s_spawnOre));
                        if (made != null && made.m_to != null && UsableRacks(Ingots, s).Exists(r => HasRoom(r, made.m_to))) DropPile(__instance);
                    }
                }
                catch (Exception ex) { Warn("serving a smelter", ex); }
            }

            // A smelter is about to drop finished bars. Put them on the racks and let the game drop only what is left over.
            [HarmonyPatch(typeof(Smelter), "Spawn")]
            [HarmonyPrefix]
            [HarmonyPriority(Priority.High)]
            private static bool Collect(Smelter __instance, string ore, ref int stack, bool __runOriginal)
            {
                Station s = __runOriginal && Ingots.Works && stack > 0 ? __instance.GetComponent<Station>() : null;
                if (s == null) return true;
                try
                {
                    List<Container> racks = UsableRacks(Ingots, s);
                    Smelter.ItemConversion made = racks.Count > 0 ? GetConversion(__instance, ore) : null;
                    if (made == null || made.m_to == null) return true;
                    // The same rule the game uses here for its "made with cheats" mark.
                    ZDO zdo = s.View.GetZDO();
                    bool cheated = (zdo.GetBool(ZDOVars.s_cheatedQueued) || IsCheated(zdo)) && !PlayerProfile.s_bypassCheatChecks;
                    stack = StoreBars(racks, made.m_to, stack, cheated);
                    if (stack > 0) return true;
                    // Nothing left to drop. The smelter still puffs, as it does for every bar.
                    __instance.m_produceEffects.Create(__instance.transform.position, __instance.transform.rotation);
                    return false;
                }
                catch (Exception ex) { Warn("collecting a smelter's bars", ex); }
                return stack > 0;
            }

            [HarmonyPatch(typeof(Smelter), "OnHoverAddOre")]
            [HarmonyPostfix]
            private static void SmelterText(Smelter __instance, ref string __result)
            {
                Station s = __instance.GetComponent<Station>();
                if (s == null) return;
                if (HasRack(Ore, s)) __result += "\n" + Colored("Ore is fed from a rack");
                if (HasRack(Ingots, s)) __result += "\n" + Colored("Bars go onto a rack");
            }

            [HarmonyPatch(typeof(Container), nameof(Container.GetHoverText))]
            [HarmonyPostfix]
            private static void RackText(Container __instance, ref string __result)
            {
                RackBox box = __instance.GetComponent<RackBox>();
                if (box == null || !box.Rack.Enabled.Value) return;
                if (__instance.m_checkGuardStone && !PrivateArea.CheckAccess(box.transform.position, 0f, false)) return;   // someone's ward
                Rack rack = box.Rack;
                if (rack.AutoWork.Value)
                {
                    int n = Linked(rack, box.transform.position).Count;
                    __result += "\n" + (n > 0 ? Colored((rack == Ore ? "Feeding " : "Collecting from ") + n + (n == 1 ? " smelter" : " smelters"))
                                              : "<color=grey>No smelter within " + rack.LinkRange.Value.ToString("0.#") + " m</color>");
                }
                if (!rack.ShowAmounts.Value) return;
                foreach (RackBox.Pile pile in RackBox.PilesIn(__instance.GetInventory()))
                    __result += "\n" + Localization.instance.Localize(pile.Name) + ": " + pile.Amount;
            }
        }
    }
}
