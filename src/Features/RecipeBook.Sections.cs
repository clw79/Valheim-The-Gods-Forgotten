using System;
using System.Collections.Generic;
using UnityEngine;
using ItemType = ItemDrop.ItemData.ItemType;
using Skill = Skills.SkillType;
using Tag = Piece.UsageTagFlags;

namespace TheGodsForgotten
{
    // Recipe Book: what goes together. Every group button (Weapons, Food...) is split into sections with a heading.
    // Most of it follows from what the game knows about an item: its type, the skill it uses, whether you cook it, melt it
    // or brew it. The game has no such knowledge about plain materials, so those are listed here by spawn name, in the
    // order you want to see them (ore beside its metal). A material that isn't listed, from another mod for example, gets
    // the best guess, and "Other materials" when there is none.
    internal static partial class RecipeBook
    {
        internal class Part { public Group Group; public string Title; public int Index; }

        private static readonly List<Part> Parts = new List<Part>();

        private static Part New(Group group, string title)
        {
            var part = new Part { Group = group, Title = title, Index = Parts.Count };
            Parts.Add(part);
            return part;
        }

        // In the order they are shown.
        private static readonly Part
            Swords = New(Group.Weapons, "Swords"), Axes = New(Group.Weapons, "Axes"), Maces = New(Group.Weapons, "Maces and hammers"),
            Knives = New(Group.Weapons, "Knives"), Spears = New(Group.Weapons, "Spears"), Polearms = New(Group.Weapons, "Polearms"),
            Fists = New(Group.Weapons, "Fist weapons"), Bows = New(Group.Weapons, "Bows"), Arrows = New(Group.Weapons, "Arrows"),
            Crossbows = New(Group.Weapons, "Crossbows"), Bolts = New(Group.Weapons, "Bolts"), Staffs = New(Group.Weapons, "Staffs"),
            Shields = New(Group.Weapons, "Shields"), Bombs = New(Group.Weapons, "Bombs and siege ammunition"),
            OtherWeapons = New(Group.Weapons, "Other weapons"),

            Sets = New(Group.Armour, "Armour sets"), Capes = New(Group.Armour, "Capes"), Trinkets = New(Group.Armour, "Trinkets"),
            Accessories = New(Group.Armour, "Belts and accessories"), Clothes = New(Group.Armour, "Clothes and hats"),

            Handy = New(Group.Tools, "Building and farming"), Pickaxes = New(Group.Tools, "Pickaxes"),
            Torches = New(Group.Tools, "Torches and lanterns"), Fishing = New(Group.Tools, "Fishing"),
            Saddles = New(Group.Tools, "Saddles"), Tankards = New(Group.Tools, "Tankards"), OtherTools = New(Group.Tools, "Other tools"),

            Meals = New(Group.Food, "Meals"), Feasts = New(Group.Food, "Feasts"), Meads = New(Group.Food, "Meads"),
            Fresh = New(Group.Food, "Berries, mushrooms and vegetables"), Meat = New(Group.Food, "Raw meat and fish"),
            Ingredients = New(Group.Food, "Cooking ingredients"), Uncooked = New(Group.Food, "Ready to cook"),
            MeadBases = New(Group.Food, "Mead bases"),

            Metals = New(Group.Materials, "Ores and metals"), Woods = New(Group.Materials, "Wood"),
            Stones = New(Group.Materials, "Stone and fuel"), Hides = New(Group.Materials, "Hides, cloth and thread"),
            Creature = New(Group.Materials, "From creatures"), Plants = New(Group.Materials, "Seeds and plants"),
            Magic = New(Group.Materials, "Magic and boss items"), Valuables = New(Group.Materials, "Gems and valuables"),
            Idols = New(Group.Materials, "Upgrade idols"), Moulds = New(Group.Materials, "Moulds"), Casts = New(Group.Materials, "Casts"),
            Quest = New(Group.Materials, "Keys and quest items"), OtherMaterials = New(Group.Materials, "Other materials"),
            Trophies = New(Group.Materials, "Trophies"),

