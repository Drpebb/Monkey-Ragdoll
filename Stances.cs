// Emotes, and the four poses you can hold: handstand, body follows your look, head spin, spin.
//
// Like the backflip they only change how your monkey is shown, after the game has put it where you are (Moves.cs calls
// StancePose from there). You keep moving with your own hands all the time.
//
// One of them shows at a time and the newest wins; a backflip goes over all of them and then they come back. At every change the
// difference between the pose shown until then and the new one is noted, and that difference melts away: so nothing jumps, and one
// emote runs into the next without passing through your own pose. The head spin and the spaz go on top of whatever shows.

using System;
using BepInEx.Configuration;
using GorillaLocomotion;
using UnityEngine;

namespace MonkeyRagdoll
{
    /// <summary>
    /// A whole pose of the monkey. Middle and body are seen from your own middle and the way you face, everything else from the shown
    /// body itself, so it goes along when the body turns. Lengths at monkey size 1.
    /// </summary>
    internal struct Look
    {
        public Vector3 Mid; public Quaternion Body;
        public Quaternion Head;
        public Vector3 L, R; public Quaternion LT, RT;
        public bool OwnHead, OwnHands;                       // these are simply yours: worked out from where yours are (Yours)
        public float Own;                                    // how much the shown hands are yours, 0..1
        public Vector3 FL, FR;                               // fingers: thumb, index, middle

        /// <summary>Fills in head and hands that are yours, as this body sees them.</summary>
        public void Yours(Vector3 middle, Quaternion body, float s, in Mine m)
        {
            Quaternion back = Quaternion.Inverse(body);
            if (OwnHead) Head = back * m.Head;
            if (!OwnHands) return;
            L = back * (m.LeftAt - middle) / s; R = back * (m.RightAt - middle) / s;
            LT = back * m.Left; RT = back * m.Right;
            FL = m.FL; FR = m.FR;
        }

        public bool Sane()
        {
            float all = Mid.x + Mid.y + Mid.z + Body.x + Body.y + Body.z + Body.w + Head.x + Head.y + Head.z + Head.w + L.x + L.y + L.z + R.x + R.y + R.z
                + LT.x + LT.y + LT.z + LT.w + RT.x + RT.y + RT.z + RT.w + FL.x + FL.y + FL.z + FR.x + FR.y + FR.z;
            return !float.IsNaN(all) && !float.IsInfinity(all) && Mid.sqrMagnitude < 900f && (Own > 0.999f || (L.sqrMagnitude < 100f && R.sqrMagnitude < 100f));
        }
    }

    /// <summary>Where your own head and hands are this frame, as the game set them.</summary>
    internal struct Mine
    {
        public Vector3 HeadAt, LeftAt, RightAt;
        public Quaternion Head, Left, Right;
        public Vector3 FL, FR;
    }

    /// <summary>The difference between two poses, melting away.</summary>
    internal struct Melt
    {
        public bool On;
        private float _t, _for;
        private bool _coast;                                  // the body runs out of a spin instead of starting from rest
        private Vector3 _mid, _body, _head, _l, _r, _lt, _rt, _fl, _fr;       // turns as turn vectors, in degrees
        private float _own;
        private bool _ownL;                                   // the hands of the old pose were simply yours

        /// <summary>was: the pose shown until now, to: the new one; both already filled in as seen from the body it starts from.</summary>
        public void Start(in Look was, in Look to, float spun)
        {
            _mid = was.Mid - to.Mid; _body = Vec(Quaternion.Inverse(to.Body) * was.Body);
            _coast = spun > 0f;
            float half = _body.magnitude;
            if (_coast) { if (half > 1f && _body.y > 60f) _body *= 1f - 360f / half; }         // on round the way it was going, not back, unless it has only just begun a round
            else if (half > 120f)
            {
                // Half a turn or so can go either way round: over the front, as people go into a handstand and out of it.
                Vector3 other = _body * (1f - 360f / half);
                if ((to.Body * Turn(other * 0.5f) * Vector3.up).z > (to.Body * Turn(_body * 0.5f) * Vector3.up).z + 0.01f) _body = other;
            }
            _head = Vec(Quaternion.Inverse(to.Head) * was.Head);
            _l = was.L; _r = was.R; _ownL = was.OwnHands;
            _lt = Vec(Quaternion.Inverse(to.LT) * was.LT); _rt = Vec(Quaternion.Inverse(to.RT) * was.RT);
            _fl = was.FL - to.FL; _fr = was.FR - to.FR; _own = was.Own - to.Own;
            _t = 0f;
            float turn = _body.magnitude;
            _for = _coast ? Mathf.Clamp(2f * turn / (spun * 360f), 0.25f, 0.6f) : 0.2f + 0.2f * Mathf.Clamp01((turn - 30f) / 120f);     // a big turn takes a little longer
            On = _mid.sqrMagnitude + (was.L - to.L).sqrMagnitude + (was.R - to.R).sqrMagnitude > 1e-7f || turn + _head.magnitude + _lt.magnitude + _rt.magnitude > 0.05f
                || Mathf.Abs(_own) > 0.001f || _fl.sqrMagnitude + _fr.sqrMagnitude > 1e-5f;
        }

        public void Step(float dt) { _t += dt; if (_t >= _for) On = false; }

        public void Body(ref Look p)
        {
            if (!On) return;
            float left = Left();
            p.Mid += _mid * left;
            float x = 1f - Mathf.Clamp01(_t / _for);
            p.Body = (p.Body * Turn(_body * (_coast ? x * x : left))).normalized;
        }

