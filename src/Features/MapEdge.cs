using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // Feature: the big map gets the torn, yellowed edges of an old paper map.
    //
    // It is one picture with a clear middle, laid over the map's own picture. Its corners keep their shape and
    // the sides stretch, so it fits every screen. It lies under the pins, names and buttons, stays put while
    // you move or zoom the map, and never catches a click.
    [Feature(835)]
    internal static class MapEdge
    {
        private const string Section = "MapEdge";
        private const float Border = 64f;   // how far the torn paper reaches into the picture, in its pixels

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<float> Size;
        internal static ConfigEntry<float> Opacity;

        private static Image edge;
        private static Sprite picture;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true, "Give the big map the torn edges of an old paper map.");
            Size = config.Bind(Section, "Size", 1.5f,
                new ConfigDescription("How wide the torn edge is.", new AcceptableValueRange<float>(0.5f, 3f)));
            Opacity = config.Bind(Section, "Opacity", 1f,
                new ConfigDescription("How solid the edge is.", new AcceptableValueRange<float>(0.1f, 1f)));
            Enabled.SettingChanged += (s, e) => Apply();
            Size.SettingChanged += (s, e) => Apply();
            Opacity.SettingChanged += (s, e) => Apply();
            Plugin.Harmony.PatchAll(typeof(StartPatch));
        }

        [HarmonyPatch(typeof(Minimap), "Start")]
        private static class StartPatch
        {
            private static void Postfix() { Apply(); }
        }

        private static void Apply()
        {
            Minimap map = Minimap.instance;
            if (map == null || map.m_mapImageLarge == null) return;
            if (edge == null)
            {
                if (!Enabled.Value) return;
                Sprite art = Picture();
                if (art == null) return;
                var go = new GameObject("TGF_MapEdge", typeof(RectTransform));
                go.layer = map.m_mapImageLarge.gameObject.layer;
                var r = (RectTransform)go.transform;
                // First child of the map's picture: drawn right after it, so before everything that lies on the map.
                r.SetParent(map.m_mapImageLarge.transform, false);
                r.SetAsFirstSibling();
                r.anchorMin = Vector2.zero;
                r.anchorMax = Vector2.one;
                r.offsetMin = r.offsetMax = Vector2.zero;
                edge = go.AddComponent<Image>();
                edge.sprite = art;
                edge.type = Image.Type.Sliced;
                edge.fillCenter = false;
                edge.raycastTarget = false;
            }
            edge.gameObject.SetActive(Enabled.Value);
            edge.pixelsPerUnitMultiplier = 1f / Size.Value;
            edge.color = new Color(1f, 1f, 1f, Opacity.Value);
        }

        private static Sprite Picture()
        {
            if (picture != null) return picture;
            Texture2D tex = Util.LoadTexture("MapEdge.png");
            if (tex == null)
            {
                Plugin.Log.LogWarning("MapEdge: the picture is missing from the DLL.");
                return null;
            }
            tex.name = "TheGodsForgotten_MapEdge";
            tex.wrapMode = TextureWrapMode.Clamp;
            picture = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f, 0,
                SpriteMeshType.FullRect, new Vector4(Border, Border, Border, Border));
            picture.name = tex.name;
            return picture;
        }
    }
}
