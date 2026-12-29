using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using ItemData = ItemDrop.ItemData;
using ItemType = ItemDrop.ItemData.ItemType;

namespace TheGodsForgotten
{
    // Part of MoreFood: the items and their recipes.
    //
    // Each food starts as a copy of one of the game's foods, made when the game makes its item list (ObjectDB) and its
    // list of things that can exist in the world (ZNetScene). The copy gets its own name, picture and numbers. On the
    // ground it still looks like the food it was copied from.
    internal static partial class MoreFood
    {
        private static GameObject holder;

        private static void MakeItems(List<GameObject> items)
        {
            foreach (Food food in Foods)
            {
                if (food.Prefab != null) continue;
                GameObject model = items.Find(g => g != null && g.name == food.LooksLike)
                    ?? items.Find(g => g != null && g.name == "CarrotSoup");
                if (model == null || model.GetComponent<ItemDrop>() == null) continue;

                if (holder == null)
                {
                    // Under a switched-off parent, so the copies don't start living in the world.
                    holder = new GameObject("TheGodsForgotten_FoodPrefabs");
                    holder.SetActive(false);
                    UnityEngine.Object.DontDestroyOnLoad(holder);
                }
                GameObject go = UnityEngine.Object.Instantiate(model, holder.transform, false);
                go.name = food.PrefabName;

                ItemData data = go.GetComponent<ItemDrop>().m_itemData;
                data.m_dropPrefab = go;
                ItemData.SharedData shared = data.m_shared;
                shared.m_name = food.Name;
                shared.m_description = food.About;
                shared.m_itemType = ItemType.Consumable;
                shared.m_isDrink = false;
                shared.m_consumeStatusEffect = null;
                shared.m_maxStackSize = 10;
                shared.m_maxQuality = 1;
                shared.m_weight = 1f;
                shared.m_value = 0;
                shared.m_teleportable = true;
                Sprite icon = Util.LoadSprite("Food_" + food.Key + ".png");
                if (icon != null) shared.m_icons = new[] { icon };
                else Plugin.Log.LogWarning("MoreFood: there is no picture for " + food.Name + ", so it borrows one.");

                food.Prefab = go;
                SetStats(food);
            }
        }

        private static void SetStats(Food food)
        {
            if (food.Prefab == null) return;
            ItemData.SharedData shared = food.Prefab.GetComponent<ItemDrop>().m_itemData.m_shared;
            shared.m_food = food.Health.Value;
            shared.m_foodStamina = food.Stamina.Value;
            shared.m_foodEitr = food.Eitr.Value;
            shared.m_foodBurnTime = food.Minutes.Value * 60f;
            shared.m_foodRegen = food.Healing.Value;
        }

        // ---------------------------------------------------------------- the recipes

        private static void UpdateRecipes(ObjectDB db)
        {
            // In the main menu there are no stations yet.
            if (db == null || db.m_recipes == null || db.m_items.Count == 0 || ZNetScene.instance == null) return;
            foreach (Food food in Foods)
            {
                if (food.Prefab == null) continue;
                try { UpdateRecipe(db, food); }
                catch (Exception ex) { Plugin.Log.LogError("MoreFood: the recipe of " + food.Name + " failed.\n" + ex); }
            }
        }

