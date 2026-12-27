using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Coal Bin, part 2: what kilns and smelters do when a bin is near.
    //
    // In the game's code a kiln, a smelter and a blast furnace are all a "Smelter". Once a second its UpdateSmelter
    // burns fuel and works on the ore, on the computer of the player who "owns" it (in multiplayer the game gives
    // every object to one player's computer). A finished coal or bar is made by Spawn, and RPC_AddFuel puts in one coal.
    internal static partial class CoalBin
    {
        private const int MaxFeedPerTick = 5;

        internal enum Role { Kiln, Smelter, BlastFurnace }

        // Added to every kiln, smelter and blast furnace in the world. Remembers the station's own numbers, so the
        // bonus is always worked out from those and can't pile up.
        internal class Station : MonoBehaviour
        {
            internal Smelter Smelter;
            internal ZNetView View;
            internal Role Role;
            internal int MaxFuel;
            internal float SecPerProduct;

            private void OnDestroy() { Kilns.Remove(this); Burners.Remove(this); }
        }

        internal static readonly List<Station> Kilns = new List<Station>();
        internal static readonly List<Station> Burners = new List<Station>();
        internal static readonly List<CoalBinBox> Bins = new List<CoalBinBox>();

        private static readonly AccessTools.FieldRef<Smelter, ZNetView> SmelterView =
            AccessTools.FieldRefAccess<Smelter, ZNetView>("m_nview");
        private static readonly Func<Smelter, float> GetFuel =
            AccessTools.MethodDelegate<Func<Smelter, float>>(AccessTools.Method(typeof(Smelter), "GetFuel"));
        private static readonly Action<Smelter, long> AddFuel =
            AccessTools.MethodDelegate<Action<Smelter, long>>(AccessTools.Method(typeof(Smelter), "RPC_AddFuel"));
        private static readonly Func<Smelter, int> GetPileSize =
            AccessTools.MethodDelegate<Func<Smelter, int>>(AccessTools.Method(typeof(Smelter), "GetProcessedQueueSize"));
        private static readonly Action<Smelter> DropPile =
            AccessTools.MethodDelegate<Action<Smelter>>(AccessTools.Method(typeof(Smelter), "SpawnProcessed"));
        private static readonly Func<Smelter, string, Smelter.ItemConversion> GetConversion =
            AccessTools.MethodDelegate<Func<Smelter, string, Smelter.ItemConversion>>(AccessTools.Method(typeof(Smelter), "GetItemConversion"));

        // ---------------------------------------------------------------- who is linked to whom

        private static bool CanUse(Station s)
        {
            if (!Enabled.Value) return false;
            switch (s.Role)
            {
                case Role.Kiln: return CatchKilnCoal.Value;
                case Role.BlastFurnace: return FeedBlastFurnace.Value;
                default: return true;
            }
        }

        private static float DistanceSqr(Vector3 a, Component b) { return (b.transform.position - a).sqrMagnitude; }

        // True when the station is one of the closest few in range of this spot.
        internal static bool Links(Vector3 bin, Station station)
        {
            float range = LinkRange.Value * LinkRange.Value, own = DistanceSqr(bin, station);
            if (!CanUse(station) || own > range) return false;
            bool kiln = station.Role == Role.Kiln;
            int closer = 0, max = kiln ? MaxKilns.Value : MaxSmelters.Value;
            foreach (Station other in kiln ? Kilns : Burners)
            {
                if (other == station || !CanUse(other)) continue;
                float d = DistanceSqr(bin, other);
                // Exactly as far away: the station's number decides, so the choice doesn't flicker.
                bool first = d < own || d == own && other.GetInstanceID() < station.GetInstanceID();
                if (first && ++closer >= max) return false;
            }
            return true;
        }

        internal static List<Station> Linked(Vector3 bin, List<Station> stations)
        {
            var list = new List<Station>();
            foreach (Station s in stations)
                if (Links(bin, s)) list.Add(s);
            return list;
        }

        private static bool HasBin(Station s)
        {
            foreach (CoalBinBox bin in Bins)
                if (Links(bin.transform.position, s)) return true;
            return false;
        }

        // The bins linked to this station that this computer may change, nearest first.
        private static List<Container> UsableBins(Station s)
        {
            var list = new List<Container>();
            foreach (CoalBinBox bin in Bins)
                if (bin.Usable && Links(bin.transform.position, s)) list.Add(bin.Container);
            Vector3 pos = s.transform.position;
            list.Sort((a, b) => DistanceSqr(pos, a).CompareTo(DistanceSqr(pos, b)));
            return list;
        }

        // ---------------------------------------------------------------- the hooks

        [HarmonyPatch]
        private static class StationPatches
        {
            // A kiln or smelter appears in the world. The see-through one you are placing has no saved data (ZDO)
            // yet, and is left out.
            [HarmonyPatch(typeof(Smelter), "Awake")]
            [HarmonyPostfix]
            private static void Appear(Smelter __instance)
            {
                ZNetView view = SmelterView(__instance);
                if (view == null || view.GetZDO() == null || __instance.m_conversion == null) return;
                bool makesCoal = false, takesBlackMetal = false;
                foreach (Smelter.ItemConversion c in __instance.m_conversion)
                {
                    if (c.m_to != null && c.m_to.gameObject.name == "Coal") makesCoal = true;
                    if (c.m_from != null && c.m_from.gameObject.name == "BlackMetalScrap") takesBlackMetal = true;
                }
                bool burnsCoal = __instance.m_fuelItem != null && __instance.m_fuelItem.gameObject.name == "Coal";
                if (!makesCoal && !burnsCoal) return;

                var s = __instance.gameObject.AddComponent<Station>();
                s.Smelter = __instance;
                s.View = view;
                s.Role = makesCoal ? Role.Kiln : takesBlackMetal ? Role.BlastFurnace : Role.Smelter;
                s.MaxFuel = __instance.m_maxFuel;
                s.SecPerProduct = __instance.m_secPerProduct;
                (makesCoal ? Kilns : Burners).Add(s);
            }

            // Before a smelter does its work for this second: its own numbers, plus the bonus if a bin serves it.
            // Several bins count once. Another smelter upgrade should add its bonus here as well.
            [HarmonyPatch(typeof(Smelter), "UpdateSmelter")]
            [HarmonyPrefix]
            [HarmonyPriority(Priority.First)]
            private static void Bonus(Smelter __instance)
            {
                Station s = __instance.GetComponent<Station>();
                if (s == null || s.Role == Role.Kiln) return;
                bool bin = HasBin(s);
                __instance.m_maxFuel = s.MaxFuel + (bin ? ExtraFuel.Value : 0);
                __instance.m_secPerProduct = s.SecPerProduct * (1f - (bin ? Mathf.Clamp(SpeedPercent.Value, 0, 90) : 0) / 100f);
            }

            // After it: take coal from the bin.
            [HarmonyPatch(typeof(Smelter), "UpdateSmelter")]
            [HarmonyPostfix]
            private static void Feed(Smelter __instance)
            {
                Station s = __instance.GetComponent<Station>();
                if (s == null || !s.View.IsValid() || !s.View.IsOwner() || !CanUse(s)) return;
                try
                {
                    if (s.Role == Role.Kiln)
                    {
                        // A kiln that saves up its coal: have it hand the coal over now. That ends up in Catch below.
                        if (__instance.m_spawnStack && GetPileSize(__instance) > 0 && UsableBins(s).Count > 0) DropPile(__instance);
                        return;
                    }
                    if (!FeedSmelters.Value || GetFuel(__instance) > __instance.m_maxFuel - 1) return;
                    List<Container> bins = UsableBins(s);
                    for (int i = 0; i < MaxFeedPerTick && GetFuel(__instance) <= __instance.m_maxFuel - 1; i++)
                    {
                        if (!ChestHelper.TakeOne(bins, CoalName)) break;
                        AddFuel(__instance, 0L);
                    }
                }
                catch (Exception ex) { Warn("feeding a smelter", ex); }
            }

            // A kiln is about to drop finished coal. Put it in the bins (first ones that already hold coal) and let the
            // game drop only what is left over.
            [HarmonyPatch(typeof(Smelter), "Spawn")]
            [HarmonyPrefix]
            [HarmonyPriority(Priority.High)]
            private static bool Catch(Smelter __instance, string ore, ref int stack)
            {
                Station s = __instance.GetComponent<Station>();
                if (s == null || s.Role != Role.Kiln || stack <= 0 || !CanUse(s)) return true;
                try
                {
                    List<Container> bins = UsableBins(s);
                    Smelter.ItemConversion made = bins.Count > 0 ? GetConversion(__instance, ore) : null;
                    if (made == null || made.m_to == null || made.m_to.m_itemData.m_shared.m_name != CoalName) return true;
                    stack = ChestHelper.Store(bins, made.m_to.gameObject, stack, true);
                    if (stack > 0) return true;
                    // Nothing left to drop. The kiln still puffs, as it does for every coal.
                    __instance.m_produceEffects.Create(__instance.transform.position, __instance.transform.rotation);
                    return false;
                }
                catch (Exception ex) { Warn("catching a kiln's coal", ex); }
                return stack > 0;
            }

            [HarmonyPatch(typeof(Smelter), "OnHoverAddOre")]
            [HarmonyPostfix]
            private static void KilnText(Smelter __instance, ref string __result)
            {
                Station s = __instance.GetComponent<Station>();
                if (s == null || s.Role != Role.Kiln || !HasBin(s)) return;
                __result += "\n" + Colored(BinName.Value + ": coal goes into the bin");
            }

            [HarmonyPatch(typeof(Smelter), "OnHoverAddFuel")]
            [HarmonyPostfix]
            private static void SmelterText(Smelter __instance, ref string __result)
            {
                Station s = __instance.GetComponent<Station>();
                if (s == null || s.Role == Role.Kiln || !HasBin(s)) return;
                var parts = new List<string>();
                if (ExtraFuel.Value > 0) parts.Add("+" + ExtraFuel.Value + " coal capacity");
                if (SpeedPercent.Value > 0) parts.Add(SpeedPercent.Value + "% faster");
                if (FeedSmelters.Value) parts.Add("coal fed automatically");
                if (parts.Count > 0) __result += "\n" + Colored(BinName.Value + ": " + string.Join(", ", parts.ToArray()));
            }

            [HarmonyPatch(typeof(Container), nameof(Container.GetHoverText))]
            [HarmonyPostfix]
            private static void BinText(Container __instance, ref string __result)
            {
                if (!Enabled.Value) return;
                CoalBinBox bin = __instance.GetComponent<CoalBinBox>();
                if (bin == null) return;
                Vector3 pos = bin.transform.position;
                string range = " within " + LinkRange.Value.ToString("0.#") + " m";
                int kilns = Linked(pos, Kilns).Count, burners = Linked(pos, Burners).Count;
                if (CatchKilnCoal.Value)
                    __result += "\n" + (kilns > 0 ? Colored("Catching coal from " + kilns + (kilns == 1 ? " kiln" : " kilns"))
                                                  : "<color=grey>No kiln" + range + "</color>");
                __result += "\n" + (burners > 0 ? Colored("Serving " + burners + (burners == 1 ? " smelter" : " smelters"))
                                                : "<color=grey>No smelter" + range + "</color>");
            }
        }
    }
}
