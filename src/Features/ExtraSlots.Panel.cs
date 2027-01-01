using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using ItemData = ItemDrop.ItemData;

namespace TheGodsForgotten
{
    // Part of ExtraSlots: the panel beside the inventory, and the hotkeys.
    //
    // The game draws one box for every cell of the bag, our 3 rows included (InventoryGrid.UpdateGui). Right after it
    // does, we move the boxes of our rows onto the panel. They stay the game's own boxes, so dragging, tooltips,
    // right-click, amounts and the marks from SlotMarks all work by themselves.
    internal static partial class ExtraSlots
    {
        internal static ConfigEntry<bool> ShowNames, ShowPictures, DimWrongSlots, Hotkeys;
        internal static ConfigEntry<Vector2> PanelOffset;
        internal static ConfigEntry<float> PanelScale;
        private static readonly Dictionary<Kind, ConfigEntry<KeyboardShortcut>[]> keys =
            new Dictionary<Kind, ConfigEntry<KeyboardShortcut>[]>();

        private static void BindPanel(ConfigFile config)
        {
            ShowNames = config.Bind(Section, "ShowNames", true,
                "Show a slot's name (Head, Back...) or its hotkey in the corner of the slot.");
            ShowPictures = config.Bind(Section, "ShowPictures", true, "Show a faint picture of what goes in an empty slot.");
            DimWrongSlots = config.Bind(Section, "DimWrongSlots", true,
                "While you drag an item, darken the slots it doesn't fit.");
            PanelOffset = config.Bind(Section, "PanelOffset", Vector2.zero, "Move the panel from its place in the middle (x right, y down).");
            PanelScale = config.Bind(Section, "PanelScale", 1f, new ConfigDescription(
                "Size of the panel. It also shrinks by itself when there is too little room beside the crafting window.",
                new AcceptableValueRange<float>(0.5f, 1.5f)));
            Hotkeys = config.Bind(Section, "Hotkeys", true, "Use the arrow, food and mead slots with the keys below.");
            BindKeys(config, Kind.Arrows, "Arrows", KeyCode.Alpha1, "Load the arrows in arrow slot ");
            BindKeys(config, Kind.Food, "Food", KeyCode.Alpha4, "Eat the food in food slot ");
            BindKeys(config, Kind.Mead, "Mead", KeyCode.Alpha7, "Drink the mead in mead slot ");
        }

        private static void BindKeys(ConfigFile config, Kind kind, string name, KeyCode first, string what)
        {
            var entries = new ConfigEntry<KeyboardShortcut>[3];
            for (int i = 0; i < 3; i++)
                entries[i] = config.Bind(Section, name + "Key" + (i + 1), new KeyboardShortcut(first + i, KeyCode.LeftAlt), what + (i + 1) + ".");
            keys[kind] = entries;
        }

        // ---------------------------------------------------------------- where the slots go

        private const float Pad = 26f;         // room for the steel frame
        private const float Column = 3.25f;    // where the mead column and the keys start, in slots from the left
        private const float Bottom = 3.2f;     // where the bottom row starts
        private const float Wide = Column + 3f, High = Bottom + 1f;

        // A slot's place in the panel, counted in slots from the top left.
        private static Vector2 PlaceOf(int slot)
        {
            int n = Numbers[slot];
            switch (Slots[slot])
            {
                case Kind.Head: return new Vector2(0.5f, 0f);
                case Kind.Chest: return new Vector2(0.5f, 1f);
                case Kind.Legs: return new Vector2(0.5f, 2f);
                case Kind.Back: return new Vector2(1.5f, 0f);
                case Kind.Utility: return new Vector2(1.5f, 1f + n);
                case Kind.Mead: return new Vector2(Column, n);
                case Kind.Food: return new Vector2(Column + 1f, n);
                case Kind.Arrows: return new Vector2(Column + 2f, n);
                case Kind.Item: return new Vector2(n, Bottom);
                default: return new Vector2(Column + n, Bottom);
            }
        }

        // ---------------------------------------------------------------- the panel

        private static readonly AccessTools.FieldRef<InventoryGrid, List<InventoryElement>> boxesRef =
            AccessTools.FieldRefAccess<InventoryGrid, List<InventoryElement>>("m_elements");
        private static readonly AccessTools.FieldRef<InventoryGrid, Vector2i> selectedRef =
            AccessTools.FieldRefAccess<InventoryGrid, Vector2i>("m_selected");

