using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using ItemData = ItemDrop.ItemData;

namespace TheGodsForgotten
{
    // Feature: Trash, Sort and Store tabs beside the inventory, and favourite items (workshop issue 31). Adapted from
    // Realms Reforged's InventoryTools.
    //
    //  - Sort puts your bag in order. The hotbar row stays as it is.
    //  - Store (quick stack) puts your items into nearby chests that already hold the same item.
    //  - Trash destroys the item you are holding, after a question (InventoryTabs.Trash.cs).
    //  - Alt+click marks a favourite, which Store and Trash leave alone (InventoryTabs.Favourites.cs).
    //
    // The tabs share the bag's right edge with the game's armour and weight tabs, so those two move up or down a bit
    // (InventoryTabs.Layout.cs).
    //
    // The ExtraSlots feature keeps its slots in extra rows under the bag. BagRows leaves those rows out everywhere here.
    [Feature(850)]
    internal static partial class InventoryTabs
    {
        private const string Section = "InventoryTabs";

        internal static ConfigEntry<bool> Enabled, SortTab, StoreTab, TrashTab;
        internal static ConfigEntry<SortMode> SortBy;
        internal static ConfigEntry<bool> JoinStacks, SortHotbar, SortFavourites, StoreHotbar;
        internal static ConfigEntry<float> StoreRange;
        internal static ConfigEntry<KeyboardShortcut> SortKey, StoreKey;

        private static readonly AccessTools.FieldRef<InventoryGui, GameObject> dragRef =
            AccessTools.FieldRefAccess<InventoryGui, GameObject>("m_dragGo");
        private static readonly AccessTools.FieldRef<InventoryGui, Container> openChestRef =
            AccessTools.FieldRefAccess<InventoryGui, Container>("m_currentContainer");

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Trash, Sort and Store tabs beside the inventory, and favourite items. Needs a restart.");
            SortTab = config.Bind(Section, "SortTab", true, "Show the Sort tab.");
            SortBy = config.Bind(Section, "SortBy", SortMode.Type,
                "The order Sort uses: Type (weapons, tools, armour, food, materials...), Name, Weight (heaviest pile first) " +
                "or Value (most valuable pile first). Right-click the Sort tab to change it in the game.");
            JoinStacks = config.Bind(Section, "JoinStacks", true,
                "Sorting also joins piles of the same item: three piles of 20 wood become 50 and 10.");
            SortHotbar = config.Bind(Section, "SortHotbar", false, "Also sort the hotbar (the top row, keys 1-8).");
            SortFavourites = config.Bind(Section, "SortFavourites", true,
                "Also sort favourite items. Off: they stay in their place and the rest is sorted around them.");
            SortKey = config.Bind(Section, "SortKey", KeyboardShortcut.Empty, "A key for Sort while the inventory is open. Empty = none.");
            StoreTab = config.Bind(Section, "StoreTab", true,
                "Show the Store tab (quick stack): puts your items into chests that already hold the same item.");
            StoreRange = config.Bind(Section, "StoreRange", 15f,
                new ConfigDescription("How far away (m) a closed chest can be for Store. 0 = only the open chest.",
                    new AcceptableValueRange<float>(0f, 50f)));
            StoreHotbar = config.Bind(Section, "StoreHotbar", false, "Store also takes items from the hotbar.");
            StoreKey = config.Bind(Section, "StoreKey", KeyboardShortcut.Empty, "A key for Store while the inventory is open. Empty = none.");
            BindTrash(config);
            BindFavourites(config);
            BindLayout(config);
            if (!Enabled.Value) return;

            ChestHelper.EnsurePatched();
            Plugin.Harmony.PatchAll(typeof(TabPatches));
            Plugin.Harmony.PatchAll(typeof(FavouritePatches));
        }

        // The rows that are normal bag space. Asked by name, because ExtraSlots can be missing from this version.
        private static readonly Func<Inventory, int> extraSlotsRows = FindExtraSlotsRows();

        private static Func<Inventory, int> FindExtraSlotsRows()
        {
            Type type = typeof(Plugin).Assembly.GetType("TheGodsForgotten.ExtraSlots");
            MethodInfo rows = type != null ? AccessTools.Method(type, "BagRows") : null;
            return rows != null ? AccessTools.MethodDelegate<Func<Inventory, int>>(rows) : null;
        }

