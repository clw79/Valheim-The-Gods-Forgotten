using UnityEngine;

namespace TheGodsForgotten
{
    internal static partial class AncientMines
    {
        // The way in or out of a mine. There are two in every mine, and each points at the other.
        //
        // It works like the game's own dungeon doors (Teleport): press E on it or walk into it, and
        // Player.TeleportTo moves you to the other side. Ours has one extra rule: the outside door does nothing
        // until the boss is beaten. The inside door always works, so nobody can get locked in.
        internal class MineGate : MonoBehaviour, Hoverable, Interactable
        {
            public MineGate m_other;       // the gate you come out of
            public bool m_sealed;          // true for the outside door, which waits for the boss
            public GameObject m_slab;      // the stone slab that blocks the doorway while sealed
            public float m_standOff;       // how far in front of this gate you arrive, in metres
            public string m_useText = "";
            public string m_enterText = "";

            private void Awake()
            {
                // Look now and then whether the boss has been beaten, rather than every frame.
                if (m_sealed) InvokeRepeating("UpdateSlab", 0f, 2f);
            }

            private void UpdateSlab()
            {
                bool shut = Locked();
                if (m_slab != null && m_slab.activeSelf != shut) m_slab.SetActive(shut);
            }

            private bool Locked() { return m_sealed && !IsOpen(); }

            private Vector3 ArrivalPoint() { return transform.position + transform.forward * m_standOff; }

            // Walking into the doorway counts as using it.
            private void OnTriggerEnter(Collider other)
            {
                Player player = other.GetComponent<Player>();
                if (player != null && player == Player.m_localPlayer && !player.IsTeleporting()) Interact(player, false, false);
            }

            public bool Interact(Humanoid user, bool hold, bool alt)
            {
                if (hold || user == null || m_other == null) return false;
                if (Locked())
                {
                    user.Message(MessageHud.MessageType.Center, SealText());
                    return false;
                }
                if (!user.TeleportTo(m_other.ArrivalPoint(), m_other.transform.rotation, distantTeleport: false)) return false;
                if (m_enterText.Length > 0 && MessageHud.instance != null) MessageHud.instance.ShowBiomeFoundMsg(m_enterText, playStinger: false);
                return true;
            }

            public bool UseItem(Humanoid user, ItemDrop.ItemData item) { return false; }

            public string GetHoverText()
            {
                if (Locked()) return CopperTitle + "\n" + SealText();
                return Localization.instance.Localize("[<color=yellow><b>$KEY_Use</b></color>] " + m_useText);
            }

            public string GetHoverName() { return CopperTitle; }
            public float GetHoverOffset() { return 0f; }
        }

        private static string SealText()
        {
            return CopperBossKey.Value.Trim().ToLowerInvariant() == "defeated_eikthyr"
                ? "Eikthyr's seal still holds" : "The gods' seal still holds";
        }
    }
}
