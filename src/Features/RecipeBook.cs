using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // Feature: the Recipe Book, a reference for every item and building piece in the game, also ones added by this mod and
    // by other mods. For each one it shows what it takes to make it, where, and what it is used in. You can also craft from it,
    // by the game's own rules: it unlocks nothing.
    //
    // It opens with a key, or with the button beside your character panel, above the crafting window. Press the key while
    // pointing at an item (bag, chest, crafting list) and it opens on that item's page.
    //
    //  - RecipeBook.Data.cs   reads the game's own lists: items, recipes, build pieces, smelters, cooking, fermenting.
    //  - RecipeBook.Sections.cs decides what goes together: swords, armour sets, ores and metals...
    //  - RecipeBook.Craft.cs  crafts from an item's page.
    //  - RecipeBookWindow.cs  draws the window. RecipeBookGrid.cs is the scrolling field of icons in it.
    //
    // While the book is open the game must not react to what you type. The game already has a window you type in, the one
    // for signs and portal names (TextInput). Walking, looking, the hotbar, the map, the chat and the Esc menu all ask
    // TextInput.IsVisible first, so we answer yes there and they stay quiet.
    [Feature(960)]
    internal static partial class RecipeBook
    {
        private const string Section = "RecipeBook";

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<KeyCode> OpenKey;
        internal static ConfigEntry<bool> ShowButton;
        internal static ConfigEntry<bool> StartInSearch;
        internal static ConfigEntry<bool> IncludeBuilding;
        internal static ConfigEntry<bool> CountChests;
        internal static ConfigEntry<float> ChestRange;
        internal static ConfigEntry<float> WindowScale;
        internal static ConfigEntry<float> IconSize;
        internal static ConfigEntry<bool> Crafting;
        internal static ConfigEntry<bool> NeedStation;
        internal static ConfigEntry<float> StationRange;
        internal static ConfigEntry<int> MaxAmount;
        internal static ConfigEntry<float> SecondsPerItem;
        internal static ConfigEntry<string> HideItems;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "The Recipe Book: look up any item or building piece, what it takes to make it and what it is used in. " +
                "It shows everything from the start, also what you haven't found or unlocked yet.");
            OpenKey = config.Bind(Section, "OpenKey", KeyCode.J,
                "Opens and closes the book. Press it while pointing at an item to open that item's page. None = no key.");
            ShowButton = config.Bind(Section, "ShowButton", true,
                "Show the Recipes button beside your character panel, above the crafting window.");
            StartInSearch = config.Bind(Section, "StartInSearch", true,
                "Put the cursor in the search box when the book opens, so you can type right away.");
            IncludeBuilding = config.Bind(Section, "IncludeBuilding", true,
                "Also list building pieces: crafting stations, walls, furniture, crops you plant.");
            CountChests = config.Bind(Section, "CountChests", true,
                "The \"You have\" numbers also count what is in chests near you. Off = only your bag.");
            ChestRange = config.Bind(Section, "ChestRange", 20f,
                new ConfigDescription("How near a chest must be to count, in metres.", new AcceptableValueRange<float>(1f, 60f)));
            WindowScale = config.Bind(Section, "WindowScale", 1f,
                new ConfigDescription("Size of the window. It always shrinks to fit the screen.", new AcceptableValueRange<float>(0.5f, 1.5f)));
            IconSize = config.Bind(Section, "IconSize", 78f,
                new ConfigDescription("Size of the item pictures in the lists. Bigger pictures means fewer on screen at once.",
                    new AcceptableValueRange<float>(50f, 130f)));
            Crafting = config.Bind(Section, "Crafting", true,
                "Craft from the book, with the Craft button on an item's page. You need to have unlocked it, as always.");
            NeedStation = config.Bind(Section, "NeedStation", true,
                "Crafting from the book needs the right crafting station nearby, at the right level. Off = craft anything anywhere.");
            StationRange = config.Bind(Section, "StationRange", 20f,
                new ConfigDescription("How near the crafting station must be, in metres.", new AcceptableValueRange<float>(2f, 60f)));
            MaxAmount = config.Bind(Section, "MaxAmount", 100,
                new ConfigDescription("The most you can craft with one click.", new AcceptableValueRange<int>(1, 999)));
            SecondsPerItem = config.Bind(Section, "SecondsPerItem", 2f,
                new ConfigDescription("How long each item takes, in seconds. 2 is the game's own time. Crafting skill makes it faster, as usual.",
                    new AcceptableValueRange<float>(0.1f, 10f)));
            HideItems = config.Bind(Section, "HideItems", "SwordCheat, CapeTest",
                "Items and pieces to leave out, by their spawn names with commas between them. These two are the game's test items.");
            ChestHelper.EnsurePatched();
            Plugin.Harmony.PatchAll(typeof(Patches));
            Plugin.Harmony.PatchAll(typeof(CraftPatches));
        }

        // ---------------------------------------------------------------- opening

        private static bool _failed;

        // Asked every frame while you play, and does nothing unless the key was pressed.
        private static void CheckKey()
        {
            if (!Enabled.Value || OpenKey.Value == KeyCode.None || !ZInput.GetKeyDown(OpenKey.Value, false)) return;
            if (RecipeBookWindow.BlocksInput || !MayOpen()) return;   // open already: the window handles the key itself
            Open(InventoryGui.IsVisible() ? UnderMouse() : null);
        }

        private static bool MayOpen()
        {
            Player player = Player.m_localPlayer;
            if (player == null || player.IsDead() || player.InCutscene() || player.IsTeleporting()) return false;
            if (Util.Typing() || Menu.IsVisible() || Minimap.IsOpen() || StoreGui.IsVisible() || PortalHubMenu.BlocksInput) return false;
            if (Hud.InRadial() || Hud.InBuildUi() || Hud.IsPieceSelectionVisible()) return false;
            if (UnifiedPopup.IsVisible() || (TextViewer.instance != null && TextViewer.instance.IsVisible())) return false;
            return !TypingInABox();
        }

        // The cursor is in some other text box, like another mod's search field.
        private static bool TypingInABox()
        {
            GameObject on = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            TMP_InputField box = on != null ? on.GetComponent<TMP_InputField>() : null;
            return box != null && box.isFocused;
        }

        internal static void Open(Entry page)
        {
            if (_failed) return;
            try
            {
                Refresh();
                RecipeBookWindow.Show(page);
            }
            catch (Exception ex)
            {
                _failed = true;   // don't leave half a window over the game
                RecipeBookWindow.Remove();
                Plugin.Log.LogError("RecipeBook: couldn't open, switched off until you restart the game.\n" + ex);
            }
        }

        // ---------------------------------------------------------------- what is the mouse pointing at?

        private static readonly List<RaycastResult> Hits = new List<RaycastResult>();

        // The item under the mouse. Every slot and ingredient box in the game has a tooltip with the item's name in it, and
        // so do the slots this mod adds, so reading that works everywhere. Rows in the crafting list have it as plain text.
        private static Entry UnderMouse()
        {
            if (EventSystem.current == null) return null;
            Refresh();
            Hits.Clear();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = ZInput.pointerPosition }, Hits);
            if (Hits.Count == 0) return null;
            GameObject top = Hits[0].gameObject;   // the front one

            UITooltip tip = top.GetComponentInParent<UITooltip>();
            if (tip != null)
            {
                Entry e = ByName(tip.m_topic) ?? ByName(tip.m_text);
                if (e != null) return e;
            }
            Button row = top.GetComponentInParent<Button>();
            if (row != null)
                foreach (TMP_Text text in row.GetComponentsInChildren<TMP_Text>())
                {
                    Entry e = ByName(text.text);
                    if (e != null) return e;
                }
            return null;
        }

        // ---------------------------------------------------------------- the button

        internal const string ButtonName = "TGF_RecipeBookButton";

        // A small stone tab on the left edge of the character panel, which sits right above the crafting window.
        private static void EnsureButton(InventoryGui gui)
        {
            if (gui.m_info == null) return;
            Transform old = gui.m_info.Find(ButtonName);
            bool want = Enabled.Value && ShowButton.Value && !_failed;
            if (old != null)
            {
                if (old.gameObject.activeSelf != want) old.gameObject.SetActive(want);
                return;
            }
            if (!want) return;

            RectTransform tab = HudKit.Child(ButtonName, gui.m_info, new Vector2(78f, 88f), Vector2.zero);
            tab.gameObject.layer = gui.m_info.gameObject.layer;
            tab.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            tab.anchorMin = tab.anchorMax = new Vector2(0f, 0.5f);
            tab.pivot = new Vector2(1f, 0.5f);
            tab.anchoredPosition = new Vector2(4f, 0f);
            Image plate = tab.gameObject.AddComponent<Image>();
            Button button = tab.gameObject.AddComponent<Button>();
            button.targetGraphic = plate;
            Navigation none = button.navigation;
            none.mode = Navigation.Mode.None;
            button.navigation = none;
            MenuColors.StyleSmallButton(button);
            button.onClick.AddListener(() =>
            {
                if (!RecipeBookWindow.BlocksInput && MayOpen()) Open(null);
            });

            Image icon = HudKit.Picture("Book", tab, new Vector2(50f, 50f), new Vector2(0f, 10f), BookPicture());
            icon.preserveAspect = true;
            TextMeshProUGUI label = HudKit.Text(tab, new Vector2(74f, 20f), new Vector2(0f, -28f), TextAlignmentOptions.Center);
            label.fontSize = 15f;
            label.color = HudKit.Accent;
            label.text = "Recipes";
        }

        private static Sprite _book;

        internal static Sprite BookPicture()
        {
            if (_book != null) return _book;
            _book = Util.LoadSprite("RecipeBook_icon.png");
            // The window colours leave pictures with this name alone.
            if (_book != null) _book.name = _book.texture.name = "TheGodsForgotten_Ornate_RecipeBook";
            return _book;
        }

        // ---------------------------------------------------------------- hooks

        [HarmonyPatch]
        private static class Patches
        {
            private static readonly AccessTools.FieldRef<InventoryGui, float> CraftTimer =
                AccessTools.FieldRefAccess<InventoryGui, float>("m_craftTimer");

            // Hud.Update runs every frame in a world.
            [HarmonyPatch(typeof(Hud), "Update")]
            [HarmonyPostfix]
            private static void EveryFrame() { CheckKey(); }

            // Runs each time the inventory opens.
            [HarmonyPatch(typeof(InventoryGui), nameof(InventoryGui.Show))]
            [HarmonyPostfix]
            private static void InventoryOpened(InventoryGui __instance)
            {
                try { EnsureButton(__instance); }
                catch (Exception ex) { Plugin.Log.LogError("RecipeBook: the button couldn't be made. " + ex); }
            }

            // "Is the player typing?" Yes, while the book is open and on the frame it closes.
            [HarmonyPatch(typeof(TextInput), nameof(TextInput.IsVisible))]
            [HarmonyPostfix]
            private static void Typing(ref bool __result) { if (RecipeBookWindow.BlocksInput) __result = true; }

            // The inventory screen doesn't ask, and would close on E, Tab and Esc. It waits until the book is closed.
            // A craft that is already running carries on; while one runs the game ignores those keys by itself.
            [HarmonyPatch(typeof(InventoryGui), "Update")]
            [HarmonyPrefix]
            private static bool InventoryWaits(InventoryGui __instance)
            {
                return !RecipeBookWindow.BlocksInput || CraftTimer(__instance) >= 0f;
            }

            // The mouse wheel scrolls the book, so the camera must not zoom with it. The portal list (PortalHub) scrolls
            // too and is handled here: two hooks that each put the zoom back could leave it stuck at 0.
            [HarmonyPatch(typeof(GameCamera), "UpdateCamera")]
            [HarmonyPrefix]
            private static void NoZoom(GameCamera __instance, out float __state)
            {
                __state = __instance.m_zoomSens;
                if (RecipeBookWindow.BlocksInput || PortalHubMenu.BlocksInput) __instance.m_zoomSens = 0f;
            }

            [HarmonyPatch(typeof(GameCamera), "UpdateCamera")]
            [HarmonyFinalizer]
            private static void ZoomBack(GameCamera __instance, float __state) { __instance.m_zoomSens = __state; }
        }
    }
}
