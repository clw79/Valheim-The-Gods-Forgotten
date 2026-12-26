using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Runic Imbuing Table, part 2: what the effects do.
    //
    // Three groups, by where in the game they hook in:
    //
    // 1. Numbers of the item itself. The game works out damage, armour and block each time it needs them, in
    //    ItemDrop.ItemData.GetDamage, GetArmor and GetBaseBlockPower. We add our part to the answer, after the quality
    //    tier has added its own (Priority.Low = run later). The tooltip asks the same functions, so it shows the result.
    //
    // 2. Hits. Attack.DoMeleeAttack, Attack.DoAreaAttack and Projectile.OnHit are where a swing or an arrow lands. While
    //    they run we remember the weapon, and Character.Damage, which they call for every creature they hit, is where we
    //    make the hit stronger or heal you. Damage runs on the computer of the player who hits, before the hit is sent
    //    to whoever controls the creature, so this works in multiplayer without the others needing to do anything.
    //
    // 3. Worn pieces (shield, helmet, chest, legs, cape). Added up at most once per frame in Worn, for your own character
    //    only: every player's own game works out that player's speed, stamina and resistances.
    internal static partial class ImbuingTable
    {
        // ---------------------------------------------------------------- 1. the item's own numbers

        [HarmonyPatch]
        private static class EffectPatches
        {
            [HarmonyPatch(typeof(ItemDrop.ItemData), nameof(ItemDrop.ItemData.GetDamage), new[] { typeof(int), typeof(float) })]
            [HarmonyPostfix]
            [HarmonyPriority(Priority.Low)]
            private static void Damage(ItemDrop.ItemData __instance, ref HitData.DamageTypes __result)
            {
                if (!Enabled.Value) return;
                Effect e = ImbueOf(__instance).Effect;
                if (e == null || !e.Weapon || !e.NeedsDamage) return;
                // Without chopping and mining, which would make axes and pickaxes far too strong.
                float add = __result.GetTotalBlockableDamage() * e.Power.Value / 100f;
                if (e == Flameforged) __result.m_fire += add;
                else if (e == Venomous) __result.m_poison += add;
                else if (e == Frostbound) __result.m_frost += add;
                else if (e == Stormbound) __result.m_lightning += add;
                else if (e == Spiritbound) __result.m_spirit += add;
            }

            [HarmonyPatch(typeof(ItemDrop.ItemData), nameof(ItemDrop.ItemData.GetArmor), new[] { typeof(int), typeof(float) })]
            [HarmonyPostfix]
            private static void Armor(ItemDrop.ItemData __instance, ref float __result)
            {
                if (Enabled.Value && ImbueOf(__instance).Effect == Guardian && KindOf(__instance) == Kind.Armour)
                    __result *= 1f + GuardianArmour.Value / 100f;
            }

            [HarmonyPatch(typeof(ItemDrop.ItemData), nameof(ItemDrop.ItemData.GetBaseBlockPower), new[] { typeof(int) })]
            [HarmonyPostfix]
            private static void Block(ItemDrop.ItemData __instance, ref float __result)
            {
                if (Enabled.Value && ImbueOf(__instance).Effect == Guardian && KindOf(__instance) == Kind.Shield)
                    __result *= 1f + Guardian.Power.Value / 100f;
            }

            // One line in the item's tooltip, under the description (and under the quality tier, which is put in after
            // ours and pushes it down).
            [HarmonyPatch(typeof(ItemDrop.ItemData), nameof(ItemDrop.ItemData.GetTooltip),
                new[] { typeof(ItemDrop.ItemData), typeof(int), typeof(bool), typeof(float), typeof(int), typeof(bool) })]
            [HarmonyPostfix]
            [HarmonyPriority(Priority.High)]
            private static void Tooltip(ItemDrop.ItemData item, bool appending, ref string __result)
            {
                if (!Enabled.Value || __result == null) return;
                Imbue imbue = ImbueOf(item);
                if (!imbue.Any) return;
                string line = ColouredName(imbue) + "\n  " + Describe(imbue.Effect, KindOf(item), imbue.Ward);
                string desc = item.m_shared.m_description ?? "";
                if (!appending && desc.Length > 0 && __result.StartsWith(desc, StringComparison.Ordinal))
                    __result = __result.Insert(desc.Length, "\n" + line);
                else
                    __result = line + "\n" + __result;
            }

            // -------------------------------------------------------- 3. worn pieces

            [HarmonyPatch(typeof(Player), nameof(Player.GetEquipmentMovementModifier))]
            [HarmonyPostfix]
            private static void Speed(Player __instance, ref float __result)
            {
                if (__instance == Player.m_localPlayer) __result += Worn.Now(__instance).Speed;
            }

            // Everything that costs stamina goes through here: attacks, running, jumping, dodging, blocking, swimming.
            [HarmonyPatch(typeof(Player), nameof(Player.UseStamina))]
            [HarmonyPrefix]
            private static void Stamina(Player __instance, ref float v)
            {
                if (v > 0f && __instance == Player.m_localPlayer) v *= Mathf.Max(0f, 1f - Worn.Now(__instance).Stamina);
            }

            // Runs last, after armour and potions have had their say, and only ever makes a resistance better.
            [HarmonyPatch(typeof(Character), nameof(Character.GetDamageModifiers))]
            [HarmonyPostfix]
            private static void Resist(Character __instance, ref HitData.DamageModifiers __result)
            {
                if (__instance != Player.m_localPlayer || Player.m_localPlayer == null) return;
                Worn worn = Worn.Now(Player.m_localPlayer);
                if (worn.Wards.Count == 0) return;
                foreach (KeyValuePair<HitData.DamageType, int> ward in worn.Wards)
                    Better(ref __result, ward.Key, WardStrength(ward.Key, ward.Value));
            }
        }

        // The strength of so many resistance steps against one damage type, up to the limit for that type.
        internal static HitData.DamageModifier WardStrength(HitData.DamageType type, int steps)
        {
            if (steps <= 0) return HitData.DamageModifier.Normal;
            HitData.DamageModifier m = steps == 1 ? HitData.DamageModifier.SlightlyResistant : steps == 2 ? HitData.DamageModifier.Resistant :
                steps == 3 ? HitData.DamageModifier.VeryResistant : HitData.DamageModifier.Immune;
            bool physical = (type & HitData.DamageType.Physical) != 0;
            HitData.DamageModifier limit = physical ? WardLimitPhysical.Value : WardLimit.Value;
            // The game's cold weather only looks for the three kinds of "resistant": someone immune to frost would freeze.
            if (type == HitData.DamageType.Frost && Taken(limit) < Taken(HitData.DamageModifier.VeryResistant))
                limit = HitData.DamageModifier.VeryResistant;
            return Taken(m) < Taken(limit) ? limit : m;
        }

        // How much of the damage gets through, as the game does it in HitData.ApplyModifier.
        private static float Taken(HitData.DamageModifier m)
        {
            switch (m)
            {
                case HitData.DamageModifier.SlightlyResistant: return 0.75f;
                case HitData.DamageModifier.Resistant: return 0.5f;
                case HitData.DamageModifier.VeryResistant: return 0.25f;
                case HitData.DamageModifier.Immune:
                case HitData.DamageModifier.Ignore: return 0f;
                case HitData.DamageModifier.SlightlyWeak: return 1.25f;
                case HitData.DamageModifier.Weak: return 1.5f;
                case HitData.DamageModifier.VeryWeak: return 2f;
                default: return 1f;
            }
        }

        private static void Better(ref HitData.DamageModifiers mods, HitData.DamageType type, HitData.DamageModifier ours)
        {
            if (Taken(ours) >= Taken(mods.GetModifier(type))) return;
            switch (type)
            {
                case HitData.DamageType.Blunt: mods.m_blunt = ours; break;
                case HitData.DamageType.Slash: mods.m_slash = ours; break;
                case HitData.DamageType.Pierce: mods.m_pierce = ours; break;
                case HitData.DamageType.Fire: mods.m_fire = ours; break;
                case HitData.DamageType.Frost: mods.m_frost = ours; break;
                case HitData.DamageType.Lightning: mods.m_lightning = ours; break;
                case HitData.DamageType.Poison: mods.m_poison = ours; break;
                case HitData.DamageType.Spirit: mods.m_spirit = ours; break;
            }
        }

        // What your own character's gear adds up to right now.
        internal class Worn
        {
            private static readonly AccessTools.FieldRef<Humanoid, ItemDrop.ItemData>[] Slots =
            {
                AccessTools.FieldRefAccess<Humanoid, ItemDrop.ItemData>("m_leftItem"),
                AccessTools.FieldRefAccess<Humanoid, ItemDrop.ItemData>("m_rightItem"),
                AccessTools.FieldRefAccess<Humanoid, ItemDrop.ItemData>("m_helmetItem"),
                AccessTools.FieldRefAccess<Humanoid, ItemDrop.ItemData>("m_chestItem"),
                AccessTools.FieldRefAccess<Humanoid, ItemDrop.ItemData>("m_legItem"),
                AccessTools.FieldRefAccess<Humanoid, ItemDrop.ItemData>("m_shoulderItem"),
            };
            private static readonly Worn Mine = new Worn();
            private static Player _of;
            private static int _frame = -1;

            public float Speed, Stamina;
            public bool Glow;
            public readonly Dictionary<HitData.DamageType, int> Wards = new Dictionary<HitData.DamageType, int>();

            internal static Worn Now(Player player)
            {
                if (_frame == Time.frameCount && ReferenceEquals(_of, player)) return Mine;
                _frame = Time.frameCount;
                _of = player;
                Mine.Count(player);
                return Mine;
            }

            internal void Count(Player player)
            {
                Speed = Stamina = 0f;
                Glow = false;
                Wards.Clear();
                if (!Enabled.Value) return;
                foreach (AccessTools.FieldRef<Humanoid, ItemDrop.ItemData> slot in Slots)
                {
                    ItemDrop.ItemData item = slot(player);
                    Imbue imbue = ImbueOf(item);
                    if (!imbue.Any) continue;
                    if (imbue.Effect == Torchlit) Glow = true;
                    if (KindOf(item) == Kind.Weapon) continue;
                    if (imbue.Effect == Windwalker) Speed += Windwalker.Power.Value / 100f;
                    else if (imbue.Effect == Enduring) Stamina += Enduring.Power.Value / 100f;
                    else if (imbue.Effect == Warded)
                    {
                        int steps;
                        Wards.TryGetValue(imbue.Ward, out steps);
                        Wards[imbue.Ward] = steps + Mathf.RoundToInt(Warded.Power.Value);
                    }
                }
            }
        }

        // ---------------------------------------------------------------- 2. hits

        // The weapon that is landing a hit at this moment, or null.
        private static ItemDrop.ItemData _weapon;

        // One patch for the three functions where hits land.
        [HarmonyPatch]
        private static class LandingPatches
        {
            private static IEnumerable<System.Reflection.MethodBase> TargetMethods()
            {
                yield return AccessTools.Method(typeof(Attack), "DoMeleeAttack");
                yield return AccessTools.Method(typeof(Attack), "DoAreaAttack");
                yield return AccessTools.Method(typeof(Projectile), nameof(Projectile.OnHit));
            }

            [HarmonyPrefix]
            private static void Start(ItemDrop.ItemData ___m_weapon, out ItemDrop.ItemData __state)
            {
                __state = _weapon;
                _weapon = ___m_weapon;
            }

            [HarmonyFinalizer]
            private static void End(ItemDrop.ItemData __state) { _weapon = __state; }
        }

        [HarmonyPatch]
        private static class HitPatches
        {
            private static readonly AccessTools.FieldRef<Character, CapsuleCollider> Body =
                AccessTools.FieldRefAccess<Character, CapsuleCollider>("m_collider");

            [HarmonyPatch(typeof(Character), nameof(Character.Damage))]
            [HarmonyPrefix]
            private static void Hit(Character __instance, HitData hit)
            {
                if (_weapon == null || !Enabled.Value || hit == null) return;
                Effect e = ImbueOf(_weapon).Effect;
                if (e == null || (e != Vampiric && e != Berserker && e != Necromancer && e != Goliath)) return;
                Player me = Player.m_localPlayer;
                if (me == null || hit.GetAttacker() != me || __instance.IsPlayer() || __instance.IsDead()) return;

                if (e == Vampiric)
                {
                    if (__instance.IsTamed() || __instance.m_faction == Character.Faction.TrainingDummy) return;
                    me.Heal(Drained(__instance, hit) * Vampiric.Power.Value / 100f);
                    return;
                }
                bool counts = e == Berserker ? me.GetHealth() < me.GetMaxHealth() * BerserkerHealth.Value / 100f
                    : e == Necromancer ? IsDeadKind(Utils.GetPrefabName(__instance.gameObject))
                    : Size(__instance) > Size(me) * GiantSize.Value;
                if (counts) hit.ApplyModifier(1f + e.Power.Value / 100f);
            }

            // About how much health this hit takes: after the creature's resistances, and never more than it has left.
            private static float Drained(Character victim, HitData hit)
            {
                HitData copy = hit.Clone();
                HitData.DamageModifier most;
                copy.ApplyResistance(victim.GetDamageModifiers(), out most);
                return Mathf.Clamp(copy.m_damage.GetTotalBlockableDamage(), 0f, Mathf.Max(0f, victim.GetHealth()));
            }

            // The volume of the invisible capsule the game uses as a creature's body.
            private static float Size(Character c)
            {
                CapsuleCollider body = Body(c);
                if (body == null) return 0f;
                Vector3 s = c.transform.lossyScale;
                float r = body.radius;
                return Volume(r, Mathf.Max(body.height, r * 2f)) * Mathf.Abs(s.x * s.y * s.z);
            }
        }

        internal static float Volume(float radius, float height)
        {
            return Mathf.PI * radius * radius * (height - radius * 2f / 3f);
        }

        // Is this creature on the list of the dead?
        internal static bool IsDeadKind(string prefab)
        {
            foreach (string part in (TheDead.Value ?? "").Split(','))
            {
                string name = part.Trim();
                if (name.Length == 0) continue;
                if (name.EndsWith("*")
                    ? prefab.StartsWith(name.Substring(0, name.Length - 1), StringComparison.OrdinalIgnoreCase)
                    : string.Equals(prefab, name, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        // ---------------------------------------------------------------- upgrading keeps the effect

        // Adding a star makes a brand new item in the game (InventoryGui.DoCrafting calls Inventory.AddItem), so we copy the
        // old item's effect onto it, the same way the quality tier is kept.
        [HarmonyPatch]
        private static class CarryPatches
        {
            private static readonly AccessTools.FieldRef<InventoryGui, ItemDrop.ItemData> UpgradeItem =
                AccessTools.FieldRefAccess<InventoryGui, ItemDrop.ItemData>("m_craftUpgradeItem");
            private static ItemDrop.ItemData _old;

            [HarmonyPatch(typeof(InventoryGui), "DoCrafting")]
            [HarmonyPrefix]
            private static void Start(InventoryGui __instance) { _old = UpgradeItem(__instance); }

            [HarmonyPatch(typeof(InventoryGui), "DoCrafting")]
            [HarmonyFinalizer]
            private static void End() { _old = null; }

            [HarmonyPatch(typeof(Inventory), nameof(Inventory.AddItem),
                new[] { typeof(string), typeof(int), typeof(int), typeof(int), typeof(long), typeof(string),
                        typeof(Vector2i), typeof(bool), typeof(bool), typeof(bool) })]
            [HarmonyPostfix]
            private static void Keep(ItemDrop.ItemData __result)
            {
                // Same kind of item only: a broken upgrade hands back materials through the same function.
                if (_old == null || __result == null || __result.m_shared.m_name != _old.m_shared.m_name) return;
                SetImbue(__result, ImbueOf(_old));
            }
        }
    }
}
