using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using ItemData = ItemDrop.ItemData;

namespace TheGodsForgotten
{
    // Part of Backpack: what is in it.
    //
    // While you wear a backpack we keep its contents as a normal Inventory, the same thing a chest has, so the game's
    // own dragging, splitting and tooltips work on it. Every time something in it changes we write all of it back onto
    // the backpack item. Nothing waits for the window to close, so a crash loses no more than it would without this.
    internal static partial class Backpack
    {
        private const string ItemsKey = "TheGodsForgotten.BackpackItems";
        private const string InfoKey = "TheGodsForgotten.BackpackInfo";   // weight | portal rule | how many stacks

        // Weight of the contents, and whether they may go through a portal, without unpacking them.
        private struct Info
        {
            internal float Weight;
            internal int Portal;    // 0 = fine, 1 = has ore or metal, 2 = has something no portal ever takes
            internal int Stacks;
        }

        private static Info InfoOf(ItemData pack)
        {
            var info = new Info();
            string text;
            if (pack.m_customData == null || !pack.m_customData.TryGetValue(InfoKey, out text)) return info;
            string[] parts = text.Split('|');
            if (parts.Length != 3) return info;
            float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out info.Weight);
            int.TryParse(parts[1], out info.Portal);
            int.TryParse(parts[2], out info.Stacks);
            return info;
        }

        private static bool HasThings(ItemData item) { return IsBackpack(item) && InfoOf(item).Stacks > 0; }

        private static string Pack(Inventory inv)
        {
            var pkg = new ZPackage();
            inv.Save(pkg);
            return Convert.ToBase64String(pkg.GetArray());
        }

        // Reads a packed list of items. The height leaves room for every row, so nothing is refused.
        private static Inventory Unpack(string text)
        {
            var inv = new Inventory(ItemName, null, Columns, 64);
            if (!string.IsNullOrEmpty(text)) inv.Load(new ZPackage(Convert.FromBase64String(text)));
            return inv;
        }

        private static void Save(Inventory inv, ItemData pack)
        {
            float weight = 0f;
            int portal = 0;
            foreach (ItemData item in inv.GetAllItems())
            {
                weight += item.GetWeight();
                portal = Mathf.Max(portal, item.m_shared.m_toolTier >= 1000 ? 2 : item.m_shared.m_teleportable ? 0 : 1);
            }
            if (pack.m_customData == null) pack.m_customData = new Dictionary<string, string>();
            pack.m_customData[ItemsKey] = Pack(inv);
            pack.m_customData[InfoKey] = weight.ToString("0.###", CultureInfo.InvariantCulture) + "|" + portal + "|" + inv.NrOfItems();
        }

        // ---------------------------------------------------------------- the one you wear

        private static ItemData worn;       // the backpack you wear
        private static Inventory storage;   // and what is in it; null when you wear none
        private static int storageLevel;
        private static ItemData unreadable; // one whose contents could not be read, so we ask once

        private static readonly MethodInfo changed = AccessTools.Method(typeof(Inventory), "Changed");

        private static ItemData FindWorn(Player player)
        {
            foreach (ItemData item in player.GetInventory().GetAllItems())
                if (item.m_equipped && IsBackpack(item)) return item;
            return null;
        }

        // Follows what you wear. True when another backpack, or none, is open now.
        private static bool Follow(Player player)
        {
            ItemData now = FindWorn(player);
            if (now == worn && (now == null || now.m_quality == storageLevel)) return false;
            worn = now;
            storage = null;
            if (now == null || now == unreadable) return true;
            storageLevel = now.m_quality;
            try { storage = Open(now); }
            catch (Exception ex)
            {
                // Leave it closed. Opening it empty would write that emptiness over whatever is still in there.
                unreadable = now;
                Plugin.Log.LogError("Backpack: what is in it could not be read, so it stays closed and unchanged.\n" + ex);
                Say("This backpack can't be opened. See the BepInEx log.");
            }
            return true;
        }

        private static Inventory Open(ItemData pack)
        {
            string text;
            Inventory inv = Unpack(pack.m_customData != null && pack.m_customData.TryGetValue(ItemsKey, out text) ? text : null);
            // Rows can be lowered in the config. A row that still has something in it stays.
            int rows = RowsAt(pack.m_quality);
            foreach (ItemData item in inv.GetAllItems()) rows = Mathf.Max(rows, item.m_gridPos.y + 1);
            inv.SetHeight(rows);
            // Tied to this very item, so a change that comes in late still ends up in the right backpack.
            inv.m_onChanged += () =>
            {
                Save(inv, pack);
                Player player = Player.m_localPlayer;
                if (player != null && player.GetInventory().ContainsItem(pack))
                    changed.Invoke(player.GetInventory(), new object[] { false, false });   // your bag weighs something else now
            };
            return inv;
        }

        [HarmonyPatch]
        private static class ContentsPatches
        {
            // Every backpack weighs what is in it, worn or not, so a second one full of stone is no trick.
            [HarmonyPatch(typeof(ItemData), nameof(ItemData.GetWeight))]
            [HarmonyPostfix]
            private static void AddContents(ItemData __instance, ref float __result)
            {
                if (IsBackpack(__instance)) __result += Carried(InfoOf(__instance).Weight);
            }

            [HarmonyPatch(typeof(Inventory), nameof(Inventory.IsTeleportable))]
            [HarmonyPostfix]
            private static void PortalLooksInside(Inventory __instance, bool allowAllItems, ref bool __result)
            {
                if (!__result || !PortalRules.Value) return;
                foreach (ItemData item in __instance.GetAllItems())
                {
                    int portal = IsBackpack(item) ? InfoOf(item).Portal : 0;
                    if (portal == 0) continue;
                    if (portal == 1 && (allowAllItems || ZoneSystem.instance.GetGlobalKey(GlobalKeys.TeleportAll))) continue;
                    __result = false;
                    return;
                }
            }

