using System.Text;
using HarmonyLib;

namespace TheGodsForgotten
{
    // Quality tiers, part 3: showing the tier.
    //  - InventoryGrid.CreateItemTooltip sets the tooltip's title to the item's name. We put the coloured tier
    //    name in front, so a hovered item reads "Blessed Bronze Axe".
    //  - ItemDrop.ItemData.GetTooltip (the static one that builds every item tooltip's text) gets one extra line
    //    under the description, listing what the tier changes, like "Blessed: +5% damage, +10% durability".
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

        // ": +5% damage, +10% durability, -5% stamina" for the stats that matter on this kind of item.
        private static string Effects(ItemDrop.ItemData item, Tier t)
        {
            var sb = new StringBuilder();
            switch (item.m_shared.m_itemType)
            {
                case ItemDrop.ItemData.ItemType.Shield:
                    Add(sb, t.Power.Value, "$item_blockarmor");
                    Add(sb, t.Power.Value, "$item_parrybonus");
                    break;
                case ItemDrop.ItemData.ItemType.Helmet:
                case ItemDrop.ItemData.ItemType.Chest:
                case ItemDrop.ItemData.ItemType.Legs:
                case ItemDrop.ItemData.ItemType.Shoulder:
                    Add(sb, t.Power.Value, "$item_armor");
                    break;
                default:
                    Add(sb, t.Power.Value, "damage");
                    Add(sb, t.Stamina.Value, "$item_staminause");
                    break;
            }
            Add(sb, t.Durability.Value, "$item_durability");
            Add(sb, t.Weight.Value, "$item_weight");
            return sb.Length == 0 ? "" : ":" + sb.ToString();
        }

        private static void Add(StringBuilder sb, float pct, string what)
        {
            if (pct == 0f) return;
            if (sb.Length > 0) sb.Append(",");
            sb.Append(" <color=orange>").Append(pct > 0f ? "+" : "").Append(pct.ToString("0.#")).Append("%</color> ").Append(what);
        }
    }
}
