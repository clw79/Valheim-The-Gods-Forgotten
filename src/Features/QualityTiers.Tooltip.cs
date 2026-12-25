using System.Text;
using HarmonyLib;

namespace TheGodsForgotten
{
    // Quality tiers, part 3: showing the tier.
    //  - InventoryGrid.CreateItemTooltip sets the tooltip's title to the item's name. We put the coloured tier
    //    name in front, so a hovered item reads "Blessed Bronze Axe".
    //  - ItemDrop.ItemData.GetTooltip (the static one that builds every item tooltip's text) gets one extra line
    //    lines under the description: the tier name, then each change on its own line ("+5% damage").
    //    The numbers further down (damage, armour, durability, weight) already include the tier.
    internal static partial class QualityTiers
    {
        [HarmonyPatch]
        private static class TooltipPatches
        {
            [HarmonyPatch(typeof(InventoryGrid), "CreateItemTooltip")]
            [HarmonyPrefix]
            private static bool Title(ItemDrop.ItemData item, UITooltip tooltip, UnityEngine.RectTransform ___m_tooltipAnchor)
            {
                Tier t = Shown(item);
                if (t == null) return true;
                tooltip.Set(ColouredName(t) + " " + item.m_shared.m_name, item.GetTooltip(), ___m_tooltipAnchor);
                return false;
            }

            [HarmonyPatch(typeof(ItemDrop.ItemData), nameof(ItemDrop.ItemData.GetTooltip),
                new[] { typeof(ItemDrop.ItemData), typeof(int), typeof(bool), typeof(float), typeof(int), typeof(bool) })]
            [HarmonyPostfix]
            private static void Lines(ItemDrop.ItemData item, bool appending, ref string __result)
            {
                Tier t = Shown(item);
                if (t == null || __result == null) return;
                // The game prints stamina straight from the item's data, not through the function we patch,
                // so put the tier's stamina into those two lines ourselves.
                __result = ScaleNumber(__result, "$item_staminause: <color=orange>", item.m_shared.m_attack.m_attackStamina, t.StaminaMul);
                __result = ScaleNumber(__result, "$item_staminahold: <color=orange>", item.m_shared.m_attack.m_drawStaminaDrain, t.StaminaMul);
                if (item == _preview) return;   // the Upgrade tab: the name above it already says the tier
                string line = "\n" + ColouredName(t) + Effects(item, t);
                string desc = item.m_shared.m_description ?? "";
                if (!appending && desc.Length > 0 && __result.StartsWith(desc))
                    __result = __result.Insert(desc.Length, line);
                else
                    __result = line.Substring(1) + "\n" + __result;
            }
        }

        // The item's tier, if it should be shown (Common only when ShowCommon is on).
        private static Tier Shown(ItemDrop.ItemData item)
        {
            if (!Enabled.Value) return null;
            Tier t = TierOf(item);
            if (t == null) return null;
            if (t.Id == "Common" && !ShowCommon.Value) return null;
            return t;
        }

        // One line per stat that matters on this kind of item, under the tier name:
        //   +5% damage
        //   +10% durability
        private static string Effects(ItemDrop.ItemData item, Tier t)
        {
            var sb = new StringBuilder();
            switch (item.m_shared.m_itemType)
            {
                case ItemDrop.ItemData.ItemType.Shield:
                    Add(sb, t.Power.Value, "block armour");
                    Add(sb, t.Power.Value, "parry bonus");
                    break;
                case ItemDrop.ItemData.ItemType.Helmet:
                case ItemDrop.ItemData.ItemType.Chest:
                case ItemDrop.ItemData.ItemType.Legs:
                case ItemDrop.ItemData.ItemType.Shoulder:
                    Add(sb, t.Power.Value, "armour");
                    break;
                default:
                    Add(sb, t.Power.Value, "damage");
                    Add(sb, t.Stamina.Value, "stamina use");
                    break;
            }
            Add(sb, t.Durability.Value, "durability");
            Add(sb, t.Weight.Value, "weight");
            return sb.ToString();
        }

        // Replaces "label<number>" (as the game wrote it) with the number times mul.
        private static string ScaleNumber(string text, string label, float value, float mul)
        {
            if (value <= 0f || mul == 1f) return text;
            string before = label + value.ToString() + "<";
            if (text.IndexOf(before, System.StringComparison.Ordinal) < 0) return text;
            return text.Replace(before, label + (value * mul).ToString("0.#") + "<");
        }

        private static void Add(StringBuilder sb, float pct, string what)
        {
            if (pct == 0f) return;
            sb.Append("\n  <color=orange>").Append(pct > 0f ? "+" : "").Append(pct.ToString("0.#")).Append("%</color> ").Append(what);
        }
    }
}
