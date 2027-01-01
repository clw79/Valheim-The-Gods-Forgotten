using System;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: better swimming and diving (from Realms Reforged).
    //
    //  - Swim speed grows with the Swim skill, up to MaxSpeedMultiplier at skill 100.
    //  - Stamina drain while swimming can be scaled at skill 0 and skill 100 separately.
    //  - Treading water (not moving) gives stamina back at the normal on-land rate (TreadWaterNormalRegen),
    //    or, with that off, at a fixed rate that grows with skill.
    //  - Swim skill can level faster (SkillXpMultiplier).
    //  - Hold the run key (Shift) to swim faster, like running on land, for more stamina (FastSwim).
    //  - Diving: hold the dive key (Left Ctrl, or the crouch button on a controller) to go down, hold
    //    Jump (Space) to go up; let go and you stay at that depth. Mouse steering is optional
    //    (MouseSteering). Being under water drains stamina; at 0 stamina the game's normal drowning
    //    damage kicks in, so come up for air.
    //  - Under water the camera can follow you down, with a tinted fog so it looks like water.
    //
    // How the game works:
    //  - Character.UpdateSwimming runs every physics step while you're in deep water. It moves you at
    //    m_swimSpeed and pulls your body towards a fixed depth below the surface (m_swimDepth).
    //    We change those two numbers just for that call (prefix) and put them back after (postfix).
    //    Diving is just a bigger m_swimDepth that we move up and down as you steer.
    //  - Player.OnSwimming uses stamina (between m_swimStaminaDrainMinSkill and ...MaxSkill, by skill),
    //    raises the Swim skill once a second, and deals drowning damage when stamina is 0.
    //  - Player.UpdateStats gives no stamina back at all while swimming, so idle regen is ours.
    //  - With your feet on the ground the game skips OnSwimming and gives stamina back as on land. On
    //    the sea floor that would let you breathe under water, so there we call OnSwimming ourselves.
    //  - Character.Jump works from the sea floor and costs stamina. Under water Jump means "go up",
    //    so we skip the real jump there.
    //  - GameCamera keeps the camera m_minWaterDistance above the water; while diving we lift that.
    //  - EnvMan sets the fog every physics step; under water we set our own fog after it each frame
    //    and hand back the game's fog when the camera comes up.
    [Feature(580)]
    internal static class Swimming
    {
        private const string Section = "Swimming";
        private const string DiveSection = "Diving";
        private const string ViewSection = "UnderwaterView";

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<float> MaxSpeedMultiplier;
        internal static ConfigEntry<float> DrainAtSkill0;
        internal static ConfigEntry<float> DrainAtSkill100;
        internal static ConfigEntry<bool> TreadWaterNormalRegen;
        internal static ConfigEntry<float> IdleRegenAtSkill0;
        internal static ConfigEntry<float> IdleRegenAtSkill100;
        internal static ConfigEntry<float> SkillXpMultiplier;
        internal static ConfigEntry<bool> FastSwim;
        internal static ConfigEntry<float> FastSwimSpeed;
        internal static ConfigEntry<float> FastSwimStamina;

        internal static ConfigEntry<bool> DiveEnabled;
        internal static ConfigEntry<KeyCode> DiveKey;
        internal static ConfigEntry<float> DiveSpeed;
        internal static ConfigEntry<float> RiseSpeed;
        internal static ConfigEntry<float> SinkSpeed;
        internal static ConfigEntry<bool> MouseSteering;
        internal static ConfigEntry<float> MaxDiveDepth;
        internal static ConfigEntry<float> DiveStaminaDrain;
        internal static ConfigEntry<bool> CameraFollows;

        internal static ConfigEntry<bool> ViewEnabled;
        internal static ConfigEntry<Color> FogColor;
        internal static ConfigEntry<float> FogDensity;
        internal static ConfigEntry<float> Brightness;

        private static readonly AccessTools.FieldRef<Character, Vector3> moveDirRef =
            AccessTools.FieldRefAccess<Character, Vector3>("m_moveDir");
        private static readonly AccessTools.FieldRef<Character, Vector3> lookDirRef =
            AccessTools.FieldRefAccess<Character, Vector3>("m_lookDir");
        private static readonly AccessTools.FieldRef<Character, bool> runRef =
            AccessTools.FieldRefAccess<Character, bool>("m_run");
        private static readonly AccessTools.FieldRef<Player, float> regenTimerRef =
            AccessTools.FieldRefAccess<Player, float>("m_staminaRegenTimer");
        private static readonly Func<Character, bool> inTar =
            AccessTools.MethodDelegate<Func<Character, bool>>(AccessTools.Method(typeof(Character), "InTar"));
        private static readonly Action<Player, Vector3, float> onSwimming =
            AccessTools.MethodDelegate<Action<Player, Vector3, float>>(AccessTools.Method(typeof(Player), "OnSwimming"));

        // Dive state of the local player. _depth is how far below the surface the game should hold
        // you; the game's own value (m_swimDepth) means "not diving".
        private static bool _diving;
        private static float _depth;
        private static float _surfaceDepth = -1f;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Better swimming: speed and stamina scale with the Swim skill, idle stamina regen in water, diving.");
            MaxSpeedMultiplier = config.Bind(Section, "MaxSpeedMultiplier", 2f,
                new ConfigDescription("Swim speed at Swim skill 100, as a multiple of the normal speed. " +
                    "It grows evenly from 1x at skill 0. 1 = never faster than vanilla.",
                    new AcceptableValueRange<float>(1f, 5f)));
            DrainAtSkill0 = config.Bind(Section, "StaminaDrainAtSkill0", 1f,
                new ConfigDescription("Swimming stamina use at Swim skill 0, as a multiple of vanilla. 0 = free.",
                    new AcceptableValueRange<float>(0f, 3f)));
            DrainAtSkill100 = config.Bind(Section, "StaminaDrainAtSkill100", 0.5f,
                new ConfigDescription("Swimming stamina use at Swim skill 100, as a multiple of vanilla " +
                    "(vanilla already uses less at high skill; this scales that further).",
                    new AcceptableValueRange<float>(0f, 3f)));
            TreadWaterNormalRegen = config.Bind(Section, "TreadWaterNormalRegen", true,
                "When you stop and tread water, stamina comes back at the normal on-land rate (food, rested and meads count). " +
                "Off = use IdleRegenAtSkill0/100 instead.");
            IdleRegenAtSkill0 = config.Bind(Section, "IdleRegenAtSkill0", 1f,
                new ConfigDescription("Only when TreadWaterNormalRegen is off: stamina per second you get back while floating still, at Swim skill 0. " +
                    "Vanilla gives none in water. (On land you get about 6-12 per second.)",
                    new AcceptableValueRange<float>(0f, 20f)));
            IdleRegenAtSkill100 = config.Bind(Section, "IdleRegenAtSkill100", 5f,
                new ConfigDescription("Stamina per second while floating still, at Swim skill 100.",
                    new AcceptableValueRange<float>(0f, 20f)));
            SkillXpMultiplier = config.Bind(Section, "SkillXpMultiplier", 1.5f,
                new ConfigDescription("How fast the Swim skill levels. 1 = vanilla, 2 = twice as fast.",
                    new AcceptableValueRange<float>(0f, 10f)));

            FastSwim = config.Bind(Section, "FastSwim", true,
                "Hold the run key (Shift) while swimming to swim faster, like running on land. Uses more stamina.");
            FastSwimSpeed = config.Bind(Section, "FastSwimSpeed", 1.6f,
                new ConfigDescription("Swim speed while holding the run key, as a multiple of your normal swim speed.",
                    new AcceptableValueRange<float>(1f, 4f)));
            FastSwimStamina = config.Bind(Section, "FastSwimStamina", 2f,
                new ConfigDescription("Stamina use while swimming fast, as a multiple of normal swimming.",
                    new AcceptableValueRange<float>(0f, 5f)));

            DiveEnabled = config.Bind(DiveSection, "Enabled", true,
                "Dive under water. Needs [Swimming] Enabled. Hold the dive key (Left Ctrl, or the crouch button on a controller) to go down, " +
                "hold Jump (Space) to go up. " +
                "Let go of both and you stay at that depth while you swim around.");
            DiveKey = config.Bind(DiveSection, "DiveKey", KeyCode.LeftControl,
                "Keyboard key to hold in water to go down. No need to swim forward. On a controller it is the crouch button.");
            SinkSpeed = config.Bind(DiveSection, "SinkSpeed", 3f,
                new ConfigDescription("Metres per second you go down while holding the dive key.",
                    new AcceptableValueRange<float>(0.5f, 10f)));
            MouseSteering = config.Bind(DiveSection, "MouseSteering", false,
                "Also steer up and down with the mouse while swimming forward under water (look down to go deeper). " +
                "Off = depth changes only with the dive and Jump keys.");
            DiveSpeed = config.Bind(DiveSection, "DiveSpeed", 1f,
                new ConfigDescription("Only with MouseSteering: how fast you go up or down while steering, as a multiple of your swim speed.",
                    new AcceptableValueRange<float>(0.2f, 3f)));
            RiseSpeed = config.Bind(DiveSection, "RiseSpeed", 3f,
                new ConfigDescription("Metres per second you rise while holding Jump.",
                    new AcceptableValueRange<float>(0.5f, 10f)));
            MaxDiveDepth = config.Bind(DiveSection, "MaxDiveDepth", 0f,
                new ConfigDescription("Deepest you can dive, in metres below the surface. 0 = as deep as the water goes.",
                    new AcceptableValueRange<float>(0f, 200f)));
            DiveStaminaDrain = config.Bind(DiveSection, "StaminaDrainPerSecond", 3f,
                new ConfigDescription("Extra stamina per second used while under water (also when not moving). " +
                    "At 0 stamina you start taking the game's drowning damage.",
                    new AcceptableValueRange<float>(0f, 20f)));
            CameraFollows = config.Bind(DiveSection, "CameraFollowsUnderwater", true,
                "Let the camera go under the water with you while diving. Off = the camera stays at the surface.");

            ViewEnabled = config.Bind(ViewSection, "Enabled", true,
                "Tint and fog the view while the camera is under water.");
            FogColor = config.Bind(ViewSection, "FogColor", new Color(0.06f, 0.22f, 0.28f, 1f),
                "Colour of the water fog.");
            FogDensity = config.Bind(ViewSection, "FogDensity", 0.06f,
                new ConfigDescription("How thick the water fog is. Higher = you see less far.",
                    new AcceptableValueRange<float>(0.001f, 0.5f)));
            Brightness = config.Bind(ViewSection, "Brightness", 1f,
                new ConfigDescription("Multiplies the light under water. Above 1 = brighter, below 1 = darker.",
                    new AcceptableValueRange<float>(0.1f, 3f)));

            Plugin.Harmony.PatchAll(typeof(SwimPatch));
            Plugin.Harmony.PatchAll(typeof(StaminaPatch));
            Plugin.Harmony.PatchAll(typeof(SkillPatch));
            Plugin.Harmony.PatchAll(typeof(JumpPatch));
            Plugin.Harmony.PatchAll(typeof(ResetPatch));
            Plugin.Harmony.PatchAll(typeof(CameraPatch));
            Plugin.Harmony.PatchAll(typeof(ViewPatch));
        }

        private static bool IsLocal(Character c)
        {
            return c != null && c == Player.m_localPlayer;
        }

        private static float SkillFactor(Character c)
        {
            return Mathf.Clamp01(c.GetSkillFactor(Skills.SkillType.Swim));
        }

        private static bool DiveHeld()
        {
            return ZInput.GetKey(DiveKey.Value, false) || ZInput.GetButton("JoyCrouch");
        }

        private static bool JumpHeld()
        {
            return ZInput.GetButton("Jump") || ZInput.GetButton("JoyJump");
        }

        // Holding the run key while swimming and moving. Like running, it stops when stamina runs out.
        private static bool SwimmingFast(Character c)
        {
            return FastSwim.Value && runRef(c) && moveDirRef(c).magnitude > 0.1f && c.HaveStamina();
        }

        // How far the local player's feet are below the surface right now.
        private static float DepthNow(Character c)
        {
            return c.GetLiquidLevel() - c.transform.position.y;
        }

        // Really under water: diving, and clearly deeper than where you normally float.
        private static bool Submerged(Character c)
        {
            return _diving && DepthNow(c) > _surfaceDepth + 0.3f;
        }

        // For other features: is this the local player, under water on a dive?
        internal static bool UnderWater(Character c)
        {
            return IsLocal(c) && Submerged(c);
        }

        private static void StopDive()
        {
            _diving = false;
            if (_surfaceDepth > 0f) _depth = _surfaceDepth;
        }

        // ------------------------------------------------------------ speed + diving

        private struct SwimState
        {
            public bool Changed;
            public float Speed;
            public float Depth;
        }

        [HarmonyPatch(typeof(Character), "UpdateSwimming")]
        private static class SwimPatch
        {
            private static void Prefix(Character __instance, float dt, out SwimState __state)
            {
                __state = default(SwimState);
                if (!Enabled.Value || !IsLocal(__instance)) return;

                __state.Changed = true;
                __state.Speed = __instance.m_swimSpeed;
                __state.Depth = __instance.m_swimDepth;
                _surfaceDepth = __state.Depth;

                float skill = SkillFactor(__instance);
                float speed = __state.Speed * Mathf.Lerp(1f, MaxSpeedMultiplier.Value, skill);
                if (SwimmingFast(__instance)) speed *= FastSwimSpeed.Value;
                __instance.m_swimSpeed = speed;

                // Tar is too thick to dive in.
                if (!DiveEnabled.Value || inTar(__instance))
                {
                    StopDive();
                    return;
                }
                if (!_diving) _depth = __state.Depth;

                Vector3 move = moveDirRef(__instance);
                Vector3 look = lookDirRef(__instance);
                bool moving = move.magnitude > 0.1f;
                bool keysAllowed = Util.CanUseHotkeys();
                bool keyHeld = keysAllowed && DiveHeld();
                bool rise = _diving && keysAllowed && JumpHeld();
                float here = DepthNow(__instance);

                // Positive = go deeper.
                float down = 0f;
                // Keys: dive key = down, Jump = up, neither = hold this depth.
                if (keyHeld)
                {
                    down = SinkSpeed.Value;
                }
                else if (rise)
                {
                    down = -RiseSpeed.Value;
                }
                else if (MouseSteering.Value && _diving && moving)
                {
                    // Optional: swimming forward follows the camera's up/down angle; backwards the other way.
                    Vector3 flat = new Vector3(look.x, 0f, look.z);
                    float forward = flat.sqrMagnitude > 0.0001f ? Vector3.Dot(move.normalized, flat.normalized) : 1f;
                    down = -look.y * forward * speed * DiveSpeed.Value;
                }

                if (down != 0f)
                {
                    float target = _depth + down * dt;
                    // Don't let the target run far ahead of the body (e.g. when standing on the sea floor).
                    target = Mathf.Min(target, Mathf.Max(here, __state.Depth) + 1f);
                    if (MaxDiveDepth.Value > 0f) target = Mathf.Min(target, MaxDiveDepth.Value);
                    _depth = Mathf.Max(__state.Depth, target);
                }
                // On the sea floor the body can't reach a deeper target, so forget the difference. Walking
                // up a slope then brings you up with it.
                if (down <= 0f && __instance.IsOnGround())
                    _depth = Mathf.Max(__state.Depth, Mathf.Min(_depth, here));

                _diving = _depth > __state.Depth + 0.05f;
                if (_diving) __instance.m_swimDepth = _depth;
            }

            private static void Postfix(Character __instance, float dt, SwimState __state)
            {
                if (!__state.Changed) return;
                __instance.m_swimSpeed = __state.Speed;
                __instance.m_swimDepth = __state.Depth;

                // Standing on the sea floor: the game skips stamina use and drowning there, so do it here.
                if (__instance.IsOnGround() && Submerged(__instance))
                    onSwimming((Player)__instance, moveDirRef(__instance), dt);
            }
        }

        [HarmonyPatch(typeof(Character), nameof(Character.Jump))]
        private static class JumpPatch
        {
            private static bool Prefix(Character __instance)
            {
                return !(Enabled.Value && IsLocal(__instance) && __instance.IsSwimming() && Submerged(__instance));
            }
        }

        // Leaving the water (or dying) ends a dive.
        [HarmonyPatch(typeof(Player), "FixedUpdate")]
        private static class ResetPatch
        {
            private static void Postfix(Player __instance)
            {
                if (!_diving || !IsLocal(__instance)) return;
                if (!Enabled.Value || __instance.IsDead() || !__instance.IsSwimming()) StopDive();
            }
        }

        // ------------------------------------------------------------ stamina

        private struct DrainState
        {
            public bool Changed;
            public float Min;
            public float Max;
        }

        [HarmonyPatch(typeof(Player), "OnSwimming")]
        private static class StaminaPatch
        {
            private static void Prefix(Player __instance, out DrainState __state)
            {
                __state = default(DrainState);
                if (!Enabled.Value || !IsLocal(__instance)) return;
                __state.Changed = true;
                __state.Min = __instance.m_swimStaminaDrainMinSkill;
                __state.Max = __instance.m_swimStaminaDrainMaxSkill;
                float fast = SwimmingFast(__instance) ? FastSwimStamina.Value : 1f;
                __instance.m_swimStaminaDrainMinSkill = __state.Min * DrainAtSkill0.Value * fast;
                __instance.m_swimStaminaDrainMaxSkill = __state.Max * DrainAtSkill100.Value * fast;
            }

            private static void Postfix(Player __instance, Vector3 targetVel, float dt, DrainState __state)
            {
                if (!__state.Changed) return;
                __instance.m_swimStaminaDrainMinSkill = __state.Min;
                __instance.m_swimStaminaDrainMaxSkill = __state.Max;

                if (Submerged(__instance))
                {
                    if (DiveStaminaDrain.Value > 0f) __instance.UseStamina(DiveStaminaDrain.Value * dt);
                    return;
                }

                // Treading water at the surface: give stamina back, after the game's usual short pause
                // since stamina was last used.
                if (targetVel.magnitude > 0.1f) return;
                if (regenTimerRef(__instance) > 0f) return;
                // As on land: nothing back in the middle of an attack or while carrying too much.
                if (__instance.InAttack() || __instance.IsEncumbered()) return;
                float stamina = __instance.GetStamina();
                float max = __instance.GetMaxStamina();
                if (stamina >= max) return;
                float regen;
                if (TreadWaterNormalRegen.Value)
                {
                    // The same sum Player.UpdateStats does on land (it skips it while swimming):
                    // faster when low, times rested/mead bonuses, times the world's regen rate.
                    regen = __instance.m_staminaRegen +
                            (1f - stamina / max) * __instance.m_staminaRegen * __instance.m_staminaRegenTimeMultiplier;
                    if (__instance.IsBlocking()) regen *= 0.8f;
                    float mult = 1f;
                    __instance.GetSEMan().ModifyStaminaRegen(ref mult);
                    regen *= mult * Game.m_staminaRegenRate;
                }
                else
                {
                    regen = Mathf.Lerp(IdleRegenAtSkill0.Value, IdleRegenAtSkill100.Value, SkillFactor(__instance));
                }
                if (regen > 0f) __instance.AddStamina(regen * dt);
            }
        }

        [HarmonyPatch(typeof(Player), nameof(Player.RaiseSkill))]
        private static class SkillPatch
        {
            private static void Prefix(Player __instance, Skills.SkillType skill, ref float value)
            {
                if (skill == Skills.SkillType.Swim && Enabled.Value && IsLocal(__instance))
                    value *= SkillXpMultiplier.Value;
            }
        }

        // ------------------------------------------------------------ camera + underwater view

        [HarmonyPatch(typeof(GameCamera), "GetCameraPosition")]
        private static class CameraPatch
        {
            private static void Prefix(GameCamera __instance, out float __state)
            {
                __state = float.NaN;
                if (!_diving || !CameraFollows.Value || !Enabled.Value) return;
                __state = __instance.m_minWaterDistance;
                __instance.m_minWaterDistance = -10000f;
            }

            private static void Postfix(GameCamera __instance, float __state)
            {
                if (!float.IsNaN(__state)) __instance.m_minWaterDistance = __state;
            }
        }

        [HarmonyPatch(typeof(GameCamera), "LateUpdate")]
        private static class ViewPatch
        {
            private static bool _failed;
            private static bool _applied;
            private static bool _fog;
            private static Color _fogColor;
            private static float _fogDensity;
            private static FogMode _fogMode;
            private static Color _ambient;
            // What we set last, to tell our values apart from fresh ones the game wrote since.
            private static Color _ourColor;
            private static float _ourDensity;
            private static Color _ourAmbient;

            private static void Postfix(GameCamera __instance)
            {
                try
                {
                    Player p = Player.m_localPlayer;
                    // Only near the player's own swim: deep digging can take the camera below sea level on land.
                    bool under = !_failed && Enabled.Value && ViewEnabled.Value && p != null && (p.IsSwimming() || _diving) &&
                                 CameraUnderwater(__instance);
                    if (under) Apply();
                    else if (_applied) Restore();
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning("Swimming: underwater view failed, off until the next start. " + ex.Message);
                    _failed = true;
                    if (_applied) Restore();
                }
            }

            private static bool CameraUnderwater(GameCamera cam)
            {
                Vector3 pos = cam.transform.position;
                float level = Floating.GetLiquidLevel(pos, 1f, LiquidType.Water);
                return level > -10000f && pos.y < level - 0.1f;
            }

            private static void Apply()
            {
                // Remember the game's fog: on the first frame under water, and whenever the game has
                // written new values since our last frame (it updates fog on physics steps).
                if (!_applied || RenderSettings.fogDensity != _ourDensity || RenderSettings.fogColor != _ourColor)
                {
                    _fog = RenderSettings.fog;
                    _fogColor = RenderSettings.fogColor;
                    _fogDensity = RenderSettings.fogDensity;
                    _fogMode = RenderSettings.fogMode;
                }
                if (!_applied || RenderSettings.ambientLight != _ourAmbient)
                    _ambient = RenderSettings.ambientLight;

                float b = Brightness.Value;
                _ourColor = FogColor.Value * b;
                _ourColor.a = 1f;
                _ourDensity = FogDensity.Value;
                _ourAmbient = Color.Lerp(_ambient, FogColor.Value, 0.5f) * b;
                _ourAmbient.a = _ambient.a;

                RenderSettings.fog = true;
                RenderSettings.fogMode = FogMode.ExponentialSquared;
                RenderSettings.fogColor = _ourColor;
                RenderSettings.fogDensity = _ourDensity;
                RenderSettings.ambientLight = _ourAmbient;
                _applied = true;
            }

            private static void Restore()
            {
                RenderSettings.fog = _fog;
                RenderSettings.fogMode = _fogMode;
                RenderSettings.fogColor = _fogColor;
                RenderSettings.fogDensity = _fogDensity;
                RenderSettings.ambientLight = _ambient;
                _applied = false;
            }
        }
    }
}
