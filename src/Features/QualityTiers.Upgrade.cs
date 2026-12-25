using System;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace TheGodsForgotten
{
    // Quality tiers, part 4: showing the tier on the Upgrade tab of a crafting station, so you can tell four clubs
    // apart before spending materials on one of them.
    //
    //  - The list on the left: InventoryGui.AddRecipeToList builds one row per item you could upgrade. We add the
    //    tier in its colour on a small second line under the item's name.
    //  - The details on the right: InventoryGui.UpdateRecipe writes the name and the stats every frame. The game
    //    takes the stats from the plain, fresh-from-the-recipe item, so they leave out the tier. We put the tier in
    //    front of the name, as in the bag's tooltip, and write the stats again for an item with that tier. What you
    //    read is what you get, because an upgrade keeps the tier.
    internal static partial class QualityTiers
    {
        internal static ConfigEntry<bool> ShowWhenUpgrading;

        private static void InitUpgrade(ConfigFile config)
        {
            ShowWhenUpgrading = config.Bind(Section, "ShowWhenUpgrading", true,
                "Show the tier on a crafting station's Upgrade tab: in the list, in front of the selected item's name, and in its stats.");
            // The rows are only built when the list is, so switching this with the window open builds the list again.
            ShowWhenUpgrading.SettingChanged += (sender, args) => RebuildList();
            Enabled.SettingChanged += (sender, args) => RebuildList();
        }

        private static readonly MethodInfo UpdateCraftingPanel = AccessTools.Method(typeof(InventoryGui), "UpdateCraftingPanel");

        private static void RebuildList()
        {
            if (UpdateCraftingPanel == null || Player.m_localPlayer == null || !InventoryGui.IsVisible()) return;
            UpdateCraftingPanel.Invoke(InventoryGui.instance, new object[] { false });
        }

        // A stand-in for the upgraded item: the recipe's plain item plus the tier. Made again only when another
        // item, or another tier, is selected.
        private static ItemDrop.ItemData _preview;
        private static ItemDrop.ItemData _previewOf;
        private static Tier _previewTier;

        private static ItemDrop.ItemData Preview(ItemDrop.ItemData selected, Recipe recipe, Tier tier)
        {
            if (_preview != null && _previewOf == selected && _previewTier == tier) return _preview;
            _preview = recipe.m_item.m_itemData.Clone();   // the copy has its own custom data, the recipe stays clean
            SetTier(_preview, tier);
            _previewOf = selected;
            _previewTier = tier;
            return _preview;
        }

        [HarmonyPatch]
        private static class UpgradePatches
        {
            // The selected row is kept in a type private to the game, so its two parts are looked up by name once.
            private static readonly FieldInfo Selected = AccessTools.Field(typeof(InventoryGui), "m_selectedRecipe");
            private static readonly PropertyInfo SelectedItem = AccessTools.Property(Selected.FieldType, "ItemData");
            private static readonly PropertyInfo SelectedRecipe = AccessTools.Property(Selected.FieldType, "Recipe");

            [HarmonyPatch(typeof(InventoryGui), "AddRecipeToList")]
            [HarmonyPostfix]
            private static void Row(InventoryGui __instance, ItemDrop.ItemData item)
            {
                _failed = false;   // a new list: let the details try again after an error
                Tier t = ShowWhenUpgrading.Value ? Shown(item) : null;
                if (t == null) return;   // also every row on the Craft tab: those have no item yet
                // The row was just added, so it is the last one in the list.
                RectTransform list = __instance.m_recipeListRoot;
                Transform row = list.GetChild(list.childCount - 1);
                Transform label = row.Find("name");
                TMP_Text text = label != null ? label.GetComponent<TMP_Text>() : null;
                if (text == null) return;

                // Use the row's full height, so two lines fit.
                RectTransform rt = text.rectTransform;
                rt.anchorMin = new Vector2(rt.anchorMin.x, 0f);
                rt.anchorMax = new Vector2(rt.anchorMax.x, 1f);
                rt.sizeDelta = new Vector2(rt.sizeDelta.x, 0f);
                rt.anchoredPosition = new Vector2(rt.anchoredPosition.x, 0f);
                text.alignment = TextAlignmentOptions.MidlineLeft;
                text.lineSpacing = -20f;
                text.text = text.text + "\n<size=75%>" + ColouredName(t) + "</size>";
            }

            private static bool _failed;

            [HarmonyPatch(typeof(InventoryGui), "UpdateRecipe")]
            [HarmonyPostfix]
            private static void Details(InventoryGui __instance)
            {
                try
                {
                    if (_failed || !ShowWhenUpgrading.Value) { RestoreName(); return; }
                    object pair = Selected.GetValue(__instance);
                    var item = (ItemDrop.ItemData)SelectedItem.GetValue(pair, null);
                    var recipe = (Recipe)SelectedRecipe.GetValue(pair, null);
                    Tier t = Shown(item);
                    if (t == null || recipe == null) { RestoreName(); return; }

                    TMP_Text name = __instance.m_recipeName, details = __instance.m_recipeDecription;
                    FitName(name, details);
                    name.text = ColouredName(t) + " " + name.text;

                    string stats = Localization.instance.Localize(ItemDrop.ItemData.GetTooltip(
                        Preview(item, recipe, t), item.m_quality + 1, true, Game.m_worldLevel, recipe.m_amount));
                    if (recipe.m_requireOnlyOneIngredient)
                        stats += Localization.instance.Localize("\n\n<color=orange>$inventory_onlyoneingredient</color>");
                    details.text = stats;
                }
                catch (Exception ex)
                {
                    // Runs every frame: after an error, wait for the next new list instead of filling the log.
                    _failed = true;
                    Plugin.Log.LogError("QualityTiers: could not show the tier of the selected item: " + ex);
                }
            }

            // The game uses one label for every selected item, on both tabs. These are its own settings from before we
            // changed them, so anything without a tier looks as the game made it.
            private static TMP_Text _fitted;
            private static bool _autoSize;
            private static float _size, _sizeMin, _sizeMax;
            private static TextWrappingModes _wrapping;
            private static Vector4 _margin;

            // "God-touched Flint Spear" is longer than the space for a name, so let it shrink to stay on one line
            // and end where the description under it ends.
            private static void FitName(TMP_Text name, TMP_Text details)
            {
                if (_fitted != name)
                {
                    _autoSize = name.enableAutoSizing;
                    _size = name.fontSize;
                    _sizeMin = name.fontSizeMin;
                    _sizeMax = name.fontSizeMax;
                    _wrapping = name.textWrappingMode;
                    _margin = name.margin;
                    _fitted = name;
                    if (!_autoSize)
                    {
                        name.fontSizeMax = _size;
                        name.fontSizeMin = _size * 0.5f;
                        name.enableAutoSizing = true;
                    }
                    name.textWrappingMode = TextWrappingModes.NoWrap;
                }
                RectTransform d = details.rectTransform;
                float edge = name.rectTransform.InverseTransformPoint(d.TransformPoint(new Vector3(d.rect.xMax, 0f, 0f))).x;
                Vector4 m = name.margin;
                float right = name.rectTransform.rect.xMax - edge;
                if (Mathf.Abs(m.z - right) > 0.5f) name.margin = new Vector4(m.x, m.y, right, m.w);
            }

            private static void RestoreName()
            {
                if (_fitted == null) return;   // nothing changed, or the label went away with its window
                _fitted.enableAutoSizing = _autoSize;
                _fitted.fontSizeMin = _sizeMin;
                _fitted.fontSizeMax = _sizeMax;
                if (!_autoSize) _fitted.fontSize = _size;
                _fitted.textWrappingMode = _wrapping;
                _fitted.margin = _margin;
                _fitted = null;
            }
        }
    }
}
