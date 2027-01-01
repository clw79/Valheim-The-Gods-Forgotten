using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;

namespace TheGodsForgotten
{
    // The names and descriptions of the pieces, in the eight languages of the original mod (src/Assets/missing_pieces_words.txt).
    // The game writes a word like $piece_stonefloor1x1 as the text it has for it, so we only add the texts to its list.
    internal static partial class MissingPieces
    {
        private static readonly Action<Localization, string, string> AddWord =
            AccessTools.MethodDelegate<Action<Localization, string, string>>(AccessTools.Method(typeof(Localization), "AddWord"));

        private static Dictionary<string, Dictionary<string, string>> _words;

        private static void AddWords(Localization game, string language)
        {
            if (_words == null) _words = ReadWords();
            if (language == "Chinese_Trad") language = "Chinese";
            // English first, for other languages and for texts nobody translated.
            foreach (string name in new[] { "English", language })
            {
                Dictionary<string, string> list;
                if (name == null || !_words.TryGetValue(name, out list)) continue;
                foreach (KeyValuePair<string, string> w in list) AddWord(game, w.Key, w.Value);
            }
        }

        // The file has a line [Language], and under it lines word=text.
        private static Dictionary<string, Dictionary<string, string>> ReadWords()
        {
            var all = new Dictionary<string, Dictionary<string, string>>();
            Dictionary<string, string> current = null;
            byte[] data = Util.ReadAsset("missing_pieces_words.txt");
            if (data == null) return all;
            foreach (string raw in Encoding.UTF8.GetString(data).Split('\n'))
            {
                string line = raw.Trim();
                int at = line.IndexOf('=');
                if (line.StartsWith("[") && line.EndsWith("]")) all[line.Substring(1, line.Length - 2)] = current = new Dictionary<string, string>();
                else if (at > 0 && current != null) current[line.Substring(0, at)] = line.Substring(at + 1);
            }
            return all;
        }
    }
}
