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
    // Later idea (not built yet): one tip per slide. The game already flips tips with Space, click or
    // the arrow keys (Hud.UpdateShownTip, m_loadingTips, m_currentLoadingTipIndex), so slide N could be
    // tied to tip N.
    internal static partial class StartScreens
    {
        private static Background _loadBg;
        private static Hud _hud;
        private static bool _loadShowing;

        // Our picture goes on top of everything in the loading screen (so whatever art the game uses is
        // covered, wherever it sits), and the tip text and the spinning loading indicator are lifted
        // above it with a small Canvas of their own ("override sorting" draws a part of the UI after the
        // rest of its canvas).
        private static void SetupHud(Hud hud)
        {
            _loadBg = null;
            _hud = hud;
            _loadShowing = false;
            if (hud.m_loadingScreen == null) return;
            var parent = hud.m_loadingScreen.transform;
            LogLoadingScreen(parent);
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

            _loadBg.Show(show, true);   // the loading screen itself fades, so no extra fade here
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
                catch (System.Exception ex) { Plugin.Log.LogError("StartScreens: loading screen setup failed: " + ex); _loadBg = null; }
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
