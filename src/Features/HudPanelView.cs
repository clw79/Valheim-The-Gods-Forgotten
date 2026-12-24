using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // The HUD panel on screen. All sizes and places here are in pixels of the art, measured from the middle of
    // the big diamond (x right, y up), and come from the V09 layout. The whole panel is then scaled down.
    internal class HudPanelView : MonoBehaviour
    {
        private const float ArtScale = 0.45f;        // art pixels to screen units at Scale = 1

        private const float DiamondSize = 400f;      // the frame picture
        private const float BossSize = 332f;         // boss picture behind it, a little bigger than the hole
        private const float NoBossSize = 308f;       // the empty stone
        private const float PaintedHalf = 183f;      // from the middle of the diamond to its painted edge

        private const float RowTop = 159f;           // top of the first bar
        private const float RowStep = 100f;          // from one bar to the next
        private const float BarLeft = 5f;            // bars start under the diamond, which is drawn over them
        private static readonly Vector2 BigBar = new Vector2(730f, 98f);
        private static readonly Vector2 SmallBar = new Vector2(452f, 68f);

        private const float BigFillEnd = 708f;       // where the colour ends in the fill pictures; the rest is the tip
        private const float SmallFillEnd = 437f;

        private const float SlotSize = 73f;
        private const float SlotMiddle = 202.5f;     // their lower points end 7 px above the health bar
        private static readonly float[] SlotX = { 236.5f, 316.5f, 396.5f, 483.5f, 563.5f, 643.5f };

        private static HudPanelView _instance;

        // True only while the panel is built, working and on screen.
        internal static bool Showing { get { return _instance != null && _instance._built && !_instance._failed && _instance._on; } }

        private class Bar
        {
            public RectTransform Rt;
            public Image Fill, Frame;
            public Number Text;
            public float Length, Height;
            public float End;            // where the colour ends in the fill picture (share of its width)
            public float Start;          // where the bar comes out from under the diamond
            public float Shown = -1f;    // what is on screen now; glides to the real value
            public int Now = -1, Max = -1;
            public float FlashUntil;
        }

        private class Slot
        {
            public RectTransform Rt;
            public Image Icon, Sweep;
            public Number Text;
        }

        private RectTransform _panel;
        private RectTransform _holder;     // everything visible; switched off as one
        private RectTransform _diamond, _bossRect;
        private Image _boss, _bossSweep, _powerIcon;
        private Number _powerTime;
        private StatusEffect _power;
        private bool _powerKnown;
        private Bar _health, _stamina, _eitr, _adrenaline;
        private Bar[] _rows;
        private readonly Slot[] _slots = new Slot[6];
        private bool _built, _failed, _on;

        // ---------------------------------------------------------------- called by HudPanel

        internal static void Refresh()
        {
            if (_instance != null && !_instance._failed) _instance.Tick();
        }

        internal static void GiveUp()
        {
            if (_instance == null) return;
            _instance._failed = true;
            if (_instance._holder != null) _instance._holder.gameObject.SetActive(false);
        }

        internal static void FlashStamina() { if (Showing) Flash(_instance._stamina); }
        internal static void FlashEitr() { if (Showing) Flash(_instance._eitr); }

        private static void Flash(Bar b)
        {
            if (HudPanel.EmptyFlash.Value) b.FlashUntil = Time.time + 0.6f;
        }

        // Upper and right edge of the panel on screen, for the chat window.
        internal static void TopRight(out float top, out float right)
        {
            var v = _instance;
            float t = DiamondSize / 2f;
            if (HudPanel.ShowFood.Value || HudPanel.ShowMeads.Value) t = SlotMiddle + SlotSize / 2f;
            if (!HudPanel.ShowFood.Value && HudPanel.HideGameBars.Value) t += 90f;   // the game's food icons sit there
            Vector3 p = v._panel.TransformPoint(new Vector3(BarLeft + BigBar.x, t, 0f));
            top = p.y;
            right = p.x;
        }

        // Where the game's own food icons go when ShowFood is off.
        internal static Vector3 FoodSpot()
        {
            return _instance._panel.TransformPoint(new Vector3(SlotX[0], SlotMiddle + SlotSize / 2f + 45f, 0f));
        }

        // ---------------------------------------------------------------- building

        private void Awake()
        {
            _instance = this;
            _panel = (RectTransform)transform;
            _panel.anchorMin = _panel.anchorMax = Vector2.zero;   // lower left corner of the screen
            _panel.pivot = new Vector2(0.5f, 0.5f);
            _panel.sizeDelta = Vector2.zero;
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        private static RectTransform Child(string name, Transform parent, Vector2 size, Vector2 pos)
        {
            var rt = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rt.SetParent(parent, false);
            rt.sizeDelta = size;
            rt.anchoredPosition = pos;
            return rt;
        }

        private static Image Picture(string name, Transform parent, Vector2 size, Vector2 pos, Sprite sprite)
        {
            var img = Child(name, parent, size, pos).gameObject.AddComponent<Image>();
            img.sprite = sprite;
            img.raycastTarget = false;   // never catch mouse clicks
            return img;
        }

        // A dark cover that shrinks like a clock hand while something recharges.
        private static Image Sweep(Transform parent, Vector2 size)
        {
            var img = Picture("Sweep", parent, size, Vector2.zero, HudPanel.Art("boss_none"));
            img.color = new Color(0f, 0f, 0f, 0.7f);
            img.type = Image.Type.Filled;
            img.fillMethod = Image.FillMethod.Radial360;
            img.fillOrigin = (int)Image.Origin360.Top;
            img.fillClockwise = false;
            img.fillAmount = 0f;
            return img;
        }

        // White numbers with a dark edge, on a soft dark shade that fades out all around. The shade is what
        // keeps them readable: the yellow bar is nearly as bright as the numbers.
        private class Number
        {
            private const float Edge = 0.2f;

            private readonly TextMeshProUGUI _text;
            private readonly Image _shade;
            private string _shown = "";
            private float _size = -1f;

            public RectTransform Rt { get; private set; }

            public Number(Transform parent, Vector2 pos)
            {
                Rt = Child("Number", parent, Vector2.zero, pos);
                _shade = Picture("Shade", Rt, Vector2.zero, Vector2.zero, ShadeSprite());
                _shade.enabled = false;

                _text = Child("Text", Rt, new Vector2(320f, 80f), Vector2.zero).gameObject.AddComponent<TextMeshProUGUI>();
                TMP_Text game = Hud.instance != null ? Hud.instance.m_healthText : null;   // the game's own font
                if (game != null && game.font != null) _text.font = game.font;
                _text.fontStyle = FontStyles.Bold;
                _text.alignment = TextAlignmentOptions.Center;
                _text.textWrappingMode = TextWrappingModes.NoWrap;
                _text.overflowMode = TextOverflowModes.Overflow;
                _text.raycastTarget = false;
                _text.text = "";
                // Half of the outline is drawn inside the letters, which leaves thin grey ones at this size.
                // Growing the letters by as much as the outline keeps them full and white.
                _text.outlineWidth = Edge;
                _text.outlineColor = new Color32(4, 7, 12, 255);
                Material mat = _text.fontMaterial;   // this text's own copy, not the game's
                if (mat.HasProperty(ShaderUtilities.ID_FaceDilate)) mat.SetFloat(ShaderUtilities.ID_FaceDilate, Edge);
                _text.extraPadding = true;           // room for the bigger letters
                _text.UpdateMeshPadding();
            }

            public void Set(string text)
            {
                if (text == _shown) return;
                _shown = text;
                _text.text = text;
                FitShade();
            }

            public void Style(float size)
            {
                Color ink = HudPanel.NumberColor.Value;
                if (_text.color != ink) _text.color = ink;
                float dark = HudPanel.NumberShade.Value;
                if (_shade.color.a != dark) _shade.color = new Color(0.01f, 0.02f, 0.04f, dark);
                if (_size == size) return;
                _size = size;
                _text.fontSize = size;
                FitShade();
            }

            private void FitShade()
            {
                bool any = _shown.Length > 0;
                if (_shade.enabled != any) _shade.enabled = any;
                if (!any) return;
                float width = _text.GetPreferredValues(_shown).x;
                // The outer quarters fade out, so the solid middle covers the text.
                _shade.rectTransform.sizeDelta = new Vector2((width + _size * 0.3f) * 1.5f, _size * 1.6f);
            }
        }

        private static Sprite _shadeSprite;

        // A patch that is solid in the middle and fades out over the outer quarter on every side.
        private static Sprite ShadeSprite()
        {
            if (_shadeSprite != null) return _shadeSprite;
            const int w = 64, h = 32;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float side = Mathf.SmoothStep(0f, 1f, Mathf.Min(x + 0.5f, w - x - 0.5f) / (w * 0.25f));
                    float end = Mathf.SmoothStep(0f, 1f, Mathf.Min(y + 0.5f, h - y - 0.5f) / (h * 0.25f));
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, side * end));
                }
            tex.Apply();
            _shadeSprite = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f));
            return _shadeSprite;
        }

        private Bar MakeBar(string name, Vector2 size, string empty, string fill, string frame, float end)
        {
            var b = new Bar { Length = size.x, Height = size.y, End = end / size.x };
            b.Rt = Child(name, _holder, size, Vector2.zero);
            b.Rt.pivot = new Vector2(0f, 1f);   // placed by its upper left corner
            Picture("Empty", b.Rt, size, Vector2.zero, HudPanel.Art(empty));
            b.Fill = Picture("Fill", b.Rt, size, Vector2.zero, HudPanel.Art(fill));
            b.Fill.type = Image.Type.Filled;
            b.Fill.fillMethod = Image.FillMethod.Horizontal;
            b.Fill.fillOrigin = (int)Image.OriginHorizontal.Left;
            b.Frame = Picture("Frame", b.Rt, size, Vector2.zero, HudPanel.Art(frame));
            b.Text = new Number(b.Rt, Vector2.zero);
            return b;
        }

        private void Build()
        {
            if (!HudPanel.ArtReady())
            {
                _failed = true;
                Plugin.Log.LogError("HudPanel: pictures are missing, so the game's own HUD stays.");
                return;
            }
            _holder = Child("Holder", _panel, Vector2.zero, Vector2.zero);

            // Drawing order: lowest bar first, so each frame overlaps the one under it, and the diamond on top.
            _adrenaline = MakeBar("Adrenaline", SmallBar, "blue_empty", "fill_blue", "blue_frame", SmallFillEnd);
            _eitr = MakeBar("Eitr", BigBar, "bar_empty", "fill_purple", "bar_frame", BigFillEnd);
            _stamina = MakeBar("Stamina", BigBar, "bar_empty", "fill_yellow", "bar_frame", BigFillEnd);
            _health = MakeBar("Health", BigBar, "bar_empty", "fill_red", "bar_frame", BigFillEnd);
            _rows = new[] { _health, _stamina, _eitr, _adrenaline };

            for (int i = 0; i < _slots.Length; i++) _slots[i] = MakeSlot(i);

            var big = new Vector2(DiamondSize, DiamondSize);
            _diamond = Child("Diamond", _holder, big, Vector2.zero);
            _boss = Picture("Boss", _diamond, new Vector2(NoBossSize, NoBossSize), Vector2.zero, HudPanel.Art("boss_none"));
            _bossRect = _boss.rectTransform;
            _powerIcon = Picture("PowerIcon", _diamond, new Vector2(130f, 130f), Vector2.zero, null);
            _powerIcon.preserveAspect = true;
            _powerIcon.enabled = false;
            _bossSweep = Sweep(_diamond, new Vector2(NoBossSize, NoBossSize));
            Picture("Frame", _diamond, big, Vector2.zero, HudPanel.Art("diamond_frame"));
            _powerTime = new Number(_diamond, Vector2.zero);
            _built = true;
        }

        private Slot MakeSlot(int i)
        {
            var size = new Vector2(SlotSize, SlotSize);
            var inner = size * (NoBossSize / DiamondSize);
            var s = new Slot();
            s.Rt = Child(i < 3 ? "Food" + i : "Mead" + (i - 3), _holder, size, new Vector2(SlotX[i], SlotMiddle));
            Picture("Back", s.Rt, inner, Vector2.zero, HudPanel.Art("boss_none"));
            s.Icon = Picture("Icon", s.Rt, size * 0.5f, new Vector2(0f, 8f), null);
            s.Icon.preserveAspect = true;
            s.Icon.enabled = false;
            s.Sweep = Sweep(s.Rt, inner);
            Picture("Frame", s.Rt, size, Vector2.zero, HudPanel.Art("diamond_frame"));
            // The timer or count sits over the lower point, clear of most of the icon.
            s.Text = new Number(s.Rt, new Vector2(0f, -22.5f));
            return s;
        }

        // ---------------------------------------------------------------- every frame

        private void Tick()
        {
            var p = Player.m_localPlayer;
            bool on = HudPanel.Enabled.Value && p != null && !p.IsDead();
            if (on && !_built) Build();
            if (_failed) return;
            _on = on;
            if (_holder != null && _holder.gameObject.activeSelf != on) _holder.gameObject.SetActive(on);
            if (!on) return;

            Layout(p);
            SetBar(_health, p.GetHealth(), p.GetMaxHealth(), true);
            SetBar(_stamina, p.GetStamina(), p.GetMaxStamina(), true);
            if (_eitr.Rt.gameObject.activeSelf) SetBar(_eitr, p.GetEitr(), p.GetMaxEitr(), true);
            if (_adrenaline.Rt.gameObject.activeSelf) SetBar(_adrenaline, p.GetAdrenaline(), p.GetMaxAdrenaline(), false);
            UpdatePower(p);
            if (HudPanel.ShowFood.Value) UpdateFood(p);
            if (HudPanel.ShowMeads.Value) UpdateMeads(p);
        }

        private static void SetActive(RectTransform rt, bool on)
        {
            if (rt.gameObject.activeSelf != on) rt.gameObject.SetActive(on);
        }

        private void Layout(Player p)
        {
            float scale = ArtScale * HudPanel.Scale.Value;
            if (_panel.localScale.x != scale) _panel.localScale = new Vector3(scale, scale, 1f);
            if (_panel.anchoredPosition != HudPanel.Position.Value) _panel.anchoredPosition = HudPanel.Position.Value;

            // Shown by how much you can have, not how much you have: a drained bar stays, as an empty bar.
            SetActive(_eitr.Rt, p.GetMaxEitr() > 0f);
            SetActive(_adrenaline.Rt, p.GetMaxAdrenaline() > 0f);

            int row = 0;
            foreach (Bar b in _rows)
            {
                if (!b.Rt.gameObject.activeSelf) { b.Shown = -1f; continue; }
                float top = RowTop - RowStep * row++;
                var pos = new Vector2(BarLeft, top);
                if (b.Rt.anchoredPosition != pos) b.Rt.anchoredPosition = pos;
                // The diamond's edge slants, so each row comes out from under it at a different place.
                float middle = Mathf.Abs(top - b.Height / 2f);
                b.Start = Mathf.Clamp01((PaintedHalf - middle - BarLeft) / b.Length);
                // The number sits in the middle of the part you can see.
                var mid = new Vector2(((b.Start + b.End) / 2f - 0.5f) * b.Length, 0f);
                if (b.Text.Rt.anchoredPosition != mid) b.Text.Rt.anchoredPosition = mid;
                b.Text.Style(HudPanel.BarNumberSize.Value * (b == _adrenaline ? 0.85f : 1f));
            }

            for (int i = 0; i < _slots.Length; i++)
            {
                SetActive(_slots[i].Rt, i < 3 ? HudPanel.ShowFood.Value : HudPanel.ShowMeads.Value);
                _slots[i].Text.Style(HudPanel.SlotNumberSize.Value);
            }
            _powerTime.Style(60f);
        }

        private static void SetBar(Bar b, float now, float max, bool roundUp)
        {
            float share = max > 0f ? Mathf.Clamp01(now / max) : 0f;
            b.Shown = b.Shown < 0f ? share : Mathf.Lerp(b.Shown, share, 1f - Mathf.Exp(-12f * Time.deltaTime));
            if (Mathf.Abs(b.Shown - share) < 0.001f) b.Shown = share;
            // Empty means no colour at all; otherwise start where the bar leaves the diamond.
            float fill = b.Shown <= 0f ? 0f : Mathf.Lerp(b.Start, b.End, b.Shown);
            if (b.Fill.fillAmount != fill) b.Fill.fillAmount = fill;

            var tint = Color.white;
            if (Time.time < b.FlashUntil) tint = Color.Lerp(Color.white, new Color(1f, 0.25f, 0.25f), Mathf.PingPong(Time.time * 6f, 1f));
            if (b.Frame.color != tint) b.Frame.color = tint;

            // Rounded the way the game rounds its own numbers. New text only when a number changes.
            int n = roundUp ? Mathf.CeilToInt(now) : Mathf.FloorToInt(now), m = Mathf.CeilToInt(max);
            if (!HudPanel.ShowNumbers.Value) n = m = -1;
            if (n == b.Now && m == b.Max) return;
            b.Now = n;
            b.Max = m;
            b.Text.Set(m < 0 ? "" : n + " / " + m);
        }

        // ---------------------------------------------------------------- boss power

        private void UpdatePower(Player p)
        {
            StatusEffect power;
            float left;
            p.GetGuardianPowerHUD(out power, out left);
            if (!_powerKnown || power != _power)
            {
                _powerKnown = true;
                _power = power;
                Sprite pic = power != null ? HudPanel.BossPicture(power) : null;
                _boss.sprite = pic != null ? pic : HudPanel.Art("boss_none");
                float size = pic != null ? BossSize : NoBossSize;
                _bossRect.sizeDelta = new Vector2(size, size);
                // A power without a portrait (another mod's) shows its own icon on the stone.
                bool icon = pic == null && power != null && power.m_icon != null;
                _powerIcon.enabled = icon;
                if (icon) _powerIcon.sprite = power.m_icon;
            }
            bool waiting = power != null && left > 0f;
            float share = waiting ? (power.m_cooldown > 0f ? Mathf.Clamp01(left / power.m_cooldown) : 1f) : 0f;
            if (_bossSweep.fillAmount != share) _bossSweep.fillAmount = share;
            _powerTime.Set(waiting ? Clock(left) : "");
        }

        private static string Clock(float seconds)
        {
            int s = Mathf.CeilToInt(seconds);
            return s >= 60 ? s / 60 + ":" + (s % 60).ToString("00") : s + "s";
        }

        // ---------------------------------------------------------------- food and mead

        private static void SetSlot(Slot s, Sprite icon, float iconAlpha, string text, float sweep)
        {
            bool has = icon != null;
            if (s.Icon.enabled != has) s.Icon.enabled = has;
            if (has)
            {
                if (s.Icon.sprite != icon) s.Icon.sprite = icon;
                if (s.Icon.color.a != iconAlpha) s.Icon.color = new Color(1f, 1f, 1f, iconAlpha);
            }
            s.Text.Set(text);
            if (s.Sweep.fillAmount != sweep) s.Sweep.fillAmount = sweep;
        }

        private readonly Player.Food[] _eaten = new Player.Food[3];

        // Each food keeps its diamond until it runs out, even when the game reorders its own list.
        private void UpdateFood(Player p)
        {
            List<Player.Food> foods = p.GetFoods();
            for (int i = 0; i < 3; i++)
                if (_eaten[i] != null && !foods.Contains(_eaten[i])) _eaten[i] = null;
            foreach (Player.Food f in foods)
            {
                if (System.Array.IndexOf(_eaten, f) >= 0) continue;
                int free = System.Array.IndexOf(_eaten, null);
                if (free >= 0) _eaten[free] = f;
            }

            for (int i = 0; i < 3; i++)
            {
                Player.Food f = _eaten[i];
                if (f == null || f.m_item == null) { SetSlot(_slots[i], null, 1f, "", 0f); continue; }
                // Same time as the game shows, including the world's food speed setting.
                float left = f.m_time / Mathf.Max(Game.m_foodRate, 0.001f);
                string text = left >= 60f ? Mathf.CeilToInt(left / 60f) + "m" : Mathf.FloorToInt(Mathf.Max(0f, left)) + "s";
                // Pulses once you can eat it again, like the game's icon.
                float alpha = f.CanEatAgain() ? 0.7f + Mathf.Sin(Time.time * 5f) * 0.3f : 1f;
                SetSlot(_slots[i], f.m_item.GetIcon(), alpha, text, 0f);
            }
        }

        private readonly List<ItemDrop.ItemData> _meads = new List<ItemDrop.ItemData>();
        private readonly List<ItemDrop.ItemData> _bag = new List<ItemDrop.ItemData>();
        private readonly int[] _meadCount = new int[3];
        private float _nextMeadScan;

        // A drink that isn't food: it gives an effect and fills no stomach slot.
        private static bool IsMead(ItemDrop.ItemData item)
        {
            var s = item.m_shared;
            return s.m_itemType == ItemDrop.ItemData.ItemType.Consumable && s.m_consumeStatusEffect != null &&
                   s.m_food <= 0f && s.m_foodStamina <= 0f && s.m_foodEitr <= 0f;
        }

        private void ScanMeads(Player p)
        {
            Inventory inv = p.GetInventory();
            _meads.Clear();
            _bag.Clear();
            foreach (ItemDrop.ItemData item in inv.GetAllItems())
                if (IsMead(item)) _bag.Add(item);
            // Hotbar first, then left to right and down the bag.
            _bag.Sort((a, b) => a.m_gridPos.y != b.m_gridPos.y ? a.m_gridPos.y.CompareTo(b.m_gridPos.y) : a.m_gridPos.x.CompareTo(b.m_gridPos.x));
            foreach (ItemDrop.ItemData item in _bag)
            {
                bool have = false;
                foreach (ItemDrop.ItemData m in _meads)
                    if (m.m_shared.m_name == item.m_shared.m_name) have = true;
                if (have) continue;
                _meadCount[_meads.Count] = inv.CountItems(item.m_shared.m_name);
                _meads.Add(item);
                if (_meads.Count == 3) break;
            }
        }

        private void UpdateMeads(Player p)
        {
            // Looking through the bag four times a second is plenty.
            if (Time.time >= _nextMeadScan) { _nextMeadScan = Time.time + 0.25f; ScanMeads(p); }
            for (int i = 0; i < 3; i++)
            {
                Slot slot = _slots[3 + i];
                if (i >= _meads.Count) { SetSlot(slot, null, 1f, "", 0f); continue; }
                StatusEffect wait = Blocking(p, _meads[i].m_shared.m_consumeStatusEffect);
                float left = wait != null ? wait.GetRemaningTime() : 0f;
                SetSlot(slot, _meads[i].GetIcon(), 1f, wait != null ? Clock(left) : _meadCount[i].ToString(),
                    wait != null ? Mathf.Clamp01(left / wait.m_ttl) : 0f);
            }
        }

        // The running effect that stops you drinking this now: the same one, or one of the same kind.
        private static StatusEffect Blocking(Player p, StatusEffect drink)
        {
            foreach (StatusEffect active in p.GetSEMan().GetStatusEffects())
            {
                if (active.m_ttl <= 0f) continue;
                bool same = string.IsNullOrEmpty(drink.m_category)
                    ? active.NameHash() == drink.NameHash()
                    : active.m_category == drink.m_category;
                if (same) return active;
            }
            return null;
        }
    }
}
