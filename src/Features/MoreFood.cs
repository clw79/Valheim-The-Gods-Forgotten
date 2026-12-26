using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: fifteen more foods to cook (workshop issue 41).
    //
    // In the game: twelve foods made from the game's own ingredients, from the Meadows to the Ashlands, and three more
    // that you can only make when the Monstrum mod is installed too. Each is about as strong as the game's own food from
    // the same biome, so they are other choices and not better ones.
    //
    // This file has the list of foods and their settings. MoreFood.Items.cs makes the items and the recipes.
    //
    // The items also exist with the feature off, and the Monstrum ones without Monstrum, because the game deletes items
    // it doesn't know. Only the recipes go away.
    [Feature(900)]
    internal static partial class MoreFood
    {
        private const string Section = "MoreFood";
        private const string Cauldron = "piece_cauldron";

        private static ConfigEntry<bool> enabled, monstrumFoods;

        // One food: what we decided for it, its settings, and the item and recipe made from them.
        private class Food
        {
            internal readonly string Key, Name, About, LooksLike;
            internal readonly bool Monstrum;

            internal ConfigEntry<bool> On;
            internal ConfigEntry<string> Ingredients, Station;
            internal ConfigEntry<int> StationLevel, Makes;
            internal ConfigEntry<float> Health, Stamina, Eitr, Minutes, Healing;

            internal GameObject Prefab;
            internal Recipe Recipe;

            internal string PrefabName { get { return "TGF_" + Key; } }

            // looksLike = the game's food whose model it borrows when it lies on the ground.
            internal Food(string key, string name, string about, string looksLike, bool monstrum = false)
            {
                Key = key; Name = name; About = about; LooksLike = looksLike; Monstrum = monstrum;
            }
        }

        private static readonly List<Food> Foods = new List<Food>();

        internal static void Init(ConfigFile config)
        {
            enabled = config.Bind(Section, "Enabled", true,
                "Fifteen more foods to cook. When you switch it off, food you already made stays and can be eaten, but you can't make more.");
            monstrumFoods = config.Bind(Section, "MonstrumFoods", true,
                "The three foods made from Monstrum's meat. Without the Monstrum mod they never show up, whatever this says.");
            enabled.SettingChanged += (s, e) => UpdateRecipes(ObjectDB.instance);
            monstrumFoods.SettingChanged += (s, e) => UpdateRecipes(ObjectDB.instance);

            // Cauldron levels: 2 = spice rack, 3 = butcher's table, 4 = pots and pans, 5 = mortar and pestle, 6 = rolling pins.
            // The numbers at the end: health, stamina, eitr, healing.

            // Meadows. By hand, because the cauldron needs tin from the Black Forest.
            Add(config, new Food("HoneyberryMash", "Honeyberry Mash", "Raspberries crushed into honey. Sticky fingers are part of it.", "QueensJam"),
                "Raspberry:4,Honey:2", "", 1, 12, 38, 0, 2);
            // Black Forest
            Add(config, new Food("HearthkeepersHash", "Hearthkeeper's Hash", "Whatever was left by the fire, fried until nobody asks.", "MinceMeatSauce"),
                "RawMeat:1,Mushroom:2,Carrot:1", Cauldron, 1, 28, 28, 0, 2);
            Add(config, new Food("ForestHuntersStew", "Forest Hunter's Stew", "Venison and mushrooms, with thistle for the bite.", "DeerStew"),
                "CookedDeerMeat:1,Mushroom:2,Thistle:1", Cauldron, 1, 42, 18, 0, 3);
            Add(config, new Food("ForagersCarrotCakes", "Forager's Carrot Cakes", "Small, sweet and easy to carry on a long walk.", "Bread"),
                "Carrot:2,Blueberries:4,Honey:1", Cauldron, 1, 16, 44, 0, 2);
            // Swamp
            Add(config, new Food("FenfireHotpot", "Fenfire Hotpot", "Hot enough to forget how wet your boots are.", "TurnipStew"),
                "RawMeat:1,Turnip:2,Thistle:1", Cauldron, 2, 52, 20, 0, 3);
            // Mountain
            Add(config, new Food("FrostwatchersBroth", "Frostwatcher's Broth", "A steaming bowl for those who keep watch in the snow.", "OnionSoup"),
                "CookedWolfMeat:1,Carrot:1,Turnip:1", Cauldron, 3, 38, 38, 0, 3);
            Add(config, new Food("SummitTrailBites", "Summit Trail Bites", "Honeyed onion and berries, pressed hard for the climb.", "WolfJerky"),
                "Onion:2,Blueberries:4,Honey:1", Cauldron, 3, 20, 62, 0, 1);
            // Plains
            Add(config, new Food("GoldenheathFlatbread", "Goldenheath Flatbread", "Baked thin, brushed with honey, gone in a moment.", "Bread"),
                "BarleyFlour:4,Onion:1,Honey:1", Cauldron, 4, 24, 72, 0, 2);
            Add(config, new Food("LoxAndRootBake", "Lox and Root Bake", "A heavy slab of lox under a crust of roots and barley.", "LoxPie"),
                "CookedLoxMeat:1,Turnip:2,BarleyFlour:2", Cauldron, 4, 72, 24, 0, 4);
            // Mistlands
            Add(config, new Food("DvergrHarvestBowl", "Dvergr Harvest Bowl", "The dvergr say it keeps the mist out of your legs.", "Salad"),
                "MushroomJotunPuffs:3,Onion:2,Honey:1", Cauldron, 5, 26, 82, 0, 3);
            Add(config, new Food("MistcapRagout", "Mistcap Ragout", "It hums a little when you stir it.", "SeekerAspic"),
                "MushroomMagecap:3,BugMeat:1,MushroomJotunPuffs:1", Cauldron, 5, 28, 14, 82, 3);
            // Ashlands
            Add(config, new Food("CinderrootChowder", "Cinderroot Chowder", "Smoke, sour berries and seeker. Strength for body and mind alike.", "FierySvinstew"),
                "Vineberry:2,MushroomSmokePuff:2,BugMeat:1", Cauldron, 6, 45, 45, 45, 4);

            // Only with Monstrum. It calls its bloodgill a shark.
            Add(config, new Food("SnarlerAndRootStew", "Snarler and Root Stew", "Fox, softened by carrots and patience.", "DeerStew", true),
                "CookedFoxMeat_TW:1,Carrot:2,Mushroom:1", Cauldron, 1, 26, 32, 0, 2);
            Add(config, new Food("BlackwoodBearPot", "Blackwood Bear Pot", "One pot, one bear, no regrets.", "TurnipStew", true),
                "CookedBearSteak_TW:1,Onion:1,Thistle:1", Cauldron, 3, 62, 22, 0, 3);
            Add(config, new Food("BloodgillShoreBake", "Bloodgill Shore Bake", "Best eaten on a beach, far from where it was caught.", "FishWraps", true),
                "CookedSharkMeat_TW:1,Onion:1,BarleyFlour:2", Cauldron, 4, 25, 74, 0, 3);

            Plugin.Harmony.PatchAll(typeof(ItemPatches));
            Plugin.Harmony.PatchAll(typeof(AchievementPatches));
        }

        private static void Add(ConfigFile config, Food food, string ingredients, string station, int level,
            float health, float stamina, float eitr, float healing)
        {
            string section = Section + "." + food.Key;
            var points = new AcceptableValueRange<float>(0f, 500f);
            food.On = config.Bind(section, "Enabled", true, food.Name + ": can be made.");
            food.Ingredients = config.Bind(section, "Ingredients", ingredients,
                "What it is made of, as Item:Amount with commas between them. The names are the game's own prefab names.");
            food.Station = config.Bind(section, "Station", station,
                "Where it is made, by prefab name (piece_cauldron, piece_preptable, piece_workbench). Empty = by hand.");
            food.StationLevel = config.Bind(section, "StationLevel", level,
                new ConfigDescription("The level that station needs. By hand this does nothing.", new AcceptableValueRange<int>(1, 10)));
            food.Makes = config.Bind(section, "Makes", 1,
                new ConfigDescription("How many you get each time.", new AcceptableValueRange<int>(1, 10)));
            const string later = " Food you already carry changes the next time you enter a world.";
            food.Health = config.Bind(section, "Health", health,
                new ConfigDescription("Health it gives. At least 1, because the game only sees it as food then." + later, new AcceptableValueRange<float>(1f, 500f)));
            food.Stamina = config.Bind(section, "Stamina", stamina, new ConfigDescription("Stamina it gives." + later, points));
            food.Eitr = config.Bind(section, "Eitr", eitr, new ConfigDescription("Eitr it gives." + later, points));
            food.Minutes = config.Bind(section, "Minutes", food.Key == "HoneyberryMash" ? 20f : 25f,
                new ConfigDescription("How long it lasts." + later, new AcceptableValueRange<float>(1f, 240f)));
            food.Healing = config.Bind(section, "Healing", healing,
                new ConfigDescription("Health you get back every 10 seconds." + later, new AcceptableValueRange<float>(0f, 100f)));

            EventHandler recipe = (s, e) => UpdateRecipes(ObjectDB.instance), stats = (s, e) => SetStats(food);
            food.On.SettingChanged += recipe;
            food.Ingredients.SettingChanged += recipe;
            food.Station.SettingChanged += recipe;
            food.StationLevel.SettingChanged += recipe;
            food.Makes.SettingChanged += recipe;
            food.Health.SettingChanged += stats;
            food.Stamina.SettingChanged += stats;
            food.Eitr.SettingChanged += stats;
            food.Minutes.SettingChanged += stats;
            food.Healing.SettingChanged += stats;
            Foods.Add(food);
        }
    }
}
