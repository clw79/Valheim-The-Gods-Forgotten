using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace TheGodsForgotten
{
    // Factions, part 2: the factions file.
    //
    // The file is plain text in BepInEx\config (TheGodsForgotten.Factions.txt by default). Each block is a faction:
    //
    //   [Faction: Forgotten]
    //   Members  = Draugr, Draugr_Elite, Skeleton, Ghost   <- creatures in this faction (spawn names)
    //   Friends  = Demon                                   <- never fight these
    //   Enemies  = AnimalsVeg, Troll                       <- always fight these
    //   Neutral  = all                                     <- leave alone unless hit
    //   ActsLike = Undead                                  <- the game faction they count as elsewhere
    //
    // Names in Friends/Enemies/Neutral can be one of your factions, a creature's spawn name, a game faction
    // (ForestMonsters, Undead...) or "all". The most exact name wins (a spawn name or faction before "all").
    // A block with no Members gives rules to a creature kind or a game faction with that name instead, for
    // example [Faction: Greydwarf] with Enemies = Neck makes greydwarfs (every variant) hunt necks.
    // If either side of a pair says Enemy they fight; otherwise Friend beats Neutral.
    internal static partial class Factions
    {
        private class Def
        {
            public string Name;
            public string Key;                       // lower case name
            public bool IsCustom;                    // has Members: creatures take this faction's name
            public Character.Faction? ActsLike;
            public readonly HashSet<string> Friends = new HashSet<string>(StringComparer.Ordinal);
            public readonly HashSet<string> Enemies = new HashSet<string>(StringComparer.Ordinal);
            public readonly HashSet<string> Neutral = new HashSet<string>(StringComparer.Ordinal);

            public Rel RuleFor(Info other)
            {
                Rel r = Match(other.Faction);
                if (r == Rel.None) r = Match(other.Spawn);
                if (r == Rel.None) r = Match(other.Kind);
                if (r == Rel.None) r = Match(GameName(other.Original));
                if (r == Rel.None) r = Match(All);
                return r;
            }

            private Rel Match(string name)
            {
                if (Enemies.Contains(name)) return Rel.Enemy;
                if (Friends.Contains(name)) return Rel.Friend;
                if (Neutral.Contains(name)) return Rel.Neutral;
                return Rel.None;
            }
        }

        private const string All = "*";

        private static readonly Dictionary<string, Def> _byName = new Dictionary<string, Def>(StringComparer.Ordinal);
        private static readonly Dictionary<string, Def> _memberOf = new Dictionary<string, Def>(StringComparer.Ordinal);
        private static readonly Dictionary<Character.Faction, string> _gameNames = new Dictionary<Character.Faction, string>();
        private static readonly Def _hatesAll = MakeHatesAll();
        private static readonly List<string> _families = new List<string>();
        private static readonly HashSet<string> _haters = new HashSet<string>(StringComparer.Ordinal);

        private static Def MakeHatesAll()
        {
            var d = new Def { Name = "hates everyone", Key = "hates everyone" };
            d.Enemies.Add(All);
            return d;
        }

        private static string GameName(Character.Faction f)
        {
            string s;
            if (!_gameNames.TryGetValue(f, out s)) { s = f.ToString().ToLowerInvariant(); _gameNames[f] = s; }
            return s;
        }

        // The exact spawn name is checked before the family, so one variant can be treated differently.
        private static Def FindDef(string spawn, string kind, Character.Faction original)
        {
            Def d;
            if (_memberOf.TryGetValue(spawn, out d)) return d;
            if (_byName.TryGetValue(spawn, out d) && !d.IsCustom) return d;
            if (_haters.Contains(spawn)) return _hatesAll;
            if (_memberOf.TryGetValue(kind, out d)) return d;
            if (_byName.TryGetValue(kind, out d) && !d.IsCustom) return d;
            if (_haters.Contains(kind)) return _hatesAll;
            if (_byName.TryGetValue(GameName(original), out d) && !d.IsCustom) return d;
            return null;
        }

        private static string FilePath()
        {
            string name = (FactionsFile.Value ?? "").Trim();
            if (name.Length == 0) name = "TheGodsForgotten.Factions.txt";
            return Path.Combine(BepInEx.Paths.ConfigPath, name);
        }

        // Reads HateEveryone and the factions file. Returns a short message for the console.
        private static string LoadRules()
        {
            _byName.Clear();
            _memberOf.Clear();
            _haters.Clear();
            _families.Clear();
            foreach (string part in (Families.Value ?? "").Split(','))
                if (part.Trim().Length > 0) _families.Add(part.Trim());
            foreach (string n in SplitNames(HateEveryone.Value)) _haters.Add(n);

            string path = FilePath();
            try
            {
                if (!File.Exists(path)) File.WriteAllText(path, ExampleFile);
                int warnings = Parse(File.ReadAllLines(path));
                string msg = "Factions: read " + _byName.Count + " faction(s) from " + Path.GetFileName(path) +
                             (warnings > 0 ? ", " + warnings + " line(s) not understood (see the log)." : ".");
                Plugin.Log.LogInfo(msg);
                return msg;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("Factions: could not read " + path + ": " + ex.Message);
                return "Factions: could not read " + path + ": " + ex.Message;
            }
        }

        private static int Parse(string[] lines)
        {
            int warnings = 0;
            Def cur = null;
            for (int n = 0; n < lines.Length; n++)
            {
                string line = lines[n].Trim();
                if (line.Length == 0 || line.StartsWith("#") || line.StartsWith("//")) continue;

                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    string name = line.Substring(1, line.Length - 2).Trim();
                    int colon = name.IndexOf(':');
                    if (colon >= 0) name = name.Substring(colon + 1).Trim();
                    if (name.Length == 0) { Warn(n, "faction with no name"); warnings++; cur = null; continue; }
                    string key = name.ToLowerInvariant();
                    if (!_byName.TryGetValue(key, out cur))
                    {
                        cur = new Def { Name = name, Key = key };
                        _byName[key] = cur;
                        Character.Faction game;
                        if (TryGameFaction(name, out game)) cur.ActsLike = game;   // moving creatures into a game faction
                    }
                    continue;
                }

                int eq = line.IndexOf('=');
                if (cur == null || eq < 0) { Warn(n, "not inside a [Faction: Name] block, or no '='"); warnings++; continue; }
                string field = line.Substring(0, eq).Trim().ToLowerInvariant();
                string value = line.Substring(eq + 1).Trim();
                switch (field)
                {
                    case "members":
                        foreach (string m in SplitNames(value))
                        {
                            if (_memberOf.ContainsKey(m)) { Warn(n, m + " is already in faction " + _memberOf[m].Name); warnings++; continue; }
                            _memberOf[m] = cur;
                            cur.IsCustom = true;
                        }
                        break;
                    case "friends": foreach (string m in SplitNames(value)) cur.Friends.Add(m); break;
                    case "enemies": foreach (string m in SplitNames(value)) cur.Enemies.Add(m); break;
                    case "neutral": foreach (string m in SplitNames(value)) cur.Neutral.Add(m); break;
                    case "actslike":
                        Character.Faction f;
                        if (TryGameFaction(value, out f)) cur.ActsLike = f;
                        else { Warn(n, "'" + value + "' is not a game faction"); warnings++; }
                        break;
                    default:
                        Warn(n, "unknown setting '" + field + "'");
                        warnings++;
                        break;
                }
            }
            return warnings;
        }

        private static bool TryGameFaction(string name, out Character.Faction f)
        {
            foreach (Character.Faction v in Enum.GetValues(typeof(Character.Faction)))
            {
                if (string.Equals(v.ToString(), name.Trim(), StringComparison.OrdinalIgnoreCase)) { f = v; return true; }
            }
            f = Character.Faction.AnimalsVeg;
            return false;
        }

        private static IEnumerable<string> SplitNames(string text)
        {
            foreach (string part in (text ?? "").Split(','))
            {
                string s = part.Trim().ToLowerInvariant();
                if (s.Length == 0) continue;
                if (s == "all" || s == "everyone" || s == "*") s = All;
                yield return s;
            }
        }

        private static void Warn(int line, string what)
        {
            Plugin.Log.LogWarning("Factions file, line " + (line + 1) + ": " + what);
        }

        private static string ListRules()
        {
            var sb = new StringBuilder();
            sb.Append("Kinds keep to their own: ").Append(KindsKeepToOwn.Value ? "yes" : "no");
            sb.Append("\nHate everyone: ").Append(_haters.Count == 0 ? "nobody" : string.Join(", ", new List<string>(_haters).ToArray()));
            if (_byName.Count == 0) sb.Append("\nNo factions in the file.");
            foreach (Def d in _byName.Values)
            {
                sb.Append("\n[").Append(d.Name).Append("]");
                var members = new List<string>();
                foreach (var kv in _memberOf) if (kv.Value == d) members.Add(kv.Key);
                if (members.Count > 0) sb.Append(" members: ").Append(string.Join(", ", members.ToArray()));
                if (d.Friends.Count > 0) sb.Append(" | friends: ").Append(string.Join(", ", new List<string>(d.Friends).ToArray()));
                if (d.Enemies.Count > 0) sb.Append(" | enemies: ").Append(string.Join(", ", new List<string>(d.Enemies).ToArray()));
                if (d.Neutral.Count > 0) sb.Append(" | neutral: ").Append(string.Join(", ", new List<string>(d.Neutral).ToArray()));
                if (d.ActsLike.HasValue) sb.Append(" | acts like ").Append(d.ActsLike.Value);
            }
            return sb.ToString();
        }

        private const string ExampleFile =
@"# The Gods Forgotten: creature factions
#
# Each block below is a faction. Lines starting with # are notes and are ignored.
# Remove the # in front of a block's lines to switch it on, then type 'tgf_factions reload' in the console
# (F5) or restart the game. 'tgf_factions' shows the spawn names and factions of creatures near you.
#
#   [Faction: Name]
#   Members  = spawn names or families of the creatures in this faction, comma separated
#              (a family, such as Greydwarf, takes in every variant: Greydwarf_Elite, Greydwarf_Shaman...)
#   Friends  = never fight these
#   Enemies  = always fight these
#   Neutral  = leave these alone unless they hit first
#   ActsLike = the game faction they count as for everything else (battle music, resting):
#              ForestMonsters, Undead, Demon, MountainMonsters, SeaMonsters, PlainsMonsters,
#              MistlandsMonsters, DeepNorth, AnimalsVeg, Dverger
#
# Names in Friends, Enemies and Neutral can be one of your factions, a spawn name, a game faction or 'all'.
# The most exact name wins, so 'Enemies = all' plus 'Friends = Demon' means 'fights everyone except demons'.
# If either side of a pair says Enemy they fight. Anything not mentioned keeps to its own kind
# (KindsKeepToOwn in the main config), and players and tamed animals always follow the game's rules.
#
# A block with no Members gives rules to the creature kind or game faction it is named after.

# The dead of the forgotten gods stand together and hunt the living.
#[Faction: Forgotten]
#Members  = Draugr, Skeleton, Ghost, Wraith
#Friends  = Demon
#Enemies  = AnimalsVeg, Greydwarf
#ActsLike = Undead

# The forest folk look after each other and drive off the dead.
#[Faction: Forest]
#Members  = Greydwarf, Greyling
#Enemies  = Forgotten

# Move one creature into a game faction (here bats join the Undead for music and resting checks).
#[Faction: Undead]
#Members  = Bat

# Rules for a single family: necks hunt boars (and boars fight back).
#[Faction: Neck]
#Enemies  = Boar
";
    }
}
