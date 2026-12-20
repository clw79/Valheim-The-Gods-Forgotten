using System;
using System.Collections;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: old dirt paths between the world's locations (boss altars, villages, crypts, towers...),
    // as if people walked them long ago, plus short side paths out to abandoned houses and farms.
    //
    // Idea taken from the ProceduralRoads mod by warpalicious, written fresh for this mod (no code copied).
    //
    // How it works in the game:
    //  1. The world's locations are chosen when the world is made (ZoneSystem.GenerateLocations) and
    //     saved with the world. The first time ZoneSystem.Update runs after that, we plan the paths
    //     (Paths.Network.cs): which locations to link, then a path over the land between them
    //     (Paths.Pathfinder.cs). Only the server does this (in single player, you are the server).
    //  2. The plan is saved to BepInEx\config\TheGodsForgotten\Paths\<world>_<id>.paths, so the paths
    //     stay the same every time you load the world.
    //  3. The game builds a 64 x 64 m piece of land (a "zone") the first time anyone comes near it
    //     (ZoneSystem.SpawnZone). Right then, in ZoneSystem.PlaceVegetation, we keep trees and rocks
    //     off the path, then shape and paint the path into that zone's ground (Paths.Terrain.cs),
    //     the same way the hoe and pickaxe change ground. The game saves and shares that ground with
    //     everyone, so players without the mod see the paths too.
    //  4. New and modded locations: any location the plan hasn't seen before (added by a game update,
    //     another mod such as Expand World Data, or the genloc command) is joined to the nearest path
    //     when the world loads, or as soon as it appears while playing. Locations this mod doesn't know
    //     are linked when they are big enough (UnknownLocationMinRadius), and you can list any by name.
    //
    // Land you have already explored keeps its old ground (the game only builds a zone once), so paths
    // show up in places you haven't been yet. The tgf_paths pave command adds them around you.
    [Feature(300)]
    internal static partial class Paths
    {
        private const string Section = "Paths";

        internal enum Surface { Dirt, Paved, None }

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<float> Width;
        internal static ConfigEntry<Surface> PathSurface;
        internal static ConfigEntry<bool> ClearVegetation;
        internal static ConfigEntry<float> Smoothness;
        internal static ConfigEntry<int> MaxLocationsPerIsland;
        internal static ConfigEntry<float> MaxPathLength;
        internal static ConfigEntry<string> LocationPriorities;
        internal static ConfigEntry<string> ExtraLocations;
        internal static ConfigEntry<string> ExcludeLocations;
        internal static ConfigEntry<bool> LinkUnknownLocations;
        internal static ConfigEntry<float> UnknownLocationMinRadius;
        internal static ConfigEntry<int> UnknownLocationPriority;
        internal static ConfigEntry<bool> LinkNewLocations;
        internal static ConfigEntry<int> MaxNewLocationsPerIsland;
        internal static ConfigEntry<float> SlopeCost;
        internal static ConfigEntry<float> PathReuse;
        internal static ConfigEntry<int> SearchLimit;
        internal static ConfigEntry<float> Flatten;
        internal static ConfigEntry<float> MaxRaise;
        internal static ConfigEntry<float> MaxCut;
        internal static ConfigEntry<bool> WornEdges;
        internal static ConfigEntry<string> Settlements;
        internal static ConfigEntry<string> SideLocations;
        internal static ConfigEntry<int> SideChance;
        internal static ConfigEntry<float> SideRange;
        internal static ConfigEntry<string> BranchLocations;
        internal static ConfigEntry<float> BranchRange;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Build paths between the world's locations. Paths are planned once per world and pressed into " +
                "the ground of land nobody has visited yet. Only the server (or single player) needs this on.");
            Width = config.Bind(Section, "Width", 3f, new ConfigDescription(
                "Path width in metres (side paths are three quarters of this).", new AcceptableValueRange<float>(1.5f, 8f)));
            PathSurface = config.Bind(Section, "Surface", Surface.Dirt,
                "What the paths look like: Dirt (worn dirt track), Paved (stone path) or None (ground shaped only).");
            WornEdges = config.Bind(Section, "WornEdges", true,
                "Make paths look old and walked-in: the width wanders a little and the dirt is patchy at the edges.");
            Flatten = config.Bind(Section, "Flatten", 0.6f, new ConfigDescription(
                "How much the ground under a path is levelled out. 0 = the path only follows the land, 1 = fully levelled like a built road.",
                new AcceptableValueRange<float>(0f, 1f)));
            MaxRaise = config.Bind(Section, "MaxRaise", 0.1f, new ConfigDescription(
                "Most a path may lift the ground, in metres. Kept tiny so paths never sit on a raised bank.",
                new AcceptableValueRange<float>(0f, 3f)));
            MaxCut = config.Bind(Section, "MaxCut", 1.5f, new ConfigDescription(
                "Most a path may sink into the ground, in metres (worn hollows over bumps).",
                new AcceptableValueRange<float>(0f, 4f)));
            ClearVegetation = config.Bind(Section, "ClearVegetation", true,
                "Keep trees, bushes and rocks off the paths.");
            Smoothness = config.Bind(Section, "Smoothness", 15f, new ConfigDescription(
                "How far (metres) the path's height is evened out along its length. Higher = gentler hills, more digging and filling.",
                new AcceptableValueRange<float>(0f, 100f)));
            MaxLocationsPerIsland = config.Bind(Section, "MaxLocationsPerIsland", 16, new ConfigDescription(
                "Most locations joined by paths on one island when the world's paths are first planned (the most important ones are picked). " +
                "The starting island always includes the spawn stones.",
                new AcceptableValueRange<int>(2, 40)));
            MaxPathLength = config.Bind(Section, "MaxPathLength", 2500f, new ConfigDescription(
                "Longest single path in metres (straight-line distance). Locations further apart than this are not joined directly.",
                new AcceptableValueRange<float>(200f, 10000f)));
            LocationPriorities = config.Bind(Section, "LocationPriorities", DefaultPriorities,
                "Which of the game's locations get paths, as Name=priority pairs separated by commas. Higher is picked first; " +
                "0 means never. * matches any text, so Runestone_*=0 covers every runestone. Names are the location prefab names.");
            ExtraLocations = config.Bind(Section, "ExtraLocations", "",
                "Your own additions, same Name=priority format (a name without =priority gets 90). Use this for locations from " +
                "other mods. These win over LocationPriorities. Example: MyModCastle=95, Bandit_Camp*=70");
            ExcludeLocations = config.Bind(Section, "ExcludeLocations", "",
                "Locations that never get paths, separated by commas (* allowed). Example: Hildir_*, WoodHouse*");
            LinkUnknownLocations = config.Bind(Section, "LinkUnknownLocations", true,
                "Give paths to locations that are in none of the lists above (usually ones added by other mods or a game update), " +
                "if they are at least UnknownLocationMinRadius across.");
            UnknownLocationMinRadius = config.Bind(Section, "UnknownLocationMinRadius", 12f, new ConfigDescription(
                "Smallest outer radius (metres) an unknown location needs to get a path. Keeps small decorations out.",
                new AcceptableValueRange<float>(0f, 100f)));
            UnknownLocationPriority = config.Bind(Section, "UnknownLocationPriority", 60, new ConfigDescription(
                "Priority given to unknown locations (compare with LocationPriorities).",
                new AcceptableValueRange<int>(1, 200)));
            LinkNewLocations = config.Bind(Section, "LinkNewLocations", true,
                "When the world has locations the path plan hasn't seen (new game content, a newly installed location mod, genloc), " +
                "join each one that qualifies to the nearest path.");
            MaxNewLocationsPerIsland = config.Bind(Section, "MaxNewLocationsPerIsland", 8, new ConfigDescription(
                "Most new locations joined per island each time new ones show up (the most important first). Keeps a big " +
                "location mod such as More World Locations from covering the map in paths.",
                new AcceptableValueRange<int>(0, 100)));
            SlopeCost = config.Bind(Section, "SlopeCost", 12f, new ConfigDescription(
                "How hard paths try to avoid hills. Higher = more winding paths that follow the land.",
                new AcceptableValueRange<float>(0f, 50f)));
            PathReuse = config.Bind(Section, "PathReuse", 0.6f, new ConfigDescription(
                "Cost of travelling along an existing path compared with open ground (lower = paths join up and share more of the way).",
                new AcceptableValueRange<float>(0.2f, 1f)));
            Settlements = config.Bind(Section, "Settlements", "WoodVillage1, WoodFarm1",
                "Abandoned villages and farms: paths run right into their middle instead of stopping at the edge, and the ground " +
                "inside is only painted, never reshaped (* allowed, separated by commas).");
            SideLocations = config.Bind(Section, "SideLocations", "WoodHouse*, StoneHouse*, AbandonedLogCabin*, Ruin1, Ruin2",
                "Small abandoned places (lone houses, cabins, ruins) that may get a short side path to the nearest path or village " +
                "(* allowed, separated by commas). Leave empty for none.");
            SideChance = config.Bind(Section, "SideChance", 75, new ConfigDescription(
                "Percent of the SideLocations that get a side path (the same ones every time for a world).",
                new AcceptableValueRange<int>(0, 100)));
            SideRange = config.Bind(Section, "SideRange", 300f, new ConfigDescription(
                "Longest side path in metres; places further from any path or village get none.",
                new AcceptableValueRange<float>(50f, 1500f)));
            BranchLocations = config.Bind(Section, "BranchLocations", "BOM_*",
                "Locations that each get their own branch path to the nearest path or village, outside the main network " +
                "(* allowed, separated by commas). The default BOM_* is the mines from the OreMines mod.");
            BranchRange = config.Bind(Section, "BranchRange", 800f, new ConfigDescription(
                "Longest branch path in metres; BranchLocations further from any path or village get none.",
                new AcceptableValueRange<float>(50f, 3000f)));
            SearchLimit = config.Bind(Section, "SearchLimit", 25000, new ConfigDescription(
                "How many map cells the path search may try per path before giving up. Higher finds more paths but planning takes longer.",
                new AcceptableValueRange<int>(2000, 200000)));

            if (!Enabled.Value)
            {
                SelfCheck.Off("Paths", "Enabled = false");
                return;
            }
            Plugin.Harmony.PatchAll(typeof(Patches));
            Plugin.Harmony.PatchAll(typeof(CommandPatch));
        }

        // ---------------------------------------------------------------- game hooks

        [HarmonyPatch]
        private static class Patches
        {
            // Runs every frame before the game builds nearby land. The first time the world's
            // locations are ready we plan (or load) the paths; later, a change in the number of
            // locations means a mod or command added some, so we link the new ones.
            [HarmonyPatch(typeof(ZoneSystem), "Update")]
            [HarmonyPrefix]
            private static void ZoneUpdate(ZoneSystem __instance)
            {
                try
                {
                    if (ZNet.instance == null || !ZNet.instance.IsServer() || !__instance.LocationsGenerated) return;
                    if (WorldGenerator.instance == null) return;
                    int count = __instance.m_locationInstances.Count;
                    if (count == 0) return;
                    if (!_ready) Network.Prepare(count);
                    else if (count != _locationCount && LinkNewLocations.Value) Network.LinkNew(count);
                }
                catch (Exception ex)
                {
                    _ready = true;   // don't retry every frame
                    _locationCount = __instance.m_locationInstances.Count;
                    Plugin.Log.LogError("Paths: planning failed: " + ex);
                }
            }

            // Leaving the world: forget this world's paths.
            [HarmonyPatch(typeof(ZoneSystem), "OnDestroy")]
            [HarmonyPrefix]
            private static void ZoneDestroy()
            {
                Network.Reset();
            }

            // A zone is being built for the first time. Add "keep clear" circles along the path so
            // the game places no trees or rocks there. clearAreas is a List<ZoneSystem.ClearArea>,
            // a private type, so we fill it through the IList view with objects we construct.
            [HarmonyPatch(typeof(ZoneSystem), "PlaceVegetation")]
            [HarmonyPrefix]
            private static void BeforeVegetation(Vector2s zoneID, object clearAreas)
            {
                if (!_ready || !ClearVegetation.Value) return;
                try { Terrain.AddClearAreas(zoneID, clearAreas as IList); }
                catch (Exception ex) { Plugin.Log.LogWarning("Paths: could not clear vegetation: " + ex.Message); }
            }

            // Right after the vegetation, still while the zone is being built: press the path into
            // the ground of this zone.
            [HarmonyPatch(typeof(ZoneSystem), "PlaceVegetation")]
            [HarmonyPostfix]
            private static void AfterVegetation(Vector2s zoneID, Heightmap hmap, ZoneSystem.SpawnMode mode, List<GameObject> spawnedObjects)
            {
                if (!_ready || hmap == null) return;
                try { Terrain.Apply(zoneID, hmap, false, mode == ZoneSystem.SpawnMode.Ghost ? spawnedObjects : null); }
                catch (Exception ex) { Plugin.Log.LogWarning("Paths: could not build path in zone " + zoneID + ": " + ex.Message); }
            }
        }

        // Shared state, set by Network.
        private static bool _ready;
        private static int _locationCount;

        // ---------------------------------------------------------------- console command

        [HarmonyPatch]
        private static class CommandPatch
        {
            // Terminal.InitTerminal sets up the console's commands; we add ours after it.
            [HarmonyPatch(typeof(Terminal), "InitTerminal")]
            [HarmonyPostfix]
            private static void AddCommand()
            {
                new Terminal.ConsoleCommand("tgf_paths",
                    "[info|map|link|pave [zones]] The Gods Forgotten paths: info, show on map, link new locations, press paths into explored land around you",
                    RunCommand, isCheat: true);
            }
        }

        private static readonly List<Minimap.PinData> _mapPins = new List<Minimap.PinData>();
        private static System.Reflection.MethodInfo _addPin;

        private static void RunCommand(Terminal.ConsoleEventArgs args)
        {
            string sub = args.Length > 1 ? args[1].ToLowerInvariant() : "info";
            Terminal t = args.Context;
            if (!_ready)
            {
                t.AddString(ZNet.instance != null && !ZNet.instance.IsServer()
                    ? "Paths are planned by the server; this client has no path plan."
                    : "No path plan yet (world still loading, or no locations).");
                return;
            }
            switch (sub)
            {
                case "info":
                    t.AddString(Network.Summary());
                    break;
                case "map":
                    ToggleMap(t);
                    break;
                case "link":
                    int added = Network.LinkNew(ZoneSystem.instance.m_locationInstances.Count);
                    t.AddString("Paths: " + added + " new path(s) added.");
                    break;
                case "pave":
                    int r = 1;
                    if (args.Length > 2) int.TryParse(args[2], out r);
                    r = Mathf.Clamp(r, 0, 5);
                    t.AddString("Paths: pressed paths into " + Terrain.PaveAround(r) + " zone(s) around you.");
                    break;
                default:
                    t.AddString("Use: tgf_paths info | map | link | pave [zones 0-5]");
                    break;
            }
        }

        // Puts a small pin every 100 m along every path (not saved), or removes them again.
        private static void ToggleMap(Terminal t)
        {
            if (Minimap.instance == null) return;
            if (_mapPins.Count > 0)
            {
                foreach (Minimap.PinData p in _mapPins) Minimap.instance.RemovePin(p);
                _mapPins.Clear();
                t.AddString("Paths: map pins removed.");
                return;
            }
            // Minimap.AddPin has a last parameter whose type lives in a game library we don't build
            // against, so we call it through reflection and let it use its default.
            if (_addPin == null) _addPin = AccessTools.Method(typeof(Minimap), "AddPin");
            foreach (Vector3 p in Network.MapPoints(100f))
            {
                object pin = _addPin.Invoke(Minimap.instance, System.Reflection.BindingFlags.OptionalParamBinding, null,
                    new object[] { p, Minimap.PinType.Icon3, "", false, false, 0L, Type.Missing }, null);
                if (pin is Minimap.PinData) _mapPins.Add((Minimap.PinData)pin);
            }
            t.AddString("Paths: " + _mapPins.Count + " pins on the map (run again to remove).");
        }
    }
}
