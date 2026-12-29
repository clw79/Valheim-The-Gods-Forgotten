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
    // Feature: a backpack you wear (workshop issue 38). Started from Realms Reforged's Backpacks.
    //
    // In the game: craft a Backpack at the workbench and put it on like a belt. While you wear it, its storage shows
    // under your inventory: 2 rows of 8. On the workbench's Upgrade tab it gets better four times, up to 6 rows. What is
    // in it weighs a quarter of normal.
    //
    // How it works: the backpack is one item with five quality levels, so the game's own Upgrade tab does the work.
    // What is in it is written on the backpack item itself, in the small text store every item has (m_customData). So
    // the contents go wherever the backpack goes: into a chest, onto the ground, into your grave, to another player.
    //
    // The rest of the feature:
    //  - Backpack.Item.cs: the item, its recipe and its look;
    //  - Backpack.Contents.cs: reading and writing what is in it, weight, portals, and moving things in and out;
    //  - Backpack.Keep.cs: not losing the contents when you upgrade it, or when the mod was away for a while;
    //  - Backpack.Panel.cs: the window under the inventory;
    //  - Backpack.Crafting.cs: crafting and building with what is in it;
    //  - Backpack.Others.cs: the Backpack slot of ExtraSlots, and no salvaging or trashing of a full backpack.
    //
    // The item and the safety parts also run with the feature off, because the game deletes items it doesn't know.
    [Feature(860)]
    internal static partial class Backpack
    {
        private const string Section = "Backpack";
        private const int Levels = 5, Columns = 8;

        internal static ConfigEntry<bool> Enabled, PortalRules, CtrlClick, OwnSlot, CraftFromBackpack;
        internal static ConfigEntry<float> WeightCut;
        internal static ConfigEntry<string> Station;
        private static readonly ConfigEntry<int>[] Rows = new ConfigEntry<int>[Levels];
        private static readonly ConfigEntry<string>[] Costs = new ConfigEntry<string>[Levels];

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "A backpack to craft, wear and upgrade. Needs a restart. When you switch it off, backpacks stay in the game with " +
                "everything in them, but you can't craft or open them.");
            WeightCut = config.Bind(Section, "WeightCut", 0.75f,
                new ConfigDescription("How much lighter things are inside a backpack. 0.75 = they weigh a quarter of normal, 0 = no difference.",
                    new AcceptableValueRange<float>(0f, 1f)));
            PortalRules = config.Bind(Section, "PortalRules", true,
                "Ore and metal in a backpack stop you at a portal, just like in your bag.");
            CtrlClick = config.Bind(Section, "CtrlClick", true,
                "Ctrl+click an item in your bag to put it in the backpack you wear. With a chest open it goes to the chest, as normal.");
            OwnSlot = config.Bind(Section, "OwnSlot", true,
                "The second Utility slot of the extra slots is for the backpack only. Off: both slots take any utility item, " +
                "so you can wear two others, or a backpack and one other.");
            CraftFromBackpack = config.Bind(Section, "CraftFromBackpack", true,
                "Crafting, upgrading, reforging, imbuing and building also use the materials in the backpack you wear. Your bag goes first, then the " +
                "backpack, then chests nearby if CraftFromChests is on. Gear in the backpack is never used up.");
            Station = config.Bind(Section, "Station", "piece_workbench",
                "The station that makes and upgrades it, by prefab name (piece_workbench, forge). Each level needs the station " +
                "one level higher, so level 5 needs a level 5 station.");

            int[] rows = { 2, 3, 4, 5, 6 };
            string[] costs =
            {
                "LeatherScraps:10,DeerHide:6",
                "TrollHide:8,Bronze:2,BoneFragments:6",
                "ElderBark:10,Iron:4,TrollHide:4",
                "WolfPelt:6,Silver:4,LeatherScraps:10",
                "LoxPelt:4,LinenThread:10,BlackMetal:5",
            };
            for (int i = 0; i < Levels; i++)
            {
                Rows[i] = config.Bind(Section, "Level" + (i + 1) + "Rows", rows[i],
                    new ConfigDescription("Rows of 8 slots at level " + (i + 1) + ". With fewer rows than you use, the rows with items stay.",
                        new AcceptableValueRange<int>(1, 8)));
                Costs[i] = config.Bind(Section, "Level" + (i + 1) + "Cost", costs[i],
                    (i == 0 ? "What a new backpack costs" : "What the upgrade to level " + (i + 1) + " costs") +
                    ", as Item:Amount with commas between them.");
                Costs[i].SettingChanged += (s, e) => UpdateRecipe(ObjectDB.instance);
            }
            Station.SettingChanged += (s, e) => UpdateRecipe(ObjectDB.instance);
            BindPanel(config);

            Plugin.Harmony.PatchAll(typeof(ItemPatches));
            Plugin.Harmony.PatchAll(typeof(ContentsPatches));
            Plugin.Harmony.PatchAll(typeof(KeepPatches));
            if (!Enabled.Value) return;
            Plugin.Harmony.PatchAll(typeof(MovePatches));
            Plugin.Harmony.PatchAll(typeof(PanelPatches));
            Plugin.Harmony.PatchAll(typeof(CountingPatch));
            Plugin.Harmony.PatchAll(typeof(CraftingPatches));
            PatchOthers();
        }

        private static int RowsAt(int level) { return Rows[Mathf.Clamp(level, 1, Levels) - 1].Value; }

        private static void Say(string text)
        {
            if (Player.m_localPlayer != null) Player.m_localPlayer.Message(MessageHud.MessageType.Center, text);
        }
    }
}
