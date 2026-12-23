// Turns the list into pixels: BGRA, colour multiplied by alpha, bottom row first. Every edge is worked out from its distance
// to the pixel's middle, so all shapes are smooth at any size and place.

using System;

namespace MonkeyRagdoll
{
    internal sealed class UiPainter
    {
        private readonly int _w, _h;
        private byte[] _p;
        private int _l, _t, _r, _b;                                  // where drawing is allowed right now
        private readonly byte[] _solid;                              // one line of the last solid colour, to copy from
        private uint _solidColor;
        private int _solidWide;

        // Light letters on black look thin when mixed plainly: their soft edges are lifted a little.
        private static readonly byte[] Fuller = Curve(0.80);
        private static byte[] Curve(double power)
        {
            var t = new byte[256];
            for (int i = 0; i < 256; i++) t[i] = (byte)Math.Round(255.0 * Math.Pow(i / 255.0, power));
            return t;
        }

        public UiPainter(int w, int h) { _w = w; _h = h; _solid = new byte[w * 4]; }

        public void Paint(byte[] into, UiCmd[] list, int count, UiRect area, bool linear)
        {
            _p = into;
            for (int y = area.T; y < area.B; y++) Array.Clear(into, At(area.L, y), (area.R - area.L) * 4);
            for (int i = 0; i < count; i++)
            {
                ref UiCmd c = ref list[i];
                _l = Math.Max(area.L, c.CutL); _t = Math.Max(area.T, c.CutT); _r = Math.Min(area.R, c.CutR); _b = Math.Min(area.B, c.CutB);
                if (_l >= _r || _t >= _b) continue;
                switch (c.Kind)
                {
                    case UiInk.Box: Box(c.X, c.Y, c.X + c.W, c.Y + c.H, c.R, 0f, c.Color); break;
                    case UiInk.Ring: Box(c.X, c.Y, c.X + c.W, c.Y + c.H, c.R, c.S, c.Color); break;
                    case UiInk.Line: Line(c.X, c.Y, c.W, c.H, c.S * 0.5f, c.Color); break;
                    case UiInk.Arc: Arc(ref c); break;
                    case UiInk.Text: Text(ref c); break;
                    case UiInk.Icon: Mask(UiAssets.Mask(c.Num, (int)c.W, c.S), 0, (int)c.W, (int)c.H, (int)c.X, (int)c.Y, c.Color, null); break;
                    case UiInk.Pic: Pic(ref c); break;
                    case UiInk.Slice: Slice(ref c); break;
                    case UiInk.Dial: Dial(ref c); break;
                }
            }
            if (linear) Linear(into, area);
        }

        private int At(int x, int y) { return ((_h - 1 - y) * _w + x) * 4; }

        /// <summary>Lays a colour over a pixel. a: 0..255, how much of it.</summary>
        private static void Over(byte[] p, int i, int b, int g, int r, int a)
        {
            if (a >= 255) { p[i] = (byte)b; p[i + 1] = (byte)g; p[i + 2] = (byte)r; p[i + 3] = 255; return; }
            if (a <= 0) return;
            int k = 255 - a, v;
            v = b * a + p[i] * k + 128; p[i] = (byte)((v + (v >> 8)) >> 8);
            v = g * a + p[i + 1] * k + 128; p[i + 1] = (byte)((v + (v >> 8)) >> 8);
            v = r * a + p[i + 2] * k + 128; p[i + 2] = (byte)((v + (v >> 8)) >> 8);
            v = 255 * a + p[i + 3] * k + 128; p[i + 3] = (byte)((v + (v >> 8)) >> 8);
        }

