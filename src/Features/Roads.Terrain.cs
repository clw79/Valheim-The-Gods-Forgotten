using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    internal static partial class Roads
    {
        // Presses planned roads into the ground, one zone (64 x 64 m) at a time.
        //
        // Each road is cut into points 1 m apart, each with the height the road should have there
        // (the land's height, evened out along the road by Smoothness). Every zone keeps a list of the
        // points that touch it. When the game builds a zone, we:
        //  - add "keep clear" squares along the road so no trees or rocks are placed on it, and
        //  - raise or lower each ground corner (vertex) near the road towards the road height, fading
        //    out over a few metres at the sides, and paint the road surface.
        // The changes go into the zone's TerrainComp, the object the game uses to remember hoe and
        // pickaxe work, which is saved with the world and sent to every player.
        private static class Terrain
        {
            private const float Step = 1f;   // metres between road points
            private const float Edge = 3f;   // metres over which the road blends into the land beside it

            private struct Sample
            {
                internal Vector2 P;
                internal float H;       // road height (world)
                internal float Half;    // half the road width
            }

            private static readonly Dictionary<long, List<Sample>> _zones = new Dictionary<long, List<Sample>>();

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

            internal static void Index(List<Road> roads)
            {
                _zones.Clear();
                foreach (Road r in roads) Add(r);
            }

            // Cuts a road into 1 m points with their heights and files them under every zone they touch.
            internal static void Add(Road road)
            {
                if (road.Points.Count < 2) return;
                var pts = new List<Vector2>();
                for (int i = 1; i < road.Points.Count; i++)
                {
                    Vector2 a = road.Points[i - 1], b = road.Points[i];
                    float len = Vector2.Distance(a, b);
                    int n = Mathf.Max(1, Mathf.CeilToInt(len / Step));
                    for (int k = 0; k < n; k++) pts.Add(Vector2.Lerp(a, b, k / (float)n));
                }
                pts.Add(road.Points[road.Points.Count - 1]);

                // Land height under each point, then a running average along the road (Smoothness).
                WorldGenerator gen = WorldGenerator.instance;
                float water = ZoneSystem.instance.m_waterLevel;
                var raw = new float[pts.Count];
                for (int i = 0; i < pts.Count; i++) raw[i] = gen.GetHeight(pts[i].x, pts[i].y);
                int win = Mathf.RoundToInt(Smoothness.Value * 0.5f / Step);
                var sum = new float[pts.Count + 1];
                for (int i = 0; i < pts.Count; i++) sum[i + 1] = sum[i] + raw[i];

                float half = road.Width * 0.5f;
                float reach = half + Edge;
                for (int i = 0; i < pts.Count; i++)
                {
                    int lo = Mathf.Max(0, i - win), hi = Mathf.Min(pts.Count - 1, i + win);
                    float h = (sum[hi + 1] - sum[lo]) / (hi - lo + 1);
                    // Ends stay at the land's own height so they meet locations and other roads cleanly.
                    float endFade = Mathf.Clamp01(Mathf.Min(i, pts.Count - 1 - i) / (float)Mathf.Max(1, win));
                    h = Mathf.Lerp(raw[i], h, endFade);
                    h = Mathf.Max(h, water + 0.4f);
                    var s = new Sample { P = pts[i], H = h, Half = half };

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

            // "Keep clear" squares every 2 m along the road (the game's ZoneSystem.ClearArea).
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

                // Heights.
                for (int y = 0; y < pitch; y++)
                    for (int x = 0; x < pitch; x++)
                    {
                        var p = new Vector2(origin.x + (x - mid) * scale, origin.z + (y - mid) * scale);
                        float blend, target;
                        if (!Blend(samples, p, out blend, out target)) continue;
                        int idx = y * pitch + x;
                        float baseH = build.m_baseHeights[idx] + origin.y;
                        float want = Mathf.Clamp((target - baseH) * blend, -8f, 8f);
                        // On already explored land, keep a fade-out on top of what is there.
                        level[idx] = explored && blend < 1f ? Mathf.Lerp(level[idx], want, blend) : want;
                        smooth[idx] = 0f;
                        modHeight[idx] = true;
                        changed = true;
                    }

                // Surface paint (same grid, half a square offset; see Heightmap.VertexMaskToWorld).
                if (RoadSurface.Value != Surface.None && paint != null && modPaint != null)
                {
                    Color colour = RoadSurface.Value == Surface.Dirt ? Heightmap.m_paintMaskDirt : Heightmap.m_paintMaskPaved;
                    for (int y = 0; y < pitch; y++)
                        for (int x = 0; x < pitch; x++)
                        {
                            Vector3 wp = hmap.VertexMaskToWorld(x, y);
                            float strength = PaintStrength(samples, new Vector2(wp.x, wp.z));
                            if (strength <= 0f) continue;
                            int idx = y * pitch + x;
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

            // How strongly a ground corner follows the road (1 on the road, fading to 0 at the
            // sides) and the road height there, mixed from all nearby road points so junctions meet.
            private static bool Blend(List<Sample> samples, Vector2 p, out float blend, out float target)
            {
                blend = 0f; target = 0f;
                float wsum = 0f, hsum = 0f;
                for (int i = 0; i < samples.Count; i++)
                {
                    Sample s = samples[i];
                    float reach = s.Half + Edge;
                    float dx = s.P.x - p.x, dz = s.P.y - p.y;
                    float d2 = dx * dx + dz * dz;
                    if (d2 >= reach * reach) continue;
                    float d = Mathf.Sqrt(d2);
                    float t = d <= s.Half ? 1f : 1f - Mathf.SmoothStep(0f, 1f, (d - s.Half) / Edge);
                    float weight = t * t + 0.001f;
                    wsum += weight;
                    hsum += s.H * weight;
                    if (t > blend) blend = t;
                }
                if (wsum <= 0f) return false;
                target = hsum / wsum;
                return blend > 0f;
            }

            private static float PaintStrength(List<Sample> samples, Vector2 p)
            {
                float best = 0f;
                for (int i = 0; i < samples.Count; i++)
                {
                    Sample s = samples[i];
                    float dx = s.P.x - p.x, dz = s.P.y - p.y;
                    float d2 = dx * dx + dz * dz;
                    float outer = s.Half + 0.5f;
                    if (d2 >= outer * outer) continue;
                    float d = Mathf.Sqrt(d2);
                    float inner = s.Half * 0.6f;
                    float t = d <= inner ? 1f : 1f - (d - inner) / (outer - inner);
                    if (t > best) best = t;
                }
                return best;
            }

            // The tgf_roads pave command: press roads into the zones around the player, for land
            // explored before the roads existed. Trees already standing on the road stay.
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
