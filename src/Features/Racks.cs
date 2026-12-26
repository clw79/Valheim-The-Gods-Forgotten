using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: the Ore Rack and the Ingot Rack. Started from the racks in Realms Reforged.
    //  - The Ore Rack holds ore and scrap, and puts it into the 4 closest smelters or blast furnaces by itself.
    //  - The Ingot Rack takes in the bars that the 3 closest smelters or blast furnaces make.
    //  - Both show what they hold: the fuller the rack, the more ore or bars you see on it.
    // Each opens like a chest with normal piles, so sorting and crafting from chests ([CraftFromChests]) work with them.
    //
    // The code is in three files:
    //  - Racks.cs (this one): settings, and the rule for what may go in.
    //  - Racks.Stations.cs: what smelters and blast furnaces do when a rack is near.
    //  - RackBox.cs: the script on every rack (the ore or bars you see, and the link lines).
    // Making the pieces and putting them on the hammer is in Shared/ChestPiece.cs.
    [Feature(820)]
    internal static partial class Racks
    {
        // The settings and rules of one of the two racks.
        internal class Rack
        {
            internal ConfigEntry<bool> Enabled, AutoWork, OnlyItsOwn, ShowContents, ShowAmounts;
            internal ConfigEntry<float> LinkRange;
            internal ConfigEntry<int> MaxStations;
            internal ConfigEntry<string> AlsoAccepts;
            internal string Refusal;
            internal ChestPiece Piece;

            internal readonly List<RackBox> Boxes = new List<RackBox>();
            // Names (such as $item_copperore) learned from the smelters themselves, so ore from game updates and other
            // mods works too.
            internal readonly HashSet<string> Learned = new HashSet<string>();

            private string _extraText;
            private readonly HashSet<string> _extra = new HashSet<string>();

            internal bool Works { get { return Enabled.Value && AutoWork.Value; } }

            internal bool Accepts(ItemDrop.ItemData item)
            {
                return Learned.Contains(item.m_shared.m_name) || Extra().Contains(item.m_shared.m_name);
            }

            // AlsoAccepts has names like "Bronze". Items are compared by names like "$item_bronze".
            private HashSet<string> Extra()
            {
                string text = AlsoAccepts.Value ?? "";
                if (text == _extraText || ObjectDB.instance == null) return _extra;
                _extraText = text;
                _extra.Clear();
                foreach (string part in text.Split(','))
                {
                    if (part.Trim().Length == 0) continue;
                    GameObject item = ObjectDB.instance.GetItemPrefab(part.Trim());
                    ItemDrop drop = item != null ? item.GetComponent<ItemDrop>() : null;
                    if (drop != null) _extra.Add(drop.m_itemData.m_shared.m_name);
                    else Plugin.Log.LogWarning("Racks: '" + part.Trim() + "' in AlsoAccepts is not an item, left out.");
                }
                return _extra;
            }
        }

        internal static readonly Rack Ore = new Rack { Refusal = "Only ore and scrap go here" };
        internal static readonly Rack Ingots = new Rack { Refusal = "Only metal bars go here" };

        internal static ConfigEntry<string> HoverColor;

        internal static void Init(ConfigFile config)
        {
            const string ore = "OreRack", ingot = "IngotRack";
            var steel = new Color(0.20f, 0.25f, 0.32f);

            var orePiece = new ChestPiece
            {
                PrefabName = "TGF_piece_ore_rack", Bundle = "tgf_ore_rack", Model = "orerack", Icon = "OreRack_icon.png",
                Script = typeof(OreRackBox), FitModel = TurnAround,
                Description = "Bins for ore and scrap. Feeds the smelters and blast furnaces nearby.",
                Size = new Vector3(2.67f, 1.12f, 1.12f),
                Woods = new Dictionary<string, float> { { "post", 0.85f }, { "shelf", 1f }, { "bin", 0.7f } },
                Plains = new Dictionary<string, Color> { { "hole", new Color(0.10f, 0.07f, 0.05f) }, { "iron", steel } },
            };
            BindPiece(config, ore, "Ore Rack", "Wood:20,BronzeNails:6", Ore, orePiece);
            Ore.AutoWork = config.Bind(ore, "FeedSmelters", true,
                "Smelters and blast furnaces in range take their ore from the rack by themselves, the top left slot first.");
            BindRules(config, ore, 4, "feeds", "", Ore);
            Ore.OnlyItsOwn = config.Bind(ore, "OreOnly", true, "The rack only takes what a smelter or blast furnace can melt.");

            var ingotPiece = new ChestPiece
            {
                PrefabName = "TGF_piece_ingot_rack", Bundle = "tgf_ingot_rack", Model = "ingotrack", Icon = "IngotRack_icon.png",
                Script = typeof(IngotRackBox), FitModel = FitIngotRack,
                Description = "Shelves for metal bars. Takes in the bars that smelters and blast furnaces nearby make.",
                Size = new Vector3(1.46f, 2.31f, 0.86f),
                Woods = new Dictionary<string, float> { { "post", 0.78f }, { "shelf", 0.95f } },
                Plains = new Dictionary<string, Color> { { "iron", steel } },
            };
            BindPiece(config, ingot, "Ingot Rack", "Wood:20,BronzeNails:8", Ingots, ingotPiece);
            Ingots.AutoWork = config.Bind(ingot, "CollectBars", true,
                "Bars made by smelters and blast furnaces in range go straight onto the rack. They drop as usual when it is full.");
            BindRules(config, ingot, 3, "collects from", "Bronze", Ingots);
            Ingots.OnlyItsOwn = config.Bind(ingot, "BarsOnly", true,
                "The rack only takes metal bars: what smelters and blast furnaces make, and the items in AlsoAccepts.");

            HoverColor = config.Bind(ore, "HoverColor", "#78DBFF",
                "Colour of the Ore Rack and Ingot Rack lines you see when looking at a rack or smelter: a colour code, or a name such as orange.");

            orePiece.Register();
            ingotPiece.Register();
            Plugin.Harmony.PatchAll(typeof(StationPatches));
            Plugin.Harmony.PatchAll(typeof(RulePatches));
        }

        // The models were made with their front the other way round than our first racks. Turned around, racks that were
        // built before the models changed keep facing the same way.
        private static void TurnAround(Transform model) { model.localRotation = Quaternion.Euler(0f, 180f, 0f); }

        private static void FitIngotRack(Transform model)
        {
            TurnAround(model);
            // Each steel band is wrapped around the two uprights, but its collision box runs right across the shelf.
            // Make it two boxes, one around each upright.
            foreach (Transform part in model)
            {
                if (!part.name.StartsWith("Collider_SteelBand")) continue;
                var left = part.GetComponent<BoxCollider>();
                var right = part.gameObject.AddComponent<BoxCollider>();
                left.size = right.size = new Vector3(0.195f, left.size.y, left.size.z);
                left.center = new Vector3(-0.61f, 0f, 0f);
                right.center = new Vector3(0.61f, 0f, 0f);
            }
            // The shelves are open at the back and the bars have no collision, so you would look straight through the
            // rack. This box lets you aim at the bars. The layer is the one the game uses for plants: you can aim at it,
            // but it isn't solid.
            var aim = new GameObject("Aim") { layer = LayerMask.NameToLayer("piece_nonsolid") };
            aim.transform.SetParent(model, false);
            var box = aim.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, 1.25f, 0.04f);
            box.size = new Vector3(1f, 1.74f, 0.6f);
        }

        private static void BindPiece(ConfigFile config, string section, string name, string recipe, Rack rack, ChestPiece piece)
        {
            rack.Piece = piece;
            rack.Enabled = piece.Enabled = config.Bind(section, "Enabled", true,
                "Turn the " + name + " on or off. When off it leaves the hammer, and racks you already built stay as plain chests.");
            piece.Name = config.Bind(section, "Name", name, "The name shown in the game. Needs a restart.");
            piece.Width = config.Bind(section, "Width", 6,
                new ConfigDescription("Slots across. Needs a restart. Racks you already built can grow, but never shrink, so nothing is lost.",
                    new AcceptableValueRange<int>(1, 8)));
            piece.Height = config.Bind(section, "Height", 4,
                new ConfigDescription("Rows of slots. Needs a restart. Racks you already built can grow, but never shrink.",
                    new AcceptableValueRange<int>(1, 8)));
            piece.Recipe = config.Bind(section, "Recipe", recipe, "What it costs to build, as Item:Amount with commas between them.");
        }

        private static void BindRules(ConfigFile config, string section, int stations, string verb, string also, Rack rack)
        {
            rack.MaxStations = config.Bind(section, "MaxSmelters", stations,
                new ConfigDescription("How many smelters and blast furnaces (the closest in range) one rack " + verb + ".",
                    new AcceptableValueRange<int>(1, 20)));
            rack.LinkRange = config.Bind(section, "LinkRange", 8f,
                new ConfigDescription("How close (m) a smelter or blast furnace must be to the rack.", new AcceptableValueRange<float>(1f, 20f)));
            rack.AlsoAccepts = config.Bind(section, "AlsoAccepts", also, "More items the rack takes, by their game names with commas between them.");
            rack.ShowContents = config.Bind(section, "ShowContents", true, "Show what is stored on the rack. A half full rack looks half full.");
            rack.ShowAmounts = config.Bind(section, "ShowAmounts", true, "List what is stored when you look at the rack.");
        }

        internal static string Colored(string text) { return "<color=" + HoverColor.Value.Trim() + ">" + text + "</color>"; }

        // One warning per kind of problem, so an error that repeats every second doesn't flood the log.
        private static readonly HashSet<string> Warned = new HashSet<string>();
        internal static void Warn(string what, Exception ex)
        {
            if (Warned.Add(what)) Plugin.Log.LogWarning("Racks: " + what + " failed (shown once).\n" + ex);
        }

        // ---------------------------------------------------------------- what may go in

        // The inventories that belong to placed racks. RackBox adds and removes them.
        internal static readonly Dictionary<Inventory, Rack> RackOf = new Dictionary<Inventory, Rack>();
        private static float _nextMessage;

        private static bool Refuses(Inventory inventory, ItemDrop.ItemData item)
        {
            Rack rack;
            if (inventory == null || item == null || !RackOf.TryGetValue(inventory, out rack)) return false;
            return rack.Enabled.Value && rack.OnlyItsOwn.Value && !rack.Accepts(item);
        }

        // The same, and tells the player why when they have a window open.
        private static bool Refuse(Inventory inventory, ItemDrop.ItemData item)
        {
            if (!Refuses(inventory, item)) return false;
            if (Player.m_localPlayer != null && Time.time >= _nextMessage && InventoryGui.IsVisible())
            {
                _nextMessage = Time.time + 1f;
                Player.m_localPlayer.Message(MessageHud.MessageType.Center, RackOf[inventory].Refusal);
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
