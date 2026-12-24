using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // HUD panel (workshop issue 7, ChatGPT's V09 art): one carved steel panel in the lower left corner that
    // replaces the game's health, stamina, eitr, adrenaline, food and Forsaken power displays.
    //  - The big diamond shows the boss whose power you have selected. A dark sweep and a timer cover it
    //    while the power recharges.
    //  - Bars run right from the diamond: health and stamina always, eitr and adrenaline only while your food
    //    or gear gives you some. A hidden bar takes its whole row away and the one below moves up.
    //  - Six small diamonds sit above the health bar, right of the big one: the three foods you have eaten
    //    with their time left, then up to three kinds of mead you carry with how many.
    //
    // The code is split up:
    //  - this file: settings, and hiding or moving the game's own pieces
    //  - HudPanel.Art.cs: the pictures, and which boss belongs to which power
    //  - HudPanelView.cs: the panel itself (building it, laying it out, filling it in every frame)
    //
    // Safety rule: the game's own bars are only hidden while our panel is really on screen. If a picture is
    // missing or something goes wrong, the panel switches itself off and the game's HUD comes back.
    [Feature(660)]
    internal static partial class HudPanel
    {
        private const string Section = "HudPanel";

        internal static ConfigEntry<bool> Enabled, HideGameBars, ShowFood, ShowMeads, ShowNumbers, MoveChat, EmptyFlash;
        internal static ConfigEntry<Vector2> Position;
        internal static ConfigEntry<float> Scale, SlotNumberSize, BarNumberSize, NumberShade;
        internal static ConfigEntry<Color> NumberColor;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Show the carved steel HUD panel in the lower left: boss power, health, stamina, eitr, adrenaline, food and mead. " +
                "Every setting here applies right away.");
            HideGameBars = config.Bind(Section, "HideGameBars", true,
                "Hide the game's own health, stamina, eitr, adrenaline, food and Forsaken power displays while the panel is showing.");
            Position = config.Bind(Section, "Position", new Vector2(114f, 142f),
                "Where the middle of the big diamond sits, measured from the lower left corner of the screen (x right, y up).");
            Scale = config.Bind(Section, "Scale", 1f,
                new ConfigDescription("Size of the whole panel. 1 is normal, 1.5 is half as big again.", new AcceptableValueRange<float>(0.4f, 2.5f)));
            ShowFood = config.Bind(Section, "ShowFood", true,
                "Show the three foods you have eaten, with the time left, in the first three small diamonds. " +
                "When this is off, the game's own food icons are shown above the panel instead.");
            ShowMeads = config.Bind(Section, "ShowMeads", true,
                "Show up to three kinds of mead you carry in the last three small diamonds, hotbar first: how many you have, " +
                "or the time until you can drink that kind again.");
            ShowNumbers = config.Bind(Section, "ShowNumbers", true,
                "Show the numbers on the bars, for example 85/120.");
            NumberColor = config.Bind(Section, "NumberColor", Color.white,
                "Colour of the numbers and timers.");
            NumberShade = config.Bind(Section, "NumberShade", 0.6f,
                new ConfigDescription("How dark the soft shade behind the numbers is. 0 is no shade, 1 is black.", new AcceptableValueRange<float>(0f, 1f)));
            BarNumberSize = config.Bind(Section, "BarNumberSize", 40f,
                new ConfigDescription("Size of the numbers on the bars, before Scale.", new AcceptableValueRange<float>(16f, 60f)));
            SlotNumberSize = config.Bind(Section, "SlotNumberSize", 30f,
                new ConfigDescription("Size of the timers and counts on the small diamonds.", new AcceptableValueRange<float>(12f, 44f)));
            MoveChat = config.Bind(Section, "MoveChat", true,
                "Lift the chat window so it sits above the panel instead of behind it.");
            EmptyFlash = config.Bind(Section, "EmptyFlash", true,
                "Flash the stamina or eitr bar when you try something you don't have enough for, like the game's own bar does.");

            Plugin.Harmony.PatchAll(typeof(Patches));
        }

        // ---------------------------------------------------------------- hiding the game's pieces

        // What a hidden piece looked like before, so it can be put back exactly.
        private class Hidden
        {
            public CanvasGroup Group;
            public float Alpha;
            public bool Raycasts, Interactable;
        }

        private static readonly Dictionary<RectTransform, Hidden> _hidden = new Dictionary<RectTransform, Hidden>();

        // Hides a piece by making it see-through rather than switching it off: the game keeps switching these on
        // and off itself, and would undo that.
        private static void SetHidden(RectTransform rt, bool hide)
        {
            if (rt == null) return;
            Hidden h;
            bool known = _hidden.TryGetValue(rt, out h);
            if (!hide)
            {
                if (!known) return;
                _hidden.Remove(rt);
                if (h.Group == null) return;
                h.Group.alpha = h.Alpha;
                h.Group.blocksRaycasts = h.Raycasts;
                h.Group.interactable = h.Interactable;
                return;
            }
            if (!known || h.Group == null)
            {
                var g = rt.GetComponent<CanvasGroup>();
                if (g == null) g = rt.gameObject.AddComponent<CanvasGroup>();
                h = new Hidden { Group = g, Alpha = g.alpha, Raycasts = g.blocksRaycasts, Interactable = g.interactable };
                _hidden[rt] = h;
            }
            // Every frame, because the game's fade animation can write to the same value.
            if (h.Group.alpha != 0f) h.Group.alpha = 0f;
            if (h.Group.blocksRaycasts) h.Group.blocksRaycasts = false;
            if (h.Group.interactable) h.Group.interactable = false;
        }

        private static void UpdateGamePieces(Hud hud)
        {
            bool on = HudPanelView.Showing;
            bool hide = on && HideGameBars.Value;

            // The food icons can live inside the health panel, so they need a say of their own.
            UpdateGameFood(hud, on, hide);

            SetHidden(hud.m_healthPanel, hide);
            SetHidden(hud.m_healthBarRoot, hide);
            SetHidden(hud.m_staminaBar2Root, hide);
            SetHidden(hud.m_eitrBarRoot, hide);
            SetHidden(hud.m_adrenalineBarRoot, hide);
            SetHidden(hud.m_gpRoot, hide);

            MoveChatWindow(on && MoveChat.Value);
        }

        // ---------------------------------------------------------------- the game's food icons

        private static RectTransform _food;
        private static Vector2 _foodHome;
        private static Transform _foodParent;
        private static int _foodPlace;
        private static bool _foodMoved;

        private static void UpdateGameFood(Hud hud, bool on, bool hide)
        {
            var food = hud.m_foodBarRoot;
            if (food == null) return;
            SetHidden(food, hide && ShowFood.Value);

            bool move = hide && !ShowFood.Value;
            if (move)
            {
                if (!_foodMoved || _food != food)
                {
                    _food = food;
                    _foodHome = food.anchoredPosition;
                    _foodParent = food.parent;
                    _foodPlace = food.GetSiblingIndex();
                    _foodMoved = true;
                    // Out of the health panel, or it would be hidden along with it.
                    food.SetParent(hud.m_rootObject.transform, true);
                }
                Vector3 spot = HudPanelView.FoodSpot();
                if ((food.position - spot).sqrMagnitude > 0.01f) food.position = spot;
            }
            else if (_foodMoved)
            {
                _foodMoved = false;
                if (_food == food && _foodParent != null)
                {
                    food.SetParent(_foodParent, true);
                    food.SetSiblingIndex(_foodPlace);
                    food.anchoredPosition = _foodHome;
                }
            }
        }

        // ---------------------------------------------------------------- the chat window

        private static RectTransform _chat;
        private static Vector2 _chatHome;
        private static bool _chatMoved;
        private static readonly Vector3[] _corners = new Vector3[4];

        private static void MoveChatWindow(bool move)
        {
            var chat = Chat.instance != null ? Chat.instance.m_chatWindow : null;
            if (chat != _chat) { _chat = chat; _chatMoved = false; }
            if (chat == null) return;
            if (!move)
            {
                if (_chatMoved) { chat.anchoredPosition = _chatHome; _chatMoved = false; }
                return;
            }
            var parent = chat.parent as RectTransform;
            if (parent == null) return;
            if (!_chatMoved) { _chatHome = chat.anchoredPosition; _chatMoved = true; }

            // Where the chat's lower edge and left edge would be without our lift.
            float unit = Mathf.Max(parent.lossyScale.y, 1e-4f);
            chat.GetWorldCorners(_corners);
            float bottom = _corners[0].y - (chat.anchoredPosition.y - _chatHome.y) * unit;
            float top, right;
            HudPanelView.TopRight(out top, out right);
            bool beside = _corners[0].x >= right;
            float lift = beside ? 0f : Mathf.Max(0f, top + 8f * unit - bottom) / unit;
            var want = _chatHome + new Vector2(0f, lift);
            if ((chat.anchoredPosition - want).sqrMagnitude > 0.01f) chat.anchoredPosition = want;
        }

        // ---------------------------------------------------------------- hooks

        private static bool _broken;

        [HarmonyPatch]
        private static class Patches
        {
            // The HUD is made anew each time you enter a world, so the panel is too.
            [HarmonyPostfix]
            [HarmonyPatch(typeof(Hud), "Awake")]
            private static void AwakePostfix(Hud __instance)
            {
                _broken = false;
                _hidden.Clear();
                _foodMoved = false;
                _chatMoved = false;
                if (__instance.m_rootObject == null) return;
                var go = new GameObject("TGF_HudPanel", typeof(RectTransform));
                go.transform.SetParent(__instance.m_rootObject.transform, false);
                go.transform.SetAsFirstSibling();   // behind the build menu and other windows
                go.AddComponent<HudPanelView>();
            }

            // Runs after the game has updated its bars, so hiding them sticks.
            [HarmonyPostfix]
            [HarmonyPatch(typeof(Hud), "LateUpdate")]
            private static void LateUpdatePostfix(Hud __instance)
            {
                if (_broken) return;
                try
                {
                    HudPanelView.Refresh();
                    UpdateGamePieces(__instance);
                }
                catch (Exception ex)
                {
                    _broken = true;
                    Plugin.Log.LogError("HudPanel: switched off, the game's own HUD is back.\n" + ex);
                    HudPanelView.GiveUp();
                    // Showing is false now, so this puts everything of the game's back.
                    try { UpdateGamePieces(__instance); }
                    catch (Exception again) { Plugin.Log.LogError("HudPanel: could not put the game's HUD back\n" + again); }
                }
            }

            [HarmonyPostfix]
            [HarmonyPatch(typeof(Hud), "StaminaBarEmptyFlash")]
            private static void StaminaFlash() { HudPanelView.FlashStamina(); }

            [HarmonyPostfix]
            [HarmonyPatch(typeof(Hud), "EitrBarEmptyFlash")]
            private static void EitrFlash() { HudPanelView.FlashEitr(); }
        }
    }
}
