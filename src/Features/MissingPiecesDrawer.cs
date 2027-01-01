using UnityEngine;

namespace TheGodsForgotten
{
    // On every wooden drawer. The drawer is a chest and a sign in one: Use opens it, and Shift + Use changes the text on the
    // front. The game asks only the first part of an object that can be used, so this part comes first and passes it on.
    internal class MissingPiecesDrawer : MonoBehaviour, Hoverable, Interactable
    {
        private Container _chest;
        private Sign _sign;

        private void Awake()
        {
            _chest = GetComponent<Container>();
            _sign = GetComponent<Sign>();
        }

        public bool Interact(Humanoid user, bool hold, bool alt)
        {
            // Both check wards themselves.
            return alt && _sign != null ? _sign.Interact(user, hold, alt) : _chest.Interact(user, hold, alt);
        }

        public string GetHoverText()
        {
            string text = _chest.GetHoverText();
            if (_sign == null || !PrivateArea.CheckAccess(transform.position, 0f, false)) return text;
            bool controller = ZInput.IsNonClassicFunctionality() && ZInput.IsGamepadActive();
            return text + Localization.instance.Localize("\n[<color=yellow><b>" + (controller ? "$KEY_AltKeys" : "$KEY_AltPlace") +
                " + $KEY_Use</b></color>] $piece_drawer_edit");
        }

        public string GetHoverName() { return Localization.instance.Localize(_chest.GetHoverName()); }
        public bool UseItem(Humanoid user, ItemDrop.ItemData item) { return false; }
        public float GetHoverOffset() { return 0f; }
    }
}
