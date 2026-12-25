using System;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: old items on the ground are cleared away, except special ones (workshop issue 40).
    //
    // What the game does by itself: every item lying in the world looks at itself every 10 seconds
    // (ItemDrop.SlowUpdate) and calls ItemDrop.TimedDestruction. That removes it after an hour, but never inside a base
    // or with a player within 25 m, which is just where the piles build up.
    //
    // What we do: we step in front of TimedDestruction with our own shorter time and our own rules. So there is no extra
    // scan of the world. Only the game that looks after an item (its owner) removes it, as in the unmodded game.
    //
    // A removed item is gone for good, so we are careful:
    //  - The clock is our own (a time saved on the item), and starts when this feature first sees the item. Things that
    //    already lay there when you installed the mod get the full time too.
    //  - When you come back to a place, everything there stays a few minutes more, so you can still collect what your
    //    smelter made while you were away. And an item stays while a player is close to it.
    //  - Special items are kept, and the really special ones are also kept from the game's own one-hour rule.
    //
    // GroundCleaner.Special.cs decides what is special and marks what bosses drop.
    [Feature(870)]
    internal static partial class GroundCleaner
    {
        private const string Section = "GroundCleaner";

        internal static ConfigEntry<bool> Enabled, InBase, ShowTimeLeft;
        internal static ConfigEntry<float> Minutes, ReturnMinutes, PlayerDistance;

        private static readonly int SinceKey = "TGF_GroundSince".GetStableHashCode();
        private static readonly AccessTools.FieldRef<ItemDrop, ZNetView> viewRef =
            AccessTools.FieldRefAccess<ItemDrop, ZNetView>("m_nview");
        private static readonly AccessTools.FieldRef<ItemDrop, float> loadedAtRef =
            AccessTools.FieldRefAccess<ItemDrop, float>("m_spawnTime");
        private static readonly Func<ItemDrop, bool> insideBase =
            AccessTools.MethodDelegate<Func<ItemDrop, bool>>(AccessTools.Method(typeof(ItemDrop), "IsInsideBase"));

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Clear away items that have been lying on the ground for a while. Special items stay. In multiplayer each " +
                "player's game clears the items it looks after, so everyone should use the same settings.");
            Minutes = config.Bind(Section, "Minutes", 30f,
                new ConfigDescription("Minutes an item may lie on the ground. This is world time, so sleeping through the night counts as the whole night.",
                    new AcceptableValueRange<float>(1f, 1440f)));
            ReturnMinutes = config.Bind(Section, "ReturnMinutes", 5f,
                new ConfigDescription("When you come back to a place, items there stay at least this many minutes more, however old they are.",
                    new AcceptableValueRange<float>(1f, 60f)));
            InBase = config.Bind(Section, "InBase", true,
                "Also clear items inside your base (near a workbench, fire and so on). The game itself never does.");
            PlayerDistance = config.Bind(Section, "PlayerDistance", 10f,
                new ConfigDescription("An item stays while a player is this close to it, in metres.", new AcceptableValueRange<float>(0f, 100f)));
            ShowTimeLeft = config.Bind(Section, "ShowTimeLeft", true,
                "Looking at an item shows how long until it is cleared away. Items that stay show nothing.");
            BindSpecial(config);

            Plugin.Harmony.PatchAll(typeof(ClearPatches));
            Plugin.Harmony.PatchAll(typeof(BossPatches));
        }

        [HarmonyPatch]
        private static class ClearPatches
        {
            // The game asks: is it time for this item to go? It only asks in the game that owns the item.
            [HarmonyPatch(typeof(ItemDrop), "TimedDestruction")]
            [HarmonyPrefix]
            private static bool MayGo(ItemDrop __instance)
            {
                if (!Enabled.Value) return true;
                // If anything here fails, the item stays.
                try
                {
                    if (IsProtected(__instance)) return false;
                    if (!ShouldClear(__instance)) return true;   // the game's own rule still counts
                    viewRef(__instance).Destroy();
                }
                catch (Exception ex)
                {
                    if (!warned) Plugin.Log.LogWarning("GroundCleaner: checking an item failed (shown once).\n" + ex);
                    warned = true;
                }
                return false;
            }

            // With more than 200 items around, the game puts loose ones of the same kind together in one stack.
            [HarmonyPatch(typeof(ItemDrop), "AutoStackItems")]
            [HarmonyPrefix]
            private static bool MayStack(ItemDrop __instance, out int __state)
            {
                __state = __instance.m_itemData.m_stack;
                if (!Enabled.Value) return true;
                // One that was removed a moment ago must not take others with it.
                ZNetView view = viewRef(__instance);
                if (view == null || !view.IsValid()) return false;
                // Boss loot must not end up in an ordinary stack, where its mark would be lost.
                return IsBossLoot(view) || !BossLootNearby(__instance);
            }

            // Newer items joined this stack, so its time starts again.
            [HarmonyPatch(typeof(ItemDrop), "AutoStackItems")]
            [HarmonyPostfix]
            private static void Stacked(ItemDrop __instance, int __state)
            {
                if (Enabled.Value && __instance.m_itemData.m_stack > __state)
                    viewRef(__instance).GetZDO().Set(SinceKey, ZNet.instance.GetTime().Ticks);
            }

            [HarmonyPatch(typeof(ItemDrop), nameof(ItemDrop.GetHoverText))]
            [HarmonyPostfix]
            private static void HoverText(ItemDrop __instance, ref string __result)
            {
                if (Enabled.Value && ShowTimeLeft.Value) __result += TimeLeftText(__instance);
            }
        }

        private static bool warned;

        private static bool ShouldClear(ItemDrop drop)
        {
            ZDO zdo = viewRef(drop).GetZDO();
            if (zdo.GetLong(SinceKey, 0L) == 0L)
            {
                zdo.Set(SinceKey, ZNet.instance.GetTime().Ticks);
                return false;
            }
            return SecondsLeft(drop, zdo) <= 0.0
                && !Stays(drop)
                && !Player.IsPlayerInRange(drop.transform.position, PlayerDistance.Value);
        }

        private static double SecondsLeft(ItemDrop drop, ZDO zdo)
        {
            long since = zdo.GetLong(SinceKey, 0L);
            double lying = since == 0L ? 0.0 : (ZNet.instance.GetTime() - new DateTime(since)).TotalSeconds;
            double sinceLoaded = Time.time - loadedAtRef(drop);
            return Math.Max(Minutes.Value * 60.0 - lying, ReturnMinutes.Value * 60.0 - sinceLoaded);
        }

        // Everything that keeps an item for as long as it is true, whatever its age.
        private static bool Stays(ItemDrop drop)
        {
            return !drop.m_autoDestroy || drop.IsPiece() || drop.InTar() || IsProtected(drop) || IsKept(drop)
                || (!InBase.Value && insideBase(drop));
        }

        // ---------------------------------------------------------------- the line under the item's name

        private static ItemDrop lookedAt;
        private static float lookAgain;
        private static string line = "";

        // The game asks for this text every frame while you look at an item, so we work it out once a second.
        private static string TimeLeftText(ItemDrop drop)
        {
            if (drop == lookedAt && Time.time < lookAgain) return line;
            lookedAt = drop;
            lookAgain = Time.time + 1f;
            line = "";
            ZNetView view = viewRef(drop);
            if (view == null || !view.IsValid() || Stays(drop)) return line;
            double left = SecondsLeft(drop, view.GetZDO());
            string text = left <= 0.0 ? "Cleared away once you leave it"
                : left < 60.0 ? "Cleared away in under a minute"
                : "Cleared away in " + Math.Ceiling(left / 60.0) + " min";
            line = "\n<color=#9FB4C4>" + text + "</color>";
            return line;
        }
    }
}