        /// <summary>own: your own hands, as the shown body sees them now.</summary>
        public void Rest(ref Look p, in Look own)
        {
            if (!On) return;
            float left = Left();
            p.Head *= Turn(_head * left);
            // From the old place on the body straight to the new one. Both are within reach, so everything between is; and it holds
            // while the body turns over under them.
            p.L = Vector3.Lerp(p.L, _ownL ? own.L : _l, left); p.R = Vector3.Lerp(p.R, _ownL ? own.R : _r, left);
            p.LT *= Turn(_lt * left); p.RT *= Turn(_rt * left);
            p.FL += _fl * left; p.FR += _fr * left;
            p.Own = Mathf.Clamp01(p.Own + _own * left);
        }

        private float Left() { float x = Mathf.Clamp01(_t / _for); return 1f - x * x * (3f - 2f * x); }

        /// <summary>A turn as its axis times its degrees, the short way round.</summary>
        public static Vector3 Vec(Quaternion q)
        {
            if (q.w < 0f) q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
            Vector3 v = new Vector3(q.x, q.y, q.z);
            float m = v.magnitude;
            return m < 1e-6f ? Vector3.zero : v * (2f * Mathf.Atan2(m, q.w) * Mathf.Rad2Deg / m);
        }

        public static Quaternion Turn(Vector3 v)
        {
            float a = v.magnitude;
            return a < 1e-4f ? Quaternion.identity : Quaternion.AngleAxis(a, v / a);
        }
    }

    /// <summary>
    /// Body follows your look: the body's turn is your head's turn, or a share of it. At share 1 that is simply the head's own turn, which
    /// has no poles. A share needs a direction the body faces, and that has none when the head is upside down; so the direction is
    /// carried along from frame to frame there instead of being read from the game (whose own answer flips round by 180 degrees).
    /// </summary>
    internal struct Following
    {
        private bool _on;
        private Quaternion _face, _was, _shown, _headWas;

        public void Forget() { _on = false; }

        /// <summary>head: your head's turn; body: upright, the way the game says you face. share: 0 = upright. All in the world.</summary>
        public Quaternion Step(Quaternion head, Quaternion body, float share, float dt)
        {
            Vector3 up = body * Vector3.up;
            if (!_on) { _on = true; _face = body; _was = Short(Quaternion.Inverse(body) * head); _shown = Part(body, _was, share); _headWas = head; return _shown; }
            // How far you turned round your own upright axis since the last frame (snap turns too): body and direction come along at once.
            Quaternion moved = head * Quaternion.Inverse(_headWas);
            _headWas = head;
            float turned = Mathf.DeltaAngle(0f, 2f * Mathf.Atan2(Vector3.Dot(new Vector3(moved.x, moved.y, moved.z), up), moved.w) * Mathf.Rad2Deg);
            Quaternion along = Quaternion.AngleAxis(turned, up);
            _face = (along * _face).normalized; _shown = (along * _shown).normalized;
            // Then slowly to what the game says, less and less the further over the head is.
            float tilt = Vector3.Angle(head * Vector3.up, up), trust = Mathf.Clamp01((145f - tilt) / 40f);
            float off = Vector3.SignedAngle(_face * Vector3.forward, body * Vector3.forward, up);
            _face = (Quaternion.AngleAxis(Mathf.Clamp(off * (1f - Mathf.Exp(-dt * 25f * trust)), -400f * dt, 400f * dt), up) * _face).normalized;
            Quaternion now = Quaternion.Inverse(_face) * head;
            if (Quaternion.Dot(now, _was) < 0f) now = new Quaternion(-now.x, -now.y, -now.z, -now.w);           // the same way round as before, also past 180 degrees
            if (tilt < 75f) now = Short(now);
            _was = now;
            Quaternion aim = Part(_face, now, share);
            // A touch of smoothing: the body has weight. Never faster than a body could be thrown round.
            float gap = Quaternion.Angle(_shown, aim), step = gap * (1f - Mathf.Exp(-dt * 22f));
            _shown = gap < 0.01f ? aim : Quaternion.Slerp(_shown, aim, Mathf.Min(step, 1100f * dt) / gap).normalized;
            return _shown;
        }

        private static Quaternion Part(Quaternion face, Quaternion lean, float share)
        {
            Vector3 v = new Vector3(lean.x, lean.y, lean.z);
            float m = v.magnitude;
            return m < 1e-6f ? face : face * Quaternion.AngleAxis(2f * Mathf.Atan2(m, lean.w) * Mathf.Rad2Deg * share, v / m);
        }

        private static Quaternion Short(Quaternion q) { return q.w < 0f ? new Quaternion(-q.x, -q.y, -q.z, -q.w) : q; }
    }

    public sealed partial class Plugin
    {
        private enum Stance { None, Emote, Handstand, LookBody, Spin, Flip }

        private ConfigEntry<float> _lookAmount, _spinSpeed, _headSpinSpeed;

        // Other players get your turn about 9 times a second and go 15.5 % of the way there each frame, the short way round. Up to
        // 2 turns a second they see an even spin; from 2.25 it stutters and runs backwards now and then, at 4 it only shakes
        // (uitest/stances/spin_seen.py). So 2 is the most.
        private const float FastestSpin = 2f;
        private const float SitHigh = 0.31f;                  // how high the monkey's middle is when it sits upright on the ground
        private const float Reach = 0.788f;                   // shoulder to wrist, arm straight
        private const float Stride = 0.9f;                    // how far one round of a walk goes

