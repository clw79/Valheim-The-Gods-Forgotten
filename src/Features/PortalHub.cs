using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: walk into any portal and pick where to go from a list of every named portal.
    // Ported from Realms Reforged's PortalHub. The list window itself is in PortalHub.Menu.cs.
    //
    // How the normal game works:
    //  - A portal's name is its "tag". E on a portal opens TextInput with a 10 character limit.
    //  - The server pairs portals with the same tag by storing a "connection" on both.
    //    TeleportWorld.HaveTarget and TargetFound read that connection; they decide the glow.
    //  - TeleportWorldTrigger.OnTriggerEnter calls TeleportWorld.Teleport(player), which checks the
    //    "no portals" world settings and the ore rule and then sends the player to the other portal.
    //  - The server knows every portal (ZDOMan.GetPortalList). Another player's game only knows the
    //    portals it has been sent, so it can't list far-away ones by itself.
    //
    // What this feature does:
    //  - A prefix on Teleport opens the list instead of using the pairing.
    //  - When you play alone or host, the list is already complete. When you join someone else, your
    //    game asks the server for it (RpcRequest) and the server answers (RpcList). If no answer comes
    //    within ServerTimeout, the portals your own game knows about are shown.
    //  - Picking a portal first gets the list again, because someone may have removed or rebuilt that
    //    portal while the window was open. If it's still there, the game's own checks run and you come
    //    out at the same spot as in the normal game.
    // Nothing new is saved in the world. With the feature off, portals pair by name again.
    [Feature(560)]
    internal static class PortalHub
    {
        private const string Section = "PortalHub";
        private const string RpcRequest = "TGF_PortalHub_Request";
        private const string RpcList = "TGF_PortalHub_List";

        internal enum SortOrder { Name, Distance }

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<int> NameLength;
        internal static ConfigEntry<SortOrder> SortBy;
        internal static ConfigEntry<bool> ShowDistance;
        internal static ConfigEntry<bool> AllowAllItems;
        internal static ConfigEntry<float> ServerTimeout;
        internal static ConfigEntry<bool> PlaceInsideWalls;

        internal struct Entry
        {
            public ZDOID Id;
            public string Name;
            public Vector3 Pos;
            public Quaternion Rot;
        }

        private static readonly AccessTools.FieldRef<TeleportWorld, ZNetView> NView =
            AccessTools.FieldRefAccess<TeleportWorld, ZNetView>("m_nview");

        // The one question waiting for the server's answer. The bool says whether the list is complete.
        private static int _requestId;
        private static Action<List<Entry>, bool> _pending;
        private static float _pendingSince;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Walking into a portal opens a list of every named portal and you pick where to go. " +
                "Off = portals pair by matching names, like the normal game.");
            NameLength = config.Bind(Section, "NameLength", 32,
                new ConfigDescription("Longest portal name you can type (the normal game allows 10).",
                    new AcceptableValueRange<int>(10, 64)));
            SortBy = config.Bind(Section, "SortBy", SortOrder.Name,
                "Order of the list: Name (A to Z) or Distance (nearest first).");
            ShowDistance = config.Bind(Section, "ShowDistance", true,
                "Show how far away each portal is.");
            AllowAllItems = config.Bind(Section, "AllowAllItems", false,
                "Let every portal carry ore, metal and other items the game blocks. Off = the normal rule.");
            ServerTimeout = config.Bind(Section, "ServerTimeout", 2f,
                new ConfigDescription("Multiplayer: seconds to wait for the server's portal list before showing only the " +
                    "portals your own game knows about (happens when the server doesn't run this mod).",
                    new AcceptableValueRange<float>(0.5f, 10f)));
            PlaceInsideWalls = config.Bind(Section, "PlaceInsideWalls", true,
                "Let portals be built overlapping walls, floors, rock and other objects. Works even when Enabled is off.");

            Plugin.Harmony.PatchAll(typeof(Patches));
        }

        internal static bool IsOn { get { return Enabled != null && Enabled.Value; } }

        // The name stored on a portal, without colour tags. Empty if it has none.
        private static string StoredName(ZDO zdo)
        {
            if (zdo == null) return "";
            return Clean(zdo.GetString(ZDOVars.s_tag, ""));
        }

        private static string Clean(string name)
        {
            return string.IsNullOrEmpty(name) ? "" : name.RemoveRichTextTags().Trim();
        }

        // ---------- the list, from our own game or from the server ----------

        private static List<Entry> BuildLocalList()
        {
            var list = new List<Entry>();
            if (ZDOMan.instance == null) return list;
            foreach (ZDO zdo in ZDOMan.instance.GetPortalList())
            {
                if (zdo == null || !zdo.IsValid()) continue;
                string name = StoredName(zdo);
                if (name.Length == 0) continue;
                list.Add(new Entry { Id = zdo.m_uid, Name = name, Pos = zdo.GetPosition(), Rot = zdo.GetRotation() });
            }
            return list;
        }

        private static void RegisterRpcs()
        {
            if (ZRoutedRpc.instance == null) return;
            ZRoutedRpc.instance.Register<int>(RpcRequest, OnRequest);
            ZRoutedRpc.instance.Register<ZPackage>(RpcList, OnList);
        }

        // On the server: send every named portal back to the player who asked.
        private static void OnRequest(long sender, int requestId)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer()) return;
            List<Entry> list = BuildLocalList();
            var pkg = new ZPackage();
            pkg.Write(requestId);
            pkg.Write(list.Count);
            foreach (Entry e in list)
            {
                pkg.Write(e.Id);
                pkg.Write(e.Name);
                pkg.Write(e.Pos);
                pkg.Write(e.Rot);
            }
            ZRoutedRpc.instance.InvokeRoutedRPC(sender, RpcList, pkg);
        }

        // On the player's side: the server's answer. Only the server is believed, and only for the
        // question asked last.
        private static void OnList(long sender, ZPackage pkg)
        {
            try
            {
                ZNetPeer server = ZNet.instance != null ? ZNet.instance.GetServerPeer() : null;
                if (_pending == null || server == null || sender != server.m_uid) return;
                if (pkg.ReadInt() != _requestId) return;
                int count = pkg.ReadInt();
                var list = new List<Entry>();
                for (int i = 0; i < count; i++)
                {
                    var e = new Entry();
                    e.Id = pkg.ReadZDOID();
                    e.Name = Clean(pkg.ReadString());
                    e.Pos = pkg.ReadVector3();
                    e.Rot = pkg.ReadQuaternion();
                    if (e.Name.Length > 0) list.Add(e);
                }
                Answer(list, true);
            }
            catch (Exception ex)
            {
                // The question stays open, so the timeout still brings up our own list.
                Plugin.Log.LogWarning("PortalHub: could not read the server's portal list. " + ex.Message);
            }
        }

        private static void Answer(List<Entry> list, bool complete)
        {
            Action<List<Entry>, bool> callback = _pending;
            _pending = null;
            if (callback != null) callback(list, complete);
        }

        private static void RequestList(Action<List<Entry>, bool> callback)
        {
            _pending = callback;
            ZNetPeer server = ZNet.instance != null && !ZNet.instance.IsServer() ? ZNet.instance.GetServerPeer() : null;
            if (server == null || ZRoutedRpc.instance == null)
            {
                Answer(BuildLocalList(), true);
                return;
            }
            _requestId++;
            _pendingSince = Time.unscaledTime;
            ZRoutedRpc.instance.InvokeRoutedRPC(server.m_uid, RpcRequest, _requestId);
        }

        // Called by the open window, so a server without the mod still gives a list.
        internal static void CheckTimeout()
        {
            if (_pending == null || Time.unscaledTime - _pendingSince < ServerTimeout.Value) return;
            Plugin.Log.LogWarning("PortalHub: no portal list from the server (does it run The Gods Forgotten?). " +
                                  "Showing the portals this game knows about.");
            Answer(BuildLocalList(), false);
        }

        internal static void CancelPending() { _pending = null; }

        // ---------- walking into a portal ----------

        // Returns false when the window can't be shown, so the game's own portal code runs instead.
        private static bool OnEnterPortal(TeleportWorld portal, Player player)
        {
            ZNetView nview = NView(portal);
            if (nview == null || !nview.IsValid()) return false;
            PortalHubMenu menu = PortalHubMenu.Instance;
            if (menu == null) return false;
            if (menu.IsOpenFor(portal)) return true;
            ZDOID self = nview.GetZDO().m_uid;
            if (!menu.Open(portal, Clean(portal.GetText()))) return false;
            RequestList((list, complete) =>
            {
                if (!menu.IsOpenFor(portal)) return;
                Vector3 from = player != null ? player.transform.position : portal.transform.position;
                Prepare(list, self, from);
                menu.SetEntries(list, from, complete);
            });
            return true;
        }

        // Takes out the portal you're standing in and sorts the rest.
        private static void Prepare(List<Entry> list, ZDOID self, Vector3 from)
        {
            list.RemoveAll(e => e.Id == self);
            bool byDistance = SortBy.Value == SortOrder.Distance;
            list.Sort((a, b) =>
            {
                int c = byDistance ? 0 : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                return c != 0 ? c : Vector3.Distance(from, a.Pos).CompareTo(Vector3.Distance(from, b.Pos));
            });
        }

        // A portal was picked: look it up again before travelling. A portal keeps its id for as long as
        // it stands, and a rebuilt one gets a new id. askServer is false when the server didn't answer
        // the first time; then only our own game's portals can be checked.
        internal static void Travel(PortalHubMenu menu, TeleportWorld portal, Entry target, bool askServer)
        {
            Action<List<Entry>, bool> answer = (list, complete) =>
            {
                if (!menu.IsOpenFor(portal)) return;
                if (askServer && !complete)
                {
                    // Our own game's list can be out of date or incomplete, so don't guess.
                    menu.CheckFailed("The server didn't answer, so that portal couldn't be checked. Try again.");
                    return;
                }
                int i = list.FindIndex(e => e.Id == target.Id);
                if (i >= 0)
                {
                    menu.Close();
                    TeleportTo(portal, list[i]);   // the position as it is now
                    return;
                }
                ZNetView nview = NView(portal);
                if (nview == null || !nview.IsValid()) return;
                Vector3 from = Player.m_localPlayer.transform.position;
                Prepare(list, nview.GetZDO().m_uid, from);
                menu.SetEntries(list, from, askServer);
                menu.CheckFailed("That portal is gone or has no name now, so the list was refreshed.");
            };
            if (askServer) RequestList(answer);
            else answer(BuildLocalList(), false);
        }

        // The checks and the exit spot are the same as in the game's TeleportWorld.Teleport.
        private static void TeleportTo(TeleportWorld portal, Entry target)
        {
            Player player = Player.m_localPlayer;
            if (portal == null || player == null || player.IsDead() || player.IsTeleporting()) return;
            ZoneSystem zs = ZoneSystem.instance;
            if (zs.GetGlobalKey(GlobalKeys.NoPortals))
            {
                player.Message(MessageHud.MessageType.Center, "$msg_blocked");
                return;
            }
            float bosses;
            if (zs.GetGlobalKey(GlobalKeys.NoBossPortals) && (RandEventSystem.instance.GetBossEvent() != null ||
                (zs.GetGlobalKey(GlobalKeys.activeBosses, out bosses) && bosses > 0f)))
            {
                player.Message(MessageHud.MessageType.Center, "$msg_blockedbyboss");
                return;
            }
            if (!player.IsTeleportable(portal.m_allowAllItems || AllowAllItems.Value))
            {
                player.Message(MessageHud.MessageType.Center, "$msg_noteleport");
                return;
            }
            Vector3 pos = target.Pos + target.Rot * Vector3.forward * portal.m_exitDistance + Vector3.up;
            if (player.TeleportTo(pos, target.Rot, true))
                Game.instance.IncrementPlayerStat(PlayerStatType.PortalsUsed);
        }

        // ---------- hooks into the game ----------

        [HarmonyPatch]
        private static class Patches
        {
            // Game.Start runs once per world, after the network is ready.
            [HarmonyPatch(typeof(Game), "Start")]
            [HarmonyPostfix]
            private static void GameStart()
            {
                try { RegisterRpcs(); }
                catch (Exception ex) { Plugin.Log.LogError("PortalHub: setting up the server messages failed. " + ex); }
            }

            // Our window lives beside the game's HUD.
            [HarmonyPatch(typeof(Hud), "Awake")]
            [HarmonyPostfix]
            private static void HudAwake(Hud __instance)
            {
                if (__instance.m_rootObject == null) return;
                Transform canvas = __instance.m_rootObject.transform.parent;
                if (canvas == null) canvas = __instance.m_rootObject.transform;
                var go = new GameObject("TheGodsForgotten_PortalHub", typeof(RectTransform));
                go.layer = canvas.gameObject.layer;
                go.transform.SetParent(canvas, false);
                go.AddComponent<PortalHubMenu>();
            }

            [HarmonyPatch(typeof(TeleportWorld), "Teleport")]
            [HarmonyPrefix]
            private static bool Teleport(TeleportWorld __instance, Player player)
            {
                if (!IsOn || player == null || player != Player.m_localPlayer) return true;
                try { return !OnEnterPortal(__instance, player); }
                catch (Exception ex)
                {
                    Plugin.Log.LogError("PortalHub: " + ex);
                    return true;
                }
            }

            // Every portal leads somewhere now, so every portal counts as connected and glows.
            [HarmonyPatch(typeof(TeleportWorld), "TargetFound")]
            [HarmonyPostfix]
            private static void TargetFound(ref bool __result) { if (IsOn) __result = true; }

            [HarmonyPatch(typeof(TeleportWorld), "HaveTarget")]
            [HarmonyPostfix]
            private static void HaveTarget(ref bool __result) { if (IsOn) __result = true; }

            [HarmonyPatch(typeof(TeleportWorld), "GetHoverText")]
            [HarmonyPostfix]
            private static void HoverText(TeleportWorld __instance, ref string __result)
            {
                if (!IsOn) return;
                ZNetView nview = NView(__instance);
                if (nview == null || !nview.IsValid()) return;
                string name = Clean(__instance.GetText());
                string text = "$piece_portal " + (name.Length > 0 ? "\"" + name + "\"" : "<color=#aaaaaa>(no name)</color>") +
                              "\nWalk in to pick a destination" +
                              "\n[<color=yellow><b>$KEY_Use</b></color>] Set name";
                if (name.Length == 0) text += "\n<color=#aaaaaa>Name it to list it in other portals</color>";
                __result = Localization.instance.Localize(text);
            }

            // Longer names: the game passes a limit of 10 when the text box is for a portal.
            [HarmonyPatch(typeof(TextInput), "RequestText")]
            [HarmonyPrefix]
            private static void RequestText(TextReceiver sign, ref int charLimit)
            {
                if (IsOn && sign is TeleportWorld) charLimit = Mathf.Max(charLimit, NameLength.Value);
            }

            // Player.UpdatePlacementGhost turns the portal's ghost red when this says it overlaps something.
            [HarmonyPatch(typeof(Player), "TestGhostClipping")]
            [HarmonyPostfix]
            private static void GhostClipping(GameObject ghost, ref bool __result)
            {
                if (!__result || !PlaceInsideWalls.Value || ghost == null) return;
                if (ghost.GetComponentInChildren<TeleportWorld>(true) != null) __result = false;
            }

            // While the window is open: no walking, looking or hotbar, and the mouse is free. This also
            // covers the frame it closes, so the 1-9, Enter or Esc that closed it does nothing else.
            [HarmonyPatch(typeof(Player), "TakeInput")]
            [HarmonyPostfix]
            private static void PlayerTakeInput(ref bool __result) { if (PortalHubMenu.BlocksInput) __result = false; }

            [HarmonyPatch(typeof(PlayerController), "TakeInput")]
            [HarmonyPostfix]
            private static void ControllerTakeInput(ref bool __result) { if (PortalHubMenu.BlocksInput) __result = false; }

            [HarmonyPatch(typeof(GameCamera), "UpdateMouseCapture")]
            [HarmonyPostfix]
            private static void MouseCapture()
            {
                if (!PortalHubMenu.IsOpen) return;
                ZCursor.LockState = CursorLockMode.None;
                ZCursor.Show();
            }

            // Esc closes our window, not opens the game menu.
            [HarmonyPatch(typeof(Menu), "Update")]
            [HarmonyPrefix]
            private static bool MenuUpdate() { return !PortalHubMenu.BlocksInput; }

            // Enter picks a portal, not opens the chat.
            [HarmonyPatch(typeof(Chat), "Update")]
            [HarmonyPrefix]
            private static bool ChatUpdate() { return !PortalHubMenu.BlocksInput; }
        }
    }
}
