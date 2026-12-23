using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: ancient mines the gods sealed. Each mine opens once a boss is beaten.
    //
    // THIS IS THE EMPTY TEST MINE. It proves that our own place can be put into the world, that the door opens at
    // the right time and that you can go in and out. The ore, creatures, chest and refill come next, and the
    // finished model replaces the plain blocks in AncientMines.Model.cs.
    //
    // How it works in the game:
    //  1. ZoneSystem.SetupLocations runs when a world starts and makes the list of every kind of place the world
    //     can have. Right after it we add ours, TGF_CopperMine.
    //  2. When a new world is made, ZoneSystem.GenerateLocations picks spots for every place on that list: here, the
    //     Black Forest, above the sea, on fairly flat ground, far from the other mines.
    //  3. When somebody first comes near a spot, the game builds the place there. Our place has two halves: the
    //     entrance on the ground, and the rooms 5000 m straight above it. That is how the game's own dungeons
    //     work: anything above 3000 m counts as "inside", with its own darkness and no weather.
    //  4. The door (AncientMines.Gate.cs) moves you between the two halves.
    //
    // A world remembers its mines by the name TGF_CopperMine, so never change that name.
    [Feature(510)]
    internal static partial class AncientMines
    {
        private const string Section = "AncientMines";
        internal const string CopperName = "TGF_CopperMine";
        internal const string CopperTitle = "Ancient Copper Mine";

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<int> CopperCount;
        internal static ConfigEntry<float> MinSpacing;
        internal static ConfigEntry<string> CopperBossKey;

        // The game's private lookup from a place's saved number to the place itself.
        private static readonly AccessTools.FieldRef<ZoneSystem, Dictionary<int, ZoneSystem.ZoneLocation>> ByHash =
            AccessTools.FieldRefAccess<ZoneSystem, Dictionary<int, ZoneSystem.ZoneLocation>>("m_locationsByHash");

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Ancient mines in the world. Everyone on a server needs this on, because the mine's model comes from this mod. " +
                "Mines are placed when a world is made; loading a world with this off makes that world forget its mines.");
            CopperCount = config.Bind(Section, "CopperMines", 15, new ConfigDescription(
                "How many copper mines a new world gets, in the Black Forest (decided by the server or host).",
                new AcceptableValueRange<int>(0, 100)));
            MinSpacing = config.Bind(Section, "MinSpacing", 800f, new ConfigDescription(
                "Shortest distance between two mines of the same kind, in metres.", new AcceptableValueRange<float>(100f, 5000f)));
            CopperBossKey = config.Bind(Section, "CopperBossKey", "defeated_eikthyr",
                "The world key that opens the copper mines. The game sets defeated_eikthyr when Eikthyr is first beaten in the world. " +
                "Leave empty to have them always open.");

            if (!Enabled.Value)
            {
                SelfCheck.Off("AncientMines", "Enabled = false");
                return;
            }
            Plugin.Harmony.PatchAll(typeof(Patches));
        }

        // True once the world's boss for these mines has been beaten. The server shares these keys with everyone.
        internal static bool IsOpen()
        {
            string key = CopperBossKey.Value.Trim();
            return key.Length == 0 || (ZoneSystem.instance != null && ZoneSystem.instance.GetGlobalKey(key));
        }

        // ---------------------------------------------------------------- adding the mine to the world

        [HarmonyPatch]
        private static class Patches
        {
            [HarmonyPatch(typeof(ZoneSystem), "SetupLocations")]
            [HarmonyPostfix]
            private static void AddMines(ZoneSystem __instance)
            {
                try
                {
                    ZoneSystem.ZoneLocation mine = CopperLocation(__instance);
                    Dictionary<int, ZoneSystem.ZoneLocation> byHash = ByHash(__instance);
                    if (byHash.ContainsKey(mine.Hash)) return;
                    __instance.m_locations.Add(mine);
                    byHash.Add(mine.Hash, mine);
                    Plugin.Log.LogInfo("AncientMines: " + CopperName + " added to the world's places.");
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError("AncientMines: the copper mine could not be added, so this world has none.\n" + ex);
                }
            }

            [HarmonyPatch(typeof(Terminal), "InitTerminal")]
            [HarmonyPostfix]
            private static void AddCommand()
            {
                new Terminal.ConsoleCommand("tgf_mines",
                    "[info|goto] The Gods Forgotten mines: how many this world has and where the nearest is, or teleport to it",
                    RunCommand, isCheat: true);
            }
        }

        private static ZoneSystem.ZoneLocation CopperLocation(ZoneSystem zones)
        {
            return new ZoneSystem.ZoneLocation
            {
                m_name = CopperName,
                m_prefabName = CopperName,
                m_prefab = OwnAssets.Add(CopperPrefab(zones)),
                m_enable = true,
                m_biome = Heightmap.Biome.BlackForest,
                m_biomeArea = Heightmap.BiomeArea.Everything,
                m_quantity = CopperCount.Value,
                m_minDistanceFromSimilar = MinSpacing.Value,
                m_group = CopperName,
                m_exteriorRadius = OutsideRadius,
                m_interiorRadius = InsideRadius,   // keeps the whole mine within one 64 m piece of land
                m_clearArea = true,                // no trees or rocks on top of the entrance
                m_randomRotation = true,
                m_minAltitude = 2f,                // metres above the sea
                m_maxAltitude = 1000f,
                m_maxTerrainDelta = 3f             // fairly flat ground
            };
        }

        // ---------------------------------------------------------------- console command

        private static void RunCommand(Terminal.ConsoleEventArgs args)
        {
            Terminal t = args.Context;
            Player player = Player.m_localPlayer;
            if (ZoneSystem.instance == null || player == null) { t.AddString("Load a world first."); return; }
            if (ZNet.instance == null || !ZNet.instance.IsServer())
            {
                t.AddString("Only the server or host knows where the mines are.");
                return;
            }

            int total = 0, built = 0;
            float best = float.MaxValue;
            Vector3 nearest = Vector3.zero;
            foreach (ZoneSystem.LocationInstance li in ZoneSystem.instance.m_locationInstances.Values)
            {
                if (li.m_location == null || li.m_location.m_prefabName != CopperName) continue;
                total++;
                if (li.m_placed) built++;
                float d = Utils.DistanceXZ(li.m_position, player.transform.position);
                if (d < best) { best = d; nearest = li.m_position; }
            }
            if (total == 0)
            {
                t.AddString("This world has no ancient mines. Worlds made before this feature don't get them: make a new world.");
                return;
            }
            t.AddString("Ancient copper mines: " + total + ", " + built + " of them visited. The door is " + (IsOpen() ? "open." : "sealed."));
            t.AddString("Nearest: " + Mathf.RoundToInt(best) + " m away, at x " + Mathf.RoundToInt(nearest.x) + ", z " + Mathf.RoundToInt(nearest.z) + ".");

            if (args.Length > 1 && args[1].ToLowerInvariant() == "goto")
            {
                // Beside the entrance, not on its roof.
                Vector3 p = nearest + new Vector3(OutsideRadius + 3f, 0f, 0f);
                p.y = WorldGenerator.instance.GetHeight(p.x, p.z) + 2f;
                player.TeleportTo(p, Quaternion.LookRotation(Vector3.left), distantTeleport: true);
            }
        }
    }
}
