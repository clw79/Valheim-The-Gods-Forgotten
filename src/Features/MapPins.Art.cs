using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace TheGodsForgotten
{
    // The pictures of the map pins. src/Assets/MapPins has one small PNG per pin and pins.txt, the list
    // with their names and groups. They are read the first time the map needs one and laid out on one
    // big texture, so the game can draw all of them in one go.
    internal static partial class MapPins
    {
        internal class Group
        {
            public string Name;
            public string TabId;   // the picture on the group's tab
            public readonly List<string> Ids = new List<string>();
        }

        private const string Folder = "MapPins.";
        private const int Size = 64, Cell = 72;   // a picture, and its place on the sheet with some air around it
        private static readonly Color32 EdgeColor = new Color32(8, 12, 18, 255);
        private const float EdgeStrength = 0.85f;

        private static List<Group> groups;
        private static Dictionary<string, string> names;     // id -> name
        private static Dictionary<string, string> groupOfId;
        private static Dictionary<string, Sprite> sprites;
        private static Texture2D sheet;

        internal static List<Group> Groups { get { LoadList(); return groups; } }

        internal static bool Has(string id) { LoadList(); return names.ContainsKey(id); }

        internal static string NiceName(string id)
        {
            LoadList();
            string n;
            return id != null && names.TryGetValue(id, out n) ? n : "";
        }

        internal static string GroupOfId(string id)
        {
            LoadList();
            string g;
            return id != null && groupOfId.TryGetValue(id, out g) ? g : null;
        }

        // Our sprites are named after their id, so a placed pin's group can be read from its picture.
        private static string GroupOf(Sprite s)
        {
            if (s == null || sprites == null) return null;
            string g;
            return groupOfSprite.TryGetValue(s.GetInstanceID(), out g) ? g : null;
        }
        private static readonly Dictionary<int, string> groupOfSprite = new Dictionary<int, string>();

        internal static Sprite Get(string id)
        {
            if (id == null) return null;
            if (sprites == null) LoadArt();
            Sprite s;
            return sprites.TryGetValue(id, out s) ? s : null;
        }

        private static void LoadList()
        {
            if (groups != null) return;
            byte[] data = Util.ReadAsset(Folder + "pins.txt");
            if (data == null) Plugin.Log.LogWarning("MapPins: pins.txt is missing from the DLL.");
            ParseList(data != null ? Encoding.UTF8.GetString(data) : "");
        }

        // "[Group name] tab id" starts a group, "id = Name" adds a pin to it, # is a comment.
        private static void ParseList(string text)
        {
            groups = new List<Group>();
            names = new Dictionary<string, string>();
            groupOfId = new Dictionary<string, string>();
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Trim().TrimStart('\uFEFF');
                if (line.Length == 0 || line[0] == '#') continue;
                int end = line.IndexOf(']');
                if (line[0] == '[' && end > 0)
                {
                    groups.Add(new Group { Name = line.Substring(1, end - 1).Trim(), TabId = line.Substring(end + 1).Trim() });
                    continue;
                }
                int eq = line.IndexOf('=');
                if (eq <= 0 || groups.Count == 0) continue;
                string id = line.Substring(0, eq).Trim();
                if (names.ContainsKey(id)) continue;
                Group g = groups[groups.Count - 1];
                g.Ids.Add(id);
                names[id] = line.Substring(eq + 1).Trim();
                groupOfId[id] = g.Name;
            }
        }

        // The outline setting changed: draw the sheet again at the next Get.
        private static void ForgetArt()
        {
            if (sprites != null) foreach (Sprite s in sprites.Values) if (s != null) UnityEngine.Object.Destroy(s);
            if (sheet != null) UnityEngine.Object.Destroy(sheet);
            sprites = null;
            sheet = null;
        }

        private static void LoadArt()
        {
            sprites = new Dictionary<string, Sprite>();
            groupOfSprite.Clear();
            LoadList();
            try
            {
                int side = 1024;
                while ((side / Cell) * (side / Cell) < names.Count) side *= 2;
                int perRow = side / Cell;
                sheet = new Texture2D(side, side, TextureFormat.RGBA32, true);
                sheet.name = "TheGodsForgotten_MapPins";
                sheet.wrapMode = TextureWrapMode.Clamp;
                sheet.filterMode = FilterMode.Trilinear;
                var all = new Color32[side * side];   // starts fully see-through

                var found = new List<string>();
                foreach (string id in names.Keys)
                {
                    Texture2D one = Util.LoadTexture(Folder + id + ".png");
                    if (one == null || one.width != Size || one.height != Size)
                    {
                        Plugin.Log.LogWarning("MapPins: " + id + ".png is missing or isn't " + Size + "x" + Size + ".");
                        if (one != null) UnityEngine.Object.Destroy(one);
                        continue;
                    }
                    Color32[] px = one.GetPixels32();
                    UnityEngine.Object.Destroy(one);
                    if (DarkOutline.Value) AddEdge(px);
                    int x0 = found.Count % perRow * Cell, y0 = found.Count / perRow * Cell;
                    for (int y = 0; y < Size; y++) Array.Copy(px, y * Size, all, (y0 + y) * side + x0, Size);
                    found.Add(id);
                }
                sheet.SetPixels32(all);
                sheet.Apply(true, true);

                for (int i = 0; i < found.Count; i++)
                {
                    var s = Sprite.Create(sheet, new Rect(i % perRow * Cell, i / perRow * Cell, Size, Size),
                        new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
                    s.name = "TheGodsForgotten_Pin_" + found[i];
                    sprites[found[i]] = s;
                    groupOfSprite[s.GetInstanceID()] = groupOfId[found[i]];
                }
            }
            catch (Exception ex) { Plugin.Log.LogWarning("MapPins: loading the pictures failed: " + ex); }
        }

        // Puts a dark edge of about 2 pixels behind the drawing.
        private static void AddEdge(Color32[] px)
        {
            var a = new byte[px.Length];
            for (int i = 0; i < a.Length; i++) a[i] = px[i].a;
            byte[] wide = Grow(Grow(a, true), false);
            for (int i = 0; i < px.Length; i++)
            {
                float front = px[i].a / 255f, back = wide[i] / 255f * EdgeStrength * (1f - front), sum = front + back;
                if (sum <= 0f) continue;
                px[i] = new Color32(Mix(px[i].r, EdgeColor.r, front / sum), Mix(px[i].g, EdgeColor.g, front / sum),
                    Mix(px[i].b, EdgeColor.b, front / sum), (byte)(sum * 255f + 0.5f));
            }
        }

        private static byte Mix(byte front, byte back, float share) { return (byte)(front * share + back * (1f - share) + 0.5f); }

        // Every pixel takes the strongest value next to it (with or without the diagonals), so shapes grow by one pixel.
        private static byte[] Grow(byte[] a, bool diagonals)
        {
            var b = new byte[a.Length];
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    byte best = 0;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (!diagonals && dx != 0 && dy != 0) continue;
                            int nx = x + dx, ny = y + dy;
                            if (nx < 0 || ny < 0 || nx >= Size || ny >= Size) continue;
                            byte v = a[ny * Size + nx];
                            if (v > best) best = v;
                        }
                    b[y * Size + x] = best;
                }
            return b;
        }
    }
}
