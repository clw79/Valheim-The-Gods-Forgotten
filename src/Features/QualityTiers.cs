using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: quality tiers on gear (idea from the Minecraft mod "Quality Tools" and Terraria).
    //
    // Every weapon, bow, shield and armour piece you craft comes out with a random tier, from Cursed to
    // God-forged. The tier makes the item a little worse or better than normal: damage (on an axe or pickaxe
    // that also means faster chopping and mining), armour, block, parry, durability, stamina per attack and
    // weight. Gear you already own, or find as loot, has no tier and works exactly like the game's (Common).
    //
    // How it's stored: every item in Valheim has a small text store, ItemDrop.ItemData.m_customData, that the
    // game saves with the item (in your character, in chests, and on the ground) and sends to other players.
    // We put the tier's id there under the key "TGF.Tier", so the tier stays with that item forever.
    //
    // How it's rolled (this file): InventoryGui.DoCrafting makes the item through Inventory.AddItem. While
    // DoCrafting runs we remember that a craft is happening, and when AddItem hands back the new item we give
    // it a tier. Upgrading (adding a star) makes a brand new item in the game, so we copy the old item's tier
    // onto it: upgrading never re-rolls. The stat changes are in QualityTiers.Stats.cs, the names and tooltip
    // lines in QualityTiers.Tooltip.cs. The Reforging Station (ReforgingStation.cs) re-rolls tiers.
    [Feature(350)]
    internal static partial class QualityTiers
    {
        private const string Section = "QualityTiers";
        internal const string Key = "TGF.Tier";

        // One tier: its fixed id (saved on items, never changes) and its config options.
        internal class Tier
        {
            public string Id;
            public ConfigEntry<string> Name;
            public ConfigEntry<float> Chance;      // weight for the random roll
            public ConfigEntry<float> Power;       // % damage, armour, block power and parry bonus
            public ConfigEntry<float> Durability;  // % max durability
            public ConfigEntry<float> Stamina;     // % stamina per attack (and bow draw)
            public ConfigEntry<float> Weight;      // % weight
            public ConfigEntry<string> Colour;     // tier name colour, hex like FF8A3D
            public string ParsedFrom;              // the Colour text that Parsed was made from
            public Color Parsed;

            public float PowerMul { get { return 1f + Power.Value / 100f; } }
            public float DurabilityMul { get { return Mathf.Max(0.05f, 1f + Durability.Value / 100f); } }
            public float StaminaMul { get { return Mathf.Max(0f, 1f + Stamina.Value / 100f); } }
            public float WeightMul { get { return Mathf.Max(0f, 1f + Weight.Value / 100f); } }
        }

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<bool> Weapons;
        internal static ConfigEntry<bool> Bows;
        internal static ConfigEntry<bool> Shields;
        internal static ConfigEntry<bool> Armour;
        internal static ConfigEntry<bool> CraftMessage;
        internal static ConfigEntry<bool> ShowCommon;

        internal static readonly List<Tier> Tiers = new List<Tier>();
        private static readonly Dictionary<string, Tier> ById = new Dictionary<string, Tier>();

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Crafted weapons, bows, shields and armour get a random quality tier, from Cursed to God-forged, that makes " +
                "them a little worse or better. Gear you already own or find as loot stays Common.");
            Weapons = config.Bind(Section, "Weapons", true, "Melee weapons, axes, pickaxes and spears get tiers.");
            Bows = config.Bind(Section, "Bows", true, "Bows and crossbows get tiers.");
            Shields = config.Bind(Section, "Shields", true, "Shields get tiers.");
            Armour = config.Bind(Section, "Armour", true, "Helmets, chest pieces, leg pieces and capes get tiers.");
            CraftMessage = config.Bind(Section, "CraftMessage", true,
                "Show a message in the middle of the screen with the tier you rolled when you craft something.");
            ShowCommon = config.Bind(Section, "ShowCommon", true,
                "Show the word Common on crafted items that rolled Common. Gear with no tier never shows it.");

            InitUpgrade(config);

            //      id            name           chance  power  durab. stamina weight colour
            AddTier(config, "Cursed",      "Cursed",      10f, -15f, -25f,  15f,  10f, "B23A3A");
            AddTier(config, "Forsaken",    "Forsaken",    15f,  -7f, -10f,   7f,   5f, "9A8A7A");
            AddTier(config, "Common",      "Common",      35f,   0f,   0f,   0f,   0f, "C8C8C8");
            AddTier(config, "Blessed",     "Blessed",     20f,   5f,  10f,  -5f,  -3f, "8FE38F");
            AddTier(config, "Hallowed",    "Hallowed",    12f,  10f,  20f, -10f,  -6f, "78DBFF");
            AddTier(config, "GodTouched",  "God-touched",  6f,  15f,  30f, -15f, -10f, "C08CFF");
            AddTier(config, "GodForged",   "God-forged",   2f,  20f,  40f, -20f, -15f, "FF8A3D");

            if (!Enabled.Value) return;
            Plugin.Harmony.PatchAll(typeof(CraftPatches));
            Plugin.Harmony.PatchAll(typeof(StatPatches));
            Plugin.Harmony.PatchAll(typeof(TooltipPatches));
            Plugin.Harmony.PatchAll(typeof(UpgradePatches));
        }

        private static void AddTier(ConfigFile config, string id, string name, float chance, float power,
            float durability, float stamina, float weight, string colour)
        {
            string s = Section + "." + id;
            var t = new Tier
            {
                Id = id,
                Name = config.Bind(s, "Name", name, "The tier's name, shown in front of the item's name."),
                Chance = config.Bind(s, "Chance", chance, new ConfigDescription(
                    "How likely this tier is when you craft. The chances of all tiers are added up, so with the defaults " +
                    "(they add up to 100) this is a %. 0 = never.", new AcceptableValueRange<float>(0f, 1000f))),
                Power = config.Bind(s, "Power", power, new ConfigDescription(
                    "% more (or less, when negative) damage, armour, block power and parry bonus. On axes and pickaxes " +
                    "damage is also how fast you chop and mine.", new AcceptableValueRange<float>(-90f, 500f))),
                Durability = config.Bind(s, "Durability", durability, new ConfigDescription(
                    "% more (or less) max durability.", new AcceptableValueRange<float>(-90f, 500f))),
                Stamina = config.Bind(s, "Stamina", stamina, new ConfigDescription(
                    "% more (or less) stamina used per attack and while drawing a bow.", new AcceptableValueRange<float>(-100f, 500f))),
                Weight = config.Bind(s, "Weight", weight, new ConfigDescription(
                    "% more (or less) weight.", new AcceptableValueRange<float>(-100f, 500f))),
                Colour = config.Bind(s, "Colour", colour, "Colour of the tier's name and slot edge, as hex (RRGGBB)."),
            };
            Tiers.Add(t);
            ById[id] = t;
        }

        // ---------------------------------------------------------------- tiers on items

        // Can this kind of item have a tier? (Weapons, bows, shields, armour; never torches, tools, food...)
        internal static bool CanHaveTier(ItemDrop.ItemData item)
        {
            if (item == null || item.m_shared == null || item.m_shared.m_maxStackSize > 1) return false;
            switch (item.m_shared.m_itemType)
            {
                case ItemDrop.ItemData.ItemType.OneHandedWeapon:
                case ItemDrop.ItemData.ItemType.TwoHandedWeapon:
                case ItemDrop.ItemData.ItemType.TwoHandedWeaponLeft:
                    return Weapons.Value;
                case ItemDrop.ItemData.ItemType.Bow:
                    return Bows.Value;
                case ItemDrop.ItemData.ItemType.Shield:
                    return Shields.Value;
                case ItemDrop.ItemData.ItemType.Helmet:
                case ItemDrop.ItemData.ItemType.Chest:
                case ItemDrop.ItemData.ItemType.Legs:
                case ItemDrop.ItemData.ItemType.Shoulder:
                    return Armour.Value;
                default:
                    return false;
            }
        }

        // The item's tier, or null if it has none (old gear, loot, creature weapons, the crafting menu's preview).
        // This runs every time the game asks an item for its damage, armour and so on, so it's kept tiny:
        // one dictionary look-up on the item and one on our own list.
        internal static Tier TierOf(ItemDrop.ItemData item)
        {
            if (item == null || item.m_customData == null || item.m_customData.Count == 0) return null;
            string id;
            if (!item.m_customData.TryGetValue(Key, out id)) return null;
            Tier t;
            return ById.TryGetValue(id, out t) ? t : null;
        }

        internal static void SetTier(ItemDrop.ItemData item, Tier tier)
        {
            if (item == null || tier == null) return;
            item.m_customData[Key] = tier.Id;
        }

        internal static Tier Common { get { return ById["Common"]; } }

        // The weights of all tiers added up, leaving one out if asked.
        internal static float TotalChance(Tier except)
        {
            float total = 0f;
            foreach (Tier t in Tiers) if (t != except) total += Mathf.Max(0f, t.Chance.Value);
            return total;
        }

        // Pick a random tier, weighted by each tier's Chance. except (may be null) is a tier that can't come up.
        internal static Tier Roll(Tier except = null)
        {
            float total = TotalChance(except);
            if (total <= 0f) return except ?? Common;
            float r = UnityEngine.Random.value * total;
            Tier last = null;
            foreach (Tier t in Tiers)
            {
                float chance = Mathf.Max(0f, t.Chance.Value);
                if (t == except || chance <= 0f) continue;
                last = t;
                r -= chance;
                if (r < 0f) return t;
            }
            return last;
        }

        // The tier's name in its colour, for tooltips and messages.
        internal static string ColouredName(Tier t)
        {
            string hex = (t.Colour.Value ?? "").Trim().TrimStart('#');
            if (hex.Length != 6 && hex.Length != 8) hex = "C8C8C8";
            return "<color=#" + hex + ">" + t.Name.Value + "</color>";
        }

        // For the coloured slot edge ([SlotMarks]): the item's tier colour. False when the slot should stay plain
        // (no tier, or Common).
        internal static bool EdgeColour(ItemDrop.ItemData item, out Color colour)
        {
            colour = Color.clear;
            if (!Enabled.Value) return false;
            Tier t = TierOf(item);
            if (t == null || t.Id == "Common") return false;
            colour = ColourOf(t);
            return true;
        }

        internal static Color ColourOf(Tier t)
        {
            // Turn the config's text into a colour only when the text changes: slots ask every frame.
            if (!ReferenceEquals(t.ParsedFrom, t.Colour.Value))
            {
                t.ParsedFrom = t.Colour.Value;
                if (!ColorUtility.TryParseHtmlString("#" + (t.ParsedFrom ?? "").Trim().TrimStart('#'), out t.Parsed))
                    t.Parsed = new Color(0.78f, 0.78f, 0.78f, 1f);
            }
            return t.Parsed;
        }

        // ---------------------------------------------------------------- rolling when you craft

        [HarmonyPatch]
        private static class CraftPatches
        {
            private static readonly AccessTools.FieldRef<InventoryGui, ItemDrop.ItemData> UpgradeItem =
                AccessTools.FieldRefAccess<InventoryGui, ItemDrop.ItemData>("m_craftUpgradeItem");

            // Set while InventoryGui.DoCrafting runs. _carry is the tier of the item being upgraded (or null).
            private static bool _crafting;
            private static Tier _carry;
            private static bool _upgrading;

            [HarmonyPatch(typeof(InventoryGui), "DoCrafting")]
            [HarmonyPrefix]
            private static void Start(InventoryGui __instance)
            {
                _crafting = true;
                ItemDrop.ItemData old = UpgradeItem(__instance);
                _upgrading = old != null;
                _carry = TierOf(old);
            }

            [HarmonyPatch(typeof(InventoryGui), "DoCrafting")]
            [HarmonyFinalizer]
            private static void End()
            {
                _crafting = false;
                _upgrading = false;
                _carry = null;
            }

            // The game makes the crafted items here. When you craft several weapons at once it makes several separate
            // items but hands back only the last one, so we remember what was in the bag before and give every new
            // item its own roll.
            [HarmonyPatch(typeof(Inventory), nameof(Inventory.AddItem),
                new[] { typeof(string), typeof(int), typeof(int), typeof(int), typeof(long), typeof(string),
                        typeof(Vector2i), typeof(bool), typeof(bool), typeof(bool) })]
            [HarmonyPrefix]
            private static void Before(Inventory __instance, int stack, out HashSet<ItemDrop.ItemData> __state)
            {
                __state = _crafting && !_upgrading && stack > 1 && Enabled.Value
                    ? new HashSet<ItemDrop.ItemData>(__instance.GetAllItems()) : null;
            }

            [HarmonyPatch(typeof(Inventory), nameof(Inventory.AddItem),
                new[] { typeof(string), typeof(int), typeof(int), typeof(int), typeof(long), typeof(string),
                        typeof(Vector2i), typeof(bool), typeof(bool), typeof(bool) })]
            [HarmonyPostfix]
            private static void GiveTier(Inventory __instance, ItemDrop.ItemData __result, HashSet<ItemDrop.ItemData> __state)
            {
                if (!_crafting || __result == null || !Enabled.Value || !CanHaveTier(__result)) return;

                var rolled = new List<Tier>();
                if (__state == null) Give(__result, rolled);
                else
                    foreach (ItemDrop.ItemData item in __instance.GetAllItems())
                        if (!__state.Contains(item) && CanHaveTier(item)) Give(item, rolled);

                if (rolled.Count > 0 && !_upgrading && CraftMessage.Value && Player.m_localPlayer != null)
                    Player.m_localPlayer.Message(MessageHud.MessageType.Center,
                        Rolled(rolled) + " " + Localization.instance.Localize(__result.m_shared.m_name));
            }

            // Give one item its tier, then fill its durability to the new maximum (the game filled it before the
            // tier existed).
            private static void Give(ItemDrop.ItemData item, List<Tier> rolled)
            {
                if (TierOf(item) != null) return;
                // An upgrade keeps the old tier. Old gear with no tier stays without one (Common).
                if (_upgrading && _carry == null) return;
                Tier tier = _upgrading ? _carry : Roll();
                SetTier(item, tier);
                item.m_durability = item.GetMaxDurability();
                rolled.Add(tier);
            }

            // "Blessed", or for several "2 Common, 1 Blessed", best last.
            private static string Rolled(List<Tier> rolled)
            {
                if (rolled.Count == 1) return ColouredName(rolled[0]);
                var parts = new List<string>();
                foreach (Tier t in Tiers)
                {
                    int n = rolled.FindAll(r => r == t).Count;
                    if (n > 0) parts.Add(n + " " + ColouredName(t));
                }
                return string.Join(", ", parts.ToArray());
            }
        }
    }
}
