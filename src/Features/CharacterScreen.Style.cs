using BepInEx.Configuration;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TheGodsForgotten
{
    // [CharacterScreenStyle]: small touches on the game's own parts of the character screen.
    //
    //  - The save notice: m_csFileSource ("Cloud" / "Local" with an icon) and m_csSourceInfo (the
    //    legacy / cloud saves disabled message). UpdateCharacterList switches the first back on each
    //    time, so we hide them again in our postfix right after it.
    //  - The character's name (m_csName) in the accent colour.
    //  - Button labels. The menu re-translates every visible label each frame
    //    (Localization.ReLocalizeVisible in FejdStartup.Update), which would undo a plain text change,
    //    so a tiny LabelOverride script puts our text back in LateUpdate, which runs after Update.
    //    The buttons themselves are already blue from the MenuColors feature.
    internal static partial class CharacterScreen
    {
        private const string StyleSection = "CharacterScreenStyle";

        internal static ConfigEntry<bool> StyleEnabled;
        internal static ConfigEntry<bool> HideSaveNotice;
        internal static ConfigEntry<bool> AccentName;
        internal static ConfigEntry<string> StartLabel;
        internal static ConfigEntry<string> NewLabel;
        internal static ConfigEntry<string> DeleteLabel;

        private static void InitStyle(ConfigFile config)
        {
            StyleEnabled = config.Bind(StyleSection, "Enabled", true,
                "Restyle the character screen (the options below). Changes apply the next time you switch character.");
            HideSaveNotice = config.Bind(StyleSection, "HideSaveNotice", true,
                "Hide the Cloud / Local save marker and the save storage notice under the character's name.");
            AccentName = config.Bind(StyleSection, "AccentName", true,
                "Show the character's name in the accent colour (MenuColors AccentColor).");
            StartLabel = config.Bind(StyleSection, "StartButtonText", "Begin your saga",
                "Text on the Start button. Leave empty to keep the game's own text.");
            NewLabel = config.Bind(StyleSection, "NewButtonText", "",
                "Text on the New character button. Leave empty to keep the game's own text.");
            DeleteLabel = config.Bind(StyleSection, "DeleteButtonText", "",
                "Text on the Delete button. Leave empty to keep the game's own text.");
        }

        private static void ApplyStyle(FejdStartup fs)
        {
            bool on = StyleEnabled.Value;
            if (on && HideSaveNotice.Value)
            {
                if (fs.m_csFileSource != null) fs.m_csFileSource.gameObject.SetActive(false);
                if (fs.m_csSourceInfo != null) fs.m_csSourceInfo.gameObject.SetActive(false);
            }
            if (fs.m_csName != null && on && AccentName.Value) fs.m_csName.color = Accent;

            Label(fs.m_csStartButton, on ? StartLabel.Value : "");
            Label(fs.m_csNewButton, on ? NewLabel.Value : "");
            Label(fs.m_csNewBigButton, on ? NewLabel.Value : "");
            Label(fs.m_csRemoveButton, on ? DeleteLabel.Value : "");
        }

        private static void Label(Button b, string text)
        {
            if (b == null) return;
            var o = b.GetComponent<LabelOverride>();
            if (string.IsNullOrEmpty(text) && o == null) return;
            if (o == null)
            {
                o = b.gameObject.AddComponent<LabelOverride>();
                foreach (TMP_Text t in b.GetComponentsInChildren<TMP_Text>(true))
                    if (!string.IsNullOrEmpty(t.text)) { o.Target = t; break; }   // the first label with words
            }
            o.Text = text;
        }

        // Keeps a button's label at our text. Empty text = leave the game's own text alone.
        private class LabelOverride : MonoBehaviour
        {
            internal TMP_Text Target;
            internal string Text;

            private void LateUpdate()
            {
                if (Target != null && !string.IsNullOrEmpty(Text) && Target.text != Text) Target.text = Text;
            }
        }
    }
}
