using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using PinData = Minimap.PinData;
using PinType = Minimap.PinType;

namespace TheGodsForgotten
{
    // Feature: a set of hand-drawn map pins, picked from a panel on the big map.
    //
    // Pick a pin in the panel, then double-click the map to place it, just like the game's own pins.
    // The game's own markers (house, fire, portal, bosses, bed, grave, traders) get the same drawn look.
    //
    // How a pin remembers its picture: the game only saves a pin's place, type and name. So ours are
    // saved as the game's plain "dot" pin, with the picture's id at the end of the name in a text tag
    // that never shows: <link="tgf:copper"></link>. That way it survives saving and cartography tables,
    // and a player without the mod simply sees a dot with the name you gave it.
    //
    // Pictures and groups: MapPins.Art.cs. Searching: MapPins.Search.cs. The panel: MapPinsPanel.cs. (Based on Realms Reforged's MapIcons.)
    [Feature(830)]
    internal static partial class MapPins
    {
        private const string Section = "MapPins";

        internal enum PanelSide { BottomRight, BottomLeft, Right, Left }

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<bool> ShowPanel;
        internal static ConfigEntry<PanelSide> PanelPosition;
        internal static ConfigEntry<Vector2> PanelOffset;
        internal static ConfigEntry<int> Columns;
        internal static ConfigEntry<int> ButtonSize;
        internal static ConfigEntry<bool> PanelOpen;
        internal static ConfigEntry<bool> HideGameLegend;
        internal static ConfigEntry<bool> RedrawGamePins;
        internal static ConfigEntry<bool> SearchBox;
        internal static ConfigEntry<bool> DarkOutline;
        internal static ConfigEntry<string> HiddenIcons;

        internal static bool PanelWanted { get { return Enabled.Value && ShowPanel.Value; } }

        // The game's own pin types and the drawing that replaces each.
        private static readonly Dictionary<PinType, string> GamePins = new Dictionary<PinType, string>
        {
            { PinType.Icon0, "camp" }, { PinType.Icon1, "home" }, { PinType.Icon2, "workstation" },
            { PinType.Icon3, "dot" }, { PinType.Icon4, "portal" }, { PinType.Death, "death" },
            { PinType.Bed, "bed" }, { PinType.Boss, "boss" },
            { PinType.Hildir1, "quest" }, { PinType.Hildir2, "quest" }, { PinType.Hildir3, "quest" },
        };

        // Boss markers are told apart by their name, which is the game's word for the boss ("$enemy_gdking").
        private static readonly string[,] Bosses =
        {
            { "eikthyr", "eikthyr" }, { "gdking", "elder" }, { "bonemass", "bonemass" }, { "dragon", "moder" },
            { "goblinking", "yagluth" }, { "seekerqueen", "queen" }, { "fader", "fader" },
        };

        private static readonly AccessTools.FieldRef<Minimap, List<PinData>> pinsRef =
            AccessTools.FieldRefAccess<Minimap, List<PinData>>("m_pins");
        private static readonly AccessTools.FieldRef<Minimap, PinData> namePinRef =
            AccessTools.FieldRefAccess<Minimap, PinData>("m_namePin");
        private static readonly AccessTools.FieldRef<Minimap, bool> pinUpdateRef =
            AccessTools.FieldRefAccess<Minimap, bool>("m_pinUpdateRequired");
        private static readonly AccessTools.FieldRef<Minimap, PinType> selectedTypeRef =
            AccessTools.FieldRefAccess<Minimap, PinType>("m_selectedType");
        private static readonly AccessTools.FieldRef<Minimap, Dictionary<PinType, Image>> selectedIconsRef =
            AccessTools.FieldRefAccess<Minimap, Dictionary<PinType, Image>>("m_selectedIcons");
        private static readonly MethodInfo selectIconMethod = AccessTools.Method(typeof(Minimap), "SelectIcon");
        private static readonly MethodInfo getSpriteMethod = AccessTools.Method(typeof(Minimap), "GetSprite");