        private Stance _want, _src;                           // what you asked for, and what shows (the newest pose; the old one melts away)
        private bool _again;                                  // a new emote: change over even if one shows already
        private Melt _melt;
        private Look _last;                                   // the pose shown last, without the head spin
        private bool _showing;                                // the last frame was shown by this
        private float _stepDt, _awayFor;
        private Vector3 _realWas, _pace;                      // your middle a frame ago; how fast you go over the ground (at size 1)
        private Mine _mine;                                   // where your own head and hands are, set by Overlay
        private Vector3 _ownAt; private Quaternion _ownTurn;  // where the game put your monkey

        private Emote _emote;
        private float _emoteT, _emoteRate;
        private float _floorY, _floorOff, _floorV;            // the height the emote stands on, how far that still is from where it should be, and how fast it gets there
        private bool _floorNew, _floorHit;

        private Following _follow;
        private float _lookW;
        private float _spinAngle, _spinRate;
        private bool _headSpin;
        private float _headAngle, _headRate;

        private float _standYaw, _standH, _standHV, _standT;
        private Vector3 _standFlat, _standFlatV;
        private bool _standNew;

        // ---- what the monkey itself is like, read once
        private VRRig _knownRig;
        private GorillaIK _knownArms;
        private Vector3 _neck = NeckAt, _shoulder = ShoulderAt;                     // from the rig's own place; the middle between the shoulders, from the monkey's middle
        private float _shoulderHalf = 0.13f;
        private readonly VRMap[] _knuckles = new VRMap[6];
        private bool _linksOff;
        private static readonly Vector3 NeckAt = new Vector3(0f, -0.0012f, 0.022f), ShoulderAt = new Vector3(0f, 0.1147f, 0.0162f);

        private bool StanceOn { get { return _want != Stance.None || _src != Stance.None || _melt.On || _headSpin || _headAngle > 0f; } }       // the monkey is shown in some other pose than yours (blending in and out included)
        private bool HandsBusy { get { return Posed(_want) || Posed(_src) || (_melt.On && _last.Own < 0.999f); } }      // the shown hands are not where your hands are
        private Emote Playing { get { return _want == Stance.Emote ? _emote : null; } }                                 // the emote that plays now
        private static bool Posed(Stance s) { return s == Stance.Emote || s == Stance.Spin; }

        private void SetUpStances()
        {
            _lookAmount = Config.Bind("Moves", "LookAmount", 1f, "Body follows your look: how much of it (0.2 to 1.5).");
            _spinSpeed = Config.Bind("Moves", "SpinSpeed", 1.5f, "Spin: turns a second (0.2 to 2). Faster than 2, others would only see you shake.");
            _headSpinSpeed = Config.Bind("Moves", "HeadSpinSpeed", 1f, "Head spin: turns a second (0.2 to 2).");
            EmoteBook.Load(System.IO.Path.Combine(BepInEx.Paths.ConfigPath, "MonkeyRagdoll", "emotes"), s => Logger.LogInfo(s));
        }

        // ------------------------------------------------------------------ start and end

        private bool Hanging { get { return _player.isClimbing || _rig.grabbedRopeIndex != -1; } }

        private bool CanStance(string what)
        {
            if (!_canOverlay || _overlayBroken || Limp || StudioOn || !_bound || MonkeyAway) return false;
            if (!Hanging) return true;
            Logger.LogInfo(what + ": not while you climb.");
            return false;
        }

        // Every frame you are on your feet: reads _fire for Handstand, LookBody, HeadSpin, Spin.
        private void StanceTick(float dt)
        {
            if (_fire[(int)Act.Handstand]) Switch(Stance.Handstand, "Handstand");
            if (_fire[(int)Act.LookBody]) Switch(Stance.LookBody, "Body follows your look");
            if (_fire[(int)Act.Spin]) Switch(Stance.Spin, "Spin");
            if (_fire[(int)Act.HeadSpin] && (_headSpin || CanStance("Head spin"))) { _headSpin = !_headSpin; Logger.LogInfo("Head spin " + (_headSpin ? "on." : "off.")); Buzz(GorillaTagger.Instance); }
            if (!StanceOn) return;
            _stepDt += dt;
            if (MonkeyAway)
            {
                // Another mod has the monkey (a replay): nothing of ours shows, and after a while it is over.
                _showing = false;
                Dress(); HeadBack();
                if ((_awayFor += dt) > 2f) EndStances();
                return;
            }
            _awayFor = 0f;
            if (Posed(_want) && Hanging) { Logger.LogInfo((_want == Stance.Emote ? _emote.Name : "Spin") + " stopped: you are climbing."); _want = Stance.None; }
        }

        private void Switch(Stance to, string name)
        {
            bool on = _want != to;
            if (on && !CanStance(name)) return;
            _want = on ? to : Stance.None;
            Logger.LogInfo(name + (on ? " on." : " off."));
            if (on) Begun();
            Buzz(GorillaTagger.Instance);
        }

        private void PlayEmote(Emote e)                       // the one that plays already: stops it
        {
            if (e == null || e.Frames == 0) return;
            if (_want == Stance.Emote && _emote == e) { StopEmote(); return; }
            if (!CanStance(e.Name)) return;
            _want = Stance.Emote; _emote = e; _again = true;
            Logger.LogInfo("Emote: " + e.Name + ".");
            Begun();
            Buzz(GorillaTagger.Instance);
        }

        private void StopEmote()
        {
            if (_want != Stance.Emote) return;
            _want = Stance.None;
            Logger.LogInfo("Emote stopped.");
        }

