using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using ItemData = ItemDrop.ItemData;

namespace TheGodsForgotten
{
    // Part of Backpack: two moments when the contents would get lost.
    //
    // 1. Upgrading. The game removes the old item and makes a new one, without the text store that holds the contents.
    //    We copy it over.
    // 2. Playing without the mod, or with a version from before the backpack. The game then doesn't know the item and
    //    leaves it out when it reads your character. So each time your character is saved we also write the backpacks
    //    you carry on the character itself, which the game keeps even when it doesn't know what it is. If you come back
    //    and have no backpack while the character says you had one, you get it back.
    //    A backpack in a chest or on the ground isn't covered by this.
    internal static partial class Backpack
    {
        private const string CarriedKey = "TheGodsForgotten.CarriedBackpacks";

        // On the new backpack for a moment, so we find that very one again, also when you carry two that are alike.
        private const string NewKey = "TheGodsForgotten.BackpackNew";

        private static ItemData upgrading;   // the backpack the game is replacing with a better one

        private struct Upgrade
        {
            internal ItemData Old;
            internal bool Worn;
        }

        // Into your bag, or at your feet when it is full.
        private static void Give(Player player, ItemData item)
        {
            item.m_equipped = false;
            if (!player.GetInventory().AddItem(item))
                ItemDrop.DropItem(item, item.m_stack, player.transform.position + player.transform.forward + Vector3.up, Quaternion.identity);
        }

        [HarmonyPatch]
        private static class KeepPatches
        {
            private static readonly AccessTools.FieldRef<InventoryGui, ItemData> upgradeRef =
                AccessTools.FieldRefAccess<InventoryGui, ItemData>("m_craftUpgradeItem");

            [HarmonyPatch(typeof(InventoryGui), "DoCrafting")]
            [HarmonyPrefix]
            private static void BeforeUpgrade(InventoryGui __instance, out Upgrade __state)
            {
                __state = new Upgrade();
                ItemData old = upgradeRef(__instance);
                if (!IsBackpack(old)) return;
                __state.Old = upgrading = old;
                __state.Worn = old.m_equipped;
            }

            // The game makes the new item with this one.
            [HarmonyPatch(typeof(Inventory), "AddItem", typeof(string), typeof(int), typeof(int), typeof(int), typeof(long),
                typeof(string), typeof(Vector2i), typeof(bool), typeof(bool), typeof(bool))]
            [HarmonyPostfix]
            private static void CopyContents(ItemData __result)
            {
                if (upgrading == null || !IsBackpack(__result)) return;
                __result.m_customData = new Dictionary<string, string>(upgrading.m_customData);
                __result.m_customData[NewKey] = "";
            }

            [HarmonyPatch(typeof(InventoryGui), "DoCrafting")]
            [HarmonyFinalizer]
            private static void AfterUpgrade(Player player, Upgrade __state)
            {
                upgrading = null;
                if (__state.Old == null) return;
                Inventory bag = player.GetInventory();
                if (bag.ContainsItem(__state.Old)) return;   // nothing happened: not enough materials
                ItemData made = bag.GetAllItems().Find(item => IsBackpack(item) && item.m_customData.ContainsKey(NewKey));
                if (made == null)
                {
                    Plugin.Log.LogWarning("Backpack: the upgraded one never reached your bag, so you get the old one back.");
                    Give(player, __state.Old);
                    return;
                }
                // Again, because the materials may just have been taken out of the old one. This also removes the mark.
                made.m_customData = new Dictionary<string, string>(__state.Old.m_customData);
                changed.Invoke(bag, new object[] { false, false });   // it got its contents after the game weighed it
                if (__state.Worn && !made.m_equipped) player.EquipItem(made, false);
            }

            [HarmonyPatch(typeof(Player), nameof(Player.Save))]
            [HarmonyPrefix]
            private static void WriteOnCharacter(Player __instance)
            {
                try
                {
                    List<ItemData> packs = __instance.GetInventory().GetAllItems().FindAll(IsBackpack);
                    if (packs.Count == 0)
                    {
                        __instance.m_customData.Remove(CarriedKey);
                        return;
                    }
                    var list = new Inventory(ItemName, null, Columns, 64);
                    list.GetAllItems().AddRange(packs);   // the list only: the items themselves stay as they are
                    __instance.m_customData[CarriedKey] = Pack(list);
                }
                catch (Exception ex) { Plugin.Log.LogWarning("Backpack: the safety copy failed.\n" + ex); }
            }

            // Late, so that ExtraSlots has its slots ready.
            [HarmonyPatch(typeof(Player), nameof(Player.OnSpawned))]
            [HarmonyPostfix]
            [HarmonyPriority(Priority.Last)]
            private static void GiveBack(Player __instance)
            {
                string text;
                if (__instance != Player.m_localPlayer || !__instance.m_customData.TryGetValue(CarriedKey, out text)) return;
                if (__instance.GetInventory().GetAllItems().Exists(IsBackpack)) return;
                __instance.m_customData.Remove(CarriedKey);
                try
                {
                    var packs = new List<ItemData>(Unpack(text).GetAllItems());
                    foreach (ItemData pack in packs) Give(__instance, pack);
                    if (packs.Count == 0) return;
                    Plugin.Log.LogInfo("Backpack: gave back " + packs.Count + " that the game had left out.");
                    Say(packs.Count == 1 ? "Your backpack is back" : "Your backpacks are back");
                }
                catch (Exception ex)
                {
                    __instance.m_customData[CarriedKey] = text;
                    Plugin.Log.LogError("Backpack: the safety copy could not be read.\n" + ex);
                }
            }
        }
    }
}
