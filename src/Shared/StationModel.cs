using System;
using System.Collections.Generic;
using UnityEngine;

namespace TheGodsForgotten
{
    // Loads the finished models of the Reforging Station, the Runic Imbuing Table and their six upgrades.
    //
    // Each is an asset bundle in src/Assets, made in Unity by ChatGPT (kit V54) and made smaller afterwards: as delivered
    // the eight held 302 MB of pictures, now 36 MB. A bundle holds one object with these groups:
    //   New        the model, in three levels of detail: the further away you are, the simpler the one that is drawn
    //   Colliders  simple shapes to walk into and aim at
    //   Points     empty objects that mark places, such as where the game looks for a roof
    //   Effects    where a light belongs (only on the Reforging Station)
    //
    // The model keeps its own material pictures, but on copies of the game's building material, so it gets the same light,
    // rain and snow as everything else you build. A material's name says what it is: Opaque, Emissive (gives light) or
    // Glass (see-through).
    internal class StationModel
    {
        private const int PieceLayer = 10;   // the game's "piece" layer: solid, and the hammer can aim at it

        internal GameObject Model;           // the part you see
        private readonly Dictionary<string, Vector3> _places = new Dictionary<string, Vector3>();

        // A marked place, measured from the middle of the piece at the ground.
        internal Vector3 Place(string name)
        {
            Vector3 at;
            if (!_places.TryGetValue(name, out at)) throw new Exception("the model has no place called " + name);
            return at;
        }

        // Puts the model on "go", which must be switched off and at normal size. "glow" is only used if the game's material
        // can't take a picture for its glow. Throws when anything is missing, after taking away what it already added.
        internal static StationModel Load(string bundleFile, string prefabName, GameObject go, Material gameMaterial, Color glow)
        {
            byte[] data = Util.ReadAsset(bundleFile);
            if (data == null) throw new Exception(bundleFile + " is missing from the mod");
            AssetBundle bundle = AssetBundle.LoadFromMemory(data);
            if (bundle == null) throw new Exception(bundleFile + " can't be read by this version of the game");
            GameObject copy = null, boxes = null;
            Transform model = null;
            try
            {
                var prefab = bundle.LoadAsset<GameObject>(prefabName);
                if (prefab == null) throw new Exception(prefabName + " is not in " + bundleFile);
                copy = UnityEngine.Object.Instantiate(prefab, go.transform, false);
                var made = new StationModel();
                model = Group(copy, "New");

                foreach (string group in new[] { "Points", "Effects" })
                    foreach (Transform t in Group(copy, group))
                        made._places[t.name] = go.transform.InverseTransformPoint(t.position);

                // Plain boxes the size of the delivered shapes: the game works best with those for support and building.
                boxes = new GameObject("Colliders") { layer = PieceLayer };
                boxes.transform.SetParent(go.transform, false);
                foreach (MeshFilter shape in Group(copy, "Colliders").GetComponentsInChildren<MeshFilter>(true))
                {
                    Bounds b = Around(shape.sharedMesh.bounds, shape.transform, go.transform);
                    ReforgingStation.AddBox(boxes, b.center, b.size);
                }

                Dress(model, gameMaterial, glow);
                // The bundle's outermost object turns the model upright and scales it up, so "true": stay where you are.
                model.SetParent(go.transform, true);
                foreach (Transform t in model.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = PieceLayer;
                made.Model = model.gameObject;
                return made;
            }
            catch
            {
                if (boxes != null) UnityEngine.Object.DestroyImmediate(boxes);
                if (model != null) UnityEngine.Object.DestroyImmediate(model.gameObject);
                throw;
            }
            finally
            {
                if (copy != null) UnityEngine.Object.DestroyImmediate(copy);
                // Closes the file, but keeps the meshes and pictures we use.
                bundle.Unload(false);
            }
        }

        // Takes everything off a piece again, before trying another model.
        internal static void Clear(GameObject go)
        {
            for (int i = go.transform.childCount - 1; i >= 0; i--)
                UnityEngine.Object.DestroyImmediate(go.transform.GetChild(i).gameObject);
        }

        private static Transform Group(GameObject root, string name)
        {
            Transform t = root.transform.Find(name);
            if (t == null) throw new Exception("the model has no part called " + name);
            return t;
        }

        // The box around a shape, measured from the piece instead of from the shape.
        private static Bounds Around(Bounds shape, Transform from, Transform to)
        {
            var box = new Bounds(to.InverseTransformPoint(from.TransformPoint(shape.center)), Vector3.zero);
            for (int i = 0; i < 8; i++)
            {
                var corner = new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f);
                box.Encapsulate(to.InverseTransformPoint(from.TransformPoint(shape.center + Vector3.Scale(shape.extents, corner))));
            }
            return box;
        }

        private static void Dress(Transform model, Material gameMaterial, Color glow)
        {
            var made = new Dictionary<Material, Material>();
            foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
            {
                Material from = r.sharedMaterial;
                if (from == null) throw new Exception("part " + r.name + " has no material");
                bool glass = from.name.EndsWith("_Glass"), emissive = from.name.EndsWith("_Emissive");
                // The game's building material can't be see-through, so glass keeps its own, if the graphics card takes it.
                if (glass && from.shader != null && from.shader.isSupported)
                {
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    continue;
                }
                Material to;
                if (!made.TryGetValue(from, out to)) made[from] = to = GameMaterial(from, gameMaterial, emissive, glow);
                r.sharedMaterial = to;
                if (emissive) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
        }

        private static Material GameMaterial(Material from, Material gameMaterial, bool emissive, Color glow)
        {
            var m = new Material(gameMaterial) { name = "TheGodsForgotten_" + from.name };
            CopyPicture(from, "_MainTex", m, "_MainTex");
            CopyPicture(from, "_BumpMap", m, "_BumpMap");
            CopyPicture(from, "_MetallicGlossMap", m, "_MetallicTex");   // how metallic and how shiny each spot is
            if (m.HasProperty("_Color")) m.SetColor("_Color", Color.white);
            if (emissive && m.HasProperty("_EmissionColor"))
            {
                CopyPicture(from, "_EmissionMap", m, "_EmissionMap");
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", (m.HasProperty("_EmissionMap") ? Color.white : glow) * 2f);
            }
            return m;
        }

        internal static void CopyPicture(Material from, string slot, Material to, string toSlot)
        {
            if (!from.HasProperty(slot) || !to.HasProperty(toSlot)) return;
            to.SetTexture(toSlot, from.GetTexture(slot));
            to.SetTextureScale(toSlot, Vector2.one);
            to.SetTextureOffset(toSlot, Vector2.zero);
        }
    }
}
