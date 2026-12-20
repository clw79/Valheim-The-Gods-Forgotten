using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // The start screens (the game's FejdStartup class, in the "start" scene).
    //
    // Behind the menus is a live 3D scene (the camp fire) seen by FejdStartup.m_mainCamera. The menus
    // are uGUI panels on a screen canvas: m_mainMenu, m_characterSelectScreen, m_startGamePanel (world /
    // server list), m_creditsPanel and m_loading ("Loading..." while a world starts).
    //
    // When the menu scene starts (FejdStartup.Start, which runs at game launch and each time you log
    // out back to the menu), we choose the next picture and add it as the FIRST child of the menu
    // canvas, so it draws in front of the 3D scene but behind every button and text. Each frame
    // (FejdStartup.Update) we look at which panel is open and fade the picture in or out to match the
    // per-screen switches, and hide the Valheim logo on the main menu.
    internal static partial class StartScreens
    {
        private static Background _menuBg;
        private static readonly List<GameObject> _logos = new List<GameObject>();
        private static bool _logosHidden;
        // True while the character screen shows its own backdrop instead of our picture.
        private static bool _hiddenForBackdrop;

        private static void SetupMenu(FejdStartup fs)
        {
            _menuBg = null;
            _hiddenForBackdrop = false;
            try { PrepareMenuLoadingText(fs); }
            catch (System.Exception ex) { Plugin.Log.LogWarning("StartScreens: \"Loading...\" text recolour failed: " + ex.Message); }
            if (fs.m_mainMenu == null) return;
            Canvas canvas = fs.m_mainMenu.GetComponentInParent<Canvas>();
            if (canvas == null) { Plugin.Log.LogWarning("StartScreens: menu canvas not found."); return; }
            canvas = canvas.rootCanvas;

            List<Picture> pictures = FindPictures("StartScreens");
            // The first time after launch, when the first screen showed a start picture (BootPicture =
            // StartPicture), show that same one, so the two screens run together.
            int index = _bootPicture >= 0 && _bootPicture < pictures.Count
                ? _bootPicture
                : PickNext(pictures.Count, Mode.Value, FixedPicture.Value, LastStartPicture);
            bool fromBoot = _bootPicture >= 0;
            _bootPicture = -1;
            if (index < 0) { Plugin.Log.LogWarning("StartScreens: no start screen pictures found."); return; }

            _menuBg = Build(canvas.transform, "TheGodsForgotten_StartBackground");
            _menuBg.transform.SetAsFirstSibling();
            _menuBg.SetPicture(pictures[index]);
            if (fromBoot) _menuBg.Show(true, true);   // already on screen: no fade in from the campfire
            Plugin.Log.LogInfo("StartScreens: showing " + pictures[index].Name + " (" + (index + 1) + " of " + pictures.Count + ").");

            // The Valheim logo: any picture on the menu canvas with "logo" in its name.
            _logos.Clear();
            foreach (var t in canvas.GetComponentsInChildren<Transform>(true))
            {
                if (t.name.ToLowerInvariant().Contains("logo") && t.GetComponent<Graphic>() != null &&
                    t.GetComponentInParent<Background>() == null)
                    _logos.Add(t.gameObject);
            }
            _logosHidden = false;
        }

        private static void UpdateMenu(FejdStartup fs)
        {
            if (_menuBg == null) return;
            bool want = false;
            bool mainMenuOpen = false;
            bool backdropShowing = false;
            if (Enabled.Value)
            {
                if (Active(fs.m_loading)) want = OnMainMenu.Value || OnWorldSelect.Value;
                else if (Active(fs.m_startGamePanel) || Active(fs.m_createWorldPanel)) want = OnWorldSelect.Value;
                else if (Active(fs.m_characterSelectScreen))
                {
                    backdropShowing = CharacterScreen.BackdropReady;
                    want = OnCharacterSelect.Value && !backdropShowing;
                }
                else if (Active(fs.m_creditsPanel)) want = OnMainMenu.Value;
                // Manage saves (from the character or world screen) covers the menus: show the picture behind it.
                else if (fs.m_manageSavesMenu != null && fs.m_manageSavesMenu.IsVisible()) want = OnMainMenu.Value;
                else if (Active(fs.m_mainMenu)) { want = OnMainMenu.Value; mainMenuOpen = true; }
                else want = _menuBg.Group.alpha > 0.5f; // a popup on top: keep what was there
            }
            // Coming back from the character screen (Back, or starting the game): appear at once. A fade-in
            // would let the game's campfire scene show through for a moment, because the character
            // screen's backdrop is already leaving and the scenery comes back the same frame.
            bool instant = want && _hiddenForBackdrop;
            _hiddenForBackdrop = backdropShowing;
            _menuBg.Show(want, instant);

            bool hideLogo = Enabled.Value && mainMenuOpen && want && HideGameLogo.Value;
            if (hideLogo != _logosHidden)
            {
                foreach (var go in _logos)
                    if (go != null) go.SetActive(!hideLogo);
                _logosHidden = hideLogo;
            }
        }

        private static bool Active(GameObject go) { return go != null && go.activeInHierarchy; }

        [HarmonyPatch]
        private static class MenuPatches
        {
            [HarmonyPostfix]
            [HarmonyPatch(typeof(FejdStartup), "Start")]
            private static void FejdStart(FejdStartup __instance)
            {
                try { SetupMenu(__instance); }
                catch (System.Exception ex) { Plugin.Log.LogError("StartScreens: menu setup failed: " + ex); _menuBg = null; }
            }

            [HarmonyPostfix]
            [HarmonyPatch(typeof(FejdStartup), "Update")]
            private static void FejdUpdate(FejdStartup __instance)
            {
                try { UpdateMenu(__instance); }
                catch (System.Exception ex) { Plugin.Log.LogError("StartScreens: " + ex); _menuBg = null; }
            }
        }
    }
}
