using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using ItemData = ItemDrop.ItemData;

namespace TheGodsForgotten
{
    // Part of ExtraSlots: the six small diamonds of the HudPanel feature show the food and mead slots.
    //  - Food: slot 1 belongs to the first diamond, and so on. A diamond shows what is in its slot and how many.
    //    Once you eat it, the diamond shows the time left. When that runs out, it shows the slot again.
    //  - Mead: a mead shows only while it is in a mead slot, no longer when it is just somewhere in your bag.
    //
    // This only looks at your bag and at the game's own list of eaten food (Player.GetFoods). It changes neither.
    // HudPanel is found by name, because it can be missing from this version. If anything here goes wrong,
    // the panel goes back to filling its diamonds itself.
    internal static partial class ExtraSlots
    {
        internal static ConfigEntry<bool> HudDiamonds;

        private const int DiamondsPerKind = 3;     // the panel has three for food, then three for mead

        private static FieldInfo hudSlots;         // HudPanelView._slots
        private static MethodInfo hudSetSlot;      // HudPanelView.SetSlot(slot, icon, icon alpha, text, dark sweep)
        private static Func<float, string> hudClock;
        private static Func<Player, StatusEffect, StatusEffect> hudBlocking;   // the effect that stops you drinking now
        private static bool hudBroken;

        private static object hudView;             // the panel the diamonds below belong to
        private static Array diamonds;

        private static void BindHud(ConfigFile config)
        {
            HudDiamonds = config.Bind(Section, "HudDiamonds", true,
                "The small diamonds of the HudPanel feature show your food and mead slots: what is in them and how many, and the time " +
                "left once you eat or drink it. When this is off, they show only food you have eaten, and any mead in your bag.");
        }

        private static void ConnectHud()
        {
            Type view = typeof(Plugin).Assembly.GetType("TheGodsForgotten.HudPanelView");
            if (view == null) return;
            try
            {
                hudSlots = AccessTools.Field(view, "_slots");
                hudSetSlot = AccessTools.Method(view, "SetSlot");
                hudClock = (Func<float, string>)Delegate.CreateDelegate(typeof(Func<float, string>), AccessTools.Method(view, "Clock"));
                hudBlocking = (Func<Player, StatusEffect, StatusEffect>)Delegate.CreateDelegate(
                    typeof(Func<Player, StatusEffect, StatusEffect>), AccessTools.Method(view, "Blocking"));
                if (hudSlots == null || hudSetSlot == null) throw new MissingMemberException("HudPanelView._slots or SetSlot");
                Plugin.Harmony.Patch(AccessTools.Method(view, "UpdateFood"),
                    new HarmonyMethod(AccessTools.Method(typeof(ExtraSlots), nameof(FoodDiamonds))));
                Plugin.Harmony.Patch(AccessTools.Method(view, "UpdateMeads"),
                    new HarmonyMethod(AccessTools.Method(typeof(ExtraSlots), nameof(MeadDiamonds))));
            }
            catch (Exception e) { HudFailed(e); }
        }

        private static void HudFailed(Exception e)
        {
            hudBroken = true;
            Plugin.Log.LogWarning("ExtraSlots: can't show the slots in the HUD panel, so it shows food and mead its own way. " + e);
        }

        private static bool HudOn(Player p)
        {
            return active && !hudBroken && HudDiamonds.Value && IsBag(p.GetInventory());
        }

        private static void SetDiamond(object view, int index, Sprite icon, float alpha, string text, float sweep)
        {
            if (!ReferenceEquals(hudView, view))
            {
                diamonds = (Array)hudSlots.GetValue(view);
                hudView = view;
            }
            hudSetSlot.Invoke(null, new[] { diamonds.GetValue(index), icon, alpha, text, sweep });
        }

        private static void ShowSlot(object view, int index, ItemData item)
        {
            SetDiamond(view, index, item != null ? item.GetIcon() : null, 1f, item != null ? item.m_stack.ToString() : "", 0f);
        }

        // The cell of the first, second or third slot of a kind.
        private static int SlotOf(Kind kind, int number)
        {
            for (int i = 0; i < Slots.Length; i++)
                if (Slots[i] == kind && Numbers[i] == number) return i;
            return -1;
        }

        // ---------------------------------------------------------------- food

        private static readonly Player.Food[] eaten = new Player.Food[DiamondsPerKind];
        // The game reuses a Food entry when a new food replaces an old one, so we also remember which food it was.
        private static readonly string[] eatenName = new string[DiamondsPerKind];

