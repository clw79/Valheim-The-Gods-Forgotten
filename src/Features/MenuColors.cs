using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // Feature: swap Valheim's orange-gold on the start screens for the mod's accent colour
    // (rune-glow blue by default).
    //
    // How the menus get their orange (read from the game code and Unity's UI):
    //  - Button colours: every Button/Toggle has a "colour block", one colour each for normal,
    //    highlighted (mouse over), pressed, selected and disabled. With the usual "colour tint" mode,
    //    the label is multiplied by that colour, so white text turns orange when you point at it.
    //  - Text colours: some labels (the small links bottom left, Merch Store) are simply orange text.
    //    Many buttons also have the game's ButtonTextColor script, which remembers the text's starting
    //    colour in Awake and puts it back every frame, so we change the remembered colour too.
    //    ButtonImageColor does the same for pictures.
    //  - FejdStartup.m_toggleColor: the orange used for on/off switches in the world settings.
    //  - Small pictures (the arrows around the selected item, the line above the menu) can be orange
    //    in the picture file itself. Tinting those doesn't work, so we make a recoloured copy of the
    //    picture once and use that instead (RecolorPictures).
    //
    // When it runs: right after FejdStartup.Start (the menu scene opening) and then once a second from
    // FejdStartup.Update, so panels that open later (world list, settings) get recoloured too. Anything
    // already recoloured is no longer orange, so running again changes nothing.
    [Feature(110)]
    internal static partial class MenuColors
    {
        private const string Section = "MenuColors";

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<Color> Accent;
        internal static ConfigEntry<bool> RecolorPictures;
        internal static ConfigEntry<bool> SettingsEnabled;
        internal static ConfigEntry<float> SettingsGoldShare;
        internal static ConfigEntry<bool> DarkGoldToGrey;
        internal static ConfigEntry<bool> LogLeftovers;

        // The game's private "remembered colour" fields (see above).
        private static readonly AccessTools.FieldRef<ButtonTextColor, Color> TextDefault =
            AccessTools.FieldRefAccess<ButtonTextColor, Color>("m_defaultColor");
        private static readonly AccessTools.FieldRef<ButtonTextColor, Color> TextMeshDefault =
            AccessTools.FieldRefAccess<ButtonTextColor, Color>("m_defaultMeshColor");
        private static readonly AccessTools.FieldRef<ButtonImageColor, Color> ImageDefault =
            AccessTools.FieldRefAccess<ButtonImageColor, Color>("m_defaultColor");

        // Recoloured copies of pictures, made once per picture (null = the picture isn't orange).
        // Keyed by picture and the gold share it was judged with (the main menu and Settings use different rules).
        private static readonly Dictionary<KeyValuePair<Sprite, float>, Sprite> SpriteCache = new Dictionary<KeyValuePair<Sprite, float>, Sprite>();
        private static float _nextScan;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Replace Valheim's orange-gold on the start screens (selected menu item, links, switches) with the accent colour. " +
                "Takes effect the next time the main menu opens.");
            Accent = config.Bind(Section, "AccentColor", new Color(0.47f, 0.86f, 1f, 1f),
                "The colour used instead of orange-gold, as a hex code RRGGBBAA. Default 78DBFFFF is the rune-glow blue " +
                "from the start screen art. Takes effect the next time the main menu opens.");
            RecolorPictures = config.Bind(Section, "RecolorPictures", true,
                "Also recolour small pictures that are orange in the picture itself (the arrows around the selected item, " +
                "the line above the menu). Turn off if something that shouldn't be blue turns blue.");

            SettingsEnabled = config.Bind("SettingsColors", "Enabled", true,
                "Also recolour the Settings window (from the main menu and in game): the gold frames around tabs, buttons and the " +
                "panel, the orange lines on the controller page, and any orange text. Takes effect the next time Settings opens.");
            SettingsGoldShare = config.Bind("SettingsColors", "MinGoldShare", 0.02f,
                new ConfigDescription("In the Settings window and on the character screen's buttons, a picture is recoloured when at least this share of it is bright gold " +
                    "(0.02 = 2%). Frames are mostly see-through or dark with a thin gold edge, so the share is small. Raise it if " +
                    "something that should keep its colours turns blue.", new AcceptableValueRange<float>(0.001f, 1f)));
            DarkGoldToGrey = config.Bind("SettingsColors", "DarkGoldToGrey", true,
                "In recoloured pictures, dark brown-gold (shadows of the gold edges) becomes plain dark grey instead of dark blue, " +
                "which looks cleaner. Turn off to make it dark blue.");
            LogLeftovers = config.Bind("SettingsColors", "LogPictures", true,
                "Write each picture in the Settings window that has some gold in it to BepInEx/LogOutput.log (\"SettingsColors picture\"), " +
                "with how much gold it has and whether it was recoloured. Helps track down anything still orange.");

            InitPanels(config);
            InitInGame(config);

            Accent.SettingChanged += (s, e) => ClearCache();
            DarkGoldToGrey.SettingChanged += (s, e) => ClearCache();
            SettingsGoldShare.SettingChanged += (s, e) => ClearCache();
            Plugin.Harmony.PatchAll(typeof(Patches));
        }

        // ---------- colours ----------

        // Orange-gold: a hue between red-orange and yellow, clearly coloured and not too dark.
        private static bool IsGold(Color c, float minSat, float minVal)
        {
            float h, s, v;
            Color.RGBToHSV(c, out h, out s, out v);
            return h >= 0.05f && h <= 0.15f && s >= minSat && v >= minVal;
        }

        private static bool IsGold(Color c) { return IsGold(c, 0.4f, 0.3f); }

        // Gold for text: also light, washed-out gold (bright but less saturated).
        private static bool IsPaleGold(Color c) { return IsGold(c) || IsGold(c, 0.18f, 0.7f); }

        // The accent colour with the original's brightness and strength, so a dim gold becomes a dim
        // blue and a faint glow stays faint. Transparency is kept.
        private static Color Recolor(Color c)
        {
            float h, s, v, ah, asat, av;
            Color.RGBToHSV(c, out h, out s, out v);
            Color.RGBToHSV(Accent.Value, out ah, out asat, out av);
            Color r = Color.HSVToRGB(ah, Mathf.Clamp01(asat * s / 0.75f), Mathf.Clamp01(v * av));
            r.a = c.a;
            return r;
        }

        private static Color Fix(Color c) { return IsGold(c) ? Recolor(c) : c; }

        // For other features: a gold colour turned to the accent colour (anything else is kept), and a
        // blue copy of a mostly-orange picture (the same picture back if it isn't orange).
        internal static Color AccentIfGold(Color c) { return Fix(c); }
        internal static Sprite AccentSprite(Sprite sp) { return SwapSprite(sp, 0.02f); }

        // Same as Recolor, for one pixel of a picture: dark brown-gold can become neutral grey instead.
        private static Color RecolorPixel(Color c)
        {
            if (DarkGoldToGrey.Value)
            {
                float h, s, v;
                Color.RGBToHSV(c, out h, out s, out v);
                if (v < 0.45f) { Color g = new Color(v, v, v, c.a); return g; }
            }
            return Recolor(c);
        }

        // ---------- going through the menu ----------

        // The main menu's canvas, remembered when the menu scene opens. (Looking it up later through
        // m_mainMenu fails while Settings is open, because the game switches the main menu off then.)
        private static Transform _menuRoot;

        private static void Apply(FejdStartup fs)
        {
            if (!Enabled.Value || fs == null) return;
            if (_menuRoot == null && fs.m_mainMenu != null)
            {
                Canvas canvas = fs.m_mainMenu.GetComponentInParent<Canvas>(true);
                if (canvas != null) _menuRoot = canvas.rootCanvas.transform;
            }
            if (_menuRoot == null) return;
            fs.m_toggleColor = Fix(fs.m_toggleColor);
            // Leave the character creator alone: its hair and skin colour pickers are meant to be coloured.
            Transform skip = fs.m_newCharacterPanel != null ? fs.m_newCharacterPanel.transform : null;
            // The Settings window is handled by ApplySettings (it has its own switch and picture rule).
            Settings settings = Settings.instance;
            Transform skip2 = settings != null ? settings.transform : null;
            ApplyTo(_menuRoot, skip, skip2, 0.3f);
            // The character screen, the world and server screens and the popups have the same thin gold
            // frames on their buttons and tabs as the Settings window, and gold titles ("Select World").
            if (SettingsEnabled.Value)
                foreach (GameObject panel in new[] { fs.m_characterSelectScreen, fs.m_startGamePanel, fs.m_createWorldPanel,
                    fs.m_worldListPanel, fs.m_serverListPanel, fs.m_worldSourceInfoPanel, fs.m_removeWorldDialog,
                    fs.m_removeCharacterDialog, fs.m_worldVersionPanel, fs.m_playerVersionPanel, fs.m_newGameVersionPanel,
                    fs.m_connectionFailedPanel, fs.m_manageSavesMenu != null ? fs.m_manageSavesMenu.gameObject : null })
                {
                    if (panel == null) continue;
                    ApplyTo(panel.transform, skip, skip2, SettingsGoldShare.Value);
                    GuardAllText(panel.transform, skip);
                }
            ApplyMenuPanels(_menuRoot);
            ApplyOrnateButtons(_menuRoot, Settings.instance != null ? Settings.instance.transform : null);
            ApplyMainMenuPanel(fs);
            ApplyStorageBar(fs);
            ApplyCharacterPanels(fs);
        }

        // The Settings window, from the main menu (FejdStartup.OnButtonSettings) or the in-game menu
        // (Menu.OnSettings). Both make a fresh copy of the game's settings prefab each time.
        private static void ApplySettings(Settings settings)
        {
            if (!Enabled.Value || !SettingsEnabled.Value || settings == null) return;
            LogSettingsButtons(settings);
            ApplyTo(settings.transform, null, null, SettingsGoldShare.Value);
            ApplyPanels(settings);
            ApplyOrnateButtons(settings.transform, null);
            WingWindows(settings.transform);
        }

        // Goes through everything under root once: colour blocks, remembered colours, text, tinted
        // pictures, outlines and gold pictures. goldShare = how much of a picture must be gold before
        // the picture itself is recoloured.
        private static void ApplyTo(Transform root, Transform skip, Transform skip2, float goldShare)
        {
            ApplyTo(root, skip, skip2, goldShare, false);
        }

        // uiPicturesOnly: only recolour pictures whose name says they are part of the interface (buttons,
        // tabs, frames...), never item icons. Used in game, where gold coins, amber and honey must stay gold.
        private static void ApplyTo(Transform root, Transform skip, Transform skip2, float goldShare, bool uiPicturesOnly)
        {
            foreach (Selectable sel in root.GetComponentsInChildren<Selectable>(true))
            {
                if (Skipped(sel.transform, skip, skip2)) continue;
                ColorBlock cb = sel.colors;
                ColorBlock nb = cb;
                nb.normalColor = Fix(cb.normalColor);
                nb.highlightedColor = Fix(cb.highlightedColor);
                nb.pressedColor = Fix(cb.pressedColor);
                nb.selectedColor = Fix(cb.selectedColor);
                nb.disabledColor = Fix(cb.disabledColor);
                if (nb != cb) sel.colors = nb;

                // "Sprite swap" buttons show a different picture when pointed at, pressed or selected:
                // that picture can have its own gold frame, so recolour those too.
                if (RecolorPictures.Value && sel.transition == Selectable.Transition.SpriteSwap)
                {
                    SpriteState ss = sel.spriteState;
                    SpriteState ns = ss;
                    ns.highlightedSprite = SwapSprite(ss.highlightedSprite, goldShare);
                    ns.pressedSprite = SwapSprite(ss.pressedSprite, goldShare);
                    ns.selectedSprite = SwapSprite(ss.selectedSprite, goldShare);
                    ns.disabledSprite = SwapSprite(ss.disabledSprite, goldShare);
                    if (!ns.Equals(ss)) sel.spriteState = ns;
                }

                // Buttons animated by the game (transition = Animation) change their pictures' colour
                // or picture while you point at them, after our pass has run: a guard checks them after
                // the animation each frame (see HoverGuard).
                if (sel.transition == Selectable.Transition.Animation && sel.GetComponent<HoverGuard>() == null)
                {
                    HoverGuard hg = sel.gameObject.AddComponent<HoverGuard>();
                    hg.GoldShare = goldShare;
                    hg.UiOnly = uiPicturesOnly;
                }
            }

            foreach (ButtonTextColor btc in root.GetComponentsInChildren<ButtonTextColor>(true))
            {
                TextDefault(btc) = Fix(TextDefault(btc));
                TextMeshDefault(btc) = Fix(TextMeshDefault(btc));
            }

            foreach (ButtonImageColor bic in root.GetComponentsInChildren<ButtonImageColor>(true))
                ImageDefault(bic) = Fix(ImageDefault(bic));

            foreach (TMP_Text text in root.GetComponentsInChildren<TMP_Text>(true))
            {
                if (Skipped(text.transform, skip, skip2)) continue;
                if (IsGold(text.color)) text.color = Recolor(text.color);
                // Labels on buttons get a guard that keeps them blue every frame (see GoldGuard).
                if (text.GetComponentInParent<Selectable>(true) != null && text.GetComponent<GoldGuard>() == null)
                    text.gameObject.AddComponent<GoldGuard>();
            }

            // Outline and drop-shadow effects on text and pictures have their own colour.
            foreach (Shadow sh in root.GetComponentsInChildren<Shadow>(true))
                if (!Skipped(sh.transform, skip, skip2) && IsGold(sh.effectColor)) sh.effectColor = Recolor(sh.effectColor);

            foreach (Graphic g in root.GetComponentsInChildren<Graphic>(true))
            {
                if (g is TMP_Text || Skipped(g.transform, skip, skip2)) continue;
                if (IsGold(g.color)) { g.color = Recolor(g.color); continue; }
                Image img = g as Image;
                if (!RecolorPictures.Value || img == null || img.sprite == null) continue;
                // The controller picture's buttons (yellow Y, red B...) are meant to be coloured.
                if (img.GetComponentInParent<Valheim.SettingsGui.GamepadMapController>(true) != null) continue;
                if (uiPicturesOnly && !IsUiPicture(img.sprite)) continue;
                float h, s, v;
                Color.RGBToHSV(img.color, out h, out s, out v);
                if (s > 0.2f) continue;   // only pictures shown in their own colours (white or grey tint)
                Sprite blue = RecolorSprite(img.sprite, goldShare);
                if (blue != null) img.sprite = blue;
            }
        }

        // Gives every label under root (not only button labels) the guard that keeps it free of gold:
        // titles like "Select World" get their gold from the text's material or colour gradient, which
        // the plain colour check doesn't see.
        private static void GuardAllText(Transform root, Transform skip)
        {
            foreach (TMP_Text text in root.GetComponentsInChildren<TMP_Text>(true))
                if (!Skipped(text.transform, skip, null) && text.GetComponent<GoldGuard>() == null)
                    text.gameObject.AddComponent<GoldGuard>();
        }

        // Interface pictures by name (the game's names for buttons, tabs, frames, panels and highlights).
        private static readonly string[] UiWords = { "button", "frame", "border", "panel", "selected", "selection",
            "highlight", "separator", "bkg", "background", "slot", "knot", "braid", "ornament", "checkbox" };

        private static bool IsUiPicture(Sprite sp)
        {
            string n = sp.name.ToLowerInvariant();
            foreach (string w in UiWords)
                if (n.Contains(w)) return true;
            return false;
        }

        private static bool Skipped(Transform t, Transform skip, Transform skip2)
        {
            return (skip != null && t.IsChildOf(skip)) || (skip2 != null && t.IsChildOf(skip2));
        }

        private static Sprite SwapSprite(Sprite sp, float goldShare)
        {
            if (sp == null) return null;
            Sprite blue = RecolorSprite(sp, goldShare);
            return blue ?? sp;
        }

        // Keeps the pictures of one animated button free of gold. The hover animation can set a
        // picture's colour or swap in another picture; this runs after animations (LateUpdate) and
        // undoes it. A few colour compares per picture per frame, and a dictionary lookup only when a
        // picture actually changes.
        internal class HoverGuard : MonoBehaviour
        {
            internal float GoldShare = 0.3f;
            internal bool UiOnly;
            private Image[] _images;
            private Sprite[] _last;

            private void Start()
            {
                var list = new List<Image>();
                foreach (Image img in GetComponentsInChildren<Image>(true))
                    if (img.GetComponentInParent<Valheim.SettingsGui.GamepadMapController>(true) == null) list.Add(img);
                _images = list.ToArray();
                _last = new Sprite[_images.Length];
            }

            private void LateUpdate()
            {
                if (_images == null || !Enabled.Value) return;
                for (int i = 0; i < _images.Length; i++)
                {
                    Image img = _images[i];
                    if (img == null || !img.isActiveAndEnabled) continue;
                    if (IsGold(img.color)) img.color = Recolor(img.color);
                    if (img.sprite != _last[i])
                    {
                        if (img.sprite != null && RecolorPictures.Value && (!UiOnly || IsUiPicture(img.sprite)))
                        {
                            Sprite blue = RecolorSprite(img.sprite, GoldShare);
                            if (blue != null) img.sprite = blue;
                        }
                        _last[i] = img.sprite;
                    }
                }
            }
        }

        // Keeps one button label blue. The hover orange on the main menu isn't in the button's colour
        // block: something changes the label itself while you point at it (an animation, or the text's
        // own face colour or colour gradient). Unity runs animations before LateUpdate, so checking
        // here, after them, catches whatever turned it orange that frame. Only a few colour compares
        // per label per frame.
        internal class GoldGuard : MonoBehaviour
        {
            private TMP_Text _text;
            private bool _faceChecked;
            internal bool RewriteTags;     // also change <color=orange> / <color=yellow> written inside the text
            private string _lastText;

            private void Awake() { _text = GetComponent<TMP_Text>(); }

            private void LateUpdate()
            {
                if (_text == null || !Enabled.Value) return;
                if (RewriteTags)
                {
                    // The game writes item stats as "<color=orange>15</color>". Only looked at when the text
                    // changes (a reference compare per frame otherwise).
                    string t = _text.text;
                    if (!ReferenceEquals(t, _lastText))
                    {
                        string n = RewriteColorTags(t);
                        if (!ReferenceEquals(n, t)) _text.text = n;
                        _lastText = _text.text;
                    }
                }
                // Labels also count pale gold (titles like "Manage saves" are a light peach-gold).
                if (IsPaleGold(_text.color)) _text.color = Recolor(_text.color);
                if (_text.enableVertexGradient)
                {
                    VertexGradient g = _text.colorGradient;
                    if (IsGold(g.topLeft) || IsGold(g.topRight) || IsGold(g.bottomLeft) || IsGold(g.bottomRight))
                        _text.colorGradient = new VertexGradient(Fix(g.topLeft), Fix(g.topRight), Fix(g.bottomLeft), Fix(g.bottomRight));
                }
                // The face colour lives in the text's material; changing it gives the label its own copy,
                // so only do it when it is actually orange.
                if (!_faceChecked || IsPaleGold(_text.faceColor))
                {
                    _faceChecked = true;
                    Color32 face = _text.faceColor;
                    if (IsPaleGold(face)) _text.faceColor = Recolor(face);
                }
            }
        }

        // Swaps the game's orange and yellow colour tags in a piece of text for the accent colour (and a
        // lighter accent for yellow). Returns the same string when there is nothing to change.
        internal static string RewriteColorTags(string t)
        {
            if (string.IsNullOrEmpty(t) || t.IndexOf("<color=", StringComparison.OrdinalIgnoreCase) < 0) return t;
            string accent = "#" + ColorUtility.ToHtmlStringRGB(Accent.Value);
            Color light = Color.Lerp(Accent.Value, Color.white, 0.45f);
            string lightHex = "#" + ColorUtility.ToHtmlStringRGB(light);
            string r = t.Replace("<color=orange>", "<color=" + accent + ">").Replace("<color=yellow>", "<color=" + lightHex + ">")
                        .Replace("<color=#FFA500>", "<color=" + accent + ">").Replace("<color=#ffa500>", "<color=" + accent + ">");
            return r == t ? t : r;
        }

        // Writes once per launch what the main menu buttons are made of, so if something is still
        // orange, the log (BepInEx/LogOutput.log, "MenuColors check") shows where the colour comes from.
        private static bool _logged;

        private static void LogMenuButtons(FejdStartup fs)
        {
            if (_logged || fs.m_menuList == null) return;
            _logged = true;
            foreach (Button b in fs.m_menuList.GetComponentsInChildren<Button>(true))
            {
                var sb = new System.Text.StringBuilder("MenuColors check: button '" + b.name + "' transition=" + b.transition +
                    " highlighted=" + Hex(b.colors.highlightedColor) + " selected=" + Hex(b.colors.selectedColor) +
                    " target=" + (b.targetGraphic != null ? b.targetGraphic.name : "none"));
                foreach (Component c in b.GetComponents<Component>()) sb.Append(" [" + c.GetType().Name + "]");
                foreach (TMP_Text t in b.GetComponentsInChildren<TMP_Text>(true))
                    sb.Append(" | text '" + t.name + "' color=" + Hex(t.color) + " face=" + Hex(t.faceColor) +
                        " gradient=" + t.enableVertexGradient + " material=" + (t.fontSharedMaterial != null ? t.fontSharedMaterial.name : "none"));
                foreach (Graphic g in b.GetComponentsInChildren<Graphic>(true))
                    if (!(g is TMP_Text)) sb.Append(" | " + g.GetType().Name + " '" + g.name + "' color=" + Hex(g.color));
                Plugin.Log.LogInfo(sb.ToString());
            }
        }

        // Once per launch: how the Settings window's buttons change on hover, written before we touch
        // them, so if a hover is still orange the log ("SettingsColors button") says why.
        private static bool _settingsLogged;

        private static void LogSettingsButtons(Settings settings)
        {
            if (_settingsLogged || !LogLeftovers.Value) return;
            _settingsLogged = true;
            foreach (Button b in settings.GetComponentsInChildren<Button>(true))
            {
                var sb = new System.Text.StringBuilder("SettingsColors button '" + b.name + "' transition=" + b.transition +
                    " highlighted=" + Hex(b.colors.highlightedColor) + " selected=" + Hex(b.colors.selectedColor));
                if (b.transition == Selectable.Transition.SpriteSwap)
                    sb.Append(" hoverSprite=" + (b.spriteState.highlightedSprite != null ? b.spriteState.highlightedSprite.name : "none"));
                foreach (Graphic g in b.GetComponentsInChildren<Graphic>(true))
                    if (!(g is TMP_Text))
                        sb.Append(" | " + g.name + " color=" + Hex(g.color) +
                            (g is Image && ((Image)g).sprite != null ? " sprite=" + ((Image)g).sprite.name : ""));
                Plugin.Log.LogInfo(sb.ToString());
            }
        }

        private static string Hex(Color c) { return ColorUtility.ToHtmlStringRGBA(c); }

        // ---------- recolouring pictures ----------

        // Makes a copy of the picture with its orange-gold pixels turned to the accent colour, or
        // returns null if the picture isn't mostly orange. Game pictures can't be read directly, so we
        // draw the picture's part of its texture into a small temporary render texture and read that.
        private static Sprite RecolorSprite(Sprite sp, float goldShare)
        {
            // A picture we made ourselves is already recoloured.
            if (sp.texture != null && sp.texture.name.StartsWith("TheGodsForgotten_")) return null;
            Sprite result;
            var key = new KeyValuePair<Sprite, float>(sp, goldShare);
            if (SpriteCache.TryGetValue(key, out result)) return result;
            result = null;
            try
            {
                Texture2D src = sp.texture;
                Rect r = sp.textureRect;
                int w = Mathf.RoundToInt(r.width), h = Mathf.RoundToInt(r.height);
                if (src != null && w > 0 && h > 0 && w <= 1024 && h <= 1024)
                {
                    Texture2D tex = ReadRegion(src, r, w, h);
                    Color32[] px = tex.GetPixels32();
                    int opaque = 0, gold = 0;
                    for (int i = 0; i < px.Length; i++)
                    {
                        if (px[i].a < 50) continue;
                        opaque++;
                        if (IsGold(px[i], 0.5f, 0.5f)) gold++;
                    }
                    // Enough bright orange: recolour. (Brown wood and leather are darker, so they don't count.)
                    bool recolour = opaque > 0 && gold >= 4 && gold >= opaque * goldShare;
                    if (gold > 0 && goldShare < 0.3f && LogLeftovers.Value)
                        Plugin.Log.LogInfo("SettingsColors picture '" + sp.name + "' " + w + "x" + h + ": " +
                            (100f * gold / Mathf.Max(1, opaque)).ToString("0.0") + "% gold, " + (recolour ? "recoloured" : "left as it is"));
                    if (recolour)
                    {
                        for (int i = 0; i < px.Length; i++)
                            if (px[i].a > 0 && IsGold(px[i], 0.3f, 0.2f)) px[i] = RecolorPixel(px[i]);
                        tex.SetPixels32(px);
                        tex.Apply(false, true);
                        tex.name = "TheGodsForgotten_" + sp.name;
                        Vector2 pivot = new Vector2(sp.pivot.x / sp.rect.width, sp.pivot.y / sp.rect.height);
                        result = Sprite.Create(tex, new Rect(0, 0, w, h), pivot, sp.pixelsPerUnit, 0,
                            SpriteMeshType.FullRect, sp.border);
                        result.name = sp.name;
                    }
                    else UnityEngine.Object.Destroy(tex);
                }
            }
            catch (Exception ex) { Plugin.Log.LogWarning("MenuColors: couldn't recolour picture " + sp.name + ": " + ex.Message); }
            SpriteCache[key] = result;
            return result;
        }

        internal static Texture2D ReadRegion(Texture2D src, Rect r, int w, int h)
        {
            RenderTexture rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            RenderTexture prev = RenderTexture.active;
            try
            {
                Graphics.Blit(src, rt, new Vector2(r.width / src.width, r.height / src.height),
                    new Vector2(r.x / src.width, r.y / src.height));
                RenderTexture.active = rt;
                var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                tex.Apply();
                tex.wrapMode = TextureWrapMode.Clamp;
                return tex;
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        // A new accent colour: forget the old copies so the next menu makes them in the new colour.
        // (They aren't destroyed, as a picture on screen may still be using one.)
        private static void ClearCache() { SpriteCache.Clear(); }

        [HarmonyPatch]
        private static class Patches
        {
            [HarmonyPostfix]
            [HarmonyPatch(typeof(FejdStartup), "Start")]
            private static void FejdStart(FejdStartup __instance)
            {
                _menuRoot = null;
                _panelsForChar = null;
                try { LogMenuButtons(__instance); }
                catch (Exception ex) { Plugin.Log.LogWarning("MenuColors check failed: " + ex.Message); }
                try { Apply(__instance); }
                catch (Exception ex) { Plugin.Log.LogError("MenuColors: " + ex); }
                _nextScan = Time.unscaledTime + 1f;
            }

            // Once a second while the menu is open, for panels and popups that appear later.
            [HarmonyPostfix]
            [HarmonyPatch(typeof(FejdStartup), "Update")]
            private static void FejdUpdate(FejdStartup __instance)
            {
                if (Time.unscaledTime < _nextScan) return;
                _nextScan = Time.unscaledTime + 1f;
                try { Apply(__instance); }
                catch (Exception ex) { Plugin.Log.LogError("MenuColors: " + ex); }
            }

            // Settings window opened: recolour straight away, so the gold never shows.
            [HarmonyPostfix]
            [HarmonyPatch(typeof(Settings), "Awake")]
            private static void SettingsAwake(Settings __instance)
            {
                try { ApplySettings(__instance); }
                catch (Exception ex) { Plugin.Log.LogError("SettingsColors: " + ex); }
                _nextSettingsScan = Time.unscaledTime + 0.25f;
            }

            // Then a few times a second while it is open, for parts the game makes later (the controller
            // picture appears when you open its tab, key rows are filled in when shown).
            [HarmonyPostfix]
            [HarmonyPatch(typeof(Settings), "Update")]
            private static void SettingsUpdate(Settings __instance)
            {
                if (Time.unscaledTime < _nextSettingsScan) return;
                _nextSettingsScan = Time.unscaledTime + 0.25f;
                try { ApplySettings(__instance); }
                catch (Exception ex) { Plugin.Log.LogError("SettingsColors: " + ex); }
            }
        }

        private static float _nextSettingsScan;
    }
}
