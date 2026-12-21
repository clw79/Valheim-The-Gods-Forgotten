using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // The in-game loading screen (the game's Hud class).
    //
    // Hud.m_loadingScreen is a CanvasGroup that fades in while a world loads, on respawn and on
    // teleport. Hud.UpdateBlackScreen runs every frame and fades it; the art is Hud.m_loadingImage, with
    // the tip text (Hud.m_loadingTip) and progress on top.
    //
    // When the Hud is created (Hud.Awake) we put our picture object on top of the loading screen and
    // lift the tip text and loading indicator above it. After each UpdateBlackScreen we look at
    // Hud.m_loadingProgress (the game switches it on only while loading): the moment it appears, a new
    // loading screen has started, so we choose the next picture.
    //
    // Slideshow: while the loading screen stays up, the next picture fades in over the current one
    // every SlideSeconds (config [LoadingScreens] Slideshow). Two picture layers take turns: the new
    // picture is loaded into the hidden layer, moved on top and faded in; then the old layer is hidden.
    // Each slide can carry its own game tip baked into the picture.
    internal static partial class StartScreens
    {
        private static Background _loadBg;      // the picture showing now
        private static Background _loadBgNext;  // the other layer: the next slide fades in here
        private static Hud _hud;
        private static bool _loadShowing;
        private static float _slideTimer;       // seconds the current slide has been up
        private static float _slideFade = -1f;  // 0..1 while the next slide fades in, -1 when not fading

        // Our picture goes on top of everything in the loading screen (so whatever art the game uses is
        // covered, wherever it sits), and the tip text and the spinning loading indicator are lifted
        // above it with a small Canvas of their own ("override sorting" draws a part of the UI after the
        // rest of its canvas).
        private static void SetupHud(Hud hud)
        {
            _loadBg = null;
            _loadBgNext = null;
            _slideFade = -1f;
            _hud = hud;
            _loadShowing = false;
            if (hud.m_loadingScreen == null) return;
            var parent = hud.m_loadingScreen.transform;
            LogLoadingScreen(parent);
            _loadBgNext = Build(parent, "TheGodsForgotten_LoadingBackground2");
            _loadBgNext.transform.SetAsLastSibling();
            _loadBg = Build(parent, "TheGodsForgotten_LoadingBackground");
            _loadBg.transform.SetAsLastSibling();
            Lift(hud.m_loadingTip != null ? hud.m_loadingTip.gameObject : null);
            Lift(hud.m_loadingIndicator != null ? hud.m_loadingIndicator.gameObject : null);
            StyleIndicator(hud.m_loadingIndicator);
            // Other orange bits on the loading screen: gold texts (not the tips) and the spinning hammers.
            foreach (TMPro.TMP_Text t in parent.GetComponentsInChildren<TMPro.TMP_Text>(true))
                if (t != hud.m_loadingTip && MenuColors.Accent != null && MenuColors.AccentIfGold(t.color) != t.color) AccentText(t);
            AccentHammers(parent);
        }

        private static void Lift(GameObject go)
        {
            if (go == null || go.GetComponent<Canvas>() != null) return;
            var c = go.AddComponent<Canvas>();
            c.overrideSorting = true;
            Canvas parentCanvas = go.transform.parent != null ? go.transform.parent.GetComponentInParent<Canvas>(true) : null;
            c.sortingLayerID = parentCanvas != null ? parentCanvas.sortingLayerID : 0;
            c.sortingOrder = (parentCanvas != null ? parentCanvas.sortingOrder : 0) + 5;
        }

        private static void UpdateHud()
        {
            if (_loadBg == null || _hud == null) return;
            bool on = LoadEnabled.Value;
            // Shown while the game shows its loading progress (entering a world, respawning), not while
            // sleeping or teleporting, which use the same black screen. (0.2.0 followed Hud.m_loadingImage,
            // which the game no longer shows, so our picture never appeared.)
            bool loading = _hud.m_loadingProgress != null && _hud.m_loadingProgress.activeInHierarchy &&
                           _hud.m_loadingScreen.gameObject.activeInHierarchy;
            bool show = on && loading;

            if (show && !_loadShowing) NextLoadingPicture();   // a new loading screen just started
            _loadShowing = show;

            if (!show)
            {
                // The loading screen itself fades, so no extra fade here. Any half-done slide change stops.
                _loadBg.Show(false, true);
                if (_loadBgNext != null) _loadBgNext.Show(false, true);
                _slideFade = -1f;
                return;
            }

            if (_slideFade >= 0f) { FadeSlide(); return; }
            _loadBg.Show(true, true);

            // Time for the next slide? (Fixed mode always shows the same picture, so no slideshow.)
            if (!Slideshow.Value || LoadMode.Value == PickMode.Fixed || _loadBgNext == null) return;
            _slideTimer += Time.unscaledDeltaTime;
            if (_slideTimer >= SlideSeconds.Value) StartNextSlide();
        }

        // Loads the next picture into the hidden layer, puts it on top (still see-through) and starts the fade.
        private static void StartNextSlide()
        {
            _slideTimer = 0f;
            List<Picture> pictures = FindPictures("LoadingScreens");
            if (pictures.Count < 2) return;   // only one picture: nothing to change to
            int index = PickNext(pictures.Count, LoadMode.Value, LoadFixedPicture.Value, LastLoadingPicture);
            if (index < 0) return;
            _loadBgNext.SetPicture(pictures[index]);
            if (!_loadBgNext.HasPicture) return;
            _loadBgNext.transform.SetSiblingIndex(_loadBg.transform.GetSiblingIndex() + 1);
            _loadBgNext.SetAlpha(0f);
            _slideFade = 0f;
        }

        // One frame of the fade. When it is done the layers swap roles, so the old one is reused next time.
        private static void FadeSlide()
        {
            float secs = SlideFadeSeconds.Value;
            _slideFade = secs <= 0f ? 1f : Mathf.Min(1f, _slideFade + Time.unscaledDeltaTime / secs);
            _loadBg.SetAlpha(1f);
            _loadBgNext.SetAlpha(_slideFade);
            if (_slideFade < 1f) return;
            _loadBg.SetAlpha(0f);
            Background old = _loadBg;
            _loadBg = _loadBgNext;
            _loadBgNext = old;
            _slideFade = -1f;
        }

        // Once per launch: what the loading screen is made of, for tracking down problems in the log.
        private static bool _loadLogged;

        private static void LogLoadingScreen(Transform root)
        {
            if (_loadLogged) return;
            _loadLogged = true;
            var sb = new System.Text.StringBuilder("LoadingScreens: loading screen parts:");
            foreach (Graphic g in root.GetComponentsInChildren<Graphic>(true))
            {
                sb.Append(" | ").Append(g.name).Append(" (").Append(g.GetType().Name);
                var img = g as Image;
                if (img != null && img.sprite != null) sb.Append(" ").Append(img.sprite.name);
                sb.Append(g.gameObject.activeSelf ? "" : ", off").Append(")");
            }
            Plugin.Log.LogInfo(sb.ToString());
        }

        private static void NextLoadingPicture()
        {
            // Looked up each time, so pictures dropped into the override folder show up without a restart.
            List<Picture> pictures = FindPictures("LoadingScreens");
            // Right after the "Loading..." screen (StartScreens.Boot.cs): keep the picture it showed.
            int index = _keepLoadingPicture && LastLoadingPicture.Value >= 0 && LastLoadingPicture.Value < pictures.Count
                ? LastLoadingPicture.Value
                : PickNext(pictures.Count, LoadMode.Value, LoadFixedPicture.Value, LastLoadingPicture);
            _keepLoadingPicture = false;
            _slideTimer = 0f;
            _slideFade = -1f;
            if (_loadBgNext != null) _loadBgNext.Show(false, true);
            if (index < 0) return;
            _loadBg.SetPicture(pictures[index]);
        }

        [HarmonyPatch]
        private static class LoadingPatches
        {
            [HarmonyPostfix]
            [HarmonyPatch(typeof(Hud), "Awake")]
            private static void HudAwake(Hud __instance)
            {
                try { SetupHud(__instance); }
                catch (System.Exception ex) { Plugin.Log.LogError("StartScreens: loading screen setup failed: " + ex); _loadBg = null; _loadBgNext = null; }
            }

            [HarmonyPostfix]
            [HarmonyPatch(typeof(Hud), "UpdateBlackScreen")]
            private static void HudBlack()
            {
                try { UpdateHud(); }
                catch (System.Exception ex) { Plugin.Log.LogError("StartScreens: " + ex); _loadBg = null; }
            }
        }
    }
}
