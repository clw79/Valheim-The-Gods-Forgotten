using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // Two screens the game shows before our pictures appear:
    //
    // 1. The game's first screen (class SceneLoader, in the small boot scene that runs before the menu).
    //    It fades the Coffee Stain and Iron Gate logos, then shows the big orange VALHEIM logo
    //    (SceneLoader.gameLogo) with a small loading spinner in the corner (SceneLoader.loadingIndicator)
    //    while the menu loads in the background. We hide that logo (and the orange glow behind it) from
    //    the start, so it never shows even for a frame, and fade in our own title picture instead
    //    (src/Assets/BootScreen.jpg, or a BootScreen.jpg/.png next to the DLL), with the spinner in blue.
    //    Set BootPicture to StartPicture to show the main menu's next picture there instead.
    //    The studio logos before it are left alone.
    //
    // 2. The black "Loading..." screen right after you pick a world (FejdStartup.m_loading, switched on
    //    by FejdStartup.LoadMainScene just before the game starts loading the world). The game's own
    //    loading screen with our picture (StartScreens.Loading.cs) only appears once the world scene is
    //    up, so for a few seconds you saw plain black. We cover it with the next loading picture and keep
    //    that same picture on the loading screen that follows, so it looks like one screen.
    internal static partial class StartScreens
    {
        // [StartScreens]
        internal static ConfigEntry<bool> BootScreen;
        internal enum BootArt { Title, StartPicture }
        internal static ConfigEntry<BootArt> BootPicture;
        internal static ConfigEntry<bool> BlueSpinner;
        // [LoadingScreens]
        internal static ConfigEntry<bool> MenuLoading;

        // SceneLoader's private parts (set in the Unity scene, read once).
        private static readonly AccessTools.FieldRef<SceneLoader, GameObject> LoaderLogo =
            AccessTools.FieldRefAccess<SceneLoader, GameObject>("gameLogo");
        private static readonly AccessTools.FieldRef<SceneLoader, LoadingIndicator> LoaderIndicator =
            AccessTools.FieldRefAccess<SceneLoader, LoadingIndicator>("loadingIndicator");

        // LoadingIndicator remembers its colours in Awake and re-applies them as it fades, so we change
        // the remembered colours too.
        private static readonly AccessTools.FieldRef<LoadingIndicator, Image> IndSpinner =
            AccessTools.FieldRefAccess<LoadingIndicator, Image>("m_spinner");
        private static readonly AccessTools.FieldRef<LoadingIndicator, Image> IndProgress =
            AccessTools.FieldRefAccess<LoadingIndicator, Image>("m_progressIndicator");
        private static readonly AccessTools.FieldRef<LoadingIndicator, TMP_Text> IndText =
            AccessTools.FieldRefAccess<LoadingIndicator, TMP_Text>("m_text");
        private static readonly AccessTools.FieldRef<LoadingIndicator, Color> IndSpinnerColor =
            AccessTools.FieldRefAccess<LoadingIndicator, Color>("m_spinnerOriginalColor");
        private static readonly AccessTools.FieldRef<LoadingIndicator, Color> IndProgressColor =
            AccessTools.FieldRefAccess<LoadingIndicator, Color>("m_progressIndicatorOriginalColor");
        private static readonly AccessTools.FieldRef<LoadingIndicator, Color> IndTextColor =
            AccessTools.FieldRefAccess<LoadingIndicator, Color>("m_textOriginalColor");

        // The start picture chosen on the boot screen; the first main menu shows the same one.
        private static int _bootPicture = -1;
        // True after the "Loading..." screen showed a loading picture: the next loading screen keeps it.
        private static bool _keepLoadingPicture;

        private static void InitBoot(ConfigFile config)
        {
            BootScreen = config.Bind(Section, "BootScreen", true,
                "Show the start picture on the game's first screen (the big VALHEIM logo while the game starts up) " +
                "instead of the logo. It is the same picture the main menu then shows, so the two run together. " +
                "The Coffee Stain and Iron Gate logos before it are not changed.");
            BootPicture = config.Bind(Section, "BootPicture", BootArt.Title,
                "What the first screen shows. Title: The Gods Forgotten title picture (built in, or a BootScreen.jpg / " +
                "BootScreen.png file next to the DLL to try another). StartPicture: the picture the main menu then opens with.");
            BlueSpinner = config.Bind(Section, "BlueLoadingSpinner", true,
                "Colour the small loading spinner (on the first screen and the in-game loading screen) and the " +
                "\"Loading...\" text in the accent colour from [MenuColors] instead of orange.");
            MenuLoading = config.Bind(LoadSection, "LoadingTextScreen", true,
                "Show the loading picture on the black \"Loading...\" screen that comes right after you pick a world, " +
                "and keep the same picture on the loading screen that follows.");

            Plugin.Harmony.PatchAll(typeof(BootPatches));

            // The mod may load while the first screen is already up (BepInEx starts mods early, but not
            // always before this screen), so also look for it now.
            try
            {
                var loader = Object.FindAnyObjectByType<SceneLoader>();
                if (loader != null) SetupBoot(loader);
            }
            catch (System.Exception ex) { Plugin.Log.LogWarning("StartScreens: first screen check failed: " + ex.Message); }
        }

        // ---------- 1. the first screen ----------

        private static void SetupBoot(SceneLoader loader)
        {
            if (loader == null || loader.GetComponent<BootCover>() != null) return;   // already done
            LoadingIndicator ind = LoaderIndicator(loader);
            if (ind != null) StyleIndicator(ind);
            if (!Enabled.Value || !BootScreen.Value) return;

            GameObject logo = LoaderLogo(loader);
            if (logo == null) { Plugin.Log.LogWarning("StartScreens: the first screen's logo was not found."); return; }
            Canvas canvas = logo.GetComponentInParent<Canvas>(true);
            if (canvas == null) { Plugin.Log.LogWarning("StartScreens: the first screen's canvas was not found."); return; }
            canvas = canvas.rootCanvas;
            LogParts(canvas.transform, "StartScreens: first screen parts:");

            Picture pic = null;
            if (BootPicture.Value == BootArt.Title) pic = FindBootPicture();
            if (pic == null)
            {
                List<Picture> pictures = FindPictures("StartScreens");
                int index = PickNext(pictures.Count, Mode.Value, FixedPicture.Value, LastStartPicture);
                if (index < 0) return;
                pic = pictures[index];
                _bootPicture = index;   // the main menu opens on the same one
            }

            // Hide the VALHEIM logo and its orange glow ("blob") right now, while they are still switched
            // off: a CanvasGroup at 0 makes a part of the UI invisible whatever the game does with it. (0.7.0
            // switched the logo off a frame after the game switched it on, so it flashed for a moment.)
            Hide(logo);
            foreach (Image img in canvas.GetComponentsInChildren<Image>(true))
                if (img.sprite != null && img.sprite.name == "gui_blur") Hide(img.gameObject);

            // On top of everything on this screen, with the spinner lifted above it.
            Background bg = Build(canvas.transform, "TheGodsForgotten_BootBackground");
            bg.transform.SetAsLastSibling();
            bg.SetPicture(pic);
            if (ind != null) Lift(ind.gameObject);
            Plugin.Log.LogInfo("StartScreens: first screen shows " + pic.Name + ".");

            var cover = loader.gameObject.AddComponent<BootCover>();
            cover.Bg = bg;
            cover.Logo = logo;
            cover.Indicator = ind;
        }

        private static void Hide(GameObject go)
        {
            var g = go.GetComponent<CanvasGroup>();
            if (g == null) g = go.AddComponent<CanvasGroup>();
            g.alpha = 0f;
            g.blocksRaycasts = false;
        }

        // The title picture: a BootScreen.jpg/.png next to the DLL wins, else the built-in one.
        private static Picture FindBootPicture()
        {
            try
            {
                string dir = System.IO.Path.GetDirectoryName(typeof(Plugin).Assembly.Location) ?? "";
                foreach (string n in new[] { "BootScreen.jpg", "BootScreen.jpeg", "BootScreen.png" })
                {
                    string f = System.IO.Path.Combine(dir, n);
                    if (System.IO.File.Exists(f)) return new Picture { Name = n, FilePath = f };
                }
            }
            catch (System.Exception ex) { Plugin.Log.LogWarning("StartScreens: couldn't look for BootScreen files: " + ex.Message); }
            foreach (string r in typeof(Plugin).Assembly.GetManifestResourceNames())
                if (r == "TheGodsForgotten.Assets.BootScreen.jpg") return new Picture { Name = "BootScreen.jpg", Asset = "BootScreen.jpg" };
            return null;
        }

        // Runs on the first screen each frame: the moment the game switches the VALHEIM logo on, we
        // switch it off again and fade our picture in from black. The game never looks at the logo again.
        private class BootCover : MonoBehaviour
        {
            internal Background Bg;
            internal GameObject Logo;
            internal LoadingIndicator Indicator;
            private bool _on;

            // Once all mods have started (MenuColors' colour is ready by then).
            private void Start() { StyleIndicator(Indicator); }

            private void Update()
            {
                if (Bg == null) return;
                if (Logo != null && Logo.activeSelf)
                {
                    Logo.SetActive(false);
                    _on = true;
                }
                Bg.Show(_on, false);
            }
        }

        // ---------- 2. the "Loading..." screen after picking a world ----------

        private static void ShowMenuLoading(FejdStartup fs)
        {
            if (fs.m_loading == null) return;
            // Recolour the orange "Loading..." text either way (when the blue spinner option is on).
            // The text itself was made blue in advance (PrepareMenuLoadingText, when the menu opened).
            if (!LoadEnabled.Value || !MenuLoading.Value) return;

            Canvas canvas = fs.m_loading.GetComponentInParent<Canvas>(true);
            if (canvas == null) return;
            canvas = canvas.rootCanvas;
            LogParts(fs.m_loading.transform, "LoadingScreens: \"Loading...\" screen parts:");

            List<Picture> pictures = FindPictures("LoadingScreens");
            int index = PickNext(pictures.Count, LoadMode.Value, LoadFixedPicture.Value, LastLoadingPicture);
            if (index < 0) return;

            // The "Loading..." panel may be only a text box, so the picture covers the whole menu canvas
            // instead, on top of everything, with the panel's text lifted above it. The menu scene is
            // about to be unloaded, so nothing needs hiding afterwards.
            Background bg = Build(canvas.transform, "TheGodsForgotten_MenuLoadingBackground");
            bg.transform.SetAsLastSibling();
            bg.SetPicture(pictures[index]);
            bg.Show(true, true);
            foreach (Graphic g in fs.m_loading.GetComponentsInChildren<Graphic>(true))
                if (g is TMP_Text || g is Text) Lift(g.gameObject);
            foreach (LoadingIndicator li in fs.m_loading.GetComponentsInChildren<LoadingIndicator>(true))
                Lift(li.gameObject);
            _keepLoadingPicture = true;
        }

        // Runs when the main menu opens, long before the "Loading..." screen is switched on. An animation
        // on that screen writes the text's orange colour every frame, including the very first one, so
        // recolouring it when the screen appears always lost a frame (a flash of orange). Instead we put a
        // copy of the text beside it, in blue, and make the original invisible. The animation finds its
        // target by name, so it keeps colouring the hidden original and never touches our copy.
        internal static void PrepareMenuLoadingText(FejdStartup fs)
        {
            if (fs == null || fs.m_loading == null || !BlueSpinner.Value || MenuColors.Accent == null) return;
            foreach (TMP_Text t in fs.m_loading.GetComponentsInChildren<TMP_Text>(true))
            {
                if (t.name.StartsWith("TheGodsForgotten_")) continue;
                LogText(t);
                GameObject copy = Object.Instantiate(t.gameObject, t.transform.parent, false);
                copy.name = "TheGodsForgotten_" + t.name;
                copy.transform.SetSiblingIndex(t.transform.GetSiblingIndex() + 1);
                TMP_Text ct = copy.GetComponent<TMP_Text>();
                ct.color = new Color(1f, 1f, 1f, 1f);   // in case the copy caught the original mid-fade
                AccentText(ct);
                copy.AddComponent<KeepAccent>();
                Hide(t.gameObject);
            }
        }

        // ---------- shared ----------

        // The spinner, progress ring and its text in the accent colour. A picture that is orange in
        // itself is swapped for a blue copy; a white one is tinted.
        internal static void StyleIndicator(LoadingIndicator ind)
        {
            // MenuColors starts after this feature, so its colour may not be ready yet on the first screen.
            if (ind == null || !BlueSpinner.Value || MenuColors.Accent == null) return;
            Color accent = MenuColors.Accent.Value;

            Image spin = IndSpinner(ind);
            if (spin != null) IndSpinnerColor(ind) = StyleImage(spin, IndSpinnerColor(ind), accent);
            Image prog = IndProgress(ind);
            if (prog != null) IndProgressColor(ind) = StyleImage(prog, IndProgressColor(ind), accent);
            TMP_Text text = IndText(ind);
            if (text != null)
            {
                Color c = IndTextColor(ind).a > 0f ? IndTextColor(ind) : text.color;
                IndTextColor(ind) = new Color(accent.r, accent.g, accent.b, c.a);
                AccentText(text);
            }
        }

        // Makes a text the accent colour, however the game coloured it: the text colour, a colour
        // gradient, colour tags inside the text, or the font material's own face/glow colour (TextMesh Pro
        // multiplies the text colour with the material's, so an orange material keeps any text orange).
        internal static void AccentText(TMP_Text t)
        {
            if (t == null || !BlueSpinner.Value || MenuColors.Accent == null) return;
            Color a = MenuColors.Accent.Value;
            t.enableVertexGradient = false;
            t.color = new Color(a.r, a.g, a.b, t.color.a);
            string fixedText = MenuColors.RewriteColorTags(t.text);
            if (!ReferenceEquals(fixedText, t.text)) t.text = fixedText;

            Material m = t.fontSharedMaterial;
            if (m == null) return;
            bool faceTinted = m.HasProperty("_FaceColor") && !NearWhite(m.GetColor("_FaceColor"));
            bool glowGold = m.HasProperty("_GlowColor") && MenuColors.AccentIfGold(m.GetColor("_GlowColor")) != m.GetColor("_GlowColor");
            bool outlineGold = m.HasProperty("_OutlineColor") && MenuColors.AccentIfGold(m.GetColor("_OutlineColor")) != m.GetColor("_OutlineColor");
            if (!faceTinted && !glowGold && !outlineGold) return;
            Material own = t.fontMaterial;   // a copy for this text only, so other texts keep their look
            if (faceTinted) own.SetColor("_FaceColor", Color.white);
            if (glowGold) own.SetColor("_GlowColor", MenuColors.AccentIfGold(own.GetColor("_GlowColor")));
            if (outlineGold) own.SetColor("_OutlineColor", MenuColors.AccentIfGold(own.GetColor("_OutlineColor")));
        }

        // Keeps a text in the accent colour: LateUpdate runs after the game's animations each frame and
        // before the screen is drawn, so whatever an animation wrote is replaced. Alpha (fading) is kept.
        private class KeepAccent : MonoBehaviour
        {
            private TMP_Text _t;
            private void Awake() { _t = GetComponent<TMP_Text>(); }
            private void LateUpdate()
            {
                if (_t == null || MenuColors.Accent == null) return;
                Color a = MenuColors.Accent.Value;
                Color c = _t.color;
                if (c.r != a.r || c.g != a.g || c.b != a.b) _t.color = new Color(a.r, a.g, a.b, c.a);
                if (_t.enableVertexGradient) _t.enableVertexGradient = false;
            }
        }

        // What a text is made of, for tracking down where its colour comes from.
        private static void LogText(TMP_Text t)
        {
            var sb = new System.Text.StringBuilder("LoadingScreens: text '" + t.name + "' \"" + t.text + "\" color=" +
                ColorUtility.ToHtmlStringRGBA(t.color) + " gradient=" + t.enableVertexGradient);
            Material m = t.fontSharedMaterial;
            if (m != null)
            {
                sb.Append(" material=").Append(m.name);
                if (m.HasProperty("_FaceColor")) sb.Append(" face=").Append(ColorUtility.ToHtmlStringRGBA(m.GetColor("_FaceColor")));
            }
            for (Transform p = t.transform; p != null; p = p.parent)
                foreach (Component c in p.GetComponents<Component>())
                    if (c is Behaviour && !(c is Graphic)) sb.Append(" [").Append(p.name).Append(":").Append(c.GetType().Name).Append("]");
            Plugin.Log.LogInfo(sb.ToString());
        }

        private static bool NearWhite(Color c) { return c.r > 0.95f && c.g > 0.95f && c.b > 0.95f; }

        // The game's little spinning hammers outside a LoadingIndicator, tinted the accent colour.
        internal static void AccentHammers(Transform root)
        {
            if (root == null || !BlueSpinner.Value || MenuColors.Accent == null) return;
            Color a = MenuColors.Accent.Value;
            foreach (Image img in root.GetComponentsInChildren<Image>(true))
                if (img.sprite != null && img.sprite.name == "hammer_icon" && img.GetComponentInParent<LoadingIndicator>(true) == null)
                    StyleImage(img, img.color, a);
        }

        // Returns the colour the indicator should remember for this image.
        private static Color StyleImage(Image img, Color remembered, Color accent)
        {
            // Before the indicator's Awake has run, the remembered colour is still empty: use the image's.
            Color c = remembered.a > 0f ? remembered : img.color;
            Sprite blue = img.sprite != null ? MenuColors.AccentSprite(img.sprite) : null;
            if (blue != null && blue != img.sprite)
            {
                img.sprite = blue;
                c = MenuColors.AccentIfGold(c);
            }
            else c = new Color(accent.r, accent.g, accent.b, c.a);
            img.color = new Color(c.r, c.g, c.b, img.color.a);
            return c;
        }

        // Once per screen and launch: what a screen is made of, for tracking down problems in the log.
        private static readonly HashSet<string> _logged = new HashSet<string>();

        private static void LogParts(Transform root, string title)
        {
            if (root == null || !_logged.Add(title)) return;
            var sb = new System.Text.StringBuilder(title);
            foreach (Graphic g in root.GetComponentsInChildren<Graphic>(true))
            {
                sb.Append(" | ").Append(g.name).Append(" (").Append(g.GetType().Name);
                var img = g as Image;
                if (img != null && img.sprite != null) sb.Append(" ").Append(img.sprite.name);
                sb.Append(g.gameObject.activeInHierarchy ? "" : ", off").Append(")");
            }
            Plugin.Log.LogInfo(sb.ToString());
        }

        [HarmonyPatch]
        private static class BootPatches
        {
            [HarmonyPostfix]
            [HarmonyPatch(typeof(SceneLoader), "Start")]
            private static void LoaderStart(SceneLoader __instance)
            {
                try { SetupBoot(__instance); }
                catch (System.Exception ex) { Plugin.Log.LogError("StartScreens: first screen setup failed: " + ex); }
            }

            [HarmonyPostfix]
            [HarmonyPatch(typeof(FejdStartup), "LoadMainScene")]
            private static void LoadMainScene(FejdStartup __instance)
            {
                try { ShowMenuLoading(__instance); }
                catch (System.Exception ex) { Plugin.Log.LogError("StartScreens: \"Loading...\" screen failed: " + ex); }
            }
        }
    }
}
