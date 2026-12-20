using System;
using System.Collections;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: roads between the world's locations (boss altars, villages, crypts, towers...).
    //
    // Idea taken from the ProceduralRoads mod by warpalicious, written fresh for this mod (no code copied).
    //
    // How it works in the game:
    //  1. The world's locations are chosen when the world is made (ZoneSystem.GenerateLocations) and
    //     saved with the world. The first time ZoneSystem.Update runs after that, we plan the roads
    //     (Roads.Network.cs): which locations to link, then a path over the land between them
    //     (Roads.Pathfinder.cs). Only the server does this (in single player, you are the server).
    //  2. The plan is saved to BepInEx\config\TheGodsForgotten\Roads\<world>_<id>.roads, so the roads
    //     stay the same every time you load the world.
    //  3. The game builds a 64 x 64 m piece of land (a "zone") the first time anyone comes near it
    //     (ZoneSystem.SpawnZone). Right then, in ZoneSystem.PlaceVegetation, we keep trees and rocks
    //     off the road, then flatten and paint the road into that zone's ground (Roads.Terrain.cs),
    //     the same way the hoe and pickaxe change ground. The game saves and shares that ground with
    //     everyone, so players without the mod see the roads too.
    //  4. New and modded locations: any location the plan hasn't seen before (added by a game update,
    //     another mod such as Expand World Data, or the genloc command) is joined to the nearest road
    //     when the world loads, or as soon as it appears while playing. Locations this mod doesn't know
    //     are linked when they are big enough (UnknownLocationMinRadius), and you can list any by name.
    //
    // Land you have already explored keeps its old ground (the game only builds a zone once), so roads
    // show up in places you haven't been yet. The tgf_roads pave command adds them around you.
    [Feature(300)]
    internal static partial class Roads
    {
        private const string Section = "Roads";

        internal enum Surface { Paved, Dirt, None }

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<float> Width;
        internal static ConfigEntry<Surface> RoadSurface;
        internal static ConfigEntry<bool> ClearVegetation;
        internal static ConfigEntry<float> Smoothness;
        internal static ConfigEntry<int> MaxLocationsPerIsland;
        internal static ConfigEntry<float> MaxRoadLength;
        internal static ConfigEntry<string> LocationPriorities;
        internal static ConfigEntry<string> ExtraLocations;
        internal static ConfigEntry<string> ExcludeLocations;
        internal static ConfigEntry<bool> LinkUnknownLocations;
        internal static ConfigEntry<float> UnknownLocationMinRadius;
        internal static ConfigEntry<int> UnknownLocationPriority;
        internal static ConfigEntry<bool> LinkNewLocations;
        internal static ConfigEntry<float> SlopeCost;
        internal static ConfigEntry<float> RoadReuse;
        internal static ConfigEntry<int> SearchLimit;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Build roads between the world's locations. Roads are planned once per world and pressed into " +
                "the ground of land nobody has visited yet. Only the server (or single player) needs this on.");
            Width = config.Bind(Section, "Width", 4f, new ConfigDescription(
                "Road width in metres.", new AcceptableValueRange<float>(2f, 10f)));
            RoadSurface = config.Bind(Section, "Surface", Surface.Paved,
                "What the road looks like: Paved (stone path), Dirt (dirt track) or None (flattened only).");
            ClearVegetation = config.Bind(Section, "ClearVegetation", true,
                "Keep trees, bushes and rocks off the roads.");
            Smoothness = config.Bind(Section, "Smoothness", 30f, new ConfigDescription(
                "How far (metres) the road's height is evened out along its length. Higher = gentler hills, more digging and filling.",
                new AcceptableValueRange<float>(0f, 100f)));
            MaxLocationsPerIsland = config.Bind(Section, "MaxLocationsPerIsland", 12, new ConfigDescription(
                "Most locations joined by roads on one island when the world's roads are first planned (the most important ones are picked). " +
                "The starting island always includes the spawn stones.",
                new AcceptableValueRange<int>(2, 40)));
            MaxRoadLength = config.Bind(Section, "MaxRoadLength", 2500f, new ConfigDescription(
                "Longest single road in metres (straight-line distance). Locations further apart than this are not joined directly.",
                new AcceptableValueRange<float>(200f, 10000f)));
            LocationPriorities = config.Bind(Section, "LocationPriorities", DefaultPriorities,
                "Which of the game's locations get roads, as Name=priority pairs separated by commas. Higher is picked first; " +
                "0 means never. * matches any text, so Runestone_*=0 covers every runestone. Names are the location prefab names.");
            ExtraLocations = config.Bind(Section, "ExtraLocations", "",
                "Your own additions, same Name=priority format (a name without =priority gets 90). Use this for locations from " +
                "other mods. These win over LocationPriorities. Example: MyModCastle=95, Bandit_Camp*=70");
            ExcludeLocations = config.Bind(Section, "ExcludeLocations", "",
                "Locations that never get roads, separated by commas (* allowed). Example: Hildir_*, WoodHouse*");
            LinkUnknownLocations = config.Bind(Section, "LinkUnknownLocations", true,
                "Give roads to locations that are in none of the lists above (usually ones added by other mods or a game update), " +
                "if they are at least UnknownLocationMinRadius across.");
            UnknownLocationMinRadius = config.Bind(Section, "UnknownLocationMinRadius", 12f, new ConfigDescription(
                "Smallest outer radius (metres) an unknown location needs to get a road. Keeps small decorations out.",
                new AcceptableValueRange<float>(0f, 100f)));
            UnknownLocationPriority = config.Bind(Section, "UnknownLocationPriority", 60, new ConfigDescription(
                "Priority given to unknown locations (compare with LocationPriorities).",
                new AcceptableValueRange<int>(1, 200)));
            LinkNewLocations = config.Bind(Section, "LinkNewLocations", true,
                "When the world has locations the road plan hasn't seen (new game content, a newly installed location mod, genloc), " +
                "join each one that qualifies to the nearest road.");
            SlopeCost = config.Bind(Section, "SlopeCost", 12f, new ConfigDescription(
                "How hard roads try to avoid hills. Higher = more winding roads that follow the land.",
                new AcceptableValueRange<float>(0f, 50f)));
            RoadReuse = config.Bind(Section, "RoadReuse", 0.6f, new ConfigDescription(
                "Cost of travelling along an existing road compared with open ground (lower = roads join up and share more of the way).",
                new AcceptableValueRange<float>(0.2f, 1f)));
            SearchLimit = config.Bind(Section, "SearchLimit", 25000, new ConfigDescription(
                "How many map cells the path search may try per road before giving up. Higher finds more roads but planning takes longer.",
                new AcceptableValueRange<int>(2000, 200000)));

            if (!Enabled.Value)
            {
                SelfCheck.Off("Roads", "Enabled = false");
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
            // locations are ready we plan (or load) the roads; later, a change in the number of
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
                    Plugin.Log.LogError("Roads: planning failed: " + ex);
                }
            }

            // Leaving the world: forget this world's roads.
            [HarmonyPatch(typeof(ZoneSystem), "OnDestroy")]
            [HarmonyPrefix]
            private static void ZoneDestroy()
            {
                Network.Reset();
            }

            // A zone is being built for the first time. Add "keep clear" circles along the road so
            // the game places no trees or rocks there. clearAreas is a List<ZoneSystem.ClearArea>,
            // a private type, so we fill it through the IList view with objects we construct.
            [HarmonyPatch(typeof(ZoneSystem), "PlaceVegetation")]
            [HarmonyPrefix]
            private static void BeforeVegetation(Vector2s zoneID, object clearAreas)
            {
                if (!_ready || !ClearVegetation.Value) return;
                try { Terrain.AddClearAreas(zoneID, clearAreas as IList); }
                catch (Exception ex) { Plugin.Log.LogWarning("Roads: could not clear vegetation: " + ex.Message); }
            }

            // Right after the vegetation, still while the zone is being built: press the road into
            // the ground of this zone.
            [HarmonyPatch(typeof(ZoneSystem), "PlaceVegetation")]
            [HarmonyPostfix]
            private static void AfterVegetation(Vector2s zoneID, Heightmap hmap, ZoneSystem.SpawnMode mode, List<GameObject> spawnedObjects)
            {
                if (!_ready || hmap == null) return;
                try { Terrain.Apply(zoneID, hmap, false, mode == ZoneSystem.SpawnMode.Ghost ? spawnedObjects : null); }
                catch (Exception ex) { Plugin.Log.LogWarning("Roads: could not build road in zone " + zoneID + ": " + ex.Message); }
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
                new Terminal.ConsoleCommand("tgf_roads",
                    "[info|map|link|pave [zones]] The Gods Forgotten roads: info, show on map, link new locations, press roads into explored land around you",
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
                    ? "Roads are planned by the server; this client has no road plan."
                    : "No road plan yet (world still loading, or no locations).");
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
                    t.AddString("Roads: " + added + " new road(s) added.");
                    break;
                case "pave":
                    int r = 1;
                    if (args.Length > 2) int.TryParse(args[2], out r);
                    r = Mathf.Clamp(r, 0, 5);
                    t.AddString("Roads: pressed roads into " + Terrain.PaveAround(r) + " zone(s) around you.");
                    break;
                default:
                    t.AddString("Use: tgf_roads info | map | link | pave [zones 0-5]");
                    break;
            }
        }

        // Puts a small pin every 100 m along every road (not saved), or removes them again.
        private static void ToggleMap(Terminal t)
        {
            if (Minimap.instance == null) return;
            if (_mapPins.Count > 0)
            {
                foreach (Minimap.PinData p in _mapPins) Minimap.instance.RemovePin(p);
                _mapPins.Clear();
                t.AddString("Roads: map pins removed.");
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
            t.AddString("Roads: " + _mapPins.Count + " pins on the map (run again to remove).");
        }
    }
}
