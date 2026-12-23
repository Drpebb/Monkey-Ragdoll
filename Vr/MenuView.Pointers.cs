// Everything that points at the menu: fingertips, the laser, taking hold of its handles, and the mouse on the monitor.
using UnityEngine;
using UnityEngine.InputSystem;

namespace MonkeyRagdoll
{
    internal sealed partial class MenuView
    {
        private const float HoverDepth = 0.10f;     // metres from the menu: a finger this close points at it
        private const float PressDepth = 0.012f;    // touching: the dot's ball reaches the menu
        private const float ReleaseDepth = 0.02f;   // lifted (a short lift is enough)
        private const float BehindLimit = -0.06f;   // further through than this is not a touch
        private const float FlatDepth = 0.02f;      // this close the dot lies flat on the menu
        private const float DragStart = 0.02f;      // a press only moves once it slides this far (metres on the menu)
        private const float HalfFinger = 0.04f;     // the right hand's dot floats this far past the fingertip
        private const float DotSize = 0.011f;
        private const float StickLines = 38f;       // lines a second at full stick; a line is meant as about 33 pixels, a notch of the wheel is 3
        private const float WheelLines = 3f;

        private sealed class Finger
        {
            public bool Hovering, Pressed, Flat, Dragging;
            public float LastDepth = float.NaN, U, V, PressU, PressV;
        }

        private struct HandNow
        {
            public bool Known, Left;
            public Vector3 At, Finger, Along, Start, Beam;           // the hand, its fingertip and the way from one to the other; where the laser leaves and which way
            public Pad Pad;
        }

        private sealed class Grab
        {
            public bool Left, Far, Size, ByGrip;
            public float Away;                      // how far along the laser the held point is
            public Vector3 Hold;                    // the held point, on the menu
            public float Least;                     // it never comes closer to your face than this
            public float From, Before;              // sizing: how far the held corner was from the middle, and the size it had then
        }

        private readonly Finger _leftFinger = new Finger(), _rightFinger = new Finger(), _beam = new Finger();
        private Finger _owner;                      // the one that points; there is only one at a time
        private HandNow _left, _right;
        private Grab _grab;
        private float _calmU, _calmV, _calmAt = -1f;

        private HandNow HandOf(bool left)
        {
            HandNow h = new HandNow { Left = left, Pad = left ? Pads.Left : Pads.Right };
            h.Known = _body.Hand(left, out h.At, out h.Finger, out h.Start, out h.Beam);
            if (!h.Known) return h;
            Vector3 along = h.Finger - h.At;
            h.Along = along.sqrMagnitude > 1e-6f ? along.normalized : h.Beam;
            return h;
        }

        // ------------------------------------------------------------------ all of it, every frame