        // Runs instead of HudPanelView.UpdateFood.
        private static bool FoodDiamonds(object __instance, Player p)
        {
            if (!HudOn(p) || FoodSlots.Value <= 0) return true;
            try
            {
                Inventory inv = p.GetInventory();
                PlaceEaten(inv, p.GetFoods());
                for (int i = 0; i < DiamondsPerKind; i++)
                {
                    Player.Food f = eaten[i];
                    if (f == null) { ShowSlot(__instance, i, ItemIn(inv, SlotOf(Kind.Food, i))); continue; }
                    // The same time as the game shows, including the world's food speed setting.
                    float left = Mathf.Max(0f, f.m_time / Mathf.Max(Game.m_foodRate, 0.001f));
                    string text = left >= 60f ? Mathf.CeilToInt(left / 60f) + "m" : Mathf.FloorToInt(left) + "s";
                    // Pulses once you can eat it again, like the game's icon.
                    float alpha = f.CanEatAgain() ? 0.7f + Mathf.Sin(Time.time * 5f) * 0.3f : 1f;
                    SetDiamond(__instance, i, f.m_item.GetIcon(), alpha, text, 0f);
                }
                return false;
            }
            catch (Exception e) { HudFailed(e); return true; }
        }

        // Gives every food you have eaten a diamond, which it keeps until it runs out.
        private static void PlaceEaten(Inventory inv, List<Player.Food> foods)
        {
            for (int i = 0; i < DiamondsPerKind; i++)
                if (eaten[i] != null && (!foods.Contains(eaten[i]) || NameOf(eaten[i]) != eatenName[i])) SetEaten(i, null);

            foreach (Player.Food f in foods)
            {
                if (f.m_item == null || Array.IndexOf(eaten, f) >= 0) continue;
                int free = FreeDiamond(inv);
                if (free < 0) return;   // another mod lets you eat more than three foods
                int home = HomeOf(inv, f);
                if (home >= 0 && eaten[home] != null) SetEaten(free, eaten[home]);   // makes way for the slot's own food
                SetEaten(home >= 0 ? home : free, f);
            }
        }

        private static string NameOf(Player.Food f) { return f.m_item != null ? f.m_item.m_shared.m_name : null; }

        private static void SetEaten(int diamond, Player.Food f)
        {
            eaten[diamond] = f;
            eatenName[diamond] = f != null ? NameOf(f) : null;
        }

        // The diamond of the slot this food came from. The game remembers the very item you ate, and that still
        // knows its cell, even if it was the last one. After loading a character it doesn't, and food can also be
        // eaten from the bag: then it's the diamond of a slot with the same food. -1 if there is none.
        private static int HomeOf(Inventory inv, Player.Food f)
        {
            int slot = SlotAt(inv, f.m_item.m_gridPos);
            if (slot >= 0 && Slots[slot] == Kind.Food) return Numbers[slot];
            int same = -1;
            for (int i = 0; i < DiamondsPerKind; i++)
            {
                ItemData item = ItemIn(inv, SlotOf(Kind.Food, i));
                if (item == null || item.m_shared.m_name != NameOf(f)) continue;
                if (eaten[i] == null) return i;
                if (same < 0) same = i;
            }
            return same;
        }

        // A diamond without a timer, if possible one whose slot is empty.
        private static int FreeDiamond(Inventory inv)
        {
            int free = -1;
            for (int i = 0; i < DiamondsPerKind; i++)
            {
                if (eaten[i] != null) continue;
                if (ItemIn(inv, SlotOf(Kind.Food, i)) == null) return i;
                if (free < 0) free = i;
            }
            return free;
        }

        // ---------------------------------------------------------------- mead

        // Runs instead of HudPanelView.UpdateMeads.
        private static bool MeadDiamonds(object __instance, Player p)
        {
            if (!HudOn(p) || MeadSlots.Value <= 0) return true;
            try
            {
                Inventory inv = p.GetInventory();
                for (int i = 0; i < DiamondsPerKind; i++)
                {
                    ItemData item = ItemIn(inv, SlotOf(Kind.Mead, i));
                    StatusEffect drink = item != null ? item.m_shared.m_consumeStatusEffect : null;
                    StatusEffect wait = drink != null ? hudBlocking(p, drink) : null;
                    if (wait == null) { ShowSlot(__instance, DiamondsPerKind + i, item); continue; }
                    // You can't drink it yet: the time until you can, and a dark cover that shrinks.
                    float left = wait.GetRemaningTime();
                    SetDiamond(__instance, DiamondsPerKind + i, item.GetIcon(), 1f, hudClock(left), Mathf.Clamp01(left / wait.m_ttl));
                }
                return false;
            }
            catch (Exception e) { HudFailed(e); return true; }
        }
    }
}
