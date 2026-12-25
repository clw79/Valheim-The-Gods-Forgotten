using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using ItemData = ItemDrop.ItemData;
using ItemType = ItemDrop.ItemData.ItemType;

namespace TheGodsForgotten
{
    // Part of ExtraSlots: wearing two utility items.
    //
    // The game has one place for a worn utility item, Humanoid.m_utilityItem, and putting on another takes the first
    // one off. We keep the second one ourselves and add it wherever the game adds up what you wear: is it worn, its
    // effect (the belt's carry weight, the wishbone's pings), movement speed, eitr and weight.
    // Only one of them shows on your character, because the game draws one.
    internal static partial class ExtraSlots
    {
        private static ItemData second;               // the second worn utility item
        private static Humanoid secondOwner;          // and who wears it: you get a new body when you respawn
        private static StatusEffect secondEffect;     // the effect we gave for it
        private static bool swapping;

        private static readonly AccessTools.FieldRef<Humanoid, ItemData> utilityRef =
            AccessTools.FieldRefAccess<Humanoid, ItemData>("m_utilityItem");
        private static readonly AccessTools.FieldRef<Humanoid, HashSet<StatusEffect>> effectsRef =
            AccessTools.FieldRefAccess<Humanoid, HashSet<StatusEffect>>("m_equipmentStatusEffects");
        private static readonly AccessTools.FieldRef<Player, float[]> modifiersRef =
            AccessTools.FieldRefAccess<Player, float[]>("m_equipmentModifierValues");
        private static readonly FieldInfo modifierFields = AccessTools.Field(typeof(Player), "s_equipmentModifierSourceFields");
        private static readonly MethodInfo setupEquipment = AccessTools.Method(typeof(Humanoid), "SetupEquipment");
        private static readonly MethodInfo drainDurability = AccessTools.Method(typeof(Humanoid), "DrainEquipedItemDurability");

        private static bool UtilityPairOn { get { return WornSlots.Value && SecondUtility.Value; } }

        private static ItemData SecondOf(Humanoid who) { return ReferenceEquals(who, secondOwner) ? second : null; }

        private struct Swap
        {
            public bool On;
            public ItemData First;
        }

        [HarmonyPatch]
        private static class UtilityPatches
        {
            // Putting on a utility item while you wear one. To let the game do all its own checks and effects, we show
            // it our second place as if it were m_utilityItem, and put the first item back afterwards.
            [HarmonyPatch(typeof(Humanoid), "EquipItem")]
            [HarmonyPrefix]
            private static void BeforeEquip(Humanoid __instance, ItemData item, out Swap __state)
            {
                __state = new Swap();
                if (item == null || item.m_shared.m_itemType != ItemType.Utility || !UtilityPairOn) return;
                if (__instance != Player.m_localPlayer) return;
                if (!ReferenceEquals(secondOwner, __instance))
                {
                    secondOwner = __instance;
                    second = null;
                    secondEffect = null;
                }
                ItemData first = utilityRef(__instance);
                if (first == null || first == item || second == item) return;
                // Two of the same would only double its numbers, so the new one replaces the old one.
                if (first.m_shared.m_name == item.m_shared.m_name) return;
                if (second != null && second.m_shared.m_name != item.m_shared.m_name && !ReplacesSecond(__instance, item)) return;
                __state.On = true;
                __state.First = first;
                utilityRef(__instance) = second;
                second = null;
                swapping = true;
            }

            [HarmonyPatch(typeof(Humanoid), "EquipItem")]
            [HarmonyFinalizer]
            private static void AfterEquip(Humanoid __instance, Swap __state)
            {
                if (!__state.On) return;
                swapping = false;
                second = utilityRef(__instance);
                utilityRef(__instance) = __state.First;
                setupEquipment.Invoke(__instance, null);
            }

            [HarmonyPatch(typeof(Humanoid), "UnequipItem")]
            [HarmonyPrefix]
            private static void BeforeUnequip(Humanoid __instance, ItemData item, out bool __state)
            {
                __state = item != null && item == SecondOf(__instance);
            }

            [HarmonyPatch(typeof(Humanoid), "UnequipItem")]
            [HarmonyFinalizer]
            private static void AfterUnequip(Humanoid __instance, bool __state)
            {
                if (!__state) return;
                second = null;
                setupEquipment.Invoke(__instance, null);
            }