        private void HandPointers()
        {
            bool floating = _place == MenuPlace.Floating;
            if (!_right.Known) { LetGo(); ReleasePointers(); HideParts(); OnMenu = false; return; }
            // The dot half a finger past the right fingertip is what touches the menu.
            Vector3 point = _right.Finger + _right.Along * HalfFinger;

            if (_grab != null)
            {
                ShowDot(false, Vector3.zero);
                HoldMenu(_grab.Left ? _left : _right);
                if (_grab != null) { OnMenu = true; return; }
                floating = _place == MenuPlace.Floating;
            }

            // The handles by hand, with the grip or the trigger. (Only there: many people hold the grip while they point a finger at the
            // menu, so a squeeze anywhere on it means nothing.) The hand that carries the menu cannot take it.
            WindowFrame.Part lit = WindowFrame.Part.None;
            for (int i = 0; i < (floating && _left.Known ? 2 : 1); i++)
            {
                HandNow h = i == 1 ? _left : _right;
                WindowFrame.Part part = _frame.Near(h.At, h.Finger, floating);
                if (part == WindowFrame.Part.None) continue;
                lit = part;
                if (!(h.Left ? _leftFinger : _rightFinger).Pressed && !_beam.Pressed && (h.Pad.GripDown || h.Pad.TriggerDown))
                {
                    TakeHold(h, false, 0f, part);
                    ShowDot(false, Vector3.zero); _laser.Hide();
                    OnMenu = true;
                    return;
                }
            }

            bool touch = true;
            if (Settings.Laser)
            {
                if (!floating) _laser.Left = false;
                else if (_left.Known && !_beam.Pressed)
                {
                    // Pull the other hand's trigger at the menu and the laser moves over to it.
                    HandNow other = _laser.Left ? _right : _left;
                    if (other.Pad.TriggerDown && PointsAtMenu(other)) { if (_owner == _beam) Release(_beam); _laser.Left = !_laser.Left; }
                }
                HandNow aim = _laser.Left && _left.Known ? _left : _right;
                Finger own = aim.Left ? _leftFinger : _rightFinger;
                // Up close your finger touches the menu; the beam is for everything further off.
                touch = !_beam.Pressed && AtPage(aim.Left ? aim.Finger : point, _owner == own ? 0.08f : 0.055f);
                if (touch) { if (_owner == _beam) Release(_beam); _laser.Hide(); _laser.Forget(); }
                else
                {
                    if (_owner == _leftFinger || _owner == _rightFinger) Release(_owner);
                    if (lit != WindowFrame.Part.None && !_beam.Pressed) { if (_owner == _beam) Release(_beam); _laser.Hide(); }
                    else lit = LaserTick(aim, floating);
                    if (_grab != null) { ShowDot(false, Vector3.zero); OnMenu = true; return; }
                }
            }
            else { if (_owner == _beam) Release(_beam); _laser.Hide(); }

            if (touch)
            {
                if (floating && _left.Known) Touch(_left.Finger, _leftFinger, true);
                Touch(point, _rightFinger, false);
                if (_owner != null && !_owner.Pressed) StickScrolls(_owner == _leftFinger ? Pads.Left : Pads.Right);
            }
            else _leftFinger.Flat = _rightFinger.Flat = false;
            if (_leftFinger.Flat) FlatDot(_leftFinger); else if (_rightFinger.Flat) FlatDot(_rightFinger); else ShowDot(touch, point);

            // Above your hand the bar only shows when you reach for it; a floating menu always has its handles.
            bool show = floating || lit != WindowFrame.Part.None || (_owner == _beam && _beam.V > 0.8f) || _frame.Near(_right.At, _right.Finger, false, 0.13f) != WindowFrame.Part.None;
            _frame.Draw(!show ? WindowFrame.Look.Hidden : lit == WindowFrame.Part.Bar ? WindowFrame.Look.Lit : WindowFrame.Look.Idle,
                        !floating ? WindowFrame.Look.Hidden : lit == WindowFrame.Part.Corner ? WindowFrame.Look.Lit : WindowFrame.Look.Idle);
            OnMenu = _owner != null || lit != WindowFrame.Part.None;
        }

        // ------------------------------------------------------------------ taking hold of it

        private void TakeHold(in HandNow hand, bool far, float away, WindowFrame.Part part)
        {
            ReleasePointers();
            Transform t = _panel.Transform;
            if (_place == MenuPlace.Hand)
            {
                // Taken off your hand: it floats from here on.
                _floatSize = PanelMath.Size(Settings.HandSize);
                Pin(t.position, t.rotation);
                _place = MenuPlace.Floating;
            }
            Vector3 at = far ? _laser.From + _laser.Dir * away : hand.At;
            Grab g = new Grab { Left = hand.Left, Far = far, Size = part == WindowFrame.Part.Corner, ByGrip = hand.Pad.GripDown, Away = away, Before = _floatSize };
            g.Hold = Quaternion.Inverse(t.rotation) * (at - t.position);
            g.From = Mathf.Max(0.03f, new Vector2(g.Hold.x, g.Hold.y).magnitude);
            g.Least = Mathf.Min(0.25f, (t.position - _body.Head.position).magnitude);      // held closer already: no jump away
            _grab = g;
            _body.Buzz(hand.Left, 0.4f, 0.04f);
        }

