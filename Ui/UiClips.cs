// The moving pictures of the moves and emotes, out of previews.bin: "MRPV", int32 how many, per picture: byte length + id, byte frames,
// byte frames a second, uint16 size, byte 1 = loops, int32 packed length, raw deflate of frames x size x size x 2 bytes (light; high 4
// bits how solid, low 4 how much fur). Top row first.
//
// A picture at rest needs one frame, so only that one is kept (50 KB); all frames are unpacked while it moves, and forgotten after.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace MonkeyRagdoll
{
    internal sealed class UiClip
    {
        public const int Rest = -1, First = -2, Last = -3;           // frames that are kept: the telling one, and (only where asked for) both ends

        public string Id;
        public int Frames, Rate, Size;
        public bool Loops;
        public int Still;                                            // which frame it shows at rest; known once Kept is there
        public float L, T, R, B;                                     // the monkey's outline over all frames, in the picture's own dots
        public float SL, ST, SR, SB;                                 // the same for the frame it rests on
        public volatile byte[] Kept, All;
        internal long At, Seen, Moved;                               // where it is packed; when it was last shown, and shown moving
        internal int Packed;
        internal bool Asked, Broken;
        internal bool Ends;                                          // keeps its first and last frame too
        public float Seconds { get { return Frames / (float)Math.Max(1, Rate); } }

        public const float Floor = 146f;                             // where the monkeys stand in their pictures

        /// <summary>
        /// How big, and which of its dots goes in the middle of a space of w x h. The resting frame counts; what reaches out only while it
        /// moves may go over the edge by this much (1.2 = a fifth). stand: from the common ground up, my is then the ground.
        /// </summary>
        public void Frame(float w, float h, float least, float most, float over, bool stand, out float k, out float mx, out float my)
        {
            k = Math.Min(w / (SR - SL), h / ((stand ? Floor : SB) - ST));
            k = Math.Min(k, over * Math.Min(w / (R - L), h / ((stand ? Floor : B) - T)));
            k = Math.Max(least, Math.Min(most, k));
            mx = Middle(SL, SR, L, R, w / k);
            my = stand ? Floor : Middle(ST, SB, T, B, h / k);
        }

        // The middle of the resting frame, moved over where that keeps the whole movement inside.
        private static float Middle(float a, float b, float from, float to, float room)
        {
            float m = (a + b) * 0.5f;
            return to - from > room ? m : Math.Max(to - room * 0.5f, Math.Min(from + room * 0.5f, m));
        }

        /// <summary>The dots of a frame and where they start, or null.</summary>
        public byte[] Dots(int frame, out int from)
        {
            int one = Size * Size * 2;
            byte[] d = frame < 0 ? Kept : All;
            from = (frame < 0 ? -1 - frame : frame) * one;
            if (d == null && frame >= 0) { d = Kept; from = 0; }     // forgotten in between: better the resting one than a hole
            return d != null && from + one <= d.Length ? d : null;
        }
    }

    internal static class UiClips
    {
        private static readonly object Gate = new object();
        private static readonly Dictionary<string, UiClip> All = new Dictionary<string, UiClip>();
        private static readonly List<UiClip> Asked = new List<UiClip>();
        private static readonly List<byte[]> Spare = new List<byte[]>();             // arrays to use again: big ones are hard on the game's garbage collector
        private static bool _loaded, _holding;

        private static long Now { get { return Stopwatch.GetTimestamp(); } }
        private static readonly long Second = Stopwatch.Frequency;

        /// <summary>Reads where every picture is. A missing or broken file means no pictures, nothing else.</summary>
        public static string Load()
        {
            lock (Gate)
            {
                if (_loaded) return null;
                _loaded = true;
                try
                {
                    using (Stream s = File())
                    {
                        if (s == null) return "previews.bin is not in the dll: the menu has no pictures";
                        using (var r = new BinaryReader(s))
                        {
                            if (r.ReadUInt32() != 0x5650524D) return "previews.bin is something else";
                            for (int n = r.ReadInt32(); n > 0; n--)
                            {
                                string id = Encoding.UTF8.GetString(r.ReadBytes(r.ReadByte()));
                                var c = new UiClip { Id = id, Frames = r.ReadByte(), Rate = r.ReadByte(), Size = r.ReadUInt16(), Loops = r.ReadByte() != 0, Packed = r.ReadInt32(), Ends = id == "limp" };
                                c.At = s.Position;
                                s.Seek(c.Packed, SeekOrigin.Current);
                                if (c.Frames > 0 && c.Size > 1) All[id] = c;
                            }
                        }
                    }
                }
                catch (Exception e) { return "previews.bin: " + e.Message; }
                return null;
            }
        }

        private static Stream File() { return typeof(UiClips).Assembly.GetManifestResourceStream("previews.bin"); }

        public static UiClip Find(string id) { UiClip c; return id != null && All.TryGetValue(id, out c) ? c : null; }

        /// <summary>True when it can be drawn now (moving: with every frame). Else it is asked for, and comes within some milliseconds.</summary>
        public static bool Ready(UiClip c, bool moving, out bool asked)
        {
            asked = false;
            if (c == null || c.Broken) return false;
            lock (Gate)
            {
                c.Seen = Now;
                if (moving) c.Moved = c.Seen;
                if ((moving ? c.All : c.Kept) != null) return true;
                if (!c.Asked) { c.Asked = true; Asked.Add(c); asked = true; }
                return false;
            }
        }

        public static bool Waiting { get { lock (Gate) return Asked.Count > 0; } }
        public static bool Holding { get { return _holding; } }

        /// <summary>Unpacks one picture that was asked for. On a page's own thread.</summary>
        public static void Unpack()
        {
            UiClip c;
            byte[] d = null;
            bool all;
            int one, need;
            lock (Gate)
            {
                Sweep();
                if (Asked.Count == 0) return;
                c = Asked[0]; Asked.RemoveAt(0);
                if (Now - c.Seen > Second * 2) { c.Asked = false; return; }          // scrolled past meanwhile
                one = c.Size * c.Size * 2; need = c.Frames * one;
                all = Now - c.Moved < Second;
                for (int i = 0; i < Spare.Count && d == null; i++) if (Spare[i].Length >= need) { d = Spare[i]; Spare.RemoveAt(i); }
                if (d == null) { Spare.Clear(); d = new byte[Math.Max(need, 1 << 21)]; }
                _holding = true;
            }
            try
            {
                using (Stream s = File())
                {
                    s.Seek(c.At, SeekOrigin.Begin);
                    using (var z = new DeflateStream(s, CompressionMode.Decompress, true)) UiAssets.Read(z, d, need);
                }
                if (c.Kept == null)
                {
                    Study(c, d);
                    var kept = new byte[c.Ends ? one * 3 : one];
                    Buffer.BlockCopy(d, c.Still * one, kept, 0, one);
                    if (c.Ends) { Buffer.BlockCopy(d, 0, kept, one, one); Buffer.BlockCopy(d, (c.Frames - 1) * one, kept, one * 2, one); }
                    c.Kept = kept;
                }
                lock (Gate) { if (all) c.All = d; else Spare.Add(d); c.Asked = false; }
            }
            catch (Exception) { lock (Gate) { c.Broken = true; c.Asked = false; } }
        }

        /// <summary>Forgets what no page showed for a while.</summary>
        public static void Sweep()
        {
            lock (Gate)
            {
                long now = Now;
                bool moving = false, any = false;
                foreach (UiClip c in All.Values)
                {
                    if (c.All != null && now - c.Moved > Second * 3) { if (Spare.Count < 3) Spare.Add(c.All); c.All = null; }
                    if (c.Kept != null && now - c.Seen > Second * 60) c.Kept = null;
                    moving |= c.All != null || (c.Kept != null && now - c.Seen < Second * 10);
                    any |= c.Kept != null;
                }
                if (!moving) Spare.Clear();
                _holding = moving || any || Spare.Count > 0;
            }
        }

        // Where a picture's story is best seen, where that cannot be told from its shapes (0 = first frame, 1 = last).
        private static readonly Dictionary<string, float> Best = new Dictionary<string, float> { { "limp", 0.42f }, { "mannequin", 0.54f }, { "backflip", 0.304f }, { "lookbody", 0.9f }, { "headspin", 0.12f }, { "spin", 0f }, { "tpose", 0f }, { "russian", 0.92f }, { "jacks", 0.47f }, { "whirl", 0f }, { "breakdance", 0.34f } };

        private static void Study(UiClip c, byte[] d)
        {
            Pick(c, d);
            int n = c.Size, from = c.Still * n * n, l = n, t = n, r = 0, b = 0;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                    if (d[(from + y * n + x) * 2 + 1] >> 4 >= 4) { if (x < l) l = x; if (x > r) r = x; if (y < t) t = y; if (y > b) b = y; }
            c.SL = l; c.ST = t; c.SR = Math.Max(l + 2, r + 1); c.SB = Math.Max(t + 2, b + 1);
        }

        // Finds the monkey's outline, and the frame that says most: arms far out, the face to be seen, and unlike the other frames.
        private static void Pick(UiClip c, byte[] d)
        {
            const int cells = 16;
            int n = c.Size;
            var all = new float[c.Frames * cells * cells];
            var mean = new float[cells * cells];
            float[] spread = new float[c.Frames], face = new float[c.Frames], odd = new float[c.Frames];
            int l = n, t = n, r = 0, b = 0;
            for (int f = 0; f < c.Frames; f++)
            {
                float sum = 0f, mx = 0f, my = 0f, xx = 0f, bare = 0f;
                for (int y = 0; y < n; y += 2)
                    for (int x = 0; x < n; x += 2)
                    {
                        int v = d[(f * n * n + y * n + x) * 2 + 1], s = v >> 4;
                        if (s < 4) continue;
                        if (x < l) l = x; if (x > r) r = x; if (y < t) t = y; if (y > b) b = y;
                        all[(f * cells + y * cells / n) * cells + x * cells / n] += s;
                        sum += s; mx += s * x; my += s * y; xx += s * (x * x + y * y);
                        if ((v & 15) < 4) bare += s;
                    }
                if (sum > 0f) { mx /= sum; my /= sum; spread[f] = MathF.Sqrt(Math.Max(0f, xx / sum - mx * mx - my * my)) / n; face[f] = bare / sum; }
                for (int k = 0; k < cells * cells; k++) mean[k] += all[f * cells * cells + k] / c.Frames;
            }
            c.L = l; c.T = t; c.R = Math.Max(l + 2, r + 2); c.B = Math.Max(t + 2, b + 2);
            if (Best.TryGetValue(c.Id, out float part)) { c.Still = (int)MathF.Round(part * (c.Frames - 1)); return; }
            float wide = 1e-3f, other = 1e-3f, shown = 1e-3f, most = -1f;
            for (int f = 0; f < c.Frames; f++)
            {
                for (int k = 0; k < cells * cells; k++) odd[f] += Math.Abs(all[f * cells * cells + k] - mean[k]);
                other = Math.Max(other, odd[f]); wide = Math.Max(wide, spread[f]); shown = Math.Max(shown, face[f]);
            }
            for (int f = 0; f < c.Frames; f++)
            {
                float score = 0.7f * odd[f] / other + 1.4f * spread[f] / wide + 0.9f * face[f] / shown;
                if (score > most) { most = score; c.Still = f; }
            }
        }
    }
}
