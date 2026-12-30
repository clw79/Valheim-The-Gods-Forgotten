using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Brick kiln and wood rack, part 2: making the two pieces and putting them on the hammer.
    //
    // The kiln starts as a copy of the game's charcoal kiln ("charcoal_kiln") and the rack as a copy of its wood chest
    // ("piece_chest_wood"). Those already do everything: saving in the world, health, sounds, burning wood, opening. We
    // take the look off and put our own model in.
    //
    // The models are asset bundles made in Unity (the same version as the game's), one object in each:
    //   LOD0, LOD1, LOD2     the model in three levels of detail: the further away, the simpler the one that is drawn
    //                        (the rack has them in an object called Visual)
    //   Collision_ArtOnly    shapes to walk into, from the model maker. We make our own simple ones instead. (Rack: Colliders)
    //   WoodInput and such   empty objects that mark places on the kiln
    //   NativeWoodFillAnchors   on the rack: 32 empty objects, one for each piece of wood
    internal static partial class CharcoalKiln
    {
        // Saved in the world, so never change these.
        internal const string KilnPrefab = "TGF_piece_charcoal_kiln", RackPrefab = "TGF_piece_wood_rack";
        private const int PieceLayer = 10;   // the game's "piece" layer: solid, and the hammer can aim at it
        private const int AimLayer = 16;     // its "piece_nonsolid" layer: you can aim at it, and walk through it

        private class Built
        {
            internal string Name, Base;
            internal Action<GameObject, bool> Finish;
            internal Func<ConfigEntry<bool>> EnabledEntry;
            internal Func<ConfigEntry<string>> RecipeEntry;
            internal GameObject Prefab;

            internal ConfigEntry<bool> Enabled { get { return EnabledEntry(); } }
            internal ConfigEntry<string> Recipe { get { return RecipeEntry(); } }
        }

        private static readonly Built[] Pieces =
        {
            new Built { Name = KilnPrefab, Base = "charcoal_kiln", Finish = FinishKiln, EnabledEntry = () => KilnEnabled, RecipeEntry = () => KilnRecipe },
            new Built { Name = RackPrefab, Base = "piece_chest_wood", Finish = FinishRack, EnabledEntry = () => RackEnabled, RecipeEntry = () => RackRecipe },
        };

        private static int _woodPile = 50;   // how much wood fits in one slot
        private static GameObject _wood;     // the game's wood item

        // ---------------------------------------------------------------- making them

        private static void Build(Built piece, ZNetScene scene)
        {
            if (piece.Prefab != null) return;
            GameObject from = scene.m_prefabs.Find(p => p != null && p.name == piece.Base);
            if (from == null)
            {
                Plugin.Log.LogWarning("CharcoalKiln: " + piece.Base + " not found, so " + piece.Name + " can't be made.");
                return;
            }
            // If our model can't go in, make it again with the game's own look. The piece must always exist: the game deletes
            // saved objects it doesn't know, with what is in them.
            if (!TryBuild(piece, from, true)) TryBuild(piece, from, false);
        }

        private static bool TryBuild(Built piece, GameObject from, bool withModel)
        {
            // Copies are kept under a switched-off object, so the game doesn't start them as if they were placed.
            var holder = new GameObject("TheGodsForgotten_" + piece.Name);
            holder.SetActive(false);
            UnityEngine.Object.DontDestroyOnLoad(holder);
            try
            {
                GameObject go = UnityEngine.Object.Instantiate(from, holder.transform, false);
                go.name = piece.Name;
                piece.Finish(go, withModel);
                piece.Prefab = go;
                return true;
            }
            catch (Exception ex)
            {
                UnityEngine.Object.DestroyImmediate(holder);
                Plugin.Log.LogError("CharcoalKiln: making " + piece.Name + (withModel ? " with its own model" : "") + " failed.\n" + ex);
                return false;
            }
        }

        private static void FinishKiln(GameObject go, bool withModel)
        {
            Smelter smelter = go.GetComponent<Smelter>();
            SetUpPiece(go, KilnName.Value, "Burns wood into coal. Load it through the hatch in its side, or let a wood rack feed it.", "CharcoalKiln_icon.png");
            smelter.m_name = KilnName.Value;

            if (!withModel) return;
            GameObject model = LoadModel(go, "tgf_kiln", "TGF_Kiln", StoneShine.Value, new[] { 0.30f, 0.12f, 0.045f });

            // The game's own parts that stay: the fire, light, sound and smoke while it burns ("_enabled"), the spot you
            // aim at to add wood, the spot where coal comes out, the zone that keeps monsters from spawning, and the
            // rubble it falls apart into.
            Transform fire = smelter.m_enabledObject.transform, add = smelter.m_addOreSwitch.transform, output = smelter.m_outputPoint;
            Transform rubble = go.transform.Find("NewCharcoalKiln_destruction");
            var keep = new HashSet<Transform> { model.transform, fire, add, output, rubble, go.transform.Find("PlayerBase") };
            RemoveLook(go, keep);

            // Our kiln is smaller than the game's (2.4 m wide instead of about 4), so those parts move in.
            Vector3 hatch = Place(model, "WoodInput"), mouth = Place(model, "CharcoalOutput"), hearth = Place(model, "FireFX"), top = Place(model, "SmokeFX");
            add.localPosition = hatch;
            foreach (Component c in new Component[] { add.GetComponent<MeshRenderer>(), add.GetComponent<MeshFilter>() })
                if (c != null) UnityEngine.Object.DestroyImmediate(c);   // the game's hatch
            output.localPosition = mouth + new Vector3(0f, 0.15f, 0.1f);
            smelter.m_smokeSpawner.transform.localPosition = top + Vector3.up * 0.45f;
            // The light sits inside the hearth, as in the game's own kiln. Outside, or level with the wall, it shines along the
            // stones and lights up all their edges.
            Move(fire, "Point light", hearth + new Vector3(0f, 0.2f, 0.2f), 1f);
            foreach (Light light in fire.GetComponentsInChildren<Light>(true))
            {
                light.intensity *= FireLight.Value;
                light.range *= 0.65f;   // our kiln is about that much smaller
            }
            Move(fire, "flames", hearth + new Vector3(0f, -0.1f, 0.15f), 0.55f);
            Move(fire, "flare", hearth + new Vector3(0f, 0.15f, 0.9f), 0.7f);
            Move(fire, "smoke (1)", top + Vector3.down * 0.3f, 0.8f);
            if (rubble != null) rubble.localScale *= 0.75f;

            // Round shapes to walk into and aim at. The hatch's spot sticks out of them, so nothing is in its way.
            Transform solid = Child(go.transform, "Colliders");
            AddRound(solid, 1.19f, 0f, 0.19f);
            AddRound(solid, 1.05f, 0.19f, 2.03f);
            AddRound(solid, 0.94f, 2.03f, 2.5f);
            AddRound(solid, 0.76f, 2.5f, 3.02f);
            SetUpWear(go, model);
        }

        private static void FinishRack(GameObject go, bool withModel)
        {
            SetUpPiece(go, RackName.Value, "Holds wood and feeds it to the closest charcoal kiln. Picks up wood thrown in front of it.", "WoodRack_icon.png");
            Container container = go.GetComponent<Container>();
            container.m_name = RackName.Value;
            int width, height;
            SizeFor(MaxWood.Value, _woodPile, out width, out height);
            container.m_width = width;
            container.m_height = height;
            go.AddComponent<WoodRackBox>();

            if (!withModel) return;
            GameObject model = LoadModel(go, "tgf_wood_rack", "TGF_WoodRack", 0.12f, new[] { 0.30f, 0.12f, 0.04f });
            AddWood(model);
            container.m_open = container.m_closed = null;
            RemoveLook(go, new HashSet<Transform> { model.transform });
            foreach (List<GameObject> log in WoodRackBox.FindLogs(model))
            {
                if (log.Count == 0) Plugin.Log.LogWarning("CharcoalKiln: the wood rack's model misses a log.");
                foreach (GameObject level in log) level.SetActive(false);   // empty until there is wood in it
            }

            // Boxes to walk into and aim at. They all belong to the rack, so aiming at any of them opens it.
            Transform solid = Child(go.transform, "Colliders");
            foreach (float x in new[] { -1.05f, 1.05f })
            {
                AddBox(solid, new Vector3(x, 1.101f, -0.48f), new Vector3(0.27f, 2.202f, 0.27f));
                AddBox(solid, new Vector3(x, 0.916f, 0.48f), new Vector3(0.27f, 1.832f, 0.27f));
            }
            AddBox(solid, new Vector3(0f, 0.302f, 0f), new Vector3(2.1f, 0.13f, 1.04f));      // the shelves
            AddBox(solid, new Vector3(0f, 1.062f, 0f), new Vector3(2.1f, 0.13f, 1.04f));
            AddBox(solid, new Vector3(0f, 0.732f, -0.49f), new Vector3(2.1f, 0.14f, 0.14f));  // the beams at the back
            AddBox(solid, new Vector3(0f, 1.462f, -0.49f), new Vector3(2.1f, 0.14f, 0.14f));
            Transform roof = Child(solid, "Roof");
            roof.localPosition = new Vector3(0f, 2.152f, 0f);
            roof.localRotation = Quaternion.Euler(21.07f, 0f, 0f);   // it slopes down to the front
            AddBox(roof, Vector3.zero, new Vector3(2.66f, 0.09f, 1.68f));
            // The back is open. This box fills the space above the shelves, so you can also open the rack by aiming at the wood.
            Transform aim = Child(solid, "Aim");
            aim.gameObject.layer = AimLayer;
            AddBox(aim, new Vector3(0f, 0.98f, 0f), new Vector3(1.9f, 1.3f, 0.95f));
            aim.GetComponent<BoxCollider>().isTrigger = true;
            SetUpWear(go, model);
            // When it breaks, the frame and the wood you see fall apart. One level of detail is enough for that.
            go.GetComponent<WearNTear>().m_fragmentRoots =
                new[] { Part(model, "Visual/LOD0").gameObject, Part(model, WoodPlaces).gameObject };
        }

        // ---------------------------------------------------------------- the wood on the rack

        private const string WoodPlaces = "NativeWoodFillAnchors";
        private const float WoodWidth = 0.235f, WoodHeight = 0.235f, WoodLength = 0.94f;   // the most room there is for one piece

        // Puts the look of the game's wood item in every place for it. Only the look: the mesh and the material are the game's
        // own, so this takes no extra graphics memory, and nothing on the rack can be picked up or falls.
        private static void AddWood(GameObject model)
        {
            MeshFilter from = null;
            if (_wood != null)
                foreach (MeshFilter f in _wood.GetComponentsInChildren<MeshFilter>(true))
                    if (from == null && f.sharedMesh != null && f.GetComponent<MeshRenderer>() != null) from = f;
            if (from == null) throw new Exception("the look of the game's wood was not found");

            Bounds box = from.sharedMesh.bounds;
            Vector3 scale;
            float height;
            int along = FitWood(box.size, out scale, out height);
            Quaternion lie = along == 0 ? Quaternion.Euler(0f, 90f, 0f) : along == 1 ? Quaternion.Euler(90f, 0f, 0f) : Quaternion.identity;

            var renderers = new List<Renderer>();
            for (int i = 0; i < WoodRackBox.Logs; i++)
            {
                Transform place = Part(model, WoodPlaces + "/" + WoodRackBox.LogName(i));
                // The game's wood is flatter than the room left for it, so the top layer goes down until it lies on the bottom one.
                if (WoodRackBox.IsTopLayer(i))
                {
                    Vector3 p = place.localPosition;
                    p.y = Part(model, WoodPlaces + "/" + WoodRackBox.LogName(i - 8)).localPosition.y + height;
                    place.localPosition = p;
                }
                // They are all the same piece, so turn some of them end to end or upside down.
                Quaternion turn = Quaternion.Euler(0f, i % 2 * 180f, i % 3 == 0 ? 180f : 0f) * lie;
                Transform wood = Child(place, "Wood");
                wood.localRotation = turn;
                wood.localScale = scale;
                wood.localPosition = Vector3.up * (height / 2f) - turn * Vector3.Scale(box.center, scale);
                wood.gameObject.AddComponent<MeshFilter>().sharedMesh = from.sharedMesh;
                var r = wood.gameObject.AddComponent<MeshRenderer>();
                r.sharedMaterials = from.GetComponent<MeshRenderer>().sharedMaterials;
                renderers.Add(r);
            }

            // The same wood is shown in every level of detail.
            LODGroup group = model.GetComponent<LODGroup>();
            LOD[] levels = group.GetLODs();
            for (int i = 0; i < levels.Length; i++)
            {
                var all = new List<Renderer>(levels[i].renderers);
                all.AddRange(renderers);
                levels[i].renderers = all.ToArray();
            }
            group.SetLODs(levels);
        }

        // How to scale a mesh of this size so it fits in its place with its longest side along the shelf's depth. Returns
        // which side is the longest (0 = x, 1 = y, 2 = z). The other two keep their shape. Height is how high it is then.
        internal static int FitWood(Vector3 size, out Vector3 scale, out float height)
        {
            int along = size.x >= size.y && size.x >= size.z ? 0 : size.y >= size.z ? 1 : 2;
            float up = along == 1 ? size.z : size.y, across = along == 0 ? size.z : size.x;
            float thick = Mathf.Min(WoodWidth / Mathf.Max(across, 0.001f), WoodHeight / Mathf.Max(up, 0.001f));
            scale = new Vector3(thick, thick, thick);
            scale[along] = WoodLength / Mathf.Max(size[along], 0.001f);
            height = up * thick;
            return along;
        }

        // How many slots hold this much wood: one row up to 8 piles, and above that as many rows of at
        // most 8 as it takes, all the same length. 500 wood is 10 piles: 2 rows of 5.
        internal static void SizeFor(int wood, int pile, out int width, out int height)
        {
            int slots = Mathf.Max(1, (wood + pile - 1) / pile);
            height = (slots + 7) / 8;
            width = (slots + height - 1) / height;
        }

        private static void SetUpPiece(GameObject go, string name, string description, string iconFile)
        {
            Piece piece = go.GetComponent<Piece>();
            piece.m_name = name;
            piece.m_description = description;
            Sprite icon = Util.LoadSprite(iconFile);
            if (icon != null) piece.m_icon = icon;
        }

        // The game swaps between a new, worn and broken look as a piece takes damage. We have one look for all three.
        private static void SetUpWear(GameObject go, GameObject model)
        {
            WearNTear wear = go.GetComponent<WearNTear>();
            wear.m_new = wear.m_worn = wear.m_broken = model;
            wear.m_wet = null;
            wear.m_snow = wear.m_snowWorn = wear.m_snowBroken = null;
        }

        private static void RemoveLook(GameObject go, HashSet<Transform> keep)
        {
            for (int i = go.transform.childCount - 1; i >= 0; i--)
            {
                Transform child = go.transform.GetChild(i);
                if (!keep.Contains(child)) UnityEngine.Object.DestroyImmediate(child.gameObject);
            }
            foreach (Component c in go.GetComponents<Component>())
                if (c is Collider || c is LODGroup || c is Renderer || c is MeshFilter) UnityEngine.Object.DestroyImmediate(c);
        }

        // ---------------------------------------------------------------- the models

        // Puts the model from an asset bundle in the piece, as a part called "New".
        private static GameObject LoadModel(GameObject go, string file, string name, float shine, float[] switchAt)
        {
            Material material = GameMaterial(go);
            byte[] data = Util.ReadAsset(file);
            if (data == null) throw new Exception(file + " is missing from the mod");
            AssetBundle bundle = AssetBundle.LoadFromMemory(data);
            if (bundle == null) throw new Exception(file + " can't be read by this version of the game");
            try
            {
                var prefab = bundle.LoadAsset<GameObject>(name);
                if (prefab == null) throw new Exception(name + " is not in " + file);
                GameObject model = UnityEngine.Object.Instantiate(prefab, go.transform, false);
                model.name = "New";
                model.transform.localPosition = Vector3.zero;
                model.transform.localRotation = Quaternion.identity;

                foreach (string part in new[] { "Collision_ArtOnly", "Colliders" })
                {
                    Transform shapes = model.transform.Find(part);
                    if (shapes != null) UnityEngine.Object.DestroyImmediate(shapes.gameObject);
                }
                Dress(model, material, shine);
                foreach (Transform t in model.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = PieceLayer;

                // When to switch to a simpler model, as a part of the screen's height. Below the last one it isn't drawn:
                // that is about as far away as the game does it for its own kiln.
                LODGroup group = model.GetComponent<LODGroup>();
                LOD[] levels = group.GetLODs();
                for (int i = 0; i < levels.Length && i < switchAt.Length; i++) levels[i].screenRelativeTransitionHeight = switchAt[i];
                group.SetLODs(levels);
                return model;
            }
            finally
            {
                // Closes the file, but keeps the meshes and pictures we use.
                bundle.Unload(false);
            }
        }

        // The game's own material for built things, so ours get the same light, rain and snow. Taken from the normal look:
        // the layer of snow has a material too, but that one doesn't work alone.
        private static Material GameMaterial(GameObject go)
        {
            foreach (MeshRenderer r in go.GetComponent<WearNTear>().m_new.GetComponentsInChildren<MeshRenderer>(true))
                foreach (Material m in r.sharedMaterials)
                    if (m != null && m.shader != null && m.shader.name == "Custom/Piece") return m;
            throw new Exception("the game's piece material was not found");
        }

        // The bundle's material uses Unity's standard shader. Put its pictures on a copy of the game's material instead.
        private static void Dress(GameObject model, Material game, float shine)
        {
            var made = new Dictionary<Material, Material>();
            foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
            {
                Material from = r.sharedMaterial, to;
                if (from == null) throw new Exception("part " + r.name + " has no material");
                if (!made.TryGetValue(from, out to))
                {
                    to = new Material(game) { name = "TheGodsForgotten_" + from.name };
                    SetPicture(to, "_MainTex", from.GetTexture("_MainTex"));
                    SetPicture(to, "_BumpMap", from.GetTexture("_BumpMap"));
                    SetPicture(to, "_MetallicTex", from.GetTexture("_MetallicGlossMap"));   // how metallic each spot is
                    SetPicture(to, "_EmissionMap", Texture2D.blackTexture);                 // nothing on it glows
                    // The game's material has one number for how shiny everything on it is that isn't metal. It doesn't read
                    // that from a picture, so without this ours would shine like the piece the material came from.
                    if (to.HasProperty("_Glossiness")) to.SetFloat("_Glossiness", shine);
                    if (to.HasProperty("_BumpScale")) to.SetFloat("_BumpScale", 1f);
                    if (to.HasProperty("_Color")) to.SetColor("_Color", Color.white);
                    made[from] = to;
                }
                r.sharedMaterial = to;
            }
        }

        private static void SetPicture(Material m, string slot, Texture picture)
        {
            if (!m.HasProperty(slot)) return;
            m.SetTexture(slot, picture);
            m.SetTextureScale(slot, Vector2.one);
            m.SetTextureOffset(slot, Vector2.zero);
        }

        // ---------------------------------------------------------------- small helpers

        private static Vector3 Place(GameObject model, string name)
        {
            return Part(model, name).localPosition;
        }

        private static Transform Part(GameObject model, string name)
        {
            Transform t = model.transform.Find(name);
            if (t == null) throw new Exception("the model has no part called " + name);
            return t;
        }

        private static void Move(Transform parent, string name, Vector3 to, float scale)
        {
            Transform t = parent.Find(name);
            if (t == null) return;   // a game update renamed it: not worth failing for
            t.localPosition = to;
            t.localScale *= scale;
        }

        private static Transform Child(Transform parent, string name)
        {
            var go = new GameObject(name) { layer = PieceLayer };
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        private static void AddBox(Transform parent, Vector3 center, Vector3 size)
        {
            var box = parent.gameObject.AddComponent<BoxCollider>();
            box.center = center;
            box.size = size;
        }

        // Unity has no round collider with a flat top, so this makes one with 16 sides.
        private static void AddRound(Transform parent, float radius, float bottom, float top)
        {
            var mesh = new Mesh { name = "TheGodsForgotten_Round" };
            Vector3[] points;
            int[] triangles;
            RoundShape(radius, bottom, top, out points, out triangles);
            mesh.vertices = points;
            mesh.triangles = triangles;
            mesh.RecalculateBounds();
            var solid = parent.gameObject.AddComponent<MeshCollider>();
            solid.convex = true;
            solid.sharedMesh = mesh;
        }

        internal static void RoundShape(float radius, float bottom, float top, out Vector3[] points, out int[] triangles)
        {
            const int sides = 16;
            points = new Vector3[sides * 2];
            var list = new List<int>();
            for (int i = 0; i < sides; i++)
            {
                double angle = Math.PI * 2 * i / sides;
                float x = radius * (float)Math.Cos(angle), z = radius * (float)Math.Sin(angle);
                points[i] = new Vector3(x, bottom, z);
                points[i + sides] = new Vector3(x, top, z);
                int next = (i + 1) % sides;
                list.AddRange(new[] { i, i + sides, next, next, i + sides, next + sides });
                if (i > 1) list.AddRange(new[] { 0, i - 1, i, sides, sides + i, sides + i - 1 });
            }
            triangles = list.ToArray();
        }

        // ---------------------------------------------------------------- adding them to the hammer

        // Runs whenever the game's lists are (re)made, and when the switch or the recipe changes.
        private static void UpdateHammer(Built built)
        {
            ObjectDB db = ObjectDB.instance;
            if (built.Prefab == null || db == null || db.m_items == null || db.m_items.Count == 0) return;
            // Also when it is off: taking a piece down gives back what is in this list.
            Piece piece = built.Prefab.GetComponent<Piece>();
            piece.m_resources = ParseRecipe(db, built);
            piece.m_enabled = built.Enabled.Value;

            GameObject hammer = db.GetItemPrefab("Hammer");
            ItemDrop drop = hammer != null ? hammer.GetComponent<ItemDrop>() : null;
            PieceTable table = drop != null ? drop.m_itemData.m_shared.m_buildPieces : null;
            if (table == null) return;
            if (!built.Enabled.Value) table.m_pieces.Remove(built.Prefab);
            else if (!table.m_pieces.Contains(built.Prefab)) table.m_pieces.Add(built.Prefab);
        }

        private static void UpdateHammer()
        {
            foreach (Built p in Pieces) UpdateHammer(p);
        }

        private static Piece.Requirement[] ParseRecipe(ObjectDB db, Built built)
        {
            var list = new List<Piece.Requirement>();
            foreach (string part in (built.Recipe.Value ?? "").Split(','))
            {
                if (part.Trim().Length == 0) continue;
                string[] kv = part.Split(':');
                int amount = 0;
                GameObject item = kv.Length == 2 && int.TryParse(kv[1].Trim(), out amount) ? db.GetItemPrefab(kv[0].Trim()) : null;
                ItemDrop drop = item != null ? item.GetComponent<ItemDrop>() : null;
                if (drop == null || amount <= 0)
                {
                    Plugin.Log.LogWarning(built.Name + ": '" + part.Trim() + "' in the recipe is not an item and amount, left out.");
                    continue;
                }
                list.Add(new Piece.Requirement { m_resItem = drop, m_amount = amount, m_recover = true });
            }
            return list.ToArray();
        }

        [HarmonyPatch]
        private static class PiecePatches
        {
            private static readonly System.Reflection.MethodInfo UpdateKnownRecipes =
                AccessTools.Method(typeof(Player), "UpdateKnownRecipesList");

            // Before the game indexes its objects by name, so ours are indexed with them. Also when the feature is off:
            // the game deletes saved objects it doesn't know, and that would delete what you built and what is in it.
            [HarmonyPatch(typeof(ZNetScene), "Awake")]
            [HarmonyPrefix]
            private static void SceneStart(ZNetScene __instance)
            {
                GameObject wood = __instance.m_prefabs.Find(p => p != null && p.name == "Wood");
                _wood = wood;
                ItemDrop drop = wood != null ? wood.GetComponent<ItemDrop>() : null;
                if (drop != null) _woodPile = Mathf.Max(1, drop.m_itemData.m_shared.m_maxStackSize);
                foreach (Built p in Pieces)
                {
                    Build(p, __instance);
                    if (p.Prefab != null && !__instance.m_prefabs.Contains(p.Prefab)) __instance.m_prefabs.Add(p.Prefab);
                }
            }

            [HarmonyPatch(typeof(ZNetScene), "Awake")]
            [HarmonyPostfix]
            private static void SceneReady() { UpdateHammer(); }

            [HarmonyPatch(typeof(ObjectDB), "Awake")]
            [HarmonyPostfix]
            private static void ItemsReady() { UpdateHammer(); }

            [HarmonyPatch(typeof(ObjectDB), nameof(ObjectDB.CopyOtherDB))]
            [HarmonyPostfix]
            private static void ItemsCopied() { UpdateHammer(); }

            // The game only looks for newly unlocked pieces when you pick something up, so look once on arrival.
            [HarmonyPatch(typeof(Player), "OnSpawned")]
            [HarmonyPostfix]
            private static void Spawned(Player __instance)
            {
                if (__instance != Player.m_localPlayer) return;
                UpdateHammer();
                UpdateKnownRecipes.Invoke(__instance, null);
            }
        }
    }
}
