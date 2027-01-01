using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using ItemData = ItemDrop.ItemData;

namespace TheGodsForgotten
{
    // Part of Backpack: its window, under your inventory, or under the chest while one is open.
    //
    // The slots are a copy of the game's own inventory grid (InventoryGrid) that shows our storage instead of your bag.
    // Clicks go to the same game functions, so it feels the same. With a gamepad you can't walk into this window.
    internal static partial class Backpack
    {
        internal static ConfigEntry<Vector2> PanelOffset;
        internal static ConfigEntry<float> PanelScale;
        internal static ConfigEntry<SortMode> SortBy;

        private const string Ours = "TheGodsForgotten_";   // MenuColors leaves pictures with this start alone
        private const float Pad = 26f;                     // room for the steel frame
        private const float TitleHeight = 40f;
        private const float Above = 54f, Below = 14f;      // from the window's top to the slots, and from them to its bottom
        private const float Gap = 15f;                     // the same as between the bag and a chest
        private const int LeastRows = 2;

        private static InventoryGui owner;
        private static RectTransform panel;
        private static Image board;
        private static InventoryGrid grid;
        private static SideTab sortTab, takeTab, weightTab;
        private static Vector2 styledSize;
        private static float nextTabs;
        private static Inventory shown;   // the storage the window showed last

        private static void BindPanel(ConfigFile config)
        {
            PanelOffset = config.Bind(Section, "PanelOffset", Vector2.zero, "Move the backpack window from its place under the bag (x right, y down).");
            PanelScale = config.Bind(Section, "PanelScale", 1f, new ConfigDescription(
                "Size of the backpack window. At 1 its slots are as big as the bag's and line up with them.",
                new AcceptableValueRange<float>(0.5f, 1.5f)));
            SortBy = config.Bind(Section, "SortBy", SortMode.Type,
                "The order of the Sort tab: Type, Name, Weight (heaviest pile first) or Value (most valuable pile first). " +
                "Right-click the tab to change it in the game.");
        }

        private static bool PanelShown { get { return panel != null && panel.gameObject.activeInHierarchy; } }

        // ---------------------------------------------------------------- making it

        private static void MakePanel(InventoryGui gui)
        {
            if (panel != null) UnityEngine.Object.Destroy(panel.gameObject);
            owner = gui;
            styledSize = Vector2.zero;

            var go = new GameObject(Ours + "Backpack", typeof(RectTransform), typeof(LayoutElement));
            go.layer = gui.m_player.gameObject.layer;
            go.GetComponent<LayoutElement>().ignoreLayout = true;
            panel = (RectTransform)go.transform;
            panel.SetParent(gui.m_player, false);
            panel.anchorMin = panel.anchorMax = Vector2.zero;   // the bag's bottom left corner
            panel.pivot = new Vector2(0f, 1f);

            // A child, as in the game's own windows, so the tabs can sit behind the frame.
            board = new GameObject("Bkg", typeof(RectTransform)) { layer = go.layer }.AddComponent<Image>();
            board.rectTransform.SetParent(panel, false);
            board.rectTransform.anchorMin = Vector2.zero;
            board.rectTransform.anchorMax = Vector2.one;
            board.rectTransform.offsetMin = board.rectTransform.offsetMax = Vector2.zero;

            var title = new GameObject("Title", typeof(RectTransform)) { layer = go.layer }.AddComponent<TextMeshProUGUI>();
            RectTransform rt = title.rectTransform;
            rt.SetParent(panel, false);
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 1f);
            rt.offsetMin = new Vector2(Pad, -Pad - TitleHeight + 10f);
            rt.offsetMax = new Vector2(-Pad, -14f);
            title.font = gui.m_containerName.font;
            title.fontSharedMaterial = gui.m_containerName.fontSharedMaterial;
            title.fontSize = Mathf.Min(gui.m_containerName.fontSize, 28f);
            title.color = gui.m_containerName.color;
            title.alignment = TextAlignmentOptions.Center;
            title.text = ItemName;
            title.raycastTarget = false;

