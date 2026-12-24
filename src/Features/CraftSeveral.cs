using System;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // [CraftSeveral]: choose how many of a recipe to craft with one press. Started from Realms Reforged's MultiCraft.
    //
    // In the game: next to the Craft button there is now  [-] 5 / 37 [+] [Max].  5 is how many you will make, 37 is
    // how many your materials and bag space allow. Shift+click changes it by 10, Ctrl+click goes to the most or back
    // to 1. On a controller, while the crafting panel has the focus: D-pad left/right, with LT for 10 and RT for all.
    //
    // How it works: the game can already craft five at once (hold Shift, "Craft x 5"). That number is a plain field,
    // InventoryGui.m_multiCraftAmount, and the game multiplies the materials, the bag space check, the skill gain and
    // the result by it. So we don't craft anything ourselves. We put your number in that field and tell the game you
    // asked for several (m_touchMultiCrafting, the switch a long press on a touch screen sets).
    //
    //  - UpdateRecipe (every frame): draws the recipe, so the material list shows the cost of all of them.
    //  - OnCraftPressed: the craft starts. We remember the amount, because you can pick another recipe meanwhile.
    //  - DoCrafting: the bar is full. The materials are only taken here, so cancelling costs nothing.
    [Feature(600)]
    internal static class CraftSeveral
    {
        private const string Section = "CraftSeveral";

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<bool> ReplaceCraftX5;
        internal static ConfigEntry<bool> CapToAffordable;
        internal static ConfigEntry<int> MaxAmount;
        internal static ConfigEntry<int> BigStep;
        internal static ConfigEntry<bool> TimePerItem;
        internal static ConfigEntry<bool> Controller;
        internal static ConfigEntry<float> Width;

        private static readonly AccessTools.FieldRef<InventoryGui, Recipe> CraftRecipe =
            AccessTools.FieldRefAccess<InventoryGui, Recipe>("m_craftRecipe");
        private static readonly AccessTools.FieldRef<InventoryGui, ItemDrop.ItemData> CraftUpgradeItem =
            AccessTools.FieldRefAccess<InventoryGui, ItemDrop.ItemData>("m_craftUpgradeItem");
        private static readonly AccessTools.FieldRef<InventoryGui, float> CraftTimer =
            AccessTools.FieldRefAccess<InventoryGui, float>("m_craftTimer");
        private static readonly AccessTools.FieldRef<InventoryGui, bool> MultiCrafting =
            AccessTools.FieldRefAccess<InventoryGui, bool>("m_multiCrafting");
        private static readonly AccessTools.FieldRef<InventoryGui, bool> TouchMulti =
            AccessTools.FieldRefAccess<InventoryGui, bool>("m_touchMultiCrafting");

        // The selected row is a private struct inside InventoryGui, so its two parts are read by name.
        private static FieldInfo _selected;
        private static PropertyInfo _selectedRecipe, _selectedItem;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Choose how many of a recipe to craft at once, with - and + beside the Craft button.");
            ReplaceCraftX5 = config.Bind(Section, "ReplaceCraftX5", true,
                "Turn off the game's own \"Craft x 5\" (holding Shift, or pressing the left stick), so only the amount you " +
                "chose counts. Off: with the amount at 1, holding Shift still crafts five.");
            CapToAffordable = config.Bind(Section, "CapToAffordable", true,
                "The amount never goes above what you have the materials and bag space for.");
            MaxAmount = config.Bind(Section, "MaxAmount", 100,
                new ConfigDescription("The highest amount you can choose.", new AcceptableValueRange<int>(2, 999)));
            BigStep = config.Bind(Section, "ShiftStep", 10,
                new ConfigDescription("How much Shift+click on - or + changes the amount (LT with the D-pad on a controller).",
                    new AcceptableValueRange<int>(2, 100)));
            TimePerItem = config.Bind(Section, "CraftTimePerItem", false,
                "Off: crafting several never takes longer than the game's own Craft x 5 (6 seconds). " +
                "On: every item takes its full crafting time (2 seconds each). Crafting skill makes both faster.");
            Controller = config.Bind(Section, "ControllerButtons", true,
                "D-pad left and right change the amount while the crafting panel has the focus. LT: bigger steps. RT: most, or back to 1.");
            Width = config.Bind(Section, "ControlsWidth", 180f,
                new ConfigDescription("Room for the amount buttons, in UI pixels, taken from the right end of the Craft button " +
                    "(never more than half of it). Takes effect the next time you enter a world.", new AcceptableValueRange<float>(120f, 300f)));
            if (!Enabled.Value) return;

            _selected = AccessTools.Field(typeof(InventoryGui), "m_selectedRecipe");
            _selectedRecipe = AccessTools.Property(_selected.FieldType, "Recipe");
            _selectedItem = AccessTools.Property(_selected.FieldType, "ItemData");
            Plugin.Harmony.PatchAll(typeof(Patches));
        }

        // ---------------------------------------------------------------- the amount

        private static int _amount = 1;       // what the buttons show
        private static int _running;          // the amount being crafted right now, 0 when that isn't a craft of ours
        private static int _possible;         // how many you could make
        private static Recipe _shown;         // the recipe the amount belongs to
        private static float _nextCount;
        private static int _gameAmount = -1;  // the game's own 5 and 6 seconds
        private static float _gameDuration;

        // The recipe picked in the list, or null for nothing or an upgrade (those are always one at a time).
        private static Recipe Selected(InventoryGui gui)
        {
            object row = _selected.GetValue(gui);
            if (_selectedItem.GetValue(row, null) != null || !gui.InCraftTab()) return null;
            var recipe = _selectedRecipe.GetValue(row, null) as Recipe;
            return recipe != null ? recipe : null;
        }

        // Are there materials and bag space for n of them? The same questions the game asks before crafting.
        private static bool CanMake(Player player, Recipe recipe, int n)
        {
            bool free = player.NoCostCheat() || ZoneSystem.instance.GetGlobalKey(GlobalKeys.NoCraftCost);
            if (!free && !player.HaveRequirements(recipe, false, 1, n)) return false;
            int need, extra;
            // "Any one of these" recipes: the game's GetAmount breaks when you have none of them.
            if (recipe.m_requireOnlyOneIngredient &&
                player.GetFirstRequiredItem(player.GetInventory(), recipe, 1, out need, out extra, n) == null) return false;
            ItemDrop.ItemData single;
            return player.GetInventory().CanAddItem(recipe.m_item.gameObject, recipe.GetAmount(1, out need, out single, n));
        }

        // The most you can make, up to cap. Doubles until it no longer fits, then closes in on the exact number.
        private static int MostPossible(Player player, Recipe recipe, int cap)
        {
            if (!CanMake(player, recipe, 1)) return 0;
            int yes = 1, no = cap + 1;
            for (int n = 2; n <= cap; n *= 2)
            {
                if (CanMake(player, recipe, n)) yes = n;
                else { no = n; break; }
            }
            while (no - yes > 1)
            {
                int mid = (yes + no) / 2;
                if (CanMake(player, recipe, mid)) yes = mid; else no = mid;
            }
            return yes;
        }

        // The highest amount the + button may reach.
        private static int Limit { get { return CapToAffordable.Value ? Mathf.Clamp(_possible, 1, MaxAmount.Value) : MaxAmount.Value; } }

        private static void Change(int direction, bool big, bool all)
        {
            if (all) _amount = direction > 0 ? Mathf.Clamp(_possible, 1, MaxAmount.Value) : 1;
            else _amount = Mathf.Clamp(_amount + direction * (big ? BigStep.Value : 1), 1, Limit);
        }

        private static void Click(int direction)
        {
            Change(direction, Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift),
                Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl));
        }

        // Puts the chosen amount into the game's own "craft several" fields.
        private static void TellGame(InventoryGui gui, Recipe recipe)
        {
            if (_gameAmount < 0) { _gameAmount = gui.m_multiCraftAmount; _gameDuration = gui.m_multiCraftDuration; }
            bool several = recipe != null && recipe == _shown && _amount > 1;
            if (several) TouchMulti(gui) = true;
            else if (_told) TouchMulti(gui) = false;
            _told = several;
            // With an amount of 1 this makes the game's Shift+Craft craft one as well.
            gui.m_multiCraftAmount = several ? _amount : ReplaceCraftX5.Value ? 1 : _gameAmount;
        }
        private static bool _told;

        // ---------------------------------------------------------------- the buttons

        private static InventoryGui _owner;
        private static RectTransform _root;
        private static TMP_Text _text;
        private static Button _minus, _plus, _max;
        private static Vector2 _craftOffsetMax;
        private static float _room;
        private static string _lastText;

        private static void Tick(InventoryGui gui, Player player)
        {
            // Not while something is being crafted: the progress bar and Cancel take the Craft button's place then.
            Recipe recipe = CraftTimer(gui) < 0f ? Selected(gui) : null;
            if (recipe != null && recipe != _shown) { _shown = recipe; _amount = 1; _nextCount = 0f; }

            if (_owner != gui || _root == null)
            {
                if (recipe == null || !gui.m_crafting.gameObject.activeInHierarchy) return;
                Build(gui);
            }
            bool show = recipe != null;
            if (_root.gameObject.activeSelf != show)
            {
                _root.gameObject.SetActive(show);
                // Upgrades get the full Craft button back.
                ((RectTransform)gui.m_craftButton.transform).offsetMax = _craftOffsetMax - new Vector2(show ? _room : 0f, 0f);
            }
            if (!show) { _nextCount = 0f; return; }

            if (Controller.Value && gui.ActiveGroup == 3 && ZInput.IsGamepadActive())
            {
                int d = ZInput.GetButtonDown("JoyDPadRight") ? 1 : ZInput.GetButtonDown("JoyDPadLeft") ? -1 : 0;
                if (d != 0) Change(d, ZInput.GetButton("JoyLTrigger"), ZInput.GetButton("JoyRTrigger"));
            }

            // Counting goes through the whole bag several times, so not every frame.
            if (Time.unscaledTime >= _nextCount)
            {
                _nextCount = Time.unscaledTime + 0.25f;
                _possible = MostPossible(player, recipe, 999);
                _amount = Mathf.Clamp(_amount, 1, Limit);   // after a craft you may have less left
            }

            _minus.interactable = _amount > 1;
            _plus.interactable = _amount < Limit;
            _max.interactable = _possible > 1 && _amount != Mathf.Min(_possible, MaxAmount.Value);
            string text = _amount + "<size=65%><alpha=#AA> / " + _possible + "</size>";
            if (text != _lastText) { _lastText = text; _text.text = text; }
        }

        // Makes the Craft button narrower and puts  [-] 5 / 37 [+] [Max]  in the space on its right.
        private static void Build(InventoryGui gui)
        {
            _owner = gui;
            _lastText = null;
            var craft = (RectTransform)gui.m_craftButton.transform;
            _craftOffsetMax = craft.offsetMax;
            const float gap = 6f;
            float w = Mathf.Min(Width.Value, craft.rect.width * 0.5f);
            _room = w + gap;

            var go = new GameObject("TheGodsForgotten_CraftAmount", typeof(RectTransform), typeof(LayoutElement));
            go.GetComponent<LayoutElement>().ignoreLayout = true;
            go.layer = craft.gameObject.layer;
            _root = (RectTransform)go.transform;
            _root.SetParent(craft.parent, false);
            _root.SetSiblingIndex(craft.GetSiblingIndex() + 1);
            // The right end of where the Craft button was, at the same height.
            _root.anchorMin = new Vector2(craft.anchorMax.x, craft.anchorMin.y);
            _root.anchorMax = craft.anchorMax;
            _root.offsetMin = new Vector2(_craftOffsetMax.x - w, craft.offsetMin.y);
            _root.offsetMax = _craftOffsetMax;

            _minus = MakeButton(gui, "-", 0f, 0.18f, () => Click(-1));
            RectTransform field = Part("Amount", 0.19f, 0.55f);
            Image box = field.gameObject.AddComponent<Image>();
            MenuColors.StyleSmallBox(box);
            box.raycastTarget = false;
            _text = MakeText(gui, field, 20f);
            _plus = MakeButton(gui, "+", 0.56f, 0.74f, () => Click(1));
            _max = MakeButton(gui, "Max", 0.75f, 1f, () => Change(1, false, true));

            // "Craft x 100" has to fit in the narrower button.
            TMP_Text label = gui.m_craftButton.GetComponentInChildren<TMP_Text>(true);
            if (label != null && !label.enableAutoSizing)
            {
                label.fontSizeMax = label.fontSize;
                label.fontSizeMin = Mathf.Min(10f, label.fontSize);
                label.enableAutoSizing = true;
            }
            _root.gameObject.SetActive(false);   // Tick shows it and narrows the Craft button in one go
        }

        // A strip of our row, from x0 to x1 (0 = left end, 1 = right end), a little lower than the Craft button.
        private static RectTransform Part(string name, float x0, float x1)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = _root.gameObject.layer;
            var rt = (RectTransform)go.transform;
            rt.SetParent(_root, false);
            rt.anchorMin = new Vector2(x0, 0.12f);
            rt.anchorMax = new Vector2(x1, 0.88f);
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            return rt;
        }

        private static Button MakeButton(InventoryGui gui, string label, float x0, float x1, Action click)
        {
            RectTransform rt = Part(label, x0, x1);
            var button = rt.gameObject.AddComponent<Button>();
            button.targetGraphic = rt.gameObject.AddComponent<Image>();
            MenuColors.StyleSmallButton(button);
            Navigation none = button.navigation;
            none.mode = Navigation.Mode.None;   // the controller has its own buttons for this
            button.navigation = none;
            button.onClick.AddListener(() => click());
            MakeText(gui, rt, 20f).text = label;
            return button;
        }

        private static TMP_Text MakeText(InventoryGui gui, RectTransform parent, float size)
        {
            var go = new GameObject("Text", typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(3f, 0f); rt.offsetMax = new Vector2(-3f, 0f);
            var t = go.AddComponent<TextMeshProUGUI>();
            t.font = gui.m_recipeDecription.font;
            t.color = MenuColors.PlateLabelColor;
            t.alignment = TextAlignmentOptions.Center;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.enableAutoSizing = true;
            t.fontSizeMin = 8f;
            t.fontSizeMax = size;
            t.raycastTarget = false;
            return t;
        }

        // ---------------------------------------------------------------- bonus items

        // With a crafting skill the game sometimes gives a bonus item. For "Craft x 5" it adds the running total each
        // time (1, then 2 more, then 3 more...), which is harmless for 5 but would give hundreds for 100. And if the
        // bonus doesn't fit in your bag, the game crafts nothing at all. So for several items we switch its roll off
        // and do our own: one fair roll per craft, and only as many as fit.
        private static bool _rollBonus;
        private static int _bonus;
        private static float _gameBonusChance;

        private static int RollBonus(InventoryGui gui, Player player, Recipe recipe, int result)
        {
            CraftingStation station = player.GetCurrentCraftingStation();
            if (station == null || station.m_craftingSkill == Skills.SkillType.None ||
                recipe.m_item.m_itemData.m_shared.m_maxStackSize <= 1) return 0;
            float chance = player.GetSkillFactor(station.m_craftingSkill) * _gameBonusChance;
            int bonus = 0;
            for (int i = 0; i < _running; i++)
                if (UnityEngine.Random.value < chance) bonus += gui.m_craftBonusAmount;
            while (bonus > 0 && !player.GetInventory().CanAddItem(recipe.m_item.gameObject, result + bonus)) bonus--;
            return bonus;
        }

        // ---------------------------------------------------------------- hooks

        [HarmonyPatch]
        private static class Patches
        {
            private static bool _logged;

            private static void Log(Exception ex)
            {
                if (_logged) return;   // once is enough, some of these run every frame
                _logged = true;
                Plugin.Log.LogError("CraftSeveral: " + ex);
            }

            [HarmonyPatch(typeof(InventoryGui), "Update")]
            [HarmonyPostfix]
            private static void EveryFrame(InventoryGui __instance)
            {
                try
                {
                    Player player = Player.m_localPlayer;
                    if (player != null && InventoryGui.IsVisible()) Tick(__instance, player);
                }
                catch (Exception ex) { Log(ex); }
            }

            [HarmonyPatch(typeof(InventoryGui), "UpdateRecipe")]
            [HarmonyPrefix]
            private static void BeforeDraw(InventoryGui __instance)
            {
                try { TellGame(__instance, Selected(__instance)); }
                catch (Exception ex) { Log(ex); }
            }

            // Holding Shift with an amount of 1 would write "Craft x 1" on the button.
            [HarmonyPatch(typeof(InventoryGui), "UpdateRecipe")]
            [HarmonyPostfix]
            private static void AfterDraw(InventoryGui __instance)
            {
                try
                {
                    if (__instance.m_multiCraftAmount != 1 || !(ZInput.GetButton("AltPlace") || ZInput.GetButton("JoyLStick"))) return;
                    if (Selected(__instance) == null) return;
                    TMP_Text label = __instance.m_craftButton.GetComponentInChildren<TMP_Text>();
                    if (label != null) label.text = Localization.instance.Localize("$inventory_craftbutton");
                }
                catch (Exception ex) { Log(ex); }
            }

            [HarmonyPatch(typeof(InventoryGui), "OnCraftPressed")]
            [HarmonyPrefix]
            private static void BeforeStart(InventoryGui __instance)
            {
                try { TellGame(__instance, Selected(__instance)); }
                catch (Exception ex) { Log(ex); }
            }

            [HarmonyPatch(typeof(InventoryGui), "OnCraftPressed")]
            [HarmonyPostfix]
            private static void AfterStart(InventoryGui __instance, bool __runOriginal)
            {
                try
                {
                    // The timer is exactly 0 only when the game really started a craft just now.
                    if (!__runOriginal || CraftTimer(__instance) != 0f) return;
                    _running = 0;
                    if (!MultiCrafting(__instance) || CraftUpgradeItem(__instance) != null) return;
                    int n = __instance.m_multiCraftAmount;
                    if (n <= 1) { MultiCrafting(__instance) = false; return; }
                    _running = n;
                    float each = __instance.m_craftDuration * n;
                    __instance.m_multiCraftDuration = TimePerItem.Value ? each : Mathf.Min(each, _gameDuration);
                }
                catch (Exception ex) { Log(ex); }
            }

            [HarmonyPatch(typeof(InventoryGui), "DoCrafting")]
            [HarmonyPrefix]
            private static void BeforeFinish(InventoryGui __instance, Player player, out int __state)
            {
                __state = -1;
                if (_running <= 1 || CraftRecipe(__instance) == null) return;
                // The amount this craft was started with; the buttons may show another recipe's by now.
                __instance.m_multiCraftAmount = _running;
                _gameBonusChance = __instance.m_craftBonusChance;
                __instance.m_craftBonusChance = 0f;
                _rollBonus = true;
                _bonus = 0;
                __state = player.GetInventory().CountItems(CraftRecipe(__instance).m_item.m_itemData.m_shared.m_name);
            }

            // DoCrafting asks the recipe how many items come out, before anything else. Our bonus is added there.
            [HarmonyPatch(typeof(Recipe), nameof(Recipe.GetAmount))]
            [HarmonyPostfix]
            private static void AddBonus(Recipe __instance, ref int __result)
            {
                if (!_rollBonus) return;
                _rollBonus = false;
                try
                {
                    _bonus = RollBonus(InventoryGui.instance, Player.m_localPlayer, __instance, __result);
                    __result += _bonus;
                }
                catch (Exception ex) { Log(ex); }
            }

            // Runs even if DoCrafting fails, so the game always gets its own numbers back.
            [HarmonyPatch(typeof(InventoryGui), "DoCrafting")]
            [HarmonyFinalizer]
            private static void AfterFinish(InventoryGui __instance, Player player, int __state)
            {
                _rollBonus = false;
                _running = 0;
                _nextCount = 0f;
                if (__state < 0) return;
                __instance.m_craftBonusChance = _gameBonusChance;
                try
                {
                    if (_bonus <= 0 || player.GetInventory().CountItems(CraftRecipe(__instance).m_item.m_itemData.m_shared.m_name) <= __state) return;
                    // The same floating "+2" and sparkle the game shows for a bonus.
                    CraftingStation station = player.GetCurrentCraftingStation();
                    Vector3 at = (station != null ? station.transform.position : player.transform.position) + Vector3.up;
                    DamageText.instance.ShowText(DamageText.TextType.Bonus, at, "+" + _bonus, true);
                    __instance.m_craftBonusEffect.Create(at, Quaternion.identity);
                }
                catch (Exception ex) { Log(ex); }
            }

            // Closing the window: back to 1 for next time.
            [HarmonyPatch(typeof(InventoryGui), nameof(InventoryGui.Hide))]
            [HarmonyPostfix]
            private static void Closed()
            {
                _amount = 1;
                _running = 0;
            }
        }
    }
}
