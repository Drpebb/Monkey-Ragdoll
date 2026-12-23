// What a page looks like, as a list of things to draw. The page writes the list anew every frame; only what changed
// against the list before is painted again (UiSurface).

using System;

namespace MonkeyRagdoll
{
    internal enum UiInk : byte { Box, Ring, Line, Arc, Text, Icon, Pic, Slice, Dial }

    internal struct UiCmd
    {
        public UiInk Kind;
        public byte Font;                                            // text: which size. dial: how many marks
        public short Num;                                            // icon: which. picture: which frame. dial: how many marks are lit
        public float X, Y, W, H, R, S;                               // box: place, corner, line. line: W, H = the other end. arc: W = middle angle, H = half the angle. slice: W = inner edge, H = middle angle, S = gap
        public uint Color, Color2;                                   // 0xAARRGGBB, not multiplied. picture: Color = fur, Color2's alpha = how solid
        public short CutL, CutT, CutR, CutB;                         // draws only inside this
        public string Text;
        public UiClip Pic;

        public static bool Same(ref UiCmd a, ref UiCmd b)
        {
            return a.Kind == b.Kind && a.X == b.X && a.Y == b.Y && a.Color == b.Color && a.W == b.W && a.H == b.H && a.Num == b.Num && a.Font == b.Font && a.R == b.R && a.S == b.S
                && a.Color2 == b.Color2 && a.CutL == b.CutL && a.CutT == b.CutT && a.CutR == b.CutR && a.CutB == b.CutB && ReferenceEquals(a.Pic, b.Pic)
                && (ReferenceEquals(a.Text, b.Text) || string.Equals(a.Text, b.Text));
        }

        /// <summary>The pixels it can touch.</summary>
        public UiRect Reach()
        {
            float l = X, t = Y, r = X + W, b = Y + H;
            switch (Kind)
            {
                case UiInk.Line: l = Math.Min(X, W) - S; r = Math.Max(X, W) + S; t = Math.Min(Y, H) - S; b = Math.Max(Y, H) + S; break;
                case UiInk.Arc: l = X - R - S; r = X + R + S; t = Y - R - S; b = Y + R + S; break;
                case UiInk.Slice: case UiInk.Dial: l = X - R; r = X + R; t = Y - R; b = Y + R; break;
                case UiInk.Text: { int px = UiAssets.Fonts[Font].Px; l = X - px * 0.2f; r = X + W + px * 0.2f; t = Y - px * 1.05f; b = Y + px * 0.35f; break; }
            }
            return new UiRect(Math.Max(CutL, (int)MathF.Floor(l) - 1), Math.Max(CutT, (int)MathF.Floor(t) - 1), Math.Min(CutR, (int)MathF.Ceiling(r) + 1), Math.Min(CutB, (int)MathF.Ceiling(b) + 1));
        }
    }

    internal struct UiRect
    {
        public int L, T, R, B;
        public UiRect(int l, int t, int r, int b) { L = l; T = t; R = r; B = b; }
        public bool Empty { get { return R <= L || B <= T; } }
        public int Area { get { return Empty ? 0 : (R - L) * (B - T); } }
        public bool Has(float x, float y) { return x >= L && x < R && y >= T && y < B; }
        public UiRect Within(UiRect o) { return new UiRect(Math.Max(L, o.L), Math.Max(T, o.T), Math.Min(R, o.R), Math.Min(B, o.B)); }
        public UiRect With(UiRect o) { return new UiRect(Math.Min(L, o.L), Math.Min(T, o.T), Math.Max(R, o.R), Math.Max(B, o.B)); }
    }

    internal sealed class UiSheet
    {
        public UiCmd[] Items = new UiCmd[512];
        public int Count;
        public float Alpha = 1f, Dx, Dy;                             // everything written now gets this
        public UiRect Cut;
        private readonly UiRect[] _cuts = new UiRect[8];
        private int _cutsUsed;

        public void Start(int w, int h) { Count = 0; Alpha = 1f; Dx = Dy = 0f; Cut = new UiRect(0, 0, w, h); _cutsUsed = 0; }
        public void PushCut(float x, float y, float w, float h)
        {
            _cuts[_cutsUsed++] = Cut;
            Cut = Cut.Within(new UiRect((int)(x + Dx), (int)(y + Dy), (int)(x + w + Dx), (int)(y + h + Dy)));
        }
        public void PopCut() { Cut = _cuts[--_cutsUsed]; }

