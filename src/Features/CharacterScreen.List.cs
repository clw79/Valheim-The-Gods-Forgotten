using System.Collections.Generic;
using BepInEx.Configuration;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // [CharacterList]: every character in a list down the side, instead of clicking through them one
    // at a time with the arrows.
    //
    // Each row is a Unity Button. Clicking one sets the game's private m_profileIndex and calls the
    // game's own UpdateCharacterList(), exactly what the arrow buttons do, so the preview, the name and
    // everything else follow. With many characters the list scrolls (a ScrollRect with a mask).
    // The Up/Down arrow keys move through the list too (the game doesn't use them on this screen).
    //
    // The game's left/right arrow buttons are made invisible rather than switched off, because a
    // gamepad presses them through their button hints (UIGamePad), which only works while they're on.
    internal static partial class CharacterScreen
    {
        private const string ListSection = "CharacterList";

        internal static ConfigEntry<bool> ListEnabled;
        internal static ConfigEntry<string> ListTitle;
        internal static ConfigEntry<bool> HideArrows;
        internal static ConfigEntry<bool> ArrowKeys;
        internal static ConfigEntry<Side> ListSide;
        internal static ConfigEntry<float> ListX;
        internal static ConfigEntry<float> ListY;
        internal static ConfigEntry<float> ListWidth;
        internal static ConfigEntry<int> ListRows;

        private const float RowHeight = 40f, RowGap = 6f, ListPad = 14f, HeaderHeight = 46f;

        private static RectTransform _list, _listContent, _listViewport;
        private static TextMeshProUGUI _listTitle;
        private static readonly List<Button> _rows = new List<Button>();
        private static string _listKey;
        private static bool _arrowsHidden;

        private static void InitList(ConfigFile config)
        {
            ListEnabled = config.Bind(ListSection, "Enabled", true,
                "Show all your characters in a list down the side; click one to pick it. Changes apply live.");
            ListTitle = config.Bind(ListSection, "Title", "Characters",
                "The heading above the list.");
            HideArrows = config.Bind(ListSection, "HideArrows", true,
                "Hide the game's left/right arrows while the list is shown (a gamepad can still switch characters).");
            ArrowKeys = config.Bind(ListSection, "ArrowKeys", true,
                "Use the Up and Down arrow keys to move through the list.");
            ListSide = config.Bind(ListSection, "Side", Side.Left,
                "Which side of the screen the list sits on.");
            ListX = config.Bind(ListSection, "DistanceFromEdge", 70f,
                new ConfigDescription("Gap between the list and the screen edge, in UI pixels.", new AcceptableValueRange<float>(0f, 800f)));
            ListY = config.Bind(ListSection, "Height", 60f,
                new ConfigDescription("Moves the list up (or down with a minus number) from the middle of the screen, in UI pixels.",
                    new AcceptableValueRange<float>(-500f, 500f)));
            ListWidth = config.Bind(ListSection, "Width", 320f,
                new ConfigDescription("Width of the list, in UI pixels.", new AcceptableValueRange<float>(200f, 600f)));
            ListRows = config.Bind(ListSection, "VisibleRows", 8,
                new ConfigDescription("How many names fit before the list scrolls.", new AcceptableValueRange<int>(3, 20)));
        }

        private static void BuildList(FejdStartup fs)
        {
            _list = NewUi("TheGodsForgotten_CharacterList", fs.m_characterSelectScreen.transform);
            Image bg = _list.gameObject.AddComponent<Image>();
            bg.raycastTarget = true;   // so scrolling with the mouse wheel over the list works

            _listTitle = NewText("Title", _list, fs, 28f);
            RectTransform trt = _listTitle.rectTransform;
            trt.anchorMin = new Vector2(0f, 1f);
            trt.anchorMax = new Vector2(1f, 1f);
            trt.pivot = new Vector2(0.5f, 1f);
            trt.offsetMin = new Vector2(ListPad + 8f, -HeaderHeight);
            trt.offsetMax = new Vector2(-ListPad, -8f);
            _listTitle.alignment = TextAlignmentOptions.MidlineLeft;
            Image line = NewBox("Line", _list, Accent);
            RectTransform lrt = line.rectTransform;
            lrt.anchorMin = new Vector2(0f, 1f);
            lrt.anchorMax = new Vector2(1f, 1f);
            lrt.pivot = new Vector2(0.5f, 1f);
            lrt.offsetMin = new Vector2(ListPad, -HeaderHeight - 2f);
            lrt.offsetMax = new Vector2(-ListPad, -HeaderHeight);

            _listViewport = NewUi("Viewport", _list);
            _listViewport.anchorMin = Vector2.zero;
            _listViewport.anchorMax = Vector2.one;
            _listViewport.offsetMin = new Vector2(ListPad, ListPad);
            _listViewport.offsetMax = new Vector2(-ListPad, -HeaderHeight - 10f);
            _listViewport.gameObject.AddComponent<RectMask2D>();   // hides rows scrolled out of view

            _listContent = NewUi("Content", _listViewport);
            _listContent.anchorMin = new Vector2(0f, 1f);
            _listContent.anchorMax = new Vector2(1f, 1f);
            _listContent.pivot = new Vector2(0.5f, 1f);
            _listContent.offsetMin = Vector2.zero;
            _listContent.offsetMax = Vector2.zero;

            var scroll = _list.gameObject.AddComponent<ScrollRect>();
            scroll.content = _listContent;
            scroll.viewport = _listViewport;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 30f;
            _list.gameObject.SetActive(false);
            _listKey = null;
        }

        private static void RefreshList(FejdStartup fs)
        {
            if (!ListEnabled.Value && _list == null) { HideGameArrows(fs, false); return; }
            if (_list == null) BuildList(fs);
            HideGameArrows(fs, ListEnabled.Value && HideArrows.Value);

            List<PlayerProfile> profiles = Profiles(fs) ?? new List<PlayerProfile>();
            int selected = ProfileIndex(fs);

            // Size and place the panel.
            bool right = ListSide.Value == Side.Right;
            float ax = right ? 1f : 0f;
            int visible = Mathf.Clamp(profiles.Count, 1, ListRows.Value);
            float height = HeaderHeight + 10f + ListPad + visible * (RowHeight + RowGap) - RowGap + ListPad;
            _list.anchorMin = _list.anchorMax = new Vector2(ax, 0.5f);
            _list.pivot = new Vector2(ax, 0.5f);
            _list.anchoredPosition = new Vector2(right ? -ListX.Value : ListX.Value, ListY.Value);
            _list.sizeDelta = new Vector2(ListWidth.Value, height);
            MenuColors.StylePanel(_list.GetComponent<Image>(), true);   // the shared [PanelStyle] look
            _listTitle.text = ListTitle.Value;
            _listTitle.color = Accent;

            // Rebuild the rows only when the characters themselves changed (new, deleted, renamed).
            var key = new System.Text.StringBuilder();
            foreach (PlayerProfile p in profiles) key.Append(p.GetFilename()).Append('|');
            if (key.ToString() != _listKey)
            {
                _listKey = key.ToString();
                foreach (Button b in _rows) if (b != null) Object.Destroy(b.gameObject);
                _rows.Clear();
                for (int i = 0; i < profiles.Count; i++) _rows.Add(NewRow(fs, i, profiles[i].GetName()));
                _listContent.sizeDelta = new Vector2(0f, profiles.Count * (RowHeight + RowGap));
            }

            for (int i = 0; i < _rows.Count; i++) StyleRow(_rows[i], i == selected);
            ScrollTo(selected);
        }

        private static Button NewRow(FejdStartup fs, int index, string name)
        {
            RectTransform rt = NewUi("Row" + index, _listContent);
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.offsetMin = new Vector2(0f, -(index * (RowHeight + RowGap)) - RowHeight);
            rt.offsetMax = new Vector2(0f, -(index * (RowHeight + RowGap)));
            Image img = rt.gameObject.AddComponent<Image>();
            img.color = Color.white;
            var button = rt.gameObject.AddComponent<Button>();
            button.targetGraphic = img;
            var nav = button.navigation;
            nav.mode = Navigation.Mode.None;   // arrow keys are ours, not Unity's button-hopping
            button.navigation = nav;
            int i = index;
            button.onClick.AddListener(() => SelectProfile(fs, i));

            TextMeshProUGUI label = NewText("Name", rt, fs, 22f);
            Stretch(label.rectTransform);
            label.rectTransform.offsetMin = new Vector2(14f, 0f);
            label.rectTransform.offsetMax = new Vector2(-10f, 0f);
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.text = name;
            return button;
        }

        // With the Ornate look each row is a steel plate like the buttons along the bottom: dark, blue when
        // pointed at, and the shown character's row stays blue. Otherwise (Modern look) the shown row is lit
        // in the accent colour and the rest are faint and light up under the mouse.
        private static void StyleRow(Button b, bool selected)
        {
            if (b == null) return;
            Sprite dark = MenuColors.PlateSprite("PlateDark"), blue = MenuColors.PlateSprite("PlateBlue");
            if (dark != null && blue != null)
            {
                var img = (Image)b.targetGraphic;
                img.sprite = selected ? blue : dark;
                img.type = Image.Type.Sliced;
                img.pixelsPerUnitMultiplier = 44f / RowHeight;   // plate pictures are 44 px tall
                img.color = Color.white;
                SpriteState ss = new SpriteState();
                ss.highlightedSprite = blue;
                ss.pressedSprite = blue;
                ss.selectedSprite = img.sprite;
                b.spriteState = ss;
                b.transition = Selectable.Transition.SpriteSwap;
                var plateLabel = b.GetComponentInChildren<TextMeshProUGUI>();
                if (plateLabel != null)
                {
                    plateLabel.color = MenuColors.PlateLabelColor;
                    plateLabel.rectTransform.offsetMin = new Vector2(24f, 0f);   // clear of the plate's pointed end
                    plateLabel.rectTransform.offsetMax = new Vector2(-20f, 0f);
                }
                return;
            }
            b.transition = Selectable.Transition.ColorTint;
            Color accent = Accent;
            ColorBlock cb = b.colors;
            cb.normalColor = selected ? new Color(accent.r, accent.g, accent.b, 0.35f) : new Color(1f, 1f, 1f, 0.06f);
            cb.highlightedColor = new Color(accent.r, accent.g, accent.b, selected ? 0.45f : 0.2f);
            cb.pressedColor = new Color(accent.r, accent.g, accent.b, 0.55f);
            cb.selectedColor = cb.normalColor;
            cb.colorMultiplier = 1f;
            cb.fadeDuration = 0.08f;
            b.colors = cb;
            var label = b.GetComponentInChildren<TextMeshProUGUI>();
            if (label != null) label.color = selected ? Color.white : new Color(0.82f, 0.86f, 0.9f);
        }

        // Scrolls so the shown character's row is in view.
        private static void ScrollTo(int index)
        {
            if (_listContent == null || index < 0) return;
            float top = index * (RowHeight + RowGap);
            float bottom = top + RowHeight;
            float view = _listViewport.rect.height;
            Vector2 pos = _listContent.anchoredPosition;
            if (top < pos.y) pos.y = top;
            else if (bottom > pos.y + view) pos.y = bottom - view;
            pos.y = Mathf.Clamp(pos.y, 0f, Mathf.Max(0f, _listContent.sizeDelta.y - view));
            _listContent.anchoredPosition = pos;
        }

        // Up/Down arrow keys, only while nothing else wants the keyboard.
        private static void UpdateListKeys(FejdStartup fs)
        {
            if (!ArrowKeys.Value || Util.Typing() || UnifiedPopup.IsVisible()) return;
            if (Active(fs.m_removeCharacterDialog) || Active(fs.m_newCharacterPanel)) return;
            if (ZInput.GetKeyDown(KeyCode.UpArrow, false)) SelectProfile(fs, ProfileIndex(fs) - 1);
            else if (ZInput.GetKeyDown(KeyCode.DownArrow, false)) SelectProfile(fs, ProfileIndex(fs) + 1);
        }

        // Makes the game's arrow buttons invisible (every picture and label on them switched off) while
        // leaving the buttons themselves on, so a gamepad can still press them. (They already carry a
        // CanvasGroup the game uses, so we don't touch that.)
        private static void HideGameArrows(FejdStartup fs, bool hide)
        {
            if (hide == _arrowsHidden) return;
            _arrowsHidden = hide;
            foreach (Button b in new[] { fs.m_csLeftButton, fs.m_csRightButton })
            {
                if (b == null) continue;
                foreach (Graphic g in b.GetComponentsInChildren<Graphic>(true)) g.enabled = !hide;
            }
        }
    }
}
