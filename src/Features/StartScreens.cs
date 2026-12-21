using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: The Gods Forgotten pictures on the start screens and the loading screens.
    //
    // Two config sections, one feature:
    //  [StartScreens]   the picture behind the main menu, world list and credits. A different one each
    //                   time the main menu opens (rotating, random or always the same one).
    //  [LoadingScreens] the picture on the black loading screen you get when entering a world,
    //                   respawning or teleporting. A different one each time a loading screen starts,
    //                   and a slideshow (one picture after another) while it stays up.
    //
    // Where the pictures come from:
    //  - Built in: every JPG in src/Assets/StartScreens and src/Assets/LoadingScreens is packed into
    //    the DLL. Add, remove or swap JPGs there and rebuild; no code changes, any number of pictures.
    //  - Override folders: a "StartScreens" or "LoadingScreens" folder next to the installed DLL
    //    (BepInEx/plugins/TheGodsForgotten/...). If it holds JPG or PNG files, those are used instead
    //    of the built-in ones, so new pictures can be tried in game without rebuilding.
    // Pictures are used in file-name order (rotation goes 1, 2, 3... by name).
    //
    // This file: settings, finding pictures, choosing the next one. The full-screen picture object is
    // in StartScreens.Background.cs, the main menu part in StartScreens.Menu.cs and the in-game loading
    // screen in StartScreens.Loading.cs. The game's first screen (VALHEIM logo)
    // and the black "Loading..." screen after picking a world are in StartScreens.Boot.cs.
    [Feature(100)]
    internal static partial class StartScreens
    {
        private const string Section = "StartScreens";
        private const string LoadSection = "LoadingScreens";

        internal enum PickMode { Rotate, Random, Fixed }
        internal enum FitMode { Auto, FitWithBlur, Fill, Stretch }
        internal enum Align { Center, Left, Right }

        // [StartScreens]
        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<PickMode> Mode;
        internal static ConfigEntry<int> FixedPicture;
        internal static ConfigEntry<bool> OnMainMenu;
        internal static ConfigEntry<bool> OnWorldSelect;
        internal static ConfigEntry<bool> OnCharacterSelect;
        internal static ConfigEntry<bool> HideGameLogo;
        internal static ConfigEntry<FitMode> Fit;
        internal static ConfigEntry<Align> Alignment;
        internal static ConfigEntry<float> ImageSize;
        internal static ConfigEntry<float> BackdropBrightness;
        internal static ConfigEntry<float> FadeSeconds;
        internal static ConfigEntry<int> LastStartPicture;

        // [LoadingScreens]
        internal static ConfigEntry<bool> LoadEnabled;
        internal static ConfigEntry<PickMode> LoadMode;
        internal static ConfigEntry<int> LoadFixedPicture;
        internal static ConfigEntry<int> LastLoadingPicture;
        internal static ConfigEntry<bool> Slideshow;
        internal static ConfigEntry<float> SlideSeconds;
        internal static ConfigEntry<float> SlideFadeSeconds;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Show The Gods Forgotten pictures behind the start screens (main menu, world list, credits). Changes apply live.");
            Mode = config.Bind(Section, "Mode", PickMode.Rotate,
                "Which picture to show each time the main menu opens. Rotate: the next one in order. " +
                "Random: any other one. Fixed: always the one set in FixedPicture.");
            FixedPicture = config.Bind(Section, "FixedPicture", 1,
                new ConfigDescription("The picture number used when Mode is Fixed (1 = first by file name).",
                    new AcceptableValueRange<int>(1, 99)));
            OnMainMenu = config.Bind(Section, "MainMenu", true,
                "Show the picture behind the main menu (Start Game, Settings, Credits, Exit) and the credits.");
            OnWorldSelect = config.Bind(Section, "WorldSelect", true,
                "Show the picture behind the world and server list.");
            OnCharacterSelect = config.Bind(Section, "CharacterSelect", false,
                "Show the picture behind the character screen. Off by default because it covers your 3D character.");
            HideGameLogo = config.Bind(Section, "HideValheimLogo", true,
                "Hide the Valheim logo on the main menu while a picture is shown (the pictures have their own title).");
            Fit = config.Bind(Section, "Fit", FitMode.Auto,
                "How a picture fills the screen (start and loading screens). Auto: Fill for a wide picture, " +
                "FitWithBlur for a square or tall one. FitWithBlur: the whole picture, sized by ImageSize, with a " +
                "blurred copy filling the rest. Fill: covers the screen, cutting off what doesn't fit. " +
                "Stretch: covers the screen, squashed to fit.");
            Alignment = config.Bind(Section, "Alignment", Align.Center,
                "Where the picture sits across the screen in FitWithBlur mode.");
            ImageSize = config.Bind(Section, "ImageSize", 0.92f,
                new ConfigDescription("Height of the picture in FitWithBlur mode, as a share of the screen height.",
                    new AcceptableValueRange<float>(0.3f, 1f)));
            BackdropBrightness = config.Bind(Section, "BackdropBrightness", 0.55f,
                new ConfigDescription("How bright the blurred copy behind the picture is in FitWithBlur mode (0 = black, 1 = full).",
                    new AcceptableValueRange<float>(0f, 1f)));
            FadeSeconds = config.Bind(Section, "FadeSeconds", 0.3f,
                new ConfigDescription("How long the start screen picture takes to fade in or out when you change screens.",
                    new AcceptableValueRange<float>(0f, 2f)));
            LastStartPicture = config.Bind(Section, "LastShown", -1,
                "Kept by the mod: the number (from 0) of the start picture shown last, so Rotate can show the next one. No need to change it.");

            LoadEnabled = config.Bind(LoadSection, "Enabled", true,
                "Show The Gods Forgotten pictures on the loading screen (entering a world, respawning, teleporting) " +
                "instead of Valheim's loading art. The tips and progress stay on top.");
            LoadMode = config.Bind(LoadSection, "Mode", PickMode.Rotate,
                "Which picture to show each time a loading screen starts. Rotate: the next one in order. " +
                "Random: any other one. Fixed: always the one set in FixedPicture.");
            LoadFixedPicture = config.Bind(LoadSection, "FixedPicture", 1,
                new ConfigDescription("The picture number used when Mode is Fixed (1 = first by file name).",
                    new AcceptableValueRange<int>(1, 99)));
            LastLoadingPicture = config.Bind(LoadSection, "LastShown", -1,
                "Kept by the mod: the number (from 0) of the loading picture shown last, so Rotate can show the next one. No need to change it.");

            Slideshow = config.Bind(LoadSection, "Slideshow", true,
                "While a loading screen stays up, fade to the next picture every SlideSeconds (in the order set by Mode). " +
                "Off: one picture per loading screen. Not used when Mode is Fixed.");
            SlideSeconds = config.Bind(LoadSection, "SlideSeconds", 8f,
                new ConfigDescription("How long each loading picture stays up in the slideshow, in seconds. Long enough to read the tip on it.",
                    new AcceptableValueRange<float>(2f, 60f)));
            SlideFadeSeconds = config.Bind(LoadSection, "SlideFadeSeconds", 1f,
                new ConfigDescription("How long the next slideshow picture takes to fade in, in seconds (0 = switch at once).",
                    new AcceptableValueRange<float>(0f, 5f)));

            InitBoot(config);
            Plugin.Harmony.PatchAll(typeof(MenuPatches));
            Plugin.Harmony.PatchAll(typeof(LoadingPatches));
        }

        // ---------- finding pictures ----------

        // One picture: either a file in an override folder or a JPG packed into the DLL.
        internal class Picture
        {
            public string Name;      // file name, used for sorting and in log messages
            public string FilePath;  // set for a file from an override folder
            public string Asset;     // set for a built-in picture: "<folder>.<file name>" for Util.ReadAsset
        }

        // All pictures for "StartScreens" or "LoadingScreens", in file-name order. The override folder
        // next to the DLL wins when it has any pictures; otherwise the built-in ones are used.
        internal static List<Picture> FindPictures(string folder)
        {
            var list = new List<Picture>();
            try
            {
                string dir = Path.Combine(Path.GetDirectoryName(typeof(Plugin).Assembly.Location) ?? "", folder);
                if (Directory.Exists(dir))
                    foreach (string f in Directory.GetFiles(dir))
                    {
                        string ext = Path.GetExtension(f).ToLowerInvariant();
                        if (ext == ".jpg" || ext == ".jpeg" || ext == ".png")
                            list.Add(new Picture { Name = Path.GetFileName(f), FilePath = f });
                    }
            }
            catch (Exception ex) { Plugin.Log.LogWarning("StartScreens: couldn't look in the " + folder + " folder: " + ex.Message); }

            if (list.Count == 0)
            {
                string prefix = "TheGodsForgotten.Assets." + folder + ".";
                foreach (string r in typeof(Plugin).Assembly.GetManifestResourceNames())
                    if (r.StartsWith(prefix, StringComparison.Ordinal))
                    {
                        string name = r.Substring(prefix.Length);
                        list.Add(new Picture { Name = name, Asset = folder + "." + name });
                    }
            }

            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            return list;
        }

        // Chooses which of `count` pictures to show next and remembers it in the config file.
        // Returns -1 when there are no pictures.
        internal static int PickNext(int count, PickMode mode, int fixedNumber, ConfigEntry<int> last)
        {
            if (count <= 0) return -1;
            int i;
            switch (mode)
            {
                case PickMode.Fixed:
                    i = Mathf.Clamp(fixedNumber, 1, count) - 1;
                    break;
                case PickMode.Random:
                    i = UnityEngine.Random.Range(0, count);
                    if (count > 1 && i == last.Value) i = (i + 1) % count;   // never the same one twice in a row
                    break;
                default:
                    i = (Mathf.Max(-1, last.Value) + 1) % count;
                    break;
            }
            if (last.Value != i) last.Value = i;   // saved to the config file straight away
            return i;
        }

        // Reads a picture into a texture the game can draw. Kept readable so a blurred copy can be made.
        internal static Texture2D LoadTexture(Picture p)
        {
            byte[] data = null;
            try { data = p.FilePath != null ? File.ReadAllBytes(p.FilePath) : Util.ReadAsset(p.Asset); }
            catch (Exception ex) { Plugin.Log.LogWarning("StartScreens: couldn't read " + p.Name + ": " + ex.Message); }
            if (data == null) return null;

            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true);
            if (!ImageConversion.LoadImage(tex, data, false))
            {
                Plugin.Log.LogWarning("StartScreens: couldn't decode " + p.Name + " (is it a JPG or PNG?).");
                UnityEngine.Object.Destroy(tex);
                return null;
            }
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 4;
            tex.name = "TheGodsForgotten_" + p.Name;
            return tex;
        }
    }
}