        private const string Ours = "TheGodsForgotten_";   // MenuColors leaves pictures with this start alone
        private static RectTransform panel;
        private static InventoryGui panelOwner;

        private static void MakePanel(InventoryGui gui)
        {
            panelOwner = gui;
            var go = new GameObject(Ours + "ExtraSlots", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            go.layer = gui.m_player.gameObject.layer;
            go.GetComponent<LayoutElement>().ignoreLayout = true;
            panel = (RectTransform)go.transform;
            panel.SetParent(gui.m_player, false);
            panel.SetAsFirstSibling();   // behind the slots
            panel.anchorMin = panel.anchorMax = new Vector2(1f, 1f);
            panel.pivot = new Vector2(0f, 1f);
            float cell = gui.m_playerGrid.m_elementSpace;
            panel.sizeDelta = new Vector2(Wide * cell + Pad * 2f, High * cell + Pad * 2f);
            MenuColors.StylePanel(go.GetComponent<Image>(), true);
        }

        private const float Edge = 6f;   // the least room kept on both sides of the panel

        internal static bool PanelShown { get { return panel != null && panel.gameObject.activeInHierarchy; } }

        // Puts the panel in the middle between the tabs beside your bag and what is on the right (the crafting window, or
        // the Recipes button that sticks out beside it), with its top level with the top of the bag. It gets smaller when
        // there is too little room.
        private static void PlacePanel(InventoryGui gui)
        {
            RectTransform bag = gui.m_player;
            Rect board = SideTab.Board(bag, bag);
            float left = Mathf.Max(board.xMax, Mathf.Max(RightOf(gui.m_armor, bag), RightOf(gui.m_weight, bag)));
            float scale;
            float x = Middle(left, LeftOfCrafting(gui, bag), panel.sizeDelta.x, PanelScale.Value, out scale);
            panel.localScale = new Vector3(scale, scale, 1f);
            panel.anchoredPosition = new Vector2(x - bag.rect.xMax + PanelOffset.Value.x,
                                                 board.yMax - bag.rect.yMax - PanelOffset.Value.y);
        }

        // Where a panel this wide starts to be in the middle between left and right, and how big it can be there.
        internal static float Middle(float left, float right, float width, float wanted, out float scale)
        {
            scale = wanted;
            if (right <= left) return left + Edge;   // nothing on the right, or no room at all
            scale = Mathf.Min(wanted, Mathf.Max(0.5f, (right - left - 2f * Edge) / width));
            return Mathf.Max(left + Edge, (left + right - width * scale) / 2f);
        }

        // Where the windows on the right begin, in the bag's own space.
        private static float LeftOfCrafting(InventoryGui gui, RectTransform bag)
        {
            float left = float.MaxValue;
            foreach (RectTransform window in new[] { gui.m_crafting, gui.m_info })
                if (window != null && window.gameObject.activeInHierarchy)
                    left = Mathf.Min(left, SideTab.Board(window, bag).xMin);
            var recipes = gui.m_info != null ? gui.m_info.Find(RecipeBook.ButtonName) as RectTransform : null;
            if (recipes != null && recipes.gameObject.activeInHierarchy)
                left = Mathf.Min(left, SideTab.RectIn(recipes, bag).xMin);
            return left < float.MaxValue ? left : float.MinValue;
        }

        // How far right the tab holding this text reaches, in the bag's own space.
        private static float RightOf(TMP_Text text, RectTransform bag)
        {
            if (text == null) return float.MinValue;
            Transform tab = text.transform;
            while (tab.parent != null && tab.parent != bag) tab = tab.parent;
            if (tab.parent != bag || !tab.gameObject.activeInHierarchy) return float.MinValue;
            return SideTab.RectIn((RectTransform)tab, bag).xMax;
        }

        private static void LayOut(InventoryGrid grid)
        {
            InventoryGui gui = InventoryGui.instance;
            if (gui == null || grid != gui.m_playerGrid || !IsBag(grid.GetInventory())) return;
            Inventory inv = grid.GetInventory();
            if (panel == null || panelOwner != gui) MakePanel(gui);
            PlacePanel(gui);

            // The game made the grid's area tall enough for all rows. Ours aren't there any more.
            float cell = grid.m_elementSpace;
            grid.m_gridRoot.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, bagRows * cell);

            ItemData dragged = dragRef(gui) != null ? dragItemRef(gui) : null;
            List<InventoryElement> boxes = boxesRef(grid);
            int first = bagRows * inv.GetWidth();
            bool any = false;
            for (int i = first; i < boxes.Count; i++)
            {
                InventoryElement box = boxes[i];
                int slot = i - first;
                bool show = slot < Slots.Length && (SlotOn(slot) || box.m_used);
                if (box.gameObject.activeSelf != show) box.gameObject.SetActive(show);
                if (!show) continue;
                any = true;

                Vector2 place = Slots[slot] == Kind.None ? new Vector2(Column + Numbers[slot], Bottom) : PlaceOf(slot);
                var rt = (RectTransform)box.transform;
                if (rt.localScale != panel.localScale) rt.localScale = panel.localScale;
                Vector3 want = panel.TransformPoint(new Vector3(Pad + (place.x + 0.5f) * cell, -Pad - (place.y + 0.5f) * cell, 0f));
                rt.position += want - rt.TransformPoint(rt.rect.center);

                Dress(box, slot, dragged);
            }
            if (panel.gameObject.activeSelf != any) panel.gameObject.SetActive(any);

            // A gamepad can walk onto the cells that aren't slots. Step back to the last real one.
            Vector2i selected = selectedRef(grid);
            int at = SlotAt(inv, selected);
            while (at > 0 && !SlotUsable(inv, at) && at % inv.GetWidth() > 0) at--;
            if (at >= 0) selectedRef(grid) = CellOf(inv, at);
        }

