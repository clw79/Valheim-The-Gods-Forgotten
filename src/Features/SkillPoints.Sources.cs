using System;
using System.Collections.Generic;
using System.Text;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Skill points, part 2: what gives experience.
    //
    //  - Practice: every time the game would have raised a skill (a hit, a chop, a block, a second of running), you get a
    //    little experience instead. That covers everything the game counts as a skill, also from other mods.
    //  - Kills: more for creatures with more health and more stars. Everyone who hit it gets it.
    //  - First times: a new item, a new land, the first time you make or build something, a boss's first defeat.
    //  - Exploring: uncovering the map, on foot or by ship.
    //
    // Doing one and the same thing over and over gives less and less (see Tired), and it recovers with time. First times and
    // map pieces can only be earned once anyway, so nothing is gained by building and breaking the same wall. The lists of
    // first times start empty, also for a character you already had: its next Club and its next Eikthyr count as the first.
    internal static partial class SkillPoints
    {
        private const string MadeKey = "TGF.SkillPoints.Made";       // things made and built at least once, "name;name;..."
        private const string BossKey = "TGF.SkillPoints.Bosses";     // bosses defeated at least once

        internal static ConfigEntry<float> PracticeXp, MovementXp, KillXp, KillXpMax, StarBonus, BossXp, FirstBossXp;
        internal static ConfigEntry<float> NewItemXp, NewBiomeXp, FirstCraftXp, FirstBuildXp, ExploreXp;
        internal static ConfigEntry<float> TiredAfterPractice, TiredAfterKills, RestMinutes, ShowXpFrom;
        internal static ConfigEntry<string> MovementSkills;

        private static void BindSources(ConfigFile config)
        {
            PracticeXp = BindXp(config, "Practice", 0.5f, "Each hit, chop, block, craft, repair, harvest and anything else that raised a skill in the normal game.");
            MovementXp = BindXp(config, "Movement", 0.05f, "The same for the skills in MovementSkills, which the game counts all the time while you move.");
            MovementSkills = config.Bind(Section + ".Experience", "MovementSkills", "Run, Jump, Sneak, Swim, Ride",
                "Skills that give Movement instead of Practice.");
            KillXp = BindXp(config, "Kill", 0.75f, "Killing a creature: this times the square root of its health. A Greyling gives 3, a Troll 18.");
            KillXpMax = BindXp(config, "KillMax", 25f, "The most a creature without stars can give.");
            StarBonus = config.Bind(Section + ".Experience", "StarBonusPercent", 50f, new ConfigDescription(
                "How much more each star on a creature gives, in %.", new AcceptableValueRange<float>(0f, 500f)));
            BossXp = BindXp(config, "Boss", 50f, "Defeating a boss, every time.");
            FirstBossXp = BindXp(config, "FirstBoss", 150f, "The first time you defeat each boss, on top of Boss.");
            NewItemXp = BindXp(config, "NewItem", 8f, "Picking up something you never had before.");
            NewBiomeXp = BindXp(config, "NewBiome", 30f, "Walking into a land you have never been in.");
            FirstCraftXp = BindXp(config, "FirstCraft", 10f, "The first time you craft or cook each thing.");
            FirstBuildXp = BindXp(config, "FirstBuild", 5f, "The first time you build or plant each thing.");
            ExploreXp = BindXp(config, "Explore", 30f, "Uncovering one square kilometre of the map.");
            TiredAfterPractice = config.Bind(Section + ".Experience", "TiredAfterPractice", 20f, new ConfigDescription(
                "After this much experience from practising one skill, more of the same gives half, then a third, and so on. 0 = never less.",
                new AcceptableValueRange<float>(0f, 10000f)));
            TiredAfterKills = config.Bind(Section + ".Experience", "TiredAfterKills", 100f, new ConfigDescription(
                "The same for killing one kind of creature. Bosses always give everything. 0 = never less.",
                new AcceptableValueRange<float>(0f, 10000f)));
            RestMinutes = config.Bind(Section + ".Experience", "RestMinutes", 10f, new ConfigDescription(
                "In this many minutes half of that tiredness is gone.", new AcceptableValueRange<float>(0.1f, 600f)));
            ShowXpFrom = config.Bind(Section + ".Experience", "ShowFrom", 10f, new ConfigDescription(
                "Show a message for experience of this much or more at once. 0 = no messages (a new skill point always shows).",
                new AcceptableValueRange<float>(0f, 1000f)));
            MovementSkills.SettingChanged += (s, a) => _movement = null;
        }

        private static ConfigEntry<float> BindXp(ConfigFile config, string name, float value, string what)
        {
            return config.Bind(Section + ".Experience", name, value,
                new ConfigDescription(what + " 0 = nothing.", new AcceptableValueRange<float>(0f, 10000f)));
        }

        private static string SourcesText()
        {
            var sb = new StringBuilder("Less from doing the same thing for long:");
            foreach (string key in new List<string>(_tired.Keys)) sb.Append("\n  ").Append(key).Append(": ").Append((Freshness(key) * 100f).ToString("0")).Append("%");
            return _tired.Count == 0 ? "Nothing tired you yet." : sb.ToString();
        }

        // ---------------------------------------------------------------- the same thing over and over

        // Only remembered while you play: restarting the game or changing character makes everything fresh again.

        private struct Tiredness { public float Amount, At, Limit; }
        private static readonly Dictionary<string, Tiredness> _tired = new Dictionary<string, Tiredness>();
        private static long _tiredPlayer;

        private static float TiredNow(Tiredness t)
        {
            return t.Amount * Mathf.Pow(0.5f, Mathf.Max(0f, Time.time - t.At) / (RestMinutes.Value * 60f));
        }

        private static float Freshness(string key)
        {
            Tiredness t;
            if (!_tired.TryGetValue(key, out t) || t.Limit <= 0f) return 1f;
            return 1f / (1f + TiredNow(t) / t.Limit);
        }

        // Gives the experience that is left of "raw" for this kind of thing, and remembers that you did it.
        private static float Tired(Player p, string key, float raw, float limit)
        {
            if (limit <= 0f) return raw;
            if (_tiredPlayer != p.GetPlayerID()) { _tired.Clear(); _tiredPlayer = p.GetPlayerID(); }   // another character
            Tiredness t;
            _tired.TryGetValue(key, out t);
            t.Amount = TiredNow(t);
            t.At = Time.time;
            t.Limit = limit;
            float got = raw / (1f + t.Amount / limit);
            t.Amount += got;
            _tired[key] = t;
            return got;
        }

        // ---------------------------------------------------------------- practice

        private static HashSet<string> _movement;

        private static bool IsMovement(Skills.SkillType skill)
        {
            if (_movement == null)
            {
                _movement = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string s in MovementSkills.Value.Split(',')) if (s.Trim().Length > 0) _movement.Add(s.Trim());
            }
            return _movement.Contains(skill.ToString());
        }

        private static void Practised(Player p, Skills.SkillType skill, float factor)
        {
            // factor is how much skill the game wanted to give. Being rested, the world's skill rate and the favours of the
            // runestone gods are all part of it, so they count here too.
            float raw = factor * Game.m_skillGainRate * (IsMovement(skill) ? MovementXp.Value : PracticeXp.Value);
            if (!IsNumber(raw) || raw <= 0f) return;
            AddXp(p, Tired(p, skill.ToString(), raw, TiredAfterPractice.Value), null);
        }

        // ---------------------------------------------------------------- first times

        // True the first time for this name, and writes it down in the character file.
        private static bool FirstTime(Player p, string list, string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            name = name.Replace(';', ',');
            string text;
            if (!p.m_customData.TryGetValue(list, out text) || text == null) text = "";
            if ((";" + text + ";").Contains(";" + name + ";")) return false;
            p.m_customData[list] = text.Length == 0 ? name : text + ";" + name;
            return true;
        }

        private static string Shown(string name) { return Localization.instance != null ? Localization.instance.Localize(name) : name; }

        // ---------------------------------------------------------------- kills

        // The game tells everyone who hit a creature that it died (Game.RPC_RegisterKill), but only by its name. So we look
        // its health up in the game's list of creatures.
        private struct Creature { public float Health; public bool Boss; }
        private static readonly Dictionary<string, Creature> _creatures = new Dictionary<string, Creature>();
        private static ZNetScene _creaturesFrom;

        private static bool Find(string name, out Creature creature)
        {
            if (_creaturesFrom != ZNetScene.instance)
            {
                _creaturesFrom = ZNetScene.instance;
                _creatures.Clear();
                if (_creaturesFrom != null)
                    foreach (GameObject prefab in _creaturesFrom.m_prefabs)
                    {
                        Character c = prefab != null ? prefab.GetComponent<Character>() : null;
                        if (c == null || c is Player || string.IsNullOrEmpty(c.m_name)) continue;
                        Creature old;
                        // Several creatures can share a name. The weakest one counts.
                        if (_creatures.TryGetValue(c.m_name, out old) && old.Health <= c.m_health) continue;
                        _creatures[c.m_name] = new Creature { Health = c.m_health, Boss = c.m_boss };
                    }
            }
            return _creatures.TryGetValue(name ?? "", out creature);
        }

        private static Character _dying;                 // the creature dying right now, when this PC runs it

        // When another player's PC runs the creature, we only hear its name. So we remember what you hit in the last minute.
        private struct Hit { public string Name; public int Level; public bool Tamed; public float At; }
        private static readonly Dictionary<ZDOID, Hit> _hits = new Dictionary<ZDOID, Hit>();

        private static void RememberHit(ZDOID id, string name, int level, bool tamed)
        {
            if (_hits.Count > 50) ForgetOldHits();
            _hits[id] = new Hit { Name = name, Level = level, Tamed = tamed, At = Time.time };
        }

        private static void ForgetOldHits()
        {
            foreach (ZDOID id in new List<ZDOID>(_hits.Keys)) if (Time.time - _hits[id].At >= 60f) _hits.Remove(id);
        }

        // The level of the creature with this name that died elsewhere. If you hit several, we can't know which one it was, so
        // the one with the fewest stars counts. 0 = everything with this name you hit was tame.
        private static int LevelFromHits(string name)
        {
            ForgetOldHits();
            int level = int.MaxValue;
            bool tame = false;
            foreach (Hit hit in _hits.Values)
            {
                if (hit.Name != name) continue;
                if (hit.Tamed) tame = true;
                else level = Mathf.Min(level, hit.Level);
            }
            return level != int.MaxValue ? level : tame ? 0 : 1;
        }

        private static void Killed(Player p, string name, bool boss)
        {
            Creature creature;
            if (!Find(name, out creature)) return;   // another player, or something that isn't a creature
            int level = 1;
            if (_dying != null && _dying.m_name == name)
            {
                if (_dying.IsTamed()) return;        // no experience from your own animals
                level = _dying.GetLevel();
                creature.Health = _dying.m_health;
            }
            else
            {
                level = LevelFromHits(name);
                if (level == 0) return;
            }

            if (boss || creature.Boss)
            {
                float xp = BossXp.Value;
                bool first = FirstTime(p, BossKey, name);
                if (first) xp += FirstBossXp.Value;
                AddXp(p, xp, Shown(name) + (first ? ", for the first time" : ""));
                return;
            }
            float raw = Mathf.Min(KillXp.Value * Mathf.Sqrt(Mathf.Max(0f, creature.Health)), KillXpMax.Value);
            raw *= 1f + Mathf.Clamp(level - 1, 0, 10) * StarBonus.Value / 100f;
            AddXp(p, Tired(p, Shown(name), raw, TiredAfterKills.Value), Shown(name));
        }

        // ---------------------------------------------------------------- the hooks

        private static bool _uncovering;
        private static int _uncovered;

        // An error here must never stop the game's own function, so every hook goes through this. False = it went wrong.
        private static bool Safely(Action what)
        {
            try { what(); return true; }
            catch (Exception ex)
            {
                if (_told) return false;   // once is enough, some of these run every second
                _told = true;
                Plugin.Log.LogError("SkillPoints: giving experience failed.\n" + ex);
                return false;
            }
        }
        private static bool _told;

        private static bool Local(Component p) { return Active && p != null && p == Player.m_localPlayer; }

        [HarmonyPatch]
        private static class SourcePatches
        {
            private static readonly AccessTools.FieldRef<Player, HashSet<string>> KnownItems =
                AccessTools.FieldRefAccess<Player, HashSet<string>>("m_knownMaterial");
            private static readonly AccessTools.FieldRef<Player, HashSet<string>> KnownBiomes =
                AccessTools.FieldRefAccess<Player, HashSet<string>>("m_knownBiome");
            private static readonly AccessTools.FieldRef<Pickable, bool> Picked = AccessTools.FieldRefAccess<Pickable, bool>("m_picked");
            private static readonly AccessTools.FieldRef<Pickable, bool> PickedLocal = AccessTools.FieldRefAccess<Pickable, bool>("m_pickedLocal");

            // "You did something with this skill." Runs last, after everything that changes how much.
            [HarmonyPatch(typeof(Skills), nameof(Skills.RaiseSkill))]
            [HarmonyPrefix]
            [HarmonyPriority(Priority.Last)]
            private static bool InsteadOfRaising(Skills __instance, Skills.SkillType skillType, float factor, bool __runOriginal)
            {
                if (!__runOriginal || skillType == Skills.SkillType.None || !Local(SkillsPlayer(__instance))) return true;
                // If giving experience went wrong, the skill rises as in the normal game, so your practice is never lost.
                return !Safely(() => Practised(Player.m_localPlayer, skillType, factor)) || SkillsRiseFromUse.Value;
            }

            // Picking berries, mushrooms, stones and branches: the game has no skill for those.
            [HarmonyPatch(typeof(Pickable), nameof(Pickable.Interact))]
            [HarmonyPrefix]
            private static void BeforePick(Pickable __instance, Humanoid character, out bool __state)
            {
                __state = Local(character) && __instance.m_pickRaiseSkill == Skills.SkillType.None && !Picked(__instance) && !PickedLocal(__instance);
            }

            [HarmonyPatch(typeof(Pickable), nameof(Pickable.Interact))]
            [HarmonyPostfix]
            private static void AfterPick(Pickable __instance, bool __state)
            {
                if (!__state || !PickedLocal(__instance)) return;
                Safely(() => AddXp(Player.m_localPlayer, Tired(Player.m_localPlayer, "Gathering", PracticeXp.Value, TiredAfterPractice.Value), null));
            }

            // ------------------------------------------------ kills

            [HarmonyPatch(typeof(Character), nameof(Character.OnDeath))]
            [HarmonyPrefix]
            private static void Dies(Character __instance, out Character __state) { __state = _dying; _dying = __instance; }

            [HarmonyPatch(typeof(Character), nameof(Character.OnDeath))]
            [HarmonyFinalizer]
            private static void Died(Character __state) { _dying = __state; }

            [HarmonyPatch(typeof(Character), nameof(Character.Damage))]
            [HarmonyPrefix]
            private static void YouHit(Character __instance, HitData hit)
            {
                if (!Active || hit == null || Player.m_localPlayer == null || hit.m_attacker != Player.m_localPlayer.GetZDOID()) return;
                Safely(() => RememberHit(__instance.GetZDOID(), __instance.m_name, __instance.GetLevel(), __instance.IsTamed()));
            }

            [HarmonyPatch(typeof(Game), nameof(Game.RPC_RegisterKill))]
            [HarmonyPostfix]
            private static void YouKilled(string enemyName, int bossNumber)
            {
                if (!Local(Player.m_localPlayer)) return;
                Safely(() => Killed(Player.m_localPlayer, enemyName, bossNumber > 0));
            }

            // ------------------------------------------------ first times

            [HarmonyPatch(typeof(Player), nameof(Player.AddKnownItem))]
            [HarmonyPrefix]
            private static void BeforeItem(Player __instance, ItemDrop.ItemData item, out bool __state)
            {
                __state = Local(__instance) && item != null && !KnownItems(__instance).Contains(item.m_shared.m_name);
            }

            [HarmonyPatch(typeof(Player), nameof(Player.AddKnownItem))]
            [HarmonyPostfix]
            private static void NewItem(Player __instance, ItemDrop.ItemData item, bool __state)
            {
                if (!__state || !KnownItems(__instance).Contains(item.m_shared.m_name)) return;   // really written down now?
                Safely(() => AddXp(__instance, NewItemXp.Value, "found " + Shown(item.m_shared.m_name)));
            }

            [HarmonyPatch(typeof(Player), "AddKnownBiome")]
            [HarmonyPrefix]
            private static void BeforeBiome(Player __instance, out int __state) { __state = Local(__instance) ? KnownBiomes(__instance).Count : -1; }

            [HarmonyPatch(typeof(Player), "AddKnownBiome")]
            [HarmonyPostfix]
            private static void NewBiome(Player __instance, int __state)
            {
                if (__state >= 0 && KnownBiomes(__instance).Count > __state) Safely(() => AddXp(__instance, NewBiomeXp.Value, "a new land"));
            }

            // The game counts what you craft and cook in the character file. It does so right after the item is made.
            [HarmonyPatch(typeof(PlayerProfile), nameof(PlayerProfile.IncrementStatItemCraft))]
            [HarmonyPostfix]
            private static void Crafted(string name)
            {
                Player p = Player.m_localPlayer;
                if (!Local(p)) return;
                Safely(() => { if (FirstTime(p, MadeKey, name)) AddXp(p, FirstCraftXp.Value, "first " + Shown(name)); });
            }

            [HarmonyPatch(typeof(Player), nameof(Player.PlacePiece))]
            [HarmonyPostfix]
            private static void Built(Player __instance, Piece piece, bool __runOriginal)
            {
                if (!__runOriginal || !Local(__instance) || piece == null) return;   // another mod may have stopped the building
                Safely(() => { if (FirstTime(__instance, MadeKey, piece.gameObject.name)) AddXp(__instance, FirstBuildXp.Value, "first " + Shown(piece.m_name)); });
            }

            // ------------------------------------------------ exploring

            // The game uncovers a circle of the map around you, square by square. The second function says whether a square was
            // new. Squares from a cartography table or a cheat don't come through the first one, so they don't count.
            [HarmonyPatch(typeof(Minimap), "Explore", new[] { typeof(Vector3), typeof(float) })]
            [HarmonyPrefix]
            private static void BeforeExplore() { _uncovering = true; _uncovered = 0; }

            [HarmonyPatch(typeof(Minimap), "Explore", new[] { typeof(int), typeof(int) })]
            [HarmonyPostfix]
            private static void Square(bool __result) { if (_uncovering && __result) _uncovered++; }

            [HarmonyPatch(typeof(Minimap), "Explore", new[] { typeof(Vector3), typeof(float) })]
            [HarmonyFinalizer]
            private static void AfterExplore(Minimap __instance)
            {
                _uncovering = false;
                if (_uncovered == 0 || !Local(Player.m_localPlayer)) return;
                float squareKm = _uncovered * __instance.m_pixelSize * __instance.m_pixelSize / 1000000f;
                _uncovered = 0;
                Safely(() => AddXp(Player.m_localPlayer, squareKm * ExploreXp.Value, null));
            }
        }
    }
}
