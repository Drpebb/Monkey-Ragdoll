// The emote wheel: eight slices around a middle that names the pick. Drawn the same in the menu (MenuPages.cs) and in the game.

using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace MonkeyRagdoll
{
    internal static class WheelArt
    {
        public const float Inner = 0.365f;                           // where the slices start, as a part of the wheel's size

        /// <summary>Which slice lies in this direction from the middle. 0 = up, then clockwise.</summary>
        public static int At(float dx, float dy)
        {
            float a = MathF.Atan2(dx, -dy) / (MathF.PI * 2f) * 8f;
            return ((int)MathF.Floor(a + 0.5f) + 8) % 8;
        }

        public static void Base(UiSheet s, float cx, float cy, float r) { s.Disc(cx, cy, r, 0xFF050505); }

        /// <summary>One slice. lift 0..1: picked. warm 0..1: the pointer is on it. Gives back where its picture goes.</summary>
        public static void Slot(UiSheet s, float cx, float cy, float r, int i, WheelLook look, float lift, float warm, out float px, out float py, out float size)
        {
            float a = -MathF.PI * 0.5f + i * MathF.PI * 0.25f, inner = r * Inner, outer = r * (0.965f + 0.035f * lift);
            bool empty = look.Ids[i] == null;
            uint c = Mix(Mix(empty ? 0xFF0F0F0Fu : 0xFF1B1B1Bu, 0xFF2C2C2C, warm), 0xFFF4F4F4, lift);
            s.Slice(cx, cy, inner, outer, a, 7f, c);
            float at = r * (0.672f + 0.012f * lift);
            px = cx + MathF.Cos(a) * at; py = cy + MathF.Sin(a) * at;
            size = r * (0.46f + 0.05f * lift);                        // the space for it
            if (look.Playing != null && look.Playing == look.Ids[i])      // what plays now: a white rim
                s.Arc(cx, cy, outer - 9f, a - 0.27f, a + 0.27f, 4.5f, lift > 0.5f ? 0xFF0A0A0A : 0xFFF4F4F4);
        }

        /// <summary>Your own emotes have no picture: their name instead.</summary>
        public static void Name(UiSheet s, float px, float py, float r, string name, bool dark)
        {
            if (name == null) return;
            int font = UiFont.Bold20;
            UiFont f = UiAssets.Fonts[font];
            string[] lines = f.Lines(name, r * 0.42f);
            if (lines.Length > 2 || f.Wide(lines[0]) > r * 0.42f) { font = UiFont.Bold17; f = UiAssets.Fonts[font]; lines = f.Lines(name, r * 0.42f); }
            int n = Math.Min(3, lines.Length);
            for (int k = 0; k < n; k++)
            {
                string line = f.Fit(lines[k], r * 0.42f);
                s.Text(px - f.Wide(line) * 0.5f, py + (k - (n - 1) * 0.5f) * (font == UiFont.Bold20 ? 25f : 22f), line, font, dark ? 0xFF0A0A0A : 0xFFE8E8E8);
            }
        }

        public static void Middle(UiSheet s, float cx, float cy, float r, string name, WheelLook look, bool hint)
        {
            float room = r * 0.62f;
            int font = UiFont.Bold27;
            if (!string.IsNullOrEmpty(name))
            {
                UiFont f = UiAssets.Fonts[font];
                string[] lines = f.Lines(name, room);
                if (lines.Length > 2 || f.Wide(lines[0]) > room) { font = UiFont.Bold20; f = UiAssets.Fonts[font]; lines = f.Lines(name, room); }
                int n = Math.Min(2, lines.Length);
                float line = font == UiFont.Bold27 ? 32f : 25f;
                for (int k = 0; k < n; k++) { string t = f.Fit(lines[k], room); s.Text(cx - f.Wide(t) * 0.5f, cy + (k - (n - 1) * 0.5f) * line - (look.Pages > 1 ? 8f : 0f), t, font, 0xFFF4F4F4); }
            }
            if (look.Pages < 2) return;
            float step = 16f, x = cx - (look.Pages - 1) * step * 0.5f, y = cy + r * 0.17f;
            for (int k = 0; k < look.Pages; k++) s.Disc(x + k * step, y, k == look.Page ? 4.5f : 3.5f, k == look.Page ? 0xFFF4F4F4 : 0xFF4A4A4A);
            if (!hint) return;
            string a = "Click for", b = "the next page";
            UiFont small = UiAssets.Fonts[UiFont.Thin15];
            s.Text(cx - small.Wide(a) * 0.5f, y + 23f, a, UiFont.Thin15, 0xFFA6A6A6);
            s.Text(cx - small.Wide(b) * 0.5f, y + 41f, b, UiFont.Thin15, 0xFFA6A6A6);
        }

        private static uint Mix(uint a, uint b, float t)
        {
            if (t <= 0f) return a;
            if (t >= 1f) return b;
            uint r = 0;
            for (int k = 0; k < 32; k += 8) { float x = a >> k & 255, y = b >> k & 255; r |= (uint)(x + (y - x) * t + 0.5f) << k; }
            return r;
        }
    }

    /// <summary>The wheel as it hangs in the game: Set what it shows, then take the picture. See-through around it.</summary>
    internal sealed class WheelPage
    {
        public const int Size = 640;                                 // square

        private readonly UiSurface _screen = new UiSurface(Size, Size, "MonkeyRagdoll wheel");
        private readonly WheelLook _look = new WheelLook();
        private readonly float[] _lift = new float[8], _seen = new float[8], _at = new float[8];
        internal Func<double> Clock;
        internal UiSurface Surface { get { return _screen; } }
        private double _then;

        /// <summary>Set it when the game mixes the texture in linear light (this game does): only the soft rim changes.</summary>
        public bool LinearBlend { get { return _screen.LinearBlend; } set { _screen.LinearBlend = value; } }

        public WheelPage()
        {
            long from = Stopwatch.GetTimestamp();
            Clock = () => (Stopwatch.GetTimestamp() - from) / (double)Stopwatch.Frequency;
        }

        public void Destroy() { _screen.Destroy(); }

        /// <summary>Copied, so the caller may change its own one freely.</summary>
        public void Set(WheelLook look)
        {
            for (int i = 0; i < 8; i++)
            {
                if (_look.Ids[i] != look.Ids[i] || _look.Page != look.Page) { _seen[i] = 0f; _at[i] = -1f; }
                _look.Ids[i] = look.Ids[i]; _look.Names[i] = look.Names[i];
            }
            _look.Picked = look.Picked; _look.Page = look.Page; _look.Pages = look.Pages; _look.Playing = look.Playing; _look.Fur = look.Fur & 0xFFFFFF;
        }

        public bool Picture(out byte[] pixels, out int firstRow, out int endRow)
        {
            bool got = _screen.Take(out pixels, out firstRow, out endRow);
            if (!UiAssets.Ready) return got;
            double now = Clock();
            float dt = (float)Math.Max(0.0, Math.Min(0.05, now - _then)), ease = 1f - MathF.Exp(-dt * 30f);
            _then = now;
            const float c = Size * 0.5f, r = Size * 0.5f - 6f;
            UiSheet s = _screen.Next;
            s.Start(Size, Size);
            WheelArt.Base(s, c, c, r);
            // The picked one goes last: it reaches over its neighbours a little.
            for (int k = 0; k < 9; k++)
            {
                int i = k < 8 ? k : _look.Picked;
                if (i < 0 || i > 7 || (k < 8 && i == _look.Picked)) continue;
                bool picked = i == _look.Picked;
                float to = picked ? 1f : 0f;
                _lift[i] += (to - _lift[i]) * ease;
                if (Math.Abs(to - _lift[i]) < 0.02f) _lift[i] = to;
                WheelArt.Slot(s, c, c, r, i, _look, _lift[i], 0f, out float px, out float py, out float size);
                string id = _look.Ids[i];
                if (id == null) continue;
                UiClip clip = UiClips.Find(id);
                if (clip == null) { WheelArt.Name(s, px, py, r, _look.Names[i], _lift[i] > 0.5f); continue; }
                bool moves = picked || id == _look.Playing, ready = UiClips.Ready(clip, false, out bool asked), all = false;
                if (asked) _screen.Wake();
                if (ready && moves) { all = UiClips.Ready(clip, true, out asked); if (asked) _screen.Wake(); }
                if (!ready) continue;
                _seen[i] = _seen[i] > 0.96f ? 1f : _seen[i] + (1f - _seen[i]) * ease;
                int frame = UiClip.Rest;
                if (all)
                {
                    if (_at[i] < 0f) _at[i] = clip.Loops ? clip.Still / (float)clip.Rate : 0f;
                    _at[i] += dt;
                    frame = (int)(_at[i] * clip.Rate);
                    if (clip.Loops) frame %= clip.Frames;
                    else if (frame >= clip.Frames) { frame = clip.Frames - 1; if (_at[i] > clip.Seconds + 0.6f) _at[i] = 0f; }
                }
                else if (!moves) _at[i] = -1f;
                clip.Frame(size, size, 0.6f, 1.45f, 1.15f, false, out float k2, out float mx, out float my);
                s.Pic(clip, frame, MathF.Round(px - mx * k2), MathF.Round(py - my * k2), clip.Size * k2, _look.Fur, _seen[i]);
            }
            WheelArt.Middle(s, c, c, r, _look.Picked >= 0 && _look.Picked < 8 ? _look.Names[_look.Picked] ?? "Empty" : "", _look, true);
            _screen.Give();
            return got;
        }
    }
}
