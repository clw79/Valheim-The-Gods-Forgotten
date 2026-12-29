using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // Shared by the HUD features (HudPanel, HudMinimap, HudClock, HudStatus, HudCompass, HudPickups):
    // hiding the game's own pieces, making pictures and text, and finding the space under the small map.
    internal static class HudKit
    {
        // ---------------------------------------------------------------- hiding the game's pieces

        // What a hidden piece looked like before, so it can be put back exactly.
        private class Hidden
        {
            public CanvasGroup Group;
            public float Alpha;
            public bool Raycasts, Interactable;
        }

        private static readonly Dictionary<RectTransform, Hidden> _hidden = new Dictionary<RectTransform, Hidden>();

        // Hides a piece by making it see-through rather than switching it off: the game keeps switching these on
        // and off itself, and would undo that. Call it every frame, because the game's fade animations can write
        // to the same value.
        internal static void SetHidden(RectTransform rt, bool hide)
        {
            if (rt == null) return;
            Hidden h;
            bool known = _hidden.TryGetValue(rt, out h);
            if (!hide)
            {
                if (!known) return;
                _hidden.Remove(rt);
                if (h.Group == null) return;
                h.Group.alpha = h.Alpha;
                h.Group.blocksRaycasts = h.Raycasts;
                h.Group.interactable = h.Interactable;
                return;
            }
            if (!known || h.Group == null)
            {
                var g = rt.GetComponent<CanvasGroup>();
                if (g == null) g = rt.gameObject.AddComponent<CanvasGroup>();
                h = new Hidden { Group = g, Alpha = g.alpha, Raycasts = g.blocksRaycasts, Interactable = g.interactable };
                _hidden[rt] = h;
            }
            if (h.Group.alpha != 0f) h.Group.alpha = 0f;
            if (h.Group.blocksRaycasts) h.Group.blocksRaycasts = false;
            if (h.Group.interactable) h.Group.interactable = false;
        }

        // ---------------------------------------------------------------- our own pieces

        // A layer over the whole screen for one feature. It sits inside the game's HUD, so it goes away with it
        // (Ctrl+F3, cutscenes), and behind the build menu and other windows.
        internal static RectTransform Layer(Hud hud, string name)
        {
            // The HUD is new, so pieces hidden on the last one are gone.
            var gone = new List<RectTransform>();
            foreach (RectTransform rt in _hidden.Keys) if (rt == null) gone.Add(rt);
            foreach (RectTransform rt in gone) _hidden.Remove(rt);

            if (hud.m_rootObject == null) return null;
            RectTransform layer = Child(name, hud.m_rootObject.transform, Vector2.zero, Vector2.zero);
            layer.anchorMin = Vector2.zero;
            layer.anchorMax = Vector2.one;
            layer.offsetMin = layer.offsetMax = Vector2.zero;
            layer.SetAsFirstSibling();
            return layer;
        }

        // In the world and not looking at the big map.
        internal static bool InPlay()
        {
            var p = Player.m_localPlayer;
            return p != null && !p.IsDead() && !Minimap.IsOpen();
        }

        internal static RectTransform Child(string name, Transform parent, Vector2 size, Vector2 pos)
        {
            var rt = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rt.SetParent(parent, false);
            rt.sizeDelta = size;
            rt.anchoredPosition = pos;
            return rt;
        }

        internal static Image Picture(string name, Transform parent, Vector2 size, Vector2 pos, Sprite sprite)
        {
            var img = Child(name, parent, size, pos).gameObject.AddComponent<Image>();
            img.sprite = sprite;
            img.raycastTarget = false;   // never catch mouse clicks
            return img;
        }

        // Text in the game's own font. The box is placed by its middle.
        internal static TextMeshProUGUI Text(Transform parent, Vector2 box, Vector2 pos, TextAlignmentOptions align)
        {
            var t = Child("Text", parent, box, pos).gameObject.AddComponent<TextMeshProUGUI>();
            TMP_Text game = Hud.instance != null ? Hud.instance.m_healthText : null;
            if (game != null && game.font != null) t.font = game.font;
            t.fontStyle = FontStyles.Bold;
            t.alignment = align;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.overflowMode = TextOverflowModes.Ellipsis;
            t.raycastTarget = false;
            t.text = "";
            return t;
        }

        internal static void SetActive(Component c, bool on)
        {
            if (c != null && c.gameObject.activeSelf != on) c.gameObject.SetActive(on);
        }

        internal static readonly Color White = new Color(0.95f, 0.97f, 1f, 1f);

        // The mod's accent colour (rune blue, unless changed in [MenuColors]).
        internal static Color Accent
        {
            get { return MenuColors.Accent != null ? MenuColors.Accent.Value : new Color(0.47f, 0.86f, 1f, 1f); }
        }

        // ---------------------------------------------------------------- the column under the small map

        private static readonly Vector3[] _corners = new Vector3[4];

        internal const float MapFrameSize = 256f;   // the frame picture
        internal const float MapFrameHole = 232f;   // the part of it the map shows through
        private const float NoMapWidth = 204f;

        // Where the clock and the status rows hang: the middle of the small map's lower edge (or of the frame
        // around it) in the layer's own units, and how wide the frame is. Without a small map (a world with the
        // map turned off) it is the upper right corner of the screen.
        internal static void UnderMap(RectTransform layer, out Vector2 top, out float width)
        {
            Minimap map = Minimap.instance;
            RectTransform pic = map != null && map.m_mapImageSmall != null ? map.m_mapImageSmall.rectTransform : null;
            if (pic != null && pic.gameObject.activeInHierarchy && pic.rect.width > 1f)
            {
                pic.GetWorldCorners(_corners);
                Vector2 left = layer.InverseTransformPoint(_corners[0]), right = layer.InverseTransformPoint(_corners[3]);
                float map0 = right.x - left.x;
                width = map0 * MapFrameSize / MapFrameHole;
                top = (left + right) * 0.5f - new Vector2(0f, (width - map0) * 0.5f + 4f);
                return;
            }
            width = NoMapWidth;
            Rect r = layer.rect;
            top = new Vector2(r.xMax - 24f - width * 0.5f, r.yMax - 24f);
        }

        // ---------------------------------------------------------------- running a piece safely

        // One HUD piece: built once per HUD, updated every frame. If it fails it switches itself off, removes what
        // it drew and gives the game's own piece back, and the rest of the HUD carries on.
        internal abstract class Piece
        {
            protected RectTransform Layer { get; private set; }
            private readonly string _name;
            private bool _broken, _built;

            protected Piece(string name) { _name = name; }

            // The pictures it can't do without (names as in HudPanel.Art).
            protected abstract string[] Pictures { get; }
            protected abstract void Build();
            protected abstract void Tick(Hud hud);
            // Put the game's own piece back. Called when this one is off or broken.
            protected virtual void Restore(Hud hud) { }
            protected abstract bool Enabled { get; }

            internal void NewHud(Hud hud)
            {
                _broken = _built = false;
                Forget();
                Layer = HudKit.Layer(hud, "TGF_" + _name);
            }

            // Drop references to the last HUD's objects.
            protected virtual void Forget() { }

            internal void Update(Hud hud)
            {
                if (_broken || Layer == null) return;
                try
                {
                    if (!Enabled)
                    {
                        HudKit.SetActive(Layer, false);
                        Restore(hud);
                        return;
                    }
                    if (!_built)
                    {
                        foreach (string p in Pictures)
                            if (HudPanel.Art(p) == null) throw new Exception("picture missing: " + p);
                        Build();
                        _built = true;
                    }
                    HudKit.SetActive(Layer, true);
                    Tick(hud);
                }
                catch (Exception ex)
                {
                    _broken = true;
                    Plugin.Log.LogError(_name + ": switched off, the game's own version is back.\n" + ex);
                    HudKit.SetActive(Layer, false);
                    try { Restore(hud); }
                    catch (Exception again) { Plugin.Log.LogError(_name + ": could not put the game's version back\n" + again); }
                }
            }
        }
    }
}
