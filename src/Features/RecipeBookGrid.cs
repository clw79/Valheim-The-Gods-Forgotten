using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // A field of item pictures you can scroll through, for the Recipe Book. The game has well over a thousand items and
    // pieces, too many to make a box for each. So there are only as many boxes as fit on screen, and scrolling
    // changes which items they show.
    internal class RecipeBookGrid : MonoBehaviour, IScrollHandler
    {
        internal const float Cell = 54f;

        private class Box { public GameObject Root; public Image Icon; public RecipeBook.Entry Shows; }

        private readonly List<Box> _boxes = new List<Box>();
        private List<RecipeBook.Entry> _items = new List<RecipeBook.Entry>();
        private int _columns, _rows, _top;
        private Scrollbar _bar;
        private bool _moving;   // we are moving the bar ourselves

        internal Action<RecipeBook.Entry> Clicked;
        internal Action<RecipeBook.Entry> Pointed;   // null when the mouse leaves

        // How wide a grid with this many columns is, with its scrollbar.
        internal static float WidthOf(int columns) { return columns * Cell + 14f; }

        internal void Build(int columns, int rows)
        {
            _columns = columns;
            _rows = rows;
            // See-through, but it catches the mouse wheel between the boxes.
            gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0f);
            for (int i = 0; i < columns * rows; i++) _boxes.Add(MakeBox(i));
            _bar = RecipeBookWindow.MakeScrollbar(transform, columns * Cell + 4f, 0f, 8f, rows * Cell - 4f);
            _bar.onValueChanged.AddListener(OnBar);
        }

        private Box MakeBox(int i)
        {
            RectTransform rt = RecipeBookWindow.NewUi("Box", transform);
            RecipeBookWindow.Put(rt, i % _columns * Cell, i / _columns * Cell, Cell - 4f, Cell - 4f);
            var box = new Box { Root = rt.gameObject };
            Image plate = rt.gameObject.AddComponent<Image>();
            Button button = rt.gameObject.AddComponent<Button>();
            button.targetGraphic = plate;
            MenuColors.StyleSmallButton(button);
            RecipeBookWindow.OnClick(button, () => { if (box.Shows != null && Clicked != null) Clicked(box.Shows); });
            RectTransform icon = RecipeBookWindow.NewUi("Icon", rt);
            RecipeBookWindow.Put(icon, 5f, 5f, Cell - 14f, Cell - 14f);
            box.Icon = icon.gameObject.AddComponent<Image>();
            box.Icon.preserveAspect = true;
            box.Icon.raycastTarget = false;
            var hover = rt.gameObject.AddComponent<RecipeBookHover>();
            hover.Changed = on => { if (Pointed != null) Pointed(on ? box.Shows : null); };
            return box;
        }

        internal void Show(List<RecipeBook.Entry> items)
        {
            _items = items;
            _top = 0;
            Fill();
        }

        private int LastTop { get { return Mathf.Max(0, (_items.Count + _columns - 1) / _columns - _rows); } }

        private void Fill()
        {
            for (int i = 0; i < _boxes.Count; i++)
            {
                Box box = _boxes[i];
                int at = _top * _columns + i;
                box.Shows = at < _items.Count ? _items[at] : null;
                if (box.Root.activeSelf != (box.Shows != null)) box.Root.SetActive(box.Shows != null);
                if (box.Shows != null) box.Icon.sprite = box.Shows.Icon;
            }
            int last = LastTop;
            _moving = true;
            _bar.gameObject.SetActive(last > 0);
            _bar.size = Mathf.Clamp(_rows / (float)(last + _rows), 0.06f, 1f);
            _bar.value = last > 0 ? 1f - _top / (float)last : 1f;
            _moving = false;
        }

        private void OnBar(float value)
        {
            if (_moving) return;
            int top = Mathf.RoundToInt((1f - value) * LastTop);
            if (top == _top) return;
            _top = top;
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
            int top = Mathf.Clamp(_top + step, 0, LastTop);
            if (top == _top) return;
            _top = top;
            Fill();
            // Another item slid under the mouse.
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
