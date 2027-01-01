using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Brick kiln and wood rack, part 4: the script on every wood rack. It shows the logs and the line to its kiln. The
    // see-through rack you are placing has this script too. That one has no saved data (ZDO), so it only shows the line
    // and never counts as a real rack.
    internal class WoodRackBox : MonoBehaviour
    {
        internal const int Logs = 32;

        private static readonly AccessTools.FieldRef<Inventory, int> InventoryWidth = AccessTools.FieldRefAccess<Inventory, int>("m_width");
        private static readonly AccessTools.FieldRef<Inventory, int> InventoryHeight = AccessTools.FieldRefAccess<Inventory, int>("m_height");

        internal Container Container;
        internal CharcoalKiln.Kiln Kiln;   // the one it feeds, or null. CharcoalKiln.UpdateLinks sets it.
        private ZNetView _view;
        private bool _placed;
        private float _nextLogs, _nextLine, _nextPickup;

        // This computer may change what is on the rack.
        internal bool Usable { get { return _placed && _view.IsValid() && _view.IsOwner(); } }

        // The player of this game may open the rack: it isn't under someone else's ward. The one rule for feeding, picking up
        // wood and the hover texts, the same as the game's for opening a chest. While you have no body (just died, or still
        // loading) the game can't tell, so the answer is no until you are back.
        internal bool Allowed
        {
            get
            {
                return !Container.m_checkGuardStone
                    || Player.m_localPlayer != null && PrivateArea.CheckAccess(transform.position, 0f, false);
            }
        }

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
            CharcoalKiln.Racks.Add(this);
            CharcoalKiln.RackInventories.Add(Container.GetInventory());
        }

        private void OnDestroy()
        {
            ShowLine(null);
            if (!_placed) return;
            CharcoalKiln.Racks.Remove(this);
            CharcoalKiln.RackInventories.Remove(Container.GetInventory());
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
                if (now >= _nextLine)
                {
                    _nextLine = now + 0.2f;
                    ShowLine(LineTarget());
                }
                if (_placed && now >= _nextLogs)
                {
                    _nextLogs = now + 0.5f;
                    ShowLogs(CharcoalKiln.RackEnabled.Value && CharcoalKiln.ShowLogs.Value ? LogsFor(Filled()) : 0);
                }
                if (_placed && now >= _nextPickup)
                {
                    _nextPickup = now + 1f;
                    CharcoalKiln.PickUpWood(this);
                }
            }
            catch (Exception ex) { CharcoalKiln.Warn("updating a wood rack", ex); }
        }

        // ---------------------------------------------------------------- the logs you see

        // How full it is, from 0 to 1. Every pile counts for its share of a slot.
        internal float Filled()
        {
            Inventory inventory = Container.GetInventory();
            float slots = 0f;
            foreach (ItemDrop.ItemData item in inventory.GetAllItems())
                slots += item.m_stack / (float)Mathf.Max(1, item.m_shared.m_maxStackSize);
            return Mathf.Clamp01(slots / Mathf.Max(1, inventory.GetWidth() * inventory.GetHeight()));
        }

        // One log as soon as there is any wood, and all of them only when it is full.
        internal static int LogsFor(float filled)
        {
            if (filled <= 0f) return 0;
            return Mathf.Clamp(Mathf.FloorToInt(filled * Logs + 0.001f), 1, Logs);
        }

        // The names of the logs in the model, in the order they appear: the lower shelf first, and its bottom layer first.
        internal static string LogName(int i)
        {
            return "Wood_" + (i < Logs / 2 ? "Lower_" : "Upper_") + i % 8 + "_" + i / 8 % 2;
        }

        // There are two layers of 8 on each shelf. The piece under this one is 8 earlier.
        internal static bool IsTopLayer(int i) { return i / 8 % 2 == 1; }

        private List<GameObject>[] _logs;
        private int _shown = -1;

        private void ShowLogs(int count)
        {
            if (count == _shown) return;
            if (_logs == null) _logs = FindLogs(gameObject);
            _shown = count;
            for (int i = 0; i < Logs; i++)
                foreach (GameObject log in _logs[i]) log.SetActive(i < count);
        }

        // Finds every place for a log by its name.
        internal static List<GameObject>[] FindLogs(GameObject rack)
        {
            var number = new Dictionary<string, int>();
            var logs = new List<GameObject>[Logs];
            for (int i = 0; i < Logs; i++)
            {
                number[LogName(i)] = i;
                logs[i] = new List<GameObject>();
            }
            int n;
            foreach (Transform t in rack.GetComponentsInChildren<Transform>(true))
                if (number.TryGetValue(t.name, out n)) logs[n].Add(t.gameObject);
            return logs;
        }

        // ---------------------------------------------------------------- the line to its kiln

        private GameObject _line;
        private static GameObject _linePrefab;

        // The kiln to draw a line to: while placing a rack, or while the player looks at this rack or at its kiln.
        private CharcoalKiln.Kiln LineTarget()
        {
            if (!CharcoalKiln.Feeds) return null;
            if (!_placed) return CharcoalKiln.KilnFor(transform.position);
            GameObject hover = Player.m_localPlayer != null ? Player.m_localPlayer.GetHoverObject() : null;
            if (hover == null) return null;
            CharcoalKiln.UpdateLinks();
            if (Kiln == null) return null;
            return hover.transform.IsChildOf(transform) || hover.transform.IsChildOf(Kiln.transform) ? Kiln : null;
        }

        private void ShowLine(CharcoalKiln.Kiln kiln)
        {
            GameObject prefab = kiln != null ? LinePrefab() : null;
            if (prefab == null)
            {
                if (_line != null) Destroy(_line);
                _line = null;
                return;
            }
            Vector3 from = transform.position + Vector3.up * 1.2f, way = kiln.transform.position + Vector3.up * 1.2f - from;
            if (way.sqrMagnitude < 0.0001f) return;
            if (_line == null) _line = Instantiate(prefab);
            _line.transform.position = from;
            _line.transform.rotation = Quaternion.LookRotation(way);
            _line.transform.localScale = new Vector3(1f, 1f, way.magnitude);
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
    }
}
