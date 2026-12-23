using BepInEx.Configuration;
using HarmonyLib;

namespace TheGodsForgotten
{
    // Feature: hide the grey "made with cheats" line on item tooltips.
    //
    // How the game does it: an item made while devcommands/no-cost crafting was on (or from cheated materials, or
    // at a station placed with cheats) gets ItemData.m_cheated = true. ItemDrop.ItemData.GetTooltip then adds a grey
    // italic line, $achievements_cheated_item_inventory, under the description. The flag itself is used for Steam
    // achievements; we leave it alone and only take the line out of the tooltip text.
    [Feature(360)]
    internal static class CheatedNote
    {
        private const string Section = "CheatedNote";
        internal static ConfigEntry<bool> Enabled;

        // The exact line the game writes, built once the game's text is loaded.
        private static string _line;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Hide the grey \"this item was made with cheats\" line on item tooltips (handy while testing with " +
                "devcommands). The game still remembers the item was cheated for achievements.");
            if (!Enabled.Value) return;
            Plugin.Harmony.PatchAll(typeof(Patches));
        }

        [HarmonyPatch]
        private static class Patches
        {
            [HarmonyPatch(typeof(ItemDrop.ItemData), nameof(ItemDrop.ItemData.GetTooltip),
                new[] { typeof(ItemDrop.ItemData), typeof(int), typeof(bool), typeof(float), typeof(int), typeof(bool) })]
            [HarmonyPostfix]
            private static void Hide(ItemDrop.ItemData item, ref string __result)
            {
                if (!Enabled.Value || item == null || !item.m_cheated || __result == null) return;
                if (_line == null && Localization.instance != null)
                    _line = "\n<color=#808080><i>" + Localization.instance.Localize("$achievements_cheated_item_inventory") + "</i></color>";
                if (_line != null) __result = __result.Replace(_line, "");
            }
        }
    }
}
