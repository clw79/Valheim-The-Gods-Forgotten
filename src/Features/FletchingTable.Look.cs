using System;
using System.Collections.Generic;
using UnityEngine;

namespace TheGodsForgotten
{
    // Fletching Table, part 3: the models (src/Assets/fletch_*.obj).
    //
    // They are simple stand-ins in the shape of the look Chris approved, until the finished models are ready. The wood is
    // cut from the texture of the game's own wood chest, so it matches what you build. The rest are plain colours.
    internal static partial class FletchingTable
    {
        private class LookMaker
        {
            // Material names in the models. Wood: how dark its planks are.
            private static readonly Dictionary<string, float> Woods = new Dictionary<string, float> { { "wood", 1f }, { "dark", 0.7f } };
            private static readonly Dictionary<string, Color> Plains = new Dictionary<string, Color>
            {
                { "steel", new Color(0.24f, 0.31f, 0.41f) }, { "rune", new Color(0.47f, 0.86f, 1f) }, { "leather", new Color(0.37f, 0.22f, 0.13f) },
                { "straw", new Color(0.68f, 0.56f, 0.32f) }, { "red", new Color(0.50f, 0.15f, 0.13f) }, { "pale", new Color(0.75f, 0.71f, 0.62f) },
                { "slate", new Color(0.22f, 0.25f, 0.28f) }, { "string", new Color(0.78f, 0.75f, 0.66f) },
            };

            private readonly Material _base;
            private readonly Color32[] _planks;
            private readonly int _width, _height;
            private readonly Dictionary<string, Material> _made = new Dictionary<string, Material>();   // shared by all five

            internal LookMaker(ZNetScene scene, GameObject bench)
            {
                GameObject chest = scene.m_prefabs.Find(p => p != null && p.name == "piece_chest_wood");
                _base = PieceMaterial(chest) ?? PieceMaterial(bench);
                if (_base == null) throw new Exception("the game's piece material was not found");
                if (chest == null) return;
                try { _planks = ReadPixels(_base.GetTexture("_MainTex"), out _width, out _height); }
                catch (Exception ex) { Plugin.Log.LogWarning("FletchingTable: reading the chest's wood failed, plain brown is used.\n" + ex); }
            }

            // The game's own material for built things, so ours get the same light, rain and snow.
            private static Material PieceMaterial(GameObject go)
            {
                if (go == null) return null;
                foreach (MeshRenderer r in go.GetComponentsInChildren<MeshRenderer>(true))
                    foreach (Material m in r.sharedMaterials)
                        if (m != null && m.shader != null && m.shader.name == "Custom/Piece") return m;
                return null;
            }

            internal void AddModel(GameObject go, string name, Vector3 size)
            {
                List<string> names;
                Mesh mesh = ObjMesh.Load("fletch_" + name.ToLowerInvariant(), out names);
                if (mesh == null) throw new Exception("the model of " + name + " is missing from the mod");
                mesh.name = "TGF_Fletching_" + name;

                var model = new GameObject("New");
                model.layer = go.layer;
                model.transform.SetParent(go.transform, false);
                model.AddComponent<MeshFilter>().sharedMesh = mesh;
                var materials = new Material[names.Count];
                for (int i = 0; i < materials.Length; i++) materials[i] = MaterialFor(names[i]);
                model.AddComponent<MeshRenderer>().sharedMaterials = materials;
                var box = model.AddComponent<BoxCollider>();
                box.center = new Vector3(0f, size.y / 2f, 0f);
                box.size = size;

                // The game swaps between a new, worn and broken look as a piece takes damage. We have one look for all three.
                WearNTear wear = go.GetComponent<WearNTear>();
                wear.m_new = wear.m_worn = wear.m_broken = model;
                wear.m_wet = null;
                wear.m_snow = wear.m_snowWorn = wear.m_snowBroken = null;
                wear.m_fragmentRoots = new GameObject[0];
                wear.m_nonSolidRenderers = new List<Renderer>();
            }

