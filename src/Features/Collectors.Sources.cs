using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Collectors, part 2: finding the tree, root or tar pit a machine stands at.
    //
    //  - Infested tree: a small place on the map ("Location" in the game's code) whose name starts with InfestedTree. The
    //    tree itself counts, so a tree whose guck sacks were already broken works too.
    //  - Ancient root: the game's ResourceRoot, the same thing its own sap extractor uses.
    //  - Tar pit: the game's LiquidVolume with tar in it. We measure how deep the tar is around the machine.
    //  - Tree: a standing tree (TreeBase). A felled one turns into a log, which is something else.
    internal static partial class Collectors
    {
        private const string InfestedTree = "InfestedTree";
        private const string SwampTree = "SwampTree";
        private const float TrunkSearch = 4f;

        // What a machine is connected to.
        internal class Found
        {
            internal Component Thing;     // gone (null for Unity) once the tree is felled or the place is unloaded
            internal Vector3 Point;       // where the channel ends
            internal bool Unsure;         // the place is there but its trunk isn't loaded yet: look again next time
            // Two machines share a source when these are the same.
            internal Vector3 Place { get { return Thing.transform.position; } }
        }

        private static readonly AccessTools.FieldRef<List<Location>> AllLocations =
            AccessTools.StaticFieldRefAccess<List<Location>>(AccessTools.Field(typeof(Location), "s_allLocations"));
        private static readonly List<LiquidVolume> Liquids = new List<LiquidVolume>();
        private static readonly MethodInfo ToLocal = AccessTools.Method(typeof(LiquidVolume), "WorldToLocal");
        private static readonly MethodInfo DepthAt = AccessTools.Method(typeof(LiquidVolume), "GetDepth", new[] { typeof(float), typeof(float) });

        // The closest source for a machine at this spot, or null. "from" is where its channel starts.
        internal static Found FindSource(Kind k, Vector3 spot, Vector3 from)
        {
            switch (k.From)
            {
                case Source.InfestedTree: return FindInfestedTree(spot, from, k.Range.Value);
                case Source.TarPit: return FindTar(spot, k.Range.Value);
                case Source.AncientRoot: return FindNear<ResourceRoot>(spot, from, k.Range.Value, r => true);
                default: return FindNear<TreeBase>(spot, from, k.Range.Value, GivesResin);
            }
        }

        // A tar pit can be drained, so tar is measured again every time. The others only have to still be there.
        internal static Found Recheck(Kind k, Found found, Vector3 spot, Vector3 from)
        {
            if (found == null || found.Thing == null || found.Unsure || k.From == Source.TarPit) return FindSource(k, spot, from);
            return found;
        }

        internal static bool GivesResin(TreeBase tree)
        {
            string name = Utils.GetPrefabName(tree.gameObject);
            if (name.IndexOf("dead", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            foreach (string part in (ResinTrees.Value ?? "").Split(','))
                if (part.Trim().Length > 0 && name.StartsWith(part.Trim(), StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static Found FindNear<T>(Vector3 spot, Vector3 from, float range, Func<T, bool> fits) where T : Component
        {
            Found best = null;
            float bestDistance = float.MaxValue;
            foreach (Collider c in Physics.OverlapSphere(spot + Vector3.up * 0.5f, range))
            {
                if (c.isTrigger) continue;
                T thing = c.GetComponentInParent<T>();
                if (thing == null || !fits(thing)) continue;
                float distance = c.bounds.SqrDistance(from);
                if (distance >= bestDistance) continue;
                bestDistance = distance;
                best = new Found { Thing = thing, Point = Touch(from, thing, c) };
            }
            return best;
        }

        // Where a line from the machine first touches the source. Trees and roots are slanted and hollow, so their middle
        // is often in thin air.
        private static Vector3 Touch(Vector3 from, Component thing, Collider c)
        {
            Vector3 aim = c is MeshCollider ? c.bounds.center : c.ClosestPoint(from);
            // A tree's middle is high up and to the side of a slanted trunk, so aim at its foot, at the machine's height.
            if (thing is TreeBase) aim = new Vector3(thing.transform.position.x, from.y, thing.transform.position.z);
            RaycastHit hit;
            Vector3 way = aim - from;
            if (way.sqrMagnitude > 0.0001f && c.Raycast(new Ray(from, way.normalized), out hit, way.magnitude + 1f)) return hit.point;
            return aim;
        }

        private static Found FindInfestedTree(Vector3 spot, Vector3 from, float range)
        {
            Location best = null;
            float bestDistance = range;
            foreach (Location l in AllLocations())
            {
                if (l == null || !l.name.StartsWith(InfestedTree, StringComparison.OrdinalIgnoreCase)) continue;
                float distance = Utils.DistanceXZ(l.transform.position, spot);
                if (distance > bestDistance) continue;
                bestDistance = distance;
                best = l;
            }
            if (best == null) return null;

            // The game puts the big trunk (SwampTree2) into the world as a thing of its own, about 1.6 m from the middle of
            // the place. So look for it there, aim at it, and stop where the line touches it.
            ZNetView trunk = FindTrunk(best.transform.position);
            Vector3 aim = trunk != null ? trunk.transform.position : best.transform.position;
            aim.y = Mathf.Max(from.y, aim.y);
            Vector3 way = aim - from, point = aim;
            float closest = way.magnitude;
            if (trunk != null)
                foreach (RaycastHit hit in Physics.RaycastAll(from, way.normalized, way.magnitude))
                {
                    if (hit.collider.isTrigger || hit.distance >= closest || !hit.collider.transform.IsChildOf(trunk.transform)) continue;
                    closest = hit.distance;
                    point = hit.point;
                }
            return new Found { Thing = best, Point = point, Unsure = trunk == null };
        }

        // The swamp tree closest to the middle of the place. Null while the game is still loading it.
        private static ZNetView FindTrunk(Vector3 middle)
        {
            ZNetView best = null;
            float bestDistance = float.MaxValue;
            foreach (Collider c in Physics.OverlapSphere(middle + Vector3.up, TrunkSearch))
            {
                ZNetView thing = c.GetComponentInParent<ZNetView>();
                if (thing == null || !thing.name.StartsWith(SwampTree, StringComparison.OrdinalIgnoreCase)) continue;
                float distance = Utils.DistanceXZ(thing.transform.position, middle);
                if (distance > TrunkSearch || distance >= bestDistance) continue;
                bestDistance = distance;
                best = thing;
            }
            return best;
        }

        private static Found FindTar(Vector3 spot, float range)
        {
            Found best = null;
            float bestDistance = float.MaxValue;
            foreach (LiquidVolume pit in Liquids)
            {
                if (pit == null || pit.m_liquidType != LiquidType.Tar) continue;
                float half = pit.m_width * pit.m_scale * 0.5f;
                Vector3 middle = pit.transform.position;
                if (Mathf.Abs(spot.x - middle.x) > half + range || Mathf.Abs(spot.z - middle.z) > half + range) continue;
                const float step = 0.5f;
                for (float x = -range; x <= range; x += step)
                    for (float z = -range; z <= range; z += step)
                    {
                        float distance = x * x + z * z;
                        if (distance > range * range || distance >= bestDistance) continue;
                        Vector3 p = new Vector3(spot.x + x, spot.y, spot.z + z);
                        if (Mathf.Abs(p.x - middle.x) > half || Mathf.Abs(p.z - middle.z) > half) continue;
                        if (Depth(pit, p) < TarDepth.Value) continue;
                        p.y = pit.GetSurface(p);
                        if (Mathf.Abs(p.y - spot.y) > range + 2f) continue;   // not from a tower high above the pit
                        bestDistance = distance;
                        best = new Found { Thing = pit, Point = p + Vector3.down * 0.15f };
                    }
            }
            return best;
        }

        private static float Depth(LiquidVolume pit, Vector3 p)
        {
            Vector2 local = (Vector2)ToLocal.Invoke(pit, new object[] { p });
            return (float)DepthAt.Invoke(pit, new object[] { local.x, local.y });
        }

        [HarmonyPatch]
        private static class SourcePatches
        {
            // Keeps a list of the tar pits that are loaded, so we never have to search the whole world for them.
            [HarmonyPatch(typeof(LiquidVolume), "Awake")]
            [HarmonyPostfix]
            private static void Loaded(LiquidVolume __instance) { Liquids.Add(__instance); }

            [HarmonyPatch(typeof(LiquidVolume), "OnDestroy")]
            [HarmonyPrefix]
            private static void Unloaded(LiquidVolume __instance) { Liquids.Remove(__instance); }
        }
    }
}
