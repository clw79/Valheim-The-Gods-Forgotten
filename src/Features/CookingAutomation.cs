using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: food comes off the cooking stations by itself when it is done, and goes into a nearby
    // chest that already holds the same food. With no such chest it lands on the ground.
    //
    // How the game works: once a second CookingStation.UpdateCooking() adds the passed time to every slot,
    // on the game that owns the station. A slot goes from raw to done, and to burnt at twice the cooking time.
    // Taking food off runs RPC_RemoveDoneItem(), which empties the first finished slot and calls SpawnItem()
    // to throw the food out. Our patch runs right after UpdateCooking and uses that same function.
    //
    // The idea comes from Realms Reforged's CookingAutomation; this version is reworked.
    [Feature(800)]
    internal static class CookingAutomation
    {
        private const string Section = "CookingAutomation";

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<bool> WoodStation;
        internal static ConfigEntry<bool> IronStation;
        internal static ConfigEntry<bool> StoneOven;
        internal static ConfigEntry<bool> UseChests;
        internal static ConfigEntry<float> Range;
        internal static ConfigEntry<bool> AnyChest;
        internal static ConfigEntry<bool> KeepSkill;

        // CookingStation.Status is private: NotDone = 0, Done = 1, Burnt = 2.
        private const int NotDone = 0;
        private const int Done = 1;

        private const float SkillForTaking = 0.6f;      // what the game gives for taking food off by hand
        private const float ThrowToPlayerRange = 5f;

        private static readonly AccessTools.FieldRef<CookingStation, ZNetView> nviewRef =
            AccessTools.FieldRefAccess<CookingStation, ZNetView>("m_nview");
        private static readonly Action<CookingStation, long, Vector3, int> removeDoneItem =
            AccessTools.MethodDelegate<Action<CookingStation, long, Vector3, int>>(
                AccessTools.Method(typeof(CookingStation), "RPC_RemoveDoneItem"));

        // Food thrown out while WE empty a slot. Null at all other times, so food taken by hand is left alone.
        private static List<ItemDrop> thrownOut;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Finished food comes off cooking stations by itself, before it burns.");
            WoodStation = config.Bind(Section, "CookingStation", true,
                "Do this for the wooden cooking station.");
            IronStation = config.Bind(Section, "IronCookingStation", true,
                "Do this for the iron cooking station.");
            StoneOven = config.Bind(Section, "StoneOven", false,
                "Do this for the stone oven too.");
            UseChests = config.Bind(Section, "UseChests", true,
                "Put the food into a nearby chest that already holds the same food. " +
                "Off = it always lands on the ground.");
            Range = config.Bind(Section, "Range", 15f,
                new ConfigDescription("How far from the station a chest can be, in meters.",
                    new AcceptableValueRange<float>(2f, 50f)));
            AnyChest = config.Bind(Section, "AnyChest", false,
                "If no chest with the same food has room, use the nearest chest that has.");
            KeepSkill = config.Bind(Section, "KeepSkill", true,
                "Whoever put the food on still gets the Cooking skill and the chance of extra food that taking it " +
                "off by hand gives. In multiplayer this only works when your own game runs the station.");

            ChestHelper.EnsurePatched();
            Plugin.Harmony.PatchAll(typeof(UpdateCookingPatch));
            Plugin.Harmony.PatchAll(typeof(NewItemPatch));
        }

        private static bool Handles(CookingStation station)
        {
            if (!Enabled.Value) return false;
            switch (Utils.GetPrefabName(station.gameObject))
            {
                case "piece_cookingstation": return WoodStation.Value;
                case "piece_cookingstation_iron": return IronStation.Value;
                case "piece_oven": return StoneOven.Value;
                default: return false;
            }
        }

        [HarmonyPatch(typeof(CookingStation), "UpdateCooking")]
        private static class UpdateCookingPatch
        {
            // Nothing burns on a station we empty. Without this, food you walked away from would turn to
            // coal on your return: the game adds all the time you were gone in one step, straight past "done".
            private static void Prefix(CookingStation __instance, out bool __state)
            {
                __state = __instance.m_canOvercookItems;
                if (__state && Handles(__instance)) __instance.m_canOvercookItems = false;
            }

            private static void Postfix(CookingStation __instance)
            {
                if (Handles(__instance)) TakeFoodOff(__instance);
            }

            // A finalizer runs even if something above failed, so the station always gets its setting back.
            private static void Finalizer(CookingStation __instance, bool __state)
            {
                __instance.m_canOvercookItems = __state;
            }
        }

        // SpawnItem() calls this for the food it has just made. It is how we get hold of that food.
        [HarmonyPatch(typeof(ItemDrop), nameof(ItemDrop.OnCreateNew), typeof(ItemDrop), typeof(bool))]
        private static class NewItemPatch
        {
            private static void Postfix(ItemDrop item)
            {
                if (thrownOut != null && item != null) thrownOut.Add(item);
            }
        }

        private static void TakeFoodOff(CookingStation station)
        {
            ZNetView nview = nviewRef(station);
            if (nview == null || !nview.IsValid() || !nview.IsOwner()) return;
            ZDO zdo = nview.GetZDO();

            // The game always empties the first finished slot, so keep taking that one until none is left.
            for (int turn = 0; turn < station.m_slots.Length; turn++)
            {
                int slot = FirstFinishedSlot(station, zdo);
                if (slot < 0) return;

                GameObject prefab = ObjectDB.instance.GetItemPrefab(zdo.GetString("slot" + slot));
                ItemDrop food = prefab != null ? prefab.GetComponent<ItemDrop>() : null;
                if (food == null) return;

                List<Container> chests = null;
                if (UseChests.Value)
                {
                    chests = ChestHelper.PlayerChestsNear(station.transform.position, Range.Value);
                    // Someone is looking in the chest it belongs in: leave the food on, it can't burn.
                    if (FindChest(chests, food.m_itemData) == null &&
                        IsRightChestOpen(chests, food.m_itemData.m_shared.m_name)) return;
                }

                int amount = 1;
                if (zdo.GetInt("slotstatus" + slot) == Done) amount += RewardCook(station, zdo, slot);

                thrownOut = new List<ItemDrop>();
                List<ItemDrop> items = thrownOut;
                try { removeDoneItem(station, 0L, ThrowTowards(station, slot), amount); }
                finally { thrownOut = null; }

                if (chests == null) continue;
                foreach (ItemDrop item in items) PutInChest(chests, item);
            }
        }

        private static int FirstFinishedSlot(CookingStation station, ZDO zdo)
        {
            for (int i = 0; i < station.m_slots.Length; i++)
                if (zdo.GetInt("slotstatus" + i) != NotDone && zdo.GetString("slot" + i) != "") return i;
            return -1;
        }

        // Towards you if you stand at the station, otherwise off its front.
        private static Vector3 ThrowTowards(CookingStation station, int slot)
        {
            Player player = Player.m_localPlayer;
            if (player != null &&
                Vector3.Distance(player.transform.position, station.transform.position) <= ThrowToPlayerRange)
                return player.transform.position;
            return station.m_slots[slot].position + station.transform.forward;
        }

        // The same steps as when a chest or player picks an item up: add it, then remove it from the world.
        // Food that doesn't fit stays on the ground.
        private static void PutInChest(List<Container> chests, ItemDrop item)
        {
            Container chest = FindChest(chests, item.m_itemData);
            if (chest != null && chest.GetInventory().AddItem(item.m_itemData))
                ZNetScene.instance.Destroy(item.gameObject);
        }

        // The nearest chest that holds this food and has room for one more.
        private static Container FindChest(List<Container> chests, ItemDrop.ItemData food)
        {
            Container other = null;
            foreach (Container c in chests)
            {
                if (!ChestHelper.Usable(c) || !IsAllowed(c)) continue;
                Inventory inv = c.GetInventory();
                if (!inv.CanAddItem(food, 1)) continue;
                if (inv.CountItems(food.m_shared.m_name) > 0) return c;
                if (other == null) other = c;
            }
            return AnyChest.Value ? other : null;
        }

        private static bool IsRightChestOpen(List<Container> chests, string foodName)
        {
            foreach (Container c in chests)
            {
                Inventory inv = c.GetInventory();
                if (inv == null || !IsAllowed(c) || inv.CountItems(foodName) == 0) continue;
                // The chest's saved data also tells us when another player has it open.
                ZNetView nview = c.GetComponent<ZNetView>();
                if (c.IsInUse() || (nview != null && nview.IsValid() && nview.GetZDO().GetInt(ZDOVars.s_inUse) == 1))
                    return true;
            }
            return false;
        }

        // Someone else's personal chest is off limits.
        private static bool IsAllowed(Container c)
        {
            if (c.m_privacy == Container.PrivacySetting.Public) return true;
            Piece piece = c.GetComponent<Piece>();
            return piece != null && Player.m_localPlayer != null &&
                   piece.GetCreator() == Player.m_localPlayer.GetPlayerID();
        }

        // What CookingStation.OnInteract() gives for taking food off by hand: skill, a chance of extra food,
        // and the count on the stats page. Returns how much extra food there is.
        private static int RewardCook(CookingStation station, ZDO zdo, int slot)
        {
            Player player = Player.m_localPlayer;
            if (!KeepSkill.Value || player == null) return 0;
            // The station remembers whose game put the food on.
            if (zdo.GetLong(ZDOVars.s_playerID + slot, 0L) != ZNet.GetUID()) return 0;

            if (station.m_skill != Skills.SkillType.None) player.RaiseSkill(station.m_skill, SkillForTaking);
            Game.instance.IncrementPlayerStat(station.m_cookStat);

            InventoryGui gui = InventoryGui.instance;
            if (!station.m_canGiveBonusYield || gui == null) return 0;
            if (UnityEngine.Random.value >= player.GetSkillFactor(station.m_skill) * gui.m_craftBonusChance) return 0;

            DamageText.instance.ShowText(DamageText.TextType.Bonus, station.transform.position + Vector3.up,
                "+" + gui.m_craftBonusAmount, player: true);
            gui.m_craftBonusEffect.Create(station.transform.position, Quaternion.identity);
            Game.instance.IncrementPlayerStat(station.m_bonusStat);
            return gui.m_craftBonusAmount;
        }
    }
}
