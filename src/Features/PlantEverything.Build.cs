using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TheGodsForgotten
{
    // Plant everything, part 2: making the seeds and sprouts.
    //
    // A seed is a copy of the game's carrot seeds with another name and icon. A sprout is a copy of a carrot sprout or a
    // tree sapling that turns into something else.
    internal static partial class PlantEverything
    {
        private const string SeedPrefix = "TGF_Seed_";
        private const string SproutPrefix = "TGF_Sprout_";

        // The grown thing's prefab name -> its plant.
        private static readonly Dictionary<string, Spec> ByGrown = new Dictionary<string, Spec>();
        private static GameObject _holder;
        private static bool _seedsMade, _sproutsMade;

        // Copies are kept under a switched-off object, so the game doesn't start them as if they were in the world.
        private static GameObject Copy(GameObject original, string name)
        {
            if (_holder == null)
            {
                _holder = new GameObject("TheGodsForgotten_Plants");
                _holder.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(_holder);
            }
            GameObject go = UnityEngine.Object.Instantiate(original, _holder.transform, false);
            go.name = name;
            return go;
        }

        private static GameObject Find(List<GameObject> list, string name)
        {
            return list.Find(g => g != null && g.name == name);
        }

        private static Sprite IconOf(GameObject item)
        {
            ItemDrop drop = item != null ? item.GetComponent<ItemDrop>() : null;
            Sprite[] icons = drop != null ? drop.m_itemData.m_shared.m_icons : null;
            return icons != null && icons.Length > 0 ? icons[0] : null;
        }

        // ---------------------------------------------------------------- seeds

        private static void MakeSeeds(List<GameObject> items)
        {
            if (_seedsMade) return;
            GameObject carrotSeeds = Find(items, "CarrotSeeds");
            if (carrotSeeds == null) return;   // an empty list, the real one comes later
            _seedsMade = true;
            Sprite bag = IconOf(carrotSeeds);
            foreach (Spec s in Specs)
            {
                if (s.SeedName == null) continue;
                GameObject seed = Copy(carrotSeeds, SeedPrefix + s.Key);
                ItemDrop.ItemData.SharedData shared = seed.GetComponent<ItemDrop>().m_itemData.m_shared;
                shared.m_name = s.SeedName;
                shared.m_description = "Plant with a cultivator to grow: " + s.Name.ToLowerInvariant() + ".";
                Sprite food = IconOf(Find(items, s.Item));
                Sprite icon = bag != null && food != null ? IconMaker.Overlay(bag, food) : null;
                if (icon != null) shared.m_icons = new[] { icon };
                else if (food != null) shared.m_icons = new[] { food };
                s.Seed = seed;
            }
        }

        // True when something was added.
        private static bool AddSeeds(ObjectDB db)
        {
            if (db.m_items == null) return false;
            MakeSeeds(db.m_items);
            bool added = false;
            foreach (Spec s in Specs)
            {
                if (s.Seed == null || db.m_items.Contains(s.Seed)) continue;
                db.m_items.Add(s.Seed);
                added = true;
            }
            return added;
        }

        // ---------------------------------------------------------------- sprouts

        private static void AddToWorld(ZNetScene scene)
        {
            MakeSeeds(scene.m_prefabs);
            MakeSprouts(scene);
            foreach (Spec s in Specs)
            {
                if (s.Seed != null && !scene.m_prefabs.Contains(s.Seed)) scene.m_prefabs.Add(s.Seed);
                if (s.Sprout != null && !scene.m_prefabs.Contains(s.Sprout)) scene.m_prefabs.Add(s.Sprout);
            }
        }

        private static void MakeSprouts(ZNetScene scene)
        {
            if (_sproutsMade) return;
            _sproutsMade = true;
            AddOwnPlants(scene);
            AddOtherFood(scene);

            var missing = new List<string>();
            int made = 0;
            foreach (Spec s in Specs)
            {
                try
                {
                    List<GameObject> grown = FindGrown(scene, s);
                    GameObject sprout = Find(scene.m_prefabs, s.BaseSprout);
                    if (grown.Count == 0 || sprout == null) { missing.Add(s.Key); continue; }
                    s.Sprout = MakeSprout(scene, s, sprout, grown);
                    if (s.Kind != Kind.Tree)
                        foreach (GameObject g in grown) ByGrown[g.name] = s;
                    made++;
                }
                catch (Exception ex) { Plugin.Log.LogError("PlantEverything: making " + s.Key + " failed.\n" + ex); }
            }
            Plugin.Log.LogInfo("PlantEverything: " + made + " new plants." +
                (missing.Count > 0 ? " Not in this game version: " + string.Join(", ", missing.ToArray()) + "." : ""));
        }

        // Things that don't grow back would be gone after one harvest and give less than they cost.
        private static bool CanBeGrown(Spec s, GameObject g)
        {
            if (s.Kind == Kind.Tree) return g.GetComponent<TreeBase>() != null;
            Pickable p = g.GetComponent<Pickable>();
            return p != null && (s.Kind != Kind.Stuff || p.m_respawnTimeMinutes > 0f);
        }

        private static List<GameObject> FindGrown(ZNetScene scene, Spec s)
        {
            var grown = new List<GameObject>();
            foreach (string name in s.Prefabs)
            {
                GameObject g = Find(scene.m_prefabs, name);
                if (g != null && CanBeGrown(s, g)) grown.Add(g);
            }
            if (grown.Count > 0) return grown;

            // Renamed in a game update? Look by what it gives, or for trees by part of the name. The shortest is the plainest.
            GameObject best = null;
            foreach (GameObject g in scene.m_prefabs)
            {
                if (g == null || !CanBeGrown(s, g)) continue;
                bool fits = s.Kind == Kind.Tree
                    ? g.name.ToLowerInvariant().Contains(s.Hint)
                    : s.Item != null && GivesItem(g) == s.Item;
                if (fits && (best == null || g.name.Length < best.name.Length)) best = g;
            }
            if (best != null) grown.Add(best);
            return grown;
        }

        private static string GivesItem(GameObject pickable)
        {
            Pickable p = pickable.GetComponent<Pickable>();
            return p != null && p.m_itemPrefab != null ? p.m_itemPrefab.name : null;
        }

        private static GameObject MakeSprout(ZNetScene scene, Spec s, GameObject original, List<GameObject> grown)
        {
            GameObject go = Copy(original, SproutPrefix + s.Key);
            Plant plant = go.GetComponent<Plant>();
            Piece piece = go.GetComponent<Piece>();

            plant.m_name = s.Kind == Kind.Tree ? s.Name : s.Kind == Kind.Stuff ? s.Name + " (growing)" : s.Name + " sprout";
            plant.m_grownPrefabs = grown.ToArray();
            plant.m_destroyIfCantGrow = false;
            if (s.Kind != Kind.Tree)
            {
                bool bush = s.Kind == Kind.Bush;
                plant.m_growTime = (bush ? BushGrowDays.Value : SmallGrowDays.Value) * DaySeconds;
                plant.m_growTimeMax = plant.m_growTime * 1.25f;
                plant.m_growRadius = bush ? 1f : 0.5f;
                plant.m_minScale = 0.9f;
                plant.m_maxScale = 1.1f;
            }

            bool cultivated = s.Kind != Kind.Tree && NeedCultivatedGround.Value;
            plant.m_needCultivatedGround = piece.m_cultivatedGroundOnly = cultivated;
            Heightmap.Biome biomes = BiomeRules.Value ? s.Biomes : Heightmap.Biome.All;
            bool everywhere = biomes == Heightmap.Biome.All;
            plant.m_biome = biomes;
            piece.m_onlyInBiome = everywhere ? Heightmap.Biome.None : biomes;
            // The game stops plants in the Ashlands and the cold unless they can take it.
            plant.m_tolerateHeat = (biomes & Heightmap.Biome.AshLands) != 0;
            plant.m_tolerateCold = everywhere;

            piece.m_name = plant.m_name;
            Pickable crop = grown[0].GetComponent<Pickable>();
            piece.m_description = s.Kind == Kind.Tree ? "Grows into a tree."
                : crop.m_respawnTimeMinutes > 0f ? "Can be harvested again and again once it has grown."
                : "Can be harvested once.";
            piece.m_icon = SproutIcon(scene, s, piece.m_icon);
            return go;
        }

        // What it grows into. A tree has no icon of its own, so there the sapling with what it costs.
        private static Sprite SproutIcon(ZNetScene scene, Spec s, Sprite sapling)
        {
            string item = s.Kind == Kind.Tree ? s.Cost.Value.Split(':')[0].Trim() : s.Item;
            Sprite icon = IconOf(Find(scene.m_prefabs, item));
            if (icon == null) return sapling;
            if (s.Kind != Kind.Tree || sapling == null) return icon;
            return IconMaker.Overlay(sapling, icon) ?? sapling;
        }

        // ---------------------------------------------------------------- plants that aren't on the list

        // The player's own list, from MorePlants.
        private static void AddOwnPlants(ZNetScene scene)
        {
            foreach (string part in MorePlants.Value.Split(','))
            {
                if (part.Trim().Length == 0) continue;
                string[] kv = part.Split(':');
                GameObject g = kv.Length == 3 ? Find(scene.m_prefabs, kv[0].Trim()) : null;
                if (g == null || GivesItem(g) == null || Specs.Exists(s => s.Prefabs.Contains(g.name)))
                {
                    Plugin.Log.LogWarning("PlantEverything: '" + part.Trim() + "' in MorePlants is already a plant, or not pickable:item:amount, left out.");
                    continue;
                }
                AddFound(g, kv[1].Trim() + ":" + kv[2].Trim());
            }
        }

        // Food that grows back in the wild and that nobody can plant yet.
        private static void AddOtherFood(ZNetScene scene)
        {
            if (!FindOthers.Value) return;
            var covered = new HashSet<string>();
            foreach (Spec s in Specs) if (s.Item != null) covered.Add(s.Item);
            foreach (GameObject g in scene.m_prefabs)
            {
                Plant plant = g != null ? g.GetComponent<Plant>() : null;
                if (plant == null || plant.m_grownPrefabs == null) continue;
                foreach (GameObject grown in plant.m_grownPrefabs)
                {
                    if (grown == null) continue;
                    foreach (Pickable p in grown.GetComponentsInChildren<Pickable>(true))
                        if (p.m_itemPrefab != null) covered.Add(p.m_itemPrefab.name);
                }
            }

            var found = new Dictionary<string, GameObject>();   // one plant per kind of food
            foreach (GameObject g in scene.m_prefabs)
            {
                Pickable p = g != null ? g.GetComponent<Pickable>() : null;
                if (p == null || p.m_itemPrefab == null || p.m_respawnTimeMinutes <= 0f || p.m_aggravateRange > 0f) continue;
                string item = p.m_itemPrefab.name;
                ItemDrop drop = p.m_itemPrefab.GetComponent<ItemDrop>();
                if (covered.Contains(item) || drop == null || g.GetComponent<ZNetView>() == null) continue;
                if (drop.m_itemData.m_shared.m_itemType != ItemDrop.ItemData.ItemType.Consumable) continue;
                GameObject other;
                if (!found.TryGetValue(item, out other) || g.name.Length < other.name.Length) found[item] = g;
            }
            foreach (var kv in found) AddFound(kv.Value, kv.Key + ":" + OthersCost.Value);
            if (found.Count > 0)
                Plugin.Log.LogInfo("PlantEverything: also found " + string.Join(", ", found.Values.Select(g => g.name).ToArray()) + ".");
        }

        private static void AddFound(GameObject g, string cost)
        {
            Specs.Add(new Spec
            {
                Key = g.name, Name = g.GetComponent<Pickable>().GetHoverName(), Kind = Kind.Small, Biomes = Heightmap.Biome.All,
                Item = GivesItem(g), Prefabs = new[] { g.name }, BaseSprout = "sapling_carrot", FixedCost = cost
            });
        }
    }
}
