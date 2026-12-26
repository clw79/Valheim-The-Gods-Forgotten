using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: the Fletching Table, one station for arrows and bolts, with four upgrades to build beside it.
    //
    // How the game works:
    //  - A recipe (class Recipe, all of them in ObjectDB.m_recipes) names the station it is made at
    //    (m_craftingStation) and the level that station needs (m_minStationLevel).
    //  - A station's level is 1 plus the number of different upgrades standing close to it (StationExtension).
    //
    // What this feature does: it points the recipe of every arrow and bolt at our table, and sets the level from what
    // the arrow is made of (LevelOf). Recipes from other mods are in the same list, so they move along by themselves.
    // Only wood and flint arrows stay where they were. Switching the feature off puts every recipe back.
    //
    // This file: the settings and the recipes. FletchingTable.Pieces.cs makes the table and its upgrades, and
    // FletchingTable.Look.cs makes their models.
    [Feature(880)]
    internal static partial class FletchingTable
    {
        private const string Section = "FletchingTable";
        private const string LevelSection = "FletchingTable.Levels";
        private const int HighestLevel = 5;   // the table and its four upgrades

        // Splitting the same few lists for every recipe would be a waste, so each list is split once.
        // Keep this above everything that uses Names: C# fills static fields from top to bottom.
        private static readonly Dictionary<string, HashSet<string>> Split = new Dictionary<string, HashSet<string>>();

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<string> TableCost;
        internal static ConfigEntry<bool> NeedsRoof;
        internal static ConfigEntry<float> UpgradeDistance;
        internal static ConfigEntry<string> KeepRecipes;
        internal static ConfigEntry<bool> OtherMods;
        internal static ConfigEntry<string> ExactLevels;
        private static readonly ConfigEntry<string>[] Ingredients = new ConfigEntry<string>[HighestLevel + 1];

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "The Fletching Table: a station you build with the hammer, where all arrows and bolts are made. When off, arrows " +
                "and bolts go back to the stations they came from, and the table leaves the build menu. Tables already built stay standing.");
            TableCost = config.Bind(Section, "TableCost", "Wood:20,Flint:4,LeatherScraps:4",
                "What the table costs to build, as Item:amount pairs (prefab names).");
            NeedsRoof = config.Bind(Section, "NeedsRoof", true,
                "The table needs a roof, like the workbench. [NoRoofStations] switches that off for every station. " +
                "Restart the game after changing this.");
            UpgradeDistance = config.Bind(Section, "UpgradeDistance", 5f,
                new ConfigDescription("How close to the table an upgrade has to stand, in metres. Restart the game after changing this.",
                    new AcceptableValueRange<float>(2f, 20f)));
            KeepRecipes = config.Bind(Section, "KeepRecipes", "ArrowWood,ArrowFlint",
                "Arrows and bolts that stay at their own station (prefab names).");
            OtherMods = config.Bind(Section, "OtherMods", true,
                "Arrows and bolts from other mods are made at the Fletching Table too. Off: only the game's own.");

            BindUpgrade(config, 0, "FineWood:10,Bronze:4,DeerHide:4");
            BindUpgrade(config, 1, "FineWood:10,Iron:4,LeatherScraps:6");
            BindUpgrade(config, 2, "FineWood:10,Silver:4,Obsidian:6");
            BindUpgrade(config, 3, "FineWood:10,BlackMetal:4,LinenThread:6");

            // The newest material in an arrow decides its level. Anything not listed (wood, feathers, resin, bone, bronze) is level 1.
            BindLevel(config, 2, "Iron,IronScrap,IronNails,Chain,ElderBark,Root,Guck,Ooze,WitheredBone,Bloodbag,Entrails,Chitin,SerpentScale");
            BindLevel(config, 3, "Silver,SilverOre,Obsidian,FreezeGland,Crystal,WolfFang,WolfClaw,WolfPelt,JuteRed,DragonTear");
            BindLevel(config, 4, "BlackMetal,BlackMetalScrap,Needle,LinenThread,Tar,LoxPelt");
            BindLevel(config, 5, "Carapace,Mandible,Eitr,YggdrasilWood,BlackMarble,Softtissue,Bilebag,GiantBloodSack,BlackCore,JuteBlue,ScaleHide," +
                "Flametal,FlametalNew,CharredBone,Blackwood,AskHide,MorgenSinew,MorgenHeart,BonemawSerpentTooth,CelestialFeather,MoltenCore," +
                "GemstoneRed,GemstoneBlue,GemstoneGreen,Gold,GoldOre,Frostwood,MooseSinew");
            ExactLevels = config.Bind(LevelSection, "ExactLevels", "",
                "Set the level of single arrows or bolts yourself, as Item:level pairs (prefab names), such as ArrowFrost:4. " +
                "This wins over the lists above.");

            foreach (ConfigEntryBase e in new ConfigEntryBase[] { Enabled, TableCost, KeepRecipes, OtherMods, ExactLevels,
                Ingredients[2], Ingredients[3], Ingredients[4], Ingredients[5] }) Watch(e);
            foreach (Upgrade u in Upgrades) Watch(u.Cost);

            // Also when the feature is off: the game deletes built pieces it doesn't know from a world.
            Plugin.Harmony.PatchAll(typeof(Patches));
        }

        private static void BindLevel(ConfigFile config, int level, string items)
        {
            Ingredients[level] = config.Bind(LevelSection, "Level" + level, items,
                "An arrow or bolt with one of these ingredients (prefab names) needs a table of level " + level + ".");
        }

        private static void Watch(ConfigEntryBase entry)
        {
            var text = entry as ConfigEntry<string>;
            var toggle = entry as ConfigEntry<bool>;
            if (text != null) text.SettingChanged += (s, e) => Refresh();
            if (toggle != null) toggle.SettingChanged += (s, e) => Refresh();
        }

        // ---------------------------------------------------------------- the recipes

        private class Home
        {
            public CraftingStation Station;
            public int Level;
        }

        // Where each moved recipe came from.
        private static readonly Dictionary<Recipe, Home> Moved = new Dictionary<Recipe, Home>();

        // Runs when the game's lists are ready, when you enter the world, when a setting changes and each time you open your
        // inventory or a station. The last one catches mods that add or change recipes late.
        internal static void MoveRecipes()
        {
            ObjectDB db = ObjectDB.instance;
            if (_table == null || db == null || db.m_recipes == null || db.m_items == null) return;
            CraftingStation ours = _table.GetComponent<CraftingStation>();
            HashSet<string> kinds = AmmoKinds(db);
            HashSet<string> keep = Names(KeepRecipes.Value);
            Dictionary<string, int> exact = ParseLevels();

            foreach (Recipe r in db.m_recipes)
            {
                if (r == null || r.m_item == null) continue;
                if (Enabled.Value && IsArrowOrBolt(r.m_item, kinds) && !keep.Contains(r.m_item.name) && (OtherMods.Value || IsVanilla(r.m_item.name)))
                {
                    // Not ours: new, or another mod has just put it back. Either way this is where it belongs without us.
                    if (r.m_craftingStation != ours) Moved[r] = new Home { Station = r.m_craftingStation, Level = r.m_minStationLevel };
                    r.m_craftingStation = ours;
                    r.m_minStationLevel = LevelOf(r, exact);
                }
                else PutBack(r, ours);
            }
        }

        private static void PutBack(Recipe r, CraftingStation ours)
        {
            Home home;
            if (!Moved.TryGetValue(r, out home)) return;
            Moved.Remove(r);
            if (r.m_craftingStation != ours) return;   // another mod has moved it since
            r.m_craftingStation = home.Station;
            r.m_minStationLevel = home.Level;
        }

        // An item says which kind of ammunition it is (m_ammoType), and a weapon says which kind it shoots. So arrows and
        // bolts are whatever a bow or a crossbow shoots. Fishing bait and ballista missiles are ammunition too, but no bow
        // shoots them. This also covers a mod's own bow with its own kind of arrow.
        private static bool IsArrowOrBolt(ItemDrop item, HashSet<string> kinds)
        {
            ItemDrop.ItemData.SharedData s = item.m_itemData.m_shared;
            return (s.m_itemType == ItemDrop.ItemData.ItemType.Ammo || s.m_itemType == ItemDrop.ItemData.ItemType.AmmoNonEquipable) &&
                !string.IsNullOrEmpty(s.m_ammoType) && kinds.Contains(s.m_ammoType);
        }

        private static HashSet<string> _kinds;
        private static int _kindsFrom = -1;   // how many items there were when we looked

        private static HashSet<string> AmmoKinds(ObjectDB db)
        {
            if (_kinds != null && _kindsFrom == db.m_items.Count) return _kinds;
            _kindsFrom = db.m_items.Count;
            _kinds = new HashSet<string>();
            foreach (GameObject go in db.m_items)
            {
                ItemDrop drop = go != null ? go.GetComponent<ItemDrop>() : null;
                if (drop == null) continue;
                ItemDrop.ItemData.SharedData s = drop.m_itemData.m_shared;
                bool weapon = s.m_itemType == ItemDrop.ItemData.ItemType.Bow || s.m_itemType == ItemDrop.ItemData.ItemType.TwoHandedWeapon ||
                    s.m_itemType == ItemDrop.ItemData.ItemType.TwoHandedWeaponLeft || s.m_itemType == ItemDrop.ItemData.ItemType.OneHandedWeapon;
                bool shoots = s.m_skillType == Skills.SkillType.Bows || s.m_skillType == Skills.SkillType.Crossbows;
                if (weapon && shoots && !string.IsNullOrEmpty(s.m_ammoType)) _kinds.Add(s.m_ammoType);
            }
            return _kinds;
        }

        // The game's own arrows and bolts (Valheim 1.0), for when OtherMods is off.
        private static readonly HashSet<string> Vanilla = Names("ArrowWood,ArrowFlint,ArrowFire,ArrowBronze,ArrowIron,ArrowSilver,ArrowObsidian," +
            "ArrowPoison,ArrowFrost,ArrowNeedle,ArrowCarapace,ArrowCharred,ArrowBloodGold,BoltBone,BoltIron,BoltBlackmetal,BoltCarapace," +
            "BoltCharred,BoltBloodGold");

        private static bool IsVanilla(string prefab) { return Vanilla.Contains(prefab); }

        private static int LevelOf(Recipe r, Dictionary<string, int> exact)
        {
            int level;
            if (exact.TryGetValue(r.m_item.name, out level)) return level;
            if (r.m_resources == null) return 1;
            for (level = HighestLevel; level > 1; level--)
            {
                HashSet<string> names = Names(Ingredients[level].Value);
                foreach (Piece.Requirement req in r.m_resources)
                    if (req != null && req.m_resItem != null && req.m_amount > 0 && !req.m_upgraderResource && names.Contains(req.m_resItem.name))
                        return level;
            }
            return 1;
        }

        private static Dictionary<string, int> ParseLevels()
        {
            var levels = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (string part in (ExactLevels.Value ?? "").Split(','))
            {
                string[] kv = part.Split(':');
                int level;
                if (kv.Length == 2 && int.TryParse(kv[1].Trim(), out level)) levels[kv[0].Trim()] = Mathf.Clamp(level, 1, HighestLevel);
            }
            return levels;
        }

        private static HashSet<string> Names(string list)
        {
            HashSet<string> names;
            if (Split.TryGetValue(list ?? "", out names)) return names;
            names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string part in (list ?? "").Split(','))
                if (part.Trim().Length > 0) names.Add(part.Trim());
            Split[list ?? ""] = names;
            return names;
        }
    }
}