        private static int BagRows(Inventory bag) { return extraSlotsRows != null ? extraSlotsRows(bag) : bag.GetHeight(); }

        private static void Say(string text)
        {
            if (Player.m_localPlayer != null) Player.m_localPlayer.Message(MessageHud.MessageType.Center, text);
        }

        private static string NameOf(ItemData item, int amount)
        {
            string name = item.m_shared.m_name;
            if (Localization.instance != null) name = Localization.instance.Localize(name);
            return amount > 1 ? amount + " " + name : name;
        }

        // Sorting or storing while you hold an item could move or join the very one you hold.
        private static bool Busy(InventoryGui gui, Player player)
        {
            return gui == null || player == null || player.IsTeleporting() || dragRef(gui) != null;
        }

        // ---------------------------------------------------------------- sort

        private static void SortBag()
        {
            InventoryGui gui = InventoryGui.instance;
            Player player = Player.m_localPlayer;
            if (Busy(gui, player)) return;
            Inventory bag = player.GetInventory();
            InventorySort.Sort(bag, SortBy.Value, JoinStacks.Value, SortHotbar.Value ? 0 : 1, BagRows(bag),
                item => !SortFavourites.Value && IsFavourite(item));
            gui.m_moveItemEffects.Create(gui.transform.position, Quaternion.identity);
        }

        private static void NextSortOrder()
        {
            SortBy.Value = (SortMode)(((int)SortBy.Value + 1) % 4);
            SetTips();
            Say("Sort by " + SortBy.Value.ToString().ToLowerInvariant());
        }

        // ---------------------------------------------------------------- store

        private static void Store()
        {
            InventoryGui gui = InventoryGui.instance;
            Player player = Player.m_localPlayer;
            if (Busy(gui, player)) return;
            Inventory bag = player.GetInventory();

            // The open chest first, then the closest.
            var chests = new List<Container>();
            Container open = openChestRef(gui);
            if (open != null && open.IsOwner() && !Destroys(open)) chests.Add(open);
            foreach (Container c in ChestHelper.PlayerChestsNear(player.transform.position, StoreRange.Value))
                if (c != open && ChestHelper.Usable(c) && ChestHelper.MayOpen(c) && !Destroys(c)) chests.Add(c);

            int firstRow = StoreHotbar.Value ? 0 : 1, rows = BagRows(bag);
            int stored = 0;
            bool full = false;
            var used = new HashSet<Container>();
            foreach (ItemData item in new List<ItemData>(bag.GetAllItems()))
            {
                if (item.m_gridPos.y < firstRow || item.m_gridPos.y >= rows) continue;
                if (item.m_shared.m_questItem || item.m_equipped || player.IsItemEquiped(item) || IsFavourite(item)) continue;
                foreach (Container c in chests)
                {
                    Inventory chest = c.GetInventory();
                    if (chest == null || !chest.ContainsItemByName(item.m_shared.m_name)) continue;
                    if (!chest.CanAddItem(item, 1)) { full = true; continue; }
                    player.RemoveEquipAction(item);
                    // The game fills up piles first. What doesn't fit stays in your bag as item.m_stack.
                    int before = item.m_stack;
                    chest.MoveItemToThis(bag, item);
                    int left = bag.ContainsItem(item) ? item.m_stack : 0;
                    if (left < before) { stored += before - left; used.Add(c); }
                    if (left == 0) break;
                    full = true;
                }
            }

            if (stored > 0)
            {
                gui.m_moveItemEffects.Create(gui.transform.position, Quaternion.identity);
                Say("Stored " + stored + (stored == 1 ? " item in " : " items in ") + used.Count + (used.Count == 1 ? " chest" : " chests"));
            }
            else Say(full ? "No room: the chests with these items are full" : "Nothing to store: no chest nearby holds these items");
        }

        // The Obliterator is a chest to the game, but it destroys what is in it. Never send anything there.
        private static bool Destroys(Container chest) { return chest.GetComponentInParent<Incinerator>() != null; }
    }
}