        /// <summary>A stretch of one row, x0 to x1, all covered the same.</summary>
        private void Run(int y, int x0, int x1, uint color, float cover)
        {
            if (x0 < _l) x0 = _l;
            if (x1 > _r) x1 = _r;
            if (x1 <= x0) return;
            int a = (int)((color >> 24) * cover + 0.5f), i = At(x0, y), n = x1 - x0;
            if (a <= 0) return;
            int b = (int)(color & 255), g = (int)(color >> 8 & 255), r = (int)(color >> 16 & 255);
            if (a >= 255)
            {
                if (_solidColor != color || _solidWide < n)
                {
                    if (_solidColor != color) _solidWide = 0;
                    for (int j = _solidWide * 4; j < n * 4; j += 4) { _solid[j] = (byte)b; _solid[j + 1] = (byte)g; _solid[j + 2] = (byte)r; _solid[j + 3] = 255; }
                    _solidColor = color; _solidWide = n;
                }
                Buffer.BlockCopy(_solid, 0, _p, i, n * 4);
                return;
            }
            for (int e = i + n * 4; i < e; i += 4) Over(_p, i, b, g, r, a);
        }

        // A rounded box, or (line > 0) its outline drawn inwards.
        private void Box(float x0, float y0, float x1, float y1, float round, float line, uint color)
        {
            float cx = (x0 + x1) * 0.5f, cy = (y0 + y1) * 0.5f, hx = (x1 - x0) * 0.5f - round, hy = (y1 - y0) * 0.5f - round;
            int left = (int)MathF.Floor(x0 - 0.5f), right = (int)MathF.Ceiling(x1 + 0.5f), top = Math.Max(_t, (int)MathF.Floor(y0 - 0.5f)), bottom = Math.Min(_b, (int)MathF.Ceiling(y1 + 0.5f));
            for (int y = top; y < bottom; y++)
            {
                float qy = MathF.Abs(y + 0.5f - cy) - hy;
                int band = (int)MathF.Ceiling(Math.Max(line, qy > -1f ? round : 0f)) + 2;
                int a = Math.Min(left + band, right), b = Math.Max(right - band, a);
                Edge(y, left, a, cx, hx, qy, round, line, color);
                Run(y, a, b, color, Cover(qy - round, line));
                Edge(y, b, right, cx, hx, qy, round, line, color);
            }
        }

        private void Edge(int y, int from, int to, float cx, float hx, float qy, float round, float line, uint color)
        {
            if (from < _l) from = _l;
            if (to > _r) to = _r;
            if (from >= to) return;
            int al = (int)(color >> 24), b = (int)(color & 255), g = (int)(color >> 8 & 255), r = (int)(color >> 16 & 255), i = At(from, y);
            for (int x = from; x < to; x++, i += 4)
            {
                float qx = MathF.Abs(x + 0.5f - cx) - hx;
                float d = qx > 0f && qy > 0f ? MathF.Sqrt(qx * qx + qy * qy) - round : Math.Max(qx, qy) - round;
                float c = Cover(d, line);
                if (c > 0f) Over(_p, i, b, g, r, (int)(al * c + 0.5f));
            }
        }

        private static float Cover(float d, float line)
        {
            float c = 0.5f - d;
            if (c <= 0f) return 0f;
            if (c > 1f) c = 1f;
            if (line > 0f) { float inner = 0.5f - (d + line); c -= inner <= 0f ? 0f : inner > 1f ? 1f : inner; }
            return c;
        }

        private void Line(float ax, float ay, float bx, float by, float half, uint color)
        {
            float dx = bx - ax, dy = by - ay, len = dx * dx + dy * dy, reach = half + 1f;
            int x0 = Math.Max(_l, (int)MathF.Floor(Math.Min(ax, bx) - reach)), x1 = Math.Min(_r, (int)MathF.Ceiling(Math.Max(ax, bx) + reach));
            int y0 = Math.Max(_t, (int)MathF.Floor(Math.Min(ay, by) - reach)), y1 = Math.Min(_b, (int)MathF.Ceiling(Math.Max(ay, by) + reach));
            int al = (int)(color >> 24), b = (int)(color & 255), g = (int)(color >> 8 & 255), r = (int)(color >> 16 & 255);
            float far = (half + 0.5f) * (half + 0.5f);
            for (int y = y0; y < y1; y++)
            {
                int i = At(x0, y);
                for (int x = x0; x < x1; x++, i += 4)
                {
                    float px = x + 0.5f - ax, py = y + 0.5f - ay;
                    float t = len < 1e-6f ? 0f : (px * dx + py * dy) / len;
                    t = t < 0f ? 0f : t > 1f ? 1f : t;
                    px -= dx * t; py -= dy * t;
                    float d = px * px + py * py;
                    if (d >= far) continue;
                    float c = half + 0.5f - MathF.Sqrt(d);
                    Over(_p, i, b, g, r, (int)(al * (c > 1f ? 1f : c) + 0.5f));
                }
            }
        }

