// The menu's letters and line icons, out of Assets/ui.bin (baked by tools/ui_assets.py). No Unity in here.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace MonkeyRagdoll
{
    internal struct UiGlyph { public float Step; public short W, H, Left, Top; public int At; }

    /// <summary>One size of letters. Each letter was baked in Shifts sideways places, so words keep even gaps.</summary>
    internal sealed class UiFont
    {
        public const int Thin15 = 0, Thin17 = 1, Thin20 = 2, Bold15 = 3, Bold17 = 4, Bold20 = 5, Bold27 = 6, Bold44 = 7, Bold120 = 8, Bold330 = 9;

        public bool Bold;
        public int Px, Shifts;
        public UiGlyph[] Glyphs;
        public readonly short[] Of = new short[0x2200];              // letter -> place in Glyphs, -1 = none
        public UiKern Kern;

        public int Find(char c)
        {
            int g = c < Of.Length ? Of[c] : (short)-1;
            return g >= 0 ? g : Of['?'] >= 0 ? Of['?'] : 0;
        }

        /// <summary>How much closer (or further) these two stand, in pixels.</summary>
        public float Pair(char a, char b)
        {
            if (a >= Kern.Of.Length || b >= Kern.Of.Length) return 0f;
            int i = Kern.Of[a], j = Kern.Of[b];
            return i < 0 || j < 0 ? 0f : Kern.By[i * Kern.Count + j] * Px * Kern.One;
        }

        private readonly Dictionary<string, float> _wide = new Dictionary<string, float>(256);

        /// <summary>Width in pixels. Remembered, so asking every frame is cheap. Only for the thread that lays the page out.</summary>
        public float Wide(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0f;
            if (_wide.TryGetValue(s, out float w)) return w;
            for (int i = 0; i < s.Length; i++) w += Glyphs[Find(s[i])].Step + (i > 0 ? Pair(s[i - 1], s[i]) : 0f);
            if (_wide.Count > 600) _wide.Clear();
            return _wide[s] = w;
        }

        private readonly Dictionary<string, KeyValuePair<int, string>> _cut = new Dictionary<string, KeyValuePair<int, string>>(64);

        /// <summary>The text, cut off with three dots when it is wider than this.</summary>
        public string Fit(string s, float most)
        {
            if (Wide(s) <= most) return s;
            int key = (int)most;
            if (_cut.TryGetValue(s, out KeyValuePair<int, string> was) && was.Key == key) return was.Value;
            int n = s.Length;
            string cut = s;
            while (n > 0) { cut = s.Substring(0, --n).TrimEnd() + "\u2026"; if (Wide(cut) <= most) break; }
            if (_cut.Count > 300) _cut.Clear();
            _cut[s] = new KeyValuePair<int, string>(key, cut);
            return cut;
        }

        private readonly Dictionary<string, KeyValuePair<int, string[]>> _lines = new Dictionary<string, KeyValuePair<int, string[]>>(64);

        /// <summary>The text broken into lines no wider than this.</summary>
        public string[] Lines(string s, float most)
        {
            int key = (int)most;
            if (_lines.TryGetValue(s, out KeyValuePair<int, string[]> was) && was.Key == key) return was.Value;
            var all = new List<string>();
            string line = "";
            foreach (string word in s.Split(' '))
            {
                string longer = line.Length == 0 ? word : line + " " + word;
                if (line.Length > 0 && Wide(longer) > most) { all.Add(line); line = word; } else line = longer;
            }
            if (line.Length > 0) all.Add(line);
            if (_lines.Count > 200) _lines.Clear();
            string[] made = all.ToArray();
            _lines[s] = new KeyValuePair<int, string[]>(key, made);
            return made;
        }
    }

    internal sealed class UiKern { public int Count; public float One; public short[] By; public readonly short[] Of = new short[0x180]; }

    internal sealed class UiIcon { public string Name; public bool Filled; public float[][] Lines; public bool[] Closed; }      // points x, y in a 24 grid

    internal static class UiAssets
    {
        public static volatile bool Ready;
        public static UiFont[] Fonts;
        public static byte[] Ink;                                    // every letter's coverage
        public static UiIcon[] Icons;
        private static readonly object Gate = new object();

        /// <summary>Unpacks everything (some milliseconds): called on a page's own thread, once.</summary>
        public static void Load()
        {
            lock (Gate)
            {
                if (Ready) return;
                byte[] raw;
                using (Stream s = typeof(UiAssets).Assembly.GetManifestResourceStream("ui.bin"))
                {
                    if (s == null) throw new FileNotFoundException("ui.bin is not in the dll");
                    var head = new byte[8];
                    Read(s, head, 8);
                    if (head[0] != 'M' || head[1] != 'R' || head[2] != 'U' || head[3] != 'I') throw new InvalidDataException("ui.bin is something else");
                    raw = new byte[BitConverter.ToInt32(head, 4)];
                    using (var d = new DeflateStream(s, CompressionMode.Decompress)) Read(d, raw, raw.Length);
                }
                int at = 0;
                int U8() { return raw[at++]; }
                int U16() { at += 2; return raw[at - 2] | raw[at - 1] << 8; }
                int S16() { return (short)U16(); }
                int S32() { at += 4; return BitConverter.ToInt32(raw, at - 4); }

                var fonts = new UiFont[U8()];
                for (int f = 0; f < fonts.Length; f++)
                {
                    var font = fonts[f] = new UiFont { Bold = U8() != 0, Px = U16(), Shifts = U8() };
                    font.Glyphs = new UiGlyph[U16()];
                    for (int i = 0; i < font.Of.Length; i++) font.Of[i] = -1;
                    for (int g = 0; g < font.Glyphs.Length; g++)
                    {
                        int code = U16();
                        font.Glyphs[g] = new UiGlyph { Step = S16() / 64f, W = (short)U16(), H = (short)U16(), Left = (short)S16(), Top = (short)S16(), At = at };
                        at += font.Glyphs[g].W * font.Glyphs[g].H * font.Shifts;
                        if (code < font.Of.Length) font.Of[code] = (short)g;
                    }
                }
                var kerns = new UiKern[2];
                for (int k = 0; k < 2; k++)
                {
                    var kern = kerns[k] = new UiKern { One = 1f / U16(), Count = U16() };
                    for (int i = 0; i < kern.Of.Length; i++) kern.Of[i] = -1;
                    for (int i = 0; i < kern.Count; i++) { int code = U16(); if (code < kern.Of.Length) kern.Of[code] = (short)i; }
                    kern.By = new short[kern.Count * kern.Count];
                    for (int n = S32(); n > 0; n--) { int a = U16(), b = U16(); kern.By[a * kern.Count + b] = (short)S16(); }
                }
                foreach (UiFont font in fonts) font.Kern = kerns[font.Bold ? 1 : 0];
                var icons = new UiIcon[U16()];
                for (int i = 0; i < icons.Length; i++)
                {
                    int n = U8();
                    var icon = icons[i] = new UiIcon { Name = Encoding.ASCII.GetString(raw, at, n) };
                    at += n;
                    icon.Filled = U8() != 0;
                    icon.Lines = new float[U16()][];
                    icon.Closed = new bool[icon.Lines.Length];
                    for (int l = 0; l < icon.Lines.Length; l++)
                    {
                        icon.Closed[l] = U8() != 0;
                        var pts = icon.Lines[l] = new float[U16() * 2];
                        for (int p = 0; p < pts.Length; p++) pts[p] = S16() * 0.01f;
                    }
                }
                Ink = raw; Fonts = fonts; Icons = icons;
                Ico.Find();
                Ready = true;
            }
        }

        internal static void Read(Stream s, byte[] into, int count)
        {
            for (int at = 0; at < count;)
            {
                int n = s.Read(into, at, count - at);
                if (n <= 0) throw new EndOfStreamException();
                at += n;
            }
        }

        // ---- icons as coverage, one per size and line width; only the drawing threads ask
        private static readonly Dictionary<int, byte[]> Masks = new Dictionary<int, byte[]>();

        public static byte[] Mask(int icon, int size, float stroke)
        {
            int key = icon << 20 | size << 8 | (int)(stroke * 16f);
            lock (Masks)
            {
                if (Masks.TryGetValue(key, out byte[] m)) return m;
                return Masks[key] = Draw(Icons[icon], size, stroke);
            }
        }

        private static byte[] Draw(UiIcon icon, int size, float stroke)
        {
            var near = new float[size * size];
            for (int i = 0; i < near.Length; i++) near[i] = 1e9f;
            float k = size / 24f, half = stroke * 0.5f, reach = half + 1f;
            var m = new byte[size * size];
            for (int l = 0; l < icon.Lines.Length; l++)
            {
                float[] p = icon.Lines[l];
                int n = p.Length / 2, last = icon.Closed[l] ? n : n - 1;
                if (n == 1) last = 1;
                for (int i = 0; i < last; i++)
                {
                    int j = (i + 1) % n;
                    float ax = p[i * 2] * k, ay = p[i * 2 + 1] * k, dx = p[j * 2] * k - ax, dy = p[j * 2 + 1] * k - ay, len = dx * dx + dy * dy;
                    int x0 = Math.Max(0, (int)(Math.Min(ax, ax + dx) - reach)), x1 = Math.Min(size - 1, (int)(Math.Max(ax, ax + dx) + reach));
                    int y0 = Math.Max(0, (int)(Math.Min(ay, ay + dy) - reach)), y1 = Math.Min(size - 1, (int)(Math.Max(ay, ay + dy) + reach));
                    for (int y = y0; y <= y1; y++)
                        for (int x = x0; x <= x1; x++)
                        {
                            float px = x + 0.5f - ax, py = y + 0.5f - ay;
                            float t = len < 1e-8f ? 0f : Math.Max(0f, Math.Min(1f, (px * dx + py * dy) / len));
                            px -= dx * t; py -= dy * t;
                            float d = px * px + py * py;
                            if (d < near[y * size + x]) near[y * size + x] = d;
                        }
                }
            }
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float c = half + 0.5f - MathF.Sqrt(near[y * size + x]);
                    if (icon.Filled && Inside(icon, (x + 0.5f) / k, (y + 0.5f) / k)) c = 1f;
                    m[y * size + x] = (byte)(255f * Math.Max(0f, Math.Min(1f, c)) + 0.5f);
                }
            return m;
        }

        private static bool Inside(UiIcon icon, float x, float y)
        {
            bool inside = false;
            foreach (float[] p in icon.Lines)
                for (int i = 0, j = p.Length - 2; i < p.Length; j = i, i += 2)
                    if ((p[i + 1] > y) != (p[j + 1] > y) && x < (p[j] - p[i]) * (y - p[i + 1]) / (p[j + 1] - p[i + 1]) + p[i]) inside = !inside;
            return inside;
        }
    }

    /// <summary>The icons by name.</summary>
    internal static class Ico
    {
        public static int Settings, X, Plus, Minus, Reset, Check, Trash, Pencil, Back, Shift, Right, Left, Down, Repeat, Out, Person, Music, Hand, Point, Feet, Eye, ArrowUp, ArrowDown,
            Wheel, Lying, Hit, Play, Stop, Pause, Dot, UpDown, Across;

        internal static void Find()
        {
            Settings = Of("settings"); X = Of("x"); Plus = Of("plus"); Minus = Of("minus"); Reset = Of("rotate-ccw"); Check = Of("check"); Trash = Of("trash-2"); Pencil = Of("pencil");
            Back = Of("delete"); Shift = Of("arrow-big-up"); Right = Of("chevron-right"); Left = Of("chevron-left"); Down = Of("chevron-down"); Repeat = Of("repeat"); Out = Of("log-out");
            Person = Of("person-standing"); Music = Of("music"); Hand = Of("hand"); Point = Of("pointer"); Feet = Of("footprints"); Eye = Of("eye"); ArrowUp = Of("arrow-up"); ArrowDown = Of("arrow-down");
            Wheel = Of("wheel"); Lying = Of("down"); Hit = Of("hand-fist"); Play = Of("play"); Stop = Of("stop"); Pause = Of("pause"); Dot = Of("dot"); UpDown = Of("move-vertical"); Across = Of("move-horizontal");
        }

        private static int Of(string name)
        {
            for (int i = 0; i < UiAssets.Icons.Length; i++) if (UiAssets.Icons[i].Name == name) return i;
            return 0;
        }
    }
}