            [HarmonyPatch(typeof(ItemData), nameof(ItemData.GetTooltip), typeof(ItemData), typeof(int), typeof(bool), typeof(float),
                typeof(int), typeof(bool))]
            [HarmonyPostfix]
            private static void Tell(ItemData item, int qualityLevel, bool crafting, ref string __result)
            {
                if (!IsBackpack(item)) return;
                int rows = RowsAt(qualityLevel);
                __result += "\nStorage: <color=orange>" + rows * Columns + " slots</color> (" + rows + " x " + Columns + ")";
                Info info = InfoOf(item);
                if (crafting || info.Stacks == 0) return;
                __result += "\nIn use: <color=orange>" + info.Stacks + (info.Stacks == 1 ? " slot" : " slots") + "</color>";
                if (info.Portal > 0 && PortalRules.Value) __result += "\n<color=orange>Holds things that can't go through a portal</color>";
            }
        }

        private static float Carried(float weight) { return weight * (1f - Mathf.Clamp01(WeightCut.Value)); }

        // ---------------------------------------------------------------- moving things in and out

        private static readonly AccessTools.FieldRef<InventoryGui, GameObject> dragRef =
            AccessTools.FieldRefAccess<InventoryGui, GameObject>("m_dragGo");
        private static readonly AccessTools.FieldRef<InventoryGui, ItemData> dragItemRef =
            AccessTools.FieldRefAccess<InventoryGui, ItemData>("m_dragItem");
        private static readonly AccessTools.FieldRef<InventoryGui, Inventory> dragFromRef =
            AccessTools.FieldRefAccess<InventoryGui, Inventory>("m_dragInventory");
        private static readonly AccessTools.FieldRef<InventoryGui, Container> openChestRef =
            AccessTools.FieldRefAccess<InventoryGui, Container>("m_currentContainer");

        // A backpack never goes into a backpack. Dropping one item on another swaps them, so what lies there counts too:
        // dropping something from the backpack onto the backpack you wear would otherwise put it inside itself.
        private static bool MayDrop(Inventory to, Inventory from, ItemData item, Vector2i pos)
        {
            if (storage == null || to == null || from == null || to == from) return true;
            bool refused = (to == storage && IsBackpack(item)) || (from == storage && IsBackpack(to.GetItemAt(pos.x, pos.y)));
            if (refused) Say("A backpack can't go inside a backpack");
            return !refused;
        }

        [HarmonyPatch]
        private static class MovePatches
        {
            // Every click on a slot. We check before the game starts: it takes worn things off first.
            [HarmonyPatch(typeof(InventoryGui), "OnSelectedItem")]
            [HarmonyPrefix]
            private static bool Clicked(InventoryGui __instance, InventoryGrid grid, ItemData item, Vector2i pos,
                InventoryGrid.Modifier mod, bool __runOriginal)
            {
                if (!__runOriginal) return false;   // another feature already dealt with this click
                Player player = Player.m_localPlayer;
                if (storage == null || player == null || player.IsTeleporting()) return true;
                if (dragRef(__instance) != null)
                    return MayDrop(grid.GetInventory(), dragFromRef(__instance), dragItemRef(__instance), pos);
                if (mod != InventoryGrid.Modifier.Move || item == null || item.m_shared.m_questItem) return true;

                // Ctrl+click sends a stack to the other side.
                Inventory from = grid.GetInventory(), bag = player.GetInventory(), to;
                Container chest = openChestRef(__instance);
                if (from == storage) to = chest != null ? chest.GetInventory() : bag;
                else if (from == bag && chest == null && CtrlClick.Value && PanelShown && !IsBackpack(item)) to = storage;
                else return true;
                if (!to.CanAddItem(item, 1))
                {
                    Say(to == storage ? "Your backpack is full" : "No room");
                    return false;
                }
                player.RemoveEquipAction(item);
                player.UnequipItem(item);
                to.MoveItemToThis(from, item);
                __instance.m_moveItemEffects.Create(__instance.transform.position, Quaternion.identity);
                return false;
            }

            // On a touch screen the game can drop items without the click above.
            [HarmonyPatch(typeof(InventoryGrid), nameof(InventoryGrid.DropItem))]
            [HarmonyPrefix]
            private static bool Dropped(InventoryGrid __instance, Inventory fromInventory, ItemData item, Vector2i pos,
                ref bool __result, bool __runOriginal)
            {
                if (!__runOriginal) return false;
                if (MayDrop(__instance.GetInventory(), fromInventory, item, pos)) return true;
                __result = false;
                return false;
            }

            // With no chest open, the game lets go of anything you hold that isn't from your bag. While it checks, we
            // say that what you took from the backpack is.
            [HarmonyPatch(typeof(InventoryGui), "UpdateContainer")]
            [HarmonyPrefix]
            private static void KeepHolding(InventoryGui __instance, Player player, out Inventory __state)
            {
                __state = null;
                if (storage == null || dragFromRef(__instance) != storage) return;
                __state = storage;
                dragFromRef(__instance) = player.GetInventory();
            }

            [HarmonyPatch(typeof(InventoryGui), "UpdateContainer")]
            [HarmonyFinalizer]
            private static void StillHolding(InventoryGui __instance, Inventory __state)
            {
                if (__state != null && dragRef(__instance) != null) dragFromRef(__instance) = __state;
            }
        }
    }
}
