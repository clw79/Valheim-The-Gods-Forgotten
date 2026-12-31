using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // Runic Imbuing Table, part 7: the Trophies page of the window, where trophies become Runic Essence. Laid out after the
    // drawings ChatGPT made for it: your trophies on the left, what you get for them on the right, and one more question
    // before they're used up.
    internal static partial class ImbuingTable
    {
        private const int RowsPerColumn = 7;

        private class TrophyRow { public GameObject Root; public Image Icon, Ring; public TMP_Text Name, Land, Count; public ItemDrop.ItemData Item; }

        private static readonly List<TrophyRow> TrophyRows = new List<TrophyRow>();
        private static readonly List<ItemDrop.ItemData> Usable = new List<ItemDrop.ItemData>();   // one stack of every kind you can use
        private static string _trophy;                // the picked trophy's prefab name
        private static ItemDrop.ItemData _trophyItem; // a stack of it, for its name and picture
        private static int _many = 1;                 // how many to use
        private static string _made;                  // what the last extraction gave, shown until you pick something else
        private static Image _fromIcon, _toIcon;
        private static TMP_Text _fromText, _toText, _manyText, _extractHint, _extractText, _trophyNote, _confirmText, _confirmButtonText;
        private static Button _extractButton;
        private static GameObject _confirm;
        private static Image _confirmFrom, _confirmTo;

        private static void PickTrophy(ItemDrop.ItemData item)
        {
            CancelExtract();   // the question was about something else
            _trophyItem = item;
            _trophy = item != null ? PrefabOf(item) : null;
            _many = 1;
            _made = null;
            _nextRefresh = 0f;
        }

        private static void SetMany(int many)
        {
            Player player = Player.m_localPlayer;
            if (_trophy == null || player == null) return;
            CancelExtract();
            _many = Mathf.Clamp(many, 1, Mathf.Max(1, CountOf(player.GetInventory(), _trophy)));
            _made = null;
            _nextRefresh = 0f;
        }

        // The game's name of the trophy, in your language.
        private static string TrophyName() { return Localization.instance.Localize(_trophyItem.m_shared.m_name); }

        // ---------------------------------------------------------------- asking and doing

        private static void AskExtract()
        {
            Player player = Player.m_localPlayer;
            if (!_open || !_onTrophies || _trophy == null || player == null || ExtractRefusal(player, _trophy, _many) != null) return;
            int have = CountOf(player.GetInventory(), _trophy), gives = WorthOf(_trophy).Each * _many;
            int essence = player.GetInventory().CountItems(EssenceName);
            _confirmFrom.sprite = _trophyItem.GetIcon();
            _confirmTo.sprite = _essence.m_itemData.GetIcon();
            _confirmText.text = "<size=115%>Use " + _many + "x " + TrophyName() + "</size>\n<color=#" +
                ColorUtility.ToHtmlStringRGB(MenuColors.Accent.Value) + ">Get " + gives + " " + EssenceName + "</color>\n\n<size=85%>Trophies: " +
                have + " becomes " + (have - _many) + "\nEssence: " + essence + " becomes " + (essence + gives) + "\nThis can't be undone.</size>";
            _confirmButtonText.text = "Extract " + _many;
            _confirm.SetActive(true);
        }

        private static void CancelExtract() { if (_confirm != null) _confirm.SetActive(false); }

        private static void DoExtract()
        {
            if (!_confirm.activeSelf) return;
            _confirm.SetActive(false);
            Player player = Player.m_localPlayer;
            if (!_open || _trophy == null || player == null) return;
            int got = Extract(player, _trophy, _many);
            CraftingStation station = player.GetCurrentCraftingStation();
            if (got > 0 && station != null) station.m_craftItemDoneEffects.Create(player.transform.position, Quaternion.identity);
            SetMany(_many);
            _made = got > 0 ? "You got " + got + " " + EssenceName + "." : null;
        }

        // Controller, while the window has the focus: up and down pick a trophy, left and right how many, A extracts, and X
        // takes them all. In the question, A is yes and X is no.
        private static void TrophyKeys(InventoryGui gui)
        {
            if (!ZInput.IsExclusiveGamepadActive() || gui.ActiveGroup != 3 || Time.unscaledTime < _openedAt + 0.3f) return;
            if (_confirm.activeSelf)
            {
                if (ZInput.GetButtonDown("JoyButtonA")) DoExtract();
                else if (ZInput.GetButtonDown("JoyButtonX")) CancelExtract();
                return;
            }
            if (ZInput.GetButtonDown("JoyButtonA")) AskExtract();
            if (ZInput.GetButtonDown("JoyButtonX")) SetMany(int.MaxValue);
            if (ZInput.GetButtonDown("JoyDPadLeft")) SetMany(_many - 1);
            if (ZInput.GetButtonDown("JoyDPadRight")) SetMany(_many + 1);
            int step = ZInput.GetButtonDown("JoyDPadDown") ? 1 : ZInput.GetButtonDown("JoyDPadUp") ? -1 : 0;
            if (step == 0 || Usable.Count == 0) return;
            int at = Usable.FindIndex(i => PrefabOf(i) == _trophy);
            PickTrophy(Usable[at < 0 ? 0 : (at + step + Usable.Count) % Usable.Count]);
        }

        // ---------------------------------------------------------------- filling it in

        private static void RefreshTrophies(Player player)
        {
            Inventory bag = player.GetInventory();
            Color plain = MenuColors.Accent.Value;

            // One row for each kind of trophy you can use, the most valuable land last.
            Usable.Clear();
            foreach (ItemDrop.ItemData item in bag.GetAllItems())
                if (IsTrophy(item) && WorthOf(PrefabOf(item)) != null && !Usable.Exists(u => PrefabOf(u) == PrefabOf(item))) Usable.Add(item);
            Usable.Sort((a, b) =>
            {
                int land = Lands.IndexOf(WorthOf(PrefabOf(a)).Land).CompareTo(Lands.IndexOf(WorthOf(PrefabOf(b)).Land));
                return land != 0 ? land : string.CompareOrdinal(PrefabOf(a), PrefabOf(b));
            });
            for (int i = 0; i < TrophyRows.Count; i++)
            {
                TrophyRow row = TrophyRows[i];
                bool used = i < Usable.Count;
                row.Root.SetActive(used);
                row.Item = used ? Usable[i] : null;
                if (!used) continue;
                string prefab = PrefabOf(row.Item);
                Worth worth = WorthOf(prefab);
                row.Icon.sprite = row.Item.GetIcon();
                row.Name.text = Localization.instance.Localize(row.Item.m_shared.m_name);
                row.Land.text = "<color=#" + worth.Land.Colour + ">" + worth.Land.Name + "</color>, " + worth.Each + " each";
                row.Count.text = "x" + CountOf(bag, prefab);
                row.Ring.enabled = prefab == _trophy;
                row.Ring.color = plain;
            }
            _trophyNote.text = Usable.Count == 0 ? "You have no trophies that can be used.\nBoss and quest trophies are protected."
                : (Usable.Count > TrophyRows.Count ? (Usable.Count - TrophyRows.Count) + " more kinds in your inventory. Click them there.\n" : "") +
                "Boss and quest trophies are protected.";

            // The picked one. Used up, dropped or stored: nothing is picked any more, but the result stays readable.
            int have = _trophy != null ? CountOf(bag, _trophy) : 0;
            if (_trophy != null && have == 0) { string made = _made; PickTrophy(null); _made = made; }
            bool has = _trophy != null;
            Worth value = has ? WorthOf(_trophy) : null;
            if (_many > have && has) SetMany(have);   // some went somewhere else in the meantime
            string refusal = has ? ExtractRefusal(player, _trophy, _many) : null;
            int essence = bag.CountItems(EssenceName);

            _fromIcon.enabled = has;
            if (has) _fromIcon.sprite = _trophyItem.GetIcon();
            _fromText.text = !has ? "Pick a trophy on the left, or click one in your inventory."
                : "<size=115%>" + TrophyName() + "</size>\nYou have " + have + (value != null ? "\nGives " + value.Each + " essence each" : "");
            _fromText.color = has ? StationWindow.Text : StationWindow.Dim;
            _manyText.text = value != null ? _many.ToString() : "-";
            _toIcon.enabled = _essence != null;
            if (_essence != null) _toIcon.sprite = _essence.m_itemData.GetIcon();
            _toText.text = "<size=115%>" + EssenceName + (value != null ? " x" + value.Each * _many : "") + "</size>\nYou have " + essence +
                (value != null ? ", then " + (essence + value.Each * _many) : "");
            _extractHint.text = refusal ?? _made ?? (has ? "This uses up the trophies." : "");
            _extractHint.color = refusal != null ? StationWindow.Bad : _made != null ? plain : StationWindow.Dim;
            _extractButton.interactable = has && refusal == null;
            _extractText.color = _extractButton.interactable ? plain : StationWindow.Dim;
        }

        // ---------------------------------------------------------------- building it

        private static void BuildTrophies(RectTransform page)
        {
            StationWindow w = _window;
            TrophyRows.Clear();

            // Left: your trophies, in two columns.
            w.Section("Trophies", "Your trophies", 30f, 112f, 600f, 664f);
            for (int i = 0; i < RowsPerColumn * 2; i++)
            {
                var row = new TrophyRow();
                Image back = StationWindow.Picture("Row", page, i < RowsPerColumn ? 44f : 334f, 164f + i % RowsPerColumn * 76f, 282f, 70f);
                back.color = new Color(1f, 1f, 1f, 0.05f);
                StationWindow.Clickable(back, () => { if (row.Item != null) PickTrophy(row.Item); });
                Image slotRing;
                row.Root = back.gameObject;
                row.Icon = w.ItemBox(back.transform, 6f, 6f, 58f, 5f, null, out slotRing);
                slotRing.enabled = false;
                row.Name = w.Label("Name", back.transform, 74f, 8f, 156f, 28f, 19f, StationWindow.Text, TextAlignmentOptions.Left);
                row.Land = w.Label("Land", back.transform, 74f, 36f, 156f, 24f, 16f, StationWindow.Dim, TextAlignmentOptions.Left);
                row.Count = w.Label("Count", back.transform, 230f, 20f, 44f, 30f, 19f, StationWindow.Text, TextAlignmentOptions.Right);
                StationWindow.Shrink(row.Name, 11f);
                StationWindow.Shrink(row.Land, 10f);
                StationWindow.Shrink(row.Count, 10f);
                row.Ring = StationWindow.Picture("Ring", back.transform, 0f, 0f, 282f, 70f);
                MenuColors.StyleRing(row.Ring, MenuColors.Accent.Value);
                TrophyRows.Add(row);
            }
            _trophyNote = w.Label("Note", page, 48f, 702f, 564f, 64f, 18f, StationWindow.Dim, TextAlignmentOptions.Center);

            // Right: what you put in, how many, and what you get.
            Image ring;
            w.Section("Extract", "Extraction", 642f, 112f, 518f, 664f);
            _fromIcon = w.ItemBox(page, 666f, 172f, 104f, 10f, null, out ring);
            ring.enabled = false;
            _fromText = w.Label("From", page, 790f, 176f, 350f, 100f, 20f, StationWindow.Text, TextAlignmentOptions.TopLeft);
            TMP_Text label;
            w.Label("ManyTitle", page, 666f, 302f, 470f, 26f, 18f, StationWindow.Dim, TextAlignmentOptions.Left).text = "How many";
            w.SmallButton(666f, 336f, 64f, 54f, "-", 32f, () => SetMany(_many - 1), out label, out ring);
            _manyText = w.Label("Many", page, 736f, 336f, 90f, 54f, 28f, StationWindow.Text, TextAlignmentOptions.Center);
            w.SmallButton(832f, 336f, 64f, 54f, "+", 32f, () => SetMany(_many + 1), out label, out ring);
            w.SmallButton(916f, 336f, 100f, 54f, "All", 24f, () => SetMany(int.MaxValue), out label, out ring);
            w.Line(666f, 420f, 470f);
            w.Label("ToTitle", page, 666f, 436f, 470f, 26f, 18f, StationWindow.Dim, TextAlignmentOptions.Left).text = "You get";
            _toIcon = w.ItemBox(page, 666f, 472f, 104f, 10f, null, out ring);
            MenuColors.StyleRing(ring, MenuColors.Accent.Value);
            _toText = w.Label("To", page, 790f, 482f, 350f, 90f, 20f, StationWindow.Text, TextAlignmentOptions.TopLeft);
            _extractHint = w.Label("ExtractHint", page, 666f, 604f, 470f, 40f, 19f, StationWindow.Dim, TextAlignmentOptions.Center);
            _extractButton = w.ActionButton(781f, 664f, 240f, 86f, AskExtract, out _extractText);
            _extractText.text = "Extract";
            StationWindow.Shrink(_extractText, 16f);
        }

        // The question: a small window over a darkened one, which also catches the clicks meant for what's behind it.
        private static void BuildConfirm()
        {
            StationWindow w = _window;
            RectTransform page = w.Page("Confirm", 0f);
            _confirm = page.gameObject;
            Image dark = StationWindow.Picture("Dark", page, 8f, 8f, W - 16f, H - 16f);
            dark.color = new Color(0f, 0f, 0f, 0.7f);
            dark.raycastTarget = true;
            // The board itself is a little see-through, so the page behind it would shine through the text.
            StationWindow.Picture("Backing", page, 251f, 226f, 688f, 388f).color = new Color(0.03f, 0.04f, 0.05f, 1f);
            Image board = StationWindow.Picture("Board", page, 245f, 220f, 700f, 400f);
            MenuColors.StylePanel(board, true);
            w.Title("ConfirmTitle", page, 245f, 244f, 700f, 40f, 30f).text = "Use these trophies?";
            Image ring;
            _confirmFrom = w.ItemBox(page, 281f, 330f, 96f, 9f, null, out ring);
            ring.enabled = false;
            _confirmTo = w.ItemBox(page, 813f, 330f, 96f, 9f, null, out ring);
            MenuColors.StyleRing(ring, MenuColors.Accent.Value);
            _confirmText = w.Label("ConfirmText", page, 389f, 306f, 412f, 190f, 20f, StationWindow.Text, TextAlignmentOptions.Center);
            TMP_Text label;
            w.ActionButton(295f, 508f, 260f, 80f, CancelExtract, out label);
            label.text = "Cancel";
            StationWindow.Shrink(label, 16f);
            w.ActionButton(635f, 508f, 260f, 80f, DoExtract, out _confirmButtonText);
            StationWindow.Shrink(_confirmButtonText, 16f);
            _confirm.SetActive(false);
        }
    }
}
