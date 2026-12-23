// The pixels of one page. The page's list of things to draw comes in on the game's thread; what changed is painted on the
// surface's own thread; finished pixels are handed over without ever waiting.

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;

namespace MonkeyRagdoll
{
    internal sealed class UiSurface
    {
        public readonly int W, H;
        public readonly UiSheet Next = new UiSheet();                // the page writes here
        public static Action<string> Say;                            // where trouble goes; may be left empty
        public long Painted;                                         // pixels painted so far (for the bench)

        private const int Resting = 0, Painting = 1, Finished = 2;
        private const int MostSpots = 6;
        private volatile int _state;
        private readonly UiPainter _painter;
        private byte[] _front, _back;
        private UiCmd[] _now = new UiCmd[512];                       // what the newest picture shows
        private int _nowCount;
        private readonly UiRect[] _spots = new UiRect[MostSpots], _before = new UiRect[MostSpots];    // changed now, and by the picture before
        private int _spotCount, _beforeCount;
        private bool _all = true, _linear;
        private readonly AutoResetEvent _wake = new AutoResetEvent(false);
        private Thread _thread;
        private volatile bool _stop;

        public UiSurface(int w, int h, string name)
        {
            W = w; H = h;
            _front = new byte[w * h * 4]; _back = new byte[w * h * 4];
            _painter = new UiPainter(w, h);
            _thread = new Thread(Work) { IsBackground = true, Name = name, Priority = ThreadPriority.BelowNormal };
            _thread.Start();
        }

        /// <summary>True: soft edges are stored for a texture that is mixed in linear light (this game does).</summary>
        public bool LinearBlend { get { return _linear; } set { if (_linear != value) { _linear = value; _all = true; } } }

        public bool Busy { get { return _state == Painting || UiClips.Waiting; } }
        public int Commands { get { return _nowCount; } }

        public void Destroy() { _stop = true; _wake.Set(); }
        public void Wake() { _wake.Set(); }

        /// <summary>The newest finished picture, if there is one that was not taken yet.</summary>
        public bool Take(out byte[] pixels, out int firstRow, out int endRow)
        {
            firstRow = endRow = 0;
            if (_state != Finished) { pixels = _front; return false; }
            byte[] b = _front; _front = _back; _back = b;
            pixels = _front;
            UiRect all = _spots[0];
            for (int i = 0; i < _spotCount; i++) { all = all.With(_spots[i]); _before[i] = _spots[i]; }
            _beforeCount = _spotCount;
            firstRow = H - all.B; endRow = H - all.T;
            _state = Resting;
            return true;
        }

        /// <summary>The list is written: paint what is different from the last one. While the last one is still being painted it waits for the next call.</summary>
        public void Give()
        {
            if (_state != Resting) return;
            _spotCount = 0;
            if (_all) { _spots[_spotCount++] = new UiRect(0, 0, W, H); _all = false; }
            else Compare();
            if (_spotCount == 0) return;
            UiCmd[] old = _now;
            _now = Next.Items; _nowCount = Next.Count;
            Next.Items = old; Next.Count = 0;
            _state = Painting;
            _wake.Set();
        }

        // Walks both lists side by side. What is in only one of them marks its place as changed.
        private void Compare()
        {
            UiCmd[] a = Next.Items, b = _now;
            int na = Next.Count, nb = _nowCount, i = 0, j = 0;
            while (i < na && j < nb)
            {
                if (UiCmd.Same(ref a[i], ref b[j])) { i++; j++; continue; }
                bool found = false;
                for (int k = 1; k <= 24 && !found; k++)
                {
                    if (j + k < nb && UiCmd.Same(ref a[i], ref b[j + k])) { for (int n = 0; n < k; n++) Mark(b[j + n].Reach()); j += k; found = true; }
                    else if (i + k < na && UiCmd.Same(ref a[i + k], ref b[j])) { for (int n = 0; n < k; n++) Mark(a[i + n].Reach()); i += k; found = true; }
                }
                if (!found) { Mark(a[i++].Reach()); Mark(b[j++].Reach()); }
            }
            while (i < na) Mark(a[i++].Reach());
            while (j < nb) Mark(b[j++].Reach());
        }

        private void Mark(UiRect r)
        {
            r = r.Within(new UiRect(0, 0, W, H));
            if (r.Empty) return;
            // Into the one it fits best; a spot of its own while there is room.
            int best = -1, least = int.MaxValue;
            for (int i = 0; i < _spotCount; i++)
            {
                int more = _spots[i].With(r).Area - _spots[i].Area - r.Area;
                if (more < least) { least = more; best = i; }
            }
            if (best < 0 || (least > 0 && _spotCount < MostSpots)) { _spots[_spotCount++] = r; return; }
            _spots[best] = _spots[best].With(r);
            // It may reach over others now.
            for (int i = _spotCount - 1; i >= 0; i--)
                if (i != best && _spots[best].With(_spots[i]).Area <= _spots[best].Area + _spots[i].Area)
                {
                    _spots[best] = _spots[best].With(_spots[i]);
                    _spots[i] = _spots[--_spotCount];
                    if (best == _spotCount) best = i;
                    i = _spotCount;                                   // start over: it grew
                }
        }

        // The game builds code the first time it runs: the first look at the menu would cost a frame. So it is built here, ahead of time.
        private static readonly HashSet<Type> Warmed = new HashSet<Type>();
        private static void Warm(Type t)
        {
            lock (Warmed) if (!Warmed.Add(t)) return;
            try
            {
                foreach (MethodInfo m in t.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    if (!m.IsAbstract && !m.ContainsGenericParameters) m.MethodHandle.GetFunctionPointer();    // asking where it is builds it (PrepareMethod does nothing in this Mono)
            }
            catch (Exception) { }                                     // then it is built when it is needed
        }

        private void Work()
        {
            try
            {
                UiAssets.Load();
                string note = UiClips.Load();
                if (note != null) Say?.Invoke(note);
                Warm(typeof(MenuPage)); Warm(typeof(UiSheet)); Warm(typeof(UiSurface)); Warm(typeof(UiFont)); Warm(typeof(UiClip)); Warm(typeof(UiClips)); Warm(typeof(WheelArt)); Warm(typeof(WheelPage));
            }
            catch (Exception e) { Say?.Invoke("The menu cannot draw: " + e.Message); return; }
            while (!_stop)
            {
                if (_state != Painting && !UiClips.Waiting)
                {
                    if (!_wake.WaitOne(UiClips.Holding ? 2000 : Timeout.Infinite)) UiClips.Sweep();
                    continue;
                }
                try
                {
                    if (_state == Painting) { Draw(); _state = Finished; }
                    else UiClips.Unpack();
                }
                catch (Exception e)
                {
                    Say?.Invoke("The menu's drawing stumbled: " + e.GetType().Name + " " + e.Message);
                    if (_state == Painting) _state = Finished;
                }
            }
        }

        private void Draw()
        {
            // The picture under the brush is one behind: what changed last time comes over from the other one first.
            for (int i = 0; i < _beforeCount; i++)
            {
                UiRect r = _before[i];
                for (int y = r.T; y < r.B; y++) { int at = ((H - 1 - y) * W + r.L) * 4; Buffer.BlockCopy(_front, at, _back, at, (r.R - r.L) * 4); }
            }
            for (int i = 0; i < _spotCount; i++) { _painter.Paint(_back, _now, _nowCount, _spots[i], _linear); Painted += _spots[i].Area; }
        }
    }
}
