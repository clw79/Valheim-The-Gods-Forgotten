using HarmonyLib;

namespace TheGodsForgotten
{
    // Quality tiers, part 2: what a tier changes.
    //
    // The game never stores an item's damage or armour; it works them out each time from the item's type and
    // upgrade level, in a handful of ItemDrop.ItemData functions. We let the game do its sum, then multiply the
    // answer by the item's tier (a "postfix" runs right after the game's function and can change its result).
    // Because the inventory tooltip calls the same functions, the numbers you see there already include the tier.
    //
    //  - GetDamage(quality, worldLevel): every damage type, including chop (trees) and pickaxe (rocks, ore).
    //  - GetArmor(quality, worldLevel): armour.
    //  - GetBaseBlockPower(quality): block power (also what a parry starts from).
    //  - GetMaxDurability(quality): max durability.
    //  - GetWeight(stack) and GetNonStackedWeight(): weight.
    //  - GetDrawStaminaDrain(): stamina while drawing a bow.
    //  - Attack.GetAttackStamina (private): stamina per swing, shot or thrust.
    //  - Humanoid.BlockAttack: a parry (a block just as the hit lands) multiplies block power by the shield's
    //    m_timedBlockBonus. That number is shared by every shield of that kind, so we change it only for the
    //    moment this block is worked out and put it back straight after.
    internal static partial class QualityTiers
    {
        // The tier whose changes count right now: none while the feature is switched off, also when that happens
        // in the middle of a game. TierOf itself ignores the switch, so upgrading an item still keeps its tier.
        private static Tier ActiveTier(ItemDrop.ItemData item)
        {
            return Enabled.Value ? TierOf(item) : null;
        }

        [HarmonyPatch]
        private static class StatPatches
        {
            private static readonly AccessTools.FieldRef<Attack, ItemDrop.ItemData> AttackWeapon =
                AccessTools.FieldRefAccess<Attack, ItemDrop.ItemData>("m_weapon");
            // Humanoid.GetCurrentBlocker is private: the shield (or weapon) you are blocking with.
            private static readonly System.Reflection.MethodInfo CurrentBlocker =
                AccessTools.Method(typeof(Humanoid), "GetCurrentBlocker");

            [HarmonyPatch(typeof(ItemDrop.ItemData), nameof(ItemDrop.ItemData.GetDamage), new[] { typeof(int), typeof(float) })]
            [HarmonyPostfix]
            private static void Damage(ItemDrop.ItemData __instance, ref HitData.DamageTypes __result)
            {
                Tier t = ActiveTier(__instance);
                if (t != null) __result.Modify(t.PowerMul);
            }

            [HarmonyPatch(typeof(ItemDrop.ItemData), nameof(ItemDrop.ItemData.GetArmor), new[] { typeof(int), typeof(float) })]
            [HarmonyPostfix]
            private static void Armor(ItemDrop.ItemData __instance, ref float __result)
            {
                Tier t = ActiveTier(__instance);
                if (t != null) __result *= t.PowerMul;
            }

            [HarmonyPatch(typeof(ItemDrop.ItemData), nameof(ItemDrop.ItemData.GetBaseBlockPower), new[] { typeof(int) })]
            [HarmonyPostfix]
            private static void Block(ItemDrop.ItemData __instance, ref float __result)
            {
                Tier t = ActiveTier(__instance);
                if (t != null) __result *= t.PowerMul;
            }

            [HarmonyPatch(typeof(ItemDrop.ItemData), nameof(ItemDrop.ItemData.GetMaxDurability), new[] { typeof(int) })]
            [HarmonyPostfix]
            private static void Durability(ItemDrop.ItemData __instance, ref float __result)
            {
                Tier t = ActiveTier(__instance);
                if (t != null) __result *= t.DurabilityMul;
            }

            [HarmonyPatch(typeof(ItemDrop.ItemData), nameof(ItemDrop.ItemData.GetWeight), new[] { typeof(int) })]
            [HarmonyPostfix]
            private static void Weight(ItemDrop.ItemData __instance, ref float __result)
            {
                Tier t = ActiveTier(__instance);
                if (t != null) __result *= t.WeightMul;
            }

            [HarmonyPatch(typeof(ItemDrop.ItemData), nameof(ItemDrop.ItemData.GetNonStackedWeight))]
            [HarmonyPostfix]
            private static void WeightOne(ItemDrop.ItemData __instance, ref float __result)
            {
                Tier t = ActiveTier(__instance);
                if (t != null) __result *= t.WeightMul;
            }

            [HarmonyPatch(typeof(ItemDrop.ItemData), nameof(ItemDrop.ItemData.GetDrawStaminaDrain))]
            [HarmonyPostfix]
            private static void DrawStamina(ItemDrop.ItemData __instance, ref float __result)
            {
                Tier t = ActiveTier(__instance);
                if (t != null) __result *= t.StaminaMul;
            }

            [HarmonyPatch(typeof(Attack), "GetAttackStamina")]
            [HarmonyPostfix]
            private static void AttackStamina(Attack __instance, ref float __result)
            {
                if (__result <= 0f) return;
                Tier t = ActiveTier(AttackWeapon(__instance));
                if (t != null) __result *= t.StaminaMul;
            }

            // Parry: scale the shield's parry multiplier for this one block, then restore it (see top of file).
            [HarmonyPatch(typeof(Humanoid), "BlockAttack")]
            [HarmonyPrefix]
            private static void ParryStart(Humanoid __instance, out ItemDrop.ItemData __state)
            {
                __state = null;
                ItemDrop.ItemData blocker = CurrentBlocker.Invoke(__instance, null) as ItemDrop.ItemData;
                Tier t = ActiveTier(blocker);
                if (t == null || t.PowerMul == 1f || blocker.m_shared.m_timedBlockBonus <= 1f) return;
                _savedParry = blocker.m_shared.m_timedBlockBonus;
                // Never let a bad tier drop the parry multiplier to 1 or lower: the game would then treat the
                // shield as one that can't parry at all.
                blocker.m_shared.m_timedBlockBonus = UnityEngine.Mathf.Max(1.01f, _savedParry * t.PowerMul);
                __state = blocker;
            }

            [HarmonyPatch(typeof(Humanoid), "BlockAttack")]
            [HarmonyFinalizer]
            private static void ParryEnd(ItemDrop.ItemData __state)
            {
                if (__state != null) __state.m_shared.m_timedBlockBonus = _savedParry;
            }

            private static float _savedParry;
        }
    }
}
