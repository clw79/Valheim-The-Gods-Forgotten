using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: the game's own charcoal kiln gets a new look, the Charcoal Hearth: a round dome of rough stones with an arched
    // doorway you can see the fire through.
    //
    // Only the look changes. It is still the game's "charcoal_kiln" piece, so its cost, speed, contents and saved data stay
    // as they are, and everything that works with a kiln (coal bin, wood rack, timers) keeps working. Kilns you built earlier
    // get the look too, and lose it again when you switch this off or remove the mod.
    //
    // How it works: the game makes every kiln in the world as a copy of one example, the prefab. Just before such a copy
    // starts up, we hide the game's stones on that copy and put our model in the same spot. It has the same size and its
    // doorway in the same place, so everything else stays the game's own: the shape you walk into, the spots for wood and
    // coal, the fire, smoke and sound, the snow on top and the rubble it falls apart into.
    //
    // The model was made by ChatGPT (workshop issue 55), in three levels of detail, and is in the asset bundle
    // tgf_charcoal_hearth. It stops at the ground, while the game's kiln goes on below it, so on a slope you would see under
    // it. charcoalhearth_footing.obj fills that in: the lowest row of its own stones, mirrored down into the ground. The two
    // files belong together: the footing uses the model's pictures, so a new model needs its own new footing.
    // If the model can't be used, kilns keep the game's look.
    [Feature(995)]
    internal static class CharcoalHearth
    {
        private const string Section = "CharcoalHearth";
        private const string KilnPrefab = "charcoal_kiln", BundleFile = "tgf_charcoal_hearth", ModelName = "TGF_CharcoalHearth_Visual";
        private const string FootingFile = "charcoalhearth_footing", LookName = "TheGodsForgotten_CharcoalHearth";

        internal static ConfigEntry<bool> Enabled, Footing;
        internal static ConfigEntry<float> FireLight, StoneShine, StoneBumps;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Give the game's charcoal kiln the Charcoal Hearth look. Only the look: cost, speed and contents stay the same. " +
                "Kilns around you change after you leave the world and come back.");
            Footing = config.Bind(Section, "Footing", true,
                "Let its stones go on below the ground, so you can't look under it on a slope. Needs a restart.");
            FireLight = config.Bind(Section, "FireLight", 0.5f,
                new ConfigDescription("How bright the light of its fire is: 1 is as bright as the game makes it, 0 is no light. " +
                    "Changes after you leave the world and come back.", new AcceptableValueRange<float>(0f, 2f)));
            StoneShine = config.Bind(Section, "StoneShine", 0.035f,
                new ConfigDescription("How shiny its stones are: 0 is dull, 1 is like a mirror. The game's own kiln is 0.31. Needs a restart.",
                    new AcceptableValueRange<float>(0f, 1f)));
            StoneBumps = config.Bind(Section, "StoneBumps", 0.4f,
                new ConfigDescription("How deep the small bumps and cracks in its stones look: 0 is smooth, 1 is rough. Needs a restart.",
                    new AcceptableValueRange<float>(0f, 2f)));
            Plugin.Harmony.PatchAll(typeof(StartPatches));
        }

        // ---------------------------------------------------------------- when

        // Both scripts look at the kiln when they start, so our look has to be in before the first of them. Which one that is
        // depends on the game, so we hook into both; the second time there is nothing left to do.
        // This also runs for the see-through kiln you are placing.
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
            if (!Enabled.Value || _broken || !IsKiln(go.name) || go.transform.Find(LookName) != null) return;
            GameObject look = null;
            try
            {
                Smelter smelter = go.GetComponent<Smelter>();
                WearNTear wear = go.GetComponent<WearNTear>();
                if (smelter == null || wear == null) return;
                if (smelter.m_enabledObject == null || smelter.m_addOreSwitch == null || wear.m_new == null)
                    throw new Exception("the game's kiln misses a part we need");
                if (_model == null) _model = LoadModel(wear.m_new);

                // Everything that can go wrong comes before the first change to the kiln.
                look = UnityEngine.Object.Instantiate(_model, go.transform, false);
                look.name = LookName;

                // The game's stones, and the black ball it has in the doorway to make it look deep: ours has a real room
                // behind the doorway. The spot you aim at there to add wood stays.
                foreach (Renderer r in wear.m_new.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
                foreach (Renderer r in smelter.m_addOreSwitch.GetComponents<Renderer>()) r.enabled = false;
                foreach (Light light in smelter.m_enabledObject.GetComponentsInChildren<Light>(true)) light.intensity *= FireLight.Value;
            }
            catch (Exception ex)
            {
                _broken = true;
                if (look != null) UnityEngine.Object.DestroyImmediate(look);
                Plugin.Log.LogWarning("CharcoalHearth: the new look can't be used, so charcoal kilns keep the game's look.\n" + ex);
            }
        }

        // Copies in the world are called "charcoal_kiln(Clone)". The Brick Kiln and kilns of other mods have other names.
        internal static bool IsKiln(string name)
        {
            return name.StartsWith(KilnPrefab, StringComparison.Ordinal) &&
                (name.Length == KilnPrefab.Length || name[KilnPrefab.Length] == '(' || name[KilnPrefab.Length] == ' ');
        }

        // ---------------------------------------------------------------- the model

        private static GameObject _model;   // the example that every kiln gets a copy of, made once
        private static bool _broken;        // something was wrong with it: said once in the log, then left alone

        private static GameObject LoadModel(GameObject gameLook)
        {
            Material game = GameMaterial(gameLook);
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
                LODGroup group = model.GetComponent<LODGroup>();
                Renderer[] stones = model.GetComponentsInChildren<Renderer>(true);
                if (group == null || stones.Length == 0) throw new Exception("the model has no stones");

                Material material = Paint(stones[0].sharedMaterial, game);
                foreach (Renderer r in stones) r.sharedMaterial = material;
                if (Footing.Value) AddFooting(model.transform, group, material);
                foreach (Transform t in model.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = gameLook.layer;
                return model;
            }
            catch
            {
                UnityEngine.Object.DestroyImmediate(holder);
                throw;
            }
            finally
            {
                // Closes the file, but keeps the mesh and pictures we use.
                bundle.Unload(false);
            }
        }

        // The stones below the ground. They use the same pictures, and are drawn with every level of detail.
        private static void AddFooting(Transform model, LODGroup group, Material material)
        {
            List<string> materials;
            Mesh mesh = ObjMesh.Load(FootingFile, out materials);
            if (mesh == null) throw new Exception(FootingFile + ".obj is missing from the mod");
            var go = new GameObject("Footing");
            go.transform.SetParent(model, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var footing = go.AddComponent<MeshRenderer>();
            footing.sharedMaterial = material;
            LOD[] levels = group.GetLODs();
            for (int i = 0; i < levels.Length; i++)
            {
                var all = new List<Renderer>(levels[i].renderers);
                all.Add(footing);
                levels[i].renderers = all.ToArray();
            }
            group.SetLODs(levels);
        }

        // The game's own material for built things, so ours gets the same light, rain and snow.
        private static Material GameMaterial(GameObject gameLook)
        {
            foreach (MeshRenderer r in gameLook.GetComponentsInChildren<MeshRenderer>(true))
                foreach (Material m in r.sharedMaterials)
                    if (m != null && m.shader != null && m.shader.name == "Custom/Piece") return m;
            throw new Exception("the game's piece material was not found");
        }

        // The bundle's material uses Unity's standard shader. Put its pictures on a copy of the game's material instead.
        private static Material Paint(Material from, Material game)
        {
            if (from == null) throw new Exception("the model has no material");
            var to = new Material(game) { name = "TheGodsForgotten_" + from.name };
            SetPicture(to, "_MainTex", from.GetTexture("_MainTex"));
            SetPicture(to, "_BumpMap", from.GetTexture("_BumpMap"));
            SetPicture(to, "_MetallicTex", Texture2D.blackTexture);   // no metal on it
            SetPicture(to, "_EmissionMap", Texture2D.blackTexture);   // and nothing glows: the light comes from the game's fire
            // How shiny it is. Without this it would shine like the game's kiln.
            if (to.HasProperty("_Glossiness")) to.SetFloat("_Glossiness", StoneShine.Value);
            if (to.HasProperty("_BumpScale")) to.SetFloat("_BumpScale", StoneBumps.Value);
            if (to.HasProperty("_Color")) to.SetColor("_Color", Color.white);
            return to;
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
