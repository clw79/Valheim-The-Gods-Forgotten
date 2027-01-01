using System.Collections.Generic;
using UnityEngine;

namespace TheGodsForgotten
{
    // Shared helper: copies of an item's own model, to show what is stored in something. They are only looks: no
    // physics, nothing saved. From the rack display in Realms Reforged.
    internal class ItemLook
    {
        private struct Part
        {
            internal Mesh Mesh;
            internal Material[] Materials;
            internal Matrix4x4 Place;   // where it sits in the item
        }

        private readonly List<Part> _parts = new List<Part>();
        private Bounds _bounds;

        internal Vector3 Size { get { return _bounds.size; } }
        internal bool Empty { get { return _parts.Count == 0 || Longest < 0.001f; } }
        internal float Longest { get { return Mathf.Max(_bounds.size.x, Mathf.Max(_bounds.size.y, _bounds.size.z)); } }

        private static readonly Dictionary<GameObject, ItemLook> Cache = new Dictionary<GameObject, ItemLook>();

        internal static ItemLook Of(GameObject item)
        {
            ItemLook look;
            if (!Cache.TryGetValue(item, out look)) Cache[item] = look = new ItemLook(item);
            return look;
        }

        private ItemLook(GameObject item)
        {
            // With several levels of detail, take only the best one.
            LODGroup lod = item.GetComponentInChildren<LODGroup>(true);
            Renderer[] renderers = lod != null && lod.lodCount > 0 ? lod.GetLODs()[0].renderers : item.GetComponentsInChildren<Renderer>();
            Matrix4x4 toItem = Matrix4x4.TRS(item.transform.position, item.transform.rotation, Vector3.one).inverse;
            foreach (Renderer r in renderers)
            {
                MeshFilter filter = r is MeshRenderer && r.enabled ? r.GetComponent<MeshFilter>() : null;
                if (filter == null || filter.sharedMesh == null || r.sharedMaterials.Length == 0) continue;
                var part = new Part { Mesh = filter.sharedMesh, Materials = r.sharedMaterials, Place = toItem * r.transform.localToWorldMatrix };
                Bounds b = part.Mesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z);
                    corner = part.Place.MultiplyPoint3x4(corner);
                    if (_parts.Count == 0 && i == 0) _bounds = new Bounds(corner, Vector3.zero);
                    else _bounds.Encapsulate(corner);
                }
                _parts.Add(part);
            }
        }

        // One copy, with the middle of the model at this spot in the parent.
        internal void Place(Transform parent, Vector3 middle, Quaternion turn, float scale)
        {
            var copy = new GameObject("item");
            copy.transform.SetParent(parent, false);
            copy.transform.localPosition = middle;
            copy.transform.localRotation = turn;
            copy.transform.localScale = Vector3.one * scale;
            foreach (Part part in _parts)
            {
                var go = new GameObject("part");
                go.layer = parent.gameObject.layer;
                go.transform.SetParent(copy.transform, false);
                go.transform.localPosition = (Vector3)part.Place.GetColumn(3) - _bounds.center;
                go.transform.localRotation = part.Place.rotation;
                go.transform.localScale = part.Place.lossyScale;
                go.AddComponent<MeshFilter>().sharedMesh = part.Mesh;
                go.AddComponent<MeshRenderer>().sharedMaterials = part.Materials;
            }
        }
    }
}
