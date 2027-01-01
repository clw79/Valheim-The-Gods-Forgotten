using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Coal Bin, part 3: the thing you build.
    //
    // It starts as a copy of the game's wood chest ("piece_chest_wood"). That already has everything a chest needs:
    // saving in the world, opening, health, sounds and the workbench rule. The chest's look is removed and our own
    // model (src/Assets/coalbin.obj) goes in. The wood is cut from the chest's own texture, so it matches the game.
    internal static partial class CoalBin
    {
        private const string PrefabName = "TGF_piece_coal_bin";
        private const string BasePiece = "piece_chest_wood";

        // Where the coal lies, measured from the middle of the bin at ground level.
        internal static readonly Vector3 HeapMin = new Vector3(-0.86f, 0.075f, -0.40f);
        internal static readonly Vector3 HeapMax = new Vector3(0.86f, 0.84f, 0.40f);

        private static GameObject _prefab;
        private static bool _failed;

        // ---------------------------------------------------------------- making it

        private static void BuildPrefab(ZNetScene scene)
        {
            if (_prefab != null || _failed) return;
            GameObject chest = scene.m_prefabs.Find(p => p != null && p.name == BasePiece);
            if (chest == null)
            {
                Plugin.Log.LogWarning("CoalBin: " + BasePiece + " not found, so the bin can't be made.");
                return;
            }

            // Copies are kept under a switched-off object, so the game doesn't start them as if they were placed.
            var holder = new GameObject("TheGodsForgotten_CoalBin");
            holder.SetActive(false);
            UnityEngine.Object.DontDestroyOnLoad(holder);
            try
            {
                GameObject go = UnityEngine.Object.Instantiate(chest, holder.transform, false);
                go.name = PrefabName;
                Material wood = ChestMaterial(go);
                RemoveLook(go);
                GameObject model = MakeModel(go, wood);
                AddSnapPoints(go);

                // The chest switched between new, worn and broken looks, and those parts are gone now.
                WearNTear wear = go.GetComponent<WearNTear>();
                wear.m_new = wear.m_worn = wear.m_broken = wear.m_wet = null;
                wear.m_snow = wear.m_snowWorn = wear.m_snowBroken = null;
                // Only the bin breaks into pieces. Without this, every lump of coal in it would fly off too.
                wear.m_fragmentRoots = new[] { model };

                Container container = go.GetComponent<Container>();
                container.m_name = BinName.Value;
                container.m_width = Width.Value;
                container.m_height = Height.Value;
                container.m_open = container.m_closed = null;

                Piece piece = go.GetComponent<Piece>();
                piece.m_name = BinName.Value;
                piece.m_description = "An open bin for coal. Catches the coal kilns nearby make and feeds smelters nearby.";
                piece.m_category = Piece.PieceCategory.Furniture;
                piece.m_isUpgrade = true;   // the arrow in the build menu
                Sprite icon = Util.LoadSprite("CoalBin_icon.png");
                if (icon != null) piece.m_icon = icon;

                go.AddComponent<CoalBinBox>();
                _prefab = go;
            }
            catch (Exception ex)
            {
                _failed = true;
                UnityEngine.Object.DestroyImmediate(holder);
                Plugin.Log.LogError("CoalBin: making the bin failed.\n" + ex);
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

        private static GameObject MakeModel(GameObject go, Material wood)
        {
            List<string> names;
            Mesh mesh = ObjMesh.Load("coalbin", out names);
            if (mesh == null) throw new Exception("the bin model is missing from the mod");
            mesh.name = "TGF_CoalBin";

            Color32[] chest = null;
            int width = 0, height = 0;
            try { chest = ReadPixels(wood.GetTexture("_MainTex"), out width, out height); }
            catch (Exception ex) { Warn("reading the chest's wood (plain brown is used)", ex); }

            var materials = new Material[names.Count];
            for (int i = 0; i < materials.Length; i++)
            {
                Texture2D tex;
                if (names[i] == "iron") tex = Plain(new Color(0.18f, 0.19f, 0.21f));
                else
                {
                    float shade = names[i] == "post" ? 0.72f : names[i] == "floor" ? 0.55f : 0.9f;
                    tex = chest != null ? Planks(chest, width, height, shade) : Plain(new Color(0.55f, 0.38f, 0.21f) * shade);
                }
                materials[i] = MakeMaterial(wood, names[i], tex);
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

        private static Material MakeMaterial(Material wood, string name, Texture2D tex)
        {
            var m = new Material(wood) { name = "TheGodsForgotten_CoalBin_" + name };
            // The chest's bump and glow pictures would land in the wrong place. The metal slot needs a black picture:
            // left empty, the game draws the whole thing as dark metal.
            foreach (string slot in new[] { "_BumpMap", "_EmissionMap" })
                if (m.HasProperty(slot)) m.SetTexture(slot, null);
            if (m.HasProperty("_MetallicTex")) m.SetTexture("_MetallicTex", Texture2D.blackTexture);
            m.SetTexture("_MainTex", tex);
            m.SetTextureScale("_MainTex", Vector2.one);
            m.SetTextureOffset("_MainTex", Vector2.zero);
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
            tex.name = "TheGodsForgotten_CoalBin";
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.SetPixels32(pixels);
            tex.Apply(true);
            return tex;
        }

        // The eight corners, so bins line up with floors, walls and each other.
        private static void AddSnapPoints(GameObject go)
        {
            foreach (float x in new[] { -1f, 1f })
                foreach (float y in new[] { 0f, 0.908f })
                    foreach (float z in new[] { -0.5f, 0.5f })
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
        private static void UpdateHammer()
        {
            ObjectDB db = ObjectDB.instance;
            if (_prefab == null || db == null || db.m_items == null || db.m_items.Count == 0) return;
            // Also when the feature is off: taking a bin down gives back what is in this list.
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

        private static Piece.Requirement[] ParseRecipe(ObjectDB db)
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
                    Plugin.Log.LogWarning("CoalBin: '" + part.Trim() + "' in CoalBinRecipe is not an item and amount, left out.");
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

            // Before the game indexes its objects by name, so ours is indexed with them. Also when the feature is off:
            // the game deletes saved objects it doesn't know, and that would delete your bins and the coal in them.
            [HarmonyPatch(typeof(ZNetScene), "Awake")]
            [HarmonyPrefix]
            private static void SceneStart(ZNetScene __instance)
            {
                BuildPrefab(__instance);
                if (_prefab != null && !__instance.m_prefabs.Contains(_prefab)) __instance.m_prefabs.Add(_prefab);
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
                if (__instance != Player.m_localPlayer || !Enabled.Value) return;
                UpdateHammer();
                UpdateKnownRecipes.Invoke(__instance, null);
            }
        }
    }
}