        private void Arc(ref UiCmd c)
        {
            // Turned so that the arc's middle points along x and is the same on both sides.
            float half = c.S * 0.5f, cos = MathF.Cos(c.W), sin = MathF.Sin(c.W), ec = MathF.Cos(c.H), es = MathF.Sin(c.H), ex = ec * c.R, ey = es * c.R;
            UiRect a = c.Reach().Within(new UiRect(_l, _t, _r, _b));
            int al = (int)(c.Color >> 24), b = (int)(c.Color & 255), g = (int)(c.Color >> 8 & 255), r = (int)(c.Color >> 16 & 255);
            float inner = c.R - half - 1f, outer = c.R + half + 1f;
            inner = inner > 0f ? inner * inner : 0f; outer *= outer;
            bool whole = c.H >= 3.1415f;
            for (int y = a.T; y < a.B; y++)
            {
                int i = At(a.L, y);
                for (int x = a.L; x < a.R; x++, i += 4)
                {
                    float px = x + 0.5f - c.X, py = y + 0.5f - c.Y, m = px * px + py * py;
                    if (m < inner || m > outer) continue;
                    float u = px * cos + py * sin, v = MathF.Abs(py * cos - px * sin), d;
                    if (whole || v * ec < u * es) d = MathF.Abs(MathF.Sqrt(m) - c.R);
                    else d = MathF.Sqrt((u - ex) * (u - ex) + (v - ey) * (v - ey));
                    float k = half + 0.5f - d;
                    if (k > 0f) Over(_p, i, b, g, r, (int)(al * (k > 1f ? 1f : k) + 0.5f));
                }
            }
        }

        private void Slice(ref UiCmd c)
        {
            const float soft = 10f;                                   // the corners
            float cos = MathF.Cos(c.H), sin = MathF.Sin(c.H), hs = MathF.Sin(MathF.PI / 8f), hc = MathF.Cos(MathF.PI / 8f), off = c.S * 0.5f;
            float inner = c.W, outer = c.R, in2 = (inner + soft) * (inner + soft), out2 = (outer - soft) * (outer - soft), far = (outer + 1f) * (outer + 1f), near = (inner - 1f) * (inner - 1f);
            int al = (int)(c.Color >> 24), b = (int)(c.Color & 255), g = (int)(c.Color >> 8 & 255), r = (int)(c.Color >> 16 & 255);
            // The box around just this eighth.
            float l = 1e9f, t = 1e9f, rr = -1e9f, bb = -1e9f;
            for (int k = -2; k <= 2; k++)
            {
                float an = c.H + k * MathF.PI / 16f, ax = MathF.Cos(an), ay = MathF.Sin(an);
                l = Math.Min(l, Math.Min(ax * inner, ax * outer * 1.02f)); rr = Math.Max(rr, Math.Max(ax * inner, ax * outer * 1.02f));
                t = Math.Min(t, Math.Min(ay * inner, ay * outer * 1.02f)); bb = Math.Max(bb, Math.Max(ay * inner, ay * outer * 1.02f));
            }
            int x0 = Math.Max(_l, (int)(c.X + l) - 2), x1 = Math.Min(_r, (int)(c.X + rr) + 3), y0 = Math.Max(_t, (int)(c.Y + t) - 2), y1 = Math.Min(_b, (int)(c.Y + bb) + 3);
            for (int y = y0; y < y1; y++)
            {
                int i = At(x0, y);
                for (int x = x0; x < x1; x++, i += 4)
                {
                    float px = x + 0.5f - c.X, py = y + 0.5f - c.Y, m = px * px + py * py;
                    if (m > far || m < near) continue;
                    float u = px * cos + py * sin, v = MathF.Abs(py * cos - px * sin);
                    float side = v * hc - u * hs + off;               // distance past the straight side
                    if (side > 1f) continue;
                    if (side < -soft && m > in2 && m < out2) { Over(_p, i, b, g, r, al); continue; }
                    float len = MathF.Sqrt(m), ring = Math.Max(len - outer, inner - len), qx = side + soft, qy = ring + soft;
                    float d = qx > 0f && qy > 0f ? MathF.Sqrt(qx * qx + qy * qy) - soft : Math.Max(qx, qy) - soft;
                    float k = 0.5f - d;
                    if (k > 0f) Over(_p, i, b, g, r, (int)(al * (k > 1f ? 1f : k) + 0.5f));
                }
            }
        }

