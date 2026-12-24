using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using PinData = Minimap.PinData;

namespace TheGodsForgotten
{
    // Feature: your death marker on the map goes away once your gravestone is gone.
    //
    // How the game works: when you die, Player.OnDeath drops a TombStone (only if you carried
    // anything) and adds a saved map pin of type Death at the same spot ("Day 12"). The game never
    // takes that pin away again; you had to right-click it off the map yourself. The gravestone
    // removes itself (TombStone.UpdateDespawn) once it's empty, and stays within 4 m of where it
    // was dropped (it remembers that spot in its ZDO as s_spawnPoint).
    //
    // What we do: every couple of seconds, for each death pin close to you, we look for one of YOUR
    // gravestones next to it. Gravestones tell us they exist from TombStone.Awake. If the area is
    // fully loaded and there is no gravestone of yours there on two looks in a row, the pin goes.
    // So looting your grave clears its marker a few seconds later, and old markers whose grave is
    // long gone (or that never had one, e.g. you died with empty pockets) clear when you walk by.
    // A grave a friend looted while you were away clears the next time you come near.
    // Only your own map changes, and nothing is sent to other players. (From Realms Reforged.)
    [Feature(540)]
    internal static class DeathPins
    {
        private const string Section = "Map - Death Pins";

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<float> CheckRange;
        internal static ConfigEntry<float> MatchRadius;
        internal static ConfigEntry<float> CheckInterval;
        internal static ConfigEntry<bool> ShowMessage;

        private static readonly List<TombStone> graves = new List<TombStone>();
        private static readonly Dictionary<PinData, int> misses = new Dictionary<PinData, int>();
        private static readonly List<PinData> toRemove = new List<PinData>();
        private static float nextCheck;

        private static readonly AccessTools.FieldRef<Minimap, List<PinData>> pinsRef =
            AccessTools.FieldRefAccess<Minimap, List<PinData>>("m_pins");
        private static readonly AccessTools.FieldRef<TombStone, ZNetView> graveViewRef =
            AccessTools.FieldRefAccess<TombStone, ZNetView>("m_nview");

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Remove your death marker from the map once its gravestone is gone (emptied or destroyed). " +
                "Markers with no gravestone at all are removed when you come near them.");
            CheckRange = config.Bind(Section, "CheckRange", 40f,
                new ConfigDescription("How close (m) you need to be to a death marker for it to be checked. " +
                    "Markers further away are left alone until you come by.", new AcceptableValueRange<float>(10f, 60f)));
            MatchRadius = config.Bind(Section, "MatchRadius", 10f,
                new ConfigDescription("How far (m) from the marker your gravestone may be and still count as its grave.",
                    new AcceptableValueRange<float>(2f, 30f)));
            CheckInterval = config.Bind(Section, "CheckInterval", 2f,
                new ConfigDescription("Seconds between checks.", new AcceptableValueRange<float>(0.5f, 10f)));
            ShowMessage = config.Bind(Section, "ShowMessage", true,
                "Show a short message in the corner when a death marker is removed.");

            Plugin.Harmony.PatchAll(typeof(TombStoneAwakePatch));
            Plugin.Harmony.PatchAll(typeof(PlayerUpdatePatch));
        }

        [HarmonyPatch(typeof(TombStone), "Awake")]
        private static class TombStoneAwakePatch
        {
            private static void Postfix(TombStone __instance) { graves.Add(__instance); }
        }

        [HarmonyPatch(typeof(Player), "Update")]
        private static class PlayerUpdatePatch
        {
            private static void Postfix(Player __instance)
            {
                if (!Enabled.Value || __instance != Player.m_localPlayer || Minimap.instance == null) return;
                if (Time.time < nextCheck) return;
                nextCheck = Time.time + CheckInterval.Value;

                try { Check(__instance); }
                catch (Exception ex) { Plugin.Log.LogWarning("DeathPins check error: " + ex.Message); }
            }
        }

        private static void Check(Player player)
        {
            if (player.IsDead() || player.IsTeleporting() || ZNetScene.instance == null) return;
            graves.RemoveAll(g => g == null);

            List<PinData> pins = pinsRef(Minimap.instance);
            Vector3 me = player.transform.position;
            float range = CheckRange.Value;
            long myId = Game.instance.GetPlayerProfile().GetPlayerID();
            toRemove.Clear();

            foreach (PinData pin in pins)
            {
                if (pin.m_type != Minimap.PinType.Death) continue;
                if (Utils.DistanceXZ(pin.m_pos, me) > range || !ZNetScene.instance.IsAreaReady(pin.m_pos))
                {
                    misses.Remove(pin);
                    continue;
                }
                if (HasGrave(pin.m_pos, myId)) { misses.Remove(pin); continue; }

                int n;
                misses.TryGetValue(pin, out n);
                n++;
                if (n >= 2) toRemove.Add(pin);
                else misses[pin] = n;
            }

            foreach (PinData pin in toRemove)
            {
                misses.Remove(pin);
                Minimap.instance.RemovePin(pin);
                if (ShowMessage.Value)
                    player.Message(MessageHud.MessageType.TopLeft, "Death marker removed (" + Localization.instance.Localize(pin.m_name) + ")");
            }

            // Forget pins that are no longer on the map.
            if (misses.Count > 0)
            {
                var gone = new List<PinData>();
                foreach (PinData p in misses.Keys) if (!pins.Contains(p)) gone.Add(p);
                foreach (PinData p in gone) misses.Remove(p);
            }
        }

        private static bool HasGrave(Vector3 pinPos, long myId)
        {
            float radius = MatchRadius.Value;
            foreach (TombStone grave in graves)
            {
                ZNetView nview = graveViewRef(grave);
                if (nview == null || !nview.IsValid()) continue;
                ZDO zdo = nview.GetZDO();
                long owner = zdo.GetLong(ZDOVars.s_owner, 0L);
                if (owner != 0L && owner != myId) continue;
                Vector3 spot = zdo.GetVec3(ZDOVars.s_spawnPoint, grave.transform.position);
                if (Utils.DistanceXZ(spot, pinPos) <= radius || Utils.DistanceXZ(grave.transform.position, pinPos) <= radius)
                    return true;
            }
            return false;
        }
    }
}
