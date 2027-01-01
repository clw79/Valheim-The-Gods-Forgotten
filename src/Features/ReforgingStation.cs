using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: the Reforging Station, a station you build that rolls a piece of gear's quality tier again.
    //
    // You use the station, click a weapon, bow, shield or armour piece in your inventory, and press Reforge. That
    // costs 25% of what the item takes to make (each ingredient rounded up, at least 1), and the item gets a new
    // random tier with the same chances as crafting. Better or worse, you keep it. The item itself, its upgrade
    // level and how worn it is (in %) stay the same.
    //
    // The station starts with wood and stone gear. Each upgrade piece you build near it opens the next age
    // (StationUpgrades.cs). HighestAge in the config sets what it takes without any pieces.
    //
    // This file: the settings and the rules (what an item costs, which age it belongs to, the reforge itself).
    // ReforgingStation.Piece.cs makes the thing you build, ReforgingStation.Model.cs loads its model, and
    // ReforgingStation.Window.cs is the window.
    // The tiers themselves are in QualityTiers.cs.
    [Feature(500)]
    internal static partial class ReforgingStation
    {
        private const string Section = "ReforgingStation";
        private const string AgeSection = "ReforgingStation.Ages";

        // How far the station has come, lowest first. The order matters: each age includes the ones before it.
        internal enum Age { Stone, Bronze, Iron, Silver, BlackMetal, Mistlands, Ashlands }

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<string> BuildCost;
        internal static ConfigEntry<bool> NeedsRoof;
        internal static ConfigEntry<float> CostPercent;
        internal static ConfigEntry<float> ReforgeTime;
        internal static ConfigEntry<bool> AlwaysChange;
        internal static ConfigEntry<Age> HighestAge;
        internal static ConfigEntry<float> WindowScale;
        internal static ConfigEntry<bool> DetailedModel;
        private static readonly Dictionary<Age, ConfigEntry<string>> AgeNames = new Dictionary<Age, ConfigEntry<string>>();

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "The Reforging Station: build it with the hammer, then pay some materials to roll an item's quality tier again. " +
                "Needs [QualityTiers] to be on. When off, the station leaves the build menu and can't be used, but stations " +
                "already built stay standing. Restart the game after changing this.");
            BuildCost = config.Bind(Section, "BuildCost", "Wood:10,Stone:10,LeatherScraps:4",
                "What the station costs to build, as Item:amount pairs (prefab names). Restart the game after changing this.");
            NeedsRoof = config.Bind(Section, "NeedsRoof", true,
                "The station needs a roof, like the workbench. [NoRoofStations] switches that off for every station. " +
                "Restart the game after changing this.");
            CostPercent = config.Bind(Section, "CostPercent", 25f,
                new ConfigDescription("What a reforge costs, as % of each ingredient the item takes to make. Rounded up, at least 1 " +
                    "of each. 0 = free.", new AcceptableValueRange<float>(0f, 200f)));
            ReforgeTime = config.Bind(Section, "ReforgeTime", 2f,
                new ConfigDescription("Seconds a reforge takes. Closing the window before it's done costs nothing.",
                    new AcceptableValueRange<float>(0f, 10f)));
            AlwaysChange = config.Bind(Section, "AlwaysChange", false,
                "On: a reforge never gives the tier the item already has. Off: it can, like any other roll.");
            HighestAge = config.Bind(Section, "HighestAge", Age.Stone,
                "The newest gear the Reforging Station and the Runic Imbuing Table take without any upgrade pieces near them. " +
                "Stone = wood, stone, flint and leather gear. The pieces ([StationUpgrades]) open the later ages.");
            WindowScale = config.Bind(Section, "WindowScale", 1f,
                new ConfigDescription("Size of the window. 1 = as big as fits beside your inventory.",
                    new AcceptableValueRange<float>(0.5f, 1f)));

            DetailedModel = config.Bind(Section, "DetailedModel", true,
                "On: the finished, detailed station model. Off: a simpler one that is lighter to draw. Restart the game after " +
                "changing this.");

            // Which age an item belongs to: the newest one that lists any of its ingredients, or the station it's made at.
            BindAge(config, Age.Bronze, "forge,FineWood,Copper,CopperScrap,Tin,Bronze,BronzeNails,TrollHide");
            BindAge(config, Age.Iron, "Iron,IronNails,IronScrap,Chain,ElderBark,Root,Guck,WitheredBone,Chitin,SerpentScale");
            BindAge(config, Age.Silver, "Silver,SilverOre,WolfPelt,WolfFang,WolfClaw,WolfHairBundle,Obsidian,FreezeGland,Crystal,JuteRed,DragonTear");
            BindAge(config, Age.BlackMetal, "piece_artisanstation,BlackMetal,BlackMetalScrap,LinenThread,LoxPelt,Needle,Tar");
            BindAge(config, Age.Mistlands, "blackforge,piece_magetable,Eitr,YggdrasilWood,BlackMarble,Carapace,ScaleHide,Mandible," +
                "JuteBlue,MechanicalSpring,DvergrNeedle,Bilebag,GiantBloodSack,BlackCore,Softtissue");
            BindAge(config, Age.Ashlands, "Flametal,FlametalNew,Blackwood,AskHide,AskBladder,CharredBone,CharredCogwheel,MorgenSinew," +
                "MorgenHeart,GemstoneRed,GemstoneBlue,GemstoneGreen,BonemawSerpentTooth,CelestialFeather,CeramicPlate,MoltenCore");

            // The station's prefab is always registered, also when the feature is off: the game deletes built
            // pieces it doesn't know from a world.
            Plugin.Harmony.PatchAll(typeof(PiecePatches));
            Plugin.Harmony.PatchAll(typeof(WindowPatches));
        }

        private static void BindAge(ConfigFile config, Age age, string names)
        {
            AgeNames[age] = config.Bind(AgeSection, age.ToString(), names,
                "Ingredients and crafting stations (prefab names) that make an item " + AgeLabel(age).ToLowerInvariant() +
                " gear. An item belongs to the newest age that lists one of its ingredients or its station.");
        }

        internal static string AgeLabel(Age age)
        {
            switch (age)
            {
                case Age.Stone: return "Wood and stone";
                case Age.BlackMetal: return "Black metal";
                default: return age.ToString();
            }
        }

        internal static bool Usable { get { return Enabled.Value && QualityTiers.Enabled.Value; } }

        // ---------------------------------------------------------------- what it costs

        internal class Cost
        {
            public ItemDrop Item;
            public int Amount;
            public string Name { get { return Item.m_itemData.m_shared.m_name; } }
        }

        // The item's own recipe (ObjectDB.m_recipes), or null when it can't be crafted.
        internal static Recipe RecipeOf(ItemDrop.ItemData item)
        {
            if (item == null || ObjectDB.instance == null) return null;
            foreach (Recipe r in ObjectDB.instance.m_recipes)
                if (r != null && r.m_enabled && r.m_item != null && r.m_resources != null &&
                    r.m_item.m_itemData.m_shared.m_name == item.m_shared.m_name) return r;
            return null;
        }

        // The share of each ingredient of the basic recipe (upgrade levels don't make it dearer). Two kinds are
        // left out: materials only used for upgrading, and ingredients that are gear themselves (some late weapons
        // are made from an older weapon, and "at least 1" would eat a whole second one).
        internal static List<Cost> CostOf(Recipe recipe, Inventory bag)
        {
            var list = new List<Cost>();
            if (recipe == null || CostPercent.Value <= 0f) return list;
            foreach (Piece.Requirement req in recipe.m_resources)
            {
                if (req == null || req.m_resItem == null || req.m_amount <= 0 || req.m_upgraderResource) continue;
                if (req.m_resItem.m_itemData.m_shared.m_maxStackSize <= 1) continue;
                // The small subtraction keeps 25% of 4 at exactly 1 (decimals can come out a hair above).
                int amount = Mathf.Max(1, Mathf.CeilToInt(req.m_amount * CostPercent.Value / 100f - 0.0001f));
                list.Add(new Cost { Item = req.m_resItem, Amount = amount });
            }
            // A recipe that takes any one of its ingredients: the first one you have enough of.
            if (recipe.m_requireOnlyOneIngredient && list.Count > 1)
            {
                Cost pick = list.Find(c => bag != null && Materials.Count(bag, c.Name) >= c.Amount) ?? list[0];
                list.Clear();
                list.Add(pick);
            }
            return list;
        }

        // Debug no-cost mode, or a world where crafting is free.
        internal static bool IsFree(Player player)
        {
            return player.NoCostCheat() || ZoneSystem.instance.GetGlobalKey(GlobalKeys.NoCraftCost);
        }

        // ---------------------------------------------------------------- which age

        internal static Age AgeOf(Recipe recipe)
        {
            Age age = Age.Stone;
            foreach (Piece.Requirement req in recipe.m_resources)
                if (req != null && req.m_resItem != null && req.m_amount > 0) age = Later(age, Listed(req.m_resItem.name, Age.Stone));
            if (recipe.m_craftingStation != null)
            {
                // A station we've never heard of is most likely newer than everything in the lists.
                string station = recipe.m_craftingStation.name;
                age = Later(age, Listed(station, station == BasePiece ? Age.Stone : Age.Ashlands));
            }
            return age;
        }

        private static Age Later(Age a, Age b) { return a > b ? a : b; }

        private static Age Listed(string prefab, Age otherwise)
        {
            for (Age age = Age.Ashlands; age > Age.Stone; age--)
                foreach (string part in AgeNames[age].Value.Split(','))
                    if (string.Equals(part.Trim(), prefab, StringComparison.OrdinalIgnoreCase)) return age;
            return otherwise;
        }

        // ---------------------------------------------------------------- the reforge

        // Why this item can't be reforged at all, or null when it can (materials are checked apart from this).
        internal static string Refusal(ItemDrop.ItemData item, Recipe recipe)
        {
            if (recipe == null) return "This can't be crafted, so it can't be reforged.";
            Age age = AgeOf(recipe);
            string closed = StationUpgrades.Refusal(age);
            if (closed != null) return closed;
            // Don't charge for a roll that can't change anything: every chance is 0, or AlwaysChange is on and the
            // item already has the only tier that can come up.
            if (QualityTiers.TotalChance(ExceptFor(item)) <= 0f) return "No other quality can come up with these settings.";
            return null;
        }

        // The tier that can't come up for this item: its own with AlwaysChange, otherwise none (null).
        private static QualityTiers.Tier ExceptFor(ItemDrop.ItemData item)
        {
            return AlwaysChange.Value ? QualityTiers.TierOf(item) ?? QualityTiers.Common : null;
        }

        internal static bool HasMaterials(Player player, List<Cost> cost)
        {
            if (IsFree(player)) return true;
            foreach (Cost c in cost)
                if (Materials.Count(player.GetInventory(), c.Name) < c.Amount) return false;
            return true;
        }

        // Inventory.Changed works out your carried weight again and tells the game the bag changed.
        private static readonly System.Reflection.MethodInfo InventoryChanged = AccessTools.Method(typeof(Inventory), "Changed");

        // Pays, rolls and puts the new tier on the item. Returns the new tier.
        private static QualityTiers.Tier Reforge(Player player, ItemDrop.ItemData item, List<Cost> cost)
        {
            Inventory bag = player.GetInventory();
            if (!IsFree(player))
                foreach (Cost c in cost) Materials.Take(bag, c.Name, c.Amount);

            float worn = item.GetDurabilityPercentage();
            QualityTiers.Tier tier = QualityTiers.Roll(ExceptFor(item));
            QualityTiers.SetTier(item, tier);
            // The tier changes the maximum, so keep the same share of it.
            if (item.m_shared.m_useDurability) item.m_durability = worn * item.GetMaxDurability();
            InventoryChanged.Invoke(bag, new object[] { false, false });
            return tier;
        }
    }
}
