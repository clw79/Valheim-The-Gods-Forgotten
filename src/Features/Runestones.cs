using System;
using System.Collections.Generic;
using System.Text;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: runestones belong to the forgotten gods.
    //
    // Every runestone in the world (the lore stones in each biome, and the Vegvisirs that show a boss
    // on the map) now carries the name of a forgotten god, glows rune blue instead of red, and teaches
    // you something the first time you read it.
    //
    // How it works in the game:
    //  1. Look (Runestones.Look.cs): when the game builds a location (Location.Awake), we find its
    //     runestones and swap the red glow (glowing material, light, sparks) for rune blue.
    //  2. Which god and which skill: each stone's skill is picked from the skills that fit its biome
    //     (Axes and Run in the Meadows, Bows and Sneak in the Black Forest...). The pick comes from the
    //     world seed and the stone's position, so it is the same stone for everyone on a server. Every
    //     skill has one god, whose name is also made from the world seed.
    //  3. Reading (RuneStone.Interact): the first time a character reads a stone, that skill goes up by
    //     LevelsPerStone. Every MilestoneEvery stones you read, the god of that stone grants a lasting
    //     favour: that skill learns MilestoneXpBonus % faster, forever. After ChooseAfter stones of one
    //     god, their next stone lets you choose the skill yourself (Shift + E on the stone to change it).
    //  4. What each character has read is saved in the character file (Player.m_customData), so every
    //     stone pays out once per character, on any world or server.
    //
    // Only the player needs the mod (skills live on the player's side), not the server.
    [Feature(310)]
    internal static partial class Runestones
    {
        private const string Section = "Runestones";

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<bool> BlueGlow;
        internal static ConfigEntry<Color> GlowColor;
        internal static ConfigEntry<bool> GodNames;
        internal static ConfigEntry<bool> SkillRewards;
        internal static ConfigEntry<float> LevelsPerStone;
        internal static ConfigEntry<int> MilestoneEvery;
        internal static ConfigEntry<float> MilestoneXpBonus;
        internal static ConfigEntry<float> MaxXpBonus;
        internal static ConfigEntry<int> ChooseAfter;
        internal static ConfigEntry<bool> IncludeVegvisirs;
        internal static ConfigEntry<bool> IncludeTempleStones;

        // Skills each biome's stones can teach (names as in Valheim's skill list).
        private static readonly Dictionary<Heightmap.Biome, ConfigEntry<string>> _biomeSkills =
            new Dictionary<Heightmap.Biome, ConfigEntry<string>>();
        private static ConfigEntry<string> _otherSkills;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Runestones belong to the forgotten gods: each one has a god's name, glows rune blue and raises a skill the " +
                "first time you read it. Only the player needs this, not the server.");
            BlueGlow = config.Bind(Section, "BlueGlow", true,
                "Runestones glow in GlowColor instead of red (the runes, their light and sparks). Takes effect for stones " +
                "that load after the change (walk away and come back).");
            GlowColor = config.Bind(Section, "GlowColor", new Color(0.47f, 0.86f, 1f, 1f),
                "Runestone glow colour, as a hex code RRGGBBAA. Default 78DBFFFF is the mod's rune blue.");
            GodNames = config.Bind(Section, "GodNames", true,
                "Show the stone's god and what it teaches when you look at it.");
            SkillRewards = config.Bind(Section, "SkillRewards", true,
                "Reading a runestone for the first time raises a skill. Each stone pays out once per character.");
            LevelsPerStone = config.Bind(Section, "LevelsPerStone", 1f, new ConfigDescription(
                "Skill levels gained from each new stone (skills go up to 100).", new AcceptableValueRange<float>(0f, 10f)));
            MilestoneEvery = config.Bind(Section, "MilestoneEvery", 5, new ConfigDescription(
                "Every this many stones read, the god of that stone grants a lasting favour (faster learning of that skill). 0 = off.",
                new AcceptableValueRange<int>(0, 100)));
            MilestoneXpBonus = config.Bind(Section, "MilestoneXpBonus", 5f, new ConfigDescription(
                "How much faster (in %) a favoured skill learns, per favour.", new AcceptableValueRange<float>(0f, 100f)));
            MaxXpBonus = config.Bind(Section, "MaxXpBonus", 25f, new ConfigDescription(
                "Most a single skill can be favoured, in % faster learning.", new AcceptableValueRange<float>(0f, 500f)));
            ChooseAfter = config.Bind(Section, "ChooseAfter", 3, new ConfigDescription(
                "After reading this many stones of one god, their next stone lets you choose which skill to raise " +
                "(Shift + E on the stone changes it). Then the count starts again. 0 = off.",
                new AcceptableValueRange<int>(0, 50)));
            IncludeVegvisirs = config.Bind(Section, "IncludeVegvisirs", true,
                "Vegvisirs (the stones that mark a boss on your map) also give rewards.");
            IncludeTempleStones = config.Bind(Section, "IncludeTempleStones", false,
                "The boss stones at the start temple also give rewards (they are all in one place, so off by default).");

            BindBiome(config, Heightmap.Biome.Meadows, "Axes, WoodCutting, Run, Jump, Clubs, Unarmed");
            BindBiome(config, Heightmap.Biome.BlackForest, "Bows, Sneak, Knives, Pickaxes, WoodCutting, Cooking");
            BindBiome(config, Heightmap.Biome.Swamp, "Blocking, Clubs, Spears, Swim, Pickaxes");
            BindBiome(config, Heightmap.Biome.Mountain, "Polearms, Run, Jump, Blocking, Bows, Crafting");
            BindBiome(config, Heightmap.Biome.Plains, "Swords, Spears, Polearms, Dodge, Farming, Ride");
            BindBiome(config, Heightmap.Biome.Mistlands, "ElementalMagic, BloodMagic, Crossbows, Dodge, Sneak");
            BindBiome(config, Heightmap.Biome.AshLands, "ElementalMagic, BloodMagic, Swords, Crossbows, Blocking");
            BindBiome(config, Heightmap.Biome.DeepNorth, "Polearms, Run, Swim, Fishing, Unarmed");
            BindBiome(config, Heightmap.Biome.Ocean, "Swim, Fishing, Sneak");
            _otherSkills = config.Bind(Section + ".Skills", "Other",
                "Swords, Axes, Bows, Blocking, Run, Jump, Sneak", "Skills taught by stones in any other biome (modded biomes).");

            if (!Enabled.Value) return;
            Plugin.Harmony.PatchAll(typeof(LookPatches));
            Plugin.Harmony.PatchAll(typeof(StonePatches));
            Plugin.Harmony.PatchAll(typeof(XpPatch));
            Plugin.Harmony.PatchAll(typeof(CommandPatch));
        }

        private static void BindBiome(ConfigFile config, Heightmap.Biome biome, string skills)
        {
            ConfigEntry<string> e = config.Bind(Section + ".Skills", biome.ToString(), skills,
                "Skills taught by runestones in the " + biome + ", picked at random per stone. Use Valheim's skill names: " +
                "Swords, Knives, Clubs, Polearms, Spears, Blocking, Axes, Bows, Crossbows, ElementalMagic, BloodMagic, Unarmed, " +
                "Pickaxes, WoodCutting, Jump, Sneak, Run, Swim, Fishing, Cooking, Farming, Crafting, Dodge, Ride.");
            e.SettingChanged += (s, a) => _skillLists.Clear();
            _biomeSkills[biome] = e;
        }

        // ---------------------------------------------------------------- gods and skills

        private static readonly Dictionary<Heightmap.Biome, List<Skills.SkillType>> _skillLists =
            new Dictionary<Heightmap.Biome, List<Skills.SkillType>>();

        private static List<Skills.SkillType> SkillsFor(Heightmap.Biome biome)
        {
            List<Skills.SkillType> list;
            if (_skillLists.TryGetValue(biome, out list)) return list;
            ConfigEntry<string> e;
            string text = _biomeSkills.TryGetValue(biome, out e) ? e.Value : _otherSkills.Value;
            list = ParseSkills(text);
            if (list.Count == 0) list = ParseSkills(_otherSkills.Value);
            if (list.Count == 0) list.Add(Skills.SkillType.Run);
            _skillLists[biome] = list;
            return list;
        }

        private static List<Skills.SkillType> ParseSkills(string text)
        {
            var list = new List<Skills.SkillType>();
            foreach (string part in (text ?? "").Split(','))
            {
                string name = part.Trim();
                if (name.Length == 0) continue;
                try
                {
                    var t = (Skills.SkillType)Enum.Parse(typeof(Skills.SkillType), name, true);
                    if (t != Skills.SkillType.None && t != Skills.SkillType.All && !list.Contains(t)) list.Add(t);
                }
                catch (ArgumentException) { Plugin.Log.LogWarning("Runestones: unknown skill '" + name + "' in config, skipped."); }
            }
            return list;
        }

        private static int WorldSeed()
        {
            return WorldGenerator.instance != null && WorldGenerator.instance.m_world != null ? WorldGenerator.instance.m_world.m_seed : 0;
        }

        // A stable mixed number from a few whole numbers (same input, same answer, on every PC).
        private static int Hash(int a, int b, int c)
        {
            unchecked
            {
                uint h = 2166136261u;
                h = (h ^ (uint)a) * 16777619u;
                h = (h ^ (uint)b) * 16777619u;
                h = (h ^ (uint)c) * 16777619u;
                h ^= h >> 13; h *= 0x5bd1e995u; h ^= h >> 15;
                return (int)(h & 0x7fffffff);
            }
        }

        // A stone is known by its position, rounded to whole metres. Location stones are placed when the world
        // is made, so this never changes.
        internal static string StoneKey(RuneStone stone)
        {
            Vector3 p = stone.transform.position;
            return Mathf.RoundToInt(p.x) + "," + Mathf.RoundToInt(p.z);
        }

        // The skill a stone teaches: one of its biome's skills, picked from the world seed and the position.
        internal static Skills.SkillType StoneSkill(RuneStone stone)
        {
            Vector3 p = stone.transform.position;
            Heightmap.Biome biome = WorldGenerator.instance != null ? WorldGenerator.instance.GetBiome(p) : Heightmap.Biome.Meadows;
            List<Skills.SkillType> list = SkillsFor(biome);
            return list[Hash(WorldSeed(), Mathf.RoundToInt(p.x), Mathf.RoundToInt(p.z)) % list.Count];
        }

        private static readonly string[] NameStarts =
            { "Hra", "Vál", "Ygg", "Thrú", "Bra", "Gul", "Ey", "Hjal", "Mó", "Ska", "Ulf", "Ví", "Dra", "Sig", "Ormr", "Hel", "Kví", "Ás", "Rúng", "Fjal" };
        private static readonly string[] NameMiddles = { "", "", "", "ka", "ri", "va", "the", "lo", "dí" };
        private static readonly string[] NameEnds =
            { "fnir", "dis", "rún", "gar", "mund", "vald", "grim", "dur", "leif", "nir", "rik", "hild", "geir", "vör", "bjorn", "ulf" };

        // The god of a skill on this world: a made-up Norse-sounding name (from the world seed) and a title.
        internal static string GodName(Skills.SkillType skill)
        {
            int h = Hash(WorldSeed(), (int)skill, 7919);
            string name = NameStarts[h % NameStarts.Length] + NameMiddles[(h / 31) % NameMiddles.Length] + NameEnds[(h / 977) % NameEnds.Length];
            return name;
        }

        internal static string GodTitle(Skills.SkillType skill)
        {
            switch (skill)
            {
                case Skills.SkillType.Swords: return "Lord of Blades";
                case Skills.SkillType.Knives: return "the Silent Knife";
                case Skills.SkillType.Clubs: return "the Bone Breaker";
                case Skills.SkillType.Polearms: return "Warden of the Long Reach";
                case Skills.SkillType.Spears: return "the Far Thrower";
                case Skills.SkillType.Blocking: return "the Unbroken Shield";
                case Skills.SkillType.Axes: return "Keeper of Axes";
                case Skills.SkillType.Bows: return "Mistress of the Hunt";
                case Skills.SkillType.Crossbows: return "the Iron String";
                case Skills.SkillType.ElementalMagic: return "Caller of Storms";
                case Skills.SkillType.BloodMagic: return "Drinker of Blood";
                case Skills.SkillType.Unarmed: return "the Bare Fist";
                case Skills.SkillType.Pickaxes: return "Delver of Stone";
                case Skills.SkillType.WoodCutting: return "Feller of Trees";
                case Skills.SkillType.Jump: return "the Leaper";
                case Skills.SkillType.Sneak: return "Walker in Shadow";
                case Skills.SkillType.Run: return "the Swift";
                case Skills.SkillType.Swim: return "Daughter of the Waves";
                case Skills.SkillType.Fishing: return "the Patient Line";
                case Skills.SkillType.Cooking: return "Keeper of the Hearth";
                case Skills.SkillType.Farming: return "Mother of the Field";
                case Skills.SkillType.Crafting: return "the Smith";
                case Skills.SkillType.Dodge: return "the Untouched";
                case Skills.SkillType.Ride: return "Tamer of Beasts";
                default: return "the Forgotten";
            }
        }

        internal static string SkillName(Skills.SkillType skill)
        {
            return Localization.instance != null ? Localization.instance.Localize("$skill_" + skill.ToString().ToLowerInvariant()) : skill.ToString();
        }

        internal static string BlueHex()
        {
            return ColorUtility.ToHtmlStringRGB(GlowColor.Value);
        }

        // Stones that take part: lore stones always, Vegvisirs and start-temple stones if switched on.
        internal static bool Eligible(RuneStone stone)
        {
            if (stone.GetComponent<BossStone>() != null) return IncludeTempleStones.Value;
            if (!string.IsNullOrEmpty(stone.m_locationName)) return IncludeVegvisirs.Value;
            return true;
        }

        // ---------------------------------------------------------------- stone patches

        [HarmonyPatch]
        private static class StonePatches
        {
            // Set when the prefix handled Shift + E, so the postfix doesn't count it as reading.
            private static bool _changedChoice;

            // Looking at a stone: its god, its gift and how to read it.
            [HarmonyPatch(typeof(RuneStone), nameof(RuneStone.GetHoverText))]
            [HarmonyPostfix]
            private static void HoverText(RuneStone __instance, ref string __result)
            {
                Look.Apply(__instance);   // catches stones that didn't come from a location
                if (!GodNames.Value || !Eligible(__instance)) return;
                try { __result = Rewards.HoverText(__instance, __result); }
                catch (Exception ex) { Plugin.Log.LogWarning("Runestones: hover text failed: " + ex.Message); }
            }

            // Shift + E on a choice stone changes the skill it will raise, instead of reading it.
            [HarmonyPatch(typeof(RuneStone), nameof(RuneStone.Interact))]
            [HarmonyPrefix]
            private static bool BeforeRead(RuneStone __instance, Humanoid character, bool hold, bool alt, ref bool __result)
            {
                if (hold || !alt || character != Player.m_localPlayer) return true;
                if (!SkillRewards.Value || !Eligible(__instance)) return true;
                if (!Rewards.CycleChoice(__instance, (Player)character)) return true;
                _changedChoice = true;
                __result = true;
                return false;
            }

            // Reading a stone (after the game has shown its text): hand out the god's gift.
            [HarmonyPatch(typeof(RuneStone), nameof(RuneStone.Interact))]
            [HarmonyPostfix]
            private static void AfterRead(RuneStone __instance, Humanoid character, bool hold)
            {
                if (_changedChoice) { _changedChoice = false; return; }
                if (hold || character == null || character != Player.m_localPlayer) return;
                if (!SkillRewards.Value || !Eligible(__instance)) return;
                try { Rewards.Read(__instance, (Player)character); }
                catch (Exception ex) { Plugin.Log.LogWarning("Runestones: reward failed: " + ex); }
            }
        }

        // ---------------------------------------------------------------- console command

        [HarmonyPatch]
        private static class CommandPatch
        {
            [HarmonyPatch(typeof(Terminal), "InitTerminal")]
            [HarmonyPostfix]
            private static void AddCommand()
            {
                new Terminal.ConsoleCommand("tgf_runestones",
                    "[info|reset|look] The Gods Forgotten runestones: what you have read, forget it all (testing), or describe the nearest stone's look",
                    RunCommand, isCheat: true);
            }
        }

        private static void RunCommand(Terminal.ConsoleEventArgs args)
        {
            string sub = args.Length > 1 ? args[1].ToLowerInvariant() : "info";
            Terminal t = args.Context;
            Player p = Player.m_localPlayer;
            if (p == null) { t.AddString("Runestones: no player."); return; }
            switch (sub)
            {
                case "info":
                    t.AddString(Rewards.Summary(p));
                    break;
                case "reset":
                    Rewards.Reset(p);
                    t.AddString("Runestones: this character has forgotten every stone and favour (skill levels are kept).");
                    break;
                case "look":
                    t.AddString(Look.Describe(p.transform.position));
                    break;
                default:
                    t.AddString("Use: tgf_runestones info | reset | look");
                    break;
            }
        }
    }
}
