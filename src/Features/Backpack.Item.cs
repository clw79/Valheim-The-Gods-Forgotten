using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using ItemData = ItemDrop.ItemData;
using ItemType = ItemDrop.ItemData.ItemType;

namespace TheGodsForgotten
{
    // Part of Backpack: the item itself.
    //
    // We copy the game's leather scraps when it makes its item list (ObjectDB) and its list of things that can exist in
    // the world (ZNetScene), change the copy into a backpack and add it to both.
    //
    // The model on the ground and the five icons are stand-ins from Realms Reforged until the real models are made.
    internal static partial class Backpack
    {
        private const string PrefabName = "TGF_Backpack", ItemName = "Backpack", RecipeName = "Recipe_TGF_Backpack";

        private static GameObject prefab;

        internal static bool IsBackpack(ItemData item)
        {
            return item != null && item.m_shared != null && item.m_shared.m_name == ItemName
                && item.m_dropPrefab != null && item.m_dropPrefab.name == PrefabName;
        }

        private static void Make(List<GameObject> items)
        {
            if (prefab != null || items == null) return;
            GameObject scraps = items.Find(g => g != null && g.name == "LeatherScraps");
            if (scraps == null) return;

            // Under a switched-off parent, so the copy doesn't start living in the world.
            var holder = new GameObject("TheGodsForgotten_BackpackPrefab");
            holder.SetActive(false);
            UnityEngine.Object.DontDestroyOnLoad(holder);
            GameObject go = UnityEngine.Object.Instantiate(scraps, holder.transform, false);
            go.name = PrefabName;

            ItemData data = go.GetComponent<ItemDrop>().m_itemData;
            data.m_dropPrefab = go;
            ItemData.SharedData shared = data.m_shared;
            shared.m_name = ItemName;
            shared.m_description = "A sturdy pack for the road. Wear it to open it.";
            shared.m_itemType = ItemType.Utility;
            shared.m_maxStackSize = 1;
            shared.m_maxQuality = Levels;
            shared.m_weight = 2f;
            shared.m_value = 0;
            shared.m_teleportable = true;
            var icons = new List<Sprite>();
            for (int i = 1; i <= Levels; i++)
            {
                Sprite icon = Util.LoadSprite("Backpack_" + i + ".png");
                if (icon != null) icons.Add(icon);
            }
            if (icons.Count == Levels) shared.m_icons = icons.ToArray();

            try { ChangeModel(go); }
            catch (Exception ex) { Plugin.Log.LogWarning("Backpack: the model failed, so it looks like leather scraps on the ground.\n" + ex); }
            prefab = go;
        }

        private static readonly Dictionary<string, Color> Colours = new Dictionary<string, Color>
        {
            { "leather", new Color(0.50f, 0.33f, 0.20f) }, { "leather_dark", new Color(0.36f, 0.23f, 0.14f) },
            { "strap", new Color(0.29f, 0.19f, 0.12f) }, { "rope", new Color(0.68f, 0.59f, 0.40f) },
        };

        private static void ChangeModel(GameObject go)
        {
            Renderer old = go.GetComponentInChildren<Renderer>(true);
            List<string> names;
            Mesh mesh = ObjMesh.Load("backpack", out names);
            if (old == null || old.sharedMaterial == null || mesh == null) throw new Exception("a part of it is missing");

            var materials = new Material[names.Count];
            for (int i = 0; i < materials.Length; i++)
            {
                Color colour;
                if (!Colours.TryGetValue(names[i], out colour)) colour = Colours["leather"];
                var pixel = new Texture2D(1, 1, TextureFormat.RGBA32, false) { name = "TheGodsForgotten_Backpack" };
                pixel.SetPixel(0, 0, colour);
                pixel.Apply();
                var m = new Material(old.sharedMaterial) { name = "TheGodsForgotten_Backpack_" + names[i] };
                foreach (string slot in new[] { "_BumpMap", "_EmissionMap" })
                    if (m.HasProperty(slot)) m.SetTexture(slot, null);
                // Left empty, the game draws the whole thing as dark metal.
                foreach (string slot in new[] { "_MetallicTex", "_MetallicGlossMap" })
                    if (m.HasProperty(slot)) m.SetTexture(slot, Texture2D.blackTexture);
                m.mainTexture = pixel;
                if (m.HasProperty("_Color")) m.SetColor("_Color", Color.white);
                materials[i] = m;
            }

            for (int i = go.transform.childCount - 1; i >= 0; i--)
                UnityEngine.Object.DestroyImmediate(go.transform.GetChild(i).gameObject);
            foreach (Component c in go.GetComponents<Component>())
                if (c is Collider || c is LODGroup || c is Renderer || c is MeshFilter) UnityEngine.Object.DestroyImmediate(c);

            var model = new GameObject("model");
            model.layer = go.layer;
            model.transform.SetParent(go.transform, false);
            model.AddComponent<MeshFilter>().sharedMesh = mesh;
            model.AddComponent<MeshRenderer>().sharedMaterials = materials;
            var box = go.AddComponent<BoxCollider>();
            box.center = mesh.bounds.center;
            box.size = mesh.bounds.size;
        }