        private void Dial(ref UiCmd c)
        {
            int marks = c.Font;
            float line = Math.Max(1.6f, c.R * 0.035f), inner = c.R * 0.84f, outer = c.R - line;
            for (int i = 0; i < marks; i++)
            {
                float a = -MathF.PI * 0.5f + MathF.PI * 2f * i / marks, x = MathF.Cos(a), y = MathF.Sin(a);
                Line(c.X + x * inner, c.Y + y * inner, c.X + x * outer, c.Y + y * outer, line * 0.5f, i < c.Num ? c.Color : c.Color2);
            }
        }

        private void Text(ref UiCmd c)
        {
            UiFont f = UiAssets.Fonts[c.Font];
            string s = c.Text;
            float x = c.X;
            int y = (int)c.Y;
            int light = (int)(c.Color & 255) + (int)(c.Color >> 8 & 255) + (int)(c.Color >> 16 & 255);
            byte[] curve = light > 300 ? Fuller : null;
            for (int i = 0; i < s.Length; i++)
            {
                if (i > 0) x += f.Pair(s[i - 1], s[i]);
                ref UiGlyph g = ref f.Glyphs[f.Find(s[i])];
                if (g.W > 0)
                {
                    float at = x + 0.5f / f.Shifts;
                    int whole = (int)MathF.Floor(at), shift = (int)((at - whole) * f.Shifts);
                    Mask(UiAssets.Ink, g.At + shift * g.W * g.H, g.W, g.H, whole + g.Left, y - g.Top, c.Color, curve);
                }
                x += g.Step;
            }
        }

        private void Mask(byte[] m, int from, int w, int h, int x, int y, uint color, byte[] curve)
        {
            int x0 = Math.Max(_l, x), x1 = Math.Min(_r, x + w), y0 = Math.Max(_t, y), y1 = Math.Min(_b, y + h);
            if (x0 >= x1) return;
            int al = (int)(color >> 24), b = (int)(color & 255), g = (int)(color >> 8 & 255), r = (int)(color >> 16 & 255);
            for (int py = y0; py < y1; py++)
            {
                int i = At(x0, py), k = from + (py - y) * w + x0 - x;
                for (int px = x0; px < x1; px++, i += 4, k++)
                {
                    int c = m[k];
                    if (c == 0) continue;
                    if (curve != null) c = curve[c];
                    if (al < 255) c = c * al / 255;
                    Over(_p, i, b, g, r, c);
                }
            }
        }

