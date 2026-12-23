// Hangs a page in the headset (above your hand or floating; touch or laser) or draws it on the monitor.
//
// MenuView.cs: where it hangs, opening and closing. MenuView.Pointers.cs: fingers, laser, handles, mouse.
// Surface.cs the picture, WindowFrame.cs the handles, Laser.cs the beam, OnMonitor.cs the window, PlayerBody.cs your real hands, PanelMath.cs the sums.

using System;
using UnityEngine;

namespace MonkeyRagdoll
{
    internal enum MenuPlace { Hand, Floating, Monitor }

    /// <summary>What the view needs to know about you, asked every frame.</summary>
    internal interface IBody
    {
        Transform Head { get; }                                      // your eyes (main camera)
        Transform TurnFrame { get; }                                 // turns and moves with you (the stick turns it)
        /// <summary>Your real hand: middle, index fingertip, and where the laser leaves it and points. False = not known.</summary>
        bool Hand(bool left, out Vector3 at, out Vector3 fingertip, out Vector3 beamFrom, out Vector3 beamAlong);
        void Buzz(bool left, float strength, float seconds);
        void Say(string text);                                       // to the log
    }

    internal sealed class MenuSettings                               // the owner of the menu keeps these up to date
    {
        public bool Floating = true, Laser = true, Stays;            // Stays: it stays where it is when you move
        public float HandSize = 1f, Tilt;                            // Tilt: laser angle, degrees, + = up
        public Vector3? Spot; public float SpotSize = 1.4f;          // where a floating menu was put last, seen from your eyes when looking straight ahead
        public Action Changed;                                       // the view changed Spot or SpotSize: save them
    }

    internal sealed partial class MenuView
    {
        public readonly MenuSettings Settings = new MenuSettings();

        /// <summary>The laser, a finger or the mouse is on the menu now, or it is being held: triggers and grips are meant for it.</summary>
        public static bool OnMenu;
        /// <summary>The stick works the menu now (scrolling, or pushing a held menu away), until it is back in the middle. The game does not turn you meanwhile.</summary>
        public static bool StickBusy;

        private readonly IPage _page;
        private readonly IBody _body;
        private readonly Surface _panel;
        private readonly TurnHold _turnHold = new TurnHold();
        private Transform _withMenu, _withYou;                       // what hangs with the menu (picture, handles) and with your hands (beam, dot)
        private Laser _laser;
        private WindowFrame _frame;
        private OnMonitor _monitor;
        private bool _open, _drawn, _snap, _made;
        private MenuPlace _place = MenuPlace.Monitor;

        public bool Open { get { return _open; } }
        public MenuPlace Place { get { return _place; } }

        public MenuView(IPage page, IBody body)
        {
            _page = page; _body = body;
            _panel = new Surface(page.Width, page.Height, "Menu", body.Say);
        }

        /// <summary>
        /// How big it is where it is now (1 = normal, 0.48 m across). On the monitor it is always as sharp as it can be, so there this does nothing.
        /// Set by a slider, nothing is saved until the slider is let go: save HandSize or SpotSize then.
        /// </summary>
        public float Size
        {
            get { return _place == MenuPlace.Hand ? PanelMath.Size(Settings.HandSize) : _place == MenuPlace.Floating ? _floatSize : 1f; }
            set
            {
                if (_place == MenuPlace.Hand) Settings.HandSize = PanelMath.Size(value);
                else if (_place == MenuPlace.Floating && _open)
                {
                    _floatSize = PanelMath.Size(value);
                    Remember();
                }
                if (_open) FitSize();
            }
        }

        /// <summary>For a floating menu: you can see it from here without looking around for it.</summary>
        public bool InSight
        {
            get
            {
                if (_open && _place != MenuPlace.Floating) return true;
                Transform head = _body.Head;
                if (!_placed || head == null || PinLost) return false;
                Vector3 away = PinPos - head.position;
                if (away.magnitude > (Settings.Laser ? PanelMath.TooFar : PanelMath.Reach + 0.25f)) return false;
                return Vector3.Angle(away, head.forward) < PanelMath.InSight && Vector3.Dot(PinRot * Vector3.forward, away) > 0f;
            }
        }

        // For the self-test.
        internal Surface Panel { get { return _panel; } }
        internal WindowFrame Frame { get { return _frame; } }
        internal Laser Beam { get { return _laser; } }
        internal OnMonitor Monitor { get { return _monitor; } }
        internal string Held { get { return _grab == null ? "" : (_grab.Far ? "laser" : "hand") + (_grab.Size ? " size" : ""); } }

        // ------------------------------------------------------------------ open and close

        private bool Make()
        {
            if (_made) return true;
            if (!_panel.Create()) return false;
            _withMenu = Shapes.Empty("MonkeyRagdoll.Menu.Place", null).transform;
            _withYou = Shapes.Empty("MonkeyRagdoll.Menu.Hands", null).transform;
            _panel.Transform.SetParent(_withMenu, false);
            _laser = new Laser(_panel, _withYou, _body.Say);
            _frame = new WindowFrame(_panel, _withMenu, _body.Say);
            _monitor = OnMonitor.Make(_panel, _page.Width, _page.Height);
            return _made = true;
        }

