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
    // How the boards are found: by the name of the game's picture. The window's board is
    // "woodpanel_settings", popups use "woodpanel_password", drop-down lists "woodpanel_400_tileable",
    // and each tab's page sits on "panel_interior_bkg_128" (read from the game's log in testing).
    // Scroll-area masks are never changed (making those see-through would hide the list inside).
    internal static partial class MenuColors
    {
        private const string PanelSection = "SettingsLook";

        internal static ConfigEntry<bool> PanelsEnabled;
        internal static ConfigEntry<Color> PanelColor;
        internal static ConfigEntry<float> PanelOpacity;
        internal static ConfigEntry<float> InnerOpacity;
        internal static ConfigEntry<bool> PanelEdge;
        internal static ConfigEntry<float> PanelEdgeWidth;
        internal static ConfigEntry<string> BoardPictures;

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
            BoardPictures = config.Bind(PanelSection, "BoardPictures", "woodpanel,panel_interior",
                "Which of the game's pictures are wood boards to replace, by part of their name, separated by commas. " +
                "The log line \"SettingsLook pictures\" lists every picture name in the Settings window.");
        }

        // The Settings window we last changed: done once per window (the game makes a new one each time).
        private static Settings _panelsFor;

        private static void ApplyPanels(Settings settings)
        {
            if (!PanelsEnabled.Value || settings == _panelsFor) return;
            _panelsFor = settings;
            Image[] images = settings.GetComponentsInChildren<Image>(true);
            LogBoards(images);

            string[] names = BoardNames();
            foreach (Image img in images)
            {
                int kind = BoardKind(img, names);
                if (kind == 0) continue;
                bool main = kind == 1;
                Color c = PanelColor.Value;
                c.a = main ? PanelOpacity.Value : InnerOpacity.Value;
                img.sprite = null;          // plain rectangle instead of the painted wood
                img.overrideSprite = null;
                // The game's board also has its own material carrying the wood texture with ragged
                // edges; with no sprite, Unity would draw that texture instead. Plain UI material:
                img.material = null;
                img.type = Image.Type.Simple;
                img.color = c;
                if (main && PanelEdge.Value && img.GetComponent<Outline>() == null)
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

        private static string[] BoardNames()
        {
            var list = new List<string>();
            foreach (string part in BoardPictures.Value.Split(','))
            {
                string t = part.Trim().ToLowerInvariant();
                if (t.Length > 0) list.Add(t);
            }
            return list.ToArray();
        }

        // 0 = not a board, 1 = a main board (the window, a popup, a drop-down list), 2 = an inner board
        // (a tab's page: its picture name has "interior" in it). Our recoloured copies keep the
        // original picture's name, so this works after the gold pass too.
        private static int BoardKind(Image img, string[] names)
        {
            if (img.sprite == null) return 0;
            if (img.GetComponent<Mask>() != null || img.GetComponent<RectMask2D>() != null) return 0;
            string n = img.sprite.name.ToLowerInvariant();
            foreach (string part in names)
                if (n.Contains(part)) return n.Contains("interior") ? 2 : 1;
            return 0;
        }

        // Once per launch: every picture name in the Settings window, so if the wrong thing turns into
        // a panel (or a board keeps its wood) the log says what it is called.
        private static bool _boardsLogged;

        private static void LogBoards(Image[] images)
        {
            if (_boardsLogged || !LogLeftovers.Value) return;
            _boardsLogged = true;
            string[] names = BoardNames();
            var seen = new HashSet<string>();
            var sb = new StringBuilder("SettingsLook pictures:");
            foreach (Image img in images)
            {
                if (img.sprite == null || !seen.Add(img.sprite.name)) continue;
                int kind = BoardKind(img, names);
                sb.Append(" | '").Append(img.sprite.name).Append("' on '").Append(img.name).Append("'")
                  .Append(kind == 1 ? " (main panel)" : kind == 2 ? " (inner panel)" : "");
            }
            Plugin.Log.LogInfo(sb.ToString());
        }
    }
}