        // A moving picture's frame, stretched: light and solidity per dot, the fur parts take the fur colour.
        private void Pic(ref UiCmd c)
        {
            byte[] d = c.Pic.Dots(c.Num, out int from);
            if (d == null) return;
            int n = c.Pic.Size;
            float step = n / c.W;
            // Only where the monkey ever is in this picture.
            int x0 = Math.Max(_l, (int)(c.X + (c.Pic.L - 2f) / step)), x1 = Math.Min(_r, (int)(c.X + (c.Pic.R + 2f) / step) + 1);
            int y0 = Math.Max(_t, (int)(c.Y + (c.Pic.T - 2f) / step)), y1 = Math.Min(_b, (int)(c.Y + (c.Pic.B + 2f) / step) + 1);
            if (x0 >= x1 || y0 >= y1) return;
            _solidity = (c.Color2 >> 24) / 255f; _furB = c.Color & 255; _furG = c.Color >> 8 & 255; _furR = c.Color >> 16 & 255;
            if (step < 0.85f) { Bigger(d, from, n, step, c.X, c.Y, x0, y0, x1, y1); return; }
            // Much smaller than it was made: more looks per pixel, or fine parts flicker.
            int looks = step > 1.35f ? step > 2.6f ? 3 : 2 : 1;
            float share = 1f / (looks * looks * 15f);
            for (int y = y0; y < y1; y++)
            {
                int i = At(x0, y);
                for (int x = x0; x < x1; x++, i += 4)
                {
                    float sa = 0f, sl = 0f, sf = 0f;                 // solidity, light x solidity, light x solidity x fur
                    for (int ly = 0; ly < looks; ly++)
                        for (int lx = 0; lx < looks; lx++)
                        {
                            float u = (x + (lx + 0.5f) / looks - c.X) * step - 0.5f, v = (y + (ly + 0.5f) / looks - c.Y) * step - 0.5f;
                            int iu = (int)MathF.Floor(u), iv = (int)MathF.Floor(v);
                            if (iu < 0 || iv < 0 || iu >= n - 1 || iv >= n - 1) continue;
                            u -= iu; v -= iv;
                            int k = from + (iv * n + iu) * 2, k2 = k + n * 2;
                            int s00 = d[k + 1], s10 = d[k + 3], s01 = d[k2 + 1], s11 = d[k2 + 3];
                            if ((s00 | s10 | s01 | s11) < 16) continue;
                            float w00 = (1f - u) * (1f - v) * (s00 >> 4), w10 = u * (1f - v) * (s10 >> 4), w01 = (1f - u) * v * (s01 >> 4), w11 = u * v * (s11 >> 4);
                            sa += w00 + w10 + w01 + w11;
                            w00 *= d[k]; w10 *= d[k + 2]; w01 *= d[k2]; w11 *= d[k2 + 2];
                            sl += w00 + w10 + w01 + w11;
                            sf += w00 * (s00 & 15) + w10 * (s10 & 15) + w01 * (s01 & 15) + w11 * (s11 & 15);
                        }
                    if (sa > 0.05f) Fur(i, sa * share, sl / sa, sf * (1f / 15f) / sa);
                }
            }
        }

        private float _solidity, _furB, _furG, _furR;

        private void Fur(int i, float solid, float light, float fur)
        {
            float grey = light - fur, shine = fur > 200f ? fur - 200f : 0f, tint = fur * (1f / 215f);        // the brightest fur goes a little towards white
            int b = (int)(grey + _furB * tint + shine), g = (int)(grey + _furG * tint + shine), r = (int)(grey + _furR * tint + shine);
            Over(_p, i, b > 255 ? 255 : b < 0 ? 0 : b, g > 255 ? 255 : g < 0 ? 0 : g, r > 255 ? 255 : r < 0 ? 0 : r, (int)(solid * _solidity * 255f + 0.5f));
        }

        // Drawn bigger than it was made: smooth curves between the dots (four by four), then the outline is drawn tight again. Sideways first, then down.
        private float[] _mid = new float[0], _wx = new float[0];
        private int[] _ix = new int[0];

