using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using ItemData = ItemDrop.ItemData;
using ItemType = ItemDrop.ItemData.ItemType;

namespace TheGodsForgotten
{
    // Feature: 21 extra slots in a panel beside the inventory (workshop issue 32). Adapted from Realms Reforged's
    // InventorySlots.
    //
    //     Head   Back    | Mead | Food | Arrows
    //     Chest  Utility | Mead | Food | Arrows
    //     Legs   Utility | Mead | Food | Arrows
    //     Item   Item   Item | Key  Key  Key
    //
    // How it works: the player's bag is a grid of 8 columns and 4 rows, and every item remembers its cell
    // (m_gridPos). We add 3 rows under the visible ones, and every extra slot is one fixed cell in them. So an item
    // in a slot is still an ordinary item in your bag: it is saved with the character, it weighs the same, crafting
    // and doors find it, and it goes into your grave. Nothing is stored anywhere else that could get lost.
    //
    // The rest of the feature:
    //  - ExtraSlots.Rules.cs: which item fits where, and keeping other items out when the game looks for room;
    //  - ExtraSlots.Worn.cs: armour goes to its slot when you put it on, and the drag and drop;
    //  - ExtraSlots.Utility.cs: wearing a second utility item, which the game itself can't do;
    //  - ExtraSlots.Panel.cs: the panel, and the hotkeys;
    //  - ExtraSlots.Hud.cs: the food and mead slots in the small diamonds of the HUD panel.
    //
    // Without the mod (or with an older version) the game finds items outside its 4 rows when you enter a world and
    // drops them at your feet (Player.OnSpawned > SetInventorySize > DropInvalidItems). With only this feature
    // switched off, we first move what fits into free bag cells.
    [Feature(840)]
    internal static partial class ExtraSlots
    {
        private const string Section = "ExtraSlots";
        private const string LayoutKey = "TheGodsForgotten.BagRows";   // saved on the character
        private const int GameRows = 4;
        private const int SlotRows = 3;

        internal enum Kind { None, Head, Back, Chest, Legs, Utility, Mead, Food, Arrows, Item, Key }

        // What each cell of the 3 rows is. Saves depend on this order: never move a slot, only fill a None.
        // It follows the panel, so a gamepad moves through it the way it looks.
        private static readonly Kind[] Slots =
        {
            Kind.Head,  Kind.Back,    Kind.Mead, Kind.Food, Kind.Arrows, Kind.Item, Kind.Item, Kind.Item,
            Kind.Chest, Kind.Utility, Kind.Mead, Kind.Food, Kind.Arrows, Kind.Key,  Kind.Key,  Kind.Key,
            Kind.Legs,  Kind.Utility, Kind.Mead, Kind.Food, Kind.Arrows, Kind.None, Kind.None, Kind.None,
        };
        private static readonly int[] Numbers = CountPerKind();   // 0, 1, 2 within its kind

        internal static ConfigEntry<bool> Enabled, WornSlots, SecondUtility, ArrowsToSlots, KeysToSlots, UseWhenFull;
        internal static ConfigEntry<int> MeadSlots, FoodSlots, ArrowSlots, ItemSlots, KeySlots;
        internal static ConfigEntry<string> KeyItems;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Extra slots beside the inventory for armour, meads, food, arrows, keys and a few other items. Needs a restart. " +
                "When you switch it off, the items in the slots move to free places in your bag the next time you enter a world, " +
                "and what doesn't fit drops at your feet.");
            WornSlots = config.Bind(Section, "WornSlots", true,
                "Slots for the helmet, cape, chest, legs and utility items you wear, so they don't take up room in your bag.");
            SecondUtility = config.Bind(Section, "SecondUtility", true,
                "The second Utility slot, which lets you wear two different utility items at once, such as the belt and the wishbone.");
            MeadSlots = BindCount(config, "MeadSlots", "meads and potions");
            FoodSlots = BindCount(config, "FoodSlots", "food");
            ArrowSlots = BindCount(config, "ArrowSlots", "arrows, bolts and other ammo. Bows and crossbows take from these first");
            ItemSlots = BindCount(config, "ItemSlots", "any item");
            KeySlots = BindCount(config, "KeySlots", "keys");
            KeyItems = config.Bind(Section, "KeyItems", "",
                "More items that fit the key slots, by prefab name with commas between. Items with Key in their prefab name " +
                "(CryptKey, DvergrKey, HildirKey_forestcrypt) always fit.");
            ArrowsToSlots = config.Bind(Section, "ArrowsToSlots", true, "Arrows and bolts you pick up go to a free arrow slot first.");
            KeysToSlots = config.Bind(Section, "KeysToSlots", true, "Keys you pick up go to a free key slot first.");
            UseWhenFull = config.Bind(Section, "UseWhenFull", true,
                "When your bag is full, things you pick up or craft can still go into a free slot they fit.");
            BindPanel(config);
            BindHud(config);

