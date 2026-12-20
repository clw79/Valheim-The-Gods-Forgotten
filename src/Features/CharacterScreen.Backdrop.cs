using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // [CharacterBackdrop]: your picture behind the 3D character, with real lights on the character.
    //
    // The trick: a "screen space - camera" canvas. Normal menu canvases draw on top of everything. A
    // camera canvas is drawn by the camera as a flat sheet at a set distance (planeDistance) in front
    // of it, always filling the view. We set that distance to just behind the character, so the
    // character (closer to the camera) draws in front of the picture and the picture covers what's
    // behind. While the picture is fully shown, the camera is also told to draw only the character's
    // layers (Camera.cullingMask), so the campfire ground in front of the character disappears too.
    //
    // The lights are ordinary Unity point lights placed around the character: two warm torches left
    // and right whose brightness wobbles with Perlin noise (a smooth random curve), and a cold
    // blue-green "aurora" glow from above and behind. They only light the character, as nothing else
    // is drawn.
    //
    // Pictures: every JPG in src/Assets/CharacterScreen is built in; a "CharacterScreen" folder next to
    // the installed DLL overrides them (same as the start screens). More than one picture rotates.
    internal static partial class CharacterScreen
    {
        private const string BdSection = "CharacterBackdrop";

        internal static ConfigEntry<bool> BackdropEnabled;
        internal static ConfigEntry<float> PictureBrightness;
        internal static ConfigEntry<float> FadeSeconds;
        internal static ConfigEntry<bool> SnapCamera;
        internal static ConfigEntry<float> PictureDistance;
        internal static ConfigEntry<float> CharRight;
        internal static ConfigEntry<float> CharUp;
        internal static ConfigEntry<float> CharForward;
        internal static ConfigEntry<float> CharScale;
        internal static ConfigEntry<float> GameLights;
        internal static ConfigEntry<bool> TorchesOn;
        internal static ConfigEntry<Color> TorchColor;
        internal static ConfigEntry<float> TorchIntensity;
        internal static ConfigEntry<float> TorchFlicker;
        internal static ConfigEntry<float> TorchSpread;
        internal static ConfigEntry<bool> AuroraOn;
        internal static ConfigEntry<Color> AuroraColor;
        internal static ConfigEntry<float> AuroraIntensity;
        internal static ConfigEntry<bool> FillOn;
        internal static ConfigEntry<Color> FillColor;
        internal static ConfigEntry<float> FillIntensity;
        internal static ConfigEntry<bool> NoBlur;
        internal static ConfigEntry<int> LastBackdrop;

        private static void InitBackdrop(ConfigFile config)
        {
            BackdropEnabled = config.Bind(BdSection, "Enabled", true,
                "Show your picture behind the character on the character screen, instead of the campfire scenery. Changes apply live.");
            PictureBrightness = config.Bind(BdSection, "PictureBrightness", 1f,
                new ConfigDescription("Brightness of the picture (the game's camera effects can make it look brighter or darker).",
                    new AcceptableValueRange<float>(0.2f, 1.5f)));
            FadeSeconds = config.Bind(BdSection, "FadeSeconds", 0.4f,
                new ConfigDescription("How long the picture takes to fade out when you leave the character screen. (It appears at once when the screen opens, so the campfire never shows.)",
                    new AcceptableValueRange<float>(0f, 2f)));
            SnapCamera = config.Bind(BdSection, "SnapCamera", true,
                "Jump the camera straight to the character instead of gliding there, so the character doesn't slide across the picture.");
            PictureDistance = config.Bind(BdSection, "PictureDistance", 1.5f,
                new ConfigDescription("How far behind the character the picture hangs, in metres. Only matters if part of the character " +
                    "(a cape, a big weapon) gets cut off by the picture: then raise it.", new AcceptableValueRange<float>(0.3f, 10f)));
            CharRight = config.Bind(BdSection, "CharacterRight", -0.7f,
                new ConfigDescription("Moves the character right (or left with a minus number), in metres, to line them up with the picture.",
                    new AcceptableValueRange<float>(-5f, 5f)));
            CharUp = config.Bind(BdSection, "CharacterUp", -0.65f,
                new ConfigDescription("Moves the character up (or down with a minus number), in metres, so their feet sit on the painted ground.",
                    new AcceptableValueRange<float>(-5f, 5f)));
            CharForward = config.Bind(BdSection, "CharacterForward", 0f,
                new ConfigDescription("Moves the character towards the camera (or away with a minus number), in metres. Closer looks bigger.",
                    new AcceptableValueRange<float>(-5f, 5f)));
            CharScale = config.Bind(BdSection, "CharacterScale", 1f,
                new ConfigDescription("Size of the character on this screen (1 = normal).", new AcceptableValueRange<float>(0.5f, 2f)));
            GameLights = config.Bind(BdSection, "GameLightsBrightness", 0.35f,
                new ConfigDescription("Brightness of the game's own lights on the character (the campfire's orange glow) while the picture " +
                    "is shown. Lower it if the character looks too orange next to the picture.", new AcceptableValueRange<float>(0f, 1f)));

            TorchesOn = config.Bind(BdSection, "TorchLights", true,
                "Two flickering warm torch lights on the character, left and right, matching the torches in the picture.");
            TorchColor = config.Bind(BdSection, "TorchColor", new Color(1f, 0.6f, 0.28f, 1f),
                "Colour of the torch lights (hex RRGGBBAA).");
            TorchIntensity = config.Bind(BdSection, "TorchIntensity", 2.5f,
                new ConfigDescription("Brightness of the torch lights.", new AcceptableValueRange<float>(0f, 8f)));
            TorchFlicker = config.Bind(BdSection, "TorchFlicker", 0.3f,
                new ConfigDescription("How much the torches flicker (0 = steady, 1 = wild).", new AcceptableValueRange<float>(0f, 1f)));
            TorchSpread = config.Bind(BdSection, "TorchSpread", 2.2f,
                new ConfigDescription("How far left and right of the character the torch lights are, in metres.", new AcceptableValueRange<float>(0.5f, 6f)));
            AuroraOn = config.Bind(BdSection, "AuroraGlow", true,
                "A soft blue-green light from above and behind the character, like the aurora in the picture.");
            AuroraColor = config.Bind(BdSection, "AuroraColor", new Color(0.35f, 1f, 0.82f, 1f),
                "Colour of the aurora glow (hex RRGGBBAA).");
            AuroraIntensity = config.Bind(BdSection, "AuroraIntensity", 1.8f,
                new ConfigDescription("Brightness of the aurora glow.", new AcceptableValueRange<float>(0f, 8f)));
            FillOn = config.Bind(BdSection, "FrontLight", true,
                "A soft light from the camera's side so the character's face and front aren't in shadow.");
            FillColor = config.Bind(BdSection, "FrontLightColor", new Color(0.85f, 0.92f, 1f, 1f),
                "Colour of the front light (hex RRGGBBAA). Default is a cool moonlight white.");
            FillIntensity = config.Bind(BdSection, "FrontLightIntensity", 1.4f,
                new ConfigDescription("Brightness of the front light. Raise it if the character looks too dark.", new AcceptableValueRange<float>(0f, 8f)));
            NoBlur = config.Bind(BdSection, "SharpPicture", true,
                "Switch off the game's depth-of-field blur on the menu camera while the picture is shown. The camera " +
                "focuses on the character and blurs everything behind, which included the picture.");
            LastBackdrop = config.Bind(BdSection, "LastShown", -1,
                "Kept by the mod: the number (from 0) of the backdrop shown last, so several pictures take turns. No need to change it.");
        }

        private static Canvas _bdCanvas;
        private static CanvasGroup _bdGroup;
        private static RawImage _bdPicture;
        private static Camera _cam;
        private static Light _torchL, _torchR, _aurora, _fill;
        private static bool _maskApplied;
        private static int _savedMask;
        private static GameObject _maskFor;   // the character the culling mask was worked out for
        private static int _charMask;
        private static float _nextMaskCheck;
        private static bool _wasOnScreen;
        private static readonly Dictionary<Light, float> _dimmed = new Dictionary<Light, float>();

        // Called when the menu scene opens: builds the (hidden) picture canvas and the lights.
        private static void SetupBackdrop(FejdStartup fs)
        {
            _bdCanvas = null;
            _maskApplied = false;
            _maskFor = null;
            _wasOnScreen = false;
            _dimmed.Clear();
            _hiddenRenderers.Clear();
            _blurOff.Clear();
            if (fs.m_mainCamera == null) return;
            _cam = fs.m_mainCamera.GetComponent<Camera>() ?? fs.m_mainCamera.GetComponentInChildren<Camera>();
            if (_cam == null) { Plugin.Log.LogWarning("CharacterScreen: menu camera not found."); return; }

            List<StartScreens.Picture> pictures = StartScreens.FindPictures("CharacterScreen");
            int index = StartScreens.PickNext(pictures.Count, StartScreens.PickMode.Rotate, 1, LastBackdrop);
            if (index < 0) { Plugin.Log.LogWarning("CharacterScreen: no backdrop pictures found."); return; }
            Texture2D tex = StartScreens.LoadTexture(pictures[index]);
            if (tex == null) return;
            tex.Apply(true, true);   // send to the graphics card and free the memory copy

            var root = new GameObject("TheGodsForgotten_CharacterBackdrop", typeof(RectTransform));
            root.layer = 5;
            var holder = root.AddComponent<TextureHolder>();
            holder.Texture = tex;
            _bdCanvas = root.AddComponent<Canvas>();
            _bdCanvas.renderMode = RenderMode.ScreenSpaceCamera;
            _bdCanvas.worldCamera = _cam;
            _bdCanvas.planeDistance = 10f;
            _bdGroup = root.AddComponent<CanvasGroup>();
            _bdGroup.blocksRaycasts = false;
            _bdGroup.interactable = false;
            _bdGroup.alpha = 0f;

            Image black = NewBox("Black", root.transform, Color.black);
            Stretch(black.rectTransform);
            RectTransform pic = NewUi("Picture", root.transform);
            Stretch(pic);
            _bdPicture = pic.gameObject.AddComponent<RawImage>();
            _bdPicture.texture = tex;
            _bdPicture.raycastTarget = false;
            var fit = pic.gameObject.AddComponent<AspectRatioFitter>();
            fit.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;   // cover the screen, trimming what doesn't fit
            fit.aspectRatio = (float)tex.width / Mathf.Max(1, tex.height);
            root.SetActive(false);

            _torchL = NewLight(root.transform, "TorchLeft");
            _torchR = NewLight(root.transform, "TorchRight");
            _aurora = NewLight(root.transform, "Aurora");
            _fill = NewLight(root.transform, "Front");
            Plugin.Log.LogInfo("CharacterScreen: backdrop " + pictures[index].Name + " (" + (index + 1) + " of " + pictures.Count + ").");
        }

        private static Light NewLight(Transform parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.shadows = LightShadows.None;
            l.renderMode = LightRenderMode.ForcePixel;   // proper per-pixel light on the character
            go.SetActive(false);
            return l;
        }

        // True when our picture will be shown on the character screen (the start screen picture stays away then).
        internal static bool BackdropReady { get { return _bdCanvas != null && BackdropEnabled.Value; } }

        private static void UpdateBackdrop(FejdStartup fs)
        {
            if (_bdCanvas == null || _cam == null) return;
            bool onScreen = Active(fs.m_characterSelectScreen);
            bool want = BackdropEnabled.Value && onScreen;
            GameObject player = PlayerInstance(fs);

            // Opening the screen: jump the camera to its spot so the character doesn't slide across the picture.
            if (onScreen && !_wasOnScreen && want && SnapCamera.Value && fs.m_cameraMarkerCharacter != null)
            {
                fs.m_mainCamera.transform.position = fs.m_cameraMarkerCharacter.position;
                fs.m_mainCamera.transform.rotation = fs.m_cameraMarkerCharacter.rotation;
                CamSpeed(fs) = Vector3.zero;
                CamRotSpeed(fs) = Vector3.zero;
            }
            _wasOnScreen = onScreen;

            // Appear at once (a fade-in would let the campfire show through for a moment); fade out when leaving.
            float fade = FadeSeconds.Value;
            if (want || fade <= 0f) _bdGroup.alpha = want ? 1f : 0f;
            else _bdGroup.alpha = Mathf.MoveTowards(_bdGroup.alpha, 0f, Time.unscaledDeltaTime / fade);
            bool visible = _bdGroup.alpha > 0.001f;
            if (_bdCanvas.gameObject.activeSelf != visible) _bdCanvas.gameObject.SetActive(visible);

            // Hide the scenery while the picture is up, and bring it back as soon as we leave.
            bool hide = want;
            SetSceneryHidden(hide, player);
            SetGameLightsDimmed(want);
            if (!visible) return;

            float b = PictureBrightness.Value;
            _bdPicture.color = new Color(b, b, b, 1f);

            Transform marker = fs.m_cameraMarkerCharacter != null ? fs.m_cameraMarkerCharacter : _cam.transform;
            Vector3 right = Flat(marker.right), forward = Flat(marker.forward);
            Vector3 basePoint = fs.m_characterPreviewPoint != null ? fs.m_characterPreviewPoint.position : marker.position + forward * 3f;
            Vector3 charPos = basePoint + right * CharRight.Value + Vector3.up * CharUp.Value - forward * CharForward.Value;
            if (player != null)
            {
                if (player.transform.position != charPos) player.transform.position = charPos;
                Vector3 scale = Vector3.one * CharScale.Value;
                if (player.transform.localScale != scale) player.transform.localScale = scale;
            }

            // Hang the picture just behind the character, measured along the camera's view.
            Transform cam = _cam.transform;
            float dist = Vector3.Dot(charPos - cam.position, cam.forward) + PictureDistance.Value * CharScale.Value;
            _bdCanvas.planeDistance = Mathf.Clamp(dist, _cam.nearClipPlane + 0.5f, _cam.farClipPlane * 0.9f);

            UpdateLights(charPos, right, forward);
        }

        private static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            return v.sqrMagnitude < 0.0001f ? Vector3.forward : v.normalized;
        }

        private static void UpdateLights(Vector3 charPos, Vector3 right, Vector3 forward)
        {
            float t = Time.unscaledTime;
            bool torches = TorchesOn.Value;
            SetLight(_torchL, torches, charPos - right * TorchSpread.Value + Vector3.up * 1.6f + forward * 0.3f,
                TorchColor.Value, TorchIntensity.Value * Flicker(t, 0f), 6f);
            SetLight(_torchR, torches, charPos + right * TorchSpread.Value + Vector3.up * 1.6f + forward * 0.3f,
                TorchColor.Value, TorchIntensity.Value * Flicker(t, 37f), 6f);
            float pulse = 1f + 0.12f * Mathf.Sin(t * 0.7f);   // a slow breathing glow
            SetLight(_aurora, AuroraOn.Value, charPos + Vector3.up * 3.5f + forward * 2.5f,
                AuroraColor.Value, AuroraIntensity.Value * pulse, 9f);
            // Front light: between the camera and the character, a little above head height.
            SetLight(_fill, FillOn.Value, charPos - forward * 3f + Vector3.up * 2f,
                FillColor.Value, FillIntensity.Value, 8f);
        }

        // Torch brightness multiplier: two layers of Perlin noise, a slow sway and a fast crackle.
        private static float Flicker(float t, float seed)
        {
            float slow = Mathf.PerlinNoise(t * 1.3f, seed) - 0.5f;
            float fast = Mathf.PerlinNoise(t * 9f, seed + 11f) - 0.5f;
            return Mathf.Max(0f, 1f + TorchFlicker.Value * (slow * 1.2f + fast * 0.8f));
        }

        private static void SetLight(Light l, bool on, Vector3 pos, Color color, float intensity, float range)
        {
            if (l == null) return;
            if (l.gameObject.activeSelf != on) l.gameObject.SetActive(on);
            if (!on) return;
            l.transform.position = pos;
            l.color = color;
            l.intensity = intensity;
            l.range = range;
        }

        // Hides everything but the character (and our picture), or puts the scenery back. Two steps:
        //  1. the camera draws only the layers the character is on (Camera.cullingMask), and
        //  2. scenery that shares a layer with the character (the campfire, its stones) has its
        //     Renderer switched off. That list is made once when the picture has faded in, so it
        //     never includes a character spawned later when you switch.
        private static readonly List<Renderer> _hiddenRenderers = new List<Renderer>();

        private static void SetSceneryHidden(bool hide, GameObject player)
        {
            if (hide)
            {
                if (!_maskApplied)
                {
                    _savedMask = _cam.cullingMask;
                    _maskApplied = true;
                    _maskFor = null;
                    _hiddenRenderers.Clear();
                    SetBlurOff(NoBlur.Value);
                    foreach (Renderer r in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                    {
                        if (!r.enabled) continue;
                        if (player != null && r.transform.IsChildOf(player.transform)) continue;
                        r.enabled = false;
                        _hiddenRenderers.Add(r);
                    }
                }
                // Worked out again for a new character, and every half second, because the game adds
                // armour and weapons to the preview a moment after spawning it.
                if (player != _maskFor || Time.unscaledTime >= _nextMaskCheck)
                {
                    _maskFor = player;
                    _nextMaskCheck = Time.unscaledTime + 0.5f;
                    _charMask = 1 << 5;   // UI layer, for the picture
                    if (player != null)
                        foreach (Renderer r in player.GetComponentsInChildren<Renderer>(true))
                            _charMask |= 1 << r.gameObject.layer;
                }
                if (_cam.cullingMask != _charMask) _cam.cullingMask = _charMask;
            }
            else if (_maskApplied)
            {
                _cam.cullingMask = _savedMask;
                _maskApplied = false;
                foreach (Renderer r in _hiddenRenderers)
                    if (r != null) r.enabled = true;
                SetBlurOff(false);
                _hiddenRenderers.Clear();
            }
        }

        // The menu camera's depth-of-field blur: a camera effect script called DepthOfField (from Unity's
        // old standard effects, which the mod doesn't reference, so it's found by name). CameraEffects
        // only switches it on or off when graphics settings change, so switching it off here sticks
        // until we switch it back.
        private static readonly List<Behaviour> _blurOff = new List<Behaviour>();

        private static void SetBlurOff(bool off)
        {
            if (off)
            {
                foreach (Behaviour b in _cam.GetComponentsInChildren<Behaviour>())
                    if (b != null && b.enabled && b.GetType().Name == "DepthOfField") { b.enabled = false; _blurOff.Add(b); }
            }
            else
            {
                foreach (Behaviour b in _blurOff) if (b != null) b.enabled = true;
                _blurOff.Clear();
            }
        }

        // Turns the game's own lights down while the picture is shown (GameLightsBrightness), and back up after.
        // Fire lights have the game's LightFlicker script, which sets the brightness every frame from
        // its private m_baseIntensity, so for those we scale that instead.
        private static readonly AccessTools.FieldRef<LightFlicker, float> FlickerBase =
            AccessTools.FieldRefAccess<LightFlicker, float>("m_baseIntensity");

        private static void SetGameLightsDimmed(bool dim)
        {
            bool wantDim = dim && GameLights.Value < 0.999f;
            if (wantDim && _dimmed.Count == 0)
            {
                foreach (Light l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                {
                    if (l == _torchL || l == _torchR || l == _aurora || l == _fill) continue;
                    var flicker = l.GetComponent<LightFlicker>();
                    _dimmed[l] = flicker != null ? FlickerBase(flicker) : l.intensity;
                    if (flicker != null) FlickerBase(flicker) *= GameLights.Value;
                    l.intensity *= GameLights.Value;
                }
            }
            else if (!wantDim && _dimmed.Count > 0)
            {
                foreach (var kv in _dimmed)
                {
                    if (kv.Key == null) continue;
                    var flicker = kv.Key.GetComponent<LightFlicker>();
                    if (flicker != null) FlickerBase(flicker) = kv.Value;
                    else kv.Key.intensity = kv.Value;
                }
                _dimmed.Clear();
            }
        }

        // Frees the picture when the menu scene closes (Unity doesn't free textures on its own).
        private class TextureHolder : MonoBehaviour
        {
            internal Texture2D Texture;
            private void OnDestroy() { if (Texture != null) Destroy(Texture); }
        }
    }
}
