using System;
using System.Collections.Generic;
using System.Text;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: leftover crops at abandoned farms.
    //
    // The people who lived at the abandoned farms and villages harvested their fields, but now and then a carrot,
    // turnip or onion survived. Each place with tilled (cultivated) soil gets one roll, the first time it loads:
    // with a small chance, 1 or 2 ripe crops are growing somewhere on its tilled soil. Pick them like your own crops.
    //
    // How the game does it: a place in the world (a "location", like the farm WoodFarm1) is saved as a small
    // LocationProxy object. When you come close, LocationProxy.SpawnLocation builds the place's buildings, fences
    // and ground changes. The ground carries a paint mask (Heightmap.GetPaintMask): red = dirt, green = tilled by
    // a cultivator, blue = paved, and alpha 0 = grass cleared. The abandoned farms' fields are NOT tilled: in game
    // (0.14.0 test) WoodFarm1 had 0 tilled spots, its fenced fields are bare dirt. So in the farm places named in
    // FarmPlaces, dirt counts as field soil too (and grass-cleared ground if a farm has no dirt at all).
    //
    // What we do:
    //  - LocationProxy.SpawnLocation (postfix): put a small helper on the proxy. A few seconds later (once the
    //    ground paint is on) the helper looks for field soil inside the place, on a 1.5 m grid.
    //  - Only the player or server that owns the proxy does this, and it writes "rolled" into the proxy's save
    //    data, so every farm gets exactly one roll, ever, even in multiplayer. Farms in worlds you already
    //    explored get their roll the next time you visit them.
    //  - The crops are the game's own grown crops (Pickable_Carrot, ...), so picking works as usual and a picked
    //    crop is gone for good. Any pickable, also from other mods, can be added in the Crops list.
    [Feature(340)]
    internal static class LeftoverCrops
    {
        private const string Section = "LeftoverCrops";
        private const string RolledKey = "tgf_leftover_crops";   // saved on the farm: 1 = rolled
        private const float GridStep = 1.5f;

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<float> ChancePercent;
        internal static ConfigEntry<int> MinCrops;
        internal static ConfigEntry<int> MaxCrops;
        internal static ConfigEntry<string> Crops;
        internal static ConfigEntry<string> OnlyPlaces;
        internal static ConfigEntry<int> MinTilledSpots;
        internal static ConfigEntry<string> FarmPlaces;

        private static readonly AccessTools.FieldRef<LocationProxy, GameObject> ProxyInstance =
            AccessTools.FieldRefAccess<LocationProxy, GameObject>("m_instance");
        private static readonly AccessTools.FieldRef<LocationProxy, ZNetView> ProxyView =
            AccessTools.FieldRefAccess<LocationProxy, ZNetView>("m_nview");

        private struct CropChoice
        {
            public string Prefab;
            public float Weight;
        }

        private static List<CropChoice> s_crops;
        private static string[] s_onlyPlaces;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Abandoned farms (the FarmPlaces below, and any place with tilled soil) may have a few crops still growing. " +
                "Only the world's host needs this.");
            ChancePercent = config.Bind(Section, "ChancePercent", 8f, new ConfigDescription(
                "Chance, in %, that a farm has anything growing. Each farm rolls once, the first time it loads.",
                new AcceptableValueRange<float>(0f, 100f)));
            MinCrops = config.Bind(Section, "MinCrops", 1, new ConfigDescription(
                "Fewest crops on a farm that has some.", new AcceptableValueRange<int>(1, 20)));
            MaxCrops = config.Bind(Section, "MaxCrops", 2, new ConfigDescription(
                "Most crops on a farm that has some.", new AcceptableValueRange<int>(1, 20)));
            Crops = config.Bind(Section, "Crops", "Pickable_Carrot:1, Pickable_Turnip:1, Pickable_Onion:1",
                "Which crops can grow, as Prefab:weight separated by commas. A higher weight is picked more often. " +
                "Grown crops are Pickable_Carrot, Pickable_Turnip, Pickable_Onion, Pickable_Barley, Pickable_Flax, ...");
            OnlyPlaces = config.Bind(Section, "OnlyPlaces", "",
                "Leave empty for every place with tilled soil. Or list parts of place names, separated by commas " +
                "(for example: WoodFarm, WoodVillage), and only those places get crops. tgf_crops shows a place's name.");
            MinTilledSpots = config.Bind(Section, "MinTilledSpots", 4, new ConfigDescription(
                "How many field spots (tilled soil, or dirt in FarmPlaces; 1.5 m apart) a place needs to count as a farm, so a stray patch of soil doesn't.",
                new AcceptableValueRange<int>(1, 100)));

            FarmPlaces = config.Bind(Section, "FarmPlaces", "WoodFarm, WoodVillage",
                "Parts of place names that are farms. Their fields are bare dirt, not tilled soil, so in these places " +
                "dirt counts as field soil too. Tilled soil counts in every place.");

            ParseConfig();
            FarmPlaces.SettingChanged += (s, e) => ParseConfig();
            Crops.SettingChanged += (s, e) => ParseConfig();
            OnlyPlaces.SettingChanged += (s, e) => ParseConfig();

            Plugin.Harmony.PatchAll(typeof(CommandPatch));
            if (!Enabled.Value) return;
            Plugin.Harmony.PatchAll(typeof(Patches));
        }

        private static void ParseConfig()
        {
            var list = new List<CropChoice>();
            foreach (string part in Crops.Value.Split(','))
            {
                string p = part.Trim();
                if (p.Length == 0) continue;
                float weight = 1f;
                int colon = p.IndexOf(':');
                if (colon >= 0)
                {
                    float.TryParse(p.Substring(colon + 1).Trim(), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out weight);
                    p = p.Substring(0, colon).Trim();
                }
                if (p.Length > 0 && weight > 0f) list.Add(new CropChoice { Prefab = p, Weight = weight });
            }
            s_crops = list;

            var places = new List<string>();
            foreach (string part in OnlyPlaces.Value.Split(','))
                if (part.Trim().Length > 0) places.Add(part.Trim());
            s_onlyPlaces = places.ToArray();

            var farms = new List<string>();
            foreach (string part in FarmPlaces.Value.Split(','))
                if (part.Trim().Length > 0) farms.Add(part.Trim());
            s_farmPlaces = farms.ToArray();
        }

        private static string[] s_farmPlaces;

        private static bool IsFarmPlace(string name)
        {
            if (s_farmPlaces == null) return false;
            foreach (string part in s_farmPlaces)
                if (name.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        // The place's prefab name, like "WoodFarm1" (the built copy is called "WoodFarm1(Clone)").
        private static string PlaceName(GameObject instance)
        {
            string n = instance.name;
            int i = n.IndexOf("(Clone)", StringComparison.Ordinal);
            return i >= 0 ? n.Substring(0, i) : n;
        }

        private static bool PlaceAllowed(string name)
        {
            if (s_onlyPlaces == null || s_onlyPlaces.Length == 0) return true;
            foreach (string part in s_onlyPlaces)
                if (name.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        // What the ground inside a place looks like, sampled on a 1.5 m grid. Points under a roof, floor or
        // anything else solid (like inside a house) are left out, crops grow in the open.
        private class SoilSurvey
        {
            public readonly List<Vector3> Tilled = new List<Vector3>();
            public readonly List<Vector3> Dirt = new List<Vector3>();
            public readonly List<Vector3> Cleared = new List<Vector3>();
            public int Paved;
            public int Covered;

            // The spots crops may grow on in this place.
            public List<Vector3> FieldSoil(bool farmPlace)
            {
                if (!farmPlace) return Tilled;
                var all = new List<Vector3>(Tilled);
                all.AddRange(Dirt);
                if (all.Count == 0) all.AddRange(Cleared);
                return all;
            }
        }

        private static SoilSurvey SurveySoil(Vector3 centre, float radius)
        {
            var survey = new SoilSurvey();
            int steps = Mathf.CeilToInt(radius / GridStep);
            for (int x = -steps; x <= steps; x++)
            {
                for (int z = -steps; z <= steps; z++)
                {
                    var p = new Vector3(centre.x + x * GridStep, centre.y, centre.z + z * GridStep);
                    if ((p.x - centre.x) * (p.x - centre.x) + (p.z - centre.z) * (p.z - centre.z) > radius * radius)
                        continue;
                    Heightmap hm = Heightmap.FindHeightmap(p);
                    if (hm == null) continue;
                    Color paint;
                    try
                    {
                        paint = hm.GetPaintMask(p);
                    }
                    catch (Exception)
                    {
                        continue;   // ground not built yet
                    }
                    if (paint.b > 0.5f) { survey.Paved++; continue; }
                    bool tilled = paint.g > 0.5f;
                    bool dirt = !tilled && paint.r > 0.5f;
                    bool cleared = !tilled && !dirt && paint.a < 0.5f;
                    if (!tilled && !dirt && !cleared) continue;
                    if (IsCovered(p)) { survey.Covered++; continue; }
                    if (tilled) survey.Tilled.Add(p);
                    else if (dirt) survey.Dirt.Add(p);
                    else survey.Cleared.Add(p);
                }
            }
            return survey;
        }

        // True when something solid (a floor, roof, rock) is above the ground at this point.
        private static bool IsCovered(Vector3 p)
        {
            ZoneSystem zs = ZoneSystem.instance;
            if (zs == null) return false;
            float ground;
            if (!zs.GetGroundHeight(p, out ground)) return false;
            float solid;
            if (!zs.GetSolidHeight(p, out solid)) return false;
            return solid > ground + 0.3f;
        }

        private static string PickCrop()
        {
            if (s_crops == null || s_crops.Count == 0) return null;
            float total = 0f;
            foreach (CropChoice c in s_crops) total += c.Weight;
            float r = UnityEngine.Random.value * total;
            foreach (CropChoice c in s_crops)
            {
                r -= c.Weight;
                if (r <= 0f) return c.Prefab;
            }
            return s_crops[s_crops.Count - 1].Prefab;
        }

        // Grow some crops on the given tilled spots. Returns how many grew.
        private static int GrowCrops(List<Vector3> soil, string placeName)
        {
            int min = Mathf.Min(MinCrops.Value, MaxCrops.Value);
            int max = Mathf.Max(MinCrops.Value, MaxCrops.Value);
            int want = UnityEngine.Random.Range(min, max + 1);
            var used = new List<Vector3>();
            int grown = 0;
            for (int tries = 0; grown < want && tries < want * 10 && soil.Count > 0; tries++)
            {
                Vector3 p = soil[UnityEngine.Random.Range(0, soil.Count)];
                // a little jitter so crops don't sit on a perfect grid
                p.x += UnityEngine.Random.Range(-0.5f, 0.5f);
                p.z += UnityEngine.Random.Range(-0.5f, 0.5f);
                bool tooClose = false;
                foreach (Vector3 u in used)
                    if ((u - p).sqrMagnitude < 1.5f * 1.5f) { tooClose = true; break; }
                if (tooClose) continue;
                // The spot itself was in the open, but the jitter can push it under the edge of a roof or floor.
                if (IsCovered(p)) continue;

                string prefabName = PickCrop();
                GameObject prefab = prefabName != null && ZNetScene.instance != null
                    ? ZNetScene.instance.GetPrefab(prefabName) : null;
                if (prefab == null)
                {
                    Plugin.Log.LogWarning("LeftoverCrops: no prefab called '" + prefabName + "' (check the Crops setting).");
                    continue;
                }
                p.y = ZoneSystem.instance.GetGroundHeight(p);
                UnityEngine.Object.Instantiate(prefab, p, Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f));
                used.Add(p);
                grown++;
                Plugin.Log.LogInfo("LeftoverCrops: " + prefabName + " growing at " + placeName + " " + p.ToString("F0"));
            }
            return grown;
        }

        // Sits on a farm's proxy for a few seconds, then gives the farm its one roll.
        private class FarmCheck : MonoBehaviour
        {
            internal LocationProxy Proxy;
            private int m_tries;

            private void Start()
            {
                InvokeRepeating("Check", 3f, 3f);
            }

            private void Check()
            {
                m_tries++;
                bool done = TryRoll(Proxy);
                if (done || m_tries >= 4)
                {
                    CancelInvoke();
                    Destroy(this);
                }
            }
        }

        // Returns true when this farm needs no more checks (rolled now or before, not a farm, not ours).
        private static bool TryRoll(LocationProxy proxy)
        {
            if (!Enabled.Value || proxy == null) return true;
            ZNetView nview = ProxyView(proxy);
            GameObject instance = ProxyInstance(proxy);
            if (nview == null || !nview.IsValid() || instance == null) return true;
            if (!nview.IsOwner()) return true;
            ZDO zdo = nview.GetZDO();
            if (zdo.GetInt(RolledKey) != 0) return true;

            string name = PlaceName(instance);
            if (!PlaceAllowed(name)) return true;
            Location location = instance.GetComponent<Location>();
            float radius = location != null ? location.m_exteriorRadius : 20f;

            List<Vector3> soil = SurveySoil(instance.transform.position, radius).FieldSoil(IsFarmPlace(name));
            // No field soil yet: either not a farm, or the ground paint isn't on yet. Try again a bit later,
            // and don't save anything, so a later visit can still check.
            if (soil.Count < MinTilledSpots.Value) return false;

            zdo.Set(RolledKey, 1);
            float roll = UnityEngine.Random.value * 100f;
            if (roll >= ChancePercent.Value)
            {
                Plugin.Log.LogInfo("LeftoverCrops: " + name + " has " + soil.Count + " field spots, nothing survived.");
                return true;
            }
            GrowCrops(soil, name);
            return true;
        }

        [HarmonyPatch]
        private static class Patches
        {
            [HarmonyPatch(typeof(LocationProxy), "SpawnLocation")]
            [HarmonyPostfix]
            private static void AfterPlaceBuilt(LocationProxy __instance, bool __result)
            {
                if (!__result || !Enabled.Value) return;
                ZNetView nview = ProxyView(__instance);
                if (nview == null || !nview.IsValid() || !nview.IsOwner()) return;
                if (nview.GetZDO().GetInt(RolledKey) != 0) return;   // this farm already had its roll
                if (__instance.GetComponent<FarmCheck>() != null) return;
                __instance.gameObject.AddComponent<FarmCheck>().Proxy = __instance;
            }
        }

        [HarmonyPatch]
        private static class CommandPatch
        {
            [HarmonyPatch(typeof(Terminal), "InitTerminal")]
            [HarmonyPostfix]
            private static void AddCommand()
            {
                new Terminal.ConsoleCommand("tgf_crops",
                    "[grow] The Gods Forgotten leftover crops: the place you stand in, its tilled soil and whether it " +
                    "had its roll. 'grow' grows crops there now (cheat).",
                    RunCommand);
            }
        }

        private static void RunCommand(Terminal.ConsoleEventArgs args)
        {
            Terminal t = args.Context;
            Player player = Player.m_localPlayer;
            if (player == null) { t.AddString("LeftoverCrops: no player."); return; }
            Location location = Location.GetLocation(player.transform.position, false);
            if (location == null) { t.AddString("LeftoverCrops: you're not inside a place (location)."); return; }
            LocationProxy proxy = location.GetComponentInParent<LocationProxy>();
            string name = PlaceName(location.gameObject);
            SoilSurvey survey = SurveySoil(location.transform.position, location.m_exteriorRadius);
            bool farm = IsFarmPlace(name);
            List<Vector3> soil = survey.FieldSoil(farm);

            var sb = new StringBuilder();
            sb.Append("LeftoverCrops: ").Append(name).Append(", radius ").Append(location.m_exteriorRadius.ToString("F0"))
              .Append(" m, ").Append(farm ? "farm place" : "not a farm place")
              .Append(", field spots: ").Append(soil.Count).Append(" (need ").Append(MinTilledSpots.Value).Append(")")
              .Append("\n  Ground: tilled ").Append(survey.Tilled.Count).Append(", dirt ").Append(survey.Dirt.Count)
              .Append(", grass cleared ").Append(survey.Cleared.Count).Append(", paved ").Append(survey.Paved)
              .Append(", under a roof ").Append(survey.Covered);
            if (!PlaceAllowed(name)) sb.Append(" (not in OnlyPlaces)");
            ZNetView nview = proxy != null ? ProxyView(proxy) : null;
            if (nview != null && nview.IsValid())
                sb.Append(nview.GetZDO().GetInt(RolledKey) != 0 ? ", already rolled" : ", not rolled yet");

            if (args.Length > 1 && args[1].Equals("grow", StringComparison.OrdinalIgnoreCase))
            {
                if (!global::Console.m_cheat) { t.AddString("tgf_crops grow needs devcommands."); return; }
                if (soil.Count == 0) sb.Append("\n  No field soil here to grow on.");
                else sb.Append("\n  Grew ").Append(GrowCrops(soil, name)).Append(" crop(s).");
            }
            t.AddString(sb.ToString());
        }
    }
}
