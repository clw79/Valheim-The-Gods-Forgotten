using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using ItemData = ItemDrop.ItemData;
using ItemType = ItemDrop.ItemData.ItemType;

namespace TheGodsForgotten
{
    // Part of Backpack: working together with other features of this mod. They may be missing from this version, so
    // they are looked up by name, and nothing here happens without them.
    //
    //  - ExtraSlots has two Utility slots. The second becomes the Backpack slot, so a belt or wishbone goes in the first.
    //  - Salvage and Trash destroy an item. They leave a backpack alone until it is empty.
    internal static partial class Backpack
    {
        private static int firstUtility = -1, secondUtility = -1;   // which of the extra slots these are
        private static Func<bool> pairOn;                           // is the second one switched on?
        private static AccessTools.FieldRef<ItemData> secondWorn;   // what ExtraSlots has you wear there

        private static bool SlotIsOurs { get { return secondUtility >= 0 && OwnSlot.Value && pairOn(); } }

        private static void PatchOthers()
        {
            Type slots = Feature("ExtraSlots");
            if (slots != null) Together("ExtraSlots", () =>
            {
                int i = 0;
                foreach (object kind in (IEnumerable)Need(slots.GetField("Slots", Hidden)).GetValue(null))
                {
                    if (kind.ToString() == "Utility") { if (firstUtility < 0) firstUtility = i; else secondUtility = i; }
                    i++;
                }
                pairOn = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), Need(slots.GetProperty("UtilityPairOn", Hidden)).GetGetMethod(true));
                secondWorn = AccessTools.StaticFieldRefAccess<ItemData>(Need(slots.GetField("second", Hidden)));
                Patch(slots, "Fits", new[] { typeof(int), typeof(ItemData) }, null, "SlotFits");
                Patch(slots, "ReplacesSecond", new[] { typeof(Humanoid), typeof(ItemData) }, null, "MakesWay");
                Patch(slots, "NameOf", new[] { typeof(int) }, null, "SlotName");
                Patch(slots, "Dress", new[] { typeof(InventoryElement), typeof(int), typeof(ItemData) }, null, "SlotPicture");
                Plugin.Harmony.PatchAll(typeof(OnePerSlotPatch));
            });
            Type salvage = Feature("Salvage");
            if (salvage != null) Together("Salvage", () => Patch(salvage, "Find", null, "NotWhileFull", null));
            Type tabs = Feature("InventoryTabs");
            if (tabs != null) Together("InventoryTabs", () => Patch(tabs, "Trash", Type.EmptyTypes, "NoTrashWhileFull", null));
        }

        private const BindingFlags Hidden = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

        private static Type Feature(string name) { return typeof(Plugin).Assembly.GetType("TheGodsForgotten." + name); }

        private static T Need<T>(T member) where T : MemberInfo
        {
            if (member == null) throw new MissingMemberException("a part it needs has another name now");
            return member;
        }

        private static void Together(string name, Action setUp)
        {
            try { setUp(); }
            catch (Exception ex)
            {
                if (name == "ExtraSlots") secondUtility = -1;
                Plugin.Log.LogWarning("Backpack: working together with " + name + " failed.\n" + ex);
            }
        }

        // With takes we ask for the version with exactly these parameters: a feature can have more of the same name.
        private static void Patch(Type feature, string method, Type[] takes, string before, string after)
        {
            MethodInfo target = Need(takes == null ? feature.GetMethod(method, Hidden)
                : feature.GetMethod(method, Hidden, null, takes, null));
            Plugin.Harmony.Patch(target,
                before != null ? new HarmonyMethod(typeof(Backpack).GetMethod(before, Hidden)) : null,
                after != null ? new HarmonyMethod(typeof(Backpack).GetMethod(after, Hidden)) : null);
        }

        // ---------------------------------------------------------------- ExtraSlots

        // ExtraSlots.Fits: may this item be in this slot?
        private static void SlotFits(int __0, ItemData __1, ref bool __result)
        {
            if (!__result || !SlotIsOurs) return;
            if (__0 == firstUtility) __result = !IsBackpack(__1);
            else if (__0 == secondUtility) __result = IsBackpack(__1);
        }

        // ExtraSlots.ReplacesSecond: you wear two utility items and put on a third. Does the second one make way?
        private static void MakesWay(ItemData __1, ref bool __result)
        {
            if (SlotIsOurs) __result = IsBackpack(secondWorn()) == IsBackpack(__1);
        }

        private static void SlotName(int __0, ref string __result)
        {
            if (__0 == secondUtility && SlotIsOurs) __result = ItemName;
        }

        private static Sprite slotPicture;

        // ExtraSlots.Dress puts a faint picture in an empty slot.
        private static void SlotPicture(InventoryElement __0, int __1)
        {
            if (__1 != secondUtility || !SlotIsOurs) return;
            if (slotPicture == null)
            {
                slotPicture = Util.LoadSprite("ExtraSlot_backpack.png");
                if (slotPicture == null) return;
                slotPicture.name = slotPicture.texture.name = Ours + "ExtraSlot_backpack";
            }
            Transform place = __0.transform.Find(Ours + "Picture");
            Image picture = place != null ? place.GetComponent<Image>() : null;
            if (picture != null && picture.sprite != slotPicture) picture.sprite = slotPicture;
        }

        // With a slot of its own, you wear one backpack and one other utility item, never two of the same sort.
        [HarmonyPatch(typeof(Humanoid), "EquipItem")]
        private static class OnePerSlotPatch
        {
            [HarmonyPriority(Priority.Last)]
            private static void Finalizer(Humanoid __instance, ItemData item, bool __result)
            {
                if (!__result || item == null || item.m_shared.m_itemType != ItemType.Utility) return;
                if (__instance != Player.m_localPlayer || !SlotIsOurs) return;
                foreach (ItemData other in __instance.GetInventory().GetEquippedItems())
                    if (other != item && other.m_shared.m_itemType == ItemType.Utility && IsBackpack(other) == IsBackpack(item))
                        __instance.UnequipItem(other, false);
            }
        }

        // ---------------------------------------------------------------- Salvage and Trash

        // Salvage.Find: what does this item give back? "Nothing" keeps it out of the list.
        private static bool NotWhileFull(ItemData __0) { return !HasThings(__0); }

        private static bool NoTrashWhileFull()
        {
            InventoryGui gui = InventoryGui.instance;
            if (gui == null || dragRef(gui) == null || !HasThings(dragItemRef(gui))) return true;
            Say("Empty the backpack first");
            return false;
        }
    }
}
