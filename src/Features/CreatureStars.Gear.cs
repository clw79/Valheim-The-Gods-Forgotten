using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Gear with a quality tier from creatures with GearStars or more stars, and the moment of death itself.
    //
    // Which gear: there is one list per land. A creature uses the list of the land it dies in, or the list that fits the
    // bosses you have beaten if that one is further along, so a 5-star boar late in the game is still worth the fight.
    // Only the good tiers can come up (Blessed and better with the defaults), by the chances in [QualityTiers].
    internal static partial class CreatureStars
    {
        private const string GearSection = Section + ".Gear";

        internal static ConfigEntry<bool> GearEnabled;
        internal static ConfigEntry<int> GearStars;
        internal static ConfigEntry<float> GearChance;

        // In the order you meet them.
        private static readonly Heightmap.Biome[] Lands =
        {
            Heightmap.Biome.Meadows, Heightmap.Biome.BlackForest, Heightmap.Biome.Swamp, Heightmap.Biome.Mountain,
            Heightmap.Biome.Plains, Heightmap.Biome.Mistlands, Heightmap.Biome.AshLands, Heightmap.Biome.DeepNorth
        };
        private static readonly ConfigEntry<string>[] GearLists = new ConfigEntry<string>[8];
        private static readonly HashSet<string> s_unknownGear = new HashSet<string>();

        private static void BindGear(ConfigFile config)
        {
            GearEnabled = config.Bind(GearSection, "Enabled", true,
                "Creatures with many stars can drop a weapon or piece of armour with a quality tier. Needs [QualityTiers].");
            GearStars = config.Bind(GearSection, "GearStars", 4, new ConfigDescription(
                "How many stars a creature needs to drop gear.", new AcceptableValueRange<int>(1, 10)));
            GearChance = config.Bind(GearSection, "GearChance", 15f, new ConfigDescription(
                "% chance at that many stars. Every star above it adds the same again, so with 15 a 4-star creature has 15% " +
                "and a 5-star 30%.", new AcceptableValueRange<float>(0f, 100f)));

            string[] lists =
            {
                "AxeFlint, KnifeFlint, SpearFlint, BowFineWood, ShieldWood, HelmetLeather, ArmorLeatherChest, ArmorLeatherLegs, CapeDeerHide",
                "SwordBronze, MaceBronze, AxeBronze, AtgeirBronze, SpearBronze, KnifeCopper, ShieldBronzeBuckler, HelmetBronze, " +
                    "ArmorBronzeChest, ArmorBronzeLegs, HelmetTrollLeather, ArmorTrollLeatherChest, ArmorTrollLeatherLegs, CapeTrollHide",
                "SwordIron, MaceIron, AxeIron, AtgeirIron, SledgeIron, Battleaxe, SpearElderbark, BowHuntsman, ShieldBanded, " +
                    "ShieldIronTower, HelmetIron, ArmorIronChest, ArmorIronLegs, HelmetRoot, ArmorRootChest, ArmorRootLegs",
                "SwordSilver, MaceSilver, KnifeSilver, SpearWolfFang, BattleaxeCrystal, FistFenrirClaw, BowDraugrFang, ShieldSilver, " +
                    "HelmetDrake, ArmorWolfChest, ArmorWolfLegs, CapeWolf, HelmetFenring, ArmorFenringChest, ArmorFenringLegs",
                "SwordBlackmetal, AxeBlackMetal, AtgeirBlackmetal, KnifeBlackMetal, BattleaxeBlackmetal, MaceNeedle, " +
                    "ShieldBlackmetal, ShieldBlackmetalTower, HelmetPadded, ArmorPaddedCuirass, ArmorPaddedGreaves, CapeLinen, CapeLox",
                "SwordMistwalker, AxeJotunBane, AtgeirHimminAfl, SledgeDemolisher, THSwordKrom, SpearCarapace, KnifeSkollAndHati, " +
                    "BowSpineSnap, CrossbowArbalest, ShieldCarapace, HelmetCarapace, ArmorCarapaceChest, ArmorCarapaceLegs, " +
                    "HelmetMage, ArmorMageChest, ArmorMageLegs, CapeFeather",
                "SwordNiedhogg, MaceEldner, AxeBerzerkr, SpearSplitner, THSwordSlayer, BowAshlands, CrossbowRipper, ShieldFlametal, " +
                    "ShieldFlametalTower, HelmetFlametal, ArmorFlametalChest, ArmorFlametalLegs, HelmetAshlandsMediumHood, " +
                    "ArmorAshlandsMediumChest, ArmorAshlandsMediumlegs",
                "SwordGold, MaceGold, AxeGold, AtgeirGold, KnifeGold, SpearGold, SledgeGold, THSwordGold, BattleaxeGold, BowGold, " +
                    "CrossbowGold, ShieldGold, ShieldGoldTower, HelmetDNHeavy, ArmorDeepNorthHeavyChest, ArmorDeepNorthHeavylegs, " +
                    "HelmetDNMediumHood, ArmorDeepNorthMediumChest, ArmorDeepNorthMediumlegs, CapeDeepNorth"
            };
            for (int i = 0; i < Lands.Length; i++)
                GearLists[i] = config.Bind(GearSection, Lands[i].ToString(), lists[i],
                    "Gear that can drop in the " + Lands[i] + ", by item name, separated by commas.");
        }

        [HarmonyPatch(typeof(Character), nameof(Character.OnDeath))]
        private static class DeathPatch
        {
            private static void Prefix(Character __instance)
            {
                if (!Enabled.Value || __instance.GetLevel() <= 1 || !Wild(__instance)) return;
                ZNetView view = View(__instance);
                if (view == null || !view.IsValid() || !view.IsOwner()) return;
                try
                {
                    DropGear(__instance);
                    if (PowerOf(__instance) == Power.Splitting) Split(__instance);
                }
                catch (System.Exception ex)
                {
                    // A problem here must never keep the creature itself from dying.
                    Plugin.Log.LogWarning("CreatureStars: death of " + __instance.name + ": " + ex);
                }
            }
        }

        internal static float GearChanceFor(int stars)
        {
            return stars < GearStars.Value ? 0f : GearChance.Value * (stars - GearStars.Value + 1);
        }

        private static void DropGear(Character c)
        {
            if (!GearEnabled.Value || !QualityTiers.Enabled.Value || ObjectDB.instance == null) return;
            if (UnityEngine.Random.Range(0f, 100f) >= GearChanceFor(Stars(c))) return;
            QualityTiers.Tier tier = GoodTier();
            GameObject prefab = PickGear(GearLists[LandIndex(c.transform.position)].Value);
            if (tier == null || prefab == null) return;

            ItemDrop.ItemData item = prefab.GetComponent<ItemDrop>().m_itemData.Clone();
            item.m_dropPrefab = prefab;
            item.m_stack = 1;
            item.m_quality = 1;
            QualityTiers.SetTier(item, tier);
            item.m_durability = item.GetMaxDurability();
            ItemDrop.DropItem(item, 1, c.GetCenterPoint() + Vector3.up * 0.5f, Quaternion.identity);
        }

        internal static int LandIndex(Vector3 pos)
        {
            int land = WorldGenerator.instance == null ? 0 : System.Array.IndexOf(Lands, WorldGenerator.instance.GetBiome(pos));
            return Mathf.Clamp(Mathf.Max(land, BossesBeaten() - 1), 0, Lands.Length - 1);
        }

        private static GameObject PickGear(string list)
        {
            var found = new List<GameObject>();
            foreach (string part in list.Split(','))
            {
                string name = part.Trim();
                if (name.Length == 0) continue;
                GameObject prefab = ObjectDB.instance.GetItemPrefab(name);
                ItemDrop item = prefab == null ? null : prefab.GetComponent<ItemDrop>();
                if (item != null && QualityTiers.CanHaveTier(item.m_itemData)) found.Add(prefab);
                else if (item == null && s_unknownGear.Add(name))
                    Plugin.Log.LogWarning("CreatureStars: the game has no item called \"" + name + "\" ([" + GearSection + "]), skipped.");
            }
            return found.Count == 0 ? null : found[UnityEngine.Random.Range(0, found.Count)];
        }

        // One of the tiers that make an item better, by their own chances.
        private static QualityTiers.Tier GoodTier()
        {
            float total = 0f;
            foreach (QualityTiers.Tier t in QualityTiers.Tiers) if (t.Power.Value > 0f) total += t.Chance.Value;
            float r = UnityEngine.Random.value * total;
            QualityTiers.Tier last = null;
            foreach (QualityTiers.Tier t in QualityTiers.Tiers)
            {
                if (t.Power.Value <= 0f || t.Chance.Value <= 0f) continue;
                last = t;
                r -= t.Chance.Value;
                if (r < 0f) break;
            }
            return last;
        }
    }
}
