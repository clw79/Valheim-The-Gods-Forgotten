using System;
using System.Collections.Generic;
using UnityEngine;

namespace TheGodsForgotten
{
    // Reforging Station, part 4: which model it gets.
    //
    // First choice is the finished model without the anvil and the rune disc, which are pieces of their own now
    // (src/Assets/tgf_reforgingstation_v54, loaded by StationModel). If that can't be used, the first detailed model is
    // (V15, src/Assets/tgf_reforgingstation, the rest of this file), and if that fails too, the simple one. V15 can go
    // once the new model has proven itself in the game.
    //
    // V15 is an asset bundle made in Unity (the same version as the game's), with one object in it, TGF_ReforgingStation:
    //   New        the model, in three levels of detail: the further away you are, the simpler the one that is drawn
    //   Colliders  boxes to walk into and aim at
    //   Points     empty objects that mark places, such as where the game looks for a roof
    //   Effects    the lantern's light, the light over the runes, and sparks (not used yet)
    //
    // Its materials use Unity's standard shader. We put its pictures on copies of the game's own building material,
    // so the station gets the same light, rain and snow as everything else you build.
    internal static partial class ReforgingStation
    {
        private const string BundleFile = "tgf_reforgingstation";
        private const string NewBundleFile = "tgf_reforgingstation_v54";

        // The parts the rest of the station needs, whichever model is used.
        private class Look
        {
            public GameObject Model, RuneLight;   // the new model has no runes, so no light over them
            public Transform RoofCheck, Connection;
        }

        private static Look MakeLook(GameObject go, Material wood)
        {
            if (DetailedModel.Value)
            {
                try { return LoadNewModel(go, wood); }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning("ReforgingStation: the new model can't be used, so the one before it is.\n" + ex);
                    StationModel.Clear(go);
                }
                try { return LoadDetailedModel(go, wood); }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning("ReforgingStation: the detailed model can't be used, so the simple one is.\n" + ex);
                    StationModel.Clear(go);   // whatever was already moved over
                }
            }