        /// <summary>Opens it there, or moves an open one there. A floating menu comes in front of you when it cannot be seen from here.</summary>
        public void Show(MenuPlace where)
        {
            if (!Make()) return;
            if (where != MenuPlace.Monitor && _body.Head == null) where = MenuPlace.Monitor;
            if (_open) { LetGo(); ReleasePointers(); }
            bool was = _open;
            _open = true;
            _place = where;
            _laserWas = Settings.Laser;
            if (where == MenuPlace.Floating && !InSight) PutInFront();
            _snap = true;
            if (!was) { Pads.Forget(); Application.onBeforeRender += BeforeDrawing; }
            bool monitor = where == MenuPlace.Monitor;
            HideParts();
            if (monitor) _monitor.Fit(); else { _panel.SetExact(false); FitSize(); }
            _panel.Show(!monitor && _drawn);
            _monitor.enabled = monitor && _drawn;
            FreeMouse(monitor);
        }

        public void Hide()
        {
            if (!_open) return;
            LetGo();
            ReleasePointers();
            _open = false;
            Application.onBeforeRender -= BeforeDrawing;
            HideParts();
            _panel.Show(false);
            if (_monitor != null) _monitor.enabled = false;
            FreeMouse(false);
            OnMenu = false; StickBusy = false;
            _turnHold.Set(false);
        }

        public void Destroy()
        {
            Hide();
            if (_laser != null) _laser.Destroy();
            if (_frame != null) _frame.Destroy();
            if (_monitor != null) Shapes.Drop(_monitor.gameObject);
            Shapes.Drop(_dot); Shapes.Drop(_dotMat); Shapes.Drop(_dotMesh);
            _panel.Destroy();
            if (_withMenu != null) Shapes.Drop(_withMenu.gameObject);
            if (_withYou != null) Shapes.Drop(_withYou.gameObject);
            _laser = null; _frame = null; _monitor = null; _dot = null; _withMenu = _withYou = null;
            _made = _drawn = false;
        }

        private void HideParts()
        {
            _laser.Hide(); _laser.Forget(); _frame.Hide(); ShowDot(false, Vector3.zero);
        }

        // The mouse is free while the menu is on the monitor, and as the game had it after.
        private bool _mouseFree, _mouseShown;
        private CursorLockMode _mouseLock;
        private void FreeMouse(bool free)
        {
            if (free)
            {
                if (!_mouseFree) { _mouseLock = Cursor.lockState; _mouseShown = Cursor.visible; _mouseFree = true; }
                if (Cursor.lockState != CursorLockMode.None) Cursor.lockState = CursorLockMode.None;
                if (!Cursor.visible) Cursor.visible = true;
            }
            else if (_mouseFree) { _mouseFree = false; Cursor.lockState = _mouseLock; Cursor.visible = _mouseShown; }
        }

        // ------------------------------------------------------------------ every frame

        /// <summary>Every frame, after the game moved your hands. Does nothing while the menu is closed.</summary>
        public void Tick()
        {
            if (!_open) return;
            try
            {
                if (_place == MenuPlace.Monitor)
                {
                    FreeMouse(true);
                    _monitor.Fit();
                    MousePointer();
                }
                else if (_body.Head == null) { LetGo(); ReleasePointers(); HideParts(); _panel.Show(false); OnMenu = false; }      // between maps
                else
                {
                    _withMenu.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                    _withYou.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                    _left = HandOf(true); _right = HandOf(false);
                    Pads.Read();
                    Hang();
                    HandPointers();
                    StickRests();
                    Transform frame = _body.TurnFrame;
                    _drawnFrame = frame;
                    if (frame != null) frame.GetPositionAndRotation(out _drawnAt, out _drawnTurn);
                }
                if (_page.Picture(out byte[] pixels, out int first, out int end) && pixels != null) { _panel.Upload(pixels, first, end); _drawn = true; }
                if (!_open) return;                                  // the page's own cross closed it just now
                if (_place == MenuPlace.Monitor) { if (_monitor.enabled != _drawn) _monitor.enabled = _drawn; }
                else if (_body.Head != null) _panel.Show(_drawn);
            }
            catch (Exception ex)
            {
                _body.Say("The menu closed itself (" + ex.GetType().Name + ": " + ex.Message + ").");
                _grab = null;
                try { Hide(); } catch (Exception) { _open = false; OnMenu = false; StickBusy = false; _turnHold.Set(false); }
            }
        }

        // The game may move you after Tick and before the picture is drawn. What hangs with you is brought along, or it would tremble as you run.
        private Transform _drawnFrame;
        private Vector3 _drawnAt;
        private Quaternion _drawnTurn;
        private void BeforeDrawing()
        {
            if (!_open || _place == MenuPlace.Monitor || _drawnFrame == null || _withMenu == null) return;
            _drawnFrame.GetPositionAndRotation(out Vector3 at, out Quaternion turn);
            if (at == _drawnAt && turn == _drawnTurn) return;
            Quaternion by = turn * Quaternion.Inverse(_drawnTurn);
            Vector3 move = at - by * _drawnAt;
            _withYou.SetPositionAndRotation(move, by);
            if (_place == MenuPlace.Hand || _pinFrame != null || _grab != null) _withMenu.SetPositionAndRotation(move, by);
        }

