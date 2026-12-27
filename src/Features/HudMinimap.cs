using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // HUD minimap frame: a carved steel edge around the small map in the upper right corner.
    // The map itself is the game's (Minimap.m_mapImageSmall); the frame is one picture with a hole, laid over it.
    [Feature(670)]
    internal static class HudMinimap
    {
        private const string Section = "HudMinimap";
        internal static ConfigEntry<bool> Enabled;

        private static readonly View _view = new View();

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Put a carved steel frame around the small map. Applies right away.");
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
            private Image _frame;
            private RawImage _map;

            public View() : base("HudMinimap") { }
            protected override bool Enabled { get { return HudMinimap.Enabled.Value; } }
            protected override string[] Pictures { get { return new[] { "minimap_frame" }; } }
            protected override void Build() { }
            protected override void Forget() { _frame = null; _map = null; }
            protected override void Restore(Hud hud) { HudKit.SetActive(_frame, false); }

            protected override void Tick(Hud hud)
            {
                RawImage map = Minimap.instance != null ? Minimap.instance.m_mapImageSmall : null;
                if (map == null) return;
                if (_frame == null || _map != map)
                {
                    // Right after the map in the same parent: over the map's edge, and hidden whenever the map is.
                    _map = map;
                    _frame = HudKit.Picture("TGF_MapFrame", map.transform.parent, Vector2.zero, Vector2.zero, HudPanel.Art("minimap_frame"));
                    _frame.transform.SetSiblingIndex(map.transform.GetSiblingIndex() + 1);
                }
                HudKit.SetActive(_frame, map.gameObject.activeSelf);

                RectTransform from = map.rectTransform, to = _frame.rectTransform;
                Vector2 grow = from.rect.size * (HudKit.MapFrameSize / HudKit.MapFrameHole - 1f);
                Vector2 size = from.sizeDelta + grow;
                if (to.pivot != from.pivot) to.pivot = from.pivot;
                if (to.anchorMin != from.anchorMin) to.anchorMin = from.anchorMin;
                if (to.anchorMax != from.anchorMax) to.anchorMax = from.anchorMax;
                if (to.sizeDelta != size) to.sizeDelta = size;
                // Grows from the pivot, so move it back to stay centred on the map.
                Vector2 pos = from.anchoredPosition + Vector2.Scale(grow, from.pivot - new Vector2(0.5f, 0.5f));
                if (to.anchoredPosition != pos) to.anchoredPosition = pos;
                if (to.localScale != from.localScale) to.localScale = from.localScale;
            }
        }
    }
}