            private Material MaterialFor(string name)
            {
                Material m;
                if (_made.TryGetValue(name, out m)) return m;
                m = new Material(_base) { name = "TheGodsForgotten_Fletching_" + name };
                // The chest's bump and glow pictures would land in the wrong place. The metal slot needs a black picture:
                // left empty, the game draws the whole thing as dark metal.
                foreach (string slot in new[] { "_BumpMap", "_EmissionMap" })
                    if (m.HasProperty(slot)) m.SetTexture(slot, null);
                if (m.HasProperty("_MetallicTex")) m.SetTexture("_MetallicTex", Texture2D.blackTexture);

                float shade;
                Color plain;
                bool wood = Woods.TryGetValue(name, out shade);
                if (wood) plain = new Color(0.55f, 0.38f, 0.21f) * shade;   // only when the chest's wood can't be read
                else if (!Plains.TryGetValue(name, out plain)) plain = Color.grey;
                m.SetTexture("_MainTex", wood && _planks != null ? Planks(shade) : Plain(plain));
                m.SetTextureScale("_MainTex", Vector2.one);
                m.SetTextureOffset("_MainTex", Vector2.zero);
                if (m.HasProperty("_Color")) m.SetColor("_Color", Color.white);
                if (name == "rune" && m.HasProperty("_EmissionColor"))
                {
                    m.EnableKeyword("_EMISSION");
                    m.SetColor("_EmissionColor", plain * 1.5f);
                }
                _made[name] = m;
                return m;
            }

            // The game's textures can't be read directly, so draw it onto a canvas on the graphics card and read that.
            private static Color32[] ReadPixels(Texture source, out int width, out int height)
            {
                width = source.width;
                height = source.height;
                RenderTexture canvas = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                RenderTexture before = RenderTexture.active;
                var copy = new Texture2D(width, height, TextureFormat.RGBA32, false);
                try
                {
                    Graphics.Blit(source, canvas);
                    RenderTexture.active = canvas;
                    copy.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                    return copy.GetPixels32();
                }
                finally
                {
                    RenderTexture.active = before;
                    RenderTexture.ReleaseTemporary(canvas);
                    UnityEngine.Object.Destroy(copy);
                }
            }

            // The band of plain planks in the chest's texture (26% to 51% up), four times above each other and each time
            // shifted sideways, so the repeat doesn't show.
            private Texture2D Planks(float shade)
            {
                int start = Mathf.RoundToInt(0.265f * _height), band = Mathf.Max(1, Mathf.RoundToInt(0.245f * _height));
                var pixels = new Color32[_width * band * 4];
                for (int k = 0; k < 4; k++)
                {
                    int shift = k * 37 * _width / 128;
                    for (int y = 0; y < band; y++)
                        for (int x = 0; x < _width; x++)
                        {
                            Color32 c = _planks[(start + y) * _width + (x + shift) % _width];
                            pixels[(k * band + y) * _width + x] = new Color32((byte)(c.r * shade), (byte)(c.g * shade), (byte)(c.b * shade), 255);
                        }
                }
                return Finish(new Texture2D(_width, band * 4, TextureFormat.RGBA32, true), pixels);
            }

            // One colour with light noise.
            private static Texture2D Plain(Color colour)
            {
                const int size = 32;
                var pixels = new Color32[size * size];
                for (int i = 0; i < pixels.Length; i++)
                {
                    float n = 1f + 0.12f * (Mathf.PerlinNoise(i % size * 0.3f, i / size * 0.3f) - 0.5f);
                    pixels[i] = new Color(colour.r * n, colour.g * n, colour.b * n, 1f);
                }
                return Finish(new Texture2D(size, size, TextureFormat.RGBA32, true), pixels);
            }

            private static Texture2D Finish(Texture2D tex, Color32[] pixels)
            {
                tex.name = "TheGodsForgotten_Fletching";
                tex.wrapMode = TextureWrapMode.Repeat;
                tex.SetPixels32(pixels);
                tex.Apply(true);
                return tex;
            }
        }
    }
}
