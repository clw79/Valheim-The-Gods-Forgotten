using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // HUD status rows: Rested, Wet, Cold and other effects as steel rows under the clock, each with its icon, name
    // and time left, instead of the game's row of icons beside the map.
    //
    // The list and the times come from the same place as the game's: SEMan.GetHUDStatusEffects and
    // StatusEffect.GetIconText. The game's own row (Hud.m_statusEffectListRoot) is only made see-through.
    [Feature(690)]
    internal static class HudStatus
    {
        private const string Section = "HudStatus";

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<int> RowsPerColumn;
        internal static ConfigEntry<float> TextSize;
        internal static ConfigEntry<Vector2> Offset;

        private static readonly View _view = new View();

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Show status effects (Rested, Wet, Cold...) as steel rows with a name and time under the clock, instead of the " +
                "game's icons. Every setting here applies right away.");
            RowsPerColumn = config.Bind(Section, "RowsPerColumn", 6,
                new ConfigDescription("How many rows go under each other before a second column starts to the left.",
                    new AcceptableValueRange<int>(1, 15)));
            TextSize = config.Bind(Section, "TextSize", 16f,
                new ConfigDescription("Size of the text. Long names shrink to fit.", new AcceptableValueRange<float>(10f, 22f)));
            Offset = config.Bind(Section, "Offset", Vector2.zero,
                "Moves the rows from their place under the clock (x right, y up).");
            Plugin.Harmony.PatchAll(typeof(Patches));
        }

        [HarmonyPatch]
        private static class Patches
        {
            [HarmonyPostfix]
            [HarmonyPatch(typeof(Hud), "Awake")]
            private static void AwakePostfix(Hud __instance) { _view.NewHud(__instance); }

            // Started after HudClock, so it runs after it too and hangs under where the clock is now.
            [HarmonyPostfix]
            [HarmonyPatch(typeof(Hud), "LateUpdate")]
            private static void LateUpdatePostfix(Hud __instance) { _view.Update(__instance); }
        }

        private class Row
        {
            public RectTransform Rt;
            public Image Icon;
            public TextMeshProUGUI Name, Time;
            public StatusEffect Effect;
            public string TimeShown;
            public float Width, Size;
            public bool Tall;      // the wordy kind: name above, words below
        }

        private class View : HudKit.Piece
        {
            private const float Gap = 3f;
            private readonly List<Row> _rows = new List<Row>();
            private readonly List<StatusEffect> _effects = new List<StatusEffect>();
            private float _nextText;

            public View() : base("HudStatus") { }
            protected override bool Enabled { get { return HudStatus.Enabled.Value; } }
            protected override string[] Pictures { get { return new[] { "status_row" }; } }
            protected override void Build() { }
            protected override void Forget() { _rows.Clear(); }
            protected override void Restore(Hud hud) { HudKit.SetHidden(hud.m_statusEffectListRoot, false); }

            private Row MakeRow()
            {
                var r = new Row();
                r.Rt = HudKit.Picture("Row", Layer, Vector2.zero, Vector2.zero, HudPanel.Art("status_row")).rectTransform;
                r.Rt.pivot = new Vector2(0.5f, 1f);
                r.Icon = HudKit.Picture("Icon", r.Rt, Vector2.zero, Vector2.zero, null);
                r.Icon.preserveAspect = true;
                r.Name = HudKit.Text(r.Rt, Vector2.zero, Vector2.zero, TextAlignmentOptions.MidlineLeft);
                r.Name.color = HudKit.White;
                r.Name.enableAutoSizing = true;   // long names shrink before they are cut off
                r.Time = HudKit.Text(r.Rt, Vector2.zero, Vector2.zero, TextAlignmentOptions.MidlineRight);
                _rows.Add(r);
                return r;
            }

            protected override void Tick(Hud hud)
            {
                HudKit.SetHidden(hud.m_statusEffectListRoot, true);

                _effects.Clear();
                if (HudKit.InPlay()) Player.m_localPlayer.GetSEMan().GetHUDStatusEffects(_effects);
                while (_rows.Count < _effects.Count) MakeRow();

                Vector2 top;
                float width;
                HudKit.UnderMap(Layer, out top, out width);
                RectTransform clock = HudClock.Plate;
                if (clock != null) top = clock.anchoredPosition - new Vector2(0f, clock.sizeDelta.y + Gap);
                top += Offset.Value;

                // The times only change once a second; five looks a second is plenty.
                bool texts = Time.time >= _nextText;
                if (texts) _nextText = Time.time + 0.2f;

                float height = width * 64f / 320f;
                // Stop above the pickup plates and start the next column, which matters at large GUI sizes.
                float space = top.y - Layer.rect.yMin - HudPickups.Reserved;
                int perColumn = Mathf.Clamp(Mathf.FloorToInt((space + Gap) / (height + Gap)), 1, RowsPerColumn.Value);
                for (int i = 0; i < _rows.Count; i++)
                {
                    Row r = _rows[i];
                    bool on = i < _effects.Count;
                    HudKit.SetActive(r.Rt, on);
                    if (!on) { r.Effect = null; continue; }
                    var pos = top - new Vector2(i / perColumn * (width + Gap), i % perColumn * (height + Gap));
                    if (r.Rt.anchoredPosition != pos) r.Rt.anchoredPosition = pos;
                    Fill(r, _effects[i], width, height, texts);
                }
            }

            private static void Fill(Row r, StatusEffect se, float width, float height, bool texts)
            {
                bool other = r.Effect != se;
                if (other)
                {
                    r.Effect = se;
                    r.Name.text = Localization.instance.Localize(se.m_name);
                }
                if (r.Icon.sprite != se.m_icon) r.Icon.sprite = se.m_icon;
                // Blinks red when the game's icon would.
                Color c = se.m_flashIcon && Mathf.Sin(Time.time * 10f) > 0f ? new Color(1f, 0.5f, 0.5f, 1f) : Color.white;
                if (r.Icon.color != c) r.Icon.color = c;

                bool tall = r.Tall;
                if (other || texts)
                {
                    string time = se.GetIconText() ?? "";
                    if (time != r.TimeShown) { r.TimeShown = time; r.Time.text = time; }
                    tall = Wordy(time);
                }
                Color tc = HudKit.Accent;
                if (r.Time.color != tc) r.Time.color = tc;

                float size = TextSize.Value;
                if (r.Width == width && r.Size == size && r.Tall == tall) return;
                r.Width = width;
                r.Size = size;
                r.Tall = tall;
                float s = width / 320f;   // art pixels to screen units
                r.Rt.sizeDelta = new Vector2(width, height);
                r.Icon.rectTransform.sizeDelta = new Vector2(40f, 40f) * s;
                r.Icon.rectTransform.anchoredPosition = new Vector2(33f - 160f, 0f) * s;
                // The text space runs from the divider to the rune on the right.
                const float left = 76f, right = 290f, time0 = 218f;
                if (tall)
                {
                    float small = size * 0.85f;
                    Put(r.Name, left, right, 13f, 28f, s, small);
                    Put(r.Time, left, right, -13f, 28f, s, small);
                    r.Time.alignment = TextAlignmentOptions.MidlineLeft;
                }
                else
                {
                    Put(r.Name, left, time0, 0f, 56f, s, size);
                    Put(r.Time, time0, right, 0f, 56f, s, size);
                    r.Time.alignment = TextAlignmentOptions.MidlineRight;
                }
            }

            private static void Put(TextMeshProUGUI t, float x0, float x1, float y, float h, float s, float size)
            {
                t.rectTransform.sizeDelta = new Vector2(x1 - x0, h) * s;
                t.rectTransform.anchoredPosition = new Vector2((x0 + x1) / 2f - 160f, y) * s;
                t.fontSize = t.fontSizeMax = size;
                t.fontSizeMin = Mathf.Min(size, 10f);
            }

            // "10:22" and "45s" are times. "Comfort:14" is not, and needs a line of its own.
            private static bool Wordy(string text)
            {
                int letters = 0;
                foreach (char c in text) if (char.IsLetter(c)) letters++;
                return letters > 2 || text.Length > 7;
            }
        }
    }
}