            Stations = New(Group.Building, "Crafting stations and their upgrades"),
            Processing = New(Group.Building, "Smelting, cooking and brewing"), Storage = New(Group.Building, "Storage"),
            Crops = New(Group.Building, "Crops and trees"), Walls = New(Group.Building, "Walls"), Floors = New(Group.Building, "Floors"),
            Roofs = New(Group.Building, "Roofs"), Doors = New(Group.Building, "Doors and windows"), Stairs = New(Group.Building, "Stairs"),
            Beams = New(Group.Building, "Beams, poles and arches"), Lights = New(Group.Building, "Fires and lights"),
            Furniture = New(Group.Building, "Furniture"), Decor = New(Group.Building, "Decoration"),
            Defence = New(Group.Building, "Defence"), Transport = New(Group.Building, "Ships, carts and portals"),
            Piles = New(Group.Building, "Stacks and piles"), OtherPieces = New(Group.Building, "Other pieces");

        // Spawn names, in the order they are shown.
        private static readonly Dictionary<Part, string> Listed = new Dictionary<Part, string>
        {
            { Metals, "CopperOre CopperScrap Copper TinOre Tin BronzeScrap Bronze BronzeNails IronOre IronScrap Iron IronNails " +
                "SilverOre Silver BlackMetalScrap BlackMetal FlametalOreNew FlametalNew FlametalOre Flametal GoldOre Gold Chain Hook BarrelRings Ironpit" },
            { Woods, "Wood FineWood RoundLog ElderBark YggdrasilWood Blackwood Frostwood BarkaBranch Resin Tar" },
            { Stones, "Stone StoneRock Flint Obsidian Crystal BlackMarble Grausten SulfurStone ProustitePowder CeramicPlate Ice " +
                "SharpeningStone Coal CharcoalResin MemorialCoal FrozenFuel" },
            { Hides, "LeatherScraps Leatherstraps DeerHide TrollHide BjornHide WolfPelt LoxPelt ScaleHide AskHide SealHide MooseHide WolfHairBundle " +
                "ElakingHairBundle LinenThread JuteRed JuteBlue NornThread CandleWick" },
            { Creature, "Feathers BoneFragments WitheredBone CharredBone Charredskull HardAntler GreydwarfEye BjornPaw UndeadBjornRibcage " +
                "Ooze Bloodbag Guck Entrails Chitin SerpentScale WolfFang WolfClaw FreezeGland Needle Carapace Mandible Bilebag GiantBloodSack " +
                "AskBladder AsksvinCarrionSkull AsksvinCarrionNeck AsksvinCarrionRibcage AsksvinCarrionPelvic MorgenSinew MorgenHeart MoleClaws " +
                "BonemawSerpentScale BonemawSerpentTooth MooseSinew OozeMork QueenBee AsksvinEgg" },
            { Plants, "BeechSeeds BirchSeeds Acorn FirCone PineCone FirConeFrost CarrotSeeds TurnipSeeds OnionSeeds KaleSeeds OatSeeds PoteitrSeeds " +
                "VineberrySeeds VineGreenSeeds AncientSeed Flax Root WrithanRoots" },
            { Magic, "SurtlingCore BlackCore MoltenCore FrostCore ShieldCore Softtissue Sap Eitr Wisp Ectoplasm Thunderstone YmirRemains " +
                "CelestialFeather FaderEmber OrbFrostFire OrbThunderBlood HatefulBlood DragonEgg DragonTear GoblinTotem YagluthDrop QueenDrop FaderDrop FrozenKingDrop" },
            { Valuables, "Coins Amber AmberPearl Ruby SilverNecklace AncientCoin GemstoneRed GemstoneGreen GemstoneBlue AncientGemstoneBlack " +
                "AncientGemstoneGreen AncientGemstoneOrange AncientGemstonePurple CrownJewel Pot_Shard_Green Pot_Shard_Red" },
            { Quest, "CryptKey DvergrKeyFragment DvergrKey BloodGoldKey HildirKey_forestcrypt HildirKey_mountaincave HildirKey_plainsfortress " +
                "chest_hildir1 chest_hildir2 chest_hildir3 BellFragment Bell DyrnwynBladeFragment DyrnwynHiltFragment DyrnwynTipFragment " +
                "AxeHead1 AxeHead2 ScytheHandle" },
            { Ingredients, "Barley BarleyFlour Oat OatFlour BreadDough Turnip ChickenEgg VoltureEgg Dandelion Thistle FreshSeaweed SpiceForests SpiceOceans SpiceMountains " +
                "SpicePlains SpiceMistlands SpiceAshlands SpiceDeepNorth PowderedDragonEgg PungentPebbles FragrantBundle CuredSquirrelHamstring" },
            { Meat, "RawMeat DeerMeat BjornMeat NeckTail WolfMeat LoxMeat ChickenMeat HareMeat BugMeat SerpentMeat AsksvinMeat VoltureMeat " +
                "BoneMawSerpentMeat MooseMeat SealBlubber FishAnglerRaw" },
            { Bombs, "TurretBoltWood TurretBolt TurretBoltFlametal TurretBoltBloodgold Catapult_ammo BombSiege Catapult_Ammo_BloodGold" },
            { Handy, "Hammer Hoe Cultivator Scythe Shovel Feaster" },
            { Torches, "Torch TorchMist Lantern Lantern_hooded Lantern_DN Sparkler" },
            { Fishing, "FishingRod FishingBait FishingBaitForest FishingBaitSwamp FishingBaitCave FishingBaitPlains FishingBaitOcean FishingBaitMistlands " +
                "FishingBaitAshlands FishingBaitDeepNorth" },
            { OtherTools, "GrapplingHook DvergrNeedle MechanicalSpring CharredCogwheel BarberKit" }
        };

