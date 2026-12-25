using System;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Plant everything, part 3: in the world.
    //
    //  - Pickable.RPC_Pick runs on the computer of the player who owns that piece of land, and drops the berries there.
    //    We drop the seed at the same moment.
    //  - Plant.Grow makes the grown bush. We note on it that you planted it (saved with the world), because the game has no
    //    way to remove a bush. With that note, the cultivator can dig it up again and leave wild ones alone.
    internal static partial class PlantEverything
    {
        private const string PlantedNote = "tgf_planted";

        internal static bool GrowsUnderRoof(GameObject sprout)
        {
            return AllowUnderRoof.Value && Utils.GetPrefabName(sprout).StartsWith(SproutPrefix, StringComparison.Ordinal);
        }

        private static Spec SpecOf(Pickable p)
        {
            Spec s;
            return ByGrown.TryGetValue(Utils.GetPrefabName(p.gameObject), out s) ? s : null;
        }

        // ---------------------------------------------------------------- digging up

        private static int _digMask;

        // The plant of ours you point at, or null.
        private static Pickable PlantedInView(Player player)
        {
            if (_digMask == 0)
                _digMask = LayerMask.GetMask("Default", "static_solid", "Default_small", "piece", "piece_nonsolid", "item", "terrain");
            Transform camera = GameCamera.instance.transform;
            RaycastHit hit;
            if (!Physics.Raycast(camera.position, camera.forward, out hit, 50f, _digMask)) return null;
            if (Vector3.Distance(hit.point, player.m_eye.position) > player.m_maxPlaceDistance) return null;
            Pickable p = hit.collider.GetComponentInParent<Pickable>();
            ZNetView view = p != null ? p.GetComponent<ZNetView>() : null;
            return view != null && view.IsValid() && view.GetZDO().GetBool(PlantedNote) && SpecOf(p) != null ? p : null;
        }

        private static void TryDigUp(Player player)
        {
            Pickable p = PlantedInView(player);
            if (p == null) return;
            Vector3 pos = p.transform.position;
            if (!PrivateArea.CheckAccess(pos))
            {
                player.Message(MessageHud.MessageType.Center, "$msg_privatezone");
                return;
            }
            Spec s = SpecOf(p);
            p.m_pickEffector.Create(pos, Quaternion.identity);
            p.GetComponent<ZNetView>().ClaimOwnership();
            ZNetScene.instance.Destroy(p.gameObject);
            foreach (Piece.Requirement r in s.Sprout.GetComponent<Piece>().m_resources)
            {
                ItemDrop drop = UnityEngine.Object.Instantiate(r.m_resItem.gameObject, pos + Vector3.up * 0.5f, Quaternion.identity)
                    .GetComponent<ItemDrop>();
                drop.SetStack(r.m_amount);
                ItemDrop.OnCreateNew(drop);
            }
            player.Message(MessageHud.MessageType.TopLeft, "Dug up: " + s.Name);
        }

        [HarmonyPatch]
        private static class WorldPatches
        {
            private static readonly Action<Pickable, GameObject, int, int> Drop =
                AccessTools.MethodDelegate<Action<Pickable, GameObject, int, int>>(AccessTools.Method(typeof(Pickable), "Drop"));
            private static readonly Func<Player, bool> TakeInput =
                AccessTools.MethodDelegate<Func<Player, bool>>(AccessTools.Method(typeof(Player), "TakeInput"));

            [HarmonyPrefix]
            [HarmonyPatch(typeof(Pickable), "RPC_Pick")]
            private static void PickStart(ZNetView ___m_nview, bool ___m_picked, out bool __state)
            {
                __state = ___m_nview.IsValid() && ___m_nview.IsOwner() && !___m_picked;
            }

            [HarmonyPostfix]
            [HarmonyPatch(typeof(Pickable), "RPC_Pick")]
            private static void PickEnd(Pickable __instance, bool __state)
            {
                if (!__state) return;
                Spec s = SpecOf(__instance);
                if (s == null || s.Seed == null || !IsOn(s) || UnityEngine.Random.value >= SeedDropChance.Value) return;
                Drop(__instance, s.Seed, 2, SeedDropAmount.Value);
            }

            [HarmonyPostfix]
            [HarmonyPatch(typeof(Plant), "Grow")]
            private static void Grown(Plant __instance, GameObject __result)
            {
                if (__result == null || __result.GetComponent<Pickable>() == null) return;
                if (!Utils.GetPrefabName(__instance.gameObject).StartsWith(SproutPrefix, StringComparison.Ordinal)) return;
                ZNetView view = __result.GetComponent<ZNetView>();
                if (view != null && view.IsValid()) view.GetZDO().Set(PlantedNote, true);
            }

            [HarmonyPrefix]
            [HarmonyPatch(typeof(Plant), "HaveRoof")]
            private static bool Roof(Plant __instance, ref bool __result)
            {
                if (!GrowsUnderRoof(__instance.gameObject)) return true;
                __result = false;
                return false;
            }

            // With the cultivator out the game does nothing for a grown bush, so the Remove button is free there.
            [HarmonyPostfix]
            [HarmonyPatch(typeof(Player), "Update")]
            private static void RemoveKey(Player __instance)
            {
                if (!DigUp.Value || !Enabled.Value || __instance != Player.m_localPlayer || !__instance.InPlaceMode()) return;
                if (!ZInput.GetButtonDown("Remove") && !ZInput.GetButtonDown("JoyRemove")) return;
                if (ZInput.GetButton("AltPlace") || ZInput.GetButton("JoyAltKeys")) return;   // that is "copy this piece"
                if (Hud.IsPieceSelectionVisible() || Hud.InRadial() || !TakeInput(__instance)) return;
                PieceTable tool = __instance.GetBuildTool();
                if (tool == null || !tool.m_pieces.Exists(p => p != null && p.GetComponent<Plant>() != null)) return;
                TryDigUp(__instance);
            }
        }
    }
}
