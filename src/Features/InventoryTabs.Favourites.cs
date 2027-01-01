using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using ItemData = ItemDrop.ItemData;

namespace TheGodsForgotten
{
    // Part of InventoryTabs: favourites. Hold Alt and click an item to mark it, and again to unmark it.
    //
    // A favourite is a kind of item, not one pile: mark wood and all your wood is safe, also the wood you pick up
    // tomorrow. The list is saved with the character, in the text store the game keeps for mods (Player.m_customData).
    internal static partial class InventoryTabs
    {
        private const string FavouritesKey = "TheGodsForgotten.Favourites";
        private const string BadgeName = "TheGodsForgotten_Favourite";

        internal static ConfigEntry<bool> Favourites;
        internal static ConfigEntry<KeyCode> FavouriteKey;
        internal static ConfigEntry<bool> ProtectFromPlaceStacks;
        internal static ConfigEntry<float> BadgeSize;
        internal static ConfigEntry<Vector2> BadgeOffset;

        private static void BindFavourites(ConfigFile config)
        {
            Favourites = config.Bind(Section, "Favourites", true,
                "Hold FavouriteKey and click an item to mark every item of that kind as a favourite. Store and Trash leave them alone.");
            FavouriteKey = config.Bind(Section, "FavouriteKey", KeyCode.LeftAlt,
                "Hold this key while you click an item to mark or unmark it. LeftAlt also means the right Alt key.");
            ProtectFromPlaceStacks = config.Bind(Section, "ProtectFromPlaceStacks", true,
                "The game's own Place stacks (the button on a chest, and holding Use on it) also leaves favourites with you.");
            BadgeSize = config.Bind(Section, "BadgeSize", 20f, new ConfigDescription(
                "Size of the star on favourite items. 0 = no star.", new AcceptableValueRange<float>(0f, 40f)));
            BadgeOffset = config.Bind(Section, "BadgeOffset", Vector2.zero, "Move the star on the slot (x right, y down).");
        }

        // ---------------------------------------------------------------- the list

        private static readonly HashSet<string> kinds = new HashSet<string>();
        private static string kindsText = "";

        // Reads the list again only when the saved text is a different one (another character, or a change).
        private static HashSet<string> Kinds()
        {
            string text = null;
            if (Player.m_localPlayer != null) Player.m_localPlayer.m_customData.TryGetValue(FavouritesKey, out text);
            text = text ?? "";
            if (text == kindsText) return kinds;
            kindsText = text;
            kinds.Clear();
            foreach (string kind in text.Split(',')) if (kind != "") kinds.Add(kind);
            return kinds;
        }

        private static string KindOf(ItemData item)
        {
            return item.m_dropPrefab != null ? item.m_dropPrefab.name : item.m_shared.m_name;
        }

        internal static bool IsFavourite(ItemData item)
        {
            return item != null && Favourites.Value && Kinds().Count > 0 && kinds.Contains(KindOf(item));
        }

        private static void ToggleFavourite(ItemData item)
        {
            var list = new List<string>(Kinds());
            string kind = KindOf(item);
            bool now = !list.Remove(kind);
            if (now) list.Add(kind);
            if (list.Count > 0) Player.m_localPlayer.m_customData[FavouritesKey] = string.Join(",", list.ToArray());
            else Player.m_localPlayer.m_customData.Remove(FavouritesKey);
            Say((now ? "Favourite: " : "No longer a favourite: ") + NameOf(item, 1));
        }

        private static bool FavouriteKeyHeld()
        {
            KeyCode key = FavouriteKey.Value;
            if (key == KeyCode.None) return false;
            return ZInput.GetKey(key) || (key == KeyCode.LeftAlt && ZInput.GetKey(KeyCode.RightAlt));
        }

        // ---------------------------------------------------------------- the star on the slot

        private static readonly AccessTools.FieldRef<InventoryGrid, List<InventoryElement>> boxesRef =
            AccessTools.FieldRefAccess<InventoryGrid, List<InventoryElement>>("m_elements");

        private class Badge : MonoBehaviour
        {
            internal Image Star;
            internal bool Wanted;
        }

        private static readonly List<Badge> badges = new List<Badge>();   // of the grid being looked at
        private static bool anyBadge;
        private static Sprite badgeSprite;

