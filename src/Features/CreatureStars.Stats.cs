using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Health, damage, loot and size.
    //
    // What the game does with stars:
    //  - Character.SetupMaxHealth          health x (1 + stars)
    //  - Attack.GetLevelDamageFactor       damage +50% per star
    //  - CharacterDrop.GenerateDropList    loot doubles per star: 4 times at 2 stars, but 32 times at 5
    //  - LevelEffects.SetupLevelVisualization   a colour and size for 1 and 2 stars, and nothing at all above that
    // Up to 2 stars health, damage and loot stay as they are in the game. Every star above 2 adds our own, smaller step.
    internal static partial class CreatureStars
    {
        internal static ConfigEntry<float> HealthPerStar;
        internal static ConfigEntry<float> DamagePerStar;
        internal static ConfigEntry<int> LootPerStar;
        internal static ConfigEntry<float> SizePerStar;
        internal static ConfigEntry<bool> GrowHitbox;

        private static readonly AccessTools.FieldRef<Attack, Humanoid> Attacker =
            AccessTools.FieldRefAccess<Attack, Humanoid>("m_character");
        private static readonly AccessTools.FieldRef<CharacterDrop, Character> Dropper =
            AccessTools.FieldRefAccess<CharacterDrop, Character>("m_character");
        private static readonly AccessTools.FieldRef<Character, int> Level =
            AccessTools.FieldRefAccess<Character, int>("m_level");
        private static readonly AccessTools.FieldRef<Character, CapsuleCollider> Hitbox =
            AccessTools.FieldRefAccess<Character, CapsuleCollider>("m_collider");
        private static readonly AccessTools.FieldRef<Character, GameObject> Body =
            AccessTools.FieldRefAccess<Character, GameObject>("m_visual");

        private static void BindStats(ConfigFile config)
        {
            HealthPerStar = config.Bind(Section, "HealthPerStar", 40f, new ConfigDescription(
                "% of normal health added by each star above 2. A 2-star creature has 3 times normal health, so with 40 a " +
                "5-star has 4.2 times.", new AcceptableValueRange<float>(0f, 500f)));
            DamagePerStar = config.Bind(Section, "DamagePerStar", 10f, new ConfigDescription(
                "% of normal damage added by each star above 2. A 2-star creature hits for 2 times normal damage, so with 10 " +
                "a 5-star hits for 2.3 times.", new AcceptableValueRange<float>(0f, 500f)));
            LootPerStar = config.Bind(Section, "LootPerStar", 1, new ConfigDescription(
                "Extra normal helpings of loot for each star above 2. A 2-star creature drops 4 helpings, so with 1 a 5-star " +
                "drops 7. Trophies and other single drops don't multiply.", new AcceptableValueRange<int>(0, 20)));
            SizePerStar = config.Bind(Section, "SizePerStar", 10f, new ConfigDescription(
                "% bigger for each star, so with 10 a 5-star creature is half again as big. Where the game already makes a " +
                "creature bigger than that for its stars, the game's size stays.", new AcceptableValueRange<float>(0f, 100f)));
            GrowHitbox = config.Bind(Section, "GrowHitbox", true,
                "Bigger creatures can also be hit higher up. Not inside dungeons, where a taller creature would get stuck " +
                "in doorways.");
        }

        private static void PatchStats()
        {
            Plugin.Harmony.PatchAll(typeof(HealthPatch));
            Plugin.Harmony.PatchAll(typeof(DamagePatch));
            Plugin.Harmony.PatchAll(typeof(LootPatch));
            Plugin.Harmony.PatchAll(typeof(LookPatch));
        }

        // ---------------------------------------------------------------- health and damage

        internal static float HealthFactor(int stars)
        {
            int extra = Mathf.Max(0, stars - 2);
            return 1f + (stars - extra) + extra * HealthPerStar.Value / 100f;
        }

        internal static float DamageFactor(int stars)
        {
            int extra = Mathf.Max(0, stars - 2);
            return 1f + (stars - extra) * 0.5f + extra * DamagePerStar.Value / 100f;
        }

        [HarmonyPatch(typeof(Character), "SetupMaxHealth")]
        private static class HealthPatch
        {
            private static void Postfix(Character __instance)
            {
                if (__instance.GetLevel() > GameMaxLevel && OurNumbers(__instance))
                    __instance.SetMaxHealth(__instance.GetMaxHealthBase() * HealthFactor(Stars(__instance)));
            }
        }

        [HarmonyPatch(typeof(Attack), "GetLevelDamageFactor")]
        private static class DamagePatch
        {
            private static void Postfix(Attack __instance, ref float __result)
            {
                Character c = Attacker(__instance);
                if (c != null && c.GetLevel() > GameMaxLevel && OurNumbers(c)) __result = DamageFactor(Stars(c));
            }
        }

        // ---------------------------------------------------------------- loot

        // While the game makes the loot list it sees a 2-star creature. Then the real level goes back, and the extra
        // helpings are rolled with each item's own chance and amount.
        [HarmonyPatch(typeof(CharacterDrop), nameof(CharacterDrop.GenerateDropList))]
        private static class LootPatch
        {
            private static void Prefix(CharacterDrop __instance, out int __state)
            {
                __state = 0;
                Character c = Dropper(__instance);
                if (c == null || c.GetLevel() <= GameMaxLevel || !OurNumbers(c)) return;
                __state = c.GetLevel();
                Level(c) = GameMaxLevel;
            }

            private static void Postfix(CharacterDrop __instance, int __state, List<KeyValuePair<GameObject, int>> __result)
            {
                if (__state == 0 || __result == null) return;
                int helpings = (__state - GameMaxLevel) * LootPerStar.Value;
                foreach (CharacterDrop.Drop drop in __instance.m_drops)
                {
                    // Only what grows with stars in the game too: meat and hides, not trophies.
                    if (drop.m_prefab == null || !drop.m_levelMultiplier || drop.m_onePerPlayer) continue;
                    int total = 0;
                    for (int i = 0; i < helpings; i++)
                    {
                        if (UnityEngine.Random.value > drop.m_chance) continue;
                        total += drop.m_dontScale
                            ? UnityEngine.Random.Range(drop.m_amountMin, drop.m_amountMax)
                            : Game.instance.ScaleDrops(drop.m_prefab, drop.m_amountMin, drop.m_amountMax);
                    }
                    if (total > 0) AddLoot(__result, drop.m_prefab, total);
                }
            }

            // On top of what the game already put in the list, up to its own limit of 100 per item.
            private static void AddLoot(List<KeyValuePair<GameObject, int>> list, GameObject item, int amount)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i].Key != item) continue;
                    list[i] = new KeyValuePair<GameObject, int>(item, Mathf.Max(list[i].Value, Mathf.Min(100, list[i].Value + amount)));
                    return;
                }
                list.Add(new KeyValuePair<GameObject, int>(item, Mathf.Min(100, amount)));
            }

            // Runs even if something went wrong, so a creature never keeps the wrong level.
            private static void Finalizer(CharacterDrop __instance, int __state)
            {
                if (__state == 0) return;
                Character c = Dropper(__instance);
                if (c != null) Level(c) = __state;
            }
        }

        // ---------------------------------------------------------------- size and colour

        internal static float SizeFactor(int stars) { return 1f + stars * SizePerStar.Value / 100f; }

        // Above 2 stars the game would leave a creature plain, so it gets the 2-star look, and then our size.
        // This also runs for the body a creature leaves behind, on creatures whose body has star looks.
        [HarmonyPatch(typeof(LevelEffects), nameof(LevelEffects.SetupLevelVisualization))]
        private static class LookPatch
        {
            private static void Prefix(LevelEffects __instance, ref int level, out int __state)
            {
                __state = 0;
                Character c = __instance.GetComponentInParent<Character>();
                if (c == null ? !Enabled.Value : !OurNumbers(c)) return;
                __state = level;
                CreatureStarSize.For(__instance.transform, c);  // remember the normal size before the game changes it
                int looks = __instance.m_levelSetups == null ? 0 : __instance.m_levelSetups.Count;
                if (looks > 0 && level > looks + 1) level = looks + 1;
            }

            private static void Postfix(LevelEffects __instance, int __state)
            {
                if (__state <= 1) return;
                Character c = __instance.GetComponentInParent<Character>();
                CreatureStarSize.For(__instance.transform, c).Apply(c, __state - 1);
            }
        }

        // Creatures without star looks, such as deer, only grow.
        private static void SetUpSize(Character c)
        {
            if (c.GetLevel() <= 1 || !OurNumbers(c)) return;
            if (c.GetComponentInChildren<LevelEffects>(true) != null) return;  // the game calls LookPatch for these
            GameObject body = Body(c);
            if (body != null) CreatureStarSize.For(body.transform, c).Apply(c, Stars(c));
        }

        internal static void GrowCapsule(Character c, float factor, ref float normalHeight, ref Vector3 normalCenter)
        {
            CapsuleCollider box = Hitbox(c);
            if (box == null) return;
            if (normalHeight <= 0f)
            {
                normalHeight = box.height;
                normalCenter = box.center;
            }
            if (!GrowHitbox.Value || box.direction != 1 || Character.InInterior(c.transform.position)) return;
            // Taller, with the feet where they were.
            float height = normalHeight * factor;
            box.height = height;
            box.center = normalCenter + Vector3.up * ((height - normalHeight) * 0.5f);
        }
    }

    // Remembers a creature's normal size, so growing twice never adds up.
    internal class CreatureStarSize : MonoBehaviour
    {
        private Vector3 _normal;
        private float _height;
        private Vector3 _center;

        internal static CreatureStarSize For(Transform t, Character c)
        {
            CreatureStarSize s = t.GetComponent<CreatureStarSize>();
            if (s != null) return s;
            s = t.gameObject.AddComponent<CreatureStarSize>();
            // The creature's own root can be saved with its size, so there the game's plain 1 is the normal size.
            s._normal = c != null && t == c.transform ? Vector3.one : t.localScale;
            return s;
        }

        internal void Apply(Character c, int stars)
        {
            // What the game made of it for this star look, compared with normal.
            float game = _normal.y > 0.001f ? transform.localScale.y / _normal.y : 1f;
            float factor = Mathf.Max(game, CreatureStars.SizeFactor(stars));
            transform.localScale = _normal * factor;
            // If the whole creature grew, its hitbox grew along.
            if (c != null && transform != c.transform) CreatureStars.GrowCapsule(c, factor, ref _height, ref _center);
        }
    }
}
