using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: a brick charcoal kiln, and a wood rack that feeds it.
    //  - The kiln works exactly like the game's own charcoal kiln (it is a copy of it) and has our model.
    //  - The rack holds 500 wood, and picks up wood you throw on the ground in front of it. It puts that into one kiln, the closest in range, by itself. Up to 2 racks can feed the
    //    same kiln. The logs you see on it show how full it is.
    //  - The rack feeds the game's own charcoal kiln too.
    // The models were made by ChatGPT and Codex (workshop issues 18 and 54). The wood on the rack is the game's own.
    //
    // The code is in five files:
    //  - CharcoalKiln.cs (this one): settings, and the rule for what may go in a rack.
    //  - CharcoalKiln.Pieces.cs: making the two pieces and putting them on the hammer.
    //  - CharcoalKiln.Feeding.cs: which rack feeds which kiln, and moving the wood.
    //  - CharcoalKiln.Pickup.cs: picking up wood thrown in front of a rack.
    //  - WoodRackBox.cs: the script on every rack (the logs you see, and the link line).
    [Feature(930)]
    internal static partial class CharcoalKiln
    {
        private const string KilnSection = "CharcoalKiln", RackSection = "WoodRack";

        internal static ConfigEntry<bool> KilnEnabled, RackEnabled, FeedKilns, FeedGameKiln, WoodOnly, ShowLogs, PickUpThrown, OnlyThrown, PickUpMessage;
        internal static ConfigEntry<string> KilnName, KilnRecipe, RackName, RackRecipe, Accepts, HoverColor;
        internal static ConfigEntry<int> MaxWood, RacksPerKiln;
        internal static ConfigEntry<float> FireLight, StoneShine, LinkRange, PickUpDelay, PickUpRange;

        internal static bool Feeds { get { return RackEnabled.Value && FeedKilns.Value; } }

        internal static void Init(ConfigFile config)
        {
            KilnEnabled = config.Bind(KilnSection, "Enabled", true,
                "Turn the brick kiln on or off. When off it leaves the hammer. Kilns you already built keep working.");
            KilnName = config.Bind(KilnSection, "Name", "Brick Kiln", "The name shown in the game. Needs a restart.");
            KilnRecipe = config.Bind(KilnSection, "Recipe", "Stone:20,SurtlingCore:5",
                "What it costs to build, as Item:Amount with commas between them. The default is the same as the game's charcoal kiln.");
            FireLight = config.Bind(KilnSection, "FireLight", 0.5f,
                new ConfigDescription("How bright the light of its fire is: 1 is as bright as the game's own kiln, 0 is no light. Needs a restart.",
                    new AcceptableValueRange<float>(0f, 2f)));
            StoneShine = config.Bind(KilnSection, "StoneShine", 0.05f,
                new ConfigDescription("How shiny its stones are: 0 is dull, 1 is like a mirror. The game's stone walls are 0.15. Needs a restart.",
                    new AcceptableValueRange<float>(0f, 1f)));

            RackEnabled = config.Bind(RackSection, "Enabled", true,
                "Turn the wood rack on or off. When off it leaves the hammer, and racks you already built stay as plain chests.");
            RackName = config.Bind(RackSection, "Name", "Wood Rack", "The name shown in the game. Needs a restart.");
            RackRecipe = config.Bind(RackSection, "Recipe", "Wood:20", "What it costs to build, as Item:Amount with commas between them.");
            MaxWood = config.Bind(RackSection, "MaxWood", 500,
                new ConfigDescription("How much wood a rack holds, rounded up to full piles (50 wood each), and above 8 piles to rows of the same length. " +
                    "Needs a restart. Racks you already built can grow, but never shrink, so nothing is lost.",
                    new AcceptableValueRange<int>(1, 1600)));
            FeedKilns = config.Bind(RackSection, "FeedKilns", true, "A kiln in range takes its wood from the rack by itself.");
            FeedGameKiln = config.Bind(RackSection, "FeedGameKiln", true, "Racks also feed the game's own charcoal kiln, not only the brick one.");
            LinkRange = config.Bind(RackSection, "LinkRange", 8f,
                new ConfigDescription("How close (m) a kiln must be to the rack. A rack feeds only one kiln: the closest.",
                    new AcceptableValueRange<float>(1f, 20f)));
            RacksPerKiln = config.Bind(RackSection, "MaxRacksPerKiln", 2,
                new ConfigDescription("How many racks (the closest) can feed the same kiln.", new AcceptableValueRange<int>(1, 10)));
            Accepts = config.Bind(RackSection, "Accepts", "Wood",
                "What the rack takes and feeds to the kiln, by game names with commas between them. A kiln also burns FineWood and RoundLog " +
                "(core wood). They are left out so good wood isn't burned by accident.");
            WoodOnly = config.Bind(RackSection, "WoodOnly", true, "The rack only takes what is in Accepts.");
            PickUpThrown = config.Bind(RackSection, "PickUpThrown", true, "Wood you throw on the ground in front of a rack goes onto it by itself.");
            PickUpDelay = config.Bind(RackSection, "PickUpDelay", 2f,
                new ConfigDescription("Seconds before a rack takes wood from the ground.", new AcceptableValueRange<float>(0f, 60f)));
            PickUpRange = config.Bind(RackSection, "PickUpRange", 4f,
                new ConfigDescription("How far (m) in front of the rack the wood may lie.", new AcceptableValueRange<float>(1f, 15f)));
            OnlyThrown = config.Bind(RackSection, "OnlyThrown", true,
                "Only take wood that a player threw down. Off: also wood from trees and any other wood lying in front of the rack.");
            PickUpMessage = config.Bind(RackSection, "PickUpMessage", true,
                "Show a small message at the top left when a rack near you takes wood from the ground.");
            ShowLogs = config.Bind(RackSection, "ShowLogs", true, "The logs on the rack show how full it is. When off, the rack always looks empty.");
            HoverColor = config.Bind(RackSection, "HoverColor", "#78DBFF",
                "Colour of the wood rack lines you see when looking at a rack or kiln: a colour code, or a name such as orange.");

            foreach (Built piece in Pieces)
            {
                Built p = piece;
                p.Enabled.SettingChanged += (s, e) => UpdateHammer(p);
                p.Recipe.SettingChanged += (s, e) => UpdateHammer(p);
            }
            Plugin.Harmony.PatchAll(typeof(PiecePatches));
            Plugin.Harmony.PatchAll(typeof(FeedPatches));
            Plugin.Harmony.PatchAll(typeof(RulePatches));
            Plugin.Harmony.PatchAll(typeof(ThrowPatch));
        }

        internal static string Colored(string text) { return "<color=" + HoverColor.Value.Trim() + ">" + text + "</color>"; }

        // One warning per kind of problem, so an error that repeats every second doesn't flood the log.
        private static readonly HashSet<string> Warned = new HashSet<string>();
        internal static void Warn(string what, Exception ex)
        {
            if (Warned.Add(what)) Plugin.Log.LogWarning("CharcoalKiln: " + what + " failed (shown once).\n" + ex);
        }

        // ---------------------------------------------------------------- what may go in a rack

        // The inventories that belong to placed racks. WoodRackBox adds and removes them.
        internal static readonly HashSet<Inventory> RackInventories = new HashSet<Inventory>();
        private static float _nextMessage;

        private static string _acceptsText;
        private static readonly HashSet<string> AcceptedNames = new HashSet<string>();

        // Accepts has names like "Wood". Items are compared by names like "$item_wood".
        internal static bool IsAccepted(ItemDrop.ItemData item)
        {
            string text = Accepts.Value ?? "";
            if (text != _acceptsText && ObjectDB.instance != null)
            {
                _acceptsText = text;
                AcceptedNames.Clear();
                foreach (string part in text.Split(','))
                {
                    if (part.Trim().Length == 0) continue;
                    GameObject prefab = ObjectDB.instance.GetItemPrefab(part.Trim());
                    ItemDrop drop = prefab != null ? prefab.GetComponent<ItemDrop>() : null;
                    if (drop != null) AcceptedNames.Add(drop.m_itemData.m_shared.m_name);
                    else Plugin.Log.LogWarning("CharcoalKiln: '" + part.Trim() + "' in [WoodRack] Accepts is not an item, left out.");
                }
            }
            return AcceptedNames.Contains(item.m_shared.m_name);
        }

        private static bool Refuses(Inventory inventory, ItemDrop.ItemData item)
        {
            return inventory != null && item != null && RackInventories.Contains(inventory)
                && RackEnabled.Value && WoodOnly.Value && !IsAccepted(item);
        }

        // The same, and tells the player why when they have a window open.
        private static bool Refuse(Inventory inventory, ItemDrop.ItemData item)
        {
            if (!Refuses(inventory, item)) return false;
            if (Player.m_localPlayer != null && Time.time >= _nextMessage && InventoryGui.IsVisible())
            {
                _nextMessage = Time.time + 1f;
                Player.m_localPlayer.Message(MessageHud.MessageType.Center, "Only wood for the kiln goes here");
            }
            return true;
        }

        // Every way an item can get into an inventory. Returning false from a prefix skips the game's own function.
        [HarmonyPatch]
        private static class RulePatches
        {
            // "Is there room?" Other features ask this first, and then look for another chest.
            [HarmonyPatch(typeof(Inventory), "CanAddItem", typeof(ItemDrop.ItemData), typeof(int))]
            [HarmonyPostfix]
            private static void Room(Inventory __instance, ItemDrop.ItemData item, ref bool __result)
            {
                if (__result && Refuses(__instance, item)) __result = false;
            }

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
            // refuse there: it would delete what was put in while the rule was off.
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
