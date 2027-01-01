using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // One power for each creature with PowerStars or more stars.
    //
    // The power is picked once, when the creature spawns, and saved on the creature (its ZDO, the little record the game
    // saves and sends to every player), so everyone sees the same "Frost Troll", also after loading the world.
    //
    // Where each power works:
    //  - Frost, Fiery, Venom, Storm   Character.RPC_Damage: the hit arrives, and part of it is added as that element
    //  - Armoured                     the same function, when the creature is the one being hit
    //  - Vampiric, Thorned            Character.ApplyDamage: after blocking and armour, when health is really lost
    //  - Swift                        its speeds go up when it loads
    //  - Regenerating                 a small timer on the creature (CreaturePower below)
    //  - Splitting                    Character.OnDeath
    // Both damage functions do their work only in the game that runs the creature or player that was hit, so nothing
    // counts twice in multiplayer.
    internal static partial class CreatureStars
    {
        // Saved in worlds as a number: never change the order, only add at the end.
        internal enum Power { None, Frost, Fiery, Venom, Storm, Swift, Armoured, Regenerating, Vampiric, Splitting, Thorned }

        private const string PowerSection = Section + ".Powers";
        private const string PowerKey = "TGF_StarPower";
        private static readonly int PowerHash = PowerKey.GetStableHashCode();

        internal static ConfigEntry<int> PowerStars;
        internal static ConfigEntry<float> PowerChance;
        internal static ConfigEntry<float> ElementShare;
        internal static ConfigEntry<float> SwiftSpeed;
        internal static ConfigEntry<float> ArmouredCut;
        internal static ConfigEntry<float> RegenPercent;
        internal static ConfigEntry<float> RegenDelay;
        internal static ConfigEntry<float> VampiricShare;
        internal static ConfigEntry<float> ThornedShare;
        internal static ConfigEntry<float> ThornedMax;
        private static readonly Dictionary<Power, ConfigEntry<bool>> PowerOn = new Dictionary<Power, ConfigEntry<bool>>();

        private static void BindPowers(ConfigFile config)
        {
            PowerStars = config.Bind(PowerSection, "PowerStars", 3, new ConfigDescription(
                "How many stars a creature needs to have a power. A creature never has more than one.",
                new AcceptableValueRange<int>(1, 10)));
            PowerChance = config.Bind(PowerSection, "PowerChance", 100f, new ConfigDescription(
                "% chance that a creature with that many stars has a power.", new AcceptableValueRange<float>(0f, 100f)));

            string[] about =
            {
                null,
                "hits add frost damage", "hits add fire damage", "hits add poison damage", "hits add lightning damage",
                "moves faster", "takes less damage from weapons", "heals when it hasn't been hurt for a while",
                "heals when it hurts someone", "breaks into two weaker ones when it dies",
                "hurts you a little when you hit it up close"
            };
            for (int i = 1; i < about.Length; i++)
                PowerOn[(Power)i] = config.Bind(PowerSection, ((Power)i).ToString(), true,
                    "Creatures can have this power: " + about[i] + ".");

            ElementShare = config.Bind(PowerSection, "ElementShare", 25f, new ConfigDescription(
                "Frost, Fiery, Venom and Storm: this % of each hit is added as that kind of damage.",
                new AcceptableValueRange<float>(0f, 200f)));
            SwiftSpeed = config.Bind(PowerSection, "SwiftSpeed", 25f, new ConfigDescription(
                "Swift: % faster.", new AcceptableValueRange<float>(0f, 200f)));
            ArmouredCut = config.Bind(PowerSection, "ArmouredCut", 25f, new ConfigDescription(
                "Armoured: % less blunt, slash and pierce damage taken.", new AcceptableValueRange<float>(0f, 90f)));
            RegenPercent = config.Bind(PowerSection, "RegenPercent", 1f, new ConfigDescription(
                "Regenerating: % of its full health healed every second.", new AcceptableValueRange<float>(0f, 20f)));
            RegenDelay = config.Bind(PowerSection, "RegenDelay", 5f, new ConfigDescription(
                "Regenerating: seconds without being hurt before it starts to heal.", new AcceptableValueRange<float>(0f, 60f)));
            VampiricShare = config.Bind(PowerSection, "VampiricShare", 50f, new ConfigDescription(
                "Vampiric: it heals this % of the health its hits take from you.", new AcceptableValueRange<float>(0f, 500f)));
            ThornedShare = config.Bind(PowerSection, "ThornedShare", 10f, new ConfigDescription(
                "Thorned: this % of the damage you do up close comes back at you. Arrows and other shots are safe.",
                new AcceptableValueRange<float>(0f, 100f)));
            ThornedMax = config.Bind(PowerSection, "ThornedMax", 10f, new ConfigDescription(
                "Thorned: the most damage that can come back from one hit.", new AcceptableValueRange<float>(0f, 200f)));
        }

        private static void PatchPowers()
        {
            Plugin.Harmony.PatchAll(typeof(HitPatch));
            Plugin.Harmony.PatchAll(typeof(HurtPatch));
            Plugin.Harmony.PatchAll(typeof(NamePatch));
        }

        // ---------------------------------------------------------------- reading and picking

        // The creature's power right now. Tamed creatures and bosses have none.
        internal static Power PowerOf(Character c)
        {
            if (!Enabled.Value || c == null || c.GetLevel() <= 1 || !Wild(c)) return Power.None;
            ZNetView view = View(c);
            if (view == null || !view.IsValid()) return Power.None;
            var p = (Power)view.GetZDO().GetInt(PowerHash);
            ConfigEntry<bool> on;
            return PowerOn.TryGetValue(p, out on) && on.Value ? p : Power.None;
        }

        internal static void SetPower(Character c, Power p) { View(c).GetZDO().Set(PowerHash, (int)p); }

        private static void RollPower(Character c)
        {
            if (Stars(c) < PowerStars.Value || UnityEngine.Random.Range(0f, 100f) >= PowerChance.Value) return;
            var choices = new List<Power>();
            foreach (KeyValuePair<Power, ConfigEntry<bool>> p in PowerOn) if (p.Value.Value) choices.Add(p.Key);
            if (choices.Count > 0) SetPower(c, choices[UnityEngine.Random.Range(0, choices.Count)]);
        }

        // For every creature that loads, and again right after the roll.
        private static void SetUp(Character c)
        {
            if (c == null || c.GetLevel() <= 1 || c.IsPlayer() || c.IsBoss()) return;
            SetUpSize(c);
            Power p = PowerOf(c);
            if ((p == Power.Swift || p == Power.Regenerating) && c.GetComponent<CreaturePower>() == null)
                c.gameObject.AddComponent<CreaturePower>().Begin(c, p);
        }

        // ---------------------------------------------------------------- hits

        [HarmonyPatch(typeof(Character), "RPC_Damage")]
        private static class HitPatch
        {
            private static void Prefix(Character __instance, HitData hit)
            {
                if (!Enabled.Value || hit == null) return;
                ZNetView view = View(__instance);
                if (view == null || !view.IsValid() || !view.IsOwner()) return;

                Character attacker = hit.GetAttacker();
                if (attacker != null && attacker != __instance) AddElement(PowerOf(attacker), ref hit.m_damage);

                if (PowerOf(__instance) == Power.Armoured)
                {
                    float keep = 1f - ArmouredCut.Value / 100f;
                    hit.m_damage.m_blunt *= keep;
                    hit.m_damage.m_slash *= keep;
                    hit.m_damage.m_pierce *= keep;
                }
            }
        }

        private static void AddElement(Power p, ref HitData.DamageTypes d)
        {
            if (p < Power.Frost || p > Power.Storm) return;
            // Everything that hurts creatures and players; chopping and mining damage don't.
            float extra = (d.m_damage + d.m_blunt + d.m_slash + d.m_pierce + d.m_fire + d.m_frost + d.m_lightning +
                d.m_poison + d.m_spirit) * ElementShare.Value / 100f;
            if (p == Power.Frost) d.m_frost += extra;
            else if (p == Power.Fiery) d.m_fire += extra;
            else if (p == Power.Venom) d.m_poison += extra;
            else d.m_lightning += extra;
        }

        [HarmonyPatch(typeof(Character), nameof(Character.ApplyDamage))]
        private static class HurtPatch
        {
            private static void Prefix(Character __instance, out float __state) { __state = __instance.GetHealth(); }

            private static void Postfix(Character __instance, HitData hit, float __state)
            {
                if (!Enabled.Value || hit == null) return;
                float lost = __state - Mathf.Max(0f, __instance.GetHealth());
                // Only real hits. Burning and poison come through here too, as pure fire, spirit or poison damage.
                if (lost <= 0f || hit.GetTotalPhysicalDamage() + hit.m_damage.m_frost + hit.m_damage.m_lightning <= 0f) return;
                ZNetView view = View(__instance);
                if (view == null || !view.IsValid() || !view.IsOwner()) return;
                Character attacker = hit.GetAttacker();
                if (attacker == null || attacker == __instance) return;

                if (PowerOf(attacker) == Power.Vampiric && !attacker.IsDead())
                    attacker.Heal(lost * VampiricShare.Value / 100f);

                if (!hit.m_ranged && attacker.IsPlayer() && PowerOf(__instance) == Power.Thorned && UpClose(attacker, __instance))
                {
                    float back = Mathf.Min(lost * ThornedShare.Value / 100f, ThornedMax.Value);
                    if (back <= 0f) return;
                    // No attacker on this one, so it can never bounce back and forth.
                    var thorn = new HitData();
                    thorn.m_damage.m_damage = back;
                    thorn.m_point = attacker.GetCenterPoint();
                    thorn.m_blockable = false;
                    thorn.m_dodgeable = false;
                    attacker.Damage(thorn);
                }
            }
        }

        // Some magic hits aren't marked as shots, so the distance counts too.
        private static bool UpClose(Character a, Character b)
        {
            float reach = 5f + b.GetRadius();
            return (a.transform.position - b.transform.position).sqrMagnitude <= reach * reach;
        }

        // ---------------------------------------------------------------- splitting

        // Called when a creature dies, in the game that runs it. The two new ones have half its stars and no power.
        private static void Split(Character c)
        {
            ZNetView view = View(c);
            GameObject prefab = ZNetScene.instance == null ? null : ZNetScene.instance.GetPrefab(view.GetZDO().GetPrefab());
            if (prefab == null) return;
            int stars = Stars(c) / 2;
            for (int i = 0; i < 2; i++)
            {
                Vector3 side = c.transform.right * (i == 0 ? 1f : -1f);
                GameObject made = Object.Instantiate(prefab, c.transform.position + side + Vector3.up * 0.3f, c.transform.rotation);
                Character small = made.GetComponent<Character>();
                if (small == null) continue;
                if (stars > 0) small.SetLevel(stars + 1);
                SetUp(small);
            }
        }

        // ---------------------------------------------------------------- name

        // "Troll" becomes "Frost Troll".
        [HarmonyPatch(typeof(Character), nameof(Character.GetHoverName))]
        private static class NamePatch
        {
            private static void Postfix(Character __instance, ref string __result)
            {
                Power p = PowerOf(__instance);
                if (p != Power.None) __result = p + " " + __result;
            }
        }

        internal static Color PowerColour(Power p)
        {
            switch (p)
            {
                case Power.Frost: return new Color(0.55f, 0.85f, 1f);
                case Power.Fiery: return new Color(1f, 0.5f, 0.2f);
                case Power.Venom: return new Color(0.5f, 0.9f, 0.3f);
                case Power.Storm: return new Color(0.75f, 0.65f, 1f);
                case Power.Swift: return new Color(1f, 0.95f, 0.55f);
                case Power.Armoured: return new Color(0.75f, 0.78f, 0.85f);
                case Power.Regenerating: return new Color(0.4f, 0.95f, 0.7f);
                case Power.Vampiric: return new Color(1f, 0.3f, 0.35f);
                case Power.Splitting: return new Color(1f, 0.6f, 0.9f);
                case Power.Thorned: return new Color(0.8f, 0.65f, 0.45f);
                default: return Color.white;
            }
        }
    }

    // On creatures that are Swift or Regenerating.
    internal class CreaturePower : MonoBehaviour
    {
        private Character _creature;
        private CreatureStars.Power _power;
        private float _lastHealth = -1f;
        private float _lastHurt;
        private float _faster = 1f;  // what its speeds are multiplied by now

        internal void Begin(Character c, CreatureStars.Power power)
        {
            _creature = c;
            _power = power;
            if (power == CreatureStars.Power.Swift) CheckSpeed();
            InvokeRepeating(power == CreatureStars.Power.Swift ? "CheckSpeed" : "Heal", 1f, 1f);
        }

        // Once a second: back to normal speed when it is tamed or the power is switched off, and faster again after.
        private void CheckSpeed()
        {
            if (_creature == null) return;
            float faster = CreatureStars.PowerOf(_creature) == _power ? 1f + CreatureStars.SwiftSpeed.Value / 100f : 1f;
            if (faster == _faster) return;
            float change = faster / _faster;
            _faster = faster;
            _creature.m_walkSpeed *= change;
            _creature.m_speed *= change;
            _creature.m_runSpeed *= change;
            _creature.m_swimSpeed *= change;
            _creature.m_flySlowSpeed *= change;
            _creature.m_flyFastSpeed *= change;
        }

        // Once a second, only in the game that runs the creature.
        private void Heal()
        {
            if (_creature == null || !_creature.IsOwner() || _creature.IsDead()) { _lastHealth = -1f; return; }
            if (CreatureStars.PowerOf(_creature) != _power) return;  // tamed, or switched off
            float health = _creature.GetHealth();
            if (_lastHealth >= 0f && health < _lastHealth - 0.01f) _lastHurt = Time.time;
            _lastHealth = health;
            float full = _creature.GetMaxHealth();
            if (health >= full || Time.time - _lastHurt < CreatureStars.RegenDelay.Value) return;
            _creature.Heal(full * CreatureStars.RegenPercent.Value / 100f, false);
            _lastHealth = _creature.GetHealth();
        }
    }
}
