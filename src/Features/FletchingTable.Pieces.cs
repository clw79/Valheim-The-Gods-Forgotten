using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Fletching Table, part 2: the five things you build.
    //
    // The table starts as a copy of the game's workbench and each upgrade as a copy of a workbench upgrade (the chopping
    // block). Those already have what we need: saving in the world, health and repairs, build sounds, and the scripts
    // CraftingStation and StationExtension. We take their look off and put our own model in.
    //
    // A world saves the names (TGF_FletchingTable and so on) and not the models, so the models can be swapped for
    // better ones later and everything already built changes with them. Never change the names.
    internal static partial class FletchingTable
    {
        internal const string TableName = "Fletching Table";
        private const string TablePrefab = "TGF_FletchingTable";
        private const string BaseTable = "piece_workbench";
        private const string BaseUpgrade = "piece_workbench_ext1";

        private class Upgrade
        {
            public string Prefab, Name, Setting, Model, Description;
            public Bounds[] Boxes;     // what you walk into
            public ConfigEntry<string> Cost;
            public GameObject Made;
        }

        // In the order the materials for them turn up. The game only counts them, so any order works.
        private static readonly Upgrade[] Upgrades =
        {
            new Upgrade { Prefab = "TGF_FletchingBowRack", Name = "Bow Rack", Setting = "BowRackCost", Model = "BowRack",
                Boxes = new[] { Box(0f, 1.7f, 1.5f, -0.38f, 0.26f) } },
            new Upgrade { Prefab = "TGF_FletchingToolStand", Name = "Fletcher's Tool Stand", Setting = "ToolStandCost", Model = "ToolStand",
                Boxes = new[] { Box(0f, 1.82f, 1.06f, -0.25f, 0.2f), Box(0f, 0.5f, 1.04f, -0.62f, -0.25f) } },
            new Upgrade { Prefab = "TGF_FletchingMarkingStation", Name = "Marking Station", Setting = "MarkingStationCost", Model = "MarkingStation",
                Boxes = new[] { Box(0f, 1.1f, 1.17f, -0.45f, 0.4f) } },
            new Upgrade { Prefab = "TGF_FletchingTarget", Name = "Practice Target", Setting = "TargetCost", Model = "Target",
                Boxes = new[] { Box(0f, 1.94f, 1.2f, -0.1f, 0.14f), Box(0f, 0.6f, 1.08f, -0.68f, -0.1f) } },
        };

        // A box as wide as "width" around the middle, from the floor-side height to the top and from the back to the front (metres).
        private static Bounds Box(float bottom, float top, float width, float back, float front)
        {
            return new Bounds(new Vector3(0f, (bottom + top) / 2f, (back + front) / 2f), new Vector3(width, top - bottom, front - back));
        }

        private static GameObject _table;
        private static bool _failed;

        private static void BindUpgrade(ConfigFile config, int index, string cost)
        {
            Upgrade u = Upgrades[index];
            u.Description = "Raises the level of a Fletching Table close by.";
            u.Cost = config.Bind(Section, u.Setting, cost, "What the " + u.Name + " costs to build, as Item:amount pairs (prefab names).");
        }

        // ---------------------------------------------------------------- making them

        private static void Build(ZNetScene scene)
        {
            if (_table != null || _failed) return;
            GameObject bench = scene.m_prefabs.Find(p => p != null && p.name == BaseTable);
            GameObject ext = scene.m_prefabs.Find(p => p != null && p.name == BaseUpgrade);
            if (bench == null || ext == null)
            {
                Plugin.Log.LogWarning("FletchingTable: " + (bench == null ? BaseTable : BaseUpgrade) + " not found, so the table can't be made.");
                return;
            }

            // Copies are kept under a switched-off object, so the game doesn't start them as if they were placed.
            var holder = new GameObject("TheGodsForgotten_FletchingTable");
            holder.SetActive(false);
            UnityEngine.Object.DontDestroyOnLoad(holder);
            try
            {
                var look = new LookMaker(scene, bench);
                CraftingStation workbench = bench.GetComponent<CraftingStation>();

                GameObject table = Copy(bench, holder, TablePrefab);
                look.AddModel(table, "Table", Box(0f, 0.94f, 1.72f, -0.5f, 0.5f));
                SetUpPiece(table, TableName, "Table", "Makes all arrows and bolts, except the simplest ones.", workbench);
                SetUpStation(table);
                foreach (Upgrade u in Upgrades)
                {
                    u.Made = Copy(ext, holder, u.Prefab);
                    look.AddModel(u.Made, u.Model, u.Boxes);
                    SetUpPiece(u.Made, u.Name, u.Model, u.Description, workbench);
                    u.Made.GetComponent<Piece>().m_isUpgrade = true;   // the arrow in the build menu
                    StationExtension e = u.Made.GetComponent<StationExtension>();
                    e.m_craftingStation = table.GetComponent<CraftingStation>();
                    e.m_maxStationDistance = UpgradeDistance.Value;
                    e.m_stack = false;   // two bow racks count once
                    e.m_connectionOffset = new Vector3(0f, 1f, 0f);
                }
                _table = table;   // last: everything else checks this one
            }
            catch (Exception ex)
            {
                _failed = true;
                foreach (Upgrade u in Upgrades) u.Made = null;
                UnityEngine.Object.DestroyImmediate(holder);
                Plugin.Log.LogError("FletchingTable: making the table failed.\n" + ex);
            }
        }

        // A copy with only the scripts we need: no look, no boxes to walk into, nothing else.
        private static GameObject Copy(GameObject from, GameObject holder, string name)
        {
            GameObject go = UnityEngine.Object.Instantiate(from, holder.transform, false);
            go.name = name;
            for (int i = go.transform.childCount - 1; i >= 0; i--)
                UnityEngine.Object.DestroyImmediate(go.transform.GetChild(i).gameObject);
            foreach (Component c in go.GetComponents<Component>())
                if (!(c is Transform) && !(c is ZNetView) && !(c is Piece) && !(c is WearNTear) && !(c is CraftingStation) && !(c is StationExtension))
                    UnityEngine.Object.DestroyImmediate(c);
            return go;
        }

        private static void SetUpPiece(GameObject go, string name, string model, string description, CraftingStation workbench)
        {
            Piece piece = go.GetComponent<Piece>();
            piece.m_name = name;
            piece.m_description = description;
            piece.m_icon = Util.LoadSprite("Fletch_" + model + "_icon.png");
            piece.m_category = Piece.PieceCategory.Crafting;
            piece.m_craftingStation = workbench;   // must be built near a workbench
            piece.m_comfort = 0;
            piece.m_comfortObject = null;
        }

        private static void SetUpStation(GameObject go)
        {
            CraftingStation station = go.GetComponent<CraftingStation>();
            station.m_name = TableName;
            station.m_icon = go.GetComponent<Piece>().m_icon;
            station.m_craftRequireRoof = NeedsRoof.Value;
            station.m_craftRequireFire = false;
            station.m_showBasicRecipies = false;
            station.m_canRepair = false;   // there is nothing it could repair
            station.m_useDistance = 2.6f;
            station.m_areaMarker = null;
            station.m_effectAreaCollider = null;
            station.m_inUseObject = null;
            station.m_haveFireObject = null;
            station.m_roofCheckPoint = AddPoint(go, "RoofCheck", new Vector3(0f, 1.5f, 0f));
            station.m_connectionPoint = AddPoint(go, "ConnectionPoint", new Vector3(0f, 1f, 0f));
        }

        private static Transform AddPoint(GameObject go, string name, Vector3 pos)
        {
            Transform t = new GameObject(name).transform;
            t.SetParent(go.transform, false);
            t.localPosition = pos;
            return t;
        }

        // ---------------------------------------------------------------- the hammer

        // Runs whenever the game's lists are (re)made, and when a setting changes.
        private static void Refresh()
        {
            UpdateHammer();
            MoveRecipes();
        }

        private static void UpdateHammer()
        {
            ObjectDB db = ObjectDB.instance;
            if (_table == null || db == null || db.m_items == null || db.m_items.Count == 0) return;
            GameObject hammer = db.GetItemPrefab("Hammer");
            ItemDrop drop = hammer != null ? hammer.GetComponent<ItemDrop>() : null;
            PieceTable pieces = drop != null ? drop.m_itemData.m_shared.m_buildPieces : null;
            UpdatePiece(db, pieces, _table, TableCost);
            foreach (Upgrade u in Upgrades) UpdatePiece(db, pieces, u.Made, u.Cost);
        }

        private static void UpdatePiece(ObjectDB db, PieceTable pieces, GameObject go, ConfigEntry<string> cost)
        {
            // Also when the feature is off: taking a piece down gives back what is in this list.
            Piece piece = go.GetComponent<Piece>();
            piece.m_resources = ParseCost(db, cost);
            piece.m_enabled = Enabled.Value;
            if (pieces == null) return;
            if (!Enabled.Value) pieces.m_pieces.Remove(go);
            else if (!pieces.m_pieces.Contains(go)) pieces.m_pieces.Add(go);
        }

        private static Piece.Requirement[] ParseCost(ObjectDB db, ConfigEntry<string> cost)
        {
            var list = new List<Piece.Requirement>();
            foreach (string part in (cost.Value ?? "").Split(','))
            {
                if (part.Trim().Length == 0) continue;
                string[] kv = part.Split(':');
                int amount = 0;
                GameObject item = kv.Length == 2 && int.TryParse(kv[1].Trim(), out amount) ? db.GetItemPrefab(kv[0].Trim()) : null;
                ItemDrop drop = item != null ? item.GetComponent<ItemDrop>() : null;
                if (drop == null || amount <= 0)
                {
                    Plugin.Log.LogWarning("FletchingTable: '" + part.Trim() + "' in " + cost.Definition.Key + " is not an item and amount, left out.");
                    continue;
                }
                list.Add(new Piece.Requirement { m_resItem = drop, m_amount = amount, m_recover = true });
            }
            return list.ToArray();
        }

        [HarmonyPatch]
        private static class Patches
        {
            private static readonly System.Reflection.MethodInfo UpdateKnownRecipes =
                AccessTools.Method(typeof(Player), "UpdateKnownRecipesList");

            // Before the game indexes its objects by name, so ours are indexed with them.
            [HarmonyPatch(typeof(ZNetScene), "Awake")]
            [HarmonyPrefix]
            private static void SceneStart(ZNetScene __instance)
            {
                Build(__instance);
                if (_table == null) return;
                AddTo(__instance, _table);
                foreach (Upgrade u in Upgrades) AddTo(__instance, u.Made);
            }

            private static void AddTo(ZNetScene scene, GameObject go)
            {
                if (!scene.m_prefabs.Contains(go)) scene.m_prefabs.Add(go);
            }

            [HarmonyPatch(typeof(ZNetScene), "Awake")]
            [HarmonyPostfix]
            private static void SceneReady() { Refresh(); }

            [HarmonyPatch(typeof(ObjectDB), "Awake")]
            [HarmonyPostfix]
            [HarmonyPriority(Priority.Last)]   // after mods that add their arrows here
            private static void ItemsReady() { Refresh(); }

            [HarmonyPatch(typeof(ObjectDB), nameof(ObjectDB.CopyOtherDB))]
            [HarmonyPostfix]
            [HarmonyPriority(Priority.Last)]
            private static void ItemsCopied() { Refresh(); }

            // The game only looks for newly unlocked pieces when you pick something up, so look once on arrival.
            [HarmonyPatch(typeof(Player), "OnSpawned")]
            [HarmonyPostfix]
            private static void Spawned(Player __instance)
            {
                if (__instance != Player.m_localPlayer) return;
                Refresh();
                UpdateKnownRecipes.Invoke(__instance, null);
            }

            // Before the game fills the crafting list.
            [HarmonyPatch(typeof(InventoryGui), nameof(InventoryGui.Show))]
            [HarmonyPrefix]
            private static void Opening()
            {
                try { MoveRecipes(); }
                catch (Exception ex) { Plugin.Log.LogError("FletchingTable: moving the recipes failed.\n" + ex); }
            }

            // A table that was built before the feature was switched off.
            [HarmonyPatch(typeof(CraftingStation), nameof(CraftingStation.Interact))]
            [HarmonyPrefix]
            private static bool Use(CraftingStation __instance, Humanoid user, bool repeat, ref bool __result)
            {
                if (Enabled.Value || __instance.m_name != TableName) return true;
                if (!repeat && user != null) user.Message(MessageHud.MessageType.Center, "The Fletching Table is switched off in the config.");
                __result = false;
                return false;
            }
        }
    }
}
