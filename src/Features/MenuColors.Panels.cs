using System.Collections.Generic;
using System.Text;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // [PanelStyle]: one panel look for the whole mod. Black see-through panels with rounded corners
    // and a thin accent-coloured edge. Used for:
    //  - the game's painted wood boards on the start screens (main menu popups, world list, character
    //    screen bar...) and in the Settings window (main menu and in game), which are swapped out;
    //  - the mod's own panels (saga card, character list), through StylePanel.
    // New screens should call StylePanel too, so every panel in the game looks the same.
    //
    // How the boards are found: by the name of the game's picture. The window's board is
    // "woodpanel_settings", popups use "woodpanel_password", drop-down lists "woodpanel_400_tileable",
    // and each tab's page sits on "panel_interior_bkg_128" (read from the game's log in testing).
    // Scroll-area masks are never changed (making those see-through would hide the list inside).
    internal static partial class MenuColors
    {
        private const string PanelSection = "PanelStyle";

        internal static ConfigEntry<bool> PanelsEnabled;
        internal static ConfigEntry<Color> PanelColor;
        internal static ConfigEntry<float> PanelOpacity;
        internal static ConfigEntry<float> InnerOpacity;
        internal static ConfigEntry<bool> PanelEdge;
        internal static ConfigEntry<float> PanelEdgeWidth;
        internal static ConfigEntry<float> CornerRadius;
        internal static ConfigEntry<bool> CharacterBar;
        internal static ConfigEntry<float> SectionFill;
        internal static ConfigEntry<float> SectionEdge;
        internal static ConfigEntry<bool> SectionCorners;
        internal static ConfigEntry<float> StoneTexture;
        internal static ConfigEntry<bool> MainMenuPanel;
        internal static ConfigEntry<bool> StorageBarStyle;
        internal static ConfigEntry<float> StorageWarnAt;
        internal static ConfigEntry<Vector2> MainMenuPadding;
        internal static ConfigEntry<string> BoardPictures;

        private static void InitPanels(ConfigFile config)
        {
            PanelsEnabled = config.Bind(PanelSection, "Enabled", true,
                "One panel look for the whole mod: the game's wood boards on the start screens and in Settings become black " +
                "see-through panels with rounded corners, and the mod's own panels (saga card, character list) use the same look. " +
                "Takes effect the next time a screen opens.");
            PanelColor = config.Bind(PanelSection, "PanelColor", new Color(0f, 0f, 0f, 1f),
                "Colour of the panels (hex RRGGBBAA; the AA part is ignored, see the opacity settings). Default is black, like the saga card.");
            PanelOpacity = config.Bind(PanelSection, "PanelOpacity", 0.95f,
                new ConfigDescription("How solid the panels are (0 = invisible, 1 = solid).", new AcceptableValueRange<float>(0f, 1f)));
            InnerOpacity = config.Bind(PanelSection, "InnerOpacity", 0.5f,
                new ConfigDescription("How solid the inner panels (a page inside a panel, like each Settings tab) are, on top of the main panel.", new AcceptableValueRange<float>(0f, 1f)));
            PanelEdge = config.Bind(PanelSection, "AccentEdge", true,
                "Draw a thin accent-coloured edge around each panel.");
            PanelEdgeWidth = config.Bind(PanelSection, "AccentEdgeWidth", 2f,
                new ConfigDescription("Width of that edge, in pixels.", new AcceptableValueRange<float>(0.5f, 8f)));
            CharacterBar = config.Bind(PanelSection, "CharacterScreenBar", true,
                "Give the bar behind the buttons at the bottom of the character screen the same black panel look.");
            SectionFill = config.Bind(PanelSection, "SectionFill", 0.06f,
                new ConfigDescription("Brightness of the light fill inside section outlines (the parts of the crafting panel). 0 = none.",
                    new AcceptableValueRange<float>(0f, 0.3f)));
            SectionEdge = config.Bind(PanelSection, "SectionEdge", 0.6f,
                new ConfigDescription("How strong the thin accent outline around sections is (0 = none, 1 = as strong as panel edges).",
                    new AcceptableValueRange<float>(0f, 1f)));
            SectionCorners = config.Bind(PanelSection, "SectionCorners", true,
                "Short bright accent marks in the corners of section outlines.");
            StoneTexture = config.Bind(PanelSection, "StoneTexture", 0.08f,
                new ConfigDescription("Strength of the faint stone grain on panels, like the carved stone in the art (0 = plain black).",
                    new AcceptableValueRange<float>(0f, 0.4f)));
            MainMenuPanel = config.Bind(PanelSection, "MainMenuPanel", true,
                "Put a panel behind the main menu's buttons (Start game, Settings, Exit...).");
            MainMenuPadding = config.Bind(PanelSection, "MainMenuPadding", new Vector2(40f, 24f),
                "How far the main menu panel reaches past the buttons, left/right and top/bottom, in UI pixels. " +
                "Takes effect the next time the main menu opens.");
            StorageBarStyle = config.Bind(PanelSection, "StorageBar", true,
                "Make the cloud storage bar on the Manage saves screen easier to read: a visible track with an edge, marks at " +
                "25/50/75%, and a filled part that turns red as storage gets full.");
            StorageWarnAt = config.Bind(PanelSection, "StorageWarnAt", 0.75f,
                new ConfigDescription("How full the cloud storage must be (0.75 = 75%) before the bar starts turning red.",
                    new AcceptableValueRange<float>(0f, 1f)));
            CornerRadius = config.Bind(PanelSection, "CornerRadius", 12f,
                new ConfigDescription("How rounded the panel corners are, in pixels (1 = square).", new AcceptableValueRange<float>(1f, 64f)));
            BoardPictures = config.Bind(PanelSection, "BoardPictures", "woodpanel,panel_interior",
                "Which of the game's pictures are wood boards to replace, by part of their name, separated by commas. " +
                "The log lines \"PanelStyle pictures\" list every picture name on each screen.");
        }

        // The Settings window we last changed: done once per window (the game makes a new one each time).
        private static Settings _panelsFor;

        private static void ApplyPanels(Settings settings)
        {
            if (!PanelsEnabled.Value || settings == _panelsFor) return;
            _panelsFor = settings;
            Image[] images = settings.GetComponentsInChildren<Image>(true);
            LogBoards("Settings window", images);
            ReplaceBoards(images, null);
        }

        // Every start screen (the whole menu canvas): wood boards anywhere become panels. Runs with the
        // once-a-second colour pass, so popups and lists made later are caught too; a board already
        // changed no longer matches, so it costs one name check per picture.
        private static void ApplyMenuPanels(Transform root)
        {
            if (!PanelsEnabled.Value || root == null) return;
            Image[] images = root.GetComponentsInChildren<Image>(true);
            LogBoards("start screens", images);
            ReplaceBoards(images, Settings.instance != null ? Settings.instance.transform : null);
        }

        // The main menu's button list (FejdStartup.m_menuList: Start game, Settings, Exit...). The game
        // has a wood board there that is normally not drawn; we put our own panel behind the buttons
        // instead, a little bigger than the list (MainMenuPadding) so the buttons don't touch its edge.
        private const string MenuPanelName = "TheGodsForgotten_MenuPanel";

        private static void ApplyMainMenuPanel(FejdStartup fs)
        {
            if (fs.m_menuList == null) return;
            Transform list = fs.m_menuList.transform;
            Transform mine = list.Find(MenuPanelName);
            bool want = PanelsEnabled.Value && MainMenuPanel.Value;
            if (mine != null)
            {
                if (mine.gameObject.activeSelf != want) mine.gameObject.SetActive(want);
                return;
            }
            if (!want) return;
            Image own = fs.m_menuList.GetComponent<Image>();
            if (own != null) own.enabled = false;   // the game's board stays hidden
            var go = new GameObject(MenuPanelName, typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            go.GetComponent<LayoutElement>().ignoreLayout = true;
            go.layer = fs.m_menuList.layer;
            var rt = (RectTransform)go.transform;
            rt.SetParent(list, false);
            rt.SetAsFirstSibling();   // behind the buttons
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            Vector2 pad = MainMenuPadding.Value;
            rt.offsetMin = new Vector2(-pad.x, -pad.y);
            rt.offsetMax = new Vector2(pad.x, pad.y);
            Image img = go.GetComponent<Image>();
            img.raycastTarget = false;
            MakePanel(img, true);
        }

        // The character screen (FejdStartup.m_characterSelectScreen): if the bar behind the buttons at
        // the bottom wasn't caught by name, it is the first picture above the Start button. Once per
        // menu scene.
        private static GameObject _panelsForChar;

        private static void ApplyCharacterPanels(FejdStartup fs)
        {
            if (!PanelsEnabled.Value || !CharacterBar.Value || fs.m_characterSelectScreen == null) return;
            if (fs.m_characterSelectScreen == _panelsForChar) return;
            _panelsForChar = fs.m_characterSelectScreen;
            if (fs.m_csStartButton != null)
                for (Transform t = fs.m_csStartButton.transform.parent; t != null && t != fs.m_characterSelectScreen.transform; t = t.parent)
                {
                    Image img = t.GetComponent<Image>();
                    if (img == null || img.sprite == null || img.GetComponent<Mask>() != null) continue;
                    if (img.sprite.name == "TheGodsForgotten_Rounded") break;   // already a panel
                    Plugin.Log.LogInfo("PanelStyle: character screen bar is '" + img.name + "' (picture " + img.sprite.name + ").");
                    MakePanel(img, true);
                    break;
                }
        }

        // Returns how many boards it changed.
        private static int ReplaceBoards(Image[] images, Transform skip)
        {
            int count = 0;
            string[] names = BoardNames();
            foreach (Image img in images)
            {
                if (skip != null && img.transform.IsChildOf(skip)) continue;
                if (!img.enabled) continue;   // a board the game keeps hidden: leave it hidden (no edge either)
                int kind = BoardKind(img, names);
                if (kind == 0) continue;
                if (kind == 3) MakeHighlight(img);
                else MakePanel(img, kind == 1);
                count++;
            }
            return count;
        }

        // The mod's shared panel look, for the mod's own panels: call this on a panel's background Image
        // whenever it is (re)built. Safe to call again.
        internal static void StylePanel(Image img, bool main)
        {
            if (img == null) return;
            if (PanelsEnabled == null || !PanelsEnabled.Value)
            {
                img.color = new Color(0f, 0f, 0f, 0.9f);   // plain black box, as before
                return;
            }
            MakePanel(img, main);
        }

        // A focus highlight: no fill, just a brighter accent ring in the panel's shape.
        private static void MakeHighlight(Image img)
        {
            img.sprite = RoundedSprite(CornerRadius.Value, PanelEdgeWidth.Value + 1f);
            img.overrideSprite = null;
            img.material = null;
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = 1f;
            img.color = Accent.Value;
        }

        // A light outline around a part of a window (sections of the crafting panel): a faint fill and a
        // thin, dim accent ring, as our own object behind the section's contents. rect is in parent's space.
        internal static void AddSectionOutline(RectTransform parent, string name, Rect rect)
        {
            if (parent == null || parent.Find(name) != null) return;
            var go = new GameObject(name, typeof(RectTransform), typeof(LayoutElement));
            go.GetComponent<LayoutElement>().ignoreLayout = true;
            go.layer = parent.gameObject.layer;
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.SetSiblingIndex(Mathf.Min(1, parent.childCount - 1));   // just above the panel's own background
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = rect.center - parent.rect.center;
            rt.sizeDelta = rect.size;
            Image fill = go.AddComponent<Image>();
            fill.sprite = RoundedSprite(8f, 0f);
            fill.type = Image.Type.Sliced;
            fill.color = new Color(1f, 1f, 1f, SectionFill.Value);
            fill.raycastTarget = false;
            var ring = new GameObject("Ring", typeof(RectTransform), typeof(Image));
            var rrt = (RectTransform)ring.transform;
            rrt.SetParent(rt, false);
            rrt.anchorMin = Vector2.zero; rrt.anchorMax = Vector2.one;
            rrt.offsetMin = Vector2.zero; rrt.offsetMax = Vector2.zero;
            Image ri = ring.GetComponent<Image>();
            ri.sprite = RoundedSprite(8f, 1.5f);
            ri.type = Image.Type.Sliced;
            Color a = Accent.Value; a.a = SectionEdge.Value;
            ri.color = a;
            ri.raycastTarget = false;

            // Corner marks: short bright accent strokes in each corner, a small crafted detail.
            if (SectionCorners.Value)
            {
                Color c = Accent.Value; c.a = Mathf.Clamp01(SectionEdge.Value * 2.5f);
                for (int i = 0; i < 4; i++)
                {
                    float x = (i & 1) == 0 ? 0f : 1f, y = (i & 2) == 0 ? 0f : 1f;
                    AddStroke(rt, new Vector2(x, y), new Vector2(14f, 2f), c);
                    AddStroke(rt, new Vector2(x, y), new Vector2(2f, 14f), c);
                }
            }
        }

        // A small bar pinned to a corner (anchor) of parent, reaching inwards.
        private static void AddStroke(RectTransform parent, Vector2 corner, Vector2 size, Color color)
        {
            var go = new GameObject("Corner", typeof(RectTransform), typeof(Image));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = corner;
            rt.pivot = corner;
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = size;
            Image img = go.GetComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
        }

        // A title divider: a thin accent line, brightest in the middle and fading out at both ends, with a
        // small diamond at its centre. x/y in parent's space (centre of the line).
        internal static void AddTitleDivider(RectTransform parent, float x, float y, float width)
        {
            const string name = "TheGodsForgotten_TitleDivider";
            if (parent == null || parent.Find(name) != null) return;
            var go = new GameObject(name, typeof(RectTransform), typeof(LayoutElement));
            go.GetComponent<LayoutElement>().ignoreLayout = true;
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(x, y) - parent.rect.center;
            rt.sizeDelta = new Vector2(width, 10f);
            Color a = Accent.Value;
            // The line: a few segments with less and less strength towards the ends.
            const int seg = 8;
            for (int i = 0; i < seg; i++)
            {
                float t = (i + 0.5f) / seg;                      // 0..1 across the line
                float strength = 1f - Mathf.Abs(t - 0.5f) * 2f;   // 1 in the middle, 0 at the ends
                var s = new GameObject("Line", typeof(RectTransform), typeof(Image));
                var srt = (RectTransform)s.transform;
                srt.SetParent(rt, false);
                srt.anchorMin = new Vector2((float)i / seg, 0.5f);
                srt.anchorMax = new Vector2((float)(i + 1) / seg, 0.5f);
                srt.sizeDelta = new Vector2(0f, 1.5f);
                Image si = s.GetComponent<Image>();
                si.color = new Color(a.r, a.g, a.b, 0.85f * strength);
                si.raycastTarget = false;
            }
            var d = new GameObject("Diamond", typeof(RectTransform), typeof(Image));
            var drt = (RectTransform)d.transform;
            drt.SetParent(rt, false);
            drt.anchorMin = drt.anchorMax = new Vector2(0.5f, 0.5f);
            drt.sizeDelta = new Vector2(7f, 7f);
            drt.localRotation = Quaternion.Euler(0f, 0f, 45f);
            Image di = d.GetComponent<Image>();
            di.color = a;
            di.raycastTarget = false;
        }

        // Turns one board into a black rounded panel; main panels get the accent edge.
        private static void MakePanel(Image img, bool main)
        {
            Color c = PanelColor.Value;
            c.a = main ? PanelOpacity.Value : InnerOpacity.Value;
            // A rounded rectangle instead of the painted wood. "Sliced" keeps the corners the same size
            // however big the panel is: only the middle of the picture is stretched.
            img.sprite = RoundedSprite(CornerRadius.Value, 0f);
            img.overrideSprite = null;
            // The game's board also has its own material carrying the wood texture with ragged
            // edges; Unity would draw that instead of a plain picture. Plain UI material:
            img.material = null;
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = 1f;
            img.color = c;
            if (StoneTexture.Value > 0f && img.transform.Find(StoneName) == null) AddStone(img.transform);
            if (main && PanelEdge.Value && img.transform.Find(EdgeName) == null)
            {
                // The edge is a separate rounded ring on top of the panel. (Drawing it behind would show
                // through the see-through panel and tint the whole thing.) First child, so the panel's
                // own contents still draw over it.
                var go = new GameObject(EdgeName, typeof(RectTransform), typeof(Image), typeof(LayoutElement));
                go.GetComponent<LayoutElement>().ignoreLayout = true;   // never pushed around by a layout group
                go.layer = img.gameObject.layer;
                var rt = (RectTransform)go.transform;
                rt.SetParent(img.transform, false);
                rt.SetAsFirstSibling();
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = Vector2.one;
                rt.offsetMin = Vector2.zero;
                rt.offsetMax = Vector2.zero;
                var edge = go.GetComponent<Image>();
                edge.sprite = RoundedSprite(CornerRadius.Value, PanelEdgeWidth.Value);
                edge.type = Image.Type.Sliced;
                edge.raycastTarget = false;
                Color a = Accent.Value;
                a.a = 0.85f;
                edge.color = a;
            }
        }

        // ---------- Manage saves: cloud storage bar ----------
        // ManageSavesMenu shows how full your cloud storage is with a bar: the private "storageBar" is the
        // filled part, squeezed sideways (localScale.x = share used, 0..1) inside its parent, the track.
        // The game's track is nearly invisible, so a small share is hard to read. We give the track a
        // visible rounded background with an accent edge and quarter marks, make it a bit taller, and
        // colour the filled part by how full it is (accent, shading into red as it gets nearly full).
        private static readonly AccessTools.FieldRef<ManageSavesMenu, RectTransform> StorageBarField =
            AccessTools.FieldRefAccess<ManageSavesMenu, RectTransform>("storageBar");
        private static RectTransform _styledBar;

        private static void ApplyStorageBar(FejdStartup fs)
        {
            if (!PanelsEnabled.Value || !StorageBarStyle.Value || fs.m_manageSavesMenu == null) return;
            RectTransform fill = StorageBarField(fs.m_manageSavesMenu);
            if (fill == null || fill.parent == null) return;
            var track = (RectTransform)fill.parent;

            if (_styledBar != fill)
            {
                _styledBar = fill;
                Image bg = track.GetComponent<Image>() ?? track.gameObject.AddComponent<Image>();
                bg.sprite = RoundedSprite(4f, 0f);
                bg.type = Image.Type.Sliced;
                bg.material = null;
                bg.color = new Color(1f, 1f, 1f, 0.12f);   // a faint light track, so the empty part shows
                bg.raycastTarget = false;
                if (track.rect.height < 16f) track.sizeDelta = new Vector2(track.sizeDelta.x, track.sizeDelta.y + (16f - track.rect.height));

                // Accent edge around the track, and marks at 25 / 50 / 75 %.
                var edge = new GameObject(EdgeName, typeof(RectTransform), typeof(Image), typeof(LayoutElement));
                edge.GetComponent<LayoutElement>().ignoreLayout = true;
                var ert = (RectTransform)edge.transform;
                ert.SetParent(track, false);
                ert.anchorMin = Vector2.zero; ert.anchorMax = Vector2.one;
                ert.offsetMin = new Vector2(-2f, -2f); ert.offsetMax = new Vector2(2f, 2f);
                Image ei = edge.GetComponent<Image>();
                ei.sprite = RoundedSprite(6f, 1.5f);
                ei.type = Image.Type.Sliced;
                ei.raycastTarget = false;
                Color a = Accent.Value; a.a = 0.7f;
                ei.color = a;
                for (int q = 1; q <= 3; q++)
                {
                    var tick = new GameObject("TheGodsForgotten_Mark", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
                    tick.GetComponent<LayoutElement>().ignoreLayout = true;
                    var trt = (RectTransform)tick.transform;
                    trt.SetParent(track, false);
                    trt.anchorMin = new Vector2(q * 0.25f, 0f); trt.anchorMax = new Vector2(q * 0.25f, 1f);
                    trt.sizeDelta = new Vector2(1.5f, 0f);
                    Image ti = tick.GetComponent<Image>();
                    ti.color = new Color(1f, 1f, 1f, 0.25f);
                    ti.raycastTarget = false;
                }

                Image fi = fill.GetComponent<Image>();
                if (fi != null)
                {
                    fi.sprite = RoundedSprite(4f, 0f);
                    fi.type = Image.Type.Sliced;
                    fi.material = null;
                }
            }

            // Colour by how full it is: accent up to StorageWarnAt, then shading into red when nearly full.
            Image f = fill.GetComponent<Image>();
            if (f != null)
            {
                float used = Mathf.Clamp01(fill.localScale.x);
                float warn = StorageWarnAt.Value;
                Color c = used <= warn ? Accent.Value
                    : Color.Lerp(Accent.Value, new Color(1f, 0.25f, 0.3f, 1f), Mathf.InverseLerp(warn, 1f, used));
                c.a = 1f;
                if (f.color != c) f.color = c;
            }
        }

        private const string EdgeName = "TheGodsForgotten_Edge";
        private const string StoneName = "TheGodsForgotten_Stone";
        private static Sprite _stone;

        // A faint stone grain over a panel, like the carved stone in the mod's art: a grey noise picture
        // tiled across the panel at low strength. Inset a few pixels so it stays inside the rounded corners.
        private static void AddStone(Transform panel)
        {
            var go = new GameObject(StoneName, typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            go.GetComponent<LayoutElement>().ignoreLayout = true;
            go.layer = panel.gameObject.layer;
            var rt = (RectTransform)go.transform;
            rt.SetParent(panel, false);
            rt.SetAsFirstSibling();
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(3f, 3f); rt.offsetMax = new Vector2(-3f, -3f);
            Image img = go.GetComponent<Image>();
            img.sprite = StoneSprite();
            img.type = Image.Type.Tiled;
            img.color = new Color(0.8f, 0.85f, 0.9f, StoneTexture.Value);
            img.raycastTarget = false;
        }

        // Made once: 128x128 tileable stone grain. Several layers of smooth noise (big soft blotches plus
        // fine grit), sharpened a little so it reads as rock rather than fog.
        private static Sprite StoneSprite()
        {
            if (_stone != null) return _stone;
            const int n = 128;
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float v = 0f, amp = 0.5f;
                    for (int o = 0; o < 4; o++)
                    {
                        int cells = 4 << o;                        // 4, 8, 16, 32 cells across: wraps cleanly
                        v += amp * TileNoise(x * cells / (float)n, y * cells / (float)n, cells, o * 31);
                        amp *= 0.5f;
                    }
                    v = Mathf.Clamp01((v - 0.25f) * 1.6f);
                    byte b = (byte)(v * 255f);
                    px[y * n + x] = new Color32(255, 255, 255, b);
                }
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.filterMode = FilterMode.Bilinear;
            tex.SetPixels32(px);
            tex.Apply(false, true);
            tex.name = "TheGodsForgotten_Stone";
            _stone = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
            _stone.name = "TheGodsForgotten_Stone";
            return _stone;
        }

        // Smooth value noise on a grid of `cells` that wraps around (so the picture tiles without seams).
        private static float TileNoise(float x, float y, int cells, int seed)
        {
            int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y);
            float fx = x - x0, fy = y - y0;
            fx = fx * fx * (3f - 2f * fx); fy = fy * fy * (3f - 2f * fy);
            float a = Hash(x0, y0, cells, seed), b = Hash(x0 + 1, y0, cells, seed);
            float c = Hash(x0, y0 + 1, cells, seed), d = Hash(x0 + 1, y0 + 1, cells, seed);
            return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
        }

        private static float Hash(int x, int y, int cells, int seed)
        {
            x = ((x % cells) + cells) % cells; y = ((y % cells) + cells) % cells;
            uint h = (uint)(x * 374761393 + y * 668265263 + seed * 2147483647);
            h = (h ^ (h >> 13)) * 1274126177u;
            return ((h ^ (h >> 16)) & 0xFFFF) / 65535f;
        }
        private static readonly Dictionary<string, Sprite> _rounded = new Dictionary<string, Sprite>();

        // Makes (once) a white rounded-rectangle picture: filled when ring is 0, otherwise just an edge
        // ring that many pixels wide. Edges are softened over one pixel so they look smooth. Tinted by
        // the Image's colour.
        private static Sprite RoundedSprite(float radius, float ring)
        {
            int r = Mathf.Clamp(Mathf.RoundToInt(radius), 1, 64);
            string key = r + "|" + ring.ToString("0.0");
            Sprite sp;
            if (_rounded.TryGetValue(key, out sp) && sp != null) return sp;
            int size = r * 2 + 4;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            var px = new Color32[size * size];
            float half = size / 2f;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    // Distance outside a rounded square (negative = inside), measured from the pixel centre.
                    float dx = Mathf.Max(Mathf.Abs(x + 0.5f - half) - (half - r), 0f);
                    float dy = Mathf.Max(Mathf.Abs(y + 0.5f - half) - (half - r), 0f);
                    float d = Mathf.Sqrt(dx * dx + dy * dy) - r;
                    float a = Mathf.Clamp01(0.5f - d);                       // inside the outer edge
                    if (ring > 0f) a *= Mathf.Clamp01(d + ring + 0.5f);      // and outside the inner edge
                    px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
                }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            tex.name = "TheGodsForgotten_Rounded";
            float b = r + 1;
            sp = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
                SpriteMeshType.FullRect, new Vector4(b, b, b, b));
            sp.name = "TheGodsForgotten_Rounded";
            _rounded[key] = sp;
            return sp;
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
        // (a tab's page: its picture name has "interior" in it), 3 = a board-shaped highlight the game
        // shows over a panel when it has focus (name ends in "_mask"): that becomes just an accent edge. Our recoloured copies keep the
        // original picture's name, so this works after the gold pass too.
        private static int BoardKind(Image img, string[] names)
        {
            if (img.sprite == null) return 0;
            if (img.GetComponent<Mask>() != null || img.GetComponent<RectMask2D>() != null) return 0;
            string n = img.sprite.name.ToLowerInvariant();
            foreach (string part in names)
                if (n.Contains(part)) return n.Contains("_mask") ? 3 : n.Contains("interior") ? 2 : 1;
            return 0;
        }

        // Once per launch: every picture name in the Settings window, so if the wrong thing turns into
        // a panel (or a board keeps its wood) the log says what it is called.
        private static readonly HashSet<string> _boardsLogged = new HashSet<string>();

        private static void LogBoards(string where, Image[] images)
        {
            if (!LogLeftovers.Value || !_boardsLogged.Add(where)) return;
            string[] names = BoardNames();
            var seen = new HashSet<string>();
            var sb = new StringBuilder("PanelStyle pictures in the " + where + ":");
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
