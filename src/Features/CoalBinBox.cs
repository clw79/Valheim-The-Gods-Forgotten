using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Coal Bin, part 4: the script on every bin. It shows the coal heap and the link lines, and picks up coal from the
    // ground. The see-through bin you are placing has this script too. That one has no saved data (ZDO), so it only
    // shows lines and never counts as a real bin.
    internal class CoalBinBox : MonoBehaviour
    {
        private static readonly AccessTools.FieldRef<Inventory, int> InventoryWidth = AccessTools.FieldRefAccess<Inventory, int>("m_width");
        private static readonly AccessTools.FieldRef<Inventory, int> InventoryHeight = AccessTools.FieldRefAccess<Inventory, int>("m_height");

        internal Container Container;
        private ZNetView _view;
        private bool _placed;
        private float _nextHeap, _nextLines, _nextScan;

        // This computer may change what is in the bin.
        internal bool Usable { get { return _placed && _view.IsValid() && _view.IsOwner(); } }

        private void Awake() { Join(); }
        private void Start() { Join(); }

        // Counts this as a real bin, once its container has made its inventory. That has normally happened by Awake,
        // before the saved coal is loaded into it. Start is a second chance.
        private void Join()
        {
            if (_placed) return;
            Container = GetComponent<Container>();
            _view = GetComponent<ZNetView>();
            _placed = _view != null && _view.GetZDO() != null && Container != null && Container.GetInventory() != null;
            if (!_placed) return;
            KeepSize();
            CoalBin.Bins.Add(this);
            CoalBin.BinInventories.Add(Container.GetInventory());
            _nextScan = Time.time + UnityEngine.Random.value;   // so many bins don't all look in the same frame
        }

        private void OnDestroy()
        {
            ShowLines(null);
            if (!_placed) return;
            CoalBin.Bins.Remove(this);
            CoalBin.BinInventories.Remove(Container.GetInventory());
        }

        // When the game loads a chest that has become smaller, it throws away what no longer fits. So the biggest size a
        // bin ever had is saved with it, and it never gets smaller than that.
        private void KeepSize()
        {
            ZDO zdo = _view.GetZDO();
            Inventory inventory = Container.GetInventory();
            int width = Mathf.Max(Container.m_width, zdo.GetInt("TGF_CoalBinWidth"));
            int height = Mathf.Max(Container.m_height, zdo.GetInt("TGF_CoalBinHeight"));
            Container.m_width = InventoryWidth(inventory) = width;
            Container.m_height = InventoryHeight(inventory) = height;
            if (!_view.IsOwner()) return;
            zdo.Set("TGF_CoalBinWidth", width);
            zdo.Set("TGF_CoalBinHeight", height);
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
                if (!_placed) return;
                if (now >= _nextHeap)
                {
                    _nextHeap = now + 0.5f;
                    UpdateHeap();
                }
                if (now >= _nextScan)
                {
                    _nextScan = now + CoalBin.ScanInterval.Value;
                    PickUpCoal();
                }
            }
            catch (Exception ex) { CoalBin.Warn("updating a bin", ex); }
        }

        // ---------------------------------------------------------------- link lines

        private readonly List<GameObject> _lines = new List<GameObject>();
        private static GameObject _linePrefab;

        // The stations to draw a line to, or null for no lines. Looks for stations only when lines could show: while
        // placing a bin, or while the player looks at this bin or at a kiln or smelter.
        private List<CoalBin.Station> LineTargets()
        {
            if (!CoalBin.Enabled.Value) return null;
            CoalBin.Station lookedAt = null;
            if (_placed)
            {
                GameObject hover = Player.m_localPlayer != null ? Player.m_localPlayer.GetHoverObject() : null;
                if (hover == null) return null;
                if (!hover.transform.IsChildOf(transform))
                {
                    lookedAt = hover.GetComponentInParent<CoalBin.Station>();
                    if (lookedAt == null) return null;
                }
            }
            List<CoalBin.Station> stations = CoalBin.Linked(transform.position, CoalBin.Kilns);
            stations.AddRange(CoalBin.Linked(transform.position, CoalBin.Burners));
            return lookedAt == null || stations.Contains(lookedAt) ? stations : null;
        }

        private void ShowLines(List<CoalBin.Station> stations)
        {
            GameObject prefab = stations != null && stations.Count > 0 ? LinePrefab() : null;
            int count = prefab != null ? stations.Count : 0;
            for (int i = _lines.Count - 1; i >= count; i--)
            {
                if (_lines[i] != null) Destroy(_lines[i]);
                _lines.RemoveAt(i);
            }
            Vector3 from = transform.position + Vector3.up * 0.9f;
            for (int i = 0; i < count; i++)
            {
                if (i >= _lines.Count) _lines.Add(Instantiate(prefab));
                Vector3 way = stations[i].transform.position + Vector3.up - from;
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

        // ---------------------------------------------------------------- coal heap

        private GameObject _heap;
        private int _shown;   // how full the heap looks, in thousandths

        private void UpdateHeap()
        {
            int show = Mathf.RoundToInt(FillToShow() * 1000f);
            if (show == _shown) return;
            _shown = show;
            if (_heap != null) Destroy(_heap);
            _heap = null;
            if (show > 0) BuildHeap(show / 1000f);
        }

        // From 0 (empty) to 1 (full), rounded up to the next step, so even one coal shows the first step.
        private float FillToShow()
        {
            if (!CoalBin.Enabled.Value || !CoalBin.ShowCoal.Value) return 0f;
            Inventory inventory = Container.GetInventory();
            float stacks = 0f;
            foreach (ItemDrop.ItemData item in inventory.GetAllItems())
                if (item.m_shared.m_name == CoalBin.CoalName) stacks += item.m_stack / (float)Mathf.Max(1, item.m_shared.m_maxStackSize);
            if (stacks <= 0f) return 0f;
            float fill = Mathf.Clamp01(stacks / Mathf.Max(1, inventory.GetWidth() * inventory.GetHeight()));
            int steps = CoalBin.FillSteps.Value;
            // Smooth still moves in twentieths, so the heap isn't rebuilt for every single coal.
            if (steps <= 0) steps = 20;
            return Mathf.Clamp(Mathf.Ceil(fill * steps - 0.0001f), 1f, steps) / steps;
        }

        // The surface is lowest at the walls and rises to the middle. A dark block fills the space under it, and lumps
        // copied from the coal item's own model lie on top. They are only looks: no physics, nothing saved.
        private void BuildHeap(float fill)
        {
            List<Part> parts = CoalParts();
            if (parts.Count == 0) return;
            _heap = new GameObject("TGF_coal");
            _heap.layer = gameObject.layer;
            _heap.transform.SetParent(transform, false);

            Vector3 min = CoalBin.HeapMin, size = CoalBin.HeapMax - CoalBin.HeapMin, middle = (CoalBin.HeapMin + CoalBin.HeapMax) / 2f;
            float wall = min.y + size.y * fill * 0.78f, rise = size.y * fill * 0.22f;
            if (wall - min.y > 0.06f)
            {
                float top = wall - 0.04f;
                GameObject block = GameObject.CreatePrimitive(PrimitiveType.Cube);
                DestroyImmediate(block.GetComponent<Collider>());
                block.layer = gameObject.layer;
                block.transform.SetParent(_heap.transform, false);
                block.transform.localPosition = new Vector3(middle.x, (min.y + top) / 2f, middle.z);
                block.transform.localScale = new Vector3(size.x, top - min.y, size.z);
                block.GetComponent<MeshRenderer>().sharedMaterial = parts[0].Materials[0];
            }

            // The same place always gives the same heap, also after loading the world again.
            Vector3 p = transform.position;
            var random = new System.Random(Mathf.RoundToInt(p.x * 10f) * 73856093 ^ Mathf.RoundToInt(p.y * 10f) * 19349663 ^ Mathf.RoundToInt(p.z * 10f) * 83492791);
            const float spacing = 0.12f;
            int across = Mathf.FloorToInt(size.x / spacing), deep = Mathf.FloorToInt(size.z / spacing);
            // Centre the grid between the walls.
            float startX = middle.x - across * spacing / 2f, startZ = middle.z - deep * spacing / 2f;
            for (int layer = 0; layer < 2; layer++)
                for (int ix = 0; ix < across - layer; ix++)
                    for (int iz = 0; iz < deep - layer; iz++)
                    {
                        float x = startX + spacing * (ix + 0.5f + layer * 0.5f) + Between(random, -0.025f, 0.025f);
                        float z = startZ + spacing * (iz + 0.5f + layer * 0.5f) + Between(random, -0.025f, 0.025f);
                        float height = Mathf.Cos((x - middle.x) / size.x * Mathf.PI) * Mathf.Cos((z - middle.z) / size.z * Mathf.PI);
                        if (layer == 1 && height < 0.35f) continue;   // the second layer only lies in the middle
                        AddLump(parts, new Vector3(x, wall + rise * height - 0.03f + layer * 0.04f, z), 0.13f * Between(random, 0.8f, 1.2f), random);
                    }
        }

        private static float Between(System.Random random, float low, float high) { return low + (high - low) * (float)random.NextDouble(); }

        private void AddLump(List<Part> parts, Vector3 pos, float size, System.Random random)
        {
            var lump = new GameObject("lump");
            lump.transform.SetParent(_heap.transform, false);
            lump.transform.localPosition = pos;
            lump.transform.localRotation = Quaternion.Euler(Between(random, 0f, 360f), Between(random, 0f, 360f), Between(random, 0f, 360f));
            lump.transform.localScale = Vector3.one * (size / _coalSize);
            foreach (Part part in parts)
            {
                var go = new GameObject("part");
                go.layer = gameObject.layer;
                go.transform.SetParent(lump.transform, false);
                go.transform.localPosition = (Vector3)part.Place.GetColumn(3) - _coalMiddle;
                go.transform.localRotation = part.Place.rotation;
                go.transform.localScale = part.Place.lossyScale;
                go.AddComponent<MeshFilter>().sharedMesh = part.Mesh;
                go.AddComponent<MeshRenderer>().sharedMaterials = part.Materials;
            }
        }

        private struct Part
        {
            internal Mesh Mesh;
            internal Material[] Materials;
            internal Matrix4x4 Place;   // where it sits in the coal item
        }

        private static List<Part> _coalParts;
        private static Vector3 _coalMiddle;
        private static float _coalSize = 1f;

        // The meshes of a piece of coal lying on the ground. Looked up once.
        private static List<Part> CoalParts()
        {
            if (_coalParts != null) return _coalParts;
            var parts = new List<Part>();
            GameObject coal = ObjectDB.instance != null ? ObjectDB.instance.GetItemPrefab("Coal") : null;
            if (coal == null) return parts;

            // With several levels of detail, take only the best one.
            LODGroup lod = coal.GetComponentInChildren<LODGroup>(true);
            Renderer[] renderers = lod != null && lod.lodCount > 0 ? lod.GetLODs()[0].renderers : coal.GetComponentsInChildren<Renderer>();
            Matrix4x4 toCoal = Matrix4x4.TRS(coal.transform.position, coal.transform.rotation, Vector3.one).inverse;
            var bounds = new Bounds();
            foreach (Renderer r in renderers)
            {
                MeshFilter filter = r is MeshRenderer && r.enabled ? r.GetComponent<MeshFilter>() : null;
                if (filter == null || filter.sharedMesh == null || r.sharedMaterials.Length == 0) continue;
                var part = new Part { Mesh = filter.sharedMesh, Materials = r.sharedMaterials, Place = toCoal * r.transform.localToWorldMatrix };
                Bounds b = part.Mesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z);
                    corner = part.Place.MultiplyPoint3x4(corner);
                    if (parts.Count == 0 && i == 0) bounds = new Bounds(corner, Vector3.zero);
                    else bounds.Encapsulate(corner);
                }
                parts.Add(part);
            }
            if (parts.Count == 0) Plugin.Log.LogWarning("CoalBin: the coal item has no model to copy, so bins show no heap.");
            _coalMiddle = bounds.center;
            _coalSize = Mathf.Max(0.001f, Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z)));
            return _coalParts = parts;
        }

        // ---------------------------------------------------------------- picking up coal

        private static readonly Collider[] Hits = new Collider[256];
        private static int _itemMask;
        private Dictionary<ItemDrop, float> _seen = new Dictionary<ItemDrop, float>();   // coal nearby, and when it was first seen

        private void PickUpCoal()
        {
            if (!CoalBin.Enabled.Value || !CoalBin.PickUpFromGround.Value || !Usable)
            {
                _seen.Clear();
                return;
            }
            if (_itemMask == 0) _itemMask = LayerMask.GetMask("item");
            var stillHere = new Dictionary<ItemDrop, float>();
            int count = Physics.OverlapSphereNonAlloc(transform.position + Vector3.up * 0.5f, CoalBin.PickupRange.Value, Hits, _itemMask);
            for (int i = 0; i < count; i++)
            {
                ItemDrop drop = Hits[i] != null ? Hits[i].GetComponentInParent<ItemDrop>() : null;
                Hits[i] = null;
                if (drop == null || drop.m_itemData.m_shared.m_name != CoalBin.CoalName || stillHere.ContainsKey(drop)) continue;
                float first;
                if (!_seen.TryGetValue(drop, out first)) first = Time.time;
                stillHere[drop] = first;
                if (Time.time - first >= CoalBin.PickupDelay.Value) TryTake(drop);
            }
            _seen = stillHere;   // forgets coal that is gone
        }

        private void TryTake(ItemDrop drop)
        {
            ZNetView view = drop.GetComponent<ZNetView>();
            if (view == null || !view.IsValid()) return;
            ItemDrop.ItemData coal = drop.m_itemData;
            Inventory inventory = Container.GetInventory();
            if (coal.m_stack <= 0 || !inventory.CanAddItem(coal, coal.m_stack)) return;
            if (!view.IsOwner())
            {
                view.ClaimOwnership();   // take it at the next look, once it is ours
                return;
            }
            ItemDrop.ItemData copy = coal.Clone();
            if (copy.m_dropPrefab == null) copy.m_dropPrefab = ObjectDB.instance.GetItemPrefab("Coal");
            if (inventory.AddItem(copy)) ZNetScene.instance.Destroy(drop.gameObject);
        }
    }
}