        private static void UpdateRecipe(ObjectDB db, Food food)
        {
            if (food.Recipe == null)
            {
                food.Recipe = ScriptableObject.CreateInstance<Recipe>();
                food.Recipe.name = "Recipe_" + food.PrefabName;
            }
            Recipe recipe = food.Recipe;
            if (!db.m_recipes.Contains(recipe)) db.m_recipes.Add(recipe);
            recipe.m_item = food.Prefab.GetComponent<ItemDrop>();
            recipe.m_amount = food.Makes.Value;
            recipe.m_minStationLevel = food.StationLevel.Value;
            recipe.m_enabled = false;
            if (!enabled.Value || !food.On.Value || food.Monstrum && !monstrumFoods.Value) return;

            // Without a station the game would list the food in the plain crafting window. The first version saved an empty
            // station for Honeyberry Mash in the config file, so empty has to mean the cauldron.
            string stationName = food.Station.Value.Trim();
            if (stationName.Length == 0) stationName = Cauldron;
            GameObject at = ZNetScene.instance.GetPrefab(stationName);
            CraftingStation station = at != null ? at.GetComponent<CraftingStation>() : null;
            if (station == null)
            {
                Plugin.Log.LogWarning("MoreFood: there is no station called '" + stationName + "', so " + food.Name + " can't be made.");
                return;
            }

            var parts = new List<Piece.Requirement>();
            foreach (string part in food.Ingredients.Value.Split(','))
            {
                if (part.Trim().Length == 0) continue;
                string[] kv = part.Split(':');
                int amount;
                if (kv.Length != 2 || !int.TryParse(kv[1].Trim(), out amount) || amount <= 0)
                {
                    Plugin.Log.LogWarning("MoreFood: '" + part.Trim() + "' is not an item and an amount, so " + food.Name + " can't be made.");
                    return;
                }
                ItemDrop item = FindItem(db, kv[0].Trim());
                if (item == null)
                {
                    // Leaving one ingredient out would make the food too cheap, so the whole recipe goes. For the Monstrum
                    // foods this is simply what happens without Monstrum.
                    string text = "MoreFood: there is no item called '" + kv[0].Trim() + "', so " + food.Name + " can't be made.";
                    if (food.Monstrum) Plugin.Log.LogDebug(text);
                    else Plugin.Log.LogWarning(text);
                    return;
                }
                parts.Add(new Piece.Requirement { m_resItem = item, m_amount = amount, m_amountPerLevel = 0 });
            }
            if (parts.Count == 0) return;   // never free

            recipe.m_craftingStation = station;
            recipe.m_resources = parts.ToArray();
            recipe.m_enabled = true;
        }

        private static ItemDrop FindItem(ObjectDB db, string name)
        {
            // The second search finds items another mod put in the list without telling the game's index yet.
            GameObject item = db.GetItemPrefab(name) ?? db.m_items.Find(g => g != null && g.name == name);
            return item != null ? item.GetComponent<ItemDrop>() : null;
        }

        private static bool IsOurs(ItemDrop item)
        {
            if (item == null) return false;
            foreach (Food food in Foods)
                if (food.Prefab != null && item.gameObject == food.Prefab) return true;
            return false;
        }

        [HarmonyPatch]
        private static class ItemPatches
        {
            // Before the game indexes its items by name, so ours are indexed with them.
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

            // When the world starts, every mod has added its items, Monstrum too. Your character loads after this, so
            // you discover the recipes straight away if you know the ingredients.
            [HarmonyPatch(typeof(Game), "Start")]
            [HarmonyPostfix]
            [HarmonyPriority(Priority.Last)]
            private static void WorldStart() { UpdateRecipes(ObjectDB.instance); }

            private static void AddTo(List<GameObject> list)
            {
                // An empty list belongs to a menu that is still loading.
                if (list == null || list.Count == 0) return;
                try { MakeItems(list); }
                catch (Exception ex) { Plugin.Log.LogError("MoreFood: making the food failed.\n" + ex); }
                foreach (Food food in Foods)
                    if (food.Prefab != null && !list.Contains(food.Prefab)) list.Add(food.Prefab);
            }
        }

        // The game fills some achievements from its own lists: cook all food, eat all food, craft every item. Ours stay
        // out of those, or you would need Monstrum to finish them.
        [HarmonyPatch]
        private static class AchievementPatches
        {
            [HarmonyPatch(typeof(ObjectDB), nameof(ObjectDB.GetAllCreatableFood))]
            [HarmonyPostfix]
            private static void Cooked(List<ItemDrop> __result) { __result.RemoveAll(IsOurs); }

            [HarmonyPatch(typeof(ObjectDB), nameof(ObjectDB.GetAllFoodItems))]
            [HarmonyPostfix]
            private static void Eaten(List<ItemDrop> __result) { __result.RemoveAll(IsOurs); }

            [HarmonyPatch(typeof(Achievements), "GetCraftableItems")]
            [HarmonyPostfix]
            private static void Crafted(List<ItemDrop> __result) { __result.RemoveAll(IsOurs); }
        }
    }
}