        private static string selected;        // id picked in the panel, or null for one of the game's own pins
        private static bool selectingOurs;     // we're the ones calling SelectIcon
        private static PinData pendingPin;     // the pin whose name is being typed
        private static string pendingId;
        private static readonly HashSet<string> hiddenGroups = new HashSet<string>();

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Hand-drawn map pins, with a panel on the big map to pick them from. " +
                "When off, pins you placed show as the game's plain dot. They come back when you switch it on again.");
            ShowPanel = config.Bind(Section, "ShowPanel", true, "Show the panel with pins on the big map.");
            PanelPosition = config.Bind(Section, "PanelPosition", PanelSide.BottomRight, "Where the panel sits on the big map.");
            PanelOffset = config.Bind(Section, "PanelOffset", Vector2.zero, "How far the panel is moved from that spot (x to the right, y up). Dragging the panel changes this; 0, 0 puts it back.");
            Columns = config.Bind(Section, "Columns", 7,
                new ConfigDescription("Pins per row in the panel.", new AcceptableValueRange<int>(6, 14)));
            ButtonSize = config.Bind(Section, "ButtonSize", 36,
                new ConfigDescription("Size of the pins in the panel.", new AcceptableValueRange<int>(24, 64)));
            PanelOpen = config.Bind(Section, "PanelOpen", true,
                "Whether the panel is unfolded. Clicking its title changes this.");
            HideGameLegend = config.Bind(Section, "HideGameLegend", true,
                "Hide the game's own legend while the panel is shown: its pin buttons, switches and key hints. The panel has the " +
                "pins and the switches. Middle-click still pings.");
            SearchBox = config.Bind(Section, "SearchBox", true, "Show the \"Search pins\" box in the panel.");
            RedrawGamePins = config.Bind(Section, "RedrawGamePins", true,
                "Give the game's own markers the drawn look too: its five pins, bosses, your bed and grave, and traders. " +
                "Traders change when you next load the world.");
            DarkOutline = config.Bind(Section, "DarkOutline", true,
                "Draw a thin dark edge around the white pins, so they stand out on snow and mist.");
            HiddenIcons = config.Bind(Section, "HiddenIcons", "",
                "Pins to leave out of the panel, by name, separated by commas (for example: Dock, Lighthouse). Placed ones still show.");

            foreach (ConfigEntryBase e in new ConfigEntryBase[] { ShowPanel, PanelPosition, Columns, ButtonSize,
                         HideGameLegend, SearchBox, HiddenIcons })
                OnChange(e, MapPinsPanel.Rebuild);
            OnChange(PanelOpen, MapPinsPanel.ApplyOpen);
            OnChange(PanelOffset, MapPinsPanel.ApplyPosition);
            OnChange(RedrawGamePins, RefreshPins);
            OnChange(Enabled, () => { ShowAllGroups(); RefreshPins(); MapPinsPanel.Rebuild(); });
            OnChange(DarkOutline, () => { ForgetArt(); RefreshPins(); MapPinsPanel.Rebuild(); });