            // Switched off while we empty it, so nothing in the copy starts running with your bag's slots.
            bool on = gui.m_playerGrid.gameObject.activeSelf;
            gui.m_playerGrid.gameObject.SetActive(false);
            GameObject copy;
            try { copy = UnityEngine.Object.Instantiate(gui.m_playerGrid.gameObject, panel, false); }
            finally { gui.m_playerGrid.gameObject.SetActive(on); }
            copy.name = Ours + "BackpackGrid";
            grid = copy.GetComponent<InventoryGrid>();
            for (int i = grid.m_gridRoot.childCount - 1; i >= 0; i--)
                UnityEngine.Object.DestroyImmediate(grid.m_gridRoot.GetChild(i).gameObject);
            var place = (RectTransform)copy.transform;
            place.anchorMin = place.anchorMax = place.pivot = new Vector2(0f, 1f);
            // We move the rows ourselves (see Scroll). A scroll area copied along with the grid would pull them back.
            foreach (ScrollRect area in copy.GetComponentsInChildren<ScrollRect>(true)) area.enabled = false;
            MakeBar(go.layer);

            // What a click does isn't part of the copy. Take it from your bag's grid.
            InventoryGrid bag = gui.m_playerGrid;
            grid.m_onSelected = bag.m_onSelected;
            grid.m_onRightClick = bag.m_onRightClick;
            grid.m_onReleased = bag.m_onReleased;
            grid.m_onEnter = bag.m_onEnter;
            grid.OnSetTouchSelection = bag.OnSetTouchSelection;
            grid.CanDropDragOntoItem = bag.CanDropDragOntoItem;
            // Its own gamepad group that is never the active one. Sharing the bag's would move both selections at once.
            UIGroupHandler group = go.AddComponent<UIGroupHandler>();
            group.m_groupPriority = int.MinValue;
            group.SetActive(false);
            grid.m_uiGroup = group;
            copy.SetActive(true);

            sortTab = SideTab.Make(gui, panel, "Sort", "SideTab_sort.png", SortStorage, NextOrder);
            takeTab = SideTab.Make(gui, panel, "Take All", "SideTab_takeall.png", TakeAll);
            if (takeTab.Tip != null)
            {
                takeTab.Tip.m_topic = "Take All";
                takeTab.Tip.m_text = "Move everything to your bag. What doesn't fit stays here.";
            }
            weightTab = SideTab.Make(gui, panel, "Weight", "SideTab_weight.png");
            if (weightTab.Tip != null) weightTab.Tip.m_topic = "Weight";
            SetSortTip();
            AddWings(title);
        }

        // The red wings beside window titles are in a version that may not be here, so ask for them by name.
        private static void AddWings(TMP_Text title)
        {
            MethodInfo wings = typeof(MenuColors).GetMethod("WingTitle", BindingFlags.Static | BindingFlags.NonPublic);
            if (wings == null || wings.GetParameters().Length != 4) return;
            try { wings.Invoke(null, new object[] { title, panel, false, new Component[0] }); }
            catch (Exception ex) { Plugin.Log.LogWarning("Backpack: the title wings failed.\n" + ex); }
        }

        private static void SetSortTip()
        {
            if (sortTab == null || sortTab.Tip == null) return;
            sortTab.Tip.m_topic = "Sort";
            sortTab.Tip.m_text = "Click: sort by " + SortBy.Value.ToString().ToLowerInvariant() + "\nRight-click: change the order";
        }

        private static void SortStorage()
        {
            // Not while you hold an item: joining piles could remove the one you picked up.
            if (storage == null || owner == null || dragRef(owner) != null) return;
            InventorySort.Sort(storage, SortBy.Value, true, 0, storage.GetHeight());
            owner.m_moveItemEffects.Create(owner.transform.position, Quaternion.identity);
        }

        private static void TakeAll()
        {
            Player player = Player.m_localPlayer;
            if (storage == null || owner == null || player == null || player.IsTeleporting()) return;
            setupDrag.Invoke(owner, new object[] { null, null, 1 });   // let go of what you hold, as with a chest
            Inventory bag = player.GetInventory();
            bool moved = false;
            foreach (ItemData item in new List<ItemData>(storage.GetAllItems()))
            {
                if (!bag.CanAddItem(item, 1)) continue;
                moved = true;
                // When only part of a pile fits, the game leaves the rest in item.m_stack, so that stays in here.
                if (bag.AddItem(item)) storage.RemoveItem(item);
                else changed.Invoke(storage, new object[] { false, false });
            }
            if (moved) owner.m_moveItemEffects.Create(owner.transform.position, Quaternion.identity);
            if (storage.NrOfItems() > 0) Say("No room for everything");
        }

        private static void NextOrder()
        {
            SortBy.Value = (SortMode)(((int)SortBy.Value + 1) % 4);
            SetSortTip();
            Say("Sort by " + SortBy.Value.ToString().ToLowerInvariant());
        }

        // ---------------------------------------------------------------- every frame while the inventory is open

        private static readonly MethodInfo setupDrag = AccessTools.Method(typeof(InventoryGui), "SetupDragItem");

