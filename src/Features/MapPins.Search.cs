using System;
using System.Collections.Generic;
using UnityEngine;
using PinData = Minimap.PinData;

namespace TheGodsForgotten
{
    // The "Search pins" box in the panel: while there is text in it, only pins whose name, picture or group
    // contains that text show on the big map. Enter moves the map to the next one, nearest first.
    // Closing the map clears it, so the small map always shows everything.
    internal static partial class MapPins
    {
        private static string search = "";
        private static readonly Dictionary<PinData, bool> matchCache = new Dictionary<PinData, bool>();
        private static int nextMatch;

        internal static bool Searching { get { return search.Length > 0; } }

        internal static void SetSearch(string text)
        {
            text = (text ?? "").Trim();
            if (text == search) return;
            search = text;
            nextMatch = 0;
            matchCache.Clear();
            ApplyHidden(Minimap.instance, true);
        }

        // Every saved pin that fits the search, nearest to the player first.
        internal static List<PinData> Matches()
        {
            var found = new List<PinData>();
            Minimap map = Minimap.instance;
            if (map == null || !Searching) return found;
            foreach (PinData pin in pinsRef(map)) if (pin.m_save && Fits(pin)) found.Add(pin);
            if (Player.m_localPlayer == null) return found;
            Vector3 me = Player.m_localPlayer.transform.position;
            found.Sort((a, b) => Utils.DistanceXZ(a.m_pos, me).CompareTo(Utils.DistanceXZ(b.m_pos, me)));
            return found;
        }

        internal static void ShowNextMatch()
        {
            List<PinData> found = Matches();
            if (found.Count == 0) return;
            PinData pin = found[nextMatch++ % found.Count];
            if (IsGroupHidden(GroupOf(pin.m_icon) ?? "")) ToggleGroup(GroupOf(pin.m_icon));   // or there'd be nothing to see
            Minimap.instance.ShowPointOnMap(pin.m_pos);
            pinUpdateRef(Minimap.instance) = true;
        }

        private static bool Fits(PinData pin)
        {
            bool fits;
            if (matchCache.TryGetValue(pin, out fits)) return fits;
            string name = StripTag(pin.m_name ?? "");
            if (name.IndexOf('$') >= 0 && Localization.instance != null) name = Localization.instance.Localize(name);
            string id = IdFor(pin.m_type, pin.m_name);
            fits = Contains(name) || Contains(NiceName(id)) || Contains(GroupOfId(id));
            matchCache[pin] = fits;
            return fits;
        }

        private static bool Contains(string text)
        {
            return text != null && text.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