        private void Begun()
        {
            if (!Posed(_want)) return;
            StraightHands();
            // Nobody holds a hand that is not there.
            try { _rig.leftHandLink.BreakLink(); _rig.rightHandLink.BreakLink(); } catch { }
        }

        private bool MoveIsOn(Act act)                        // Handstand, LookBody, HeadSpin, Spin
        {
            return act == Act.Handstand ? _want == Stance.Handstand : act == Act.LookBody ? _want == Stance.LookBody : act == Act.Spin ? _want == Stance.Spin : act == Act.HeadSpin && _headSpin;
        }

        // At once, no blending: a fall starts, or the player is gone. The game puts the monkey back on its next step.
        private void EndStances()
        {
            if (!StanceOn && !_showing && _bare.Count == 0) return;
            _want = _src = Stance.None;
            _melt.On = false; _showing = _again = _headSpin = false;
            _headAngle = _headRate = _stepDt = _awayFor = 0f;
            Dress();
            if (!Limp) HeadBack();
        }

        // ------------------------------------------------------------------ the pose, every frame

        // From Overlay, after the game placed the monkey at pos, rot (and, in a backflip, after the flip was put on it).
        private void StancePose(Vector3 pos, Quaternion rot)
        {
            float dt = Mathf.Min(_stepDt, 0.1f); _stepDt = 0f;
            float s = Drawn();
            Vector3 up = rot * Vector3.up, real = pos + rot * (WholeMid * s);
            Vector3 neck = _knownArms != null && !Flipping ? _knownArms.headBone.position : pos + rot * (_neck * s);
            if ((neck - pos).sqrMagnitude > 0.36f * s * s) neck = pos + rot * (_neck * s);

            // How fast you go. A teleport is no movement.
            Vector3 moved = Vector3.ProjectOnPlane(real - _realWas, up);
            bool jumped = !_showing || (real - _realWas).sqrMagnitude > 2.25f * Mathf.Max(1f, s * s);
            _realWas = real;
            if (jumped) { _floorNew = _standNew = true; _pace = Vector3.zero; }
            else if (dt > 1e-4f) _pace = Vector3.Lerp(_pace, moved / (dt * s), 1f - Mathf.Exp(-dt / 0.12f));

            Stance aim = Flipping ? Stance.Flip : _want == Stance.Handstand && Hanging ? Stance.None : _want;
            if (!_showing) { _src = Stance.None; _melt.On = false; if (Flipping) _src = Stance.Flip; }
            float spun = 0f;
            bool change = aim != _src || (_again && aim == Stance.Emote);
            if (change && aim == Stance.None && _src == Stance.LookBody && _lookW > 0f) change = false;       // it swings back about the neck by itself
            if (change)
            {
                if (_src == Stance.Spin && aim == Stance.None) spun = Mathf.Max(0.3f, _spinRate);
                if (aim == Stance.Emote) { _floorNew = true; if (_again) { _emoteT = 0f; _emoteRate = 1f; _again = false; } }
                else if (aim == Stance.Handstand) _standNew = true;
                else if (aim == Stance.LookBody) { _lookW = 0f; _follow.Forget(); }
                else if (aim == Stance.Spin) _spinAngle = _spinRate = 0f;
                _src = aim;
            }

            Look to = default;
            to.Body = to.Head = to.LT = to.RT = Quaternion.identity;
            switch (_src)
            {
                case Stance.Emote: EmoteLook(ref to, real, rot, up, s, dt); break;
                case Stance.Handstand: HandstandLook(ref to, real, rot, up, s, dt); break;
                case Stance.LookBody: FollowLook(ref to, real, rot, neck, s, dt); break;
                case Stance.Spin: SpinLook(ref to, real, rot, s, dt); break;
                case Stance.Flip: FlippedLook(ref to, real, rot, s); break;
                default: to.OwnHead = to.OwnHands = true; to.Own = 1f; break;
            }
            to.Yours(real + rot * (to.Mid * s), rot * to.Body, s, _mine);

            if (change && _showing)
            {
                Vector3 mid0 = real + rot * (_last.Mid * s); Quaternion body0 = rot * _last.Body;
                Look was = _last, seen = to;
                was.OwnHands = was.Own > 0.999f;                                  // yours moved on since the last frame
                was.Yours(mid0, body0, s, _mine); seen.Yours(mid0, body0, s, _mine);
                _melt.Start(was, seen, spun);
            }
            else if (change)
            {
                Look own = default;                                             // the first frame: from your own pose
                own.Body = own.Head = own.LT = own.RT = Quaternion.identity; own.OwnHead = own.OwnHands = true; own.Own = 1f;
                Look seen = to;
                own.Yours(real, rot, s, _mine); seen.Yours(real, rot, s, _mine);
                _melt.Start(own, seen, 0f);
            }
            _melt.Step(dt);
            bool melting = _melt.On;
            _melt.Body(ref to);
            Vector3 mid = real + rot * (to.Mid * s); Quaternion body = (rot * to.Body).normalized;
            if (melting)
            {
                Look own = default; own.OwnHands = true; own.Yours(mid, body, s, _mine);
                to.Yours(mid, body, s, _mine); _melt.Rest(ref to, own);
                KeepUp(ref to, real, up, mid, body, s);
            }
            if (!to.Sane())
            {
                Logger.LogWarning("The pose made no sense, so " + (_src == Stance.Emote ? _emote.Name : _src.ToString()) + " was stopped.");
                OwnPose();
                EndStances();
                return;
            }
            _last = to; _showing = true;
            if (melting) _last.OwnHead = false;                                    // still on its way from another pose: not yours yet

            // ---- onto the monkey
            bool ownHands = to.OwnHands && !melting;
            if (_src != Stance.Flip || melting)
            {
                Vector3 at = mid - body * (WholeMid * s);
                _rigT.SetPositionAndRotation(at, body);
                _rig.syncPos = at;
                Quaternion head = to.OwnHead && !melting ? _mine.Head : (body * to.Head).normalized;
                if (_src == Stance.LookBody || _src == Stance.None) _headT.position = _mine.HeadAt;                   // the head itself has not gone anywhere
                _headT.rotation = head;
                if (ownHands) { _leftT.SetPositionAndRotation(_mine.LeftAt, _mine.Left); _rightT.SetPositionAndRotation(_mine.RightAt, _mine.Right); }
                else
                {
                    _leftT.SetPositionAndRotation(mid + body * (to.L * s), (body * to.LT).normalized);
                    _rightT.SetPositionAndRotation(mid + body * (to.R * s), (body * to.RT).normalized);
                    for (int i = 0; i < 6; i++)
                        if (_knuckles[i] != null) { _knuckles[i].calcT = Mathf.Clamp01(i < 3 ? to.FL[i] : to.FR[i - 3]); _knuckles[i].LerpFinger(1f, false); }
                }
            }
            HeadRound(dt, body);

            if (!ownHands)
            {
                // Others would pull the shown hand onto the moving floor your real hand is on, and could take it by the hand.
                _rig.mountedMovingSurfaceId = -1;
                if (!_linksOff) try { _rig.leftHandLink.RejectGrabsFor(0.5f); _rig.rightHandLink.RejectGrabsFor(0.5f); } catch { _linksOff = true; }
            }
            else if (_src == Stance.Handstand && _rig.mountedMovingSurfaceIsBody) _rig.mountedMovingSurfaceId = -1;

            if (_src != Stance.Flip) Eyes(mid, body, s, dt);
            if (_src == Stance.None && !_melt.On && _want == Stance.None && !_headSpin && _headAngle <= 0f) { _showing = false; Dress(); HeadBack(); }
        }

