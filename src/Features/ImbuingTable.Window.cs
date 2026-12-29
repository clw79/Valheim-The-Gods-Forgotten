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
    // click gear in your bag to choose it, and it never leaves the bag. Which effect you get stays hidden until it's done.
    internal static partial class ImbuingTable
    {
        private const float W = 1190f, H = 800f;      // the window's size in UI pixels
        private const int MaxCosts = 5;

        private class CostSlot { public GameObject Root; public Image Icon; public TMP_Text Name, Count; }
        private class Row { public TMP_Text Name, Chance, What; }

        private static StationWindow _window;
        private static bool _open;
        private static Image _itemIcon, _itemRing, _resultIcon, _resultRing;
        private static TMP_Text _itemText, _itemHint, _costHint, _resultTitle, _resultText, _buttonText, _listHint;
        private static Button _button;
        private static readonly List<CostSlot> CostSlots = new List<CostSlot>();
        private static readonly List<Row> Rows = new List<Row>();

        // What's chosen, and what it takes.
        private static ItemDrop.ItemData _item;
        private static Recipe _recipe;
        private static string _refusal;
        private static List<Cost> _cost = new List<Cost>();
        private static float _doneAt = -1f;           // when the running imbue finishes, -1 when none is running
        private static float _nextRefresh, _openedAt;
        private static Imbue _result;                 // what the last imbue gave; empty until you imbue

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
            // Controller: A imbues while the window (and not the bag) has the focus.
            if (ZInput.IsExclusiveGamepadActive() && gui.ActiveGroup == 3 && Time.unscaledTime > _openedAt + 0.3f &&
                ZInput.GetButtonDown("JoyButtonA")) StartImbue();

            if (Time.unscaledTime < _nextRefresh) return;
            _nextRefresh = Time.unscaledTime + 0.25f;
            Refresh(player);
        }

        // ---------------------------------------------------------------- choosing and imbuing

        private static void Choose(ItemDrop.ItemData item)
        {
            _item = item;
            _doneAt = -1f;
            _result = new Imbue();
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
            _result = new Imbue();   // the last result makes way for the new one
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
                Imbue now = ImbueOf(_item);
                _itemIcon.sprite = _item.GetIcon();
                MenuColors.StyleRing(_itemRing, now.Any ? ColourOf(now.Effect) : plain);
                QualityTiers.Tier tier = QualityTiers.Enabled.Value ? QualityTiers.TierOf(_item) : null;
                _itemText.text = "<size=125%>" + Localization.instance.Localize(_item.m_shared.m_name) + "</size>" +
                    (tier != null ? "\n" + QualityTiers.ColouredName(tier) : "") + "\n\n<size=90%>Imbued with:</size>\n" +
                    (now.Any ? ColouredName(now) + "\n<size=85%>" + Describe(now.Effect, kind, now.Ward) + "</size>" : "nothing yet");
            }

            // What it costs.
            for (int i = 0; i < CostSlots.Count; i++)
            {
                CostSlot slot = CostSlots[i];
                bool used = i < _cost.Count;
                slot.Root.SetActive(used);
                if (!used) continue;
                Cost c = _cost[i];
                int have = Materials.Count(player.GetInventory(), c.Name);
                slot.Icon.sprite = c.Item.m_itemData.GetIcon();
                slot.Name.text = Localization.instance.Localize(c.Name);
                slot.Count.text = have + " / " + c.Amount;
                slot.Count.color = have >= c.Amount || ReforgingStation.IsFree(player) ? StationWindow.Text : StationWindow.Bad;
            }
            bool enough = HasMaterials(player, _cost);
            _costHint.text = !has ? "" : _refusal ?? (ReforgingStation.IsFree(player) || _cost.Count == 0 ? "Free"
                : enough ? "You have everything you need." : "You don't have enough materials.");
            _costHint.color = _refusal != null || !enough ? StationWindow.Bad : StationWindow.Dim;
            // With no materials to show, the line moves up into their place.
            ((RectTransform)_costHint.transform).anchoredPosition = new Vector2(48f, _cost.Count > 0 ? -516f : -440f);

            // What it just became. Before that it stays a surprise.
            bool done = has && _result.Any;
            _resultIcon.enabled = _resultRing.enabled = done;
            _resultTitle.text = done ? "Your new effect" : has && _refusal == null ? "Unknown until you imbue" : "";
            _resultText.text = done ? "<size=125%>" + ColouredName(_result) + "</size>\n" + Describe(_result.Effect, kind, _result.Ward) : "";
            if (done)
            {
                _resultIcon.sprite = _item.GetIcon();
                MenuColors.StyleRing(_resultRing, ColourOf(_result.Effect));
            }

            // What it can become.
            List<KeyValuePair<Effect, float>> list = has ? Possible(_item) : new List<KeyValuePair<Effect, float>>();
            _listHint.text = has ? "" : "Weapons and bows get other effects than shields and armour.";
            for (int i = 0; i < Rows.Count; i++)
            {
                bool used = i < list.Count;
                Rows[i].Name.text = used ? Coloured(list[i].Key, list[i].Key.Name) : "";
                Rows[i].Chance.text = used ? (list[i].Value * 100f).ToString("0.#") + "%" : "";
                Rows[i].What.text = used ? Describe(list[i].Key, kind) : "";
            }

            _button.interactable = Ready(player);
            _buttonText.text = _doneAt >= 0f ? "Imbuing..." : "Imbue";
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
            CostSlots.Clear();
            Rows.Clear();
            var w = _window = new StationWindow(gui, "ImbueWindow", TableName, W, H);
            RectTransform root = w.Root;

            // Left: the item.
            w.Section("Item", "Equipment", 30f, 112f, 340f, 226f);
            _itemIcon = w.ItemBox(root, 48f, 170f, 104f, 10f, () => { if (_doneAt < 0f) Choose(null); }, out _itemRing);
            _itemText = w.Label("ItemText", root, 166f, 164f, 196f, 166f, 19f, StationWindow.Text, TextAlignmentOptions.TopLeft);
            _itemHint = w.Label("ItemHint", root, 166f, 164f, 190f, 150f, 19f, StationWindow.Dim, TextAlignmentOptions.TopLeft);

            // Left: what it costs.
            w.Section("Cost", "Materials", 30f, 350f, 340f, 206f);
            for (int i = 0; i < MaxCosts; i++) CostSlots.Add(MakeCostSlot(44f + i * 63f, 408f));
            _costHint = w.Label("CostHint", root, 48f, 516f, 304f, 30f, 18f, StationWindow.Dim, TextAlignmentOptions.Top);

            // Middle: the rune disc, and the button.
            StationWindow.Picture("Art", root, 384f, 112f, 422f, 339.5f).sprite = Util.LoadSprite("Imbue_art.jpg");
            Color ring = MenuColors.Accent.Value;
            ring.a = 0.5f;
            MenuColors.StyleRing(StationWindow.Picture("ArtRing", root, 382f, 110f, 426f, 343.5f), ring);
            _button = w.ActionButton(390f, 470f, 410f, 78f, StartImbue, out _buttonText);

            // Right: what you got.
            w.Section("Result", "Imbue result", 820f, 112f, 340f, 226f);
            _resultTitle = w.Label("ResultTitle", root, 838f, 160f, 304f, 24f, 18f, StationWindow.Dim, TextAlignmentOptions.Center);
            _resultIcon = w.ItemBox(root, 838f, 196f, 104f, 10f, null, out _resultRing);
            _resultText = w.Label("ResultText", root, 956f, 194f, 196f, 136f, 18f, StationWindow.Text, TextAlignmentOptions.TopLeft);

            // Right: how it works.
            w.Section("Info", "Imbuing", 820f, 350f, 340f, 206f);
            w.Label("InfoText", root, 838f, 402f, 308f, 148f, 17f, StationWindow.Text, TextAlignmentOptions.TopLeft).text =
                "\u2022 Puts one random effect on your item.\n\u2022 It never fails, and no effect is bad.\n" +
                "\u2022 A new effect takes the place of the old one.\n\u2022 Quality, level and wear stay the same.";

            // Bottom: everything this item can get, in two columns.
            w.Section("Effects", "Possible effects", 30f, 568f, 1130f, 208f);
            _listHint = w.Label("ListHint", root, 48f, 640f, 1094f, 40f, 19f, StationWindow.Dim, TextAlignmentOptions.Center);
            int half = (Effects.Count + 1) / 2;   // room for all of them, whatever the settings say
            float step = Mathf.Min(30f, 150f / half);
            for (int i = 0; i < Effects.Count; i++)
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
        }

        private static CostSlot MakeCostSlot(float x, float y)
        {
            RectTransform root = StationWindow.NewUi("Material", _window.Root);
            StationWindow.Put(root, x, y, 60f, 100f);
            Image ring;
            var slot = new CostSlot { Root = root.gameObject, Icon = _window.ItemBox(root, 1f, 20f, 58f, 6f, null, out ring) };
            ring.enabled = false;
            slot.Name = _window.Label("Name", root, 0f, 0f, 60f, 20f, 13f, StationWindow.Dim, TextAlignmentOptions.Center);
            StationWindow.Shrink(slot.Name, 8f);
            slot.Count = _window.Label("Count", root, 0f, 78f, 60f, 22f, 16f, StationWindow.Text, TextAlignmentOptions.Center);
            return slot;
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

            // A plain click on gear in your own bag chooses it. Anything you're already carrying with the mouse is put
            // down as usual.
            [HarmonyPatch(typeof(InventoryGui), "OnSelectedItem")]
            [HarmonyPrefix]
            private static bool ClickItem(InventoryGui __instance, InventoryGrid grid, ItemDrop.ItemData item, InventoryGrid.Modifier mod)
            {
                if (!_open || item == null || mod != InventoryGrid.Modifier.Select || Dragging(__instance) != null) return true;
                if (grid != __instance.m_playerGrid || KindOf(item) == Kind.None) return true;
                if (_doneAt < 0f && item != _item) Choose(item);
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
