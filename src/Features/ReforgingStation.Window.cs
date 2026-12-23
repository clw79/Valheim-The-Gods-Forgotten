using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // Reforging Station, part 3: the window, after Chris's dark blue and steel design, made from the same pieces as
    // the mod's other windows (steel frame, stone sections, knotwork button; see MenuColors.Ornate.cs).
    //
    // How it opens: using a station makes it your "current crafting station" and opens the game's inventory screen
    // (InventoryGui). We let that happen, so closing with Esc, walking away and the mouse all work as usual. While
    // the current station is ours, the game's crafting and character panels are made invisible and our window takes
    // their place, beside your inventory.
    //
    // Choosing an item: InventoryGui.OnSelectedItem runs when you click something in your bag. For gear we choose it
    // for reforging instead of picking it up. The item never leaves your bag, so it can't get lost. Everything else
    // in the bag can still be moved around.
    internal static partial class ReforgingStation
    {
        private const float W = 1190f, H = 800f;      // the window's size in UI pixels
        private const float BagWidth = 700f;          // room kept free on the left for the inventory
        private const float Edge = 30f;               // gap to the right side of the screen
        private const float PreviewTime = 1.6f;       // seconds each possible result is shown
        private const float ResultTime = 5f;          // seconds the new result stays before the preview goes on

        private static readonly Color Text = new Color(0.93f, 0.91f, 0.86f);
        private static readonly Color Dim = new Color(0.66f, 0.7f, 0.75f);
        private static readonly Color Good = new Color(0.5f, 0.9f, 0.5f);
        private static readonly Color Bad = new Color(1f, 0.42f, 0.4f);

        private class CostSlot { public GameObject Root; public Image Icon; public TMP_Text Name, Count; }
        private class TierBox { public QualityTiers.Tier Tier; public TMP_Text ChanceName, Chance, Effect; public Image Mark, Ring; }

        private static RectTransform _window;
        private static bool _open;
        private static TMP_FontAsset _titleFont, _font;
        private static Image _itemIcon, _itemRing, _resultIcon, _resultRing;
        private static TMP_Text _itemText, _itemHint, _costHint, _resultTitle, _resultText, _effectTitle, _buttonText;
        private static Button _button;
        private static readonly List<CostSlot> CostSlots = new List<CostSlot>();
        private static readonly List<TierBox> TierBoxes = new List<TierBox>();

        // What's chosen, and what it takes.
        private static ItemDrop.ItemData _item;
        private static Recipe _recipe;
        private static string _refusal;
        private static List<Cost> _cost = new List<Cost>();
        private static float _doneAt = -1f;           // when the running reforge finishes, -1 when none is running
        private static float _nextRefresh, _nextPreview, _openedAt;
        private static int _preview;
        private static QualityTiers.Tier _result;     // what the last reforge gave, while it is being shown

        // ---------------------------------------------------------------- every frame

        private static void Tick(InventoryGui gui)
        {
            Player player = Player.m_localPlayer;
            CraftingStation station = player != null ? player.GetCurrentCraftingStation() : null;
            bool want = Usable && InventoryGui.IsVisible() && IsOurs(station);
            if (want != _open || (want && _window == null))
            {
                if (want && _window == null) Build(gui);
                _open = want;
                Choose(null);
                if (_window != null) _window.gameObject.SetActive(want);
                HideGamePanels(gui, want);
                if (!want) return;
                _openedAt = Time.unscaledTime;
            }
            if (!_open) return;

            Place(gui);
            // Dropped, stored or used up since you chose it.
            if (_item != null && !player.GetInventory().ContainsItem(_item)) Choose(null);

            if (_doneAt >= 0f && Time.time >= _doneAt) Finish(player, station);
            // Controller: A reforges while the window (and not the bag) has the focus.
            if (ZInput.IsExclusiveGamepadActive() && gui.ActiveGroup == 3 && Time.unscaledTime > _openedAt + 0.3f &&
                ZInput.GetButtonDown("JoyButtonA")) StartReforge();

            float now = Time.unscaledTime;
            if (now >= _nextPreview)
            {
                _nextPreview = now + PreviewTime;
                _result = null;
                NextPreview();
                _nextRefresh = 0f;
            }
            if (now >= _nextRefresh)
            {
                _nextRefresh = now + 0.25f;
                Refresh(player);
            }
        }

        // Makes the game's crafting panel and the character panel above it invisible and unclickable. They keep
        // running, so nothing in the game notices.
        private static void HideGamePanels(InventoryGui gui, bool hide)
        {
            foreach (RectTransform panel in new[] { gui.m_crafting, gui.m_info })
            {
                if (panel == null) continue;
                CanvasGroup group = panel.GetComponent<CanvasGroup>();
                if (group == null)
                {
                    if (!hide) continue;
                    group = panel.gameObject.AddComponent<CanvasGroup>();
                }
                group.alpha = hide ? 0f : 1f;
                group.blocksRaycasts = !hide;
            }
        }

        // Right side of the screen, in the middle, and small enough to leave the inventory free.
        private static void Place(InventoryGui gui)
        {
            Canvas canvas = _window.GetComponentInParent<Canvas>();
            if (canvas == null) return;
            var screen = (RectTransform)canvas.rootCanvas.transform;
            Rect r = screen.rect;
            float fit = Mathf.Min(WindowScale.Value, (r.width - BagWidth - Edge) / W, (r.height - 40f) / H);
            fit = Mathf.Max(0.4f, fit);
            _window.position = screen.TransformPoint(new Vector3(r.xMax - Edge - W * fit / 2f, r.center.y, 0f));
            float parent = Mathf.Max(0.0001f, _window.parent.lossyScale.x);
            _window.localScale = Vector3.one * (fit * screen.lossyScale.x / parent);
        }

        // ---------------------------------------------------------------- choosing and reforging

        private static void Choose(ItemDrop.ItemData item)
        {
            _item = item;
            _doneAt = -1f;
            _result = null;
            _recipe = RecipeOf(item);
            _refusal = item != null ? Refusal(item, _recipe) : null;
            _preview = -1;
            _nextPreview = 0f;   // shows the first possible result at once
        }

        // Asked when you press Reforge and again when it finishes, just before paying. The refusal is worked out
        // again each time, because the item's tier or the settings may have changed since you chose it.
        private static bool Ready(Player player)
        {
            _refusal = _item != null ? Refusal(_item, _recipe) : null;
            return _item != null && _refusal == null && _doneAt < 0f && player != null && HasMaterials(player, _cost);
        }

        private static void StartReforge()
        {
            Player player = Player.m_localPlayer;
            if (!_open || _item == null) return;
            _cost = CostOf(_recipe, player.GetInventory());
            if (!Ready(player)) return;
            CraftingStation station = player.GetCurrentCraftingStation();
            if (station != null) station.m_craftItemEffects.Create(player.transform.position, Quaternion.identity);
            _doneAt = Time.time + ReforgeTime.Value;
            _nextRefresh = 0f;
        }

        private static void Finish(Player player, CraftingStation station)
        {
            _doneAt = -1f;
            _nextRefresh = 0f;
            _cost = CostOf(_recipe, player.GetInventory());
            if (!Ready(player)) return;   // the materials went somewhere else in the meantime
            _result = Reforge(player, _item, _cost);
            _nextPreview = Time.unscaledTime + ResultTime;
            station.m_craftItemDoneEffects.Create(player.transform.position, Quaternion.identity);
            player.Message(MessageHud.MessageType.Center,
                QualityTiers.ColouredName(_result) + " " + Localization.instance.Localize(_item.m_shared.m_name));
        }

        // The next tier that can come up, for the preview on the right.
        private static void NextPreview()
        {
            for (int i = 0; i < QualityTiers.Tiers.Count; i++)
            {
                _preview = (_preview + 1) % QualityTiers.Tiers.Count;
                if (ChanceOf(QualityTiers.Tiers[_preview]) > 0f) return;
            }
        }

        // The chance of a tier in %, for the chosen item.
        private static float ChanceOf(QualityTiers.Tier tier)
        {
            QualityTiers.Tier except = _item != null ? ExceptFor(_item) : null;
            float total = QualityTiers.TotalChance(except);
            return tier == except || total <= 0f ? 0f : Mathf.Max(0f, tier.Chance.Value) / total * 100f;
        }

        private static QualityTiers.Tier CurrentTier() { return QualityTiers.TierOf(_item) ?? QualityTiers.Common; }

        // ---------------------------------------------------------------- filling it in

        private static void Refresh(Player player)
        {
            bool has = _item != null;
            _refusal = has ? Refusal(_item, _recipe) : null;
            _cost = has && _refusal == null ? CostOf(_recipe, player.GetInventory()) : new List<Cost>();

            // The chosen item.
            _itemIcon.enabled = _itemRing.enabled = _itemText.enabled = has;
            _itemHint.enabled = !has;
            if (has)
            {
                QualityTiers.Tier now = CurrentTier();
                _itemIcon.sprite = _item.GetIcon();
                MenuColors.StyleRing(_itemRing, QualityTiers.ColourOf(now));
                _itemText.text = Describe(_item, now, null, "Quality: ");
            }

            // What it costs.
            for (int i = 0; i < CostSlots.Count; i++)
            {
                CostSlot slot = CostSlots[i];
                bool used = i < _cost.Count;
                slot.Root.SetActive(used);
                if (!used) continue;
                Cost c = _cost[i];
                int have = player.GetInventory().CountItems(c.Name);
                slot.Icon.sprite = c.Item.m_itemData.GetIcon();
                slot.Name.text = Localization.instance.Localize(c.Name);
                slot.Count.text = have + " / " + c.Amount;
                slot.Count.color = have >= c.Amount || IsFree(player) ? Text : Bad;
            }
            bool enough = HasMaterials(player, _cost);
            _costHint.text = !has ? "" : _refusal ?? (IsFree(player) || _cost.Count == 0 ? "Free"
                : enough ? "You have everything you need." : "You don't have enough materials.");
            _costHint.color = _refusal != null || !enough ? Bad : Dim;
            // With no materials to show, the line moves up into their place.
            ((RectTransform)_costHint.transform).anchoredPosition = new Vector2(48f, _cost.Count > 0 ? -516f : -440f);

            // What it could become, or what it just became.
            QualityTiers.Tier shown = _result ?? (_preview >= 0 ? QualityTiers.Tiers[_preview] : null);
            bool preview = has && shown != null && (_result != null || _refusal == null);
            _resultIcon.enabled = _resultRing.enabled = preview;
            _resultTitle.text = _result != null ? "Your new quality" : "One possible result";
            _resultText.text = "";
            if (preview)
            {
                _resultIcon.sprite = _item.GetIcon();
                MenuColors.StyleRing(_resultRing, QualityTiers.ColourOf(shown));
                _resultText.text = Describe(_item, shown, _result == null ? _item : null, "");
            }

            string power = PowerWord(_item);
            _effectTitle.text = "Quality effects <size=75%>(" + power + ")</size>";
            foreach (TierBox box in TierBoxes)
            {
                Color c = QualityTiers.ColourOf(box.Tier);
                box.ChanceName.text = box.Tier.Name.Value;
                box.ChanceName.color = c;
                box.Mark.color = c;
                box.Chance.text = ChanceOf(box.Tier).ToString("0.#") + "%";
                MenuColors.StyleRing(box.Ring, new Color(c.r, c.g, c.b, 0.8f));
                float p = box.Tier.Power.Value;
                box.Effect.text = QualityTiers.ColouredName(box.Tier) + "\n" + (p > 0f ? "+" : "") + p.ToString("0.#") + "%";
            }

            _button.interactable = Ready(player);
            _buttonText.text = _doneAt >= 0f ? "Reforging..." : "Reforge";
            _buttonText.color = _button.interactable || _doneAt >= 0f ? MenuColors.Accent.Value : Dim;
        }

        private static bool IsArmour(ItemDrop.ItemData item)
        {
            switch (item.m_shared.m_itemType)
            {
                case ItemDrop.ItemData.ItemType.Helmet:
                case ItemDrop.ItemData.ItemType.Chest:
                case ItemDrop.ItemData.ItemType.Legs:
                case ItemDrop.ItemData.ItemType.Shoulder:
                    return true;
                default:
                    return false;
            }
        }

        private static string PowerWord(ItemDrop.ItemData item)
        {
            if (item == null) return "damage, armour, block";
            if (item.m_shared.m_itemType == ItemDrop.ItemData.ItemType.Shield) return "block";
            return IsArmour(item) ? "armour" : "damage";
        }

        // Name, quality and the main numbers of the item as it would be with this tier. We ask a copy of the item, so
        // the numbers come from the game itself. With compare set, the difference to that item is shown behind each.
        private static string Describe(ItemDrop.ItemData item, QualityTiers.Tier tier, ItemDrop.ItemData compare, string before)
        {
            ItemDrop.ItemData copy = item.Clone();
            QualityTiers.SetTier(copy, tier);
            var sb = new StringBuilder();
            sb.Append("<size=125%>").Append(Localization.instance.Localize(item.m_shared.m_name)).Append("</size>\n");
            sb.Append(before).Append(QualityTiers.ColouredName(tier));
            if (item.m_quality > 1) sb.Append("  <size=85%>Level ").Append(item.m_quality).Append("</size>");
            sb.Append('\n');

            string power = PowerWord(item);
            Stat(sb, char.ToUpper(power[0]) + power.Substring(1), PowerOf(copy), compare != null ? PowerOf(compare) : (float?)null, true);
            if (item.m_shared.m_useDurability)
                Stat(sb, "Durability", copy.GetMaxDurability(), compare != null ? compare.GetMaxDurability() : (float?)null, true);
            if (StaminaOf(item, tier) > 0f)
                Stat(sb, "Stamina use", StaminaOf(copy, tier), compare != null ? StaminaOf(compare, CurrentTier()) : (float?)null, false);
            else
                Stat(sb, "Weight", copy.GetNonStackedWeight(), compare != null ? compare.GetNonStackedWeight() : (float?)null, false);
            return sb.ToString();
        }

        private static void Stat(StringBuilder sb, string label, float value, float? old, bool moreIsBetter)
        {
            sb.Append("\n<size=90%>").Append(label).Append(": ").Append(value.ToString("0.#"));
            float change = old.HasValue ? value - old.Value : 0f;
            if (Mathf.Abs(change) >= 0.05f)
                sb.Append(" <color=#").Append(ColorUtility.ToHtmlStringRGB(change > 0f == moreIsBetter ? Good : Bad)).Append(">(")
                  .Append(change > 0f ? "+" : "").Append(change.ToString("0.#")).Append(")</color>");
            sb.Append("</size>");
        }

        private static float PowerOf(ItemDrop.ItemData item)
        {
            if (item.m_shared.m_itemType == ItemDrop.ItemData.ItemType.Shield) return item.GetBaseBlockPower(item.m_quality);
            if (IsArmour(item)) return item.GetArmor(item.m_quality, item.m_worldLevel);
            return item.GetDamage(item.m_quality, item.m_worldLevel).GetTotalBlockableDamage();
        }

        // Stamina per attack, or while drawing a bow. 0 for armour and shields, which show their weight instead.
        private static float StaminaOf(ItemDrop.ItemData item, QualityTiers.Tier tier)
        {
            if (IsArmour(item) || item.m_shared.m_itemType == ItemDrop.ItemData.ItemType.Shield) return 0f;
            Attack attack = item.m_shared.m_attack;
            return (attack.m_attackStamina > 0f ? attack.m_attackStamina : attack.m_drawStaminaDrain) * tier.StaminaMul;
        }

        // ---------------------------------------------------------------- building it

        // Everything below is placed from the window's top left corner: x to the right, y down.
        private static void Build(InventoryGui gui)
        {
            CostSlots.Clear();
            TierBoxes.Clear();
            _titleFont = gui.m_craftingStationName.font;
            _font = gui.m_recipeDecription.font;

            // Beside the inventory's own panels, not inside them: their colour pass would turn orange tier names blue.
            _window = NewUi("TheGodsForgotten_ReforgeWindow", gui.transform);
            _window.anchorMin = _window.anchorMax = _window.pivot = new Vector2(0.5f, 0.5f);
            _window.sizeDelta = new Vector2(W, H);
            if (gui.m_inventoryRoot.parent == gui.transform) _window.SetSiblingIndex(gui.m_inventoryRoot.GetSiblingIndex() + 1);
            Image board = _window.gameObject.AddComponent<Image>();   // also catches clicks, so they don't drop items
            MenuColors.StylePanel(board, true);

            Label("Title", _window, 0f, 18f, W, 50f, 40f, _titleFont, MenuColors.Accent.Value, TextAlignmentOptions.Center).text = StationName;
            MenuColors.AddTitleDivider(_window, 0f, H / 2f - 84f, 520f);

            // Left: the item.
            AddSection("Item", "Equipment", 30f, 112f, 340f, 226f);
            _itemIcon = ItemBox(48f, 170f, 104f, out _itemRing, true);
            _itemText = Label("ItemText", _window, 166f, 164f, 196f, 166f, 19f, _font, Text, TextAlignmentOptions.TopLeft);
            _itemHint = Label("ItemHint", _window, 166f, 164f, 190f, 150f, 19f, _font, Dim, TextAlignmentOptions.TopLeft);
            _itemHint.text = "Click a weapon, bow, shield or piece of armour in your inventory.";

            // Left: what it costs.
            AddSection("Cost", "Materials", 30f, 350f, 340f, 206f);
            for (int i = 0; i < 5; i++) CostSlots.Add(MakeCostSlot(44f + i * 63f, 408f));
            _costHint = Label("CostHint", _window, 48f, 516f, 304f, 30f, 18f, _font, Dim, TextAlignmentOptions.Top);

            // Middle: the picture from the design, and the button.
            Image art = NewUi("Art", _window).gameObject.AddComponent<Image>();
            Put(art.rectTransform, 384f, 112f, 422f, 339.5f);
            art.sprite = Util.LoadSprite("Reforge_art.jpg");
            art.raycastTarget = false;
            Image artRing = NewUi("ArtRing", _window).gameObject.AddComponent<Image>();
            Put(artRing.rectTransform, 382f, 110f, 426f, 343.5f);
            artRing.raycastTarget = false;
            Color ring = MenuColors.Accent.Value; ring.a = 0.5f;
            MenuColors.StyleRing(artRing, ring);

            RectTransform b = NewUi("Reforge", _window);
            Put(b, 390f, 470f, 410f, 78f);
            Image plate = b.gameObject.AddComponent<Image>();
            _button = b.gameObject.AddComponent<Button>();
            _button.targetGraphic = plate;
            Navigation none = _button.navigation;
            none.mode = Navigation.Mode.None;
            _button.navigation = none;
            MenuColors.StyleActionButton(_button);
            _button.onClick.AddListener(StartReforge);
            _buttonText = Label("Label", b, 0f, 0f, 410f, 76f, 36f, _titleFont, MenuColors.Accent.Value, TextAlignmentOptions.Center);

            // Right: what you could get, with the chances.
            AddSection("Result", "Reforge result", 820f, 112f, 340f, 444f);
            _resultTitle = Label("ResultTitle", _window, 838f, 160f, 304f, 24f, 18f, _font, Dim, TextAlignmentOptions.Center);
            _resultIcon = ItemBox(838f, 192f, 92f, out _resultRing, false);
            _resultText = Label("ResultText", _window, 942f, 186f, 212f, 150f, 18f, _font, Text, TextAlignmentOptions.TopLeft);
            Line(838f, 336f, 304f);
            for (int i = 0; i < QualityTiers.Tiers.Count; i++)
            {
                // Best first, like the design.
                var box = new TierBox { Tier = QualityTiers.Tiers[QualityTiers.Tiers.Count - 1 - i] };
                float y = 344f + i * 29f;
                box.Mark = NewUi("Mark", _window).gameObject.AddComponent<Image>();
                Put(box.Mark.rectTransform, 846f, y + 9f, 10f, 10f);
                box.Mark.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
                box.Mark.raycastTarget = false;
                box.ChanceName = Label("ChanceName", _window, 870f, y, 180f, 28f, 19f, _font, Text, TextAlignmentOptions.Left);
                box.Chance = Label("Chance", _window, 1050f, y, 88f, 28f, 19f, _font, Text, TextAlignmentOptions.Right);
                if (i > 0) Line(838f, y, 304f);
                TierBoxes.Add(box);
            }

            // Bottom: how it works, and what each tier does.
            AddSection("Info", "Reforging", 30f, 568f, 380f, 196f);
            Label("InfoText", _window, 52f, 620f, 340f, 136f, 18f, _font, Text, TextAlignmentOptions.TopLeft).text =
                "\u2022 Rolls your item's quality again.\n\u2022 The result can be better or worse.\n" +
                "\u2022 Costs " + CostPercent.Value.ToString("0.#") + "% of what the item takes to make.\n" +
                "\u2022 Your item keeps its level and wear.";
            AddSection("Effects", "", 422f, 568f, 738f, 196f);
            _effectTitle = Label("EffectTitle", _window, 422f, 576f, 738f, 32f, 24f, _titleFont, MenuColors.Accent.Value, TextAlignmentOptions.Center);
            for (int i = 0; i < TierBoxes.Count; i++)
            {
                TierBox box = TierBoxes[TierBoxes.Count - 1 - i];   // worst first here
                float x = 436f + i * 102f;
                box.Ring = NewUi("Effect", _window).gameObject.AddComponent<Image>();
                Put(box.Ring.rectTransform, x, 640f, 98f, 76f);
                box.Ring.raycastTarget = false;
                box.Effect = Label("EffectText", _window, x + 3f, 640f, 92f, 76f, 17f, _font, Text, TextAlignmentOptions.Center);
                box.Effect.enableAutoSizing = true;
                box.Effect.fontSizeMin = 10f;
                box.Effect.fontSizeMax = 17f;
                box.Effect.textWrappingMode = TextWrappingModes.NoWrap;
            }
        }

        // A stone section with its title and a thin line under it.
        private static void AddSection(string name, string title, float x, float y, float w, float h)
        {
            MenuColors.AddSectionOutline(_window, "TheGodsForgotten_Section" + name, new Rect(x - W / 2f, H / 2f - y - h, w, h));
            if (title.Length > 0)
                Label(name + "Title", _window, x, y + 8f, w, 32f, 24f, _titleFont, MenuColors.Accent.Value, TextAlignmentOptions.Center).text = title;
            Line(x + 18f, y + 43f, w - 36f);
        }

        private static void Line(float x, float y, float w)
        {
            Image line = NewUi("Line", _window).gameObject.AddComponent<Image>();
            Put(line.rectTransform, x, y, w, 1f);
            Color c = MenuColors.Accent.Value; c.a = 0.25f;
            line.color = c;
            line.raycastTarget = false;
        }

        // A slot with an icon and a coloured edge. Clicking the item's own slot takes the item out again.
        private static Image ItemBox(float x, float y, float size, out Image ring, bool clickable)
        {
            Image box = NewUi("Slot", _window).gameObject.AddComponent<Image>();
            Put(box.rectTransform, x, y, size, size);
            MenuColors.StyleSlotBox(box);
            box.raycastTarget = clickable;
            if (clickable)
            {
                var button = box.gameObject.AddComponent<Button>();
                button.transition = Selectable.Transition.None;
                Navigation none = button.navigation;
                none.mode = Navigation.Mode.None;
                button.navigation = none;
                button.onClick.AddListener(() => { if (_doneAt < 0f) Choose(null); });
            }
            Image icon = NewUi("Icon", box.transform).gameObject.AddComponent<Image>();
            Put(icon.rectTransform, 10f, 10f, size - 20f, size - 20f);
            icon.preserveAspect = true;
            icon.raycastTarget = false;
            ring = NewUi("Ring", box.transform).gameObject.AddComponent<Image>();
            Put(ring.rectTransform, 0f, 0f, size, size);
            ring.raycastTarget = false;
            return icon;
        }

        private static CostSlot MakeCostSlot(float x, float y)
        {
            var slot = new CostSlot();
            RectTransform root = NewUi("Material", _window);
            Put(root, x, y, 60f, 100f);
            slot.Root = root.gameObject;
            slot.Name = Label("Name", root, 0f, 0f, 60f, 20f, 13f, _font, Dim, TextAlignmentOptions.Center);
            slot.Name.enableAutoSizing = true;
            slot.Name.fontSizeMin = 8f;
            slot.Name.fontSizeMax = 13f;
            slot.Name.textWrappingMode = TextWrappingModes.NoWrap;
            Image box = NewUi("Slot", root).gameObject.AddComponent<Image>();
            Put(box.rectTransform, 1f, 20f, 58f, 58f);
            MenuColors.StyleSlotBox(box);
            box.raycastTarget = false;
            slot.Icon = NewUi("Icon", root).gameObject.AddComponent<Image>();
            Put(slot.Icon.rectTransform, 7f, 26f, 46f, 46f);
            slot.Icon.preserveAspect = true;
            slot.Icon.raycastTarget = false;
            slot.Count = Label("Count", root, 0f, 78f, 60f, 22f, 16f, _font, Text, TextAlignmentOptions.Center);
            return slot;
        }

        private static RectTransform NewUi(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            return rt;
        }

        // Places a part by its top left corner, measured from its parent's top left corner.
        private static void Put(RectTransform rt, float x, float y, float w, float h)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(w, h);
        }

        private static TMP_Text Label(string name, Transform parent, float x, float y, float w, float h, float size,
            TMP_FontAsset font, Color colour, TextAlignmentOptions align)
        {
            RectTransform rt = NewUi(name, parent);
            var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            Put(rt, x, y, w, h);
            if (font != null) t.font = font;
            t.fontSize = size;
            t.color = colour;
            t.alignment = align;
            t.raycastTarget = false;
            t.richText = true;
            return t;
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
                    Plugin.Log.LogError("ReforgingStation window: " + ex);
                }
            }

            // A plain click on gear in your own bag chooses it. Anything you're already carrying with the mouse is
            // put down as usual.
            [HarmonyPatch(typeof(InventoryGui), "OnSelectedItem")]
            [HarmonyPrefix]
            private static bool ClickItem(InventoryGui __instance, InventoryGrid grid, ItemDrop.ItemData item, InventoryGrid.Modifier mod)
            {
                if (!_open || item == null || mod != InventoryGrid.Modifier.Select || Dragging(__instance) != null) return true;
                if (grid != __instance.m_playerGrid || !QualityTiers.CanHaveTier(item)) return true;
                if (_doneAt < 0f && item != _item) Choose(item);
                return false;
            }

            // Closing the window stops a running reforge right away. IsVisible stays true for a moment after closing,
            // so without this a reforge that was nearly done could still finish and take the materials.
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
