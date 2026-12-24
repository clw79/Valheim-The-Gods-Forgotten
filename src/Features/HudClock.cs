using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace TheGodsForgotten
{
    // HUD clock: the day and the time on a steel plate under the small map.
    //
    // EnvMan.GetDay() is the day number. EnvMan.GetDayFraction() goes from 0 to 1 through the day, with sunrise at
    // 0.25 and dusk at 0.75, so times 24 it is a clock where the sun rises at 6:00 and sets at 18:00. The game
    // counts from the server's time, so everyone in a world sees the same clock.
    [Feature(680)]
    internal static class HudClock
    {
        private const string Section = "HudClock";

        internal static ConfigEntry<bool> Enabled, TwelveHour, ShowDay;
        internal static ConfigEntry<string> DayWord;
        internal static ConfigEntry<float> TextSize;
        internal static ConfigEntry<Vector2> Offset;

        private static readonly View _view = new View();

        // The clock's plate while it is showing, so the status rows can hang under it.
        internal static RectTransform Plate { get { return _view.Plate; } }

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Show the day and time on a steel plate under the small map. Every setting here applies right away.");
            TwelveHour = config.Bind(Section, "TwelveHour", false,
                "Show 1:25 PM instead of 13:25.");
            ShowDay = config.Bind(Section, "ShowDay", true, "Show the day number in front of the time.");
            DayWord = config.Bind(Section, "DayWord", "Day", "The word in front of the day number.");
            TextSize = config.Bind(Section, "TextSize", 17f,
                new ConfigDescription("Size of the text.", new AcceptableValueRange<float>(10f, 24f)));
            Offset = config.Bind(Section, "Offset", Vector2.zero,
                "Moves the clock from its place under the small map (x right, y up). The status rows move along.");
            Plugin.Harmony.PatchAll(typeof(Patches));
        }

        [HarmonyPatch]
        private static class Patches
        {
            [HarmonyPostfix]
            [HarmonyPatch(typeof(Hud), "Awake")]
            private static void AwakePostfix(Hud __instance) { _view.NewHud(__instance); }

            [HarmonyPostfix]
            [HarmonyPatch(typeof(Hud), "LateUpdate")]
            private static void LateUpdatePostfix(Hud __instance) { _view.Update(__instance); }
        }

        private class View : HudKit.Piece
        {
            private RectTransform _plate;
            private TextMeshProUGUI _text;
            private int _minute = -1;
            private float _nextText;

            public View() : base("HudClock") { }
            protected override bool Enabled { get { return HudClock.Enabled.Value; } }
            protected override string[] Pictures { get { return new[] { "clock_panel" }; } }

            internal RectTransform Plate { get { return _plate != null && _plate.gameObject.activeInHierarchy ? _plate : null; } }

            protected override void Forget() { _plate = null; _minute = -1; }

            protected override void Build()
            {
                _plate = HudKit.Picture("Plate", Layer, Vector2.zero, Vector2.zero, HudPanel.Art("clock_panel")).rectTransform;
                _plate.pivot = new Vector2(0.5f, 1f);
                _text = HudKit.Text(_plate, Vector2.zero, Vector2.zero, TextAlignmentOptions.Center);
                _text.color = HudKit.White;
            }

            protected override void Tick(Hud hud)
            {
                bool show = HudKit.InPlay() && EnvMan.instance != null && ZNet.instance != null;
                HudKit.SetActive(_plate, show);
                if (!show) return;

                Vector2 top;
                float width;
                HudKit.UnderMap(Layer, out top, out width);
                var size = new Vector2(width, width * 64f / 320f);   // the picture's own shape
                if (_plate.sizeDelta != size)
                {
                    _plate.sizeDelta = size;
                    _text.rectTransform.sizeDelta = new Vector2(width * 0.76f, size.y);   // between the two runes
                }
                Vector2 pos = top + Offset.Value;
                if (_plate.anchoredPosition != pos) _plate.anchoredPosition = pos;
                if (_text.fontSize != TextSize.Value) _text.fontSize = TextSize.Value;
                UpdateText();
            }

            // New text only when the minute changes, or once a second so config changes show.
            private void UpdateText()
            {
                EnvMan env = EnvMan.instance;
                int day = env.GetDay();
                int minute = Mathf.FloorToInt(Mathf.Repeat(env.GetDayFraction(), 1f) * 1440f) % 1440;
                int stamp = day * 1440 + minute;
                if (stamp == _minute && Time.unscaledTime < _nextText) return;
                _minute = stamp;
                _nextText = Time.unscaledTime + 1f;

                int h = minute / 60;
                string time = TwelveHour.Value
                    ? (h % 12 == 0 ? 12 : h % 12) + ":" + (minute % 60).ToString("00") + (h < 12 ? " AM" : " PM")
                    : h.ToString("00") + ":" + (minute % 60).ToString("00");
                string text = ShowDay.Value ? (DayWord.Value + " " + day).Trim() + "   " + time : time;
                if (_text.text != text) _text.text = text;
            }
        }
    }
}
