using System;
using System.Collections.Generic;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: 21 building pieces that the game's hammer lacks: upper half walls, triangle floors, roof edges, stone ramps,
    // a corner for the stone stairs, a drawer that stacks, and more.
    //
    // The pieces come from the mod MissingPieces by BentoG and OrianaVenture (WTFPL licence). That one needs the Jotunn
    // library to put them in the game; here it is done without it.
    //
    // How it works:
    //  - src/Assets/missing_pieces is that mod's asset bundle, unchanged. It holds the shapes, collision, snap points and
    //    icons. MissingPieces.Build.cs takes the pieces out and puts the game's own materials and sounds on them.
    //  - ZNetScene is the game's list of everything that can stand in a world. We add the pieces to it, so the game can
    //    save and load them.
    //  - PieceTable is the hammer's list. We put each piece next to the game's piece that it belongs with.
    //  - The pieces keep the names they have in the original mod, so a world built with that mod keeps them. For the same
    //    reason this feature does nothing while that mod is installed: two mods can't own the same name.
    [Feature(1040)]
    internal static partial class MissingPieces
    {
        private const string Section = "MissingPieces";
        private const string CostSection = "MissingPieces - Costs";
        private const string OriginalMod = "com.Bento.MissingPieces";

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<string> LeaveOut;
        internal static ConfigEntry<int> DrawerRows;

        private class Entry
        {
            internal string Name;         // saved in the world, so never change it
            internal string Word;         // its name and description in missing_pieces_words.txt
            internal string After;        // the piece it comes after on the hammer
            internal string DefaultCost;
            internal Piece.PieceCategory Tab;
            internal Piece.UsageTagFlags Tags;    // the build menu's filters
            internal ConfigEntry<string> Cost;
            internal GameObject Prefab;
            internal bool Spare;          // it could not be made, and Prefab only looks after the ones already in the world
            internal bool Stone { get { return Tab == Piece.PieceCategory.BuildingStonecutter; } }
        }

        private static readonly List<Entry> All = new List<Entry>();
        private static bool _built;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Turn the MissingPieces feature on or off. When on, the hammer has 21 more building pieces. " +
                "Pieces you already placed stay when this is off. Does nothing while the mod MissingPieces is installed.");
            LeaveOut = config.Bind(Section, "LeaveOut", "",
                "Pieces you don't want on the hammer, with commas between them, by the names in [" + CostSection + "]. " +
                "Ones you already placed stay. Example: roof_wood_2m, roof_darkwood_2m");
            DrawerRows = config.Bind(Section, "DrawerRows", 4,
                new ConfigDescription("Rows of 6 slots in the wooden drawer. With fewer rows than before, rows that still hold " +
                    "something stay until you empty them. Needs a restart.", new AcceptableValueRange<int>(1, 8)));

            const Piece.PieceCategory wood = Piece.PieceCategory.BuildingWorkbench, stone = Piece.PieceCategory.BuildingStonecutter;
            const Piece.UsageTagFlags wall = Piece.UsageTagFlags.Building | Piece.UsageTagFlags.Wall,
                floor = Piece.UsageTagFlags.Building | Piece.UsageTagFlags.Floor,
                stairs = Piece.UsageTagFlags.Building | Piece.UsageTagFlags.Stairs,
                roof = Piece.UsageTagFlags.Building | Piece.UsageTagFlags.Roof;

            Add("wood_wall_half_upper", "woodwallhalfupper", "wood_wall_half", wood, wall, "Wood:1");
            Add("wood_wall_quarter_upper", "woodwallquarterupper", "wood_wall_quarter", wood, wall, "Wood:1");
            Add("wood_floor_triangular1", "woodfloortriangular1", "wood_floor_1x1", wood, floor, "Wood:1");
            Add("wood_floor_triangular2", "woodfloortriangular2", "wood_floor_triangular1", wood, floor, "Wood:1");
            Add("wood_stair_1m", "woodstair1m", "wood_stair", wood, stairs, "Wood:1");
            Add("wood_finerstepladder", "finerstepladder", "wood_stepladder", wood, stairs, "Wood:3");
            Add("roof_wood_2m", "roofwood2m", "wood_roof", wood, roof, "Wood:2");
            Add("roof_wood_26_left", "leftwoodroof26triangular", "roof_wood_2m", wood, roof, "Wood:1");
            Add("roof_wood_26_right", "rightwoodroof26triangular", "roof_wood_26_left", wood, roof, "Wood:1");
            Add("roof_wood_45_left", "leftwoodroof45triangular", "wood_roof_45", wood, roof, "Wood:1");
            Add("roof_wood_45_right", "rightwoodroof45triangular", "roof_wood_45_left", wood, roof, "Wood:1");
            Add("roof_darkwood_2m", "roofdarkwood2m", "darkwood_roof", wood, roof, "Wood:2, Tar:1");
            Add("roof_darkwood_26_left", "leftdarkwoodroof26triangular", "roof_darkwood_2m", wood, roof, "Wood:1, Tar:1");
            Add("roof_darkwood_26_right", "rightdarkwoodroof26triangular", "roof_darkwood_26_left", wood, roof, "Wood:1, Tar:1");
            Add("roof_darkwood_45_left", "leftdarkwoodroof45triangular", "darkwood_roof_45", wood, roof, "Wood:1, Tar:1");
            Add("roof_darkwood_45_right", "rightdarkwoodroof45triangular", "roof_darkwood_45_left", wood, roof, "Wood:1, Tar:1");
            Add("stone_wall_1x1_triangular", "stonewall1x1triangular", "stone_wall_1x1", stone, wall, "Stone:2");
            Add("stone_wall_2x1_triangular", "stonewall2x1triangular", "stone_wall_2x1", stone, wall, "Stone:2");
            Add("stone_floor_1x1", "stonefloor1x1", "stone_floor_2x2", stone, floor, "Stone:2");
            Add("stone_stair_corner", "stonestaircorner", "stone_stair", stone, stairs, "Stone:6");
            Add(Drawer, "mpwoodendrawer", "piece_chest", Piece.PieceCategory.Furniture,
                Piece.UsageTagFlags.Storage | Piece.UsageTagFlags.Furniture, "FineWood:10, Iron:2, Coal:1");

            foreach (Entry e in All)
            {
                e.Cost = config.Bind(CostSection, e.Name, e.DefaultCost,
                    "What it costs, as item:amount with commas between them. You get all of it back when you take the piece down.");
                e.Cost.SettingChanged += (s, a) => UpdateHammer();
            }
            Enabled.SettingChanged += (s, a) => UpdateHammer();
            LeaveOut.SettingChanged += (s, a) => UpdateHammer();
            Plugin.Harmony.PatchAll(typeof(Patches));
        }

        private static void Add(string name, string word, string after, Piece.PieceCategory tab, Piece.UsageTagFlags tags, string cost)
        {
            All.Add(new Entry { Name = name, Word = "$piece_" + word, After = after, Tab = tab, Tags = tags, DefaultCost = cost });
        }

        private static bool OriginalInstalled { get { return Chainloader.PluginInfos.ContainsKey(OriginalMod); } }

        // ---------------------------------------------------------------- the hammer

        // Runs when the game's lists are (re)made and when a setting changes.
        private static void UpdateHammer()
        {
            ObjectDB db = ObjectDB.instance;
            if (!_built || db == null || db.m_items == null || db.m_items.Count == 0) return;
            GameObject hammer = db.GetItemPrefab("Hammer");
            ItemDrop drop = hammer != null ? hammer.GetComponent<ItemDrop>() : null;
            PieceTable table = drop != null ? drop.m_itemData.m_shared.m_buildPieces : null;

            var leftOut = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in (LeaveOut.Value ?? "").Split(',')) leftOut.Add(name.Trim());

            foreach (Entry e in All)
            {
                if (e.Prefab == null) continue;
                Piece piece = e.Prefab.GetComponent<Piece>();
                // Also for hidden pieces: taking one down gives back what is in this list.
                // A cost with a mistake in it is not used at all, or the piece would get cheaper. Without any cost it can't be built.
                Piece.Requirement[] cost = ReadCost(e, e.Cost.Value, db) ?? ReadCost(e, e.DefaultCost, db);
                piece.m_resources = cost ?? new Piece.Requirement[0];
                piece.m_enabled = Enabled.Value && cost != null && !e.Spare && !leftOut.Contains(e.Name);
                if (table == null) continue;
                table.m_pieces.Remove(e.Prefab);
                if (!piece.m_enabled) continue;
                int at = table.m_pieces.FindIndex(p => p != null && p.name == e.After);
                if (at >= 0) table.m_pieces.Insert(at + 1, e.Prefab);
                else table.m_pieces.Add(e.Prefab);
            }
        }

        // Null when the text is empty or any part of it is wrong.
        private static Piece.Requirement[] ReadCost(Entry e, string text, ObjectDB db)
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
                    Plugin.Log.LogWarning("MissingPieces: '" + part.Trim() + "' in the cost of " + e.Name + " is not an item and amount, so that cost is not used.");
                    return null;
                }
                list.Add(new Piece.Requirement { m_resItem = drop, m_amount = amount, m_recover = true });
            }
            return list.Count > 0 ? list.ToArray() : null;
        }

        [HarmonyPatch]
        private static class Patches
        {
            private static readonly System.Reflection.MethodInfo UpdateKnownRecipes =
                AccessTools.Method(typeof(Player), "UpdateKnownRecipesList");

            // Before the game indexes its objects by name, so ours are indexed with them. Also when the feature is off: the
            // game deletes saved objects it doesn't know, and that would delete what you built.
            [HarmonyPatch(typeof(ZNetScene), "Awake")]
            [HarmonyPrefix]
            private static void SceneStart(ZNetScene __instance)
            {
                if (OriginalInstalled)
                {
                    if (Enabled.Value) Plugin.Log.LogInfo("MissingPieces: the original mod is installed, so its pieces are used.");
                    return;
                }
                if (!_built)
                {
                    _built = true;
                    try { BuildAll(__instance); }
                    catch (Exception ex) { Plugin.Log.LogError("MissingPieces: the pieces could not be made.\n" + ex); }
                    MakeSpares(__instance);
                }
                // Two objects with one name would stop the game from loading, so a taken name is skipped.
                var taken = new HashSet<string>();
                foreach (GameObject p in __instance.m_prefabs) if (p != null) taken.Add(p.name);
                foreach (GameObject p in __instance.m_nonNetViewPrefabs) if (p != null) taken.Add(p.name);
                foreach (Entry e in All)
                {
                    if (e.Prefab == null || __instance.m_prefabs.Contains(e.Prefab)) continue;
                    if (taken.Add(e.Name)) __instance.m_prefabs.Add(e.Prefab);
                    else
                    {
                        Plugin.Log.LogWarning("MissingPieces: something else is already called " + e.Name + ", so ours is left out.");
                        e.Prefab = null;
                    }
                }
                AddWords(Localization.instance, Localization.instance.GetSelectedLanguage());
            }

            [HarmonyPatch(typeof(ZNetScene), "Awake")]
            [HarmonyPostfix]
            private static void SceneReady() { UpdateHammer(); }

            [HarmonyPatch(typeof(ObjectDB), "Awake")]
            [HarmonyPostfix]
            private static void ItemsReady() { UpdateHammer(); }

            [HarmonyPatch(typeof(ObjectDB), nameof(ObjectDB.CopyOtherDB))]
            [HarmonyPostfix]
            private static void ItemsCopied() { UpdateHammer(); }

            // The game only looks for newly unlocked pieces when you pick something up, so look once on arrival.
            [HarmonyPatch(typeof(Player), "OnSpawned")]
            [HarmonyPostfix]
            private static void Spawned(Player __instance)
            {
                if (__instance != Player.m_localPlayer || !_built) return;
                UpdateHammer();
                UpdateKnownRecipes.Invoke(__instance, null);
            }

            // The game read its words in a language. Add the names of our pieces in the same language.
            [HarmonyPatch(typeof(Localization), nameof(Localization.SetupLanguage))]
            [HarmonyPostfix]
            private static void LanguageRead(Localization __instance, string language)
            {
                if (!OriginalInstalled) AddWords(__instance, language);
            }
        }
    }
}
