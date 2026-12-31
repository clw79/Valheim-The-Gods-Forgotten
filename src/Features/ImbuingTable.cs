using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: the Runic Imbuing Table, a station you build that puts magic enchantments on your gear.
    //
    // An item has room for one enchantment per star: none without a star, one with one star, two with two, and so on.
    // You use the table, click the item in your inventory and press Imbue. That costs a few magic materials (which ones
    // depends on the item's age) and gives a random enchantment that suits the item. Don't like it? Imbue again for a
    // different one. Like it? Lock it in. It then stays for good, and you can start on the next one if there's a star left.
    //
    // It works beside the quality tiers: a tier is how well the item is made, an enchantment is the magic on it. An item
    // can have both, and changing one leaves the other alone.
    //
    // How it's stored: like the tier, as a line in the item's own small text store (ItemDrop.ItemData.m_customData),
    // which the game saves with the item. The key is "TGF.Imbue" and the text is a list, for example
    // "Sharpness,Looting,~Frost". The ~ marks the one that isn't locked in yet.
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

        // The six lists of enchantments. An effect can be on several.
        [Flags]
        internal enum Kind { None = 0, Weapon = 1, Axe = 2, Bow = 4, Armour = 8, Shield = 16, Pick = 32 }
        private const Kind Fighting = Kind.Weapon | Kind.Axe | Kind.Bow,
            Wearable = Kind.Armour | Kind.Shield, All = (Kind)63;

        // One effect: its fixed id (saved on items, never changes) and its config options.
        internal class Effect
        {
            public string Id, Name;
            public Kind For;                     // which gear can get it
            public bool NeedsDamage;             // makes no sense on a weapon that does no damage itself (some staffs)
            public HitData.DamageType Against;   // for the elemental protections: the damage type
            public bool IsWard;                  // protection against one type of damage; an item can only have one of these
            public ConfigEntry<float> Chance;
            public ConfigEntry<float> Power;
            public ConfigEntry<string> Colour;
        }

        // One enchantment on an item.
        internal struct Imbue
        {
            public Effect Effect;
            public bool Locked;
            public bool Any { get { return Effect != null; } }
        }

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<string> BuildCost;
        internal static ConfigEntry<bool> NeedsRoof;
        internal static ConfigEntry<bool> DetailedModel;
        internal static ConfigEntry<float> ImbueTime;
        internal static ConfigEntry<bool> AlwaysChange;
        internal static ConfigEntry<float> WindowScale;
        internal static ConfigEntry<int> SlotsPerStar;
        internal static ConfigEntry<string> TheDead;
        internal static ConfigEntry<float> GiantSize;
        internal static ConfigEntry<bool> SetMakesImmune;
        internal static ConfigEntry<float> PickStamina;
        internal static ConfigEntry<string> GlowColour;
        internal static ConfigEntry<float> GlowBrightness;
        private static readonly Dictionary<ReforgingStation.Age, ConfigEntry<string>> AgeCosts =
            new Dictionary<ReforgingStation.Age, ConfigEntry<string>>();

        internal static readonly List<Effect> Effects = new List<Effect>();
        private static readonly Dictionary<string, Effect> ById = new Dictionary<string, Effect>();
        internal static Effect Sharpness, FireAspect, Knockback, Looting, Smite, Poison, Lightning, Torchlight, Goliath, Frost, Unbreaking,
            Efficiency, Fortune, Power, Punch, Flame, FasterReload,
            Protection, FireProtection, ProjectileProtection, PoisonProtection, FrostProtection, LightningProtection,
            LessStamina, MoreHealth, Blocking;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "The Runic Imbuing Table: build it with the hammer, then pay some magic materials to put random enchantments on " +
                "your gear. When off, the table leaves the build menu and the enchantments do nothing, but tables already built stay " +
                "standing and items keep theirs for when you turn it on again. Restart the game after changing this.");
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
                "On: imbuing again never gives the enchantment you just had, so you never pay for nothing. Off: it can.");
            SlotsPerStar = config.Bind(Section, "EnchantmentsPerStar", 1,
                new ConfigDescription("How many enchantments an item can carry for each star. An item without a star can't have any.",
                    new AcceptableValueRange<int>(1, 3)));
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
            // Weapons, axes and bows.
            Sharpness = Add(config, "Sharpness", "Sharpness", Kind.Weapon | Kind.Axe, true, 10f, "E6E6E6", "% more blunt, slash and pierce damage.");
            Power = Add(config, "Power", "Power", Kind.Bow, true, 10f, "E6E6E6", "% more damage to creatures, arrow or bolt included.");
            FireAspect = Add(config, "FireAspect", "Fire Aspect", Kind.Weapon | Kind.Axe, true, 10f, "FF8A3D", ofDamage + "fire damage.");
            Flame = Add(config, "Flame", "Flame", Kind.Bow, true, 10f, "FF8A3D", ofDamage + "fire damage.");
            Knockback = Add(config, "Knockback", "Knockback", Kind.Weapon | Kind.Axe, true, 60f, "C9B48A", "% harder push.");
            Punch = Add(config, "Punch", "Punch", Kind.Bow, true, 100f, "C9B48A", "% harder push.");
            Looting = Add(config, "Looting", "Looting", Fighting, true, 25f, "FFD75E",
                "% more loot from creatures you kill. A drop of one item has this chance to be two.");
            Smite = Add(config, "Smite", "Smite", Fighting, true, 25f, "B08CFF", "% more damage to the dead.");
            Poison = Add(config, "Poison", "Poison", Fighting, true, 30f, "8FE36B", ofDamage +
                "poison damage. More than the others, because the game doesn't add up poison from several hits: only the strongest counts.");
            Lightning = Add(config, "Lightning", "Lightning", Fighting, true, 10f, "FFF07A", ofDamage + "lightning damage.");
            Frost = Add(config, "Frost", "Frost", Fighting, true, 10f, "9FE8FF", ofDamage + "frost damage, which also slows.");
            Goliath = Add(config, "GoliathKiller", "Goliath Killer", Fighting, true, 20f, "D9A066", "% more damage to creatures bigger than you.");
            FasterReload = Add(config, "FasterReload", "Faster Reload", Kind.Bow, false, 25f, "BFF2F2", "% less time to reload a crossbow.");
            // Tools for wood and stone.
            Efficiency = Add(config, "Efficiency", "Efficiency", Kind.Axe | Kind.Pick, false, 25f, "9DD9C8",
                "% more damage to trees and wood (axes), or to stone and ore (pickaxes).");
            Fortune = Add(config, "Fortune", "Fortune", Kind.Axe | Kind.Pick, false, 25f, "7CF0A0",
                "% more wood from trees (axes), or stone and ore (pickaxes). Each piece that drops has this chance to be two.");
            // Shields and armour.
            Blocking = Add(config, "Blocking", "Blocking", Kind.Shield, false, 10f, "9DB4CC", "% more block power.");
            Protection = Add(config, "Protection", "Protection", Wearable, false, 4f, "9DB4CC", "% less damage from everything, for each piece.");
            FireProtection = Ward(config, "FireProtection", "Fire Protection", HitData.DamageType.Fire, "FF8A3D");
            ProjectileProtection = Ward(config, "ProjectileProtection", "Projectile Protection", 0, "D8C79A");
            PoisonProtection = Ward(config, "PoisonProtection", "Poison Protection", HitData.DamageType.Poison, "8FE36B");
            FrostProtection = Ward(config, "FrostProtection", "Frost Protection", HitData.DamageType.Frost, "9FE8FF");
            LightningProtection = Ward(config, "LightningProtection", "Lightning Protection", HitData.DamageType.Lightning, "FFF07A");
            LessStamina = Add(config, "LessStamina", "Less Stamina Use", Wearable | Kind.Pick, false, 3f, "8FE3B0",
                "On shields and armour: % less stamina used for everything, for each piece.");
            MoreHealth = Add(config, "MoreHealth", "More HP", Wearable, false, 10f, "FF7A8A", "Extra maximum health, for each piece.");
            // Everything, or nearly.
            Unbreaking = Add(config, "Unbreaking", "Unbreaking", All, false, 50f, "B9C4D0", "% more durability.");
            Torchlight = Add(config, "Torchlight", "Torchlight", All, false, 12f, "FFC46B", "How far the light reaches, in metres.");

            TheDead = config.Bind(Section + ".Smite", "Creatures", "Skeleton*,Draugr*,Ghost,Wraith,Charred*",
                "Which creatures count as the dead (prefab names, * at the end = everything that starts like this).");
            GiantSize = config.Bind(Section + ".GoliathKiller", "BiggerThan", 1.5f,
                new ConfigDescription("How many times your own size (volume) a creature must be to count as bigger.",
                    new AcceptableValueRange<float>(1f, 20f)));
            PickStamina = config.Bind(Section + ".LessStamina", "PickaxePower", 15f,
                new ConfigDescription("On a pickaxe: % less stamina for each swing.", new AcceptableValueRange<float>(0f, 100f)));
            SetMakesImmune = config.Bind(Section, "FullSetIsImmune", true,
                "On: helmet, cape, chest and legs that all have the same protection (fire, frost, poison, lightning or projectile) make you " +
                "immune to it. Off: four pieces protect like three, 75%.");
            GlowColour = config.Bind(Section + ".Torchlight", "LightColour", "FF9E57", "Colour of the light, as hex (RRGGBB).");
            GlowBrightness = config.Bind(Section + ".Torchlight", "Brightness", 1.3f,
                new ConfigDescription("Brightness of the light.", new AcceptableValueRange<float>(0.1f, 5f)));

            // The table's prefab is always registered, also when the feature is off: the game deletes built pieces it
            // doesn't know from a world. Upgrading keeps the effect either way.
            Plugin.Harmony.PatchAll(typeof(PiecePatches));
            Plugin.Harmony.PatchAll(typeof(CarryPatches));
            if (!Enabled.Value) return;
            Plugin.Harmony.PatchAll(typeof(WindowPatches));
            Plugin.Harmony.PatchAll(typeof(EffectPatches));
            Plugin.Harmony.PatchAll(typeof(LandingPatches));
            Plugin.Harmony.PatchAll(typeof(LootPatches));
            Plugin.Harmony.PatchAll(typeof(FortunePatches));
            Plugin.Harmony.PatchAll(typeof(FortuneDrops));
            Plugin.Harmony.PatchAll(typeof(HitPatches));
            Plugin.Harmony.PatchAll(typeof(GlowPatches));
        }

        private static void BindCost(ConfigFile config, ReforgingStation.Age age, string cost)
        {
            AgeCosts[age] = config.Bind(Section + ".Cost", age.ToString(), cost,
                "What one imbue costs for " + ReforgingStation.AgeLabel(age).ToLowerInvariant() +
                " gear, as Item:amount pairs (prefab names, up to 5). Empty = free.");
        }

        private static Effect Add(ConfigFile config, string id, string name, Kind gear, bool needsDamage, float power, string colour,
            string powerText)
        {
            string s = Section + "." + id;
            var e = new Effect
            {
                Id = id, Name = name, For = gear, NeedsDamage = needsDamage,
                Chance = config.Bind(s, "Chance", 10f, new ConfigDescription(
                    "How likely this enchantment is compared to the others that fit the item. 0 = never.", new AcceptableValueRange<float>(0f, 1000f))),
                Power = config.Bind(s, "Power", power, new ConfigDescription(powerText, new AcceptableValueRange<float>(0f, 500f))),
                Colour = config.Bind(s, "Colour", colour, "Colour of the enchantment's name, as hex (RRGGBB)."),
            };
            Effects.Add(e);
            ById[id] = e;
            return e;
        }

        private static Effect Ward(ConfigFile config, string id, string name, HitData.DamageType type, string colour)
        {
            Effect e = Add(config, id, name, Wearable, false, 1f, colour,
                "Resistance steps one piece gives. The steps are the game's own: 1 = 25% less damage, 2 = 50%, 3 = 75%. Pieces add up, " +
                "and a full set of armour makes you immune (FullSetIsImmune).");
            e.IsWard = true;
            e.Against = type;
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
                    switch (item.m_shared.m_skillType)
                    {
                        case Skills.SkillType.Axes: return Kind.Axe;
                        case Skills.SkillType.Pickaxes: return Kind.Pick;
                        case Skills.SkillType.Bows:
                        case Skills.SkillType.Crossbows: return Kind.Bow;
                        default: return Kind.Weapon;
                    }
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

        private static readonly Imbue[] Nothing = new Imbue[0];
        private static readonly Dictionary<string, Imbue[]> Read = new Dictionary<string, Imbue[]>();

        // The enchantments on an item, in the order they were put on. Runs every time the game asks an item for its damage
        // and so on, so each text is taken apart only once.
        internal static Imbue[] ImbuesOf(ItemDrop.ItemData item)
        {
            string text;
            if (item == null || item.m_customData == null || item.m_customData.Count == 0 ||
                !item.m_customData.TryGetValue(Key, out text) || string.IsNullOrEmpty(text)) return Nothing;
            Imbue[] result;
            if (Read.TryGetValue(text, out result)) return result;
            var list = new List<Imbue>();
            foreach (string part in text.Split(','))
            {
                bool open = part.StartsWith("~", StringComparison.Ordinal);
                string id = open ? part.Substring(1) : part;
                string now;
                if (OldNames.TryGetValue(id, out now)) { id = now; open = true; }
                Effect e;
                if (ById.TryGetValue(id, out e) && !list.Exists(i => i.Effect == e)) list.Add(new Imbue { Effect = e, Locked = !open });
            }
            return Read[text] = list.ToArray();
        }

        // Effects from the first test builds, and what they are now. They come in as not locked, so you can still change them.
        private static readonly Dictionary<string, string> OldNames = new Dictionary<string, string>
        {
            { "Flameforged", "FireAspect" }, { "Venomous", "Poison" }, { "Frostbound", "Frost" }, { "Stormbound", "Lightning" },
            { "Spiritbound", "Smite" }, { "Necromancer", "Smite" }, { "Vampiric", "Sharpness" }, { "Berserker", "Sharpness" },
            { "Torchlit", "Torchlight" }, { "Guardian", "Protection" }, { "Enduring", "LessStamina" }, { "Windwalker", "LessStamina" },
            { "Warded:Fire", "FireProtection" }, { "Warded:Frost", "FrostProtection" }, { "Warded:Poison", "PoisonProtection" },
            { "Warded:Lightning", "LightningProtection" }, { "Warded:Pierce", "ProjectileProtection" },
            { "Warded:Blunt", "Protection" }, { "Warded:Slash", "Protection" },
        };

        internal static bool Has(ItemDrop.ItemData item, Effect effect)
        {
            foreach (Imbue i in ImbuesOf(item))
                if (i.Effect == effect) return true;
            return false;
        }

        // The enchantment you can still change, or an empty one.
        internal static Imbue OpenOf(ItemDrop.ItemData item)
        {
            foreach (Imbue i in ImbuesOf(item))
                if (!i.Locked) return i;
            return new Imbue();
        }

        private static int LockedCount(ItemDrop.ItemData item)
        {
            int n = 0;
            foreach (Imbue i in ImbuesOf(item))
                if (i.Locked) n++;
            return n;
        }

        // Room for enchantments: one per star. The game calls an item without stars quality 1.
        internal static int SlotsOf(ItemDrop.ItemData item)
        {
            return item == null ? 0 : Mathf.Max(0, item.m_quality - 1) * SlotsPerStar.Value;
        }

        // Every result this item can get now, each with its share of the chance.
        internal static List<KeyValuePair<Effect, float>> Possible(ItemDrop.ItemData item)
        {
            var list = new List<KeyValuePair<Effect, float>>();
            Kind kind = KindOf(item);
            if (kind == Kind.None) return list;
            Imbue[] on = ImbuesOf(item);
            float total = 0f;
            foreach (Effect e in Effects)
            {
                if ((e.For & kind) == 0 || e.Chance.Value <= 0f) continue;
                if (e.NeedsDamage && item.m_shared.m_damages.GetTotalBlockableDamage() <= 0f) continue;
                if (e == FasterReload && item.m_shared.m_skillType != Skills.SkillType.Crossbows) continue;
                if (Blocked(on, e)) continue;
                list.Add(new KeyValuePair<Effect, float>(e, e.Chance.Value));
                total += e.Chance.Value;
            }
            for (int i = 0; i < list.Count; i++)
                list[i] = new KeyValuePair<Effect, float>(list[i].Key, list[i].Value / total);
            return list;
        }

        // No enchantment twice, and only one kind of protection against a damage type on a piece. So a full set can be
        // immune to one type and never to two.
        private static bool Blocked(Imbue[] on, Effect e)
        {
            foreach (Imbue i in on)
            {
                if (i.Effect == e && (i.Locked || AlwaysChange.Value)) return true;
                if (i.Locked && i.Effect.IsWard && e.IsWard) return true;
            }
            return false;
        }

        internal static Effect Roll(ItemDrop.ItemData item)
        {
            Effect result = null;
            float r = UnityEngine.Random.value;
            foreach (KeyValuePair<Effect, float> p in Possible(item))
            {
                result = p.Key;   // the last one stands if rounding leaves a sliver over
                r -= p.Value;
                if (r < 0f) break;
            }
            return result;
        }

        // Puts a new enchantment on in place of the one that isn't locked in.
        private static void SetOpen(ItemDrop.ItemData item, Effect effect)
        {
            var list = new List<Imbue>(ImbuesOf(item));
            list.RemoveAll(i => !i.Locked);
            list.Add(new Imbue { Effect = effect });
            Write(item, list);
        }

        // Locks in the open enchantment, for good.
        internal static void LockIn(ItemDrop.ItemData item)
        {
            var list = new List<Imbue>(ImbuesOf(item));
            for (int i = 0; i < list.Count; i++) list[i] = new Imbue { Effect = list[i].Effect, Locked = true };
            Write(item, list);
        }

        private static void Write(ItemDrop.ItemData item, List<Imbue> list)
        {
            // Unbreaking changes how much an item can take. A half worn item stays half worn.
            float worn = item.GetDurabilityPercentage();
            var parts = new List<string>();
            foreach (Imbue i in list) parts.Add((i.Locked ? "" : "~") + i.Effect.Id);
            item.m_customData[Key] = string.Join(",", parts.ToArray());
            if (item.m_shared.m_useDurability) item.m_durability = worn * item.GetMaxDurability();
        }

        // ---------------------------------------------------------------- the words

        internal static string ColouredName(Imbue imbue) { return Coloured(imbue.Effect, imbue.Effect.Name); }

        internal static string Coloured(Effect e, string text)
        {
            string hex = (e.Colour.Value ?? "").Trim().TrimStart('#');
            if (hex.Length != 6 && hex.Length != 8) hex = "C8C8C8";
            return "<color=#" + hex + ">" + text + "</color>";
        }

        // What an enchantment does on this kind of item, in a few words.
        internal static string Describe(Effect e, Kind kind)
        {
            string p = e.Power.Value.ToString("0.#");
            if (e == Sharpness || e == Power) return "+" + p + "% damage";
            if (e == FireAspect || e == Flame) return "+" + p + "% as fire damage";
            if (e == Poison) return "+" + p + "% as poison damage";
            if (e == Frost) return "+" + p + "% as frost damage";
            if (e == Lightning) return "+" + p + "% as lightning damage";
            if (e == Knockback || e == Punch) return "pushes " + p + "% harder";
            if (e == Looting) return "+" + p + "% loot from kills";
            if (e == Smite) return "+" + p + "% damage to the dead";
            if (e == Goliath) return "+" + p + "% damage to bigger creatures";
            if (e == FasterReload) return "reloads " + p + "% faster";
            if (e == Efficiency) return "+" + p + (kind == Kind.Pick ? "% damage to stone and ore" : "% damage to trees and wood");
            if (e == Fortune) return "+" + p + (kind == Kind.Pick ? "% stone and ore" : "% wood");
            if (e == Blocking) return "+" + p + "% block power";
            if (e == Protection) return "-" + p + "% damage taken";
            if (e.IsWard) return "-" + Mathf.Min(75, 25 * Mathf.RoundToInt(e.Power.Value)) + "% " + (e == ProjectileProtection ? "projectile" : e.Against.ToString().ToLowerInvariant()) + " damage" +
                (kind == Kind.Armour && SetMakesImmune.Value ? ", full set: immune" : "");
            if (e == LessStamina) return "-" + (kind == Kind.Pick ? PickStamina.Value.ToString("0.#") + "% stamina per swing" : p + "% stamina use");
            if (e == MoreHealth) return "+" + p + " health";
            if (e == Unbreaking) return "+" + p + "% durability";
            if (e == Torchlight) return "glows like a torch";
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
            int slots = SlotsOf(item);
            if (slots == 0) return item.m_shared.m_maxQuality > 1 ? "Needs a star first. Upgrade it at a crafting station."
                : "This can't get stars, so it can't be imbued.";
            if (LockedCount(item) >= slots) return item.m_quality < item.m_shared.m_maxQuality ? "Full. Another star makes room for more."
                : "Full. Everything is locked in.";
            if (Possible(item).Count == 0) return "No other enchantment can come up.";
            return null;
        }

        // Inventory.Changed tells the game the bag changed.
        private static readonly System.Reflection.MethodInfo InventoryChanged = AccessTools.Method(typeof(Inventory), "Changed");

        // Pays, rolls and puts the enchantment on the item. The new one isn't locked in yet.
        private static Effect DoImbue(Player player, ItemDrop.ItemData item, List<Cost> cost)
        {
            Inventory bag = player.GetInventory();
            Effect effect = Roll(item);
            if (!ReforgingStation.IsFree(player))
                foreach (Cost c in cost) Materials.Take(bag, c.Name, c.Amount);
            SetOpen(item, effect);
            InventoryChanged.Invoke(bag, new object[] { false, false });
            return effect;
        }
    }
}
