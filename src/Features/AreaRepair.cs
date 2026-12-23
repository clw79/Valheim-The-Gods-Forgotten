using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: one hammer repair fixes every damaged piece around the one you hit.
    //
    // How vanilla works (Player.Repair, called when you swing the hammer with Repair selected):
    //  - It takes the piece you are hovering, checks CheckCanRemovePiece (the piece's crafting
    //    station must be in range, e.g. a stonecutter for stone) and ward access, then calls
    //    WearNTear.Repair() on that one piece. That sends a repair RPC to the piece's owner, so it
    //    works in multiplayer, and returns false if the piece is already at full health.
    //  - On success it plays the swing animation and the piece's place effect, shows "Repaired",
    //    and spends stamina, eitr and hammer durability once.
    //
    // What this feature does:
    //  - A prefix on Player.Repair runs the same checks on the hovered piece, then repairs every
    //    damaged piece (WearNTear.GetAllInstances) within Radius of it. Every extra piece must also
    //    pass ward access and, if RequireStation is on, have its crafting station in range, both
    //    checked silently so you don't get a wall of messages.
    //  - If anything was repaired it plays the vanilla swing, effect and message once ("Repaired 12
    //    pieces"), spends stamina/eitr once and durability once (or per piece if DurabilityPerPiece).
    //  - With the feature off, vanilla Player.Repair runs unchanged.
    [Feature(430)]
    internal static class AreaRepair
    {
        private const string Section = "AreaRepair";

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<float> Radius;
        internal static ConfigEntry<bool> RequireStation;
        internal static ConfigEntry<bool> DurabilityPerPiece;
        internal static ConfigEntry<int> MaxPieces;

        private static readonly Func<Player, Piece, bool> CheckCanRemovePiece =
            AccessTools.MethodDelegate<Func<Player, Piece, bool>>(
                AccessTools.Method(typeof(Player), "CheckCanRemovePiece"));
        private static readonly Func<Player, float> GetBuildStamina =
            AccessTools.MethodDelegate<Func<Player, float>>(
                AccessTools.Method(typeof(Player), "GetBuildStamina"));
        private static readonly AccessTools.FieldRef<Player, bool> NoPlacementCostRef =
            AccessTools.FieldRefAccess<Player, bool>("m_noPlacementCost");
        private static readonly AccessTools.FieldRef<Character, ZSyncAnimation> ZanimRef =
            AccessTools.FieldRefAccess<Character, ZSyncAnimation>("m_zanim");

        private static readonly List<WearNTear> Targets = new List<WearNTear>();
        private static readonly Dictionary<string, bool> StationCache = new Dictionary<string, bool>();

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Turn the AreaRepair feature on or off. When on, repairing a piece with the hammer " +
                "also repairs every damaged piece around it.");
            Radius = config.Bind(Section, "Radius", 10f,
                new ConfigDescription("How far around the piece you hit to repair, in metres.",
                    new AcceptableValueRange<float>(0f, 50f)));
            RequireStation = config.Bind(Section, "RequireStation", true,
                "Only repair pieces whose crafting station is in range, like vanilla (e.g. stone needs " +
                "a stonecutter nearby). Turn off to repair everything in the radius.");
            DurabilityPerPiece = config.Bind(Section, "DurabilityPerPiece", false,
                "Wear the hammer once for every piece repaired, instead of once per swing.");
            MaxPieces = config.Bind(Section, "MaxPieces", 500,
                new ConfigDescription("Most pieces one swing can repair.",
                    new AcceptableValueRange<int>(1, 5000)));

            Plugin.Harmony.PatchAll(typeof(RepairPatch));
        }

        [HarmonyPatch(typeof(Player), "Repair")]
        private static class RepairPatch
        {
            [HarmonyPriority(Priority.Low)]
            private static bool Prefix(Player __instance, ItemDrop.ItemData toolItem)
            {
                if (!Enabled.Value || __instance != Player.m_localPlayer) return true;
                try
                {
                    DoRepair(__instance, toolItem);
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError("AreaRepair failed, falling back to vanilla repair.\n" + ex);
                    return true;
                }
                return false;
            }
        }

        private static void DoRepair(Player player, ItemDrop.ItemData toolItem)
        {
            if (!player.InPlaceMode()) return;
            Piece hovered = player.GetHoveringPiece();
            if (!hovered) return;
            if (!CheckCanRemovePiece(player, hovered)) return; // vanilla message: missing station
            Vector3 center = hovered.transform.position;
            if (!PrivateArea.CheckAccess(center, 0f, true, false)) return; // vanilla message: ward

            // Collect targets: the hovered piece first, then the rest in range.
            Targets.Clear();
            StationCache.Clear();
            WearNTear hoveredWnt = hovered.GetComponent<WearNTear>();
            if (hoveredWnt) Targets.Add(hoveredWnt);

            float r = Radius.Value;
            float r2 = r * r;
            bool noStationCheck = !RequireStation.Value || NoPlacementCostRef(player) ||
                (ZoneSystem.instance != null && ZoneSystem.instance.GetGlobalKey(GlobalKeys.NoWorkbench));
            Vector3 playerPos = player.transform.position;
            int max = MaxPieces.Value;

            if (r > 0f)
            {
                foreach (WearNTear wnt in WearNTear.GetAllInstances())
                {
                    if (Targets.Count >= max) break;
                    if (!wnt || wnt == hoveredWnt) continue;
                    if ((wnt.transform.position - center).sqrMagnitude > r2) continue;
                    if (wnt.GetHealthPercentage() >= 1f) continue;
                    Piece piece = wnt.GetComponent<Piece>();
                    if (!piece) continue;
                    if (!noStationCheck && !StationInRange(piece, playerPos)) continue;
                    if (!PrivateArea.CheckAccess(wnt.transform.position, 0f, false, false)) continue;
                    Targets.Add(wnt);
                }
            }

            int repaired = 0;
            foreach (WearNTear wnt in Targets)
            {
                if (wnt.Repair()) repaired++;
            }
            Targets.Clear();

            if (repaired == 0)
            {
                player.Message(MessageHud.MessageType.TopLeft, hovered.m_name + " $msg_doesnotneedrepair");
                return;
            }

            // Vanilla feedback and costs, once per swing.
            player.FaceLookDirection();
            ZSyncAnimation zanim = ZanimRef(player);
            if (zanim != null) zanim.SetTrigger(toolItem.m_shared.m_attack.m_attackAnimation);
            hovered.m_placeEffect.Create(center, hovered.transform.rotation, null, 1f, -1, player.GetZDOID());

            string msg = repaired == 1
                ? Localization.instance.Localize("$msg_repaired", hovered.m_name)
                : "Repaired " + repaired + " pieces";
            player.Message(MessageHud.MessageType.TopLeft, msg);

            player.UseStamina(GetBuildStamina(player));
            player.UseEitr(toolItem.m_shared.m_attack.m_attackEitr);
            if (toolItem.m_shared.m_useDurability)
            {
                int wear = DurabilityPerPiece.Value ? repaired : 1;
                toolItem.m_durability = Mathf.Max(0f,
                    toolItem.m_durability - toolItem.m_shared.m_useDurabilityDrain * Game.m_durabilityRate * wear);
            }
        }

        private static bool StationInRange(Piece piece, Vector3 playerPos)
        {
            CraftingStation station = piece.m_craftingStation;
            if (station == null) return true;
            bool ok;
            if (!StationCache.TryGetValue(station.m_name, out ok))
            {
                ok = CraftingStation.HaveBuildStationInRange(station.m_name, playerPos) != null;
                StationCache[station.m_name] = ok;
            }
            return ok;
        }
    }
}
