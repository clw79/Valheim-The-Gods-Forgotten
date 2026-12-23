using System;
using System.Collections.Generic;
using SoftReferenceableAssets;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TheGodsForgotten
{
    // STAND-IN LOOK: the test mine is made of plain stone blocks, put together here in code. The finished copper mine
    // replaces this file's blocks. Worlds save only the name TGF_CopperMine and the spot, so mines that are already
    // in a world get the new look by themselves.
    //
    // Sizes are in metres. The entrance faces +z. Inside, you start at -z and walk towards +z.
    internal static partial class AncientMines
    {
        private const float OutsideRadius = 10f;
        private const float InsideRadius = 26f;
        private const float InsideHeight = 5000f;   // where the game keeps the inside of its dungeons

        private static GameObject _copper;

        private static GameObject CopperPrefab(ZoneSystem zones)
        {
            if (_copper != null) return _copper;

            Location crypt = BorrowCrypt(zones);

            // The original is kept under a switched-off object, so the game doesn't start it as if it was placed.
            var holder = new GameObject("TheGodsForgotten_Mines");
            holder.SetActive(false);
            Object.DontDestroyOnLoad(holder);
            try
            {
                var root = new GameObject(CopperName);
                root.transform.SetParent(holder.transform, false);

                var look = new Look();
                MineGate way_in = BuildEntrance(root.transform, look, GateLayer(crypt));
                MineGate way_out = BuildInside(root.transform, look, GateLayer(crypt));
                way_in.m_other = way_out;
                way_out.m_other = way_in;
                AddGround(root.transform);

                // Location is the game's own script for a place in the world.
                Location place = root.AddComponent<Location>();
                place.m_exteriorRadius = OutsideRadius;
                place.m_noBuild = true;
                place.m_noBuildRadiusOverride = OutsideRadius;
                place.m_clearArea = true;
                place.m_discoverLabel = CopperTitle;
                place.m_biome = Heightmap.Biome.BlackForest;
                place.m_hasInterior = true;
                place.m_interiorRadius = InsideRadius;
                place.m_interiorPrefab = crypt.m_interiorPrefab;             // the box that switches the weather to "inside"
                place.m_interiorEnvironment = crypt.m_interiorEnvironment;   // the Burial Chambers' darkness and sound
                _copper = root;
                return root;
            }
            catch
            {
                Object.Destroy(holder);
                throw;
            }
        }

        // The Burial Chambers lend us their "inside" weather. Found once and kept loaded, since our mine points at it.
        private static Location BorrowCrypt(ZoneSystem zones)
        {
            foreach (ZoneSystem.ZoneLocation l in zones.m_locations)
            {
                if (!l.m_prefab.IsValid) continue;
                string name = l.m_prefab.name;
                if (name != "Crypt2" && name != "Crypt3" && name != "Crypt4") continue;
                if (l.m_prefab.Load() == LoadResult.Succeeded)
                {
                    GameObject asset = l.m_prefab.Asset;
                    Location place = asset != null ? asset.GetComponent<Location>() : null;
                    if (place != null && place.m_hasInterior && place.m_interiorPrefab != null) return place;
                }
                l.m_prefab.Release();
            }
            throw new Exception("the game's Burial Chambers were not found, and the mine borrows their inside weather");
        }

        // The physics layer the game uses for its own dungeon doors.
        private static int GateLayer(Location crypt)
        {
            Teleport door = crypt.GetComponentInChildren<Teleport>(true);
            return door != null ? door.gameObject.layer : LayerMask.NameToLayer("piece_nonsolid");
        }

        // ---------------------------------------------------------------- the entrance

        private static MineGate BuildEntrance(Transform root, Look look, int gateLayer)
        {
            Transform hut = Child(root, "Entrance", Vector3.zero);
            var stone = new Blocks();
            // The walls go 3 m into the ground, so no gap shows where the land dips.
            stone.Box(-3.2f, -3f, -3.4f, 3.2f, 0.1f, 4f);       // floor and doorstep
            stone.Box(-3f, 0.1f, -3f, -1.25f, 3.5f, 1f);        // left wall
            stone.Box(1.25f, 0.1f, -3f, 3f, 3.5f, 1f);          // right wall
            stone.Box(-1.25f, 0.1f, -3f, 1.25f, 3.5f, -2f);     // back wall
            stone.Box(-1.25f, 2.9f, -2f, 1.25f, 3.5f, 1f);      // over the door
            stone.Box(-3.5f, 3.5f, -3.4f, 3.5f, 4.2f, 1.5f);    // roof
            stone.Box(-2.6f, 4.2f, -2.8f, 2.6f, 4.8f, 0.8f);
            stone.Box(-1.6f, 4.8f, -2.2f, 1.6f, 5.3f, 0.2f);
            stone.Box(-4f, -3f, 1.6f, -3.2f, 3f, 2.4f);         // a standing stone on each side
            stone.Box(3.2f, -3f, 1.6f, 4f, 3f, 2.4f);
            stone.Build(hut, "Stone", look.Stone, true);

            var dark = new Blocks();
            dark.Box(-1.25f, 0.1f, -2f, 1.25f, 2.9f, -1.9f);    // blackness at the back of the open doorway
            dark.Build(hut, "Dark", look.Dark, false);

            MineGate gate = Gate(root, "Gate_Outside", new Vector3(0f, 0.1f, -1.5f), gateLayer);
            gate.m_sealed = true;
            gate.m_standOff = 3.5f;   // out on the doorstep, clear of the slab
            gate.m_useText = "Enter the mine";
            gate.m_enterText = CopperTitle;

            // The seal: a slab in the doorway, with rune-blue marks. The gate hides it once the boss is beaten.
            Transform slab = Child(gate.transform, "Slab", new Vector3(0f, 0f, 1.5f));
            var door = new Blocks();
            door.Box(-1.25f, 0f, -0.2f, 1.25f, 2.8f, 0.2f);
            door.Build(slab, "Stone", look.Stone, true);
            var runes = new Blocks();
            runes.Box(-0.04f, 0.5f, 0.2f, 0.04f, 2.3f, 0.23f);
            runes.Box(-0.5f, 1.9f, 0.2f, 0.5f, 1.98f, 0.23f);
            runes.Box(-0.7f, 1.36f, 0.2f, 0.7f, 1.44f, 0.23f);
            runes.Box(-0.5f, 0.82f, 0.2f, 0.5f, 0.9f, 0.23f);
            runes.Build(slab, "Runes", look.Rune, false);
            Lamp(slab, new Vector3(0f, 1.5f, 1f), RuneBlue, 5f, 1.2f);
            gate.m_slab = slab.gameObject;
            return gate;
        }

        // Levels the land under the entrance and wears it to dirt, with the game's own ground tool.
        private static void AddGround(Transform root)
        {
            TerrainModifier ground = Child(root, "Ground", Vector3.zero).gameObject.AddComponent<TerrainModifier>();
            ground.m_level = true;
            ground.m_square = false;
            ground.m_levelRadius = 5.5f;
            ground.m_smooth = true;
            ground.m_smoothRadius = OutsideRadius;
            ground.m_smoothPower = 3f;
            ground.m_paintCleared = true;
            ground.m_paintType = TerrainModifier.PaintType.Dirt;
            ground.m_paintRadius = 5f;
        }

        // ---------------------------------------------------------------- the inside

        private static MineGate BuildInside(Transform root, Look look, int gateLayer)
        {
            Transform inside = Child(root, "Inside", new Vector3(0f, InsideHeight, 0f));
            var stone = new Blocks();
            var wood = new Blocks();

            // Room(z from, z to, half width, height, wall at the start, wall at the end). Where two rooms meet, only
            // the wider one gets the wall, with a tunnel-sized opening in it.
            Room(stone, -23f, -9f, 1.75f, 3.2f, Wall.Solid, Wall.None);   // entry tunnel
            Room(stone, -8f, 8f, 8f, 6f, Wall.Opening, Wall.Opening);     // main hall
            Room(stone, 9f, 12f, 1.75f, 3.2f, Wall.None, Wall.None);      // short passage
            Room(stone, 13f, 23f, 6f, 5f, Wall.Opening, Wall.Solid);      // deep chamber

            foreach (float z in new[] { -20f, -16f, -12f, 10.5f }) Support(wood, z, 1.75f, 3.2f);
            foreach (float x in new[] { -4f, 4f })
                foreach (float z in new[] { -4f, 4f }) wood.Box(x - 0.25f, 0f, z - 0.25f, x + 0.25f, 6f, z + 0.25f);

            stone.Build(inside, "Stone", look.Stone, true);
            wood.Build(inside, "Wood", look.Wood, true);

            var lamps = new Blocks();
            foreach (Vector3 p in new[]
            {
                new Vector3(1.45f, 2.2f, -18f), new Vector3(-1.45f, 2.2f, -11f),
                new Vector3(-7.6f, 2.8f, -4f), new Vector3(7.6f, 2.8f, -4f), new Vector3(-7.6f, 2.8f, 4f), new Vector3(7.6f, 2.8f, 4f),
                new Vector3(-5.6f, 2.8f, 18f), new Vector3(5.6f, 2.8f, 18f)
            })
            {
                lamps.Box(p.x - 0.12f, p.y - 0.18f, p.z - 0.12f, p.x + 0.12f, p.y + 0.18f, p.z + 0.12f);
                Lamp(inside, p + new Vector3(-Mathf.Sign(p.x) * 0.5f, 0f, 0f), new Color(1f, 0.67f, 0.35f), 11f, 1.3f);
            }
            lamps.Build(inside, "Lanterns", look.Lantern, false);

            // The way out: a bright doorway in the wall behind you.
            var day = new Blocks();
            day.Box(-1.1f, 0f, -23f, 1.1f, 2.7f, -22.95f);
            day.Build(inside, "Daylight", look.Daylight, false);
            Lamp(inside, new Vector3(0f, 1.8f, -22f), new Color(0.8f, 0.92f, 1f), 7f, 1.2f);

            MineGate gate = Gate(inside, "Gate_Inside", new Vector3(0f, 0.05f, -22.8f), gateLayer);
            gate.m_standOff = 2f;
            gate.m_useText = "Leave the mine";
            return gate;
        }

        private enum Wall { None, Solid, Opening }

        private static void Room(Blocks b, float z0, float z1, float half, float height, Wall start, Wall end)
        {
            const float t = 1f;   // how thick the stone is
            float a = start == Wall.None ? z0 : z0 - t, c = end == Wall.None ? z1 : z1 + t;
            b.Box(-half - t, -t, a, half + t, 0f, c);                 // floor
            b.Box(-half - t, height, a, half + t, height + t, c);     // ceiling
            b.Box(-half - t, 0f, a, -half, height, c);                // sides
            b.Box(half, 0f, a, half + t, height, c);
            EndWall(b, start, z0 - t, z0, half, height);
            EndWall(b, end, z1, z1 + t, half, height);
        }

        private static void EndWall(Blocks b, Wall kind, float z0, float z1, float half, float height)
        {
            if (kind == Wall.Solid) b.Box(-half, 0f, z0, half, height, z1);
            if (kind != Wall.Opening) return;
            b.Box(-half, 0f, z0, -1.75f, height, z1);
            b.Box(1.75f, 0f, z0, half, height, z1);
            b.Box(-1.75f, 3.2f, z0, 1.75f, height, z1);
        }

        // Two posts and a beam, like old mine timbers.
        private static void Support(Blocks b, float z, float half, float height)
        {
            b.Box(-half, 0f, z - 0.15f, -half + 0.3f, height - 0.3f, z + 0.15f);
            b.Box(half - 0.3f, 0f, z - 0.15f, half, height - 0.3f, z + 0.15f);
            b.Box(-half, height - 0.3f, z - 0.18f, half, height, z + 0.18f);
        }

        // ---------------------------------------------------------------- small helpers

        private static Transform Child(Transform parent, string name, Vector3 pos)
        {
            Transform t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = pos;
            return t;
        }

        // A doorway you can walk into. The gate looks along +z, the way you face when you come out of it.
        private static MineGate Gate(Transform parent, string name, Vector3 pos, int layer)
        {
            GameObject go = Child(parent, name, pos).gameObject;
            go.layer = layer;
            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.center = new Vector3(0f, 1.4f, 0f);
            box.size = new Vector3(2.2f, 2.8f, 0.6f);
            return go.AddComponent<MineGate>();
        }

        private static void Lamp(Transform parent, Vector3 pos, Color colour, float range, float strength)
        {
            Light light = Child(parent, "Light", pos).gameObject.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = colour;
            light.range = range;
            light.intensity = strength;
            light.shadows = LightShadows.None;
        }

        private static readonly Color RuneBlue = new Color(0.47f, 0.86f, 1f);

        // Collects boxes and turns them into one mesh, which is much cheaper to draw than one object per box.
        private sealed class Blocks
        {
            private readonly List<Vector3> _pos = new List<Vector3>();
            private readonly List<Vector3> _normal = new List<Vector3>();
            private readonly List<Vector2> _uv = new List<Vector2>();
            private readonly List<int> _tri = new List<int>();
            private readonly List<Bounds> _boxes = new List<Bounds>();

            internal void Box(float x0, float y0, float z0, float x1, float y1, float z1)
            {
                var b = new Bounds();
                b.SetMinMax(new Vector3(x0, y0, z0), new Vector3(x1, y1, z1));
                _boxes.Add(b);
                Face(b, Vector3.right, Vector3.up, Vector3.forward);
                Face(b, Vector3.left, Vector3.up, Vector3.back);
                Face(b, Vector3.up, Vector3.forward, Vector3.right);
                Face(b, Vector3.down, Vector3.forward, Vector3.left);
                Face(b, Vector3.forward, Vector3.up, Vector3.left);
                Face(b, Vector3.back, Vector3.up, Vector3.right);
            }

            // One side of a box. "right" is to the right when you look at the side from outside the box.
            private void Face(Bounds b, Vector3 normal, Vector3 up, Vector3 right)
            {
                Vector3 e = b.extents;
                Vector3 mid = b.center + Vector3.Scale(normal, e), u = Vector3.Scale(up, e), r = Vector3.Scale(right, e);
                int first = _pos.Count;
                foreach (Vector3 p in new[] { mid - r - u, mid - r + u, mid + r + u, mid + r - u })
                {
                    _pos.Add(p);
                    _normal.Add(normal);
                    _uv.Add(new Vector2(Vector3.Dot(p, right), Vector3.Dot(p, up)) / 3f);   // the picture repeats every 3 m
                }
                _tri.AddRange(new[] { first, first + 1, first + 2, first, first + 2, first + 3 });
            }

            internal void Build(Transform parent, string name, Material material, bool solid)
            {
                GameObject go = Child(parent, name, Vector3.zero).gameObject;
                go.layer = LayerMask.NameToLayer("static_solid");   // like the game's own rocks and ruins: creatures and the camera respect it
                var mesh = new Mesh { name = CopperName + "_" + name };
                mesh.SetVertices(_pos);
                mesh.SetNormals(_normal);
                mesh.SetUVs(0, _uv);
                var white = new Color[_pos.Count];
                for (int i = 0; i < white.Length; i++) white[i] = Color.white;   // the game's shader reads these
                mesh.colors = white;
                mesh.SetTriangles(_tri, 0);
                mesh.RecalculateBounds();
                mesh.RecalculateTangents();
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                go.AddComponent<MeshRenderer>().sharedMaterial = material;
                if (!solid) return;
                foreach (Bounds b in _boxes)
                {
                    var box = go.AddComponent<BoxCollider>();
                    box.center = b.center;
                    box.size = b.size;
                }
            }
        }

        // The materials, made from the game's own material for built things so light and fog look right.
        private sealed class Look
        {
            internal readonly Material Stone, Wood, Dark, Rune, Lantern, Daylight;

            internal Look()
            {
                Material game = GameMaterial();
                Stone = Make(game, "Stone", Surface("Stone", new Color(0.27f, 0.27f, 0.28f), new Color(0.52f, 0.51f, 0.49f), 6, 6, 11), Color.white, 0f);
                Wood = Make(game, "Wood", Surface("Wood", new Color(0.20f, 0.13f, 0.08f), new Color(0.42f, 0.29f, 0.18f), 24, 2, 23), Color.white, 0f);
                Dark = Make(game, "Dark", Texture2D.whiteTexture, new Color(0.01f, 0.01f, 0.015f), 0f);
                Rune = Make(game, "Rune", Texture2D.whiteTexture, RuneBlue, 1.8f);
                Lantern = Make(game, "Lantern", Texture2D.whiteTexture, new Color(1f, 0.67f, 0.28f), 1.8f);
                Daylight = Make(game, "Daylight", Texture2D.whiteTexture, new Color(0.75f, 0.9f, 1f), 1.2f);
            }

            private static Material GameMaterial()
            {
                GameObject wall = ZNetScene.instance != null ? ZNetScene.instance.m_prefabs.Find(p => p != null && p.name == "stone_wall_2x1") : null;
                if (wall != null)
                    foreach (MeshRenderer r in wall.GetComponentsInChildren<MeshRenderer>(true))
                        foreach (Material m in r.sharedMaterials)
                            if (m != null && m.shader != null && m.shader.name == "Custom/Piece") return m;
                Shader shader = Shader.Find("Custom/Piece");
                if (shader == null) throw new Exception("the game's piece material was not found");
                return new Material(shader);
            }

            private static Material Make(Material game, string name, Texture2D picture, Color colour, float glow)
            {
                var m = new Material(game) { name = "TheGodsForgotten_Mine_" + name };
                // Our blocks have their own picture placement, so the game wall's bump and shine pictures would land wrong.
                if (m.HasProperty("_BumpMap")) m.SetTexture("_BumpMap", null);
                foreach (string slot in new[] { "_MetallicTex", "_MetallicGlossMap" })
                    if (m.HasProperty(slot)) m.SetTexture(slot, Texture2D.blackTexture);
                if (m.HasProperty("_MainTex"))
                {
                    m.SetTexture("_MainTex", picture);
                    m.SetTextureScale("_MainTex", Vector2.one);
                    m.SetTextureOffset("_MainTex", Vector2.zero);
                }
                if (m.HasProperty("_Color")) m.SetColor("_Color", colour);
                if (glow > 0f && m.HasProperty("_EmissionColor"))
                {
                    m.EnableKeyword("_EMISSION");
                    m.SetColor("_EmissionColor", colour * glow);
                }
                return m;
            }

            // A small repeating picture of rough stone or wood grain, made from smoothed random dots at four sizes.
            private static Texture2D Surface(string name, Color dark, Color light, int cellsX, int cellsY, int seed)
            {
                const int size = 128;
                var shade = new float[size * size];
                float weight = 0.5f;
                for (int octave = 0; octave < 4; octave++, cellsX *= 2, cellsY *= 2, weight *= 0.5f)
                {
                    int nx = Mathf.Min(cellsX, size), ny = Mathf.Min(cellsY, size);
                    var random = new System.Random(seed + octave);
                    var dots = new float[nx * ny];
                    for (int i = 0; i < dots.Length; i++) dots[i] = (float)random.NextDouble();
                    for (int y = 0; y < size; y++)
                    {
                        float fy = (float)y * ny / size;
                        int y0 = (int)fy, y1 = (y0 + 1) % ny;
                        float ty = Mathf.SmoothStep(0f, 1f, fy - y0);
                        for (int x = 0; x < size; x++)
                        {
                            float fx = (float)x * nx / size;
                            int x0 = (int)fx, x1 = (x0 + 1) % nx;
                            float tx = Mathf.SmoothStep(0f, 1f, fx - x0);
                            shade[y * size + x] += weight * Mathf.Lerp(Mathf.Lerp(dots[y0 * nx + x0], dots[y0 * nx + x1], tx),
                                Mathf.Lerp(dots[y1 * nx + x0], dots[y1 * nx + x1], tx), ty);
                        }
                    }
                }
                var pixels = new Color[size * size];
                for (int i = 0; i < pixels.Length; i++) pixels[i] = Color.Lerp(dark, light, Mathf.InverseLerp(0.2f, 0.75f, shade[i]));
                var tex = new Texture2D(size, size, TextureFormat.RGB24, true) { name = "TheGodsForgotten_Mine_" + name, wrapMode = TextureWrapMode.Repeat };
                tex.SetPixels(pixels);
                tex.Apply(true);
                return tex;
            }
        }
    }
}
