using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace TheGodsForgotten
{
    internal static partial class Paths
    {
        // One planned path: a line of points on the map (x, z) and its width.
        internal sealed class Trail
        {
            internal float Width;
            internal List<Vector2> Points = new List<Vector2>();
        }

        // The game's own locations and how important a path to each is (0 = never). Written for
        // this mod; the names are the location prefab names the game uses.
        private const string DefaultPriorities =
            "Eikthyrnir=100, GDKing=100, Bonemass=100, Dragonqueen=100, GoblinKing=100, " +
            "Mistlands_DvergrBossEntrance1=100, SeekerQueen=100, FaderLocation=100, " +
            "Vendor_BlackForest=95, Hildir_camp=90, BogWitch_Camp=90, " +
            "WoodVillage1=85, Crypt4=80, SunkenCrypt4=80, MountainCave02=75, Mistlands_DvergrTownEntrance*=75, " +
            "Crypt3=70, Crypt2=60, SunkenCrypt*=60, Mistlands_Harbour1=70, CharredFortress=75, " +
            "GoblinCamp*=65, WoodFarm1=60, TrollCave*=45, StoneTower1=50, StoneTower3=50, " +
            "Mistlands_Lighthouse*=55, Mistlands_GuardTower*=45, Mistlands_Excavation*=45, " +
            "Hildir_crypt=70, Hildir_cave=70, Hildir_plainsfortress=70, " +
            "StoneHenge*=35, StoneTowerRuins*=30, SwampHut*=25, SwampRuin*=30, Ruin3=25, " +
            "CharredRuins*=30, CharredTowerRuins*=35, MorgenHole*=25, PlaceofMystery*=30, " +
            "Runestone_*=0, ShipWreck*=0, ShipSetting*=0, WoodHouse*=0, Dolmen*=0, StoneCircle=0, Grave*=0, " +
            "Greydwarf_camp*=0, Waymarker*=0, MountainGrave*=0, MountainWell*=0, DrakeNest*=0, DrakeLorestone=0, " +
            "AbandonedLogCabin*=0, FireHole=0, SwampWell*=0, InfestedTree*=0, TarPit*=0, Mistlands_Giant*=0, " +
            "Mistlands_Swords*=0, Mistlands_Statue*=0, Mistlands_RockSpire*=0, Mistlands_Viaduct*=0, " +
            "Mistlands_RoadPost*=0, Mistlands_Rock*=0, Mistlands_Harbour_*=0, StoneHouse*=0, Ruin1=0, Ruin2=0, " +
            "MWL_*Tavern*=85, MWL_Port*=85, MWL_*Blacksmith*=80, MWL_*Trainer*=80, MWL_*Temple*=70, MWL_*Village*=70, " +
            "VoltureNest=0, LeviathanLava=0, CharredStone*=0, FortressRuins=0, Ashlands_*=0, Meteorite*=0";

        // Plans paths for the loaded world, saves and loads the plan, and links new locations.
        private static class Network
        {
            private const int FileVersion = 1;
            private const float IslandCell = 64f;

            private static readonly List<Trail> _trails = new List<Trail>();
            private static readonly HashSet<int> _seen = new HashSet<int>();   // every location the plan knows
            private static int _linkedCount;
            private static string _file;
            private static Pathfinder _pf;

            // Coarse land map (64 m squares) numbered by island, so paths are only planned between
            // locations on the same piece of land.
            private static int[] _island;
            private static int _islandSize;

            // Parsed priority lists (rebuilt from the config each time we plan).
            private static Dictionary<string, int> _exact;
            private static List<KeyValuePair<Regex, int>> _wild;
            private static Dictionary<string, int> _extraExact;
            private static List<KeyValuePair<Regex, int>> _extraWild;
            private static List<Regex> _exclude;
            private static List<Regex> _settle;
            private static List<Regex> _side;
            private static List<Regex> _branch;

            private struct Loc
            {
                internal string Name;
                internal Vector2 Pos;
                internal float Radius;
                internal int Priority;
                internal int Island;
                internal float Trim;   // how far from the centre the path stops (0 for villages and farms)
            }

            // A spot an unlinked location may connect to: a point on a path (Radius 0) or a location
            // already in the network.
            private struct Anchor
            {
                internal Vector2 Pos;
                internal float Radius;
                internal int Island;
                internal float Trim;
            }

            internal static void Reset()
            {
                _trails.Clear();
                _seen.Clear();
                _linkedCount = 0;
                _file = null;
                _pf = null;
                _island = null;
                _ready = false;
                _locationCount = 0;
                Terrain.Clear();
            }

            // ------------------------------------------------------------ first time per world

            internal static void Prepare(int count)
            {
                Reset();
                var watch = Stopwatch.StartNew();
                _file = FilePath();
                ReadLists();
                Terrain.SetSettlements(SettlementCircles());
                bool loaded = Load();
                if (loaded)
                {
                    Plugin.Log.LogInfo("Paths: loaded " + _trails.Count + " paths from " + _file);
                    _ready = true;
                    Terrain.Index(_trails);
                    if (LinkNewLocations.Value) LinkNew(count);
                }
                else
                {
                    PlanFresh();
                    Save();
                    _ready = true;
                    Terrain.Index(_trails);
                    Plugin.Log.LogInfo("Paths: planned " + _trails.Count + " paths joining " + _linkedCount +
                        " locations in " + watch.ElapsedMilliseconds + " ms. Saved to " + _file);
                }
                _locationCount = count;
                _pf = null;   // free the height cache
            }

            private static void PlanFresh()
            {
                ReadLists();
                BuildIslands();
                List<Loc> all = AllLocations();
                foreach (Loc l in all) _seen.Add(KeyOf(l));

                // The most important locations on each island, up to MaxLocationsPerIsland.
                var byIsland = new Dictionary<int, List<Loc>>();
                foreach (Loc l in all)
                {
                    if (l.Priority <= 0 || l.Island < 0) continue;
                    List<Loc> list;
                    if (!byIsland.TryGetValue(l.Island, out list)) byIsland[l.Island] = list = new List<Loc>();
                    list.Add(l);
                }
                var chosen = new List<Loc>();
                foreach (List<Loc> list in byIsland.Values)
                {
                    if (list.Count < 2) continue;
                    list.Sort(ByPriority);
                    int take = Math.Min(list.Count, MaxLocationsPerIsland.Value);
                    for (int i = 0; i < take; i++) chosen.Add(list[i]);
                }
                chosen.Sort(ByPriority);
                Connect(chosen, new List<Anchor>());
                SidePaths(all);
                BranchPaths(all);
            }

            // ------------------------------------------------------------ new and modded locations

            // Links every location the plan hasn't seen yet (that qualifies) to the path network.
            // Returns how many paths were added.
            internal static int LinkNew(int count)
            {
                _locationCount = count;
                ReadLists();
                List<Loc> fresh = new List<Loc>();
                List<Loc> others = new List<Loc>();
                bool needIslands = true;
                foreach (ZoneSystem.LocationInstance li in ZoneSystem.instance.m_locationInstances.Values)
                {
                    int key = KeyOf(li);
                    if (_seen.Contains(key)) continue;
                    if (needIslands) { BuildIslands(); needIslands = false; }
                    _seen.Add(key);
                    Loc l = ToLoc(li);
                    if (l.Priority > 0 && l.Island >= 0) fresh.Add(l);
                    else others.Add(l);
                }
                if (needIslands) return 0;   // nothing new

                int before = _trails.Count;
                Terrain.SetSettlements(SettlementCircles());
                if (fresh.Count > 0)
                {
                    // Every path point we already have is somewhere a new location can join.
                    var anchors = new List<Anchor>();
                    foreach (Trail r in _trails)
                        foreach (Vector2 p in r.Points)
                            anchors.Add(new Anchor { Pos = p, Radius = 0f, Island = IslandAt(p) });
                    fresh = CapPerIsland(fresh, MaxNewLocationsPerIsland.Value);
                    Connect(fresh, anchors);
                }
                if (others.Count > 0) { SidePaths(others); BranchPaths(others); }
                for (int i = before; i < _trails.Count; i++) Terrain.Add(_trails[i]);
                Save();
                _pf = null;
                int added = _trails.Count - before;
                Plugin.Log.LogInfo("Paths: " + fresh.Count + " new location(s) qualified, " + added + " path(s) added.");
                return added;
            }

            // ------------------------------------------------------------ joining locations

            // Joins the locations to the anchors and to each other, shortest links first, like
            // growing a tree: each round, the waiting location closest to anything already joined
            // gets a path to that spot. When nothing is within MaxPathLength, the most important
            // waiting location starts a new group by itself.
            private static void Connect(List<Loc> waiting, List<Anchor> anchors)
            {
                if (waiting.Count == 0) return;
                EnsurePathfinder();
                float maxLen = MaxPathLength.Value;
                int n = waiting.Count;
                var best = new float[n];
                var target = new Anchor[n];
                var done = new bool[n];
                for (int i = 0; i < n; i++) { best[i] = float.MaxValue; UpdateBest(waiting[i], anchors, 0, ref best[i], ref target[i]); }

                for (int left = n; left > 0; left--)
                {
                    int pick = -1;
                    for (int i = 0; i < n; i++)
                        if (!done[i] && best[i] <= maxLen && (pick < 0 || best[i] < best[pick])) pick = i;

                    int firstNew = anchors.Count;
                    if (pick < 0)
                    {
                        // Nothing in reach: the most important waiting location starts a new group.
                        for (int i = 0; i < n; i++) if (!done[i]) { pick = i; break; }
                        done[pick] = true;
                        Loc seed = waiting[pick];
                        anchors.Add(new Anchor { Pos = seed.Pos, Radius = seed.Radius, Island = seed.Island, Trim = seed.Trim });
                    }
                    else
                    {
                        done[pick] = true;
                        Loc loc = waiting[pick];
                        Trail path = Build(loc, target[pick], Width.Value);
                        if (path != null)
                        {
                            _trails.Add(path);
                            _linkedCount++;
                            MarkCells(path);
                            foreach (Vector2 p in path.Points) anchors.Add(new Anchor { Pos = p, Radius = 0f, Island = loc.Island });
                        }
                        else
                        {
                            Plugin.Log.LogInfo("Paths: no way found from " + loc.Name + " at " + Fmt(loc.Pos));
                        }
                        anchors.Add(new Anchor { Pos = loc.Pos, Radius = loc.Radius, Island = loc.Island, Trim = loc.Trim });
                    }
                    // Only the anchors just added can be closer than before.
                    for (int i = 0; i < n; i++)
                        if (!done[i]) UpdateBest(waiting[i], anchors, firstNew, ref best[i], ref target[i]);
                }
            }

            // The most important of the new locations on each island, at most max per island, so a
            // big location mod (hundreds of places) doesn't cover the world in paths.
            private static List<Loc> CapPerIsland(List<Loc> list, int max)
            {
                list.Sort(ByPriority);
                var count = new Dictionary<int, int>();
                var kept = new List<Loc>();
                foreach (Loc l in list)
                {
                    int c;
                    count.TryGetValue(l.Island, out c);
                    if (c >= max) continue;
                    count[l.Island] = c + 1;
                    kept.Add(l);
                }
                return kept;
            }

            private static void EnsurePathfinder()
            {
                if (_pf != null) return;
                _pf = new Pathfinder(WorldGenerator.instance, ZoneSystem.instance.m_waterLevel);
                foreach (Trail r in _trails) MarkCells(r);
            }

            // Short, narrower side paths from some of the small abandoned places (lone houses, cabins,
            // ruins) to the nearest path or village/farm, if one is within SideRange.
            private static void SidePaths(List<Loc> places)
            {
                int made = JoinToNearest(places, _side, SideChance.Value, SideRange.Value, 0.75f);
                if (made > 0) Plugin.Log.LogInfo("Paths: " + made + " side path(s) to abandoned houses and farms.");
            }

            // Every one of the BranchLocations (mines from OreMines by default) gets a full-width
            // branch to the nearest path or village/farm, if one is within BranchRange. They never take
            // a place in the main network, so they don't crowd out bosses, traders and dungeons.
            private static void BranchPaths(List<Loc> places)
            {
                int made = JoinToNearest(places, _branch, 100, BranchRange.Value, 1f);
                if (made > 0) Plugin.Log.LogInfo("Paths: " + made + " branch path(s) to mines and other BranchLocations.");
            }

            // Joins each of the places that matches globs (chance percent of them, the same ones every
            // time) to the nearest path point or village/farm within range. Returns how many paths it made.
            private static int JoinToNearest(List<Loc> places, List<Regex> globs, int chance, float range, float widthFactor)
            {
                if (globs == null || globs.Count == 0) return 0;
                var anchors = new List<Anchor>();
                foreach (Trail r in _trails)
                    foreach (Vector2 p in r.Points)
                        anchors.Add(new Anchor { Pos = p, Island = IslandAt(p) });
                foreach (Loc l in AllLocations())
                    if (Matches(_settle, l.Name))
                        anchors.Add(new Anchor { Pos = l.Pos, Radius = l.Radius, Island = l.Island, Trim = 0f });
                int made = 0;
                var done = new HashSet<int>();
                // A few rounds, so a place too far from any path can still join a branch made for a
                // nearer place in an earlier round.
                for (int round = 0, before = -1; round < 3 && made != before; round++)
                {
                before = made;
                foreach (Loc l in places)
                {
                    if (l.Island < 0 || !Matches(globs, l.Name)) continue;
                    // The same places every time for a world: pick by the location's own number.
                    if ((KeyOf(l) & 0x7fffffff) % 100 >= chance) continue;
                    if (done.Contains(KeyOf(l))) continue;
                    float best = range;
                    Anchor target = default(Anchor);
                    bool found = false;
                    foreach (Anchor a in anchors)
                    {
                        if (a.Island != l.Island) continue;
                        float d = Vector2.Distance(l.Pos, a.Pos) - a.Radius;
                        if (d < best) { best = d; target = a; found = true; }
                    }
                    if (!found) continue;
                    EnsurePathfinder();
                    done.Add(KeyOf(l));
                    Trail t = Build(l, target, Width.Value * widthFactor);
                    if (t == null) continue;
                    _trails.Add(t);
                    MarkCells(t);
                    foreach (Vector2 p in t.Points) anchors.Add(new Anchor { Pos = p, Island = l.Island });
                    made++;
                }
                }
                return made;
            }

            private static bool Matches(List<Regex> globs, string name)
            {
                if (globs == null) return false;
                foreach (Regex r in globs) if (r.IsMatch(name)) return true;
                return false;
            }

            private static List<Regex> GlobList(string text)
            {
                var list = new List<Regex>();
                foreach (string part in (text ?? "").Split(','))
                {
                    string t = part.Trim();
                    if (t.Length > 0) list.Add(Glob(t));
                }
                return list;
            }

            // Villages and farms, as circles (x, z, radius), for the ground code to leave their shape alone.
            private static List<Vector3> SettlementCircles()
            {
                var list = new List<Vector3>();
                foreach (ZoneSystem.LocationInstance li in ZoneSystem.instance.m_locationInstances.Values)
                {
                    if (li.m_location == null || !Matches(_settle, li.m_location.m_prefabName ?? "")) continue;
                    list.Add(new Vector3(li.m_position.x, li.m_position.z, li.m_location.m_exteriorRadius));
                }
                return list;
            }

            private static void UpdateBest(Loc l, List<Anchor> anchors, int from, ref float best, ref Anchor target)
            {
                for (int j = from; j < anchors.Count; j++)
                {
                    Anchor a = anchors[j];
                    if (a.Island != l.Island) continue;
                    float d = Vector2.Distance(l.Pos, a.Pos) - a.Radius;
                    if (d < best) { best = d; target = a; }
                }
            }

            // Finds the path, smooths its corners and cuts off the parts inside the locations.
            private static Trail Build(Loc from, Anchor to, float width)
            {
                List<Vector2> path = _pf.Find(from.Pos, to.Pos, from.Radius + 8f, to.Radius + 8f, SearchLimit.Value);
                if (path == null || path.Count < 2) return null;
                path[0] = from.Pos;
                path[path.Count - 1] = to.Pos;
                path = Smooth(Smooth(path));
                path = TrimStart(path, from.Pos, from.Trim);
                if (to.Trim > 0f)
                {
                    path.Reverse();
                    path = TrimStart(path, to.Pos, to.Trim);
                    path.Reverse();
                }
                if (path.Count < 2) return null;
                return new Trail { Width = width, Points = path };
            }

            // Cuts every corner of the 8 m grid path in two (Chaikin's method), so the path curves.
            private static List<Vector2> Smooth(List<Vector2> p)
            {
                var o = new List<Vector2>(p.Count * 2) { p[0] };
                for (int i = 0; i < p.Count - 1; i++)
                {
                    o.Add(Vector2.Lerp(p[i], p[i + 1], 0.25f));
                    o.Add(Vector2.Lerp(p[i], p[i + 1], 0.75f));
                }
                o.Add(p[p.Count - 1]);
                return o;
            }

            private static List<Vector2> TrimStart(List<Vector2> p, Vector2 centre, float radius)
            {
                int i = 0;
                while (i < p.Count - 1 && Vector2.Distance(p[i], centre) < radius) i++;
                return i == 0 ? p : p.GetRange(i, p.Count - i);
            }

            private static void MarkCells(Trail r)
            {
                foreach (Vector2 p in r.Points)
                    _pf.TrailCells.Add(Pathfinder.Key(Pathfinder.CellOf(p.x), Pathfinder.CellOf(p.y)));
            }

            // ------------------------------------------------------------ locations

            private static List<Loc> AllLocations()
            {
                var list = new List<Loc>();
                foreach (ZoneSystem.LocationInstance li in ZoneSystem.instance.m_locationInstances.Values)
                    list.Add(ToLoc(li));
                // Same order every time, so the same world always gets the same paths.
                list.Sort((a, b) => a.Pos.x != b.Pos.x ? a.Pos.x.CompareTo(b.Pos.x) : a.Pos.y.CompareTo(b.Pos.y));
                return list;
            }

            private static Loc ToLoc(ZoneSystem.LocationInstance li)
            {
                string name = li.m_location != null ? (li.m_location.m_prefabName ?? li.m_location.m_name) : "";
                float radius = li.m_location != null ? li.m_location.m_exteriorRadius : 0f;
                var pos = new Vector2(li.m_position.x, li.m_position.z);
                bool settlement = Matches(_settle, name);
                return new Loc { Name = name, Pos = pos, Radius = radius, Priority = PriorityOf(name, radius), Island = IslandAt(pos),
                    Trim = settlement ? 0f : radius * 0.85f };
            }

            private static int KeyOf(Loc l) { return Key(l.Name, l.Pos); }

            private static int KeyOf(ZoneSystem.LocationInstance li)
            {
                string name = li.m_location != null ? (li.m_location.m_prefabName ?? li.m_location.m_name) : "";
                return Key(name, new Vector2(li.m_position.x, li.m_position.z));
            }

            private static int Key(string name, Vector2 pos)
            {
                unchecked
                {
                    int h = (name ?? "").GetStableHashCode();
                    h = h * 31 + Mathf.RoundToInt(pos.x);
                    return h * 31 + Mathf.RoundToInt(pos.y);
                }
            }

            private static int ByPriority(Loc a, Loc b)
            {
                if (a.Priority != b.Priority) return b.Priority.CompareTo(a.Priority);
                return a.Pos.sqrMagnitude.CompareTo(b.Pos.sqrMagnitude);   // ties: nearer the world centre first
            }

            private static int PriorityOf(string name, float radius)
            {
                if (name == "StartTemple") return 1000;   // the spawn stones are always the hub
                foreach (Regex r in _exclude) if (r.IsMatch(name)) return 0;
                if (Matches(_branch, name)) return 0;   // joined by BranchPaths instead
                int p;
                if (_extraExact.TryGetValue(name, out p)) return p;
                foreach (var kv in _extraWild) if (kv.Key.IsMatch(name)) return kv.Value;
                if (_exact.TryGetValue(name, out p)) return p;
                foreach (var kv in _wild) if (kv.Key.IsMatch(name)) return kv.Value;
                // Not in any list: a location from another mod or a newer game version.
                if (LinkUnknownLocations.Value && radius >= UnknownLocationMinRadius.Value) return UnknownLocationPriority.Value;
                return 0;
            }

            private static void ReadLists()
            {
                ParsePairs(LocationPriorities.Value, 0, out _exact, out _wild);
                ParsePairs(ExtraLocations.Value, 90, out _extraExact, out _extraWild);
                _exclude = GlobList(ExcludeLocations.Value);
                _settle = GlobList(Settlements.Value);
                _side = GlobList(SideLocations.Value);
                _branch = GlobList(BranchLocations.Value);
                // Our own mines always get a branch. Added here and not to the setting's default, because a changed
                // default doesn't reach config files that already exist.
                _branch.Add(Glob("TGF_*Mine"));
            }

            // "Name=80, Other*=0" -> exact names and * patterns with their priorities.
            private static void ParsePairs(string text, int fallback, out Dictionary<string, int> exact, out List<KeyValuePair<Regex, int>> wild)
            {
                exact = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                wild = new List<KeyValuePair<Regex, int>>();
                foreach (string part in (text ?? "").Split(','))
                {
                    string s = part.Trim();
                    if (s.Length == 0) continue;
                    int value = fallback;
                    int eq = s.IndexOf('=');
                    if (eq >= 0)
                    {
                        int.TryParse(s.Substring(eq + 1).Trim(), out value);
                        s = s.Substring(0, eq).Trim();
                    }
                    if (s.Length == 0) continue;
                    if (s.IndexOf('*') >= 0) wild.Add(new KeyValuePair<Regex, int>(Glob(s), value));
                    else exact[s] = value;
                }
            }

            private static Regex Glob(string pattern)
            {
                return new Regex("^" + Regex.Escape(pattern).Replace("\\*", ".*") + "$", RegexOptions.IgnoreCase);
            }

            // ------------------------------------------------------------ islands

            // Marks each 64 m square of the world as land or water, then numbers each connected
            // piece of land (flood fill). About 100 000 height samples, a fraction of a second.
            private static void BuildIslands()
            {
                if (_island != null) return;
                WorldGenerator gen = WorldGenerator.instance;
                float water = ZoneSystem.instance.m_waterLevel;
                int half = Mathf.CeilToInt(10500f / IslandCell);
                _islandSize = half * 2 + 1;
                int size = _islandSize;
                var land = new bool[size * size];
                for (int z = 0; z < size; z++)
                    for (int x = 0; x < size; x++)
                    {
                        float wx = (x - half) * IslandCell, wz = (z - half) * IslandCell;
                        if (wx * wx + wz * wz > 10500f * 10500f) continue;
                        land[z * size + x] = gen.GetHeight(wx, wz) > water;
                    }
                _island = new int[size * size];
                for (int i = 0; i < _island.Length; i++) _island[i] = -1;
                int next = 0;
                var stack = new Stack<int>();
                for (int i = 0; i < _island.Length; i++)
                {
                    if (!land[i] || _island[i] >= 0) continue;
                    _island[i] = next;
                    stack.Push(i);
                    while (stack.Count > 0)
                    {
                        int c = stack.Pop();
                        int cx = c % size, cz = c / size;
                        for (int dz = -1; dz <= 1; dz++)
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                int nx = cx + dx, nz = cz + dz;
                                if (nx < 0 || nz < 0 || nx >= size || nz >= size) continue;
                                int ni = nz * size + nx;
                                if (land[ni] && _island[ni] < 0) { _island[ni] = next; stack.Push(ni); }
                            }
                    }
                    next++;
                }
            }

            // The island at a map point; for points at the water's edge, the nearest land square
            // within two squares. -1 = open water.
            private static int IslandAt(Vector2 p)
            {
                if (_island == null) return -1;
                int half = (_islandSize - 1) / 2;
                int x = Mathf.RoundToInt(p.x / IslandCell) + half, z = Mathf.RoundToInt(p.y / IslandCell) + half;
                for (int r = 0; r <= 2; r++)
                    for (int dz = -r; dz <= r; dz++)
                        for (int dx = -r; dx <= r; dx++)
                        {
                            int nx = x + dx, nz = z + dz;
                            if (nx < 0 || nz < 0 || nx >= _islandSize || nz >= _islandSize) continue;
                            int id = _island[nz * _islandSize + nx];
                            if (id >= 0) return id;
                        }
                return -1;
            }

            // ------------------------------------------------------------ saving

            // BepInEx\config\TheGodsForgotten\Paths\<world name>_<world id>.paths. Kept beside the
            // config rather than the world so it works the same for local, cloud and server worlds.
            private static string FilePath()
            {
                World w = ZNet.World;
                string name = w != null ? w.m_name : "world";
                long uid = w != null ? w.m_uid : 0;
                foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
                return Path.Combine(Path.Combine(Path.Combine(BepInEx.Paths.ConfigPath, "TheGodsForgotten"), "Paths"),
                    name + "_" + uid + ".paths");
            }

            private static void Save()
            {
                try
                {
                    var pkg = new ZPackage();
                    pkg.Write(FileVersion);
                    pkg.Write(_linkedCount);
                    pkg.Write(_trails.Count);
                    foreach (Trail r in _trails)
                    {
                        pkg.Write(r.Width);
                        pkg.Write(r.Points.Count);
                        foreach (Vector2 p in r.Points) { pkg.Write(p.x); pkg.Write(p.y); }
                    }
                    pkg.Write(_seen.Count);
                    foreach (int k in _seen) pkg.Write(k);
                    Directory.CreateDirectory(Path.GetDirectoryName(_file));
                    File.WriteAllBytes(_file, pkg.GetArray());
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning("Paths: could not save " + _file + ": " + ex.Message);
                }
            }

            private static bool Load()
            {
                if (!File.Exists(_file)) return false;
                try
                {
                    var pkg = new ZPackage(File.ReadAllBytes(_file));
                    if (pkg.ReadInt() != FileVersion) return false;
                    _linkedCount = pkg.ReadInt();
                    int paths = pkg.ReadInt();
                    for (int i = 0; i < paths; i++)
                    {
                        var r = new Trail { Width = pkg.ReadSingle() };
                        int n = pkg.ReadInt();
                        for (int j = 0; j < n; j++) r.Points.Add(new Vector2(pkg.ReadSingle(), pkg.ReadSingle()));
                        _trails.Add(r);
                    }
                    int seen = pkg.ReadInt();
                    for (int i = 0; i < seen; i++) _seen.Add(pkg.ReadInt());
                    return true;
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning("Paths: could not read " + _file + " (" + ex.Message + "), planning again.");
                    _trails.Clear();
                    _seen.Clear();
                    _linkedCount = 0;
                    return false;
                }
            }

            // ------------------------------------------------------------ console helpers

            internal static string Summary()
            {
                float length = 0f;
                foreach (Trail r in _trails)
                    for (int i = 1; i < r.Points.Count; i++) length += Vector2.Distance(r.Points[i - 1], r.Points[i]);
                var sb = new StringBuilder();
                sb.Append("Paths: ").Append(_trails.Count).Append(" paths, ").Append((length / 1000f).ToString("0.0"))
                  .Append(" km, joining ").Append(_linkedCount).Append(" locations. The plan knows ")
                  .Append(_seen.Count).Append(" of ").Append(ZoneSystem.instance.m_locationInstances.Count)
                  .Append(" locations in this world.\nSaved in ").Append(_file);
                return sb.ToString();
            }

            internal static IEnumerable<Vector3> MapPoints(float spacing)
            {
                foreach (Trail r in _trails)
                {
                    float walked = spacing;
                    for (int i = 1; i < r.Points.Count; i++)
                    {
                        walked += Vector2.Distance(r.Points[i - 1], r.Points[i]);
                        if (walked < spacing) continue;
                        walked = 0f;
                        yield return new Vector3(r.Points[i].x, 0f, r.Points[i].y);
                    }
                }
            }

            private static string Fmt(Vector2 p) { return "(" + Mathf.RoundToInt(p.x) + ", " + Mathf.RoundToInt(p.y) + ")"; }
        }
    }
}