        // ------------------------------------------------------------------ where it hangs

        private Transform _pinFrame;                                 // what it moves along with (null = it stays where it is in the world)
        private bool _placed, _pinStays, _pinHadFrame, _laserWas;
        private Vector3 _pinAt;
        private Quaternion _pinTurn = Quaternion.identity;
        private float _floatSize = 1f;                               // the floating menu's size now (the one above your hand has its own)
        private Transform _easeFrame;
        private Vector3 _easeAt;
        private Quaternion _easeTurn = Quaternion.identity;

        private bool PinLost { get { return _pinHadFrame && _pinFrame == null; } }
        private Vector3 PinPos { get { return _pinFrame != null ? _pinFrame.TransformPoint(_pinAt) : _pinAt; } }
        private Quaternion PinRot { get { return _pinFrame != null ? _pinFrame.rotation * _pinTurn : _pinTurn; } }

        private void Pin(Vector3 at, Quaternion turn)
        {
            _placed = true;
            _pinStays = Settings.Stays;
            _pinFrame = _pinStays ? null : _body.TurnFrame;
            _pinHadFrame = _pinFrame != null;
            if (_pinHadFrame) { _pinAt = _pinFrame.InverseTransformPoint(at); _pinTurn = Quaternion.Inverse(_pinFrame.rotation) * turn; }
            else { _pinAt = at; _pinTurn = turn; }
        }

        /// <summary>The floating menu comes in front of you, as far off, as high and as big as you had it last.</summary>
        public void PutInFront()
        {
            Transform head = _body.Head;
            if (head == null) return;
            PanelMath.Place(Settings.Spot, Settings.SpotSize, Settings.Laser, out Vector3 off, out _floatSize);
            Vector3 at = PanelMath.FromEyes(head.position, PanelMath.Ahead(head.forward, head.up), off);
            Pin(at, FaceEyes(at, head));
            if (_open && _place == MenuPlace.Floating) FitSize();
        }

        // The place and size it has now are the ones it comes back with.
        private void Remember()
        {
            Transform head = _body.Head;
            if (head == null || !_placed) return;
            Vector3 off = PanelMath.ToEyes(head.position, PanelMath.Ahead(head.forward, head.up), PinPos);
            if (!PanelMath.GoodSpot(off)) return;
            Settings.Spot = off; Settings.SpotSize = _floatSize;
        }

        private static Quaternion FaceEyes(Vector3 at, Transform head)
        {
            Vector3 away = at - head.position;
            if (away.sqrMagnitude < 0.0001f) return head.rotation;
            // Straight above or below you "up" says nothing: the top of your head does.
            return Quaternion.LookRotation(away, Mathf.Abs(away.normalized.y) > 0.96f ? head.up : Vector3.up);
        }

        private void FitSize() { if (_place != MenuPlace.Monitor) _panel.SetWidth(PanelMath.NormalWidth * Size); }

        private void Hang()
        {
            Transform t = _panel.Transform, head = _body.Head;
            FitSize();                                               // the slider for the hand's size may have moved
            if (_place == MenuPlace.Floating)
            {
                if (_grab == null)
                {
                    // Switched over to touching while it hung out of reach.
                    bool fetch = PinLost || (_laserWas && !Settings.Laser && (PinPos - head.position).magnitude > PanelMath.Reach + 0.02f);
                    if (fetch) { ReleasePointers(); PutInFront(); }
                    else if (_pinStays != Settings.Stays) Pin(PinPos, PinRot);
                }
                _laserWas = Settings.Laser;
                t.SetPositionAndRotation(PinPos, PinRot);
                return;
            }
            _laserWas = Settings.Laser;
            // Above the left hand, always turned to your eyes. Eased in your own space: eased in the world it trailed behind when you moved fast.
            Transform frame = _body.TurnFrame;
            if (!_left.Known) return;
            Vector3 at = _left.At + Vector3.up * (_panel.HeightM * 0.5f + 0.09f);
            Quaternion turn = FaceEyes(at, head);
            if (frame == null) { t.SetPositionAndRotation(at, turn); return; }
            Vector3 wantAt = frame.InverseTransformPoint(at);
            Quaternion wantTurn = Quaternion.Inverse(frame.rotation) * turn;
            float k = _snap || _easeFrame != frame ? 1f : PanelMath.Ease(24f, Time.unscaledDeltaTime);
            _easeAt = Vector3.Lerp(_easeAt, wantAt, k);
            _easeTurn = k >= 1f ? wantTurn : Quaternion.Slerp(_easeTurn, wantTurn, k);
            _easeFrame = frame; _snap = false;
            t.SetPositionAndRotation(frame.TransformPoint(_easeAt), frame.rotation * _easeTurn);
        }
    }
}