        private void LetGo()
        {
            if (_grab == null) return;
            _body.Buzz(_grab.Left, 0.2f, 0.03f);
            _grab = null;
            if (_place != MenuPlace.Floating) return;
            Remember();
            if (Settings.Changed != null) Settings.Changed();
        }

        // In your hand, or at the end of the beam. It always turns to face you, whatever your wrist does.
        private void HoldMenu(in HandNow hand)
        {
            Grab g = _grab;
            if (!hand.Known || !(g.ByGrip ? hand.Pad.GripHeld : hand.Pad.TriggerHeld)) { LetGo(); return; }
            Transform t = _panel.Transform, head = _body.Head;
            float dt = Time.unscaledDeltaTime;
            if (g.Far) Aim(hand);
            if (g.Size)
            {
                Vector3 at = hand.At;
                bool on = true;
                if (g.Far) { on = Laser.Hit(_panel, _laser.From, _laser.Dir, out _, out _, out float away); at = _laser.From + _laser.Dir * away; }
                if (on)
                {
                    Vector3 p = t.InverseTransformPoint(at);
                    _floatSize = PanelMath.Sized(g.Before, g.From, new Vector2(p.x, p.y).magnitude);
                    FitSize();
                }
            }
            else
            {
                float push = hand.Pad.Stick.y;
                if (g.Far && Mathf.Abs(push) > 0.25f && Mathf.Abs(push) > Mathf.Abs(hand.Pad.Stick.x)) { g.Away = PanelMath.Pushed(g.Away, push, dt); StickUsed(hand.Pad); }
                Vector3 at = g.Far ? _laser.From + _laser.Dir * g.Away : hand.At;
                // It turns to you in a moment rather than with a jump (you may have walked around it since it was put there).
                Quaternion rot = Quaternion.Slerp(t.rotation, FaceEyes(at - t.rotation * g.Hold, head), PanelMath.Ease(14f, dt));
                Vector3 pos = at - rot * g.Hold, off = pos - head.position;
                if (off.magnitude < g.Least) pos = head.position + (off.sqrMagnitude > 1e-4f ? off.normalized : head.forward) * g.Least;     // never inside your face
                Pin(pos, rot);
                t.SetPositionAndRotation(pos, rot);
            }
            if (g.Far) _laser.Draw(g.Size ? t.TransformPoint(_frame.CornerAt) : t.position + t.rotation * g.Hold, true);
            _frame.Draw(g.Size ? WindowFrame.Look.Idle : WindowFrame.Look.Held, g.Size ? WindowFrame.Look.Held : WindowFrame.Look.Idle);
        }

        // ------------------------------------------------------------------ the laser

        private void Aim(in HandNow hand)
        {
            Vector3 dir = hand.Beam;
            if (Settings.Tilt != 0f)
            {
                Vector3 side = Vector3.Cross(Vector3.up, dir);
                if (side.sqrMagnitude > 0.0025f) dir = Quaternion.AngleAxis(-Settings.Tilt, side.normalized) * dir;
            }
            _laser.Aim(hand.Start, dir, _body.TurnFrame, Time.unscaledDeltaTime);
        }

        private static bool On(float u, float v) { return u >= 0f && u <= 1f && v >= 0f && v <= 1f; }
        private Vector2 Flat(float u, float v) { return new Vector2((u - 0.5f) * _panel.WidthM, (0.5f - v) * _panel.HeightM); }
        private float Metres(float du, float dv) { return new Vector2(du * _panel.WidthM, dv * _panel.HeightM).magnitude; }

