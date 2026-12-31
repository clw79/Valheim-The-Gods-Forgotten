using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // Feature: a small tag under each bow and crossbow on the hotbar (slots 1-8 on the main screen) with the
    // arrow or bolt it will shoot next and how many of them you carry.
    //
    // Which ammo: we ask the game itself. Attack.FindAmmo is the function the game uses when you shoot: the ammo
    // you have equipped if it fits the weapon, otherwise the first fitting one in your inventory. So the tag can't
    // disagree with the shot, and a bow and a crossbow side by side each show their own.
    //
    // When: the game refreshes the hotbar every frame in HotkeyBar.UpdateIcons, and we run right after it. The tag
    // is a child of its slot, so it moves, hides and disappears together with it.
    [Feature(890)]
    internal static class AmmoTag
    {
        private const string Section = "AmmoTag";
        private const float Height = 50f;   // the width comes from the slot

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<bool> ShowWhenEmpty;
        internal static ConfigEntry<float> Scale;
        internal static ConfigEntry<float> Gap;
        internal static ConfigEntry<Color> NumberColor;
        internal static ConfigEntry<Color> EmptyColor;

        private delegate ItemDrop.ItemData FindAmmoFunction(Humanoid character, ItemDrop.ItemData weapon);
        private static FindAmmoFunction _findAmmo;

        // The hotbar's slot list is of a type private to the game, so its parts are looked up by name once.
        private static readonly FieldInfo Slots = AccessTools.Field(typeof(HotkeyBar), "m_elements");
        private static readonly FieldInfo SlotObject =
            AccessTools.Field(AccessTools.Inner(typeof(HotkeyBar), "ElementData"), "m_go");

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Show a small tag under each bow and crossbow on the hotbar with the arrow or bolt it will shoot and how many you carry. " +
                "Every setting here applies right away.");
            ShowWhenEmpty = config.Bind(Section, "ShowWhenEmpty", true,
                "Keep the tag, with a 0, when you carry nothing the weapon can shoot. Off hides it then.");
            Scale = config.Bind(Section, "Scale", 1f, new ConfigDescription(
                "Size of the tag. 1 is as wide as a hotbar slot. Above about 1.1, the tags of two bows side by side overlap.", new AcceptableValueRange<float>(0.5f, 2f)));
            Gap = config.Bind(Section, "Gap", 3f, new ConfigDescription(
                "Space between the hotbar slot and the tag. Higher moves the tag down.", new AcceptableValueRange<float>(-40f, 100f)));
            NumberColor = config.Bind(Section, "NumberColor", new Color(0.95f, 0.97f, 1f, 1f), "Colour of the number.");
            EmptyColor = config.Bind(Section, "EmptyColor", new Color(1f, 0.35f, 0.3f, 1f), "Colour of the 0 when you have run out.");

            _findAmmo = AccessTools.MethodDelegate<FindAmmoFunction>(AccessTools.Method(typeof(Attack), "FindAmmo"));
            Plugin.Harmony.PatchAll(typeof(Patches));
        }

        // A bow or crossbow is whatever trains the Bows or Crossbows skill and shoots ammo, so other mods' bows count too.
        // Arrows and bolts carry the same labels, so they are left out. Fishing rods use bait as ammo but train Fishing.
        internal static bool IsLauncher(ItemDrop.ItemData item)
        {
            if (item == null) return false;
            ItemDrop.ItemData.SharedData s = item.m_shared;
            return (s.m_skillType == Skills.SkillType.Bows || s.m_skillType == Skills.SkillType.Crossbows) &&
                s.m_itemType != ItemDrop.ItemData.ItemType.Ammo && s.m_itemType != ItemDrop.ItemData.ItemType.AmmoNonEquipable &&
                !string.IsNullOrEmpty(s.m_ammoType);
        }

        // What the tag of this weapon should say. ammo is null when you carry nothing that fits.
        // The number is every stack of that ammo together, wherever it is in your inventory.
        internal static int Count(Player player, ItemDrop.ItemData weapon, out ItemDrop.ItemData ammo)
        {
            ammo = _findAmmo(player, weapon);
            return ammo != null ? player.GetInventory().CountItems(ammo.m_shared.m_name, -1, false) : 0;
        }

        // ---------------------------------------------------------------- one tag

        // Sits on a hotbar slot and holds its tag. Added the first time the slot has a bow or crossbow.
        private class Holder : MonoBehaviour
        {
            internal RectTransform Tag;
            internal Image Icon;
            internal TextMeshProUGUI Number;
            internal int Shown = -1;
        }

        // The last ammo seen for each kind ("$ammo_arrows" and so on), so an empty tag still shows what ran out.
        private static readonly Dictionary<string, Sprite> LastIcon = new Dictionary<string, Sprite>();

        // Sets one slot's tag for the weapon in it (null = no bow or crossbow there).
        private static void Show(GameObject slot, Player player, ItemDrop.ItemData weapon)
        {
            Holder h;
            bool known = slot.TryGetComponent(out h);
            ItemDrop.ItemData ammo = null;
            int count = weapon != null ? Count(player, weapon, out ammo) : 0;
            if (weapon == null || (ammo == null && !ShowWhenEmpty.Value))
            {
                if (known && h.Tag.gameObject.activeSelf) h.Tag.gameObject.SetActive(false);
                return;
            }
            if (!known) h = Make(slot);
            if (!h.Tag.gameObject.activeSelf) h.Tag.gameObject.SetActive(true);

            var place = new Vector2(0f, -Gap.Value);
            if (h.Tag.anchoredPosition != place) h.Tag.anchoredPosition = place;
            if (h.Tag.localScale.x != Scale.Value) h.Tag.localScale = new Vector3(Scale.Value, Scale.Value, 1f);

            Sprite icon;
            string kind = weapon.m_shared.m_ammoType;
            if (ammo != null) LastIcon[kind] = icon = ammo.GetIcon();
            else LastIcon.TryGetValue(kind, out icon);
            if (h.Icon.sprite != icon) h.Icon.sprite = icon;
            if (h.Icon.enabled != (icon != null)) h.Icon.enabled = icon != null;
            Color tint = ammo != null ? Color.white : new Color(1f, 1f, 1f, 0.35f);
            if (h.Icon.color != tint) h.Icon.color = tint;

            if (h.Shown != count)
            {
                h.Shown = count;
                h.Number.text = count.ToString();
            }
            Color color = count > 0 ? NumberColor.Value : EmptyColor.Value;
            if (h.Number.color != color) h.Number.color = color;
        }

        private static Holder Make(GameObject slot)
        {
            Image plate = MakeImage("TheGodsForgotten_AmmoTag", slot.transform, PlateSprite());
            if (plate.sprite == null) plate.color = new Color(0.12f, 0.16f, 0.18f, 0.9f);   // picture missing: a plain dark box
            RectTransform rt = plate.rectTransform;
            // Hangs from the slot's lower edge and stretches with it, 1 in from each side: exactly as wide as the
            // coloured tier edge that SlotMarks draws around the slot.
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.sizeDelta = new Vector2(-2f, Height);

            // Icon on top, number under it.
            Image icon = MakeImage("Icon", rt, null);
            icon.preserveAspect = true;
            Place(icon.rectTransform, 4f, 28f);

            var go = new GameObject("Number", typeof(RectTransform));
            go.layer = slot.layer;
            go.transform.SetParent(rt, false);
            var number = go.AddComponent<TextMeshProUGUI>();
            Transform amount = slot.transform.Find("amount");   // the game's own stack number, for its lettering
            TMP_Text game = amount != null ? amount.GetComponent<TMP_Text>() : null;
            if (game != null && game.font != null) number.font = game.font;
            number.fontStyle = FontStyles.Bold;
            number.alignment = TextAlignmentOptions.Center;
            number.textWrappingMode = TextWrappingModes.NoWrap;
            number.enableAutoSizing = true;   // four digits still fit
            number.fontSizeMin = 8f;
            number.fontSizeMax = 15f;
            number.raycastTarget = false;
            Place(number.rectTransform, 30f, 16f);

            Holder h = slot.AddComponent<Holder>();
            h.Tag = rt;
            h.Icon = icon;
            h.Number = number;
            return h;
        }

        private static Image MakeImage(string name, Transform parent, Sprite sprite)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            Image img = go.GetComponent<Image>();
            img.sprite = sprite;
            img.raycastTarget = false;   // never in the way of clicking
            return img;
        }

        // Puts a piece of the tag this far below the tag's upper edge, as wide as the space inside the steel rim.
        private static void Place(RectTransform rt, float top, float height)
        {
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, -top);
            rt.sizeDelta = new Vector2(-10f, height);
        }

        private static Sprite _plate;

        // src/Assets/Ammo_tag.png, with smaller copies (mipmaps) because it is drawn at about a quarter of its size.
        private static Sprite PlateSprite()
        {
            if (_plate != null) return _plate;
            byte[] data = Util.ReadAsset("Ammo_tag.png");
            if (data == null) return null;
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true);
            if (!ImageConversion.LoadImage(tex, data)) return null;
            tex.name = "TheGodsForgotten_AmmoTag";   // MenuColors leaves textures with this start alone
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Trilinear;
            return _plate = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));
        }

        // ---------------------------------------------------------------- hook

        private static readonly List<ItemDrop.ItemData> Weapons = new List<ItemDrop.ItemData>();
        private static bool _failed;

        [HarmonyPatch]
        private static class Patches
        {
            [HarmonyPatch(typeof(HotkeyBar), "UpdateIcons")]
            [HarmonyPostfix]
            private static void Bar(HotkeyBar __instance, Player player, List<ItemDrop.ItemData> ___m_items)
            {
                if (_failed || !player || player.IsDead()) return;
                try
                {
                    var slots = (IList)Slots.GetValue(__instance);
                    Weapons.Clear();
                    for (int i = 0; i < slots.Count; i++) Weapons.Add(null);
                    // Switched off while playing: every slot counts as having no bow, which hides the tags.
                    if (Enabled.Value)
                        foreach (ItemDrop.ItemData item in ___m_items)
                            if (IsLauncher(item) && item.m_gridPos.x < slots.Count) Weapons[item.m_gridPos.x] = item;
                    for (int i = 0; i < slots.Count; i++)
                        Show((GameObject)SlotObject.GetValue(slots[i]), player, Weapons[i]);
                }
                catch (Exception ex)
                {
                    // This runs every frame, so stop after a first error instead of filling the log.
                    _failed = true;
                    Plugin.Log.LogError("AmmoTag stopped: " + ex);
                }
            }
        }
    }
}
