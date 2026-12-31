using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: the Coal Bin, an open bin that links charcoal kilns to smelters. From Realms Reforged.
    //  - Coal that nearby kilns make goes straight into the bin. What doesn't fit drops from the kiln as usual.
    //  - Nearby smelters and blast furnaces take their coal from the bin, hold more coal and work a bit faster.
    //  - Only coal goes in, and coal lying on the ground nearby is picked up.
    //
    // The code is in four files:
    //  - CoalBin.cs (this one): settings, and the rule that only coal goes in.
    //  - CoalBin.Stations.cs: what kilns and smelters do when a bin is near.
    //  - CoalBin.Piece.cs: making the bin and adding it to the hammer.
    //  - CoalBinBox.cs: the script on every bin (coal heap, link lines, picking up coal).
    [Feature(640)]
    internal static partial class CoalBin
    {
        private const string Section = "StoragePieces";
        private const string CoalSection = "StoragePieces.Coal";
        private const string PickupSection = "StoragePieces.Pickup";
        internal const string CoalName = "$item_coal";

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<string> BinName;
        internal static ConfigEntry<int> Width;
        internal static ConfigEntry<int> Height;
        internal static ConfigEntry<string> Recipe;

        internal static ConfigEntry<float> LinkRange;
        internal static ConfigEntry<bool> CatchKilnCoal;
        internal static ConfigEntry<int> MaxKilns;
        internal static ConfigEntry<bool> FeedSmelters;
        internal static ConfigEntry<bool> FeedBlastFurnace;
        internal static ConfigEntry<int> MaxSmelters;
        internal static ConfigEntry<int> ExtraFuel;
        internal static ConfigEntry<int> SpeedPercent;
        internal static ConfigEntry<bool> CoalOnly;
        internal static ConfigEntry<bool> ShowCoal;
        internal static ConfigEntry<int> FillSteps;
        internal static ConfigEntry<string> HoverColor;

        internal static ConfigEntry<bool> PickUpFromGround;
        internal static ConfigEntry<float> PickupDelay;
        internal static ConfigEntry<float> PickupRange;
        internal static ConfigEntry<float> ScanInterval;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "CoalBinEnabled", true,
                "Turn the Coal Bin on or off. When off it leaves the hammer, and bins you already built stay as plain chests.");
            BinName = config.Bind(Section, "CoalBinName", "Coal Bin", "The name shown in the game. Needs a restart.");
            Width = config.Bind(Section, "CoalBinWidth", 6,
                new ConfigDescription("Slots across. Needs a restart. Bins you already built can grow, but never shrink, so no coal is lost.",
                    new AcceptableValueRange<int>(1, 8)));
            Height = config.Bind(Section, "CoalBinHeight", 3,
                new ConfigDescription("Rows of slots. Needs a restart. Bins you already built can grow, but never shrink.",
                    new AcceptableValueRange<int>(1, 8)));
            Recipe = config.Bind(Section, "CoalBinRecipe", "Wood:25,BronzeNails:4", "What it costs to build, as Item:Amount with commas between them.");

            LinkRange = config.Bind(CoalSection, "LinkRange", 8f,
                new ConfigDescription("How close (m) kilns and smelters must be to a Coal Bin to use it.", new AcceptableValueRange<float>(1f, 20f)));
            CatchKilnCoal = config.Bind(CoalSection, "CatchKilnCoal", true,
                "Coal made by kilns in range goes straight into the bin. It drops as usual when the bins are full.");
            MaxKilns = config.Bind(CoalSection, "MaxKilns", 4,
                new ConfigDescription("How many kilns (the closest in range) one bin takes coal from.", new AcceptableValueRange<int>(1, 20)));
            FeedSmelters = config.Bind(CoalSection, "FeedSmelters", true, "Smelters in range take their coal from the bin by themselves.");
            FeedBlastFurnace = config.Bind(CoalSection, "FeedBlastFurnace", true, "Serve blast furnaces too, for both the coal and the bonus.");
            MaxSmelters = config.Bind(CoalSection, "MaxSmelters", 4,
                new ConfigDescription("How many smelters and blast furnaces (the closest in range) one bin serves.", new AcceptableValueRange<int>(1, 20)));
            ExtraFuel = config.Bind(CoalSection, "CoalBinExtraFuel", 10,
                new ConfigDescription("How much more coal a smelter with a bin can hold. The game's own smelter holds 20.", new AcceptableValueRange<int>(0, 500)));
            SpeedPercent = config.Bind(CoalSection, "CoalBinSpeedPercent", 10,
                new ConfigDescription("How much less time (%) a smelter with a bin needs for each bar.", new AcceptableValueRange<int>(0, 90)));
            CoalOnly = config.Bind(CoalSection, "CoalOnly", true, "The bin only takes coal.");
            ShowCoal = config.Bind(CoalSection, "ShowCoal", true, "Show the stored coal as a heap in the bin.");
            FillSteps = config.Bind(CoalSection, "FillSteps", 3,
                new ConfigDescription("The heap grows in this many steps: 3 shows empty, 1/3, 2/3 and full. 0 grows it smoothly.", new AcceptableValueRange<int>(0, 10)));
            HoverColor = config.Bind(CoalSection, "HoverColor", "#78DBFF",
                "Colour of the Coal Bin lines you see when looking at a bin, kiln or smelter: a colour code, or a name such as orange.");

            PickUpFromGround = config.Bind(PickupSection, "PickUpFromGround", true, "Coal Bins pick up coal from the ground nearby.");
            PickupDelay = config.Bind(PickupSection, "Delay", 5f,
                new ConfigDescription("Seconds coal must lie on the ground before a bin picks it up.", new AcceptableValueRange<float>(0f, 60f)));
            PickupRange = config.Bind(PickupSection, "Range", 4f,
                new ConfigDescription("How far (m) from the bin it picks up coal.", new AcceptableValueRange<float>(1f, 15f)));
            ScanInterval = config.Bind(PickupSection, "ScanInterval", 1f,
                new ConfigDescription("Seconds between looks at the ground.", new AcceptableValueRange<float>(0.5f, 10f)));

            Enabled.SettingChanged += (s, e) => UpdateHammer();
            Recipe.SettingChanged += (s, e) => UpdateHammer();

            Plugin.Harmony.PatchAll(typeof(PiecePatches));
            Plugin.Harmony.PatchAll(typeof(StationPatches));
            Plugin.Harmony.PatchAll(typeof(CoalOnlyPatches));
        }

        internal static string Colored(string text) { return "<color=" + HoverColor.Value.Trim() + ">" + text + "</color>"; }

        // One warning per kind of problem, so an error that repeats every second doesn't flood the log.
        private static readonly HashSet<string> Warned = new HashSet<string>();
        internal static void Warn(string what, Exception ex)
        {
            if (Warned.Add(what)) Plugin.Log.LogWarning("CoalBin: " + what + " failed (shown once).\n" + ex);
        }

        // ---------------------------------------------------------------- only coal goes in

        // The inventories that belong to placed bins. CoalBinBox adds and removes them.
        internal static readonly HashSet<Inventory> BinInventories = new HashSet<Inventory>();
        private static float _nextMessage;

        private static bool Refuse(Inventory inventory, ItemDrop.ItemData item)
        {
            if (inventory == null || item == null || !BinInventories.Contains(inventory)) return false;
            if (!Enabled.Value || !CoalOnly.Value || item.m_shared.m_name == CoalName) return false;
            if (Player.m_localPlayer != null && Time.time >= _nextMessage)
            {
                _nextMessage = Time.time + 1f;
                Player.m_localPlayer.Message(MessageHud.MessageType.Center, "Only coal goes here");
            }
            return true;
        }

        // Every way an item can get into an inventory. Returning false from a prefix skips the game's own function.
        [HarmonyPatch]
        private static class CoalOnlyPatches
        {
            [HarmonyPatch(typeof(Inventory), "AddItem", typeof(ItemDrop.ItemData))]
            [HarmonyPrefix]
            private static bool Add(Inventory __instance, ItemDrop.ItemData item, ref bool __result)
            {
                if (!Refuse(__instance, item)) return true;
                __result = false;
                return false;
            }

            [HarmonyPatch(typeof(Inventory), "AddItem", typeof(ItemDrop.ItemData), typeof(Vector2i))]
            [HarmonyPrefix]
            private static bool AddAtPos(Inventory __instance, ItemDrop.ItemData item, ref bool __result)
            {
                if (!Refuse(__instance, item)) return true;
                __result = false;
                return false;
            }

            // The game also uses this one to read a saved inventory, and then skipValidPositionCheck is true. Never
            // refuse there: it would delete what was put in while CoalOnly was off.
            [HarmonyPatch(typeof(Inventory), "AddItem", typeof(ItemDrop.ItemData), typeof(int), typeof(int), typeof(int), typeof(bool))]
            [HarmonyPrefix]
            private static bool AddAtSlot(Inventory __instance, ItemDrop.ItemData item, bool skipValidPositionCheck, ref bool __result)
            {
                if (skipValidPositionCheck || !Refuse(__instance, item)) return true;
                __result = false;
                return false;
            }

            [HarmonyPatch(typeof(Inventory), "MoveItemToThis", typeof(Inventory), typeof(ItemDrop.ItemData))]
            [HarmonyPrefix]
            private static bool Move(Inventory __instance, ItemDrop.ItemData item) { return !Refuse(__instance, item); }

            [HarmonyPatch(typeof(Inventory), "MoveItemToThis", typeof(Inventory), typeof(ItemDrop.ItemData), typeof(int), typeof(int), typeof(int))]
            [HarmonyPrefix]
            private static bool MoveToSlot(Inventory __instance, ItemDrop.ItemData item, ref bool __result)
            {
                if (!Refuse(__instance, item)) return true;
                __result = false;
                return false;
            }

            // Dragging one item onto a different one swaps them. The game takes the dragged item out of its bag before
            // it puts it in the other, so a refusal halfway would destroy it. Check both halves before anything moves.
            [HarmonyPatch(typeof(InventoryGrid), nameof(InventoryGrid.DropItem))]
            [HarmonyPrefix]
            private static bool Swap(InventoryGrid __instance, Inventory fromInventory, ItemDrop.ItemData item, Vector2i pos, ref bool __result)
            {
                Inventory to = __instance.GetInventory();
                if (to == null || item == null || to == fromInventory) return true;
                ItemDrop.ItemData other = to.GetItemAt(pos.x, pos.y);
                bool swaps = other != null && other.m_shared.m_name != item.m_shared.m_name;
                if (!Refuse(to, item) && !(swaps && Refuse(fromInventory, other))) return true;
                __result = false;
                return false;
            }
        }
    }
}
