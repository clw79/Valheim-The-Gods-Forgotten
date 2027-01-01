using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Runic Imbuing Table, part 4: the thing you build.
    //
    // Made the same way as the Reforging Station (see ReforgingStation.Piece.cs): a copy of the game's workbench, which
    // already saves in the world, takes damage and can be used with E, with its look replaced by ours.
    //
    // The finished model is the bundle src/Assets/tgf_runicimbuingtable, loaded by StationModel. The simple one
    // (imbuingtable.obj) is used when DetailedModel is off or the finished one can't be loaded. A world saves the name
    // TGF_RunicImbuingTable and not the model, so tables already built change their look by themselves. Never change the
    // name.
    internal static partial class ImbuingTable
    {
        private const string PrefabName = "TGF_RunicImbuingTable";
        internal const string TableName = "Runic Imbuing Table";
        private const string BasePiece = "piece_workbench";
        private const int PieceLayer = 10;   // the game's "piece" layer: solid, and the hammer can aim at it

        private static GameObject _prefab;
        private static bool _failed;

        private static bool IsOurs(CraftingStation station) { return station != null && station.m_name == TableName; }

        private static void BuildPrefab(ZNetScene scene)
        {
            if (_prefab != null || _failed) return;
            GameObject bench = scene.m_prefabs.Find(p => p != null && p.name == BasePiece);
            if (bench == null)
            {
                Plugin.Log.LogWarning("ImbuingTable: " + BasePiece + " not found, so the table can't be made.");
                return;
            }

            // Copies are kept under a switched-off object, so the game doesn't start them as if they were placed.
            var holder = new GameObject("TheGodsForgotten_ImbuingTable");
            holder.SetActive(false);
            UnityEngine.Object.DontDestroyOnLoad(holder);
            try
            {
                GameObject go = UnityEngine.Object.Instantiate(bench, holder.transform, false);
                go.name = PrefabName;
                Material baseMaterial = ReforgingStation.PieceMaterial(go);

                // Keep the four scripts we need, remove the look and everything else.
                for (int i = go.transform.childCount - 1; i >= 0; i--)
                    UnityEngine.Object.DestroyImmediate(go.transform.GetChild(i).gameObject);
                foreach (Component c in go.GetComponents<Component>())
                    if (!(c is Transform) && !(c is ZNetView) && !(c is Piece) && !(c is WearNTear) && !(c is CraftingStation))
                        UnityEngine.Object.DestroyImmediate(c);

                Look look = MakeLook(go, baseMaterial);
                ReforgingStation.SetUpWear(go.GetComponent<WearNTear>(), look.Model);
                SetUpTable(go, bench.GetComponent<CraftingStation>(), look);
                _prefab = go;
            }
            catch (Exception ex)
            {
                _failed = true;
                UnityEngine.Object.DestroyImmediate(holder);
                Plugin.Log.LogError("ImbuingTable: making the table failed.\n" + ex);
            }
        }

        private class Look
        {
            public GameObject Model;
            // Where the beam from an upgrade ends, and where the blue light over the rune disc is.
            public Vector3 Connection = new Vector3(0f, 1.1f, 0f), Runes = new Vector3(0f, 1.4f, 0.1f);
        }

        private static Look MakeLook(GameObject go, Material baseMaterial)
        {
            if (DetailedModel.Value)
            {
                try
                {
                    StationModel made = StationModel.Load("tgf_runicimbuingtable", PrefabName, go, baseMaterial, new Color(0.47f, 0.86f, 1f));
                    return new Look
                    {
                        Model = made.Model,
                        Connection = made.Place("ConnectionPoint"),
                        Runes = made.Place("RuneCenter") + Vector3.up * 0.35f,
                    };
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning("ImbuingTable: the detailed model can't be used, so the simple one is.\n" + ex);
                    StationModel.Clear(go);
                }
            }
            return new Look { Model = MakeModel(go.transform, baseMaterial) };
        }

        private static GameObject MakeModel(Transform parent, Material baseMaterial)
        {
            List<string> names;
            Mesh mesh = ObjMesh.Load("imbuingtable", out names);
            if (mesh == null) throw new Exception("the table's model is missing from the mod");
            mesh.name = PrefabName;

            var model = new GameObject("New");
            model.layer = PieceLayer;
            model.transform.SetParent(parent, false);
            model.AddComponent<MeshFilter>().sharedMesh = mesh;
            var materials = new Material[names.Count];
            for (int i = 0; i < materials.Length; i++) materials[i] = MakeMaterial(names[i], baseMaterial);
            model.AddComponent<MeshRenderer>().sharedMaterials = materials;

            // Boxes to walk into and aim at: the table and the three standing stones.
            ReforgingStation.AddBox(model, new Vector3(0f, 0.45f, 0f), new Vector3(1.9f, 0.9f, 1.18f));
            ReforgingStation.AddBox(model, new Vector3(0f, 1.2f, -0.72f), new Vector3(0.52f, 2.4f, 0.28f));
            ReforgingStation.AddBox(model, new Vector3(-0.86f, 0.95f, -0.6f), new Vector3(0.56f, 1.9f, 0.36f));
            ReforgingStation.AddBox(model, new Vector3(0.86f, 1f, -0.6f), new Vector3(0.56f, 2f, 0.36f));
            return model;
        }

        private static Material MakeMaterial(string name, Material baseMaterial)
        {
            var m = new Material(baseMaterial) { name = "TheGodsForgotten_Imbue_" + name };
            bool glow = name == "glow";
            // Our model has its own picture placement, so the workbench's bump and shine pictures would land wrong.
            foreach (string slot in new[] { "_BumpMap", "_MetallicTex", "_MetallicGlossMap" })
                if (m.HasProperty(slot)) m.SetTexture(slot, slot == "_BumpMap" ? null : Texture2D.blackTexture);
            if (m.HasProperty("_MainTex"))
            {
                Texture2D picture = Texture2D.whiteTexture;
                if (!glow)
                {
                    picture = Util.LoadTexture(name == "iron" ? "Reforge_iron.jpg" : "Imbue_stone.jpg");
                    if (picture == null) throw new Exception("the picture for " + name + " is missing from the mod");
                    picture.wrapMode = TextureWrapMode.Repeat;
                }
                m.SetTexture("_MainTex", picture);
                m.SetTextureScale("_MainTex", Vector2.one);
                m.SetTextureOffset("_MainTex", Vector2.zero);
            }
            Color colour = glow ? new Color(0.47f, 0.86f, 1f) : Color.white;
            if (m.HasProperty("_Color")) m.SetColor("_Color", colour);
            if (glow && m.HasProperty("_EmissionColor"))
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", colour * 1.8f);
            }
            return m;
        }

        private static void SetUpTable(GameObject go, CraftingStation workbench, Look look)
        {
            Sprite icon = Util.LoadSprite("Imbue_icon.png");

            Piece piece = go.GetComponent<Piece>();
            piece.m_name = TableName;
            piece.m_description = "Turn trophies into Runic Essence and use it to put random enchantments on your gear.";
            piece.m_icon = icon;
            piece.m_category = Piece.PieceCategory.Crafting;
            piece.m_usage = Piece.UsageTagFlags.Crafting;
            piece.m_craftingStation = workbench;   // must be built near a workbench
            piece.m_comfort = 0;
            piece.m_comfortObject = null;
            piece.m_enabled = Enabled.Value;

            CraftingStation station = go.GetComponent<CraftingStation>();
            station.m_name = TableName;
            station.m_icon = icon;
            station.m_craftRequireRoof = NeedsRoof.Value;
            station.m_craftRequireFire = false;
            station.m_showBasicRecipies = false;
            station.m_canRepair = false;
            station.m_useDistance = 2.6f;
            station.m_areaMarker = null;
            station.m_effectAreaCollider = null;
            station.m_haveFireObject = null;
            station.m_roofCheckPoint = ReforgingStation.AddPoint(go, "RoofCheck", new Vector3(0f, 1.5f, 0.2f));
            station.m_connectionPoint = ReforgingStation.AddPoint(go, "ConnectionPoint", look.Connection);

            // The game switches this on while you use the table: a blue light over the rune disc.
            GameObject runes = ReforgingStation.AddPoint(go, "RuneLight", look.Runes).gameObject;
            var light = runes.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(0.47f, 0.86f, 1f);
            light.range = 3.5f;
            light.intensity = 1.6f;
            light.shadows = LightShadows.None;
            runes.SetActive(false);
            station.m_inUseObject = runes;
        }

        // Runs whenever the game's lists are (re)made. The hammer's list only gets our piece once.
        private static void AddToHammer()
        {
            ObjectDB db = ObjectDB.instance;
            if (_prefab == null || db == null || db.m_items == null || db.m_items.Count == 0) return;
            // Also when the feature is off: taking down a table gives back what's in this list.
            var needs = new List<Piece.Requirement>();
            foreach (Cost c in ParseCost(BuildCost.Value, "BuildCost"))
                needs.Add(new Piece.Requirement { m_resItem = c.Item, m_amount = c.Amount, m_recover = true });
            _prefab.GetComponent<Piece>().m_resources = needs.ToArray();
            if (!Enabled.Value) return;
            GameObject hammer = db.GetItemPrefab("Hammer");
            ItemDrop drop = hammer != null ? hammer.GetComponent<ItemDrop>() : null;
            PieceTable table = drop != null ? drop.m_itemData.m_shared.m_buildPieces : null;
            if (table != null && !table.m_pieces.Contains(_prefab)) table.m_pieces.Add(_prefab);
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
                if (__instance != Player.m_localPlayer || !Enabled.Value) return;
                AddToHammer();
                UpdateKnownRecipes.Invoke(__instance, null);
            }

            // A table that was built before the feature was switched off.
            [HarmonyPatch(typeof(CraftingStation), nameof(CraftingStation.Interact))]
            [HarmonyPrefix]
            private static bool Use(CraftingStation __instance, Humanoid user, bool repeat, ref bool __result)
            {
                if (Enabled.Value || !IsOurs(__instance)) return true;
                if (!repeat && user != null)
                    user.Message(MessageHud.MessageType.Center, "The Runic Imbuing Table is switched off in the config.");
                __result = false;
                return false;
            }
        }
    }
}
