using System.Collections.Generic;
using HarmonyLib;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // The in-game loading screen (the game's Hud class).
    //
    // Hud.m_loadingScreen is a CanvasGroup that fades in while a world loads, on respawn and on
    // teleport. Hud.UpdateBlackScreen runs every frame and fades it; the art is Hud.m_loadingImage, with
    // the tip text (Hud.m_loadingTip) and progress on top.
    //
    // When the Hud is created (Hud.Awake) we put our picture object right after the vanilla image, so
    // the tips and progress still draw over it. After each UpdateBlackScreen we follow the vanilla
    // image: the moment it appears, a new loading screen has started, so we choose the next picture.
    // While ours is shown, the vanilla image is switched off.
    //
    // Later idea (not built yet): one tip per slide. The game already flips tips with Space, click or
    // the arrow keys (Hud.UpdateShownTip, m_loadingTips, m_currentLoadingTipIndex), so slide N could be
    // tied to tip N.
    internal static partial class StartScreens
    {
        private static Background _loadBg;
        private static Image _vanillaLoadingImage;
        private static bool _loadShowing;

        private static void SetupHud(Hud hud)
        {
            _loadBg = null;
            _loadShowing = false;
            if (hud.m_loadingScreen == null) return;
            _vanillaLoadingImage = hud.m_loadingImage;
            var parent = hud.m_loadingScreen.transform;
            _loadBg = Build(parent, "TheGodsForgotten_LoadingBackground");
            int index = 0;
            if (_vanillaLoadingImage != null && _vanillaLoadingImage.transform.parent == parent)
                index = _vanillaLoadingImage.transform.GetSiblingIndex() + 1;
            _loadBg.transform.SetSiblingIndex(index);
        }

        private static void UpdateHud()
        {
            if (_loadBg == null) return;
            bool on = LoadEnabled.Value;
            // The vanilla picture is only part of some black screens (loading, not sleeping).
            bool vanillaShown = _vanillaLoadingImage == null || _vanillaLoadingImage.gameObject.activeInHierarchy;
            bool show = on && vanillaShown;

            if (show && !_loadShowing) NextLoadingPicture();   // a new loading screen just started
            _loadShowing = show;

            _loadBg.Show(show, true);   // the loading screen itself fades, so no extra fade here
            bool hideVanilla = on && _loadBg.HasPicture;
            if (_vanillaLoadingImage != null && _vanillaLoadingImage.enabled == hideVanilla)
                _vanillaLoadingImage.enabled = !hideVanilla;
        }

        private static void NextLoadingPicture()
        {
            // Looked up each time, so pictures dropped into the override folder show up without a restart.
            List<Picture> pictures = FindPictures("LoadingScreens");
            int index = PickNext(pictures.Count, LoadMode.Value, LoadFixedPicture.Value, LastLoadingPicture);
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
