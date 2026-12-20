using System;
using System.Collections.Generic;
using System.Text;
using BepInEx.Configuration;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // [SagaCard]: a panel beside the character with their story so far.
    //
    // Where the numbers come from: every save (PlayerProfile) keeps a stats table,
    // m_playerStats[0].m_stats, with a number for each PlayerStatType (Deaths, EnemyKills, BossKills,
    // DistanceTraveled in metres, TimeInBase/TimeOutOfBase in seconds...). The save also has
    // m_dateCreated and m_knownWorlds (the worlds this character has been in). Skills come from the
    // preview character the game spawned (Player.GetSkills().GetSkillList()), since the game already
    // loaded the save into it.
    //
    // The card is rebuilt each time you switch character (our UpdateCharacterList postfix), never per frame.
    internal static partial class CharacterScreen
    {
        private const string SagaSection = "SagaCard";

        internal enum Side { Right, Left }

        internal static ConfigEntry<bool> SagaEnabled;
        internal static ConfigEntry<string> SagaTitle;
        internal static ConfigEntry<string> SagaStats;
        internal static ConfigEntry<int> SagaSkills;
        internal static ConfigEntry<Side> SagaSide;
        internal static ConfigEntry<float> SagaX;
        internal static ConfigEntry<float> SagaY;
        internal static ConfigEntry<float> SagaWidth;
        internal static ConfigEntry<float> SagaOpacity;

        private static RectTransform _saga;
        private static TextMeshProUGUI _sagaTitle, _sagaBody, _sagaSkillsTitle, _sagaSkills;

        // The stats the card can show: the config name, the label on the card, and how to get the value.
        private class StatDef
        {
            public string Key, Label;
            public Func<PlayerProfile, string> Value;
            public StatDef(string key, string label, Func<PlayerProfile, string> value) { Key = key; Label = label; Value = value; }
        }

        private static readonly StatDef[] AllStats =
        {
            new StatDef("Began", "Saga began", p => DaysAgo(p.m_dateCreated)),
            new StatDef("Played", "Time in the world", p => Hours(Stat(p, PlayerStatType.TimeInBase) + Stat(p, PlayerStatType.TimeOutOfBase))),
            new StatDef("Deaths", "Deaths", p => Count(Stat(p, PlayerStatType.Deaths))),
            new StatDef("Kills", "Enemies slain", p => Count(Stat(p, PlayerStatType.EnemyKills))),
            new StatDef("Bosses", "Forsaken slain", p => Count(Stat(p, PlayerStatType.BossKills))),
            new StatDef("Distance", "Distance travelled", p => Km(Stat(p, PlayerStatType.DistanceTraveled))),
            new StatDef("Sailed", "Distance sailed", p => Km(Stat(p, PlayerStatType.DistanceSail))),
            new StatDef("Built", "Pieces built", p => Count(Stat(p, PlayerStatType.Builds))),
            new StatDef("Crafted", "Items crafted", p => Count(Stat(p, PlayerStatType.CraftsOrUpgrades))),
            new StatDef("Trees", "Trees felled", p => Count(Stat(p, PlayerStatType.Tree))),
            new StatDef("Portals", "Portals used", p => Count(Stat(p, PlayerStatType.PortalsUsed))),
            new StatDef("Tamed", "Creatures tamed", p => Count(Stat(p, PlayerStatType.CreatureTamed))),
            new StatDef("Fish", "Fish caught", p => Count(Stat(p, PlayerStatType.FishCaught))),
            new StatDef("Streak", "Longest streak", p => Count(Stat(p, PlayerStatType.ConsecutiveDaysSurvivedMax)) + " days"),
            new StatDef("Worlds", "Worlds visited", p => Count(p.m_playerStats[0].m_knownWorlds.Count)),
        };

        private static void InitSaga(ConfigFile config)
        {
            SagaEnabled = config.Bind(SagaSection, "Enabled", true,
                "Show a saga card beside the character with their story so far (stats and top skills). Changes apply live.");
            SagaTitle = config.Bind(SagaSection, "Title", "Saga",
                "The heading at the top of the card.");
            SagaStats = config.Bind(SagaSection, "Stats", "Began,Played,Deaths,Kills,Bosses,Distance,Sailed,Built,Crafted",
                "Which stats to show, in order, separated by commas. Choose from: Began, Played, Deaths, Kills, Bosses, Distance, " +
                "Sailed, Built, Crafted, Trees, Portals, Tamed, Fish, Streak, Worlds.");
            SagaSkills = config.Bind(SagaSection, "TopSkills", 3,
                new ConfigDescription("How many of the character's best skills to list (0 = none).", new AcceptableValueRange<int>(0, 10)));
            SagaSide = config.Bind(SagaSection, "Side", Side.Right,
                "Which side of the screen the card sits on.");
            SagaX = config.Bind(SagaSection, "DistanceFromEdge", 70f,
                new ConfigDescription("Gap between the card and the screen edge, in UI pixels.", new AcceptableValueRange<float>(0f, 800f)));
            SagaY = config.Bind(SagaSection, "Height", 60f,
                new ConfigDescription("Moves the card up (or down with a minus number) from the middle of the screen, in UI pixels.",
                    new AcceptableValueRange<float>(-500f, 500f)));
            SagaWidth = config.Bind(SagaSection, "Width", 380f,
                new ConfigDescription("Width of the card, in UI pixels.", new AcceptableValueRange<float>(250f, 700f)));
            SagaOpacity = config.Bind(SagaSection, "BackgroundOpacity", 0.82f,
                new ConfigDescription("How dark the card's background is (0 = see-through, 1 = solid black).", new AcceptableValueRange<float>(0f, 1f)));
        }

        private static void BuildSaga(FejdStartup fs)
        {
            Transform parent = fs.m_characterSelectScreen.transform;
            _saga = NewUi("TheGodsForgotten_SagaCard", parent);
            Image bg = _saga.gameObject.AddComponent<Image>();
            bg.raycastTarget = false;
            var layout = _saga.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(22, 22, 18, 20);
            layout.spacing = 6f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            var fitter = _saga.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;   // the card grows to fit its rows

            _sagaTitle = NewText("Title", _saga, fs, 30f);
            Line(_saga, 2f);
            _sagaBody = NewText("Stats", _saga, fs, 21f);
            _sagaSkillsTitle = NewText("SkillsTitle", _saga, fs, 22f);
            _sagaSkills = NewText("Skills", _saga, fs, 21f);
            _saga.gameObject.SetActive(false);
        }

        // A thin line in the accent colour under the heading.
        private static void Line(Transform parent, float height)
        {
            Image line = NewBox("Line", parent, Accent);
            var le = line.gameObject.AddComponent<LayoutElement>();
            le.preferredHeight = height;
            le.minHeight = height;
        }

        private static void RefreshSaga(FejdStartup fs)
        {
            if (!SagaEnabled.Value && _saga == null) return;
            if (_saga == null) BuildSaga(fs);

            // Placement and colours (cheap, so just done every refresh).
            bool right = SagaSide.Value == Side.Right;
            float ax = right ? 1f : 0f;
            _saga.anchorMin = _saga.anchorMax = new Vector2(ax, 0.5f);
            _saga.pivot = new Vector2(ax, 0.5f);
            _saga.anchoredPosition = new Vector2(right ? -SagaX.Value : SagaX.Value, SagaY.Value);
            _saga.sizeDelta = new Vector2(SagaWidth.Value, _saga.sizeDelta.y);
            _saga.GetComponent<Image>().color = new Color(0f, 0f, 0f, SagaOpacity.Value);
            Color accent = Accent;
            _sagaTitle.color = accent;
            _sagaSkillsTitle.color = accent;

            PlayerProfile p = CurrentProfile(fs);
            if (p == null) return;

            _sagaTitle.text = SagaTitle.Value;
            string labelColor = Hex(new Color(0.75f, 0.8f, 0.85f));
            var sb = new StringBuilder();
            foreach (string raw in SagaStats.Value.Split(','))
            {
                string key = raw.Trim();
                if (key.Length == 0) continue;
                StatDef def = Array.Find(AllStats, d => string.Equals(d.Key, key, StringComparison.OrdinalIgnoreCase));
                if (def == null) continue;
                string value;
                try { value = def.Value(p); }
                catch (Exception) { value = "-"; }   // an old save without this stat
                Row(sb, def.Label, value, labelColor);
            }
            _sagaBody.text = sb.ToString().TrimEnd('\n');

            string skills = SkillRows(PlayerInstance(fs), SagaSkills.Value, labelColor);
            bool showSkills = skills.Length > 0;
            _sagaSkillsTitle.gameObject.SetActive(showSkills);
            _sagaSkills.gameObject.SetActive(showSkills);
            if (showSkills)
            {
                _sagaSkillsTitle.text = "Best skills";
                _sagaSkills.text = skills;
            }
            LayoutRebuilder.ForceRebuildLayoutImmediate(_saga);
        }

        // One "label .......... value" row: the label on the left, the value on the right of the same line.
        // (TextMeshPro trick: write the label, end the line with zero line height, then the value aligned right.)
        private static void Row(StringBuilder sb, string label, string value, string labelColor)
        {
            sb.Append("<align=left><color=").Append(labelColor).Append('>').Append(label)
              .Append("</color><line-height=0>\n<align=right>").Append(value).Append("<line-height=100%>\n");
        }

        // The character's best skills, highest first, as rows.
        private static string SkillRows(GameObject player, int count, string labelColor)
        {
            if (count <= 0 || player == null) return "";
            Player pl = player.GetComponent<Player>();
            Skills skills = pl != null ? pl.GetSkills() : null;
            if (skills == null) return "";
            List<Skills.Skill> list = skills.GetSkillList();
            list.Sort((a, b) => b.m_level.CompareTo(a.m_level));
            var sb = new StringBuilder();
            int shown = 0;
            foreach (Skills.Skill s in list)
            {
                if (shown >= count || s.m_level < 1f) break;
                string name = Localization.instance.Localize("$skill_" + s.m_info.m_skill.ToString().ToLowerInvariant());
                Row(sb, name, Mathf.FloorToInt(s.m_level).ToString(), labelColor);
                shown++;
            }
            return sb.ToString().TrimEnd('\n');
        }

        private static float Stat(PlayerProfile p, PlayerStatType type)
        {
            float v;
            return p.m_playerStats[0].m_stats.TryGetValue(type, out v) ? v : 0f;
        }

        private static string Count(float v) { return Mathf.RoundToInt(v).ToString("N0"); }

        private static string Km(float metres)
        {
            return metres >= 1000f ? (metres / 1000f).ToString("0.0") + " km" : Mathf.RoundToInt(metres) + " m";
        }

        private static string Hours(float seconds)
        {
            float h = seconds / 3600f;
            return h >= 10f ? Mathf.RoundToInt(h) + " h" : h.ToString("0.0") + " h";
        }

        private static string DaysAgo(DateTime made)
        {
            int days = (int)(DateTime.Now - made).TotalDays;
            if (days <= 0) return "today";
            return days == 1 ? "1 day ago" : days.ToString("N0") + " days ago";
        }
    }
}
