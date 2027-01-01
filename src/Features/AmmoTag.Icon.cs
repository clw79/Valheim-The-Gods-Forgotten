using System;
using System.Collections.Generic;
using UnityEngine;

namespace TheGodsForgotten
{
    // Makes every arrow and bolt lie flat along the lower edge of the slot, nearly as wide as the slot. An item icon is a square
    // with the arrow somewhere in it, maybe at an angle and with empty space around it. So we look at the icon once,
    // find where the arrow is, how long and thick it is and which way it points, and turn and size it to fit.
    internal static partial class AmmoTag
    {
        // Where the item is in its icon. All in shares of the icon's width, measured from its lower left corner.
        internal struct Shape
        {
            internal Vector2 Middle;
            internal float Length, Thickness, Angle;   // the angle in degrees, 0 = lying flat
        }

        // If an icon can't be read: a flat arrow over the whole width.
        private static readonly Shape Flat = new Shape { Middle = new Vector2(0.5f, 0.5f), Length = 1f, Thickness = 0.2f };

        private static readonly Dictionary<Sprite, Shape> Shapes = new Dictionary<Sprite, Shape>();

        private static Shape ShapeOf(Sprite icon)
        {
            Shape s;
            if (Shapes.TryGetValue(icon, out s)) return s;
            s = Flat;
            try
            {
                // Copy just this icon out of the game's big sheet of icons, small: 64 pixels is plenty to measure.
                Rect part = icon.textureRect;
                float size = 64f / Mathf.Max(part.width, part.height);
                int w = Mathf.Max(1, Mathf.RoundToInt(part.width * size)), h = Mathf.Max(1, Mathf.RoundToInt(part.height * size));
                Texture2D copy = MenuColors.ReadRegion(icon.texture, part, w, h);
                Color32[] pixels = copy.GetPixels32();
                UnityEngine.Object.Destroy(copy);
                Shape found;
                if (Measure(pixels, w, h, out found))
                {
                    // From pixels of the copy to shares of the whole icon.
                    float unit = 1f / (size * icon.rect.width);
                    found.Middle = found.Middle * unit + icon.textureRectOffset / icon.rect.width;
                    found.Length *= unit;
                    found.Thickness *= unit;
                    s = found;
                }
            }
            catch (Exception ex) { Plugin.Log.LogWarning("AmmoTag: could not measure the icon " + icon.name + ": " + ex.Message); }
            Shapes[icon] = s;
            return s;
        }

        // Finds the item among the see-through pixels, in pixels.
        internal static bool Measure(Color32[] pixels, int w, int h, out Shape s)
        {
            s = Flat;
            float n = 0f, sx = 0f, sy = 0f, xx = 0f, yy = 0f, xy = 0f;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    if (pixels[y * w + x].a < 90) continue;
                    n++; sx += x; sy += y;
                }
            if (n < 8f) return false;
            float mx = sx / n, my = sy / n;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    if (pixels[y * w + x].a < 90) continue;
                    float dx = x - mx, dy = y - my;
                    xx += dx * dx; yy += dy * dy; xy += dx * dy;
                }
            // The direction in which the pixels are spread out most is the direction of the arrow.
            float angle = 0.5f * Mathf.Atan2(2f * xy, xx - yy);
            if (Mathf.Abs(angle) < 3f * Mathf.Deg2Rad) angle = 0f;   // already flat: leave it exactly as drawn
            float cos = Mathf.Cos(angle), sin = Mathf.Sin(angle);
            float a0 = float.MaxValue, a1 = float.MinValue, b0 = float.MaxValue, b1 = float.MinValue;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    if (pixels[y * w + x].a < 90) continue;
                    float dx = x - mx, dy = y - my;
                    float along = dx * cos + dy * sin, across = dy * cos - dx * sin;
                    a0 = Mathf.Min(a0, along); a1 = Mathf.Max(a1, along);
                    b0 = Mathf.Min(b0, across); b1 = Mathf.Max(b1, across);
                }
            float ma = (a0 + a1) * 0.5f, mb = (b0 + b1) * 0.5f;
            s.Middle = new Vector2(mx + ma * cos - mb * sin + 0.5f, my + ma * sin + mb * cos + 0.5f);
            s.Length = a1 - a0 + 1f;
            s.Thickness = b1 - b0 + 1f;
            s.Angle = angle * Mathf.Rad2Deg;
            return true;
        }

        // Places the icon so that the arrow in it lies flat with its middle on the given spot. It becomes as long as it can
        // without getting longer or thicker than allowed.
        private static void LayFlat(RectTransform rt, Sprite icon, float length, float thickness, float middle)
        {
            Shape s = ShapeOf(icon);
            float width = Mathf.Min(length / s.Length, thickness / s.Thickness);
            float shape = icon.rect.height / icon.rect.width;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
            rt.sizeDelta = new Vector2(width, width * shape);
            rt.pivot = new Vector2(s.Middle.x, s.Middle.y / shape);   // turn around the arrow's own middle
            rt.anchoredPosition = new Vector2(0f, middle);
            rt.localRotation = Quaternion.Euler(0f, 0f, -s.Angle);
        }
    }
}