        // The gear creatures carry, and leftovers in the game's files. You can never have them. They are easy to tell apart:
        // the game never gave them a name to translate, so this is their real name ("$item_club" is your own club).
        // Left out unless some mod gives them a recipe.
        private static readonly HashSet<string> NotForPlayers = new HashSet<string>
        {
            "Club", "Bow", "Torch", "Unarmed", "Iron plate armor", "Charred Sword", "Ironhead arrow", "Dragur axe", "Bronze sword", "Flint spear",
            "Brute sword", "Brute taunt", "Fire Skeleton Sword", "fireballattack", "heal", "LOG", "Cheat sword", "Cheat sledge", "CAPE TEST",
            "Yagluth thing", "Bonemass heart", "Elder heart", "Stamina Greydwarf", "Stamina Troll", "Stamina Wraith"
        };
        private static readonly string[] OldLeftovers = { "ShieldKnight", "SwordIronFire" };   // spawn names

        private static readonly Dictionary<string, KeyValuePair<Part, int>> Places = ReadListed();

        private static Dictionary<string, KeyValuePair<Part, int>> ReadListed()
        {
            var places = new Dictionary<string, KeyValuePair<Part, int>>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<Part, string> list in Listed)
            {
                string[] names = list.Value.Split(' ');
                for (int i = 0; i < names.Length; i++) places[names[i]] = new KeyValuePair<Part, int>(list.Key, i);
            }
            return places;
        }

        // What the recipes, stations and creatures say about each item, by its raw name.
        private static readonly HashSet<string> Crafted = new HashSet<string>(), Changed = new HashSet<string>(), Molten = new HashSet<string>(),
            Brewed = new HashSet<string>(), Cooked = new HashSet<string>(), Idol = new HashSet<string>(), Dropped = new HashSet<string>();

