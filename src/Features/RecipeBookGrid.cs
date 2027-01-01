using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // A field of item pictures you can scroll through, for the Recipe Book. The game has well over a thousand items and
    // pieces, too many to make a box for each. So there are only as many boxes as fit on screen, and scrolling
    // changes which items they show. Between the items there can be a heading for each section.
    internal class RecipeBookGrid : MonoBehaviour, IScrollHandler
    {
        private const float HeadH = 32f;

        private class Box { public GameObject Root; public Image Icon; public RecipeBook.Entry Shows; }
        private class Row { public string Title; public int First, Count; }   // a heading, or a line of items

        private readonly List<Box> _boxes = new List<Box>();
        private readonly List<TextMeshProUGUI> _heads = new List<TextMeshProUGUI>();
        private readonly List<Row> _rows = new List<Row>();
        private List<RecipeBook.Entry> _items = new List<RecipeBook.Entry>();
        private int _columns, _top, _lastTop;
        private float _cell, _height;
        private Scrollbar _bar;
        private bool _moving;   // we are moving the bar ourselves

        internal Action<RecipeBook.Entry> Clicked;
        internal Action<RecipeBook.Entry> Pointed;   // null when the mouse leaves

        // Fills an area of this size with boxes of about the size in the settings, and a scrollbar beside it.
        internal void Build(float width, float height, Func<Transform, TextMeshProUGUI> makeHead)
        {
            _columns = Mathf.Max(1, Mathf.RoundToInt(width / RecipeBook.IconSize.Value));
            _cell = width / _columns;
            _height = height;
            // See-through, but it catches the mouse wheel between the boxes.
            gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0f);
            for (int i = 0; i < _columns * Mathf.FloorToInt(height / _cell); i++) _boxes.Add(MakeBox());
            for (int i = 0; i < Mathf.CeilToInt(height / (HeadH + _cell)) + 1; i++)
            {
                TextMeshProUGUI head = makeHead(transform);
                head.raycastTarget = false;
                _heads.Add(head);
            }
            _bar = RecipeBookWindow.MakeScrollbar(transform, width + 4f, 0f, 8f, height - 4f);
            _bar.onValueChanged.AddListener(OnBar);
        }

        private Box MakeBox()
        {
            RectTransform rt = RecipeBookWindow.NewUi("Box", transform);
            var box = new Box { Root = rt.gameObject };
            Image plate = rt.gameObject.AddComponent<Image>();
            Button button = rt.gameObject.AddComponent<Button>();
            button.targetGraphic = plate;
            MenuColors.StyleSmallButton(button);
            RecipeBookWindow.OnClick(button, () => { if (box.Shows != null && Clicked != null) Clicked(box.Shows); });
            RectTransform icon = RecipeBookWindow.NewUi("Icon", rt);
            RecipeBookWindow.Put(icon, 3f, 3f, _cell - 10f, _cell - 10f);
            box.Icon = icon.gameObject.AddComponent<Image>();
            box.Icon.preserveAspect = true;
            box.Icon.raycastTarget = false;
            var hover = rt.gameObject.AddComponent<RecipeBookHover>();
            hover.Changed = on => { if (Pointed != null) Pointed(on ? box.Shows : null); };
            return box;
        }

        internal void Show(List<RecipeBook.Entry> items, bool headings)
        {
            _items = items;
            _rows.Clear();
            for (int i = 0; i < items.Count;)
            {
                int end = i + 1;
                if (headings)
                {
                    while (end < items.Count && items[end].Part == items[i].Part) end++;
                    _rows.Add(new Row { Title = items[i].Part.Title + "  (" + (end - i) + ")" });
                }
                else end = items.Count;
                for (; i < end; i += _columns) _rows.Add(new Row { First = i, Count = Mathf.Min(_columns, end - i) });
                i = end;
            }
            // How far you can scroll: until the last row just fits.
            _lastTop = _rows.Count;
            float room = _height + 0.5f;
            while (_lastTop > 0 && HeightOf(_rows[_lastTop - 1]) <= room) room -= HeightOf(_rows[--_lastTop]);
            _top = 0;
            Fill();
        }

        private float HeightOf(Row row) { return row.Title != null ? HeadH : _cell; }

        private void Fill()
        {
            int box = 0, head = 0, shown = 0;
            float y = 0f;
            for (int r = _top; r < _rows.Count && y + HeightOf(_rows[r]) <= _height + 0.5f; r++, shown++)
            {
                Row row = _rows[r];
                if (row.Title != null)
                {
                    if (y + HeadH + _cell > _height + 0.5f) break;   // no heading without anything under it
                    if (head < _heads.Count)
                    {
                        TextMeshProUGUI text = _heads[head++];
                        RecipeBookWindow.Put(text.rectTransform, 4f, y, _columns * _cell - 8f, HeadH);
                        text.text = row.Title;
                        text.gameObject.SetActive(true);
                    }
                }
                else
                    for (int i = 0; i < row.Count && box < _boxes.Count; i++)
                    {
                        Box b = _boxes[box++];
                        b.Shows = _items[row.First + i];
                        b.Icon.sprite = b.Shows.Icon;
                        RecipeBookWindow.Put((RectTransform)b.Root.transform, i * _cell, y, _cell - 4f, _cell - 4f);
                        if (!b.Root.activeSelf) b.Root.SetActive(true);
                    }
                y += HeightOf(row);
            }
            for (; box < _boxes.Count; box++)
            {
                _boxes[box].Shows = null;
                if (_boxes[box].Root.activeSelf) _boxes[box].Root.SetActive(false);
            }
            for (; head < _heads.Count; head++) _heads[head].gameObject.SetActive(false);
            int last = _lastTop;
            _moving = true;
            _bar.gameObject.SetActive(last > 0);
            _bar.size = Mathf.Clamp(shown / (float)Mathf.Max(1, _rows.Count), 0.06f, 1f);
            _bar.value = last > 0 ? 1f - _top / (float)last : 1f;
            _moving = false;
        }

        private void OnBar(float value)
        {
            if (_moving) return;
            int top = Mathf.RoundToInt((1f - value) * _lastTop);
            if (top == _top) return;
            _top = top;
            if (Pointed != null) Pointed(null);
            // Fill the boxes, but leave the bar where the mouse holds it.
            float held = _bar.value;
            Fill();
            _moving = true;
            _bar.value = held;
            _moving = false;
        }

        public void OnScroll(PointerEventData data)
        {
            int step = data.scrollDelta.y > 0f ? -1 : data.scrollDelta.y < 0f ? 1 : 0;
            int top = Mathf.Clamp(_top + step, 0, _lastTop);
            if (top == _top) return;
            _top = top;
            Fill();
            // Another item slid under the mouse, or none.
            if (Pointed != null) Pointed(null);
            foreach (Box box in _boxes)
                if (box.Shows != null && Pointed != null &&
                    RectTransformUtility.RectangleContainsScreenPoint((RectTransform)box.Root.transform, data.position)) Pointed(box.Shows);
        }
    }

    // Tells when the mouse comes onto or leaves a part of the book.
    internal class RecipeBookHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        internal Action<bool> Changed;
        public void OnPointerEnter(PointerEventData eventData) { if (Changed != null) Changed(true); }
        public void OnPointerExit(PointerEventData eventData) { if (Changed != null) Changed(false); }
    }
}
