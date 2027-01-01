using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Feature: hearths in other sizes. The game's own hearth is about 4 x 3 metres; this adds 4x4, 4x2 and 2x2
    // (or any sizes you list) to the hammer, right after it.
    //
    // How it works:
    //  - Each size is a copy of the game's "hearth", stretched sideways. Being a copy, it already burns wood, keeps you
    //    warm, gives comfort, needs a stonecutter and saves with the world. Flames, smoke, light and the burning
    //    area are made to fit the new size (HearthSizes.Fit.cs).
    //  - The hammer's list of pieces is a PieceTable. We put the copies in it, behind the normal hearth.
    //  - A world saves a placed piece as a number made from its name (TGF_Hearth_2x2). When it loads, the game asks
    //    ZNetScene.GetPrefab(number) for the object to make. If the game doesn't know the number but it is one of our
    //    hearths, we make that size on the spot. So a hearth you placed stays, also after its size is taken off the
    //    list or the feature is switched off, and other players see it whatever their own list says.
    //
    // The idea and the default sizes come from the mod Hearth Sizes by Pechyvo (MIT licence). That one uses the Jotunn
    // library; this one is written without it.
    [Feature(620)]
    internal static partial class HearthSizes
    {
        private const string Section = "HearthSizes";
        private const string DefaultSizes = "4x4:20, 4x2:10, 2x2:5";
        private const string BasePiece = "hearth";
        private const string NamePrefix = "TGF_Hearth_";
        private const string FuelPrefix = "TGF_HearthFuel_";
        private const int MaxSide = 10;
        private const int MaxFuelEffects = 6;
        private const float NormalWidth = 4f;
        private const float NormalDepth = 3f;

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<string> Sizes;
        internal static ConfigEntry<bool> FitFlames;

        private struct Size
        {
            internal int Width, Depth;
            internal string Text { get { return Width + "x" + Depth; } }
        }

        // Every name one of our objects can have, as the game's number for it, and the size it belongs to.
        private static readonly Dictionary<int, Size> KnownNames = new Dictionary<int, Size>();
        // The objects made so far, by the same number. They are kept when you change world.
        private static readonly Dictionary<int, GameObject> Made = new Dictionary<int, GameObject>();
        // The hearths among them, by size ("2x2"). Null means that making it failed, so we don't try again.
        private static readonly Dictionary<string, GameObject> Hearths = new Dictionary<string, GameObject>();
        private static GameObject _holder;

        internal static void Init(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Turn the HearthSizes feature on or off. When on, the hammer can build hearths in more sizes. " +
                "Hearths you already placed stay when this is off.");
            Sizes = config.Bind(Section, "Sizes", DefaultSizes,
                "The extra hearths, as width x depth : stone cost, with commas between them. Whole metres from 1 to " + MaxSide +
                ". The game's own hearth is about 4x3. Taking a size off the list hides it from the hammer; placed ones stay.");
            FitFlames = config.Bind(Section, "FitFlames", true,
                "Make flames, smoke and light bigger or smaller with the hearth. Off keeps them as on a normal hearth. " +
                "Changes here need a restart.");

            for (int w = 1; w <= MaxSide; w++)
                for (int d = 1; d <= MaxSide; d++)
                {
                    var size = new Size { Width = w, Depth = d };
                    KnownNames[(NamePrefix + size.Text).GetStableHashCode()] = size;
                    for (int i = 0; i < MaxFuelEffects; i++) KnownNames[FuelName(size, i).GetStableHashCode()] = size;
                }

            Enabled.SettingChanged += (s, e) => UpdateHammer();
            Sizes.SettingChanged += (s, e) => UpdateHammer();
            Plugin.Harmony.PatchAll(typeof(Patches));
        }

        private static string FuelName(Size size, int index) { return FuelPrefix + size.Text + "_" + index; }

        // ---------------------------------------------------------------- the list in the config

        private static List<KeyValuePair<Size, int>> ReadSizes()
        {
            var list = new List<KeyValuePair<Size, int>>();
            var seen = new HashSet<string>();
            foreach (string part in (Sizes.Value ?? "").Split(','))
            {
                string text = part.Trim();
                if (text.Length == 0) continue;
                string[] kv = text.Split(':');
                string[] sides = kv[0].Split('x', 'X');
                int w = 0, d = 0, stone = 0;
                bool ok = kv.Length == 2 && sides.Length == 2 && int.TryParse(sides[0].Trim(), out w) &&
                          int.TryParse(sides[1].Trim(), out d) && int.TryParse(kv[1].Trim(), out stone) &&
                          w >= 1 && w <= MaxSide && d >= 1 && d <= MaxSide && stone >= 1;
                var size = new Size { Width = w, Depth = d };
                if (!ok || !seen.Add(size.Text))
                {
                    Plugin.Log.LogWarning("HearthSizes: '" + text + "' in Sizes is a double, or not width x depth : stone, left out.");
                    continue;
                }
                list.Add(new KeyValuePair<Size, int>(size, stone));
            }
            return list;
        }

        // ---------------------------------------------------------------- making a size

        private static GameObject GetHearth(ZNetScene scene, Size size)
        {
            GameObject made;
            if (Hearths.TryGetValue(size.Text, out made)) return made;
            GameObject normal = scene.GetPrefab(BasePiece);
            if (normal == null)
            {
                Plugin.Log.LogWarning("HearthSizes: the game's hearth was not found, so no other sizes can be made.");
                return null;
            }

            // Copies are kept under a switched-off object, so the game doesn't start them as if they were placed.
            if (_holder == null)
            {
                _holder = new GameObject("TheGodsForgotten_Hearths");
                _holder.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(_holder);
            }
            GameObject go = null;
            try
            {
                go = UnityEngine.Object.Instantiate(normal, _holder.transform, false);
                go.name = NamePrefix + size.Text;
                Fit(go, size);
                SetUpPiece(go.GetComponent<Piece>(), size);
                Made[go.name.GetStableHashCode()] = go;
            }
            catch (Exception ex)
            {
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
                go = null;
                Plugin.Log.LogError("HearthSizes: making the " + size.Text + " hearth failed.\n" + ex);
            }
            Hearths[size.Text] = go;
            return go;
        }

        private static void SetUpPiece(Piece piece, Size size)
        {
            piece.m_name = piece.m_name + " " + size.Text;   // the game's own word for hearth, in your language
            Sprite icon = SmallerIcon(piece.m_icon, size);
            if (icon != null) piece.m_icon = icon;
            // Until UpdateHammer sets the cost from the config: stone for the floor area, as in the default sizes.
            SetStone(piece, Mathf.Max(1, Mathf.RoundToInt(size.Width * size.Depth * 1.25f)));
        }

        // The cost is a list that the copy shares nothing of with the normal hearth, so this changes only ours.
        private static void SetStone(Piece piece, int amount)
        {
            foreach (Piece.Requirement r in piece.m_resources)
                if (r.m_resItem != null && r.m_resItem.name == "Stone") r.m_amount = amount;
        }

        // ---------------------------------------------------------------- adding them to the hammer

        // Runs when a world starts and when the config changes.
        private static void UpdateHammer()
        {
            ZNetScene scene = ZNetScene.instance;
            ObjectDB db = ObjectDB.instance;
            if (scene == null || db == null || db.m_items == null || db.m_items.Count == 0) return;
            GameObject hammer = db.GetItemPrefab("Hammer");
            ItemDrop drop = hammer != null ? hammer.GetComponent<ItemDrop>() : null;
            PieceTable table = drop != null ? drop.m_itemData.m_shared.m_buildPieces : null;
            if (table == null) return;

            // Hide them all, then show the ones on the list.
            foreach (GameObject go in Hearths.Values)
            {
                if (go == null) continue;
                go.GetComponent<Piece>().m_enabled = false;
                table.m_pieces.Remove(go);
            }
            if (!Enabled.Value) return;
            int at = table.m_pieces.FindIndex(p => p != null && p.name == BasePiece);
            foreach (KeyValuePair<Size, int> entry in ReadSizes())
            {
                GameObject go = GetHearth(scene, entry.Key);
                if (go == null) continue;
                Piece piece = go.GetComponent<Piece>();
                piece.m_enabled = true;
                SetStone(piece, entry.Value);
                if (at >= 0) table.m_pieces.Insert(++at, go);
                else table.m_pieces.Add(go);
            }
        }

        [HarmonyPatch]
        private static class Patches
        {
            private static readonly System.Reflection.MethodInfo UpdateKnownRecipes =
                AccessTools.Method(typeof(Player), "UpdateKnownRecipesList");

            // The game wants to make an object it doesn't know. If it's one of our hearths, hand it over.
            [HarmonyPatch(typeof(ZNetScene), nameof(ZNetScene.GetPrefab), typeof(int))]
            [HarmonyPostfix]
            private static void FindPrefab(ZNetScene __instance, int hash, ref GameObject __result)
            {
                Size size;
                if (__result != null || !KnownNames.TryGetValue(hash, out size)) return;
                GetHearth(__instance, size);
                GameObject made;
                if (Made.TryGetValue(hash, out made)) __result = made;
            }

            // Asked while a world is read, only to warn about objects the game doesn't know.
            [HarmonyPatch(typeof(ZNetScene), nameof(ZNetScene.HasPrefab))]
            [HarmonyPostfix]
            private static void KnowPrefab(int hash, ref bool __result)
            {
                if (!__result && KnownNames.ContainsKey(hash)) __result = true;
            }

            [HarmonyPatch(typeof(ZNetScene), "Awake")]
            [HarmonyPostfix]
            private static void SceneReady() { UpdateHammer(); }

            [HarmonyPatch(typeof(ObjectDB), "Awake")]
            [HarmonyPostfix]
            private static void ItemsReady() { UpdateHammer(); }

            // The game only looks for newly unlocked pieces when you pick something up, so look once on arrival.
            [HarmonyPatch(typeof(Player), "OnSpawned")]
            [HarmonyPostfix]
            private static void Spawned(Player __instance)
            {
                if (__instance != Player.m_localPlayer || !Enabled.Value) return;
                UpdateHammer();
                UpdateKnownRecipes.Invoke(__instance, null);
            }
        }
    }
}
