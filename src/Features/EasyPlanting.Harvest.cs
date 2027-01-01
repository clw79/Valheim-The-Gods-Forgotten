using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Easy planting, part 3: Shift+E harvests everything ripe around you.
    //
    // How it works:
    //  - Crops, berry bushes, mushrooms, and the stones, flint and branches on the ground are all a Pickable in the game.
    //    Pressing E calls Pickable.Interact on the one you look at.
    //  - We look for Shift+E just before Player.Update handles the key, find every ripe Pickable (and full beehive) around,
    //    and call the same Interact on each. So drops, skill and bonus yield are the game's own.
    //  - Chests, doors and other things with their own Shift+E keep it.
    internal static partial class EasyPlanting
    {
        private static readonly MethodInfo HoneyLevel = AccessTools.Method(typeof(Beehive), "GetHoneyLevel");

        private static int _harvestFrame = -1;   // the frame in which Shift+E was ours
        private static bool _harvesting;

        private static bool CultivatorOut(Player player)
        {
            PieceTable tool = player.GetBuildTool();
            return tool != null && tool.m_pieces.Exists(p => p != null && p.GetComponent<Plant>() != null);
        }

        // True when Shift+E is for us. target is the thing you look at, if that can be harvested.
        private static bool WantsHarvest(Player player, out Component target)
        {
            target = null;
            if (!ZInput.GetButtonDown("Use") && !ZInput.GetButtonDown("JoyUse")) return false;
            if (!AltHeld() || Hud.InRadial() || !TakeInput(player)) return false;
            if (player.InAttack() || player.InDodge() || player.GetDoodadController() != null) return false;   // (a ship's rudder)
            // With a build tool out the game ignores E. The cultivator may harvest, except while its menu is open.
            if (player.InPlaceMode()) return !Hud.IsPieceSelectionVisible() && CultivatorOut(player);

            GameObject hover = player.GetHoverObject();
            Interactable thing = hover != null ? hover.GetComponentInParent<Interactable>() : null;
            if (thing == null) return true;   // nothing there, or something you can't use, like a sprout
            target = thing as Pickable;
            if (target == null && HarvestBeehives.Value) target = thing as Beehive;
            return target != null;
        }

        private static bool IsRipe(Component thing)
        {
            var pickable = thing as Pickable;
            if (pickable != null) return pickable.CanBePicked();
            return (int)HoneyLevel.Invoke(thing, null) > 0;
        }

        // Things you'd rather take on purpose: what SkipItems lists, and what makes its owners angry when it's taken.
        private static bool IsSkipped(Pickable p, HashSet<string> skip)
        {
            return p.m_aggravateRange > 0f || (p.m_itemPrefab != null && skip.Contains(p.m_itemPrefab.name));
        }

        private static void Harvest(Player player, Component target)
        {
            Vector3 centre = target != null ? target.transform.position : player.transform.position;
            string onlyKind = target != null && SameKindOnly.Value ? Utils.GetPrefabName(target.gameObject) : null;
            var skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in SkipItems.Value.Split(',')) skip.Add(name.Trim());

            var seen = new HashSet<Component>();
            var ripe = new List<Component>();
            if (target != null && seen.Add(target) && IsRipe(target)) ripe.Add(target);
            foreach (Collider c in Physics.OverlapSphere(centre, HarvestRadius.Value, ~0, QueryTriggerInteraction.Collide))
            {
                var pickable = c.GetComponentInParent<Pickable>();
                Component thing = pickable;
                if (thing == null && HarvestBeehives.Value)
                {
                    var hive = c.GetComponentInParent<Beehive>();
                    // A hive behind someone's ward would only flash the ward.
                    if (hive != null && PrivateArea.CheckAccess(hive.transform.position, 0f, false)) thing = hive;
                }
                if (thing == null || !seen.Add(thing) || !IsRipe(thing)) continue;
                if (pickable != null && IsSkipped(pickable, skip)) continue;
                if (onlyKind != null && Utils.GetPrefabName(thing.gameObject) != onlyKind) continue;
                ripe.Add(thing);
            }
            ripe.Sort((a, b) => (a.transform.position - centre).sqrMagnitude.CompareTo((b.transform.position - centre).sqrMagnitude));

            int count = Mathf.Min(ripe.Count, HarvestMax.Value);
            _harvesting = true;
            try
            {
                for (int i = 0; i < count; i++) ((Interactable)ripe[i]).Interact(player, false, false);
            }
            finally { _harvesting = false; }
            player.Message(MessageHud.MessageType.TopLeft, count > 0 ? "Harvested " + count : "Nothing ripe nearby");
        }

        // ---------------------------------------------------------------- replanting

        private static void ReplantCrop(Player player, Pickable crop)
        {
            if (crop.m_respawnTimeMinutes > 0f || crop.m_hideWhenPicked != null) return;   // this one grows back by itself
            Piece piece;
            if (!Seeds().TryGetValue(Utils.GetPrefabName(crop.gameObject), out piece)) return;
            player.StartCoroutine(ReplantLater(player, piece, crop, crop.transform.position, crop.transform.rotation));
        }

        // The crop disappears when its owner's computer says so, which can take a moment in multiplayer.
        private static IEnumerator ReplantLater(Player player, Piece piece, Pickable crop, Vector3 pos, Quaternion rot)
        {
            for (int i = 0; i < 20 && crop != null; i++) yield return new WaitForSeconds(0.2f);
            if (crop != null || player == null || player.IsDead()) yield break;
            bool free = IsFree(player, piece);
            if (!free && !HaveFor(player, piece, 1)) yield break;
            if (CheckGround(pos, piece, piece.GetComponent<Plant>()) != Player.PlacementStatus.Valid) yield break;
            PlantOne(player, piece, pos, rot, free);
        }

        [HarmonyPatch]
        private static class HarvestPatches
        {
            [HarmonyPrefix, HarmonyPriority(Priority.First)]
            [HarmonyPatch(typeof(Player), "Update")]
            private static void Key(Player __instance)
            {
                if (!Enabled.Value || !AreaHarvest.Value || __instance != Player.m_localPlayer) return;
                Component target;
                if (!WantsHarvest(__instance, out target)) return;
                _harvestFrame = Time.frameCount;
                try { Harvest(__instance, target); }
                catch (Exception ex) { Plugin.Log.LogWarning("EasyPlanting: harvesting the area failed: " + ex); }
            }

            // The game still handles the same E press right after, for the thing you look at. We already took it.
            private static bool AlreadyTaken()
            {
                return !_harvesting && _harvestFrame == Time.frameCount;
            }

            [HarmonyPrefix, HarmonyPriority(Priority.First)]
            [HarmonyPatch(typeof(Pickable), nameof(Pickable.Interact))]
            private static bool PickStart(Pickable __instance, Humanoid character, ref bool __result, out bool __state)
            {
                bool taken = AlreadyTaken();
                __state = !taken && Enabled.Value && Replant.Value && character == Player.m_localPlayer && __instance.CanBePicked();
                if (taken) __result = __instance.m_useInteractAnimation;
                return !taken;
            }

            [HarmonyPostfix]
            [HarmonyPatch(typeof(Pickable), nameof(Pickable.Interact))]
            private static void PickEnd(Pickable __instance, Humanoid character, bool __state)
            {
                if (__state) ReplantCrop((Player)character, __instance);
            }

            [HarmonyPrefix, HarmonyPriority(Priority.First)]
            [HarmonyPatch(typeof(Beehive), nameof(Beehive.Interact))]
            private static bool HoneyStart(ref bool __result)
            {
                if (!AlreadyTaken()) return true;
                __result = true;
                return false;
            }

            [HarmonyPostfix]
            [HarmonyPatch(typeof(Pickable), nameof(Pickable.GetHoverText))]
            private static void Hint(Pickable __instance, ref string __result)
            {
                if (!ShowHint.Value || !Enabled.Value || !AreaHarvest.Value) return;
                if (string.IsNullOrEmpty(__result) || !__instance.CanBePicked()) return;
                __result += Localization.instance.Localize(
                    "\n[<color=yellow><b>$KEY_AltPlace + $KEY_Use</b></color>] Harvest all nearby");
            }
        }
    }
}
