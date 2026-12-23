using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Reforging Station, part 2: the thing you build.
    //
    // It starts as a copy of the game's workbench ("piece_workbench"), because that already has everything a
    // station needs: saving in the world, health and repairs, build sounds, and CraftingStation (the script behind
    // "press E to use"). We throw away the workbench's look and put our own model in.
    //
    // STAND-IN LOOK: the model is the simple one from the first station kit, until the finished station is packed
    // for the game. Only MakeModel has to change then; stations already built will get the new look by themselves,
    // since a world saves the name TGF_ReforgingStation and not the model.
    //
    // How it gets into the game: ZNetScene holds every object that can exist in a world, by name, and the hammer
    // has a list of pieces (PieceTable). We add ours to both.
    internal static partial class ReforgingStation
    {
        internal const string PrefabName = "TGF_ReforgingStation";
        internal const string StationName = "Reforging Station";
        private const string BasePiece = "piece_workbench";
        private const int PieceLayer = 10;   // the game's "piece" layer: solid, and the hammer can aim at it

        private static GameObject _prefab;
        private static bool _failed;

        internal static bool IsOurs(CraftingStation station) { return station != null && station.m_name == StationName; }

        // ---------------------------------------------------------------- making it

        private static void BuildPrefab(ZNetScene scene)
        {
            if (_prefab != null || _failed) return;
            GameObject bench = scene.m_prefabs.Find(p => p != null && p.name == BasePiece);
            if (bench == null)
            {
                Plugin.Log.LogWarning("ReforgingStation: " + BasePiece + " not found, so the station can't be made.");
                return;
            }

            // Copies are kept under a switched-off object, so the game doesn't start them as if they were placed.
            var holder = new GameObject("TheGodsForgotten_Prefabs");
            holder.SetActive(false);
            UnityEngine.Object.DontDestroyOnLoad(holder);
            GameObject go = null;
            try
            {
                go = UnityEngine.Object.Instantiate(bench, holder.transform, false);
                go.name = PrefabName;
                Material wood = PieceMaterial(go);

                // Keep the four scripts we need, remove the look and everything else.
                for (int i = go.transform.childCount - 1; i >= 0; i--)
                    UnityEngine.Object.DestroyImmediate(go.transform.GetChild(i).gameObject);
                foreach (Component c in go.GetComponents<Component>())
                    if (!(c is Transform) && !(c is ZNetView) && !(c is Piece) && !(c is WearNTear) && !(c is CraftingStation))
                        UnityEngine.Object.DestroyImmediate(c);

                GameObject model = MakeModel(go.transform, wood);
                SetUpWear(go.GetComponent<WearNTear>(), model);
                SetUpStation(go, bench.GetComponent<CraftingStation>());
                _prefab = go;
            }
            catch (Exception ex)
            {
                _failed = true;
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
                Plugin.Log.LogError("ReforgingStation: making the station failed.\n" + ex);
            }
        }

        // The game's own material for built things, so the station gets the same light, rain and snow.
        private static Material PieceMaterial(GameObject go)
        {
            foreach (MeshRenderer r in go.GetComponentsInChildren<MeshRenderer>(true))
                foreach (Material m in r.sharedMaterials)
                    if (m != null && m.shader != null && m.shader.name == "Custom/Piece") return m;
            Shader shader = Shader.Find("Custom/Piece");
            if (shader == null) throw new Exception("the game's piece material was not found");
            return new Material(shader);
        }

        private static GameObject MakeModel(Transform parent, Material baseMaterial)
        {
            List<string> names;
            Mesh mesh = ObjMesh.Load("reforgingstation", out names);
            if (mesh == null) throw new Exception("the station model is missing from the mod");
            mesh.name = "TGF_ReforgingStation";

            var model = new GameObject("New");
            model.layer = PieceLayer;
            model.transform.SetParent(parent, false);
            model.AddComponent<MeshFilter>().sharedMesh = mesh;
            var materials = new Material[names.Count];
            for (int i = 0; i < materials.Length; i++) materials[i] = MakeMaterial(names[i], baseMaterial);
            model.AddComponent<MeshRenderer>().sharedMaterials = materials;

            // Simple boxes to walk into and aim at: the table, the frame behind it, and the anvil on its block.
            AddBox(model, new Vector3(0f, 0.62f, 0f), new Vector3(2.2f, 1.24f, 1.2f));
            AddBox(model, new Vector3(0f, 1.8f, -0.35f), new Vector3(2.1f, 1.16f, 0.3f));
            AddBox(model, new Vector3(-0.72f, 1.45f, -0.2f), new Vector3(0.7f, 0.5f, 0.5f));
            return model;
        }

        private static void AddBox(GameObject go, Vector3 center, Vector3 size)
        {
            var box = go.AddComponent<BoxCollider>();
            box.center = center;
            box.size = size;
        }

        private static Material MakeMaterial(string name, Material baseMaterial)
        {
            var m = new Material(baseMaterial) { name = "TheGodsForgotten_Reforge_" + name };
            bool glow = name == "glow", lamp = name == "lamp";
            // Our model has its own picture placement, so the workbench's bump and shine pictures would land wrong.
            foreach (string slot in new[] { "_BumpMap", "_MetallicTex", "_MetallicGlossMap" })
                if (m.HasProperty(slot)) m.SetTexture(slot, slot == "_BumpMap" ? null : Texture2D.blackTexture);
            if (m.HasProperty("_MainTex"))
            {
                m.SetTexture("_MainTex", glow || lamp ? Texture2D.whiteTexture : LoadSurface(name));
                m.SetTextureScale("_MainTex", Vector2.one);
                m.SetTextureOffset("_MainTex", Vector2.zero);
            }
            Color colour = glow ? new Color(0.47f, 0.86f, 1f) : lamp ? new Color(1f, 0.67f, 0.28f) : Color.white;
            if (m.HasProperty("_Color")) m.SetColor("_Color", colour);
            if ((glow || lamp) && m.HasProperty("_EmissionColor"))
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", colour * 1.8f);
            }
            return m;
        }

        // A repeating surface picture, with smaller copies for the distance (mipmaps) so it doesn't flicker.
        private static Texture2D LoadSurface(string name)
        {
            byte[] data = Util.ReadAsset("Reforge_" + name + ".jpg");
            var tex = new Texture2D(2, 2, TextureFormat.RGB24, true);
            if (data == null || !ImageConversion.LoadImage(tex, data))
                throw new Exception("picture Reforge_" + name + ".jpg is missing from the mod");
            tex.name = "TheGodsForgotten_Reforge_" + name;
            tex.wrapMode = TextureWrapMode.Repeat;
            return tex;
        }

        // The game swaps between a new, worn and broken look as a piece takes damage. We have one look for all three.
        private static void SetUpWear(WearNTear wear, GameObject model)
        {
            wear.m_new = wear.m_worn = wear.m_broken = model;
            wear.m_wet = null;
            wear.m_snow = wear.m_snowWorn = wear.m_snowBroken = null;
            wear.m_fragmentRoots = new GameObject[0];
            wear.m_nonSolidRenderers = new List<Renderer>();
        }

        private static void SetUpStation(GameObject go, CraftingStation workbench)
        {
            Sprite icon = Util.LoadSprite("Reforge_icon.png");

            Piece piece = go.GetComponent<Piece>();
            piece.m_name = StationName;
            piece.m_description = "Pay a few materials to roll the quality of your gear again.";
            piece.m_icon = icon;
            piece.m_category = Piece.PieceCategory.Crafting;
            piece.m_usage = Piece.UsageTagFlags.Crafting;
            piece.m_craftingStation = workbench;   // must be built near a workbench
            piece.m_comfort = 0;
            piece.m_comfortObject = null;
            piece.m_enabled = Usable;

            CraftingStation station = go.GetComponent<CraftingStation>();
            station.m_name = StationName;
            station.m_icon = icon;
            station.m_craftRequireRoof = NeedsRoof.Value;
            station.m_craftRequireFire = false;
            station.m_showBasicRecipies = false;
            station.m_canRepair = false;
            station.m_useDistance = 2.6f;
            station.m_areaMarker = null;
            station.m_effectAreaCollider = null;
            station.m_haveFireObject = null;
            station.m_roofCheckPoint = AddPoint(go, "RoofCheck", new Vector3(0f, 1.5f, 0.2f));
            station.m_connectionPoint = AddPoint(go, "ConnectionPoint", new Vector3(0f, 1.25f, 0f));

            // The game switches this object on while you use the station: a blue light over the runes.
            Transform glow = AddPoint(go, "RuneLight", new Vector3(0f, 1.6f, 0.15f));
            var light = glow.gameObject.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(0.47f, 0.86f, 1f);
            light.range = 3f;
            light.intensity = 1.5f;
            light.shadows = LightShadows.None;
            glow.gameObject.SetActive(false);
            station.m_inUseObject = glow.gameObject;
        }

        private static Transform AddPoint(GameObject go, string name, Vector3 pos)
        {
            var t = new GameObject(name).transform;
            t.SetParent(go.transform, false);
            t.localPosition = pos;
            return t;
        }

        // ---------------------------------------------------------------- adding it to the hammer

        // Runs whenever the game's lists are (re)made. The hammer's list only gets our piece once.
        private static void AddToHammer()
        {
            ObjectDB db = ObjectDB.instance;
            if (_prefab == null || db == null || db.m_items == null || db.m_items.Count == 0) return;
            // Also when the feature is off: taking down a station gives back what's in this list, and without this
            // it would be the workbench's.
            _prefab.GetComponent<Piece>().m_resources = ParseCost(db, BuildCost.Value);
            if (!Usable) return;
            GameObject hammer = db.GetItemPrefab("Hammer");
            ItemDrop drop = hammer != null ? hammer.GetComponent<ItemDrop>() : null;
            PieceTable table = drop != null ? drop.m_itemData.m_shared.m_buildPieces : null;
            if (table == null) return;
            if (!table.m_pieces.Contains(_prefab)) table.m_pieces.Add(_prefab);
        }

        private static Piece.Requirement[] ParseCost(ObjectDB db, string text)
        {
            var list = new List<Piece.Requirement>();
            foreach (string part in (text ?? "").Split(','))
            {
                if (part.Trim().Length == 0) continue;
                string[] kv = part.Split(':');
                int amount = 0;
                GameObject item = kv.Length == 2 && int.TryParse(kv[1].Trim(), out amount) ? db.GetItemPrefab(kv[0].Trim()) : null;
                ItemDrop drop = item != null ? item.GetComponent<ItemDrop>() : null;
                if (drop == null || amount <= 0)
                {
                    Plugin.Log.LogWarning("ReforgingStation: '" + part.Trim() + "' in BuildCost is not an item and amount, left out.");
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

            // Before the game indexes its objects by name, so ours is indexed with them.
            [HarmonyPatch(typeof(ZNetScene), "Awake")]
            [HarmonyPrefix]
            private static void SceneStart(ZNetScene __instance)
            {
                BuildPrefab(__instance);
                if (_prefab != null && !__instance.m_prefabs.Contains(_prefab)) __instance.m_prefabs.Add(_prefab);
            }

            [HarmonyPatch(typeof(ZNetScene), "Awake")]
            [HarmonyPostfix]
            private static void SceneReady() { AddToHammer(); }

            [HarmonyPatch(typeof(ObjectDB), "Awake")]
            [HarmonyPostfix]
            private static void ItemsReady() { AddToHammer(); }

            // The game only looks for newly unlocked pieces when you pick something up, so look once on arrival.
            [HarmonyPatch(typeof(Player), "OnSpawned")]
            [HarmonyPostfix]
            private static void Spawned(Player __instance)
            {
                if (__instance != Player.m_localPlayer || !Usable) return;
                AddToHammer();
                UpdateKnownRecipes.Invoke(__instance, null);
            }

            // A station that was built before the feature was switched off.
            [HarmonyPatch(typeof(CraftingStation), nameof(CraftingStation.Interact))]
            [HarmonyPrefix]
            private static bool Use(CraftingStation __instance, Humanoid user, bool repeat, ref bool __result)
            {
                if (Usable || !IsOurs(__instance)) return true;
                if (!repeat && user != null)
                    user.Message(MessageHud.MessageType.Center, "The Reforging Station is switched off in the config.");
                __result = false;
                return false;
            }
        }
    }
}