        private bool PointsAtMenu(in HandNow hand)
        {
            return Laser.Hit(_panel, hand.Start, hand.Beam, out float u, out float v, out _) && (On(u, v) || _frame.At(Flat(u, v), true) != WindowFrame.Part.None);
        }

        // One frame of the laser. Returns the handle it is on.
        private WindowFrame.Part LaserTick(in HandNow hand, bool floating)
        {
            Aim(hand);
            bool hit = Laser.Hit(_panel, _laser.From, _laser.Dir, out float u, out float v, out float away);
            bool over = hit && On(u, v);
            if (hit && !over && !_beam.Pressed)
            {
                WindowFrame.Part part = _frame.At(Flat(u, v), floating);
                if (part != WindowFrame.Part.None)
                {
                    if (_owner == _beam) Release(_beam);
                    _laser.Draw(_laser.From + _laser.Dir * away, false);
                    if (hand.Pad.GripDown || hand.Pad.TriggerDown) TakeHold(hand, true, away, part);
                    return part;
                }
            }
            // A floating menu can also be taken hold of anywhere on it, with the grip. (Not above your hand: there a fist would pull it off.)
            if (over && floating && hand.Pad.GripDown && !_beam.Pressed) { TakeHold(hand, true, away, WindowFrame.Part.Bar); return WindowFrame.Part.Bar; }

            LaserPress(hand, u, v, over, hit, away);
            if (_owner == _beam) _laser.Draw(_panel.PageToWorld(_beam.U, _beam.V), _beam.Pressed); else _laser.Hide();
            return WindowFrame.Part.None;
        }

        private void LaserPress(in HandNow hand, float u, float v, bool over, bool hit, float away)
        {
            Finger f = _beam;
            Pad pad = hand.Pad;
            // A press that slides off the menu keeps hold until the trigger is let go (a slider pulled to its end).
            if (!over && !(f.Pressed && hit)) { if (_owner == f) Release(f); return; }
            if (_owner != null && _owner != f) return;
            _owner = f;
            u = Mathf.Clamp01(u); v = Mathf.Clamp01(v);
            float slack = Mathf.Max(1f, away / 0.6f);           // the same angle covers more of a menu further off
            if (f.Pressed)
            {
                if (!f.Dragging) { if (Metres(u - f.PressU, v - f.PressV) > DragStart * slack) f.Dragging = true; else { u = f.PressU; v = f.PressV; } }
            }
            else if (pad.Trigger < 0.12f) { _calmU = u; _calmV = v; _calmAt = Time.unscaledTime; }
            // Pulling the trigger nods the hand: the aim stays where it was when the finger began to pull.
            else if (_calmAt >= 0f && Time.unscaledTime - _calmAt < 0.45f && Metres(u - _calmU, v - _calmV) < 0.018f * slack) { u = _calmU; v = _calmV; }

            MoveTo(f, u, v);
            if (!f.Pressed && pad.TriggerDown) Press(f, u, v, hand.Left, 0.3f, 0.025f);
            else if (f.Pressed && !pad.TriggerHeld) { f.Pressed = false; _page.PointerUp(f.U, f.V); }
            if (!f.Pressed) StickScrolls(pad);
        }

        private void MoveTo(Finger f, float u, float v)
        {
            if (!f.Hovering || Mathf.Abs(u - f.U) > 0.0004f || Mathf.Abs(v - f.V) > 0.0004f) { _page.PointerMove(u, v); f.U = u; f.V = v; }
            f.Hovering = true;
        }

        private void Press(Finger f, float u, float v, bool left, float buzz, float seconds)
        {
            f.Pressed = true; f.Dragging = false;
            f.PressU = u; f.PressV = v;
            _page.PointerDown(u, v);
            _body.Buzz(left, buzz, seconds);
        }

        // ------------------------------------------------------------------ the stick

        private Pad _stick;                         // the one that works the menu, until it is back in the middle

