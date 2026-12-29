using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // Collectors, part 5: the script on every machine. It works like the game's own sap extractor (SapCollector):
    //
    //  - Three numbers are saved with the machine in the world: how much is in it, when it last counted, and how far it is
    //    towards the next item. Every 5 seconds it looks at the world clock and adds what was made since. So when you come
    //    back after a trip, it adds everything from while you were gone at once, up to what it can hold.
    //  - In multiplayer one computer at a time looks after a machine (its "owner"). Only that one changes the numbers.
    //    Taking items is a question to the owner, who takes them out and then sends them to you, so two players can never
    //    get the same items.
    //
    // The see-through machine you are placing has this script too. It has no saved data (ZDO), so it only shows its channel.
    internal class CollectorBox : MonoBehaviour, Hoverable, Interactable
    {
        private const string StoredKey = "TGF_Collected", TimeKey = "TGF_CollectTime", ProgressKey = "TGF_CollectProgress",
            PlacedKey = "TGF_CollectPlaced";
        private const string TakeCall = "TGF_CollectorTake", GiveCall = "TGF_CollectorGive", BackCall = "TGF_CollectorBack";
        private const float TickSeconds = 5f;
        // When you arrive somewhere, the tree or tar pit can load later than the machine. For this long a missing source
        // doesn't count as gone, so the time you were away isn't thrown away.
        private const float LoadSeconds = 30f;
        // A root only fills itself up for the time you were away in its first 10 seconds, so wait for that.
        private const float RootSeconds = 12f;

        private static readonly List<CollectorBox> Placed = new List<CollectorBox>();

        // Saved with the prefab copy, because the game makes new machines by copying ours.
        public string KindId;
        public GameObject Channel, Drip, Gauge;

        private Collectors.Kind _kind;
        private ZNetView _view;
        private bool _placed;
        private Collectors.Found _source;
        private int _rules;
        private string _problem;       // why it isn't working, or null
        private float _awake, _nextAsk, _nextLook;
        private Vector3 _lookedAt = new Vector3(float.MaxValue, 0f, 0f);

        private void Awake()
        {
            _kind = Array.Find(Collectors.Kinds, k => k.Id == KindId);
            _view = GetComponent<ZNetView>();
            _awake = Time.time;
            _placed = _view != null && _view.GetZDO() != null;
            if (!_placed) return;
            if (_view.IsOwner() && _view.GetZDO().GetLong(TimeKey) == 0L)
            {
                _view.GetZDO().Set(TimeKey, Now().Ticks);
                _view.GetZDO().Set(PlacedKey, Now().Ticks);
            }
            _view.Register<int>(TakeCall, RPC_Take);
            _view.Register<int>(GiveCall, RPC_Give);
            _view.Register<int>(BackCall, RPC_Back);
            GetComponent<WearNTear>().m_onDestroyed += DropAll;
            Placed.Add(this);
            InvokeRepeating("Tick", UnityEngine.Random.Range(0.5f, 2f), TickSeconds);
        }

        private void OnDestroy() { Placed.Remove(this); }

        private static DateTime Now() { return ZNet.instance.GetTime(); }

        private int Stored { get { return _view.IsValid() ? _view.GetZDO().GetInt(StoredKey) : 0; } }

        // ---------------------------------------------------------------- the source

        private Vector3 IntakePoint { get { return transform.TransformPoint(_kind.Intake); } }

        private Collectors.Found Look()
        {
            if (_rules != Collectors.Rules) _source = null;   // the reach or the tree list changed, so search again
            _rules = Collectors.Rules;
            _source = Collectors.Recheck(_kind, _source, transform.position, IntakePoint);
            return _source;
        }

        // Other machines of this kind that work at the same source. Those that were there first go before us, or all of
        // them for a machine that isn't placed yet.
        private int AheadOfUs()
        {
            int ahead = 0;
            foreach (CollectorBox other in Placed)
            {
                if (other == this || other._kind != _kind || !other._view.IsValid()) continue;
                if (_placed && !WasFirst(other)) continue;
                Collectors.Found theirs = other._source ?? other.Look();
                if (theirs != null && theirs.Thing != null && (theirs.Place - _source.Place).sqrMagnitude < 0.25f) ahead++;
            }
            return ahead;
        }

        private bool WasFirst(CollectorBox other)
        {
            long theirs = other._view.GetZDO().GetLong(PlacedKey), ours = _view.GetZDO().GetLong(PlacedKey);
            return theirs != ours ? theirs < ours : other._view.GetZDO().m_uid.CompareTo(_view.GetZDO().m_uid) < 0;
        }

        // For the machine in your hand: why it can't stand here, or null if it can. Asked every frame, so it only looks
        // again when the machine has moved, or twice a second.
        internal string WhyNotHere()
        {
            if (Time.time < _nextLook && (transform.position - _lookedAt).sqrMagnitude < 0.0025f)
            {
                Aim();   // it may have been turned around
                return _problem;
            }
            _nextLook = Time.time + 0.5f;
            _lookedAt = transform.position;
            try
            {
                _source = Collectors.FindSource(_kind, transform.position, IntakePoint);
                _problem = _source == null ? "It must stand beside " + _kind.SourceWord
                    : _kind.PerSource != null && AheadOfUs() >= _kind.MaxPerSource ? "Another " + _kind.Name + " already works here"
                    : null;
            }
            catch (Exception ex)
            {
                Collectors.Warn("looking for a source for the " + _kind.Name, ex);
                _source = null;
                _problem = "It must stand beside " + _kind.SourceWord;
            }
            Aim();
            return _problem;
        }

        // ---------------------------------------------------------------- making items

        private void Tick()
        {
            if (!_view.IsValid()) return;
            try
            {
                FindProblem();
                if (_view.IsOwner()) Work();
            }
            catch (Exception ex) { Collectors.Warn("running a " + _kind.Name, ex); }
            ShowState();
        }

        private void FindProblem()
        {
            Look();
            ResourceRoot root = _source != null ? _source.Thing as ResourceRoot : null;
            if (!Collectors.IsOn(_kind)) _problem = "switched off in the config";
            else if (_source == null) _problem = "not beside " + _kind.SourceWord;
            else if (_kind.PerSource != null && AheadOfUs() >= _kind.MaxPerSource) _problem = "another one already works here";
            else if (root != null && !root.CanDrain(1f)) _problem = "the root is empty";
            else _problem = null;
        }

        private void Work()
        {
            ZDO zdo = _view.GetZDO();
            float age = Time.time - _awake;
            bool isRoot = _source != null && _source.Thing is ResourceRoot;
            if (Collectors.IsOn(_kind) && (_source == null ? age < LoadSeconds : isRoot && age < RootSeconds)) return;

            // The clock always moves on, so time without a source or with a full tank is never made up for later.
            long now = Now().Ticks;
            double seconds = Math.Max(0.0, new TimeSpan(now - zdo.GetLong(TimeKey, now)).TotalSeconds);
            zdo.Set(TimeKey, now);
            int stored = Stored, room = _kind.Storage.Value - stored;
            if (_problem != null || room <= 0) return;

            double interval = Math.Max(1f, _kind.Seconds.Value);
            double progress = zdo.GetFloat(ProgressKey) + seconds;
            double batches = Math.Floor(progress / interval);
            zdo.Set(ProgressKey, (float)(progress - batches * interval));
            if (batches < 1.0) return;
            int made = (int)Math.Min(room, batches * _kind.Amount.Value);

            // Sap is taken out of the root, and there can't come out more than is in it.
            ResourceRoot root = _source.Thing as ResourceRoot;
            if (root != null)
            {
                made = Mathf.Min(made, Mathf.CeilToInt(root.GetLevel()) - 1);   // the root always keeps a little
                if (made <= 0 || !root.Drain(made)) return;
            }
            zdo.Set(StoredKey, stored + made);
            if (made >= room) zdo.Set(ProgressKey, 0f);   // full: start fresh once there is room again
        }

        // ---------------------------------------------------------------- what you see

        private void ShowState()
        {
            float full = Mathf.Clamp01((float)Stored / _kind.Storage.Value);
            Gauge.SetActive(full > 0f);
            Vector3 size = _kind.GaugeSize;
            size.y *= Mathf.Max(0.02f, full);
            Gauge.transform.localScale = size;
            Drip.SetActive(_problem == null && full < 1f);
            Aim();
        }

        // Points the channel at the source and stretches it to reach.
        private void Aim()
        {
            bool show = _source != null && _source.Thing != null;
            Vector3 way = show ? _source.Point - IntakePoint : Vector3.zero;
            show = show && way.sqrMagnitude > 0.0025f;
            if (Channel.activeSelf != show) Channel.SetActive(show);
            if (!show) return;
            Channel.transform.rotation = Quaternion.LookRotation(way);
            Channel.transform.localScale = new Vector3(1f, 1f, way.magnitude);
        }

        public string GetHoverName() { return _kind.Name; }

        public float GetHoverOffset() { return 0f; }

        public string GetHoverText()
        {
            if (!_placed || !_view.IsValid()) return "";
            int stored = Stored, storage = _kind.Storage.Value;
            string text = _kind.Name + " ( " + stored + " / " + storage + " )";
            if (stored >= storage) text += "\nFull";
            else if (_problem != null) text += "\n<color=#FF6B66>Stopped: " + _problem + "</color>";
            else
            {
                ResourceRoot root = _source != null ? _source.Thing as ResourceRoot : null;
                text += root != null && root.IsLevelLow() ? "\nWorking, the root is almost empty" : "\nWorking";
                if (Collectors.ShowTimer.Value) text += ", next in " + TimeLeft();
            }
            if (stored > 0) text += "\n[<color=yellow><b>$KEY_Use</b></color>] Take " + _kind.ItemWord;
            return Localization.instance.Localize(text);
        }

        private string TimeLeft()
        {
            ZDO zdo = _view.GetZDO();
            long now = Now().Ticks;
            double left = _kind.Seconds.Value - zdo.GetFloat(ProgressKey) - new TimeSpan(now - zdo.GetLong(TimeKey, now)).TotalSeconds;
            int seconds = Mathf.CeilToInt(Mathf.Max(0f, (float)left));
            return seconds / 60 + ":" + (seconds % 60).ToString("00");
        }

        // ---------------------------------------------------------------- taking items

        public bool UseItem(Humanoid user, ItemDrop.ItemData item) { return false; }

        public bool Interact(Humanoid character, bool repeat, bool alt)
        {
            Player player = character as Player;
            if (repeat || player == null || player != Player.m_localPlayer || !_view.IsValid()) return false;
            if (!PrivateArea.CheckAccess(transform.position)) return true;   // someone else's ward: the game flashes it
            if (Stored <= 0 || Time.time < _nextAsk) return false;
            int room = RoomFor(player.GetInventory(), Stored);
            if (room <= 0)
            {
                player.Message(MessageHud.MessageType.Center, "$msg_noroom");
                return true;
            }
            _nextAsk = Time.time + 0.5f;
            _view.InvokeRPC(TakeCall, room);
            return true;
        }

        private GameObject ItemPrefab() { return ObjectDB.instance.GetItemPrefab(_kind.Item); }

        // How many fit in this bag, at most "wanted". Asks the game, so bags made bigger by other features count too.
        private int RoomFor(Inventory bag, int wanted)
        {
            ItemDrop.ItemData item = ItemPrefab().GetComponent<ItemDrop>().m_itemData.Clone();
            item.m_worldLevel = (byte)Game.m_worldLevel;
            int low = 0, high = wanted;
            while (low < high)
            {
                int half = (low + high + 1) / 2;
                if (bag.CanAddItem(item, half)) low = half;
                else high = half - 1;
            }
            return low;
        }

        // Runs on the owner's computer.
        private void RPC_Take(long sender, int wanted)
        {
            if (!_view.IsOwner()) return;
            int amount = Mathf.Min(wanted, Stored);
            if (amount <= 0) return;
            _view.GetZDO().Set(StoredKey, Stored - amount);
            _view.InvokeRPC(sender, GiveCall, amount);
            ShowState();
        }

        // Runs on the computer of the player who asked. They only asked for what fits, but the bag can fill up while the
        // answer is on its way. What doesn't fit then goes back into the machine.
        private void RPC_Give(long sender, int amount)
        {
            Player player = Player.m_localPlayer;
            if (amount <= 0) return;
            int back = 0;
            ItemDrop.ItemData shown = null;
            foreach (ItemDrop.ItemData stack in Stacks(amount))
            {
                shown = shown ?? stack.Clone();
                if (player == null || !player.GetInventory().AddItem(stack)) back += stack.m_stack;   // AddItem leaves the rest in the stack
            }
            if (back > 0) _view.InvokeRPC(BackCall, back);
            if (player == null || back >= amount) return;
            player.m_pickupEffects.Create(player.transform.position, Quaternion.identity);
            player.ShowPickupMessage(shown, amount - back);
            ShowState();
        }

        // Runs on the owner's computer.
        private void RPC_Back(long sender, int amount)
        {
            if (_view.IsOwner() && amount > 0) _view.GetZDO().Set(StoredKey, Stored + amount);
        }

        private IEnumerable<ItemDrop.ItemData> Stacks(int amount)
        {
            GameObject prefab = ItemPrefab();
            ItemDrop.ItemData item = prefab.GetComponent<ItemDrop>().m_itemData;
            while (amount > 0)
            {
                ItemDrop.ItemData stack = item.Clone();
                stack.m_dropPrefab = prefab;
                stack.m_worldLevel = (byte)Game.m_worldLevel;
                stack.m_stack = Mathf.Min(amount, item.m_shared.m_maxStackSize);
                amount -= stack.m_stack;
                yield return stack;
            }
        }

        // The game calls this on the owner's computer when the machine is taken down or broken.
        private void DropAll()
        {
            int amount = Stored;
            if (amount <= 0) return;
            _view.GetZDO().Set(StoredKey, 0);
            foreach (ItemDrop.ItemData stack in Stacks(amount))
                ItemDrop.DropItem(stack, stack.m_stack, transform.position + Vector3.up + UnityEngine.Random.insideUnitSphere * 0.3f, Quaternion.identity);
        }
    }
}