            Plugin.Harmony.PatchAll(typeof(StartPatch));
            Plugin.Harmony.PatchAll(typeof(AddPinPatch));
            Plugin.Harmony.PatchAll(typeof(LocationIconPatch));
            Plugin.Harmony.PatchAll(typeof(ShowPinNameInputPatch));
            Plugin.Harmony.PatchAll(typeof(PinTextEnteredPatch));
            Plugin.Harmony.PatchAll(typeof(SelectIconPatch));
            Plugin.Harmony.PatchAll(typeof(PinNameTextPatch));
            Plugin.Harmony.PatchAll(typeof(UpdatePinsPatch));
            Plugin.Harmony.PatchAll(typeof(SetMapModePatch));
            Plugin.Harmony.PatchAll(typeof(InTextInputPatch));
        }

        private static void OnChange(ConfigEntryBase entry, Action action)
        {
            entry.ConfigFile.SettingChanged += (s, e) => { if (e.ChangedSetting == entry) action(); };
        }

        // ---------- the tag in a pin's name ----------

        private const string TagMark = "tgf:";
        private static readonly Regex tagRx = new Regex("<link=\"tgf:([a-z0-9_]+)\"></link>", RegexOptions.Compiled);

        internal static string Tag(string id) { return "<link=\"" + TagMark + id + "\"></link>"; }

        internal static string IdFromName(string name)
        {
            if (string.IsNullOrEmpty(name) || name.IndexOf(TagMark, StringComparison.Ordinal) < 0) return null;
            Match m = tagRx.Match(name);
            return m.Success ? m.Groups[1].Value : null;
        }

        internal static string StripTag(string text)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf(TagMark, StringComparison.Ordinal) < 0) return text;
            return tagRx.Replace(text, "");
        }

        // ---------- which drawing a pin gets ----------

        // The id of the drawing for this pin, or null to keep the game's picture.
        internal static string IdFor(PinType type, string name)
        {
            if (!Enabled.Value) return null;
            string id = IdFromName(name);
            if (id != null && Has(id)) return id;
            if (!RedrawGamePins.Value) return null;
            if (type == PinType.Boss && !string.IsNullOrEmpty(name))
                for (int i = 0; i < Bosses.GetLength(0); i++)
                    if (name.IndexOf(Bosses[i, 0], StringComparison.OrdinalIgnoreCase) >= 0) return Bosses[i, 1];
            return GamePins.TryGetValue(type, out id) ? id : null;
        }

        // Gives every pin on the map the right picture again, after a setting changed.
        private static void RefreshPins()
        {
            Minimap map = Minimap.instance;
            if (map == null) return;
            foreach (PinData pin in pinsRef(map))
            {
                if (!GamePins.ContainsKey(pin.m_type)) continue;   // players, pings, events and traders keep theirs
                Sprite s = Get(IdFor(pin.m_type, pin.m_name));
                if (s == null) s = getSpriteMethod.Invoke(map, new object[] { pin.m_type }) as Sprite;
                pin.m_icon = s;
                if (pin.m_iconElement != null) pin.m_iconElement.sprite = s;
            }
            pinUpdateRef(map) = true;
        }

        // ---------- picking ----------

        // The drawing the next double-click places (for the game's own pin types, the matching one), or null.
        internal static string Current
        {
            get
            {
                if (selected != null) return selected;
                Minimap map = Minimap.instance;
                string id;
                return map != null && GamePins.TryGetValue(selectedTypeRef(map), out id) ? id : null;
            }
        }

        internal static void Select(string id)
        {
            Minimap map = Minimap.instance;
            if (map == null) return;
            selected = id;
            // Ours are saved as the game's dot, so that is what it has to place.
            selectingOurs = true;
            try { selectIconMethod.Invoke(map, new object[] { id != null ? PinType.Icon3 : PinType.Icon0 }); }
            finally { selectingOurs = false; }
            if (id != null)   // but the game's own dot button shouldn't light up
                foreach (Image img in selectedIconsRef(map).Values)
                    if (img != null) img.enabled = false;
            MapPinsPanel.RefreshSelection();
        }

        // ---------- hiding a group ----------
        // The game lets you hide a pin type by right-clicking its button. Our panel does that per group.

        internal static bool IsGroupHidden(string group) { return hiddenGroups.Contains(group); }

        internal static void ToggleGroup(string group)
        {
            if (!hiddenGroups.Remove(group)) hiddenGroups.Add(group);
            ApplyHidden(Minimap.instance, true);
            MapPinsPanel.RefreshSelection();
        }

        private static void ShowAllGroups()
        {
            hiddenGroups.Clear();
            ApplyHidden(Minimap.instance, true);
        }

        private static void ApplyHidden(Minimap map, bool showOthers)
        {
            if (map == null) return;
            foreach (PinData pin in pinsRef(map))
            {
                if (pin.m_uiElement == null) continue;
                bool hide = IsHidden(pin);
                if (!hide && !showOthers) continue;
                if (pin.m_uiElement.gameObject.activeSelf == hide) pin.m_uiElement.gameObject.SetActive(!hide);
                if (hide && pin.m_NamePinData != null && pin.m_NamePinData.PinNameGameObject != null)
                    pin.m_NamePinData.PinNameGameObject.SetActive(false);
            }
            if (showOthers) pinUpdateRef(map) = true;   // the game brings the names back itself
        }

        // Only saved pins. A hidden group never hides a grave: you shouldn't lose your gear because of that.
        private static bool IsHidden(PinData pin)
        {
            if (!pin.m_save) return false;
            if (Searching && !Fits(pin)) return true;
            if (hiddenGroups.Count == 0 || pin.m_type == PinType.Death) return false;
            string group = GroupOf(pin.m_icon);
            return group != null && hiddenGroups.Contains(group);
        }

        // ---------- patches ----------

        // The map was created (entering a world): build the panel, with the plain dot picked.
        [HarmonyPatch(typeof(Minimap), "Start")]
        private static class StartPatch
        {
            private static void Postfix()
            {
                selected = null;
                pendingPin = null;
                hiddenGroups.Clear();
                search = "";
                matchCache.Clear();
                if (PanelWanted && Has("dot")) Select("dot");
                MapPinsPanel.Rebuild();
            }
        }

        // Every pin goes through here: placed by you, loaded from your save, or read from a cartography table.
        [HarmonyPatch(typeof(Minimap), "AddPin")]
        private static class AddPinPatch
        {
            private static void Postfix(PinData __result)
            {
                if (__result == null) return;
                Sprite s = Get(IdFor(__result.m_type, __result.m_name));
                if (s != null) __result.m_icon = s;
            }
        }

        // Places the game marks by itself: traders and the starting stones.
        [HarmonyPatch(typeof(Minimap), "GetLocationIcon")]
        private static class LocationIconPatch
        {
            private static void Postfix(string name, ref Sprite __result)
            {
                if (__result == null || name == null || !Enabled.Value || !RedrawGamePins.Value) return;
                string id = null;
                if (name.StartsWith("Vendor") || name.StartsWith("Hildir_camp") || name.StartsWith("BogWitch")) id = "trader";
                else if (name == "StartTemple") id = "stone_circle";
                Sprite s = Get(id);
                if (s != null) __result = s;
            }
        }

        // Double-click on the map: the game has just added a nameless pin and asks for its name.
        // Give it our picture right away, also for when you leave the name empty.
        [HarmonyPatch(typeof(Minimap), "ShowPinNameInput")]
        private static class ShowPinNameInputPatch
        {
            private static void Postfix(Minimap __instance)
            {
                pendingPin = null;
                MapPinsPanel.ClearSearch();   // the new pin may not fit it and would vanish at once
                if (!Enabled.Value || selected == null) return;
                PinData pin = namePinRef(__instance);
                Sprite s = Get(selected);
                if (pin == null || s == null) return;
                pin.m_name = Tag(selected);
                pin.m_icon = s;
                pendingPin = pin;
                pendingId = selected;
                if (hiddenGroups.Contains(GroupOf(s) ?? "")) ToggleGroup(GroupOf(s));   // or it would vanish at once
                pinUpdateRef(__instance) = true;
            }
        }

        // The typed name replaces the whole name, so put the tag back at the end.
        [HarmonyPatch(typeof(Minimap), nameof(Minimap.OnPinTextEntered))]
        private static class PinTextEnteredPatch
        {
            private static void Prefix(Minimap __instance, out PinData __state) { __state = namePinRef(__instance); }

            private static void Postfix(PinData __state)
            {
                if (__state == null || __state != pendingPin) return;
                pendingPin = null;
                if (IdFromName(__state.m_name) == null) __state.m_name = (__state.m_name ?? "") + Tag(pendingId);
            }
        }

        // One of the game's own buttons (or the ping button, or the gamepad) picked something else.
        [HarmonyPatch(typeof(Minimap), "SelectIcon")]
        private static class SelectIconPatch
        {
            private static void Postfix()
            {
                if (selectingOurs) return;
                selected = null;
                MapPinsPanel.RefreshSelection();
            }
        }

        // The tag never shows, but take it out of the label anyway so it can't affect how it's drawn.
        [HarmonyPatch(typeof(Minimap.PinNameData), "SetTextAndGameObject")]
        private static class PinNameTextPatch
        {
            private static void Postfix(Minimap.PinNameData __instance)
            {
                TMP_Text t = __instance.PinNameText;
                if (t == null) return;
                string clean = StripTag(t.text);
                if (clean != t.text) t.text = clean;
            }
        }

        // The game just placed all pins: hide the ones in a hidden group, or that don't fit the search, again.
        [HarmonyPatch(typeof(Minimap), "UpdatePins")]
        private static class UpdatePinsPatch
        {
            private static void Postfix(Minimap __instance)
            {
                if (hiddenGroups.Count > 0 || Searching) ApplyHidden(__instance, false);
            }
        }

        [HarmonyPatch(typeof(Minimap), nameof(Minimap.SetMapMode))]
        private static class SetMapModePatch
        {
            private static void Postfix(Minimap.MapMode mode)
            {
                if (mode == Minimap.MapMode.Large) MapPinsPanel.MapOpened();
                else MapPinsPanel.ClearSearch();
            }
        }

        // While you type in the search box, M shouldn't close the map and W shouldn't walk. The game already asks
        // this question for its own name box, so answer yes for ours too.
        [HarmonyPatch(typeof(Minimap), nameof(Minimap.InTextInput))]
        private static class InTextInputPatch
        {
            private static void Postfix(ref bool __result)
            {
                if (!__result && MapPinsPanel.Typing) __result = true;
            }
        }
    }
}