        // Gives every entry its section and its place in it. Runs once, after the lists are read.
        private static void Sort(ObjectDB db)
        {
            foreach (HashSet<string> set in new[] { Crafted, Changed, Molten, Brewed, Cooked, Idol }) set.Clear();
            foreach (Recipe r in db.m_recipes)
            {
                if (r == null || !r.m_enabled) continue;
                if (r.m_item != null) Crafted.Add(Raw(r.m_item));
                if (r.m_resources == null) continue;
                foreach (Piece.Requirement q in r.m_resources)
                    if (q != null && q.m_upgraderResource && q.m_resItem != null) Idol.Add(Raw(q.m_resItem));
            }
            foreach (Change c in Changes)
            {
                Changed.Add(Raw(c.To));
                bool eaten = c.To.m_itemData.m_shared.m_itemType == ItemType.Consumable;
                if (c.Fuel != null && !eaten) { Molten.Add(Raw(c.From)); Molten.Add(Raw(c.To)); }
                if (c.Brewed) Brewed.Add(Raw(c.From));
                else if (eaten) Cooked.Add(Raw(c.From));
            }

            // Armour pieces that belong to one set.
            var sets = new Dictionary<string, List<Entry>>();
            foreach (Entry e in Entries)
            {
                if (e.Item == null || !IsClothing(e.Item.m_itemData.m_shared.m_itemType)) continue;
                string set = SetOf(e.Prefab);
                List<Entry> list;
                if (!sets.TryGetValue(set, out list)) sets[set] = list = new List<Entry>();
                list.Add(e);
            }

            int n = 0;
            foreach (Entry e in Entries)
            {
                e.Rank = 0f;
                e.Beside = "";
                if (e.Piece != null) e.Part = PlacePiece(e);
                else e.Part = PlaceItem(e, e.Item.m_itemData.m_shared, sets);
                e.Group = e.Part.Group;
                if (e.Part == OtherMaterials || e.Part == OtherPieces) n++;
            }
            Plugin.Log.LogInfo("RecipeBook: " + n + " things fit no section and are under \"Other\".");
        }

        // Section by section, and inside a section the things that go together beside each other.
        private static int BySection(Entry a, Entry b)
        {
            int c = a.Part.Index.CompareTo(b.Part.Index);
            if (c == 0) c = a.Rank.CompareTo(b.Rank);
            if (c == 0) c = string.Compare(a.Beside, b.Beside, StringComparison.OrdinalIgnoreCase);
            if (c == 0) c = string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
            return c != 0 ? c : string.CompareOrdinal(a.Prefab, b.Prefab);
        }

        // ---------------------------------------------------------------- items

        private static bool IsClothing(ItemType t) { return t == ItemType.Helmet || t == ItemType.Chest || t == ItemType.Legs; }

        // "HelmetBronze", "ArmorBronzeChest" and "ArmorBronzeLegs" all give "bronze".
        private static string SetOf(string prefab)
        {
            string s = prefab.ToLowerInvariant().Replace("fw_", "").Replace("_", "").Replace("helmetdn", "helmetdeepnorth");
            foreach (string word in new[] { "helmet", "armor", "chest", "legs", "leggings", "cuirass", "greaves", "hood" }) s = s.Replace(word, "");
            return s == "drake" ? "wolf" : s;   // the wolf set has the drake helmet
        }