            var look = new Look
            {
                Model = MakeSimpleModel(go.transform, wood),
                RoofCheck = AddPoint(go, "RoofCheck", new Vector3(0f, 1.5f, 0.2f)),
                Connection = AddPoint(go, "ConnectionPoint", new Vector3(0f, 1.25f, 0f)),
                RuneLight = AddPoint(go, "RuneLight", new Vector3(0f, 1.6f, 0.15f)).gameObject,
            };
            var light = look.RuneLight.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(0.47f, 0.86f, 1f);
            light.range = 3f;
            light.intensity = 1.5f;
            light.shadows = LightShadows.None;
            return look;
        }

        private static Look LoadNewModel(GameObject go, Material wood)
        {
            StationModel made = StationModel.Load(NewBundleFile, PrefabName, go, wood, new Color(1f, 0.58f, 0.21f));
            var look = new Look
            {
                Model = made.Model,
                RoofCheck = AddPoint(go, "RoofCheck", made.Place("RoofCheck")),
                Connection = AddPoint(go, "ConnectionPoint", made.Place("ConnectionPoint")),
            };
            // The bundle only marks where the lantern's light belongs. Same light as the model before it had.
            GameObject lantern = AddPoint(go, "LanternLight", made.Place("LanternLight")).gameObject;
            var light = lantern.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(1f, 0.48f, 0.12f);
            light.range = 3f;
            light.intensity = 1f;
            light.shadows = LightShadows.None;
            // The game's helper that switches lights off when you're far away or there are too many.
            lantern.AddComponent<LightLod>();
            return look;
        }

        private static Look LoadDetailedModel(GameObject go, Material wood)
        {
            byte[] data = Util.ReadAsset(BundleFile);
            if (data == null) throw new Exception(BundleFile + " is missing from the mod");
            AssetBundle bundle = AssetBundle.LoadFromMemory(data);
            if (bundle == null) throw new Exception(BundleFile + " can't be read by this version of the game");
            GameObject copy = null;
            try
            {
                var prefab = bundle.LoadAsset<GameObject>(PrefabName);
                if (prefab == null) throw new Exception(PrefabName + " is not in " + BundleFile);
                // Under the station's own (switched-off) object, so nothing starts running.
                copy = UnityEngine.Object.Instantiate(prefab, go.transform, false);

                Transform model = Part(copy, "New"), colliders = Part(copy, "Colliders"), points = Part(copy, "Points");
                Transform effects = Part(copy, "Effects"), lantern = Part(copy, "Effects/LanternLight");
                var look = new Look
                {
                    Model = model.gameObject,
                    RuneLight = Part(copy, "Effects/RuneLight").gameObject,
                    RoofCheck = Part(copy, "Points/RoofCheck"),
                    Connection = Part(copy, "Points/ConnectionPoint"),
                };

                // In the bundle these places are left-right mirrored compared to the model (the anvil's box is on the
                // lantern's side, and the lantern's light on the anvil's side), so we mirror them back.
                foreach (Transform group in new[] { colliders, points, effects })
                    foreach (Transform t in group)
                        t.localPosition = Vector3.Scale(t.localPosition, new Vector3(-1f, 1f, 1f));

                // The sparks have no material in the bundle and would show up bright pink.
                UnityEngine.Object.DestroyImmediate(Part(copy, "Effects/ReforgeSparks").gameObject);

                // The game's helper that switches lights off when you're far away or there are too many.
                lantern.gameObject.AddComponent<LightLod>();

                Dress(model, wood);
                foreach (Transform part in new[] { model, colliders, points, effects }) part.SetParent(go.transform, false);
                foreach (Transform t in go.GetComponentsInChildren<Transform>(true))
                    if (t != go.transform) t.gameObject.layer = PieceLayer;
                return look;
            }
            finally
            {
                if (copy != null) UnityEngine.Object.DestroyImmediate(copy);
                // Closes the file, but keeps the meshes and pictures we use.
                bundle.Unload(false);
            }
        }

        private static Transform Part(GameObject root, string path)
        {
            Transform t = root.transform.Find(path);
            if (t == null) throw new Exception("the model has no part called " + path);
            return t;
        }

        // Gives every part a copy of the game's building material with the model's own pictures on it.
        private static void Dress(Transform model, Material wood)
        {
            var made = new Dictionary<Material, Material>();
            foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
            {
                Material from = r.sharedMaterial;
                if (from == null) throw new Exception("part " + r.name + " has no material");
                Material to;
                if (!made.TryGetValue(from, out to)) made[from] = to = GameMaterial(from, wood);
                r.sharedMaterial = to;
                if (Glows(from)) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
        }

        private static bool Glows(Material m) { return m.name.Contains("Runes") || m.name.Contains("Flame"); }

        private static Material GameMaterial(Material from, Material wood)
        {
            var m = new Material(wood) { name = "TheGodsForgotten_" + from.name };
            StationModel.CopyPicture(from, "_MainTex", m, "_MainTex");
            StationModel.CopyPicture(from, "_BumpMap", m, "_BumpMap");
            StationModel.CopyPicture(from, "_MetallicGlossMap", m, "_MetallicTex");   // how metallic and how shiny each spot is
            if (m.HasProperty("_Color")) m.SetColor("_Color", Color.white);
            // The blue runes and the lantern's flame give light themselves. The picture holds the colour.
            if (Glows(from) && m.HasProperty("_EmissionColor"))
            {
                StationModel.CopyPicture(from, "_EmissionMap", m, "_EmissionMap");
                m.EnableKeyword("_EMISSION");
                bool picture = m.HasProperty("_EmissionMap");
                Color plain = from.name.Contains("Runes") ? new Color(0.22f, 0.78f, 1f) : new Color(1f, 0.58f, 0.21f);
                m.SetColor("_EmissionColor", (picture ? Color.white : plain) * 2f);
            }
            return m;
        }
    }
}
