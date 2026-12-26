using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Part of OreSupport: working out what touches what.
    internal static partial class OreSupport
    {
        // One piece of a deposit, or one shape of a single object.
        private class Part
        {
            public Collider Collider;
            public MeshFilter Mesh;
            public float Health;
            public bool Alive;
            public bool Held;
            public bool Exact;                             // Points is the real surface of the rock's mesh
            public Vector3[] Points;                       // spots on its surface, in the world
            public Dictionary<long, List<Vector3>> Grid;   // Points sorted into small boxes, for quick lookups
        }

        private static int _solidMask;
        private static int _groundLayer;
        private static Collider[] _near = new Collider[256];
        private const int MaxPoints = 400;
        private static readonly Dictionary<Mesh, Vector3[]> MeshPoints = new Dictionary<Mesh, Vector3[]>();

        private static readonly AccessTools.FieldRef<TerrainComp, float[]> LevelDelta =
            AccessTools.FieldRefAccess<TerrainComp, float[]>("m_levelDelta");
        private static readonly AccessTools.FieldRef<TerrainComp, float[]> SmoothDelta =
            AccessTools.FieldRefAccess<TerrainComp, float[]>("m_smoothDelta");
        private static readonly AccessTools.FieldRef<TerrainComp, Heightmap> GroundOf =
            AccessTools.FieldRefAccess<TerrainComp, Heightmap>("m_hmap");

        private static List<Part> PartsOf(Component thing)
        {
            var parts = new List<Part>();
            var deposit = thing as MineRock5;
            if (deposit != null)
            {
                foreach (object area in (IList)HitAreas.GetValue(deposit))
                    parts.Add(new Part
                    {
                        Collider = (Collider)AreaCollider.GetValue(area),
                        Mesh = (MeshFilter)AreaMesh.GetValue(area),
                        Health = (float)AreaHealth.GetValue(area)
                    });
            }
            else
            {
                Collider[] shapes = thing is MineRock ? OldRockAreas((MineRock)thing)
                    : thing.GetComponentsInChildren<Collider>();
                foreach (Collider c in shapes) parts.Add(new Part { Collider = c, Health = 1f });
            }
            foreach (Part p in parts)
                p.Alive = p.Health > 0f && p.Collider != null && p.Collider.enabled && !p.Collider.isTrigger &&
                          p.Collider.gameObject.activeInHierarchy;
            return parts;
        }

        // Marks the pieces that are held up: first the ones touching the ground or something solid, then every
        // piece that touches a held one, and so on. Returns how many are held.
        private static int FindSupport(Component thing, List<Part> parts)
        {
            if (_solidMask == 0)
            {
                // The same layers the game uses for its own check.
                _solidMask = LayerMask.GetMask("piece", "Default", "static_solid", "Default_small", "terrain");
                _groundLayer = LayerMask.NameToLayer("terrain");
            }
            float tol = Tolerance.Value;
            var own = new Dictionary<Collider, int>();
            var touching = new List<int>[parts.Count];
            for (int i = 0; i < parts.Count; i++)
            {
                touching[i] = new List<int>();
                if (parts[i].Alive) own[parts[i].Collider] = i;
            }

            var spread = new Queue<int>();
            int held = 0;
            for (int i = 0; i < parts.Count; i++)
            {
                Part part = parts[i];
                if (!part.Alive) continue;
                part.Held = OnGround(part, tol);

                Bounds b = part.Collider.bounds;
                int count = FindNear(b.center, b.extents + Vector3.one * tol);
                for (int k = 0; k < count; k++)
                {
                    Collider other = _near[k];
                    if (other == part.Collider || other.isTrigger || other.attachedRigidbody != null) continue;
                    int j;
                    if (own.TryGetValue(other, out j))
                    {
                        if (j <= i || !PartsTouch(part, parts[j], tol)) continue;
                        touching[i].Add(j);
                        touching[j].Add(i);
                    }
                    else if (!part.Held && other.gameObject.layer != _groundLayer && CanHold(thing, other) &&
                             TouchesObject(part, other, tol))
                        part.Held = true;
                }
                if (!part.Held) continue;
                spread.Enqueue(i);
                held++;
            }

            while (spread.Count > 0)
                foreach (int j in touching[spread.Dequeue()])
                {
                    if (parts[j].Held) continue;
                    parts[j].Held = true;
                    spread.Enqueue(j);
                    held++;
                }

            // A single object breaks as a whole, so one held shape holds all of it.
            if (thing is Destructible && held > 0)
                foreach (Part p in parts) p.Held = true;
            return held;
        }

        // Fills _near with every solid shape in the box and returns how many there are. The game leaves out whatever
        // doesn't fit in the list, and that could be the very thing holding a piece up. So when the list is full,
        // make it twice as long and look again.
        private static int FindNear(Vector3 center, Vector3 halfSize)
        {
            while (true)
            {
                int count = Physics.OverlapBoxNonAlloc(center, halfSize, _near, Quaternion.identity, _solidMask);
                if (count < _near.Length) return count;
                _near = new Collider[_near.Length * 2];
            }
        }

        // Like the game: another breakable thing only holds this up when it sits lower, so two rocks can't keep
        // each other in the air.
        private static bool CanHold(Component thing, Collider other)
        {
            if (other.transform.IsChildOf(thing.transform)) return false;
            return other.gameObject.GetComponentInParent<IDestructible>() == null ||
                   other.transform.position.y < thing.transform.position.y;
        }

        // ---------------- ground ----------------

        private static bool OnGround(Part part, float tol)
        {
            Heightmap map = null;
            foreach (Vector3 v in PointsOf(part))
            {
                float height;
                // No ground known here yet: call it held, so nothing breaks while the world is loading.
                if (!GroundHeight(ref map, v, out height) || v.y <= height + tol) return true;
            }
            return false;
        }

        // Ground height at a spot. The game rounds to the nearest whole metre, which is too rough at the edge of a
        // pit, so we work out the slope between the four corners around the spot.
        private static bool GroundHeight(ref Heightmap map, Vector3 v, out float height)
        {
            height = 0f;
            if (map == null || !map.IsPointInside(v)) map = Heightmap.FindHeightmap(v);
            if (map == null) return false;
            float scale = map.m_scale;
            Vector3 middle = map.transform.position;
            int half = map.m_width / 2;
            float fx = (v.x - middle.x) / scale + half, fz = (v.z - middle.z) / scale + half;
            int x = Mathf.Clamp(Mathf.FloorToInt(fx), 0, map.m_width - 1);
            int z = Mathf.Clamp(Mathf.FloorToInt(fz), 0, map.m_width - 1);
            float a = map.GetHeight(x, z), b = map.GetHeight(x + 1, z);
            float c = map.GetHeight(x, z + 1), d = map.GetHeight(x + 1, z + 1);
            height = middle.y + Mathf.Lerp(Mathf.Lerp(a, b, fx - x), Mathf.Lerp(c, d, fx - x), fz - z);
            return true;
        }

        // Did a player dig the ground under this lower? The game keeps every change to the ground in TerrainComp.
        private static bool DugUnder(Bounds b)
        {
            TerrainComp comp = null;
            for (float x = b.min.x; x <= b.max.x + 0.99f; x += 1f)
                for (float z = b.min.z; z <= b.max.z + 0.99f; z += 1f)
                {
                    var v = new Vector3(Mathf.Min(x, b.max.x), 0f, Mathf.Min(z, b.max.z));
                    if (comp == null || !GroundOf(comp).IsPointInside(v)) comp = TerrainComp.FindTerrainCompiler(v);
                    if (comp == null) continue;
                    Heightmap map = GroundOf(comp);
                    float[] level = LevelDelta(comp), smooth = SmoothDelta(comp);
                    if (map == null || level == null || smooth == null) { comp = null; continue; }
                    int ix, iz;
                    map.WorldToVertex(v, out ix, out iz);
                    int at = iz * (map.m_width + 1) + ix;
                    if (at >= 0 && at < level.Length && level[at] + smooth[at] < -0.25f) return true;
                }
            return false;
        }

        private static bool DriftsOnWater(Bounds b)
        {
            float water = ZoneSystem.instance.m_waterLevel, ground;
            return b.min.y < water && b.max.y > water && Heightmap.GetHeight(b.center, out ground) && ground < b.min.y;
        }

        // ---------------- surfaces ----------------

        private static Vector3[] PointsOf(Part part)
        {
            if (part.Points != null) return part.Points;
            Vector3[] local = part.Mesh != null && part.Mesh.sharedMesh != null ? CornersOf(part.Mesh.sharedMesh) : null;
            if (local != null)
            {
                Matrix4x4 toWorld = part.Mesh.transform.localToWorldMatrix;
                part.Points = new Vector3[local.Length];
                for (int i = 0; i < local.Length; i++) part.Points[i] = toWorld.MultiplyPoint3x4(local[i]);
                part.Exact = true;
            }
            else part.Points = Underside(part.Collider);
            return part.Points;
        }

        // The corner points of a mesh, each one once, and not more than MaxPoints of them.
        private static Vector3[] CornersOf(Mesh mesh)
        {
            Vector3[] points;
            if (MeshPoints.TryGetValue(mesh, out points)) return points;
            if (mesh.isReadable)
            {
                var seen = new HashSet<Vector3>();
                var all = new List<Vector3>();
                foreach (Vector3 v in mesh.vertices)
                    if (seen.Add(new Vector3(Mathf.Round(v.x * 100f), Mathf.Round(v.y * 100f), Mathf.Round(v.z * 100f))))
                        all.Add(v);
                int count = Mathf.Min(all.Count, MaxPoints);
                if (count > 0)
                {
                    points = new Vector3[count];
                    for (int i = 0; i < count; i++) points[i] = all[(int)((long)i * all.Count / count)];
                }
            }
            MeshPoints[mesh] = points;
            return points;
        }

        // For shapes whose mesh can't be read: feel the bottom with rays shot straight up at it.
        private static Vector3[] Underside(Collider c)
        {
            const int steps = 9;
            Bounds b = c.bounds;
            var points = new List<Vector3>();
            for (int x = 0; x < steps; x++)
                for (int z = 0; z < steps; z++)
                {
                    var from = new Vector3(Mathf.Lerp(b.min.x, b.max.x, (x + 0.5f) / steps), b.min.y - 1f,
                        Mathf.Lerp(b.min.z, b.max.z, (z + 0.5f) / steps));
                    RaycastHit hit;
                    if (c.Raycast(new Ray(from, Vector3.up), out hit, b.size.y + 2f)) points.Add(hit.point);
                }
            // Too thin for the rays: use the bottom of the box around it.
            if (points.Count == 0) points.Add(new Vector3(b.center.x, b.min.y, b.center.z));
            return points.ToArray();
        }

        // ---------------- touching ----------------

        private static bool PartsTouch(Part a, Part b, float tol)
        {
            if (IsConvex(a.Collider) && IsConvex(b.Collider) && ConvexTouch(a.Collider, b.Collider, tol)) return true;
            Vector3[] points = PointsOf(a);
            PointsOf(b);
            if (!a.Exact || !b.Exact) return BoxesTouch(a.Collider, b.Collider);

            // Do two surface points lie closer together than the tolerance?
            if (b.Grid == null) b.Grid = GridOf(b.Points, tol);
            Bounds box = b.Collider.bounds;
            box.Expand(tol * 2f);
            foreach (Vector3 v in points)
            {
                if (!box.Contains(v)) continue;
                int cx = Mathf.FloorToInt(v.x / tol), cy = Mathf.FloorToInt(v.y / tol), cz = Mathf.FloorToInt(v.z / tol);
                for (int x = cx - 1; x <= cx + 1; x++)
                    for (int y = cy - 1; y <= cy + 1; y++)
                        for (int z = cz - 1; z <= cz + 1; z++)
                        {
                            List<Vector3> cell;
                            if (!b.Grid.TryGetValue(CellKey(x, y, z), out cell)) continue;
                            foreach (Vector3 w in cell)
                                if ((w - v).sqrMagnitude <= tol * tol) return true;
                        }
            }
            return false;
        }

        private static bool TouchesObject(Part part, Collider other, float tol)
        {
            bool convex = IsConvex(other);
            if (convex && IsConvex(part.Collider)) return ConvexTouch(part.Collider, other, tol);
            Vector3[] points = PointsOf(part);
            if (!part.Exact) return BoxesTouch(part.Collider, other);

            Bounds box = other.bounds;
            box.Expand(tol * 2f);
            Vector3 middle = part.Collider.bounds.center;
            foreach (Vector3 v in points)
            {
                if (!box.Contains(v)) continue;
                if (convex)
                {
                    if ((other.ClosestPoint(v) - v).sqrMagnitude <= tol * tol) return true;
                    continue;
                }
                // Lying on it, or stuck into it: a line from the middle of the piece to its surface goes through it.
                RaycastHit hit;
                float length = (v - middle).magnitude;
                if (other.Raycast(new Ray(v + Vector3.up * tol, Vector3.down), out hit, tol * 2f) ||
                    other.Raycast(new Ray(middle, v - middle), out hit, length) ||
                    other.Raycast(new Ray(v, middle - v), out hit, length)) return true;
            }
            return false;
        }

        private static bool BoxesTouch(Collider a, Collider b) { return a.bounds.Intersects(b.bounds); }

        private static bool IsConvex(Collider c)
        {
            var mesh = c as MeshCollider;
            return mesh != null ? mesh.convex : c is BoxCollider || c is SphereCollider || c is CapsuleCollider;
        }

        // Jump back and forth between the two shapes, each time to the closest point. That ends at the spot where
        // they are nearest to each other.
        private static bool ConvexTouch(Collider a, Collider b, float tol)
        {
            Vector3 p = a.bounds.center;
            for (int n = 0; n < 10; n++)
            {
                Vector3 onB = b.ClosestPoint(p);
                Vector3 onA = a.ClosestPoint(onB);
                if ((onB - onA).sqrMagnitude <= tol * tol) return true;
                if ((onA - p).sqrMagnitude < 1e-6f) break;
                p = onA;
            }
            return false;
        }

        private static Dictionary<long, List<Vector3>> GridOf(Vector3[] points, float size)
        {
            var grid = new Dictionary<long, List<Vector3>>();
            foreach (Vector3 v in points)
            {
                long key = CellKey(Mathf.FloorToInt(v.x / size), Mathf.FloorToInt(v.y / size), Mathf.FloorToInt(v.z / size));
                List<Vector3> cell;
                if (!grid.TryGetValue(key, out cell)) grid[key] = cell = new List<Vector3>();
                cell.Add(v);
            }
            return grid;
        }

        private static long CellKey(int x, int y, int z)
        {
            return ((x & 0x1FFFFFL) << 42) | ((y & 0x1FFFFFL) << 21) | (z & 0x1FFFFFL);
        }
    }
}