        private uint Dim(uint c) { return Alpha >= 1f ? c : (c & 0xFFFFFF) | (uint)((c >> 24) * Alpha + 0.5f) << 24; }

        private void Add(ref UiCmd c)
        {
            if (Cut.Empty || (c.Color >> 24 == 0 && c.Kind != UiInk.Pic && c.Kind != UiInk.Dial)) return;
            c.CutL = (short)Cut.L; c.CutT = (short)Cut.T; c.CutR = (short)Cut.R; c.CutB = (short)Cut.B;
            if (c.Reach().Empty) return;
            if (Count == Items.Length) Array.Resize(ref Items, Count * 2);
            Items[Count++] = c;
        }

        public void Box(float x, float y, float w, float h, float round, uint color)
        {
            if (w <= 0f || h <= 0f) return;
            var c = new UiCmd { Kind = UiInk.Box, X = x + Dx, Y = y + Dy, W = w, H = h, R = Math.Min(round, Math.Min(w, h) * 0.5f), Color = Dim(color) };
            Add(ref c);
        }

        /// <summary>An outline, drawn inside the box.</summary>
        public void Ring(float x, float y, float w, float h, float round, float line, uint color)
        {
            var c = new UiCmd { Kind = UiInk.Ring, X = x + Dx, Y = y + Dy, W = w, H = h, R = Math.Min(round, Math.Min(w, h) * 0.5f), S = line, Color = Dim(color) };
            Add(ref c);
        }

        public void Disc(float cx, float cy, float r, uint color) { Box(cx - r, cy - r, r * 2f, r * 2f, r, color); }

        public void Line(float x0, float y0, float x1, float y1, float line, uint color)
        {
            var c = new UiCmd { Kind = UiInk.Line, X = x0 + Dx, Y = y0 + Dy, W = x1 + Dx, H = y1 + Dy, S = line, Color = Dim(color) };
            Add(ref c);
        }

        /// <summary>Part of a circle with round ends. Angles in radians, 0 = right, clockwise.</summary>
        public void Arc(float cx, float cy, float r, float from, float to, float line, uint color)
        {
            var c = new UiCmd { Kind = UiInk.Arc, X = cx + Dx, Y = cy + Dy, R = r, W = (from + to) * 0.5f, H = (to - from) * 0.5f, S = line, Color = Dim(color) };
            Add(ref c);
        }

        /// <summary>One eighth of a ring with soft corners.</summary>
        public void Slice(float cx, float cy, float inner, float outer, float middle, float gap, uint color)
        {
            var c = new UiCmd { Kind = UiInk.Slice, X = cx + Dx, Y = cy + Dy, R = outer, W = inner, H = middle, S = gap, Color = Dim(color) };
            Add(ref c);
        }

        /// <summary>A ring of short marks, the first ones lit.</summary>
        public void Dial(float cx, float cy, float r, int marks, int lit, uint on, uint off)
        {
            var c = new UiCmd { Kind = UiInk.Dial, X = cx + Dx, Y = cy + Dy, R = r, Font = (byte)marks, Num = (short)lit, Color = Dim(on), Color2 = Dim(off) };
            Add(ref c);
        }

        /// <summary>y is the middle of the capital letters.</summary>
        public void Text(float x, float y, string s, int font, uint color)
        {
            if (string.IsNullOrEmpty(s)) return;
            UiFont f = UiAssets.Fonts[font];
            var c = new UiCmd { Kind = UiInk.Text, X = x + Dx, Y = MathF.Round(y + Dy + f.Px * 0.35f), W = f.Wide(s), Font = (byte)font, Text = s, Color = Dim(color) };
            Add(ref c);
        }

        public void Icon(int icon, float cx, float cy, int size, float line, uint color)
        {
            var c = new UiCmd { Kind = UiInk.Icon, X = MathF.Round(cx + Dx - size * 0.5f), Y = MathF.Round(cy + Dy - size * 0.5f), W = size, H = size, S = line, Num = (short)icon, Color = Dim(color) };
            Add(ref c);
        }

        public void Pic(UiClip clip, int frame, float x, float y, float size, uint fur, float solid)
        {
            uint a = (uint)(255f * solid * Alpha + 0.5f);
            if (a == 0) return;
            var c = new UiCmd { Kind = UiInk.Pic, X = x + Dx, Y = y + Dy, W = size, H = size, Num = (short)frame, Pic = clip, Color = fur | 0xFF000000, Color2 = a << 24 };
            Add(ref c);
        }
    }
}
