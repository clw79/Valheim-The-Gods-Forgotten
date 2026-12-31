using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: experience and skill points instead of skills that rise by themselves.
    //
    // In the normal game every skill grows by doing that one thing: Skills.RaiseSkill is called each time you hit, chop,
    // run or cook. Here everything you do fills ONE experience bar. A full bar is a skill point, and you choose which skill
    // it goes into. A runestone gives a point as well, instead of raising a skill it picks for you.
    //
    //  - SkillPoints.cs          settings, the saved purse (experience and points), what a rank costs, buying ranks.
    //  - SkillPoints.Sources.cs  what gives experience: the hooks into the game.
    //  - SkillPointsWindow.cs    the Skills window, which opens instead of the game's own list.
    //
    // The skills themselves stay the game's own (0 to 100, same effects, same save data). We only change how they go up, so
    // a character keeps every rank it had, and switching this off gives the normal game back with the ranks you have then.
    // Only the player needs it, not the server: skills live in the character file, and so does the purse.
    [Feature(980)]
    internal static partial class SkillPoints
    {
        private const string Section = "SkillPoints";
        private const string PurseKey = "TGF.SkillPoints.Purse";   // "1;experience;points;earned;spent" in Player.m_customData

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<bool> SkillsRiseFromUse;
        internal static ConfigEntry<KeyCode> OpenKey;
        internal static ConfigEntry<bool> ReplaceSkillsWindow;
        internal static ConfigEntry<float> WindowScale;
        internal static ConfigEntry<float> XpPerPoint;
        internal static ConfigEntry<int> PointsPerRunestone;
        internal static ConfigEntry<int> LowUntil, MiddleUntil;
        internal static ConfigEntry<int> LowCost, MiddleCost, HighCost;

        private static readonly AccessTools.FieldRef<Skills, bool> UseSkillCap = AccessTools.FieldRefAccess<Skills, bool>("m_useSkillCap");
        private static readonly AccessTools.FieldRef<Skills, Player> SkillsPlayer = AccessTools.FieldRefAccess<Skills, Player>("m_player");
        private static readonly Func<Skills, Skills.SkillType, Skills.Skill> GetSkill =
            AccessTools.MethodDelegate<Func<Skills, Skills.SkillType, Skills.Skill>>(AccessTools.Method(typeof(Skills), "GetSkill"));

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Everything you do gives experience, a full bar gives a skill point, and you choose which skill it goes into. " +
                "Ranks you already have stay. Off = skills work as in the normal game, and saved points wait until you turn it on again.");
            SkillsRiseFromUse = config.Bind(Section, "SkillsRiseFromUse", false,
                "Skills also still go up by using them, as in the normal game, on top of the points.");
            OpenKey = config.Bind(Section, "OpenKey", KeyCode.N,
                "Opens and closes the Skills window. The Skills button in the inventory opens it too. None = no key.");
            ReplaceSkillsWindow = config.Bind(Section, "ReplaceSkillsWindow", true,
                "The Skills button in the inventory opens this window instead of the game's own list.");
            WindowScale = config.Bind(Section, "WindowScale", 1f, new ConfigDescription(
                "Size of the window. It always shrinks to fit the screen.", new AcceptableValueRange<float>(0.5f, 1.5f)));
            XpPerPoint = config.Bind(Section, "XpPerPoint", 100f, new ConfigDescription(
                "Experience needed for one skill point.", new AcceptableValueRange<float>(10f, 10000f)));
            PointsPerRunestone = config.Bind(Section, "PointsPerRunestone", 1, new ConfigDescription(
                "Skill points for reading a new runestone, instead of a level in a set skill. Needs SkillRewards on in [Runestones].",
                new AcceptableValueRange<int>(0, 10)));

            LowUntil = config.Bind(Section + ".Cost", "LowUntil", 30, new ConfigDescription(
                "Ranks up to this one cost LowCost points each.", new AcceptableValueRange<int>(0, 100)));
            MiddleUntil = config.Bind(Section + ".Cost", "MiddleUntil", 60, new ConfigDescription(
                "Ranks above LowUntil up to this one cost MiddleCost points each. Ranks above it cost HighCost.",
                new AcceptableValueRange<int>(0, 100)));
            LowCost = BindCost(config, "LowCost", 1);
            MiddleCost = BindCost(config, "MiddleCost", 2);
            HighCost = BindCost(config, "HighCost", 3);
            BindSources(config);

            Plugin.Harmony.PatchAll(typeof(SourcePatches));
            Plugin.Harmony.PatchAll(typeof(WindowPatches));
            Plugin.Harmony.PatchAll(typeof(CommandPatch));
        }

        private static ConfigEntry<int> BindCost(ConfigFile config, string name, int value)
        {
            return config.Bind(Section + ".Cost", name, value, new ConfigDescription(
                "Points for one rank in this part of the scale.", new AcceptableValueRange<int>(1, 50)));
        }

        // Runestones ask this: do stones give points now?
        internal static bool Active { get { return Enabled != null && Enabled.Value; } }

        // ---------------------------------------------------------------- the purse

        internal struct Purse
        {
            public float Xp;       // towards the next point
            public int Points;     // not spent yet
            public int Earned;     // points ever earned, and
            public int Spent;      // ever spent: only for show
        }

        // Read from the character's own saved notes every time, so a respawn or another character can never mix them up.
        internal static Purse Read(Player p)
        {
            var purse = new Purse();
            string text;
            if (p == null || !p.m_customData.TryGetValue(PurseKey, out text)) return purse;
            string[] part = (text ?? "").Split(';');
            float xp;
            int points, earned, spent;
            CultureInfo plain = CultureInfo.InvariantCulture;
            // The 1 in front is the version of this text. A newer one is not ours to change.
            if (part.Length >= 5 && part[0] == "1" && float.TryParse(part[1], NumberStyles.Float, plain, out xp) && IsNumber(xp) &&
                int.TryParse(part[2], NumberStyles.Integer, plain, out points) &&
                int.TryParse(part[3], NumberStyles.Integer, plain, out earned) &&
                int.TryParse(part[4], NumberStyles.Integer, plain, out spent))
            {
                purse.Xp = Mathf.Max(0f, xp);
                purse.Points = Mathf.Max(0, points);
                purse.Earned = Mathf.Max(0, earned);
                purse.Spent = Mathf.Max(0, spent);
                return purse;
            }
            // Unreadable: start a new one, but keep the old text so it can still be repaired by hand.
            Plugin.Log.LogError("SkillPoints: this character's saved points can't be read (\"" + text + "\"). Kept as " + PurseKey + ".Broken.");
            p.m_customData[PurseKey + ".Broken"] = text ?? "";
            p.m_customData.Remove(PurseKey);
            return purse;
        }

        private static void Write(Player p, Purse purse)
        {
            CultureInfo plain = CultureInfo.InvariantCulture;
            p.m_customData[PurseKey] = "1;" + purse.Xp.ToString("0.###", plain) + ";" + purse.Points.ToString(plain) + ";" +
                purse.Earned.ToString(plain) + ";" + purse.Spent.ToString(plain);
        }

        private static bool IsNumber(float f) { return !float.IsNaN(f) && !float.IsInfinity(f); }

        // Adds experience, and turns every full bar into a point. "why" is shown for the bigger amounts.
        internal static void AddXp(Player p, float amount, string why)
        {
            if (p == null || !IsNumber(amount) || amount <= 0f) return;
            Purse purse = Read(p);
            float full = XpPerPoint.Value;
            // If a point was made cheaper in the settings, what is already in the bar must not turn into points by itself.
            if (purse.Xp >= full) purse.Xp = full * 0.99f;
            purse.Xp += Mathf.Min(amount, 100000f);
            int points = Mathf.FloorToInt(purse.Xp / full);
            purse.Xp = Mathf.Max(0f, purse.Xp - points * full);
            Gain(ref purse, points);
            Write(p, purse);
            if (why != null && ShowXpFrom.Value > 0f && amount >= ShowXpFrom.Value)
                p.Message(MessageHud.MessageType.TopLeft, "+" + Mathf.RoundToInt(amount) + " experience: " + why);
            if (points > 0) TellPoints(p, points, purse.Points);
        }

        // Points straight away, from a runestone.
        internal static void AddPoints(Player p, int points)
        {
            if (p == null || points <= 0) return;
            Purse purse = Read(p);
            Gain(ref purse, points);
            Write(p, purse);
        }

        private const int Most = 1000000;

        private static void Gain(ref Purse purse, int points)
        {
            purse.Points = Mathf.Min(purse.Points, Most) + Mathf.Clamp(points, 0, Most);
            purse.Earned = Mathf.Min(purse.Earned, Most) + Mathf.Clamp(points, 0, Most);
        }

        private static void TellPoints(Player p, int got, int have)
        {
            string key = OpenKey.Value != KeyCode.None ? " [" + OpenKey.Value + "]" : "";
            p.Message(MessageHud.MessageType.TopLeft,
                (got == 1 ? "You earned a skill point" : "You earned " + got + " skill points") + ". To spend: " + have + key);
        }

        internal static string PointsText(int n) { return n == 1 ? "1 skill point" : n + " skill points"; }

        // ---------------------------------------------------------------- ranks

        // Every skill you can put points in: the game's own, and those another mod added to this character.
        internal static List<Skills.SkillDef> AllSkills(Player p)
        {
            var list = new List<Skills.SkillDef>();
            var seen = new HashSet<Skills.SkillType>();
            foreach (Skills.SkillDef def in p.GetSkills().m_skills) Add(def, list, seen);
            foreach (Skills.Skill skill in p.GetSkills().GetSkillList()) Add(skill.m_info, list, seen);
            return list;
        }

        private static void Add(Skills.SkillDef def, List<Skills.SkillDef> list, HashSet<Skills.SkillType> seen)
        {
            if (def != null && def.m_skill != Skills.SkillType.None && def.m_skill != Skills.SkillType.All && seen.Add(def.m_skill)) list.Add(def);
        }

        // The skill's own level, without bonuses from food or gear. Doesn't add the skill to the character by looking.
        internal static float Level(Player p, Skills.SkillType type)
        {
            foreach (Skills.Skill skill in p.GetSkills().GetSkillList())
                if (skill.m_info != null && skill.m_info.m_skill == type) return skill.m_level;
            return 0f;
        }

        // What it costs to reach this rank from the one below it.
        internal static int RankCost(int rank)
        {
            return rank <= LowUntil.Value ? LowCost.Value : rank <= MiddleUntil.Value ? MiddleCost.Value : HighCost.Value;
        }

        internal static int Cost(float level, int ranks)
        {
            int rank = Mathf.FloorToInt(level), sum = 0;
            for (int i = 1; i <= ranks; i++) sum += RankCost(rank + i);
            return sum;
        }

        internal static int RanksLeft(float level) { return Mathf.Max(0, (int)Skills.c_MaxSkillLevel - Mathf.FloorToInt(level)); }

        // Buys all these ranks, or nothing at all. Returns why not, or null when it worked.
        internal static string Buy(Player p, Dictionary<Skills.SkillType, int> ranks)
        {
            if (!Active || p == null || p != Player.m_localPlayer || p.IsDead()) return "You can't do that now.";
            Purse purse = Read(p);
            Skills skills = p.GetSkills();
            List<Skills.SkillDef> known = AllSkills(p);
            long cost = 0;
            int total = 0;
            foreach (KeyValuePair<Skills.SkillType, int> r in ranks)
            {
                if (r.Value == 0) continue;
                if (r.Value < 0 || !known.Exists(d => d.m_skill == r.Key)) return "That skill can't be raised.";
                float level = Level(p, r.Key);
                if (r.Value > RanksLeft(level)) return "A skill can't go above " + (int)Skills.c_MaxSkillLevel + ".";
                cost += Cost(level, r.Value);
                total += r.Value;
            }
            if (total == 0) return "Choose a skill first.";
            if (cost > purse.Points) return "Not enough skill points.";
            // Some worlds or mods use the game's limit on all skills together. Going over it would lower your other skills.
            if (UseSkillCap(skills) && skills.GetTotalSkill() + total > skills.GetTotalSkillCap())
                return "All your skills together can't go above " + (int)skills.GetTotalSkillCap() + ".";

            // First get hold of every skill, then change them: if one is missing, nothing has been changed yet.
            var raise = new List<KeyValuePair<Skills.Skill, int>>();
            foreach (KeyValuePair<Skills.SkillType, int> r in ranks)
            {
                if (r.Value == 0) continue;
                Skills.Skill skill = GetSkill(skills, r.Key);
                if (skill == null) return "That skill can't be raised.";
                raise.Add(new KeyValuePair<Skills.Skill, int>(skill, r.Value));
            }
            foreach (KeyValuePair<Skills.Skill, int> r in raise)
                r.Key.m_level = Mathf.Min(r.Key.m_level + r.Value, Skills.c_MaxSkillLevel);
            purse.Points -= (int)cost;
            purse.Spent = Mathf.Min(purse.Spent, Most) + (int)cost;
            Write(p, purse);
            Plugin.Log.LogInfo("SkillPoints: " + total + " rank(s) bought for " + cost + " point(s), " + purse.Points + " left.");
            return null;
        }

        // ---------------------------------------------------------------- console command

        [HarmonyPatch]
        private static class CommandPatch
        {
            [HarmonyPatch(typeof(Terminal), "InitTerminal")]
            [HarmonyPostfix]
            private static void AddCommand()
            {
                new Terminal.ConsoleCommand("tgf_skills",
                    "[info | xp <amount> | points <amount> | reset] The Gods Forgotten skill points: what you have, add some, or empty the purse (testing)",
                    RunCommand, isCheat: true);
            }
        }

        private static void RunCommand(Terminal.ConsoleEventArgs args)
        {
            Terminal t = args.Context;
            Player p = Player.m_localPlayer;
            if (p == null) { t.AddString("Skill points: no player."); return; }
            string sub = args.Length > 1 ? args[1].ToLowerInvariant() : "info";
            float amount = 0f;
            if (args.Length > 2) float.TryParse(args[2], NumberStyles.Float, CultureInfo.InvariantCulture, out amount);
            if (sub == "xp") AddXp(p, amount, null);
            else if (sub == "points") AddPoints(p, (int)Mathf.Clamp(amount, 0f, 10000f));
            else if (sub == "reset") Write(p, new Purse());   // ranks and the "first time" lists stay
            else if (sub != "info") { t.AddString("Use: tgf_skills info | xp <amount> | points <amount> | reset"); return; }
            Purse purse = Read(p);
            t.AddString("Skill points to spend: " + purse.Points + ". Experience: " + purse.Xp.ToString("0.#") + " / " + XpPerPoint.Value.ToString("0") +
                ". Earned " + purse.Earned + ", spent " + purse.Spent + ".");
            if (sub == "info") t.AddString(SourcesText());
        }
    }
}