        private void StickScrolls(Pad pad)
        {
            float y = pad.Stick.y;
            if (Mathf.Abs(y) <= 0.3f || Mathf.Abs(y) <= Mathf.Abs(pad.Stick.x)) return;
            _page.Scroll(y * StickLines * Mathf.Min(0.1f, Time.unscaledDeltaTime));
            StickUsed(pad);
        }

        private void StickUsed(Pad pad) { _stick = pad; }

        private void StickRests()
        {
            if (_stick != null && _stick.Stick.sqrMagnitude < 0.04f) _stick = null;
            StickBusy = _stick != null;
            _turnHold.Set(StickBusy);
        }

        // ------------------------------------------------------------------ touching it

        private bool AtPage(Vector3 point, float depthLimit)
        {
            _panel.WorldToPage(point, out float u, out float v, out float depth);
            return u > -0.03f && u < 1.03f && v > -0.03f && v < 1.03f && depth < depthLimit && depth > BehindLimit;
        }

        private void Touch(Vector3 point, Finger f, bool left)
        {
            _panel.WorldToPage(point, out float u, out float v, out float depth);
            // The spot on the menu that is exactly behind the fingertip as you see it. (Dropping the fingertip straight onto the menu puts the
            // dot beside the finger whenever you look at it from an angle.) The two agree the moment the finger touches.
            if (depth < HoverDepth && depth > BehindLimit)
            {
                Transform t = _panel.Transform;
                Vector3 eye = _body.Head.position, normal = t.forward, sight = point - eye;
                float facing = Vector3.Dot(sight, normal);
                if (Mathf.Abs(facing) > 0.0001f)
                {
                    float along = Vector3.Dot(t.position - eye, normal) / facing;
                    if (along > 0.6f && along < 1.6f) _panel.WorldToPage(eye + sight * along, out u, out v, out _);
                }
            }
            bool near = u > -0.03f && u < 1.03f && v > -0.03f && v < 1.03f && depth < HoverDepth && depth > BehindLimit;
            f.Flat = near && depth <= FlatDepth && (_owner == null || _owner == f);
            if (!near || (_owner != null && _owner != f))
            {
                if (_owner == f) Release(f);
                f.LastDepth = float.NaN;
                return;
            }

            _owner = f;
            u = Mathf.Clamp01(u); v = Mathf.Clamp01(v);
            // While pressed the press point holds still, so a hand that wobbles a little still lets go on the same button. Sliding further drags.
            if (f.Pressed && !f.Dragging) { if (Metres(u - f.PressU, v - f.PressV) > DragStart) f.Dragging = true; else { u = f.PressU; v = f.PressV; } }
            MoveTo(f, u, v);

            // A press counts when the dot arrives from the front (or first shows up already on the menu after a fast poke), never when it
            // comes back out from behind.
            bool fromFront = float.IsNaN(f.LastDepth) ? depth > -0.02f : f.LastDepth > PressDepth;
            if (!f.Pressed && depth <= PressDepth && fromFront) Press(f, u, v, left, 0.35f, 0.03f);
            else if (f.Pressed && depth > ReleaseDepth) { f.Pressed = false; _page.PointerUp(f.U, f.V); }
            f.LastDepth = depth;
        }

        private void Release(Finger f)
        {
            if (f.Pressed) _page.PointerUp(f.U, f.V);
            if (f.Hovering) _page.PointerGone();
            f.Pressed = f.Hovering = f.Flat = false;
            if (_owner == f) _owner = null;
        }

        private void ReleasePointers()
        {
            Release(_leftFinger); Release(_rightFinger); Release(_beam);
            _leftFinger.LastDepth = _rightFinger.LastDepth = 0f;         // a finger that is in the menu now must come out before it presses again
            _calmAt = -1f;
            _stick = null;
            if (_mouseDown) _page.PointerUp(_mouseU, _mouseV);
            if (_mouseOver) _page.PointerGone();
            _mouseDown = _mouseOver = false;
        }

