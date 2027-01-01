using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Shared helper: a storage piece of our own on the hammer.
    //
    // It starts as a copy of the game's wood chest ("piece_chest_wood"). That already has everything a chest needs:
    // saving in the world, opening, health, sounds and the workbench rule. The chest's look is removed and one of our
    // models goes in: an asset bundle made in Unity (src/Assets/tgf_*), with its own pictures and collision boxes. If
    // the game can't read that, a simple model (src/Assets/*.obj) takes its place, with wood cut from the chest's own
    // texture. So the piece always exists, and what you built and stored is never lost because of a model.
    internal class ChestPiece
    {
        private const string BasePiece = "piece_chest_wood";

        internal string PrefabName;      // saved in the world, so never change it
        internal string Bundle;          // the asset bundle, which has a model with the name PrefabName in it
        internal Action<Transform> FitModel;         // changes to make to the bundle's model
        internal string Model;           // the simple model: an .obj file, without .obj
        internal string Icon;
        internal string Description;
        internal Vector3 Size;           // for the snap points at the eight corners
        internal Type Script;            // our own part, added to every one that is built
        internal Dictionary<string, float> Woods;    // material name in the model -> how dark its planks are
        internal Dictionary<string, Color> Plains;   // material name in the model -> one plain colour

        internal ConfigEntry<bool> Enabled;
        internal ConfigEntry<string> Name;
        internal ConfigEntry<int> Width;
        internal ConfigEntry<int> Height;
        internal ConfigEntry<string> Recipe;

        private static readonly List<ChestPiece> All = new List<ChestPiece>();
        private GameObject _prefab;
        private bool _failed;

        // True when the model from the bundle is used, false when the simple one is.
        internal bool Detailed { get; private set; }

        // Call once, from the feature's Init, when everything above is filled in.
        internal void Register()
        {
            if (All.Count == 0) Plugin.Harmony.PatchAll(typeof(Patches));
            All.Add(this);
            Enabled.SettingChanged += (s, e) => UpdateHammer();
            Recipe.SettingChanged += (s, e) => UpdateHammer();
        }

        // ---------------------------------------------------------------- making it

        private void Build(ZNetScene scene)
        {
            if (_prefab != null || _failed) return;
            GameObject chest = scene.m_prefabs.Find(p => p != null && p.name == BasePiece);
            if (chest == null)
            {
                Plugin.Log.LogWarning(PrefabName + ": " + BasePiece + " not found, so it can't be made.");
                return;
            }

            // Copies are kept under a switched-off object, so the game doesn't start them as if they were placed.
            var holder = new GameObject("TheGodsForgotten_" + PrefabName);
            holder.SetActive(false);
            UnityEngine.Object.DontDestroyOnLoad(holder);
            try
            {
                GameObject go = UnityEngine.Object.Instantiate(chest, holder.transform, false);
                go.name = PrefabName;
                Material wood = ChestMaterial(go);
                RemoveLook(go);
                GameObject model = LoadModel(go, wood) ?? MakeModel(go, wood);
                AddSnapPoints(go);

                // The chest switched between new, worn and broken looks, and those parts are gone now.
                WearNTear wear = go.GetComponent<WearNTear>();
                wear.m_new = wear.m_worn = wear.m_broken = wear.m_wet = null;
                wear.m_snow = wear.m_snowWorn = wear.m_snowBroken = null;
                // Only the model breaks into pieces. Without this, everything shown on it would fly off too.
                wear.m_fragmentRoots = new[] { model };

                Container container = go.GetComponent<Container>();
                container.m_name = Name.Value;
                container.m_width = Width.Value;
                container.m_height = Height.Value;
                container.m_open = container.m_closed = null;

                Piece piece = go.GetComponent<Piece>();
                piece.m_name = Name.Value;
                piece.m_description = Description;
                piece.m_category = Piece.PieceCategory.Furniture;
                piece.m_isUpgrade = true;   // the arrow in the build menu
                Sprite icon = Util.LoadSprite(Icon);
                if (icon != null) piece.m_icon = icon;

                go.AddComponent(Script);
                _prefab = go;
            }
            catch (Exception ex)
            {
                _failed = true;
                UnityEngine.Object.DestroyImmediate(holder);
                Plugin.Log.LogError(PrefabName + ": making it failed.\n" + ex);
            }
        }

        // The chest has several materials. The plain one uses the shader for built things; the snow layer doesn't work alone.
        private static Material ChestMaterial(GameObject go)
        {
            foreach (MeshRenderer r in go.GetComponentsInChildren<MeshRenderer>(true))
                foreach (Material m in r.sharedMaterials)
                    if (m != null && m.shader != null && m.shader.name == "Custom/Piece") return m;
            throw new Exception("the wood chest's material was not found");
        }

        private static void RemoveLook(GameObject go)
        {
            for (int i = go.transform.childCount - 1; i >= 0; i--)
                UnityEngine.Object.DestroyImmediate(go.transform.GetChild(i).gameObject);
            foreach (Component c in go.GetComponents<Component>())
                if (c is Collider || c is LODGroup || c is Renderer || c is MeshFilter) UnityEngine.Object.DestroyImmediate(c);
        }

        // The model from the asset bundle, or null if it can't be used.
        private GameObject LoadModel(GameObject go, Material wood)
        {
            GameObject model = null;
            AssetBundle bundle = null;
            try
            {
                byte[] data = Util.ReadAsset(Bundle);
                if (data == null) throw new Exception(Bundle + " is missing from the mod");
                bundle = AssetBundle.LoadFromMemory(data);
                if (bundle == null) throw new Exception(Bundle + " can't be read by this version of the game");
                var prefab = bundle.LoadAsset<GameObject>(PrefabName);
                if (prefab == null) throw new Exception(PrefabName + " is not in " + Bundle);

                model = UnityEngine.Object.Instantiate(prefab, go.transform, false);
                model.name = "New";
                model.transform.localPosition = Vector3.zero;
                model.transform.localRotation = Quaternion.identity;
                foreach (Transform t in model.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = go.layer;
                Dress(model, wood);
                if (FitModel != null) FitModel(model.transform);
                Detailed = true;
                return model;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning(PrefabName + ": the detailed model can't be used, so the simple one is.\n" + ex);
                if (model != null) UnityEngine.Object.DestroyImmediate(model);
                return null;
            }
            finally
            {
                // Closes the file, but keeps the meshes and pictures we use.
                if (bundle != null) bundle.Unload(false);
            }
        }

        // The bundle's materials use Unity's standard shader. We put their pictures on copies of the game's own building
        // material, so the piece gets the same light, rain and snow as everything else you build.
        private void Dress(GameObject model, Material wood)
        {
            foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
            {
                Material[] materials = r.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    Material from = materials[i];
                    if (from == null) throw new Exception("part " + r.name + " has no material");
                    Material to = materials[i] = MakeMaterial(wood, PrefabName + "_" + from.name, from.GetTexture("_MainTex"));
                    SetPicture(to, "_BumpMap", from.GetTexture("_BumpMap"));   // the grain and dents
                    Texture metal = from.GetTexture("_MetallicGlossMap");      // how metallic and how shiny each spot is
                    if (metal != null) SetPicture(to, "_MetallicTex", metal);
                    // The game's material has one number for how shiny everything that isn't metal is. Without this, ours
                    // would shine like the chest.
                    if (to.HasProperty("_Glossiness")) to.SetFloat("_Glossiness", from.GetFloat("_Glossiness"));
                    if (to.HasProperty("_BumpScale")) to.SetFloat("_BumpScale", 1f);
                }
                r.sharedMaterials = materials;
            }
        }

        private static void SetPicture(Material m, string slot, Texture picture)
        {
            if (!m.HasProperty(slot)) return;
            m.SetTexture(slot, picture);
            m.SetTextureScale(slot, Vector2.one);
            m.SetTextureOffset(slot, Vector2.zero);
        }

        private GameObject MakeModel(GameObject go, Material wood)
        {
            List<string> names;
            Mesh mesh = ObjMesh.Load(Model, out names);
            if (mesh == null) throw new Exception("the model " + Model + " is missing from the mod");
            mesh.name = PrefabName;

            Color32[] chest = null;
            int width = 0, height = 0;
            try { chest = ReadPixels(wood.GetTexture("_MainTex"), out width, out height); }
            catch (Exception ex) { Plugin.Log.LogWarning(PrefabName + ": reading the chest's wood failed, plain brown is used.\n" + ex); }

            var materials = new Material[names.Count];
            for (int i = 0; i < materials.Length; i++)
            {
                Color plain;
                float shade;
                Texture2D tex;
                if (Plains.TryGetValue(names[i], out plain)) tex = Plain(plain);
                else
                {
                    if (!Woods.TryGetValue(names[i], out shade)) shade = 0.9f;
                    tex = chest != null ? Planks(chest, width, height, shade) : Plain(new Color(0.55f, 0.38f, 0.21f) * shade);
                }
                materials[i] = MakeMaterial(wood, PrefabName + "_" + names[i], tex);
            }

            var model = new GameObject("New");
            model.layer = go.layer;
            model.transform.SetParent(go.transform, false);
            model.AddComponent<MeshFilter>().sharedMesh = mesh;
            model.AddComponent<MeshRenderer>().sharedMaterials = materials;
            var box = model.AddComponent<BoxCollider>();
            box.center = mesh.bounds.center;
            box.size = mesh.bounds.size;
            return model;
        }

        private static Material MakeMaterial(Material wood, string name, Texture tex)
        {
            var m = new Material(wood) { name = "TheGodsForgotten_" + name };
            // The chest's bump and glow pictures would land in the wrong place. The metal slot needs a black picture:
            // left empty, the game draws the whole thing as dark metal.
            foreach (string slot in new[] { "_BumpMap", "_EmissionMap" })
                if (m.HasProperty(slot)) m.SetTexture(slot, null);
            if (m.HasProperty("_MetallicTex")) m.SetTexture("_MetallicTex", Texture2D.blackTexture);
            SetPicture(m, "_MainTex", tex);
            if (m.HasProperty("_Color")) m.SetColor("_Color", Color.white);
            return m;
        }

        // The game's textures can't be read directly, so draw it onto a canvas on the graphics card and read that.
        private static Color32[] ReadPixels(Texture source, out int width, out int height)
        {
            width = source.width;
            height = source.height;
            RenderTexture canvas = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            RenderTexture before = RenderTexture.active;
            var copy = new Texture2D(width, height, TextureFormat.RGBA32, false);
            try
            {
                Graphics.Blit(source, canvas);
                RenderTexture.active = canvas;
                copy.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                return copy.GetPixels32();
            }
            finally
            {
                RenderTexture.active = before;
                RenderTexture.ReleaseTemporary(canvas);
                UnityEngine.Object.Destroy(copy);
            }
        }

        // The band of plain planks in the chest's texture (26% to 51% up), four times above each other and each time
        // shifted sideways, so the repeat doesn't show. "shade" darkens it.
        private static Texture2D Planks(Color32[] chest, int width, int height, float shade)
        {
            int start = Mathf.RoundToInt(0.265f * height), band = Mathf.Max(1, Mathf.RoundToInt(0.245f * height));
            var pixels = new Color32[width * band * 4];
            for (int k = 0; k < 4; k++)
            {
                int shift = k * 37 * width / 128;
                for (int y = 0; y < band; y++)
                    for (int x = 0; x < width; x++)
                    {
                        Color32 c = chest[(start + y) * width + (x + shift) % width];
                        pixels[(k * band + y) * width + x] = new Color32((byte)(c.r * shade), (byte)(c.g * shade), (byte)(c.b * shade), 255);
                    }
            }
            return Finish(new Texture2D(width, band * 4, TextureFormat.RGBA32, true), pixels);
        }

        // One colour with light noise.
        private static Texture2D Plain(Color colour)
        {
            const int size = 32;
            var pixels = new Color32[size * size];
            for (int i = 0; i < pixels.Length; i++)
            {
                float n = 1f + 0.12f * (Mathf.PerlinNoise(i % size * 0.3f, i / size * 0.3f) - 0.5f);
                pixels[i] = new Color(colour.r * n, colour.g * n, colour.b * n, 1f);
            }
            return Finish(new Texture2D(size, size, TextureFormat.RGBA32, true), pixels);
        }

        private static Texture2D Finish(Texture2D tex, Color32[] pixels)
        {
            tex.name = "TheGodsForgotten_ChestPiece";
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.SetPixels32(pixels);
            tex.Apply(true);
            return tex;
        }

        // The eight corners, so pieces line up with floors, walls and each other.
        private void AddSnapPoints(GameObject go)
        {
            foreach (float x in new[] { -Size.x / 2f, Size.x / 2f })
                foreach (float y in new[] { 0f, Size.y })
                    foreach (float z in new[] { -Size.z / 2f, Size.z / 2f })
                    {
                        var snap = new GameObject("_snappoint");
                        snap.tag = "snappoint";
                        snap.transform.SetParent(go.transform, false);
                        snap.transform.localPosition = new Vector3(x, y, z);
                        snap.SetActive(false);
                    }
        }

        // ---------------------------------------------------------------- adding it to the hammer

        // Runs whenever the game's lists are (re)made, and when the switch or the recipe changes.
        private void UpdateHammer()
        {
            ObjectDB db = ObjectDB.instance;
            if (_prefab == null || db == null || db.m_items == null || db.m_items.Count == 0) return;
            // Also when the feature is off: taking a piece down gives back what is in this list.
            Piece piece = _prefab.GetComponent<Piece>();
            piece.m_resources = ParseRecipe(db);
            piece.m_enabled = Enabled.Value;

            GameObject hammer = db.GetItemPrefab("Hammer");
            ItemDrop drop = hammer != null ? hammer.GetComponent<ItemDrop>() : null;
            PieceTable table = drop != null ? drop.m_itemData.m_shared.m_buildPieces : null;
            if (table == null) return;
            if (!Enabled.Value) table.m_pieces.Remove(_prefab);
            else if (!table.m_pieces.Contains(_prefab)) table.m_pieces.Add(_prefab);
        }

        private static void UpdateAll()
        {
            foreach (ChestPiece p in All) p.UpdateHammer();
        }

        private Piece.Requirement[] ParseRecipe(ObjectDB db)
        {
            var list = new List<Piece.Requirement>();
            foreach (string part in (Recipe.Value ?? "").Split(','))
            {
                if (part.Trim().Length == 0) continue;
                string[] kv = part.Split(':');
                int amount = 0;
                GameObject item = kv.Length == 2 && int.TryParse(kv[1].Trim(), out amount) ? db.GetItemPrefab(kv[0].Trim()) : null;
                ItemDrop drop = item != null ? item.GetComponent<ItemDrop>() : null;
                if (drop == null || amount <= 0)
                {
                    Plugin.Log.LogWarning(PrefabName + ": '" + part.Trim() + "' in the recipe is not an item and amount, left out.");
                    continue;
                }
                list.Add(new Piece.Requirement { m_resItem = drop, m_amount = amount, m_recover = true });
            }
            return list.ToArray();
        }

        [HarmonyPatch]
        private static class Patches
        {
            private static readonly System.Reflection.MethodInfo UpdateKnownRecipes =
                AccessTools.Method(typeof(Player), "UpdateKnownRecipesList");

            // Before the game indexes its objects by name, so ours are indexed with them. Also when the feature is off:
            // the game deletes saved objects it doesn't know, and that would delete what you built and what is in it.
            [HarmonyPatch(typeof(ZNetScene), "Awake")]
            [HarmonyPrefix]
            private static void SceneStart(ZNetScene __instance)
            {
                foreach (ChestPiece p in All)
                {
                    p.Build(__instance);
                    if (p._prefab != null && !__instance.m_prefabs.Contains(p._prefab)) __instance.m_prefabs.Add(p._prefab);
                }
            }

            [HarmonyPatch(typeof(ZNetScene), "Awake")]
            [HarmonyPostfix]
            private static void SceneReady() { UpdateAll(); }

            [HarmonyPatch(typeof(ObjectDB), "Awake")]
            [HarmonyPostfix]
            private static void ItemsReady() { UpdateAll(); }

            [HarmonyPatch(typeof(ObjectDB), nameof(ObjectDB.CopyOtherDB))]
            [HarmonyPostfix]
            private static void ItemsCopied() { UpdateAll(); }

            // The game only looks for newly unlocked pieces when you pick something up, so look once on arrival.
            [HarmonyPatch(typeof(Player), "OnSpawned")]
            [HarmonyPostfix]
            private static void Spawned(Player __instance)
            {
                if (__instance != Player.m_localPlayer) return;
                UpdateAll();
                UpdateKnownRecipes.Invoke(__instance, null);
            }
        }
    }
}
