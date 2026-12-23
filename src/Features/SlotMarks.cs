using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // Feature: see what an item is without pointing at it. Three marks on item slots:
    //  - an edge in the colour of the item's quality tier (Common and gear without a tier stay plain);
    //  - gold stars instead of the small level number: level 1 has none, level 2 has one star, and so on;
    //  - the durability bar goes green, yellow, orange, red as the item wears out (the game's is always white).
    //
    // Where: the inventory and chests are both an InventoryGrid, and the bar with slots 1-8 on the main screen
    // is a HotkeyBar. The game refreshes them every frame in InventoryGrid.UpdateGui and HotkeyBar.UpdateIcons,
    // so we run right after those two and set our marks for whatever item is in each slot now.
    //
    // Keeping it cheap: changing a picture's normal colour makes Unity rebuild the window's drawing data, and
    // the game puts its own colour back every frame. So we use the CanvasRenderer's colour instead: a tint laid
    // over the finished picture, with no rebuild. It also keeps MenuColors from turning our gold stars blue.
    [Feature(370)]
    internal static class SlotMarks
    {
        private const string Section = "SlotMarks";
        private const string Prefix = "TheGodsForgotten_Mark";   // MenuColors leaves textures with this start alone

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<bool> Hotbar;
        internal static ConfigEntry<bool> TierEdges;
        internal static ConfigEntry<float> EdgeWidth;
        internal static ConfigEntry<float> EdgeOpacity;
        internal static ConfigEntry<bool> Stars;
        internal static ConfigEntry<float> StarSize;
        internal static ConfigEntry<int> MaxStars;
        internal static ConfigEntry<Color> StarColor;
        internal static ConfigEntry<bool> DurabilityColors;
        internal static ConfigEntry<Color> DurabilityGood;
        internal static ConfigEntry<Color> DurabilityWorn;
        internal static ConfigEntry<Color> DurabilityLow;
        internal static ConfigEntry<Color> DurabilityBad;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Show an item's quality tier, level and wear on its slot in the inventory, in chests and on the hotbar.");
            Hotbar = config.Bind(Section, "Hotbar", true, "Also show the marks on the hotbar (slots 1-8 on the main screen).");
            TierEdges = config.Bind(Section, "TierEdges", true,
                "A coloured edge around items with a quality tier, in the tier's Colour from [QualityTiers.<tier>]. Common stays plain.");
            EdgeWidth = config.Bind(Section, "EdgeWidth", 2f, new ConfigDescription(
                "How thick the coloured edge is.", new AcceptableValueRange<float>(0.5f, 6f)));
            EdgeOpacity = config.Bind(Section, "EdgeOpacity", 0.95f, new ConfigDescription(
                "How solid the coloured edge is (0 = invisible, 1 = solid).", new AcceptableValueRange<float>(0f, 1f)));
            Stars = config.Bind(Section, "Stars", true,
                "Show stars instead of the item's level number: level 1 = no star, level 2 = one star, and so on.");
            StarSize = config.Bind(Section, "StarSize", 12f, new ConfigDescription(
                "How big each star is.", new AcceptableValueRange<float>(6f, 24f)));
            MaxStars = config.Bind(Section, "MaxStars", 4, new ConfigDescription(
                "Items with more stars than this show their level number instead, so the slot doesn't fill up.",
                new AcceptableValueRange<int>(1, 8)));
            StarColor = config.Bind(Section, "StarColor", new Color(1f, 0.82f, 0.25f, 1f), "Colour of the stars.");
            DurabilityColors = config.Bind(Section, "DurabilityColors", true,
                "Colour the durability bar by how worn the item is. As in the normal game, the bar shows once an item is damaged.");
            DurabilityGood = config.Bind(Section, "DurabilityAbove75", new Color(0.16f, 0.75f, 0.12f, 1f), "Bar colour above 75% durability.");
            DurabilityWorn = config.Bind(Section, "DurabilityAbove50", new Color(0.85f, 0.78f, 0.1f, 1f), "Bar colour from 50% to 75% durability.");
            DurabilityLow = config.Bind(Section, "DurabilityAbove25", new Color(0.9f, 0.42f, 0.08f, 1f), "Bar colour from 25% to 50% durability.");
            DurabilityBad = config.Bind(Section, "DurabilityBelow25", new Color(0.85f, 0.1f, 0.08f, 1f), "Bar colour below 25% durability.");

            if (!Enabled.Value) return;
            Plugin.Harmony.PatchAll(typeof(Patches));
        }

        // ---------------------------------------------------------------- one slot

        // Sits on a slot and holds its marks. Added the first time a slot has an item that needs one.
        private class Marks : MonoBehaviour
        {
            internal Image Edge;
            internal readonly List<Image> StarImages = new List<Image>();
            internal GuiBar Bar;
            internal Image BarImage;
            internal TMP_Text Number;       // our own level number, only on the hotbar (see ShowNumber)
            internal int NumberLevel;
        }

        // Sets one slot's marks for the item in it (null = empty slot).
        // icon is where the edge goes: just behind it. number is the game's level number (the hotbar has none).
        private static void Mark(GameObject slot, ItemDrop.ItemData item, Image icon, Graphic number, GuiBar bar)
        {
            Marks m;
            if (!slot.TryGetComponent(out m))
            {
                if (item == null) return;
                m = slot.AddComponent<Marks>();
            }

            // Tier edge.
            Color tier = Color.clear;
            bool edge = item != null && TierEdges.Value && QualityTiers.EdgeColour(item, out tier);
            if (edge && m.Edge == null) m.Edge = MakeEdge(slot.transform, icon);
            if (m.Edge != null)
            {
                if (m.Edge.enabled != edge) m.Edge.enabled = edge;
                if (edge)
                {
                    m.Edge.pixelsPerUnitMultiplier = 2f / EdgeWidth.Value;   // the picture's line is 2 pixels thick
                    tier.a = EdgeOpacity.Value;
                    m.Edge.canvasRenderer.SetColor(tier);
                }
            }

            // Stars. A level above MaxStars + 1 keeps the number.
            int level = item != null && Stars.Value && item.m_shared.m_maxQuality > 1 ? item.m_quality : 0;
            bool useStars = level > 0 && level - 1 <= MaxStars.Value;
            int stars = useStars ? level - 1 : 0;
            while (m.StarImages.Count < stars) m.StarImages.Add(MakeStar(slot.transform));
            for (int i = 0; i < m.StarImages.Count; i++)
            {
                Image star = m.StarImages[i];
                bool on = i < stars;
                if (star.enabled != on) star.enabled = on;
                if (!on) continue;
                float size = StarSize.Value;
                star.rectTransform.sizeDelta = new Vector2(size, size);
                star.rectTransform.anchoredPosition = new Vector2(-4f - i * size * 0.92f, -4f);
                star.canvasRenderer.SetColor(StarColor.Value);
            }
            // The number is made see-through rather than switched off: the game switches it on every frame.
            if (number != null) number.canvasRenderer.SetAlpha(useStars ? 0f : 1f);
            else ShowNumber(m, slot.transform, useStars ? 0 : level);

            // Durability bar. A broken item keeps the game's red blinking.
            if (bar == null) return;
            if (m.Bar != bar)
            {
                m.Bar = bar;
                m.BarImage = bar.m_bar != null ? bar.m_bar.GetComponent<Image>() : null;
            }
            if (m.BarImage == null || item == null || !item.m_shared.m_useDurability) return;
            m.BarImage.canvasRenderer.SetColor(
                DurabilityColors.Value && item.m_durability > 0f ? BarColour(item.GetDurabilityPercentage()) : Color.white);
        }

        // The game shows no level number on the hotbar, so an item with too many stars needs one from us. It is a
        // copy of the slot's key number ("binding", top left) so the lettering matches, moved to the top right.
        private static void ShowNumber(Marks m, Transform slot, int level)
        {
            if (level == m.NumberLevel) return;
            m.NumberLevel = level;
            if (m.Number == null)
            {
                Transform key = slot.Find("binding");
                if (level == 0 || key == null) return;
                GameObject go = UnityEngine.Object.Instantiate(key.gameObject, slot);
                go.name = Prefix + "Number";
                m.Number = go.GetComponent<TMP_Text>();
                if (m.Number == null) return;
                m.Number.alignment = TextAlignmentOptions.TopRight;
                m.Number.raycastTarget = false;
                RectTransform rt = m.Number.rectTransform;
                rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(1f, 1f);
                rt.anchoredPosition = new Vector2(-4f, -2f);
                rt.sizeDelta = new Vector2(30f, 24f);
            }
            m.Number.enabled = level > 0;
            if (level > 0) m.Number.text = level.ToString();
        }

        private static Color BarColour(float share)
        {
            if (share > 0.75f) return DurabilityGood.Value;
            if (share > 0.5f) return DurabilityWorn.Value;
            if (share > 0.25f) return DurabilityLow.Value;
            return DurabilityBad.Value;
        }

        // ---------------------------------------------------------------- pictures

        private static Image MakeImage(Transform slot, string name, Sprite sprite)
        {
            var go = new GameObject(Prefix + name, typeof(RectTransform), typeof(Image));
            go.layer = slot.gameObject.layer;
            go.transform.SetParent(slot, false);
            Image img = go.GetComponent<Image>();
            img.sprite = sprite;
            img.raycastTarget = false;   // never in the way of clicking or dragging
            return img;
        }

        private static Image MakeEdge(Transform slot, Image icon)
        {
            Image img = MakeImage(slot, "Edge", EdgeSprite());
            img.type = Image.Type.Sliced;   // the line keeps its thickness, only the middle stretches
            img.fillCenter = false;
            RectTransform rt = img.rectTransform;
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(1f, 1f); rt.offsetMax = new Vector2(-1f, -1f);
            if (icon != null && icon.transform.parent == slot) rt.SetSiblingIndex(icon.transform.GetSiblingIndex());
            return img;
        }

        private static Image MakeStar(Transform slot)
        {
            Image img = MakeImage(slot, "Star", StarSprite());
            RectTransform rt = img.rectTransform;
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(1f, 1f);   // top right, more stars go to the left
            return img;
        }

        private static Sprite _edge, _star;

        // A white square ring: a solid 2 pixel line with a soft glow fading inwards. Tinted per tier.
        private static Sprite EdgeSprite()
        {
            if (_edge != null) return _edge;
            const int n = 32;
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    int d = Mathf.Min(Mathf.Min(x, n - 1 - x), Mathf.Min(y, n - 1 - y));   // pixels from the outside
                    float a = d < 2 ? 1f : 0.45f * Mathf.Clamp01(1f - (d - 1) / 8f);
                    px[y * n + x] = new Color(1f, 1f, 1f, a);
                }
            return _edge = MakeSprite("Edge", n, px, new Vector4(12, 12, 12, 12), false);
        }

        // A white five-pointed star with a dark outline, so it reads on light icons too.
        private static Sprite StarSprite()
        {
            if (_star != null) return _star;
            const int n = 64, sub = 3;
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float fill = 0f, all = 0f;
                    for (int s = 0; s < sub * sub; s++)   // several samples per pixel give smooth edges
                    {
                        float fx = (x + (s % sub + 0.5f) / sub) / n * 2f - 1f;
                        float fy = (y + (s / sub + 0.5f) / sub) / n * 2f - 1f;
                        if (InStar(fx, fy, 0.78f)) fill++;
                        if (InStar(fx, fy, 1f)) all++;
                    }
                    float v = all > 0f ? fill / all : 0f;
                    px[y * n + x] = new Color(v, v, v, all / (sub * sub) * Mathf.Lerp(0.8f, 1f, v));
                }
            return _star = MakeSprite("Star", n, px, Vector4.zero, true);
        }

        // Is this point inside a star with its points at distance r from the middle?
        private static bool InStar(float x, float y, float r)
        {
            const float step = Mathf.PI / 5f;   // from a point of the star to the next notch
            float inner = r * 0.45f;
            float a = Mathf.Abs(Mathf.Repeat(Mathf.Atan2(x, y) + step, 2f * step) - step);
            float d = Mathf.Sqrt(x * x + y * y);
            // The edge runs straight from the point (r, angle 0) to the notch (inner, angle step).
            float px = d * Mathf.Cos(a), py = d * Mathf.Sin(a);
            float nx = inner * Mathf.Cos(step), ny = inner * Mathf.Sin(step);
            return (nx - r) * py - ny * (px - r) >= 0f;
        }

        private static Sprite MakeSprite(string name, int n, Color32[] px, Vector4 border, bool smaller)
        {
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, smaller);   // smaller copies for a crisp small star
            tex.name = Prefix + name;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.SetPixels32(px);
            tex.Apply(smaller, true);
            Sprite sp = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, border);
            sp.name = Prefix + name;
            return sp;
        }

        // ---------------------------------------------------------------- hooks

        // The hotbar's slot list is of a type private to the game, so its parts are looked up by name once.
        private static readonly FieldInfo HotbarSlots = AccessTools.Field(typeof(HotkeyBar), "m_elements");
        private static readonly Type HotbarSlot = AccessTools.Inner(typeof(HotkeyBar), "ElementData");
        private static readonly FieldInfo SlotObject = AccessTools.Field(HotbarSlot, "m_go");
        private static readonly FieldInfo SlotIcon = AccessTools.Field(HotbarSlot, "m_icon");
        private static readonly FieldInfo SlotBar = AccessTools.Field(HotbarSlot, "m_durability");

        private static readonly List<ItemDrop.ItemData> BySlot = new List<ItemDrop.ItemData>();
        private static bool _failed;

        // Which item is in each of count slots.
        private static void Sort(List<ItemDrop.ItemData> items, int count, int width)
        {
            BySlot.Clear();
            for (int i = 0; i < count; i++) BySlot.Add(null);
            foreach (ItemDrop.ItemData item in items)
            {
                int i = width > 0 ? item.m_gridPos.y * width + item.m_gridPos.x : item.m_gridPos.x;
                if (i >= 0 && i < count) BySlot[i] = item;
            }
        }

        // These run every frame, so after a first error we stop instead of filling the log.
        private static void Fail(Exception ex)
        {
            _failed = true;
            Plugin.Log.LogError("SlotMarks stopped: " + ex);
        }

        [HarmonyPatch]
        private static class Patches
        {
            [HarmonyPatch(typeof(InventoryGrid), "UpdateGui")]
            [HarmonyPostfix]
            private static void Grid(List<InventoryElement> ___m_elements, Inventory ___m_inventory, int ___m_width)
            {
                if (_failed || ___m_inventory == null) return;
                try
                {
                    Sort(___m_inventory.GetAllItems(), ___m_elements.Count, ___m_width);
                    for (int i = 0; i < ___m_elements.Count; i++)
                    {
                        InventoryElement el = ___m_elements[i];
                        Mark(el.gameObject, BySlot[i], el.m_icon, el.m_quality, el.m_durability);
                    }
                }
                catch (Exception ex) { Fail(ex); }
            }

            [HarmonyPatch(typeof(HotkeyBar), "UpdateIcons")]
            [HarmonyPostfix]
            private static void Bar(HotkeyBar __instance, Player player, List<ItemDrop.ItemData> ___m_items)
            {
                if (_failed || !player || player.IsDead()) return;
                try
                {
                    var slots = (IList)HotbarSlots.GetValue(__instance);
                    Sort(___m_items, slots.Count, 0);
                    // Switched off while playing: treat every slot as empty, which hides the marks.
                    if (!Hotbar.Value) for (int i = 0; i < BySlot.Count; i++) BySlot[i] = null;
                    for (int i = 0; i < slots.Count; i++)
                        Mark((GameObject)SlotObject.GetValue(slots[i]), BySlot[i], (Image)SlotIcon.GetValue(slots[i]), null,
                            (GuiBar)SlotBar.GetValue(slots[i]));
                }
                catch (Exception ex) { Fail(ex); }
            }
        }
    }
}
