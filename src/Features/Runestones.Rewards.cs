using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Runestones, part 2: the gifts. What a character has read is kept in the character file,
    // in Player.m_customData (a list of text entries the game saves with the character for mods to use).
    internal static partial class Runestones
    {
        internal static class Rewards
        {
            private const string KeyRead = "TGF.Runestones.Read";      // "x,z;x,z;..." stones read
            private const string KeyGods = "TGF.Runestones.Gods";      // "Axes=2;Run=1" stones read per god
            private const string KeyFavour = "TGF.Runestones.Favour";  // "Axes=5" % faster learning per skill

            // Skills.GetSkill and Skills.RebalanceSkills are private in the game, so we look them up once.
            private static readonly MethodInfo GetSkillMethod = AccessTools.Method(typeof(Skills), "GetSkill");
            private static readonly MethodInfo RebalanceMethod = AccessTools.Method(typeof(Skills), "RebalanceSkills");
            private static readonly AccessTools.FieldRef<Skills, bool> UseSkillCap = AccessTools.FieldRefAccess<Skills, bool>("m_useSkillCap");

            // The character's saved lists, read once per character and kept here while playing.
            private static Player _cachedFor;
            private static readonly HashSet<string> _read = new HashSet<string>();
            private static readonly Dictionary<Skills.SkillType, int> _gods = new Dictionary<Skills.SkillType, int>();
            private static readonly Dictionary<Skills.SkillType, float> _favour = new Dictionary<Skills.SkillType, float>();

            // Skill picked on a choice stone with Shift + E (not saved; only until you read it).
            private static readonly Dictionary<string, Skills.SkillType> _chosen = new Dictionary<string, Skills.SkillType>();

            private static void Load(Player p)
            {
                if (_cachedFor == p) return;
                _cachedFor = p;
                _read.Clear(); _gods.Clear(); _favour.Clear(); _chosen.Clear();
                string text;
                if (p.m_customData.TryGetValue(KeyRead, out text))
                    foreach (string k in text.Split(';')) if (k.Length > 0) _read.Add(k);
                if (p.m_customData.TryGetValue(KeyGods, out text))
                    foreach (var kv in ParsePairs(text)) _gods[kv.Key] = (int)kv.Value;
                if (p.m_customData.TryGetValue(KeyFavour, out text))
                    foreach (var kv in ParsePairs(text)) _favour[kv.Key] = kv.Value;
            }

            private static void Save(Player p)
            {
                p.m_customData[KeyRead] = string.Join(";", new List<string>(_read).ToArray());
                p.m_customData[KeyGods] = JoinPairs(_gods);
                p.m_customData[KeyFavour] = JoinPairs(_favour);
            }

            private static IEnumerable<KeyValuePair<Skills.SkillType, float>> ParsePairs(string text)
            {
                foreach (string part in text.Split(';'))
                {
                    int eq = part.IndexOf('=');
                    if (eq <= 0) continue;
                    Skills.SkillType skill;
                    float value;
                    try { skill = (Skills.SkillType)Enum.Parse(typeof(Skills.SkillType), part.Substring(0, eq), true); }
                    catch (ArgumentException) { continue; }
                    if (!float.TryParse(part.Substring(eq + 1), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out value)) continue;
                    yield return new KeyValuePair<Skills.SkillType, float>(skill, value);
                }
            }

            private static string JoinPairs<T>(Dictionary<Skills.SkillType, T> dict) where T : IFormattable
            {
                var sb = new StringBuilder();
                foreach (var kv in dict)
                {
                    if (sb.Length > 0) sb.Append(';');
                    sb.Append(kv.Key).Append('=').Append(kv.Value.ToString(null, System.Globalization.CultureInfo.InvariantCulture));
                }
                return sb.ToString();
            }

            private static int GodCount(Skills.SkillType god)
            {
                int n;
                return _gods.TryGetValue(god, out n) ? n : 0;
            }

            // True when this stone's god lets you pick the skill: you have read ChooseAfter of their stones
            // since the last choice (so every (ChooseAfter + 1)th stone of a god is a choice stone).
            private static bool IsChoiceStone(Skills.SkillType god)
            {
                if (SkillPoints.Active) return false;   // every stone gives points you place yourself
                int every = ChooseAfter.Value;
                return every > 0 && GodCount(god) % (every + 1) == every;
            }

            private static Skills.SkillType ChosenSkill(string key, Skills.SkillType god)
            {
                Skills.SkillType s;
                return _chosen.TryGetValue(key, out s) ? s : god;
            }

            // Every skill the player has a definition for, in the game's order (for Shift + E cycling).
            private static List<Skills.SkillType> AllSkills(Player p)
            {
                var list = new List<Skills.SkillType>();
                foreach (Skills.SkillDef def in p.GetSkills().m_skills)
                    if (def != null && def.m_skill != Skills.SkillType.None && def.m_skill != Skills.SkillType.All && !list.Contains(def.m_skill))
                        list.Add(def.m_skill);
                return list;
            }

            internal static float Favour(Skills.SkillType skill)
            {
                if (Player.m_localPlayer == null) return 0f;
                Load(Player.m_localPlayer);
                float f;
                return _favour.TryGetValue(skill, out f) ? f : 0f;
            }

            // True when this character already has this stone's gift.
            internal static bool IsRead(RuneStone stone, Player p)
            {
                Load(p);
                return _read.Contains(StoneKey(stone));
            }

            // ------------------------------------------------------------ hover

            internal static string HoverText(RuneStone stone, string original)
            {
                Player p = Player.m_localPlayer;
                Skills.SkillType god = StoneSkill(stone);
                string blue = BlueHex();
                var sb = new StringBuilder();
                sb.Append("<color=#").Append(blue).Append(">Stone of ").Append(GodName(god)).Append("</color>\n");
                sb.Append("<size=80%>").Append(GodTitle(god)).Append("</size>");

                if (SkillRewards.Value && p != null)
                {
                    Load(p);
                    string key = StoneKey(stone);
                    if (_read.Contains(key))
                        sb.Append("\n<color=#9a9a9a>").Append(GodName(god)).Append("'s gift is already yours</color>");
                    else if (SkillPoints.Active)
                        sb.Append("\nGift: <color=#").Append(blue).Append(">").Append(PointsGift() > 0 ? SkillPoints.PointsText(PointsGift()) : "nothing")
                          .Append("</color>");
                    else if (IsChoiceStone(god))
                        sb.Append("\nGift: choose a skill, <color=#").Append(blue).Append(">")
                          .Append(SkillName(ChosenSkill(key, god))).Append(" +").Append(LevelsText()).Append("</color>");
                    else
                        sb.Append("\nGift: <color=#").Append(blue).Append(">").Append(SkillName(god))
                          .Append(" +").Append(LevelsText()).Append("</color>");
                }

                // Keep the game's own "[E] Read" line, then add ours. A stone you can't read again gets no Read line.
                bool readable = !(ReadOnce.Value && SkillRewards.Value && p != null && _read.Contains(StoneKey(stone)));
                int nl = original.IndexOf('\n');
                if (readable) sb.Append(nl >= 0 ? original.Substring(nl) : "\n" + original);
                if (SkillRewards.Value && p != null && !_read.Contains(StoneKey(stone)) && IsChoiceStone(god))
                    sb.Append(Localization.instance.Localize("\n[<color=yellow><b>$KEY_AltPlace + $KEY_Use</b></color>] change gift"));
                return sb.ToString();
            }

            // Skill points per stone, when the SkillPoints feature is on. Someone who had turned the gift off keeps it off.
            internal static int PointsGift()
            {
                return LevelsPerStone.Value > 0f ? SkillPoints.PointsPerRunestone.Value : 0;
            }

            private static string LevelsText()
            {
                float v = LevelsPerStone.Value;
                return Mathf.Approximately(v, Mathf.Round(v)) ? ((int)Mathf.Round(v)).ToString() : v.ToString("0.#");
            }

            // Shift + E on an unread choice stone: move to the next skill. False if this isn't a choice stone.
            internal static bool CycleChoice(RuneStone stone, Player p)
            {
                Load(p);
                string key = StoneKey(stone);
                Skills.SkillType god = StoneSkill(stone);
                if (_read.Contains(key) || !IsChoiceStone(god)) return false;
                List<Skills.SkillType> all = AllSkills(p);
                if (all.Count == 0) return false;
                int i = all.IndexOf(ChosenSkill(key, god));
                _chosen[key] = all[(i + 1) % all.Count];
                return true;
            }

            // ------------------------------------------------------------ reading

            internal static void Read(RuneStone stone, Player p)
            {
                Load(p);
                string key = StoneKey(stone);
                Skills.SkillType god = StoneSkill(stone);
                string godName = GodName(god);
                if (_read.Contains(key))
                {
                    p.Message(MessageHud.MessageType.TopLeft, godName + " has already shared their gift with you");
                    return;
                }

                Skills.SkillType skill = IsChoiceStone(god) ? ChosenSkill(key, god) : god;
                Skills skills = p.GetSkills();
                var s = GetSkillMethod.Invoke(skills, new object[] { skill }) as Skills.Skill;
                Sprite icon = s != null && s.m_info != null ? s.m_info.m_icon : null;

                if (SkillPoints.Active)
                {
                    int points = PointsGift();
                    if (points > 0)
                    {
                        SkillPoints.AddPoints(p, points);
                        p.OnSkillLevelup(skill, 0f);   // only the glow and the sound
                        p.Message(MessageHud.MessageType.Center, godName + ", " + GodTitle(god) + ", gives you\n" +
                            SkillPoints.PointsText(points) + " (to spend: " + SkillPoints.Read(p).Points + ")");
                    }
                }
                // Raise the skill straight away (like the game's raiseskill command, but with the level-up effect).
                else if (s != null && LevelsPerStone.Value > 0f)
                {
                    float before = s.m_level;
                    s.m_level = Mathf.Clamp(s.m_level + LevelsPerStone.Value, 0f, Skills.c_MaxSkillLevel);
                    if (UseSkillCap(skills) && RebalanceMethod != null) RebalanceMethod.Invoke(skills, new object[] { skill });
                    if ((int)s.m_level > (int)before) p.OnSkillLevelup(skill, s.m_level);
                    p.Message(MessageHud.MessageType.Center,
                        godName + ", " + GodTitle(god) + ", teaches you\n" + SkillName(skill) + ": " + (int)s.m_level, 0, icon);
                }

                _read.Add(key);
                _gods[god] = GodCount(god) + 1;
                _chosen.Remove(key);

                // Every MilestoneEvery stones: a lasting favour for the skill just taught.
                int every = MilestoneEvery.Value;
                if (every > 0 && _read.Count % every == 0 && MilestoneXpBonus.Value > 0f)
                {
                    float now = Favour(skill);
                    float next = Mathf.Min(now + MilestoneXpBonus.Value, MaxXpBonus.Value);
                    if (next > now)
                    {
                        _favour[skill] = next;
                        p.Message(MessageHud.MessageType.TopLeft,
                            "Favour of " + godName + ": " + SkillName(skill) + (SkillPoints.Active
                                ? " gives " + next.ToString("0") + "% more experience" : " learns " + next.ToString("0") + "% faster"), 0, icon);
                    }
                }

                // Tell the player when the god's next stone will let them choose.
                if (IsChoiceStone(god))
                    p.Message(MessageHud.MessageType.TopLeft, godName + " is pleased: their next stone lets you choose your gift");

                Save(p);
                Plugin.Log.LogInfo("Runestones: read stone " + key + " (" + godName + ", " + skill + "), " + _read.Count + " read in all.");
            }

            internal static void Reset(Player p)
            {
                Load(p);
                _read.Clear(); _gods.Clear(); _favour.Clear(); _chosen.Clear();
                Save(p);
            }

            internal static string Summary(Player p)
            {
                Load(p);
                var sb = new StringBuilder();
                sb.Append("Runestones read: ").Append(_read.Count);
                if (MilestoneEvery.Value > 0)
                    sb.Append(" (next favour at ").Append((_read.Count / MilestoneEvery.Value + 1) * MilestoneEvery.Value).Append(")");
                foreach (var kv in _gods)
                {
                    sb.Append("\n  ").Append(GodName(kv.Key)).Append(", ").Append(GodTitle(kv.Key)).Append(": ").Append(kv.Value).Append(" stone(s)");
                    if (IsChoiceStone(kv.Key)) sb.Append(", next one lets you choose");
                }
                foreach (var kv in _favour)
                    sb.Append("\n  Favour: ").Append(SkillName(kv.Key)).Append(" learns ").Append(kv.Value.ToString("0")).Append("% faster");
                return sb.ToString();
            }
        }

        // A favoured skill learns faster: Skills.RaiseSkill is the game's "you earned some skill experience"
        // call, and its factor is how much. We multiply it for the local player's favoured skills.
        [HarmonyPatch]
        private static class XpPatch
        {
            private static readonly AccessTools.FieldRef<Skills, Player> SkillsPlayer = AccessTools.FieldRefAccess<Skills, Player>("m_player");

            [HarmonyPatch(typeof(Skills), nameof(Skills.RaiseSkill))]
            [HarmonyPrefix]
            private static void FasterLearning(Skills __instance, Skills.SkillType skillType, ref float factor)
            {
                if (!SkillRewards.Value || Player.m_localPlayer == null || SkillsPlayer(__instance) != Player.m_localPlayer) return;
                float bonus = Rewards.Favour(skillType);
                if (bonus > 0f) factor *= 1f + bonus / 100f;
            }
        }
    }
}
