using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Shared station upgrades, part 2: the six things you build.
    //
    // Each starts as a copy of a workbench upgrade (the chopping block), which already saves in the world, takes damage and
    // has build sounds. We take off its look and its StationExtension script and put our own model and script on.
    //
    // A world saves the names (TGF_UpgradeAnvil and so on) and not the models, so the finished models can replace the
    // stand-ins later and everything already built changes with them. Never change the names.
    internal static partial class StationUpgrades
    {
        private const string BaseUpgrade = "piece_workbench_ext1";
        private const string Workbench = "piece_workbench";

        internal class SharedUpgrade
        {
            public string Id, Name, WithArticle, DefaultCost;
            public ReforgingStation.Age Age;      // the age it opens
            public Bounds[] Boxes;                // what you walk into
            public ConfigEntry<string> Cost;
            public GameObject Made;
            public string Prefab { get { return "TGF_Upgrade" + Id; } }
        }

        // Lowest age first, which Opens counts on. Each costs materials of the age it opens, so you can build it as soon
        // as you have the gear it is for.
        internal static readonly SharedUpgrade[] Upgrades =
        {
            New("Anvil", "Anvil", "an Anvil", ReforgingStation.Age.Bronze, "Wood:10,Copper:5,Bronze:5",
                Box(0f, 0.9f, 0.62f, -0.31f, 0.31f)),
            New("ToolStand", "Tool Stand", "a Tool Stand", ReforgingStation.Age.Iron, "FineWood:10,Iron:5,LeatherScraps:5",
                Box(0f, 1.86f, 1.2f, -0.2f, 0f), Box(0f, 0.62f, 1.2f, 0f, 0.3f)),
            New("PolishingStand", "Polishing Stand", "a Polishing Stand", ReforgingStation.Age.Silver, "FineWood:10,Stone:10,Silver:5",
                Box(0f, 0.8f, 1.12f, -0.34f, 0.34f), Box(0.8f, 1.32f, 0.95f, -0.12f, 0.12f)),
            New("QuenchBasin", "Quench Basin", "a Quench Basin", ReforgingStation.Age.BlackMetal, "FineWood:10,Stone:10,BlackMetal:5",
                Box(0f, 0.76f, 1.1f, -0.52f, 0.52f)),
            New("PrecisionStand", "Precision Stand", "a Precision Stand", ReforgingStation.Age.Mistlands, "BlackMarble:10,YggdrasilWood:10,Eitr:3",
                Box(0f, 0.84f, 1.14f, -0.37f, 0.37f)),
            New("HeatStation", "Flametal Heat Station", "a Flametal Heat Station", ReforgingStation.Age.Ashlands, "Grausten:15,Blackwood:10,FlametalNew:5",
                Box(0f, 0.8f, 1.2f, -0.5f, 0.48f)),
        };

        private static bool _made, _failed;

        private static SharedUpgrade New(string id, string name, string withArticle, ReforgingStation.Age age, string cost, params Bounds[] boxes)
        {
            return new SharedUpgrade { Id = id, Name = name, WithArticle = withArticle, Age = age, DefaultCost = cost, Boxes = boxes };
        }

        // A box as wide as "width" around the middle, from the bottom height to the top and from the back to the front (metres).
        private static Bounds Box(float bottom, float top, float width, float back, float front)
        {
            return new Bounds(new Vector3(0f, (bottom + top) / 2f, (back + front) / 2f), new Vector3(width, top - bottom, front - back));
        }

        // ---------------------------------------------------------------- the script on a built piece

        // Keeps the list of built pieces, and shows which tables a piece counts for: point at one and it names them and
        // draws the game's own upgrade beam to each. While you're placing a piece the beam shows too.
        internal class SharedPiece : MonoBehaviour, Hoverable
        {
            internal static readonly List<SharedPiece> Built = new List<SharedPiece>();

            // Saved with the prefab copy, because the game makes new pieces by copying ours.
            public string UpgradeId;
            public GameObject Beam;

            private readonly List<GameObject> _beams = new List<GameObject>();
            private bool _placing;
            private float _hideAt;

            private void Awake()
            {
                // The see-through piece in your hand while building has no saved data (ZDO), so it never counts.
                ZNetView view = GetComponent<ZNetView>();
                _placing = view == null || view.GetZDO() == null;
                if (!_placing) Built.Add(this);
            }

            private void OnDestroy()
            {
                Built.Remove(this);
                HideBeams();
            }

            private void OnDisable() { HideBeams(); }

            private void Update()
            {
                if (_placing) ShowBeams(TablesNear(transform.position));
                else if (_beams.Count > 0 && Time.time > _hideAt) HideBeams();
            }

            public string GetHoverName() { return Definition().Name; }

            public float GetHoverOffset() { return 0f; }

            public string GetHoverText()
            {
                SharedUpgrade u = Definition();
                if (!Enabled.Value) return u.Name + "\nSwitched off in the config";
                List<CraftingStation> tables = TablesNear(transform.position);
                ShowBeams(tables);
                _hideAt = Time.time + 1f;
                if (tables.Count == 0) return u.Name + "\n<color=#FF6B66>No Reforging Station or Runic Imbuing Table nearby</color>";
                var names = new List<string>();
                foreach (CraftingStation t in tables) if (!names.Contains(t.m_name)) names.Add(t.m_name);
                return u.Name + "\nOpens " + ReforgingStation.AgeLabel(u.Age).ToLowerInvariant() + " gear at the " + string.Join(" and the ", names.ToArray());
            }

            private SharedUpgrade Definition() { return Array.Find(Upgrades, u => u.Id == UpgradeId); }

            private void ShowBeams(List<CraftingStation> tables)
            {
                if (Beam == null) return;
                while (_beams.Count > tables.Count)
                {
                    Destroy(_beams[_beams.Count - 1]);
                    _beams.RemoveAt(_beams.Count - 1);
                }
                Vector3 from = transform.position + Vector3.up * 0.8f;
                for (int i = 0; i < tables.Count; i++)
                {
                    if (i == _beams.Count) _beams.Add(Instantiate(Beam, from, Quaternion.identity));
                    Vector3 way = tables[i].GetConnectionEffectPoint() - from;
                    if (way.sqrMagnitude < 0.0001f) continue;
                    Transform t = _beams[i].transform;
                    t.position = from;
                    t.rotation = Quaternion.LookRotation(way);
                    t.localScale = new Vector3(1f, 1f, way.magnitude);   // the beam is 1 m long, so this stretches it
                }
            }

            private void HideBeams()
            {
                foreach (GameObject b in _beams) if (b != null) Destroy(b);
                _beams.Clear();
            }
        }

        private static List<CraftingStation> TablesNear(Vector3 point)
        {
            var list = new List<CraftingStation>();
            if (!Enabled.Value) return list;
            CraftingStation.FindStationsInRange(ReforgingStation.StationName, point, Range.Value, list);
            CraftingStation.FindStationsInRange(ImbuingTable.TableName, point, Range.Value, list);
            return list;
        }

        // ---------------------------------------------------------------- making them

        private static void Build(ZNetScene scene)
        {
            if (_made || _failed) return;
            GameObject ext = scene.m_prefabs.Find(p => p != null && p.name == BaseUpgrade);
            GameObject bench = scene.m_prefabs.Find(p => p != null && p.name == Workbench);
            if (ext == null || bench == null)
            {
                Plugin.Log.LogWarning("StationUpgrades: " + (ext == null ? BaseUpgrade : Workbench) + " not found, so the pieces can't be made.");
                return;
            }

            // Copies are kept under a switched-off object, so the game doesn't start them as if they were placed.
            var holder = new GameObject("TheGodsForgotten_StationUpgrades");
            holder.SetActive(false);
            UnityEngine.Object.DontDestroyOnLoad(holder);
            try
            {
                Material baseMaterial = ReforgingStation.PieceMaterial(bench);
                GameObject beam = ext.GetComponent<StationExtension>().m_connectionPrefab;
                foreach (SharedUpgrade u in Upgrades)
                {
                    GameObject go = UnityEngine.Object.Instantiate(ext, holder.transform, false);
                    go.name = u.Prefab;
                    // Keep the three scripts we need, remove the look and everything else.
                    for (int i = go.transform.childCount - 1; i >= 0; i--)
                        UnityEngine.Object.DestroyImmediate(go.transform.GetChild(i).gameObject);
                    foreach (Component c in go.GetComponents<Component>())
                        if (!(c is Transform) && !(c is ZNetView) && !(c is Piece) && !(c is WearNTear))
                            UnityEngine.Object.DestroyImmediate(c);

                    ReforgingStation.SetUpWear(go.GetComponent<WearNTear>(), MakeModel(u, go.transform, baseMaterial));
                    SetUpPiece(u, go.GetComponent<Piece>(), bench.GetComponent<CraftingStation>());
                    SharedPiece script = go.AddComponent<SharedPiece>();
                    script.UpgradeId = u.Id;
                    script.Beam = beam;
                    u.Made = go;
                }
                _made = true;
            }
            catch (Exception ex)
            {
                _failed = true;
                foreach (SharedUpgrade u in Upgrades) u.Made = null;
                UnityEngine.Object.DestroyImmediate(holder);
                Plugin.Log.LogError("StationUpgrades: making the pieces failed.\n" + ex);
            }
        }

        private static void SetUpPiece(SharedUpgrade u, Piece piece, CraftingStation workbench)
        {
            piece.m_name = u.Name;
            piece.m_description = "Opens " + ReforgingStation.AgeLabel(u.Age).ToLowerInvariant() +
                " gear at a Reforging Station and a Runic Imbuing Table close by.";
            piece.m_icon = Util.LoadSprite("Upgrade_" + u.Id + "_icon.png");
            piece.m_category = Piece.PieceCategory.Crafting;
            piece.m_craftingStation = workbench;   // must be built near a workbench
            piece.m_isUpgrade = true;              // the arrow in the build menu
            piece.m_comfort = 0;
            piece.m_comfortObject = null;
        }

        // ---------------------------------------------------------------- the hammer

        // Runs whenever the game's lists are (re)made, and when a setting changes.
        private static void UpdateHammer()
        {
            ObjectDB db = ObjectDB.instance;
            if (!_made || db == null || db.m_items == null || db.m_items.Count == 0) return;
            GameObject hammer = db.GetItemPrefab("Hammer");
            ItemDrop drop = hammer != null ? hammer.GetComponent<ItemDrop>() : null;
            PieceTable table = drop != null ? drop.m_itemData.m_shared.m_buildPieces : null;
            bool on = Enabled.Value && (ReforgingStation.Usable || ImbuingTable.Enabled.Value);   // no use without a table
            foreach (SharedUpgrade u in Upgrades)
            {
                // Also when the feature is off: taking a piece down gives back what is in this list.
                Piece piece = u.Made.GetComponent<Piece>();
                piece.m_resources = ParseCost(db, u);
                piece.m_enabled = on;
                if (table == null) continue;
                if (!on) table.m_pieces.Remove(u.Made);
                else if (!table.m_pieces.Contains(u.Made)) table.m_pieces.Add(u.Made);
            }
        }

        private static Piece.Requirement[] ParseCost(ObjectDB db, SharedUpgrade u)
        {
            var list = new List<Piece.Requirement>();
            foreach (string part in (u.Cost.Value ?? "").Split(','))
            {
                if (part.Trim().Length == 0) continue;
                string[] kv = part.Split(':');
                int amount = 0;
                GameObject item = kv.Length == 2 && int.TryParse(kv[1].Trim(), out amount) ? db.GetItemPrefab(kv[0].Trim()) : null;
                ItemDrop drop = item != null ? item.GetComponent<ItemDrop>() : null;
                if (drop == null || amount <= 0)
                {
                    Plugin.Log.LogWarning("StationUpgrades: '" + part.Trim() + "' in " + u.Cost.Definition.Key + " is not an item and amount, left out.");
                    continue;
                }
                // The same item listed twice is added up: the game checks each row by itself, so two rows could pass with too little.
                Piece.Requirement same = list.Find(r => r.m_resItem == drop);
                if (same != null) same.m_amount += amount;
                else list.Add(new Piece.Requirement { m_resItem = drop, m_amount = amount, m_recover = true });
            }
            return list.ToArray();
        }

        [HarmonyPatch]
        private static class Patches
        {
            private static readonly System.Reflection.MethodInfo UpdateKnownRecipes =
                AccessTools.Method(typeof(Player), "UpdateKnownRecipesList");

            // Before the game indexes its objects by name, so ours are indexed with them.
            [HarmonyPatch(typeof(ZNetScene), "Awake")]
            [HarmonyPrefix]
            private static void SceneStart(ZNetScene __instance)
            {
                Build(__instance);
                if (!_made) return;
                foreach (SharedUpgrade u in Upgrades)
                    if (!__instance.m_prefabs.Contains(u.Made)) __instance.m_prefabs.Add(u.Made);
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
                if (__instance != Player.m_localPlayer) return;
                UpdateHammer();
                UpdateKnownRecipes.Invoke(__instance, null);
            }
        }
    }
}
