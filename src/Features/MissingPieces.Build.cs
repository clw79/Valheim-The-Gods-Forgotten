using System;
using System.Collections.Generic;
using System.Reflection;
using TMPro;
using UnityEngine;

namespace TheGodsForgotten
{
    // Taking the 21 pieces out of the asset bundle and making them ready for the game.
    //
    // The bundle doesn't hold the game's own materials, sounds and dust clouds. In their place are empty stand-ins, called
    // JVLmock_ and then the name of the real one: JVLmock_woodwall stands for the game's material "woodwall". Jotunn swaps
    // those in the original mod; here we look at the game's own pieces, note what they use by name, and swap them ourselves.
    internal static partial class MissingPieces
    {
        private const string Drawer = "piece_chest_wooden_drawer";
        private const int DrawerColumns = 6;
        private const string StandIn = "JVLmock_";

        // What the game's own pieces use, by name.
        private class Supplies
        {
            internal readonly Dictionary<string, Material> Materials = new Dictionary<string, Material>();
            internal readonly Dictionary<string, GameObject> Effects = new Dictionary<string, GameObject>();
            internal readonly Dictionary<string, Sprite> Pictures = new Dictionary<string, Sprite>();
            internal readonly HashSet<string> Missing = new HashSet<string>();
            internal CraftingStation Workbench, Stonecutter;
            internal Sign Sign;
        }

        private static void BuildAll(ZNetScene scene)
        {
            byte[] data = Util.ReadAsset("missing_pieces");
            if (data == null) throw new Exception("missing_pieces is missing from the mod");
            AssetBundle bundle = AssetBundle.LoadFromMemory(data);
            if (bundle == null) throw new Exception("missing_pieces can't be read by this version of the game");
            try
            {
                // The pieces are kept under a switched-off object, so the game doesn't start them as if they were placed.
                var holder = new GameObject("TheGodsForgotten_MissingPieces");
                holder.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(holder);
                Supplies supplies = LookAround(scene);
                int made = 0;
                foreach (Entry e in All)
                {
                    try
                    {
                        e.Prefab = Build(e, bundle, holder.transform, supplies);
                        made++;
                    }
                    catch (Exception ex) { Plugin.Log.LogError("MissingPieces: making " + e.Name + " failed.\n" + ex); }
                }
                Plugin.Log.LogInfo("MissingPieces: " + made + " of " + All.Count + " pieces are ready.");
                if (supplies.Missing.Count > 0)
                    Plugin.Log.LogWarning("MissingPieces: not found in this version of the game: " +
                        string.Join(", ", new List<string>(supplies.Missing).ToArray()));
            }
            finally { bundle.Unload(false); }   // closes the file, but keeps the shapes and icons we use
        }

        // The game deletes saved objects it doesn't know. So if a piece could not be made, for example after a game update,
        // the closest piece of the game's own takes its name. It is not on the hammer. It is meant to keep what you built, and
        // what is in the drawers, until the mod is fixed. A safety net, not tested in game: a backup of the world is better.
        private static void MakeSpares(ZNetScene scene)
        {
            GameObject holder = null;
            foreach (Entry e in All)
            {
                if (e.Prefab != null) continue;
                try
                {
                    // Some of ours come after another one of ours, so follow the row back to one of the game's.
                    string like = e.After;
                    for (Entry before; (before = All.Find(x => x.Name == like)) != null;) like = before.After;
                    GameObject own = scene.m_prefabs.Find(p => p != null && p.name == like);
                    if (own == null) throw new Exception(like + " was not found");
                    if (holder == null)
                    {
                        holder = new GameObject("TheGodsForgotten_MissingPieces_Spares");
                        holder.SetActive(false);
                        UnityEngine.Object.DontDestroyOnLoad(holder);
                    }
                    GameObject spare = UnityEngine.Object.Instantiate(own, holder.transform, false);
                    spare.name = e.Name;
                    // Another shape may carry less, so a spare doesn't fall down or rot while it waits.
                    WearNTear wear = spare.GetComponent<WearNTear>();
                    if (wear != null) wear.m_noSupportWear = wear.m_noRoofWear = false;   // in the game, true means that it does
                    // The same slots as the drawer, whatever size the game's chest has, or things could fall outside it.
                    Container chest = spare.GetComponent<Container>();
                    if (chest != null)
                    {
                        chest.m_width = DrawerColumns;
                        chest.m_height = DrawerRows.Value;
                    }
                    e.Spare = true;
                    e.Prefab = spare;
                    Plugin.Log.LogWarning("MissingPieces: " + like + " stands in for " + e.Name + ", so that the game doesn't delete the ones in your world. Go back to a backup or the version before rather than play on.");
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError("MissingPieces: nothing can stand in for " + e.Name + ". Don't play a world that has it.\n" + ex);
                }
            }
        }

        // ---------------------------------------------------------------- what the game has

