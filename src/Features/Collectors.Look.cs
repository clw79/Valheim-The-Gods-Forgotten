using System;
using System.Collections.Generic;
using UnityEngine;

namespace TheGodsForgotten
{
    // Collectors, part 4: the models (src/Assets/collector_*.obj).
    //
    // These are simple STAND-INS until the finished models are ready. They use pictures the mod already has, and all four
    // machines share the same few materials, so they cost next to nothing in graphics memory.
    internal static partial class Collectors
    {
        private static readonly Dictionary<string, Material> Materials = new Dictionary<string, Material>();

        // The game's own material for built things, so the machines get the same light, rain and snow.
        private static Material PieceMaterial(GameObject go)
        {
            foreach (MeshRenderer r in go.GetComponentsInChildren<MeshRenderer>(true))
                foreach (Material m in r.sharedMaterials)
                    if (m != null && m.shader != null && m.shader.name == "Custom/Piece") return m;
            throw new Exception("the wood chest's material was not found");
        }

        private static GameObject MakeModel(Kind k, CollectorBox box, Material baseMaterial)
        {
            GameObject model = Part("New", "collector_" + k.Id.ToLowerInvariant(), box.transform, baseMaterial, null);
            foreach (Bounds b in k.Boxes)
            {
                var solid = model.AddComponent<BoxCollider>();
                solid.center = b.center;
                solid.size = b.size;
            }

            Material stuff = Colored(k.Id, k.Colour, k.From == Source.TarPit ? 0f : 0.7f, baseMaterial);
            // The channel to the source: 1 m long, and CollectorBox turns and stretches it. The drip runs along it.
            GameObject channel = Part("Channel", "collector_channel", box.transform, baseMaterial, null);
            channel.transform.localPosition = k.Intake;
            channel.SetActive(false);
            GameObject drip = Part("Drip", "collector_cube", channel.transform, baseMaterial, stuff);
            drip.transform.localPosition = new Vector3(0f, 0.012f, 0.5f);
            drip.transform.localScale = new Vector3(0.05f, 0.02f, 1f);
            // The strip that shows how full it is.
            GameObject gauge = Part("Gauge", "collector_cube", box.transform, baseMaterial, stuff);
            gauge.transform.localPosition = k.Gauge;
            gauge.transform.localScale = k.GaugeSize;
            gauge.SetActive(false);

            box.Channel = channel;
            box.Drip = drip;
            box.Gauge = gauge;
            return model;
        }

        // One model. "only" is used for all of it; without it each part gets the material it names.
        private static GameObject Part(string name, string file, Transform parent, Material baseMaterial, Material only)
        {
            List<string> names;
            Mesh mesh = ObjMesh.Load(file, out names);
            if (mesh == null) throw new Exception("the model " + file + " is missing from the mod");
            var go = new GameObject(name);
            go.layer = LayerMask.NameToLayer("piece");   // solid, and the hammer can aim at it
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var materials = new Material[names.Count];
            for (int i = 0; i < materials.Length; i++) materials[i] = only != null ? only : Surface(names[i], baseMaterial);
            go.AddComponent<MeshRenderer>().sharedMaterials = materials;
            return go;
        }

        // "wood2" uses Reforge_wood2.jpg and so on. "glow" is the mod's rune blue.
        private static Material Surface(string name, Material baseMaterial)
        {
            if (name == "glow") return Colored(name, new Color(0.47f, 0.86f, 1f), 1.2f, baseMaterial);
            Material m;
            if (Materials.TryGetValue(name, out m)) return m;
            byte[] data = Util.ReadAsset("Reforge_" + name + ".jpg");
            var tex = new Texture2D(2, 2, TextureFormat.RGB24, true);
            if (data == null || !ImageConversion.LoadImage(tex, data)) throw new Exception("picture Reforge_" + name + ".jpg is missing from the mod");
            tex.Compress(false);                 // a quarter of the graphics memory or less
            tex.Apply(false, true);              // and no second copy in normal memory
            tex.name = "TheGodsForgotten_Collector_" + name;
            tex.wrapMode = TextureWrapMode.Repeat;
            return Materials[name] = NewMaterial(name, baseMaterial, tex, Color.white, 0f);
        }

        private static Material Colored(string name, Color colour, float glow, Material baseMaterial)
        {
            Material m;
            if (!Materials.TryGetValue(name, out m)) Materials[name] = m = NewMaterial(name, baseMaterial, Texture2D.whiteTexture, colour, glow);
            return m;
        }

        private static Material NewMaterial(string name, Material baseMaterial, Texture2D tex, Color colour, float glow)
        {
            var m = new Material(baseMaterial) { name = "TheGodsForgotten_Collector_" + name };
            // Our models have their own picture placement, so the chest's bump and shine pictures would land wrong. The metal
            // slot needs a black picture: left empty, the game draws the whole thing as dark metal.
            foreach (string slot in new[] { "_BumpMap", "_EmissionMap" })
                if (m.HasProperty(slot)) m.SetTexture(slot, null);
            foreach (string slot in new[] { "_MetallicTex", "_MetallicGlossMap" })
                if (m.HasProperty(slot)) m.SetTexture(slot, Texture2D.blackTexture);
            m.SetTexture("_MainTex", tex);
            m.SetTextureScale("_MainTex", Vector2.one);
            m.SetTextureOffset("_MainTex", Vector2.zero);
            if (m.HasProperty("_Color")) m.SetColor("_Color", colour);
            if (glow > 0f && m.HasProperty("_EmissionColor"))
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", colour * glow);
            }
            return m;
        }
    }
}
