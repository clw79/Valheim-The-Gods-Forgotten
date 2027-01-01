using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using ItemData = ItemDrop.ItemData;

namespace TheGodsForgotten
{
    // Part of GroundCleaner: which items are special.
    //
    // Two groups:
    //  - Protected (IsProtected): nothing removes these, not even the game after its hour. Boss loot, quest items, the
    //    list in KeepItems, upgraded gear and gear with a quality tier, and anything with something saved on it, such as
    //    a backpack with things inside.
    //  - Kept (IsKept): we leave these alone, but the game's own rule still counts. Plain gear, eggs, fish, and food lying
    //    near an animal that eats it.
    internal static partial class GroundCleaner
    {
        internal static ConfigEntry<bool> KeepBossDrops, KeepUpgraded, KeepGear;
        internal static ConfigEntry<string> KeepItems;
        internal static ConfigEntry<float> AnimalFoodRange;

        private static readonly int BossKey = "TGF_BossLoot".GetStableHashCode();
        private static readonly HashSet<string> keepNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static void BindSpecial(ConfigFile config)
        {
            KeepBossDrops = config.Bind(Section, "KeepBossDrops", true,
                "Never clear what a boss dropped, or items that only bosses drop.");
            KeepUpgraded = config.Bind(Section, "KeepUpgraded", true,
                "Never clear upgraded gear (level 2 or higher) or gear with a quality tier.");
            KeepGear = config.Bind(Section, "KeepGear", true,
                "Leave all weapons, armour, shields, tools, belts and trinkets lying there, also plain ones. Arrows and bolts are not gear.");
            KeepItems = config.Bind(Section, "KeepItems",
                "DragonEgg,AncientSeed,WitheredBone,GoblinTotem,DvergrKey,DvergrKeyFragment,Bell,BellFragment",
                "Other items that are never cleared, by spawn name, with commas between them. The default ones are for calling bosses.");
            AnimalFoodRange = config.Bind(Section, "AnimalFoodRange", 20f,
                new ConfigDescription("Food stays while an animal that eats it and can be tamed is this close, in metres. 0 = off.",
                    new AcceptableValueRange<float>(0f, 64f)));
            KeepItems.SettingChanged += (s, e) => ReadKeepItems();
            ReadKeepItems();
        }

        private static void ReadKeepItems()
        {
            keepNames.Clear();
            foreach (string name in KeepItems.Value.Split(','))
                if (name.Trim().Length > 0) keepNames.Add(name.Trim());
        }

        private static bool IsProtected(ItemDrop drop)
        {
            ItemData item = drop.m_itemData;
            if (item.m_shared.m_questItem) return true;
            string name = item.m_dropPrefab != null ? item.m_dropPrefab.name : "";
            if (keepNames.Contains(name)) return true;
            if (KeepBossDrops.Value && (IsBossLoot(viewRef(drop)) || BossOnly().Contains(name))) return true;
            if (KeepUpgraded.Value && item.m_quality > 1 && item.IsEquipable()) return true;
            // Features and other mods save things on an item here: what is in a backpack, for example. We can't tell what
            // it is worth, so it stays. A quality tier is the one we know, and it has its own switch.
            if (item.m_customData != null)
                foreach (string key in item.m_customData.Keys)
                    if (key != QualityTiers.Key || KeepUpgraded.Value) return true;
            return false;
        }

        private static bool IsKept(ItemDrop drop)
        {
            ItemData item = drop.m_itemData;
            if (KeepGear.Value && item.IsEquipable() && item.m_shared.m_itemType != ItemData.ItemType.Ammo) return true;
            // Living fish are items to the game too, and eggs lie there to hatch.
            if (drop.GetComponent<Fish>() != null || drop.GetComponent<EggGrow>() != null) return true;
            return FeedsAnimal(drop);
        }

        // Is this food for an animal close by? That goes for tame animals and for ones you are still taming.
        private static bool FeedsAnimal(ItemDrop drop)
        {
            float range = AnimalFoodRange.Value;
            if (range <= 0f) return false;
            string name = drop.m_itemData.m_shared.m_name;
            Vector3 here = drop.transform.position;
            foreach (BaseAI ai in BaseAI.BaseAIInstances)
            {
                var animal = ai as MonsterAI;
                if (animal == null || animal.m_consumeItems == null || animal.m_consumeItems.Count == 0) continue;
                if (Vector3.Distance(animal.transform.position, here) > range || animal.GetComponent<Tameable>() == null) continue;
                foreach (ItemDrop food in animal.m_consumeItems)
                    if (food != null && food.m_itemData.m_shared.m_name == name) return true;
            }
            return false;
        }

