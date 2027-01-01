using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: creatures with up to 5 stars. Grown out of Realms Reforged's creature stars.
    //
    // How the game gives stars: three things spawn creatures, and each rolls the level itself (stars = level - 1),
    // then calls Character.SetLevel:
    //  - SpawnSystem.Spawn        normal world spawns and raids
    //  - CreatureSpawner.Spawn    fixed spots in dungeons, camps and villages
    //  - SpawnArea.SpawnOne       nests and bone piles
    // The game stops at 2 stars. Bosses, and the helpers a boss calls in, are made by other functions, so hooking only
    // these three leaves them alone. We check Character.IsBoss() as well.
    //
    // What we do: before a spawner runs we note what it is about to do, Character.Awake tells us which creature came out
    // of it, and once the spawner is done we roll the stars again with our own limit and chance:
    //  - Limit: 2 stars at first, one more for every BossesPerStar bosses beaten in this world, up to MaxStars.
    //  - Chance per star: CenterChance in the middle of the map, rising in a straight line to EdgeChance at EdgeDistance.
    //
    // This file: settings and the roll. .Stats.cs: health, damage, loot and size. .Gear.cs: tiered gear.
    // .Powers.cs: the ten powers. .Hud.cs: the blue stars. .Command.cs: tgf_star, for testing.
    [Feature(970)]
    internal static partial class CreatureStars
    {
        internal const string Section = "CreatureStars";

        // The game's own top: 2 stars is level 3.
        internal const int GameMaxLevel = 3;

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<int> MaxStars;
        internal static ConfigEntry<int> BossesPerStar;
        internal static ConfigEntry<string> BossKeys;
        internal static ConfigEntry<float> CenterChance;
        internal static ConfigEntry<float> EdgeChance;
        internal static ConfigEntry<float> EdgeDistance;
        internal static ConfigEntry<bool> AllCreatures;
        internal static ConfigEntry<int> AreaStars;
        internal static ConfigEntry<int> AreaCount;
        internal static ConfigEntry<float> AreaRadius;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Creatures can have more than the game's 2 stars, with their own strength, loot, size and powers. " +
                "Bosses never get stars or powers. In multiplayer every player needs the mod with the same settings.");
            MaxStars = config.Bind(Section, "MaxStars", 5, new ConfigDescription(
                "The most stars a creature can ever have. BossesPerStar decides how fast the world gets there.",
                new AcceptableValueRange<int>(2, 10)));
            BossesPerStar = config.Bind(Section, "BossesPerStar", 2, new ConfigDescription(
                "The limit starts at the game's 2 stars and goes up by one each time this many bosses are beaten. With 2: " +
                "3 stars after two bosses, 4 after four, 5 after six. 0 = MaxStars from the start.",
                new AcceptableValueRange<int>(0, 8)));
            BossKeys = config.Bind(Section, "BossKeys",
                "defeated_eikthyr, defeated_gdking, defeated_bonemass, defeated_dragon, defeated_goblinking, " +
                "defeated_queen, defeated_fader, defeated_frozenking",
                "The marks the game leaves on a world when a boss is beaten. Each one found counts as one boss.");
            CenterChance = config.Bind(Section, "CenterChance", 10f, new ConfigDescription(
                "% chance for each star in the middle of the map (the game's own is 10 everywhere).",
                new AcceptableValueRange<float>(0f, 100f)));
            EdgeChance = config.Bind(Section, "EdgeChance", 40f, new ConfigDescription(
                "% chance for each star at the edge of the map. In between, the chance rises with the distance.",
                new AcceptableValueRange<float>(0f, 100f)));
            EdgeDistance = config.Bind(Section, "EdgeDistance", 10000f, new ConfigDescription(
                "How far from the middle of the map EdgeChance is reached, in metres. The map's edge is at about 10000.",
                new AcceptableValueRange<float>(500f, 50000f)));
            AllCreatures = config.Bind(Section, "AllCreatures", true,
                "Creatures the game never gives stars, such as deer, can have them too.");
            AreaStars = config.Bind(Section, "AreaStars", 5, new ConfigDescription(
                "Creatures with this many stars or more are kept apart: see AreaCount.", new AcceptableValueRange<int>(3, 10)));
            AreaCount = config.Bind(Section, "AreaCount", 1, new ConfigDescription(
                "At most this many creatures with AreaStars or more stars within AreaRadius of each other. When the area is " +
                "full, a new one gets one star less than AreaStars. 0 = no limit.", new AcceptableValueRange<int>(0, 50)));
            AreaRadius = config.Bind(Section, "AreaRadius", 80f, new ConfigDescription(
                "The size of that area, in metres.", new AcceptableValueRange<float>(10f, 500f)));

            BindStats(config);
            BindGear(config);
            BindPowers(config);
            BindHud(config);

            Plugin.Harmony.PatchAll(typeof(WorldSpawnPatch));
            Plugin.Harmony.PatchAll(typeof(FixedSpawnPatch));
            Plugin.Harmony.PatchAll(typeof(NestSpawnPatch));
            Plugin.Harmony.PatchAll(typeof(NestPickPatch));
            Plugin.Harmony.PatchAll(typeof(AwakePatch));
            PatchStats();
            Plugin.Harmony.PatchAll(typeof(DeathPatch));
            PatchPowers();
            PatchHud();
            Plugin.Harmony.PatchAll(typeof(CommandPatch));
        }

        // ---------------------------------------------------------------- who counts

        private static readonly AccessTools.FieldRef<Character, ZNetView> View =
            AccessTools.FieldRefAccess<Character, ZNetView>("m_nview");

        internal static int Stars(Character c) { return c == null ? 0 : Mathf.Max(0, c.GetLevel() - 1); }

        // Wild creatures: these can roll stars, have powers and drop gear.
        internal static bool Wild(Character c)
        {
            return c != null && !c.IsPlayer() && !c.IsBoss() && !c.IsTamed();
        }

        // Creatures whose stars use our numbers for health, damage, loot and size. A tamed boar keeps the numbers it had
        // in the wild. Creatures you summon with a staff are left out: their level comes from your skill.
        internal static bool OurNumbers(Character c)
        {
            if (!Enabled.Value || c == null || c.IsPlayer() || c.IsBoss()) return false;
            Tameable tame = c.GetComponent<Tameable>();
            return tame == null || (tame.m_unsummonDistance <= 0f && tame.m_unsummonOnOwnerLogoutSeconds <= 0f);
        }

        // ---------------------------------------------------------------- the spawners

        private class Spawning
        {
            public int MinLevel = 1;
            public int MaxLevel = 1;
            public float GameChance = 10f;  // the spawner's own chance per star
            public bool NoStars;            // the game says: no stars at this spot
            public Character Creature;
        }

        // The spawn that is running now. Spawners never run inside each other, so one is enough.
        private static Spawning s_spawning;

        private static void Finish()
        {
            Spawning s = s_spawning;
            s_spawning = null;
            if (s == null || s.Creature == null) return;
            try { Roll(s); }
            catch (Exception ex) { Plugin.Log.LogWarning("CreatureStars: could not roll stars: " + ex.Message); }
        }

        [HarmonyPatch(typeof(SpawnSystem), "Spawn")]
        private static class WorldSpawnPatch
        {
            private static void Prefix(SpawnSystem.SpawnData critter, Vector3 spawnPoint)
            {
                s_spawning = null;
                if (!Enabled.Value || critter == null) return;
                s_spawning = new Spawning
                {
                    MinLevel = critter.m_minLevel,
                    MaxLevel = critter.m_maxLevel,
                    GameChance = critter.m_overrideLevelupChance > 0f ? critter.m_overrideLevelupChance : 10f,
                    // Some creatures only get stars away from the middle of the map.
                    NoStars = critter.m_levelUpMinCenterDistance > 0f && spawnPoint.magnitude <= critter.m_levelUpMinCenterDistance
                };
            }

            private static void Postfix() { Finish(); }
            private static void Finalizer() { s_spawning = null; }
        }

        [HarmonyPatch(typeof(CreatureSpawner), "Spawn", new Type[0])]
        private static class FixedSpawnPatch
        {
            private static readonly AccessTools.FieldRef<CreatureSpawner, Location> Place =
                AccessTools.FieldRefAccess<CreatureSpawner, Location>("m_location");

            private static void Prefix(CreatureSpawner __instance)
            {
                s_spawning = null;
                if (!Enabled.Value) return;
                var s = new Spawning
                {
                    MinLevel = __instance.m_minLevel,
                    MaxLevel = __instance.m_maxLevel,
                    GameChance = __instance.m_levelupChance
                };
                // A place (a camp, a crypt) can have its own rules for the creatures in it, exactly as in the game's code.
                Location place = Place(__instance);
                if (place != null && !place.m_excludeEnemyLevelOverrideGroups.Contains(__instance.m_spawnGroupID))
                {
                    if (place.m_enemyMinLevelOverride >= 0) s.MinLevel = place.m_enemyMinLevelOverride;
                    if (place.m_enemyMaxLevelOverride >= 0) s.MaxLevel = place.m_enemyMaxLevelOverride;
                    if (place.m_enemyLevelUpOverride >= 0f) s.GameChance = place.m_enemyLevelUpOverride;
                }
                s_spawning = s;
            }

            private static void Postfix() { Finish(); }
            private static void Finalizer() { s_spawning = null; }
        }

        [HarmonyPatch(typeof(SpawnArea), "SpawnOne")]
        private static class NestSpawnPatch
        {
            private static void Prefix(SpawnArea __instance)
            {
                s_spawning = Enabled.Value ? new Spawning { GameChance = __instance.m_levelupChance } : null;
            }

            private static void Postfix() { Finish(); }
            private static void Finalizer() { s_spawning = null; }
        }

        // A nest picks its creature inside SpawnOne; this tells us which one it picked.
        [HarmonyPatch(typeof(SpawnArea), "SelectWeightedPrefab")]
        private static class NestPickPatch
        {
            private static void Postfix(SpawnArea.SpawnData __result)
            {
                if (s_spawning == null || __result == null) return;
                s_spawning.MinLevel = __result.m_minLevel;
                s_spawning.MaxLevel = __result.m_maxLevel;
            }
        }

        [HarmonyPatch(typeof(Character), "Awake")]
        private static class AwakePatch
        {
            private static void Postfix(Character __instance)
            {
                if (s_spawning != null && s_spawning.Creature == null) s_spawning.Creature = __instance;
                // Also for creatures loaded from the save or sent by another player: size and power.
                if (Enabled.Value) SetUp(__instance);
            }
        }

        // ---------------------------------------------------------------- the roll

        private static void Roll(Spawning s)
        {
            Character c = s.Creature;
            if (c.IsPlayer() || c.IsTamed()) return;
            ZNetView view = View(c);
            if (view == null || !view.IsValid() || !view.IsOwner()) return;

            // Bosses never have stars, whatever spawned them.
            if (c.IsBoss())
            {
                if (c.GetLevel() > 1) c.SetLevel(1);
                return;
            }
            if (s.NoStars || (s.MaxLevel <= 1 && !AllCreatures.Value)) return;

            Vector3 pos = c.transform.position;
            // Some places in the game always have stronger creatures. Their minimum stays, even above our limits.
            int level = RollLevel(s.MinLevel, StarLimit() + 1, ChancePerStar(pos, s.GameChance));
            if (AreaCount.Value > 0 && level - 1 >= AreaStars.Value && level > s.MinLevel && AreaIsFull(c, pos))
                level = Mathf.Max(s.MinLevel, AreaStars.Value);  // level = stars + 1, so this is one star less

            if (level != c.GetLevel()) c.SetLevel(level);
            RollPower(c);
            SetUp(c);
        }

        // One star at a time, until a roll fails or the limit is reached.
        private static int RollLevel(int min, int max, float chance)
        {
            int level = Mathf.Max(1, min);
            while (level < max && UnityEngine.Random.Range(0f, 100f) < chance) level++;
            return level;
        }

        // The distance chance, or the spawner's own if that is higher (nests, for example). The game's function adds the
        // world's settings to it: the enemy level rate, the world level and the kind of land.
        private static float ChancePerStar(Vector3 pos, float gameChance)
        {
            float chance = Mathf.Max(DistanceChance(pos), gameChance);
            return chance <= 0f ? 0f : SpawnSystem.GetLevelUpChance(pos, chance);
        }

        internal static float DistanceChance(Vector3 pos)
        {
            float far = Mathf.Sqrt(pos.x * pos.x + pos.z * pos.z) / EdgeDistance.Value;
            return Mathf.Lerp(CenterChance.Value, EdgeChance.Value, far);
        }

        // The most stars a creature can have in this world right now.
        internal static int StarLimit()
        {
            if (BossesPerStar.Value <= 0) return MaxStars.Value;
            return Mathf.Min(MaxStars.Value, GameMaxLevel - 1 + BossesBeaten() / BossesPerStar.Value);
        }

        internal static int BossesBeaten()
        {
            if (ZoneSystem.instance == null) return 0;
            int beaten = 0;
            foreach (string part in BossKeys.Value.Split(','))
            {
                string key = part.Trim();
                if (key.Length > 0 && ZoneSystem.instance.GetGlobalKey(key)) beaten++;
            }
            return beaten;
        }

        private static bool AreaIsFull(Character self, Vector3 pos)
        {
            float reach = AreaRadius.Value * AreaRadius.Value;
            int count = 0;
            foreach (Character other in Character.GetAllCharacters())
            {
                if (other == null || other == self || Stars(other) < AreaStars.Value || !Wild(other) || other.IsDead()) continue;
                if ((other.transform.position - pos).sqrMagnitude <= reach && ++count >= AreaCount.Value) return true;
            }
            return false;
        }
    }
}
