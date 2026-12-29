using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // [CraftFromChests]: crafting and building also use the materials in storage nearby. Started from Realms Reforged.
    //
    // In the game: wood in a chest near the workbench counts as if you carried it. Your bag is used first, then the
    // closest chest. Anything built by a player that opens like a chest joins in, so new storage pieces need no code here.
    //
    // How it works: the game asks your bag two things. "How many do you have?" (Inventory.CountItems) and "take this
    // many out" (Inventory.RemoveItem). We answer the first with bag + chests, and for the second we take what the bag
    // is short of from the chests. But the game asks your bag the same things in other places, such as when you sell
    // to a trader, so we only do it while one of the crafting or building functions below is running (_now).
    [Feature(780)]
    internal static class CraftFromChests
    {
        private const string Section = "CraftFromChests";

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<float> Range;
        internal static ConfigEntry<bool> ForCrafting;
        internal static ConfigEntry<bool> ForBuilding;
        internal static ConfigEntry<bool> CartsAndShips;
        internal static ConfigEntry<bool> KeepGear;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true, "Crafting and building can use materials from chests nearby.");
            Range = config.Bind(Section, "Range", 20f,
                new ConfigDescription("How far away (m) chests are used, measured from the crafting station, or from you when you " +
                    "build or craft by hand.", new AcceptableValueRange<float>(1f, 60f)));
            ForCrafting = config.Bind(Section, "ForCrafting", true, "Use chests when crafting, cooking at a cauldron, upgrading and reforging.");
            ForBuilding = config.Bind(Section, "ForBuilding", true, "Use chests when building with the hammer, and with the hoe and cultivator.");
            CartsAndShips = config.Bind(Section, "CartsAndShips", true, "Use the storage of carts and ships too.");
            KeepGear = config.Bind(Section, "KeepGear", true,
                "Some recipes use up a weapon or piece of armour. On: gear in chests is left alone, so you have to carry the one " +
                "you want to use. Off: the first matching one in the closest chest can be taken.");
            if (!Enabled.Value) return;
            foreach (string other in new[] { "Azumatt.AzuCraftyBoxes", "aedenthorn.CraftFromContainers", "kg.ItemStacksStacks.CraftFromContainers" })
                if (Chainloader.PluginInfos.ContainsKey(other))
                {
                    Plugin.Log.LogWarning("CraftFromChests stays off, because another mod already does this: " + other);
                    return;
                }

            ChestHelper.EnsurePatched();
            Plugin.Harmony.PatchAll(typeof(CraftingPatch));
            Plugin.Harmony.PatchAll(typeof(BuildingPatch));
            Plugin.Harmony.PatchAll(typeof(OtherPatches));
            Plugin.Harmony.PatchAll(typeof(BagPatches));
        }

        // ---------------------------------------------------------------- what is in the chests

        private enum Job { None, Crafting, Building }

        // The materials around one place: the station you craft at, or you when building.
        private class Stock
        {
            private class Pile { public int Total; public bool Cheated; public readonly Dictionary<int, int> ByQuality = new Dictionary<int, int>(); }

            // Which chests are around is looked up again every 2 seconds, or after moving 6 m. The search goes 6 m wider
            // than the range so that nothing is missed in between.
            private const float Margin = 6f, Refresh = 2f;
            private readonly List<Container> _area = new List<Container>();
            private Vector3 _areaCentre;
            private float _areaRange = -1f, _areaTime = -999f;
            private bool _areaVehicles;

            internal readonly List<Container> Chests = new List<Container>();   // usable right now, closest first
            private readonly Dictionary<string, Pile> _piles = new Dictionary<string, Pile>();
            private int _frame = -1;

            // The crafting window asks for the same counts many times a frame, so everything is counted once per frame.
            internal void Update(Vector3 centre)
            {
                if (_frame == Time.frameCount) return;
                _frame = Time.frameCount;

                float range = Range.Value;
                if (range != _areaRange || CartsAndShips.Value != _areaVehicles || Time.time - _areaTime >= Refresh ||
                    (centre - _areaCentre).sqrMagnitude > Margin * Margin)
                {
                    _areaCentre = centre;
                    _areaRange = range;
                    _areaVehicles = CartsAndShips.Value;
                    _areaTime = Time.time;
                    _area.Clear();
                    _area.AddRange(ChestHelper.PlayerChestsNear(centre, range + Margin, _areaVehicles));
                }

                Chests.Clear();
                foreach (Pile pile in _piles.Values) { pile.Total = 0; pile.Cheated = false; pile.ByQuality.Clear(); }
                foreach (Container c in _area)
                {
                    if (!ChestHelper.Usable(c) || (c.transform.position - centre).sqrMagnitude > range * range) continue;
                    // Asked every time, not with the search above: a ward can be switched on at any moment.
                    if (!ChestHelper.MayOpen(c)) continue;
                    Chests.Add(c);
                    foreach (ItemDrop.ItemData item in c.GetInventory().GetAllItems())
                    {
                        if (!Usable(item)) continue;
                        Pile pile;
                        if (!_piles.TryGetValue(item.m_shared.m_name, out pile)) _piles[item.m_shared.m_name] = pile = new Pile();
                        int same;
                        pile.ByQuality.TryGetValue(item.m_quality, out same);
                        pile.ByQuality[item.m_quality] = same + item.m_stack;
                        pile.Total += item.m_stack;
                        pile.Cheated |= item.m_cheated;
                    }
                }
            }

            // The same rule as the game's own count, plus KeepGear. Only gear wears out, so that tells it apart.
            private static bool Usable(ItemDrop.ItemData item)
            {
                return item.m_worldLevel >= Game.m_worldLevel && !(KeepGear.Value && item.m_shared.m_useDurability);
            }

            // quality below 0 means any
            internal int Count(string name, int quality)
            {
                Pile pile;
                if (name == null || !_piles.TryGetValue(name, out pile)) return 0;
                if (quality < 0) return pile.Total;
                int n;
                pile.ByQuality.TryGetValue(quality, out n);
                return n;
            }

            internal bool Cheated(string name)
            {
                Pile pile;
                return _piles.TryGetValue(name, out pile) && pile.Cheated;
            }

            internal ItemDrop.ItemData Find(string name, int quality)
            {
                foreach (Container c in Chests)
                {
                    ItemDrop.ItemData item = c.GetInventory().GetItem(name, quality);
                    if (item != null && Usable(item)) return item;
                }
                return null;
            }

            // Takes them out, closest chest first. Returns how many it got.
            internal int Take(string name, int amount, int quality)
            {
                int left = Mathf.Min(amount, Count(name, quality));
                int taken = 0;
                foreach (Container c in Chests)
                {
                    if (left <= 0) break;
                    int n = Mathf.Min(left, c.GetInventory().CountItems(name, quality));
                    if (n <= 0) continue;
                    c.GetInventory().RemoveItem(name, n, quality);   // the chest saves itself when its contents change
                    left -= n;
                    taken += n;
                }
                CraftStock._frame = BuildStock._frame = -1;   // both may use these chests, so count again
                return taken;
            }
        }

        private static readonly Stock CraftStock = new Stock(), BuildStock = new Stock();

        // The chests for the job the game is doing, or null when they don't count.
        private static Stock StockFor(Job job)
        {
            Player player = Player.m_localPlayer;
            if (job == Job.None || player == null || !Enabled.Value) return null;
            if (job == Job.Building)
            {
                if (!ForBuilding.Value) return null;
                BuildStock.Update(player.transform.position);
                return BuildStock;
            }
            if (!ForCrafting.Value) return null;
            CraftingStation station = player.GetCurrentCraftingStation();
            CraftStock.Update(station != null ? station.transform.position : player.transform.position);
            return CraftStock;
        }

        // ---------------------------------------------------------------- when chests count

        private static Job _now;               // counting your bag includes chests
        private static bool _bagOnly;          // except for this one question
        private static bool _finishing;        // the game is making the item: taking from your bag includes chests
        private static int _quality, _times;   // what it is making

        // Our own tables (Reforging Station) count and pay through Materials.
        private static Job Now
        {
            get { return _bagOnly ? Job.None : _now == Job.None && Materials.Counting > 0 ? Job.Crafting : _now; }
        }

        private static bool IsMe(Player player) { return player != null && player == Player.m_localPlayer; }

        private static bool IsMyBag(Inventory bag)
        {
            Player player = Player.m_localPlayer;
            return player != null && bag == player.GetInventory();
        }

        // In all of these the finalizer puts things back, also when the game's function fails halfway.
        [HarmonyPatch]
        private static class CraftingPatch
        {
            private static IEnumerable<MethodBase> TargetMethods()
            {
                yield return AccessTools.Method(typeof(Player), "HaveRequirements", new[] { typeof(Recipe), typeof(bool), typeof(int), typeof(int) });
                yield return AccessTools.Method(typeof(Player), "GetFirstRequiredItem");
            }

            private static void Prefix(Player __instance, out Job __state)
            {
                __state = _now;
                if (IsMe(__instance)) _now = Job.Crafting;
            }

            private static void Finalizer(Job __state) { _now = __state; }
        }

        // The last two are here for EasyPlanting: it counts the seeds for a whole grid right after them.
        [HarmonyPatch]
        private static class BuildingPatch
        {
            private static IEnumerable<MethodBase> TargetMethods()
            {
                yield return AccessTools.Method(typeof(Player), "HaveRequirements", new[] { typeof(Piece), typeof(Player.RequirementMode) });
                yield return AccessTools.Method(typeof(Player), "TryPlacePiece");
                yield return AccessTools.Method(typeof(Player), "UpdatePlacementGhost");
            }

            private static void Prefix(Player __instance, out Job __state)
            {
                __state = _now;
                if (IsMe(__instance)) _now = Job.Building;
            }

            private static void Finalizer(Job __state) { _now = __state; }
        }

        [HarmonyPatch]
        private static class OtherPatches
        {
            private static readonly AccessTools.FieldRef<InventoryGui, ItemDrop.ItemData> UpgradeItem =
                AccessTools.FieldRefAccess<InventoryGui, ItemDrop.ItemData>("m_craftUpgradeItem");
            private static readonly AccessTools.FieldRef<InventoryGui, bool> MultiCrafting =
                AccessTools.FieldRefAccess<InventoryGui, bool>("m_multiCrafting");

            // Taking the materials, for a crafted item or for a building piece.
            [HarmonyPatch(typeof(Player), "ConsumeResources")]
            [HarmonyPrefix]
            private static void BeforePaying(Player __instance, out Job __state)
            {
                __state = _now;
                if (IsMe(__instance)) _now = _finishing ? Job.Crafting : Job.Building;
            }

            [HarmonyPatch(typeof(Player), "ConsumeResources")]
            [HarmonyFinalizer]
            private static void AfterPaying(Job __state) { _now = __state; }

            // One material in the list, which flashes red when you're short. The build menu uses this function too.
            [HarmonyPatch(typeof(InventoryGui), "SetupRequirement")]
            [HarmonyPrefix]
            private static void BeforeDrawing(Transform elementRoot, Player player, out Job __state)
            {
                __state = _now;
                if (!IsMe(player)) return;
                InventoryGui gui = InventoryGui.instance;
                _now = gui != null && elementRoot.IsChildOf(gui.transform) ? Job.Crafting : Job.Building;
            }

            [HarmonyPatch(typeof(InventoryGui), "SetupRequirement")]
            [HarmonyFinalizer]
            private static void AfterDrawing(Job __state) { _now = __state; }

            // The bar is full and the item gets made. _now is left alone here, because CraftSeveral counts the bag
            // around this function to see whether the item arrived.
            [HarmonyPatch(typeof(InventoryGui), "DoCrafting")]
            [HarmonyPrefix]
            private static void BeforeMaking(InventoryGui __instance, Player player)
            {
                _finishing = IsMe(player);
                ItemDrop.ItemData old = UpgradeItem(__instance);
                _quality = old == null ? 1 : old.m_quality + 1;
                _times = MultiCrafting(__instance) ? __instance.m_multiCraftAmount : 1;
            }

            [HarmonyPatch(typeof(InventoryGui), "DoCrafting")]
            [HarmonyFinalizer]
            private static void AfterMaking() { _finishing = false; }
        }

        // ---------------------------------------------------------------- what the bag answers

        [HarmonyPatch]
        private static class BagPatches
        {
            [HarmonyPatch(typeof(Inventory), "CountItems", typeof(string), typeof(int), typeof(bool))]
            [HarmonyPostfix]
            private static void Count(Inventory __instance, string name, int quality, ref int __result)
            {
                if (Now == Job.None || !IsMyBag(__instance)) return;
                Stock stock = StockFor(Now);
                if (stock != null) __result += stock.Count(name, quality);
            }

            // Used when the build menu hides pieces you have nothing for.
            [HarmonyPatch(typeof(Inventory), "HaveItem", typeof(string), typeof(bool))]
            [HarmonyPostfix]
            private static void Have(Inventory __instance, string name, ref bool __result)
            {
                if (__result || Now == Job.None || !IsMyBag(__instance)) return;
                Stock stock = StockFor(Now);
                if (stock != null) __result = stock.Count(name, -1) > 0;
            }

            // Recipes that need only one of their materials (any fish, for example) ask for the item itself.
            [HarmonyPatch(typeof(Inventory), "GetItem", typeof(string), typeof(int), typeof(bool))]
            [HarmonyPostfix]
            private static void Get(Inventory __instance, string name, int quality, bool isPrefabName, ref ItemDrop.ItemData __result)
            {
                if (__result != null || isPrefabName || Now == Job.None || !IsMyBag(__instance)) return;
                Stock stock = StockFor(Now);
                if (stock != null) __result = stock.Find(name, quality);
            }

            // Take what the bag is short of from the chests, and let the game take the rest from the bag.
            [HarmonyPatch(typeof(Inventory), "RemoveItem", typeof(string), typeof(int), typeof(int), typeof(bool))]
            [HarmonyPrefix]
            private static void Remove(Inventory __instance, string name, ref int amount, int itemQuality)
            {
                Job job = _finishing ? Job.Crafting : Now;
                if (job == Job.None || amount <= 0 || !IsMyBag(__instance)) return;
                int shortBy = amount - InBag(__instance, name, itemQuality);
                if (shortBy <= 0) return;
                Stock stock = StockFor(job);
                if (stock != null) amount -= stock.Take(name, shortBy, itemQuality);
            }

            // The game marks things made from cheated materials. Keep that right when those come from a chest.
            [HarmonyPatch(typeof(Inventory), "ItemCheated", typeof(Piece.Requirement[]), typeof(int), typeof(bool))]
            [HarmonyPostfix]
            private static void Cheated(Inventory __instance, Piece.Requirement[] resources, ref bool __result)
            {
                Job job = _finishing ? Job.Crafting : Now;
                if (__result || job == Job.None || !IsMyBag(__instance)) return;
                Stock stock = StockFor(job);
                if (stock == null) return;
                foreach (Piece.Requirement r in resources)
                {
                    if (r.m_resItem == null) continue;
                    string name = r.m_resItem.m_itemData.m_shared.m_name;
                    int need = job == Job.Crafting ? r.GetAmount(_quality) * _times : r.GetAmount(0);
                    if (!stock.Cheated(name) || InBag(__instance, name, -1) >= need) continue;
                    __result = true;
                    return;
                }
            }

            // What you really carry.
            private static int InBag(Inventory bag, string name, int quality)
            {
                _bagOnly = true;
                try { return bag.CountItems(name, quality); }
                finally { _bagOnly = false; }
            }
        }
    }
}