        // Our own parts of a box: name or hotkey, faint picture, and the dark cover while dragging.
        private class Extras : MonoBehaviour
        {
            internal int Slot = -1;
            internal TMP_Text Name;
            internal Image Picture, Cover;
        }

        private static void Dress(InventoryElement box, int slot, ItemData dragged)
        {
            Extras extras;
            if (!box.TryGetComponent(out extras))
            {
                extras = box.gameObject.AddComponent<Extras>();
                Transform binding = box.transform.Find("binding");   // the text that shows 1-8 on the hotbar row
                extras.Name = binding != null ? binding.GetComponent<TMP_Text>() : null;
                if (extras.Name != null) FitName(extras.Name);
                extras.Picture = MakeImage(box.transform, "Picture", 14f);
                extras.Picture.preserveAspect = true;
                extras.Picture.color = new Color(1f, 1f, 1f, 0.3f);
                if (box.m_icon != null && box.m_icon.transform.parent == box.transform)
                    extras.Picture.transform.SetSiblingIndex(box.m_icon.transform.GetSiblingIndex());
                extras.Cover = MakeImage(box.transform, "Cover", 2f);
                extras.Cover.color = new Color(0f, 0f, 0f, 0.7f);
            }
            if (extras.Slot != slot)
            {
                extras.Slot = slot;
                extras.Picture.sprite = PictureOf(Slots[slot]);
            }
            Show(extras.Picture, ShowPictures.Value && !box.m_used && extras.Picture.sprite != null);
            Show(extras.Cover, DimWrongSlots.Value && dragged != null && !Fits(slot, dragged));
            if (extras.Name != null)
            {
                string name = ShowNames.Value ? NameOf(slot) : "";
                if (extras.Name.text != name) extras.Name.text = name;
                Show(extras.Name, name != "");
            }
        }

        private static void Show(Behaviour part, bool on)
        {
            if (part.enabled != on) part.enabled = on;
        }

        private static Image MakeImage(Transform box, string name, float inset)
        {
            var go = new GameObject(Ours + name, typeof(RectTransform), typeof(Image));
            go.layer = box.gameObject.layer;
            var rt = (RectTransform)go.transform;
            rt.SetParent(box, false);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(inset, inset);
            rt.offsetMax = new Vector2(-inset, -inset);
            Image image = go.GetComponent<Image>();
            image.raycastTarget = false;   // never in the way of a click
            return image;
        }

        // The game's text box is made for one digit. Give it the width of the slot.
        private static void FitName(TMP_Text text)
        {
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.enableAutoSizing = true;
            text.fontSizeMin = 8f;
            text.fontSizeMax = 13f;
            text.alignment = TextAlignmentOptions.TopLeft;
            text.raycastTarget = false;
            RectTransform rt = text.rectTransform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.sizeDelta = new Vector2(-10f, 16f);
            rt.anchoredPosition = new Vector2(0f, -4f);
        }