        private void Bigger(byte[] d, int from, int n, float step, float px, float py, int x0, int y0, int x1, int y1)
        {
            int w = x1 - x0, r0 = Math.Max(0, (int)((y0 + 0.5f - py) * step - 0.5f) - 2), r1 = Math.Min(n, (int)((y1 + 0.5f - py) * step - 0.5f) + 4), rows = r1 - r0;
            if (rows <= 0) return;
            if (_wx.Length < w * 4) { _wx = new float[w * 4]; _ix = new int[w]; }
            if (_mid.Length < rows * w * 3) _mid = new float[rows * w * 3];
            for (int x = 0; x < w; x++)
            {
                float u = (x + x0 + 0.5f - px) * step - 0.5f;
                int iu = (int)MathF.Floor(u);
                _ix[x] = iu - 1;
                Weights(u - iu, _wx, x * 4);
            }
            for (int r = 0; r < rows; r++)
            {
                int line = from + (r + r0) * n * 2, o = r * w * 3;
                for (int x = 0; x < w; x++, o += 3)
                {
                    float sa = 0f, sl = 0f, sf = 0f;
                    int k = _ix[x];
                    for (int j = 0; j < 4; j++, k++)
                    {
                        if (k < 0 || k >= n) continue;
                        int v = d[line + k * 2 + 1];
                        if (v < 16) continue;
                        float a = _wx[x * 4 + j] * (v >> 4), l = a * d[line + k * 2];
                        sa += a; sl += l; sf += l * (v & 15);
                    }
                    _mid[o] = sa; _mid[o + 1] = sl; _mid[o + 2] = sf;
                }
            }
            var wy = _wy;
            float tight = Math.Min(2.2f, 1.05f / step);
            for (int y = y0; y < y1; y++)
            {
                float v = (y + 0.5f - py) * step - 0.5f;
                int iv = (int)MathF.Floor(v), i = At(x0, y);
                Weights(v - iv, wy, 0);
                for (int x = 0; x < w; x++, i += 4)
                {
                    float sa = 0f, sl = 0f, sf = 0f;
                    for (int j = 0; j < 4; j++)
                    {
                        int r = iv - 1 + j - r0;
                        if (r < 0 || r >= rows) continue;
                        int o = (r * w + x) * 3;
                        float m = _mid[o];
                        if (m == 0f) continue;
                        float k = wy[j];
                        sa += k * m; sl += k * _mid[o + 1]; sf += k * _mid[o + 2];
                    }
                    if (sa <= 0.6f) continue;
                    float solid = (sa * (1f / 15f) - 0.5f) * tight + 0.5f;
                    if (solid > 0.004f) Fur(i, solid > 1f ? 1f : solid, sl / sa, sf * (1f / 15f) / sa);
                }
            }
        }
        private readonly float[] _wy = new float[4];

        // Mitchell's curve: smooth without looking washed out.
        private static void Weights(float t, float[] w, int at)
        {
            float a = 1f + t, b = t, c = 1f - t, d = 2f - t;
            w[at] = Far(a); w[at + 1] = Close(b); w[at + 2] = Close(c); w[at + 3] = Far(d);
        }
        private static float Close(float x) { return (7f * x * x * x - 12f * x * x + 16f / 3f) / 6f; }
        private static float Far(float x) { return (-7f / 3f * x * x * x + 12f * x * x - 20f * x + 32f / 3f) / 6f; }

        // ---- see-through pixels for a game that mixes in linear light

        private static byte[] _linear;

        /// <summary>[alpha x 256 + value]: what the graphics card must read so that its own decoding gives exactly colour x alpha. The same as in Slopalytics' WebHost.</summary>
        private static byte[] LinearTable()
        {
            if (_linear != null) return _linear;
            var t = new byte[65536];
            for (int a = 1; a < 256; a++)
            {
                double fa = a / 255.0;
                for (int v = 0; v < 256; v++)
                {
                    double c = Math.Min(1.0, v / (double)a), lin = c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4), p = lin * fa;
                    double e = p <= 0.0031308 ? p * 12.92 : 1.055 * Math.Pow(p, 1.0 / 2.4) - 0.055;
                    t[a * 256 + v] = (byte)Math.Round(Math.Max(0.0, Math.Min(1.0, e)) * 255.0);
                }
            }
            return _linear = t;
        }

        private void Linear(byte[] p, UiRect area)
        {
            byte[] t = LinearTable();
            for (int y = area.T; y < area.B; y++)
            {
                int i = At(area.L, y), e = i + (area.R - area.L) * 4;
                for (; i < e; i += 4)
                {
                    int a = p[i + 3];
                    if (a == 255 || a == 0) continue;
                    a <<= 8;
                    p[i] = t[a + p[i]]; p[i + 1] = t[a + p[i + 1]]; p[i + 2] = t[a + p[i + 2]];
                }
            }
        }
    }
}