        // On the way from one pose to the next no hand goes into the ground, however the body turns. Your own hands are where they are.
        private void KeepUp(ref Look to, Vector3 real, Vector3 up, Vector3 mid, Quaternion body, float s)
        {
            if (up.y < 0.94f || !Physics.Raycast(real + up * (0.1f * s), -up, out RaycastHit under, 3.5f * s, _player.locomotionEnabledLayers.value, QueryTriggerInteraction.Ignore)) return;
            float ground = under.point.y;
            Quaternion back = Quaternion.Inverse(body);
            Lift(0, ref to.L, to.LT, to.FL, _mine.LeftAt, _mine.Left, _mine.FL); Lift(1, ref to.R, to.RT, to.FR, _mine.RightAt, _mine.Right, _mine.FR);
            void Lift(int side, ref Vector3 hand, Quaternion turn, Vector3 fingers, Vector3 own, Quaternion ownTurn, Vector3 ownFingers)
            {
                Vector3 at = mid + body * (hand * s);
                float bare = own.y - HandNeed(side, ownTurn, Shut(ownFingers)) * s;
                at.y = Mathf.Max(at.y, Mathf.Min(ground, bare) + HandNeed(side, body * turn, Shut(fingers)) * s);
                hand = back * (at - mid) / s;
            }
        }

        // The monkey's size as it is drawn: the game takes a moment to grow or shrink it.
        private float Drawn()
        {
            float s = _rigT.lossyScale.x;
            return s > 0.01f && s < 100f ? s : Size();
        }

        // What the monkey is like: neck and shoulders from its own bones, and its fingers. Once per monkey.
        private void Know()
        {
            if (_knownRig == _rig) return;
            float s = Drawn();
            _knownRig = _rig; _knownArms = null; _neck = NeckAt; _shoulder = ShoulderAt; _shoulderHalf = 0.13f;
            Dress();
            StraightHands();
            _knuckles[0] = _rig.leftThumb; _knuckles[1] = _rig.leftIndex; _knuckles[2] = _rig.leftMiddle; _knuckles[3] = _rig.rightThumb; _knuckles[4] = _rig.rightIndex; _knuckles[5] = _rig.rightMiddle;
            GorillaIK ik = _rig.GetComponent<GorillaIK>();
            if (ik == null || ik.headBone == null || ik.leftUpperArm == null || ik.rightUpperArm == null) { Logger.LogInfo("The monkey's neck and shoulders were not found; plain ones are used."); return; }
            Quaternion back = Quaternion.Inverse(_rigT.rotation);
            Vector3 at = _rigT.position, l = back * (ik.leftUpperArm.position - at) / s, r = back * (ik.rightUpperArm.position - at) / s, n = back * (ik.headBone.position - at) / s;
            Vector3 middle = (l + r) * 0.5f - WholeMid;
            float half = (r - l).magnitude * 0.5f;
            if (n.magnitude < 0.5f) { _neck = n; _knownArms = ik; }
            if (middle.magnitude < 0.4f && half > 0.04f && half < 0.35f) { _shoulder = new Vector3(0f, middle.y, middle.z); _shoulderHalf = half; }
        }

        // ------------------------------------------------------------------ an emote

