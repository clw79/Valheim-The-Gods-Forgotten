using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Runic Imbuing Table, part 2: what the enchantments do.
    //
    // Four groups, by where in the game they hook in:
    //
    // 1. Numbers of the item itself. The game works out damage, block, durability and reload time each time it needs
    //    them, in functions of ItemDrop.ItemData such as GetDamage. We add our part to the answer, after the quality tier
    //    has added its own (Priority.Low = run later). The tooltip asks the same functions, so it shows the result.
    //
    // 2. Hits. Attack.DoMeleeAttack, Attack.DoAreaAttack and Projectile.OnHit are where a swing or an arrow lands. While
    //    they run we remember the weapon, and Character.Damage, which they call for every creature they hit, is where we
    //    make the hit stronger or weaker. Damage runs on the computer of the one who hits, before the hit is sent to
    //    whoever controls the creature.
    //
    // 3. Loot. Creatures, trees and rocks drop their things on the computer that controls them, which can be another
    //    player's. That one asks for the enchantment of the player who made the hit (see HeldPower).
    //
    // 4. Worn pieces (shield, helmet, chest, legs, cape). Added up at most once per frame in Worn, for your own character
    //    only: every player's own game works out that player's health, stamina and resistances.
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
                Imbue[] on = ImbuesOf(__instance);
                if (on.Length == 0) return;
                // Every enchantment counts from the weapon's plain damage, so their order doesn't matter. Chopping and mining
                // are left out of it: with them, axes and pickaxes would hit creatures far too hard.
                float plain = __result.GetTotalBlockableDamage();
                foreach (Imbue i in on)
                {
                    Effect e = i.Effect;
                    float part = e.Power.Value / 100f;
                    if (e == Sharpness)
                    {
                        __result.m_blunt *= 1f + part;
                        __result.m_slash *= 1f + part;
                        __result.m_pierce *= 1f + part;
                    }
                    else if (e == FireAspect || e == Flame) __result.m_fire += plain * part;
                    else if (e == Poison) __result.m_poison += plain * part;
                    else if (e == Frost) __result.m_frost += plain * part;
                    else if (e == Lightning) __result.m_lightning += plain * part;
                    else if (e == Efficiency)
                    {
                        // On an axe only the chopping, on a pickaxe only the mining: some weapons can do a little of both.
                        if (KindOf(__instance) == Kind.Pick) __result.m_pickaxe *= 1f + part;
                        else __result.m_chop *= 1f + part;
                    }
                }
            }

            [HarmonyPatch(typeof(ItemDrop.ItemData), nameof(ItemDrop.ItemData.GetBaseBlockPower), new[] { typeof(int) })]
            [HarmonyPostfix]
            private static void Block(ItemDrop.ItemData __instance, ref float __result)
            {
                if (Enabled.Value && Has(__instance, Blocking)) __result *= 1f + Blocking.Power.Value / 100f;
            }

            [HarmonyPatch(typeof(ItemDrop.ItemData), nameof(ItemDrop.ItemData.GetMaxDurability), new[] { typeof(int) })]
            [HarmonyPostfix]
            private static void Durability(ItemDrop.ItemData __instance, ref float __result)
            {
                if (Enabled.Value && Has(__instance, Unbreaking)) __result *= 1f + Unbreaking.Power.Value / 100f;
            }

            [HarmonyPatch(typeof(ItemDrop.ItemData), nameof(ItemDrop.ItemData.GetWeaponLoadingTime))]
            [HarmonyPostfix]
            private static void Reload(ItemDrop.ItemData __instance, ref float __result)
            {
                if (Enabled.Value && Has(__instance, FasterReload)) __result *= Mathf.Max(0.05f, 1f - FasterReload.Power.Value / 100f);
            }

            // Less stamina on a pickaxe counts for its own swings.
            [HarmonyPatch(typeof(Attack), "GetAttackStamina")]
            [HarmonyPostfix]
            private static void Swing(ItemDrop.ItemData ___m_weapon, ref float __result)
            {
                if (Enabled.Value && KindOf(___m_weapon) == Kind.Pick && Has(___m_weapon, LessStamina))
                    __result *= 1f - PickStamina.Value / 100f;
            }

            // One line per enchantment in the item's tooltip, under the description (and under the quality tier, which is put
            // in after ours and pushes it down).
            [HarmonyPatch(typeof(ItemDrop.ItemData), nameof(ItemDrop.ItemData.GetTooltip),
                new[] { typeof(ItemDrop.ItemData), typeof(int), typeof(bool), typeof(float), typeof(int), typeof(bool) })]
            [HarmonyPostfix]
            [HarmonyPriority(Priority.High)]
            private static void Tooltip(ItemDrop.ItemData item, bool appending, ref string __result)
            {
                if (!Enabled.Value || __result == null) return;
                Imbue[] on = ImbuesOf(item);
                if (on.Length == 0) return;
                var lines = new List<string>();
                foreach (Imbue i in on)
                    lines.Add(ColouredName(i) + (i.Locked ? "" : " (not locked in)") + "\n  " + Describe(i.Effect, KindOf(item)));
                string text = string.Join("\n", lines.ToArray());
                string desc = item.m_shared.m_description ?? "";
                if (!appending && desc.Length > 0 && __result.StartsWith(desc, StringComparison.Ordinal))
                    __result = __result.Insert(desc.Length, "\n" + text);
                else
                    __result = text + "\n" + __result;
            }

            // -------------------------------------------------------- 4. worn pieces

            // Everything that costs stamina goes through here: attacks, running, jumping, dodging, blocking, swimming.
            [HarmonyPatch(typeof(Player), nameof(Player.UseStamina))]
            [HarmonyPrefix]
            private static void Stamina(Player __instance, ref float v)
            {
                if (v > 0f && __instance == Player.m_localPlayer) v *= Mathf.Max(0f, 1f - Worn.Now(__instance).Stamina);
            }

            // Your maximum health: the game adds up its base and your food here, once a second.
            [HarmonyPatch(typeof(Player), "GetTotalFoodValue")]
            [HarmonyPostfix]
            private static void Health(Player __instance, ref float hp)
            {
                if (__instance == Player.m_localPlayer) hp += Worn.Now(__instance).Health;
            }

            // Protection: a bit less of every hit you take, whatever it is. RPC_Damage is where a hit arrives.
            [HarmonyPatch(typeof(Character), "RPC_Damage")]
            [HarmonyPrefix]
            private static void Taken(Character __instance, HitData hit)
            {
                if (hit == null || __instance != Player.m_localPlayer) return;
                float less = Worn.Now(Player.m_localPlayer).Protection;
                if (less > 0f) hit.ApplyModifier(Mathf.Max(0f, 1f - less));
            }

            // The game asks this for every hit you take, to see what you resist.
            [HarmonyPatch(typeof(Character), nameof(Character.GetDamageModifiers))]
            [HarmonyPostfix]
            private static void Resist(Character __instance, ref HitData.DamageModifiers __result)
            {
                if (__instance != Player.m_localPlayer) return;
                foreach (KeyValuePair<Effect, int> ward in Worn.Now(Player.m_localPlayer).Wards)
                {
                    if (ward.Key.Against == 0) continue;   // projectiles are not a damage type, see HitPatches
                    HitData.DamageModifier m = WardStrength(ward.Value);
                    // The game's cold weather only looks for the three kinds of "resistant": someone immune to frost would freeze.
                    if (_weather && m == HitData.DamageModifier.Immune) m = HitData.DamageModifier.VeryResistant;
                    Better(ref __result, ward.Key.Against, m);
                }
            }

            private static bool _weather;   // the game is asking what the weather does to you

            [HarmonyPatch(typeof(Player), "UpdateEnvStatusEffects")]
            [HarmonyPrefix]
            private static void WeatherStart() { _weather = true; }

            [HarmonyPatch(typeof(Player), "UpdateEnvStatusEffects")]
            [HarmonyFinalizer]
            private static void WeatherEnd() { _weather = false; }
        }

        private const int FullSet = 100;   // stands for immune

        internal static HitData.DamageModifier WardStrength(int steps)
        {
            return steps <= 0 ? HitData.DamageModifier.Normal : steps == 1 ? HitData.DamageModifier.SlightlyResistant :
                steps == 2 ? HitData.DamageModifier.Resistant : steps < FullSet ? HitData.DamageModifier.VeryResistant : HitData.DamageModifier.Immune;
        }

        // How much of the damage gets through, as the game does it in HitData.ApplyModifier.
        private static float Through(HitData.DamageModifier m)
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
            if (Through(ours) >= Through(mods.GetModifier(type))) return;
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

            public float Stamina, Health, Protection;
            public bool Glow;
            public readonly Dictionary<Effect, int> Wards = new Dictionary<Effect, int>();   // resistance steps, or FullSet
            private readonly Dictionary<Effect, int> _pieces = new Dictionary<Effect, int>();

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
                Stamina = Health = Protection = 0f;
                Glow = false;
                Wards.Clear();
                _pieces.Clear();
                if (!Enabled.Value) return;
                foreach (AccessTools.FieldRef<Humanoid, ItemDrop.ItemData> slot in Slots)
                {
                    ItemDrop.ItemData item = slot(player);
                    Imbue[] on = ImbuesOf(item);
                    if (on.Length == 0) continue;
                    Kind kind = KindOf(item);
                    foreach (Imbue i in on)
                    {
                        Effect e = i.Effect;
                        if (e == Torchlight) Glow = true;
                        if ((kind & Wearable) == 0) continue;
                        if (e == LessStamina) Stamina += e.Power.Value / 100f;
                        else if (e == MoreHealth) Health += e.Power.Value;
                        else if (e == ImbuingTable.Protection) Protection += e.Power.Value / 100f;
                        else if (e.IsWard)
                        {
                            Raise(Wards, e, Mathf.RoundToInt(e.Power.Value));
                            if (kind == Kind.Armour) Raise(_pieces, e, 1);
                        }
                    }
                }
                // Helmet, cape, chest and legs with the same protection. A shield helps on the way there, but it isn't part
                // of the set.
                if (!SetMakesImmune.Value) return;
                foreach (KeyValuePair<Effect, int> p in _pieces)
                    if (p.Value >= 4) Wards[p.Key] = FullSet;
            }

            private static void Raise(Dictionary<Effect, int> count, Effect e, int by)
            {
                int old;
                count.TryGetValue(e, out old);
                count[e] = old + by;
            }

            internal int Steps(Effect ward)
            {
                int n;
                return Wards.TryGetValue(ward, out n) ? n : 0;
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
            private static void Start(System.Reflection.MethodBase __originalMethod, ItemDrop.ItemData ___m_weapon, out Landing __state)
            {
                __state = new Landing { Weapon = _weapon, Shot = _shot };
                _weapon = ___m_weapon;
                _shot = __originalMethod.DeclaringType == typeof(Projectile);
            }

            [HarmonyFinalizer]
            private static void End(Landing __state)
            {
                _weapon = __state.Weapon;
                _shot = __state.Shot;
            }
        }

        private struct Landing { public ItemDrop.ItemData Weapon; public bool Shot; }

        private static bool _shot;   // the hit that is landing comes from a projectile

        [HarmonyPatch]
        private static class HitPatches
        {
            private static readonly AccessTools.FieldRef<Character, CapsuleCollider> Body =
                AccessTools.FieldRefAccess<Character, CapsuleCollider>("m_collider");

            [HarmonyPatch(typeof(Character), nameof(Character.Damage))]
            [HarmonyPrefix]
            private static void Hit(Character __instance, HitData hit)
            {
                if (!Enabled.Value || hit == null) return;
                var target = __instance as Player;
                if (target != null)
                {
                    if (_shot) StopShot(target, hit);
                    return;
                }
                if (_weapon == null) return;
                Imbue[] on = ImbuesOf(_weapon);
                Player me = Player.m_localPlayer;
                if (on.Length == 0 || me == null || hit.GetAttacker() != me) return;

                float more = 1f;
                foreach (Imbue i in on)
                {
                    Effect e = i.Effect;
                    float part = e.Power.Value / 100f;
                    if (e == Power) more += part;
                    else if (e == Smite && IsDeadKind(Utils.GetPrefabName(__instance.gameObject))) more += part;
                    else if (e == Goliath && Size(__instance) > Size(me) * GiantSize.Value) more += part;
                    else if (e == Knockback || e == Punch) hit.m_pushForce *= 1f + part;
                }
                if (more > 1f) hit.ApplyModifier(more);
            }

            // Projectile Protection: arrows, bolts, thrown rocks, fireballs, and what they do where they burst.
            private static void StopShot(Player target, HitData hit)
            {
                int steps = target == Player.m_localPlayer ? Worn.Now(target).Steps(ProjectileProtection) : Shared(target, ShotKey);
                if (steps <= 0) return;
                float through = Through(WardStrength(steps));
                hit.ApplyModifier(through);
                if (through > 0f) return;
                hit.m_pushForce = 0f;
                hit.m_statusEffectHash = 0;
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

        // ---------------------------------------------------------------- 3. loot

        // How strong an enchantment is on the weapon a player just hit with, in %. For your own hits that is the weapon that is
        // landing, or the one in your hands. Other players' games share theirs with everyone (ImbuingTable.Glow.cs).
        private static int HeldPower(Character attacker, Effect effect, int key)
        {
            var player = attacker as Player;
            if (player == null) return 0;
            if (player != Player.m_localPlayer) return Shared(player, key);
            return _weapon != null ? PowerOf(_weapon, effect) : InHands(player, effect);
        }

        private static int PowerOf(ItemDrop.ItemData item, Effect effect)
        {
            return Has(item, effect) ? Mathf.RoundToInt(effect.Power.Value) : 0;
        }

        // How many extra come with this many, at so many percent more. What's left over is a chance: 25% more of 1 is one
        // extra in 1 of 4 times.
        internal static int Extra(int amount, float percent)
        {
            float extra = amount * percent / 100f;
            int whole = Mathf.FloorToInt(extra);
            return whole + (UnityEngine.Random.value < extra - whole ? 1 : 0);
        }

        [HarmonyPatch]
        private static class LootPatches
        {
            private class Mark { public int Percent; public float Until; }
            // The last hit by a player on each creature. The table forgets a creature by itself once the game does.
            private static readonly ConditionalWeakTable<Character, Mark> Marks = new ConditionalWeakTable<Character, Mark>();
            private static readonly AccessTools.FieldRef<CharacterDrop, Character> Victim =
                AccessTools.FieldRefAccess<CharacterDrop, Character>("m_character");

            // Remembered for 15 seconds, so a creature that dies from your poison or fire counts too.
            [HarmonyPatch(typeof(Character), "RPC_Damage")]
            [HarmonyPrefix]
            private static void Remember(Character __instance, HitData hit)
            {
                if (!Enabled.Value || hit == null || __instance.IsPlayer()) return;
                Character attacker = hit.GetAttacker();
                if (!(attacker is Player)) return;
                Mark mark = Marks.GetOrCreateValue(__instance);
                mark.Percent = HeldPower(attacker, Looting, LootKey);
                mark.Until = Time.time + 15f;
            }

            [HarmonyPatch(typeof(CharacterDrop), nameof(CharacterDrop.GenerateDropList))]
            [HarmonyPostfix]
            [HarmonyPriority(Priority.Low)]
            private static void More(CharacterDrop __instance, List<KeyValuePair<GameObject, int>> __result)
            {
                Character victim = Victim(__instance);
                Mark mark;
                if (!Enabled.Value || __result == null || ReferenceEquals(victim, null) || !Marks.TryGetValue(victim, out mark)) return;
                if (mark.Percent <= 0 || Time.time > mark.Until) return;
                for (int i = 0; i < __result.Count; i++)
                {
                    GameObject item = __result[i].Key;
                    // Things there is one of for each player, such as a boss's key item, stay as they are.
                    if (__instance.m_drops.Exists(d => d.m_onePerPlayer && ReferenceEquals(d.m_prefab, item))) continue;
                    __result[i] = new KeyValuePair<GameObject, int>(item, __result[i].Value + Extra(__result[i].Value, mark.Percent));
                }
            }
        }

        // Fortune. All of these get the hit, and if it was the last one needed, drop their things before they return.
        [HarmonyPatch]
        private static class FortunePatches
        {
            private static IEnumerable<System.Reflection.MethodBase> TargetMethods()
            {
                yield return AccessTools.Method(typeof(TreeBase), "RPC_Damage");
                yield return AccessTools.Method(typeof(TreeLog), "RPC_Damage");
                yield return AccessTools.Method(typeof(MineRock), "RPC_Hit");
                yield return AccessTools.Method(typeof(MineRock5), "RPC_Damage");
                yield return AccessTools.Method(typeof(Destructible), "RPC_Damage");
            }

            [HarmonyPrefix]
            private static void Start(HitData hit, out int __state)
            {
                __state = _fortune;
                _fortune = Enabled.Value && hit != null ? HeldPower(hit.GetAttacker(), Fortune, FortuneKey) : 0;
            }

            [HarmonyFinalizer]
            private static void End(int __state) { _fortune = __state; }
        }

        private static int _fortune;   // how much more the tree or rock that is being hit drops, in %

        [HarmonyPatch]
        private static class FortuneDrops
        {
            [HarmonyPatch(typeof(DropTable), nameof(DropTable.GetDropList), new Type[0])]
            [HarmonyPostfix]
            private static void More(List<GameObject> __result)
            {
                if (_fortune <= 0 || __result == null) return;
                for (int i = __result.Count - 1; i >= 0; i--)
                    for (int n = Extra(1, _fortune); n > 0; n--) __result.Add(__result[i]);
            }
        }

        // ---------------------------------------------------------------- upgrading keeps the enchantments

        // Adding a star makes a brand new item in the game (InventoryGui.DoCrafting calls Inventory.AddItem), so we copy the
        // old item's enchantments onto it, the same way the quality tier is kept.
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
                string on;
                if (_old.m_customData == null || !_old.m_customData.TryGetValue(Key, out on)) return;
                __result.m_customData[Key] = on;
                __result.m_durability = __result.GetMaxDurability();   // Unbreaking counts on the new item too
            }
        }
    }
}
