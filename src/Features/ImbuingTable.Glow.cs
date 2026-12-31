using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Runic Imbuing Table, part 3: Torchlight, and what your game tells the other players.
    //
    // Every player character gets a small helper. On your own character it looks twice a second whether you hold or wear
    // something with Torchlight, and writes yes or no into the character's network data (its ZDO), which the game sends to
    // everyone. On every character, your own included, it reads that and switches a light on or off, so others see your
    // glow too if they have the mod. Putting a weapon away puts its light out; armour glows as long as you wear it.
    //
    // The same helper shares three numbers other games need: Looting and Fortune of the weapon in your hands, for the drops of
    // a creature, tree or rock their game controls, and your Projectile Protection, for arrows their game shoots.
    internal static partial class ImbuingTable
    {
        private static readonly int GlowKey = "TGF_Torchlit".GetStableHashCode();
        private static readonly int LootKey = "TGF_Looting".GetStableHashCode();
        private static readonly int FortuneKey = "TGF_Fortune".GetStableHashCode();
        private static readonly int ShotKey = "TGF_ShotProtection".GetStableHashCode();

        // One of the numbers another player's game shares, 0 when they don't have the mod.
        private static int Shared(Player player, int key)
        {
            ZNetView view = player.GetComponent<ZNetView>();
            return view != null && view.IsValid() ? view.GetZDO().GetInt(key) : 0;
        }

        private static int InHands(Player player, Effect effect)
        {
            return Mathf.Max(PowerOf(RightHand(player), effect), PowerOf(LeftHand(player), effect));
        }

        private static readonly AccessTools.FieldRef<Humanoid, ItemDrop.ItemData> RightHand =
            AccessTools.FieldRefAccess<Humanoid, ItemDrop.ItemData>("m_rightItem");
        private static readonly AccessTools.FieldRef<Humanoid, ItemDrop.ItemData> LeftHand =
            AccessTools.FieldRefAccess<Humanoid, ItemDrop.ItemData>("m_leftItem");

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
                    Share(zdo, LootKey, InHands(_player, Looting));
                    Share(zdo, FortuneKey, InHands(_player, Fortune));
                    Share(zdo, ShotKey, Worn.Now(_player).Steps(ProjectileProtection));
                }
                Show(Enabled.Value && zdo.GetBool(GlowKey));
            }

            private static void Share(ZDO zdo, int key, int value)
            {
                if (zdo.GetInt(key) != value) zdo.Set(key, value);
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
                _light.range = Torchlight.Power.Value;
                Color c;
                if (ColorUtility.TryParseHtmlString("#" + (GlowColour.Value ?? "").Trim().TrimStart('#'), out c)) _light.color = c;
            }
        }
    }
}