        // ---------------------------------------------------------------- boss loot

        private static bool IsBossLoot(ZNetView view)
        {
            return KeepBossDrops.Value && view != null && view.IsValid() && view.GetZDO().GetBool(BossKey);
        }

        private static readonly List<ItemDrop> bossLoot = new List<ItemDrop>();   // the marked items loaded right now

        private static bool BossLootNearby(ItemDrop drop)
        {
            if (!KeepBossDrops.Value || bossLoot.Count == 0) return false;
            bossLoot.RemoveAll(b => b == null);
            foreach (ItemDrop b in bossLoot)
                if (b != drop && b.m_itemData.m_shared.m_name == drop.m_itemData.m_shared.m_name
                    && Vector3.Distance(b.transform.position, drop.transform.position) < 6f) return true;   // the game looks 4 m around
            return false;
        }

        // Items that bosses drop and no other creature does: the trophies, Hard Antler, Swamp Key and so on. Read from the
        // creatures' own loot lists, so bosses from other mods count too. This way they also stay after you have picked
        // them up and thrown them down again, and when they were already lying there before this feature came along.
        private static HashSet<string> bossOnly;
        private static ZNetScene readFrom;

        private static HashSet<string> BossOnly()
        {
            ZNetScene scene = ZNetScene.instance;
            if (bossOnly != null && readFrom == scene) return bossOnly;
            var bosses = new HashSet<string>();
            var others = new HashSet<string>();
            foreach (GameObject prefab in scene.m_prefabs)
            {
                CharacterDrop loot = prefab != null ? prefab.GetComponent<CharacterDrop>() : null;
                Character creature = loot != null ? prefab.GetComponent<Character>() : null;
                if (creature == null) continue;
                foreach (CharacterDrop.Drop d in loot.m_drops)
                    if (d.m_prefab != null) (creature.m_boss ? bosses : others).Add(d.m_prefab.name);
            }
            bosses.ExceptWith(others);
            readFrom = scene;
            return bossOnly = bosses;
        }

        // Everything else a boss drops gets a mark in its saved data (its ZDO) at the moment it appears. The loot comes
        // either straight from the creature, or from its body when that vanishes, so the body gets a mark as well.
        [HarmonyPatch]
        private static class BossPatches
        {
            private static bool dropping;   // boss loot is appearing right now

            [HarmonyPatch(typeof(CharacterDrop), "OnDeath")]
            [HarmonyPrefix]
            private static void Dies(CharacterDrop __instance)
            {
                Character creature = __instance.GetComponent<Character>();
                dropping = creature != null && creature.m_boss;
            }

            [HarmonyPatch(typeof(CharacterDrop), "OnDeath")]
            [HarmonyFinalizer]
            private static void Died() { dropping = false; }

            [HarmonyPatch(typeof(Ragdoll), nameof(Ragdoll.Setup))]
            [HarmonyPostfix]
            private static void BodyAppears(Ragdoll __instance, CharacterDrop characterDrop)
            {
                Character creature = characterDrop != null ? characterDrop.GetComponent<Character>() : null;
                if (creature != null && creature.m_boss) __instance.GetComponent<ZNetView>().GetZDO().Set(BossKey, true);
            }

            [HarmonyPatch(typeof(Ragdoll), "SpawnLoot")]
            [HarmonyPrefix]
            private static void BodyVanishes(Ragdoll __instance)
            {
                dropping = __instance.GetComponent<ZNetView>().GetZDO().GetBool(BossKey);
            }

            [HarmonyPatch(typeof(Ragdoll), "SpawnLoot")]
            [HarmonyFinalizer]
            private static void BodyVanished() { dropping = false; }

            // An item appears: new, or loaded with its area.
            [HarmonyPatch(typeof(ItemDrop), "Awake")]
            [HarmonyPostfix]
            private static void ItemAppears(ItemDrop __instance)
            {
                ZNetView view = viewRef(__instance);
                if (view == null || !view.IsValid()) return;
                if (dropping) view.GetZDO().Set(BossKey, true);
                if (view.GetZDO().GetBool(BossKey)) bossLoot.Add(__instance);
            }
        }
    }
}
