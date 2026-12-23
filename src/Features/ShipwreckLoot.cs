using System;
using System.Collections.Generic;
using System.Text;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: better loot in shipwreck chests.
    //
    // Shipwrecks are rare, but the game's shipwreck chest only holds 1 to 4 picks of coins, amber pearls and rubies.
    // With this feature every wreck gives a pile of coins plus a few treasures, and the treasure list grows as the
    // world's bosses are beaten, so a wreck found late in the game is still worth the trip.
    //
    // How the game does it: a chest is a Container. The first time a chest is loaded (Container.Awake), the player
    // or server that owns it calls the private Container.AddDefaultItems once, which fills the chest from its loot
    // list (Container.m_defaultItems, a DropTable), and then marks the chest as filled in its save data.
    //
    // What we do:
    //  - Container.AddDefaultItems (prefix): for a shipwreck chest (its name contains one of ChestNames), fill it
    //    from our lists instead and skip the game's list. Chests that were already filled keep what they had, so
    //    only wrecks you haven't opened yet get the new loot (your current world benefits too).
    //  - The rolls use the game's own DropTable, so the world's loot settings (world modifiers) still scale the
    //    amounts, exactly as for the game's own chests.
    //  - Container.Awake (prefix): makes a shipwreck chest big enough for everything it can hold. It runs on every
    //    load, before the chest's inventory is made, so the loot also fits when the chest is loaded again later.
    //  - Bosses beaten are the world's global keys (defeated_gdking for The Elder, defeated_dragon for Moder,
    //    defeated_goblinking for Yagluth). They are shared by everyone on a server.
    [Feature(350)]
    internal static class ShipwreckLoot
    {
        private const string Section = "ShipwreckLoot";

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<string> ChestNames;
        internal static ConfigEntry<int> CoinsMin;
        internal static ConfigEntry<int> CoinsMax;
        internal static ConfigEntry<int> PicksMin;
        internal static ConfigEntry<int> PicksMax;
        internal static ConfigEntry<string> StartItems;
        internal static ConfigEntry<string> ElderItems;
        internal static ConfigEntry<string> ModerItems;
        internal static ConfigEntry<string> YagluthItems;

        // One loot tier: the boss that unlocks it (empty = from the start) and its item list.
        private struct Tier
        {
            public string BossKey;
            public ConfigEntry<string> Items;
        }

        private static Tier[] s_tiers;
        private static string[] s_chestNames;
        private static readonly HashSet<string> s_warned = new HashSet<string>();
        private static bool s_loggedChest;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Shipwreck chests hold a pile of coins plus a few treasures, and the treasure list grows as bosses are " +
                "beaten. Only chests that haven't been opened yet get the new loot. Only the world's host needs this.");
            ChestNames = config.Bind(Section, "ChestNames", "shipwreck",
                "Which chests count as shipwreck chests: parts of chest names, separated by commas (any case). " +
                "The game's shipwreck chest is shipwreck_karve_chest.");
            CoinsMin = config.Bind(Section, "CoinsMin", 150, new ConfigDescription(
                "Fewest coins in every shipwreck chest (the game's own: 50 to 100, and not always). 0 = no coins.",
                new AcceptableValueRange<int>(0, 999)));
            CoinsMax = config.Bind(Section, "CoinsMax", 300, new ConfigDescription(
                "Most coins in a shipwreck chest.", new AcceptableValueRange<int>(0, 999)));
            PicksMin = config.Bind(Section, "PicksMin", 3, new ConfigDescription(
                "Fewest treasures picked from the unlocked lists, besides the coins. Each item is picked at most once.",
                new AcceptableValueRange<int>(0, 20)));
            PicksMax = config.Bind(Section, "PicksMax", 5, new ConfigDescription(
                "Most treasures picked from the unlocked lists, besides the coins.", new AcceptableValueRange<int>(0, 20)));

            const string format = " Written as Prefab:min-max:weight, separated by commas. A higher weight is picked more " +
                                  "often (weight 1 if left out). Item names are the game's prefab names, as used by the " +
                                  "spawn console command; items from other mods work too.";
            StartItems = config.Bind(Section, "StartItems",
                "AmberPearl:3-8:1, Amber:2-5:1, Ruby:1-3:1, SilverNecklace:1-1:0.6, BronzeNails:10-20:1",
                "Treasures that can be in a shipwreck chest from the start." + format);
            ElderItems = config.Bind(Section, "ElderItems",
                "IronNails:10-20:1, Chain:1-2:0.8, Iron:2-4:0.8",
                "Treasures added to the list once The Elder is beaten (global key defeated_gdking)." + format);
            ModerItems = config.Bind(Section, "ModerItems",
                "Silver:3-6:1, SerpentScale:2-4:1, Chitin:3-6:0.8, TrophySerpent:1-1:0.15",
                "Treasures added to the list once Moder is beaten (global key defeated_dragon). The serpent trophy is rare." + format);
            YagluthItems = config.Bind(Section, "YagluthItems",
                "BlackMetal:3-6:1, LinenThread:3-6:1",
                "Treasures added to the list once Yagluth is beaten (global key defeated_goblinking)." + format);

            s_tiers = new[]
            {
                new Tier { BossKey = "", Items = StartItems },
                new Tier { BossKey = "defeated_gdking", Items = ElderItems },
                new Tier { BossKey = "defeated_dragon", Items = ModerItems },
                new Tier { BossKey = "defeated_goblinking", Items = YagluthItems },
            };
            ParseNames();
            ChestNames.SettingChanged += (s, e) => ParseNames();

            Plugin.Harmony.PatchAll(typeof(Patches));
        }

        private static void ParseNames()
        {
            var list = new List<string>();
            foreach (string part in (ChestNames.Value ?? "").Split(','))
            {
                string p = part.Trim().ToLowerInvariant();
                if (p.Length > 0) list.Add(p);
            }
            s_chestNames = list.ToArray();
        }

        private static bool IsShipwreckChest(Container c)
        {
            if (!Enabled.Value || c == null || s_chestNames == null) return false;
            GameObject go = c.m_rootObjectOverride != null ? c.m_rootObjectOverride.gameObject : c.gameObject;
            string name = go.name.ToLowerInvariant();
            foreach (string n in s_chestNames)
                if (name.Contains(n)) return true;
            return false;
        }

        // ---------- making the loot lists ----------

        // Reads one config line ("Prefab:min-max:weight, ...") into the game's drop entries. Names the game doesn't
        // know are skipped, with one warning in the log per name.
        private static void AddEntries(string line, List<DropTable.DropData> into)
        {
            if (string.IsNullOrEmpty(line)) return;
            foreach (string raw in line.Split(','))
            {
                string entry = raw.Trim();
                if (entry.Length == 0) continue;
                string[] parts = entry.Split(':');
                string prefab = parts[0].Trim();
                int min = 1, max = 1;
                float weight = 1f;
                if (parts.Length > 1)
                {
                    string[] range = parts[1].Split('-');
                    int.TryParse(range[0].Trim(), out min);
                    max = min;
                    if (range.Length > 1) int.TryParse(range[1].Trim(), out max);
                }
                if (parts.Length > 2)
                    float.TryParse(parts[2].Trim(), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out weight);

                GameObject item = ObjectDB.instance != null ? ObjectDB.instance.GetItemPrefab(prefab) : null;
                if (item == null || item.GetComponent<ItemDrop>() == null)
                {
                    if (s_warned.Add(prefab)) Plugin.Log.LogWarning("ShipwreckLoot: no item called \"" + prefab + "\", skipped.");
                    continue;
                }
                if (weight <= 0f) continue;
                min = Mathf.Max(1, min);
                into.Add(new DropTable.DropData
                {
                    m_item = item,
                    m_stackMin = min,
                    m_stackMax = Mathf.Max(min, max),
                    m_weight = weight,
                });
            }
        }

        // Everything a new shipwreck chest gets: the coins, then the treasures picked from the unlocked tiers.
        private static List<ItemDrop.ItemData> RollLoot(out string tiersUsed)
        {
            var result = new List<ItemDrop.ItemData>();

            int coinsMax = Mathf.Max(CoinsMin.Value, CoinsMax.Value);
            if (coinsMax > 0)
            {
                var coins = new DropTable { m_dropMin = 1, m_dropMax = 1 };
                AddEntries("Coins:" + Mathf.Max(1, CoinsMin.Value) + "-" + coinsMax, coins.m_drops);
                result.AddRange(coins.GetDropListItems());
            }

            var picks = new DropTable
            {
                m_dropMin = Mathf.Min(PicksMin.Value, PicksMax.Value),
                m_dropMax = Mathf.Max(PicksMin.Value, PicksMax.Value),
                m_oneOfEach = true,
            };
            var used = new StringBuilder();
            foreach (Tier t in s_tiers)
            {
                if (t.BossKey.Length > 0 && (ZoneSystem.instance == null || !ZoneSystem.instance.GetGlobalKey(t.BossKey))) continue;
                AddEntries(t.Items.Value, picks.m_drops);
                used.Append(used.Length > 0 ? ", " : "").Append(t.Items.Definition.Key);
            }
            // With one of each, never ask for more picks than there are items.
            picks.m_dropMax = Mathf.Min(picks.m_dropMax, picks.m_drops.Count);
            picks.m_dropMin = Mathf.Min(picks.m_dropMin, picks.m_dropMax);
            if (picks.m_dropMax > 0) result.AddRange(picks.GetDropListItems());

            tiersUsed = used.ToString();
            return result;
        }

        // The most stacks a chest can get: the coins plus the most picks.
        private static int MostStacks()
        {
            return (Mathf.Max(CoinsMin.Value, CoinsMax.Value) > 0 ? 1 : 0) + Mathf.Max(PicksMin.Value, PicksMax.Value);
        }

        private static class Patches
        {
            // Make room before the chest's inventory is made from m_width x m_height.
            [HarmonyPrefix]
            [HarmonyPatch(typeof(Container), "Awake")]
            private static void Awake(Container __instance)
            {
                try
                {
                    if (!IsShipwreckChest(__instance)) return;
                    int need = MostStacks();
                    if (__instance.m_width * __instance.m_height >= need) return;
                    int width = Mathf.Max(__instance.m_width, 4);
                    __instance.m_width = width;
                    __instance.m_height = Mathf.Max(__instance.m_height, (need + width - 1) / width);
                }
                catch (Exception ex) { Plugin.Log.LogError("ShipwreckLoot: " + ex); }
            }

            // Fill a new shipwreck chest from our lists instead of the game's. Returning false skips the game's own.
            [HarmonyPrefix]
            [HarmonyPatch(typeof(Container), "AddDefaultItems")]
            private static bool AddDefaultItems(Container __instance)
            {
                try
                {
                    if (!IsShipwreckChest(__instance)) return true;
                    string tiers;
                    List<ItemDrop.ItemData> loot = RollLoot(out tiers);

                    // Same as the game (CheatUtils.IsCheated, which mods can't call): items from a chest made with cheats on
                    // are marked as cheated.
                    ZNetView view = __instance.m_rootObjectOverride != null
                        ? __instance.m_rootObjectOverride.GetComponent<ZNetView>()
                        : __instance.GetComponent<ZNetView>();
                    bool cheated = view != null && view.GetZDO() != null && view.GetZDO().GetInt(ZDOVars.s_cheated) == 2 &&
                                   !PlayerProfile.s_bypassCheatChecks;

                    Inventory inv = __instance.GetInventory();
                    var sb = new StringBuilder();
                    foreach (ItemDrop.ItemData item in loot)
                    {
                        if (cheated) item.m_cheated = true;
                        if (!inv.AddItem(item)) Plugin.Log.LogWarning("ShipwreckLoot: chest full, " + item.m_shared.m_name + " left out.");
                        sb.Append(sb.Length > 0 ? ", " : "").Append(item.m_dropPrefab != null ? item.m_dropPrefab.name : item.m_shared.m_name)
                          .Append(" x").Append(item.m_stack);
                    }
                    if (!s_loggedChest) { s_loggedChest = true; Plugin.Log.LogInfo("ShipwreckLoot: first shipwreck chest is \"" + __instance.name + "\"."); }
                    Plugin.Log.LogInfo("ShipwreckLoot: filled a shipwreck chest (" + tiers + "): " + sb);
                    return false;
                }
                catch (Exception ex)
                {
                    // Something went wrong: let the game fill the chest the usual way, so it is never left empty.
                    Plugin.Log.LogError("ShipwreckLoot: " + ex);
                    return true;
                }
            }
        }
    }
}