        private static void UpdatePanel(InventoryGui gui, Player player)
        {
            Follow(player);
            // Took it off while holding something from it: let go, it is still in there.
            if (shown != null && shown != storage && dragFromRef(gui) == shown)
                setupDrag.Invoke(gui, new object[] { null, null, 1 });
            shown = storage;
            if (storage == null)
            {
                if (panel != null && panel.gameObject.activeSelf) panel.gameObject.SetActive(false);
                return;
            }
            if (owner != gui || panel == null) MakePanel(gui);
            if (!panel.gameObject.activeSelf) panel.gameObject.SetActive(true);

            RectTransform bag = gui.m_player;
            Rect bagBoard = SideTab.Board(bag, bag);
            float cell = grid.m_elementSpace, top, scale;
            float room = RoomBelow(gui, bagBoard, out top);
            int rows = storage.GetHeight();
            int visible = RowsThatFit(room, cell, rows, PanelScale.Value, out scale);

            // As wide as the bag, with the slots right under the bag's slots.
            var bagSlots = (RectTransform)gui.m_playerGrid.transform;
            float slotsLeft = SideTab.RectIn(bagSlots, bag).xMin - bagBoard.xMin;
            var size = new Vector2(bagBoard.width, visible * cell + Above + Below);
            if ((styledSize - size).sqrMagnitude > 0.01f)
            {
                // The grid places its boxes by its own width, so the size comes first.
                styledSize = size;
                panel.sizeDelta = size;
                var place = (RectTransform)grid.transform;
                place.sizeDelta = new Vector2(bagSlots.rect.width, visible * cell);
                place.anchoredPosition = new Vector2(slotsLeft, -Above);
                // The game centres the slots in the grid's width.
                PlaceBar(slotsLeft + (bagSlots.rect.width + Columns * cell) / 2f, visible * cell);
                MenuColors.StylePanel(board, true);
                nextTabs = 0f;
            }
            // Now and then, because the tabs take their size from the bag, which may not have its own yet the first time.
            if (Time.unscaledTime >= nextTabs)
            {
                nextTabs = Time.unscaledTime + 0.25f;
                SideTab.Stack(gui, Vector2.zero, sortTab, takeTab, weightTab);
            }
            panel.localScale = new Vector3(scale, scale, 1f);
            panel.anchoredPosition = new Vector2(bagBoard.xMin - bag.rect.xMin + PanelOffset.Value.x, top - bag.rect.yMin);
            grid.UpdateInventory(storage, null, dragRef(gui) != null ? dragItemRef(gui) : null);
            Scroll(rows, visible, cell);

            float all = storage.GetTotalWeight(), felt = Carried(all);
            string text = Mathf.CeilToInt(felt).ToString();
            if (weightTab.Label.text != text) weightTab.Label.text = text;
            if (weightTab.Tip != null)
                weightTab.Tip.m_text = "What is in here weighs " + all.ToString("0.#") + ".\nOn your back it counts as " + felt.ToString("0.#") + ".";
        }

        // ---------------------------------------------------------------- where it goes

        private static readonly Vector3[] corners = new Vector3[4];

        // The window starts below the bag, or below the open chest. Returns the room from there to the end of the screen.
        private static float RoomBelow(InventoryGui gui, Rect bagBoard, out float top)
        {
            RectTransform bag = gui.m_player;
            top = bagBoard.yMin;
            if (gui.m_container != null && gui.m_container.gameObject.activeInHierarchy)
                top = Mathf.Min(top, SideTab.Board(gui.m_container, bag).yMin);
            top -= Gap + PanelOffset.Value.y;

            Canvas canvas = gui.GetComponentInParent<Canvas>();
            if (canvas == null) return float.MaxValue;
            ((RectTransform)canvas.rootCanvas.transform).GetWorldCorners(corners);
            return top - bag.InverseTransformPoint(corners[0]).y - 2f;
        }

        // How many rows fit at the wanted size. The others are reached by scrolling, so the slots keep the size of the bag's
        // and stay under them. Only when not even two rows fit does the window shrink.
        internal static int RowsThatFit(float room, float cell, int rows, float wanted, out float scale)
        {
            float fit = (room / wanted - Above - Below) / cell;
            int visible = fit >= rows ? rows : Mathf.Max(Mathf.FloorToInt(fit), Mathf.Min(LeastRows, rows));
            scale = Mathf.Min(wanted, Mathf.Max(0.4f, room / (visible * cell + Above + Below)));
            return visible;
        }

