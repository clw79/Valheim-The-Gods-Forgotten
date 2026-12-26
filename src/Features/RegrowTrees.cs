using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: a tree you cut down grows back, as long as you leave its stump in the ground.
    // Stump -> sapling -> the same tree again. (Based on RegrowTrees from Realms Reforged.)
    //
    // How the game works:
    //  - A standing tree is a TreeBase. When it is felled, TreeBase.SpawnLog makes the falling log and
    //    puts the stump (TreeBase.m_stubPrefab) where the tree stood. The game never touches it again.
    //  - Everything placed in the world has a ZDO: a small record that is saved with the world and
    //    shared with other players. Removing the stump removes its record too.
    //  - A sapling is a Plant. Plant.SUpdate looks at it every 10 seconds: UpdateHealth decides whether
    //    it can grow there, GetGrowTime how long it takes, and Grow swaps it for a tree.
    //
    // What this feature does:
    //  1. Stump: every stump gets a small RegrowStump script. The tree's name, its size and the time it
    //     was cut are written on the stump's record. Time is world time, so sleeping counts, and so does
    //     time spent somewhere else.
    //  2. Sapling: after StumpDays the stump is swapped for that tree's own sapling, and the notes move
    //     to the sapling's record.
    //  3. Tree: three patches on Plant act only on saplings with our notes: they grow in SaplingDays, are
    //     not stopped by the crowding rules planted saplings have (a tree already stood there), and turn
    //     into the tree that was cut, at its old size. Saplings you plant yourself don't change.
    // Only the player whose game runs that part of the world makes the swap, so it happens once.
    [Feature(490)]
    internal static class RegrowTrees
    {
        private const string Section = "RegrowTrees";

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<float> StumpDays;
        internal static ConfigEntry<float> SaplingDays;
        internal static ConfigEntry<float> RandomVariance;
        internal static ConfigEntry<bool> OldStumps;
        internal static ConfigEntry<float> BlockRadius;
        internal static ConfigEntry<string> ExcludedTrees;
        internal static ConfigEntry<string> StandInSaplings;

        // The notes on the stump's and the sapling's record. Saved in worlds: don't rename.
        internal const string KeyTree = "TGF_RegrowTree";      // prefab name of the tree that was cut
        internal const string KeyCut = "TGF_RegrowCut";        // world time in seconds when the countdown began
        internal const string KeyFactor = "TGF_RegrowFactor";  // this stump's random speed, 1 = exact
        internal const string KeyScale = "TGF_RegrowScale";    // size of the tree that was cut

        // Stump prefab name -> trees that leave it, and tree prefab name -> its sapling's prefab name.
        internal static readonly Dictionary<string, List<string>> StumpToTrees = new Dictionary<string, List<string>>();
        private static readonly Dictionary<string, string> TreeToSapling = new Dictionary<string, string>();

        // The tree being felled right now; only set while TreeBase.SpawnLog runs.
        internal static string FallingTree;
        internal static float FallingScale;

        private static readonly List<Piece> NearPieces = new List<Piece>();
        private static readonly RaycastHit[] Above = new RaycastHit[16];
        private static int _pieceMask;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Turn the RegrowTrees feature on or off. When on, a stump left in the ground turns into a sapling " +
                "and then into the same tree again. Remove the stump to stop it.");
            StumpDays = config.Bind(Section, "StumpDays", 3f,
                new ConfigDescription("In-game days (one is about 30 real minutes, and sleeping counts) until the " +
                    "stump turns into a sapling. Changes also apply to stumps already waiting.",
                    new AcceptableValueRange<float>(0.01f, 100f)));
            SaplingDays = config.Bind(Section, "SaplingDays", 2f,
                new ConfigDescription("In-game days until that sapling is a full tree. 0 = no sapling, the tree " +
                    "comes straight back after StumpDays. Trees that have no sapling (such as swamp trees) stay " +
                    "a stump for StumpDays + SaplingDays. Saplings you plant yourself are not affected.",
                    new AcceptableValueRange<float>(0f, 100f)));
            RandomVariance = config.Bind(Section, "RandomVariance", 0.25f,
                new ConfigDescription("How much the time differs per stump, so a cleared forest doesn't come back " +
                    "all at once. 0.25 = up to 25% sooner or later, 0 = exact. Set when a stump starts counting.",
                    new AcceptableValueRange<float>(0f, 0.9f)));
            OldStumps = config.Bind(Section, "OldStumps", true,
                "Stumps from before this feature also grow back, counting from the first time you come near them.");
            BlockRadius = config.Bind(Section, "BlockRadius", 2f,
                new ConfigDescription("Nothing grows while a building piece, a planted crop or a player is within " +
                    "this many metres, or while there is a roof or floor above. It waits until the spot is free. " +
                    "0 = never wait.",
                    new AcceptableValueRange<float>(0f, 10f)));
            ExcludedTrees = config.Bind(Section, "ExcludedTrees", "",
                "Trees that never grow back, separated by commas. The start of a name is enough: \"SwampTree\" " +
                "covers every swamp tree. Names: Beech, Birch, Oak, FirTree, Pinetree, SwampTree, YggaShoot...");
            StandInSaplings = config.Bind(Section, "StandInSaplings", "Birch1_aut:Birch1,Birch2_aut:Birch2",
                "Trees without a sapling of their own that borrow another tree's, written Tree:OtherTree. They " +
                "still grow into the right tree. Default: autumn birches use the birch sapling.");

            Plugin.Harmony.PatchAll(typeof(ZNetSceneAwakePatch));
            Plugin.Harmony.PatchAll(typeof(SpawnLogPatch));
            Plugin.Harmony.PatchAll(typeof(PlantHealthPatch));
            Plugin.Harmony.PatchAll(typeof(PlantGrowTimePatch));
            Plugin.Harmony.PatchAll(typeof(PlantGrowPatch));
        }

        // ---------------------------------------------------------------- shared helpers

        internal static bool TreeAllowed(string tree)
        {
            foreach (string raw in ExcludedTrees.Value.Split(','))
            {
                string name = raw.Trim();
                if (name.Length > 0 && tree.StartsWith(name, StringComparison.OrdinalIgnoreCase)) return false;
            }
            return true;
        }

        internal static double DaySeconds()
        {
            return EnvMan.instance != null && EnvMan.instance.m_dayLengthSec > 0 ? EnvMan.instance.m_dayLengthSec : 1800.0;
        }

        // The sapling to show for a tree, or null if it has none or saplings are switched off.
        internal static GameObject SaplingFor(string tree)
        {
            if (SaplingDays.Value <= 0f) return null;
            string sapling;
            if (!TreeToSapling.TryGetValue(tree, out sapling))
            {
                foreach (string raw in StandInSaplings.Value.Split(','))
                {
                    string[] pair = raw.Split(':');
                    if (pair.Length == 2 && string.Equals(pair[0].Trim(), tree, StringComparison.OrdinalIgnoreCase))
                        TreeToSapling.TryGetValue(pair[1].Trim(), out sapling);
                }
            }
            return sapling != null ? ZNetScene.instance.GetPrefab(sapling) : null;
        }

        // Is something in the way? Other regrowing saplings don't count, or two trees that stood
        // close together would wait for each other forever.
        internal static bool IsBlocked(GameObject self)
        {
            float radius = BlockRadius.Value;
            if (radius <= 0f) return false;
            Vector3 pos = self.transform.position;

            if (_pieceMask == 0) _pieceMask = LayerMask.GetMask("piece");
            int hits = Physics.RaycastNonAlloc(pos + Vector3.up * 0.1f, Vector3.up, Above, 30f, _pieceMask);
            for (int i = 0; i < hits; i++)
                if (Above[i].collider.GetComponentInParent<Plant>() == null) return true;   // a roof or floor

            NearPieces.Clear();
            Piece.GetAllPiecesInRadius(pos, radius, NearPieces);
            foreach (Piece piece in NearPieces)
            {
                if (piece.gameObject == self) continue;
                if (piece.GetComponent<Plant>() != null && NotedTree(piece.GetComponent<ZNetView>()) != null) continue;
                return true;
            }
            return false;
        }

        internal static bool PlayerInTheWay(Vector3 pos)
        {
            return BlockRadius.Value > 0f && Player.IsPlayerInRange(pos, BlockRadius.Value);
        }

        // The tree noted on an object's record, or null if it isn't one of ours.
        private static string NotedTree(ZNetView view)
        {
            if (view == null || !view.IsValid()) return null;
            string tree = view.GetZDO().GetString(KeyTree, "");
            return tree.Length > 0 ? tree : null;
        }

        internal static GameObject SpawnTree(GameObject prefab, Vector3 pos, Quaternion rot, float scale)
        {
            GameObject tree = UnityEngine.Object.Instantiate(prefab, pos, rot);
            ZNetView view = tree.GetComponent<ZNetView>();
            if (view != null) view.SetLocalScale(new Vector3(scale, scale, scale));
            TreeBase treeBase = tree.GetComponent<TreeBase>();
            if (treeBase != null) treeBase.Grow();   // the game's own "tree pops up" animation
            return tree;
        }

        // ---------------------------------------------------------------- stumps

        // When a world loads: find out which stump belongs to which tree and which sapling grows it,
        // and put our script on every stump prefab, so each stump in the world has it.
        [HarmonyPatch(typeof(ZNetScene), "Awake")]
        private static class ZNetSceneAwakePatch
        {
            [HarmonyPriority(Priority.Last)]
            private static void Postfix(ZNetScene __instance)
            {
                StumpToTrees.Clear();
                TreeToSapling.Clear();
                foreach (GameObject prefab in __instance.m_prefabs)
                {
                    if (prefab == null) continue;

                    TreeBase tree = prefab.GetComponent<TreeBase>();
                    if (tree != null && tree.m_stubPrefab != null)
                    {
                        string stump = tree.m_stubPrefab.name;
                        List<string> trees;
                        if (!StumpToTrees.TryGetValue(stump, out trees))
                            StumpToTrees[stump] = trees = new List<string>();
                        trees.Add(prefab.name);

                        AddScript(tree.m_stubPrefab);             // the one a felled tree leaves
                        AddScript(__instance.GetPrefab(stump));   // the one loaded from a saved world
                    }

                    Plant plant = prefab.GetComponent<Plant>();
                    if (plant != null && plant.m_grownPrefabs != null)
                        foreach (GameObject grown in plant.m_grownPrefabs)
                            if (grown != null && grown.GetComponent<TreeBase>() != null && !TreeToSapling.ContainsKey(grown.name))
                                TreeToSapling[grown.name] = prefab.name;
                }
                Plugin.Log.LogInfo("RegrowTrees: " + StumpToTrees.Count + " kinds of stump, " +
                                   TreeToSapling.Count + " trees with a sapling.");
            }

            private static void AddScript(GameObject stump)
            {
                if (stump != null && stump.GetComponent<RegrowStump>() == null) stump.AddComponent<RegrowStump>();
            }
        }

        // Remember which tree is falling while the game puts its stump down.
        [HarmonyPatch(typeof(TreeBase), "SpawnLog")]
        private static class SpawnLogPatch
        {
            private static void Prefix(TreeBase __instance)
            {
                FallingTree = Utils.GetPrefabName(__instance.gameObject);
                FallingScale = __instance.transform.localScale.x;
            }

            private static void Finalizer()
            {
                FallingTree = null;
            }
        }

        // ---------------------------------------------------------------- saplings

        // A regrowing sapling is healthy unless something was built on its spot.
        [HarmonyPatch(typeof(Plant), "UpdateHealth")]
        private static class PlantHealthPatch
        {
            private static void Postfix(Plant __instance, ZNetView ___m_nview, ref Plant.Status ___m_status)
            {
                if (!Enabled.Value || NotedTree(___m_nview) == null) return;
                ___m_status = IsBlocked(__instance.gameObject) ? Plant.Status.NoSpace : Plant.Status.Healthy;
            }
        }

        [HarmonyPatch(typeof(Plant), "GetGrowTime")]
        private static class PlantGrowTimePatch
        {
            private static void Postfix(ZNetView ___m_nview, ref float __result)
            {
                if (!Enabled.Value || NotedTree(___m_nview) == null) return;
                float factor = ___m_nview.GetZDO().GetFloat(KeyFactor, 1f);
                __result = (float)(SaplingDays.Value * DaySeconds() * factor);
            }
        }

        // The game would pick a random tree and size for this sapling; put the old tree back instead.
        [HarmonyPatch(typeof(Plant), "Grow")]
        private static class PlantGrowPatch
        {
            private static bool Prefix(Plant __instance, ZNetView ___m_nview, Plant.Status ___m_status, ref GameObject __result)
            {
                if (!Enabled.Value) return true;
                string name = NotedTree(___m_nview);
                if (name == null) return true;

                // Blocked: just wait. The game itself would destroy a sapling that has no room.
                __result = null;
                if (___m_status != Plant.Status.Healthy) return false;

                GameObject prefab = ZNetScene.instance.GetPrefab(name);
                if (prefab == null) return true;   // a tree from a mod that is gone

                Vector3 pos = __instance.transform.position;
                if (PlayerInTheWay(pos)) return false;   // tried again in 10 seconds

                Quaternion rot = __instance.transform.rotation;
                float scale = ___m_nview.GetZDO().GetFloat(KeyScale, 1f);
                __result = SpawnTree(prefab, pos, rot, scale);
                ___m_nview.Destroy();
                __instance.m_growEffect.Create(pos, rot, null, scale);
                return false;
            }
        }
    }

    // Sits on every tree stump and counts down.
    internal class RegrowStump : MonoBehaviour
    {
        private const float CheckInterval = 10f;

        private ZNetView _nview;
        private string _tree;
        private float _scale;

        // Awake runs in the middle of TreeBase.SpawnLog when a tree has just been felled, so this is the
        // moment to pick up which tree it was. For a stump loaded from the save there is none.
        private void Awake()
        {
            _tree = RegrowTrees.FallingTree;
            _scale = RegrowTrees.FallingScale;
        }

        private void Start()
        {
            _nview = GetComponent<ZNetView>();
            if (_nview == null || !_nview.IsValid()) return;
            if (_tree != null && _nview.IsOwner())
            {
                ZDO zdo = _nview.GetZDO();
                zdo.Set(RegrowTrees.KeyTree, _tree);
                zdo.Set(RegrowTrees.KeyScale, _scale);
                zdo.Set(RegrowTrees.KeyCut, (long)ZNet.instance.GetTimeSeconds());
            }
            InvokeRepeating("Check", UnityEngine.Random.Range(2f, CheckInterval), CheckInterval);
        }

        private void Check()
        {
            if (!RegrowTrees.Enabled.Value || !_nview.IsValid() || !_nview.IsOwner()) return;
            if (ZNet.instance == null || ZNetScene.instance == null) return;

            ZDO zdo = _nview.GetZDO();
            double now = ZNet.instance.GetTimeSeconds();

            string tree = zdo.GetString(RegrowTrees.KeyTree, "");
            if (tree.Length == 0)
            {
                // Cut before this feature: the stump only tells which kind of tree it was.
                List<string> trees;
                if (!RegrowTrees.OldStumps.Value ||
                    !RegrowTrees.StumpToTrees.TryGetValue(Utils.GetPrefabName(gameObject), out trees)) return;
                tree = trees[UnityEngine.Random.Range(0, trees.Count)];
                zdo.Set(RegrowTrees.KeyTree, tree);
                zdo.Set(RegrowTrees.KeyScale, transform.localScale.x);
                zdo.Set(RegrowTrees.KeyCut, (long)now);
            }

            float factor = zdo.GetFloat(RegrowTrees.KeyFactor, 0f);
            if (factor <= 0f)
            {
                float v = RegrowTrees.RandomVariance.Value;
                factor = 1f + UnityEngine.Random.Range(-v, v);
                zdo.Set(RegrowTrees.KeyFactor, factor);
            }

            if (!RegrowTrees.TreeAllowed(tree)) return;
            GameObject treePrefab = ZNetScene.instance.GetPrefab(tree);
            if (treePrefab == null) return;   // a tree from a mod that is gone

            double day = RegrowTrees.DaySeconds() * factor;
            double saplingAt = zdo.GetLong(RegrowTrees.KeyCut, (long)now) + RegrowTrees.StumpDays.Value * day;
            double treeAt = saplingAt + RegrowTrees.SaplingDays.Value * day;
            GameObject sapling = RegrowTrees.SaplingFor(tree);
            if (now < (sapling != null ? saplingAt : treeAt)) return;
            if (RegrowTrees.IsBlocked(gameObject)) return;

            Vector3 pos = transform.position;
            Quaternion rot = transform.rotation;
            float scale = zdo.GetFloat(RegrowTrees.KeyScale, 1f);

            if (sapling == null || now >= treeAt)
            {
                // No sapling for this tree, or you were away so long that it has already grown up.
                if (RegrowTrees.PlayerInTheWay(pos)) return;
                CancelInvoke("Check");
                _nview.Destroy();
                RegrowTrees.SpawnTree(treePrefab, pos, rot, scale);
                return;
            }

            CancelInvoke("Check");
            _nview.Destroy();
            GameObject young = Instantiate(sapling, pos, rot);
            ZDO notes = young.GetComponent<ZNetView>().GetZDO();
            notes.Set(RegrowTrees.KeyTree, tree);
            notes.Set(RegrowTrees.KeyScale, scale);
            notes.Set(RegrowTrees.KeyFactor, factor);
            // The sapling's age counts from when it was due, not from when you came back to see it.
            notes.Set(ZDOVars.s_plantTime, (long)(saplingAt * 10000000.0));
        }
    }
}