        private static void ShowBadges(InventoryGrid grid)
        {
            Inventory inv = grid.GetInventory();
            List<InventoryElement> boxes = boxesRef(grid);
            if (inv == null || boxes == null) return;
            bool on = Favourites.Value && BadgeSize.Value > 0f && Kinds().Count > 0;
            if (!on && !anyBadge) return;   // nothing was ever marked

            badges.Clear();
            foreach (InventoryElement box in boxes)
            {
                Badge badge;
                if (!box.TryGetComponent(out badge)) continue;
                badge.Wanted = false;
                badges.Add(badge);
            }
            if (on)
                foreach (ItemData item in inv.GetAllItems())
                {
                    int i = item.m_gridPos.y * inv.GetWidth() + item.m_gridPos.x;
                    if (i < 0 || i >= boxes.Count || !IsFavourite(item)) continue;
                    Badge badge;
                    if (!boxes[i].TryGetComponent(out badge)) badges.Add(badge = MakeBadge(boxes[i]));
                    badge.Wanted = true;
                }
            foreach (Badge badge in badges)
            {
                if (badge.Star.enabled != badge.Wanted) badge.Star.enabled = badge.Wanted;
                if (!badge.Wanted) continue;
                RectTransform rt = badge.Star.rectTransform;
                rt.sizeDelta = new Vector2(BadgeSize.Value, BadgeSize.Value);
                rt.anchoredPosition = new Vector2(2f + BadgeOffset.Value.x, -20f - BadgeOffset.Value.y);
            }
        }

        // On the left, under the slot's number. The other corners have the level stars, the food mark, the amount and
        // the durability bar.
        private static Badge MakeBadge(InventoryElement box)
        {
            anyBadge = true;
            if (badgeSprite == null)
            {
                badgeSprite = Util.LoadSprite("Favourite.png");
                // This start of the name keeps MenuColors from recolouring it.
                if (badgeSprite != null) badgeSprite.name = badgeSprite.texture.name = BadgeName;
            }
            var go = new GameObject(BadgeName, typeof(RectTransform), typeof(Image));
            go.layer = box.gameObject.layer;
            go.transform.SetParent(box.transform, false);
            Badge badge = box.gameObject.AddComponent<Badge>();
            badge.Star = go.GetComponent<Image>();
            badge.Star.sprite = badgeSprite;
            badge.Star.raycastTarget = false;   // never in the way of a click
            RectTransform rt = badge.Star.rectTransform;
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
            return badge;
        }

        // ---------------------------------------------------------------- hooks

        [HarmonyPatch]
        private static class FavouritePatches
        {
            private static bool failed;

            // The game calls this for a click on any slot. With the key held we mark the item and skip the game's own
            // answer, which would pick it up. Shift and Ctrl clicks stay what they are.
            [HarmonyPatch(typeof(InventoryGui), "OnSelectedItem")]
            [HarmonyPrefix]
            private static bool MarkInstead(InventoryGui __instance, ItemData item, InventoryGrid.Modifier mod)
            {
                if (!Favourites.Value || item == null || mod != InventoryGrid.Modifier.Select) return true;
                if (Player.m_localPlayer == null || dragRef(__instance) != null || !FavouriteKeyHeld()) return true;
                ToggleFavourite(item);
                return false;
            }

            [HarmonyPatch(typeof(InventoryGrid), "UpdateGui")]
            [HarmonyPostfix]
            private static void AfterGrid(InventoryGrid __instance)
            {
                if (failed) return;
                try { ShowBadges(__instance); }
                catch (Exception ex)
                {
                    failed = true;   // this runs every frame, so report it once and stop
                    Plugin.Log.LogError("InventoryTabs: the favourite stars failed\n" + ex);
                }
            }

            // "Place stacks" puts everything a chest already holds into it. We take the favourites out of your bag's
            // list while the game does that, and put them back right after.
            [HarmonyPatch(typeof(Inventory), "StackAll")]
            [HarmonyPrefix]
            private static void HideFavourites(Inventory fromInventory, out List<ItemData> __state)
            {
                __state = null;
                if (!ProtectFromPlaceStacks.Value || Player.m_localPlayer == null) return;
                if (!ReferenceEquals(fromInventory, Player.m_localPlayer.GetInventory())) return;
                List<ItemData> items = fromInventory.GetAllItems();
                List<ItemData> hidden = items.FindAll(IsFavourite);
                if (hidden.Count == 0) return;
                __state = hidden;
                items.RemoveAll(hidden.Contains);
            }

            [HarmonyPatch(typeof(Inventory), "StackAll")]
            [HarmonyFinalizer]
            private static void ShowFavourites(Inventory fromInventory, List<ItemData> __state)
            {
                if (__state == null) return;
                fromInventory.GetAllItems().AddRange(__state);
                changed.Invoke(fromInventory, new object[] { false, false });   // the weight counts them again
            }

            private static readonly System.Reflection.MethodInfo changed = AccessTools.Method(typeof(Inventory), "Changed");
        }
    }
}
