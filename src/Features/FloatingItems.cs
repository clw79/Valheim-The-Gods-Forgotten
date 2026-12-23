using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: dropped items float on water, unless they're stone or metal.
    //
    // How the game works: an item lying in the world floats only if its prefab has a Floating
    // component (wood, resin, most food...). Everything else sinks to the bottom. When the item list
    // (ObjectDB) is set up, we add a Floating component to every item prefab that has none, copying the
    // settings from Wood so they bob the same way. Items made of stone or metal are skipped: their own
    // name has one of the SinkKeywords in it (CopperOre, Stone, IronScrap...), or, for crafted gear,
    // their recipe uses one of those materials (a bronze mace, iron armour...). Fish are skipped too,
    // because they already have their own swimming code.
    //
    // Names are compared word by word ("CopperOre" is Copper + Ore), not letter by letter. Otherwise
    // Chitin would sink because it contains "tin", and SurtlingCore because it contains "ore".
    [Feature(470)]
    internal static class FloatingItems
    {
        private const string Section = "FloatingItems";

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<string> SinkKeywords;
        internal static ConfigEntry<bool> CheckRecipes;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Dropped items float on water instead of sinking, except stone and metal ones. Needs a restart.");
            SinkKeywords = config.Bind(Section, "SinkKeywords",
                "Stone,Thunderstone,Ore,Metal,Blackmetal,Iron,Copper,Tin,Bronze,Silver,Flametal,Obsidian,Flint,Grausten,Coins,Anvil",
                "Items whose spawn name has one of these words in it (comma separated, any case) still sink. " +
                "Whole words only: Ore matches CopperOre but not SurtlingCore. Needs a restart.");
            CheckRecipes = config.Bind(Section, "CheckRecipes", true,
                "Crafted items also sink when their recipe uses a sinking material (bronze, iron, stone...), " +
                "so metal weapons and armour sink while wooden and leather ones float. Needs a restart.");

            if (!Enabled.Value) return;
            Plugin.Harmony.PatchAll(typeof(DbPatch));
        }

        [HarmonyPatch]
        private static class DbPatch
        {
            private static IEnumerable<System.Reflection.MethodBase> TargetMethods()
            {
                yield return AccessTools.Method(typeof(ObjectDB), "Awake");
                yield return AccessTools.Method(typeof(ObjectDB), nameof(ObjectDB.CopyOtherDB));
            }

            // Last, so items other mods add in the same place are included.
            [HarmonyPriority(Priority.Last)]
            private static void Postfix(ObjectDB __instance)
            {
                try { MakeFloat(__instance); }
                catch (Exception ex) { Plugin.Log.LogWarning("FloatingItems: " + ex); }
            }
        }

        // Splits a spawn name into its words: "CopperOre" -> Copper, Ore; "iron_sword2" -> iron, sword.
        private static readonly Regex WordPattern = new Regex("[A-Z]+(?![a-z])|[A-Z]?[a-z]+", RegexOptions.Compiled);

        private static HashSet<string> Keywords()
        {
            return new HashSet<string>(
                SinkKeywords.Value.Split(',').Select(k => k.Trim()).Where(k => k.Length > 0),
                StringComparer.OrdinalIgnoreCase);
        }

        private static bool NameSinks(string name, HashSet<string> keys)
        {
            if (string.IsNullOrEmpty(name)) return false;
            foreach (Match word in WordPattern.Matches(name))
                if (keys.Contains(word.Value)) return true;
            return false;
        }

        private static void MakeFloat(ObjectDB db)
        {
            if (db == null || db.m_items == null || db.m_items.Count == 0) return;

            GameObject wood = db.GetItemPrefab("Wood");
            Floating template = wood != null ? wood.GetComponent<Floating>() : null;
            if (template == null)
            {
                Plugin.Log.LogWarning("FloatingItems: Wood has no Floating settings to copy; nothing changed.");
                return;
            }

            HashSet<string> keys = Keywords();

            // Which items each recipe needs, by the item it makes.
            var recipeMaterials = new Dictionary<string, List<string>>();
            if (CheckRecipes.Value && db.m_recipes != null)
            {
                foreach (Recipe r in db.m_recipes)
                {
                    if (r == null || r.m_item == null || r.m_resources == null) continue;
                    string made = r.m_item.gameObject.name;
                    List<string> list;
                    if (!recipeMaterials.TryGetValue(made, out list)) recipeMaterials[made] = list = new List<string>();
                    foreach (Piece.Requirement req in r.m_resources)
                        if (req != null && req.m_resItem != null) list.Add(req.m_resItem.gameObject.name);
                }
            }

            int added = 0;
            foreach (GameObject prefab in db.m_items)
            {
                if (prefab == null || prefab.GetComponent<Floating>() != null) continue;
                ItemDrop drop = prefab.GetComponent<ItemDrop>();
                if (drop == null || prefab.GetComponent<Rigidbody>() == null) continue;
                if (prefab.GetComponent<ZNetView>() == null) continue; // Floating can't work without one
                if (prefab.GetComponent<Fish>() != null) continue;     // fish swim by themselves

                if (NameSinks(prefab.name, keys)) continue;
                List<string> mats;
                if (recipeMaterials.TryGetValue(prefab.name, out mats) && mats.Any(m => NameSinks(m, keys))) continue;

                Floating f = prefab.AddComponent<Floating>();
                f.m_waterLevelOffset = template.m_waterLevelOffset;
                f.m_forceDistance = template.m_forceDistance;
                f.m_force = template.m_force;
                f.m_balanceForceFraction = template.m_balanceForceFraction;
                f.m_damping = template.m_damping;
                f.m_impactEffects = template.m_impactEffects;
                // Wood's splash ring is a child of the Wood prefab itself, so it can't be shared; no ring.
                f.m_surfaceEffects = null;
                added++;
            }
            if (added > 0) Plugin.Log.LogInfo("FloatingItems: " + added + " more items now float on water.");
        }
    }
}