            [HarmonyPatch(typeof(Humanoid), "UnequipAllItems")]
            [HarmonyPostfix]
            private static void AllOff(Humanoid __instance) { __instance.UnequipItem(SecondOf(__instance), false); }

            [HarmonyPatch(typeof(Player), "UnequipDeathDropItems")]
            [HarmonyPostfix]
            private static void DeathDrop(Player __instance) { __instance.UnequipItem(SecondOf(__instance), false); }

            [HarmonyPatch(typeof(Humanoid), "IsItemEquiped")]
            [HarmonyPostfix]
            private static void IsWornToo(Humanoid __instance, ItemData item, ref bool __result)
            {
                if (!__result && item != null && item == SecondOf(__instance)) __result = true;
            }

            // In the middle of the swap above the first item is out of sight. Without this its effect would stop and
            // start again.
            [HarmonyPatch(typeof(Humanoid), "UpdateEquipmentStatusEffects")]
            [HarmonyPrefix]
            private static bool NotWhileSwapping(Humanoid __instance)
            {
                return !swapping || !ReferenceEquals(__instance, secondOwner);
            }

            // The game just gave and removed the effects of what it knows you wear. Now ours.
            [HarmonyPatch(typeof(Humanoid), "UpdateEquipmentStatusEffects")]
            [HarmonyPostfix]
            private static void SecondEffect(Humanoid __instance)
            {
                if (swapping || !ReferenceEquals(__instance, secondOwner)) return;
                HashSet<StatusEffect> game = effectsRef(__instance);
                StatusEffect want = second != null ? second.m_shared.m_equipStatusEffect : null;
                if (want != null && game.Contains(want)) want = null;   // another item already gives it
                if (secondEffect == want) return;
                if (secondEffect != null && !game.Contains(secondEffect))
                    __instance.GetSEMan().RemoveStatusEffect(secondEffect.NameHash());
                if (want != null) __instance.GetSEMan().AddStatusEffect(want, false, 0, 0f, -1);
                secondEffect = want;
            }

            [HarmonyPatch(typeof(Humanoid), "GetSetCount")]
            [HarmonyPostfix]
            private static void PartOfSet(Humanoid __instance, string setName, ref int __result)
            {
                ItemData item = SecondOf(__instance);
                if (item != null && item.m_shared.m_setName == setName) __result++;
            }

            [HarmonyPatch(typeof(Humanoid), "GetEquipmentWeight")]
            [HarmonyPostfix]
            private static void AddWeight(Humanoid __instance, ref float __result)
            {
                ItemData item = SecondOf(__instance);
                if (item != null) __result += item.m_shared.m_weight;
            }

            [HarmonyPatch(typeof(Player), "GetEquipmentEitrRegenModifier")]
            [HarmonyPostfix]
            private static void AddEitr(Player __instance, ref float __result)
            {
                ItemData item = SecondOf(__instance);
                if (item != null) __result += item.m_shared.m_eitrRegenModifier;
            }

            // Movement speed, stamina use and so on: one number per kind, added up over everything you wear.
            [HarmonyPatch(typeof(Player), "UpdateModifiers")]
            [HarmonyPostfix]
            private static void AddModifiers(Player __instance)
            {
                ItemData item = SecondOf(__instance);
                var fields = item != null ? (FieldInfo[])modifierFields.GetValue(null) : null;
                if (fields == null) return;
                float[] values = modifiersRef(__instance);
                for (int i = 0; i < values.Length; i++) values[i] += (float)fields[i].GetValue(item.m_shared);
            }

            [HarmonyPatch(typeof(Humanoid), "UpdateEquipment")]
            [HarmonyPostfix]
            private static void WearOut(Humanoid __instance, float dt)
            {
                ItemData item = SecondOf(__instance);
                if (item != null && item.m_shared.m_useDurability) drainDurability.Invoke(__instance, new object[] { item, dt });
            }
        }

        // Both places are taken: which one makes way? If you dropped the item into a utility slot, the game already
        // took off what was there, so this only happens on a right-click or hotkey. The lower slot's item goes.
        private static bool ReplacesSecond(Humanoid who, ItemData item)
        {
            return second.m_gridPos.y >= utilityRef(who).m_gridPos.y;
        }
    }
}