        private static Part PlaceItem(Entry e, ItemDrop.ItemData.SharedData s, Dictionary<string, List<Entry>> sets)
        {
            KeyValuePair<Part, int> place;
            if (Places.TryGetValue(e.Prefab, out place))
            {
                e.Rank = place.Value;
                return place.Key;
            }
            string prefab = e.Prefab.ToLowerInvariant();
            e.Rank = 1000f;   // after the ones listed by name
            switch (s.m_itemType)
            {
                case ItemType.Helmet:
                case ItemType.Chest:
                case ItemType.Legs:
                    List<Entry> set = sets[SetOf(e.Prefab)];
                    bool whole = false;
                    float armour = 0f;
                    foreach (Entry other in set)
                    {
                        ItemDrop.ItemData.SharedData o = other.Item.m_itemData.m_shared;
                        if (o.m_itemType != s.m_itemType) whole = true;
                        armour = Mathf.Max(armour, o.m_armor);
                    }
                    e.Rank = whole ? armour : 0f;   // light sets first, like the order you make them in
                    e.Beside = whole ? SetOf(e.Prefab) + (s.m_itemType == ItemType.Helmet ? 1 : s.m_itemType == ItemType.Chest ? 2 : 3)
                        : e.Prefab;
                    return whole ? Sets : Clothes;
                case ItemType.Shoulder: e.Rank = s.m_armor; return Capes;
                case ItemType.Trinket: e.Rank = 0f; e.Beside = e.Prefab; return Trinkets;
                case ItemType.Utility:
                case ItemType.Hands: return Accessories;
                case ItemType.Shield: e.Rank = s.m_blockPower; return Shields;
                case ItemType.Torch: return Torches;
                case ItemType.Tool: return Handy;
                case ItemType.Trophy: return Trophies;
                case ItemType.Fish: return Meat;
                case ItemType.Ammo:
                case ItemType.AmmoNonEquipable:
                    e.Rank = s.m_damages.GetTotalDamage();
                    if (prefab.Contains("fishingbait")) return Fishing;
                    return prefab.Contains("bolt") || (s.m_ammoType ?? "").Contains("bolt") ? Bolts :
                        prefab.Contains("arrow") || (s.m_ammoType ?? "").Contains("arrow") ? Arrows : Bombs;
                case ItemType.OneHandedWeapon:
                case ItemType.TwoHandedWeapon:
                case ItemType.TwoHandedWeaponLeft:
                case ItemType.Attach_Atgeir:
                case ItemType.Bow:
                    return PlaceWeapon(e, s, prefab);
                case ItemType.Consumable:
                    return PlaceFood(e, s, prefab);
                default:
                    return PlaceMaterial(e, s, prefab);
            }
        }

        private static Part PlaceWeapon(Entry e, ItemDrop.ItemData.SharedData s, string prefab)
        {
            if (prefab.StartsWith("tankard", StringComparison.Ordinal)) return Tankards;
            e.Rank = s.m_damages.GetTotalDamage();   // weak ones first, like the order you make them in
            if (s.m_itemType == ItemType.OneHandedWeapon && s.m_maxStackSize > 1) return Bombs;   // you throw them away
            if (prefab.Contains("staff")) return Staffs;
            switch (s.m_skillType)
            {
                case Skill.Swords: return Swords;
                case Skill.Axes:
                case Skill.WoodCutting: return Axes;
                case Skill.Clubs: return Maces;
                case Skill.Knives: return Knives;
                case Skill.Spears: return Spears;
                case Skill.Polearms: return Polearms;
                case Skill.Unarmed: return Fists;
                case Skill.Bows: return Bows;
                case Skill.Crossbows: return Crossbows;
                case Skill.ElementalMagic:
                case Skill.BloodMagic: return Staffs;
                case Skill.Pickaxes: return Pickaxes;
                case Skill.Fishing: return Fishing;
                case Skill.Farming: return Handy;
                default: return OtherWeapons;
            }
        }

        private static Part PlaceFood(Entry e, ItemDrop.ItemData.SharedData s, string prefab)
        {
            float worth = s.m_food + s.m_foodStamina + s.m_foodEitr;
            e.Rank = worth;   // simple food first
            if (prefab.StartsWith("feast", StringComparison.Ordinal)) return Feasts;
            bool made = Crafted.Contains(e.Raw) || Changed.Contains(e.Raw);
            if (worth <= 0f && (made || prefab.StartsWith("mead", StringComparison.Ordinal)))
            {
                e.Rank = 0f;
                e.Beside = e.Prefab;   // MeadHealthMinor, MeadHealthMedium...
                return Meads;
            }
            return made ? Meals : Fresh;
        }

