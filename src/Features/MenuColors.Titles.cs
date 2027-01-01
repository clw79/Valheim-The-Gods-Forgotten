using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // [InGameColors] The last pieces of the window look from Chris's mockup:
    //
    //  - Title wings: a red wing on each side of a window's title. Used on the character panel (your name), the
    //    crafting window, chests, the skills / texts / trophies windows, Settings and the Reforging Station.
    //  - Tab icons: the raven, valknut, shield, trophy and swords on the character panel (InventoryGui.m_info) are
    //    painted gold by the game. They become carved steel, with a glow in the accent colour behind them when pointed at.
    //
    // Both run from the passes that already restyle those windows (ApplyInventory and ApplySettings), and each
    // title or icon is done once.
    internal static partial class MenuColors
    {
        internal static ConfigEntry<bool> TitleWingsEnabled;
        internal static ConfigEntry<float> TitleWingSize;
        internal static ConfigEntry<bool> TabIconsEnabled;
        internal static ConfigEntry<Color> TabIconColor;

        private static void InitTitles(ConfigFile config)
        {
            TitleWingsEnabled = config.Bind(InGameSection, "TitleWings", true,
                "Ornate look only: red wings on both sides of window titles (your name, Crafting, chests, skills, trophies, Settings).");
            TitleWingSize = config.Bind(InGameSection, "TitleWingSize", 1f,
                new ConfigDescription("Size of the title wings (1 = normal). They always shrink to fit the window.",
                    new AcceptableValueRange<float>(0.3f, 2f)));
            TabIconsEnabled = config.Bind(InGameSection, "TabIcons", true,
                "Turn the gold icons on the character panel (raven, valknut, shield, trophy, swords) into carved steel. " +
                "Takes effect the next time you load into a world.");
            TabIconColor = config.Bind(InGameSection, "TabIconColor", new Color(0.87f, 0.91f, 0.94f, 1f),
                "Colour of those icons, as a hex code RRGGBBAA. Default is a light steel. Use 78DBFFFF for the rune blue. " +
                "Takes effect the next time you load into a world.");
        }

        // ---------- title wings ----------

        private static void AddInventoryWings(InventoryGui gui)
        {
            if (!IsOrnate || !TitleWingsEnabled.Value) return;
            WingTitle(gui.m_playerName, gui.m_info, true);
            WingTitle(gui.m_craftingStationName, gui.m_crafting, true, gui.m_craftingStationIcon, gui.m_craftingStationLevelRoot);
            WingTitle(gui.m_containerName, gui.m_container, true, gui.m_takeAllButton, gui.m_stackAllButton, gui.m_containerWeight);
            if (gui.m_skillsDialog != null) WingWindows(gui.m_skillsDialog.transform);
            if (gui.m_textsDialog != null) WingWindows(gui.m_textsDialog.transform);
            if (gui.m_trophiesPanel != null) WingWindows(gui.m_trophiesPanel.transform);
            // The Reforging Station's own window sits beside the game's panels (see ReforgingStation.Window.cs).
            Transform reforge = gui.transform.Find("TheGodsForgotten_ReforgeWindow");
            if (reforge != null) WingWindows(reforge);
        }

        // One title we know. beside = things next to the title that the wings must stay clear of.
        private static void WingTitle(TMP_Text title, RectTransform panel, bool hideOrnaments, params Component[] beside)
        {
            if (title == null || panel == null || !title.gameObject.activeInHierarchy || title.GetComponent<TitleWings>() != null) return;
            // The steel frame can be on the panel itself or on a background picture inside it.
            RectTransform board = panel;
            foreach (Transform t in panel.GetComponentsInChildren<Transform>(true))
                if (t.name == FrameName) { board = (RectTransform)t.parent; break; }
            TitleWings w = title.gameObject.AddComponent<TitleWings>();
            w.Board = board;
            w.Panel = panel;
            w.HideOrnaments = hideOrnaments;
            foreach (Component c in beside)
                if (c != null) w.Beside.Add((RectTransform)c.transform);
        }

        // Windows whose title the game doesn't give us a field for: in every steel-framed panel under root, the
        // title is the biggest short text in the middle of the top edge. A few tries per window, because texts are
        // filled in a moment after it opens.
        private static void WingWindows(Transform root)
        {
            if (!IsOrnate || !TitleWingsEnabled.Value || !root.gameObject.activeInHierarchy) return;
            TMP_Text[] texts = null;
            foreach (Transform frame in root.GetComponentsInChildren<Transform>(false))
            {
                if (frame.name != FrameName) continue;
                var board = (RectTransform)frame.parent;
                WingSearch search = board.GetComponent<WingSearch>() ?? board.gameObject.AddComponent<WingSearch>();
                if (search.Tries >= 6) continue;
                search.Tries++;
                if (texts == null) texts = root.GetComponentsInChildren<TMP_Text>(false);
                Rect r = board.rect;
                TMP_Text best = null;
                foreach (TMP_Text t in texts)
                {
                    if (string.IsNullOrEmpty(t.text) || t.text.Length > 40 || t.textInfo == null || t.textInfo.characterCount == 0) continue;
                    if (t.GetComponentInParent<Selectable>() != null) continue;
                    Vector3 p = board.InverseTransformPoint(t.transform.TransformPoint(t.textBounds.center));
                    if (p.y > r.yMax || p.y < r.yMax - r.height * 0.22f || Mathf.Abs(p.x - r.center.x) > r.width * 0.12f) continue;
                    if (best == null || t.fontSize > best.fontSize) best = t;
                }
                if (best == null) continue;
                search.Tries = 6;
                WingTitle(best, board, false);
            }
        }

        // How often we've looked for this window's title.
        private class WingSearch : MonoBehaviour { internal int Tries; }

        // Sits on a title and keeps a wing on each side of it. The name in the title changes (another crafting
        // station, another chest), so four times a second it measures the words again and moves the wings.
        // They're children of the title, so they hide and fade together with it.
        private class TitleWings : MonoBehaviour
        {
            private const float Aspect = 148f / 34f;   // the picture's width / height
            private const float MinWidth = 36f;
            internal RectTransform Board, Panel;
            internal bool HideOrnaments;
            internal readonly List<RectTransform> Beside = new List<RectTransform>();
            private TMP_Text _text;
            private Image _left, _right;
            private float _next;
            private bool _shown;
            private readonly List<Image> _hidden = new List<Image>();   // the game's lines we switched off

            private void Awake()
            {
                _text = GetComponent<TMP_Text>();
                _left = Make("TheGodsForgotten_WingLeft", false);
                _right = Make("TheGodsForgotten_WingRight", true);
            }

            private void OnEnable() { _next = 0f; }

            private Image Make(string wingName, bool mirrored)
            {
                Image img = Child(transform, wingName, transform.childCount);
                img.sprite = Ornate("Wing");
                img.enabled = false;
                RectTransform rt = img.rectTransform;
                // Anchored at the title's own zero point, so positions are the same numbers as the text's.
                rt.anchorMin = rt.anchorMax = ((RectTransform)transform).pivot;
                rt.pivot = new Vector2(1f, 0.5f);
                if (mirrored) rt.localScale = new Vector3(-1f, 1f, 1f);
                return img;
            }

            private void LateUpdate()
            {
                if (Time.unscaledTime < _next) return;
                _next = Time.unscaledTime + 0.25f;
                bool show = Place();
                _left.enabled = _right.enabled = show;
                if (show == _shown) return;
                _shown = show;
                if (!HideOrnaments) return;
                if (show) HideOldOrnaments();
                else ShowOldOrnaments();
            }

            private bool Place()
            {
                if (!Enabled.Value || !IsOrnate || !TitleWingsEnabled.Value || Board == null) return false;
                if (string.IsNullOrEmpty(_text.text) || _text.textInfo == null || _text.textInfo.characterCount == 0) return false;
                Bounds b = _text.textBounds;
                if (b.size.x < 1f || b.size.x > 5000f) return false;
                float size = _text.fontSize;
                float gap = size * 0.45f;
                float half = b.extents.x + gap;       // from the middle of the title to where a wing starts
                Rect board = InTitle(Board);
                float end = Mathf.Min(b.center.x - board.xMin, board.xMax - b.center.x) - 34f;   // and where it must stop
                foreach (RectTransform o in Beside)
                {
                    if (o == null || !o.gameObject.activeInHierarchy) continue;
                    Rect r = InTitle(o);
                    if (r.width > board.width * 0.4f || r.yMin > b.max.y || r.yMax < b.min.y) continue;
                    bool left = r.center.x < b.center.x;
                    float near = left ? b.center.x - r.xMax : r.xMin - b.center.x;
                    float far = left ? b.center.x - r.xMin : r.xMax - b.center.x;
                    // Usually the wing fits between the title and the thing beside it (the workbench picture, the level
                    // star). If they sit too close together, the wing goes on the far side instead. Both wings always
                    // get the same place, so the title stays centred between them.
                    if (near - half - gap >= MinWidth) end = Mathf.Min(end, near - gap);
                    else half = Mathf.Max(half, far + gap);
                }
                float width = Mathf.Min(end - half, size * 4.5f * TitleWingSize.Value);
                if (width < MinWidth) return false;        // no room: better no wings than squeezed ones
                Set(_left, b.center.x - half, b.center.y, width);
                Set(_right, b.center.x + half, b.center.y, width);
                return true;
            }

            private static void Set(Image wing, float x, float y, float width)
            {
                wing.rectTransform.anchoredPosition = new Vector2(x, y);
                wing.rectTransform.sizeDelta = new Vector2(width, width / Aspect);
            }

            // Another part's box in the title's coordinates.
            private Rect InTitle(RectTransform rt)
            {
                var c = new Vector3[4];
                rt.GetWorldCorners(c);
                Vector3 a = transform.InverseTransformPoint(c[0]), d = transform.InverseTransformPoint(c[2]);
                return Rect.MinMaxRect(Mathf.Min(a.x, d.x), Mathf.Min(a.y, d.y), Mathf.Max(a.x, d.x), Mathf.Max(a.y, d.y));
            }

            // The game draws its own thin copper lines beside these titles, right where the wings go. Any flat, wide
            // picture there that isn't ours, a button or an icon is switched off, for as long as the wings show.
            private void HideOldOrnaments()
            {
                Rect l = InTitle(_left.rectTransform), r = InTitle(_right.rectTransform);
                foreach (Image img in Panel.GetComponentsInChildren<Image>(false))
                {
                    if (!img.enabled || img.sprite == null || img.name.StartsWith("TheGodsForgotten_") || Beside.Contains(img.rectTransform)) continue;
                    if (img.GetComponent<Mask>() != null || img.GetComponentInParent<Selectable>() != null) continue;
                    Rect o = InTitle(img.rectTransform);
                    if (o.height > 50f || o.width < 60f || o.width < o.height * 3f || !(o.Overlaps(l) || o.Overlaps(r))) continue;
                    img.enabled = false;
                    _hidden.Add(img);
                    Plugin.Log.LogInfo("TitleWings: hid the game's line '" + img.name + "' (picture " + img.sprite.name + ") beside '" + _text.text + "'.");
                }
            }

            // The wings went away (switched off, or no room beside a long name): the game's own lines come back.
            private void ShowOldOrnaments()
            {
                foreach (Image img in _hidden)
                    if (img != null) img.enabled = true;
                _hidden.Clear();
            }
        }

        // ---------- tab icons ----------

        private static void StyleTabIcons(InventoryGui gui)
        {
            if (!TabIconsEnabled.Value || gui.m_info == null) return;
            foreach (Selectable sel in gui.m_info.GetComponentsInChildren<Selectable>(false))
            {
                if (sel.GetComponent<TabIconMark>() != null) continue;
                sel.gameObject.AddComponent<TabIconMark>();
                Image icon = IconOf(sel);
                if (icon == null) continue;
                Sprite steel = SteelSprite(icon.sprite);
                if (steel == null) continue;
                Plugin.Log.LogInfo("TabIcons: '" + sel.name + "' picture " + icon.sprite.name + ", " + sel.transition + ".");
                icon.sprite = steel;
                icon.overrideSprite = null;
                Color plain = new Color(1f, 1f, 1f, icon.color.a);
                icon.color = plain;
                // ButtonImageColor puts its remembered colour back every frame, so change that too.
                foreach (ButtonImageColor bic in sel.GetComponentsInChildren<ButtonImageColor>(true))
                    if (bic.m_image == icon) ImageDefault(bic) = plain;
                // Pointing at a tab lights up a soft round glow behind its icon: make that the accent colour too.
                if (sel.transition != Selectable.Transition.ColorTint || sel.targetGraphic == icon) continue;
                ColorBlock cb = sel.colors;
                Color glow = Accent.Value;
                glow.a = cb.highlightedColor.a;
                cb.highlightedColor = glow;
                sel.colors = cb;
            }
        }

        private class TabIconMark : MonoBehaviour { }

        // The icon on a tab: its biggest picture that isn't a frame, a plate, the hover glow or a controller hint. A switch's
        // "on" picture (the PvP shield) is left alone, so on and off still look different.
        private static Image IconOf(Selectable sel)
        {
            Toggle toggle = sel as Toggle;
            Image best = null;
            float bestArea = 400f;
            foreach (Image img in sel.GetComponentsInChildren<Image>(false))
            {
                if (!img.enabled || img.sprite == null || img.color.a < 0.05f || IsOrnateSprite(img.sprite)) continue;
                if (toggle != null && toggle.graphic != null && img.transform.IsChildOf(toggle.graphic.transform)) continue;
                string n = img.name.ToLowerInvariant();
                // The raven's picture is called texts_button, which sounds like a button plate, so trust an object named "Icon".
                if (n != "icon" && IsUiPicture(img.sprite)) continue;
                // "Background" (picture point3) is the glow behind the icon, bigger than the icon itself.
                if (n == "background" || img.sprite.name.StartsWith("point") || n.Contains("hint") || n.Contains("gamepad")) continue;
                Rect r = img.rectTransform.rect;
                if (r.width * r.height <= bestArea) continue;
                bestArea = r.width * r.height;
                best = img;
            }
            return best;
        }

        private static readonly Dictionary<Sprite, Sprite> _steel = new Dictionary<Sprite, Sprite>();

        // A steel copy of an icon: its light and dark parts are kept, the colour is replaced, and it gets darker
        // towards the bottom like the lettering and icons in the mockup.
        private static Sprite SteelSprite(Sprite sp)
        {
            Sprite result;
            if (_steel.TryGetValue(sp, out result)) return result;
            try
            {
                Rect r = sp.textureRect;
                int w = Mathf.RoundToInt(r.width), h = Mathf.RoundToInt(r.height);
                if (w > 0 && h > 0 && w <= 1024 && h <= 1024)
                {
                    Texture2D tex = ReadRegion(sp.texture, r, w, h);
                    Color32[] px = tex.GetPixels32();
                    int max = 1;
                    foreach (Color32 p in px)
                        if (p.a > 100) max = Mathf.Max(max, Mathf.Max(p.r, Mathf.Max(p.g, p.b)));
                    Color steel = TabIconColor.Value;
                    for (int y = 0; y < h; y++)
                    {
                        float shade = Mathf.Lerp(0.62f, 1f, (y + 0.5f) / h);   // row 0 is the bottom
                        for (int x = 0; x < w; x++)
                        {
                            Color32 p = px[y * w + x];
                            float v = Mathf.Min(1f, Mathf.Max(p.r, Mathf.Max(p.g, p.b)) / (float)max) * shade;
                            px[y * w + x] = new Color(steel.r * v, steel.g * v, steel.b * v, p.a / 255f * steel.a);
                        }
                    }
                    UnityEngine.Object.Destroy(tex);
                    // The game trims empty edges off its pictures. Put them back, or the icon would be drawn stretched.
                    int fw = Mathf.Max(w, Mathf.RoundToInt(sp.rect.width)), fh = Mathf.Max(h, Mathf.RoundToInt(sp.rect.height));
                    int ox = Mathf.Clamp(Mathf.RoundToInt(sp.textureRectOffset.x), 0, fw - w);
                    int oy = Mathf.Clamp(Mathf.RoundToInt(sp.textureRectOffset.y), 0, fh - h);
                    var full = new Texture2D(fw, fh, TextureFormat.RGBA32, false);
                    full.SetPixels32(new Color32[fw * fh]);
                    full.SetPixels32(ox, oy, w, h, px);
                    full.Apply(false, true);
                    full.wrapMode = TextureWrapMode.Clamp;
                    full.name = "TheGodsForgotten_Steel_" + sp.name;   // this start keeps the gold pass away from it
                    result = Sprite.Create(full, new Rect(0, 0, fw, fh), new Vector2(sp.pivot.x / fw, sp.pivot.y / fh),
                        sp.pixelsPerUnit, 0, SpriteMeshType.FullRect, sp.border);
                    result.name = sp.name;
                }
            }
            catch (Exception ex) { Plugin.Log.LogWarning("TabIcons: couldn't recolour " + sp.name + ": " + ex.Message); }
            _steel[sp] = result;
            return result;
        }
    }
}
