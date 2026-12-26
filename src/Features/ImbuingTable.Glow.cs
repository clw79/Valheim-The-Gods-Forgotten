using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Runic Imbuing Table, part 3: Torchlit, the effect that glows like a torch.
    //
    // Every player character gets a small helper. On your own character it looks twice a second whether you hold or wear
    // something Torchlit, and writes yes or no into the character's network data (its ZDO), which the game sends to
    // everyone. On every character, your own included, it reads that and switches a light on or off, so others see your
    // glow too if they have the mod. Putting a weapon away puts its light out; armour glows as long as you wear it.
    internal static partial class ImbuingTable
    {
        private static readonly int GlowKey = "TGF_Torchlit".GetStableHashCode();

        [HarmonyPatch]
        private static class GlowPatches
        {
            [HarmonyPatch(typeof(Player), "Awake")]
            [HarmonyPostfix]
            private static void AddGlow(Player __instance)
            {
                if (__instance.GetComponent<Glow>() == null) __instance.gameObject.AddComponent<Glow>();
            }
        }

        private class Glow : MonoBehaviour
        {
            private Player _player;
            private ZNetView _view;
            private Light _light;
            private float _next, _seed;

            private void Awake()
            {
                _player = GetComponent<Player>();
                _view = GetComponent<ZNetView>();
                _seed = Random.value * 100f;
            }

            private void Update()
            {
                if (_light != null && _light.enabled)   // a flame is never quite still
                    _light.intensity = GlowBrightness.Value * (0.88f + 0.24f * Mathf.PerlinNoise(_seed, Time.time * 3f));
                if (Time.time < _next) return;
                _next = Time.time + 0.5f;

                // The character on the main menu has no network data, so it doesn't glow.
                ZDO zdo = _view != null && _view.IsValid() ? _view.GetZDO() : null;
                if (zdo == null) return;
                if (_view.IsOwner() && _player == Player.m_localPlayer)
                {
                    bool mine = !_player.IsDead() && Worn.Now(_player).Glow;
                    if (zdo.GetBool(GlowKey) != mine) zdo.Set(GlowKey, mine);
                }
                Show(Enabled.Value && zdo.GetBool(GlowKey));
            }

            private void Show(bool on)
            {
                if (on && _light == null)
                {
                    var go = new GameObject("TGF_Torchlit");
                    go.transform.SetParent(transform, false);
                    go.transform.localPosition = new Vector3(0f, 1.5f, 0.35f);   // in front of the chest
                    _light = go.AddComponent<Light>();
                    _light.type = LightType.Point;
                    _light.shadows = LightShadows.None;
                    _light.intensity = GlowBrightness.Value;
                }
                if (_light == null) return;
                _light.enabled = on;
                if (!on) return;
                _light.range = Torchlit.Power.Value;
                Color c;
                if (ColorUtility.TryParseHtmlString("#" + (GlowColour.Value ?? "").Trim().TrimStart('#'), out c)) _light.color = c;
            }
        }
    }
}
