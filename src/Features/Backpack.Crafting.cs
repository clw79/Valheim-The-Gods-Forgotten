using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using ItemData = ItemDrop.ItemData;

namespace TheGodsForgotten
{
    // Part of Backpack: crafting, upgrading and building also use what is in the backpack you wear.
    //
    // The game asks your bag two things: "how many do you have?" (Inventory.CountItems) and "take this many out"
    // (Inventory.RemoveItem). We answer the first with bag + backpack, and for the second we take what the bag is short
    // of from the backpack. The game asks the same things in other places, such as when you sell to a trader, so we
    // only do it while one of the crafting or building functions below is running, or while one of our own tables
    // (Reforging Station, Runic Imbuing Table) asks through Materials.
    //
    // CraftFromChests does the same for chests. Together the order is: your bag, the backpack, the closest chest. That
    // works without the two knowing each other: when it asks how much your bag has, our answer has the backpack in it.
    internal static partial class Backpack
    {
        private static int counting;   // above 0: counting your bag includes the backpack
        private static bool making;    // the game is making the item: taking from your bag includes the backpack
        private static int makingLevel, makingTimes;

        // The storage to craft from, or null when it doesn't count now.
        private static Inventory CraftStorage(Inventory asked, bool taking)
        {
            if (counting == 0 && Materials.Counting == 0 && !(taking && making)) return null;
            Player player = Player.m_localPlayer;
            if (!CraftFromBackpack.Value || player == null || asked != player.GetInventory()) return null;
            // Your inventory may not have been open since you put the backpack on. But not while an item is being made:
            // when that is the backpack itself, it is off for a moment, and its materials still have to come out of it.
            if (!making) Follow(player);
            return storage;
        }

        // Gear in the backpack is never used up by a recipe. Only gear wears out, so that tells it apart.
        private static bool IsMaterial(ItemData item)
        {
            return item.m_worldLevel >= Game.m_worldLevel && !item.m_shared.m_useDurability;
        }

        private static int CountIn(Inventory inv, string name, int quality)
        {
            int n = 0;
            foreach (ItemData item in inv.GetAllItems())
                if (item.m_shared.m_name == name && (quality < 0 || item.m_quality == quality) && IsMaterial(item)) n += item.m_stack;
            return n;
        }

        // While these run, the backpack counts. The finalizer also runs when the game's function fails halfway.
        [HarmonyPatch]
        private static class CountingPatch
        {
            private static IEnumerable<MethodBase> TargetMethods()
            {
                yield return AccessTools.Method(typeof(Player), "HaveRequirements", new[] { typeof(Recipe), typeof(bool), typeof(int), typeof(int) });
                yield return AccessTools.Method(typeof(Player), "HaveRequirements", new[] { typeof(Piece), typeof(Player.RequirementMode) });
                yield return AccessTools.Method(typeof(Player), "GetFirstRequiredItem");
                yield return AccessTools.Method(typeof(Player), "ConsumeResources");
                // EasyPlanting counts the seeds for a whole grid right after these two.
                yield return AccessTools.Method(typeof(Player), "TryPlacePiece");
                yield return AccessTools.Method(typeof(Player), "UpdatePlacementGhost");
                // One material in the list, which flashes red when you're short.
                yield return AccessTools.Method(typeof(InventoryGui), "SetupRequirement");
            }

            private static void Prefix() { counting++; }

            private static void Finalizer() { counting--; }
        }

        [HarmonyPatch]
        private static class CraftingPatches
        {
            private static readonly AccessTools.FieldRef<InventoryGui, ItemData> upgradeRef =
                AccessTools.FieldRefAccess<InventoryGui, ItemData>("m_craftUpgradeItem");
            private static readonly AccessTools.FieldRef<InventoryGui, bool> multiRef =
                AccessTools.FieldRefAccess<InventoryGui, bool>("m_multiCrafting");

            // The bar is full and the item gets made.
            [HarmonyPatch(typeof(InventoryGui), "DoCrafting")]
            [HarmonyPrefix]
            private static void BeforeMaking(InventoryGui __instance, Player player)
            {
                if (player == null || player != Player.m_localPlayer) return;
                Follow(player);
                making = true;
                ItemData old = upgradeRef(__instance);
                makingLevel = old == null ? 1 : old.m_quality + 1;
                makingTimes = multiRef(__instance) ? __instance.m_multiCraftAmount : 1;
            }