        private static Supplies LookAround(ZNetScene scene)
        {
            var s = new Supplies();
            foreach (GameObject go in scene.m_prefabs)
            {
                if (go == null) continue;
                Piece piece = go.GetComponent<Piece>();
                if (piece == null || go.name.StartsWith("TGF_", StringComparison.Ordinal)) continue;
                if (go.name == "piece_workbench") s.Workbench = go.GetComponent<CraftingStation>();
                else if (go.name == "piece_stonecutter") s.Stonecutter = go.GetComponent<CraftingStation>();
                else if (go.name == "sign") s.Sign = go.GetComponent<Sign>();

                Note(s.Pictures, piece.m_icon);
                Note(s.Effects, piece.m_placeEffect);
                foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
                    foreach (Material m in r.sharedMaterials) Note(s.Materials, m);
                WearNTear wear = go.GetComponent<WearNTear>();
                if (wear != null)
                {
                    Note(s.Effects, wear.m_destroyedEffect);
                    Note(s.Effects, wear.m_hitEffect);
                    Note(s.Effects, wear.m_switchEffect);
                }
                Container chest = go.GetComponent<Container>();
                if (chest != null)
                {
                    Note(s.Pictures, chest.m_bkg);
                    Note(s.Effects, chest.m_openEffects);
                    Note(s.Effects, chest.m_closeEffects);
                }
            }
            // Effects no piece uses by itself.
            foreach (GameObject go in scene.m_prefabs) Note(s.Effects, go);
            foreach (GameObject go in scene.m_nonNetViewPrefabs) Note(s.Effects, go);
            return s;
        }

        private static void Note<T>(Dictionary<string, T> list, T thing) where T : UnityEngine.Object
        {
            if (thing == null) return;
            string name = thing.name.Replace("(Instance)", "").Trim();
            if (name.Length > 0 && !list.ContainsKey(name)) list[name] = thing;
        }

        private static void Note(Dictionary<string, GameObject> list, EffectList effects)
        {
            if (effects == null || effects.m_effectPrefabs == null) return;
            foreach (EffectList.EffectData e in effects.m_effectPrefabs) if (e != null) Note(list, e.m_prefab);
        }

        // The real thing for a stand-in. Anything else comes back as it is. Null when the game doesn't have it.
        private static T Real<T>(Supplies s, Dictionary<string, T> list, T thing) where T : UnityEngine.Object
        {
            if (thing == null || !thing.name.StartsWith(StandIn, StringComparison.Ordinal)) return thing;
            string name = thing.name.Substring(StandIn.Length).Trim();
            T real;
            if (list.TryGetValue(name, out real)) return real;
            s.Missing.Add(name);
            return null;
        }

        // ---------------------------------------------------------------- one piece

        private static GameObject Build(Entry e, AssetBundle bundle, Transform holder, Supplies s)
        {
            var source = bundle.LoadAsset<GameObject>(e.Name);
            if (source == null) throw new Exception("it is not in the bundle");
            CraftingStation station = e.Stone ? s.Stonecutter : s.Workbench;
            if (station == null) throw new Exception("the game's crafting station was not found");

            GameObject go = UnityEngine.Object.Instantiate(source, holder, false);
            go.name = e.Name;
            DropForeignParts(go);
            if (e.Name == Drawer) go = RebuildDrawer(go, holder, s);

            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
            {
                Material[] materials = r.sharedMaterials;
                for (int i = 0; i < materials.Length; i++) materials[i] = Real(s, s.Materials, materials[i]) ?? Spare(e, s);
                r.sharedMaterials = materials;
            }

            WearNTear wear = go.GetComponent<WearNTear>();
            SwapEffects(s, wear.m_destroyedEffect);
            SwapEffects(s, wear.m_hitEffect);
            SwapEffects(s, wear.m_switchEffect);
            FixLooks(go, wear);

            Piece piece = go.GetComponent<Piece>();
            SwapEffects(s, piece.m_placeEffect);
            piece.m_name = e.Word;
            piece.m_description = e.Word + "_description";
            piece.m_category = e.Tab;
            piece.m_usage = e.Tags;
            piece.m_craftingStation = station;
            piece.m_icon = Real(s, s.Pictures, piece.m_icon) ?? piece.m_icon;   // the stand-in is a small copy of the icon
            return go;
        }

        // Better a slightly wrong plank than an empty stand-in, if an update renames a material.
        private static Material Spare(Entry e, Supplies s)
        {
            Material m;
            if (s.Materials.TryGetValue(e.Stone ? "stone_mat" : "woodwall", out m)) return m;
            throw new Exception("the game's wood or stone material was not found");
        }

        private static void SwapEffects(Supplies s, EffectList effects)
        {
            var list = new List<EffectList.EffectData>();
            foreach (EffectList.EffectData e in effects.m_effectPrefabs)
            {
                e.m_prefab = Real(s, s.Effects, e.m_prefab);
                if (e.m_prefab != null) list.Add(e);
            }
            effects.m_effectPrefabs = list.ToArray();
        }

