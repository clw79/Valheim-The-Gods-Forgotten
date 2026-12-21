using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    internal static partial class Paths
    {
        // Presses planned paths into the ground, one zone (64 x 64 m) at a time.
        //
        // Each path is cut into points 1 m apart, each with the height the path should have there
        // (the land's height, evened out along the path by Smoothness). Every zone keeps a list of the
        // points that touch it. When the game builds a zone, we:
        //  - add "keep clear" squares along the path so no trees or rocks are placed on it, and
        //  - raise or lower each ground corner (vertex) near the path towards the path height, fading
        //    out over a few metres at the sides, and paint the path surface.
        // The changes go into the zone's TerrainComp, the object the game uses to remember hoe and
        // pickaxe work, which is saved with the world and sent to every player.
        private static class Terrain
        {
            private const float Step = 1f;   // metres between path points
            private const float Edge = 3f;   // metres over which the path blends into the land beside it

            private struct Sample
            {
                internal Vector2 P;
                internal float H;       // path height (world)
                internal float Half;    // half the path width
            }

            private static readonly Dictionary<long, List<Sample>> _zones = new Dictionary<long, List<Sample>>();
            private static List<Vector3> _settlements = new List<Vector3>();   // x, z, radius

            internal static void SetSettlements(List<Vector3> circles) { _settlements = circles; }

            // 0 inside a village or farm (leave its ground shape alone), 1 well outside, fading over 6 m.
            private static float OutsideSettlements(Vector2 p)
            {
                float f = 1f;
                foreach (Vector3 c in _settlements)
                {
                    float d = Vector2.Distance(p, new Vector2(c.x, c.y)) - c.z;
                    if (d < 6f) f = Mathf.Min(f, Mathf.Clamp01(d / 6f));
                }
                return f;
            }

            // Smooth random value 0..1 that changes slowly across the map (Perlin noise).
            private static float Noise(float x, float z, float scale)
            {
                return Mathf.PerlinNoise(x * scale + 1000f, z * scale + 1000f);
            }

            // Private game members we need (looked up once).
            private static readonly AccessTools.FieldRef<TerrainComp, bool> TcInitialized = AccessTools.FieldRefAccess<TerrainComp, bool>("m_initialized");
            private static readonly AccessTools.FieldRef<TerrainComp, float[]> TcLevel = AccessTools.FieldRefAccess<TerrainComp, float[]>("m_levelDelta");
            private static readonly AccessTools.FieldRef<TerrainComp, float[]> TcSmooth = AccessTools.FieldRefAccess<TerrainComp, float[]>("m_smoothDelta");
            private static readonly AccessTools.FieldRef<TerrainComp, bool[]> TcModHeight = AccessTools.FieldRefAccess<TerrainComp, bool[]>("m_modifiedHeight");
            private static readonly AccessTools.FieldRef<TerrainComp, bool[]> TcModPaint = AccessTools.FieldRefAccess<TerrainComp, bool[]>("m_modifiedPaint");
            private static readonly AccessTools.FieldRef<TerrainComp, Color[]> TcPaint = AccessTools.FieldRefAccess<TerrainComp, Color[]>("m_paintMask");
            private static readonly AccessTools.FieldRef<TerrainComp, Heightmap> TcHmap = AccessTools.FieldRefAccess<TerrainComp, Heightmap>("m_hmap");
            private static readonly MethodInfo TcSave = AccessTools.Method(typeof(TerrainComp), "Save");
            private static readonly AccessTools.FieldRef<Heightmap, HeightmapBuilder.HMBuildData> HmBuild =
                AccessTools.FieldRefAccess<Heightmap, HeightmapBuilder.HMBuildData>("m_buildData");
            private static ConstructorInfo _clearAreaCtor;

            private static long ZoneKey(int x, int y) { return ((long)x << 32) ^ (uint)y; }

            internal static void Clear() { _zones.Clear(); }

            internal static void Index(List<Trail> paths)
            {
                _zones.Clear();
                foreach (Trail r in paths) Add(r);
            }

            // Cuts a path into 1 m points with their heights and files them under every zone they touch.
            internal static void Add(Trail path)
            {
                if (path.Points.Count < 2) return;
                var pts = new List<Vector2>();
                for (int i = 1; i < path.Points.Count; i++)
                {
                    Vector2 a = path.Points[i - 1], b = path.Points[i];
                    float len = Vector2.Distance(a, b);
                    int n = Mathf.Max(1, Mathf.CeilToInt(len / Step));
                    for (int k = 0; k < n; k++) pts.Add(Vector2.Lerp(a, b, k / (float)n));
                }
                pts.Add(path.Points[path.Points.Count - 1]);

                // Land height under each point, then a running average along the path (Smoothness).
                WorldGenerator gen = WorldGenerator.instance;
                float water = ZoneSystem.instance.m_waterLevel;
                var raw = new float[pts.Count];
                for (int i = 0; i < pts.Count; i++) raw[i] = gen.GetHeight(pts[i].x, pts[i].y);
                int win = Mathf.RoundToInt(Smoothness.Value * 0.5f / Step);
                var sum = new float[pts.Count + 1];
                for (int i = 0; i < pts.Count; i++) sum[i + 1] = sum[i] + raw[i];

                float half = path.Width * 0.5f;
                float reach = half * 1.3f + Edge;
                for (int i = 0; i < pts.Count; i++)
                {
                    int lo = Mathf.Max(0, i - win), hi = Mathf.Min(pts.Count - 1, i + win);
                    float h = (sum[hi + 1] - sum[lo]) / (hi - lo + 1);
                    // Ends stay at the land's own height so they meet locations and other paths cleanly.
                    float endFade = Mathf.Clamp01(Mathf.Min(i, pts.Count - 1 - i) / (float)Mathf.Max(1, win));
                    h = Mathf.Lerp(raw[i], h, endFade);
                    // A worn path never runs on a bank above the land: it may only sink into it.
                    h = Mathf.Min(h, raw[i] + MaxRaise.Value);
                    h = Mathf.Max(h, water + 0.4f);
                    float myHalf = half;
                    // Worn paths wander in width: up to a third wider or narrower over tens of metres.
                    if (WornEdges.Value) myHalf *= 0.7f + 0.6f * Noise(pts[i].x, pts[i].y, 0.04f);
                    var s = new Sample { P = pts[i], H = h, Half = myHalf };

                    Vector2s z0 = ZoneSystem.GetZone(new Vector3(pts[i].x - reach, 0f, pts[i].y - reach));
                    Vector2s z1 = ZoneSystem.GetZone(new Vector3(pts[i].x + reach, 0f, pts[i].y + reach));
                    for (int zy = z0.y; zy <= z1.y; zy++)
                        for (int zx = z0.x; zx <= z1.x; zx++)
                        {
                            long key = ZoneKey(zx, zy);
                            List<Sample> list;
                            if (!_zones.TryGetValue(key, out list)) _zones[key] = list = new List<Sample>();
                            list.Add(s);
                        }
                }
            }

            // "Keep clear" squares every 2 m along the path (the game's ZoneSystem.ClearArea).
            internal static void AddClearAreas(Vector2s zoneID, IList clearAreas)
            {
                List<Sample> samples;
                if (clearAreas == null || !_zones.TryGetValue(ZoneKey(zoneID.x, zoneID.y), out samples)) return;
                if (_clearAreaCtor == null)
                {
                    Type t = AccessTools.Inner(typeof(ZoneSystem), "ClearArea");
                    _clearAreaCtor = t.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                        null, new[] { typeof(Vector3), typeof(float) }, null);
                }
                for (int i = 0; i < samples.Count; i += 2)
                {
                    Sample s = samples[i];
                    clearAreas.Add(_clearAreaCtor.Invoke(new object[] { new Vector3(s.P.x, 0f, s.P.y), s.Half + 0.5f }));
                }
            }

            // Changes this zone's ground. Returns true if anything changed.
            // ghostObjects: on a server building a zone only for a far-away player ("ghost" zone),
            // the game creates the zone's objects, saves them and throws the objects away at once;
            // our TerrainComp goes in that same list so it is saved and removed the same way.
            internal static bool Apply(Vector2s zoneID, Heightmap hmap, bool explored, List<GameObject> ghostObjects = null)
            {
                List<Sample> samples;
                if (!_zones.TryGetValue(ZoneKey(zoneID.x, zoneID.y), out samples)) return false;
                HeightmapBuilder.HMBuildData build = HmBuild(hmap);
                if (build == null || build.m_baseHeights == null) return false;

                TerrainComp tc;
                if (ghostObjects != null)
                {
                    ZNetView.StartGhostInit();
                    try { tc = hmap.GetAndCreateTerrainCompiler(); }
                    finally { ZNetView.FinishGhostInit(); }
                    if (tc != null) ghostObjects.Add(tc.gameObject);
                }
                else tc = hmap.GetAndCreateTerrainCompiler();
                if (tc == null || !tc.IsOwner() || !TcInitialized(tc) || TcHmap(tc) != hmap) return false;
                float[] level = TcLevel(tc), smooth = TcSmooth(tc);
                bool[] modHeight = TcModHeight(tc), modPaint = TcModPaint(tc);
                Color[] paint = TcPaint(tc);

                int w = hmap.m_width, pitch = w + 1, mid = w / 2;
                float scale = hmap.m_scale;
                Vector3 origin = hmap.transform.position;
                if (level == null || level.Length < pitch * pitch || build.m_baseHeights.Count < pitch * pitch) return false;
                bool changed = false;

                // Heights. Each path point only reaches a few metres, so instead of checking every ground corner
                // against every path point in the zone (slow, and it made the game stutter while exploring),
                // each point adds itself to just the corners within its reach. Same result, many times faster.
                int n = pitch * pitch;
                float[] wsum = new float[n], hsum = new float[n], best = new float[n];
                foreach (Sample s in samples)
                {
                    float reach = s.Half + Edge;
                    int x0 = Mathf.Max(0, Mathf.FloorToInt((s.P.x - reach - origin.x) / scale) + mid);
                    int x1 = Mathf.Min(w, Mathf.CeilToInt((s.P.x + reach - origin.x) / scale) + mid);
                    int y0 = Mathf.Max(0, Mathf.FloorToInt((s.P.y - reach - origin.z) / scale) + mid);
                    int y1 = Mathf.Min(w, Mathf.CeilToInt((s.P.y + reach - origin.z) / scale) + mid);
                    for (int y = y0; y <= y1; y++)
                        for (int x = x0; x <= x1; x++)
                        {
                            float dx = s.P.x - (origin.x + (x - mid) * scale), dz = s.P.y - (origin.z + (y - mid) * scale);
                            float d2 = dx * dx + dz * dz;
                            if (d2 >= reach * reach) continue;
                            float d = Mathf.Sqrt(d2);
                            float t = d <= s.Half ? 1f : 1f - Mathf.SmoothStep(0f, 1f, (d - s.Half) / Edge);
                            float weight = t * t + 0.001f;
                            int idx = y * pitch + x;
                            wsum[idx] += weight;
                            hsum[idx] += s.H * weight;
                            if (t > best[idx]) best[idx] = t;
                        }
                }
                for (int y = 0; y < pitch; y++)
                    for (int x = 0; x < pitch; x++)
                    {
                        int idx = y * pitch + x;
                        if (wsum[idx] <= 0f || best[idx] <= 0f) continue;
                        float target = hsum[idx] / wsum[idx];
                        var p = new Vector2(origin.x + (x - mid) * scale, origin.z + (y - mid) * scale);
                        float baseH = build.m_baseHeights[idx] + origin.y;
                        float blend = best[idx] * Flatten.Value * OutsideSettlements(p);
                        if (blend <= 0f) continue;
                        float want = Mathf.Clamp(target - baseH, -MaxCut.Value, MaxRaise.Value) * blend;
                        // On already explored land, keep a fade-out on top of what is there.
                        level[idx] = explored && blend < 1f ? Mathf.Lerp(level[idx], want, blend) : want;
                        smooth[idx] = 0f;
                        modHeight[idx] = true;
                        changed = true;
                    }

                // Surface paint (same grid, half a square offset; see Heightmap.VertexMaskToWorld), done the same
                // fast way: each path point marks only the paint corners near it.
                if (PathSurface.Value != Surface.None && paint != null && modPaint != null)
                {
                    Color colour = PathSurface.Value == Surface.Paved ? Heightmap.m_paintMaskPaved : Heightmap.m_paintMaskDirt;
                    float[] strengthAt = new float[n];
                    foreach (Sample s in samples)
                    {
                        float outer = s.Half + 1f;
                        int x0 = Mathf.Max(0, Mathf.FloorToInt((s.P.x - outer - origin.x) / scale + 0.5f) + mid);
                        int x1 = Mathf.Min(w, Mathf.CeilToInt((s.P.x + outer - origin.x) / scale + 0.5f) + mid);
                        int y0 = Mathf.Max(0, Mathf.FloorToInt((s.P.y - outer - origin.z) / scale + 0.5f) + mid);
                        int y1 = Mathf.Min(w, Mathf.CeilToInt((s.P.y + outer - origin.z) / scale + 0.5f) + mid);
                        for (int y = y0; y <= y1; y++)
                            for (int x = x0; x <= x1; x++)
                            {
                                float dx = s.P.x - (origin.x + (x - mid - 0.5f) * scale), dz = s.P.y - (origin.z + (y - mid - 0.5f) * scale);
                                float d2 = dx * dx + dz * dz;
                                if (d2 >= outer * outer) continue;
                                float d = Mathf.Sqrt(d2);
                                float t = d <= s.Half ? 1f : 1f - (d - s.Half) / (outer - s.Half);
                                int idx = y * pitch + x;
                                if (t > strengthAt[idx]) strengthAt[idx] = t;
                            }
                    }
                    for (int y = 0; y < pitch; y++)
                        for (int x = 0; x < pitch; x++)
                        {
                            int idx = y * pitch + x;
                            float strength = strengthAt[idx];
                            if (strength < 0.5f) continue;
                            Vector3 wp = hmap.VertexMaskToWorld(x, y);
                            // Patchy edges: here and there the grass has grown back over the edge of the path.
                            // The game only removes grass where the dirt colour is over one half, so a
                            // spot is either dirt (at least 0.8) or left alone.
                            if (WornEdges.Value && strength < 1f && Noise(wp.x, wp.z, 0.35f) < 0.45f) continue;
                            strength = Mathf.Max(strength, 0.8f);
                            if (idx >= paint.Length) continue;
                            Color old = paint[idx];
                            Color c = Color.Lerp(old, colour, strength);
                            c.a = old.a;   // alpha marks cleared vegetation; leave it
                            paint[idx] = c;
                            modPaint[idx] = true;
                            changed = true;
                        }
                }

                if (changed)
                {
                    TcSave.Invoke(tc, new object[] { false });
                    hmap.Poke(1);
                }
                return changed;
            }

            // The tgf_paths pave command: press paths into the zones around the player, for land
            // explored before the paths existed. Trees already standing on the path stay.
            internal static int PaveAround(int radius)
            {
                if (Player.m_localPlayer == null) return 0;
                Vector2s centre = ZoneSystem.GetZone(Player.m_localPlayer.transform.position);
                int count = 0;
                for (int y = centre.y - radius; y <= centre.y + radius; y++)
                    for (int x = centre.x - radius; x <= centre.x + radius; x++)
                    {
                        var id = new Vector2s(x, y);
                        Heightmap hm = Heightmap.FindHeightmap(ZoneSystem.GetZonePos(id));
                        if (hm == null || hm.IsDistantLod) continue;
                        if (Apply(id, hm, true)) count++;
                    }
                return count;
            }
        }
    }
}
