using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: a "flat" mode for the hoe's Level ground, so the ground comes out completely flat.
    //
    // How the game works:
    //  - Level ground places a TerrainOp prefab. Player.UpdatePlacementGhost puts its ghost at the height
    //    under your feet (or under the crosshair while the Alternative placement key is held), so the
    //    height is read again on every swing: walk onto a slope and the next swing follows it.
    //  - The swing is sent to whoever owns that piece of land, and TerrainComp does the work there.
    //    LevelTerrain moves every ground point in the circle to exactly the swing's height. A tool that
    //    also smooths then runs SmoothTerrain over the same points. That still sees the ground as it was
    //    before the swing, so it pushes the levelled points up to 1 m past the height again.
    //  - Only the position and the tool's name are sent. Other settings changed on the placed tool are lost.
    //
    // Flat mode:
    //  1. Locks one height. The first swing takes the ground under your feet, and every later swing uses that
    //     same height wherever you stand, until you ask for a new one.
    //  2. Adds the size, shape and edge to the end of the message, and does the levelling with those. The edge
    //     is blended only outside the flat part. If the land is owned by a player without this mod, their
    //     game ignores the extra part and does a normal swing at the locked height.
    [Feature(750)]
    internal static class FlatLevel
    {
        private const string Section = "FlatLevel";
        private const int Magic = 0x54474631;   // marks our extra part in the message ("TGF1")
        private const float MaxRadius = 8f;
        private const float MaxEdge = 4f;

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<KeyboardShortcut> ToggleKey;
        internal static ConfigEntry<bool> StartInFlatMode;
        internal static ConfigEntry<KeyboardShortcut> RaiseKey;
        internal static ConfigEntry<KeyboardShortcut> LowerKey;
        internal static ConfigEntry<float> AdjustStep;
        internal static ConfigEntry<float> ForgetDistance;
        internal static ConfigEntry<float> HeightSnap;
        internal static ConfigEntry<float> SizeMultiplier;
        internal static ConfigEntry<float> EdgeWidth;
        internal static ConfigEntry<bool> SquareShape;
        internal static ConfigEntry<string> Tools;

        // The tool's settings plus our edge. Being its own type is how the ground code recognises a flat swing.
        private sealed class FlatSettings : TerrainOp.Settings
        {
            internal float Edge;
        }

        private static readonly AccessTools.FieldRef<Player, GameObject> GhostRef =
            AccessTools.FieldRefAccess<Player, GameObject>("m_placementGhost");
        private static readonly AccessTools.FieldRef<TerrainComp, Heightmap> TcHmap =
            AccessTools.FieldRefAccess<TerrainComp, Heightmap>("m_hmap");
        private static readonly AccessTools.FieldRef<TerrainComp, int> TcWidth =
            AccessTools.FieldRefAccess<TerrainComp, int>("m_width");
        private static readonly AccessTools.FieldRef<TerrainComp, float[]> TcLevel =
            AccessTools.FieldRefAccess<TerrainComp, float[]>("m_levelDelta");
        private static readonly AccessTools.FieldRef<TerrainComp, float[]> TcSmooth =
            AccessTools.FieldRefAccess<TerrainComp, float[]>("m_smoothDelta");
        private static readonly AccessTools.FieldRef<TerrainComp, bool[]> TcModified =
            AccessTools.FieldRefAccess<TerrainComp, bool[]>("m_modifiedHeight");
        private static readonly FieldInfo[] SettingsFields =
            typeof(TerrainOp.Settings).GetFields(BindingFlags.Public | BindingFlags.Instance);

        private static bool _flatMode;
        private static readonly HashSet<string> ToolNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> LoggedTools = new HashSet<string>();

        // The locked height, and the character it belongs to (another character or world starts fresh).
        private static bool _hasHeight;
        private static float _height;
        private static Vector3 _lastSwing;
        private static Player _heightOwner;

        // The tool now shown as a ghost, looked up once per ghost.
        private static GameObject _ghost;
        private static TerrainOp _ghostTool;
        private static Vector3 _ghostScale;
        private static float _ghostTarget;

        private static bool _placing;          // our own player is placing something right now
        private static TerrainOp _sending;     // the flat swing being sent right now
        private static float _sendingRadius;
        private static FlatSettings _working;  // the flat swing being carried out right now

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Turn the FlatLevel feature on or off. When off, the hoe levels exactly like the normal game.");
            ToggleKey = config.Bind(Section, "ToggleKey", new KeyboardShortcut(KeyCode.F7),
                "With Level ground selected on the hoe: switches between flat levelling and the game's normal levelling. " +
                "Switching also forgets the locked height, so the next flat swing picks a new one. None = no key.");
            StartInFlatMode = config.Bind(Section, "StartInFlatMode", true,
                "Start the game in flat mode (true) or with normal levelling (false).");
            RaiseKey = config.Bind(Section, "RaiseKey", new KeyboardShortcut(KeyCode.PageUp),
                "In flat mode: raise the locked height by AdjustStep. None = no key.");
            LowerKey = config.Bind(Section, "LowerKey", new KeyboardShortcut(KeyCode.PageDown),
                "In flat mode: lower the locked height by AdjustStep. None = no key.");
            AdjustStep = config.Bind(Section, "AdjustStep", 0.25f,
                new ConfigDescription("How many metres RaiseKey and LowerKey move the locked height.",
                    new AcceptableValueRange<float>(0.05f, 2f)));
            ForgetDistance = config.Bind(Section, "ForgetDistance", 40f,
                new ConfigDescription("Pick a new height when you level more than this many metres (sideways) from your " +
                    "last flat swing. 0 = keep the height until you change it.",
                    new AcceptableValueRange<float>(0f, 500f)));
            HeightSnap = config.Bind(Section, "HeightSnap", 0f,
                new ConfigDescription("Round each new height to a multiple of this many metres (for example 0.5 or 1), so " +
                    "separate platforms line up. 0 = no rounding.",
                    new AcceptableValueRange<float>(0f, 4f)));
            SizeMultiplier = config.Bind(Section, "SizeMultiplier", 1f,
                new ConfigDescription("Size of the flat area, as a multiple of the tool's normal size (never more than 8 m " +
                    "from the middle).",
                    new AcceptableValueRange<float>(0.5f, 4f)));
            EdgeWidth = config.Bind(Section, "EdgeWidth", 1f,
                new ConfigDescription("How many metres around the flat area are blended into the land. 0 = a sharp edge.",
                    new AcceptableValueRange<float>(0f, MaxEdge)));
            SquareShape = config.Bind(Section, "SquareShape", false,
                "Flatten a square instead of a circle. The square follows the world's north, not your view.");
            Tools = config.Bind(Section, "Tools", "mud_road_v2",
                "Which tools flat mode works on, as prefab names with commas between them. mud_road_v2 is the hoe's Level ground.");

            _flatMode = StartInFlatMode.Value;
            ReadTools();
            Tools.SettingChanged += (s, e) => ReadTools();

            Plugin.Harmony.PatchAll(typeof(PlacePatches));
            Plugin.Harmony.PatchAll(typeof(MessagePatches));
            Plugin.Harmony.PatchAll(typeof(GroundPatches));
        }

        private static void ReadTools()
        {
            ToolNames.Clear();
            foreach (string name in Tools.Value.Split(','))
                if (name.Trim().Length > 0) ToolNames.Add(name.Trim());
            if (_ghost != null) _ghost.transform.localScale = _ghostScale;
            _ghost = null;
        }

        // ---------------------------------------------------------------- the tool and its height

        private static bool IsFlatTool(TerrainOp op)
        {
            if (op == null || op.m_settings == null) return false;
            string name = Utils.GetPrefabName(op.gameObject.name);
            if (ToolNames.Contains(name)) return true;
            if (op.m_settings.m_level && LoggedTools.Add(name))
                Plugin.Log.LogInfo("FlatLevel: the tool " + name + " also levels ground. Add it to Tools to use flat mode with it.");
            return false;
        }

        // The ghost's tool if flat mode can work on it, or null.
        private static TerrainOp GhostTool(Player player)
        {
            GameObject ghost = GhostRef(player);
            if (ghost == null) return null;
            if (ghost != _ghost)
            {
                _ghost = ghost;
                _ghostScale = ghost.transform.localScale;
                TerrainOp op = ghost.GetComponent<TerrainOp>();
                _ghostTool = IsFlatTool(op) ? op : null;
            }
            return _ghostTool;
        }

        private static float ToolRadius(TerrainOp.Settings s)
        {
            return s.m_level ? s.m_levelRadius : s.GetRadius();
        }

        private static float FlatRadius(TerrainOp.Settings s)
        {
            return Mathf.Clamp(ToolRadius(s) * SizeMultiplier.Value, 0.5f, MaxRadius);
        }

        // Same test the game uses for its Alternative placement key.
        private static bool AltHeld(Player player)
        {
            if (ZInput.IsNonClassicFunctionality() && ZInput.IsGamepadActive()) return player.AlternativePlacementActive;
            return ZInput.GetButton("AltPlace") || (ZInput.GetButton("JoyAltPlace") && !ZInput.GetButton("JoyRotate"));
        }

        private static float GroundUnder(Player player)
        {
            return ZoneSystem.instance != null
                ? ZoneSystem.instance.GetGroundHeight(player.transform.position)
                : player.transform.position.y;
        }

        private static bool HeightLockedFor(Player player, Vector3 at)
        {
            if (!_hasHeight || _heightOwner != player) return false;
            float forget = ForgetDistance.Value;
            float dx = at.x - _lastSwing.x, dz = at.z - _lastSwing.z;
            return forget <= 0f || dx * dx + dz * dz <= forget * forget;
        }

        // The height a swing here would level to. Holding the Alternative placement key takes the aimed height.
        private static float TargetHeight(Player player, Vector3 aimed)
        {
            bool alt = AltHeld(player);
            if (!alt && HeightLockedFor(player, aimed)) return _height;
            float height = alt ? aimed.y : GroundUnder(player);
            float snap = HeightSnap.Value;
            return snap > 0f ? Mathf.Round(height / snap) * snap : height;
        }

        private static void LockHeight(Player player, float height, Vector3 at)
        {
            bool changed = !_hasHeight || _heightOwner != player || !Mathf.Approximately(height, _height);
            _hasHeight = true;
            _heightOwner = player;
            _height = height;
            _lastSwing = at;
            if (changed) Message(player, "Flat ground height: " + height.ToString("0.00") + " m");
        }

        private static void Message(Player player, string text)
        {
            player.Message(MessageHud.MessageType.TopLeft, text);
        }

        private static bool Pressed(ConfigEntry<KeyboardShortcut> entry)
        {
            return entry.Value.MainKey != KeyCode.None && entry.Value.IsDown();
        }

        private static void CheckKeys(Player player)
        {
            if (Pressed(ToggleKey))
            {
                _flatMode = !_flatMode;
                _hasHeight = false;
                Message(player, _flatMode ? "Level ground: flat, keeps one height" : "Level ground: normal, follows the land");
                return;
            }
            if (!_flatMode) return;
            int dir = Pressed(RaiseKey) ? 1 : Pressed(LowerKey) ? -1 : 0;
            if (dir == 0) return;
            Vector3 at = player.transform.position;
            float start = HeightLockedFor(player, at) ? _height : GroundUnder(player);
            LockHeight(player, start + dir * AdjustStep.Value, at);
        }

        // ---------------------------------------------------------------- your side: ghost and swing

        [HarmonyPatch]
        private static class PlacePatches
        {
            [HarmonyPostfix]
            [HarmonyPatch(typeof(Player), "Update")]
            private static void Keys(Player __instance)
            {
                if (!Enabled.Value || __instance != Player.m_localPlayer) return;
                if (GhostTool(__instance) != null && Util.CanUseHotkeys()) CheckKeys(__instance);
            }

            // Show the ghost at the height and size the ground will get. The game sets the ghost's position
            // again every time, so ours is never moved twice.
            [HarmonyPostfix]
            [HarmonyPatch(typeof(Player), "UpdatePlacementGhost")]
            private static void Ghost(Player __instance)
            {
                if (__instance != Player.m_localPlayer) return;
                TerrainOp op = GhostTool(__instance);
                if (op == null || !op.gameObject.activeSelf) return;
                Transform ghost = op.transform;
                if (!Enabled.Value || !_flatMode)
                {
                    ghost.localScale = _ghostScale;
                    return;
                }
                Vector3 pos = ghost.position;
                _ghostTarget = TargetHeight(__instance, pos);
                pos.y = _ghostTarget - op.m_settings.m_levelOffset;   // the game adds the offset back
                ghost.position = pos;
                float size = FlatRadius(op.m_settings) / Mathf.Max(0.1f, ToolRadius(op.m_settings));
                ghost.localScale = Vector3.Scale(_ghostScale, new Vector3(size, 1f, size));
            }

            // Only tools placed by our own player are changed, never those of other players or mods.
            [HarmonyPrefix]
            [HarmonyPatch(typeof(Player), "PlacePiece")]
            private static void PlaceStart(Player __instance)
            {
                _placing = __instance == Player.m_localPlayer;
            }

            [HarmonyFinalizer]
            [HarmonyPatch(typeof(Player), "PlacePiece")]
            private static void PlaceEnd()
            {
                _placing = false;
            }

            // Awake finds the land within the tool's radius and sends the swing to each 64 m square of it.
            [HarmonyPrefix]
            [HarmonyPatch(typeof(TerrainOp), "Awake")]
            private static void SwingStart(TerrainOp __instance)
            {
                if (!_placing || !Enabled.Value || !_flatMode || TerrainOp.m_forceDisableTerrainOps) return;
                if (!IsFlatTool(__instance)) return;
                LockHeight(Player.m_localPlayer, _ghostTarget, __instance.transform.position);
                _sending = __instance;
                // This placed copy only: make the search reach the whole area, edge included, so a swing next to
                // a square's border also changes the land across it.
                TerrainOp.Settings s = __instance.m_settings;
                _sendingRadius = FlatRadius(s);
                s.m_smooth = true;
                s.m_smoothRadius = _sendingRadius + EdgeWidth.Value + 1f;
            }

            [HarmonyFinalizer]
            [HarmonyPatch(typeof(TerrainOp), "Awake")]
            private static void SwingEnd()
            {
                _sending = null;
            }
        }

        // ---------------------------------------------------------------- the message to the land's owner

        [HarmonyPatch(typeof(TerrainOp.Settings))]
        private static class MessagePatches
        {
            // The game writes the tool's name last, so our part goes after everything it reads.
            [HarmonyPostfix]
            [HarmonyPatch("Serialize")]
            private static void Write(TerrainOp.Settings __instance, ZPackage pkg)
            {
                if (_sending == null || _sending.m_settings != __instance) return;
                pkg.Write(Magic);
                pkg.Write(_sendingRadius);
                pkg.Write(EdgeWidth.Value);
                pkg.Write(SquareShape.Value);
            }

            [HarmonyPostfix]
            [HarmonyPatch("Deserialize")]
            private static void Read(ZPackage pkg, ref TerrainOp.Settings __result)
            {
                const int ourSize = 4 + 4 + 4 + 1;
                if (__result == null || pkg.Size() - pkg.GetPos() != ourSize) return;
                if (pkg.ReadInt() != Magic) return;
                float radius = pkg.ReadSingle();
                float edge = pkg.ReadSingle();
                bool square = pkg.ReadBool();
                if (float.IsNaN(radius) || float.IsNaN(edge)) return;

                // __result is the tool's shared prefab settings, so change a copy.
                var flat = new FlatSettings();
                foreach (FieldInfo field in SettingsFields) field.SetValue(flat, field.GetValue(__result));
                radius = Mathf.Clamp(radius, 0.5f, MaxRadius);
                flat.m_paintRadius *= radius / Mathf.Max(0.1f, ToolRadius(__result));
                flat.Edge = Mathf.Clamp(edge, 0f, MaxEdge);
                flat.m_level = true;
                flat.m_levelRadius = radius;
                flat.m_square = square;
                flat.m_raise = false;
                flat.m_smooth = flat.Edge > 0f;
                flat.m_smoothRadius = radius + flat.Edge;
                __result = flat;
            }
        }

        // ---------------------------------------------------------------- the land owner's side

        [HarmonyPatch(typeof(TerrainComp))]
        private static class GroundPatches
        {
            [HarmonyPrefix]
            [HarmonyPatch("InternalDoOperation")]
            private static void WorkStart(TerrainOp.Settings modifier)
            {
                _working = modifier as FlatSettings;
            }

            [HarmonyFinalizer]
            [HarmonyPatch("InternalDoOperation")]
            private static void WorkEnd()
            {
                _working = null;
            }

            // The game's LevelTerrain has just made the inside exactly flat. Instead of the game's smoothing,
            // which would disturb that, blend only the ring around it.
            [HarmonyPrefix]
            [HarmonyPatch("SmoothTerrain")]
            private static bool Smooth(TerrainComp __instance, Vector3 worldPos)
            {
                if (_working == null) return true;
                BlendEdge(__instance, worldPos, _working.m_levelRadius, _working.Edge, _working.m_square);
                return false;
            }
        }

        private static void BlendEdge(TerrainComp tc, Vector3 worldPos, float radius, float edge, bool square)
        {
            Heightmap hmap = TcHmap(tc);
            float[] level = TcLevel(tc), smooth = TcSmooth(tc);
            bool[] modified = TcModified(tc);
            int points = TcWidth(tc) + 1;
            float target = worldPos.y - tc.transform.position.y;
            hmap.WorldToVertex(worldPos, out int cx, out int cy);

            // Ground points are m_scale (1 m) apart. A square reaches the next whole point, like LevelTerrain's.
            float inner = radius / hmap.m_scale;
            if (square) inner = Mathf.Ceil(inner);
            float ring = edge / hmap.m_scale;
            int reach = Mathf.CeilToInt(inner + ring);
            for (int y = Mathf.Max(0, cy - reach); y <= Mathf.Min(points - 1, cy + reach); y++)
            {
                for (int x = Mathf.Max(0, cx - reach); x <= Mathf.Min(points - 1, cx + reach); x++)
                {
                    float dx = Mathf.Abs(x - cx), dy = Mathf.Abs(y - cy);
                    float outside = (square ? Mathf.Max(dx, dy) : Mathf.Sqrt(dx * dx + dy * dy)) - inner;
                    if (outside <= 0f || outside > ring) continue;

                    // Near the flat part mostly the new height, further out mostly the old one.
                    float old = hmap.GetHeight(x, y);
                    float wanted = Mathf.Lerp(target, old, Mathf.SmoothStep(0f, 1f, outside / (ring + 1f)));
                    int i = y * points + x;
                    level[i] = Mathf.Clamp(level[i] + smooth[i] + wanted - old, DeepDigging.NegDepth(), DeepDigging.Height());
                    smooth[i] = 0f;
                    modified[i] = true;
                }
            }
        }
    }
}
