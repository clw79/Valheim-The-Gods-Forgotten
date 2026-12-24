using System;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // [InGameColors] Tooltips: the box that pops up when you point at an item gets the steel frame over dark stone,
    // and its orange and yellow text turns to the accent colour. Quality tier names keep their own colours.
    //
    // How tooltips work: every slot or button with a tooltip has a UITooltip. When you point at it,
    // UITooltip.OnHoverStart makes a copy of the tooltip prefab (one box for the whole game, UITooltip.m_tooltip),
    // UpdateTextElements fills in its "Topic" and "Text", and half a second later it is shown. Moving away destroys
    // it. We hook UpdateTextElements, so every new box is styled before anyone sees it, whichever screen it's on.
    internal static partial class MenuColors
    {
        internal static ConfigEntry<bool> TooltipsEnabled;
        internal static ConfigEntry<float> TooltipFrameScale;
        internal static ConfigEntry<int> TooltipPadding;

        private static void InitTooltips(ConfigFile config)
        {
            TooltipsEnabled = config.Bind(InGameSection, "Tooltips", true,
                "Give tooltips (pointing at an item, a skill, a button) the mod's panel look, and the accent colour instead of " +
                "orange and yellow text. Quality tier names keep their colours.");
            TooltipFrameScale = config.Bind(InGameSection, "TooltipFrameScale", 2.6f,
                new ConfigDescription("Ornate look only: how small the frame around tooltips is drawn (higher = finer frame). " +
                    "Small tooltips shrink it further on their own.", new AcceptableValueRange<float>(1f, 6f)));
            TooltipPadding = config.Bind(InGameSection, "TooltipPadding", 14,
                new ConfigDescription("Room between a tooltip's edge and its text, in UI pixels.", new AcceptableValueRange<int>(0, 40)));
            // Close an open tooltip when a setting changes: the next one is made fresh, with or without our look.
            TooltipsEnabled.SettingChanged += (s, e) => UITooltip.HideTooltip();
            TooltipFrameScale.SettingChanged += (s, e) => UITooltip.HideTooltip();
            TooltipPadding.SettingChanged += (s, e) => UITooltip.HideTooltip();
            Plugin.Harmony.PatchAll(typeof(TooltipLookPatch));
        }

        [HarmonyPatch(typeof(UITooltip), "UpdateTextElements")]
        private static class TooltipLookPatch
        {
            private static void Postfix(GameObject ___m_tooltip)
            {
                if (___m_tooltip == null || !Enabled.Value || !TooltipsEnabled.Value) return;
                if (___m_tooltip.GetComponent<TooltipMark>() != null) return;   // same box, new text: already styled
                ___m_tooltip.AddComponent<TooltipMark>();
                try { StyleTooltip(___m_tooltip); }
                catch (Exception ex) { Plugin.Log.LogError("Tooltips: " + ex); }
            }
        }

        private class TooltipMark : MonoBehaviour { }

        private static void StyleTooltip(GameObject tip)
        {
            foreach (TMP_Text t in tip.GetComponentsInChildren<TMP_Text>(true))
                (t.GetComponent<GoldGuard>() ?? t.gameObject.AddComponent<GoldGuard>()).RewriteTags = true;
            if (!PanelsEnabled.Value || tip.transform.childCount == 0) return;

            // The box is the prefab's first child: the game itself keeps that one inside the screen.
            Transform box = tip.transform.GetChild(0);
            Image board = box.GetComponent<Image>();
            if (board == null || !board.enabled) return;

            // Room for the frame. The box grows with its text through a layout group, so more padding makes it bigger.
            LayoutGroup layout = box.GetComponent<LayoutGroup>();
            if (layout != null)
            {
                int pad = TooltipPadding.Value;
                RectOffset p = layout.padding;
                layout.padding = new RectOffset(Mathf.Max(p.left, pad), Mathf.Max(p.right, pad), Mathf.Max(p.top, pad), Mathf.Max(p.bottom, pad));
            }
            MakePanel(board, true);
            if (IsOrnate) box.gameObject.AddComponent<TooltipFrame>();
        }

        // Fits the frame to the tooltip. Its size is only known once it is shown and the text is laid out, and it
        // changes with the text, so this checks the size each frame (one compare) and redraws when it differs.
        private class TooltipFrame : MonoBehaviour
        {
            private Vector2 _size;

            private void OnEnable()
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)transform);
                Fit();
            }

            private void LateUpdate() { Fit(); }

            private void Fit()
            {
                Vector2 size = ((RectTransform)transform).rect.size;
                if ((size - _size).sqrMagnitude < 0.25f || size.x < 1f || size.y < 1f) return;
                _size = size;
                // The corners are 200 x 165 px together in the picture: at most 60% of the tooltip.
                float m = Mathf.Max(TooltipFrameScale.Value, 200f / (size.x * 0.6f), 165f / (size.y * 0.6f));
                Transform stone = transform.Find(StoneName), frame = transform.Find(FrameName), knot = transform.Find(KnotName);
                if (stone != null)
                {
                    float inset = 10f / m;
                    ((RectTransform)stone).offsetMin = new Vector2(inset, inset);
                    ((RectTransform)stone).offsetMax = new Vector2(-inset, -inset);
                }
                if (frame != null) frame.GetComponent<Image>().pixelsPerUnitMultiplier = m;
                if (knot != null) knot.gameObject.SetActive(false);   // it would sit on the last line of text
            }
        }
    }
}
