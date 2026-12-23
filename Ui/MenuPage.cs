// The menu's picture. Every call of Picture() writes the whole page anew as a list of things to draw (UiSheet), out of the
// model and the pointer; UiSurface paints only what changed. Nothing in this folder knows Unity, so it also runs in uitest.
//
// Files: MenuPage.cs pointer, easing and the frame around the pages; MenuParts.cs buttons, sliders, cards; MenuPages.cs the
// pages; MenuStudio.cs the studio and the on-screen keys; WheelPage.cs the emote wheel; Ui*.cs the drawing engine.

using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace MonkeyRagdoll
{
    internal sealed partial class MenuPage : IPage
    {
        // ---- colours: black, greys, and white for whatever is chosen
        private const uint Black = 0xFF000000, Strip = 0xFF070707, Card = 0xFF111111, CardHot = 0xFF191919, CardOn = 0xFF262626, Well = 0xFF080808, Hair = 0xFF212121,
            Btn = 0xFF232323, BtnHot = 0xFF303030, White = 0xFFF4F4F4, Ink = 0xFFF4F4F4, Soft = 0xFFC2C2C2, Dim = 0xFFA6A6A6, Faint = 0xFF7C7C7C, Night = 0xFF0A0A0A;

        private const float Side = 220f, Left = 248f, Right = 1412f, Wide = Right - Left, Top = 92f, Bottom = 872f, Tall = Bottom - Top;
        private const float ColA = 794f, ColB = 350f, ColBx = Right - ColB;          // the wide part and the panel beside it

        private readonly IMenuModel _m;
        private readonly UiSurface _screen = new UiSurface(1440, 900, "MonkeyRagdoll menu");
        private UiSheet _s;

        internal Func<double> Clock;                                 // seconds; the bench sets its own
        internal UiSurface Surface { get { return _screen; } }
        /// <summary>Set it when the game mixes the texture in linear light: only the soft outer corners change.</summary>
        public bool LinearBlend { get { return _screen.LinearBlend; } set { _screen.LinearBlend = value; } }

        public MenuPage(IMenuModel model)
        {
            _m = model;
            _s = _screen.Next;
            long from = Stopwatch.GetTimestamp();
            Clock = () => (Stopwatch.GetTimestamp() - from) / (double)Stopwatch.Frequency;
        }

        public int Width { get { return 1440; } }
        public int Height { get { return 900; } }
        public void Destroy() { _screen.Destroy(); }

        // ------------------------------------------------------------------ the pointer

        private struct Event { public int Kind; public float X, Y; }     // 1 = pressed, 2 = let go
        private readonly List<Event> _events = new List<Event>(8);
        private float _x = -9999f, _y = -9999f;                      // where it is, in pixels
        private int _hot, _held, _clicked;                           // what is under it, what was pressed, what gets its click right now
        private bool _hotSlides, _heldSlides, _dry;                  // _dry: this pass only finds out what is under the pointer
        private UiRect _hotAt, _heldAt;
        private float _pressX, _pressY;
        private UiScroll _scrollHot, _scrollPressed, _scrolling, _scrollMain;
        private float _grabAt, _flick;
        private int _layer, _topLayer;                               // things under an open window are asleep
        private bool _asleep;                                        // a part that is switched off

        public void PointerMove(float u, float v) { Move(u * 1440f, v * 900f); }
        public void PointerDown(float u, float v) { _events.Add(new Event { Kind = 1, X = u * 1440f, Y = v * 900f }); }
        public void PointerUp(float u, float v) { _events.Add(new Event { Kind = 2, X = u * 1440f, Y = v * 900f }); }
        public void PointerGone()
        {
            if (_held != 0) _events.Add(new Event { Kind = 3 });
            Move(-9999f, -9999f);
        }

        private void Move(float x, float y)
        {
            if (x == _x && y == _y) return;
            float dy = y - _y;
            _x = x; _y = y;
            if (_scrolling != null && y > -9000f)
            {
                _scrolling.At = _scrolling.Goal = Math.Max(0f, Math.Min(_scrolling.Most, _grabAt - (y - _pressY)));
                _flick = _flick * 0.6f - dy * 0.4f;
            }
            else if (_held != 0 && !_heldSlides && _scrollPressed != null && _scrollPressed.Most > 0f && Math.Abs(y - _pressY) > 16f && y > -9000f)
            {
                // The press turns into a drag of the list: nothing gets clicked.
                _scrolling = _scrollPressed; _held = -1; _grabAt = _scrolling.At; _pressY = y; _flick = 0f;
            }
        }

        public void Scroll(float lines)
        {
            UiScroll s = _scrollHot ?? _scrollMain;
            if (s != null) s.Goal = Math.Max(0f, Math.Min(s.Most, s.Goal - lines * 56f));
        }

        private void Happen(Event e)
        {
            if (e.Kind != 3) { _x = e.X; _y = e.Y; }
            Look();
            if (e.Kind == 1)
            {
                _held = _hot != 0 ? _hot : -1; _heldSlides = _hotSlides; _heldAt = _hotAt; _pressX = _x; _pressY = _y; _scrollPressed = _scrollHot; _scrolling = null;
                if (_heldSlides) Lay(0f);                            // a slider jumps to the finger at once
                return;
            }
            if (e.Kind == 2 && _held > 0 && !_heldSlides && (_hot == _held || new UiRect(_heldAt.L - 14, _heldAt.T - 14, _heldAt.R + 14, _heldAt.B + 14).Has(_x, _y)))
            {
                _clicked = _held;
                _fresh = 0;
                Lay(0f);
                _clicked = 0;
            }
            if (_heldSlides) { Lay(0f); _m.SettingsDone(); }
            if (_scrolling != null) { _scrolling.Goal = Math.Max(0f, Math.Min(_scrolling.Most, _scrolling.At + _flick * 9f)); _scrolling = null; }
            _held = 0; _heldSlides = false; _scrollPressed = null;
        }

        /// <summary>One pass that only finds what is under the pointer.</summary>
        private void Look()
        {
            _dry = true; _hot = 0; _hotSlides = false; _scrollHot = null;
            Lay(0f);
            _dry = false;
        }

        // ------------------------------------------------------------------ the picture

        private double _then;
        private float _dt;
        private double _time;
        private int _fresh;                                          // counts up; remembered texts older than a while are asked for again

        public bool Picture(out byte[] pixels, out int firstRow, out int endRow)
        {
            bool got = _screen.Take(out pixels, out firstRow, out endRow);
            if (!UiAssets.Ready) { _events.Clear(); return got; }
            double now = Clock();
            _dt = (float)Math.Max(0.0, Math.Min(0.05, now - _then));
            _then = now; _time += _dt;
            _fresh++;
            for (int i = 0; i < _events.Count; i++) Happen(_events[i]);
            _events.Clear();
            Look();                                                  // things may have moved under a resting pointer too
            Lay(_dt);
            _screen.Give();
            return got;
        }

        private float _ease;                                         // how far easings go this frame

        private void Lay(float dt)
        {
            _ease = dt <= 0f ? 0f : 1f - MathF.Exp(-dt * 26f);       // most of the way in 0.12 s
            _step = dt;
            _s = _screen.Next;
            _s.Start(1440, 900);
            _layer = 0; _asleep = false; _scrollMain = null;
            _topLayer = _keysFor != null ? 1 : 0;
            StudioInfo studio = _m.Studio;
            bool room = studio.State != StudioState.Off;
            if (!_dry && room != _inStudio) { _inStudio = room; Turned(); if (!room) { _page = Emotes; _keysFor = null; } }

            _s.Box(0f, 0f, 1440f, 900f, 24f, Black);
            float in_ = _pageIn;
            if (!_dry && in_ < 1f) { _pageIn = in_ = in_ > 0.985f ? 1f : in_ + (1f - in_) * _ease; }
            if (!room) Sidebar();
            _s.Alpha = in_; _s.Dy = MathF.Round((1f - in_) * 12f);
            if (room) StudioPage(ref studio);
            else
                switch (_page)
                {
                    case Moves: MovesPage(); break;
                    case Emotes: EmotesPage(); break;
                    case Wheel: WheelsPage(); break;
                    case Hits: HitsPage(); break;
                    case Body: BodyPage(); break;
                    default: SettingsPage(); break;
                }
            _s.Alpha = 1f; _s.Dy = 0f;
            if (_keysFor != null) { _layer = 1; KeysWindow(); }
        }

        // ------------------------------------------------------------------ pages and the strip on the left

        private const int Moves = 0, Emotes = 1, Wheel = 2, Hits = 3, Body = 4, Settings = 5;
        private static readonly string[] PageIds = { "moves", "emotes", "wheel", "hits", "body", "settings" };
        private static readonly string[] PageNames = { "Moves", "Emotes", "Wheel", "Getting hit", "While down", "Settings" };
        private int _page = Moves;
        private float _pageIn = 1f, _step;
        private bool _inStudio;

        public void GoTo(string page)
        {
            int p = Array.IndexOf(PageIds, page);
            if (p >= 0) Go(p);
        }

        private void Go(int page)
        {
            if (_page == page) return;
            _page = page;
            Turned();
        }

        private void Turned()
        {
            _pageIn = 0f; _held = 0; _heldSlides = false; _scrolling = null; _delete = null;
            _slides.Clear(); _glow.Clear();
            if (_page != Wheel) _inHand = null;
            if (_m.BindingId != null) _m.StopBind();
        }

        private string _version, _versionOf;

        private void Sidebar()
        {
            _s.PushCut(0f, 0f, Side, 900f);
            _s.Box(0f, 0f, 400f, 900f, 24f, Strip);
            _s.Box(Side - 1f, 0f, 1f, 900f, 0f, Hair);
            // The mark of the open page slides to it.
            float to = NavY(_page), y = Slide(NavMark, to, 1f);
            _s.PushCut(12f, y, 12f, 52f); _s.Box(12f, y, 197f, 52f, 11f, White); _s.PopCut();
            _s.Box(15f, y, 194f, 52f, 10f, 0xFF1C1C1C);
            for (int i = 0; i <= Settings; i++)
            {
                float ny = NavY(i);
                int id = Nav + i;
                if (Hit(id, 12f, ny, 197f, 52f)) Go(i);
                bool on = _page == i;
                float glow = on ? 0f : Glow(id);
                if (glow > 0f) _s.Box(12f, ny, 197f, 52f, 11f, Fade(0xFF161616, glow));
                uint c = on ? Ink : Mix(Soft, Ink, glow);
                _s.Icon(i == Moves ? Ico.Person : i == Emotes ? Ico.Music : i == Wheel ? Ico.Wheel : i == Hits ? Ico.Hit : i == Body ? Ico.Lying : Ico.Settings, 41f, ny + 26f, 24, 1.8f, c);
                _s.Text(66f, ny + 26f, PageNames[i], on ? UiFont.Bold17 : UiFont.Thin17, c);
            }
            string v = _m.Version;
            if (!ReferenceEquals(v, _versionOf)) { _versionOf = v; _version = string.IsNullOrEmpty(v) ? "" : "v" + v; }
            _s.Text(196f - W(_version, UiFont.Thin15), NavY(Settings) + 26f, _version, UiFont.Thin15, Faint);
            _s.PopCut();
        }

        private static float NavY(int page) { return page == Settings ? 828f : 20f + page * 58f; }

        /// <summary>The page's name, and the cross on the right.</summary>
        private void Header(string name)
        {
            _s.Text(Left, 48f, name, UiFont.Bold27, Ink);
            if (IconButton(CloseId, Right - 48f, 24f, 48f, Ico.X, Card)) _m.CloseMenu();
        }

        // ------------------------------------------------------------------ easing

        private readonly Dictionary<int, float> _glow = new Dictionary<int, float>(64), _slides = new Dictionary<int, float>(64);

        private bool Hot(int id) { return _hot == id && (_held == 0 || _held == id); }

        /// <summary>0..1: how much something is lit because the pointer is on it.</summary>
        private float Glow(int id) { return Rise(id, Hot(id)); }
        private float Press(int id) { return Rise(id ^ 0x20000000, _held == id && _hot == id); }

        private float Rise(int id, bool on)
        {
            bool known = _glow.TryGetValue(id, out float v);
            if (_dry || (!known && !on)) return v;
            float to = on ? 1f : 0f;
            v += (to - v) * _ease;
            if (Math.Abs(to - v) < 0.02f) v = to;
            if (v == 0f) _glow.Remove(id); else _glow[id] = v;
            return v;
        }

        /// <summary>Follows a value softly. The first time it is there at once.</summary>
        private float Slide(int id, float to, float near)
        {
            if (!_slides.TryGetValue(id, out float v)) v = to;
            if (_dry) return v;
            v += (to - v) * _ease;
            if (Math.Abs(to - v) < near * 0.5f) v = to;
            _slides[id] = v;
            return v;
        }

        private float Turn(int id, bool on) { return Slide(id, on ? 1f : 0f, 0.03f); }

        private static uint Mix(uint a, uint b, float t)
        {
            if (t <= 0f) return a;
            if (t >= 1f) return b;
            uint r = 0;
            for (int s = 0; s < 32; s += 8) { float x = a >> s & 255, y = b >> s & 255; r |= (uint)(x + (y - x) * t + 0.5f) << s; }
            return r;
        }

        private static uint Fade(uint c, float a) { return (c & 0xFFFFFF) | (uint)((c >> 24) * a + 0.5f) << 24; }

        // ------------------------------------------------------------------ numbers for the things that can be pressed
        // Bases are far enough apart for the longest list; settings use their key.

        private const int Nav = 100, NavMark = 120, CloseId = 121, MoveCards = 200, MovePlay = 230, MainBtn = 260, EmoteCards = 1000, EmoteTabs = 300, CreateBtn = 310, EmoteBtns = 320,
            WheelTabs = 400, WheelBtns = 440, WheelSlots = 460, WheelList = 3000, PickTabs = 480, Binding = 5000, Bars = 600, Keyboard = 700, StudioBtns = 800, Clips = 10000;

        private static int Key(string key, int part = 0) { return 0x40000000 | (key.GetHashCode() & 0x07FFFFFF) + part * 0x08000000; }
    }

    internal sealed class UiScroll { public float At, Goal, Most; }
}
