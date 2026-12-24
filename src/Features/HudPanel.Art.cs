using System.Collections.Generic;
using UnityEngine;

namespace TheGodsForgotten
{
    // The panel's pictures: src/Assets/Hud_*.png, from ChatGPT's V09 HUD art.
    internal static partial class HudPanel
    {
        // Without all of these there is no panel, and the game's own HUD stays.
        private static readonly string[] Needed =
        {
            "diamond_frame", "boss_none", "bar_frame", "bar_empty", "fill_red", "fill_yellow", "fill_purple",
            "blue_frame", "blue_empty", "fill_blue",
        };

        private static readonly Dictionary<string, Sprite> _sprites = new Dictionary<string, Sprite>();

        internal static Sprite Art(string name)
        {
            Sprite s;
            if (_sprites.TryGetValue(name, out s) && s != null) return s;
            s = Load("Hud_" + name + ".png");
            if (s == null)
            {
                Plugin.Log.LogWarning("HudPanel: picture missing: " + name);
                return null;
            }
            _sprites[name] = s;
            return s;
        }

        // Like Util.LoadSprite, but with smaller copies of the picture (mipmaps) made along with it. The small
        // diamonds are drawn at a twelfth of the picture's size and would look jagged without them.
        private static Sprite Load(string file)
        {
            byte[] data = Util.ReadAsset(file);
            if (data == null) return null;
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true);
            if (!ImageConversion.LoadImage(tex, data)) return null;
            tex.name = file;
            tex.wrapMode = TextureWrapMode.Clamp;   // no bleeding from the opposite edge
            tex.filterMode = FilterMode.Trilinear;
            return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));
        }

        internal static bool ArtReady()
        {
            bool ok = true;
            foreach (string n in Needed)
                if (Art(n) == null) ok = false;
            return ok;
        }

        // Part of the power's internal name (GP_Eikthyr, GP_TheElder...) and the picture that goes with it.
        // The eighth portrait in the art has no boss yet, so it isn't used.
        private static readonly string[] Bosses =
        {
            "eikthyr", "elder", "bonemass", "moder", "yagluth", "queen", "fader",
        };

        // The boss picture for a power, or null when there is no picture for it (a power from another mod).
        internal static Sprite BossPicture(StatusEffect power)
        {
            string name = power.name.ToLowerInvariant();
            foreach (string b in Bosses)
                if (name.Contains(b)) return Art("boss_" + b);
            if (name.Contains("ashlands")) return Art("boss_fader");   // the game's code calls Fader's power this
            return null;
        }
    }
}