        private void EmoteLook(ref Look to, Vector3 real, Quaternion rot, Vector3 up, float s, float dt)
        {
            Emote e = _emote;
            float rate = 1f, length = e.Seconds;
            if (e.ByWalking && length > 0f)
            {
                // Its steps go as fast as you do; standing still it walks slowly on the spot.
                float pace = _pace.magnitude;
                rate = Mathf.Lerp(0.6f, Mathf.Clamp(pace * length / Stride, 0.5f, 1.8f), Ease((pace - 0.12f) / 0.25f));
            }
            _emoteRate = Mathf.Lerp(_emoteRate, rate, 1f - Mathf.Exp(-dt / 0.1f));
            _emoteT += dt * (e.ByWalking ? _emoteRate : 1f);
            if (e.Loop) { if (length > 0f) _emoteT = Mathf.Repeat(_emoteT, length); }
            else if (_emoteT >= length && _want == Stance.Emote) _want = Stance.None;                        // done: back to your own pose from the next frame on
            e.At(_emoteT, out EmotePose p);

            float ground = Ground(real, up, s, dt);                                                       // seen from your middle, along your own up
            to.Mid = new Vector3(p.Mid.x, ground + Mathf.Max(p.Mid.y, BodyNeed(p.Body, p.Body * p.Head)), p.Mid.z);
            to.Body = p.Body; to.Head = p.Head;
            to.FL = new Vector3(p.LThumb, p.LIndex, p.LMiddle); to.FR = new Vector3(p.RThumb, p.RIndex, p.RMiddle);
            Vector3 mid = real + rot * (to.Mid * s); Quaternion body = rot * p.Body;
            float floor = up.y > 0.94f ? real.y + ground * s : -1e6f;                                       // where down is somewhere else, hands do not lie on it
            Hands(ref to, p.Left, p.Right, e.HandTurns, p.LeftTurn, p.RightTurn, real, rot, mid, body, floor, s);
        }

        // Hands at these wrists. Their turns as recorded, or straight on from the forearm as it will be drawn, flat where they lie on the ground.
        private void Hands(ref Look to, Vector3 left, Vector3 right, bool turned, Quaternion lt, Quaternion rt, Vector3 real, Quaternion rot, Vector3 mid, Quaternion body, float floor, float s)
        {
            Quaternion back = Quaternion.Inverse(body);
            _rigT.SetPositionAndRotation(mid - body * (WholeMid * s), body);                                  // the shoulders have to be where they will be
            if (turned)
            {
                Vector3 l = mid + body * (left * s), r = mid + body * (right * s);
                l.y = Mathf.Max(l.y, floor + HandNeed(0, body * lt, Shut(to.FL)) * s); r.y = Mathf.Max(r.y, floor + HandNeed(1, body * rt, Shut(to.FR)) * s);
                to.L = back * (l - mid) / s; to.R = back * (r - mid) / s; to.LT = lt; to.RT = rt;
                return;
            }
            FlipHand(0, _leftT, _mine.LeftAt, _mine.Left, left, Vector3.zero, 0f, 1f, real, rot, mid, body, floor, s, Shut(_mine.FL), Shut(to.FL));
            FlipHand(1, _rightT, _mine.RightAt, _mine.Right, right, Vector3.zero, 0f, 1f, real, rot, mid, body, floor, s, Shut(_mine.FR), Shut(to.FR));
            _leftT.GetPositionAndRotation(out Vector3 lp, out Quaternion lr); _rightT.GetPositionAndRotation(out Vector3 rp, out Quaternion rr);
            to.L = back * (lp - mid) / s; to.R = back * (rp - mid) / s; to.LT = back * lr; to.RT = back * rr;
        }

        // The ground under you, from your middle, at size 1 (so a negative number). Steps and rough ground are smoothed; with nothing
        // under you, your own height counts as standing height.
        private float Ground(Vector3 real, Vector3 up, float s, float dt)
        {
            bool hit = Physics.Raycast(real + up * (0.1f * s), -up, out RaycastHit under, (_floorHit ? 4f : 3.5f) * s, _player.locomotionEnabledLayers.value, QueryTriggerInteraction.Ignore);
            float top = Vector3.Dot(real, up), want = hit ? Vector3.Dot(under.point, up) : top - SitHigh * s;
            if (_floorNew) { _floorNew = false; _floorOff = _floorV = 0f; }
            else if (hit || _floorHit) _floorOff = _floorY - want;                                         // up in the air it goes up and down with you instead
            if (dt > 1e-4f) _floorOff = Mathf.SmoothDamp(_floorOff, 0f, ref _floorV, 0.07f, 9f * Mathf.Max(0.3f, s), dt);
            _floorHit = hit; _floorY = want + _floorOff;
            return (_floorY - top) / s;
        }

        // ------------------------------------------------------------------ handstand

