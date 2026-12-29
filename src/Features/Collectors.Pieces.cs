using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Collectors, part 3: the four machines you build.
    //
    // Each starts as a copy of the game's wood chest ("piece_chest_wood"), which already saves in the world, takes damage
    // and has build sounds. Its look and its Container script (the chest part) come off, and our model and script go on.
    //
    // A world saves the names (TGF_GuckCollector and so on) and not the models, so the finished models can replace the
    // stand-ins later and everything already built changes with them.
    internal static partial class Collectors
    {
        private const string BasePiece = "piece_chest_wood";
        private static bool _made, _failed;

        private static void Build(ZNetScene scene)
        {
            if (_made || _failed) return;
            GameObject chest = scene.m_prefabs.Find(p => p != null && p.name == BasePiece);
            if (chest == null)
            {
                Plugin.Log.LogWarning("Collectors: " + BasePiece + " not found, so the machines can't be made.");
                return;
            }

            // Copies are kept under a switched-off object, so the game doesn't start them as if they were placed.
            var holder = new GameObject("TheGodsForgotten_Collectors");
            holder.SetActive(false);
            UnityEngine.Object.DontDestroyOnLoad(holder);
            try
            {
                Material baseMaterial = PieceMaterial(chest);
                foreach (Kind k in Kinds)
                {
                    GameObject go = UnityEngine.Object.Instantiate(chest, holder.transform, false);
                    go.name = k.Prefab;
                    // Keep the three scripts we need, remove the look and everything else.
                    for (int i = go.transform.childCount - 1; i >= 0; i--)
                        UnityEngine.Object.DestroyImmediate(go.transform.GetChild(i).gameObject);
                    foreach (Component c in go.GetComponents<Component>())
                        if (!(c is Transform) && !(c is ZNetView) && !(c is Piece) && !(c is WearNTear))
                            UnityEngine.Object.DestroyImmediate(c);

                    CollectorBox box = go.AddComponent<CollectorBox>();
                    box.KindId = k.Id;
                    SetUpWear(go.GetComponent<WearNTear>(), MakeModel(k, box, baseMaterial));
                    SetUpPiece(k, go.GetComponent<Piece>());
                    k.Made = go;
                }
                _made = true;
            }
            catch (Exception ex)
            {
                _failed = true;
                foreach (Kind k in Kinds) k.Made = null;
                UnityEngine.Object.DestroyImmediate(holder);
                Plugin.Log.LogError("Collectors: making the machines failed.\n" + ex);
            }
        }

        // The game swaps between a new, worn and broken look as a piece takes damage. We have one look for all three.
        private static void SetUpWear(WearNTear wear, GameObject model)
        {
            wear.m_new = wear.m_worn = wear.m_broken = model;
            wear.m_wet = null;
            wear.m_snow = wear.m_snowWorn = wear.m_snowBroken = null;
            wear.m_fragmentRoots = new GameObject[0];
            wear.m_nonSolidRenderers = new List<Renderer>();
        }

        // The workbench rule comes with the chest.
        private static void SetUpPiece(Kind k, Piece piece)
        {
            piece.m_name = k.Name;
            piece.m_description = k.Description;
            Sprite icon = Util.LoadSprite("Collector_" + k.Id + "_icon.png");
            if (icon != null) piece.m_icon = icon;
            piece.m_category = Piece.PieceCategory.Crafting;
            piece.m_usage = Piece.UsageTagFlags.Crafting;
            piece.m_comfort = 0;
            piece.m_comfortObject = null;
        }

        // ---------------------------------------------------------------- the hammer

        // Runs whenever the game's lists are (re)made, and when a switch or a recipe changes.
        private static void UpdateHammer()
        {
            ObjectDB db = ObjectDB.instance;
            if (!_made || db == null || db.m_items == null || db.m_items.Count == 0) return;
            GameObject hammer = db.GetItemPrefab("Hammer");
            ItemDrop drop = hammer != null ? hammer.GetComponent<ItemDrop>() : null;
            PieceTable table = drop != null ? drop.m_itemData.m_shared.m_buildPieces : null;
            foreach (Kind k in Kinds)
            {
                // Also when the feature is off: taking a machine down gives back what is in this list.
                Piece piece = k.Made.GetComponent<Piece>();
                piece.m_resources = ParseRecipe(db, k);
                piece.m_enabled = IsOn(k);
                if (table == null) continue;
                if (!IsOn(k)) table.m_pieces.Remove(k.Made);
                else if (!table.m_pieces.Contains(k.Made)) table.m_pieces.Add(k.Made);
            }
        }

        private static Piece.Requirement[] ParseRecipe(ObjectDB db, Kind k)
        {
            var list = new List<Piece.Requirement>();
            foreach (string part in (k.Recipe.Value ?? "").Split(','))
            {
                if (part.Trim().Length == 0) continue;
                string[] kv = part.Split(':');
                int amount = 0;
                GameObject item = kv.Length == 2 && int.TryParse(kv[1].Trim(), out amount) ? db.GetItemPrefab(kv[0].Trim()) : null;
                ItemDrop drop = item != null ? item.GetComponent<ItemDrop>() : null;
                if (drop == null || amount <= 0)
                {
                    Plugin.Log.LogWarning("Collectors: '" + part.Trim() + "' in the " + k.Name + "'s Recipe is not an item and amount, left out.");
                    continue;
                }
                // The same item listed twice is added up: the game checks each row by itself, so two rows could pass with too little.
                Piece.Requirement same = list.Find(r => r.m_resItem == drop);
                if (same != null) same.m_amount += amount;
                else list.Add(new Piece.Requirement { m_resItem = drop, m_amount = amount, m_recover = true });
            }
            return list.ToArray();
        }

        // ---------------------------------------------------------------- where it may stand

        private static string _whyNot;   // why the machine in your hand can't be placed here, or null

        [HarmonyPatch]
        private static class PiecePatches
        {
            private static readonly MethodInfo UpdateKnownRecipes = AccessTools.Method(typeof(Player), "UpdateKnownRecipesList");
            private static readonly MethodInfo SetGhostValid = AccessTools.Method(typeof(Player), "SetPlacementGhostValid");
            private static readonly AccessTools.FieldRef<Player, GameObject> Ghost =
                AccessTools.FieldRefAccess<Player, GameObject>("m_placementGhost");
            private static readonly FieldInfo Status = AccessTools.Field(typeof(Player), "m_placementStatus");
            private static readonly object Valid = Enum.Parse(Status.FieldType, "Valid");
            private static readonly object Invalid = Enum.Parse(Status.FieldType, "Invalid");

            // Before the game indexes its objects by name, so ours are indexed with them. Also when the feature is off: the
            // game deletes saved objects it doesn't know, and that would delete your machines and what is in them.
            [HarmonyPatch(typeof(ZNetScene), "Awake")]
            [HarmonyPrefix]
            private static void SceneStart(ZNetScene __instance)
            {
                Build(__instance);
                if (!_made) return;
                foreach (Kind k in Kinds)
                    if (!__instance.m_prefabs.Contains(k.Made)) __instance.m_prefabs.Add(k.Made);
            }

            [HarmonyPatch(typeof(ZNetScene), "Awake")]
            [HarmonyPostfix]
            private static void SceneReady() { UpdateHammer(); }

            [HarmonyPatch(typeof(ObjectDB), "Awake")]
            [HarmonyPostfix]
            private static void ItemsReady() { UpdateHammer(); }

            [HarmonyPatch(typeof(ObjectDB), nameof(ObjectDB.CopyOtherDB))]
            [HarmonyPostfix]
            private static void ItemsCopied() { UpdateHammer(); }

            // The game only looks for newly unlocked pieces when you pick something up, so look once on arrival.
            [HarmonyPatch(typeof(Player), "OnSpawned")]
            [HarmonyPostfix]
            private static void Spawned(Player __instance)
            {
                if (__instance != Player.m_localPlayer || !Enabled.Value) return;
                UpdateHammer();
                UpdateKnownRecipes.Invoke(__instance, null);
            }

            // The game moves the see-through piece (the "ghost") every frame and decides whether it may stand there. When
            // it says yes to one of ours, we also ask for a source. A no turns it red, like any other spot you can't use.
            [HarmonyPatch(typeof(Player), "UpdatePlacementGhost")]
            [HarmonyPostfix]
            private static void NeedsSource(Player __instance)
            {
                _whyNot = null;
                GameObject ghost = Ghost(__instance);
                CollectorBox box = ghost != null ? ghost.GetComponent<CollectorBox>() : null;
                if (box == null || !ghost.activeSelf) return;
                string why = box.WhyNotHere();
                if (why == null || !Status.GetValue(__instance).Equals(Valid)) return;
                _whyNot = why;
                Status.SetValue(__instance, Invalid);
                SetGhostValid.Invoke(__instance, new object[] { false });
            }

            // The game then says "Invalid placement". Say what is missing instead.
            [HarmonyPatch(typeof(Player), nameof(Player.TryPlacePiece))]
            [HarmonyPostfix]
            private static void SayWhy(Player __instance, bool __result)
            {
                if (!__result && _whyNot != null) __instance.Message(MessageHud.MessageType.Center, _whyNot);
            }
        }
    }
}