            if (OtherSlotsMod())
            {
                Plugin.Log.LogWarning("ExtraSlots: another mod that adds inventory slots is installed, so this feature stays off.");
                return;
            }
            if (!Enabled.Value)
            {
                Plugin.Harmony.PatchAll(typeof(SwitchedOffPatch));
                return;
            }

            EventHandler changed = (s, e) => SlotsChanged();
            WornSlots.SettingChanged += changed;
            SecondUtility.SettingChanged += changed;
            foreach (ConfigEntry<int> count in new[] { MeadSlots, FoodSlots, ArrowSlots, ItemSlots, KeySlots })
                count.SettingChanged += changed;

            Plugin.Harmony.PatchAll(typeof(LoadPatches));
            Plugin.Harmony.PatchAll(typeof(RoomPatches));
            Plugin.Harmony.PatchAll(typeof(WornPatches));
            Plugin.Harmony.PatchAll(typeof(DragPatches));
            Plugin.Harmony.PatchAll(typeof(GravePatches));
            Plugin.Harmony.PatchAll(typeof(UtilityPatches));
            Plugin.Harmony.PatchAll(typeof(PanelPatches));
            Plugin.Harmony.PatchAll(typeof(HotkeyPatches));
            ConnectHud();
            active = true;
        }

        private static ConfigEntry<int> BindCount(ConfigFile config, string key, string what)
        {
            return config.Bind(Section, key, 3,
                new ConfigDescription("How many slots (0-3) for " + what + ".", new AcceptableValueRange<int>(0, 3)));
        }

        private static bool OtherSlotsMod()
        {
            foreach (string id in new[] { "shudnal.ExtraSlots", "Azumatt.AzuExtendedPlayerInventory",
                                          "randyknapp.mods.equipmentandquickslots", "RealmsReforged" })
                if (BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey(id)) return true;
            return false;
        }

        private static int[] CountPerKind()
        {
            var seen = new Dictionary<Kind, int>();
            var numbers = new int[Slots.Length];
            for (int i = 0; i < Slots.Length; i++)
            {
                int n;
                seen.TryGetValue(Slots[i], out n);
                numbers[i] = n;
                seen[Slots[i]] = n + 1;
            }
            return numbers;
        }

        // ---------------------------------------------------------------- cells

        private static bool active;
        private static int bagRows = GameRows;   // visible rows: 4, or more after Hildir's upgrade
        private static bool loading;             // the character is being read from its save
        private static int busy;                 // we are moving things ourselves, or the game is and we tidy up after it

        private static readonly Vector2i Nowhere = new Vector2i(-1, -1);

        private static bool IsCell(Vector2i pos) { return pos.x >= 0 && pos.y >= 0; }

        private static bool IsBag(Inventory inv)
        {
            Player player = Player.m_localPlayer;
            return inv != null && (object)player != null && ReferenceEquals(player.GetInventory(), inv);
        }

        // For features that rearrange a bag: the rows that are normal bag space, without the slots.
        internal static int BagRows(Inventory inv)
        {
            return active && IsBag(inv) ? bagRows : inv.GetHeight();
        }

        private static Vector2i CellOf(Inventory inv, int slot)
        {
            int width = inv.GetWidth();
            return new Vector2i(slot % width, bagRows + slot / width);
        }

        // Which slot a cell is, or -1 for a normal bag cell.
        private static int SlotAt(Inventory inv, Vector2i pos)
        {
            if (pos.y < bagRows || pos.x < 0 || pos.x >= inv.GetWidth()) return -1;
            int slot = (pos.y - bagRows) * inv.GetWidth() + pos.x;
            return slot < Slots.Length ? slot : -1;
        }

        private static ItemData ItemIn(Inventory inv, int slot)
        {
            Vector2i pos = CellOf(inv, slot);
            return inv.GetItemAt(pos.x, pos.y);
        }

        private static readonly MethodInfo changedMethod = AccessTools.Method(typeof(Inventory), "Changed");

        // Tells the game the bag changed, so it updates the weight.
        private static void Changed(Inventory inv) { changedMethod.Invoke(inv, new object[] { false, false }); }

        // A free normal cell. skipHotbar looks at the hotbar row last, so armour you take off doesn't land there.
        private static Vector2i FreeBagCell(Inventory inv, bool skipHotbar)
        {
            int first = skipHotbar ? 1 : 0;
            for (int i = 0; i < bagRows; i++)
            {
                int y = (i + first) % bagRows;
                for (int x = 0; x < inv.GetWidth(); x++)
                    if (inv.GetItemAt(x, y) == null) return new Vector2i(x, y);
            }
            return Nowhere;
        }

        // Puts an item of the bag into a slot. What was there takes the item's old cell, or a free one.
        private static bool MoveInto(Inventory inv, ItemData item, int slot)
        {
            Vector2i target = CellOf(inv, slot);
            if (item.m_gridPos == target) return true;
            ItemData other = inv.GetItemAt(target.x, target.y);
            if (other != null)
            {
                Vector2i old = item.m_gridPos;
                int oldSlot = SlotAt(inv, old);
                if (oldSlot >= 0 && !Fits(oldSlot, other)) old = FreeBagCell(inv, true);
                if (!IsCell(old)) return false;
                other.m_gridPos = old;
            }
            item.m_gridPos = target;
            Changed(inv);
            return true;
        }

        // ---------------------------------------------------------------- loading a character

        private static int GameRowsOf(Player player)
        {
            string value;
            int rows;
            if (player.TryGetUniqueKeyValue(Player.InventoryRowsKey, out value) && int.TryParse(value, out rows))
                return Mathf.Clamp(rows, 1, 9);
            return GameRows;
        }

        // Makes room for the slots under the bag's own rows. When the bag grew (Hildir sells extra rows), the
        // slots move down and take their items with them.
        private static void SetRows(Player player, int oldRows, int newRows)
        {
            Inventory inv = player.GetInventory();
            var inSlots = new List<KeyValuePair<ItemData, int>>();
            bagRows = oldRows;
            foreach (ItemData item in inv.GetAllItems())
            {
                int slot = SlotAt(inv, item.m_gridPos);
                if (slot >= 0) inSlots.Add(new KeyValuePair<ItemData, int>(item, slot));
            }
            bagRows = newRows;
            inv.SetHeight(newRows + SlotRows);
            foreach (KeyValuePair<ItemData, int> pair in inSlots) pair.Key.m_gridPos = CellOf(inv, pair.Value);
            player.m_customData[LayoutKey] = newRows.ToString();
            Tidy(inv);
            Changed(inv);
            if (InventoryGui.instance != null) InventoryGui.instance.SetInventorySize(newRows);
        }

        // Finds a proper place for items that aren't in one: outside the grid, two in one cell, or in a slot they
        // don't fit (a character that used another slots mod). If there is truly no place, an item in a slot stays
        // there and shows, and one outside the grid is dropped at your feet by the game.
        private static void Tidy(Inventory inv)
        {
            var taken = new HashSet<Vector2i>();
            var lost = new List<ItemData>();
            foreach (ItemData item in inv.GetAllItems())
            {
                Vector2i pos = item.m_gridPos;
                bool inBag = pos.x >= 0 && pos.x < inv.GetWidth() && pos.y >= 0 && pos.y < bagRows;
                int slot = SlotAt(inv, pos);
                if ((inBag || (slot >= 0 && Fits(slot, item))) && taken.Add(pos)) continue;
                lost.Add(item);
            }
            foreach (ItemData item in lost)
            {
                Vector2i cell = FreeSlotFor(inv, item, false);
                if (!IsCell(cell)) cell = FreeBagCell(inv, true);
                if (!IsCell(cell)) cell = FreeSlotFor(inv, item);
                if (IsCell(cell)) item.m_gridPos = cell;
                else if (SlotAt(inv, item.m_gridPos) < 0 || inv.GetOtherItemAt(item.m_gridPos.x, item.m_gridPos.y, item) != null)
                    item.m_gridPos = Nowhere;
            }
        }

        // Settings changed while playing: empties slots that are gone, and moves what you wear into slots that came back.
        // What doesn't fit in the bag stays, and its slot stays visible until you take it out.
        private static void SlotsChanged()
        {
            Player player = Player.m_localPlayer;
            if (player == null || loading) return;
            Inventory inv = player.GetInventory();
            if (second != null && !UtilityPairOn) player.UnequipItem(second, false);
            for (int i = 0; i < Slots.Length; i++)
            {
                ItemData item = SlotOn(i) ? null : ItemIn(inv, i);
                Vector2i cell = item != null ? FreeBagCell(inv, true) : Nowhere;
                if (IsCell(cell)) item.m_gridPos = cell;
            }
            WornIntoSlots(player);
            Changed(inv);
        }

        [HarmonyPatch]
        private static class LoadPatches
        {
            [HarmonyPatch(typeof(Player), "Load")]
            [HarmonyPrefix]
            private static void BeforeLoad(Player __instance)
            {
                if (__instance != Player.m_localPlayer) return;   // the character shown in the main menu
                loading = true;
                __instance.GetInventory().SetHeight(64);          // room for every saved cell while the items come in
            }

            [HarmonyPatch(typeof(Player), "Load")]
            [HarmonyFinalizer]
            private static void AfterLoad(Player __instance)
            {
                if (!loading) return;
                loading = false;
                int rows = GameRowsOf(__instance), saved;
                string value;
                if (!__instance.m_customData.TryGetValue(LayoutKey, out value) || !int.TryParse(value, out saved)) saved = rows;
                SetRows(__instance, saved, rows);
                WornIntoSlots(__instance);
            }

            // The game calls this when you enter a world and when you buy extra rows. It would shrink the grid to the
            // bag's own rows and then drop everything outside it: all our slots.
            [HarmonyPatch(typeof(Player), "SetInventorySize")]
            [HarmonyPrefix]
            private static bool KeepSlots(Player __instance, int rows)
            {
                if (__instance != Player.m_localPlayer) return true;
                rows = Mathf.Clamp(rows, 1, 9);
                __instance.AddUniqueKeyValue(Player.InventoryRowsKey, rows.ToString());
                SetRows(__instance, bagRows, rows);
                __instance.DropInvalidItems();   // only what Tidy found no place for
                return false;
            }
        }

        // The feature is off, but this character still has items in slots: bag first, the game drops the rest.
        [HarmonyPatch(typeof(Player), "OnSpawned")]
        private static class SwitchedOffPatch
        {
            private static void Prefix(Player __instance)
            {
                if (!__instance.m_customData.Remove(LayoutKey)) return;
                Inventory inv = __instance.GetInventory();
                bagRows = GameRowsOf(__instance);
                foreach (ItemData item in inv.GetAllItems())
                {
                    if (item.m_gridPos.y < bagRows) continue;
                    Vector2i cell = FreeBagCell(inv, true);
                    if (IsCell(cell)) item.m_gridPos = cell;
                }
                Changed(inv);
            }
        }
    }
}
