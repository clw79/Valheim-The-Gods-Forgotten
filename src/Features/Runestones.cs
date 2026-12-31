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
    // Every runestone in the world glows rune blue instead of red. The lore stones in each biome also carry
    // the name of a forgotten god and teach you something the first time you read them. Vegvisirs (which
    // show a boss on the map) and the start temple's boss stones only turn blue.
    //
    // How it works in the game:
    //  1. Look (Runestones.Look.cs): when the game builds a location (Location.Awake), or spawns a
    //     networked stone on its own (ZNetView.Awake, e.g. Vegvisirs), we swap the red glow (glowing material,
    //     light, sparks) for rune blue.
    //  2. Which god and which skill: each stone's skill is picked from the skills that fit its biome
    //     (Axes and Run in the Meadows, Bows and Sneak in the Black Forest...). The pick comes from the
    //     world seed and the stone's position, so it is the same stone for everyone on a server. Every
    //     skill has one god, whose name is also made from the world seed.
    //  3. Reading (RuneStone.Interact): the stone no longer shows the game's lore text (HideLore); reading it
    //     just hands out the gift. The first time a character reads a stone, that skill goes up by
    //     LevelsPerStone. Every MilestoneEvery stones you read, the god of that stone grants a lasting
    //     favour: that skill learns MilestoneXpBonus % faster, forever. After ChooseAfter stones of one
    //     god, their next stone lets you choose the skill yourself (Shift + E on the stone to change it).
    //     Once its gift is yours the stone can't be read again (ReadOnce).
    //     With the SkillPoints feature on, a stone gives skill points instead of a level, so there is nothing to choose on
    //     the stone. The favours stay: practising that skill gives more experience.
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
        internal static ConfigEntry<bool> HideLore;
        internal static ConfigEntry<bool> ReadOnce;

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
                "Skill levels gained from each new stone (skills go up to 100). With [SkillPoints] on you get PointsPerRunestone skill " +
                "points instead, unless this is 0.", new AcceptableValueRange<float>(0f, 10f)));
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

            HideLore = config.Bind(Section, "HideLore", true,
                "Lore stones don't show the game's lore text: reading one only gives its god's gift. Off = the lore text " +
                "shows as well, as in the base game. Needs SkillRewards on.");
            ReadOnce = config.Bind(Section, "ReadOnce", true,
                "Once you have a stone's gift, that stone can't be read again (no [E] Read on it). Off = you can read it " +
                "again, but it gives nothing.");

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
            Plugin.Harmony.PatchAll(typeof(SweepPatch));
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

        // Only lore stones give gifts (Chris's call). Boss stones at the start temple and Vegvisirs (the stones
        // that mark a boss on your map) stay as they are, apart from turning blue.
        internal static bool Eligible(RuneStone stone)
        {
            if (stone.GetComponent<BossStone>() != null) return false;
            return string.IsNullOrEmpty(stone.m_locationName);
        }

        // Skill points a new stone gives with the settings as they are, for the Skills window.
        internal static int PointsNow
        {
            get { return Enabled.Value && SkillRewards.Value ? Rewards.PointsGift() : 0; }
        }

        // ---------------------------------------------------------------- stone patches

        [HarmonyPatch]
        private static class StonePatches
        {
            // Set when our prefix did the reading itself (or changed the choice), so the postfix leaves it alone.
            private static bool _handled;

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

            // The game's RuneStone.Interact plays the stone's sound, shows its lore text (TextViewer.ShowText) and
            // adds it to your compendium. For lore stones we take over: no lore text, just the god's gift.
            [HarmonyPatch(typeof(RuneStone), nameof(RuneStone.Interact))]
            [HarmonyPrefix]
            private static bool BeforeRead(RuneStone __instance, Humanoid character, bool hold, bool alt, ref bool __result)
            {
                _handled = false;
                if (hold || character == null || character != Player.m_localPlayer) return true;
                if (!SkillRewards.Value || !Eligible(__instance)) return true;
                Player p = (Player)character;

                // A stone whose gift you already have can't be read again: nothing happens.
                if (ReadOnce.Value && Rewards.IsRead(__instance, p))
                {
                    _handled = true;
                    __result = false;
                    return false;
                }

                // Shift + E on a choice stone changes the skill it will raise, instead of reading it.
                if (alt && Rewards.CycleChoice(__instance, p))
                {
                    _handled = true;
                    __result = true;
                    return false;
                }

                if (!HideLore.Value) return true;   // the game shows its lore text, then the postfix gives the gift

                // Read it our way: the stone's sound and the gift, but no lore text.
                _handled = true;
                __result = false;
                if (__instance.m_interactionSound != null)
                    UnityEngine.Object.Instantiate(__instance.m_interactionSound, __instance.transform);
                try { Rewards.Read(__instance, p); }
                catch (Exception ex) { Plugin.Log.LogWarning("Runestones: reward failed: " + ex); }
                return false;
            }

            // After the game's own reading (HideLore off): hand out the god's gift.
            [HarmonyPatch(typeof(RuneStone), nameof(RuneStone.Interact))]
            [HarmonyPostfix]
            private static void AfterRead(RuneStone __instance, Humanoid character, bool hold)
            {
                if (_handled) { _handled = false; return; }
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
