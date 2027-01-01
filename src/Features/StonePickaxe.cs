using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: a stone pickaxe you can craft from the start (workshop issue 63).
    //
    // In the game: the item, its picture, its model and even a recipe (Recipe_PickaxeStone) are already there, but the
    // recipe's own switch, m_enabled, is off. Player.UpdateKnownRecipesList and Player.GetAvailableRecipes skip a
    // recipe that is off, so you never discover it and never see it at a workbench.
    //
    // This switches that recipe on, and sets what it costs. There is no second recipe and no new item, so pickaxes from
    // before keep working, and the game's own rules for damage, wear and which rocks it can break all stay.
    [Feature(1000)]
    internal static class StonePickaxe
    {
        private const string Section = "StonePickaxe";
        private const string ItemName = "PickaxeStone", RecipeName = "Recipe_PickaxeStone", DiggerName = "PickaxeAntler";

        private static ConfigEntry<bool> enabled, digsGround;
        private static ConfigEntry<string> ingredients, station;
        private static ConfigEntry<int> stationLevel;

        // What the game had before we changed it, so switching the feature off puts it back. The game keeps one copy of
        // the recipe and the item for as long as it runs, so this is remembered only the first time.
        private class Before
        {
            internal bool Enabled, HitTerrain;
            internal int Level;
            internal CraftingStation Station, RepairStation;
            internal Piece.Requirement[] Resources;
            internal GameObject Digs;
        }

        private static Recipe recipe;
        private static Before before;

        internal static void Init(ConfigFile config)
        {
            enabled = config.Bind(Section, "Enabled", true,
                "The stone pickaxe can be crafted. When you switch it off, pickaxes you already made stay and keep working.");
            ingredients = config.Bind(Section, "Ingredients", "Wood:3,Stone:10",
                "What it is made of, as Item:Amount with commas between them. The names are the game's own prefab names.");
            station = config.Bind(Section, "Station", "piece_workbench",
                "Where it is made and repaired, by prefab name (piece_workbench, forge).");
            stationLevel = config.Bind(Section, "StationLevel", 1,
                new ConfigDescription("The level that station needs.", new AcceptableValueRange<int>(1, 10)));
            digsGround = config.Bind(Section, "DigsGround", true,
                "Make sure it digs into the ground. If the game's stone pickaxe can't, it digs the way the antler pickaxe does.");

            EventHandler changed = (s, e) => Update();
            enabled.SettingChanged += changed;
            ingredients.SettingChanged += changed;
            station.SettingChanged += changed;
            stationLevel.SettingChanged += changed;
            digsGround.SettingChanged += changed;

            Plugin.Harmony.PatchAll(typeof(WorldPatch));
        }

        private static void Update()
        {
            ObjectDB db = ObjectDB.instance;
            // In the main menu there are no stations yet.
            if (db == null || db.m_recipes == null || ZNetScene.instance == null) return;
            try { Apply(db); }
            catch (Exception ex) { Plugin.Log.LogError("StonePickaxe: changing the recipe failed.\n" + ex); }
        }

        private static void Apply(ObjectDB db)
        {
            GameObject prefab = db.GetItemPrefab(ItemName);
            ItemDrop item = prefab != null ? prefab.GetComponent<ItemDrop>() : null;
            if (item == null)
            {
                if (enabled.Value) Plugin.Log.LogWarning("StonePickaxe: the game has no item called " + ItemName + ", so there is nothing to craft.");
                return;
            }
            FindRecipe(db, item);
            Restore(item);
            if (!enabled.Value) return;

            // Another mod may have its own recipe for it. Two would show the pickaxe twice at the workbench.
            Recipe other = db.m_recipes.Find(r => r != null && r != recipe && r.m_enabled && r.m_item == item);
            if (other != null)
            {
                Plugin.Log.LogInfo("StonePickaxe: another mod already has a recipe for it (" + other.name + "), so ours stays off.");
                recipe.m_enabled = false;
            }
            else SetRecipe(db);

            if (digsGround.Value) LetItDig(db, item);
        }

        private static void FindRecipe(ObjectDB db, ItemDrop item)
        {
            if (recipe == null)
            {
                recipe = db.m_recipes.Find(r => r != null && r.name == RecipeName);
                if (recipe == null)
                {
                    // Only if a later game version takes the recipe out.
                    recipe = ScriptableObject.CreateInstance<Recipe>();
                    recipe.name = RecipeName;
                    recipe.m_enabled = false;
                }
                ItemDrop.ItemData.SharedData shared = item.m_itemData.m_shared;
                before = new Before
                {
                    Enabled = recipe.m_enabled, Level = recipe.m_minStationLevel, Station = recipe.m_craftingStation,
                    RepairStation = recipe.m_repairStation, Resources = recipe.m_resources,
                    Digs = shared.m_spawnOnHitTerrain, HitTerrain = shared.m_attack.m_hitTerrain
                };
            }
            if (!db.m_recipes.Contains(recipe)) db.m_recipes.Add(recipe);
            recipe.m_item = item;
        }

        private static void Restore(ItemDrop item)
        {
            recipe.m_enabled = before.Enabled;
            recipe.m_minStationLevel = before.Level;
            recipe.m_craftingStation = before.Station;
            recipe.m_repairStation = before.RepairStation;
            recipe.m_resources = before.Resources;
            item.m_itemData.m_shared.m_spawnOnHitTerrain = before.Digs;
            item.m_itemData.m_shared.m_attack.m_hitTerrain = before.HitTerrain;
        }

        private static void SetRecipe(ObjectDB db)
        {
            recipe.m_enabled = false;   // until everything below is right: never free, never half the price
            GameObject at = ZNetScene.instance.GetPrefab(station.Value.Trim());
            CraftingStation bench = at != null ? at.GetComponent<CraftingStation>() : null;
            if (bench == null)
            {
                Plugin.Log.LogWarning("StonePickaxe: there is no station called '" + station.Value + "', so it can't be made.");
                return;
            }

            var parts = new List<Piece.Requirement>();
            foreach (string part in ingredients.Value.Split(','))
            {
                if (part.Trim().Length == 0) continue;
                string[] kv = part.Split(':');
                int amount = 0;
                GameObject found = kv.Length == 2 && int.TryParse(kv[1].Trim(), out amount) ? db.GetItemPrefab(kv[0].Trim()) : null;
                ItemDrop drop = found != null ? found.GetComponent<ItemDrop>() : null;
                if (drop == null || amount <= 0)
                {
                    Plugin.Log.LogWarning("StonePickaxe: '" + part.Trim() + "' is not an item and an amount, so it can't be made.");
                    return;
                }
                // The game's stone pickaxe has one quality level. If that ever changes, upgrades must not be free.
                parts.Add(new Piece.Requirement { m_resItem = drop, m_amount = amount, m_amountPerLevel = amount });
            }
            if (parts.Count == 0)
            {
                Plugin.Log.LogWarning("StonePickaxe: Ingredients is empty, so it can't be made.");
                return;
            }

            recipe.m_craftingStation = recipe.m_repairStation = bench;
            recipe.m_minStationLevel = stationLevel.Value;
            recipe.m_resources = parts.ToArray();
            recipe.m_enabled = true;
        }

        // When a swing meets the ground, Attack.DoMeleeAttack makes the weapon's m_spawnOnHitTerrain there, and that is
        // what digs the hole. Only a swing with m_hitTerrain notices the ground at all.
        private static void LetItDig(ObjectDB db, ItemDrop item)
        {
            ItemDrop.ItemData.SharedData shared = item.m_itemData.m_shared;
            shared.m_attack.m_hitTerrain = true;
            if (shared.m_spawnOnHitTerrain != null) return;
            GameObject antler = db.GetItemPrefab(DiggerName);
            ItemDrop digger = antler != null ? antler.GetComponent<ItemDrop>() : null;
            if (digger != null) shared.m_spawnOnHitTerrain = digger.m_itemData.m_shared.m_spawnOnHitTerrain;
        }

        // When the world starts every mod has added its recipes, and your character loads after this, so you discover the
        // pickaxe straight away if you know wood, stone and the workbench.
        [HarmonyPatch(typeof(Game), "Start")]
        private static class WorldPatch
        {
            [HarmonyPostfix]
            [HarmonyPriority(Priority.Last)]
            private static void Postfix() { Update(); }
        }
    }
}
