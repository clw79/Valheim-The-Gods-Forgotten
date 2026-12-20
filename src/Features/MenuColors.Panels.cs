using System.Collections.Generic;
using System.Text;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // [SettingsLook]: a new look for the Settings window. The game's painted wood boards behind the
    // window and behind each tab's page are swapped for dark see-through panels like the saga card
    // on the character screen, with a thin accent-coloured edge.
    //
    // How the boards are found: the Settings window has no named "background" field, so we look at
    // every picture (Image) in it and take the big ones. The biggest is the window's board; any other
    // picture at least a fifth of its size is an inner board (a tab's page). Pictures we already
    // recoloured (the blue frames) are kept, as are scroll-area masks (making those see-through
    // would hide the list inside) and the controller picture.
    internal static partial class MenuColors
    {
        private const string PanelSection = "SettingsLook";

        internal static ConfigEntry<bool> PanelsEnabled;
        internal static ConfigEntry<Color> PanelColor;
        internal static ConfigEntry<float> PanelOpacity;
        internal static ConfigEntry<float> InnerOpacity;
        internal static ConfigEntry<bool> PanelEdge;
        internal static ConfigEntry<float> PanelEdgeWidth;
        internal static ConfigEntry<float> MinBoardSize;

        private static void InitPanels(ConfigFile config)
        {
            PanelsEnabled = config.Bind(PanelSection, "Enabled", true,
                "Replace the wood boards behind the Settings window with dark see-through panels like the saga card. " +
                "Takes effect the next time Settings opens.");
            PanelColor = config.Bind(PanelSection, "PanelColor", new Color(0.02f, 0.03f, 0.05f, 1f),
                "Colour of the panels (hex RRGGBBAA; the AA part is ignored, see the opacity settings). Default is a very dark night blue.");
            PanelOpacity = config.Bind(PanelSection, "PanelOpacity", 0.9f,
                new ConfigDescription("How solid the window's main panel is (0 = invisible, 1 = solid).", new AcceptableValueRange<float>(0f, 1f)));
            InnerOpacity = config.Bind(PanelSection, "InnerOpacity", 0.35f,
                new ConfigDescription("How solid the inner panels (each tab's page) are, on top of the main panel.", new AcceptableValueRange<float>(0f, 1f)));
            PanelEdge = config.Bind(PanelSection, "AccentEdge", true,
                "Draw a thin accent-coloured edge around the main panel.");
            PanelEdgeWidth = config.Bind(PanelSection, "AccentEdgeWidth", 2f,
                new ConfigDescription("Width of that edge, in pixels.", new AcceptableValueRange<float>(0.5f, 8f)));
            MinBoardSize = config.Bind(PanelSection, "MinBoardSize", 0.2f,
                new ConfigDescription("A picture counts as a board when its area is at least this share of the biggest one (0.2 = a fifth). " +
                    "Raise it if a smaller box turns into a dark panel, lower it if a board keeps its wood.", new AcceptableValueRange<float>(0.05f, 1f)));
        }

        // The Settings window we last changed: done once per window (the game makes a new one each time).
        private static Settings _panelsFor;

        private static void ApplyPanels(Settings settings)
        {
            if (!PanelsEnabled.Value || settings == _panelsFor) return;
            _panelsFor = settings;

            // Only pictures that could be boards count when finding the biggest (a full-screen dimmer
            // behind the window has no picture, so it never wins).
            Image[] images = settings.GetComponentsInChildren<Image>(true);
            // Full-screen pictures (a dimmer or vignette over the game) are never boards.
            Canvas canvas = settings.GetComponentInParent<Canvas>(true);
            float screenArea = canvas != null ? Area((RectTransform)canvas.rootCanvas.transform) : float.MaxValue;
            Image biggest = null;
            float biggestArea = 0f;
            foreach (Image img in images)
            {
                if (!IsBoard(img)) continue;
                float a = Area(img);
                if (a >= screenArea * 0.9f) continue;
                if (a > biggestArea) { biggestArea = a; biggest = img; }
            }
            if (biggest == null || biggestArea <= 0f) return;
            LogBoards(images, biggestArea);

            var boards = new List<Image>();
            foreach (Image img in images)
                if (IsBoard(img) && Area(img) < screenArea * 0.9f &&
                    (img == biggest || Area(img) >= biggestArea * MinBoardSize.Value)) boards.Add(img);

            foreach (Image img in boards)
            {
                bool main = img == biggest;
                Color c = PanelColor.Value;
                c.a = main ? PanelOpacity.Value : InnerOpacity.Value;
                img.sprite = null;          // plain rectangle instead of the painted wood
                img.overrideSprite = null;
                img.type = Image.Type.Simple;
                img.color = c;
                if (main && PanelEdge.Value)
                {
                    // Outline draws the panel again, shifted by a few pixels each way, behind it: on a plain
                    // rectangle that shows as a thin edge around it.
                    Outline edge = img.gameObject.AddComponent<Outline>();
                    Color a = Accent.Value;
                    a.a = 0.8f;
                    edge.effectColor = a;
                    float w = PanelEdgeWidth.Value;
                    edge.effectDistance = new Vector2(w, -w);
                    edge.useGraphicAlpha = false;
                }
            }
        }

        private static bool IsBoard(Image img)
        {
            if (img.sprite == null) return false;
            if (img.sprite.texture != null && img.sprite.texture.name.StartsWith("TheGodsForgotten_")) return false; // a frame we turned blue
            if (img.GetComponent<Mask>() != null || img.GetComponent<RectMask2D>() != null) return false;
            if (img.GetComponent<Selectable>() != null) return false;   // a button's own picture
            if (img.GetComponentInParent<Valheim.SettingsGui.GamepadMapController>(true) != null) return false;
            return true;
        }

        private static float Area(Image img) { return Area(img.rectTransform); }

        private static float Area(RectTransform rt)
        {
            Rect r = rt.rect;
            return Mathf.Abs(r.width * r.height);
        }

        // Once per launch: the biggest pictures in the Settings window, so if the wrong thing turns into
        // a panel (or a board keeps its wood) the log says what it is called.
        private static bool _boardsLogged;

        private static void LogBoards(Image[] images, float biggestArea)
        {
            if (_boardsLogged || !LogLeftovers.Value) return;
            _boardsLogged = true;
            var sb = new StringBuilder("SettingsLook pictures (share of biggest):");
            foreach (Image img in images)
            {
                float share = Area(img) / biggestArea;
                if (share < 0.05f) continue;
                sb.Append(" | '").Append(img.name).Append("' ").Append(share.ToString("0.00"))
                  .Append(" sprite=").Append(img.sprite != null ? img.sprite.name : "none")
                  .Append(IsBoard(img) ? "" : " (kept)");
            }
            Plugin.Log.LogInfo(sb.ToString());
        }
    }
}
