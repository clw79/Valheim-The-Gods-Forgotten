using UnityEngine;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    internal static partial class MenuColors
    {
        // For other features: gives a tab on the side of an inventory window the same plate as the armour and weight
        // tabs. False when that look is switched off, so the caller can use one of the game's own pictures.
        internal static bool StyleSideTab(Image img)
        {
            if (Enabled == null || !Enabled.Value || !InventoryEnabled.Value || !PanelsEnabled.Value) return false;
            MakePanel(img, !IsOrnate);
            return true;
        }
    }
}
