using System;
using System.Text;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: shows how long is left on anything with a countdown, in the hover text when you look at it.
    //
    // How vanilla keeps time:
    //  - Almost every timer is stored on the object's ZDO as a start time measured in world time
    //    (ZNet.GetTime). World time runs at real speed while the world is running and jumps forward
    //    when everyone sleeps, so "12m" here means 12 minutes of play.
    //  - Plants: ZDO "plantTime"; they grow once world time since planting passes a grow time picked
    //    between m_growTime and m_growTimeMax (seeded per plant, Plant.GetGrowTime). Only healthy plants grow.
    //  - Fermenter: ZDO "startTime"; ready after m_fermentationDuration. Losing its cover starts it again.
    //  - Smelter-type stations (smelter, kiln, blast furnace, windmill, spinning wheel, eitr refinery):
    //    ZDO "bakeTimer" counts up to m_secPerProduct for the current item, multiplied by the windmill's
    //    power for windmills. Each item burns m_fuelPerProduct fuel.
    //  - Cooking stations: each slot stores its cooked time; done at m_cookTime, burnt at twice that.
    //  - Beehive / sap extractor: ZDO "product" counts up to m_secPerUnit, plus the time since "lastTime".
    //  - Eggs: ZDO "growStart" (seconds); hatch after m_growTime while warm.
    //  - Taming: ZDO "tameTimeLeft" drops by 3 every 3 seconds while the animal is fed and calm.
    //    Feeding lasts m_fedDuration from ZDO "tameLastFeeding".
    //  - Pregnancy: ZDO "pregnant" start time plus m_pregnancyDuration. Offspring grow up after
    //    Growup.m_growTime since they spawned.
    //  - Fires: ZDO "fuel" times m_secPerFuel.
    //  - Tree stumps: the game never touches them again, but RegrowTrees counts down on them.
    //  - Berry bushes and other regrowing pickables: ZDO "pickedTime" plus m_respawnTimeMinutes.
    //
    // What this feature does: postfixes on each object's hover text read those same values and add a
    // line under the name, such as "Ready in 12m 30s". Nothing about how the game runs is changed.
    // Every setting is read live, so changes in the config manager apply straight away.
    // Only the player looking needs the mod: nothing is sent to the server or saved.
    [Feature(550)]
    internal static class Timers
    {
        private const string Section = "Timers";

        internal enum TimeFormat { Short, Clock }
        internal enum TimeBase { RealTime, GameTime }

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<bool> Plants;
        internal static ConfigEntry<bool> Fermenters;
        internal static ConfigEntry<bool> Smelters;
        internal static ConfigEntry<bool> CookingStations;
        internal static ConfigEntry<bool> Beehives;
        internal static ConfigEntry<bool> SapExtractors;
        internal static ConfigEntry<bool> Eggs;
        internal static ConfigEntry<bool> Taming;
        internal static ConfigEntry<bool> Breeding;
        internal static ConfigEntry<bool> Fires;
        internal static ConfigEntry<bool> Pickables;
        internal static ConfigEntry<bool> TreeStumps;
        internal static ConfigEntry<TimeFormat> Format;
        internal static ConfigEntry<TimeBase> Base;
        internal static ConfigEntry<bool> ShowPercent;
        internal static ConfigEntry<string> TextColor;

        // Private game members we read.
        private static readonly Func<Plant, double> PlantTimeSincePlanted =
            AccessTools.MethodDelegate<Func<Plant, double>>(AccessTools.Method(typeof(Plant), "TimeSincePlanted"));
        private static readonly Func<Plant, float> PlantGetGrowTime =
            AccessTools.MethodDelegate<Func<Plant, float>>(AccessTools.Method(typeof(Plant), "GetGrowTime"));
        private static readonly AccessTools.FieldRef<Fermenter, bool> FermenterExposed =
            AccessTools.FieldRefAccess<Fermenter, bool>("m_exposed");
        private static readonly AccessTools.FieldRef<Fermenter, bool> FermenterHasRoof =
            AccessTools.FieldRefAccess<Fermenter, bool>("m_hasRoof");
        private static readonly Func<Smelter, bool> SmelterIsActive =
            AccessTools.MethodDelegate<Func<Smelter, bool>>(AccessTools.Method(typeof(Smelter), "IsActive"));
        private static readonly Func<CookingStation, bool> CookingIsFireLit =
            AccessTools.MethodDelegate<Func<CookingStation, bool>>(AccessTools.Method(typeof(CookingStation), "IsFireLit"));
        private static readonly Func<CookingStation, bool> CookingHasUncooked =
            AccessTools.MethodDelegate<Func<CookingStation, bool>>(AccessTools.Method(typeof(CookingStation), "HaveUncookedItem"));
        private static readonly Func<Beehive, int> BeehiveHoneyLevel =
            AccessTools.MethodDelegate<Func<Beehive, int>>(AccessTools.Method(typeof(Beehive), "GetHoneyLevel"));
        private static readonly Func<Beehive, bool> BeehiveCheckBiome =
            AccessTools.MethodDelegate<Func<Beehive, bool>>(AccessTools.Method(typeof(Beehive), "CheckBiome"));
        private static readonly Func<Beehive, bool> BeehiveHaveFreeSpace =
            AccessTools.MethodDelegate<Func<Beehive, bool>>(AccessTools.Method(typeof(Beehive), "HaveFreeSpace"));
        private static readonly Func<SapCollector, int> SapLevel =
            AccessTools.MethodDelegate<Func<SapCollector, int>>(AccessTools.Method(typeof(SapCollector), "GetLevel"));
        private static readonly AccessTools.FieldRef<SapCollector, ResourceRoot> SapRoot =
            AccessTools.FieldRefAccess<SapCollector, ResourceRoot>("m_root");
        private static readonly AccessTools.FieldRef<Pickable, bool> PickablePicked =
            AccessTools.FieldRefAccess<Pickable, bool>("m_picked");

        private static readonly StringBuilder Sb = new StringBuilder();

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Turn the Timers feature on or off. When on, looking at anything with a countdown " +
                "(crops, fermenters, smelters, cooking, beehives, eggs, taming and more) shows the time left.");
            Plants = config.Bind(Section, "Plants", true,
                "Crops, saplings and other planted things: time until they finish growing.");
            Fermenters = config.Bind(Section, "Fermenters", true,
                "Fermenter: time until the mead is ready.");
            Smelters = config.Bind(Section, "Smelters", true,
                "Smelter, charcoal kiln, blast furnace, windmill, spinning wheel and eitr refinery: time left " +
                "on the current item, on the whole queue, and how long the fuel lasts.");
            CookingStations = config.Bind(Section, "CookingStations", true,
                "Cooking station, iron cooking station and ovens: time until each item is cooked, and until it burns.");
            Beehives = config.Bind(Section, "Beehives", true,
                "Beehive: time until the next honey.");
            SapExtractors = config.Bind(Section, "SapExtractors", true,
                "Sap extractor: time until the next sap.");
            Eggs = config.Bind(Section, "Eggs", true,
                "Warm eggs: time until they hatch.");
            Taming = config.Bind(Section, "Taming", true,
                "Animals being tamed: roughly how long until tame (it only counts down while they are fed " +
                "and calm, and goes faster with a taming boost). Also shows how long a tame stays fed.");
            Breeding = config.Bind(Section, "Breeding", true,
                "Pregnant tames: time until the baby is born. Young animals: time until they grow up.");
            Fires = config.Bind(Section, "Fires", true,
                "Campfires, hearths, braziers, torches and other fuelled fires: how long the fuel lasts. " +
                "Hidden while EternalFlames is on, since fires never run out then.");
            Pickables = config.Bind(Section, "Pickables", true,
                "Picked berry bushes and other things that regrow: time until they regrow.");
            TreeStumps = config.Bind(Section, "TreeStumps", true,
                "Tree stumps that grow back (RegrowTrees): time until the sapling comes up, or until the tree is " +
                "back if it has no sapling. The sapling then shows its own time, like any other plant.");
            Format = config.Bind(Section, "TimeFormat", TimeFormat.Short,
                "Short shows '1h 05m' or '12m 30s'. Clock shows '1:05:00' or '12:30'.");
            Base = config.Bind(Section, "TimeBase", TimeBase.RealTime,
                "RealTime shows minutes and seconds of play. GameTime converts to in-game hours and days " +
                "(a game day is 30 real minutes by default).");
            ShowPercent = config.Bind(Section, "ShowPercent", false,
                "Also show how far along it is, for example 'Ready in 12m 30s (45%)'.");
            TextColor = config.Bind(Section, "TextColor", "#FFC864",
                "Colour of the timer text. Any Unity rich-text colour: a name like 'orange' or a hex code like '#FFC864'.");

            Plugin.Harmony.PatchAll(typeof(PlantPatch));
            Plugin.Harmony.PatchAll(typeof(FermenterPatch));
            Plugin.Harmony.PatchAll(typeof(SmelterOrePatch));
            Plugin.Harmony.PatchAll(typeof(SmelterFuelPatch));
            Plugin.Harmony.PatchAll(typeof(CookingPatch));
            Plugin.Harmony.PatchAll(typeof(BeehivePatch));
            Plugin.Harmony.PatchAll(typeof(SapPatch));
            Plugin.Harmony.PatchAll(typeof(EggPatch));
            Plugin.Harmony.PatchAll(typeof(TameablePatch));
            Plugin.Harmony.PatchAll(typeof(CharacterPatch));
            Plugin.Harmony.PatchAll(typeof(FireplacePatch));
            Plugin.Harmony.PatchAll(typeof(PickablePatch));

            if (FindRegrowTrees(config)) Plugin.Harmony.PatchAll(typeof(StumpPatch));
        }

        // ---------- helpers ----------

        private static bool On(ConfigEntry<bool> type)
        {
            return Enabled.Value && type.Value && ZNet.instance != null;
        }

        private static ZDO Zdo(Component c)
        {
            // Some stations keep their network view on a parent object (see Smelter.Awake).
            ZNetView nview = c.GetComponentInParent<ZNetView>();
            return nview != null && nview.IsValid() ? nview.GetZDO() : null;
        }

        private static double SecondsSince(long ticks)
        {
            return (ZNet.instance.GetTime() - new DateTime(ticks)).TotalSeconds;
        }

        internal static string FormatTime(double seconds)
        {
            if (seconds < 0) seconds = 0;
            if (Base.Value == TimeBase.GameTime && EnvMan.instance != null && EnvMan.instance.m_dayLengthSec > 0)
                seconds = seconds * 86400.0 / EnvMan.instance.m_dayLengthSec;

            long total = (long)Math.Ceiling(seconds);
            long days = total / 86400;
            long hours = (total / 3600) % 24;
            long mins = (total / 60) % 60;
            long secs = total % 60;

            if (Format.Value == TimeFormat.Clock)
            {
                long allHours = total / 3600;
                if (allHours > 0) return allHours + ":" + mins.ToString("00") + ":" + secs.ToString("00");
                return mins + ":" + secs.ToString("00");
            }

            if (days > 0) return days + "d " + hours + "h";
            if (hours > 0) return hours + "h " + mins.ToString("00") + "m";
            if (mins > 0) return mins + "m " + secs.ToString("00") + "s";
            return secs + "s";
        }

        private static string Percent(double done, double total)
        {
            if (!ShowPercent.Value || total <= 0) return "";
            int pct = Mathf.Clamp((int)(done / total * 100.0), 0, 100);
            return " (" + pct + "%)";
        }

        // A colour typed without its '#', or one that can't be read, would show up as plain text in the
        // game, so it is checked once each time the setting changes.
        private static string checkedText;
        private static string checkedColor;

        private static string Colored(string text)
        {
            string typed = TextColor.Value;
            if (checkedText != typed)
            {
                checkedText = typed;
                string color = (typed ?? "").Trim();
                Color parsed;
                if (!ColorUtility.TryParseHtmlString(color, out parsed) && !ColorUtility.TryParseHtmlString("#" + color, out parsed))
                    ColorUtility.TryParseHtmlString((string)TextColor.DefaultValue, out parsed);
                checkedColor = ColorUtility.ToHtmlStringRGBA(parsed);
            }
            return "<color=#" + checkedColor + ">" + text + "</color>";
        }

        // "Hatches in 5m 10s (40%)". The game only checks its timers every few seconds, so at zero there
        // is a short wait before anything happens.
        private static string Countdown(string what, double done, double total)
        {
            if (done >= total) return what + " any moment now";
            return what + " in " + FormatTime(total - done) + Percent(done, total);
        }

        // Puts the timer lines right under the first line (the object's name) of the hover text.
        private static string Insert(string hover, string lines)
        {
            if (string.IsNullOrEmpty(lines)) return hover;
            string block = Colored(lines);
            if (string.IsNullOrEmpty(hover)) return block;
            int nl = hover.IndexOf('\n');
            if (nl < 0) return hover + "\n" + block;
            return hover.Substring(0, nl) + "\n" + block + hover.Substring(nl);
        }

        private static string ItemName(string prefabName)
        {
            if (ObjectDB.instance != null)
            {
                GameObject prefab = ObjectDB.instance.GetItemPrefab(prefabName);
                ItemDrop drop = prefab != null ? prefab.GetComponent<ItemDrop>() : null;
                if (drop != null) return Localization.instance.Localize(drop.m_itemData.m_shared.m_name);
            }
            return prefabName;
        }

        // ---------- plants ----------

        [HarmonyPatch(typeof(Plant), nameof(Plant.GetHoverText))]
        private static class PlantPatch
        {
            private static void Postfix(Plant __instance, ref string __result)
            {
                if (!On(Plants) || Zdo(__instance) == null) return;
                if (__instance.GetStatus() != Plant.Status.Healthy) return;
                double since = PlantTimeSincePlanted(__instance);
                double grow = PlantGetGrowTime(__instance);
                __result = Insert(__result, Countdown("Grows", since, grow));
            }
        }

        // ---------- fermenter ----------

        [HarmonyPatch(typeof(Fermenter), nameof(Fermenter.GetHoverText))]
        private static class FermenterPatch
        {
            private static void Postfix(Fermenter __instance, ref string __result)
            {
                if (!On(Fermenters)) return;
                ZDO zdo = Zdo(__instance);
                if (zdo == null || zdo.GetInt(ZDOVars.s_content, 0) == 0) return;
                if (!PrivateArea.CheckAccess(__instance.transform.position, 0f, false, false)) return;
                if (!FermenterHasRoof(__instance) || FermenterExposed(__instance)) return;
                long start = zdo.GetLong(ZDOVars.s_startTime, 0L);
                if (start == 0) return;
                double since = SecondsSince(start);
                if (since >= __instance.m_fermentationDuration) return; // vanilla already says "Ready"
                __result = Insert(__result, Countdown("Ready", since, __instance.m_fermentationDuration));
            }
        }

        // ---------- smelters, kilns, windmills, spinning wheels, refineries ----------

        private static string SmelterLines(Smelter s)
        {
            ZDO zdo = Zdo(s);
            if (zdo == null || s.m_secPerProduct <= 0) return null;
            int queue = s.m_maxOre > 0 ? zdo.GetInt(ZDOVars.s_queued, 0) : 0;
            if (s.m_maxOre > 0 && queue <= 0) return null;

            float power = s.m_windmill != null ? s.m_windmill.GetPowerOutput() : 1f;
            float fuel = zdo.GetFloat(ZDOVars.s_fuel, 0f);
            bool needsFuel = s.m_maxFuel > 0;

            Sb.Length = 0;
            if (s.m_windmill != null && power <= 0.001f)
            {
                Sb.Append("Waiting for wind");
                return Sb.ToString();
            }
            if (needsFuel && fuel <= 0f)
            {
                Sb.Append("Waiting for fuel");
                return Sb.ToString();
            }
            if (!SmelterIsActive(s))
            {
                Sb.Append("Paused");
                return Sb.ToString();
            }

            float baked = zdo.GetFloat(ZDOVars.s_bakeTimer, 0f);
            double current = (s.m_secPerProduct - baked) / power;
            Sb.Append("Next in ").Append(FormatTime(current)).Append(Percent(baked, s.m_secPerProduct));

            if (queue > 1)
            {
                double all = current + (queue - 1) * s.m_secPerProduct / power;
                Sb.Append("\nAll ").Append(queue).Append(" in ").Append(FormatTime(all));
            }

            if (needsFuel && s.m_fuelPerProduct > 0)
            {
                // Fuel burns at m_fuelPerProduct per m_secPerProduct while working.
                double fuelSecs = fuel * s.m_secPerProduct / s.m_fuelPerProduct / power;
                double work = current + Math.Max(0, queue - 1) * s.m_secPerProduct / power;
                if (fuelSecs < work - 0.5)
                    Sb.Append("\nFuel runs out in ").Append(FormatTime(fuelSecs));
            }
            return Sb.ToString();
        }

        [HarmonyPatch(typeof(Smelter), "OnHoverAddOre")]
        private static class SmelterOrePatch
        {
            private static void Postfix(Smelter __instance, ref string __result)
            {
                if (!On(Smelters)) return;
                __result = Insert(__result, SmelterLines(__instance));
            }
        }

        [HarmonyPatch(typeof(Smelter), "OnHoverAddFuel")]
        private static class SmelterFuelPatch
        {
            private static void Postfix(Smelter __instance, ref string __result)
            {
                if (!On(Smelters)) return;
                __result = Insert(__result, SmelterLines(__instance));
            }
        }

        // ---------- cooking stations ----------

        // CookingStation sets its add-food switch's hover text from this every update.
        [HarmonyPatch(typeof(CookingStation), "HoverText")]
        private static class CookingPatch
        {
            private static void Postfix(CookingStation __instance, ref string __result)
            {
                if (!On(CookingStations)) return;
                ZDO zdo = Zdo(__instance);
                if (zdo == null || __instance.m_slots == null) return;

                // The same test the game makes before it cooks (CookingStation.UpdateCooking).
                bool heated = (__instance.m_requireFire && CookingIsFireLit(__instance)) ||
                              (__instance.m_useFuel && zdo.GetFloat(ZDOVars.s_fuel, 0f) > 0f &&
                               (__instance.m_useFueldWhileEmpty || CookingHasUncooked(__instance)));

                Sb.Length = 0;
                for (int i = 0; i < __instance.m_slots.Length; i++)
                {
                    string item = zdo.GetString("slot" + i, "");
                    if (string.IsNullOrEmpty(item)) continue;
                    float cooked = zdo.GetFloat("slot" + i, 0f);
                    int status = zdo.GetInt("slotstatus" + i, 0); // 0 cooking, 1 done, 2 burnt
                    if (status == 2) continue;

                    CookingStation.ItemConversion conv = null;
                    foreach (CookingStation.ItemConversion c in __instance.m_conversion)
                    {
                        if (c.m_from != null && c.m_from.gameObject.name == item) { conv = c; break; }
                        if (c.m_to != null && c.m_to.gameObject.name == item) { conv = c; break; }
                    }
                    if (conv == null) continue;

                    if (Sb.Length > 0) Sb.Append('\n');
                    Sb.Append(ItemName(item)).Append(": ");
                    if (status == 0)
                        Sb.Append("ready in ").Append(FormatTime(conv.m_cookTime - cooked)).Append(Percent(cooked, conv.m_cookTime));
                    else if (__instance.m_canOvercookItems)
                        Sb.Append("burns in ").Append(FormatTime(conv.m_cookTime * 2f - cooked));
                    else
                        Sb.Append("done");
                }
                if (Sb.Length == 0) return;
                if (!heated) Sb.Append("\n(not heated, paused)");
                __result = Insert(__result, Sb.ToString());
            }
        }

        // ---------- beehive and sap extractor ----------

        // Seconds of work done on the next honey or sap.
        private static double UnitProgress(ZDO zdo)
        {
            long last = zdo.GetLong(ZDOVars.s_lastTime, 0L);
            double since = last != 0 ? Math.Max(0, SecondsSince(last)) : 0;
            return zdo.GetFloat(ZDOVars.s_product, 0f) + since;
        }

        // Checking for open space casts a ring of rays, and hover text is made every frame,
        // so the answer is kept for two seconds per hive.
        private static int hiveChecked;
        private static float hiveNextCheck;
        private static bool hiveCanWork;

        private static bool HiveCanWork(Beehive hive)
        {
            int id = hive.GetInstanceID();
            if (id != hiveChecked || Time.time >= hiveNextCheck)
            {
                hiveChecked = id;
                hiveNextCheck = Time.time + 2f;
                hiveCanWork = BeehiveCheckBiome(hive) && BeehiveHaveFreeSpace(hive);
            }
            return hiveCanWork;
        }

        [HarmonyPatch(typeof(Beehive), nameof(Beehive.GetHoverText))]
        private static class BeehivePatch
        {
            private static void Postfix(Beehive __instance, ref string __result)
            {
                if (!On(Beehives)) return;
                ZDO zdo = Zdo(__instance);
                if (zdo == null || __instance.m_secPerUnit <= 0) return;
                if (!PrivateArea.CheckAccess(__instance.transform.position, 0f, false, false)) return;
                string line;
                if (BeehiveHoneyLevel(__instance) >= __instance.m_maxHoney) line = "Full";
                else if (!HiveCanWork(__instance)) line = "Bees can't work here";
                else line = Countdown("Next honey", UnitProgress(zdo), __instance.m_secPerUnit);
                __result = Insert(__result, line);
            }
        }

        [HarmonyPatch(typeof(SapCollector), nameof(SapCollector.GetHoverText))]
        private static class SapPatch
        {
            private static void Postfix(SapCollector __instance, ref string __result)
            {
                if (!On(SapExtractors)) return;
                ZDO zdo = Zdo(__instance);
                if (zdo == null || __instance.m_secPerUnit <= 0) return;
                if (SapLevel(__instance) >= __instance.m_maxLevel) return; // vanilla says full
                ResourceRoot root = SapRoot(__instance);
                if (root == null || !root.CanDrain(1f)) return; // vanilla explains why
                __result = Insert(__result, Countdown("Next sap", UnitProgress(zdo), __instance.m_secPerUnit));
            }
        }

        // ---------- eggs ----------

        [HarmonyPatch(typeof(EggGrow), nameof(EggGrow.GetHoverText))]
        private static class EggPatch
        {
            private static void Postfix(EggGrow __instance, ref string __result)
            {
                if (!On(Eggs)) return;
                ZDO zdo = Zdo(__instance);
                if (zdo == null) return;
                float start = zdo.GetFloat(ZDOVars.s_growStart, 0f);
                if (start <= 0f) return; // cold, vanilla says so
                ItemDrop egg = __instance.GetComponent<ItemDrop>();
                if (egg != null && egg.m_itemData.m_stack > 1) return; // stacked eggs never hatch
                double since = ZNet.instance.GetTimeSeconds() - start;
                __result = Insert(__result, Countdown("Hatches", since, __instance.m_growTime));
            }
        }

        // ---------- tames: taming, feeding, pregnancy, growing up ----------

        private static string CreatureLines(Component c, Tameable tame)
        {
            ZDO zdo = Zdo(c);
            if (zdo == null) return null;
            Sb.Length = 0;

            if (tame != null && Taming.Value)
            {
                bool tamed = tame.IsTamed();
                long lastFed = zdo.GetLong(ZDOVars.s_tameLastFeeding, 0L);
                double fedLeft = lastFed != 0 ? tame.m_fedDuration - SecondsSince(lastFed) : -1;

                if (!tamed)
                {
                    float total = tame.m_tamingTime;
                    float left = zdo.GetFloat(ZDOVars.s_tameTimeLeft, total);
                    if (left < total || fedLeft > 0)
                    {
                        BaseAI mood = c.GetComponent<BaseAI>();
                        if (fedLeft > 0 && mood != null && mood.IsAlerted())
                            Sb.Append("Frightened, taming paused (~").Append(FormatTime(left)).Append(" left)");
                        else if (fedLeft > 0)
                            Sb.Append("Tame in ~").Append(FormatTime(left)).Append(Percent(total - left, total));
                        else
                            Sb.Append("Hungry, taming paused (~").Append(FormatTime(left)).Append(" left)");
                    }
                }
                else if (fedLeft > 0)
                {
                    Sb.Append("Fed for ").Append(FormatTime(fedLeft));
                }
            }

            if (Breeding.Value)
            {
                Procreation proc = c.GetComponent<Procreation>();
                long pregnant = zdo.GetLong(ZDOVars.s_pregnant, 0L);
                if (proc != null && pregnant != 0)
                {
                    if (Sb.Length > 0) Sb.Append('\n');
                    Sb.Append(Countdown("Baby due", SecondsSince(pregnant), proc.m_pregnancyDuration));
                }

                Growup grow = c.GetComponent<Growup>();
                long spawned = zdo.GetLong(ZDOVars.s_spawnTime, 0L);
                if (grow != null && spawned != 0)
                {
                    if (Sb.Length > 0) Sb.Append('\n');
                    Sb.Append(Countdown("Grows up", SecondsSince(spawned), grow.m_growTime));
                }
            }
            return Sb.Length > 0 ? Sb.ToString() : null;
        }

        [HarmonyPatch(typeof(Tameable), nameof(Tameable.GetHoverText))]
        private static class TameablePatch
        {
            private static void Postfix(Tameable __instance, ref string __result)
            {
                if (!Enabled.Value || ZNet.instance == null || (!Taming.Value && !Breeding.Value)) return;
                if (string.IsNullOrEmpty(__result)) return;
                __result = Insert(__result, CreatureLines(__instance, __instance));
            }
        }

        // Young animals with no Tameable component still say how long until they grow up.
        [HarmonyPatch(typeof(Character), nameof(Character.GetHoverText))]
        private static class CharacterPatch
        {
            private static void Postfix(Character __instance, ref string __result)
            {
                if (!On(Breeding)) return;
                if (__instance.GetComponent<Tameable>() != null) return; // handled above
                if (__instance.GetComponent<Growup>() == null) return;
                string lines = CreatureLines(__instance, null);
                if (lines == null) return;
                if (string.IsNullOrEmpty(__result))
                    __result = Localization.instance.Localize(__instance.GetHoverName());
                __result = Insert(__result, lines);
            }
        }

        // ---------- fires ----------

        [HarmonyPatch(typeof(Fireplace), nameof(Fireplace.GetHoverText))]
        private static class FireplacePatch
        {
            private static void Postfix(Fireplace __instance, ref string __result)
            {
                if (!On(Fires) || __instance.m_infiniteFuel || __instance.m_secPerFuel <= 0) return;
                if (EternalFlames.Enabled != null && EternalFlames.Enabled.Value) return;
                if (string.IsNullOrEmpty(__result)) return;
                ZDO zdo = Zdo(__instance);
                if (zdo == null) return;
                float fuel = zdo.GetFloat(ZDOVars.s_fuel, 0f);
                if (fuel <= 0f || !__instance.IsBurning()) return;
                __result = Insert(__result, "Burns for " + FormatTime(fuel * __instance.m_secPerFuel));
            }
        }

        // ---------- regrowing pickables ----------

        [HarmonyPatch(typeof(Pickable), nameof(Pickable.GetHoverText))]
        private static class PickablePatch
        {
            private static void Postfix(Pickable __instance, ref string __result)
            {
                if (!On(Pickables) || __instance.m_respawnTimeMinutes <= 0) return;
                if (!PickablePicked(__instance) || __instance.GetEnabled == 0) return;
                ZDO zdo = Zdo(__instance);
                if (zdo == null) return;
                long picked = zdo.GetLong(ZDOVars.s_pickedTime, 0L);
                if (picked <= 1) return;
                double total = __instance.m_respawnTimeMinutes * 60.0;
                double since = SecondsSince(picked);
                if (string.IsNullOrEmpty(__result))
                    __result = Localization.instance.Localize(__instance.GetHoverName());
                __result = Insert(__result, Countdown("Regrows", since, total));
            }
        }

        // ---------- tree stumps ----------

        // The countdown belongs to the RegrowTrees feature. It is looked up by name, so this feature
        // also builds and runs without it; then stumps simply show no time.
        private static ConfigEntry<bool> regrowEnabled;
        private static ConfigEntry<float> stumpDays;
        private static ConfigEntry<float> saplingDays;
        private static Func<string, GameObject> regrowSaplingFor;
        private static Func<string, bool> regrowTreeAllowed;
        private static Func<GameObject, bool> regrowIsBlocked;
        private static Func<Vector3, bool> regrowPlayerInTheWay;
        private static Func<double> regrowDaySeconds;

        private static bool FindRegrowTrees(ConfigFile config)
        {
            Type regrow = typeof(Timers).Assembly.GetType("TheGodsForgotten.RegrowTrees");
            if (regrow == null) return false;
            const string section = "RegrowTrees";
            if (!config.TryGetEntry(section, "Enabled", out regrowEnabled) ||
                !config.TryGetEntry(section, "StumpDays", out stumpDays) ||
                !config.TryGetEntry(section, "SaplingDays", out saplingDays))
            {
                Plugin.Log.LogWarning("Timers: RegrowTrees did not start, so tree stumps show no time.");
                return false;
            }
            regrowSaplingFor = AccessTools.MethodDelegate<Func<string, GameObject>>(AccessTools.Method(regrow, "SaplingFor"));
            regrowTreeAllowed = AccessTools.MethodDelegate<Func<string, bool>>(AccessTools.Method(regrow, "TreeAllowed"));
            regrowIsBlocked = AccessTools.MethodDelegate<Func<GameObject, bool>>(AccessTools.Method(regrow, "IsBlocked"));
            regrowPlayerInTheWay = AccessTools.MethodDelegate<Func<Vector3, bool>>(AccessTools.Method(regrow, "PlayerInTheWay"));
            regrowDaySeconds = AccessTools.MethodDelegate<Func<double>>(AccessTools.Method(regrow, "DaySeconds"));
            return true;
        }

        // Looking for building pieces around a stump goes through all of them, so the answer is kept
        // for two seconds, like the beehive's.
        private static int stumpChecked;
        private static float stumpNextCheck;
        private static bool stumpBlocked;

        private static bool StumpBlocked(GameObject stump, bool hasSapling)
        {
            int id = stump.GetInstanceID();
            if (id != stumpChecked || Time.time >= stumpNextCheck)
            {
                stumpChecked = id;
                stumpNextCheck = Time.time + 2f;
                stumpBlocked = regrowIsBlocked(stump) || (!hasSapling && regrowPlayerInTheWay(stump.transform.position));
            }
            return stumpBlocked;
        }

        // A stump's name comes from the game's plain HoverText component, which many other objects
        // have too. Only stumps carry RegrowTrees' notes, so the rest are left alone.
        [HarmonyPatch(typeof(HoverText), nameof(HoverText.GetHoverText))]
        private static class StumpPatch
        {
            private static void Postfix(HoverText __instance, ref string __result)
            {
                if (!On(TreeStumps) || !regrowEnabled.Value || ZNetScene.instance == null) return;
                ZDO zdo = Zdo(__instance);
                if (zdo == null) return;
                string tree = zdo.GetString("TGF_RegrowTree", "");
                long cut = zdo.GetLong("TGF_RegrowCut", 0L);
                if (tree.Length == 0 || cut == 0L) return;
                if (!regrowTreeAllowed(tree) || ZNetScene.instance.GetPrefab(tree) == null) return;

                bool hasSapling = regrowSaplingFor(tree) != null;
                float days = hasSapling ? stumpDays.Value : stumpDays.Value + saplingDays.Value;
                // Each stump gets its own random speed a few seconds after the tree falls. Until then
                // the time is a rough one.
                float factor = zdo.GetFloat("TGF_RegrowFactor", 0f);
                double total = days * regrowDaySeconds() * (factor > 0f ? factor : 1f);
                double since = ZNet.instance.GetTimeSeconds() - cut;

                string what = hasSapling ? "Sapling" : "Grows back";
                string line;
                if (since >= total && StumpBlocked(__instance.gameObject, hasSapling)) line = "Waiting for free space";
                else if (since < total && factor <= 0f) line = what + " in ~" + FormatTime(total - since);
                else line = Countdown(what, since, total);
                __result = Insert(__result, line);
            }
        }
    }
}
