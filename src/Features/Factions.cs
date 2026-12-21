using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: creature factions, or who fights whom.
    //
    // In the normal game every creature has one of a few fixed factions (ForestMonsters, Undead, AnimalsVeg...)
    // and a fixed list says which factions fight each other. This feature lets you change that:
    //  - KindsKeepToOwn (on by default): every kind of creature is its own faction. Wolves stay with wolves,
    //    greydwarfs with greydwarfs, and they leave other kinds alone unless one hits them (then they fight back
    //    for FightBackSeconds).
    //  - HateEveryone: kinds that attack every other creature (trolls, bears, bats and deathsquitos by default).
    //  - The factions file (BepInEx\config\TheGodsForgotten.Factions.txt) lets you make your own factions, put
    //    creatures in them, and say who each faction counts as friend, enemy or neutral. See Factions.File.cs.
    //
    // How it works in the game:
    //  1. One game function decides if two creatures are enemies: BaseAI.IsEnemy(a, b). Monsters use it to pick
    //     who to hunt, animals to pick who to run from, and attacks, arrows and area damage use it to skip friends.
    //  2. We run our own check at the start of BaseAI.IsEnemy. Players, tamed animals, angry Dverger, packs (the
    //     game's "group") and bosses are left to the game's own rules, so fighting the player works exactly as before.
    //     For two ordinary creatures we decide with the factions instead.
    //  3. Neutral creatures only fight back: when a creature is hit (BaseAI.OnDamaged) we remember who hit it,
    //     and for FightBackSeconds the two count as enemies.
    //  4. When a creature spawns (Character.Awake) we look up its kind and faction once and keep the answer on
    //     the creature, so the check above stays cheap. A faction's ActsLike setting also changes the creature's
    //     game faction, which the rest of the game uses (battle music, "can't rest, enemies nearby").
    //
    // Multiplayer: a creature's brain runs on the computer of the player nearest to it, so everyone should have
    // the same settings and factions file.
    [Feature(320)]
    internal static partial class Factions
    {
        private const string Section = "Factions";

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<bool> KindsKeepToOwn;
        internal static ConfigEntry<string> HateEveryone;
        internal static ConfigEntry<float> FightBackSeconds;
        internal static ConfigEntry<string> FactionsFile;
        internal static ConfigEntry<string> Families;
        internal static ConfigEntry<bool> StrayHits;
        internal static ConfigEntry<float> GrudgeRange;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Change how creatures treat each other: every kind keeps to its own, some kinds hate everyone, and you can " +
                "make your own factions in the factions file. Players and tamed animals are not affected.");
            KindsKeepToOwn = config.Bind(Section, "KindsKeepToOwn", true,
                "Every kind of creature is its own faction: it sticks with its own kind and leaves other kinds alone, unless " +
                "they hit it. Off = creatures not in the factions file use the game's normal factions.");
            HateEveryone = config.Bind(Section, "HateEveryone", "Troll, Bjorn, Unbjorn, Bat, Deathsquito",
                "Creatures (spawn names, comma separated) that attack every other creature. A creature listed in the " +
                "factions file follows the file instead. Use 'tgf_factions' in the console to see the names of creatures near you.");
            FightBackSeconds = config.Bind(Section, "FightBackSeconds", 30f, new ConfigDescription(
                "How long a neutral creature stays angry at a creature that hit it, in seconds.",
                new AcceptableValueRange<float>(0f, 600f)));
            Families = config.Bind(Section, "Families",
                "Greydwarf, Skeleton, Draugr, Goblin, Seeker, Dverger, Blob, Fenring, Charred, Wolf, Lox, Boar, Serpent, " +
                "Tick, Gjall, Hatchling, Ulv, Asksvin, Volture, Morgen, Fallen",
                "Families of creatures that count as one kind: every creature whose spawn name starts with one of these names " +
                "belongs to it (Greydwarf_Elite and Greydwarf_Shaman are greydwarfs, GoblinBrute is a goblin). Any other " +
                "creature's kind is its spawn name up to the first '_' (Wolf_cub is a wolf). Works for modded creatures too.");
            StrayHits = config.Bind(Section, "StrayHits", true,
                "A swing, arrow or blast aimed at someone else also hits neutral creatures in the way (a greydwarf swinging " +
                "at you can hit a boar). Off = it passes through them, like in the normal game.");
            GrudgeRange = config.Bind(Section, "GrudgeRange", 30f, new ConfigDescription(
                "When a creature is hit by another kind, every creature of its faction within this many metres turns on the " +
                "attacker's faction for FightBackSeconds (hit a boar and the boars nearby go after the greydwarfs). 0 = only " +
                "the creature that was hit fights back.", new AcceptableValueRange<float>(0f, 200f)));
            FactionsFile = config.Bind(Section, "FactionsFile", "TheGodsForgotten.Factions.txt",
                "Your factions file, in BepInEx\\config. It is made with examples (switched off) the first time. " +
                "Type 'tgf_factions reload' in the console after editing it.");

            if (!Enabled.Value) return;

            KindsKeepToOwn.SettingChanged += (s, a) => Reload();
            HateEveryone.SettingChanged += (s, a) => Reload();
            FactionsFile.SettingChanged += (s, a) => Reload();
            Families.SettingChanged += (s, a) => Reload();
            LoadRules();

            Plugin.Harmony.PatchAll(typeof(EnemyPatch));
            Plugin.Harmony.PatchAll(typeof(SpawnPatch));
            Plugin.Harmony.PatchAll(typeof(HitPatch));
            Plugin.Harmony.PatchAll(typeof(CommandPatch));
            Plugin.Harmony.PatchAll(typeof(StrayHitPatch));
        }

        // ---------------------------------------------------------------- what we know about each creature

        private enum Rel { None, Friend, Neutral, Enemy }

        private class Info
        {
            public int Generation;                    // rules version this was worked out for
            public string Spawn;                       // spawn name, lower case ("greydwarf_elite")
            public string KindShown;                   // spawn name as the game writes it ("Greydwarf_Elite")
            public string Kind;                        // family, lower case ("greydwarf")
            public string FamilyShown;                 // family as written ("Greydwarf")
            public Character.Faction Original;         // the game's own faction for this creature
            public string Faction;                     // our faction name, lower case
            public string FactionShown;
            public Def Def;                            // faction rules, or null
            public readonly List<Hit> Hits = new List<Hit>(4);
        }

        private struct Hit
        {
            public Character By;
            public float Time;
        }

        // Kept beside each creature without touching the game's objects; dropped when the creature goes away.
        private static readonly ConditionalWeakTable<Character, Info> _info = new ConditionalWeakTable<Character, Info>();
        private static int _generation = 1;

        private static Info GetInfo(Character c)
        {
            Info info;
            if (!_info.TryGetValue(c, out info))
            {
                info = new Info { Original = c.m_faction, KindShown = Utils.GetPrefabName(c.gameObject) };
                info.Spawn = info.KindShown.ToLowerInvariant();
                _info.Add(c, info);
            }
            if (info.Generation != _generation) Assign(c, info);
            return info;
        }

        // Works out the creature's faction from the current rules, and sets its game faction (ActsLike).
        private static void Assign(Character c, Info info)
        {
            info.Generation = _generation;
            info.FamilyShown = FamilyOf(info.KindShown);
            info.Kind = info.FamilyShown.ToLowerInvariant();
            Def def = FindDef(info.Spawn, info.Kind, info.Original);
            info.Def = def;
            if (def != null && def.IsCustom)
            {
                info.Faction = def.Key;
                info.FactionShown = def.Name;
            }
            else if (KindsKeepToOwn.Value)
            {
                info.Faction = info.Kind;
                info.FactionShown = info.FamilyShown;
            }
            else
            {
                info.Faction = info.Original.ToString().ToLowerInvariant();
                info.FactionShown = info.Original.ToString();
            }
            Character.Faction game = def != null && def.ActsLike.HasValue ? def.ActsLike.Value : info.Original;
            if (c.m_faction != game) c.m_faction = game;
        }

        // A creature's family: the longest name in Families its spawn name starts with, else the spawn name up to
        // the first '_'. "Greydwarf_Shaman" -> "Greydwarf", "GoblinBrute" -> "Goblin", "Wolf_cub" -> "Wolf".
        private static string FamilyOf(string spawn)
        {
            string best = null;
            foreach (string f in _families)
                if (spawn.StartsWith(f, StringComparison.OrdinalIgnoreCase) && (best == null || f.Length > best.Length)) best = f;
            if (best != null) return best;
            int cut = spawn.IndexOf('_');
            return cut > 0 ? spawn.Substring(0, cut) : spawn;
        }

        // Creatures we leave to the game: players, their summons, training dummies and bosses.
        private static bool LeftToGame(Character c, Info info)
        {
            if (c.IsPlayer()) return true;
            Character.Faction f = info.Original;
            return f == Character.Faction.Players || f == Character.Faction.PlayerSpawned ||
                   f == Character.Faction.TrainingDummy || f == Character.Faction.Boss;
        }

        // ---------------------------------------------------------------- deciding friend or enemy

        // true = we decided (answer in enemy), false = let the game decide.
        private static bool Decide(Character a, Character b, out bool enemy)
        {
            enemy = false;
            if (a == null || b == null || a == b) return false;
            if (a.IsPlayer() || b.IsPlayer()) return false;
            string group = a.GetGroup();
            if (group.Length > 0 && group == b.GetGroup()) return false;   // packs: the game says friends
            if (a.IsTamed() || b.IsTamed()) return false;
            BaseAI aiA = a.GetBaseAI(), aiB = b.GetBaseAI();
            if ((aiA != null && aiA.IsAggravated()) || (aiB != null && aiB.IsAggravated())) return false;

            Info ia = GetInfo(a), ib = GetInfo(b);
            if (LeftToGame(a, ia) || LeftToGame(b, ib)) return false;

            Rel rel = Relation(ia, ib);
            switch (rel)
            {
                case Rel.Friend: enemy = false; return true;
                case Rel.Enemy: enemy = true; return true;
                case Rel.Neutral:
                    enemy = (_hitCheck > 0 && StrayHits.Value)          // a blow in flight: let it land
                            || RecentlyFought(ia, b) || RecentlyFought(ib, a)
                            || HasGrudge(ia, ib, a);
                    return true;
                default: return false;
            }
        }

        private static Rel Relation(Info a, Info b)
        {
            if (string.Equals(a.Faction, b.Faction, StringComparison.Ordinal)) return Rel.Friend;
            Rel ra = a.Def != null ? a.Def.RuleFor(b) : Rel.None;
            Rel rb = b.Def != null ? b.Def.RuleFor(a) : Rel.None;
            if (ra == Rel.Enemy || rb == Rel.Enemy) return Rel.Enemy;        // one side wants a fight: it's a fight
            if (ra == Rel.Friend || rb == Rel.Friend) return Rel.Friend;
            if (ra == Rel.Neutral || rb == Rel.Neutral) return Rel.Neutral;
            return KindsKeepToOwn.Value ? Rel.Neutral : Rel.None;
        }

        private static bool RecentlyFought(Info victim, Character attacker)
        {
            float limit = Time.time - FightBackSeconds.Value;
            for (int i = 0; i < victim.Hits.Count; i++)
                if (victim.Hits[i].By == attacker && victim.Hits[i].Time >= limit) return true;
            return false;
        }

        private static void RememberHit(Character victim, Character attacker)
        {
            if (victim == null || attacker == null || victim == attacker || victim.IsPlayer()) return;
            List<Hit> hits = GetInfo(victim).Hits;
            for (int i = 0; i < hits.Count; i++)
            {
                if (hits[i].By == attacker) { hits[i] = new Hit { By = attacker, Time = Time.time }; return; }
            }
            if (hits.Count >= 4) hits.RemoveAt(0);   // only the last few attackers matter
            hits.Add(new Hit { By = attacker, Time = Time.time });
            AddGrudge(victim, attacker);
        }

        // ---------------------------------------------------------------- grudges between factions

        // "The boars near here are angry at the greydwarfs": one faction against another, around a spot, for a while.
        private struct Grudge
        {
            public string Victims;
            public string Attackers;
            public Vector3 Where;
            public float Time;
        }

        private static readonly List<Grudge> _grudges = new List<Grudge>();

        private static void AddGrudge(Character victim, Character attacker)
        {
            if (GrudgeRange.Value <= 0f || attacker.IsPlayer() || attacker.IsTamed()) return;
            Info iv = GetInfo(victim), ia = GetInfo(attacker);
            if (LeftToGame(victim, iv) || LeftToGame(attacker, ia)) return;
            if (string.Equals(iv.Faction, ia.Faction, StringComparison.Ordinal)) return;   // a stray hit among friends

            float now = Time.time, limit = now - FightBackSeconds.Value;
            _grudges.RemoveAll(g => g.Time < limit);
            for (int i = 0; i < _grudges.Count; i++)
            {
                Grudge g = _grudges[i];
                if (g.Victims == iv.Faction && g.Attackers == ia.Faction &&
                    (g.Where - victim.transform.position).sqrMagnitude < GrudgeRange.Value * GrudgeRange.Value * 0.25f)
                {
                    g.Time = now;                              // same fight, nearby: keep it going
                    g.Where = victim.transform.position;
                    _grudges[i] = g;
                    return;
                }
            }
            if (_grudges.Count >= 32) _grudges.RemoveAt(0);
            _grudges.Add(new Grudge { Victims = iv.Faction, Attackers = ia.Faction, Where = victim.transform.position, Time = now });
        }

        // Do a's and b's factions have a fresh grudge (either way round) near creature c?
        private static bool HasGrudge(Info a, Info b, Character c)
        {
            if (_grudges.Count == 0) return false;
            float limit = Time.time - FightBackSeconds.Value;
            float range2 = GrudgeRange.Value * GrudgeRange.Value;
            Vector3 pos = c.transform.position;
            for (int i = 0; i < _grudges.Count; i++)
            {
                Grudge g = _grudges[i];
                if (g.Time < limit) continue;
                bool pair = (g.Victims == a.Faction && g.Attackers == b.Faction) ||
                            (g.Victims == b.Faction && g.Attackers == a.Faction);
                if (pair && (g.Where - pos).sqrMagnitude <= range2) return true;
            }
            return false;
        }

        // ---------------------------------------------------------------- patches

        [HarmonyPatch]
        private static class EnemyPatch
        {
            // BaseAI.IsEnemy(a, b): the game's one "are these two enemies?" check.
            [HarmonyPatch(typeof(BaseAI), nameof(BaseAI.IsEnemy), new[] { typeof(Character), typeof(Character) })]
            [HarmonyPrefix]
            private static bool BeforeIsEnemy(Character a, Character b, ref bool __result)
            {
                bool enemy;
                if (!Decide(a, b, out enemy)) return true;   // run the game's own check
                __result = enemy;
                return false;
            }
        }

        [HarmonyPatch]
        private static class SpawnPatch
        {
            // Character.Awake: a creature has just been made. Set its faction right away (ActsLike changes its
            // game faction, which other game code reads before any fight).
            [HarmonyPatch(typeof(Character), "Awake")]
            [HarmonyPostfix]
            private static void AfterAwake(Character __instance)
            {
                if (__instance.IsPlayer()) return;
                try { GetInfo(__instance); }
                catch (Exception ex) { Plugin.Log.LogWarning("Factions: could not set up " + __instance.name + ": " + ex.Message); }
            }
        }

        [HarmonyPatch]
        private static class HitPatch
        {
            // BaseAI.OnDamaged runs on the computer that controls the creature whenever it takes damage.
            [HarmonyPatch(typeof(BaseAI), "OnDamaged")]
            [HarmonyPostfix]
            private static void AfterDamaged(BaseAI __instance, Character attacker)
            {
                Character me = __instance.GetComponent<Character>();
                RememberHit(me, attacker);
            }
        }

        // While the game is working out what a swing, arrow or blast hits, IsEnemy is asked "may this hit that
        // creature?". During those moments a neutral creature counts as fair game, so a blow aimed at you can land
        // on a boar in the way (and then the boar fights back).
        private static int _hitCheck;

        [HarmonyPatch]
        private static class StrayHitPatch
        {
            // The game functions that decide what a blow hits: melee swings, area swings, arrows and blasts.
            private static IEnumerable<System.Reflection.MethodBase> TargetMethods()
            {
                yield return AccessTools.Method(typeof(Attack), "DoMeleeAttack");
                yield return AccessTools.Method(typeof(Attack), "DoAreaAttack");
                yield return AccessTools.Method(typeof(Projectile), "OnHit");
                yield return AccessTools.Method(typeof(Projectile), "IsValidTarget");
                yield return AccessTools.Method(typeof(Projectile), "DoAOE");
                yield return AccessTools.Method(typeof(Aoe), "ShouldHit");
            }

            private static void Prefix() { _hitCheck++; }

            // A finalizer runs after the function even if the game's code fails, so the count never gets stuck.
            private static Exception Finalizer(Exception __exception)
            {
                if (_hitCheck > 0) _hitCheck--;
                return __exception;
            }
        }

        // ---------------------------------------------------------------- reloading

        // Re-read settings and file, and re-sort every creature already in the world.
        internal static string Reload()
        {
            string msg = LoadRules();
            _generation++;
            foreach (Character c in Character.GetAllCharacters())
                if (c != null && !c.IsPlayer()) GetInfo(c);
            return msg;
        }

        // ---------------------------------------------------------------- console command

        [HarmonyPatch]
        private static class CommandPatch
        {
            [HarmonyPatch(typeof(Terminal), "InitTerminal")]
            [HarmonyPostfix]
            private static void AddCommand()
            {
                new Terminal.ConsoleCommand("tgf_factions",
                    "[near|reload|list] The Gods Forgotten factions: creatures near you and their factions, re-read the factions file, or list the factions",
                    RunCommand);
            }
        }

        private static void RunCommand(Terminal.ConsoleEventArgs args)
        {
            string sub = args.Length > 1 ? args[1].ToLowerInvariant() : "near";
            Terminal t = args.Context;
            switch (sub)
            {
                case "reload":
                    t.AddString(Reload());
                    break;
                case "list":
                    t.AddString(ListRules());
                    break;
                default:
                    t.AddString(Nearby());
                    break;
            }
        }

        private static string Nearby()
        {
            Player p = Player.m_localPlayer;
            if (p == null) return "Factions: no player.";
            var sb = new StringBuilder("Creatures within 40 m (spawn name (family): faction, game faction):");
            int n = 0;
            foreach (Character c in Character.GetAllCharacters())
            {
                if (c == null || c.IsPlayer()) continue;
                if (Vector3.Distance(c.transform.position, p.transform.position) > 40f) continue;
                Info i = GetInfo(c);
                sb.Append("\n  ").Append(i.KindShown);
                if (!string.Equals(i.FamilyShown, i.KindShown, StringComparison.OrdinalIgnoreCase))
                    sb.Append(" (").Append(i.FamilyShown).Append(")");
                sb.Append(": ");
                if (LeftToGame(c, i)) sb.Append("game rules (").Append(c.m_faction).Append(")");
                else if (c.IsTamed()) sb.Append("tamed, game rules");
                else sb.Append(i.FactionShown).Append(", ").Append(c.m_faction);
                if (++n >= 25) { sb.Append("\n  ..."); break; }
            }
            if (n == 0) sb.Append("\n  none");
            return sb.ToString();
        }
    }
}
