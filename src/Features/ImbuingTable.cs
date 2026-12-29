using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: the Runic Imbuing Table, a station you build that puts one random magic effect on a piece of gear.
    //
    // You use the table, click a weapon, bow, shield or armour piece in your inventory, and press Imbue. That costs a
    // few magic materials (which ones depends on the item's age), and the item gets a random effect that suits it.
    // Imbuing it again swaps the effect for a different one. There are no bad effects, and it never fails.
    //
    // It works beside the quality tiers: a tier is how well the item is made, an effect is the magic on it. An item can
    // have both, and changing one leaves the other alone.
    //
    // How it's stored: like the tier, as a line in the item's own small text store (ItemDrop.ItemData.m_customData),
    // which the game saves with the item. The key is "TGF.Imbue" and the text is the effect's id, for example
    // "Flameforged", or "Warded:Fire" for the one effect that comes in kinds.
    //
    // Which ages the table takes works like the Reforging Station's: the same upgrade pieces open them for both
    // (StationUpgrades.cs).
    //
    // This file: the settings, the list of effects and the roll. ImbuingTable.Effects.cs makes the effects work,
    // ImbuingTable.Glow.cs is the torch light, ImbuingTable.Piece.cs is the thing you build, and
    // ImbuingTable.Window.cs is the window.
    [Feature(940)]
    internal static partial class ImbuingTable
    {
        private const string Section = "ImbuingTable";
        private const string Key = "TGF.Imbue";

        internal enum Kind { None, Weapon, Shield, Armour }

        // One effect: its fixed id (saved on items, never changes) and its config options.
        internal class Effect
        {
            public string Id, Name;
            public bool Weapon, Worn;            // which gear can get it: weapons and bows, or shields and armour
            public bool NeedsDamage;             // makes no sense on a weapon that does no damage itself (some staffs)
            public ConfigEntry<float> Chance;
            public ConfigEntry<float> Power;
            public ConfigEntry<string> Colour;
        }

        // What is on an item: an effect, and for Warded also the damage type.
        internal struct Imbue
        {
            public Effect Effect;
            public HitData.DamageType Ward;
            public bool Any { get { return Effect != null; } }
            public string Text { get { return Effect == Warded ? Effect.Id + ":" + Ward : Effect.Id; } }
        }

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<string> BuildCost;
        internal static ConfigEntry<bool> NeedsRoof;
        internal static ConfigEntry<bool> DetailedModel;
        internal static ConfigEntry<float> ImbueTime;
        internal static ConfigEntry<bool> AlwaysChange;
        internal static ConfigEntry<float> WindowScale;
        internal static ConfigEntry<float> GuardianArmour;
        internal static ConfigEntry<float> BerserkerHealth;
        internal static ConfigEntry<string> TheDead;
        internal static ConfigEntry<float> GiantSize;
        internal static ConfigEntry<string> WardTypes;
        internal static ConfigEntry<HitData.DamageModifier> WardLimit;
        internal static ConfigEntry<HitData.DamageModifier> WardLimitPhysical;
        internal static ConfigEntry<string> GlowColour;
        internal static ConfigEntry<float> GlowBrightness;
        private static readonly Dictionary<ReforgingStation.Age, ConfigEntry<string>> AgeCosts =
            new Dictionary<ReforgingStation.Age, ConfigEntry<string>>();

        internal static readonly List<Effect> Effects = new List<Effect>();
        private static readonly Dictionary<string, Effect> ById = new Dictionary<string, Effect>();
        internal static Effect Flameforged, Venomous, Frostbound, Stormbound, Spiritbound, Vampiric, Berserker, Necromancer, Goliath,
            Guardian, Enduring, Windwalker, Warded, Torchlit;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "The Runic Imbuing Table: build it with the hammer, then pay some magic materials to put a random magic effect on " +
                "your gear. When off, the table leaves the build menu and the effects do nothing, but tables already built stay " +
                "standing and items keep their effect for when you turn it on again. Restart the game after changing this.");
            BuildCost = config.Bind(Section, "BuildCost", "Stone:20,FineWood:10,SurtlingCore:2",
                "What the table costs to build, as Item:amount pairs (prefab names). Restart the game after changing this.");
            NeedsRoof = config.Bind(Section, "NeedsRoof", false,
                "The table needs a roof, like the workbench. Restart the game after changing this.");
            DetailedModel = config.Bind(Section, "DetailedModel", true,
                "On: the finished, detailed table. Off: a simpler one that is lighter to draw and takes about 5 MB less graphics " +
                "memory. Restart the game after changing this.");
            ImbueTime = config.Bind(Section, "ImbueTime", 2f,
                new ConfigDescription("Seconds an imbue takes. Closing the window before it's done costs nothing.",
                    new AcceptableValueRange<float>(0f, 10f)));
            AlwaysChange = config.Bind(Section, "AlwaysChange", true,
                "On: imbuing an item again never gives the effect it already has, so you never pay for nothing. Off: it can.");
            WindowScale = config.Bind(Section, "WindowScale", 1f,
                new ConfigDescription("Size of the window. 1 = as big as fits beside your inventory.",
                    new AcceptableValueRange<float>(0.5f, 1f)));

            // What one imbue costs, by the age of the item. The ages are those of the Reforging Station.
            BindCost(config, ReforgingStation.Age.Stone, "GreydwarfEye:5");
            BindCost(config, ReforgingStation.Age.Bronze, "SurtlingCore:3");
            BindCost(config, ReforgingStation.Age.Iron, "Bloodbag:5");
            BindCost(config, ReforgingStation.Age.Silver, "FreezeGland:5");
            BindCost(config, ReforgingStation.Age.BlackMetal, "Needle:5");
            BindCost(config, ReforgingStation.Age.Mistlands, "Softtissue:5");
            BindCost(config, ReforgingStation.Age.Ashlands, "CharredBone:5");

            const string ofDamage = "% of the weapon's own damage added as ";
            Flameforged = Add(config, "Flameforged", true, false, true, 10f, "FF8A3D", ofDamage + "fire damage.");
            Venomous = Add(config, "Venomous", true, false, true, 30f, "8FE36B", ofDamage +
                "poison damage. More than the others, because the game doesn't add up poison from several hits: only the strongest counts.");
            Frostbound = Add(config, "Frostbound", true, false, true, 10f, "9FE8FF", ofDamage + "frost damage, which also slows.");
            Stormbound = Add(config, "Stormbound", true, false, true, 10f, "FFF07A", ofDamage + "lightning damage.");
            Spiritbound = Add(config, "Spiritbound", true, false, true, 15f, "E8E4FF", ofDamage +
                "spirit damage. Only some creatures feel it, mostly the dead.");
            Vampiric = Add(config, "Vampiric", true, false, true, 3f, "E0485A", "% of the damage you deal that you get back as health.");
            Berserker = Add(config, "Berserker", true, false, true, 20f, "FF5A3D", "% more damage to creatures while your health is low.");
            Necromancer = Add(config, "Necromancer", true, false, true, 25f, "B08CFF", "% more damage to the dead.");
            Goliath = Add(config, "GoliathKiller", true, false, true, 20f, "D9A066", "% more damage to creatures bigger than you.", "Goliath Killer");
            Guardian = Add(config, "Guardian", false, true, false, 10f, "9DB4CC", "% more block power, on a shield.");
            Enduring = Add(config, "Enduring", false, true, false, 3f, "8FE3B0", "% less stamina used for everything, for each piece you wear.");
            Windwalker = Add(config, "Windwalker", false, true, false, 2f, "BFF2F2", "% faster movement, for each piece you wear.");
            Warded = Add(config, "Warded", false, true, false, 1f, "78DBFF",
                "Resistance steps one piece gives. The steps are the game's own: 1 = 25% less damage, 2 = 50%, 3 = 75%, 4 = immune. " +
                "Pieces with the same damage type add up.");
            Torchlit = Add(config, "Torchlit", true, true, false, 12f, "FFC46B", "How far the light reaches, in metres.");

            BerserkerHealth = config.Bind(Section + ".Berserker", "BelowHealth", 30f,
                new ConfigDescription("Works while your health is below this % of its maximum.", new AcceptableValueRange<float>(1f, 100f)));
            TheDead = config.Bind(Section + ".Necromancer", "Creatures", "Skeleton*,Draugr*,Ghost,Wraith,Charred*",
                "Which creatures count as the dead (prefab names, * at the end = everything that starts like this).");
            GiantSize = config.Bind(Section + ".GoliathKiller", "BiggerThan", 1.5f,
                new ConfigDescription("How many times your own size (volume) a creature must be to count as bigger.",
                    new AcceptableValueRange<float>(1f, 20f)));
            GuardianArmour = config.Bind(Section + ".Guardian", "ArmourPower", 5f,
                new ConfigDescription("% more armour, on a piece of armour.", new AcceptableValueRange<float>(0f, 500f)));
            WardTypes = config.Bind(Section + ".Warded", "Types", "Blunt,Slash,Pierce,Fire,Frost,Lightning,Poison",
                "The damage types a ward can be against. One of them is picked at random.");
            WardLimit = config.Bind(Section + ".Warded", "Limit", HitData.DamageModifier.Immune,
                "The strongest a ward against fire, frost, lightning, poison or spirit can get, however many pieces you wear. Frost never " +
                "goes past VeryResistant, because the game lets someone who is immune to frost still freeze from the cold.");
            WardLimitPhysical = config.Bind(Section + ".Warded", "LimitPhysical", HitData.DamageModifier.Resistant,
                "The strongest a ward against blunt, slash or pierce can get. Immune here would make you nearly impossible to kill.");
            GlowColour = config.Bind(Section + ".Torchlit", "LightColour", "FF9E57", "Colour of the light, as hex (RRGGBB).");
            GlowBrightness = config.Bind(Section + ".Torchlit", "Brightness", 1.3f,
                new ConfigDescription("Brightness of the light.", new AcceptableValueRange<float>(0.1f, 5f)));

            // The table's prefab is always registered, also when the feature is off: the game deletes built pieces it
            // doesn't know from a world. Upgrading keeps the effect either way.
            Plugin.Harmony.PatchAll(typeof(PiecePatches));
            Plugin.Harmony.PatchAll(typeof(CarryPatches));
            if (!Enabled.Value) return;
            Plugin.Harmony.PatchAll(typeof(WindowPatches));
            Plugin.Harmony.PatchAll(typeof(EffectPatches));
            Plugin.Harmony.PatchAll(typeof(LandingPatches));
            Plugin.Harmony.PatchAll(typeof(HitPatches));
            Plugin.Harmony.PatchAll(typeof(GlowPatches));
        }

        private static void BindCost(ConfigFile config, ReforgingStation.Age age, string cost)
        {
            AgeCosts[age] = config.Bind(Section + ".Cost", age.ToString(), cost,
                "What one imbue costs for " + ReforgingStation.AgeLabel(age).ToLowerInvariant() +
                " gear, as Item:amount pairs (prefab names, up to 5). Empty = free.");
        }

        private static Effect Add(ConfigFile config, string id, bool weapon, bool worn, bool needsDamage, float power, string colour,
            string powerText, string name = null)
        {
            string s = Section + "." + id;
            var e = new Effect
            {
                Id = id, Name = name ?? id, Weapon = weapon, Worn = worn, NeedsDamage = needsDamage,
                Chance = config.Bind(s, "Chance", 10f, new ConfigDescription(
                    "How likely this effect is compared to the others that fit the item. 0 = never.", new AcceptableValueRange<float>(0f, 1000f))),
                Power = config.Bind(s, "Power", power, new ConfigDescription(powerText, new AcceptableValueRange<float>(0f, 500f))),
                Colour = config.Bind(s, "Colour", colour, "Colour of the effect's name, as hex (RRGGBB)."),
            };
            Effects.Add(e);
            ById[id] = e;
            return e;
        }

        // ---------------------------------------------------------------- effects on items

        internal static Kind KindOf(ItemDrop.ItemData item)
        {
            if (item == null || item.m_shared == null || item.m_shared.m_maxStackSize > 1) return Kind.None;
            switch (item.m_shared.m_itemType)
            {
                case ItemDrop.ItemData.ItemType.OneHandedWeapon:
                case ItemDrop.ItemData.ItemType.TwoHandedWeapon:
                case ItemDrop.ItemData.ItemType.TwoHandedWeaponLeft:
                case ItemDrop.ItemData.ItemType.Bow:
                    return Kind.Weapon;
                case ItemDrop.ItemData.ItemType.Shield:
                    return Kind.Shield;
                case ItemDrop.ItemData.ItemType.Helmet:
                case ItemDrop.ItemData.ItemType.Chest:
                case ItemDrop.ItemData.ItemType.Legs:
                case ItemDrop.ItemData.ItemType.Shoulder:
                    return Kind.Armour;
                default:
                    return Kind.None;
            }
        }

        // The effect on an item. Runs every time the game asks an item for its damage and so on, so it's kept small.
        internal static Imbue ImbueOf(ItemDrop.ItemData item)
        {
            var none = new Imbue();
            string text;
            if (item == null || item.m_customData == null || item.m_customData.Count == 0 ||
                !item.m_customData.TryGetValue(Key, out text) || text == null) return none;
            Effect e;
            if (ById.TryGetValue(text, out e)) return e == Warded ? none : new Imbue { Effect = e };
            int colon = text.IndexOf(':');
            HitData.DamageType type;
            if (colon > 0 && text.Substring(0, colon) == Warded.Id && TryType(text.Substring(colon + 1), out type))
                return new Imbue { Effect = Warded, Ward = type };
            return none;
        }

        private static bool TryType(string text, out HitData.DamageType type)
        {
            return Enum.TryParse(text.Trim(), true, out type) && WardWord(type) != null;
        }

        private static List<HitData.DamageType> Wards()
        {
            var list = new List<HitData.DamageType>();
            HitData.DamageType type;
            foreach (string part in (WardTypes.Value ?? "").Split(','))
                if (TryType(part, out type) && !list.Contains(type)) list.Add(type);
            return list;
        }

        // Every result this item can get, each with its share of the chance. Warded counts as one effect, however many
        // damage types there are; the type is picked after that.
        internal static List<KeyValuePair<Effect, float>> Possible(ItemDrop.ItemData item)
        {
            var list = new List<KeyValuePair<Effect, float>>();
            Kind kind = KindOf(item);
            if (kind == Kind.None) return list;
            Imbue old = AlwaysChange.Value ? ImbueOf(item) : new Imbue();
            float total = 0f;
            foreach (Effect e in Effects)
            {
                if (!(kind == Kind.Weapon ? e.Weapon : e.Worn) || e.Chance.Value <= 0f) continue;
                if (e.NeedsDamage && item.m_shared.m_damages.GetTotalBlockableDamage() <= 0f) continue;
                if (e == Warded ? WardsFor(old).Count == 0 : e == old.Effect) continue;
                list.Add(new KeyValuePair<Effect, float>(e, e.Chance.Value));
                total += e.Chance.Value;
            }
            for (int i = 0; i < list.Count; i++)
                list[i] = new KeyValuePair<Effect, float>(list[i].Key, list[i].Value / total);
            return list;
        }

        // The damage types a new ward can have: not the one that is already on the item.
        private static List<HitData.DamageType> WardsFor(Imbue old)
        {
            List<HitData.DamageType> wards = Wards();
            if (old.Effect == Warded) wards.Remove(old.Ward);
            return wards;
        }

        internal static Imbue Roll(ItemDrop.ItemData item)
        {
            var result = new Imbue();
            float r = UnityEngine.Random.value;
            foreach (KeyValuePair<Effect, float> p in Possible(item))
            {
                result.Effect = p.Key;   // the last one stands if rounding leaves a sliver over
                r -= p.Value;
                if (r < 0f) break;
            }
            if (result.Effect == Warded)
            {
                List<HitData.DamageType> wards = WardsFor(AlwaysChange.Value ? ImbueOf(item) : new Imbue());
                result.Ward = wards[Mathf.Min(wards.Count - 1, (int)(UnityEngine.Random.value * wards.Count))];
            }
            return result;
        }

        internal static void SetImbue(ItemDrop.ItemData item, Imbue imbue)
        {
            if (item != null && imbue.Any) item.m_customData[Key] = imbue.Text;
        }

        // ---------------------------------------------------------------- the words

        internal static string ColouredName(Imbue imbue)
        {
            string name = imbue.Effect.Name;
            if (imbue.Effect == Warded && imbue.Ward != 0) name += " (" + WardWord(imbue.Ward) + ")";
            return Coloured(imbue.Effect, name);
        }

        internal static string Coloured(Effect e, string text)
        {
            string hex = (e.Colour.Value ?? "").Trim().TrimStart('#');
            if (hex.Length != 6 && hex.Length != 8) hex = "C8C8C8";
            return "<color=#" + hex + ">" + text + "</color>";
        }

        private static string WardWord(HitData.DamageType type)
        {
            switch (type)
            {
                case HitData.DamageType.Blunt: return "blunt";
                case HitData.DamageType.Slash: return "slash";
                case HitData.DamageType.Pierce: return "pierce";
                case HitData.DamageType.Fire: return "fire";
                case HitData.DamageType.Frost: return "frost";
                case HitData.DamageType.Lightning: return "lightning";
                case HitData.DamageType.Poison: return "poison";
                case HitData.DamageType.Spirit: return "spirit";
                default: return null;
            }
        }

        // What an effect does on this kind of item, in a few words.
        internal static string Describe(Effect e, Kind kind, HitData.DamageType ward = 0)
        {
            string p = e.Power.Value.ToString("0.#");
            if (e == Flameforged) return "+" + p + "% as fire damage";
            if (e == Venomous) return "+" + p + "% as poison damage";
            if (e == Frostbound) return "+" + p + "% as frost damage";
            if (e == Stormbound) return "+" + p + "% as lightning damage";
            if (e == Spiritbound) return "+" + p + "% as spirit damage";
            if (e == Vampiric) return "heals " + p + "% of damage dealt";
            if (e == Berserker) return "+" + p + "% damage below " + BerserkerHealth.Value.ToString("0.#") + "% health";
            if (e == Necromancer) return "+" + p + "% damage to the dead";
            if (e == Goliath) return "+" + p + "% damage to bigger creatures";
            if (e == Guardian) return kind == Kind.Shield ? "+" + p + "% block power" : "+" + GuardianArmour.Value.ToString("0.#") + "% armour";
            if (e == Enduring) return "-" + p + "% stamina use";
            if (e == Windwalker) return "+" + p + "% movement speed";
            if (e == Warded) return ward == 0 ? "resists one damage type" : "resists " + WardWord(ward) + ", more with each piece";
            if (e == Torchlit) return "glows like a torch";
            return "";
        }

        // ---------------------------------------------------------------- what it costs

        internal class Cost
        {
            public ItemDrop Item;
            public int Amount;
            public string Name { get { return Item.m_itemData.m_shared.m_name; } }
        }

        private static readonly HashSet<string> Reported = new HashSet<string>();

        // "Item:amount,Item:amount" from the config. A part that isn't an item is left out, with one line in the log.
        private static List<Cost> ParseCost(string text, string setting)
        {
            var list = new List<Cost>();
            foreach (string part in (text ?? "").Split(','))
            {
                if (part.Trim().Length == 0) continue;
                string[] kv = part.Split(':');
                int amount = 0;
                GameObject prefab = kv.Length == 2 && int.TryParse(kv[1].Trim(), out amount) && ObjectDB.instance != null
                    ? ObjectDB.instance.GetItemPrefab(kv[0].Trim()) : null;
                ItemDrop drop = prefab != null ? prefab.GetComponent<ItemDrop>() : null;
                if (drop != null && amount > 0) AddCost(list, drop, amount);
                else if (Reported.Add(setting + part))
                    Plugin.Log.LogWarning("ImbuingTable: '" + part.Trim() + "' in " + setting + " is not an item and amount, left out.");
            }
            return list;
        }

        // An item that is listed twice becomes one cost with both amounts, so the check for "do you have enough" and the
        // window show what you really pay.
        private static void AddCost(List<Cost> list, ItemDrop drop, int amount)
        {
            foreach (Cost c in list)
                if (c.Name == drop.m_itemData.m_shared.m_name) { c.Amount += amount; return; }
            list.Add(new Cost { Item = drop, Amount = amount });
        }

        private static List<Cost> CostOf(Recipe recipe)
        {
            if (recipe == null) return new List<Cost>();
            ReforgingStation.Age age = ReforgingStation.AgeOf(recipe);
            return ParseCost(AgeCosts[age].Value, "Cost." + age);
        }

        private static bool HasMaterials(Player player, List<Cost> cost)
        {
            if (ReforgingStation.IsFree(player)) return true;
            foreach (Cost c in cost)
                if (Materials.Count(player.GetInventory(), c.Name) < c.Amount) return false;
            return true;
        }

        // ---------------------------------------------------------------- the imbue

        // Why this item can't be imbued at all, or null when it can (materials are checked apart from this).
        private static string Refusal(ItemDrop.ItemData item, Recipe recipe)
        {
            if (recipe == null) return "This can't be crafted, so it can't be imbued.";
            ReforgingStation.Age age = ReforgingStation.AgeOf(recipe);
            string closed = StationUpgrades.Refusal(age);
            if (closed != null) return closed;
            if (Possible(item).Count == 0) return "No other effect can come up with these settings.";
            return null;
        }

        // Inventory.Changed tells the game the bag changed.
        private static readonly System.Reflection.MethodInfo InventoryChanged = AccessTools.Method(typeof(Inventory), "Changed");

        // Pays, rolls and puts the effect on the item.
        private static Imbue DoImbue(Player player, ItemDrop.ItemData item, List<Cost> cost)
        {
            Inventory bag = player.GetInventory();
            Imbue imbue = Roll(item);
            if (!ReforgingStation.IsFree(player))
                foreach (Cost c in cost) Materials.Take(bag, c.Name, c.Amount);
            SetImbue(item, imbue);
            InventoryChanged.Invoke(bag, new object[] { false, false });
            return imbue;
        }
    }
}
