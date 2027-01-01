using System;
using System.Collections.Generic;
using UnityEngine;

namespace TheGodsForgotten
{
    // Collectors, part 4: the models.
    //
    // The finished ones are asset bundles in src/Assets (tgf_guck_collector and so on), made in Unity by ChatGPT (kit V09)
    // and made a little smaller by us. Each holds one object with these parts:
    //   Visual     the machine, in three levels of detail: the further away you are, the simpler the one that is drawn
    //   Colliders  simple shapes to walk into and aim at
    //   Channel    1 m of pipe or chute, starting where it leaves the machine. CollectorBox turns and stretches it
    //   Gauge      the strip that shows how full it is, at the size for a full machine
    //   Drip       what drips from the spout while it works (empty on the sap extractor and the tar pump)
    //
    // The simple ones (src/Assets/collector_*.obj) are used when DetailedModels is off or a finished one can't be loaded.
    // They use pictures the mod already has, so they cost next to nothing in graphics memory.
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

        // The bundle of each machine.
        private static readonly Dictionary<string, string> Bundles = new Dictionary<string, string>
        {
            { "GuckCollector", "tgf_guck_collector" }, { "SapExtractor", "tgf_sap_extractor" },
            { "TarPump", "tgf_tar_pump" }, { "ResinTap", "tgf_resin_tap" },
        };

        private static GameObject MakeLook(Kind k, CollectorBox box, Material baseMaterial)
        {
            if (DetailedModels.Value)
            {
                try { return LoadModel(k, box, baseMaterial); }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning("Collectors: the detailed model of the " + k.Name + " can't be used, so the simple one is.\n" + ex);
                    for (int i = box.transform.childCount - 1; i >= 0; i--)
                        UnityEngine.Object.DestroyImmediate(box.transform.GetChild(i).gameObject);
                }
            }
            return MakeModel(k, box, baseMaterial);
        }

        private static GameObject LoadModel(Kind k, CollectorBox box, Material baseMaterial)
        {
            string file = Bundles[k.Id];
            byte[] data = Util.ReadAsset(file);
            if (data == null) throw new Exception(file + " is missing from the mod");
            AssetBundle bundle = AssetBundle.LoadFromMemory(data);
            if (bundle == null) throw new Exception(file + " can't be read by this version of the game");
            try
            {
                var prefab = bundle.LoadAsset<GameObject>(k.Prefab);
                if (prefab == null) throw new Exception(k.Prefab + " is not in " + file);
                // The whole object stays together: the part that picks the level of detail sits on it and also hides the
                // channel, gauge and drip far away.
                GameObject model = UnityEngine.Object.Instantiate(prefab, box.transform, false);
                model.name = "New";
                Find(model, "Visual");

                // Plain boxes the size of the delivered shapes: the game works best with those for support and building.
                Transform shapes = Find(model, "Colliders");
                var solids = new List<Bounds>();
                foreach (MeshFilter shape in shapes.GetComponentsInChildren<MeshFilter>(true))
                {
                    // These shapes are never turned or stretched, so moving the box is enough.
                    Bounds b = shape.sharedMesh.bounds;
                    solids.Add(new Bounds(box.transform.InverseTransformPoint(shape.transform.TransformPoint(b.center)), b.size));
                }
                if (solids.Count == 0) throw new Exception("the model has nothing to walk into");
                UnityEngine.Object.DestroyImmediate(shapes.gameObject);
                foreach (Bounds b in solids)
                {
                    var solid = model.AddComponent<BoxCollider>();
                    solid.center = b.center;
                    solid.size = b.size;
                }

                GameObject channel = Find(model, "Channel").gameObject, gauge = Find(model, "Gauge").gameObject,
                    drip = Find(model, "Drip").gameObject;
                Dress(model, baseMaterial);
                foreach (Transform t in model.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = LayerMask.NameToLayer("piece");
                foreach (GameObject part in new[] { channel, gauge, drip }) part.SetActive(false);

                box.Channel = channel;
                box.Drip = drip;
                box.Gauge = gauge;
                box.GaugeSize = gauge.transform.localScale;
                return model;
            }
            finally { bundle.Unload(false); }   // closes the file, but keeps the meshes and pictures we use
        }

        private static Transform Find(GameObject model, string name)
        {
            Transform t = model.transform.Find(name);
            if (t == null) throw new Exception("the model has no part called " + name);
            return t;
        }

        // Puts the model's pictures on copies of the game's building material, so it gets the same light, rain and snow. A
        // material's name says what it is: Opaque, Emissive (gives light) or Glass (see-through).
        private static void Dress(GameObject model, Material baseMaterial)
        {
            var made = new Dictionary<Material, Material>();
            foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
            {
                Material from = r.sharedMaterial;
                if (from == null) throw new Exception("part " + r.name + " has no material");
                bool glass = from.name.EndsWith("_Glass"), glows = from.name.EndsWith("_Emissive");
                if (glass || glows) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                if (glass)
                {
                    // The game's building material can't be see-through. If the card can't draw the glass, leave it out: solid
                    // glass would hide the gauge behind it.
                    if (from.shader == null || !from.shader.isSupported) r.enabled = false;
                    continue;
                }
                Material to;
                if (!made.TryGetValue(from, out to)) made[from] = to = Redo(from, baseMaterial, glows);
                r.sharedMaterial = to;
            }
        }

        private static Material Redo(Material from, Material baseMaterial, bool glows)
        {
            var m = new Material(baseMaterial) { name = "TheGodsForgotten_" + from.name };
            CopyPicture(from, "_MainTex", m, "_MainTex");
            CopyPicture(from, "_BumpMap", m, "_BumpMap");
            CopyPicture(from, "_MetallicGlossMap", m, "_MetallicTex");   // how metallic and how shiny each spot is
            if (m.HasProperty("_Color")) m.SetColor("_Color", Color.white);
            if (glows && m.HasProperty("_EmissionColor"))
            {
                CopyPicture(from, "_EmissionMap", m, "_EmissionMap");
                m.EnableKeyword("_EMISSION");
                // The picture holds the colours: blue runes, and the green, amber or dark stuff in the gauge.
                m.SetColor("_EmissionColor", (m.HasProperty("_EmissionMap") ? Color.white : new Color(0.47f, 0.86f, 1f)) * 2f);
            }
            return m;
        }

        private static void CopyPicture(Material from, string slot, Material to, string toSlot)
        {
            if (!from.HasProperty(slot) || !to.HasProperty(toSlot)) return;
            to.SetTexture(toSlot, from.GetTexture(slot));
            to.SetTextureScale(toSlot, Vector2.one);
            to.SetTextureOffset(toSlot, Vector2.zero);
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
            box.GaugeSize = k.GaugeSize;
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
