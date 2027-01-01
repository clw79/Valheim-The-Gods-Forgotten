using System;
using System.Collections.Generic;
using UnityEngine;

namespace TheGodsForgotten
{
    // Shared station upgrades, part 3: the models.
    //
    // The finished ones are the bundles src/Assets/tgf_upgrade*, loaded by StationModel. The simple ones
    // (src/Assets/upgrade_*.obj) are used when DetailedModels is off or a finished one can't be loaded. Each part of a
    // simple model names a material, and the list below says which picture it gets, in which colour, and whether it glows.
    internal static partial class StationUpgrades
    {
        private class Paint
        {
            public string Picture;     // a repeating picture from the two tables, or null for a plain colour
            public Color Colour;
            public float Glow;
        }

        private static readonly Dictionary<string, Paint> Paints = new Dictionary<string, Paint>
        {
            { "wood", P("Reforge_wood2.jpg", 1f, 1f, 1f) },
            { "dark", P("Reforge_wood.jpg", 1f, 1f, 1f) },
            { "iron", P("Reforge_iron.jpg", 1f, 1f, 1f) },
            { "edge", P("Reforge_edge.jpg", 1f, 1f, 1f) },
            { "silver", P("Reforge_silver.jpg", 1f, 1f, 1f) },
            { "stone", P("Imbue_stone.jpg", 1f, 1f, 1f) },
            { "bronze", P("Reforge_silver.jpg", 0.85f, 0.55f, 0.28f) },
            { "brass", P("Reforge_silver.jpg", 0.95f, 0.75f, 0.36f) },
            { "blackmetal", P("Reforge_edge.jpg", 0.5f, 0.62f, 0.55f) },
            { "marble", P("Imbue_stone.jpg", 0.48f, 0.5f, 0.6f) },
            { "basalt", P("Imbue_stone.jpg", 0.58f, 0.52f, 0.5f) },
            { "leather", P(null, 0.37f, 0.22f, 0.13f) },
            { "glass", P(null, 0.55f, 0.78f, 0.86f) },
            { "water", P(null, 0.16f, 0.34f, 0.42f) },
            { "ember", P(null, 1f, 0.42f, 0.13f, 1.2f) },
            { "glow", P(null, 0.47f, 0.86f, 1f, 1.8f) },
        };

        private static readonly Dictionary<string, Material> Materials = new Dictionary<string, Material>();   // shared by all six

        private static Paint P(string picture, float r, float g, float b, float glow = 0f)
        {
            return new Paint { Picture = picture, Colour = new Color(r, g, b), Glow = glow };
        }

        private static GameObject MakeLook(SharedUpgrade u, GameObject go, Material baseMaterial)
        {
            if (DetailedModels.Value)
            {
                try
                {
                    Color glow = u.Id == "HeatStation" ? new Color(1f, 0.42f, 0.13f) : new Color(0.47f, 0.86f, 1f);
                    return StationModel.Load("tgf_upgrade" + u.Id.ToLowerInvariant(), u.Prefab, go, baseMaterial, glow).Model;
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning("StationUpgrades: the detailed model of the " + u.Name + " can't be used, so the simple one is.\n" + ex);
                }
            }
            return MakeModel(u, go.transform, baseMaterial);
        }

        private static GameObject MakeModel(SharedUpgrade u, Transform parent, Material baseMaterial)
        {
            List<string> names;
            Mesh mesh = ObjMesh.Load("upgrade_" + u.Id.ToLowerInvariant(), out names);
            if (mesh == null) throw new Exception("the model of the " + u.Name + " is missing from the mod");
            mesh.name = u.Prefab;

            var model = new GameObject("New");
            model.layer = LayerMask.NameToLayer("piece");   // solid, and the hammer can aim at it
            model.transform.SetParent(parent, false);
            model.AddComponent<MeshFilter>().sharedMesh = mesh;
            var materials = new Material[names.Count];
            for (int i = 0; i < materials.Length; i++) materials[i] = MaterialFor(names[i], baseMaterial);
            model.AddComponent<MeshRenderer>().sharedMaterials = materials;
            foreach (Bounds b in u.Boxes) ReforgingStation.AddBox(model, b.center, b.size);
            return model;
        }

        private static Material MaterialFor(string name, Material baseMaterial)
        {
            Material m;
            if (Materials.TryGetValue(name, out m)) return m;
            Paint paint = Paints[name];
            m = new Material(baseMaterial) { name = "TheGodsForgotten_Upgrade_" + name };
            // Our models have their own picture placement, so the workbench's bump and shine pictures would land wrong.
            foreach (string slot in new[] { "_BumpMap", "_MetallicTex", "_MetallicGlossMap" })
                if (m.HasProperty(slot)) m.SetTexture(slot, slot == "_BumpMap" ? null : Texture2D.blackTexture);
            m.SetTexture("_MainTex", paint.Picture != null ? Surface(paint.Picture) : Texture2D.whiteTexture);
            m.SetTextureScale("_MainTex", Vector2.one);
            m.SetTextureOffset("_MainTex", Vector2.zero);
            if (m.HasProperty("_Color")) m.SetColor("_Color", paint.Colour);
            if (paint.Glow > 0f && m.HasProperty("_EmissionColor"))
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", paint.Colour * paint.Glow);
            }
            Materials[name] = m;
            return m;
        }

        // A repeating picture, with smaller copies for the distance (mipmaps) so it doesn't flicker.
        private static Texture2D Surface(string file)
        {
            byte[] data = Util.ReadAsset(file);
            var tex = new Texture2D(2, 2, TextureFormat.RGB24, true);
            if (data == null || !ImageConversion.LoadImage(tex, data)) throw new Exception("picture " + file + " is missing from the mod");
            tex.name = "TheGodsForgotten_" + file;
            tex.wrapMode = TextureWrapMode.Repeat;
            return tex;
        }
    }
}
