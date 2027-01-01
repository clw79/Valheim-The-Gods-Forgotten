using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: plant a whole grid in one click, and harvest everything ripe around you with Shift+E.
    //
    // Part 1 (this file): settings, and the checks both halves share: what will grow where, and what it costs.
    // Part 2 (EasyPlanting.Grid.cs): the grid.
    // Part 3 (EasyPlanting.Harvest.cs): Shift+E and replanting.
    //
    // Started from EasyPlanting in Realms Reforged.
    [Feature(760)]
    internal static partial class EasyPlanting
    {
        private const string Section = "EasyPlanting";

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<int> Rows, Columns, MaxGrid;
        internal static ConfigEntry<KeyboardShortcut> RowsUpKey, RowsDownKey, ColumnsUpKey, ColumnsDownKey;
        internal static ConfigEntry<float> ExtraSpacing;
        internal static ConfigEntry<bool> Snap;
        internal static ConfigEntry<bool> UseDurability;

        internal static ConfigEntry<bool> AreaHarvest;
        internal static ConfigEntry<float> HarvestRadius;
        internal static ConfigEntry<int> HarvestMax;
        internal static ConfigEntry<bool> SameKindOnly;
        internal static ConfigEntry<bool> HarvestBeehives;
        internal static ConfigEntry<string> SkipItems;
        internal static ConfigEntry<bool> ShowHint;
        internal static ConfigEntry<bool> Replant;

        private static readonly Func<Player, bool> TakeInput =
            AccessTools.MethodDelegate<Func<Player, bool>>(AccessTools.Method(typeof(Player), "TakeInput"));

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Turn the EasyPlanting feature on or off: plant in a grid, and harvest everything around you with Shift+E.");

            Rows = config.Bind(Section, "Rows", 1, new ConfigDescription(
                "Rows in the planting grid, going away from you. The keys below change it, and it is remembered.",
                new AcceptableValueRange<int>(1, 20)));
            Columns = config.Bind(Section, "Columns", 1, new ConfigDescription(
                "Columns in the planting grid, going to your right. The keys below change it, and it is remembered.",
                new AcceptableValueRange<int>(1, 20)));
            MaxGrid = config.Bind(Section, "MaxGridSize", 10, new ConfigDescription(
                "The most rows or columns the grid can have.", new AcceptableValueRange<int>(1, 20)));
            RowsUpKey = config.Bind(Section, "RowsUpKey", new KeyboardShortcut(KeyCode.UpArrow),
                "With a plant selected on the cultivator: add a row. None = no key.");
            RowsDownKey = config.Bind(Section, "RowsDownKey", new KeyboardShortcut(KeyCode.DownArrow), "Remove a row.");
            ColumnsUpKey = config.Bind(Section, "ColumnsUpKey", new KeyboardShortcut(KeyCode.RightArrow), "Add a column.");
            ColumnsDownKey = config.Bind(Section, "ColumnsDownKey", new KeyboardShortcut(KeyCode.LeftArrow), "Remove a column.");
            ExtraSpacing = config.Bind(Section, "ExtraSpacing", 0f, new ConfigDescription(
                "Metres between plants on top of the room each kind needs to grow.", new AcceptableValueRange<float>(0f, 5f)));
            Snap = config.Bind(Section, "SnapToCrops", true,
                "Line up with crops already planted nearby. Hold the Alternative placement key (Left Shift) to place freely.");
            UseDurability = config.Bind(Section, "UseDurability", true,
                "Every extra plant in the grid wears the cultivator like a normal one. Off: one click wears it once.");

            AreaHarvest = config.Bind(Section, "AreaHarvest", true,
                "Shift+E (the Alternative placement and Use keys) harvests everything ripe around you. Plain E still takes one thing.");
            HarvestRadius = config.Bind(Section, "HarvestRadius", 10f, new ConfigDescription(
                "How far Shift+E reaches, in metres, from the thing you look at or else from yourself.",
                new AcceptableValueRange<float>(1f, 30f)));
            HarvestMax = config.Bind(Section, "HarvestMax", 100, new ConfigDescription(
                "The most things one Shift+E harvests, nearest first.", new AcceptableValueRange<int>(1, 500)));
            SameKindOnly = config.Bind(Section, "SameKindOnly", false,
                "When you look at something ripe, Shift+E only harvests more of the same kind.");
            HarvestBeehives = config.Bind(Section, "HarvestBeehives", true, "Shift+E also takes the honey from beehives.");
            SkipItems = config.Bind(Section, "SkipItems", "DragonEgg",
                "Items Shift+E leaves alone unless you look at them, as prefab names with commas between them " +
                "(for example Stone, Flint, Wood).");
            ShowHint = config.Bind(Section, "ShowHint", true, "Show the Shift+E line when you look at something ripe.");
            Replant = config.Bind(Section, "ReplantOnHarvest", false,
                "A crop that is gone after harvesting is planted again on the same spot, if you carry its seed.");

            if (!Enabled.Value) return;
            Plugin.Harmony.PatchAll(typeof(GridPatches));
            Plugin.Harmony.PatchAll(typeof(HarvestPatches));
        }

        // Same test the game uses for its Alternative placement key.
        private static bool AltHeld()
        {
            return ZInput.GetButton("AltPlace") || ZInput.GetButton("JoyAltPlace");
        }

        // ---------------------------------------------------------------- will it grow here?

        private static readonly Collider[] Nearby = new Collider[64];
        private static int _spaceMask, _roofMask;

        // The kinds of object that take up growing room (the same list as in Plant.HaveGrowSpace).
        private static int SpaceMask()
        {
            if (_spaceMask == 0)
                _spaceMask = LayerMask.GetMask("Default", "static_solid", "Default_small", "piece", "piece_nonsolid");
            return _spaceMask;
        }

        // Can this plant be planted here: the ground, the biome, wards and no-build zones.
        private static Player.PlacementStatus CheckGround(Vector3 p, Piece piece, Plant plant)
        {
            if (p.y < ZoneSystem.instance.m_waterLevel) return Player.PlacementStatus.Invalid;
            Heightmap land = Heightmap.FindHeightmap(p);
            if (land == null) return Player.PlacementStatus.Invalid;
            if ((piece.m_cultivatedGroundOnly || plant.m_needCultivatedGround) && !land.IsCultivated(p))
                return Player.PlacementStatus.NeedCultivated;
            Heightmap.Biome biome = land.GetBiome(p);
            if ((biome & plant.m_biome) == 0) return Player.PlacementStatus.WrongBiome;
            if (piece.m_onlyInBiome != Heightmap.Biome.None && (biome & piece.m_onlyInBiome) == 0)
                return Player.PlacementStatus.WrongBiome;
            if (piece.m_vegetationGroundOnly)
            {
                float green = land.GetVegetationMask(p);
                if (biome == Heightmap.Biome.AshLands ? green > 0.1f : green < 0.25f) return Player.PlacementStatus.NeedDirt;
            }
            if (Location.IsInsideNoBuildLocation(p)) return Player.PlacementStatus.NoBuildZone;
            if (!PrivateArea.CheckAccess(p, 0f, false)) return Player.PlacementStatus.PrivateZone;
            return Player.PlacementStatus.Valid;
        }

        // The same, plus what the game checks 10 seconds after planting (Plant.HaveRoof and Plant.HaveGrowSpace).
        private static Player.PlacementStatus CheckSpot(Vector3 p, Piece piece, Plant plant)
        {
            Player.PlacementStatus ground = CheckGround(p, piece, plant);
            if (ground != Player.PlacementStatus.Valid) return ground;

            if (_roofMask == 0) _roofMask = LayerMask.GetMask("Default", "static_solid", "piece");
            if (!PlantEverything.GrowsUnderRoof(plant.gameObject) && Physics.Raycast(p, Vector3.up, 100f, _roofMask))
                return Player.PlacementStatus.Invalid;
            int count = Physics.OverlapSphereNonAlloc(p, plant.m_growRadius, Nearby, SpaceMask());
            for (int i = 0; i < count; i++)
            {
                Plant other = Nearby[i].GetComponent<Plant>();
                if (other == null || other.GetStatus() == Plant.Status.Healthy) return Player.PlacementStatus.MoreSpace;
            }
            return Player.PlacementStatus.Valid;
        }

        // ---------------------------------------------------------------- costs

        private static bool IsFree(Player player, Piece piece)
        {
            return player.NoCostCheat() || ZoneSystem.instance.GetGlobalKey(piece.FreeBuildKey());
        }

        // Do you carry enough to plant this many?
        private static bool HaveFor(Player player, Piece piece, int times)
        {
            Inventory bag = player.GetInventory();
            foreach (Piece.Requirement r in piece.m_resources)
                if (r.m_resItem != null && r.m_amount > 0 &&
                    bag.CountItems(r.m_resItem.m_itemData.m_shared.m_name) < r.m_amount * times) return false;
            return true;
        }

        // Plants one more, with everything the game itself does for one: pay, count it and note cheated seeds.
        private static void PlantOne(Player player, Piece piece, Vector3 pos, Quaternion rot, bool free)
        {
            bool cheated = (player.GetInventory().ItemCheated(piece.m_resources) || player.NoCostCheat()) &&
                           !PlayerProfile.s_bypassCheatChecks;
            Game.instance.IncrementPlayerStat(PlayerStatType.Builds, 1f, cheated);
            Game.instance.GetPlayerProfile().IncrementStatBuildPiecePlaced(piece.m_name, 1f, cheated);
            player.PlacePiece(piece, pos, rot, false, cheated);
            if (!free) player.ConsumeResources(piece.m_resources, 0);
        }

        // ---------------------------------------------------------------- which crop comes from which seed

        private static readonly Dictionary<string, Piece> SeedFor = new Dictionary<string, Piece>();
        private static ObjectDB _seedsFrom;
        private static int _seedsCount;

        // The grown crop's prefab name -> what the cultivator plants to get it.
        private static Dictionary<string, Piece> Seeds()
        {
            ObjectDB db = ObjectDB.instance;
            GameObject cultivator = db != null ? db.GetItemPrefab("Cultivator") : null;
            PieceTable table = cultivator != null ? cultivator.GetComponent<ItemDrop>().m_itemData.m_shared.m_buildPieces : null;
            if (table == null) return SeedFor;
            if (_seedsFrom == db && _seedsCount == table.m_pieces.Count) return SeedFor;
            _seedsFrom = db;
            _seedsCount = table.m_pieces.Count;
            SeedFor.Clear();
            foreach (GameObject go in table.m_pieces)
            {
                Plant plant = go != null ? go.GetComponent<Plant>() : null;
                if (plant == null || plant.m_grownPrefabs == null) continue;
                foreach (GameObject grown in plant.m_grownPrefabs)
                    if (grown != null && grown.GetComponent<Pickable>() != null && !SeedFor.ContainsKey(grown.name))
                        SeedFor[grown.name] = go.GetComponent<Piece>();
            }
            return SeedFor;
        }
    }
}
