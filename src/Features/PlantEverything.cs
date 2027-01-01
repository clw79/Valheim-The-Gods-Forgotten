using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: the cultivator can plant everything you can pick: berry bushes, mushrooms, flowers, more trees, and even the
    // loose stones, flint and branches you find on the ground.
    //
    // Part 1 (this file): the list of plants, the settings, and the cultivator's menu.
    // Part 2 (PlantEverything.Build.cs): making the seeds and sprouts.
    // Part 3 (PlantEverything.World.cs): seeds that drop when you pick, and digging a plant up again.
    //
    // How it works:
    //  - In the game, a carrot sprout is an object with a Plant script, and that script holds what it turns into. We copy
    //    a sprout and point it at the wild raspberry bush instead. Growing, saving and picking are then the game's own.
    //  - Berries, mushrooms and flowers grow from new seeds, which sometimes drop when you pick them. The rest costs items.
    //  - The seeds and sprouts are always made, also for plants that are switched off. So nothing you own or planted is
    //    lost by a setting. The settings only decide what the cultivator offers and which seeds drop.
    //
    // Started from PlantEverything in Realms Reforged.
    [Feature(770)]
    internal static partial class PlantEverything
    {
        private const string Section = "PlantEverything";
        private const string PlantsSection = "PlantEverything.Plants";
        private const float DaySeconds = 1800f;

        private enum Kind { Bush, Small, Tree, Stuff }

        private class Spec
        {
            public string Key;               // name in the config, and the end of our prefab names
            public string Name;              // shown in the game
            public Kind Kind;
            public Heightmap.Biome Biomes;
            public string Item;              // what picking it gives (not for trees)
            public string[] Prefabs;         // the grown thing's prefab names
            public string Hint;              // trees: part of the name to look for when those aren't found
            public string BaseSprout;        // the game's sprout to copy
            public string SeedName;          // null when it is planted with items instead of a seed
            public ConfigEntry<bool> On;     // null for plants found by themselves
            public ConfigEntry<string> Cost;
            public string FixedCost;

            public GameObject Seed;
            public GameObject Sprout;
        }

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<bool> BiomeRules;
        internal static ConfigEntry<bool> NeedCultivatedGround;
        internal static ConfigEntry<bool> AllowUnderRoof;
        internal static ConfigEntry<float> SeedDropChance;
        internal static ConfigEntry<int> SeedDropAmount;
        internal static ConfigEntry<float> BushGrowDays;
        internal static ConfigEntry<float> SmallGrowDays;
        internal static ConfigEntry<bool> DigUp;
        internal static ConfigEntry<bool> FindOthers;
        internal static ConfigEntry<int> OthersCost;
        internal static ConfigEntry<string> MorePlants;

        private static readonly List<Spec> Specs = new List<Spec>();
        private static ConfigFile _config;

        internal static void Init(ConfigFile config)
        {
            _config = config;
            Enabled = config.Bind(Section, "Enabled", true,
                "Turn the PlantEverything feature on or off. When off, the cultivator only offers the game's own plants and " +
                "no new seeds drop. What you planted stays.");
            BiomeRules = config.Bind(Section, "BiomeRules", true,
                "Each new plant only grows in its home biome, like raspberries in the Meadows. Off: they grow everywhere, " +
                "in heat and cold too. Needs a restart.");
            NeedCultivatedGround = config.Bind(Section, "NeedCultivatedGround", false,
                "The new plants need cultivated ground, like crops do. Trees never do. Needs a restart.");
            AllowUnderRoof = config.Bind(Section, "AllowUnderRoof", false,
                "The new plants also grow under a roof, for an indoor mushroom garden.");
            SeedDropChance = config.Bind(Section, "SeedDropChance", 0.5f, new ConfigDescription(
                "The chance that picking a berry bush, mushroom or flower also drops a seed (0.5 = half the time).",
                new AcceptableValueRange<float>(0f, 1f)));
            SeedDropAmount = config.Bind(Section, "SeedDropAmount", 1, new ConfigDescription(
                "How many seeds drop when they do.", new AcceptableValueRange<int>(1, 10)));
            BushGrowDays = config.Bind(Section, "BushGrowDays", 1f, new ConfigDescription(
                "Game days before a berry bush is grown (a day is 30 minutes). Some take up to a quarter longer. Needs a restart.",
                new AcceptableValueRange<float>(0.01f, 20f)));
            SmallGrowDays = config.Bind(Section, "SmallGrowDays", 0.5f, new ConfigDescription(
                "The same for mushrooms, flowers and things on the ground. Needs a restart.",
                new AcceptableValueRange<float>(0.01f, 20f)));
            DigUp = config.Bind(Section, "DigUp", true,
                "With the cultivator out, the Remove button (middle mouse) digs up a grown plant you planted and gives back " +
                "what it cost. Wild plants can't be dug up.");
            FindOthers = config.Bind(Section, "FindOthers", true,
                "Also offer any other food that grows back in the wild and isn't on the list, such as new food in a game update. " +
                "Needs a restart.");
            OthersCost = config.Bind(Section, "OthersCost", 3, new ConfigDescription(
                "What a plant found by FindOthers costs, in pieces of its own food. Needs a restart.",
                new AcceptableValueRange<int>(1, 50)));
            MorePlants = config.Bind(Section, "MorePlants", "",
                "Your own additions, as pickable:item:amount with commas between them, all prefab names. " +
                "For example Pickable_RoyalJelly:RoyalJelly:5. In multiplayer everyone needs the same list. Needs a restart.");

            const Heightmap.Biome meadows = Heightmap.Biome.Meadows, forest = Heightmap.Biome.BlackForest,
                swamp = Heightmap.Biome.Swamp, plains = Heightmap.Biome.Plains, mist = Heightmap.Biome.Mistlands,
                ash = Heightmap.Biome.AshLands;
            AddSeeded(Kind.Bush, "Raspberry", "Raspberry bush", "Raspberry", "Raspberry seeds", meadows, "RaspberryBush");
            AddSeeded(Kind.Bush, "Blueberry", "Blueberry bush", "Blueberries", "Blueberry seeds", forest, "BlueberryBush");
            AddSeeded(Kind.Bush, "Cloudberry", "Cloudberry bush", "Cloudberry", "Cloudberry seeds", plains, "CloudberryBush");
            AddSeeded(Kind.Small, "Mushroom", "Mushroom", "Mushroom", "Mushroom spores", meadows | forest, "Pickable_Mushroom");
            AddSeeded(Kind.Small, "YellowMushroom", "Yellow mushroom", "MushroomYellow", "Yellow mushroom spores", forest | swamp, "Pickable_Mushroom_yellow");
            AddSeeded(Kind.Small, "BlueMushroom", "Blue mushroom", "MushroomBlue", "Blue mushroom spores", forest | swamp, "Pickable_Mushroom_blue");
            AddSeeded(Kind.Small, "Thistle", "Thistle", "Thistle", "Thistle seeds", forest | swamp, "Pickable_Thistle");
            AddSeeded(Kind.Small, "Dandelion", "Dandelion", "Dandelion", "Dandelion seeds", meadows, "Pickable_Dandelion");
            AddSeeded(Kind.Small, "Fiddlehead", "Fiddlehead", "Fiddleheadfern", "Fiddlehead spores", mist, "Pickable_Fiddlehead");
            AddSeeded(Kind.Small, "SmokePuff", "Smoke puff", "SmokePuff", "Smoke puff spores", ash, "Pickable_SmokePuff");
            AddTree("AncientTree", "Ancient sapling", "AncientSeed:1", swamp, "Beech_Sapling", "swamptree1", "SwampTree1");
            AddTree("AutumnBirch", "Autumn birch sapling", "BirchSeeds:1", meadows | plains, "Birch_Sapling", "_aut", "Birch1_aut", "Birch2_aut");
            AddTree("YggdrasilShoot", "Yggdrasil shoot", "YggdrasilWood:2", mist, "Beech_Sapling", "yggashoot", "YggaShoot1", "YggaShoot2", "YggaShoot3");
            AddTree("Ashwood", "Ashwood sapling", "Blackwood:2", ash, "Beech_Sapling", "ashlandstree", "AshlandsTree1", "AshlandsTree2", "AshlandsTree3");
            AddStuff("Branch", "Loose branch", "Wood", "Wood:2", "Pickable_Branch");
            AddStuff("Stone", "Loose stone", "Stone", "Stone:2", "Pickable_Stone");
            AddStuff("Flint", "Loose flint", "Flint", "Flint:2", "Pickable_Flint");

            Enabled.SettingChanged += (s, e) => UpdateCultivator();
            Plugin.Harmony.PatchAll(typeof(RegisterPatches));
            Plugin.Harmony.PatchAll(typeof(WorldPatches));
        }

        // ---------------------------------------------------------------- the list

        private static Spec Add(Spec s, string description)
        {
            s.On = _config.Bind(PlantsSection, s.Key, true, description);
            s.On.SettingChanged += (o, e) => UpdateCultivator();
            Specs.Add(s);
            return s;
        }

        private static void AddSeeded(Kind kind, string key, string name, string item, string seed, Heightmap.Biome biomes, string prefab)
        {
            Add(new Spec
            {
                Key = key, Name = name, Kind = kind, Item = item, SeedName = seed, Biomes = biomes, Prefabs = new[] { prefab },
                BaseSprout = kind == Kind.Bush ? "Beech_Sapling" : "sapling_carrot"
            }, name + ": plant it with " + seed.ToLowerInvariant() + ".");
        }

        private static void AddTree(string key, string name, string cost, Heightmap.Biome biomes, string sapling, string hint, params string[] prefabs)
        {
            AddCost(Add(new Spec
            {
                Key = key, Name = name, Kind = Kind.Tree, Biomes = biomes, BaseSprout = sapling, Hint = hint, Prefabs = prefabs
            }, name + ": plant it with the cultivator."), cost);
        }

        private static void AddStuff(string key, string name, string item, string cost, string prefab)
        {
            AddCost(Add(new Spec
            {
                Key = key, Name = name, Kind = Kind.Stuff, Biomes = Heightmap.Biome.All, BaseSprout = "sapling_carrot", Item = item,
                Prefabs = new[] { prefab }
            }, name + ": plant a spot where it keeps coming back, like in the wild."), cost);
        }

        private static void AddCost(Spec s, string cost)
        {
            s.Cost = _config.Bind(PlantsSection, s.Key + "Cost", cost,
                "What it costs, as item:amount with commas between them (prefab names).");
            s.Cost.SettingChanged += (o, e) => UpdateCultivator();
        }

        private static bool IsOn(Spec s)
        {
            return Enabled.Value && (s.On == null || s.On.Value);
        }

        // ---------------------------------------------------------------- the cultivator's menu

        // Runs when a world starts and when a setting changes.
        private static void UpdateCultivator()
        {
            ObjectDB db = ObjectDB.instance;
            if (ZNetScene.instance == null || db == null || db.m_items == null || db.m_items.Count == 0) return;
            GameObject cultivator = db.GetItemPrefab("Cultivator");
            PieceTable table = cultivator != null ? cultivator.GetComponent<ItemDrop>().m_itemData.m_shared.m_buildPieces : null;
            if (table == null) { Plugin.Log.LogWarning("PlantEverything: the cultivator's menu was not found."); return; }

            foreach (Spec s in Specs)
            {
                if (s.Sprout == null) continue;
                Piece piece = s.Sprout.GetComponent<Piece>();
                piece.m_resources = s.Seed != null
                    ? new[] { new Piece.Requirement { m_resItem = s.Seed.GetComponent<ItemDrop>(), m_amount = 1, m_recover = false } }
                    : ReadCost(db, s);
                // Without a cost it would be free, so a cost we can't read keeps the plant out of the menu.
                bool offer = IsOn(s) && piece.m_resources.Length > 0;
                if (!offer) table.m_pieces.Remove(s.Sprout);
                else if (!table.m_pieces.Contains(s.Sprout)) table.m_pieces.Add(s.Sprout);
            }
        }

        private static Piece.Requirement[] ReadCost(ObjectDB db, Spec s)
        {
            var list = new List<Piece.Requirement>();
            foreach (string part in (s.Cost != null ? s.Cost.Value : s.FixedCost).Split(','))
            {
                if (part.Trim().Length == 0) continue;
                string[] kv = part.Split(':');
                int amount = 0;
                GameObject item = kv.Length == 2 && int.TryParse(kv[1].Trim(), out amount) && amount > 0
                    ? db.GetItemPrefab(kv[0].Trim()) : null;
                ItemDrop drop = item != null ? item.GetComponent<ItemDrop>() : null;
                if (drop == null)
                {
                    Plugin.Log.LogWarning("PlantEverything: '" + part.Trim() + "' in the cost of " + s.Key + " is not a known item:amount, left out.");
                    continue;
                }
                list.Add(new Piece.Requirement { m_resItem = drop, m_amount = amount, m_recover = false });
            }
            return list.ToArray();
        }

        [HarmonyPatch]
        private static class RegisterPatches
        {
            private static readonly System.Reflection.MethodInfo UpdateKnownRecipes =
                AccessTools.Method(typeof(Player), "UpdateKnownRecipesList");
            private static readonly System.Reflection.MethodInfo UpdateRegisters =
                AccessTools.Method(typeof(ObjectDB), "UpdateRegisters");

            // The item list, before the game makes its lookup from it.
            [HarmonyPrefix]
            [HarmonyPatch(typeof(ObjectDB), "Awake")]
            private static void ItemsStart(ObjectDB __instance) { AddSeeds(__instance); }

            [HarmonyPostfix]
            [HarmonyPatch(typeof(ObjectDB), "Awake")]
            private static void ItemsReady() { UpdateCultivator(); }

            // The main menu copies the item list from another one, and your characters' bags are read with it.
            [HarmonyPostfix]
            [HarmonyPatch(typeof(ObjectDB), "CopyOtherDB")]
            private static void ItemsCopied(ObjectDB __instance)
            {
                if (AddSeeds(__instance)) UpdateRegisters.Invoke(__instance, null);
                UpdateCultivator();
            }

            [HarmonyPrefix, HarmonyPriority(Priority.High)]
            [HarmonyPatch(typeof(ZNetScene), "Awake")]
            private static void WorldStart(ZNetScene __instance) { AddToWorld(__instance); }

            [HarmonyPostfix]
            [HarmonyPatch(typeof(ZNetScene), "Awake")]
            private static void WorldReady() { UpdateCultivator(); }

            // The game only looks for newly unlocked plants when you pick something up, so look once on arrival.
            [HarmonyPostfix]
            [HarmonyPatch(typeof(Player), "OnSpawned")]
            private static void Spawned(Player __instance)
            {
                if (__instance != Player.m_localPlayer) return;
                UpdateCultivator();
                UpdateKnownRecipes.Invoke(__instance, null);
            }
        }
    }
}
