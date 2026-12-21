using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Runestones, part 3: the rune-blue glow.
    //
    // A runestone's red glow can come from three things: a glowing ("emissive") material on the runes,
    // a Light next to the stone, and spark particles. We recolour anything warm (red, orange) in those to
    // GlowColor, keeping how bright it was. Stone grey and other colours are left alone.
    // Materials are shared by every copy of a stone, so we make one blue copy of each and reuse it.
    internal static partial class Runestones
    {
        internal static class Look
        {
            private static readonly HashSet<int> _done = new HashSet<int>();
            private static readonly Dictionary<Material, Material> _blueMaterials = new Dictionary<Material, Material>();
            private static readonly Dictionary<Texture, Texture2D> _greyTextures = new Dictionary<Texture, Texture2D>();

            private static readonly string[] ColorProps = { "_EmissionColor", "_EmissiveColor", "_GlowColor", "_TintColor" };
            private static readonly string[] EmissionTexProps = { "_EmissionMap", "_EmissiveTex", "_EmissionTex", "_GlowTex" };

            internal static void Apply(RuneStone stone)
            {
                if (stone == null || !BlueGlow.Value) return;
                if (!_done.Add(stone.GetInstanceID())) return;
                try
                {
                    foreach (Renderer r in NearbyRenderers(stone)) Recolour(r);
                    foreach (Light l in NearbyLights(stone)) l.color = Shift(l.color, true);
                    Particles.Recolour(stone.gameObject);
                }
                catch (Exception ex) { Plugin.Log.LogWarning("Runestones: could not recolour " + stone.name + ": " + ex.Message); }
            }

            // Lights under the stone, plus lights within a few metres in the same location (some stones keep
            // their light beside them rather than inside).
            private static IEnumerable<Light> NearbyLights(RuneStone stone)
            {
                Location loc = stone.GetComponentInParent<Location>();
                Transform root = loc != null ? loc.transform : stone.transform;
                Vector3 p = stone.transform.position;
                foreach (Light l in root.GetComponentsInChildren<Light>(true))
                    if (l.transform.IsChildOf(stone.transform) || (l.transform.position - p).sqrMagnitude < 6f * 6f)
                        yield return l;
            }

            // The stone's own renderers, plus renderers right beside it in the same location. A Vegvisir's glowing
            // rune picture can sit next to the stone object rather than inside it.
            private static IEnumerable<Renderer> NearbyRenderers(RuneStone stone)
            {
                foreach (Renderer r in stone.GetComponentsInChildren<Renderer>(true)) yield return r;
                Location loc = stone.GetComponentInParent<Location>();
                Transform root = loc != null ? loc.transform : stone.transform.parent;
                if (root == null) yield break;
                Vector3 p = stone.transform.position;
                foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
                {
                    if (r.transform.IsChildOf(stone.transform)) continue;
                    if ((r.bounds.center - p).sqrMagnitude < 3f * 3f) yield return r;
                }
            }

            private static void Recolour(Renderer r)
            {
                Material[] mats = r.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null) continue;
                    Material blue = BlueMaterial(mats[i]);
                    if (blue != mats[i]) { mats[i] = blue; changed = true; }
                }
                if (changed) r.sharedMaterials = mats;
            }

            // A blue copy of a material, or the same material if nothing in it glows warm.
            private static Material BlueMaterial(Material mat)
            {
                Material cached;
                if (_blueMaterials.TryGetValue(mat, out cached)) return cached;
                if (_blueMaterials.ContainsValue(mat)) return mat;   // already one of ours

                Material copy = null;
                float strength = 0f;
                foreach (string prop in ColorProps)
                {
                    if (!mat.HasProperty(prop)) continue;
                    Color c = mat.GetColor(prop);
                    strength = Mathf.Max(strength, c.maxColorComponent);
                    if (!IsWarm(c)) continue;
                    if (copy == null) copy = new Material(mat) { name = mat.name + " (rune blue)" };
                    copy.SetColor(prop, Shift(c, false));
                }

                // Runes painted red in a glow picture: make the picture grey, then let the (blue) glow colour tint it.
                foreach (string prop in EmissionTexProps)
                {
                    if (!mat.HasProperty(prop)) continue;
                    Texture tex = mat.GetTexture(prop);
                    if (tex == null) continue;
                    Texture2D grey = GreyIfWarm(tex);
                    if (grey == null) continue;
                    if (copy == null) copy = new Material(mat) { name = mat.name + " (rune blue)" };
                    copy.SetTexture(prop, grey);
                    if (copy.HasProperty("_EmissionColor"))
                    {
                        Color c = copy.GetColor("_EmissionColor");
                        if (!IsBlueish(c))
                            copy.SetColor("_EmissionColor", Tint(Mathf.Max(strength, 1f), c.a));
                    }
                }

                // Glowing materials that take their glow from the main picture (unlit/additive shaders, or emission
                // switched on): if that picture or the main colour is red, make it grey and tint it rune blue.
                if (LooksEmissive(mat))
                {
                    if (mat.HasProperty("_Color") && IsWarm(mat.GetColor("_Color")))
                    {
                        if (copy == null) copy = new Material(mat) { name = mat.name + " (rune blue)" };
                        Color c = mat.GetColor("_Color");
                        copy.SetColor("_Color", Tint(c.maxColorComponent, c.a));
                    }
                    if (mat.HasProperty("_MainTex") && mat.GetTexture("_MainTex") != null)
                    {
                        Texture2D grey = GreyIfWarm(mat.GetTexture("_MainTex"));
                        if (grey != null)
                        {
                            if (copy == null) copy = new Material(mat) { name = mat.name + " (rune blue)" };
                            copy.SetTexture("_MainTex", grey);
                            if (copy.HasProperty("_Color"))
                            {
                                Color c = copy.GetColor("_Color");
                                if (!IsBlueish(c)) copy.SetColor("_Color", Tint(Mathf.Max(c.maxColorComponent, 1f), c.a));
                            }
                        }
                    }
                }

                Material result = copy ?? mat;
                _blueMaterials[mat] = result;
                return result;
            }

            // A material that glows: an unlit, additive or glow shader, or emission switched on with a bright colour.
            private static bool LooksEmissive(Material mat)
            {
                string shader = mat.shader != null ? mat.shader.name.ToLowerInvariant() : "";
                if (shader.Contains("unlit") || shader.Contains("additive") || shader.Contains("particle") ||
                    shader.Contains("glow") || shader.Contains("emiss") || shader.Contains("decal") || shader.Contains("rune"))
                    return true;
                if (mat.IsKeywordEnabled("_EMISSION")) return true;
                return mat.HasProperty("_EmissionColor") && mat.GetColor("_EmissionColor").maxColorComponent > 0.05f;
            }

            // Warm = clearly red, orange or yellow-orange (not grey, not dark).
            internal static bool IsWarm(Color c)
            {
                float h, s, v;
                Color.RGBToHSV(new Color(c.r, c.g, c.b), out h, out s, out v);
                return v > 0.02f && s > 0.3f && (h < 0.15f || h > 0.9f);
            }

            internal static bool IsBlueish(Color c)
            {
                float h, s, v;
                Color.RGBToHSV(new Color(c.r, c.g, c.b), out h, out s, out v);
                return s > 0.3f && h > 0.45f && h < 0.7f;
            }

            // The glow colour at a given brightness (bright glows go above 1, which makes them bloom).
            internal static Color Tint(float strength, float alpha)
            {
                Color g = GlowColor.Value;
                float m = Mathf.Max(g.maxColorComponent, 0.001f);
                return new Color(g.r / m * strength, g.g / m * strength, g.b / m * strength, alpha);
            }

            // Same brightness, glow colour. Lights keep their 0-1 colour (their brightness is separate).
            internal static Color Shift(Color c, bool light)
            {
                if (!IsWarm(c)) return c;
                if (light) return new Color(GlowColor.Value.r, GlowColor.Value.g, GlowColor.Value.b, c.a);
                return Tint(c.maxColorComponent, c.a);
            }

            // Game pictures can't be read directly, so we draw it into a temporary picture, read that back,
            // and keep only how bright each pixel is. Null if the picture isn't mainly warm-coloured.
            private static Texture2D GreyIfWarm(Texture tex)
            {
                Texture2D cached;
                if (_greyTextures.TryGetValue(tex, out cached)) return cached;
                Texture2D result = null;
                int w = Mathf.Min(tex.width, 1024), h = Mathf.Min(tex.height, 1024);
                RenderTexture rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
                RenderTexture old = RenderTexture.active;
                try
                {
                    Graphics.Blit(tex, rt);
                    RenderTexture.active = rt;
                    var read = new Texture2D(w, h, TextureFormat.RGBA32, true);
                    read.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                    Color32[] px = read.GetPixels32();
                    // Average colour of the glowing pixels, weighted by brightness.
                    double r = 0, g = 0, b = 0;
                    for (int i = 0; i < px.Length; i += 7)
                    {
                        int m = Math.Max(px[i].r, Math.Max(px[i].g, px[i].b));
                        if (m < 40) continue;
                        r += px[i].r * m; g += px[i].g * m; b += px[i].b * m;
                    }
                    double top = Math.Max(r, Math.Max(g, b));
                    if (top > 0 && IsWarm(new Color((float)(r / top), (float)(g / top), (float)(b / top))))
                    {
                        for (int i = 0; i < px.Length; i++)
                        {
                            byte m = Math.Max(px[i].r, Math.Max(px[i].g, px[i].b));
                            px[i] = new Color32(m, m, m, px[i].a);
                        }
                        read.SetPixels32(px);
                        read.Apply(true, true);
                        read.name = tex.name + " (grey)";
                        result = read;
                    }
                    else UnityEngine.Object.Destroy(read);
                }
                finally
                {
                    RenderTexture.active = old;
                    RenderTexture.ReleaseTemporary(rt);
                }
                _greyTextures[tex] = result;
                return result;
            }

            // tgf_runestones look: lists what the nearest stone is made of, so a stone that stays red can be fixed.
            internal static string Describe(Vector3 near)
            {
                RuneStone best = null;
                float bestD = 30f * 30f;
                // A one-off search when you type the command (never every frame).
#pragma warning disable 618
                RuneStone[] all = UnityEngine.Object.FindObjectsOfType<RuneStone>();
#pragma warning restore 618
                foreach (RuneStone s in all)
                {
                    float d = (s.transform.position - near).sqrMagnitude;
                    if (d < bestD) { bestD = d; best = s; }
                }
                if (best == null) return "Runestones: no runestone within 30 m.";
                var sb = new StringBuilder();
                sb.Append("Runestone '").Append(best.name).Append("' at ").Append(StoneKey(best))
                  .Append(", skill ").Append(StoneSkill(best)).Append(", god ").Append(GodName(StoneSkill(best))).Append('\n');
                foreach (Renderer r in NearbyRenderers(best))
                {
                    sb.Append("  renderer ").Append(r.name).Append(" (").Append(r.GetType().Name).Append(")\n");
                    foreach (Material m in r.sharedMaterials)
                    {
                        if (m == null) continue;
                        sb.Append("    material ").Append(m.name).Append(" shader ").Append(m.shader != null ? m.shader.name : "?");
                        foreach (string p in ColorProps) if (m.HasProperty(p)) sb.Append(' ').Append(p).Append('=').Append(m.GetColor(p));
                        foreach (string p in EmissionTexProps) if (m.HasProperty(p) && m.GetTexture(p) != null) sb.Append(' ').Append(p).Append('=').Append(m.GetTexture(p).name);
                        if (m.HasProperty("_Color")) sb.Append(" _Color=").Append(m.GetColor("_Color"));
                        if (m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null) sb.Append(" _MainTex=").Append(m.GetTexture("_MainTex").name);
                        if (m.shaderKeywords.Length > 0) sb.Append(" keywords=").Append(string.Join(",", m.shaderKeywords));
                        sb.Append('\n');
                    }
                }
                foreach (Light l in NearbyLights(best))
                    sb.Append("  light ").Append(l.name).Append(" colour ").Append(l.color).Append(" intensity ").Append(l.intensity).Append('\n');
                sb.Append("  particle systems: ").Append(Particles.Count(best.gameObject));
                Plugin.Log.LogInfo(sb.ToString());
                return sb.ToString();
            }
        }

        // Spark particles. The particle part of Unity isn't in the libraries we build against, so we reach it
        // by name through reflection (looked up once). If it isn't found, sparks just keep their colour.
        private static class Particles
        {
            private static bool _looked;
            private static Type _psType, _gradientType;
            private static PropertyInfo _main, _startColor, _gradColor;

            private static bool Find()
            {
                if (_looked) return _psType != null;
                _looked = true;
                try
                {
                    _psType = Type.GetType("UnityEngine.ParticleSystem, UnityEngine.ParticleSystemModule");
                    if (_psType == null) return false;
                    _main = _psType.GetProperty("main");
                    _startColor = _main.PropertyType.GetProperty("startColor");
                    _gradientType = _startColor.PropertyType;
                    _gradColor = _gradientType.GetProperty("color");
                }
                catch (Exception ex) { Plugin.Log.LogWarning("Runestones: particle colours not available: " + ex.Message); _psType = null; }
                return _psType != null;
            }

            internal static int Count(GameObject go)
            {
                return Find() ? go.GetComponentsInChildren(_psType, true).Length : 0;
            }

            internal static void Recolour(GameObject go)
            {
                if (!Find()) return;
                foreach (Component ps in go.GetComponentsInChildren(_psType, true))
                {
                    object main = _main.GetValue(ps, null);           // a handle on the particle system's settings
                    object grad = _startColor.GetValue(main, null);
                    Color c = (Color)_gradColor.GetValue(grad, null);
                    if (!Look.IsWarm(c)) continue;
                    object blue = Activator.CreateInstance(_gradientType, new object[] { Look.Shift(c, true) });
                    _startColor.SetValue(main, blue, null);
                }
            }
        }

        // Some stones (Vegvisirs) are networked objects: the game takes them out of the location and spawns them
        // on their own, so Location.Awake never sees them. ZNetView.Awake runs once for every networked object as
        // it appears; a quick "is this a runestone?" check there catches them without any searching.
        [HarmonyPatch]
        private static class SweepPatch
        {
            [HarmonyPatch(typeof(ZNetView), "Awake")]
            [HarmonyPostfix]
            private static void NetworkedStone(ZNetView __instance)
            {
                if (!BlueGlow.Value) return;
                RuneStone stone = __instance.GetComponent<RuneStone>();
                if (stone != null) Look.Apply(stone);
            }
        }

        [HarmonyPatch]
        private static class LookPatches
        {
            // The game has just built a location (a lore stone's spot, a Vegvisir's ruin...): recolour its stones.
            [HarmonyPatch(typeof(Location), "Awake")]
            [HarmonyPostfix]
            private static void LocationBuilt(Location __instance)
            {
                if (!BlueGlow.Value) return;
                foreach (RuneStone s in __instance.GetComponentsInChildren<RuneStone>(true)) Look.Apply(s);
            }

            // Start-temple boss stones light up in their own colour when a boss trophy is hung: make that blue too.
            [HarmonyPatch(typeof(BossStone), "Start")]
            [HarmonyPrefix]
            private static void TempleStone(BossStone __instance)
            {
                if (!BlueGlow.Value) return;
                Color c = __instance.m_activeEmissiveColor;
                if (!Look.IsBlueish(c)) __instance.m_activeEmissiveColor = Look.Tint(Mathf.Max(c.maxColorComponent, 1f), c.a);
                Look.Apply(__instance.GetComponent<RuneStone>());
            }
        }
    }
}
