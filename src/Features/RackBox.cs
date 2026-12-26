using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Racks, part 3: the script on every rack. It shows what is stored and the link lines. The see-through rack you are
    // placing has this script too. That one has no saved data (ZDO), so it only shows lines and never counts as a real rack.
    internal abstract class RackBox : MonoBehaviour
    {
        private static readonly AccessTools.FieldRef<Inventory, int> InventoryWidth = AccessTools.FieldRefAccess<Inventory, int>("m_width");
        private static readonly AccessTools.FieldRef<Inventory, int> InventoryHeight = AccessTools.FieldRefAccess<Inventory, int>("m_height");

        internal abstract Racks.Rack Rack { get; }
        protected abstract Vector3[] Places { get; }        // parts of a bin or shelf: the middle of each floor
        protected abstract int PiecesPerPlace { get; }      // ore lumps or bars in a full one
        protected abstract void Fill(ItemLook look, Vector3 place, int count, System.Random random);

        internal Container Container;
        private ZNetView _view;
        private bool _placed;
        private float _nextLook, _nextLines;

        // This computer may change what is on the rack.
        internal bool Usable { get { return _placed && _view.IsValid() && _view.IsOwner(); } }

        private void Awake() { Join(); }
        private void Start() { Join(); }

        // Counts this as a real rack, once its container has made its inventory. That has normally happened by Awake,
        // before the saved contents are loaded into it. Start is a second chance.
        private void Join()
        {
            if (_placed) return;
            Container = GetComponent<Container>();
            _view = GetComponent<ZNetView>();
            _placed = _view != null && _view.GetZDO() != null && Container != null && Container.GetInventory() != null;
            if (!_placed) return;
            KeepSize();
            Rack.Boxes.Add(this);
            Racks.RackOf[Container.GetInventory()] = Rack;
        }

        private void OnDestroy()
        {
            ShowLines(null);
            if (!_placed) return;
            Rack.Boxes.Remove(this);
            Racks.RackOf.Remove(Container.GetInventory());
        }

        // When the game loads a chest that has become smaller, it throws away what no longer fits. So the biggest size a
        // rack ever had is saved with it, and it never gets smaller than that.
        private void KeepSize()
        {
            ZDO zdo = _view.GetZDO();
            Inventory inventory = Container.GetInventory();
            int width = Mathf.Max(Container.m_width, zdo.GetInt("TGF_RackWidth"));
            int height = Mathf.Max(Container.m_height, zdo.GetInt("TGF_RackHeight"));
            Container.m_width = InventoryWidth(inventory) = width;
            Container.m_height = InventoryHeight(inventory) = height;
            if (!_view.IsOwner()) return;
            zdo.Set("TGF_RackWidth", width);
            zdo.Set("TGF_RackHeight", height);
        }

        private void Update()
        {
            float now = Time.time;
            try
            {
                if (now >= _nextLines)
                {
                    _nextLines = now + 0.2f;
                    ShowLines(LineTargets());
                }
                if (_placed && now >= _nextLook)
                {
                    _nextLook = now + 0.5f;
                    UpdateLook();
                }
            }
            catch (Exception ex) { Racks.Warn("updating a rack", ex); }
        }

        // ---------------------------------------------------------------- link lines

        private readonly List<GameObject> _lines = new List<GameObject>();
        private static GameObject _linePrefab;

        // The stations to draw a line to, or null for no lines. Looks for stations only when lines could show: while
        // placing a rack, or while the player looks at this rack or at a smelter.
        private List<Racks.Station> LineTargets()
        {
            if (!Rack.Works) return null;
            Racks.Station lookedAt = null;
            if (_placed)
            {
                GameObject hover = Player.m_localPlayer != null ? Player.m_localPlayer.GetHoverObject() : null;
                if (hover == null) return null;
                if (!hover.transform.IsChildOf(transform))
                {
                    lookedAt = hover.GetComponentInParent<Racks.Station>();
                    if (lookedAt == null) return null;
                }
            }
            List<Racks.Station> stations = Racks.Linked(Rack, transform.position);
            return lookedAt == null || stations.Contains(lookedAt) ? stations : null;
        }

        private void ShowLines(List<Racks.Station> stations)
        {
            GameObject prefab = stations != null && stations.Count > 0 ? LinePrefab() : null;
            int count = prefab != null ? stations.Count : 0;
            for (int i = _lines.Count - 1; i >= count; i--)
            {
                if (_lines[i] != null) Destroy(_lines[i]);
                _lines.RemoveAt(i);
            }
            Vector3 from = transform.position + Vector3.up * 1.2f;
            for (int i = 0; i < count; i++)
            {
                if (i >= _lines.Count) _lines.Add(Instantiate(prefab));
                Vector3 way = stations[i].transform.position + Vector3.up * 1.2f - from;
                if (way.sqrMagnitude < 0.0001f) continue;
                Transform line = _lines[i].transform;
                line.position = from;
                line.rotation = Quaternion.LookRotation(way);
                line.localScale = new Vector3(1f, 1f, way.magnitude);
            }
        }

        // The glowing line the game draws from a station upgrade (such as the chopping block) to its station.
        private static GameObject LinePrefab()
        {
            if (_linePrefab != null || ZNetScene.instance == null) return _linePrefab;
            foreach (GameObject p in ZNetScene.instance.m_prefabs)
            {
                StationExtension upgrade = p != null ? p.GetComponent<StationExtension>() : null;
                if (upgrade != null && upgrade.m_connectionPrefab != null) return _linePrefab = upgrade.m_connectionPrefab;
            }
            return null;
        }

        // ---------------------------------------------------------------- what you see on it

        // Everything of one kind that is stored.
        internal class Pile
        {
            internal string Name;
            internal GameObject Prefab;
            internal int Amount;
            internal float Stacks;   // 1 = one full slot
        }

        // In the order of the slots, so the rack looks like its window.
        internal static List<Pile> PilesIn(Inventory inventory)
        {
            var items = new List<ItemDrop.ItemData>(inventory.GetAllItems());
            items.Sort((a, b) => (a.m_gridPos.y * 100 + a.m_gridPos.x).CompareTo(b.m_gridPos.y * 100 + b.m_gridPos.x));
            var piles = new List<Pile>();
            foreach (ItemDrop.ItemData item in items)
            {
                string name = item.m_shared.m_name;
                Pile pile = piles.Find(p => p.Name == name);
                if (pile == null) piles.Add(pile = new Pile { Name = name, Prefab = item.m_dropPrefab });
                pile.Amount += item.m_stack;
                pile.Stacks += item.m_stack / (float)Mathf.Max(1, item.m_shared.m_maxStackSize);
            }
            return piles;
        }

        // Divides the rack's places over the piles. A full rack shows every place full, and half full shows half. Every
        // kind gets a place of its own with at least one piece in it. Returns, for each place, which pile (or -1) and how
        // many pieces.
        internal static void Divide(List<float> stacks, int slots, int places, int perPlace, out int[] pileAt, out int[] countAt)
        {
            pileAt = new int[places];
            countAt = new int[places];
            int kinds = Mathf.Min(stacks.Count, places);   // more kinds than places: the last ones aren't shown
            var pieces = new int[kinds];
            var has = new int[kinds];
            for (int k = 0; k < kinds; k++)
            {
                pieces[k] = Mathf.Max(1, Mathf.CeilToInt(stacks[k] / Mathf.Max(1, slots) * places * perPlace - 0.001f));
                has[k] = 1;
            }
            for (int spare = places - kinds; spare > 0; spare--)
            {
                int most = -1, shortBy = 0;
                for (int k = 0; k < kinds; k++)
                    if (pieces[k] - has[k] * perPlace > shortBy) { shortBy = pieces[k] - has[k] * perPlace; most = k; }
                if (most < 0) break;
                has[most]++;
            }
            int at = 0;
            for (int k = 0; k < kinds; k++)
                for (int i = 0; i < has[k]; i++, at++)
                {
                    pileAt[at] = k;
                    countAt[at] = Mathf.Clamp(pieces[k] - i * perPlace, 0, perPlace);
                }
            for (; at < places; at++) pileAt[at] = -1;
        }

        private GameObject _look;
        private string _shown = "";

        // Rebuilds what you see, but only when it would look different.
        private void UpdateLook()
        {
            var piles = new List<Pile>();
            if (Rack.Enabled.Value && Rack.ShowContents.Value && Rack.Piece.Detailed)   // the places only fit the detailed model
                piles = PilesIn(Container.GetInventory()).FindAll(p => p.Prefab != null && !ItemLook.Of(p.Prefab).Empty);
            Inventory inventory = Container.GetInventory();
            int[] pileAt, countAt;
            Divide(piles.ConvertAll(p => p.Stacks), inventory.GetWidth() * inventory.GetHeight(), Places.Length, PiecesPerPlace, out pileAt, out countAt);

            var key = new System.Text.StringBuilder();
            for (int i = 0; i < pileAt.Length; i++)
                if (pileAt[i] >= 0) key.Append(piles[pileAt[i]].Name).Append(countAt[i]).Append(' ');
            if (key.ToString() == _shown) return;
            _shown = key.ToString();

            if (_look != null) Destroy(_look);
            _look = null;
            if (piles.Count == 0) return;
            _look = new GameObject("TGF_stored");
            _look.layer = gameObject.layer;
            _look.transform.SetParent(transform, false);
            for (int i = 0; i < pileAt.Length; i++)
                if (pileAt[i] >= 0) Fill(ItemLook.Of(piles[pileAt[i]].Prefab), Places[i], countAt[i], new System.Random(i * 31 + 7));
        }

        protected Transform Look { get { return _look.transform; } }

        protected static float Between(System.Random random, float low, float high) { return low + (high - low) * (float)random.NextDouble(); }
    }

    // Three bins beside each other, each divided in four, so there is room to show twelve kinds. The left bin fills first,
    // from the back, because the front board hides the bottom of the bin. The front of the rack is on the -z side.
    internal class OreRackBox : RackBox
    {
        private static readonly Vector3[] Parts = MakeParts();
        // Where each lump lies in its part of the bin: x, layer (1 lies on top of 0), z.
        private static readonly Vector3[] Spots =
        {
            new Vector3(-0.075f, 0f, 0.11f), new Vector3(0.075f, 0f, 0.11f), new Vector3(-0.075f, 0f, -0.11f), new Vector3(0.075f, 0f, -0.11f),
            new Vector3(0f, 0f, 0f), new Vector3(0f, 1f, 0.1f), new Vector3(0f, 1f, -0.1f), new Vector3(-0.07f, 1f, 0f),
            new Vector3(0.07f, 1f, 0f), new Vector3(0f, 2f, 0.05f), new Vector3(0.02f, 2f, -0.06f),
        };

        internal override Racks.Rack Rack { get { return Racks.Ore; } }
        protected override Vector3[] Places { get { return Parts; } }
        protected override int PiecesPerPlace { get { return Spots.Length; } }

        private static Vector3[] MakeParts()
        {
            var parts = new List<Vector3>();
            foreach (float bin in new[] { -0.79f, 0f, 0.79f })
                foreach (float z in new[] { 0.21f, -0.19f })
                    foreach (float x in new[] { -0.165f, 0.165f }) parts.Add(new Vector3(bin + x, 0.36f, z));
            return parts.ToArray();
        }

        protected override void Fill(ItemLook look, Vector3 place, int count, System.Random random)
        {
            float scale = Mathf.Min(0.17f / look.Longest, 2f), height = look.Size.y * scale;
            for (int i = 0; i < count; i++)
                look.Place(Look, place + new Vector3(Spots[i].x, height * (0.5f + 0.8f * Spots[i].y), Spots[i].z),
                    Quaternion.Euler(0f, Between(random, 0f, 360f), 0f), scale);
        }
    }

    // Three shelves with three piles each. The top left pile fills first. The bars lie criss-cross: each layer lies across the one below.
    internal class IngotRackBox : RackBox
    {
        private const float Width = 0.32f, Depth = 0.6f, Room = 0.44f, BarLength = 0.26f;
        private static readonly Vector3[] Piles = MakePiles();

        internal override Racks.Rack Rack { get { return Racks.Ingots; } }
        protected override Vector3[] Places { get { return Piles; } }
        protected override int PiecesPerPlace { get { return 20; } }

        private static Vector3[] MakePiles()
        {
            var piles = new List<Vector3>();
            foreach (float y in new[] { 1.62f, 1f, 0.38f })
                foreach (float x in new[] { -0.335f, 0f, 0.335f }) piles.Add(new Vector3(x, y, -0.0575f));
            return piles.ToArray();
        }

        private static Vector3 Axis(int i) { return i == 0 ? Vector3.right : i == 1 ? Vector3.up : Vector3.forward; }

        protected override void Fill(ItemLook look, Vector3 place, int count, System.Random random)
        {
            // Lay the bar down: its longest side along x, its shortest side up.
            Vector3 size = look.Size;
            int[] order = { 0, 1, 2 };
            Array.Sort(order, (a, b) => size[b].CompareTo(size[a]));
            Quaternion flat = Quaternion.Inverse(Quaternion.LookRotation(Axis(order[1]), Axis(order[2])));
            float scale = BarLength / size[order[0]];
            float wide = Mathf.Max(0.02f, size[order[1]] * scale) * 1.15f, high = Mathf.Max(0.015f, size[order[2]] * scale);
            const float longStep = BarLength * 1.08f;

            for (int layer = 0, placed = 0; placed < count && (layer + 1) * high <= Room; layer++)
            {
                bool alongX = layer % 2 == 0;
                int across = Mathf.Max(1, Mathf.FloorToInt((alongX ? Depth : Width) / wide));
                int along = Mathf.Max(1, Mathf.FloorToInt((alongX ? Width : Depth) / longStep));
                for (int i = 0; i < along; i++)
                    for (int j = 0; j < across && placed < count; j++, placed++)
                    {
                        float a = (i - (along - 1) / 2f) * longStep, c = (j - (across - 1) / 2f) * wide;
                        Vector3 spot = place + new Vector3(alongX ? a : c, high * (layer + 0.5f), alongX ? c : a);
                        look.Place(Look, spot, Quaternion.Euler(0f, (alongX ? 0f : 90f) + Between(random, -2f, 2f), 0f) * flat, scale);
                    }
            }
        }
    }
}
