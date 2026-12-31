using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Recipe Book, part 2: what the book knows. Everything comes from the lists the game itself uses, so items and recipes
    // from this mod and from other mods are in it without extra work:
    //  - ObjectDB.m_items      every item
    //  - ObjectDB.m_recipes    everything you craft at a station or by hand
    //  - PieceTable.m_pieces   everything you build, found through the tools (hammer, hoe, cultivator...)
    //  - Smelter, CookingStation and Fermenter each carry a list of "this goes in, that comes out"
    internal static partial class RecipeBook
    {
        internal enum Group { All, Weapons, Armour, Tools, Food, Materials, Building }

        // One thing you can look up: an item or a building piece.
        internal class Entry
        {
            public string Raw;         // the game's name for it, like "$item_wood"
            public string Name;        // the name you see
            public string Search;      // that name in small letters
            public string Prefab;
            public string Text;        // the game's description
            public Sprite Icon;
            public Group Group;
            public Part Part;          // the section it is in, and its place there: see RecipeBook.Sections.cs
            public float Rank;
            public string Beside = "";
            public int MenuPlace;      // for a piece: how far down the build menu it is
            public ItemDrop Item;      // one of these two is set
            public Piece Piece;
            public string Tool;        // for a piece: what you build it with
        }

        // One material of a way to make something, with the amount for each column.
        internal class Line { public Entry What; public int[] Amounts; }

        // One way to make something: a recipe, a building cost, or something a smelter, fire or barrel does.
        internal class Way
        {
            public string Station;            // raw name, or null for "by hand"
            public int[] Levels;              // station level for each column, null when it doesn't matter
            public string[] Columns;          // "Make", "Level 2"...
            public int Makes = 1;
            public bool AnyOne;               // any one of the materials is enough
            public string Note;
            public Recipe Recipe;             // set when you craft it, so the book can too
            public List<Line> Lines = new List<Line>();
        }

        // Something a smelter, cooking station or fermenter turns into something else.
        private class Change
        {
            public string Station;
            public ItemDrop From, To, Fuel;
            public int Makes = 1, FuelAmount;
            public string Note;
            public bool Brewed;
        }

        internal const int MaxColumns = 5;

        internal static readonly List<Entry> Entries = new List<Entry>();
        private static readonly Dictionary<string, Entry> ItemByRaw = new Dictionary<string, Entry>();
        private static readonly Dictionary<string, Entry> PieceByRaw = new Dictionary<string, Entry>();
        private static readonly Dictionary<string, Entry> ByShown = new Dictionary<string, Entry>();
        private static readonly List<Change> Changes = new List<Change>();
        private static readonly HashSet<Piece> PiecesSeen = new HashSet<Piece>();
        private static string _upgraderStation;

        // ---------------------------------------------------------------- reading the game's lists

        private static string _madeFor;

        // Reads the lists again when something about them changed: another world, another language, a mod that added items.
        internal static void Refresh()
        {
            ObjectDB db = ObjectDB.instance;
            if (db == null || ZNetScene.instance == null) return;
            string now = db.GetInstanceID() + "|" + db.m_items.Count + "|" + db.m_recipes.Count + "|" +
                ZNetScene.instance.GetInstanceID() + "|" + ZNetScene.instance.m_prefabs.Count + "|" +
                Localization.instance.GetSelectedLanguage() + "|" + IncludeBuilding.Value + "|" + HideItems.Value;
            if (now == _madeFor) return;
            Read(db, ZNetScene.instance.m_prefabs);
            _madeFor = now;
            Plugin.Log.LogInfo("RecipeBook: " + ItemByRaw.Count + " items, " + PieceByRaw.Count + " pieces, " +
                db.m_recipes.Count + " recipes, " + Changes.Count + " smelting and cooking steps.");
        }

        private static void Read(ObjectDB db, List<GameObject> prefabs)
        {
            Entries.Clear();
            ItemByRaw.Clear();
            PieceByRaw.Clear();
            ByShown.Clear();
            Changes.Clear();
            PiecesSeen.Clear();
            Dropped.Clear();
            _upgraderStation = null;

            var hidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in HideItems.Value.Split(',')) hidden.Add(name.Trim());
            _menuPlace = 0;

            // The item a recipe makes comes first: a few creature weapons share a name with the player's version.
            foreach (Recipe r in db.m_recipes) if (r != null && r.m_enabled) AddItem(r.m_item, hidden);
            hidden.UnionWith(OldLeftovers);
            foreach (GameObject go in db.m_items)
            {
                ItemDrop item = go != null ? go.GetComponent<ItemDrop>() : null;
                if (item != null && !NotForPlayers.Contains(Raw(item) ?? "")) AddItem(item, hidden);
            }

            if (IncludeBuilding.Value)
                foreach (GameObject go in db.m_items)
                {
                    ItemDrop tool = go != null ? go.GetComponent<ItemDrop>() : null;
                    PieceTable table = tool != null ? tool.m_itemData.m_shared.m_buildPieces : null;
                    if (table == null) continue;
                    foreach (GameObject p in table.m_pieces)
                        if (p != null) AddPiece(p.GetComponent<Piece>(), Shown(tool.m_itemData.m_shared.m_name), hidden);
                }

            foreach (GameObject go in prefabs) if (go != null) { AddChanges(go); AddDrops(go); }

            Entries.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            Sort(db);
        }

        private static void AddItem(ItemDrop item, HashSet<string> hidden)
        {
            if (item == null || item.m_itemData == null || item.m_itemData.m_shared == null) return;
            ItemDrop.ItemData.SharedData s = item.m_itemData.m_shared;
            if (s.m_itemType == ItemDrop.ItemData.ItemType.Customization) return;   // hair and beards are "items" too
            // Things without a picture are attacks of creatures and the like, never items you can hold.
            if (s.m_icons == null || s.m_icons.Length == 0 || s.m_icons[0] == null) return;
            if (string.IsNullOrEmpty(s.m_name) || ItemByRaw.ContainsKey(s.m_name) || hidden.Contains(item.name)) return;
            Entry e = NewEntry(s.m_name, s.m_description, item.name, s.m_icons[0]);
            if (e == null) return;
            e.Item = item;
            ItemByRaw[s.m_name] = e;
            ByShown[e.Search] = e;
        }

        private static int _menuPlace;

        private static void AddPiece(Piece piece, string tool, HashSet<string> hidden)
        {
            // No cost means it isn't a thing you build: repair, remove, levelling the ground.
            if (piece == null || !piece.m_enabled || piece.m_repairPiece || piece.m_removePiece || piece.m_icon == null) return;
            if (piece.m_resources == null || piece.m_resources.Length == 0) return;
            if (string.IsNullOrEmpty(piece.m_name) || hidden.Contains(piece.name)) return;
            if (!PiecesSeen.Add(piece)) return;   // in two tools' menus
            // The serving tray "builds" every meal and mead on the table. Those are in the book as food already.
            if (ItemByRaw.ContainsKey(piece.m_name) || piece.GetComponent<ItemDrop>() != null) return;
            Entry e = NewEntry(piece.m_name, piece.m_description, piece.name, piece.m_icon);
            if (e == null) return;
            e.Piece = piece;
            e.Tool = tool;
            e.MenuPlace = _menuPlace++;
            if (!PieceByRaw.ContainsKey(piece.m_name)) PieceByRaw[piece.m_name] = e;
            if (!ByShown.ContainsKey(e.Search)) ByShown[e.Search] = e;
        }

        private static Entry NewEntry(string raw, string text, string prefab, Sprite icon)
        {
            string name = Shown(raw);
            // "[item_x]" is what the game makes of a name that has no translation: unfinished items.
            if (name.Length == 0 || name[0] == '[') return null;
            var e = new Entry { Raw = raw, Name = name, Search = name.ToLowerInvariant(), Prefab = prefab, Icon = icon, Text = Shown(text) };
            Entries.Add(e);
            return e;
        }

        // What creatures leave behind.
        private static void AddDrops(GameObject go)
        {
            CharacterDrop drops = go.GetComponent<CharacterDrop>();
            if (drops == null || drops.m_drops == null) return;
            foreach (CharacterDrop.Drop d in drops.m_drops)
            {
                ItemDrop item = d != null && d.m_prefab != null ? d.m_prefab.GetComponent<ItemDrop>() : null;
                if (item != null) Dropped.Add(Raw(item));
            }
        }

        // Smelters, kilns, windmills, spinning wheels (all "Smelter"), fires and ovens, and the fermenter.
        private static void AddChanges(GameObject go)
        {
            CraftingStation station = go.GetComponent<CraftingStation>();
            if (station != null && station.m_upgrader && _upgraderStation == null) _upgraderStation = station.m_name;

            Smelter smelter = go.GetComponent<Smelter>();
            if (smelter != null)
                foreach (Smelter.ItemConversion c in smelter.m_conversion)
                {
                    bool fuel = smelter.m_fuelItem != null && smelter.m_maxFuel > 0 && smelter.m_fuelPerProduct > 0;
                    AddChange(new Change
                    {
                        Station = StationName(go, smelter.m_name), From = c.m_from, To = c.m_to,
                        Fuel = fuel ? smelter.m_fuelItem : null, FuelAmount = smelter.m_fuelPerProduct,
                        Note = "Takes " + Duration(smelter.m_secPerProduct) + "."
                    });
                }

            CookingStation cooking = go.GetComponent<CookingStation>();
            if (cooking != null)
                foreach (CookingStation.ItemConversion c in cooking.m_conversion)
                {
                    string note = "Takes " + Duration(c.m_cookTime) + ".";
                    if (cooking.m_useFuel && cooking.m_fuelItem != null)
                        note += " Burns " + Shown(cooking.m_fuelItem.m_itemData.m_shared.m_name) + ".";
                    else if (cooking.m_requireFire) note += " Needs a fire under it.";
                    AddChange(new Change { Station = StationName(go, cooking.m_name), From = c.m_from, To = c.m_to, Note = note });
                }

            Fermenter fermenter = go.GetComponent<Fermenter>();
            if (fermenter != null)
                foreach (Fermenter.ItemConversion c in fermenter.m_conversion)
                    AddChange(new Change
                    {
                        Station = StationName(go, fermenter.m_name), From = c.m_from, To = c.m_to, Makes = c.m_producedItems, Brewed = true,
                        Note = "Takes " + Duration(fermenter.m_fermentationDuration) + "."
                    });
        }

        private static void AddChange(Change c)
        {
            if (c.From == null || c.To == null) return;
            foreach (Change old in Changes)
                if (old.Station == c.Station && Raw(old.From) == Raw(c.From) && Raw(old.To) == Raw(c.To)) return;
            Changes.Add(c);
        }

        private static string StationName(GameObject go, string own)
        {
            Piece piece = go.GetComponent<Piece>();
            return piece != null && !string.IsNullOrEmpty(piece.m_name) ? piece.m_name : own;
        }

        // ---------------------------------------------------------------- asking

        private static string Raw(ItemDrop item) { return item != null ? item.m_itemData.m_shared.m_name : null; }

        private static Entry Of(ItemDrop item)
        {
            Entry e;
            return item != null && ItemByRaw.TryGetValue(Raw(item), out e) ? e : null;
        }

        // The page of a crafting station, so you can see how to build it. Null when it isn't something you build.
        internal static Entry StationEntry(string raw)
        {
            Entry e;
            return raw != null && PieceByRaw.TryGetValue(raw, out e) ? e : null;
        }

        private static readonly Regex Amount = new Regex(@"\s+x\d+$");

        // Finds an entry by the game's name or the shown name. "Wood Arrow x20" is the wood arrow.
        internal static Entry ByName(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            Entry e;
            if (ItemByRaw.TryGetValue(name, out e)) return e;
            string shown = Amount.Replace(Shown(name), "").Trim().ToLowerInvariant();
            return ByShown.TryGetValue(shown, out e) ? e : null;
        }

        // Every word you type has to be somewhere in the name.
        internal static List<Entry> Find(string typed, Group group)
        {
            string[] words = (typed ?? "").ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var found = new List<Entry>();
            foreach (Entry e in Entries)
            {
                if (group != Group.All && e.Group != group) continue;
                bool fits = true;
                foreach (string w in words) if (e.Search.IndexOf(w, StringComparison.Ordinal) < 0) { fits = false; break; }
                if (fits) found.Add(e);
            }
            // Nothing typed: section by section. Otherwise names that start with what you typed go first, then the rest, both
            // in alphabetical order.
            if (words.Length > 0)
            {
                var first = new List<Entry>();
                var rest = new List<Entry>();
                foreach (Entry e in found) (e.Search.StartsWith(words[0], StringComparison.Ordinal) ? first : rest).Add(e);
                first.AddRange(rest);
                return first;
            }
            found.Sort(BySection);
            return found;
        }

        // ---------------------------------------------------------------- how to make it

        internal static List<Way> WaysToMake(Entry e)
        {
            var ways = new List<Way>();
            if (e.Piece != null)
            {
                ways.Add(FromPiece(e));
                return ways;
            }
            foreach (Recipe r in ObjectDB.instance.m_recipes)
                if (r != null && r.m_enabled && r.m_item != null && Raw(r.m_item) == e.Raw) ways.Add(FromRecipe(r));
            foreach (Change c in Changes)
            {
                if (Raw(c.To) != e.Raw) continue;
                var way = new Way { Station = c.Station, Makes = c.Makes, Note = c.Note, Columns = new[] { "Needs" } };
                AddLine(way, c.From, new[] { 1 });
                AddLine(way, c.Fuel, new[] { c.FuelAmount });
                ways.Add(way);
            }
            return ways;
        }

        private static Way FromPiece(Entry e)
        {
            CraftingStation station = e.Piece.m_craftingStation;
            var way = new Way
            {
                Station = station != null ? station.m_name : null, Columns = new[] { "Needs" },
                Note = "Built with: " + e.Tool + (station != null ? ", near this station." : ".")
            };
            foreach (Piece.Requirement q in e.Piece.m_resources) if (q != null) AddLine(way, q.m_resItem, new[] { q.m_amount });
            return way;
        }

        // The first column is making it, the next ones are upgrading it. Piece.Requirement.GetAmount is what the game itself
        // asks for each level.
        private static Way FromRecipe(Recipe r)
        {
            int max = Mathf.Max(1, r.m_item.m_itemData.m_shared.m_maxQuality);
            // An item that can only be upgraded has no crafting cost to show.
            int first = r.m_noCraftOnlyUpgrade && max > 1 ? 2 : 1;
            int columns = Mathf.Min(max - first + 1, MaxColumns);
            CraftingStation station = r.GetRequiredStation(first);
            // Some simple things are made by hand, but upgrading them takes a station.
            CraftingStation better = station == null && columns > 1 ? r.GetRequiredStation(first + 1) : null;
            var way = new Way
            {
                Recipe = r, Station = station != null ? station.m_name : null, Makes = r.m_amount, AnyOne = r.m_requireOnlyOneIngredient,
                Columns = new string[columns], Levels = station != null || better != null ? new int[columns] : null
            };
            for (int i = 0; i < columns; i++)
            {
                way.Columns[i] = first + i == 1 ? (columns == 1 ? "Needs" : "Make") : "Level " + (first + i);
                // 0 = no station needed
                if (way.Levels != null) way.Levels[i] = r.GetRequiredStation(first + i) != null ? r.GetRequiredStationLevel(first + i) : 0;
            }

            var notes = new List<string>();
            if (better != null) notes.Add("Upgrades need: " + Shown(better.m_name) + ".");
            foreach (Piece.Requirement q in r.m_resources)
            {
                if (q == null) continue;
                if (q.m_upgraderResource)
                {
                    // The game's upgrade station: past the normal top level, for its own material.
                    Entry stone = Of(q.m_resItem);
                    if (stone != null)
                        notes.Add("Beyond level " + max + ": " + q.GetAmount(max + 1) + " " + stone.Name +
                            (_upgraderStation != null ? " at the " + Shown(_upgraderStation) : "") + ". It can fail.");
                    continue;
                }
                var amounts = new int[columns];
                for (int i = 0; i < columns; i++) amounts[i] = q.GetAmount(first + i);
                AddLine(way, q.m_resItem, amounts);
            }
            if (first + columns - 1 < max) notes.Insert(0, "It goes up to level " + max + ".");
            way.Note = string.Join(" ", notes.ToArray());
            return way;
        }

        private static void AddLine(Way way, ItemDrop item, int[] amounts)
        {
            if (item == null || Mathf.Max(amounts) <= 0) return;
            Entry e = Of(item);
            // A material the list leaves out (no picture, hidden in the config) still has to show in the cost.
            if (e == null) e = new Entry { Raw = Raw(item), Name = Shown(Raw(item)), Search = "", Prefab = item.name, Text = "" };
            way.Lines.Add(new Line { What = e, Amounts = amounts });
        }

        // ---------------------------------------------------------------- what it is used in

        internal static List<Entry> UsedIn(Entry e)
        {
            var found = new List<Entry>();
            var seen = new HashSet<Entry>();
            if (e.Item != null)
            {
                foreach (Recipe r in ObjectDB.instance.m_recipes)
                    if (r != null && r.m_enabled && Uses(r.m_resources, e.Raw)) Add(found, seen, Of(r.m_item));
                foreach (Change c in Changes)
                    if (Raw(c.From) == e.Raw || Raw(c.Fuel) == e.Raw) Add(found, seen, Of(c.To));
            }
            foreach (Entry p in Entries)
                if (p.Piece != null && e.Item != null && Uses(p.Piece.m_resources, e.Raw)) Add(found, seen, p);
            // A crafting station is "used in" everything you make at it.
            if (e.Piece != null)
            {
                foreach (Recipe r in ObjectDB.instance.m_recipes)
                    if (r != null && r.m_enabled && MadeAt(r, e.Raw))
                        Add(found, seen, Of(r.m_item));
                foreach (Change c in Changes) if (c.Station == e.Raw) Add(found, seen, Of(c.To));
                foreach (Entry p in Entries)
                    if (p.Piece != null && p.Piece.m_craftingStation != null && p.Piece.m_craftingStation.m_name == e.Raw)
                        Add(found, seen, p);
            }
            found.Sort(BySection);
            return found;
        }

        // Also true for the station that upgrades something you first make by hand, like a club.
        private static bool MadeAt(Recipe r, string station)
        {
            bool upgrades = r.m_item != null && r.m_item.m_itemData.m_shared.m_maxQuality > 1;
            CraftingStation s = r.GetRequiredStation(upgrades ? 2 : 1);
            return s != null && s.m_name == station;
        }

        private static void Add(List<Entry> list, HashSet<Entry> seen, Entry e) { if (e != null && seen.Add(e)) list.Add(e); }

        private static bool Uses(Piece.Requirement[] costs, string raw)
        {
            if (costs == null) return false;
            foreach (Piece.Requirement q in costs) if (q != null && q.m_resItem != null && Raw(q.m_resItem) == raw) return true;
            return false;
        }

        // ---------------------------------------------------------------- what you have

        private static readonly Dictionary<string, int> Have = new Dictionary<string, int>();
        private static readonly Func<Container, long, bool> MayUse =
            AccessTools.MethodDelegate<Func<Container, long, bool>>(AccessTools.Method(typeof(Container), "CheckAccess", new[] { typeof(long) }));

        // Counts your bag and the chests around you once, for all materials on the page.
        internal static void CountAll()
        {
            Have.Clear();
            Player player = Player.m_localPlayer;
            if (player == null) return;
            CountIn(player.GetInventory());
            if (!CountChests.Value) return;
            foreach (Container c in ChestHelper.PlayerChestsNear(player.transform.position, ChestRange.Value))
            {
                // Not other people's locked chests.
                if (!MayUse(c, player.GetPlayerID())) continue;
                if (c.m_checkGuardStone && !PrivateArea.CheckAccess(c.transform.position, 0f, false)) continue;
                CountIn(c.GetInventory());
            }
        }

        private static void CountIn(Inventory inventory)
        {
            if (inventory == null) return;
            foreach (ItemDrop.ItemData item in inventory.GetAllItems())
            {
                int n;
                Have.TryGetValue(item.m_shared.m_name, out n);
                Have[item.m_shared.m_name] = n + item.m_stack;
            }
        }

        internal static int CountOf(Entry e)
        {
            int n;
            return e.Raw != null && Have.TryGetValue(e.Raw, out n) ? n : 0;
        }

        // ---------------------------------------------------------------- words

        internal static string Shown(string raw)
        {
            return string.IsNullOrEmpty(raw) ? "" : Localization.instance.Localize(raw).Trim();
        }

        private static string Duration(float seconds)
        {
            int s = Mathf.RoundToInt(seconds);
            if (s < 60) return s + " seconds";
            return s % 60 == 0 ? s / 60 + (s == 60 ? " minute" : " minutes") : s / 60 + " min " + s % 60 + " s";
        }
    }
}
