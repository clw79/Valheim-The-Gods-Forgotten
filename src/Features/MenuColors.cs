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
    internal static class MenuColors
    {
        private const string Section = "MenuColors";

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<Color> Accent;
        internal static ConfigEntry<bool> RecolorPictures;

        // The game's private "remembered colour" fields (see above).
        private static readonly AccessTools.FieldRef<ButtonTextColor, Color> TextDefault =
            AccessTools.FieldRefAccess<ButtonTextColor, Color>("m_defaultColor");
        private static readonly AccessTools.FieldRef<ButtonTextColor, Color> TextMeshDefault =
            AccessTools.FieldRefAccess<ButtonTextColor, Color>("m_defaultMeshColor");
        private static readonly AccessTools.FieldRef<ButtonImageColor, Color> ImageDefault =
            AccessTools.FieldRefAccess<ButtonImageColor, Color>("m_defaultColor");

        // Recoloured copies of pictures, made once per picture (null = the picture isn't orange).
        private static readonly Dictionary<Sprite, Sprite> SpriteCache = new Dictionary<Sprite, Sprite>();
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

            Accent.SettingChanged += (s, e) => ClearCache();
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

        // ---------- going through the menu ----------

        private static void Apply(FejdStartup fs)
        {
            if (!Enabled.Value || fs == null || fs.m_mainMenu == null) return;
            Canvas canvas = fs.m_mainMenu.GetComponentInParent<Canvas>();
            if (canvas == null) return;
            Transform root = canvas.rootCanvas.transform;

            fs.m_toggleColor = Fix(fs.m_toggleColor);

            foreach (Selectable sel in root.GetComponentsInChildren<Selectable>(true))
            {
                ColorBlock cb = sel.colors;
                ColorBlock nb = cb;
                nb.normalColor = Fix(cb.normalColor);
                nb.highlightedColor = Fix(cb.highlightedColor);
                nb.pressedColor = Fix(cb.pressedColor);
                nb.selectedColor = Fix(cb.selectedColor);
                nb.disabledColor = Fix(cb.disabledColor);
                if (nb != cb) sel.colors = nb;
            }

            foreach (ButtonTextColor btc in root.GetComponentsInChildren<ButtonTextColor>(true))
            {
                TextDefault(btc) = Fix(TextDefault(btc));
                TextMeshDefault(btc) = Fix(TextMeshDefault(btc));
            }

            foreach (ButtonImageColor bic in root.GetComponentsInChildren<ButtonImageColor>(true))
                ImageDefault(bic) = Fix(ImageDefault(bic));

            foreach (TMP_Text text in root.GetComponentsInChildren<TMP_Text>(true))
                if (IsGold(text.color)) text.color = Recolor(text.color);

            // Leave the character creator alone: its hair and skin colour pickers are meant to be coloured.
            Transform skip = fs.m_newCharacterPanel != null ? fs.m_newCharacterPanel.transform : null;
            foreach (Image img in root.GetComponentsInChildren<Image>(true))
            {
                if (skip != null && img.transform.IsChildOf(skip)) continue;
                if (IsGold(img.color)) { img.color = Recolor(img.color); continue; }
                if (!RecolorPictures.Value || img.sprite == null) continue;
                float h, s, v;
                Color.RGBToHSV(img.color, out h, out s, out v);
                if (s > 0.2f) continue;   // only pictures shown in their own colours (white or grey tint)
                Sprite blue = RecolorSprite(img.sprite);
                if (blue != null) img.sprite = blue;
            }
        }

        // ---------- recolouring pictures ----------

        // Makes a copy of the picture with its orange-gold pixels turned to the accent colour, or
        // returns null if the picture isn't mostly orange. Game pictures can't be read directly, so we
        // draw the picture's part of its texture into a small temporary render texture and read that.
        private static Sprite RecolorSprite(Sprite sp)
        {
            Sprite result;
            if (SpriteCache.TryGetValue(sp, out result)) return result;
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
                    // Mostly bright orange: recolour. (Brown wood and leather are darker, so they stay.)
                    if (opaque > 0 && gold * 10 >= opaque * 3)
                    {
                        for (int i = 0; i < px.Length; i++)
                            if (px[i].a > 0 && IsGold(px[i], 0.3f, 0.2f)) px[i] = Recolor(px[i]);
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
            SpriteCache[sp] = result;
            return result;
        }

        private static Texture2D ReadRegion(Texture2D src, Rect r, int w, int h)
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
        }
    }
}
