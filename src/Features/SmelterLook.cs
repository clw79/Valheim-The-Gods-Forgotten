using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: the game's own smelter gets a new look, Charred Basalt: the same tapering stone oven, with dark weathered
    // stones, iron frames around the ore and coal openings and a tray where the bars come out.
    //
    // Only the look changes. It is still the game's "smelter" piece, so its cost, speed, contents and saved data stay
    // as they are, and everything that works with a smelter (racks, coal bin, timers) keeps working. Smelters you built
    // earlier get the look too, and lose it again when you switch this off or remove the mod.
    //
    // How it works: the game makes every smelter in the world as a copy of one example, the prefab. Just before such a copy
    // starts up, we hide the game's stones on that copy and put our model in the same place. The openings of our model are
    // where the game's are, so the spots you use, the fire, the smoke and the shapes you bump into stay the game's own.
    // The saved world is never touched.
    //
    // The model was made by ChatGPT (workshop issue 56, version V07, "Mineral Grain"). It is an asset bundle, tgf_charred_basalt, with one
    // object in it: three levels of detail (22,000, 10,500 and 5,000 triangles) that share two pictures
    // (2048 for the colours, 1024 for the small bumps).
    // If the bundle is missing or can't be used, smelters keep the game's look.
    [Feature(990)]
    internal static class SmelterLook
    {
        private const string Section = "SmelterLook";
        private const string SmelterPrefab = "smelter", BundleFile = "tgf_charred_basalt", ModelName = "TGF_CharredBasalt_Visual";
        private const string IconFile = "Smelter_icon.png", LookName = "TheGodsForgotten_SmelterLook";
        private const int PieceLayer = 10;   // the game's "piece" layer, which its own stones are on

        internal static ConfigEntry<bool> Enabled, NewIcon;
        internal static ConfigEntry<float> FireLight, StoneShine, StoneBumps;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Give the game's smelter the Charred Basalt look. Only the look: cost, speed and contents stay the same. " +
                "Changes after you leave the world and come back.");
            NewIcon = config.Bind(Section, "NewIcon", true,
                "Also show the new look in the hammer's menu. Changes after you leave the world and come back.");
            FireLight = config.Bind(Section, "FireLight", 1f,
                new ConfigDescription("How bright the light of its fire is: 1 is as bright as the game's own smelter, 0 is no light. " +
                    "Changes after you leave the world and come back.", new AcceptableValueRange<float>(0f, 2f)));
            StoneShine = config.Bind(Section, "StoneShine", 0.035f,
                new ConfigDescription("How shiny its stones are: 0 is dull, 1 is like a mirror. The game's smelter is 0.25. Needs a restart.",
                    new AcceptableValueRange<float>(0f, 1f)));
            StoneBumps = config.Bind(Section, "StoneBumps", 0.4f,
                new ConfigDescription("How deep the small bumps and cracks in its stones look: 0 is smooth, 1 is rough. Needs a restart.",
                    new AcceptableValueRange<float>(0f, 2f)));
            Plugin.Harmony.PatchAll(typeof(Patches));
        }

        // ---------------------------------------------------------------- when

        [HarmonyPatch]
        private static class Patches
        {
            // A world is loading: get the model ready, so the first smelter you come near doesn't cause a hitch.
            [HarmonyPatch(typeof(ZNetScene), "Awake")]
            [HarmonyPostfix]
            private static void WorldStart(ZNetScene __instance)
            {
                try
                {
                    GameObject prefab = __instance.GetPrefab(SmelterPrefab);
                    if (prefab == null) return;
                    SetIcon(prefab.GetComponent<Piece>(), Enabled.Value && GetModel(prefab) != null && NewIcon.Value);
                }
                catch (Exception ex) { GiveUp(ex); }
            }

            // Both scripts look at the parts of the smelter when they start, so our look has to be in before the first of
            // them. Which one that is depends on the game, so we hook into both; the second time there is nothing left to do.
            // This also runs for the see-through smelter you are placing.
            [HarmonyPatch(typeof(WearNTear), "Awake")]
            [HarmonyPrefix]
            private static void WearStart(WearNTear __instance) { Dress(__instance.gameObject); }

            [HarmonyPatch(typeof(Smelter), "Awake")]
            [HarmonyPrefix]
            private static void SmelterStart(Smelter __instance) { Dress(__instance.gameObject); }
        }

        private static Sprite _gameIcon, _ourIcon;

        private static void SetIcon(Piece piece, bool ours)
        {
            if (piece == null) return;
            if (_gameIcon == null) _gameIcon = piece.m_icon;
            if (ours && _ourIcon == null) _ourIcon = Util.LoadSprite(IconFile);
            piece.m_icon = ours && _ourIcon != null ? _ourIcon : _gameIcon;
        }

        // ---------------------------------------------------------------- one smelter

        private static void Dress(GameObject go)
        {
            // Every built piece comes through here, so the cheap checks go first.
            if (!Enabled.Value || _broken || !go.name.StartsWith(SmelterPrefab, StringComparison.Ordinal)) return;
            if (Utils.GetPrefabName(go) != SmelterPrefab || go.transform.Find(LookName) != null) return;
            GameObject look = null;
            var undo = new List<Action>();   // puts the game's look back if something goes wrong halfway
            try
            {
                Smelter smelter = go.GetComponent<Smelter>();
                WearNTear wear = go.GetComponent<WearNTear>();
                if (smelter == null || wear == null) return;
                GameObject model = GetModel(go);
                if (model == null) return;
                look = UnityEngine.Object.Instantiate(model, go.transform, false);
                look.name = LookName;

                // The game's stones: one set for new, one for worn and one for almost broken. The game keeps switching between
                // those three, so damage still makes its puff of dust; ours looks the same for all of them.
                foreach (GameObject stones in new[] { wear.m_new, wear.m_worn, wear.m_broken })
                {
                    if (stones == null) continue;
                    foreach (MeshRenderer r in stones.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        if (!r.enabled) continue;
                        MeshRenderer stone = r;
                        undo.Add(() => stone.enabled = true);
                        stone.enabled = false;
                    }
                }
                FitFire(smelter, undo);
                // Its layer of snow is a flat sheet for a wider top than ours has, and would stick out all around.
                MeshRenderer snow = wear.m_snow;
                undo.Add(() => wear.m_snow = snow);
                wear.m_snow = null;
            }
            catch (Exception ex)
            {
                foreach (Action a in undo) a();
                if (look != null) UnityEngine.Object.DestroyImmediate(look);
                GiveUp(ex);
            }
        }

        // What you see while it burns. All of it stays the game's, apart from three small things.
        private static void FitFire(Smelter smelter, List<Action> undo)
        {
            if (smelter.m_enabledObject == null) return;
            Transform fire = smelter.m_enabledObject.transform;
            // The game's smelter has a hole at the back with glowing coals behind it. Ours is closed there, and the end of those
            // coals would stick out through the stones.
            foreach (string part in new[] { "Cube (1)", "flare (3)" })
            {
                Transform t = fire.Find(part);
                if (t == null || !t.gameObject.activeSelf) continue;
                undo.Add(() => t.gameObject.SetActive(true));
                t.gameObject.SetActive(false);
            }
            // The glowing coals in the middle, seen through the front. A little smaller, or two corners stick out.
            Transform coals = fire.Find("Cube");
            if (coals != null)
            {
                Vector3 size = coals.localScale;
                undo.Add(() => coals.localScale = size);
                coals.localScale = size * CoalSize;
            }
            if (FireLight.Value == 1f) return;
            foreach (Light l in fire.GetComponentsInChildren<Light>(true))
            {
                Light light = l;
                float bright = light.intensity;
                undo.Add(() => light.intensity = bright);
                light.intensity = bright * FireLight.Value;
            }
        }

        private const float CoalSize = 0.9f;

        // ---------------------------------------------------------------- the model

        private static GameObject _model;   // the example that every smelter gets a copy of, made once
        private static bool _broken;        // something was wrong with it: said once in the log, then left alone

        private static void GiveUp(Exception ex)
        {
            if (!_broken) Plugin.Log.LogWarning("SmelterLook: the new look can't be used, so smelters keep the game's look.\n" + ex);
            _broken = true;
        }

        // Null when it can't be used.
        private static GameObject GetModel(GameObject smelter)
        {
            if (_model != null || _broken) return _model;
            try { _model = LoadModel(smelter.GetComponent<WearNTear>()); }
            catch (Exception ex) { GiveUp(ex); }
            return _model;
        }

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
                Paint(model, game);
                foreach (Transform t in model.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = PieceLayer;

                // When to switch to a simpler model, as a part of the screen's height. Below the last one it isn't drawn: that
                // is as far away as the game does it for its own smelter.
                LODGroup group = model.GetComponent<LODGroup>();
                LOD[] levels = group != null ? group.GetLODs() : new LOD[0];
                if (levels.Length != SwitchAt.Length) throw new Exception("the model has " + levels.Length + " levels of detail instead of " + SwitchAt.Length);
                for (int i = 0; i < levels.Length; i++) levels[i].screenRelativeTransitionHeight = SwitchAt[i];
                group.SetLODs(levels);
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

        private static readonly float[] SwitchAt = { 0.55f, 0.22f, 0.0625f };

        // The game's own material for built things, so ours gets the same light, rain and snow.
        private static Material GameMaterial(WearNTear wear)
        {
            if (wear.m_new != null)
                foreach (MeshRenderer r in wear.m_new.GetComponentsInChildren<MeshRenderer>(true))
                    foreach (Material m in r.sharedMaterials)
                        if (m != null && m.shader != null && m.shader.name == "Custom/Piece") return m;
            throw new Exception("the game's piece material was not found");
        }

        // The bundle's two materials use Unity's standard shader. Put their pictures and numbers on copies of the game's
        // material instead. Stone and iron share the same pictures and only differ in how metallic and shiny they are.
        private static void Paint(GameObject model, Material game)
        {
            var made = new Dictionary<Material, Material>();
            foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
            {
                Material[] all = r.sharedMaterials;
                for (int i = 0; i < all.Length; i++)
                {
                    Material from = all[i], to;
                    if (from == null) throw new Exception("part " + r.name + " misses a material");
                    if (!made.TryGetValue(from, out to))
                    {
                        bool iron = from.name.IndexOf("Iron", StringComparison.OrdinalIgnoreCase) >= 0;
                        to = new Material(game) { name = "TheGodsForgotten_" + from.name };
                        SetPicture(to, "_MainTex", from.GetTexture("_MainTex"));
                        SetPicture(to, "_BumpMap", from.GetTexture("_BumpMap"));
                        SetPicture(to, "_MetallicTex", Texture2D.whiteTexture);   // the same all over: the number below decides
                        SetPicture(to, "_EmissionMap", Texture2D.blackTexture);   // nothing on it glows
                        SetNumber(to, "_Metallic", iron ? 0.52f : 0f);
                        SetNumber(to, "_Glossiness", iron ? 0.21f : StoneShine.Value);
                        SetNumber(to, "_BumpScale", StoneBumps.Value);
                        if (to.HasProperty("_Color")) to.SetColor("_Color", Color.white);
                        made[from] = to;
                    }
                    all[i] = to;
                }
                r.sharedMaterials = all;
            }
        }

        private static void SetNumber(Material m, string slot, float value)
        {
            if (m.HasProperty(slot)) m.SetFloat(slot, value);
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
