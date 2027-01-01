using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: machines that collect guck, sap, tar and resin on their own (workshop issue 53).
    //  - Build one next to its source: an infested swamp tree, an ancient root, a tar pit, or a fir or pine tree.
    //  - It fills up over time, also while you are somewhere else, until it is full. Press Use to take what is in it.
    //  - Sap comes out of the root's own supply, like with the game's sap extractor. The other three are renewable: the
    //    tree or the tar pit is not used up, and a machine only stops when its source is gone.
    //
    // The code is in five files:
    //  - Collectors.cs (this one): the four machines and their settings.
    //  - Collectors.Sources.cs: finding the tree, root or tar pit a machine stands at.
    //  - Collectors.Pieces.cs: making the machines, adding them to the hammer, and the rule for where they may stand.
    //  - Collectors.Look.cs: the models.
    //  - CollectorBox.cs: the script on every machine (making items, storing them, giving them to you).
    [Feature(950)]
    internal static partial class Collectors
    {
        internal enum Source { InfestedTree, AncientRoot, TarPit, Tree }

        // One kind of machine.
        internal class Kind
        {
            // Id is part of the name a world saves (TGF_GuckCollector and so on), so never change it.
            internal string Id, Name, Description, Item, ItemWord, SourceWord;
            internal Source From;
            internal Color Colour;                // of the stored stuff
            internal Bounds[] Boxes;              // what you walk into (simple model only)
            internal Vector3 Intake;              // where the channel to the source starts (this and the next line: simple model only)
            internal Vector3 Gauge, GaugeSize;    // the strip on the vessel that shows how full it is: bottom middle, and size when full
            internal GameObject Made;

            internal ConfigEntry<bool> Enabled;
            internal ConfigEntry<string> Recipe;
            internal ConfigEntry<float> Seconds;
            internal ConfigEntry<int> Amount;
            internal ConfigEntry<int> Storage;
            internal ConfigEntry<float> Range;
            internal ConfigEntry<int> PerSource;  // null for sap: the root's own supply is the limit there

            internal string Prefab { get { return "TGF_" + Id; } }
            internal int MaxPerSource { get { return PerSource != null ? PerSource.Value : int.MaxValue; } }
        }

        internal static readonly Kind[] Kinds =
        {
            new Kind
            {
                Id = "GuckCollector", Name = "Guck Collector", Item = "Guck", ItemWord = "guck", From = Source.InfestedTree,
                SourceWord = "an infested swamp tree", Description = "Build it beside an infested swamp tree. It slowly fills with guck.",
                Colour = new Color(0.45f, 0.95f, 0.25f), Intake = new Vector3(0f, 1.55f, 0.35f),
                Gauge = new Vector3(0f, 0.3f, -0.475f), GaugeSize = new Vector3(0.09f, 0.65f, 0.03f),
                Boxes = new[] { new Bounds(new Vector3(0f, 0.65f, 0f), new Vector3(1f, 1.3f, 1f)) },
            },
            new Kind
            {
                Id = "SapExtractor", Name = "Large Sap Extractor", Item = "Sap", ItemWord = "sap", From = Source.AncientRoot,
                SourceWord = "an ancient root", Description = "Build it beside an ancient root. It draws sap from the root's own supply into a large tank.",
                Colour = new Color(1f, 0.72f, 0.3f), Intake = new Vector3(0f, 0.95f, 0.45f),
                Gauge = new Vector3(0f, 0.4f, -0.455f), GaugeSize = new Vector3(0.09f, 0.75f, 0.03f),
                Boxes = new[] { new Bounds(new Vector3(0f, 0.8f, 0f), new Vector3(1f, 1.6f, 1f)) },
            },
            new Kind
            {
                Id = "TarPump", Name = "Tar Pump", Item = "Tar", ItemWord = "tar", From = Source.TarPit,
                SourceWord = "a tar pit", Description = "Build it on the edge of a tar pit. It pumps tar into a large tank.",
                Colour = new Color(0.32f, 0.27f, 0.36f), Intake = new Vector3(0f, 1.05f, 0.8f),
                Gauge = new Vector3(0f, 0.45f, -0.805f), GaugeSize = new Vector3(0.1f, 0.7f, 0.03f),
                Boxes = new[]
                {
                    new Bounds(new Vector3(0f, 0.09f, 0f), new Vector3(1.7f, 0.18f, 1.7f)),
                    new Bounds(new Vector3(0f, 0.8f, -0.25f), new Vector3(1.1f, 1.25f, 1.1f)),
                },
            },
            new Kind
            {
                Id = "ResinTap", Name = "Resin Tap", Item = "Resin", ItemWord = "resin", From = Source.Tree,
                SourceWord = "a fir or pine tree", Description = "Build it beside a fir or pine tree. Resin drips into the barrel.",
                Colour = new Color(1f, 0.6f, 0.12f), Intake = new Vector3(0f, 1.15f, 0.2f),
                Gauge = new Vector3(0f, 0.2f, -0.395f), GaugeSize = new Vector3(0.08f, 0.5f, 0.03f),
                Boxes = new[] { new Bounds(new Vector3(0f, 0.5f, 0f), new Vector3(0.8f, 1f, 0.8f)) },
            },
        };

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<bool> ShowTimer;
        internal static ConfigEntry<bool> DetailedModels;
        internal static ConfigEntry<float> TarDepth;
        internal static ConfigEntry<string> ResinTrees;
        internal static int Rules;   // goes up when a setting changes what counts as a source

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind("Collectors", "Enabled", true,
                "Turn the four collectors (guck, sap, tar and resin) on or off. When off they leave the hammer, and the ones you " +
                "built stop working but still let you take what is in them.");
            ShowTimer = config.Bind("Collectors", "ShowTimer", true, "Show how long until the next item when you look at a collector.");

            DetailedModels = config.Bind("Collectors", "DetailedModels", true,
                "Use the finished models. Off = simple ones, which need about 19 MB less graphics memory. Restart the game after changing it.");

            Bind(config, Kinds[0], "ElderBark:20,Iron:5", 120f, 1, 100, 8f);
            Bind(config, Kinds[1], "YggdrasilWood:20,BlackMetal:10,DvergrNeedle:1", 60f, 1, 150, 2f);
            Bind(config, Kinds[2], "FineWood:20,Iron:5,BlackMetal:5", 120f, 2, 250, 4f);
            Bind(config, Kinds[3], "FineWood:10,Bronze:3", 60f, 1, 200, 2.5f);

            TarDepth = config.Bind("TarPump", "MinimumDepth", 0.2f,
                new ConfigDescription("How deep (m) the tar must be somewhere within reach. A drained pit doesn't count.",
                    new AcceptableValueRange<float>(0.01f, 3f)));
            ResinTrees = config.Bind("ResinTap", "Trees", "FirTree,Pinetree",
                "Which trees give resin: the start of their names in the game, with commas between them. More names: Beech, Birch, " +
                "Oak. Dead trees never count.");

            ResinTrees.SettingChanged += (s, e) => Rules++;

            Enabled.SettingChanged += (s, e) => UpdateHammer();
            Plugin.Harmony.PatchAll(typeof(SourcePatches));
            Plugin.Harmony.PatchAll(typeof(PiecePatches));
        }

        private static void Bind(ConfigFile config, Kind k, string recipe, float seconds, int amount, int storage, float range)
        {
            k.Enabled = config.Bind(k.Id, "Enabled", true, "Turn the " + k.Name + " on or off.");
            k.Recipe = config.Bind(k.Id, "Recipe", recipe, "What it costs to build, as Item:Amount with commas between them.");
            k.Seconds = config.Bind(k.Id, "Seconds", seconds,
                new ConfigDescription("Seconds between each time it collects.", new AcceptableValueRange<float>(1f, 86400f)));
            k.Amount = config.Bind(k.Id, "Amount", amount,
                new ConfigDescription("How much " + k.ItemWord + " it collects each time.", new AcceptableValueRange<int>(1, 100)));
            k.Storage = config.Bind(k.Id, "Storage", storage,
                new ConfigDescription("How much it can hold. It stops when it is full. Lowering this never removes what is already in one.",
                    new AcceptableValueRange<int>(1, 10000)));
            k.Range = config.Bind(k.Id, "Range", range,
                new ConfigDescription("How close (m) it must stand to " + k.SourceWord + ".", new AcceptableValueRange<float>(0.5f, 15f)));
            if (k.From != Source.AncientRoot)
                k.PerSource = config.Bind(k.Id, "MaxPerSource", 1,
                    new ConfigDescription("How many can work at the same " + (k.From == Source.TarPit ? "tar pit" : "tree") + ".",
                        new AcceptableValueRange<int>(1, 20)));
            k.Enabled.SettingChanged += (s, e) => UpdateHammer();
            k.Recipe.SettingChanged += (s, e) => UpdateHammer();
            k.Range.SettingChanged += (s, e) => Rules++;
        }

        internal static bool IsOn(Kind k) { return Enabled.Value && k.Enabled.Value; }

        // One warning per kind of problem, so an error that repeats every few seconds doesn't flood the log.
        private static readonly HashSet<string> Warned = new HashSet<string>();
        internal static void Warn(string what, Exception ex)
        {
            if (Warned.Add(what)) Plugin.Log.LogWarning("Collectors: " + what + " failed (shown once).\n" + ex);
        }
    }
}