        // ------------------------------------------------------------------ the dot at your fingertip

        private GameObject _dot;
        private Material _dotMat;
        private Mesh _dotMesh;

        private void ShowDot(bool show, Vector3 at)
        {
            if (!show) { if (_dot != null && _dot.activeSelf) _dot.SetActive(false); return; }
            if (_dot == null)
            {
                _dotMat = _panel.OverlayMaterial();
                _dotMat.name = "MonkeyRagdoll.FingerDot";
                _dotMat.SetTexture(_panel.TextureProperty, Texture2D.whiteTexture);
                _dotMesh = Shapes.Ball("MonkeyRagdoll.FingerDot");
                _dot = Shapes.Thing("MonkeyRagdoll.FingerDot", _dotMesh, _dotMat, _withYou, _panel.Transform.gameObject.layer);
            }
            _dot.transform.position = at;
            _dot.transform.localScale = Vector3.one * DotSize;
            if (!_dot.activeSelf) _dot.SetActive(true);
        }

        // Touching: the dot lies flat on the menu, a hair in front of it.
        private void FlatDot(Finger f)
        {
            Transform t = _panel.Transform;
            ShowDot(true, _panel.PageToWorld(f.U, f.V) - t.forward * 0.001f);
            _dot.transform.rotation = t.rotation;
            _dot.transform.localScale = new Vector3(DotSize, DotSize, DotSize * 0.1f) * (f.Pressed ? 0.8f : 1f);
        }

        // ------------------------------------------------------------------ the mouse, on the monitor

        private bool _mouseOver, _mouseDown;
        private float _mouseU, _mouseV;
        /// <summary>Self-test: this mouse instead of the real one (window pixels from the bottom left, the button, notches of the wheel).</summary>
        internal bool FakeMouse, FakeButton;
        internal Vector2 FakeAt;
        internal float FakeWheel;
        private bool _fakeWas;

        private void MousePointer()
        {
            StickBusy = false; _stick = null; _turnHold.Set(false);
            Vector2 at; bool down, up; float wheel;
            if (FakeMouse) { at = FakeAt; down = FakeButton && !_fakeWas; up = !FakeButton && _fakeWas; wheel = FakeWheel; _fakeWas = FakeButton; FakeWheel = 0f; }
            else
            {
                Mouse m = Mouse.current;
                if (m == null || !Application.isFocused) { if (_mouseOver || _mouseDown) ReleasePointers(); OnMenu = false; return; }      // clicks for other windows are not for the menu
                at = m.position.ReadValue(); down = m.leftButton.wasPressedThisFrame; up = !m.leftButton.isPressed;
                wheel = m.scroll.ReadValue().y;
                if (Mathf.Abs(wheel) >= 10f) wheel /= 120f;          // some versions count a notch as 120
            }
            Rect r = _monitor.Where;
            float u = (at.x - r.x) / r.width, v = (Screen.height - at.y - r.y) / r.height;
            bool over = On(u, v);
            if (over || _mouseDown)
            {
                u = Mathf.Clamp01(u); v = Mathf.Clamp01(v);
                if (!_mouseOver || u != _mouseU || v != _mouseV) _page.PointerMove(u, v);
                _mouseOver = true; _mouseU = u; _mouseV = v;
                if (over && down) { _mouseDown = true; _page.PointerDown(u, v); }
                if (over && Mathf.Abs(wheel) > 0.01f) _page.Scroll(wheel * WheelLines);
            }
            else if (_mouseOver) { _mouseOver = false; _page.PointerGone(); }
            if (_mouseDown && up)
            {
                _mouseDown = false;
                _page.PointerUp(_mouseU, _mouseV);
                if (!over) { _mouseOver = false; _page.PointerGone(); }
            }
            OnMenu = _mouseOver;
        }
    }
}
