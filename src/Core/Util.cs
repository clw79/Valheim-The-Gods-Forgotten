using System.IO;
using System.Reflection;
using UnityEngine;

namespace TheGodsForgotten
{
    // Small helpers most features end up needing (from Realms Reforged's UiKit and icon loaders).
    internal static class Util
    {
        // True while the player is typing (chat, console, a sign or portal name), so hotkeys shouldn't fire.
        internal static bool Typing()
        {
            if (Chat.instance != null && Chat.instance.HasFocus()) return true;
            if (global::Console.instance != null && global::Console.IsVisible()) return true;
            return TextInput.IsVisible();
        }

        // True when a hotkey should be allowed: in the world, not typing, no menu open.
        internal static bool CanUseHotkeys()
        {
            if (Player.m_localPlayer == null || Typing()) return false;
            if (InventoryGui.IsVisible() || Minimap.IsOpen() || Menu.IsVisible() || PortalHubMenu.BlocksInput) return false;
            return true;
        }

        // Bytes of a file embedded from src/Assets (resource name "TheGodsForgotten.Assets.<file name>").
        internal static byte[] ReadAsset(string fileName)
        {
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("TheGodsForgotten.Assets." + fileName))
            {
                if (s == null) return null;
                var ms = new MemoryStream();
                s.CopyTo(ms);
                return ms.ToArray();
            }
        }

        // A PNG or JPG from src/Assets as a texture, or null if it isn't there.
        internal static Texture2D LoadTexture(string fileName)
        {
            byte[] data = ReadAsset(fileName);
            if (data == null) return null;
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!ImageConversion.LoadImage(tex, data)) return null;
            tex.name = fileName;
            return tex;
        }

        // A sprite made from a PNG in src/Assets (for icons and UI pictures).
        internal static Sprite LoadSprite(string fileName)
        {
            Texture2D tex = LoadTexture(fileName);
            if (tex == null) return null;
            return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));
        }
    }
}