            [HarmonyPatch(typeof(InventoryGui), "DoCrafting")]
            [HarmonyFinalizer]
            private static void AfterMaking() { making = false; }

            [HarmonyPatch(typeof(Inventory), "CountItems", typeof(string), typeof(int), typeof(bool))]
            [HarmonyPostfix]
            private static void Count(Inventory __instance, string name, int quality, ref int __result)
            {
                Inventory inv = CraftStorage(__instance, false);
                if (inv != null) __result += CountIn(inv, name, quality);
            }

            // Used when the build menu hides pieces you have nothing for.
            [HarmonyPatch(typeof(Inventory), "HaveItem", typeof(string), typeof(bool))]
            [HarmonyPostfix]
            private static void Have(Inventory __instance, string name, ref bool __result)
            {
                if (__result) return;
                Inventory inv = CraftStorage(__instance, false);
                if (inv != null) __result = CountIn(inv, name, -1) > 0;
            }

            // Recipes that need only one of their materials (any fish, for example) ask for the item itself.
            // Before CraftFromChests, so the backpack goes first.
            [HarmonyPatch(typeof(Inventory), "GetItem", typeof(string), typeof(int), typeof(bool))]
            [HarmonyPostfix]
            [HarmonyPriority(Priority.High)]
            private static void Get(Inventory __instance, string name, int quality, bool isPrefabName, ref ItemData __result)
            {
                if (__result != null || isPrefabName) return;
                Inventory inv = CraftStorage(__instance, false);
                if (inv == null) return;
                foreach (ItemData item in inv.GetAllItems())
                    if (item.m_shared.m_name == name && (quality < 0 || item.m_quality == quality) && IsMaterial(item))
                    {
                        __result = item;
                        return;
                    }
            }

            // Take what the bag is short of from the backpack, and let the game take the rest from the bag.
            [HarmonyPatch(typeof(Inventory), "RemoveItem", typeof(string), typeof(int), typeof(int), typeof(bool))]
            [HarmonyPrefix]
            [HarmonyPriority(Priority.High)]
            private static void Take(Inventory __instance, string name, ref int amount, int itemQuality)
            {
                if (amount <= 0) return;
                Inventory inv = CraftStorage(__instance, true);
                if (inv == null) return;
                int take = Mathf.Min(amount - InBag(__instance, name, itemQuality), CountIn(inv, name, itemQuality));
                if (take <= 0) return;
                inv.RemoveItem(name, take, itemQuality);   // this also writes the new contents on the backpack
                amount -= take;
            }

            // The game marks things made from cheated materials. Keep that right when those come from the backpack.
            [HarmonyPatch(typeof(Inventory), "ItemCheated", typeof(Piece.Requirement[]), typeof(int), typeof(bool))]
            [HarmonyPostfix]
            private static void Cheated(Inventory __instance, Piece.Requirement[] resources, ref bool __result)
            {
                if (__result) return;
                Inventory inv = CraftStorage(__instance, true);
                if (inv == null) return;
                foreach (Piece.Requirement r in resources)
                {
                    if (r.m_resItem == null) continue;
                    string name = r.m_resItem.m_itemData.m_shared.m_name;
                    int need = making ? r.GetAmount(makingLevel) * makingTimes : r.GetAmount(0);
                    if (!inv.GetAllItems().Exists(item => item.m_cheated && item.m_shared.m_name == name && IsMaterial(item))) continue;
                    if (InBag(__instance, name, -1) >= need) continue;
                    __result = true;
                    return;
                }
            }

            // What is really in your bag. Counted here, because the game's count may have chests in it too.
            private static int InBag(Inventory bag, string name, int quality)
            {
                int n = 0;
                foreach (ItemData item in bag.GetAllItems())
                    if (item.m_shared.m_name == name && (quality < 0 || item.m_quality == quality) && item.m_worldLevel >= Game.m_worldLevel)
                        n += item.m_stack;
                return n;
            }
        }
    }
}
