using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: the game's own smelter gets a new look, the Long Hearth: a low stone vault with a chimney to one side,
    // an ore chute and a coal hatch.
    //
    // Only the look changes. It is still the game's "smelter" piece, so its cost, speed, contents and saved data stay
    // as they are, and everything that works with a smelter (racks, coal bin, timers) keeps working. Smelters you built
    // earlier get the look too, and lose it again when you switch this off or remove the mod.
    //
    // How it works: the game makes every smelter in the world as a copy of one example, the prefab. Just before such a copy
    // starts up, we hide the game's stones on that copy, put our model in, and move the spots you use (ore, coal, where bars
    // come out, fire, smoke) to where they are on our model. The prefab itself and the saved world are never touched.
    //
    // The model was made by ChatGPT (workshop issue 56). It is an asset bundle, tgf_longhearth_smelter, with:
    //   LOD0, LOD1, LOD2     the model in three levels of detail
    //   Colliders            simple boxes to walk into and aim at
    //   OreInput and such    empty objects that mark places
    // If the bundle is missing or can't be used, smelters keep the game's look.
    [Feature(990)]
    internal static class LongHearth
    {
        private const string Section = "LongHearthSmelter";
        private const string SmelterPrefab = "smelter", BundleFile = "tgf_longhearth_smelter", ModelName = "TGF_LongHearthSmelter";
        private const string LookName = "TheGodsForgotten_LongHearth";
        private const int PieceLayer = 10;   // the game's "piece" layer: solid, and the hammer can aim at it

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<float> FireLight, StoneShine;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Give the game's smelter the Long Hearth look. Only the look: cost, speed and contents stay the same. " +
                "Smelters around you change after you leave the world and come back.");
            FireLight = config.Bind(Section, "FireLight", 0.6f,
                new ConfigDescription("How bright the light of its fire is: 1 is as bright as the game's own smelter, 0 is no light. " +
                    "Changes after you leave the world and come back.", new AcceptableValueRange<float>(0f, 2f)));
            StoneShine = config.Bind(Section, "StoneShine", 0.05f,
                new ConfigDescription("How shiny its stones are: 0 is dull, 1 is like a mirror. Needs a restart.",
                    new AcceptableValueRange<float>(0f, 1f)));
            Plugin.Harmony.PatchAll(typeof(StartPatches));
        }

        // ---------------------------------------------------------------- when

        // Both scripts look at the parts of the smelter when they start, so our look has to be in before the first of them.
        // Which one that is depends on the game, so we hook into both; the second time there is nothing left to do.
        // This also runs for the see-through smelter you are placing.
        [HarmonyPatch]
        private static class StartPatches
        {
            [HarmonyPatch(typeof(WearNTear), "Awake")]
            [HarmonyPrefix]
            private static void WearStart(WearNTear __instance) { Dress(__instance.gameObject); }

            [HarmonyPatch(typeof(Smelter), "Awake")]
            [HarmonyPrefix]
            private static void SmelterStart(Smelter __instance) { Dress(__instance.gameObject); }
        }

        private static void Dress(GameObject go)
        {
            // Every built piece comes through here, so the cheap checks go first.
            if (!Enabled.Value || _broken || !go.name.StartsWith(SmelterPrefab, StringComparison.Ordinal)) return;
            if (Utils.GetPrefabName(go) != SmelterPrefab || go.transform.Find(LookName) != null) return;
            GameObject look = null;
            try
            {
                Smelter smelter = go.GetComponent<Smelter>();
                WearNTear wear = go.GetComponent<WearNTear>();
                if (smelter == null || wear == null) return;
                if (_model == null) _model = LoadModel(wear);
                // Everything that can go wrong happens before the first change to the smelter.
                Parts parts = FindParts(go, smelter);
                look = UnityEngine.Object.Instantiate(_model, go.transform, false);
                look.name = LookName;
                PutIn(look, smelter, wear, parts);
            }
            catch (Exception ex)
            {
                _broken = true;
                if (look != null) UnityEngine.Object.DestroyImmediate(look);
                Plugin.Log.LogWarning("LongHearth: the new look can't be used, so smelters keep the game's look.\n" + ex);
            }
        }

        // ---------------------------------------------------------------- one smelter

        private class Parts
        {
            internal readonly List<Renderer> Hide = new List<Renderer>();
            internal readonly List<Collider> TurnOff = new List<Collider>();
            internal Transform Fire, Ore, Coal, Output;
        }

        private static Parts FindParts(GameObject go, Smelter smelter)
        {
            if (smelter.m_enabledObject == null || smelter.m_addOreSwitch == null || smelter.m_addWoodSwitch == null || smelter.m_outputPoint == null)
                throw new Exception("the game's smelter misses a part we need");
            var p = new Parts
            {
                Fire = smelter.m_enabledObject.transform,
                Ore = smelter.m_addOreSwitch.transform,
                Coal = smelter.m_addWoodSwitch.transform,
                Output = smelter.m_outputPoint,
            };
            // The game's stones. Flames, sparks and smoke are drawn by another kind of renderer and stay.
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
                if (r is MeshRenderer || r is SkinnedMeshRenderer) p.Hide.Add(r);
            // Its solid shapes, but not the spots you aim at, nor zones such as the one that keeps monsters from spawning.
            foreach (Collider c in go.GetComponentsInChildren<Collider>(true))
                if (!c.isTrigger && c.GetComponentInParent<Switch>() == null) p.TurnOff.Add(c);
            return p;
        }

        private static void PutIn(GameObject look, Smelter smelter, WearNTear wear, Parts parts)
        {
            foreach (Renderer r in parts.Hide) r.enabled = false;
            foreach (Collider c in parts.TurnOff) c.enabled = false;

            Transform t = look.transform;
            parts.Ore.position = t.Find("OreInput").position;
            parts.Coal.position = t.Find("CoalInput").position;
            parts.Output.position = t.Find("IngotOutput").position;
            parts.Fire.position = t.Find("FireFX").position;
            if (smelter.m_smokeSpawner != null) smelter.m_smokeSpawner.transform.position = t.Find("SmokeFX").position;
            foreach (Light light in parts.Fire.GetComponentsInChildren<Light>(true)) light.intensity *= FireLight.Value;

            // The game swaps between a new, worn and broken look as a piece takes damage. We have one look for all three.
            wear.m_new = wear.m_worn = wear.m_broken = look;
            wear.m_wet = null;
            wear.m_snow = wear.m_snowWorn = wear.m_snowBroken = null;
            wear.m_fragmentRoots = new[] { t.Find("LOD0").gameObject };
        }

        // ---------------------------------------------------------------- the model

        private static GameObject _model;   // the example that every smelter gets a copy of, made once
        private static bool _broken;        // something was wrong with it: said once in the log, then left alone

        private static readonly string[] Needed = { "LOD0", "Colliders", "OreInput", "CoalInput", "IngotOutput", "FireFX", "SmokeFX" };

        private static GameObject LoadModel(WearNTear wear)
        {
            Material game = GameMaterial(wear);
            byte[] data = Util.ReadAsset(BundleFile);
            if (data == null) throw new Exception(BundleFile + " is missing from the mod");
            AssetBundle bundle = AssetBundle.LoadFromMemory(data);
            if (bundle == null) throw new Exception(BundleFile + " can't be read by this version of the game");
            // Kept under a switched-off object, so it isn't in the world itself.
            var holder = new GameObject(LookName + "_Example");
            holder.SetActive(false);
            UnityEngine.Object.DontDestroyOnLoad(holder);
            try
            {
                var prefab = bundle.LoadAsset<GameObject>(ModelName);
                if (prefab == null) throw new Exception(ModelName + " is not in " + BundleFile);
                GameObject model = UnityEngine.Object.Instantiate(prefab, holder.transform, false);
                model.name = LookName;
                model.transform.localPosition = Vector3.zero;
                model.transform.localRotation = Quaternion.identity;
                foreach (string part in Needed)
                    if (model.transform.Find(part) == null) throw new Exception("the model has no part called " + part);
                Paint(model, game);
                foreach (Transform t in model.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = PieceLayer;
                return model;
            }
            catch
            {
                UnityEngine.Object.DestroyImmediate(holder);
                throw;
            }
            finally
            {
                // Closes the file, but keeps the meshes and pictures we use.
                bundle.Unload(false);
            }
        }

        // The game's own material for built things, so ours gets the same light, rain and snow.
        private static Material GameMaterial(WearNTear wear)
        {
            if (wear.m_new != null)
                foreach (MeshRenderer r in wear.m_new.GetComponentsInChildren<MeshRenderer>(true))
                    foreach (Material m in r.sharedMaterials)
                        if (m != null && m.shader != null && m.shader.name == "Custom/Piece") return m;
            throw new Exception("the game's piece material was not found");
        }

        // The bundle's materials use Unity's standard shader. Put their pictures on copies of the game's material instead.
        private static void Paint(GameObject model, Material game)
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
                    SetPicture(to, "_MetallicTex", from.GetTexture("_MetallicGlossMap"));
                    SetPicture(to, "_EmissionMap", Texture2D.blackTexture);   // nothing on it glows
                    // How shiny everything that isn't metal is: the game's material has one number for that.
                    if (to.HasProperty("_Glossiness")) to.SetFloat("_Glossiness", Shine(from.name));
                    if (to.HasProperty("_BumpScale")) to.SetFloat("_BumpScale", 1f);
                    if (to.HasProperty("_Color")) to.SetColor("_Color", Color.white);
                    made[from] = to;
                }
                r.sharedMaterial = to;
            }
        }

        private static float Shine(string material)
        {
            if (material.IndexOf("Metal", StringComparison.OrdinalIgnoreCase) >= 0) return 0.28f;
            if (material.IndexOf("Wood", StringComparison.OrdinalIgnoreCase) >= 0) return 0.10f;
            return StoneShine.Value;
        }

        private static void SetPicture(Material m, string slot, Texture picture)
        {
            if (!m.HasProperty(slot)) return;
            m.SetTexture(slot, picture);
            m.SetTextureScale(slot, Vector2.one);
            m.SetTextureOffset(slot, Vector2.zero);
        }
    }
}