        // Your hands stay exactly where they are; the body stands upside down over them, arms nearly straight.
        private void HandstandLook(ref Look to, Vector3 real, Quaternion rot, Vector3 up, float s, float dt)
        {
            to.OwnHands = true; to.Own = 1f;
            Vector3 right = rot * Vector3.right, l = Vector3.ClampMagnitude((_mine.LeftAt - real) / s, 1.6f), r = Vector3.ClampMagnitude((_mine.RightAt - real) / s, 1.6f);
            // The shoulders turn some way along when one hand is ahead of the other.
            Vector3 across = Vector3.ProjectOnPlane(r - l, up);
            float wide = across.magnitude, facing = wide > 1e-3f ? Vector3.Dot(across, right) / wide : 0f;
            float yaw = Mathf.Clamp(Vector3.SignedAngle(right, across, up), -50f, 50f) * 0.55f * Mathf.Clamp01((facing - 0.2f) * 2f) * Mathf.Clamp01((wide - 0.1f) * 8f);
            Vector3 flat = Vector3.ProjectOnPlane((l + r) * 0.5f, up);
            if (_standNew) { _standYaw = yaw; _standFlat = flat; _standFlatV = Vector3.zero; }
            _standYaw = Mathf.Lerp(_standYaw, yaw, 1f - Mathf.Exp(-dt / 0.15f));
            if (dt > 1e-4f) _standFlat = Vector3.SmoothDamp(_standFlat, flat, ref _standFlatV, 0.12f, 1e3f, dt);
            flat = Vector3.ProjectOnPlane(_standFlat, up);
            Quaternion face = Quaternion.AngleAxis(_standYaw, up) * rot;

            // As high as the arms reach: the lower hand carries, the other arm bends.
            Vector3 half = face * Vector3.right * _shoulderHalf;
            float hl = Over(l, flat - half, up), hr = Over(r, flat + half, up), low = Mathf.Min(hl, hr);
            float h = low - 0.04f * Mathf.Log(1f + Mathf.Exp((low - Mathf.Max(hl, hr)) / 0.04f));             // a soft "the smaller of the two"
            // Never into the ground with the head, nor through a roof if that can be helped.
            float hands = Mathf.Min(Vector3.Dot(l, up), Vector3.Dot(r, up)) + 0.15f;
            Vector3 from = real + (flat + up * hands) * s;
            int solid = _player.locomotionEnabledLayers.value;
            if (Physics.Raycast(from, up, out RaycastHit roof, 1.7f * s, solid, QueryTriggerInteraction.Ignore)) h = Mathf.Min(h, hands + roof.distance / s - 0.46f);
            float least = Physics.Raycast(from, -up, out RaycastHit floor, 3f * s, solid, QueryTriggerInteraction.Ignore) ? hands - floor.distance / s + 0.36f : -9f;
            h = Mathf.Max(h, least);
            if (_standNew) { _standH = h; _standHV = 0f; _standNew = false; }
            else if (dt > 1e-4f) _standH = Mathf.Max(least, Mathf.SmoothDamp(_standH, h, ref _standHV, 0.08f, 1e3f, dt));

            // Alive: it sways a little, and leans the way it walks.
            _standT = Mathf.Repeat(_standT + dt, 1000f);
            Vector3 lean = Vector3.ClampMagnitude(_pace * 3f, 12f);
            Quaternion sway = Melt.Turn(Vector3.Cross(up, lean)) * Quaternion.AngleAxis(1.8f * Mathf.Sin(_standT * 1.9f), face * Vector3.right) * Quaternion.AngleAxis(1.3f * Mathf.Sin(_standT * 1.3f + 1f), face * Vector3.forward);
            Quaternion body = sway * face * Quaternion.AngleAxis(180f, Vector3.right), back = Quaternion.Inverse(rot);
            to.Mid = back * (flat + up * _standH - body * _shoulder);
            to.Body = (back * body).normalized;
            // The head hangs, and looks where you look: down at the hands is back in the neck now.
            Quaternion own = back * _mine.Head;
            float nod = Mathf.Asin(Mathf.Clamp((own * Vector3.forward).y, -1f, 1f)) * Mathf.Rad2Deg, tip = Mathf.Asin(Mathf.Clamp((own * Vector3.right).y, -1f, 1f)) * Mathf.Rad2Deg;
            to.Head = Quaternion.Euler(Mathf.Clamp(nod * 0.6f - 8f, -45f, 25f), 0f, Mathf.Clamp(-tip * 0.5f, -25f, 25f));
        }

        // How high a shoulder over this spot can be with the hand there and the arm nearly straight.
        private static float Over(Vector3 hand, Vector3 shoulder, Vector3 up)
        {
            float d2 = Vector3.ProjectOnPlane(hand - shoulder, up).sqrMagnitude, arm = Reach * 0.965f;
            return Vector3.Dot(hand, up) + Mathf.Sqrt(Mathf.Max(arm * arm - d2, 0.06f));
        }

        // ------------------------------------------------------------------ body follows your look, spin, head spin

        private void FollowLook(ref Look to, Vector3 real, Quaternion rot, Vector3 neck, float s, float dt)
        {
            to.OwnHead = to.OwnHands = true; to.Own = 1f;
            _lookW = Mathf.MoveTowards(_lookW, _want == Stance.LookBody ? 1f : 0f, dt / 0.2f);
            Quaternion body = _follow.Step(_mine.Head, rot, Mathf.Clamp(_lookAmount.Value, 0.2f, 1.5f) * Ease(_lookW), dt), back = Quaternion.Inverse(rot);
            // It hangs on the neck, and the neck stays where it is.
            Vector3 fromNeck = Quaternion.Inverse(rot) * (real - neck);
            to.Mid = back * (neck + body * fromNeck - real) / s;
            to.Body = (back * body).normalized;
        }

        private void SpinLook(ref Look to, Vector3 real, Quaternion rot, float s, float dt)
        {
            float speed = Mathf.Clamp(_spinSpeed.Value, 0.2f, FastestSpin);
            _spinRate = Mathf.MoveTowards(_spinRate, speed, speed * dt / 0.25f);
            _spinAngle = Mathf.Repeat(_spinAngle + _spinRate * 360f * dt, 360f);
            to.Body = Quaternion.AngleAxis(_spinAngle, Vector3.up);
            to.Head = Quaternion.Inverse(rot) * _mine.Head;
            Vector3 wrist = new Vector3(_shoulderHalf + 0.70f, _shoulder.y + 0.05f, _shoulder.z + 0.04f);
            Hands(ref to, new Vector3(-wrist.x, wrist.y, wrist.z), wrist, false, Quaternion.identity, Quaternion.identity, real, rot, real, rot * to.Body, -1e6f, s);
        }

