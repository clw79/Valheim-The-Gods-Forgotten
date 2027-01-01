using System;
using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // Runic Imbuing Table, part 5: the window. It works like the Reforging Station's: using the table opens the game's
    // inventory screen, and while the table is your current station our window takes the place of the crafting panel. You
    // click gear in your bag to choose it, and it never leaves the bag. Which enchantment you
    // get stays hidden until it's done. Then you lock it in, or imbue again for another one.
    //
    // The window has two pages with a tab for each: Imbue (this file) and Trophies (ImbuingTable.Window.Trophies.cs).
    internal static partial class ImbuingTable
    {
        private const float W = 1190f, H = 856f;      // the window's size in UI pixels
        private const float PageDown = 56f;           // how far the pages sit below the tabs

        private class Row { public TMP_Text Name, Chance, What; }

        private static StationWindow _window;
        private static bool _open;
        private static Image _itemIcon, _itemRing, _resultIcon, _resultRing, _costIcon, _imbueTabRing, _trophyTabRing;
        private static TMP_Text _itemText, _itemHint, _costHint, _resultTitle, _resultText, _buttonText, _lockText, _listHint, _costText, _imbueTab, _trophyTab;
        private static Button _button, _lockButton;
        private static RectTransform _imbuePage, _trophyPage;
        private static GameObject _costBox;
        private static bool _onTrophies;              // the Trophies page is showing
        private static readonly List<Row> Rows = new List<Row>();

        // What's chosen, and what it takes.
        private static ItemDrop.ItemData _item;
        private static Recipe _recipe;
        private static string _refusal;
        private static List<Cost> _cost = new List<Cost>();
        private static float _doneAt = -1f;           // when the running imbue finishes, -1 when none is running
        private static float _nextRefresh, _openedAt;
        private static Effect _result;                // what the last imbue gave; null until you imbue
        private static float _sureUntil;              // Lock in was pressed once; pressing again before this does it

        private static void Tick(InventoryGui gui)
        {
            Player player = Player.m_localPlayer;
            CraftingStation station = player != null ? player.GetCurrentCraftingStation() : null;
            bool want = Enabled.Value && InventoryGui.IsVisible() && IsOurs(station);
            bool gone = _window == null || _window.Root == null;   // the game throws its windows away when you leave a world
            if (want != _open || (want && gone))
            {
                if (want && gone) Build(gui);
                _open = want;
                Choose(null);
                PickTrophy(null);
                if (want) ShowPage(false);
                if (_window != null && _window.Root != null) _window.Root.gameObject.SetActive(want);
                StationWindow.HideGamePanels(gui, want);
                if (!want) return;
                _openedAt = Time.unscaledTime;
            }
            if (!_open) return;

            _window.Place(WindowScale.Value);
            // Dropped, stored or used up since you chose it.
            if (_item != null && !player.GetInventory().ContainsItem(_item)) Choose(null);

            if (_doneAt >= 0f && Time.time >= _doneAt) Finish(player, station);
            if (_onTrophies)
            {
                TrophyKeys(gui);
                if (Time.unscaledTime < _nextRefresh) return;
                _nextRefresh = Time.unscaledTime + 0.25f;
                RefreshTrophies(player);
                return;
            }
            // Controller: A imbues and X locks in while the window (and not the bag) has the focus.
            if (ZInput.IsExclusiveGamepadActive() && gui.ActiveGroup == 3 && Time.unscaledTime > _openedAt + 0.3f &&
                ZInput.GetButtonDown("JoyButtonA")) StartImbue();
            if (ZInput.IsExclusiveGamepadActive() && gui.ActiveGroup == 3 && ZInput.GetButtonDown("JoyButtonX")) LockPressed();

            if (Time.unscaledTime < _nextRefresh) return;
            _nextRefresh = Time.unscaledTime + 0.25f;
            Refresh(player);
        }

        private static void ShowPage(bool trophies)
        {
            if (_doneAt >= 0f) return;   // not while an imbue is running
            _onTrophies = trophies;
            _confirm.SetActive(false);
            _imbuePage.gameObject.SetActive(!trophies);
            _trophyPage.gameObject.SetActive(trophies);
            Color on = MenuColors.Accent.Value, off = on;
            off.a = 0.3f;
            _imbueTabRing.color = trophies ? off : on;
            _trophyTabRing.color = trophies ? on : off;
            _imbueTab.color = trophies ? StationWindow.Dim : on;
            _trophyTab.color = trophies ? on : StationWindow.Dim;
            _sureUntil = 0f;
            _nextRefresh = 0f;
        }

        // ---------------------------------------------------------------- choosing and imbuing

        private static void Choose(ItemDrop.ItemData item)
        {
            _item = item;
            _doneAt = -1f;
            _result = null;
            _sureUntil = 0f;
            _recipe = ReforgingStation.RecipeOf(item);
            _refusal = item != null ? Refusal(item, _recipe) : null;
            _nextRefresh = 0f;
        }

        // Asked when you press Imbue and again when it finishes, just before paying: the item or the settings may have
        // changed since you chose it.
        private static bool Ready(Player player)
        {
            _refusal = _item != null ? Refusal(_item, _recipe) : null;
            return _item != null && _refusal == null && _doneAt < 0f && player != null && HasMaterials(player, _cost);
        }

        private static void StartImbue()
        {
            Player player = Player.m_localPlayer;
            if (!_open || _item == null) return;
            _cost = CostOf(_recipe);
            if (!Ready(player)) return;
            CraftingStation station = player.GetCurrentCraftingStation();
            if (station != null) station.m_craftItemEffects.Create(player.transform.position, Quaternion.identity);
            _sureUntil = 0f;
            _result = null;   // the last result makes way for the new one
            _doneAt = Time.time + ImbueTime.Value;
            _nextRefresh = 0f;
        }

        private static void Finish(Player player, CraftingStation station)
        {
            _doneAt = -1f;
            _nextRefresh = 0f;
            _cost = CostOf(_recipe);
            if (!Ready(player)) return;   // the materials went somewhere else in the meantime
            _result = DoImbue(player, _item, _cost);
            station.m_craftItemDoneEffects.Create(player.transform.position, Quaternion.identity);
        }

        // Locking in can't be undone and the button is next to Imbue, so it asks once more.
        private static void LockPressed()
        {
            if (!_open || _item == null || _doneAt >= 0f || !OpenOf(_item).Any) return;
            _nextRefresh = 0f;
            if (Time.unscaledTime > _sureUntil) { _sureUntil = Time.unscaledTime + 3f; return; }
            _sureUntil = 0f;
            LockIn(_item);
            _result = null;
        }

        // ---------------------------------------------------------------- filling it in

        private static void Refresh(Player player)
        {
            bool has = _item != null;
            _refusal = has ? Refusal(_item, _recipe) : null;
            _cost = has && _refusal == null ? CostOf(_recipe) : new List<Cost>();
            Kind kind = KindOf(_item);
            Color plain = MenuColors.Accent.Value;

            // The chosen item.
            _itemIcon.enabled = _itemRing.enabled = _itemText.enabled = has;
            _itemHint.enabled = !has;
            if (!has) _itemHint.text = "Click a weapon, bow, shield or piece of armour in your inventory.\n\n<size=85%>" +
                StationUpgrades.Summary() + "</size>";
            if (has)
            {
                Imbue[] on = ImbuesOf(_item);
                _itemIcon.sprite = _item.GetIcon();
                MenuColors.StyleRing(_itemRing, on.Length > 0 ? ColourOf(on[on.Length - 1].Effect) : plain);
                QualityTiers.Tier tier = QualityTiers.Enabled.Value ? QualityTiers.TierOf(_item) : null;
                int slots = SlotsOf(_item);
                var text = new System.Text.StringBuilder("<size=115%>" + Localization.instance.Localize(_item.m_shared.m_name) + "</size>");
                if (tier != null) text.Append("\n" + QualityTiers.ColouredName(tier));
                text.Append("\n<size=85%>Locked in: " + LockedCount(_item) + " of " + slots + "</size>");
                foreach (Imbue i in on) text.Append("\n<size=90%>" + ColouredName(i) + (i.Locked ? "" : " <size=70%>(open)</size>") + "</size>");
                _itemText.text = text.ToString();
            }

            // What it costs.
            bool pays = _cost.Count > 0, enough = HasMaterials(player, _cost), free = ReforgingStation.IsFree(player);
            _costBox.SetActive(pays);
            _costText.enabled = pays;
            if (pays)
            {
                int need = _cost[0].Amount, have = Materials.Count(player.GetInventory(), EssenceName);
                _costIcon.sprite = _essence.m_itemData.GetIcon();
                _costText.text = "<size=110%>" + EssenceName + "</size>\nCost: " + need + "\n<color=#" +
                    ColorUtility.ToHtmlStringRGB(enough ? StationWindow.Text : StationWindow.Bad) + ">You have: " + have + "</color>";
            }
            _costHint.text = !has ? "" : _refusal ?? (free || !pays ? "Free"
                : enough ? "Paid for each imbue and reroll." : "Not enough. Make more on the Trophies page.");
            _costHint.color = _refusal != null || !enough ? StationWindow.Bad : StationWindow.Dim;
            // With no price to show, the line moves up into its place.
            ((RectTransform)_costHint.transform).anchoredPosition = new Vector2(48f, pays ? -510f : -440f);

            // What it just became. Before that it stays a surprise.
            bool done = has && _result != null;
            _resultIcon.enabled = _resultRing.enabled = done;
            _resultTitle.text = done ? "Your new enchantment" : has && _refusal == null ? "Unknown until you imbue" : "";
            _resultText.text = done ? "<size=125%>" + Coloured(_result, _result.Name) + "</size>\n" + Describe(_result, kind) +
                "\n\n<size=85%>Lock it in, or imbue again.</size>" : "";
            if (done)
            {
                _resultIcon.sprite = _item.GetIcon();
                MenuColors.StyleRing(_resultRing, ColourOf(_result));
            }

            // What it can become.
            List<KeyValuePair<Effect, float>> list = has ? Possible(_item) : new List<KeyValuePair<Effect, float>>();
            _listHint.text = has ? "" : "Swords, axes, bows, pickaxes, shields and armour each have their own list.";
            for (int i = 0; i < Rows.Count; i++)
            {
                bool used = i < list.Count;
                Rows[i].Name.text = used ? Coloured(list[i].Key, list[i].Key.Name) : "";
                Rows[i].Chance.text = used ? (list[i].Value * 100f).ToString("0.#") + "%" : "";
                Rows[i].What.text = used ? Describe(list[i].Key, kind) : "";
            }

            _button.interactable = Ready(player);
            _buttonText.text = _doneAt >= 0f ? "Imbuing..." : has && OpenOf(_item).Any ? "Reroll" : "Imbue";
            _lockButton.interactable = has && _doneAt < 0f && OpenOf(_item).Any;
            _lockText.text = Time.unscaledTime < _sureUntil ? "Sure?" : "Lock in";
            _lockText.color = _lockButton.interactable ? plain : StationWindow.Dim;
            _buttonText.color = _button.interactable || _doneAt >= 0f ? plain : StationWindow.Dim;
        }

        private static Color ColourOf(Effect e)
        {
            Color c;
            return ColorUtility.TryParseHtmlString("#" + (e.Colour.Value ?? "").Trim().TrimStart('#'), out c) ? c : Color.white;
        }

        // ---------------------------------------------------------------- building it

        private static void Build(InventoryGui gui)
        {
            Rows.Clear();
            var w = _window = new StationWindow(gui, "ImbueWindow", TableName, W, H);
            w.SmallButton(345f, 112f, 245f, 44f, "Imbue", 24f, () => ShowPage(false), out _imbueTab, out _imbueTabRing);
            w.SmallButton(600f, 112f, 245f, 44f, "Trophies", 24f, () => ShowPage(true), out _trophyTab, out _trophyTabRing);
            _trophyPage = w.Page("TrophyPage", PageDown);
            BuildTrophies(_trophyPage);
            RectTransform root = _imbuePage = w.Page("ImbuePage", PageDown);

            // Left: the item.
            w.Section("Item", "Equipment", 30f, 112f, 340f, 226f);
            _itemIcon = w.ItemBox(root, 48f, 170f, 104f, 10f, () => { if (_doneAt < 0f) Choose(null); }, out _itemRing);
            _itemText = w.Label("ItemText", root, 166f, 160f, 198f, 172f, 19f, StationWindow.Text, TextAlignmentOptions.TopLeft);
            _itemHint = w.Label("ItemHint", root, 166f, 164f, 190f, 150f, 19f, StationWindow.Dim, TextAlignmentOptions.TopLeft);

            // Left: what it costs.
            w.Section("Cost", "Price", 30f, 350f, 340f, 206f);
            Image costRing;
            _costIcon = w.ItemBox(root, 48f, 404f, 96f, 8f, null, out costRing);
            costRing.enabled = false;
            _costBox = _costIcon.transform.parent.gameObject;
            _costText = w.Label("CostText", root, 160f, 408f, 200f, 92f, 19f, StationWindow.Text, TextAlignmentOptions.TopLeft);
            _costHint = w.Label("CostHint", root, 48f, 510f, 304f, 44f, 17f, StationWindow.Dim, TextAlignmentOptions.Top);

            // Middle: the rune disc, and the two buttons.
            StationWindow.Picture("Art", root, 384f, 112f, 422f, 339.5f).sprite = Util.LoadSprite("Imbue_art.jpg");
            Color ring = MenuColors.Accent.Value;
            ring.a = 0.5f;
            MenuColors.StyleRing(StationWindow.Picture("ArtRing", root, 382f, 110f, 426f, 343.5f), ring);
            _button = w.ActionButton(390f, 470f, 200f, 78f, StartImbue, out _buttonText);
            _lockButton = w.ActionButton(600f, 470f, 200f, 78f, LockPressed, out _lockText);
            StationWindow.Shrink(_buttonText, 16f);
            StationWindow.Shrink(_lockText, 16f);

            // Right: what you got.
            w.Section("Result", "Imbue result", 820f, 112f, 340f, 226f);
            _resultTitle = w.Label("ResultTitle", root, 838f, 160f, 304f, 24f, 18f, StationWindow.Dim, TextAlignmentOptions.Center);
            _resultIcon = w.ItemBox(root, 838f, 196f, 104f, 10f, null, out _resultRing);
            _resultText = w.Label("ResultText", root, 956f, 194f, 196f, 136f, 18f, StationWindow.Text, TextAlignmentOptions.TopLeft);

            // Right: how it works.
            w.Section("Info", "Imbuing", 820f, 350f, 340f, 206f);
            w.Label("InfoText", root, 838f, 402f, 308f, 148f, 16f, StationWindow.Text, TextAlignmentOptions.TopLeft).text =
                "\u2022 Each star on an item holds one enchantment.\n\u2022 Imbue gives a random one. Imbue again to change it.\n" +
                "\u2022 Lock it in to keep it, then start on the next.\n\u2022 Four pieces of armour with the same protection make you immune to it.";

            // Bottom: everything this item can get, in two columns.
            w.Section("Effects", "Possible enchantments", 30f, 568f, 1130f, 208f);
            _listHint = w.Label("ListHint", root, 48f, 640f, 1094f, 40f, 19f, StationWindow.Dim, TextAlignmentOptions.Center);
            int most = 0;   // the longest of the lists
            foreach (Kind kind in new[] { Kind.Weapon, Kind.Axe, Kind.Bow, Kind.Armour, Kind.Shield, Kind.Pick })
                most = Mathf.Max(most, Effects.FindAll(e => (e.For & kind) != 0).Count);
            int half = (most + 1) / 2;
            float step = Mathf.Min(30f, 150f / half);
            for (int i = 0; i < most; i++)
            {
                float x = i < half ? 52f : 612f, y = 618f + (i % half) * step;
                var row = new Row
                {
                    Name = w.Label("Name", root, x, y, 150f, step, 18f, StationWindow.Text, TextAlignmentOptions.Left),
                    Chance = w.Label("Chance", root, x + 150f, y, 66f, step, 18f, StationWindow.Text, TextAlignmentOptions.Right),
                    What = w.Label("What", root, x + 236f, y, 300f, step, 18f, StationWindow.Dim, TextAlignmentOptions.Left),
                };
                StationWindow.Shrink(row.Name, 10f);
                StationWindow.Shrink(row.Chance, 10f);
                StationWindow.Shrink(row.What, 10f);
                Rows.Add(row);
            }
            BuildConfirm();   // last, so it lies over both pages
        }

        // ---------------------------------------------------------------- hooks

        [HarmonyPatch]
        private static class WindowPatches
        {
            private static readonly AccessTools.FieldRef<InventoryGui, GameObject> Dragging =
                AccessTools.FieldRefAccess<InventoryGui, GameObject>("m_dragGo");
            private static bool _logged;

            [HarmonyPatch(typeof(InventoryGui), "Update")]
            [HarmonyPostfix]
            private static void EveryFrame(InventoryGui __instance)
            {
                try { Tick(__instance); }
                catch (Exception ex)
                {
                    if (_logged) return;   // once is enough, this runs every frame
                    _logged = true;
                    Plugin.Log.LogError("ImbuingTable window: " + ex);
                }
            }

            // A plain click on gear in your own bag chooses it, and a click on a trophy picks that on its own page. Anything you're already carrying with the mouse is put
            // down as usual.
            [HarmonyPatch(typeof(InventoryGui), "OnSelectedItem")]
            [HarmonyPrefix]
            private static bool ClickItem(InventoryGui __instance, InventoryGrid grid, ItemDrop.ItemData item, InventoryGrid.Modifier mod)
            {
                if (!_open || item == null || mod != InventoryGrid.Modifier.Select || Dragging(__instance) != null) return true;
                if (grid != __instance.m_playerGrid) return true;
                bool trophy = IsTrophy(item);
                if (!trophy && KindOf(item) == Kind.None) return true;
                if (_doneAt >= 0f) return false;   // an imbue is running
                if (_onTrophies != trophy) ShowPage(trophy);
                if (trophy) PickTrophy(item);
                else if (item != _item) Choose(item);
                return false;
            }

            // Closing the window stops a running imbue right away, so it can't still finish and take the materials.
            [HarmonyPatch(typeof(InventoryGui), nameof(InventoryGui.Hide))]
            [HarmonyPostfix]
            private static void Closed() { _doneAt = -1f; }

            // The game's own Craft button is hidden behind our window; a controller could still press it.
            [HarmonyPatch(typeof(InventoryGui), "OnCraftPressed")]
            [HarmonyPrefix]
            private static bool NoCrafting() { return !_open; }
        }
    }
}
