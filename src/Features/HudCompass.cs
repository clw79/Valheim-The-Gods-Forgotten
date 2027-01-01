using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // HUD compass: a steel strip at the top of the screen. The letters and ticks slide past as you turn the
    // camera; the blue marker in the middle is where you are looking. North is up on the game's map (+z).
    [Feature(700)]
    internal static class HudCompass
    {
        private const string Section = "HudCompass";

        internal static ConfigEntry<bool> Enabled, HideForBars, HideForSlots;
        internal static ConfigEntry<float> Width, Degrees;
        internal static ConfigEntry<Vector2> Offset;

        private static readonly View _view = new View();

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Show a steel compass strip at the top of the screen. Every setting here applies right away.");
            Width = config.Bind(Section, "Width", 410f,
                new ConfigDescription("Width of the strip. The height follows.", new AcceptableValueRange<float>(250f, 900f)));
            Degrees = config.Bind(Section, "Degrees", 180f,
                new ConfigDescription("How much of the horizon the strip shows, in degrees.", new AcceptableValueRange<float>(60f, 330f)));
            HideForBars = config.Bind(Section, "HideForBars", true,
                "Hide the compass while a boss's health bar or a raid's name is showing, since the game puts those at the top too.");
            HideForSlots = config.Bind(Section, "HideForSlots", true,
                "Hide the compass while the extra slots panel is open, since that panel covers it.");
            Offset = config.Bind(Section, "Offset", new Vector2(0f, -20f),
                "Where the strip sits, from the middle of the screen's upper edge (x right, y up).");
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

        private class Mark
        {
            public RectTransform Rt;
            public CanvasGroup Group;
            public float Degree;
        }

        private class View : HudKit.Piece
        {
            // The strip is built at the picture's size (600 x 48) and scaled as a whole.
            private const float ArtWidth = 600f, ArtHeight = 48f;
            private const float Room = 510f;      // between the two runes
            private static readonly string[] Names = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };

            private RectTransform _strip;
            private readonly List<Mark> _marks = new List<Mark>();
            private TextMeshProUGUI _north;

            public View() : base("HudCompass") { }
            protected override bool Enabled { get { return HudCompass.Enabled.Value; } }
            protected override string[] Pictures { get { return new[] { "compass_strip", "compass_marker" }; } }
            protected override void Forget() { _strip = null; _marks.Clear(); }

            protected override void Build()
            {
                _strip = HudKit.Picture("Strip", Layer, new Vector2(ArtWidth, ArtHeight), Vector2.zero, HudPanel.Art("compass_strip")).rectTransform;
                _strip.anchorMin = _strip.anchorMax = new Vector2(0.5f, 1f);
                _strip.pivot = new Vector2(0.5f, 1f);
                for (int d = 0; d < 360; d += 15)
                {
                    bool named = d % 45 == 0;
                    var m = new Mark { Degree = d, Rt = HudKit.Child("Mark" + d, _strip, Vector2.zero, Vector2.zero) };
                    m.Group = m.Rt.gameObject.AddComponent<CanvasGroup>();
                    m.Group.blocksRaycasts = false;
                    float tall = named ? 9f : 6f;
                    Image tick = HudKit.Picture("Tick", m.Rt, new Vector2(2f, tall), new Vector2(0f, -18f + tall / 2f), null);
                    tick.color = new Color(0.69f, 0.78f, 0.83f, 1f);
                    if (named)
                    {
                        TextMeshProUGUI t = HudKit.Text(m.Rt, new Vector2(60f, 30f), new Vector2(0f, 6f), TextAlignmentOptions.Center);
                        t.text = Names[d / 45];
                        t.fontSize = d % 90 == 0 ? 25f : 21f;
                        t.color = HudKit.White;
                        if (d == 0) _north = t;
                    }
                    _marks.Add(m);
                }
                // The marker's point hangs a little below the strip.
                HudKit.Picture("Marker", _strip, new Vector2(24f, 36f), new Vector2(0f, -26f), HudPanel.Art("compass_marker"));
            }

            protected override void Tick(Hud hud)
            {
                Camera cam = Utils.GetMainCamera();
                bool busy = HideForBars.Value &&
                    ((hud.m_eventBar != null && hud.m_eventBar.activeSelf) || (EnemyHud.instance != null && EnemyHud.instance.ShowingBossHud()));
                bool covered = HideForSlots.Value && InventoryGui.IsVisible() && ExtraSlots.PanelShown;
                bool show = HudKit.InPlay() && cam != null && !busy && !covered;
                HudKit.SetActive(_strip, show);
                if (!show) return;

                float s = Width.Value / ArtWidth;
                if (_strip.localScale.x != s) _strip.localScale = new Vector3(s, s, 1f);
                if (_strip.anchoredPosition != Offset.Value) _strip.anchoredPosition = Offset.Value;
                Color accent = HudKit.Accent;
                if (_north.color != accent) _north.color = accent;

                float heading = cam.transform.eulerAngles.y;   // 0 is north, 90 is east
                float half = Degrees.Value / 2f;
                foreach (Mark m in _marks)
                {
                    float away = Mathf.DeltaAngle(heading, m.Degree) / half;   // -1 is the left end, 1 the right end
                    bool on = Mathf.Abs(away) < 1f;
                    HudKit.SetActive(m.Rt, on);
                    if (!on) continue;
                    m.Rt.anchoredPosition = new Vector2(away * Room / 2f, 0f);
                    m.Group.alpha = Mathf.Clamp01((1f - Mathf.Abs(away)) * 6f);   // fades out near the ends
                }
            }
        }
    }
}