        private void FlippedLook(ref Look to, Vector3 real, Quaternion rot, float s)
        {
            _rigT.GetPositionAndRotation(out Vector3 at, out Quaternion body);
            Quaternion back = Quaternion.Inverse(rot), in_ = Quaternion.Inverse(body);
            Vector3 mid = at + body * (WholeMid * s);
            to.Mid = back * (mid - real) / s; to.Body = back * body; to.Head = in_ * _headT.rotation;
            to.L = in_ * (_leftT.position - mid) / s; to.R = in_ * (_rightT.position - mid) / s; to.LT = in_ * _leftT.rotation; to.RT = in_ * _rightT.rotation;
            to.FL = Fingers(0); to.FR = Fingers(3);
        }

        private Vector3 Fingers(int from)
        {
            return new Vector3(_knuckles[from] != null ? _knuckles[from].calcT : 0f, _knuckles[from + 1] != null ? _knuckles[from + 1].calcT : 0f, _knuckles[from + 2] != null ? _knuckles[from + 2].calcT : 0f);
        }

        // The head spin: on top of whatever the head does. Switched off, it finishes its round.
        private void HeadRound(float dt, Quaternion body)
        {
            float speed = Mathf.Clamp(_headSpinSpeed.Value, 0.2f, FastestSpin);
            if (!_headSpin && _headAngle <= 0f) { _headRate = 0f; return; }
            _headRate = Mathf.MoveTowards(_headRate, _headSpin ? speed : Mathf.Max(speed, 1.2f), Mathf.Max(speed, 1.2f) * dt / 0.25f);
            _headAngle += _headRate * 360f * dt;
            if (!_headSpin && _headAngle >= 360f) { _headAngle = 0f; return; }
            _headAngle = Mathf.Repeat(_headAngle, 360f);
            _headT.rotation = (body * Quaternion.AngleAxis(_headAngle, Vector3.up) * Quaternion.Inverse(body) * _headT.rotation).normalized;
        }

        // ------------------------------------------------------------------ what your own eyes see

        private readonly System.Collections.Generic.List<GameObject> _bare = new System.Collections.Generic.List<GameObject>();      // what is hidden from your own eyes now, and the layers it was on
        private readonly System.Collections.Generic.List<int> _bareWas = new System.Collections.Generic.List<int>();
        private float _headSince = 9f, _bareSince = 9f;

        // Your own head is drawn once it is away from your eyes. And while your eyes are inside the shown body, what it wears is not
        // drawn for you: the skin itself only shows from outside, so from in there you see your arms and the world. Both wait a moment
        // before they change again, so nothing flickers.
        private void Eyes(Vector3 mid, Quaternion body, float s, float dt)
        {
            Vector3 eye = Quaternion.Inverse(body) * (_camT.position - mid) / s;
            _headSince += dt; _bareSince += dt;
            bool posed = _src == Stance.Emote || _src == Stance.Handstand || _melt.On;
            float head = (eye - (_neck - WholeMid) - _last.Head * new Vector3(0f, 0.1f, 0.03f)).magnitude;
            bool away = posed && head > (_flipHead ? 0.28f : 0.40f);
            if (away != _flipHead && (_headSince > 0.3f || !posed || (_flipHead && head < 0.2f)))
            {
                bool bare = _bare.Count > 0;
                if (bare) Dress();                                              // ShowHead must not take these for hats
                _flipHead = away; _headSince = 0f; _scale = Size(); ShowHead(away);
                if (bare) Undress(mid, s);
            }
            float axis = Mathf.Clamp(eye.y, -0.2f, 0.12f), inside = new Vector3(eye.x, eye.y - axis, eye.z - 0.02f).magnitude;
            bool hide = posed && inside < (_bareOn ? 0.29f : 0.21f);
            if (hide == _bareOn || (_bareSince < 0.3f && posed)) return;
            _bareSince = 0f;
            if (hide) Undress(mid, s); else Dress();
        }

        private bool _bareOn;

        private void Undress(Vector3 mid, float s)
        {
            _bareOn = true;
            int mirror = LayerMask.NameToLayer("MirrorOnly");
            SkinnedMeshRenderer skin = _rig.mainSkin;
            if (mirror < 0 || skin == null || skin.gameObject.layer == mirror) return;
            int seen = skin.gameObject.layer;
            Material fur = skin.sharedMaterial;
            bool both = fur != null && fur.HasProperty("_Cull") && fur.GetFloat("_Cull") < 1.5f;               // its inside is drawn too: then the skin goes as well
            foreach (Renderer r in _rigT.GetComponentsInChildren<Renderer>(false))
            {
                GameObject go = r.gameObject;
                if (go.layer != seen || (r == skin ? !both : (r.bounds.center - mid).sqrMagnitude > 0.12f * s * s) || _shown.Contains(go) || r.GetComponent<Collider>() != null) continue;
                _bare.Add(go); _bareWas.Add(go.layer);
                go.layer = mirror;
            }
        }

        private void Dress()
        {
            _bareOn = false;
            if (_bare.Count == 0) return;
            for (int i = 0; i < _bare.Count; i++) if (_bare[i] != null) _bare[i].layer = _bareWas[i];
            _bare.Clear(); _bareWas.Clear();
        }

        private void HeadBack()
        {
            if (!_flipHead || Flipping) return;
            _flipHead = false; _headSince = 9f;
            ShowHead(false);
        }
    }
}