        private static Part PlaceMaterial(Entry e, ItemDrop.ItemData.SharedData s, string prefab)
        {
            if (Idol.Contains(e.Raw) || prefab.StartsWith("upgrader", StringComparison.Ordinal)) { e.Beside = e.Prefab; return Idols; }
            if (Brewed.Contains(e.Raw) || prefab.StartsWith("meadbase", StringComparison.Ordinal)) { e.Beside = e.Prefab; return MeadBases; }
            if (Cooked.Contains(e.Raw)) return Crafted.Contains(e.Raw) ? Uncooked : Meat;
            if (prefab.StartsWith("mold", StringComparison.Ordinal)) return Moulds;
            if (prefab.EndsWith("uncooked", StringComparison.Ordinal)) return Casts;   // the food ones were caught above
            if (prefab.StartsWith("saddle", StringComparison.Ordinal)) return Saddles;
            if (Molten.Contains(e.Raw)) return Metals;
            if (s.m_value > 0) return Valuables;
            // Guesses, for things from other mods.
            if (prefab.EndsWith("seeds", StringComparison.Ordinal) || prefab.EndsWith("seed", StringComparison.Ordinal)) return Plants;
            if (prefab.EndsWith("ore", StringComparison.Ordinal) || prefab.Contains("ingot") || prefab.EndsWith("nails", StringComparison.Ordinal)) return Metals;
            if (prefab.EndsWith("wood", StringComparison.Ordinal)) return Woods;
            if (prefab.EndsWith("hide", StringComparison.Ordinal) || prefab.EndsWith("pelt", StringComparison.Ordinal) || prefab.Contains("leather")) return Hides;
            if (prefab.EndsWith("meat", StringComparison.Ordinal)) return Meat;
            if (Dropped.Contains(e.Raw)) return Creature;
            return s.m_itemType == ItemType.Misc ? Quest : OtherMaterials;
        }

        // ---------------------------------------------------------------- building pieces

        private static Part PlacePiece(Entry e)
        {
            e.Rank = e.MenuPlace;   // the order of the hammer's own menu, which already keeps wood by wood and stone by stone
            GameObject go = e.Piece.gameObject;
            CraftingStation station = go.GetComponent<CraftingStation>();
            StationExtension extension = go.GetComponent<StationExtension>();
            if (station != null || (extension != null && extension.m_craftingStation != null))
            {
                // The upgrades of a station right behind it.
                e.Rank = 0f;
                e.Beside = Shown((station ?? extension.m_craftingStation).m_name) + (station != null ? " 1" : " 2" + e.Name);
                return Stations;
            }
            Tag tags = e.Piece.m_usage;
            if (go.GetComponent<Plant>() != null) return Crops;
            if (go.GetComponent<Smelter>() != null || go.GetComponent<CookingStation>() != null || go.GetComponent<Fermenter>() != null) return Processing;
            if (Has(tags, Tag.Stacks)) return Piles;
            if (Has(tags, Tag.Transport)) return Transport;
            if (go.GetComponent<Container>() != null) return Storage;
            if (Has(tags, Tag.Crafting) && !Has(tags, Tag.Lighting)) return Processing;
            if (Has(tags, Tag.Doors)) return Doors;
            if (Has(tags, Tag.Defense)) return Defence;
            if (Has(tags, Tag.Lighting)) return Lights;
            if (Has(tags, Tag.Stairs)) return Stairs;
            if (Has(tags, Tag.Roof)) return Roofs;
            if (Has(tags, Tag.Wall)) return Walls;
            if (Has(tags, Tag.Floor)) return Floors;
            if (Has(tags, Tag.Architecture) || Has(tags, Tag.Building)) return Beams;
            if (Has(tags, Tag.Furniture)) return Furniture;
            if (Has(tags, Tag.Decor) || Has(tags, Tag.Seasonal) || Has(tags, Tag.Storage)) return Decor;
            // Pieces from other mods often have no tags, only a tab in the hammer's menu.
            if (e.Piece.m_category == Piece.PieceCategory.Crafting) return Processing;
            if (e.Piece.m_category == Piece.PieceCategory.Furniture) return Furniture;
            return OtherPieces;
        }

        private static bool Has(Tag tags, Tag tag) { return (tags & tag) != 0; }
    }
}
