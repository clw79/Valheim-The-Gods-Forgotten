using UnityEngine;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // A small square button in the mod's look, for controls too small for the pointed steel plates
    // (used by CraftSeveral's - and + buttons).
    internal static partial class MenuColors
    {
        internal static void StyleSmallButton(Button button)
        {
            Image img = button.targetGraphic as Image;
            if (img == null) return;
            Color a = Accent.Value;
            ColorBlock cb = button.colors;
            StyleSmallBox(img);
            // The button multiplies its picture by these. Above 1 in total, so pointing at it lights it up in blue.
            cb.colorMultiplier = 2f;
            cb.normalColor = new Color(0.5f, 0.5f, 0.5f, 0.5f);
            Color hover = Color.Lerp(Color.white, a, 0.7f); hover.a = 0.5f;
            cb.highlightedColor = hover;
            cb.pressedColor = new Color(a.r * 0.5f, a.g * 0.5f, a.b * 0.5f, 0.5f);
            cb.selectedColor = cb.normalColor;
            cb.disabledColor = new Color(0.25f, 0.25f, 0.25f, 0.4f);
            cb.fadeDuration = 0.06f;
            button.colors = cb;
            button.transition = Selectable.Transition.ColorTint;
        }

        // The stone slot picture, or a plain dark box when the Ornate look is off.
        internal static void StyleSmallBox(Image img)
        {
            Sprite slot = IsOrnate ? Ornate("Slot") : null;
            img.sprite = slot != null ? slot : RoundedSprite(4f, 0f);
            img.type = Image.Type.Sliced;
            img.color = slot != null ? Color.white : new Color(0.16f, 0.19f, 0.23f, 0.95f);
        }
    }
}
