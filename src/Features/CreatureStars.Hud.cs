using System.Collections;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // The stars over a creature's health bar.
    //
    // The game's bar holds two pictures, "level_2" (one star) and "level_3" (two stars), and EnemyHud.UpdateHuds shows
    // one only when the level is exactly 2 or 3, so a 3-star creature would show nothing. EnemyHud.ShowHud makes a bar
    // when a creature first needs one. Right after that we turn the stars blue and, above 2 stars, add a longer row
    // copied from the game's own. It is all done once per bar, so it costs nothing while playing.
    internal static partial class CreatureStars
    {
        internal static ConfigEntry<string> StarColour;
        internal static ConfigEntry<bool> ColourNames;

        private static FieldInfo s_huds, s_gui, s_name, s_level2, s_level3;

        private static void BindHud(ConfigFile config)
        {
            StarColour = config.Bind(Section, "StarColour", "78DBFF",
                "Colour of the stars over a creature's health bar, as hex (RRGGBB). Empty = the game's own colour.");
            ColourNames = config.Bind(Section, "ColourNames", true,
                "The name over the health bar of a creature with a power is in that power's colour.");
        }

        private static void PatchHud()
        {
            System.Type data = AccessTools.Inner(typeof(EnemyHud), "HudData");
            s_huds = AccessTools.Field(typeof(EnemyHud), "m_huds");
            s_gui = AccessTools.Field(data, "m_gui");
            s_name = AccessTools.Field(data, "m_name");
            s_level2 = AccessTools.Field(data, "m_level2");
            s_level3 = AccessTools.Field(data, "m_level3");
            Plugin.Harmony.PatchAll(typeof(BarPatch));
        }

        [HarmonyPatch(typeof(EnemyHud), "ShowHud")]
        private static class BarPatch
        {
            // ShowHud runs all the time for every creature near you; only a new bar needs work.
            private static void Prefix(EnemyHud __instance, Character c, out bool __state)
            {
                __state = Enabled.Value && c != null && !c.IsPlayer() && !c.IsBoss() && c.GetLevel() > 1 &&
                    !((IDictionary)s_huds.GetValue(__instance)).Contains(c);
            }

            private static void Postfix(EnemyHud __instance, Character c, bool __state)
            {
                if (!__state) return;
                object bar = ((IDictionary)s_huds.GetValue(__instance))[c];
                if (bar != null) Decorate(c, bar);
            }
        }

        private static void Decorate(Character c, object bar)
        {
            var one = s_level2.GetValue(bar) as RectTransform;
            var two = s_level3.GetValue(bar) as RectTransform;
            Tint(one);
            Tint(two);

            Power p = PowerOf(c);
            var name = s_name.GetValue(bar) as TextMeshProUGUI;
            if (p != Power.None && ColourNames.Value && name != null) name.color = PowerColour(p);

            if (Stars(c) > 2 && two != null) LongRow(two, Stars(c));
        }

        private static void Tint(RectTransform row)
        {
            string hex = StarColour.Value.Trim().TrimStart('#');
            Color colour;
            if (row == null || hex.Length == 0 || !ColorUtility.TryParseHtmlString("#" + hex, out colour)) return;
            foreach (Graphic g in row.GetComponentsInChildren<Graphic>(true))
            {
                // Keep dark parts (the outline behind a star) dark.
                if (g.color.maxColorComponent < 0.3f) continue;
                colour.a = g.color.a;
                g.color = colour;
            }
        }

        // A copy of the 2-star row with more stars at the same spacing, centred on the same spot. The game never
        // touches the copy, so it stays on as long as the bar is there.
        private static void LongRow(RectTransform two, int stars)
        {
            RectTransform row = Object.Instantiate(two, two.parent);
            row.name = "TGF_Stars";
            RectTransform first = null, second = null;
            for (int i = 0; i < row.childCount; i++)
            {
                var child = row.GetChild(i) as RectTransform;
                if (child == null) continue;
                if (first == null) first = child;
                else if (second == null) second = child;
            }
            if (first == null || second == null)
            {
                Plugin.Log.LogWarning("CreatureStars: the health bar's stars look different than expected, so only 2 are shown.");
                row.gameObject.SetActive(true);
                return;
            }

            Vector2 step = second.anchoredPosition - first.anchoredPosition;
            Vector2 start = first.anchoredPosition - step * ((stars - 2) * 0.5f);
            first.anchoredPosition = start;
            second.anchoredPosition = start + step;
            for (int i = 2; i < stars; i++)
            {
                RectTransform star = Object.Instantiate(second, row);
                star.anchoredPosition = start + step * i;
            }
            row.gameObject.SetActive(true);
        }
    }
}
