using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Runic Imbuing Table, part 6: Runic Essence, what the table is paid with.
    //
    // Essence only comes from trophies. The table's Trophies page turns the trophies in your bag into essence, and there is
    // one kind of essence for everything. A trophy from a harder land gives more of it, and newer gear costs more of it.
    //
    // Only trophies in the lists below can be used. Boss trophies, quest trophies and trophies the mod doesn't know are not
    // in them, so those can never be used up by accident.
    //
    // The item is a copy of the game's obsidian with our own name and picture. Items in bags and chests are saved by
    // the name TGF_RunicEssence: never change it, or everyone loses theirs.
    internal static partial class ImbuingTable
    {
        private const string EssencePrefab = "TGF_RunicEssence", EssenceName = "Runic Essence";

        // One line of the settings: the trophies of one land.
        private class Land { public string Name, Colour; public ConfigEntry<string> Trophies, Monstrum; }

        // What one trophy is worth.
        private class Worth { public Land Land; public int Each; }

        private static readonly List<Land> Lands = new List<Land>();
        private static readonly Dictionary<ReforgingStation.Age, ConfigEntry<int>> EssenceCosts =
            new Dictionary<ReforgingStation.Age, ConfigEntry<int>>();
        private static ConfigEntry<bool> _monstrum;
        private static ConfigEntry<int> _essenceStack;
        private static ConfigEntry<float> _essenceWeight;
        private static ItemDrop _essence;            // the item, once the game has made its item list
        private static bool _essenceFailed;

        private static void InitEssence(ConfigFile config)
        {
            _monstrum = config.Bind(Section + ".MonstrumTrophies", "Enabled", true,
                "Trophies from the mod Monstrum can be turned into Runic Essence too. Without Monstrum this does nothing.");

            // A common trophy gives the land's number, an uncommon one 1.5 times that and a rare one twice. The second list
            // has the trophies of the mod Monstrum (names from version 1.7.4). It is only a list of names, so nothing here
            // needs Monstrum. Its three bosses, Asmodeus, Svalt and Vrykolathas, are left out like the game's own.
            AddLand(config, "Meadows", "Meadows", "8FE36B", "TrophyDeer:1,TrophyBoar:1,TrophyNeck:1", "TrophyFox_TW:1");
            AddLand(config, "BlackForest", "Black Forest", "F0A040", "TrophyGreydwarf:2,TrophySkeleton:2,TrophyGreydwarfBrute:3," +
                "TrophyGreydwarfShaman:3,TrophyGhost:3,TrophyForestTroll:4,TrophySkeletonPoison:4,TrophyBjorn:4",
                "TrophyRazorback_TW:3,TrophyBlackBear_TW:4", ",TrophyBjorn:4");
            AddLand(config, "Swamp", "Swamp", "B5C95A", "TrophyDraugr:3,TrophyBlob:3,TrophyLeech:3,TrophyDraugrElite:5,TrophySurtling:5," +
                "TrophyWraith:5,TrophyAbomination:6", "TrophyRottingElk_TW:5,TrophyRotmaw_TW:5");
            AddLand(config, "Mountains", "Mountains", "78DBFF", "TrophyWolf:5,TrophyHatchling:5,TrophyUlv:8,TrophyFenring:8," +
                "TrophyCultist:10,TrophySGolem:10", "TrophyGrizzlyBear_TW:8,TrophyObsidianGolem_TW:10");
            AddLand(config, "Ocean", "Ocean", "5AA0E6", "TrophySerpent:16", "TrophyShark_TW:8");
            AddLand(config, "Plains", "Plains", "F2DC8C", "TrophyGoblin:8,TrophyDeathsquito:8,TrophyGoblinShaman:12,TrophyGrowth:12," +
                "TrophyGoblinBrute:16,TrophyLox:16", "TrophyProwler_TW:12");
            AddLand(config, "Mistlands", "Mistlands", "C79BFF", "TrophySeeker:12,TrophyTick:12,TrophyHare:12,TrophySeekerBrute:18,TrophyGjall:24", "");
            AddLand(config, "Ashlands", "Ashlands", "FF7050", "TrophyCharredMelee:16,TrophyCharredArcher:16,TrophyVolture:16," +
                "TrophyCharredMage:24,TrophyAsksvin:24,TrophyMorgen:32,TrophyFallenValkyrie:32", "");
            AddLand(config, "DeepNorth", "Deep North", "DCEBFF", "", "TrophyFrozenSoul_TW:36,TrophyBearDeepNorth_TW:48");

            // Three common trophies from the land the gear belongs to.
            AddEssenceCost(config, ReforgingStation.Age.Stone, 3);
            AddEssenceCost(config, ReforgingStation.Age.Bronze, 6);
            AddEssenceCost(config, ReforgingStation.Age.Iron, 9);
            AddEssenceCost(config, ReforgingStation.Age.Silver, 15);
            AddEssenceCost(config, ReforgingStation.Age.BlackMetal, 24);
            AddEssenceCost(config, ReforgingStation.Age.Mistlands, 36);
            AddEssenceCost(config, ReforgingStation.Age.Ashlands, 48);

            _essenceStack = config.Bind(Section + ".Essence", "StackSize", 500, new ConfigDescription(
                "How much Runic Essence fits in one slot. Restart the game after changing this.", new AcceptableValueRange<int>(1, 999)));
            _essenceWeight = config.Bind(Section + ".Essence", "Weight", 0.1f, new ConfigDescription(
                "What one Runic Essence weighs. Restart the game after changing this.", new AcceptableValueRange<float>(0f, 10f)));
        }

        private static void AddLand(ConfigFile config, string key, string name, string colour, string trophies, string monstrum, string added = null)
        {
            Lands.Add(new Land
            {
                Name = name, Colour = colour,
                Trophies = config.Bind(Section + ".Trophies", key, trophies,
                    "Trophies from the " + name + " that can be turned into Runic Essence, and how much one gives, as Trophy:amount " +
                    "pairs (prefab names). 0 = can't be used. A trophy that is in none of these lists can't be used, so bosses are safe."),
                Monstrum = config.Bind(Section + ".MonstrumTrophies", key, monstrum,
                    "The same for Monstrum's trophies from the " + name + ". A trophy that is also in [" + Section + ".Trophies] gives what it says there."),
            });
            // The config file remembers the list of the first test builds, without the trophies added to it since. Put them
            // in, but only when the list is still exactly the old one: a list you changed yourself stays yours.
            ConfigEntry<string> saved = Lands[Lands.Count - 1].Trophies;
            if (added != null && saved.Value == trophies.Replace(added, "")) saved.Value = trophies;
        }

        private static void AddEssenceCost(ConfigFile config, ReforgingStation.Age age, int amount)
        {
            EssenceCosts[age] = config.Bind(Section + ".EssenceCost", age.ToString(), amount, new ConfigDescription(
                "How much Runic Essence one imbue or reroll costs for " + ReforgingStation.AgeLabel(age).ToLowerInvariant() + " gear. 0 = free.",
                new AcceptableValueRange<int>(0, 9999)));
        }

        // ---------------------------------------------------------------- what a trophy is worth

        private static readonly Dictionary<string, Worth> Worths = new Dictionary<string, Worth>();
        private static string _worthsText;

        // The lists from the config, read again only when one of them changed.
        private static Worth WorthOf(string trophy)
        {
            string text = "";
            foreach (Land land in Lands) text += land.Trophies.Value + "|" + (_monstrum.Value ? land.Monstrum.Value : "") + "|";
            if (text != _worthsText)
            {
                _worthsText = text;
                Worths.Clear();
                // Monstrum first, so your own number in the main lists wins.
                if (_monstrum.Value)
                    foreach (Land land in Lands) ReadTrophies(land, land.Monstrum.Value);
                foreach (Land land in Lands) ReadTrophies(land, land.Trophies.Value);
            }
            Worth worth;
            return trophy != null && Worths.TryGetValue(trophy, out worth) ? worth : null;
        }

        private static void ReadTrophies(Land land, string list)
        {
            foreach (string part in (list ?? "").Split(','))
            {
                if (part.Trim().Length == 0) continue;
                string[] kv = part.Split(':');
                int each;
                if (kv.Length == 2 && int.TryParse(kv[1].Trim(), out each) && each >= 0 && each <= 9999)
                {
                    if (each > 0) Worths[kv[0].Trim()] = new Worth { Land = land, Each = each };
                    else Worths.Remove(kv[0].Trim());   // 0 = can't be used
                }
                else Plugin.Log.LogWarning("ImbuingTable: '" + part.Trim() + "' in the " + land.Name + " trophies is not a trophy and amount, left out.");
            }
        }

        private static bool IsTrophy(ItemDrop.ItemData item)
        {
            return item != null && item.m_shared != null && item.m_shared.m_itemType == ItemDrop.ItemData.ItemType.Trophy &&
                item.m_worldLevel >= Game.m_worldLevel && PrefabOf(item) != null;
        }

        private static string PrefabOf(ItemDrop.ItemData item) { return item.m_dropPrefab != null ? item.m_dropPrefab.name : null; }

        // The stacks of one kind of trophy in your bag, smallest first, so using them empties slots as soon as possible.
        private static List<ItemDrop.ItemData> StacksOf(Inventory bag, string trophy)
        {
            var list = new List<ItemDrop.ItemData>();
            foreach (ItemDrop.ItemData item in bag.GetAllItems())
                if (IsTrophy(item) && PrefabOf(item) == trophy) list.Add(item);
            list.Sort((a, b) => a.m_stack.CompareTo(b.m_stack));
            return list;
        }

        private static int CountOf(Inventory bag, string trophy)
        {
            int n = 0;
            foreach (ItemDrop.ItemData item in StacksOf(bag, trophy)) n += item.m_stack;
            return n;
        }

        // ---------------------------------------------------------------- turning trophies into essence

        // Why these trophies can't be turned into essence, or null when they can.
        private static string ExtractRefusal(Player player, string trophy, int count)
        {
            Worth worth = WorthOf(trophy);
            if (worth == null) return "This trophy is protected.";
            if (_essence == null) return "Runic Essence is missing, see the log.";
            Inventory bag = player.GetInventory();
            if (count < 1 || CountOf(bag, trophy) < count) return "You don't have that many.";
            // Slots that become empty because their whole stack is used count as room.
            int freed = 0, left = count;
            foreach (ItemDrop.ItemData stack in StacksOf(bag, trophy))
            {
                if (stack.m_stack > left) break;
                left -= stack.m_stack;
                freed++;
            }
            int room = worth.Each * count - freed * _essence.m_itemData.m_shared.m_maxStackSize;
            if (room > 0 && !bag.CanAddItem(NewEssence(), room)) return "Your inventory is full.";
            return null;
        }

        private static ItemDrop.ItemData NewEssence()
        {
            ItemDrop.ItemData item = _essence.m_itemData.Clone();
            item.m_worldLevel = (byte)Game.m_worldLevel;
            return item;
        }

        // Takes the trophies and gives the essence, both or neither. Everything is checked again here, because the bag may
        // have changed since you picked them. Returns how much essence you got.
        private static int Extract(Player player, string trophy, int count)
        {
            if (ExtractRefusal(player, trophy, count) != null) return 0;
            int amount = WorthOf(trophy).Each * count, left = count;
            Inventory bag = player.GetInventory();
            bool cheated = false;   // the game marks items from cheats; essence made from them stays marked
            foreach (ItemDrop.ItemData stack in StacksOf(bag, trophy))
            {
                int take = Mathf.Min(left, stack.m_stack);
                cheated |= stack.m_cheated;
                bag.RemoveItem(stack, take);
                left -= take;
                if (left == 0) break;
            }

            for (int rest = amount; rest > 0;)
            {
                ItemDrop.ItemData item = NewEssence();
                item.m_cheated = cheated;
                int part = item.m_stack = Mathf.Min(rest, item.m_shared.m_maxStackSize);
                rest -= part;
                // The room was checked, so this always fits. If another mod says no after all, the rest falls at your
                // feet instead of being lost (AddItem leaves in m_stack what didn't fit).
                if (!bag.AddItem(item))
                    ItemDrop.DropItem(item, item.m_stack, player.transform.position + Vector3.up, Quaternion.identity);
            }
            return amount;
        }

        // ---------------------------------------------------------------- the item

        private static void MakeEssence(List<GameObject> items)
        {
            if (_essence != null || _essenceFailed) return;
            GameObject from = items.Find(g => g != null && g.name == "Obsidian") ?? items.Find(g => g != null && g.name == "Stone");
            if (from == null) return;
            // Under a switched-off parent, so the copy doesn't start living in the world.
            var holder = new GameObject("TheGodsForgotten_RunicEssence");
            holder.SetActive(false);
            UnityEngine.Object.DontDestroyOnLoad(holder);
            try
            {
                GameObject go = UnityEngine.Object.Instantiate(from, holder.transform, false);
                go.name = EssencePrefab;
                ItemDrop drop = go.GetComponent<ItemDrop>();
                drop.m_itemData.m_dropPrefab = go;
                ItemDrop.ItemData.SharedData shared = drop.m_itemData.m_shared;
                shared.m_name = EssenceName;
                shared.m_description = "Power drawn from trophies. The Runic Imbuing Table binds it to your gear.";
                shared.m_itemType = ItemDrop.ItemData.ItemType.Material;
                shared.m_maxStackSize = _essenceStack.Value;
                shared.m_maxQuality = 1;
                shared.m_weight = _essenceWeight.Value;
                shared.m_value = 0;
                shared.m_teleportable = true;
                Sprite icon = Util.LoadSprite("Imbue_essence.png");
                if (icon != null) shared.m_icons = new[] { icon };
                _essence = drop;
            }
            catch (Exception ex)
            {
                _essenceFailed = true;
                UnityEngine.Object.DestroyImmediate(holder);
                Plugin.Log.LogError("ImbuingTable: making Runic Essence failed.\n" + ex);
            }
        }

        // Always in the game, also when the table is switched off, because the game deletes items it doesn't know from bags
        // and chests.
        [HarmonyPatch]
        private static class EssencePatches
        {
            // Before the game indexes its items by name, so ours is indexed with them.
            [HarmonyPatch(typeof(ObjectDB), "Awake")]
            [HarmonyPrefix]
            private static void ItemsStart(ObjectDB __instance) { AddTo(__instance.m_items); }

            // The main menu copies its item list from another one.
            [HarmonyPatch(typeof(ObjectDB), nameof(ObjectDB.CopyOtherDB))]
            [HarmonyPrefix]
            private static void ItemsCopied(ObjectDB other) { if (other != null) AddTo(other.m_items); }

            [HarmonyPatch(typeof(ZNetScene), "Awake")]
            [HarmonyPrefix]
            private static void SceneStart(ZNetScene __instance) { AddTo(__instance.m_prefabs); }

            private static void AddTo(List<GameObject> list)
            {
                if (list == null || list.Count == 0) return;   // an empty list belongs to a menu that is still loading
                MakeEssence(list);
                if (_essence != null && !list.Contains(_essence.gameObject)) list.Add(_essence.gameObject);
            }
        }
    }
}
