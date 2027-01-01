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
    // Feature: under each bow and crossbow on the hotbar (slots 1-8 on the main screen), the arrow or bolt it will
    // shoot next, lying flat against the slot, and how many of them you carry. We call the two together the tag.
    //
    // Which ammo: we ask the game itself. Attack.FindAmmo is the function the game uses when you shoot: the ammo
    // you have equipped if it fits the weapon, otherwise the first fitting one in your inventory. So the tag can't
    // disagree with the shot, and a bow and a crossbow side by side each show their own.
    //
    // When: the game refreshes the hotbar every frame in HotkeyBar.UpdateIcons, and we run right after it. The tag
    // is a child of its slot, so it moves, hides and disappears together with it.
    //
    // AmmoTag.Icon.cs turns and sizes the icon.
    [Feature(890)]
    internal static partial class AmmoTag
    {
        private const string Section = "AmmoTag";
        // A hotbar slot is 64 wide. These are in the same units.
        private const float Height = 26f, ArrowLength = 54f, ArrowThickness = 12f, ArrowMiddle = -4f, NumberTop = 9f, NumberHeight = 17f;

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
                "Under each bow and crossbow on the hotbar, show the arrow or bolt it will shoot and how many you carry. " +
                "Every setting here applies right away.");
            ShowWhenEmpty = config.Bind(Section, "ShowWhenEmpty", true,
                "Keep the tag, with a 0, when you carry nothing the weapon can shoot. Off hides it then.");
            Scale = config.Bind(Section, "Scale", 1f, new ConfigDescription(
                "Size of the arrow and the number. At 1 the arrow is nearly as wide as a hotbar slot. Above about 1.25, those of two bows side by side overlap.", new AcceptableValueRange<float>(0.5f, 2f)));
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
            if (h.Icon.sprite != icon)
            {
                h.Icon.sprite = icon;
                if (icon != null) LayFlat(h.Icon.rectTransform, icon, ArrowLength, ArrowThickness, ArrowMiddle);
            }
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
            var rt = (RectTransform)new GameObject("TheGodsForgotten_AmmoTag", typeof(RectTransform)).transform;
            rt.gameObject.layer = slot.layer;
            rt.SetParent(slot.transform, false);
            // Hangs from the slot's lower edge and is as wide as the slot.
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.sizeDelta = new Vector2(0f, Height);

            // The arrow, with a thin dark shadow so it shows against bright sky too.
            Image icon = MakeImage("Icon", rt, null);
            var shadow = icon.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.6f);
            shadow.effectDistance = new Vector2(1f, -1f);

            var go = new GameObject("Number", typeof(RectTransform));
            go.layer = slot.layer;
            go.transform.SetParent(rt, false);
            var number = go.AddComponent<TextMeshProUGUI>();
            Transform key = slot.transform.Find("binding");   // the slot's own number (1-8), for its lettering and dark outline
            TMP_Text game = key != null ? key.GetComponent<TMP_Text>() : null;
            if (game != null && game.font != null)
            {
                number.font = game.font;
                number.fontSharedMaterial = game.fontSharedMaterial;
            }
            number.alignment = TextAlignmentOptions.Center;
            number.textWrappingMode = TextWrappingModes.NoWrap;
            number.overflowMode = TextOverflowModes.Overflow;
            number.fontSize = 15f;
            number.raycastTarget = false;
            RectTransform nr = number.rectTransform;
            nr.anchorMin = new Vector2(0f, 1f);
            nr.anchorMax = new Vector2(1f, 1f);
            nr.pivot = new Vector2(0.5f, 1f);
            nr.anchoredPosition = new Vector2(0f, -NumberTop);
            nr.sizeDelta = new Vector2(0f, NumberHeight);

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
