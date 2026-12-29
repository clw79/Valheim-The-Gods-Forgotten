using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: six upgrade pieces that the Reforging Station and the Runic Imbuing Table share.
    //
    // Both tables start with wood and stone gear. Each piece opens the next age of gear: the anvil opens bronze, the
    // tool stand iron, and so on. A piece counts for every one of the two tables it is close enough to, so one set can
    // serve both.
    //
    // Why not the game's own station upgrades (StationExtension, like the workbench's chopping block)? Those belong to one
    // kind of station and only raise its level by one, whichever piece it is. We need to know which piece is there, and
    // it has to count for two stations.
    //
    // How it works: every built piece carries our small script SharedPiece, which puts it on a list while it's loaded.
    // When a table's window asks "can I take iron gear?", we look which pieces on that list are near the table. Nothing
    // is saved about it, so building or breaking a piece always counts right away, and in multiplayer everyone works it
    // out from the same built pieces.
    //
    // This file: the settings and that question. StationUpgrades.Pieces.cs makes the six things you build, and
    // StationUpgrades.Look.cs their models.
    [Feature(945)]
    internal static partial class StationUpgrades
    {
        private const string Section = "StationUpgrades";

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<float> Range;
        internal static ConfigEntry<bool> InOrder;
        internal static ConfigEntry<bool> DetailedModels;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Six pieces you build near the Reforging Station and the Runic Imbuing Table. Each opens the next age of gear at both. " +
                "When off, the pieces leave the build menu and do nothing, but those already built stay standing. The tables then " +
                "only take gear up to [ReforgingStation] HighestAge.");
            Range = config.Bind(Section, "Range", 10f,
                new ConfigDescription("How close a piece must be to a table to count for it, in metres.", new AcceptableValueRange<float>(2f, 50f)));
            InOrder = config.Bind(Section, "InOrder", true,
                "On: an age only opens when the pieces of the ages before it are there too, so iron gear needs the anvil and the " +
                "tool stand. Off: each piece opens its own age by itself.");
            DetailedModels = config.Bind(Section, "DetailedModels", true,
                "On: the finished, detailed models. Off: simpler ones that are lighter to draw and take about 26 MB less graphics " +
                "memory. Restart the game after changing this.");
            foreach (SharedUpgrade u in Upgrades)
            {
                u.Cost = config.Bind(Section, u.Id + "Cost", u.DefaultCost,
                    "What the " + u.Name + " costs to build, as Item:amount pairs (prefab names).");
                u.Cost.SettingChanged += (s, e) => UpdateHammer();
            }
            Enabled.SettingChanged += (s, e) => UpdateHammer();

            // The pieces are always registered, also when the feature is off: the game deletes built pieces it doesn't
            // know from a world.
            Plugin.Harmony.PatchAll(typeof(Patches));
        }

        // ---------------------------------------------------------------- what a table can take

        // Why the table you are using can't take gear of this age, or null when it can.
        internal static string Refusal(ReforgingStation.Age age)
        {
            SharedUpgrade missing;
            if (Opens(CurrentStation(), age, out missing)) return null;
            return ReforgingStation.AgeLabel(age) + " gear " + (missing != null ? "needs " + missing.WithArticle + " nearby." : "is switched off in the config.");
        }

        private static CraftingStation CurrentStation()
        {
            return Player.m_localPlayer != null ? Player.m_localPlayer.GetCurrentCraftingStation() : null;
        }

        // HighestAge is what a table takes without any pieces: wood and stone, unless you raised it in the config.
        // When the answer is no, "missing" is the first piece to build, or null when the pieces are switched off.
        private static bool Opens(CraftingStation station, ReforgingStation.Age age, out SharedUpgrade missing)
        {
            missing = null;
            ReforgingStation.Age free = ReforgingStation.HighestAge.Value;
            if (age <= free) return true;
            if (Enabled == null || !Enabled.Value) return false;
            foreach (SharedUpgrade u in Upgrades)   // lowest age first
            {
                if (u.Age <= free || u.Age > age || (!InOrder.Value && u.Age != age)) continue;
                if (IsNear(u, station)) continue;
                missing = u;
                return false;
            }
            return true;
        }

        private static bool IsNear(SharedUpgrade upgrade, CraftingStation station)
        {
            if (station == null) return false;
            Vector3 at = station.transform.position;
            foreach (SharedPiece piece in SharedPiece.Built)
                if (piece != null && piece.UpgradeId == upgrade.Id && Vector3.Distance(piece.transform.position, at) < Range.Value) return true;
            return false;
        }

        // One line for a table's window, about what it takes right now: "Takes gear up to Iron."
        internal static string Summary()
        {
            CraftingStation station = CurrentStation();
            var open = new List<string>();
            bool gap = false, gapBefore = false;   // with InOrder off, an age in the middle can be closed
            for (ReforgingStation.Age age = ReforgingStation.Age.Stone; age <= ReforgingStation.Age.Ashlands; age++)
            {
                SharedUpgrade missing;
                if (!Opens(station, age, out missing)) { gap = true; continue; }
                gapBefore |= gap;
                open.Add(ReforgingStation.AgeLabel(age));
            }
            if (!gap) return "Takes all gear.";
            if (open.Count == 1) return "Takes " + open[0].ToLowerInvariant() + " gear.";
            return gapBefore ? "Takes: " + string.Join(", ", open.ToArray()) + "." : "Takes gear up to " + open[open.Count - 1] + ".";
        }
    }
}
