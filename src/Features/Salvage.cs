using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // [Salvage]: break gear down into part of the materials it was made from. The rules come from Realms Reforged's
    // Recycle; the window is new.
    //
    // In the game: crafting stations get a third tab, Salvage, beside Craft and Upgrade. It lists the gear in your bag
    // that this station makes. Pick one and the ingredient boxes show what you get back; the Craft button says Salvage.
    // The bar runs like it does for crafting, and Cancel stops it before anything is lost.
    //
    // How it works: the game's crafting panel is reused, so it looks like the other two tabs.
    //  - The game knows which tab is open by which tab button can't be clicked. With Salvage open both of the game's
    //    can be, so the game thinks it is on the Upgrade tab (its check is "not the Craft tab").
    //  - UpdateRecipeList fills the list. While Salvage is open we hand it an empty list and add our own rows after,
    //    with the game's own AddRecipeToList.
    //  - UpdateRecipe draws the right side and runs the bar, every frame. While Salvage is open ours runs instead.
    //  - OnCraftPressed is the Craft button. While Salvage is open it starts our bar and never crafts.
    [Feature(790)]
    internal static class Salvage
    {
        private const string Section = "Salvage";

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<int> ReturnPercent;
        internal static ConfigEntry<bool> ScaleByDurability;
        internal static ConfigEntry<bool> RequireRightStation;
        internal static ConfigEntry<bool> IncludeStackables;
        internal static ConfigEntry<bool> IncludeFood;
        internal static ConfigEntry<bool> AskFirst;
        internal static ConfigEntry<float> Seconds;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Add a Salvage tab to crafting stations that breaks gear down into part of its materials.");
            ReturnPercent = config.Bind(Section, "ReturnPercent", 50,
                new ConfigDescription("How much of what an item cost you get back, in percent, upgrades included. Rounded down " +
                    "for each material, so an item that cost one of something gives none of it back below 100.",
                    new AcceptableValueRange<int>(1, 100)));
            ScaleByDurability = config.Bind(Section, "ScaleByDurability", false,
                "Worn items give back less: an item at half durability gives half as much.");
            RequireRightStation = config.Bind(Section, "RequireRightStation", true,
                "Gear can only be salvaged at the station that makes it (forge gear at the forge). Off: any station takes everything.");
            IncludeStackables = config.Bind(Section, "IncludeStackables", false,
                "Also list crafted things that stack, such as arrows, bolts and nails. They are salvaged one batch at a time " +
                "(as many as one craft makes).");
            IncludeFood = config.Bind(Section, "IncludeFood", false, "Also list food, meads and other things you eat or drink.");
            AskFirst = config.Bind(Section, "AskFirst", true,
                "Ask before salvaging gear that is upgraded, or has a quality tier better than Common.");
            Seconds = config.Bind(Section, "Seconds", 2f,
                new ConfigDescription("How long salvaging an item takes, in seconds. You can cancel until it is done.",
                    new AcceptableValueRange<float>(0.1f, 10f)));
            if (!Enabled.Value) return;
            Plugin.Harmony.PatchAll(typeof(Patches));
        }

        // ---------------------------------------------------------------- what comes back

        internal struct Part
        {
            public ItemDrop Item;
            public int Amount;
        }

        // The station that makes the recipe. Things made by hand (a club) are upgraded at a station, so that one counts.
        private static CraftingStation StationOf(Recipe r)
        {
            return r.m_craftingStation != null ? r.m_craftingStation : r.m_repairStation;
        }

        // Could something made with this recipe be salvaged at this station?
        private static bool Fits(Recipe r, CraftingStation station)
        {
            if (r == null || !r.m_enabled || r.m_item == null || r.m_resources == null) return false;
            // "Any one of these" recipes: there is no telling which one was used.
            if (r.m_requireOnlyOneIngredient) return false;
            ItemDrop.ItemData.SharedData shared = r.m_item.m_itemData.m_shared;
            if (shared.m_itemType == ItemDrop.ItemData.ItemType.Consumable ? !IncludeFood.Value
                : shared.m_maxStackSize > 1 && !IncludeStackables.Value) return false;
            CraftingStation needs = StationOf(r);
            return !RequireRightStation.Value || needs == null || (station != null && station.m_name == needs.m_name);
        }

        // The recipe to work from and what it gives back, or null when the item can't be salvaged here. If there are
        // several recipes for one item we take the cheapest, so nobody can craft it cheap and get more back.
        internal static Recipe Find(ItemDrop.ItemData item, CraftingStation station, out List<Part> parts)
        {
            parts = null;
            if (item == null || item.m_shared == null || item.m_equipped || ObjectDB.instance == null) return null;
            Recipe best = null;
            int least = int.MaxValue;
            foreach (Recipe r in ObjectDB.instance.m_recipes)
            {
                if (r == null || r.m_item == null || r.m_item.m_itemData.m_shared.m_name != item.m_shared.m_name) continue;
                if (!Fits(r, station) || item.m_stack < Batch(item, r)) continue;
                List<Part> found = PartsOf(item, r);
                int total = 0;
                foreach (Part p in found) total += p.Amount;
                // Two recipes that differ in how many they make are compared per item.
                total = total * 100 / Batch(item, r);
                if (total >= least) continue;
                least = total;
                best = r;
                parts = found;
            }
            return parts != null && parts.Count > 0 ? best : null;
        }

        // How many are salvaged in one go: one, or a full craft of things that stack.
        internal static int Batch(ItemDrop.ItemData item, Recipe r)
        {
            return item.m_shared.m_maxStackSize > 1 ? Mathf.Max(1, r.m_amount) : 1;
        }

        internal static List<Part> PartsOf(ItemDrop.ItemData item, Recipe r)
        {
            var parts = new List<Part>();
            float share = ReturnPercent.Value / 100f;
            if (ScaleByDurability.Value && item.m_shared.m_useDurability) share *= Mathf.Clamp01(item.GetDurabilityPercentage());
            // What was paid: the first craft and every upgrade since. Some gear is only ever found, never crafted, so
            // for that only the upgrades count. Levels above the item's normal highest were paid for differently.
            int from = r.m_noCraftOnlyUpgrade ? 2 : 1;
            int to = Mathf.Clamp(item.m_quality, 1, Mathf.Max(1, item.m_shared.m_maxQuality));
            foreach (Piece.Requirement req in r.m_resources)
            {
                if (req == null || req.m_resItem == null || req.m_upgraderResource || !req.m_recover) continue;
                int paid = 0;
                for (int level = from; level <= to; level++) paid += req.GetAmount(level);
                int amount = Mathf.FloorToInt(paid * share + 0.0001f);
                if (amount > 0) parts.Add(new Part { Item = req.m_resItem, Amount = amount });
            }
            return parts;
        }

        // ---------------------------------------------------------------- doing it

        // Takes the item and gives the materials. Everything is looked up again, because the bag may have changed
        // while the bar was running.
        internal static bool Do(Player player, ItemDrop.ItemData item)
        {
            Inventory bag = player.GetInventory();
            List<Part> parts;
            Recipe recipe = Find(item, player.GetCurrentCraftingStation(), out parts);
            if (recipe == null || !bag.ContainsItem(item)) return false;
            bool cheated = item.m_cheated;   // the game's own mark for things made with cheats goes along
            if (!bag.RemoveItem(item, Batch(item, recipe))) return false;
            foreach (Part part in parts)
            {
                Give(player, bag, part, cheated);
                player.Message(MessageHud.MessageType.TopLeft, "$msg_added " + part.Item.m_itemData.m_shared.m_name,
                    part.Amount, part.Item.m_itemData.GetIcon());
            }
            return true;
        }

        private static void Give(Player player, Inventory bag, Part part, bool cheated)
        {
            GameObject prefab = part.Item.gameObject;
            int stack = Mathf.Max(1, part.Item.m_itemData.m_shared.m_maxStackSize);
            for (int left = part.Amount; left > 0; left -= stack)
            {
                int n = Mathf.Min(left, stack);
                if (bag.CanAddItem(prefab, n))
                {
                    bag.AddItem(prefab.name, n, 1, 0, 0L, "", cheated);
                    continue;
                }
                // No room: on the ground in front of you. (The game's AddItem would drop a single one and lose the rest.)
                ItemDrop.ItemData data = part.Item.m_itemData.Clone();
                data.m_dropPrefab = prefab;
                data.m_worldLevel = (byte)Game.m_worldLevel;
                data.m_cheated = cheated;
                ItemDrop.DropItem(data, n, player.transform.position + player.transform.forward + Vector3.up, Quaternion.identity);
            }
        }

        private static bool Precious(ItemDrop.ItemData item)
        {
            if (item.m_quality > 1) return true;
            QualityTiers.Tier tier = QualityTiers.TierOf(item);
            return tier != null && tier.Power.Value > 0f;
        }

        // ---------------------------------------------------------------- the tab

        private static readonly AccessTools.FieldRef<InventoryGui, float> CraftTimer =
            AccessTools.FieldRefAccess<InventoryGui, float>("m_craftTimer");
        private static readonly AccessTools.FieldRef<InventoryGui, float> ListBaseSize =
            AccessTools.FieldRefAccess<InventoryGui, float>("m_recipeListBaseSize");
        private static readonly MethodInfo UpdateCraftingPanel = AccessTools.Method(typeof(InventoryGui), "UpdateCraftingPanel");
        private static readonly MethodInfo AddRecipeToList = AccessTools.Method(typeof(InventoryGui), "AddRecipeToList");

        // The selected row is a private struct inside InventoryGui, so its parts are read by name.
        private static readonly FieldInfo Selected = AccessTools.Field(typeof(InventoryGui), "m_selectedRecipe");
        private static readonly PropertyInfo SelectedItem = AccessTools.Property(Selected.FieldType, "ItemData");
        private static readonly object NoSelection = Activator.CreateInstance(Selected.FieldType);

        private static bool _open;
        private static Button _tab;                    // goes away with its window, then a new one is made
        private static ItemDrop.ItemData _running;     // what the bar is running for
        private static int _bagLooks;
        private static float _nextLook;

        // Is there anything this station makes that could be salvaged? No for the cauldron, for example.
        private static bool Offers(CraftingStation station)
        {
            if (station == null || station.m_upgrader || !station.m_hasCraftTab || ObjectDB.instance == null) return false;
            foreach (Recipe r in ObjectDB.instance.m_recipes)
                if (Fits(r, station) && (!RequireRightStation.Value || StationOf(r) != null)) return true;
            return false;
        }

        // A copy of the Upgrade tab, as far to its right as Upgrade is from Craft.
        private static void BuildTab(InventoryGui gui)
        {
            // A new window (you entered a world): forget whatever was open in the last one.
            _open = false;
            _running = _shown = null;
            var from = (RectTransform)gui.m_tabUpgrade.transform;
            GameObject go = UnityEngine.Object.Instantiate(gui.m_tabUpgrade.gameObject, from.parent, false);
            go.name = "TheGodsForgotten_TabSalvage";
            // The controller button (and its little hint picture) belongs to the game's own tab.
            foreach (UIGamePad pad in go.GetComponentsInChildren<UIGamePad>(true))
            {
                if (pad.m_hint != null)
                {
                    pad.m_hint.SetActive(false);
                    pad.m_hint.transform.SetParent(null, false);
                    UnityEngine.Object.Destroy(pad.m_hint);
                }
                UnityEngine.Object.Destroy(pad);
            }
            foreach (Localize l in go.GetComponentsInChildren<Localize>(true)) UnityEngine.Object.Destroy(l);
            TMP_Text label = go.GetComponentInChildren<TMP_Text>(true);
            if (label != null) label.text = "Salvage";

            float step = from.anchoredPosition.x - ((RectTransform)gui.m_tabCraft.transform).anchoredPosition.x;
            if (step < 10f) step = from.rect.width + 4f;
            ((RectTransform)go.transform).anchoredPosition = from.anchoredPosition + new Vector2(step, 0f);
            go.transform.SetSiblingIndex(from.GetSiblingIndex() + 1);

            _tab = go.GetComponent<Button>();
            _tab.onClick = new Button.ButtonClickedEvent();
            _tab.onClick.AddListener(() => Open(InventoryGui.instance));
        }

        private static bool TabShown { get { return _tab != null && _tab.gameObject.activeSelf; } }

        private static void Open(InventoryGui gui)
        {
            // Not while something is being crafted: that would take over its bar.
            if (_open || gui == null || !TabShown || CraftTimer(gui) >= 0f) return;
            _open = true;
            gui.m_tabCraft.interactable = true;
            gui.m_tabUpgrade.interactable = true;
            _tab.interactable = false;   // the game's way of marking the open tab
            Rebuild(gui);
        }

        private static void Close(InventoryGui gui)
        {
            if (!_open) return;
            _open = false;
            if (_running != null) CraftTimer(gui) = -1f;
            _running = null;
            _shown = null;
            if (_tab != null) _tab.interactable = true;
        }

        private static void Rebuild(InventoryGui gui)
        {
            _shown = null;
            _bagLooks = BagLooks(Player.m_localPlayer);
            UpdateCraftingPanel.Invoke(gui, new object[] { false });
        }

        // A number that changes when something in the bag does.
        private static int BagLooks(Player player)
        {
            unchecked
            {
                int h = 17;
                foreach (ItemDrop.ItemData item in player.GetInventory().GetAllItems())
                    h = h * 31 + item.GetHashCode() * 4 + item.m_stack * 2 + (item.m_equipped ? 1 : 0);
                return h;
            }
        }

        private static void AddRows(InventoryGui gui, Player player)
        {
            CraftingStation station = player.GetCurrentCraftingStation();
            var rows = new List<KeyValuePair<ItemDrop.ItemData, Recipe>>();
            foreach (ItemDrop.ItemData item in player.GetInventory().GetAllItems())
            {
                List<Part> parts;
                Recipe r = Find(item, station, out parts);
                if (r != null) rows.Add(new KeyValuePair<ItemDrop.ItemData, Recipe>(item, r));
            }
            rows.Sort((a, b) =>
            {
                int c = string.Compare(Localization.instance.Localize(a.Key.m_shared.m_name),
                    Localization.instance.Localize(b.Key.m_shared.m_name), StringComparison.CurrentCulture);
                return c != 0 ? c : a.Key.m_quality.CompareTo(b.Key.m_quality);
            });
            foreach (var row in rows) AddRecipeToList.Invoke(gui, new object[] { player, row.Value, row.Key, true });
            gui.m_recipeListRoot.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical,
                Mathf.Max(ListBaseSize(gui), rows.Count * gui.m_recipeListSpace));
        }

        // ---------------------------------------------------------------- the right side of the window

        private static ItemDrop.ItemData _shown;       // the texts below belong to this item
        private static List<Part> _parts;
        private static string _name, _about;

        private static void Draw(InventoryGui gui, Player player, float dt)
        {
            // Took something out of the bag, put gear on or off: make the list again.
            if (_running == null && Time.unscaledTime >= _nextLook)
            {
                _nextLook = Time.unscaledTime + 0.25f;
                if (BagLooks(player) != _bagLooks) Rebuild(gui);
            }

            CraftingStation station = player.GetCurrentCraftingStation();
            gui.m_craftingStationName.text = Localization.instance.Localize(station.m_name);
            gui.m_craftingStationIcon.gameObject.SetActive(true);
            gui.m_craftingStationIcon.sprite = station.m_icon;
            gui.m_craftingStationLevel.text = station.GetLevel().ToString();
            gui.m_craftingStationLevelRoot.gameObject.SetActive(true);

            var item = (ItemDrop.ItemData)SelectedItem.GetValue(Selected.GetValue(gui), null);
            if (item != _shown || item == null)
            {
                _shown = item;
                Recipe r = Find(item, station, out _parts);
                if (r == null) _parts = null;
                else
                {
                    int batch = Batch(item, r);
                    _name = Localization.instance.Localize(item.m_shared.m_name) + (batch > 1 ? " x" + batch : "");
                    _about = Localization.instance.Localize(item.GetTooltip());
                }
            }
            bool has = item != null && _parts != null;

            gui.m_recipeIcon.enabled = has;
            gui.m_recipeName.enabled = has;
            gui.m_recipeDecription.enabled = true;
            gui.m_itemCraftType.gameObject.SetActive(has);
            gui.m_variantButton.gameObject.SetActive(false);
            gui.m_minStationLevelIcon.gameObject.SetActive(false);
            gui.m_qualityPanel.gameObject.SetActive(false);
            if (has)
            {
                gui.m_recipeIcon.sprite = item.GetIcon();
                gui.m_recipeName.text = _name;
                gui.m_recipeDecription.text = _about;
                gui.m_itemCraftType.text = "You get back:";
            }
            else
            {
                gui.m_recipeDecription.text = "Nothing in your bag can be salvaged here.\n\nThis tab lists gear made at this " +
                    "station. Take off what you want to salvage.";
            }
            DrawParts(gui, has ? _parts : null);

            gui.m_craftButton.interactable = has;
            TMP_Text label = gui.m_craftButton.GetComponentInChildren<TMP_Text>(true);
            if (label != null) label.text = "Salvage";
            gui.m_craftButton.GetComponent<UITooltip>().m_text = "";

            // The bar, with Cancel beside it, in the Craft button's place.
            if (CraftTimer(gui) < 0f) _running = null;   // cancelled
            bool busy = _running != null;
            gui.m_craftProgressPanel.gameObject.SetActive(busy);
            gui.m_craftButton.gameObject.SetActive(!busy);
            if (!busy) return;
            gui.m_craftProgressBar.SetMaxValue(Seconds.Value);
            gui.m_craftProgressBar.SetValue(CraftTimer(gui));
            CraftTimer(gui) += dt;
            if (CraftTimer(gui) < Seconds.Value) return;
            ItemDrop.ItemData done = _running;
            _running = null;
            CraftTimer(gui) = -1f;
            if (Do(player, done)) station.m_craftItemDoneEffects.Create(player.transform.position, Quaternion.identity);
            Rebuild(gui);
        }

        // The ingredient boxes. With more materials than boxes they take turns, like the game's own.
        private static void DrawParts(InventoryGui gui, List<Part> parts)
        {
            GameObject[] boxes = gui.m_recipeRequirementList;
            int count = parts != null ? parts.Count : 0;
            int first = 0;
            if (count > boxes.Length)
            {
                int pages = (count + boxes.Length - 1) / boxes.Length;
                first = (int)Time.fixedTime % pages * boxes.Length;
            }
            for (int i = 0; i < boxes.Length; i++)
            {
                Transform box = boxes[i].transform;
                if (first + i >= count) { InventoryGui.HideRequirement(box); continue; }
                Part part = parts[first + i];
                string name = Localization.instance.Localize(part.Item.m_itemData.m_shared.m_name);
                Image icon = box.Find("res_icon").GetComponent<Image>();
                TMP_Text title = box.Find("res_name").GetComponent<TMP_Text>();
                TMP_Text amount = box.Find("res_amount").GetComponent<TMP_Text>();
                icon.gameObject.SetActive(true);
                title.gameObject.SetActive(true);
                amount.gameObject.SetActive(true);
                icon.sprite = part.Item.m_itemData.GetIcon();
                icon.color = Color.white;
                title.text = name;
                amount.text = part.Amount.ToString();
                amount.color = Color.white;
                box.GetComponent<UITooltip>().m_text = name;
            }
        }

        // ---------------------------------------------------------------- the Salvage button

        private static void Pressed(InventoryGui gui)
        {
            ItemDrop.ItemData item = _shown;
            if (item == null || _parts == null || _running != null) return;
            if (!AskFirst.Value || !Precious(item)) { Start(gui, item); return; }
            if (!UnifiedPopup.IsAvailable())
            {
                // The game's question box is missing, so we can't ask. Then valuable gear is left alone.
                Player.m_localPlayer.Message(MessageHud.MessageType.Center, "Can't ask first right now, so nothing was salvaged");
                return;
            }
            var back = new List<string>();
            foreach (Part p in _parts) back.Add(p.Amount + " " + Localization.instance.Localize(p.Item.m_itemData.m_shared.m_name));
            QualityTiers.Tier tier = QualityTiers.TierOf(item);
            string what = (tier != null ? QualityTiers.ColouredName(tier) + " " : "") + _name +
                (item.m_quality > 1 ? " (level " + item.m_quality + ")" : "");
            UnifiedPopup.Push(new YesNoPopup("Salvage", "Break down " + what + "?\nYou get back " + string.Join(", ", back.ToArray()) + ".",
                () => { UnifiedPopup.Pop(); Start(gui, item); },
                () => UnifiedPopup.Pop(), false));
        }

        private static void Start(InventoryGui gui, ItemDrop.ItemData item)
        {
            Player player = Player.m_localPlayer;
            // The window may have been closed, or another row picked, while the question was up.
            if (!_open || gui == null || player == null || item != _shown || CraftTimer(gui) >= 0f) return;
            CraftingStation station = player.GetCurrentCraftingStation();
            if (station == null) return;
            _running = item;
            CraftTimer(gui) = 0f;
            station.m_craftItemEffects.Create(player.transform.position, Quaternion.identity);
        }

        // ---------------------------------------------------------------- hooks

        [HarmonyPatch]
        private static class Patches
        {
            private static readonly List<Recipe> NoRecipes = new List<Recipe>();
            private static bool _logged;

            private static void Failed(InventoryGui gui, Exception ex)
            {
                if (!_logged) Plugin.Log.LogError("Salvage: " + ex);
                _logged = true;   // once is enough, some of these run every frame
                if (!_open) return;
                Close(gui);
                gui.m_tabCraft.interactable = false;   // back on the Craft tab
                gui.m_tabUpgrade.interactable = true;
            }

            // Runs when the window opens and whenever its list is made again. Shows our tab where it's of use.
            [HarmonyPatch(typeof(InventoryGui), "UpdateCraftingPanel")]
            [HarmonyPrefix]
            private static void Tab(InventoryGui __instance)
            {
                try
                {
                    bool offers = Offers(Player.m_localPlayer.GetCurrentCraftingStation());
                    if (offers && _tab == null) BuildTab(__instance);
                    if (_tab != null && _tab.gameObject.activeSelf != offers) _tab.gameObject.SetActive(offers);
                    if (offers || !_open) return;
                    Close(__instance);
                    __instance.m_tabCraft.interactable = false;
                    __instance.m_tabUpgrade.interactable = true;
                }
                catch (Exception ex) { Failed(__instance, ex); }
            }

            [HarmonyPatch(typeof(InventoryGui), "UpdateRecipeList")]
            [HarmonyPrefix]
            private static void EmptyList(ref List<Recipe> recipes)
            {
                if (_open) recipes = NoRecipes;
            }

            [HarmonyPatch(typeof(InventoryGui), "UpdateRecipeList")]
            [HarmonyPostfix]
            private static void OurList(InventoryGui __instance)
            {
                if (!_open) return;
                try { AddRows(__instance, Player.m_localPlayer); }
                catch (Exception ex) { Failed(__instance, ex); }
            }

            // Ours instead of the game's. Other features add things to the selected upgrade after UpdateRecipe (the
            // tier with its stats after an upgrade, for one), which would be wrong here. So for them nothing is
            // selected; __state holds the real selection until everyone is done.
            [HarmonyPatch(typeof(InventoryGui), "UpdateRecipe")]
            [HarmonyPrefix]
            private static bool Details(InventoryGui __instance, Player player, float dt, out object __state)
            {
                __state = null;
                if (!_open) return true;
                try
                {
                    // The station was torn down, or you walked away from it.
                    if (player.GetCurrentCraftingStation() == null) { __instance.OnTabCraftPressed(); return true; }
                    Draw(__instance, player, dt);
                    if (!_open) return true;
                    __state = Selected.GetValue(__instance);
                    Selected.SetValue(__instance, NoSelection);
                    return false;
                }
                catch (Exception ex) { Failed(__instance, ex); return true; }
            }

            [HarmonyPatch(typeof(InventoryGui), "UpdateRecipe")]
            [HarmonyFinalizer]
            private static void PutBack(InventoryGui __instance, object __state)
            {
                if (__state != null) Selected.SetValue(__instance, __state);
            }

            [HarmonyPatch(typeof(InventoryGui), "OnCraftPressed")]
            [HarmonyPrefix]
            private static bool Press(InventoryGui __instance)
            {
                if (!_open) return true;
                try { Pressed(__instance); }
                catch (Exception ex) { Failed(__instance, ex); }
                return false;
            }

            // The two game tabs close ours. On a controller the tab buttons go round: Craft, Upgrade, Salvage, Craft.
            [HarmonyPatch(typeof(InventoryGui), nameof(InventoryGui.OnTabCraftPressed))]
            [HarmonyPrefix]
            private static bool CraftTab(InventoryGui __instance)
            {
                if (!_open && TabShown && ZInput.IsGamepadActive() && __instance.InUpradeTab() && CraftTimer(__instance) < 0f)
                {
                    Open(__instance);
                    return false;
                }
                Close(__instance);
                return true;
            }

            [HarmonyPatch(typeof(InventoryGui), nameof(InventoryGui.OnTabUpgradePressed))]
            [HarmonyPrefix]
            private static bool UpgradeTab(InventoryGui __instance)
            {
                if (_open && ZInput.IsGamepadActive())
                {
                    __instance.OnTabCraftPressed();
                    return false;
                }
                Close(__instance);
                return true;
            }

            // Closing the window: next time it opens on Craft again.
            [HarmonyPatch(typeof(InventoryGui), nameof(InventoryGui.Hide))]
            [HarmonyPostfix]
            private static void Closed(InventoryGui __instance)
            {
                if (!_open) return;
                Close(__instance);
                __instance.m_tabCraft.interactable = false;
                __instance.m_tabUpgrade.interactable = true;
            }
        }
    }
}
