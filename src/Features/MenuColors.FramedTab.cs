using UnityEngine;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    internal static partial class MenuColors
    {
        // For the tabs beside the inventory windows (SideTab): the framed plate the armour and weight tabs have.
        // Returns the picture that should light up when you point at the tab, or null when that look is switched off.
        internal static Image FrameSideTab(Image img)
        {
            if (Enabled == null || !Enabled.Value || !InventoryEnabled.Value || !PanelsEnabled.Value) return null;
            MakePanel(img, true);
            if (!IsOrnate) return img;
            Transform stone = img.transform.Find(StoneName);   // the board itself is see-through in this look
            return stone != null ? stone.GetComponent<Image>() : img;
        }
    }
}
