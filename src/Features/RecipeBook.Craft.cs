using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Recipe Book, part 4: crafting from an item's page.
    //
    // In the game: the page of something you can craft has a Craft button and an amount. The rules are the game's own: you
    // have unlocked it, you have the materials, and the right station of the right level is there, with its roof and fire.
    // The one difference is that you don't have to walk up to the station: near it is enough (StationRange).
    //
    // How it works: the game makes an item in InventoryGui.DoCrafting. That reads which recipe to make from a few fields of
    // the crafting window, and which station you are at from the player. When our bar is full we fill those in, let the
    // game make one item, and put everything back. So the skill, bonus items, statistics, and our own features that join in
    // there (quality tiers, materials from chests and from the backpack) all work as they do at the station.
    internal static partial class RecipeBook
    {
        private static readonly AccessTools.FieldRef<Player, CraftingStation> AtStation =
            AccessTools.FieldRefAccess<Player, CraftingStation>("m_currentStation");
        private static readonly AccessTools.FieldRef<InventoryGui, Recipe> GameRecipe =
            AccessTools.FieldRefAccess<InventoryGui, Recipe>("m_craftRecipe");
        private static readonly AccessTools.FieldRef<InventoryGui, ItemDrop.ItemData> GameUpgrade =
            AccessTools.FieldRefAccess<InventoryGui, ItemDrop.ItemData>("m_craftUpgradeItem");
        private static readonly AccessTools.FieldRef<InventoryGui, int> GameVariant =
            AccessTools.FieldRefAccess<InventoryGui, int>("m_craftVariant");
        private static readonly AccessTools.FieldRef<InventoryGui, bool> GameSeveral =
            AccessTools.FieldRefAccess<InventoryGui, bool>("m_multiCrafting");
        private static readonly AccessTools.FieldRef<InventoryGui, float> GameTimer =
            AccessTools.FieldRefAccess<InventoryGui, float>("m_craftTimer");
        private static readonly Action<InventoryGui, Player> DoCrafting =
            AccessTools.MethodDelegate<Action<InventoryGui, Player>>(AccessTools.Method(typeof(InventoryGui), "DoCrafting"));
        private static readonly Action<InventoryGui, bool> RedrawCrafting =
            AccessTools.MethodDelegate<Action<InventoryGui, bool>>(AccessTools.Method(typeof(InventoryGui), "UpdateCraftingPanel"));

        private static bool _asking;   // the game is answering a question for the book, or making its item
        private static bool _making;

        // ---------------------------------------------------------------- can you make it?

        internal static bool MayCraft(Recipe r) { return Crafting.Value && r != null && !r.m_noCraftOnlyUpgrade; }

        // How many you can make right now, at most MaxAmount. When it is 0, why says what is missing.
        internal static int Possible(Recipe r, out CraftingStation station, out string why)
        {
            station = null;
            why = "";
            Player player = Player.m_localPlayer;
            InventoryGui gui = InventoryGui.instance;
            if (player == null || gui == null) return 0;
            if (!player.IsRecipeKnown(r.m_item.m_itemData.m_shared.m_name) && !player.NoCostCheat() && !World(GlobalKeys.AllRecipesUnlocked))
            {
                why = "You haven't unlocked this yet.";
                return 0;
            }
            if (!StationFor(player, r, out station, out why)) return 0;
            CraftingStation at = station;
            int most = At(player, at, () => MostPossible(player, r, MaxAmount.Value));
            if (most > 0) return most;
            why = At(player, at, () => Affordable(player, r, 1)) ? "No room in your bag." : "You don't have the materials.";
            return 0;
        }

        private static readonly List<CraftingStation> Near = new List<CraftingStation>();

        // The closest station that is good enough. Null, with true, for things you make by hand.
        private static bool StationFor(Player player, Recipe r, out CraftingStation best, out string why)
        {
            best = null;
            why = "";
            CraftingStation need = r.GetRequiredStation(1);
            if (need == null) return true;
            int level = r.GetRequiredStationLevel(1), highest = 0;
            bool unusable = false;
            Near.Clear();
            Vector3 here = player.transform.position;
            CraftingStation.FindStationsInRange(need.m_name, here, StationRange.Value, Near);
            Near.Sort((a, b) => (a.transform.position - here).sqrMagnitude.CompareTo((b.transform.position - here).sqrMagnitude));
            foreach (CraftingStation s in Near)
            {
                int has = s.GetLevel();
                highest = Mathf.Max(highest, has);
                if (has < level) continue;
                if (!s.CheckUsable(player, false)) { unusable = true; continue; }
                best = s;
                return true;
            }
            if (!NeedStation.Value || player.NoCostCheat()) return true;
            string name = Shown(need.m_name);
            why = unusable ? name + ": needs a roof or a fire." :
                highest > 0 ? name + " is level " + highest + ", needs " + level + "." :
                "No " + name + " within " + Mathf.RoundToInt(StationRange.Value) + " m.";
            return false;
        }

        private static bool World(GlobalKeys key) { return ZoneSystem.instance != null && ZoneSystem.instance.GetGlobalKey(key); }

        // Runs something while the game believes you stand at this station.
        private static T At<T>(Player player, CraftingStation station, Func<T> run)
        {
            CraftingStation before = AtStation(player);
            bool asking = _asking;
            AtStation(player) = station;
            _asking = true;
            try { return run(); }
            finally
            {
                AtStation(player) = before;
                _asking = asking;
            }
        }

        // Materials for n of them. The same questions the game asks before it crafts.
        private static bool Affordable(Player player, Recipe r, int n)
        {
            bool free = player.NoCostCheat() || World(GlobalKeys.NoCraftCost);
            if (!free && !player.HaveRequirements(r, false, 1, n)) return false;
            int need, extra;
            // "Any one of these" recipes: the game's own count breaks when you have none of them.
            return !r.m_requireOnlyOneIngredient ||
                player.GetFirstRequiredItem(player.GetInventory(), r, 1, out need, out extra, n) != null;
        }

        private static bool CanMake(Player player, Recipe r, int n)
        {
            if (!Affordable(player, r, n)) return false;
            int need;
            ItemDrop.ItemData single;
            return player.GetInventory().CanAddItem(r.m_item.gameObject, r.GetAmount(1, out need, out single, n));
        }

        // Doubles until it no longer fits, then closes in on the exact number.
        private static int MostPossible(Player player, Recipe r, int cap)
        {
            if (!CanMake(player, r, 1)) return 0;
            int yes = 1, no = cap + 1;
            for (int n = 2; n <= cap; n *= 2)
            {
                if (CanMake(player, r, n)) yes = n;
                else { no = n; break; }
            }
            while (no - yes > 1)
            {
                int mid = (yes + no) / 2;
                if (CanMake(player, r, mid)) yes = mid; else no = mid;
            }
            return yes;
        }

        // ---------------------------------------------------------------- making them, one after another

        internal static Recipe Making { get; private set; }   // null when nothing is being made
        internal static int Done { get; private set; }
        internal static int Wanted { get; private set; }
        internal static float Progress { get { return Making != null ? Mathf.Clamp01(_time / _seconds) : 0f; } }

        // What the last run came to, for the line beside the button.
        internal static Recipe LastRecipe { get; private set; }
        internal static string LastResult { get; private set; }

        private static float _time, _seconds = 1f;
        private static int _misses;

        // The game's own crafting bar is running in the inventory behind the book.
        internal static bool GameIsCrafting
        {
            get { return InventoryGui.instance != null && InventoryGui.IsVisible() && GameTimer(InventoryGui.instance) >= 0f; }
        }

        internal static void StartCrafting(Recipe r, int amount)
        {
            if (Making != null || GameIsCrafting || amount < 1 || !MayCraft(r)) return;
            CraftingStation station;
            string why;
            if (Possible(r, out station, out why) < 1) return;
            Making = r;
            Wanted = amount;
            Done = _misses = 0;
            LastRecipe = null;
            BeginOne(r, station);
        }

        private static void BeginOne(Recipe r, CraftingStation station)
        {
            Player player = Player.m_localPlayer;
            _time = 0f;
            _seconds = SecondsPerItem.Value;
            // Your crafting skill makes it faster, as at the station.
            if (station != null && station.m_craftingSkill != Skills.SkillType.None)
                _seconds *= 1f - player.GetSkillFactor(station.m_craftingSkill) * InventoryGui.instance.m_craftDurationSkillMaxDecrease;
            _seconds = Mathf.Max(0.05f, _seconds);
            if (station != null) station.PokeInUse();
            EffectList sound = station != null ? station.m_craftItemEffects : InventoryGui.instance.m_craftItemEffects;
            if (sound != null) sound.Create(player.transform.position, Quaternion.identity);
        }

        // Every frame while the book is open. Returns true when an item was finished or the run ended.
        internal static bool TickCrafting(float dt)
        {
            if (Making == null) return false;
            _time += dt;
            if (_time < _seconds) return false;

            Recipe r = Making;
            CraftingStation station;
            string why;
            // Asked again each time: the station may be gone, or a friend took the wood from the chest.
            if (Possible(r, out station, out why) < 1) { StopCrafting(null); return true; }
            bool made;
            try { made = MakeOne(r, station); }
            catch (Exception ex)
            {
                Plugin.Log.LogError("RecipeBook: crafting " + r.name + " failed.\n" + ex);
                StopCrafting("Something went wrong.");
                return true;
            }
            if (made) { Done++; _misses = 0; }
            // A bonus item from your skill that doesn't fit makes the game craft nothing and take nothing. Trying again
            // usually works, but don't keep at it forever.
            else if (++_misses >= 3) { StopCrafting("No room in your bag."); return true; }

            if (Done >= Wanted) StopCrafting(null);
            else if (Possible(r, out station, out why) < 1) StopCrafting(null);   // the line beside the button says what is missing
            else BeginOne(r, station);
            return true;
        }

        internal static void ForgetResult() { LastRecipe = null; }

        // What is already made stays made, and the materials for the rest were never taken.
        internal static void StopCrafting(string why)
        {
            if (Making == null) return;
            LastRecipe = Making;
            LastResult = (Done > 0 ? "Made " + Done + (Done < Wanted ? " of " + Wanted : "") + "." : "Stopped.") +
                (string.IsNullOrEmpty(why) ? "" : " " + why);
            Making = null;
        }

        private static bool MakeOne(Recipe r, CraftingStation station)
        {
            Player player = Player.m_localPlayer;
            InventoryGui gui = InventoryGui.instance;
            string name = r.m_item.m_itemData.m_shared.m_name;
            Recipe recipe = GameRecipe(gui);
            ItemDrop.ItemData upgrade = GameUpgrade(gui);
            int variant = GameVariant(gui);
            bool several = GameSeveral(gui);
            int before = player.GetInventory().CountItems(name);
            _making = true;
            try
            {
                GameRecipe(gui) = r;
                GameUpgrade(gui) = null;
                GameVariant(gui) = 0;
                GameSeveral(gui) = false;
                At(player, station, () => { DoCrafting(gui, player); return true; });
            }
            finally
            {
                _making = false;
                GameRecipe(gui) = recipe;
                GameUpgrade(gui) = upgrade;
                GameVariant(gui) = variant;
                GameSeveral(gui) = several;
            }
            // The crafting window behind the book shows amounts too.
            if (InventoryGui.IsVisible()) RedrawCrafting(gui, false);
            // The game doesn't say whether it made something, so count.
            return player.GetInventory().CountItems(name) > before;
        }

        [HarmonyPatch]
        private static class CraftPatches
        {
            // NeedStation off: any station will do, or none.
            [HarmonyPatch(typeof(Player), nameof(Player.RequiredCraftingStation))]
            [HarmonyPostfix]
            private static void AnyStation(ref bool __result) { if (_asking && !NeedStation.Value) __result = true; }

            // The game redraws its crafting window at the end of a craft, for the station it was made at. That isn't the
            // one in the window, so we leave it out and do it ourselves after everything is put back.
            [HarmonyPatch(typeof(InventoryGui), "UpdateCraftingPanel")]
            [HarmonyPrefix]
            private static bool NotNow() { return !_making; }
        }
    }
}