        // A piece has a new, a worn and a broken look, and the game shows one of them. In the bundle one piece has no look
        // filled in and another has all of them off, so its preview would be invisible while you place it. Set them all the same way.
        private static void FixLooks(GameObject go, WearNTear wear)
        {
            if (wear.m_new == null)
            {
                Transform look = go.transform.Find("New"), worn = go.transform.Find("Worn"), broken = go.transform.Find("Broken");
                if (look == null) throw new Exception("its model was not found");
                wear.m_new = look.gameObject;
                wear.m_worn = (worn ?? look).gameObject;
                wear.m_broken = (broken ?? worn ?? look).gameObject;
            }
            wear.m_worn.SetActive(false);
            wear.m_broken.SetActive(false);
            wear.m_new.SetActive(true);

            // Some looks hold the same planks twice: as one shape, and as loose planks for when it breaks. Show only the first.
            foreach (GameObject look in new[] { wear.m_new, wear.m_worn, wear.m_broken })
            {
                bool whole = false;
                foreach (Transform t in look.transform) if (t.name.Contains("_Combined Mesh")) whole = true;
                if (!whole) continue;
                foreach (Transform t in look.transform) if (t.name == "high") t.gameObject.SetActive(false);
            }
        }

        // ---------------------------------------------------------------- parts the game can't use

        // Two pieces, the ladder and the narrow stair, carry a leftover part of the tool that made their shape (SimpleMeshCombine). The game has no use for
        // it, and would warn about it each time you build one. A part that can't be found can't be taken off either, so the
        // object it is on is made again without it.
        private static void DropForeignParts(GameObject root)
        {
            WearNTear wear = root.GetComponent<WearNTear>();
            foreach (Transform old in root.GetComponentsInChildren<Transform>(true))
            {
                if (old == root.transform) continue;
                Component[] parts = old.GetComponents<Component>();
                if (Array.TrueForAll(parts, c => c != null && c.GetType().Name != "SimpleMeshCombine")) continue;

                var fresh = new GameObject(old.name) { layer = old.gameObject.layer, tag = old.tag };
                fresh.SetActive(old.gameObject.activeSelf);
                Transform t = fresh.transform;
                t.SetParent(old.parent, false);
                t.localPosition = old.localPosition;
                t.localRotation = old.localRotation;
                t.localScale = old.localScale;
                t.SetSiblingIndex(old.GetSiblingIndex());
                while (old.childCount > 0) old.GetChild(0).SetParent(t, false);

                GameObject[] breaking = wear.m_fragmentRoots;
                for (int i = 0; breaking != null && i < breaking.Length; i++)
                    if (breaking[i] == old.gameObject) breaking[i] = fresh;
                UnityEngine.Object.DestroyImmediate(old.gameObject);
            }
        }

        // The drawer carries a part from the original mod's own code, which we don't have. So the drawer itself is made again,
        // with our part for using it (MissingPiecesDrawer), and it gets everything else from the old one.
        private static GameObject RebuildDrawer(GameObject old, Transform holder, Supplies s)
        {
            var go = new GameObject(old.name) { layer = old.layer, tag = old.tag };
            go.transform.SetParent(holder, false);
            while (old.transform.childCount > 0) old.transform.GetChild(0).SetParent(go.transform, false);

            CopyPart<ZNetView>(old, go);
            CopyPart<Piece>(old, go);
            CopyPart<WearNTear>(old, go);
            go.AddComponent<MissingPiecesDrawer>();     // before the chest and the sign, so the game asks this one
            Container chest = CopyPart<Container>(old, go);
            chest.m_width = DrawerColumns;
            chest.m_height = DrawerRows.Value;
            chest.m_bkg = Real(s, s.Pictures, chest.m_bkg) ?? chest.m_bkg;
            SwapEffects(s, chest.m_openEffects);
            SwapEffects(s, chest.m_closeEffects);

            // The text on the front: a copy of the writing on the game's own sign.
            TextMeshProUGUI text = null;
            foreach (Transform t in go.GetComponentsInChildren<Transform>(true))
            {
                if (t.name != StandIn + "sign__Canvas") continue;
                Transform canvas = s.Sign != null ? s.Sign.transform.Find("Canvas") : null;
                if (canvas != null)
                {
                    Transform copy = UnityEngine.Object.Instantiate(canvas.gameObject, t.parent, false).transform;
                    copy.name = "Canvas";
                    copy.position = t.position;
                    copy.rotation = t.rotation;
                    copy.localScale = t.localScale;
                    text = copy.GetComponentInChildren<TextMeshProUGUI>(true);
                }
                UnityEngine.Object.DestroyImmediate(t.gameObject);
                break;
            }
            // Without the writing it is still a good drawer.
            if (text != null) CopyPart<Sign>(old, go).m_textWidget = text;
            else s.Missing.Add("the writing on a sign");

            UnityEngine.Object.DestroyImmediate(old);
            return go;
        }

        // Adds the same part to another object, with the same settings.
        private static T CopyPart<T>(GameObject from, GameObject to) where T : Component
        {
            T a = from.GetComponent<T>();
            if (a == null) throw new Exception("it has no " + typeof(T).Name);
            T b = to.AddComponent<T>();
            foreach (FieldInfo f in typeof(T).GetFields(BindingFlags.Instance | BindingFlags.Public)) f.SetValue(b, f.GetValue(a));
            return b;
        }
    }
}