        private static string NameOf(int slot)
        {
            Kind kind = Slots[slot];
            if (IsWorn(kind)) return kind.ToString();
            ConfigEntry<KeyboardShortcut>[] entries;
            if (!Hotkeys.Value || !keys.TryGetValue(kind, out entries)) return "";
            KeyboardShortcut key = entries[Numbers[slot]].Value;
            if (key.MainKey == KeyCode.None) return "";
            string text = "";
            foreach (KeyCode held in key.Modifiers) text += held.ToString().Replace("Left", "").Replace("Right", "") + "+";
            return text + key.MainKey.ToString().Replace("Alpha", "");
        }

        private static readonly Dictionary<Kind, Sprite> pictures = new Dictionary<Kind, Sprite>();

        // The faint pictures: ChatGPT's steel icons, src/Assets/ExtraSlot_<name>.png.
        private static Sprite PictureOf(Kind kind)
        {
            Sprite sprite;
            if (kind == Kind.None || pictures.TryGetValue(kind, out sprite)) return kind == Kind.None ? null : pictures[kind];
            string file = kind == Kind.Mead ? "potion" : kind == Kind.Arrows ? "ammo" : kind.ToString().ToLowerInvariant();
            sprite = Util.LoadSprite("ExtraSlot_" + file + ".png");
            if (sprite != null) sprite.name = sprite.texture.name = Ours + "ExtraSlot_" + file;
            return pictures[kind] = sprite;
        }

        private static bool panelFailed;

        [HarmonyPatch]
        private static class PanelPatches
        {
            [HarmonyPatch(typeof(InventoryGrid), "UpdateGui")]
            [HarmonyPostfix]
            private static void AfterGrid(InventoryGrid __instance)
            {
                if (panelFailed) return;
                try { LayOut(__instance); }
                catch (Exception ex)
                {
                    panelFailed = true;   // this runs every frame, so report it once and stop
                    Plugin.Log.LogError("ExtraSlots: the panel failed. The slots now show as rows under the inventory.\n" + ex);
                }
            }
        }

        // ---------------------------------------------------------------- hotkeys

        private static int keyFrame = -1, keySlot = -1;

        // The slot whose hotkey was pressed this frame, or -1. Extra keys held down (running, walking) don't matter.
        private static int PressedSlot()
        {
            if (keyFrame == Time.frameCount) return keySlot;
            keyFrame = Time.frameCount;
            keySlot = -1;
            if (!Hotkeys.Value || !Util.CanUseHotkeys()) return -1;
            for (int i = 0; i < Slots.Length; i++)
            {
                ConfigEntry<KeyboardShortcut>[] entries;
                if (!SlotOn(i) || !keys.TryGetValue(Slots[i], out entries)) continue;
                KeyboardShortcut key = entries[Numbers[i]].Value;
                if (key.MainKey == KeyCode.None || !ZInput.GetKeyDown(key.MainKey, false)) continue;
                bool held = true;
                foreach (KeyCode other in key.Modifiers) held &= ZInput.GetKey(other, false);
                if (held) return keySlot = i;
            }
            return -1;
        }

        private static void UseSlot(Player player, int slot)
        {
            Inventory inv = player.GetInventory();
            ItemData item = ItemIn(inv, slot);
            if (item == null || player.IsDead()) return;
            if (Slots[slot] != Kind.Arrows) player.UseItem(inv, item, true);   // true: use it on yourself, not on what you look at
            else if (item.IsEquipable()) player.EquipItem(item);
        }

        [HarmonyPatch]
        private static class HotkeyPatches
        {
            [HarmonyPatch(typeof(Player), "Update")]
            [HarmonyPostfix]
            private static void UseHotkey(Player __instance)
            {
                if (__instance != Player.m_localPlayer) return;
                int slot = PressedSlot();
                if (slot >= 0) UseSlot(__instance, slot);
            }

            // Alt+1 is our key, so the game must not also use hotbar slot 1.
            [HarmonyPatch(typeof(ZInput), "GetButtonDown")]
            [HarmonyPrefix]
            private static bool OnlyOurs(ref bool __result)
            {
                if (PressedSlot() < 0) return true;
                __result = false;
                return false;
            }
        }
    }
}