        // ---------------------------------------------------------------- the recipe

        // One ingredient of one level. The game's own way is "this much per level", the same things every time. We want
        // other materials for each level, so GetAmount answers 0 for all levels but its own.
        private class Cost : Piece.Requirement
        {
            internal int Level, Amount;
        }

        private static void UpdateRecipe(ObjectDB db)
        {
            // In the main menu there are no stations yet.
            if (prefab == null || db == null || db.m_recipes == null || db.m_items.Count == 0 || ZNetScene.instance == null) return;
            Recipe recipe = db.m_recipes.Find(r => r != null && r.name == RecipeName);
            if (recipe == null)
            {
                recipe = ScriptableObject.CreateInstance<Recipe>();
                recipe.name = RecipeName;
                db.m_recipes.Add(recipe);
            }
            GameObject station = ZNetScene.instance.GetPrefab(Station.Value.Trim());
            CraftingStation at = station != null ? station.GetComponent<CraftingStation>() : null;
            if (at == null) Plugin.Log.LogWarning("Backpack: there is no station called '" + Station.Value + "', so you can't craft it.");

            var costs = new List<Piece.Requirement>();
            bool firstLevel = false;
            for (int level = 1; level <= Levels; level++)
                foreach (string part in Costs[level - 1].Value.Split(','))
                {
                    if (part.Trim().Length == 0) continue;
                    string[] kv = part.Split(':');
                    int amount = 0;
                    GameObject item = kv.Length == 2 && int.TryParse(kv[1].Trim(), out amount) ? db.GetItemPrefab(kv[0].Trim()) : null;
                    ItemDrop drop = item != null ? item.GetComponent<ItemDrop>() : null;
                    if (drop == null || amount <= 0)
                    {
                        Plugin.Log.LogWarning("Backpack: '" + part.Trim() + "' in Level" + level + "Cost is not an item and amount, left out.");
                        continue;
                    }
                    firstLevel |= level == 1;
                    // m_amount is also how the game decides when you discover the recipe: when you know what level 1 needs.
                    costs.Add(new Cost { m_resItem = drop, m_amount = level == 1 ? amount : 0, m_amountPerLevel = 0, Level = level, Amount = amount });
                }

            recipe.m_item = prefab.GetComponent<ItemDrop>();
            recipe.m_amount = 1;
            recipe.m_minStationLevel = 1;
            recipe.m_craftingStation = recipe.m_repairStation = at;
            recipe.m_resources = costs.ToArray();
            recipe.m_enabled = Enabled.Value && at != null && firstLevel;
        }

        [HarmonyPatch]
        private static class ItemPatches
        {
            // Before the game indexes its items by name, so ours is indexed with them.
            [HarmonyPatch(typeof(ObjectDB), "Awake")]
            [HarmonyPrefix]
            private static void ItemsStart(ObjectDB __instance) { Add(__instance.m_items); }

            [HarmonyPatch(typeof(ObjectDB), "Awake")]
            [HarmonyPostfix]
            private static void ItemsReady(ObjectDB __instance) { UpdateRecipe(__instance); }

            // The main menu, where your character stands with what it wears, copies its item list from another one.
            [HarmonyPatch(typeof(ObjectDB), nameof(ObjectDB.CopyOtherDB))]
            [HarmonyPrefix]
            private static void ItemsCopied(ObjectDB other) { if (other != null) Add(other.m_items); }

            [HarmonyPatch(typeof(ZNetScene), "Awake")]
            [HarmonyPrefix]
            private static void SceneStart(ZNetScene __instance) { Add(__instance.m_prefabs); }

            [HarmonyPatch(typeof(ZNetScene), "Awake")]
            [HarmonyPostfix]
            private static void SceneReady() { UpdateRecipe(ObjectDB.instance); }

            private static void Add(List<GameObject> list)
            {
                try { Make(list); }
                catch (Exception ex) { Plugin.Log.LogError("Backpack: making the item failed.\n" + ex); }
                // An empty list belongs to a menu that is still loading.
                if (prefab != null && list != null && list.Count > 0 && !list.Contains(prefab)) list.Add(prefab);
            }

            [HarmonyPatch(typeof(Piece.Requirement), nameof(Piece.Requirement.GetAmount))]
            [HarmonyPostfix]
            private static void AmountForLevel(Piece.Requirement __instance, int qualityLevel, ref int __result)
            {
                var cost = __instance as Cost;
                if (cost != null) __result = Mathf.Max(1, qualityLevel) == cost.Level ? cost.Amount : 0;
            }

            // A picture for each level.
            [HarmonyPatch(typeof(ItemData), nameof(ItemData.GetIcon))]
            [HarmonyPostfix]
            private static void IconForLevel(ItemData __instance, ref Sprite __result)
            {
                if (!IsBackpack(__instance)) return;
                Sprite[] icons = __instance.m_shared.m_icons;
                if (icons.Length == Levels) __result = icons[Mathf.Clamp(__instance.m_quality, 1, Levels) - 1];
            }
        }
    }
}
