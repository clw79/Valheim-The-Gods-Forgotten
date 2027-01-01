using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // HUD pickup notices: what you pick up shows on steel plates in the lower right corner, newest at the bottom,
    // instead of one at a time in the upper left. More of the same item adds to the plate that is already there.
    //
    // Humanoid.ShowPickupMessage sends "$msg_added <item>" to MessageHud.ShowMessage. A prefix there takes those
    // messages and lets every other one through.
    [Feature(710)]
    internal static class HudPickups
    {
        private const string Section = "HudPickups";
        private const string Added = "$msg_added";

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<float> Seconds, Width, TextSize;
        internal static ConfigEntry<int> MaxPlates;
        internal static ConfigEntry<Vector2> Offset;

        private static readonly View _view = new View();

        // How much of the right edge a full stack of plates takes, from the bottom of the screen up.
        internal static float Reserved
        {
            get { return Enabled != null && Enabled.Value ? Offset.Value.y + MaxPlates.Value * (Width.Value * 72f / 360f + 3f) : 0f; }
        }

        // The game's message log, shown in the compendium. Private, so found by name.
        private static readonly MethodInfo AddLog = AccessTools.Method(typeof(MessageHud), "AddLog", new[] { typeof(string) });

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Show picked up items on steel plates in the lower right corner instead of the upper left. " +
                "Every setting here applies right away.");
            Seconds = config.Bind(Section, "Seconds", 4f,
                new ConfigDescription("How long a plate stays.", new AcceptableValueRange<float>(1f, 20f)));
            MaxPlates = config.Bind(Section, "MaxPlates", 6,
                new ConfigDescription("The most plates at once. The oldest goes first.", new AcceptableValueRange<int>(1, 12)));
            Width = config.Bind(Section, "Width", 250f,
                new ConfigDescription("Width of a plate. The height follows.", new AcceptableValueRange<float>(160f, 500f)));
            TextSize = config.Bind(Section, "TextSize", 17f,
                new ConfigDescription("Size of the text. Long names shrink to fit.", new AcceptableValueRange<float>(10f, 28f)));
            Offset = config.Bind(Section, "Offset", new Vector2(-24f, 150f),
                "Where the lowest plate sits, from the lower right corner of the screen (x right, y up).");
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

            // Returns false when the plate shows the message, so the game doesn't show it as well.
            [HarmonyPrefix]
            [HarmonyPatch(typeof(MessageHud), "ShowMessage")]
            private static bool ShowMessagePrefix(MessageHud __instance, MessageHud.MessageType type, string text, int amount, Sprite icon, bool log)
            {
                if (type != MessageHud.MessageType.TopLeft || text == null || !text.StartsWith(Added, StringComparison.Ordinal)) return true;
                if (!_view.Ready || Hud.IsUserHidden()) return true;
                string item = Localization.instance.Localize(text.Substring(Added.Length).Trim());
                if (item.Length == 0 || !_view.Add(item, Mathf.Max(1, amount), icon)) return true;
                if (log && AddLog != null) AddLog.Invoke(__instance, new object[] { Localization.instance.Localize(text) });
                return false;
            }
        }

        private class Plate
        {
            public RectTransform Rt;
            public CanvasGroup Group;
            public Image Icon;
            public TextMeshProUGUI Name, Count;
            public string Item;
            public int Amount;
            public float Until;
        }

        private class View : HudKit.Piece
        {
            private const float Gap = 3f;
            private readonly List<Plate> _shown = new List<Plate>();   // oldest first
            private readonly Stack<Plate> _spare = new Stack<Plate>();
            private bool _ready;

            public View() : base("HudPickups") { }
            protected override bool Enabled { get { return HudPickups.Enabled.Value; } }
            protected override string[] Pictures { get { return new[] { "pickup_panel" }; } }

            // Built, on and working. Otherwise the game keeps its own messages.
            internal bool Ready { get { return _ready && Layer != null; } }

            protected override void Build() { }
            protected override void Forget() { _shown.Clear(); _spare.Clear(); _ready = false; }
            protected override void Restore(Hud hud)
            {
                _ready = false;
                for (int i = _shown.Count - 1; i >= 0; i--) Drop(i);
            }

            private Plate MakePlate()
            {
                var p = new Plate();
                p.Rt = HudKit.Picture("Plate", Layer, Vector2.zero, Vector2.zero, HudPanel.Art("pickup_panel")).rectTransform;
                p.Rt.anchorMin = p.Rt.anchorMax = p.Rt.pivot = new Vector2(1f, 0f);
                p.Group = p.Rt.gameObject.AddComponent<CanvasGroup>();
                p.Group.blocksRaycasts = false;
                p.Icon = HudKit.Picture("Icon", p.Rt, Vector2.zero, Vector2.zero, null);
                p.Icon.preserveAspect = true;
                p.Name = HudKit.Text(p.Rt, Vector2.zero, Vector2.zero, TextAlignmentOptions.MidlineLeft);
                p.Name.color = HudKit.White;
                p.Name.enableAutoSizing = true;
                p.Count = HudKit.Text(p.Rt, Vector2.zero, Vector2.zero, TextAlignmentOptions.MidlineRight);
                return p;
            }

            // False when it could not be shown, so the game shows it instead.
            internal bool Add(string item, int amount, Sprite icon)
            {
                try
                {
                    int at = _shown.FindIndex(x => x.Item == item);
                    Plate p;
                    if (at >= 0)
                    {
                        p = _shown[at];
                        _shown.RemoveAt(at);
                    }
                    else
                    {
                        while (_shown.Count >= MaxPlates.Value) Drop(0);
                        p = _spare.Count > 0 ? _spare.Pop() : MakePlate();
                        p.Item = item;
                        p.Amount = 0;
                        p.Name.text = item;
                        p.Icon.sprite = icon;
                        p.Icon.enabled = icon != null;
                        HudKit.SetActive(p.Rt, true);
                    }
                    p.Amount += amount;
                    p.Count.text = p.Amount > 1 ? "x" + p.Amount : "";
                    p.Until = Time.time + Seconds.Value;
                    _shown.Add(p);
                    return true;
                }
                catch (Exception ex)
                {
                    _ready = false;
                    Plugin.Log.LogError("HudPickups: could not show a pickup, so the game shows it\n" + ex);
                    return false;
                }
            }

            private void Drop(int i)
            {
                Plate p = _shown[i];
                _shown.RemoveAt(i);
                if (p.Rt == null) return;
                HudKit.SetActive(p.Rt, false);
                _spare.Push(p);
            }

            protected override void Tick(Hud hud)
            {
                _ready = true;
                for (int i = _shown.Count - 1; i >= 0; i--)
                    if (Time.time >= _shown[i].Until) Drop(i);

                bool play = HudKit.InPlay();
                float s = Width.Value / 360f, height = 72f * s;   // art pixels to screen units
                for (int i = 0; i < _shown.Count; i++)
                {
                    Plate p = _shown[i];
                    float left = p.Until - Time.time;
                    p.Group.alpha = play ? Mathf.Clamp01(left) : 0f;   // fades during its last second
                    p.Rt.anchoredPosition = Offset.Value + new Vector2(0f, (_shown.Count - 1 - i) * (height + Gap));
                    p.Count.color = HudKit.Accent;
                    var size = new Vector2(Width.Value, height);
                    if (p.Rt.sizeDelta == size && p.Name.fontSizeMax == TextSize.Value) continue;
                    p.Rt.sizeDelta = size;
                    p.Icon.rectTransform.sizeDelta = new Vector2(46f, 46f) * s;
                    p.Icon.rectTransform.anchoredPosition = new Vector2(40f - 180f, 0f) * s;
                    Put(p.Name, 92f, 268f, s);
                    Put(p.Count, 268f, 328f, s);
                }
            }

            private static void Put(TextMeshProUGUI t, float x0, float x1, float s)
            {
                t.rectTransform.sizeDelta = new Vector2(x1 - x0, 60f) * s;
                t.rectTransform.anchoredPosition = new Vector2((x0 + x1) / 2f - 180f, 0f) * s;
                t.fontSize = t.fontSizeMax = TextSize.Value;
                t.fontSizeMin = Mathf.Min(10f, TextSize.Value);
            }
        }
    }
}
