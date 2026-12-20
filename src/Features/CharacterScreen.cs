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
    // Feature: a redesigned character selection screen.
    //
    // Four parts, each with its own config section and Enabled switch:
    //  [CharacterBackdrop] your picture (the aurora plaza) behind your 3D character instead of the
    //                      game's campfire scenery, with flickering torch lights and an aurora glow
    //                      lighting the character (CharacterScreen.Backdrop.cs).
    //  [SagaCard]          a panel beside the character with their story so far: days since they were
    //                      made, deaths, enemies slain, distance travelled, top skills... (.Saga.cs).
    //  [CharacterList]     every character in a list down the side; click one to pick it, or use the
    //                      Up/Down arrow keys. Replaces the left/right arrows (.List.cs).
    //  [CharacterScreenStyle] hides the cloud/local save notice, colours the name in the accent colour
    //                      and lets you rename the buttons (.Style.cs).
    //
    // How the game's character screen works (FejdStartup, the start scene's menu class):
    //  - ShowCharacterSelection() opens the screen (m_characterSelectScreen). The main camera glides to
    //    m_cameraMarkerCharacter in UpdateCamera().
    //  - UpdateCharacterList() runs every time you switch character (arrows, new, delete). It writes the
    //    name (m_csName) and calls SetupCharacterPreview(profile), which spawns a real Player at
    //    m_characterPreviewPoint and loads that save into it, so gear, skills and trophies are real.
    //  - The list of saves is the private m_profiles, and the shown one is the private m_profileIndex.
    // We add postfixes (code that runs right after the game's function) to UpdateCharacterList,
    // ShowCharacterSelection and Update, and read the private fields with AccessTools.
    [Feature(130)]
    internal static partial class CharacterScreen
    {
        // The game's private fields and functions we need, looked up once.
        private static readonly AccessTools.FieldRef<FejdStartup, GameObject> PlayerInstance =
            AccessTools.FieldRefAccess<FejdStartup, GameObject>("m_playerInstance");
        private static readonly AccessTools.FieldRef<FejdStartup, List<PlayerProfile>> Profiles =
            AccessTools.FieldRefAccess<FejdStartup, List<PlayerProfile>>("m_profiles");
        private static readonly AccessTools.FieldRef<FejdStartup, int> ProfileIndex =
            AccessTools.FieldRefAccess<FejdStartup, int>("m_profileIndex");
        private static readonly AccessTools.FieldRef<FejdStartup, Vector3> CamSpeed =
            AccessTools.FieldRefAccess<FejdStartup, Vector3>("camSpeed");
        private static readonly AccessTools.FieldRef<FejdStartup, Vector3> CamRotSpeed =
            AccessTools.FieldRefAccess<FejdStartup, Vector3>("camRotSpeed");
        private static readonly MethodInfo UpdateCharacterListMethod =
            AccessTools.Method(typeof(FejdStartup), "UpdateCharacterList");

        internal static void Init(ConfigFile config)
        {
            InitBackdrop(config);
            InitSaga(config);
            InitList(config);
            InitStyle(config);
            // Any setting changed (in the file or a config manager): redraw the panels on the next frame.
            config.SettingChanged += (s, e) => _dirty = true;
            Plugin.Harmony.PatchAll(typeof(Patches));
        }

        private static bool _dirty;

        // ---------- shared helpers ----------

        // The profile (save) currently shown, or null when there are no characters.
        private static PlayerProfile CurrentProfile(FejdStartup fs)
        {
            List<PlayerProfile> list = Profiles(fs);
            int i = ProfileIndex(fs);
            return list != null && i >= 0 && i < list.Count ? list[i] : null;
        }

        // Shows another character, exactly as the game's arrow buttons do.
        private static void SelectProfile(FejdStartup fs, int index)
        {
            List<PlayerProfile> list = Profiles(fs);
            if (list == null || list.Count == 0) return;
            index = Mathf.Clamp(index, 0, list.Count - 1);
            if (index == ProfileIndex(fs)) return;
            ProfileIndex(fs) = index;
            UpdateCharacterListMethod.Invoke(fs, null);
        }

        private static Color Accent { get { return MenuColors.Accent != null ? MenuColors.Accent.Value : new Color(0.47f, 0.86f, 1f, 1f); } }

        private static bool Active(GameObject go) { return go != null && go.activeInHierarchy; }

        private static RectTransform NewUi(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = 5;   // the UI layer
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            return rt;
        }

        private static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        // A text label in the game's own font (borrowed from the character name).
        private static TextMeshProUGUI NewText(string name, Transform parent, FejdStartup fs, float size)
        {
            RectTransform rt = NewUi(name, parent);
            var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            if (fs.m_csName != null && fs.m_csName.font != null) t.font = fs.m_csName.font;
            t.fontSize = size;
            t.color = Color.white;
            t.raycastTarget = false;
            t.richText = true;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            return t;
        }

        // A plain coloured rectangle (panel backgrounds, lines).
        private static Image NewBox(string name, Transform parent, Color color)
        {
            RectTransform rt = NewUi(name, parent);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
            return img;
        }

        private static string Hex(Color c) { return "#" + ColorUtility.ToHtmlStringRGB(c); }

        [HarmonyPatch]
        private static class Patches
        {
            // The menu scene opened (game start, or logging out): everything we made last time is gone.
            [HarmonyPostfix]
            [HarmonyPatch(typeof(FejdStartup), "Start")]
            private static void FejdStart(FejdStartup __instance)
            {
                try { SetupBackdrop(__instance); }
                catch (Exception ex) { Plugin.Log.LogError("CharacterScreen backdrop setup: " + ex); }
                _saga = null;
                _list = null;
                _arrowsL = _arrowsR = null;
            }

            [HarmonyPostfix]
            [HarmonyPatch(typeof(FejdStartup), "ShowCharacterSelection")]
            private static void ShowCharacterSelection(FejdStartup __instance)
            {
                try { Refresh(__instance); }
                catch (Exception ex) { Plugin.Log.LogError("CharacterScreen: " + ex); }
            }

            // Runs after every character switch, new character and delete.
            [HarmonyPostfix]
            [HarmonyPatch(typeof(FejdStartup), "UpdateCharacterList")]
            private static void UpdateCharacterList(FejdStartup __instance)
            {
                try { Refresh(__instance); }
                catch (Exception ex) { Plugin.Log.LogError("CharacterScreen: " + ex); }
            }

            [HarmonyPostfix]
            [HarmonyPatch(typeof(FejdStartup), "Update")]
            private static void FejdUpdate(FejdStartup __instance)
            {
                try { UpdateBackdrop(__instance); }
                catch (Exception ex) { Plugin.Log.LogError("CharacterScreen backdrop: " + ex); _bdCanvas = null; }
                try { UpdatePanels(__instance); }
                catch (Exception ex) { Plugin.Log.LogError("CharacterScreen: " + ex); }
            }
        }

        // Rebuilds what shows the current character: the saga card, the list, the styling.
        private static void Refresh(FejdStartup fs)
        {
            RefreshSaga(fs);
            RefreshList(fs);
            ApplyStyle(fs);
        }

        // Every frame: show our panels only while the character list (not the creator) is open.
        private static void UpdatePanels(FejdStartup fs)
        {
            bool selecting = Active(fs.m_selectCharacterPanel);
            if (_dirty && Active(fs.m_characterSelectScreen)) { _dirty = false; Refresh(fs); }
            if (_saga != null)
            {
                bool want = selecting && SagaEnabled.Value && CurrentProfile(fs) != null;
                if (_saga.gameObject.activeSelf != want) _saga.gameObject.SetActive(want);
            }
            if (_list != null)
            {
                bool want = selecting && ListEnabled.Value;
                if (_list.gameObject.activeSelf != want) _list.gameObject.SetActive(want);
                if (want) UpdateListKeys(fs);
            }
        }
    }
}
