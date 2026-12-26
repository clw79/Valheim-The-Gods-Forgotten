using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: modes for the hoe's Level ground. ToggleKey (F7) steps through them:
    //   Flat    one height, completely flat, wherever you stand.
    //   Slope   an even ramp: swing where it starts, swing where it ends, then swing over the ground between.
    //   Smooth  follows the lie of the land and takes the bumps and dips out.
    //   Normal  the game's own levelling.
    //
    // How the game works:
    //  - Level ground places a TerrainOp prefab. Player.UpdatePlacementGhost puts its ghost at the height
    //    under your feet (or under the crosshair while the Alternative placement key is held). The height is
    //    read again on every swing, but each swing makes a level circle, so on a hill you get steps.
    //  - The swing is sent to whoever owns that piece of land, and TerrainComp does the work there.
    //    LevelTerrain moves every ground point in the circle to exactly the swing's height. A tool that
    //    also smooths then runs SmoothTerrain over the same points. That still sees the ground as it was
    //    before the swing, so it pushes the levelled points up to 1 m past the height again.
    //  - Only the position and the tool's name are sent. Other settings changed on the placed tool are lost.
    //
    // Our modes work out a surface (a flat or tilted plane) and add it, with the size, shape and edge, to the
    // end of that message. The land's owner then moves the ground points to that surface instead of running
    // LevelTerrain and SmoothTerrain. If the owner plays without this mod, their game ignores the extra part
    // and does a normal swing at the surface's height.
    [Feature(750)]
    internal static class FlatLevel
    {
        private const string Section = "FlatLevel";
        private const int Magic = 0x54474632;   // marks our extra part in the message ("TGF2")
        private const float MaxRadius = 8f;
        private const float MaxEdge = 4f;
        private const float MinSlope = 3f;      // a slope's end is at least this far from its start (metres)
        private const float MaxSlope = 100f;    // further away than this, a swing starts a new slope

        internal enum HoeMode { Flat, Slope, Smooth, Normal }

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<KeyboardShortcut> ToggleKey;
        internal static ConfigEntry<HoeMode> StartMode;
        internal static ConfigEntry<KeyboardShortcut> RaiseKey;
        internal static ConfigEntry<KeyboardShortcut> LowerKey;
        internal static ConfigEntry<float> AdjustStep;
        internal static ConfigEntry<float> ForgetDistance;
        internal static ConfigEntry<float> HeightSnap;
        internal static ConfigEntry<float> SizeMultiplier;
        internal static ConfigEntry<float> EdgeWidth;
        internal static ConfigEntry<bool> SquareShape;
        internal static ConfigEntry<float> SmoothStrength;
        internal static ConfigEntry<string> Tools;

        // The ground we want: a plane through Origin that rises GradX/GradZ metres per metre east/north, never
        // below Min or above Max. Flat ground is a plane that doesn't rise.
        private struct Surface
        {
            internal Vector3 Origin;
            internal float GradX, GradZ, Min, Max;
            internal float Strength;   // 1 = move the ground all the way to the plane
            internal bool Fade;        // weaker towards the edge, instead of the same everywhere

            internal float Height(float x, float z)
            {
                return Mathf.Clamp(Origin.y + GradX * (x - Origin.x) + GradZ * (z - Origin.z), Min, Max);
            }
        }

        // The tool's settings plus our part. Being its own type is how the ground code recognises our swings.
        private sealed class FlatSettings : TerrainOp.Settings
        {
            internal float Edge;
            internal Surface Surface;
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

        private static HoeMode _mode;
        private static readonly HashSet<string> ToolNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> LoggedTools = new HashSet<string>();

        // The locked height, and the character it belongs to (another character or world starts fresh).
        private static bool _hasHeight;
        private static float _height;
        private static Vector3 _lastSwing;
        private static Player _heightOwner;

        // The slope's two ends, and the character they belong to.
        private static bool _hasStart, _hasEnd;
        private static Vector3 _start, _end;
        private static Player _slopeOwner;

        // Smooth mode: the plane last fitted for the ghost, kept a moment so it isn't worked out every frame.
        private static Surface _fit;
        private static Vector3 _fitAt;
        private static float _fitTime = -1f;

        // The tool now shown as a ghost, looked up once per ghost.
        private static GameObject _ghost;
        private static TerrainOp _ghostTool;
        private static Vector3 _ghostScale;
        private static float _ghostHeight;     // Flat: the height shown by the ghost

        private static bool _placing;          // our own player is placing something right now
        private static TerrainOp _sending;     // the flat swing being sent right now
        private static float _sendingRadius;
        private static Surface _sendingSurface;
        private static FlatSettings _working;  // the flat swing being carried out right now

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Turn the FlatLevel feature on or off. When off, the hoe levels exactly like the normal game.");
            ToggleKey = config.Bind(Section, "ToggleKey", new KeyboardShortcut(KeyCode.F7),
                "With Level ground selected on the hoe: steps through the modes Flat, Slope, Smooth and Normal. " +
                "Switching also forgets the locked height and the slope. None = no key.");
            StartMode = config.Bind(Section, "StartMode", HoeMode.Flat,
                "The mode when the game starts. Flat: one height wherever you stand. Slope: an even ramp between your " +
                "first two swings. Smooth: follows the land and takes the bumps out. Normal: the game's own levelling.");
            RaiseKey = config.Bind(Section, "RaiseKey", new KeyboardShortcut(KeyCode.PageUp),
                "Raise the locked height (Flat), or the end of the slope you set last (Slope), by AdjustStep. None = no key.");
            LowerKey = config.Bind(Section, "LowerKey", new KeyboardShortcut(KeyCode.PageDown),
                "Lower the locked height (Flat), or the end of the slope you set last (Slope), by AdjustStep. None = no key.");
            AdjustStep = config.Bind(Section, "AdjustStep", 0.25f,
                new ConfigDescription("How many metres RaiseKey and LowerKey move the height.",
                    new AcceptableValueRange<float>(0.05f, 2f)));
            ForgetDistance = config.Bind(Section, "ForgetDistance", 40f,
                new ConfigDescription("Pick a new height when you level more than this many metres (sideways) from your " +
                    "last flat swing, or start a new slope when you are this far from the finished one. 0 = never.",
                    new AcceptableValueRange<float>(0f, 500f)));
            HeightSnap = config.Bind(Section, "HeightSnap", 0f,
                new ConfigDescription("Flat only: round each new height to a multiple of this many metres (for example 0.5 or 1), so " +
                    "separate platforms line up. 0 = no rounding.",
                    new AcceptableValueRange<float>(0f, 4f)));
            SizeMultiplier = config.Bind(Section, "SizeMultiplier", 1f,
                new ConfigDescription("Size of the area each swing changes, as a multiple of the tool's normal size (never more than 8 m " +
                    "from the middle).",
                    new AcceptableValueRange<float>(0.5f, 4f)));
            EdgeWidth = config.Bind(Section, "EdgeWidth", 1f,
                new ConfigDescription("How many metres around that area are blended into the land. 0 = a sharp edge.",
                    new AcceptableValueRange<float>(0f, MaxEdge)));
            SquareShape = config.Bind(Section, "SquareShape", false,
                "Change a square instead of a circle. The square follows the world's north, not your view.");
            SmoothStrength = config.Bind(Section, "SmoothStrength", 0.5f,
                new ConfigDescription("Smooth only: how much of the bumps one swing takes out in the middle of the area " +
                    "(1 = all of it).",
                    new AcceptableValueRange<float>(0.1f, 1f)));
            Tools = config.Bind(Section, "Tools", "mud_road_v2",
                "Which tools the modes work on, as prefab names with commas between them. mud_road_v2 is the hoe's Level ground.");

            _mode = StartMode.Value;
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

        private static bool Active()
        {
            return Enabled.Value && _mode != HoeMode.Normal;
        }

        // ---------------------------------------------------------------- the tool and its height

        private static bool IsFlatTool(TerrainOp op)
        {
            if (op == null || op.m_settings == null) return false;
            string name = Utils.GetPrefabName(op.gameObject.name);
            if (ToolNames.Contains(name)) return true;
            if (op.m_settings.m_level && LoggedTools.Add(name))
                Plugin.Log.LogInfo("FlatLevel: the tool " + name + " also levels ground. Add it to Tools to use the modes with it.");
            return false;
        }

        // The ghost's tool if our modes can work on it, or null.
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

        // Flat: the height a swing here would level to. Holding the Alternative placement key takes the aimed height.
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
                _mode = _mode == HoeMode.Normal ? HoeMode.Flat : _mode + 1;
                _hasHeight = _hasStart = _hasEnd = false;
                _fitTime = -1f;
                Message(player, "Level ground: " + ModeText());
                return;
            }
            int dir = Pressed(RaiseKey) ? 1 : Pressed(LowerKey) ? -1 : 0;
            if (dir == 0) return;
            float step = dir * AdjustStep.Value;
            if (_mode == HoeMode.Flat)
            {
                Vector3 at = player.transform.position;
                float from = HeightLockedFor(player, at) ? _height : GroundUnder(player);
                LockHeight(player, from + step, at);
            }
            else if (_mode == HoeMode.Slope && _hasStart && _slopeOwner == player)
            {
                if (_hasEnd) _end.y += step;
                else _start.y += step;
                Message(player, _hasEnd ? SlopeText() : "Slope start: " + _start.y.ToString("0.00") + " m");
            }
        }

        private static string ModeText()
        {
            switch (_mode)
            {
                case HoeMode.Flat: return "flat, keeps one height";
                case HoeMode.Slope: return "slope, swing where it starts and then where it ends";
                case HoeMode.Smooth: return "smooth, follows the land";
                default: return "normal";
            }
        }

        // ---------------------------------------------------------------- the slope

        private static float Sideways(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        private static string SlopeText()
        {
            float length = Sideways(_start, _end), rise = _end.y - _start.y;
            return "Slope: " + length.ToString("0") + " m long, " + (rise < 0f ? "down " : "up ") +
                Mathf.Abs(rise).ToString("0.0") + " m (" + (Mathf.Atan2(Mathf.Abs(rise), length) * Mathf.Rad2Deg).ToString("0") + "\u00B0)";
        }

        // What a swing here means: 0 = the slope starts here, 1 = it ends here, 2 = shape the slope we have.
        // Holding the Alternative placement key always starts a new slope.
        private static int SlopeStep(Player player, Vector3 at)
        {
            if (!_hasStart || _slopeOwner != player || AltHeld(player)) return 0;
            if (!_hasEnd)
            {
                float away = Sideways(_start, at);
                return away > MaxSlope ? 0 : away < MinSlope ? 2 : 1;
            }
            // How far from the line between the two ends?
            Vector3 line = _end - _start;
            line.y = 0f;
            float t = Mathf.Clamp01(((at.x - _start.x) * line.x + (at.z - _start.z) * line.z) / line.sqrMagnitude);
            float forget = ForgetDistance.Value;
            return forget > 0f && Sideways(_start + line * t, at) > forget ? 0 : 2;
        }

        // The ends are taken from the ground where you point, not from under your feet.
        private static Vector3 OnGround(Vector3 at)
        {
            float height;
            if (Heightmap.GetHeight(at, out height)) at.y = height;
            return at;
        }

        private static Surface SlopeBetween(Vector3 start, Vector3 end)
        {
            Surface surface = Level(start);
            float dx = end.x - start.x, dz = end.z - start.z, rise = end.y - start.y;
            float square = dx * dx + dz * dz;
            if (square < 0.01f) return surface;
            surface.GradX = dx * rise / square;
            surface.GradZ = dz * rise / square;
            // Past the two ends the ground stays at the end's height.
            surface.Min = Mathf.Min(start.y, end.y);
            surface.Max = Mathf.Max(start.y, end.y);
            return surface;
        }

        private static Surface Level(Vector3 at)
        {
            return new Surface { Origin = at, Min = at.y, Max = at.y, Strength = 1f };
        }

        private static Surface SlopeSurface(Player player, Vector3 at, bool swing)
        {
            int step = SlopeStep(player, at);
            if (step == 2) return _hasEnd ? SlopeBetween(_start, _end) : Level(_start);
            Vector3 point = OnGround(at);
            if (!swing) return step == 0 ? Level(point) : SlopeBetween(_start, point);
            if (step == 0)
            {
                _start = point;
                _slopeOwner = player;
                _hasStart = true;
                _hasEnd = false;
                Message(player, "Slope starts here at " + point.y.ToString("0.00") + " m. Now swing where it ends.");
                return Level(point);
            }
            _end = point;
            _hasEnd = true;
            Message(player, SlopeText() + ". Now swing between the ends.");
            return SlopeBetween(_start, _end);
        }

        // ---------------------------------------------------------------- following the land

        // The plane that fits the ground around this point best (least squares): the average height and the
        // average rise. Swings move the ground part of the way to it, so hills stay and bumps go.
        private static Surface FitLand(Vector3 at, float radius)
        {
            // Ground points sit on whole metres. Opposite points are used in pairs, so the average rise doesn't
            // shift the average height, also where some of the land isn't loaded.
            float cx = Mathf.Floor(at.x + 0.5f), cz = Mathf.Floor(at.z + 0.5f);
            float centre;
            if (!Heightmap.GetHeight(new Vector3(cx, 0f, cz), out centre)) centre = at.y;
            float sum = centre, xh = 0f, zh = 0f, xx = 0f, zz = 0f;
            int count = 1;
            int reach = Mathf.CeilToInt(radius);
            for (int dz = 0; dz <= reach; dz++)
            {
                for (int dx = -reach; dx <= reach; dx++)
                {
                    if (dz == 0 && dx <= 0 || dx * dx + dz * dz > radius * radius) continue;
                    float a, b;
                    if (!Heightmap.GetHeight(new Vector3(cx + dx, 0f, cz + dz), out a) ||
                        !Heightmap.GetHeight(new Vector3(cx - dx, 0f, cz - dz), out b)) continue;
                    sum += a + b;
                    count += 2;
                    xh += dx * (a - b);
                    zh += dz * (a - b);
                    xx += 2f * dx * dx;
                    zz += 2f * dz * dz;
                }
            }
            return new Surface
            {
                Origin = new Vector3(cx, sum / count, cz),
                GradX = xx > 0f ? xh / xx : 0f,
                GradZ = zz > 0f ? zh / zz : 0f,
                Min = -10000f,
                Max = 10000f,
                Strength = SmoothStrength.Value,
                Fade = true
            };
        }

        // The surface for a swing (or, with swing false, for the ghost) at this point.
        private static Surface SurfaceAt(Player player, Vector3 at, TerrainOp.Settings tool, bool swing)
        {
            if (_mode == HoeMode.Slope) return SlopeSurface(player, at, swing);
            if (_mode == HoeMode.Smooth)
            {
                float now = Time.time;
                if (swing || _fitTime < 0f || now - _fitTime > 0.25f || Sideways(at, _fitAt) > 0.5f)
                {
                    _fit = FitLand(at, FlatRadius(tool) + 1f);
                    _fitAt = at;
                    // After a swing the ground changes, so the ghost looks again.
                    _fitTime = swing ? -1f : now;
                }
                return _fit;
            }
            at.y = _ghostHeight;
            if (swing) LockHeight(player, at.y, at);
            return Level(at);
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

            // Show the ghost at the height, tilt and size the ground will get. The game sets the ghost's position
            // and rotation again every time, so ours is never moved twice.
            [HarmonyPostfix]
            [HarmonyPatch(typeof(Player), "UpdatePlacementGhost")]
            private static void Ghost(Player __instance)
            {
                if (__instance != Player.m_localPlayer) return;
                TerrainOp op = GhostTool(__instance);
                if (op == null || !op.gameObject.activeSelf) return;
                Transform ghost = op.transform;
                if (!Active())
                {
                    ghost.localScale = _ghostScale;
                    return;
                }
                Vector3 pos = ghost.position;
                if (_mode == HoeMode.Flat) _ghostHeight = TargetHeight(__instance, pos);
                Surface surface = SurfaceAt(__instance, pos, op.m_settings, false);
                pos.y = surface.Height(pos.x, pos.z) - op.m_settings.m_levelOffset;   // the game adds the offset back
                ghost.position = pos;
                if (surface.Min < surface.Max)
                    ghost.rotation = Quaternion.FromToRotation(Vector3.up, new Vector3(-surface.GradX, 1f, -surface.GradZ)) * ghost.rotation;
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
                if (!_placing || !Active() || TerrainOp.m_forceDisableTerrainOps) return;
                if (!IsFlatTool(__instance)) return;
                _sendingSurface = SurfaceAt(Player.m_localPlayer, __instance.transform.position, __instance.m_settings, true);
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
                pkg.Write(_sendingSurface.Origin);
                pkg.Write(_sendingSurface.GradX);
                pkg.Write(_sendingSurface.GradZ);
                pkg.Write(_sendingSurface.Min);
                pkg.Write(_sendingSurface.Max);
                pkg.Write(_sendingSurface.Strength);
                pkg.Write(_sendingSurface.Fade);
            }

            [HarmonyPostfix]
            [HarmonyPatch("Deserialize")]
            private static void Read(ZPackage pkg, ref TerrainOp.Settings __result)
            {
                const int ourSize = 4 + 4 + 4 + 1 + 12 + 5 * 4 + 1;
                if (__result == null || pkg.Size() - pkg.GetPos() != ourSize) return;
                if (pkg.ReadInt() != Magic) return;
                float radius = pkg.ReadSingle();
                float edge = pkg.ReadSingle();
                bool square = pkg.ReadBool();
                var surface = new Surface
                {
                    Origin = pkg.ReadVector3(),
                    GradX = pkg.ReadSingle(),
                    GradZ = pkg.ReadSingle(),
                    Min = pkg.ReadSingle(),
                    Max = pkg.ReadSingle(),
                    Strength = Mathf.Clamp01(pkg.ReadSingle()),
                    Fade = pkg.ReadBool()
                };
                // A sum with a NaN or endless number in it is never a normal number.
                float all = radius + edge + surface.Origin.x + surface.Origin.y + surface.Origin.z +
                    surface.GradX + surface.GradZ + surface.Min + surface.Max + surface.Strength;
                if (float.IsNaN(all) || float.IsInfinity(all)) return;

                // __result is the tool's shared prefab settings, so change a copy.
                var flat = new FlatSettings();
                foreach (FieldInfo field in SettingsFields) field.SetValue(flat, field.GetValue(__result));
                radius = Mathf.Clamp(radius, 0.5f, MaxRadius);
                flat.m_paintRadius *= radius / Mathf.Max(0.1f, ToolRadius(__result));
                flat.Edge = Mathf.Clamp(edge, 0f, MaxEdge);
                flat.Surface = surface;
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

            // Our swings move the ground to our surface instead.
            [HarmonyPrefix]
            [HarmonyPatch("LevelTerrain")]
            private static bool Level(TerrainComp __instance, Vector3 worldPos)
            {
                if (_working == null) return true;
                ApplySurface(__instance, worldPos, _working);
                return false;
            }

            // The edge is part of the step above, and the game's smoothing would disturb the result.
            [HarmonyPrefix]
            [HarmonyPatch("SmoothTerrain")]
            private static bool Smooth()
            {
                return _working == null;
            }
        }

        private static void ApplySurface(TerrainComp tc, Vector3 worldPos, FlatSettings swing)
        {
            Heightmap hmap = TcHmap(tc);
            float[] level = TcLevel(tc), smooth = TcSmooth(tc);
            bool[] modified = TcModified(tc);
            int width = TcWidth(tc), points = width + 1;
            Vector3 corner = tc.transform.position;
            float baseY = corner.y;
            int cx, cy;
            hmap.WorldToVertex(worldPos, out cx, out cy);

            // Ground points are m_scale (1 m) apart. A square reaches the next whole point, like the game's.
            float scale = hmap.m_scale;
            float inner = swing.m_levelRadius / scale;
            if (swing.m_square) inner = Mathf.Ceil(inner);
            float ring = swing.Edge / scale;
            int reach = Mathf.CeilToInt(inner + ring);
            for (int y = Mathf.Max(0, cy - reach); y <= Mathf.Min(points - 1, cy + reach); y++)
            {
                for (int x = Mathf.Max(0, cx - reach); x <= Mathf.Min(points - 1, cx + reach); x++)
                {
                    float dx = Mathf.Abs(x - cx), dy = Mathf.Abs(y - cy);
                    float distance = swing.m_square ? Mathf.Max(dx, dy) : Mathf.Sqrt(dx * dx + dy * dy);
                    if (distance > inner + ring) continue;

                    // How far to move this point: 1 = onto the surface, 0 = not at all.
                    float amount = 1f;
                    if (swing.Surface.Fade) amount = 1f - Mathf.SmoothStep(0f, 1f, distance / (inner + ring + 1f));
                    else if (distance > inner) amount = 1f - Mathf.SmoothStep(0f, 1f, (distance - inner) / (ring + 1f));
                    amount *= swing.Surface.Strength;

                    float old = hmap.GetHeight(x, y);
                    float wanted = swing.Surface.Height(corner.x + (x - width / 2) * scale, corner.z + (y - width / 2) * scale) - baseY;
                    float move = amount >= 1f ? wanted - old : (wanted - old) * amount;
                    int i = y * points + x;
                    level[i] = Mathf.Clamp(level[i] + smooth[i] + move, DeepDigging.NegDepth(), DeepDigging.Height());
                    smooth[i] = 0f;
                    modified[i] = true;
                }
            }
        }
    }
}
