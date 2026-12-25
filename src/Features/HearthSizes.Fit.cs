using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Hearth sizes, part 2: making a copied hearth fit its size.
    //
    // Stretching the object sideways takes care of the stones, the walls you bump into and the snap points. These
    // don't follow by themselves: areas shaped like a ball (Unity stretches a ball evenly, by its widest side), and
    // flames, smoke and light, which have sizes of their own.
    internal static partial class HearthSizes
    {
        private static void Fit(GameObject go, Size size)
        {
            float wide = size.Width / NormalWidth, deep = size.Depth / NormalDepth;
            float even = Mathf.Sqrt(wide * deep);   // even = how much bigger it is overall

            FitAreas(go, Mathf.Max(1f, Mathf.Max(wide, deep)));
            Fireplace fire = go.GetComponent<Fireplace>();
            if (FitFlames.Value)
            {
                FitLook(go, even);
                foreach (SmokeSpawner smoke in go.GetComponentsInChildren<SmokeSpawner>(true)) smoke.m_spawnRadius *= even;
                FitFuelPuff(fire, size, wide, deep, even);
            }
            // Where the fire can set things alight (only used where the game's fire hazard is on).
            var sideways = new Vector3(wide, 1f, deep);
            fire.m_igniteCapsuleRadius *= even;
            fire.m_igniteCapsuleStart = Vector3.Scale(fire.m_igniteCapsuleStart, sideways);
            fire.m_igniteCapsuleEnd = Vector3.Scale(fire.m_igniteCapsuleEnd, sideways);

            go.transform.localScale = Vector3.Scale(go.transform.localScale, sideways);
        }

        // An EffectArea is an invisible area that does something: warmth, "this is a player's base", or burning you.
        private static void FitAreas(GameObject go, float widest)
        {
            foreach (EffectArea ea in go.GetComponentsInChildren<EffectArea>(true))
            {
                var ball = ea.GetComponent<SphereCollider>();
                if (ball == null) continue;
                if ((ea.m_type & EffectArea.Type.Burning) != 0)
                {
                    // The part that burns you and heats cooking pots. A box follows the shape of the hearth and keeps
                    // its height, so pots above a small one still get their heat.
                    Vector3 center = ball.center, scale = ea.transform.lossyScale;
                    float across = ball.radius * 2f * Mathf.Max(Mathf.Abs(scale.x), Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
                    UnityEngine.Object.DestroyImmediate(ball);
                    var box = ea.gameObject.AddComponent<BoxCollider>();
                    box.isTrigger = true;
                    box.center = center;
                    box.size = BurnBox(go.transform, ea.transform, across);
                }
                else ball.radius /= widest;   // warmth and base area reach as far as on a normal hearth
            }
        }

        // The box for a normal hearth, before the hearth is stretched. It must already have the normal hearth's shape
        // (4 wide to 3 deep): the stretch then makes it square on a 2x2, twice as wide as deep on a 4x2, and so on.
        // It covers as much floor as a square of the ball's width.
        private static Vector3 BurnBox(Transform hearth, Transform area, float across)
        {
            float shape = Mathf.Sqrt(NormalWidth / NormalDepth);
            var wanted = new Vector3(across * shape, across, across / shape);
            // The area may be turned or scaled inside the hearth, so find which way each of its sides points.
            var axes = new[] { area.right, area.up, area.forward };
            Vector3 scale = area.lossyScale, size = Vector3.one;
            for (int i = 0; i < 3; i++)
            {
                Vector3 way = hearth.InverseTransformDirection(axes[i]);
                float x = Mathf.Abs(way.x), y = Mathf.Abs(way.y), z = Mathf.Abs(way.z);
                float length = y >= x && y >= z ? wanted.y : x >= z ? wanted.x : wanted.z;
                size[i] = length / Mathf.Max(0.001f, Mathf.Abs(scale[i]));
            }
            return size;
        }

        // Adding wood gives a puff of sparks. The game makes it as a loose object that other players see too, so each
        // size needs its own copy with its own name.
        private static void FitFuelPuff(Fireplace fire, Size size, float wide, float deep, float even)
        {
            EffectList.EffectData[] normal = fire.m_fuelAddedEffects != null ? fire.m_fuelAddedEffects.m_effectPrefabs : null;
            if (normal == null) return;
            var list = new EffectList.EffectData[normal.Length];
            for (int i = 0; i < normal.Length; i++)
            {
                EffectList.EffectData n = normal[i];
                list[i] = n;
                if (i >= MaxFuelEffects || n == null || !n.m_enabled || n.m_prefab == null || !HasLook(n.m_prefab)) continue;

                GameObject puff = UnityEngine.Object.Instantiate(n.m_prefab, _holder.transform, false);
                puff.name = FuelName(size, i);
                FitLook(puff, even);
                puff.transform.localScale = Vector3.Scale(puff.transform.localScale, new Vector3(wide, even, deep));
                Made[puff.name.GetStableHashCode()] = puff;
                list[i] = new EffectList.EffectData
                {
                    m_prefab = puff,
                    m_enabled = true,
                    m_variant = n.m_variant,
                    m_attach = n.m_attach,
                    m_follow = n.m_follow,
                    m_inheritParentRotation = n.m_inheritParentRotation,
                    m_inheritParentScale = n.m_inheritParentScale,
                    m_multiplyParentVisualScale = n.m_multiplyParentVisualScale,
                    m_randomRotation = n.m_randomRotation,
                    m_scale = false,   // on would put our size back to normal
                    m_childTransform = n.m_childTransform
                };
            }
            fire.m_fuelAddedEffects = new EffectList { m_effectPrefabs = list };
        }

        // ---------------------------------------------------------------- flames and light

        // Flames and sparks are Unity ParticleSystems. Unity's file for those isn't among the ones the mod is built
        // with, so its settings are looked up by name here. A setting that isn't found is skipped.
        private static readonly Type ParticleType =
            Type.GetType("UnityEngine.ParticleSystem, UnityEngine.ParticleSystemModule") ??
            AccessTools.TypeByName("UnityEngine.ParticleSystem");

        private static bool HasLook(GameObject go)
        {
            return go.GetComponentInChildren<Light>(true) != null ||
                   (ParticleType != null && go.GetComponentsInChildren(ParticleType, true).Length > 0);
        }

        private static void FitLook(GameObject go, float even)
        {
            foreach (Light light in go.GetComponentsInChildren<Light>(true)) light.range *= even;
            if (ParticleType == null) return;
            PropertyInfo mainOf = ParticleType.GetProperty("main");
            foreach (Component flames in go.GetComponentsInChildren(ParticleType, true))
            {
                object main = mainOf.GetValue(flames, null);
                PropertyInfo mode = main.GetType().GetProperty("scalingMode");
                if (mode == null || !mode.CanWrite) continue;

                // "Shape" spreads the flames over the stretched hearth without stretching each flame. What the old
                // mode did to a flame's size has to be put into the size itself.
                string old = mode.GetValue(main, null).ToString();
                float was = old == "Local" ? flames.transform.localScale.x
                          : old == "Hierarchy" ? flames.transform.lossyScale.x : 1f;
                mode.SetValue(main, Enum.Parse(mode.PropertyType, "Shape"), null);

                float bigger = Mathf.Abs(was) * even;
                Multiply(main, "startSizeXMultiplier", bigger);
                PropertyInfo threeSizes = main.GetType().GetProperty("startSize3D");
                if (threeSizes != null && (bool)threeSizes.GetValue(main, null))
                {
                    Multiply(main, "startSizeYMultiplier", bigger);
                    Multiply(main, "startSizeZMultiplier", bigger);
                }
                Multiply(main, "startSpeedMultiplier", bigger);
            }
        }

        private static void Multiply(object settings, string name, float by)
        {
            PropertyInfo p = settings.GetType().GetProperty(name);
            if (p != null && p.CanRead && p.CanWrite) p.SetValue(settings, (float)p.GetValue(settings, null) * by, null);
        }

        // ---------------------------------------------------------------- the picture in the hammer menu

        // The normal hearth's picture, drawn smaller for smaller hearths so you can tell them apart. Null: keep the
        // normal picture (also on a server without a screen).
        private static Sprite SmallerIcon(Sprite icon, Size size)
        {
            float scale = Mathf.Sqrt(size.Width * size.Depth / 16f);
            if (icon == null || scale >= 0.99f || SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                return null;
            scale = Mathf.Max(0.35f, scale);
            RenderTexture before = RenderTexture.active, rt = null;
            try
            {
                Texture2D src = icon.texture;
                Rect r = icon.textureRect;
                int full = Mathf.Max(1, Mathf.RoundToInt(Mathf.Max(r.width, r.height)));
                int w = Mathf.Max(1, Mathf.RoundToInt(r.width * scale)), h = Mathf.Max(1, Mathf.RoundToInt(r.height * scale));
                rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                Graphics.Blit(src, rt, new Vector2(r.width / src.width, r.height / src.height),
                    new Vector2(r.x / src.width, r.y / src.height));
                RenderTexture.active = rt;
                var tex = new Texture2D(full, full, TextureFormat.RGBA32, false);
                tex.SetPixels32(new Color32[full * full]);   // see-through
                tex.ReadPixels(new Rect(0, 0, w, h), (full - w) / 2, (full - h) / 2);
                tex.Apply();
                tex.name = "TheGodsForgotten_Hearth_" + size.Text;
                return Sprite.Create(tex, new Rect(0, 0, full, full), new Vector2(0.5f, 0.5f));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("HearthSizes: no own picture for " + size.Text + ": " + ex.Message);
                return null;
            }
            finally
            {
                RenderTexture.active = before;
                if (rt != null) RenderTexture.ReleaseTemporary(rt);
            }
        }
    }
}
