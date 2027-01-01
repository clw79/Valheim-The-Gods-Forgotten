using System;
using UnityEngine;

namespace TheGodsForgotten
{
    // Makes item icons at runtime: a copy of one sprite with a smaller one drawn over its bottom-right corner.
    internal static class IconMaker
    {
        internal static Sprite Overlay(Sprite baseSprite, Sprite overlay)
        {
            try
            {
                Texture2D a = Read(baseSprite), b = Read(overlay);
                if (a == null || b == null) return null;
                int w = a.width, h = a.height;
                Color[] px = a.GetPixels();
                int size = Mathf.RoundToInt(Mathf.Min(w, h) * 0.62f);
                int ox = w - size, oy = 0;
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        Color c = b.GetPixelBilinear((x + 0.5f) / size, (y + 0.5f) / size);
                        if (c.a <= 0.01f) continue;
                        int i = (oy + y) * w + ox + x;
                        Color d = px[i];
                        px[i] = new Color(Mathf.Lerp(d.r, c.r, c.a), Mathf.Lerp(d.g, c.g, c.a), Mathf.Lerp(d.b, c.b, c.a), Mathf.Max(d.a, c.a));
                    }
                var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
                tex.SetPixels(px);
                tex.Apply();
                UnityEngine.Object.Destroy(a);
                UnityEngine.Object.Destroy(b);
                return Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("IconMaker: " + ex.Message);
                return null;
            }
        }

        // Game textures aren't readable, so copy through a RenderTexture.
        private static Texture2D Read(Sprite s)
        {
            if (s == null || s.texture == null) return null;
            Texture2D src = s.texture;
            Rect r = s.textureRect;
            RenderTexture rt = RenderTexture.GetTemporary(src.width, src.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            RenderTexture prev = RenderTexture.active;
            Graphics.Blit(src, rt);
            RenderTexture.active = rt;
            var tex = new Texture2D((int)r.width, (int)r.height, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(r.x, r.y, r.width, r.height), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            return tex;
        }
    }
}
