using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: ore, rocks and other breakable things that nothing holds up any more break and drop their loot.
    // The check for big deposits comes from Realms Reforged's OreSupport.
    //
    // How the game works:
    //  - A big deposit (copper, silver, large rocks) is a MineRock5: many pieces, each with its own health.
    //    When a piece breaks, MineRock5.CheckSupport breaks the pieces that nothing holds up. But it looks at a
    //    rough box around each piece. That box is much bigger than the rock, so a piece hanging over a pit still
    //    "touches" the ground at the edge. It also never looks again when you only dig the ground away.
    //  - A small deposit or a deposit nobody has hit yet is one single object (Destructible, or the older
    //    MineRock). The game never checks what holds those up.
    //
    // What we do:
    //  - Work out what really touches the ground (OreSupport.Contact.cs), and spread that support from piece to
    //    piece. Whatever is left over is floating, and we break it with the game's own damage functions, so the
    //    loot drops as usual and every player sees it.
    //  - Look right after a piece breaks, and in a slow scan around you for ground that was dug away.
    //  - Leave things alone that floated from the start: something nobody has mined is only broken when the ground
    //    under it was dug lower, or when something it leaned on was destroyed.
    [Feature(740)]
    internal static partial class OreSupport
    {
        private const string Section = "OreSupport";

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<bool> SingleObjects;
        internal static ConfigEntry<float> Tolerance;
        internal static ConfigEntry<float> ScanInterval;
        internal static ConfigEntry<float> ScanRadius;
        internal static ConfigEntry<float> RecheckInterval;
        internal static ConfigEntry<bool> DebugLog;

        // HitArea is a private class inside MineRock5, so its fields are read through reflection.
        private static readonly FieldInfo HitAreas = AccessTools.Field(typeof(MineRock5), "m_hitAreas");
        private static readonly Type HitAreaType = AccessTools.Inner(typeof(MineRock5), "HitArea");
        private static readonly FieldInfo AreaCollider = AccessTools.Field(HitAreaType, "m_collider");
        private static readonly FieldInfo AreaHealth = AccessTools.Field(HitAreaType, "m_health");
        private static readonly FieldInfo AreaMesh = AccessTools.Field(HitAreaType, "m_meshFilter");
        private static readonly MethodInfo DamageArea = AccessTools.Method(typeof(MineRock5), "DamageArea");
        private static readonly AccessTools.FieldRef<MineRock, Collider[]> OldRockAreas =
            AccessTools.FieldRefAccess<MineRock, Collider[]>("m_hitAreas");

        // Dungeons and caves are built high up in the sky, where there is no ground to rest on.
        private const float InteriorHeight = 3000f;
        // After something appears, wait until the ground and everything around it has loaded too.
        private const float LoadDelay = 10f;

        // What we remember about each breakable thing near you.
        private class Watched
        {
            public bool Sorted;        // have we looked at what kind of thing it is?
            public bool Ignore;        // not something we may break
            public ZNetView View;
            public Bounds Bounds;
            public bool Changed = true;   // something happened close by since the last check
            public bool LostNeighbour;    // something it may have leaned on was destroyed
            public bool Queued;
            public float ReadyAt;
            public float CheckedAt;
        }

        // Something that happened in the world and may have left a thing hanging.
        private struct Change
        {
            public Bounds Where;
            public bool Destroyed;     // an object was destroyed there (not just ground dug)
            public float At;
        }

        private static readonly Dictionary<Component, Watched> Things = new Dictionary<Component, Watched>();
        private static readonly List<Change> Changes = new List<Change>();
        private static readonly Queue<Component> ToCheck = new Queue<Component>();
        private static readonly List<Component> Gone = new List<Component>();
        private const int MaxChanges = 200;
        private static float _nextScan;
        private static float _nextForget;
        private static bool _breakingFloating;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Ore, rocks and other breakable things that are no longer connected to the ground break and drop " +
                "their loot. Off = the normal game, where pieces can stay floating.");
            SingleObjects = config.Bind(Section, "SingleObjects", true,
                "Also break things made of one piece (tin, obsidian, small rocks, deposits nobody has hit yet) when " +
                "the ground under them is dug away. Off = only big deposits that are already partly mined.");
            Tolerance = config.Bind(Section, "ContactTolerance", 0.25f,
                new ConfigDescription("How close, in metres, a piece must be to the ground or to another piece to count " +
                    "as touching. Raise it if pieces break that look held up. Lower it if floating pieces stay.",
                    new AcceptableValueRange<float>(0.05f, 1f)));
            ScanInterval = config.Bind(Section, "ScanInterval", 2f,
                new ConfigDescription("Seconds between looks around you for things left hanging after digging. " +
                    "0 = only check a big deposit when one of its pieces breaks.",
                    new AcceptableValueRange<float>(0f, 60f)));
            ScanRadius = config.Bind(Section, "ScanRadius", 40f,
                new ConfigDescription("How far around you to look, in metres.", new AcceptableValueRange<float>(5f, 100f)));
            RecheckInterval = config.Bind(Section, "RecheckInterval", 30f,
                new ConfigDescription("Something already checked is skipped until the world changes close to it, or until " +
                    "this many seconds have passed.", new AcceptableValueRange<float>(5f, 600f)));
            DebugLog = config.Bind(Section, "DebugLog", false,
                "Write every check of a deposit to BepInEx/LogOutput.log, for finding problems.");

            if (HitAreas == null || AreaCollider == null || AreaHealth == null || AreaMesh == null || DamageArea == null)
                throw new Exception("MineRock5 has changed (game update?)");

            Plugin.Harmony.PatchAll(typeof(WatchPatches));
            Plugin.Harmony.PatchAll(typeof(BreakPatches));
            Plugin.Harmony.PatchAll(typeof(ChangePatches));
            Plugin.Harmony.PatchAll(typeof(ScanPatch));
        }

        private static bool InInterior(Component c) { return c.transform.position.y > InteriorHeight; }

        // ---------------- which things to watch ----------------

        private static void Watch(Component thing)
        {
            // A deposit that appears because we broke the unhit version of it is floating too: check it soon.
            Things[thing] = new Watched
            {
                ReadyAt = Time.time + (_breakingFloating ? 1f : LoadDelay),
                LostNeighbour = _breakingFloating
            };
        }

        // Look once at what kind of thing this is.
        private static void Sort(Component thing, Watched w)
        {
            w.Sorted = true;
            w.View = thing.GetComponent<ZNetView>();
            w.Ignore = w.View == null || InInterior(thing) || thing.GetComponent<Leviathan>() != null ||
                       (thing is Destructible && !MayBreak((Destructible)thing));
            if (w.Ignore) return;
            w.Bounds = BoundsOf(thing);
            w.Ignore = w.Bounds.size == Vector3.zero;
        }

        // Single objects: only natural things that give loot. Building pieces, chests, creatures, spawners and
        // loose objects are never touched. Things with StaticPhysics (trees, stumps) already fall down by themselves.
        private static bool MayBreak(Destructible d)
        {
            if (d.GetComponentInParent<Rigidbody>() != null || d.GetComponent<Piece>() != null ||
                d.GetComponent<WearNTear>() != null || d.GetComponent<Container>() != null ||
                d.GetComponent<Character>() != null || d.GetComponent<Pickable>() != null ||
                d.GetComponent<SpawnArea>() != null) return false;
            StaticPhysics falls = d.GetComponent<StaticPhysics>();
            if (falls != null && falls.m_fall) return false;
            GameObject next = d.m_spawnWhenDestroyed;
            return d.GetComponent<DropOnDestroyed>() != null ||
                   (next != null && (next.GetComponent<MineRock5>() != null || next.GetComponent<MineRock>() != null));
        }

        private static Bounds BoundsOf(Component thing)
        {
            var all = new Bounds();
            bool any = false;
            foreach (Collider c in thing.GetComponentsInChildren<Collider>())
            {
                if (c.isTrigger || !c.enabled) continue;
                if (any) all.Encapsulate(c.bounds);
                else { all = c.bounds; any = true; }
            }
            return all;
        }

        private static void AddChange(Bounds where, bool destroyed)
        {
            if (Changes.Count <= MaxChanges) Changes.Add(new Change { Where = where, Destroyed = destroyed, At = Time.time });
        }

        // ---------------- scan ----------------

        // Forget the things that broke or unloaded.
        private static void Forget()
        {
            foreach (Component c in Things.Keys) if (c == null) Gone.Add(c);
            foreach (Component c in Gone) Things.Remove(c);
            Gone.Clear();
        }

        private static void Scan(Player player)
        {
            Forget();
            Vector3 pos = player.transform.position;
            float radius2 = ScanRadius.Value * ScanRadius.Value;
            // The game needs a moment to rebuild dug ground, so leave the newest changes for the next look.
            float settled = Time.time - 0.5f;
            bool lots = Changes.Count > MaxChanges;   // too much happened to look at one by one
            foreach (KeyValuePair<Component, Watched> pair in Things)
            {
                Component thing = pair.Key;
                Watched w = pair.Value;
                if (w.Ignore || Time.time < w.ReadyAt) continue;
                if ((thing.transform.position - pos).sqrMagnitude > radius2)
                {
                    // Too far to follow what happens there: check it again when you come back.
                    w.Changed = true;
                    continue;
                }
                if (!w.Sorted) Sort(thing, w);
                if (w.Ignore || w.Queued) continue;

                if (lots) w.Changed = true;
                foreach (Change change in Changes)
                {
                    if (change.At > settled || !change.Where.Intersects(w.Bounds)) continue;
                    w.Changed = true;
                    if (change.Destroyed) w.LostNeighbour = true;
                }
                if (!w.Changed && Time.time - w.CheckedAt < RecheckInterval.Value) continue;
                w.Queued = true;
                ToCheck.Enqueue(thing);
            }
            if (lots) Changes.Clear();
            else Changes.RemoveAll(c => c.At <= settled);
        }

        // A few checks per frame, so a scan never causes a stutter.
        private static void CheckNext()
        {
            for (int n = 0; n < 5 && ToCheck.Count > 0; n++)
            {
                Component thing = ToCheck.Dequeue();
                Watched w;
                if (thing == null || !Things.TryGetValue(thing, out w)) continue;
                w.Queued = false;
                // Only the computer that runs this part of the world may break things in it.
                if (!w.View.IsValid() || !w.View.IsOwner()) continue;
                bool lostNeighbour = w.LostNeighbour;
                w.Changed = w.LostNeighbour = false;
                w.CheckedAt = Time.time;

                var deposit = thing as MineRock5;
                bool mined = deposit != null && IsMined(deposit);
                if (!mined && !SingleObjects.Value) continue;
                bool disturbed = lostNeighbour || DugUnder(w.Bounds);
                if (!mined && !disturbed) continue;
                BreakFloating(thing, disturbed);
                if (deposit != null) return;   // the big ones cost the most: one per frame
            }
        }

        // ---------------- breaking ----------------

        private static bool IsMined(MineRock5 rock)
        {
            foreach (object area in (IList)HitAreas.GetValue(rock))
                if ((float)AreaHealth.GetValue(area) <= 0f) return true;
            return false;
        }

        // Break every piece that nothing holds up. Only call this on the owner.
        private static void BreakFloating(Component thing, bool disturbed)
        {
            List<Part> pieces = PartsOf(thing);
            int held = FindSupport(thing, pieces);
            int floating = 0;
            foreach (Part p in pieces) if (p.Alive && !p.Held) floating++;
            if (DebugLog.Value)
                Plugin.Log.LogInfo("OreSupport: " + thing.name + " at " + thing.transform.position + ": " + held +
                                   " pieces held up, " + floating + " floating");
            if (floating == 0) return;
            // Ice and the like that drifts on the sea never touches the ground.
            if (held == 0 && !disturbed && DriftsOnWater(BoundsOf(thing))) return;

            ZNetView view = thing.GetComponent<ZNetView>();
            _breakingFloating = true;
            try
            {
                for (int i = 0; i < pieces.Count; i++)
                {
                    Part p = pieces[i];
                    if (!p.Alive || p.Held) continue;
                    Break(thing, view, i, p);
                    if (thing is Destructible || thing == null || !view.IsValid()) break;   // nothing left of it
                }
            }
            finally { _breakingFloating = false; }
        }

        private static void Break(Component thing, ZNetView view, int index, Part piece)
        {
            var hit = new HitData();
            hit.m_point = piece.Collider.bounds.center;
            hit.m_toolTier = 100;                               // no pickaxe is too weak for this
            hit.m_itemWorldLevel = (byte)Game.m_worldLevel;
            hit.m_hitType = HitData.HitType.Structural;

            var deposit = thing as MineRock5;
            if (deposit != null)
            {
                hit.m_damage.m_damage = piece.Health + 1f;
                DamageArea.Invoke(deposit, new object[] { index, hit });
                return;
            }
            var oldRock = thing as MineRock;
            if (oldRock != null)
            {
                hit.m_damage.m_damage = oldRock.GetHealth() + 1f;
                hit.m_hitCollider = piece.Collider;
                hit.SetAttacker(Player.m_localPlayer);          // MineRock.RPC_Hit gives an error without one
                oldRock.Damage(hit);
                return;
            }
            var single = (Destructible)thing;
            float full = single.m_health + Game.m_worldLevel * single.m_health * Game.instance.m_worldLevelMineHPMultiplier;
            hit.m_damage.m_damage = view.GetZDO().GetFloat(ZDOVars.s_health, full) + 1f;
            single.Damage(hit);
        }

        // ---------------- patches ----------------

        // Remember every breakable thing when it appears.
        [HarmonyPatch]
        private static class WatchPatches
        {
            [HarmonyPostfix]
            [HarmonyPatch(typeof(MineRock5), "Awake")]
            private static void Deposit(MineRock5 __instance) { Watch(__instance); }

            [HarmonyPostfix]
            [HarmonyPatch(typeof(MineRock), "Start")]
            private static void OldRock(MineRock __instance) { Watch(__instance); }

            [HarmonyPostfix]
            [HarmonyPatch(typeof(Destructible), "Awake")]
            private static void Single(Destructible __instance) { Watch(__instance); }
        }

        [HarmonyPatch]
        private static class BreakPatches
        {
            // Our check takes the place of the game's rough one. In dungeons and caves the game's own is used.
            [HarmonyPrefix]
            [HarmonyPatch(typeof(MineRock5), "CheckSupport")]
            private static bool ReplaceCheck(MineRock5 __instance)
            {
                return !Enabled.Value || InInterior(__instance);
            }

            // Where was the piece? Its shape is switched off once it is broken, so look before the damage.
            [HarmonyPrefix]
            [HarmonyPatch(typeof(MineRock5), "DamageArea")]
            private static void BeforePieceDamage(MineRock5 __instance, int hitAreaIndex, out Bounds __state)
            {
                __state = new Bounds();
                var areas = (IList)HitAreas.GetValue(__instance);
                if (!Enabled.Value || hitAreaIndex < 0 || hitAreaIndex >= areas.Count) return;
                __state = ((Collider)AreaCollider.GetValue(areas[hitAreaIndex])).bounds;
            }

            // DamageArea answers true when the piece broke. The pieces that hung on it are now floating.
            [HarmonyPostfix]
            [HarmonyPatch(typeof(MineRock5), "DamageArea")]
            private static void AfterPieceDamage(MineRock5 __instance, bool __result, Bounds __state)
            {
                if (!__result || !Enabled.Value || InInterior(__instance)) return;
                __state.Expand(0.5f);
                AddChange(__state, true);
                if (_breakingFloating) return;
                ZNetView view = __instance.GetComponent<ZNetView>();
                if (view == null || !view.IsValid()) return;
                try { BreakFloating(__instance, false); }
                catch (Exception ex) { Plugin.Log.LogWarning("OreSupport: check after mining failed: " + ex); }
            }
        }

        // Things that can leave something hanging.
        [HarmonyPatch]
        private static class ChangePatches
        {
            // You dug, raised or flattened ground.
            [HarmonyPostfix]
            [HarmonyPatch(typeof(TerrainComp), "DoOperation")]
            private static void Dug(Vector3 pos)
            {
                if (Enabled.Value) AddChange(new Bounds(pos, new Vector3(20f, 60f, 20f)), false);
            }

            // Another player changed the ground in this 64 m square.
            [HarmonyPostfix]
            [HarmonyPatch(typeof(TerrainComp), "Load")]
            private static void GroundLoaded(TerrainComp __instance, bool __result)
            {
                if (__result && Enabled.Value)
                    AddChange(new Bounds(__instance.transform.position, new Vector3(70f, 1000f, 70f)), false);
            }

            [HarmonyPrefix]
            [HarmonyPatch(typeof(Destructible), nameof(Destructible.Destroy))]
            private static void ObjectDestroyed(Destructible __instance) { Destroyed(__instance); }

            [HarmonyPrefix]
            [HarmonyPatch(typeof(WearNTear), "Destroy")]
            private static void BuildingDestroyed(WearNTear __instance) { Destroyed(__instance); }

            private static void Destroyed(Component thing)
            {
                if (!Enabled.Value || InInterior(thing)) return;
                Bounds b = BoundsOf(thing);
                if (b.size == Vector3.zero) return;
                b.Expand(0.5f);
                AddChange(b, true);
            }
        }

        [HarmonyPatch(typeof(Player), "Update")]
        private static class ScanPatch
        {
            private static void Postfix(Player __instance)
            {
                if (__instance != Player.m_localPlayer) return;
                // Also with the scan off or in a dungeon, so the list doesn't keep growing.
                if (Time.time > _nextForget) { _nextForget = Time.time + 60f; Forget(); }
                if (!Enabled.Value || ScanInterval.Value <= 0f) return;
                if (__instance.IsTeleporting() || __instance.InInterior()) return;
                try
                {
                    CheckNext();
                    if (Time.time < _nextScan || ToCheck.Count > 0) return;
                    _nextScan = Time.time + ScanInterval.Value;
                    Scan(__instance);
                }
                catch (Exception ex)
                {
                    _nextScan = Time.time + 30f;
                    Plugin.Log.LogWarning("OreSupport: scan failed: " + ex);
                }
            }
        }
    }
}