        // ---------------------------------------------------------------- scrolling

        private static readonly AccessTools.FieldRef<InventoryGrid, List<InventoryElement>> boxesRef =
            AccessTools.FieldRefAccess<InventoryGrid, List<InventoryElement>>("m_elements");

        private static Scrollbar bar;
        private static int firstRow;       // the row at the top of the window
        private static float nextWheel;

        // A thin bar between the last slot and the frame, shown only when there are more rows than fit.
        private static void MakeBar(int layer)
        {
            var track = new GameObject(Ours + "Scroll", typeof(RectTransform), typeof(Image)) { layer = layer };
            var rt = (RectTransform)track.transform;
            rt.SetParent(panel, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            track.GetComponent<Image>().color = Color.clear;   // can't be seen, but makes the bar easier to grab

            Image handle = new GameObject(Ours + "Handle", typeof(RectTransform)) { layer = layer }.AddComponent<Image>();
            handle.rectTransform.SetParent(rt, false);
            handle.rectTransform.offsetMin = new Vector2(4f, 0f);
            handle.rectTransform.offsetMax = new Vector2(-4f, 0f);
            handle.color = MenuColors.Accent.Value;

            bar = track.AddComponent<Scrollbar>();
            bar.transition = Selectable.Transition.None;
            bar.navigation = new Navigation { mode = Navigation.Mode.None };
            bar.targetGraphic = handle;
            bar.handleRect = handle.rectTransform;
            bar.direction = Scrollbar.Direction.TopToBottom;
            bar.onValueChanged.AddListener(at => firstRow = Mathf.RoundToInt(at * HiddenRows));
            track.SetActive(false);
        }

        private static int HiddenRows { get { return bar.numberOfSteps - 1; } }

        private static void PlaceBar(float slotsRight, float height)
        {
            var rt = (RectTransform)bar.transform;
            rt.sizeDelta = new Vector2(14f, height);
            // Closer to the slots than to the frame, whose edge has some thickness.
            rt.anchoredPosition = new Vector2(slotsRight + Mathf.Max(2f, (panel.sizeDelta.x - slotsRight) * 0.35f), -Above);
        }

        // Moves the rows up by the ones you scrolled past, and switches off every slot outside the window.
        private static void Scroll(int rows, int visible, float cell)
        {
            int hidden = rows - visible;
            if (bar.gameObject.activeSelf != hidden > 0) bar.gameObject.SetActive(hidden > 0);
            if (hidden > 0)
            {
                float wheel = ZInput.GetMouseScrollWheel();
                if (wheel != 0f && Time.unscaledTime >= nextWheel && !RecipeBookWindow.BlocksInput
                    && panel.rect.Contains((Vector2)panel.InverseTransformPoint(ZInput.pointerPosition)))
                {
                    nextWheel = Time.unscaledTime + 0.04f;
                    firstRow += wheel > 0f ? -1 : 1;
                }
            }
            firstRow = Mathf.Clamp(firstRow, 0, hidden);
            if (hidden > 0)
            {
                bar.numberOfSteps = hidden + 1;
                bar.size = (float)visible / rows;
                bar.SetValueWithoutNotify((float)firstRow / hidden);
            }

            var place = (RectTransform)grid.transform;
            RectTransform root = grid.m_gridRoot;
            float now = place.InverseTransformPoint(root.TransformPoint(new Vector3(0f, root.rect.yMax, 0f))).y;
            float want = place.rect.yMax + firstRow * cell;
            if (Mathf.Abs(want - now) > 0.01f) root.localPosition += new Vector3(0f, want - now, 0f);

            List<InventoryElement> boxes = boxesRef(grid);
            for (int i = 0; i < boxes.Count; i++)
            {
                int row = i / Columns;
                bool show = row >= firstRow && row < firstRow + visible;
                if (boxes[i].gameObject.activeSelf != show) boxes[i].gameObject.SetActive(show);
            }
        }

        [HarmonyPatch]
        private static class PanelPatches
        {
            private static bool failed;

            [HarmonyPatch(typeof(InventoryGui), "UpdateInventory")]
            [HarmonyPostfix]
            private static void AfterInventory(InventoryGui __instance, Player player)
            {
                if (failed) return;
                try { UpdatePanel(__instance, player); }
                catch (Exception ex)
                {
                    failed = true;   // this runs every frame, so report it once and stop
                    if (panel != null) panel.gameObject.SetActive(false);
                    Plugin.Log.LogError("Backpack: the window failed. What is in the backpack is safe.\n" + ex);
                }
            }
        }
    }
}
