// What you do yourself while your monkey lies there. Others only ever see the limp body.
//
//   StayPut     you stand where you were and watch
//   WalkAround  your body is free: the game's own movement runs, and you see yourself as a see-through monkey
//   Fly         the same without gravity, with the sticks
//   RideAlong   your eyes go where your monkey's head goes; you stay upright, only your own head turns the view
//
// The view can be changed while limp. Every way out goes through EndView: gravity, the locks, your head and the
// see-through monkey are always put back.

using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using GorillaLocomotion;
using HarmonyLib;
using UnityEngine;
using UnityEngine.XR;

namespace MonkeyRagdoll
{
    // The way your eyes follow the falling head. Plain numbers, so it is tested outside the game too.
    internal struct RideFollow
    {
        private const float Stiff = 22f;                                // how tightly it follows the body's middle (about 0.1 s behind a sudden change)
        public Vector3 Mid, Speed, Off;                                 // the followed middle, its speed, and the head seen from there
        private Vector3 _push, _target;

        public void Start(Vector3 mid, Vector3 speed, Vector3 off) { Mid = _target = mid; Speed = _push = speed; Off = off; }

        // The body's middle flies smoothly, so that is followed closely. The head circles around it when the body tumbles;
        // that part is taken over slowly, and more slowly the faster it tumbles, so you do not go round with it.
        public Vector3 Step(Vector3 mid, Vector3 speed, Vector3 off, float spin, float dt)
        {
            if (!(dt > 0f)) return Mid + Off;
            float cut = 1.5f + speed.magnitude * 0.2f;
            if ((mid - Mid).sqrMagnitude > cut * cut) { Start(mid, speed, off); return Mid + Off; }      // far off: a cut, not a ride through the map
            int n = Mathf.Clamp(Mathf.CeilToInt(dt * 120f), 1, 12);
            float h = dt / n, soft = 1f - Mathf.Exp(-h / 0.025f);
            Vector3 from = _target;
            for (int i = 0; i < n; i++)
            {
                _push += (speed - _push) * soft;
                Speed += ((from + (mid - from) * ((float)i / n) - Mid) * (Stiff * Stiff) + (_push - Speed) * (2f * Stiff)) * h;
                Mid += Speed * h;
            }
            _target = mid;
            Off += (off - Off) * (1f - Mathf.Exp(-dt / (0.1f + 0.25f * Mathf.Clamp01(spin / 8f))));
            return Mid + Off;
        }

        // A wall moved the eyes by this much: stay there, and lose the speed that went into the wall.
        public void Pushed(Vector3 by)
        {
            float far = by.magnitude;
            if (!(far > 1e-4f)) return;
            Mid += by;
            float into = Vector3.Dot(Speed, by) / far;
            if (into < 0f) Speed -= by * (into / far);
        }
    }

    public sealed partial class Plugin
    {
        internal enum LimpView { StayPut, WalkAround, Fly, RideAlong }
        private ConfigEntry<LimpView> _view;
        private ConfigEntry<float> _flySpeed, _gravity;

        /// <summary>The menu sets this while a stick or trigger belongs to it: then they do not fly you.</summary>
        internal static bool SticksTaken;
        /// <summary>Limp, but your own body is free to move (walk around, fly): the game's own movement runs.</summary>
        internal static bool ViewMoves { get { return Limp && _me != null && (_me._viewNow == LimpView.WalkAround || _me._viewNow == LimpView.Fly); } }

        private const float TooFar = 400f, EyeRoom = 0.15f;

        private LimpView _viewNow;                      // what runs right now; StayPut while you are on your feet
        private bool _viewBroken;
        private Vector3 _ownSpeed;                      // how fast you moved when you dropped: walking about carries on with it
        private MonkeyCopy _self;                       // you, see-through
        private VRRig _selfRig;
        private bool _selfTried;
        private Color _selfFur;
        private readonly float[] _selfFingers = new float[6];
        private Quaternion _liveNeck = Quaternion.identity;
        private int _shownFrame = -1;                   // the last frame the limp pose was put on

        private RideFollow _ride;
        private Vector3 _leanMid;
        private float _rideLook;
        private bool _rideLost;                         // the body has left the map: you stay where you are

        private string _roomWas;
        private readonly List<GTZone> _zonesWere = new List<GTZone>(8);
        private float _mapLook, _farSince;

        private void SetUpViews()
        {
            _view = Config.Bind("Body", "WhileDown", LimpView.StayPut, "What you do while your monkey is down. StayPut: you stand where you were and watch. WalkAround: you walk about as a see-through monkey. Fly: the same, flying with the sticks (left: around, right: up and down). RideAlong: you go where your body goes, upright.");
            _flySpeed = Config.Bind("Body", "FlySpeed", 7f, "Flying while down: metres a second (2 to 20).");
            _gravity = Config.Bind("Body", "Gravity", 1f, "How heavy the limp body is: 0 floats, 1 is normal, 3 drops like a stone.");

            // While you walk about, the game would play your hand taps at the limp body, for everyone, and could hang the
            // limp body on a rope you grab. Both are held back.
            try
            {
                Harmony h = new Harmony("monkeyragdoll.views");
                const BindingFlags mine = BindingFlags.Static | BindingFlags.NonPublic;
                MethodInfo taps = AccessTools.Method(typeof(GorillaTagger), "ProcessHandTapping"), climb = AccessTools.Method(typeof(GorillaLocomotion.Climbing.GorillaHandClimber), "CanInitiateClimb");
                if (taps != null) h.Patch(taps, prefix: new HarmonyMethod(typeof(Plugin).GetMethod(nameof(QuietHands), mine)));
                if (climb != null) h.Patch(climb, postfix: new HarmonyMethod(typeof(Plugin).GetMethod(nameof(NoClimb), mine)));
                if (taps == null || climb == null) Logger.LogWarning("Walking about while down: " + (taps == null ? "your hand taps are heard at the limp body" : "ropes can still be grabbed") + " in this game version.");
            }
            catch (Exception ex) { Logger.LogWarning("Walking about while down: hand taps or ropes could not be held back (" + ex.Message + ")."); }
        }

        // You still feel the ground under your hands; nobody hears it.
        private static bool QuietHands(GorillaTagger __instance, bool isLeftHand, ref bool wasHandTouching, AudioSource handSlideSource)
        {
            if (!Limp) return true;
            if (handSlideSource != null && handSlideSource.isPlaying) handSlideSource.Stop();      // the slide you dropped out of is over
            if (!ViewMoves) return false;
            GTPlayer player = GTPlayer.Instance;
            bool touching = player != null && player.IsHandTouching(isLeftHand);
            if (touching && !wasHandTouching) __instance.StartVibration(isLeftHand, __instance.tapHapticStrength, __instance.tapHapticDuration);
            wasHandTouching = touching;
            return false;
        }

        private static void NoClimb(ref bool __result) { if (Limp) __result = false; }

        // ------------------------------------------------------------------ changing the view

        // At the drop: what must still be true later on.
        private void ViewStart(Vector3 speed)
        {
            _viewNow = LimpView.StayPut; _ownSpeed = speed;
            _roomWas = RoomName();
            _zonesWere.Clear();
            if (ZoneManagement.instance != null && ZoneManagement.instance.activeZones != null) _zonesWere.AddRange(ZoneManagement.instance.activeZones);
            _mapLook = 0f; _farSince = Time.time; _rideLost = false; _shownFrame = -1;
            _liveNeck = _headT.rotation;
        }

        private void ViewSwitch()
        {
            LimpView want = _viewBroken ? LimpView.StayPut : _view.Value;
            if (want == _viewNow) return;
            LimpView from = _viewNow;
            try
            {
                EndView();
                Rigidbody prb = _player.playerRigidBody;
                if (want == LimpView.WalkAround || want == LimpView.Fly)
                {
                    Unlock();
                    // Your hands have not been followed for a while: let the game start them from where they are now.
                    if (_since > 0.1f && from != LimpView.WalkAround && from != LimpView.Fly) _player.TeleportTo(_player.transform.position, _player.transform.rotation, false, false);
                    BringAnchor();
                    Fresh(prb, from == LimpView.WalkAround || from == LimpView.Fly ? prb.linearVelocity : _since <= 0.1f ? _ownSpeed : Vector3.up * (want == LimpView.WalkAround ? Hop() : 0f));
                    ReadySelf();
                }
                else
                {
                    LockHere(prb);
                    if (want == LimpView.RideAlong) { ShowHead(false); _viewNow = want; Ride(0f, true); }
                }
                _viewNow = want;
                if (from != LimpView.StayPut || _since > 0.1f) Logger.LogInfo("While down: " + (want == LimpView.StayPut ? "you stay put." : want == LimpView.WalkAround ? "you walk around." : want == LimpView.Fly ? "you fly." : "you ride along."));
            }
            catch (Exception ex) { ViewFails(ex); }
        }

        private void ViewFails(Exception ex)
        {
            _viewBroken = true;
            Logger.LogWarning("While down you stay put from now on (" + ex.Message + ").");
            EndView();
            try { LockHere(_player.playerRigidBody); } catch { }
        }

        // Back to how the drop left it: gravity, your head on the limp body, no see-through monkey.
        private void EndView()
        {
            bool rode = _viewNow == LimpView.RideAlong;
            _viewNow = LimpView.StayPut;
            Weightless(false);
            _hoverY = float.NaN;
            try { if (_self != null) _self.Show(false); } catch { }
            if (rode && Limp) ShowHead(true);
        }

        private void LockHere(Rigidbody prb)
        {
            if (prb == null) return;
            _holdAt = prb.position;
            prb.linearVelocity = Vector3.zero; prb.angularVelocity = Vector3.zero;
            if (_locked) return;
            _locksWere = prb.constraints; _locked = true;
            prb.constraints = RigidbodyConstraints.FreezeAll;
        }

        // Made while you are still up, so the first drop does not hitch.
        private void ReadySelf()
        {
            if (_view.Value != LimpView.WalkAround && _view.Value != LimpView.Fly) return;
            if (_self != null && _selfRig == _rig && _self.Root != null) return;
            if (_selfTried && _selfRig == _rig) return;
            if (VRRigCache.Instance == null) return;                    // the game is still loading
            _selfRig = _rig; _selfTried = true;
            _self?.Destroy();
            _self = MonkeyCopy.Make(_rig, true, null, s => Logger.LogInfo(s));
            if (_self == null) { Logger.LogWarning("Walking and flying while down work, but you do not see yourself."); return; }
            _selfTried = false;
            _selfFur = _rig.playerColor;
            _self.Show(false);
        }

        // Your see-through self, from the pose the game has just given your monkey (before the limp one goes on top).
        private void ShowSelf()
        {
            if (_self == null || _self.Root == null || _selfRig != _rig) { ReadySelf(); if (_self == null) return; }
            _rigT.GetPositionAndRotation(out Vector3 p, out Quaternion q);
            _headT.GetPositionAndRotation(out Vector3 hp, out Quaternion hq);
            _leftT.GetPositionAndRotation(out Vector3 lp, out Quaternion lq);
            _rightT.GetPositionAndRotation(out Vector3 rp, out Quaternion rq);
            for (int i = 0; i < 6; i++) _selfFingers[i] = _maps[i] != null ? _maps[i].calcT : 0f;
            Color fur = _rig.playerColor;
            if (fur != _selfFur) { _selfFur = fur; _self.Colour(fur, 0.34f); }
            _self.Pose(p, q, hp, hq, lp, lq, rp, rq, Size(), _selfFingers);
            _self.Show(true);
        }

        // ------------------------------------------------------------------ when you have to get up

        private static string RoomName()
        {
            return Photon.Pun.PhotonNetwork.InRoom && Photon.Pun.PhotonNetwork.CurrentRoom != null ? Photon.Pun.PhotonNetwork.CurrentRoom.Name : null;
        }

        // The room changed, the map under your monkey went away, or you went too far from it. True = you are up.
        private bool Elsewhere(Vector3 middle)
        {
            float now = Time.time;
            bool room = !string.Equals(RoomName(), _roomWas, StringComparison.Ordinal);
            if (!ViewMoves || (_camT.position - middle).sqrMagnitude < TooFar * TooFar) _farSince = now;
            bool far = now - _farSince > 1f;                            // a moment later: the game may be changing maps under you
            if (!room && !far && now < _mapLook) return false;
            _mapLook = now + 0.25f;
            bool left = false;
            List<GTZone> zones = ZoneManagement.instance != null ? ZoneManagement.instance.activeZones : null;
            if (zones != null) for (int i = 0; i < _zonesWere.Count && !left; i++) left = !zones.Contains(_zonesWere[i]);
            bool gone = left && !Physics.Raycast(middle, Vector3.down, 1000f, _ground, QueryTriggerInteraction.Ignore);
            if (!room && !far && !gone) return false;
            // Another map, and you are in it: the old one is on its way out, so there is nothing to go back to.
            _movedByGame = gone || (left && ViewMoves);
            Logger.LogInfo((room ? "Another room" : far ? "Too far from your monkey" : "Another map") + ": getting up" + (_movedByGame ? " where you are." : "."));
            GetUp();
            return true;
        }

        // How fast you must go up so that your real hands come out of the floor (0 = they are not in it). Riding along
        // ends with your eyes just above the ground; a small hop instead of a jump of the view.
        private float Hop()
        {
            try
            {
                Vector3 eye = _camT.position;
                float low = Mathf.Min(_player.LeftHandRef.controllerTransform.position.y, _player.RightHandRef.controllerTransform.position.y);
                float need = Mathf.Clamp(eye.y - low, 0f, 0.85f * _scale) + 0.08f * _scale;
                if (!Physics.Raycast(eye, Vector3.down, out RaycastHit floor, need, _ground, QueryTriggerInteraction.Ignore)) return 0f;
                float rise = need - floor.distance;
                if (Physics.Raycast(eye, Vector3.up, out RaycastHit roof, rise + 0.2f * _scale, _ground, QueryTriggerInteraction.Ignore)) rise = Mathf.Min(rise, roof.distance - 0.2f * _scale);
                return rise > 0.02f ? Mathf.Sqrt(2f * 9.81f * rise) : 0f;
            }
            catch { return 0f; }
        }

        // ------------------------------------------------------------------ flying

        private bool _weightless, _pullWas;
        private float _hoverY = float.NaN;
        private Vector3? _testSticks;                   // self-test only: left stick x and y, right stick up and down
        private float _testFast;

        // The game's own switch for "gravity does not pull this player".
        private void Weightless(bool on)
        {
            if (!on && !_weightless) return;
            try
            {
                if (on)
                {
                    if (!_weightless) { _pullWas = GTPlayerTransform.IgnoreGravityForce; _weightless = true; }
                    if (!GTPlayerTransform.IgnoreGravityForce) GTPlayerTransform.IgnoreGravityForce = true;      // the game may switch it back itself
                }
                else { _weightless = false; GTPlayerTransform.IgnoreGravityForce = _pullWas; }
            }
            catch (Exception ex) { if (_toldOf.Add("gravity")) Logger.LogWarning("Your gravity could not be switched " + (on ? "off" : "back on") + " (" + ex.Message + ")."); }
        }

        // Left stick: around, the way you face. Right stick: up and down. Right trigger: faster.
        private void Flying(float dt)
        {
            Rigidbody body = _player.playerRigidBody;
            Weightless(true);
            Vector2 move = Vector2.zero; float lift = 0f, fast = 0f;
            if (_testSticks.HasValue) { move = new Vector2(_testSticks.Value.x, _testSticks.Value.y); lift = _testSticks.Value.z; fast = _testFast; }
            else if (!SticksTaken && !WheelOpen) Sticks(out move, out lift, out fast);
            Vector3 want = FlyWant(_camT.forward, _camT.right, move, lift, fast, Mathf.Clamp(_flySpeed.Value, 2f, 20f));
            Vector3 v = Vector3.Lerp(body.linearVelocity, want, 1f - Mathf.Exp(-8f * dt));
            // Sticks at rest and nearly still: stopped dead, and held at that height. (The game's own step still nudges the
            // body down a hair every frame; a hair is put back, a real push by your hands is not.)
            if (want.sqrMagnitude < 1e-6f && v.sqrMagnitude < 0.09f)
            {
                v = Vector3.zero;
                Vector3 at = body.position;
                if (!float.IsNaN(_hoverY) && Mathf.Abs(at.y - _hoverY) < 0.0006f) { if (at.y != _hoverY) { at.y = _hoverY; body.position = at; } }
                else _hoverY = at.y;
            }
            else _hoverY = float.NaN;
            body.linearVelocity = v;
        }

        // Stick positions to a speed.
        internal static Vector3 FlyWant(Vector3 ahead, Vector3 side, Vector2 move, float lift, float fast, float speed)
        {
            ahead.y = 0f; side.y = 0f;
            if (ahead.sqrMagnitude < 0.0004f) ahead = Vector3.Cross(side, Vector3.up);          // looking straight up or down
            ahead.Normalize(); side.Normalize();
            speed *= Mathf.Lerp(1f, 2.4f, Mathf.Clamp01((fast - 0.2f) / 0.6f));
            float len = move.magnitude;
            Vector2 m = len <= 0.15f ? Vector2.zero : move / len * Mathf.Min(1f, (len - 0.15f) / 0.85f);
            float up = Mathf.Abs(lift) > 0.25f ? Mathf.Sign(lift) * Mathf.Min(1f, (Mathf.Abs(lift) - 0.25f) / 0.75f) : 0f;      // a wider rest zone: turning with that stick must not lift you
            return (ahead * m.y + side * m.x + Vector3.up * up) * speed;
        }

        // Asked from the headset first, then from the game's own input reader; whichever answers.
        private static void Sticks(out Vector2 move, out float lift, out float fast)
        {
            move = Vector2.zero; fast = 0f;
            Vector2 up = Vector2.zero;
            InputDevice left = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand), right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            if (left.isValid) left.TryGetFeatureValue(CommonUsages.primary2DAxis, out move);
            if (right.isValid) { right.TryGetFeatureValue(CommonUsages.primary2DAxis, out up); right.TryGetFeatureValue(CommonUsages.trigger, out fast); }
            ControllerInputPoller p = ControllerInputPoller.instance;
            if (p != null)
            {
                if (p.leftControllerPrimary2DAxis.sqrMagnitude > move.sqrMagnitude) move = p.leftControllerPrimary2DAxis;
                if (p.rightControllerPrimary2DAxis.sqrMagnitude > up.sqrMagnitude) up = p.rightControllerPrimary2DAxis;
                if (p.rightControllerIndexFloat > fast) fast = p.rightControllerIndexFloat;
            }
            lift = up.y;
        }

        // ------------------------------------------------------------------ riding along

        // Before the menu and everything else that hangs on your view is placed.
        private void RideTick(float dt)
        {
            if (!Limp || _viewNow != LimpView.RideAlong || !_bound || _go[Torso] == null || _go[Head] == null || _rb[Torso] == null) return;
            Rigidbody prb = _player.playerRigidBody;
            if (prb == null || (prb.position - _holdAt).sqrMagnitude > 0.09f * _scale * _scale) return;       // the game moved you: Pose gets you up there
            try { Ride(dt, false); }
            catch (Exception ex) { ViewFails(ex); }
        }

        private void Ride(float dt, bool start)
        {
            _go[Torso].transform.GetPositionAndRotation(out Vector3 pos, out Quaternion rot);
            _go[Head].transform.GetPositionAndRotation(out Vector3 hp, out Quaternion hq);
            Vector3 mid = pos + rot * _bodyCentre, off = hp + hq * _headCentre - mid;
            if (!Sound(mid) || !Sound(off)) return;
            if (start) { _rideLook = 0f; _rideLost = false; }
            if (_overAt > 0f) _rideLost = true;
            else if (Time.time >= _rideLook)
            {
                // Never down after a body that has left the map: far under it the game ends itself when you arrive there.
                _rideLook = Time.time + 0.05f;
                _rideLost = mid.y < _flewFrom.y - 2f && !Physics.Raycast(mid, Vector3.down, 250f, _ground, QueryTriggerInteraction.Ignore);
            }
            Transform pt = _player.transform;
            Vector3 cam = _camT.position;
            if (!_rideLost)
            {
                Rigidbody body = _rb[Torso];
                Vector3 eye;
                if (start)
                {
                    // Close by, as at a drop: from where your eyes are now onto the head, blended. Further off: a cut.
                    bool near = (cam - mid).sqrMagnitude < _scale * _scale;
                    _ride.Start(mid, body.linearVelocity, near ? cam - mid : off);
                    eye = near ? cam : mid + off;
                }
                else eye = _ride.Step(mid, body.linearVelocity, off, body.angularVelocity.magnitude, dt);
                // Leaning your real head still moves the view a little; it drifts back onto the monkey's head.
                Vector3 local = pt.InverseTransformPoint(cam);
                if (start) _leanMid = local;
                _leanMid = Vector3.Lerp(_leanMid, local, 1f - Mathf.Exp(-dt / 0.8f));
                Vector3 want = eye + Vector3.ClampMagnitude(pt.TransformVector(local - _leanMid), 0.1f * _scale);
                Vector3 free = Clear(mid, want);
                if (!start) _ride.Pushed(free - want);
                Rigidbody prb = _player.playerRigidBody;
                pt.position += free - cam;
                prb.position = pt.position;
                _holdAt = prb.position;
            }
            _player.lastHeadPosition = _player.headCollider.transform.position;
            BringAnchor();
        }

        private static readonly Vector3[] Around = { Vector3.up, Vector3.down, Vector3.left, Vector3.right, Vector3.forward, Vector3.back };

        // The place nearest to `eye` with some room around it, coming from the body's middle (which is never in a wall).
        private Vector3 Clear(Vector3 middle, Vector3 eye)
        {
            float room = EyeRoom * Mathf.Clamp(_scale, 0.3f, 2f);
            if (Physics.Linecast(middle, eye, out RaycastHit hit, _ground, QueryTriggerInteraction.Ignore)) eye = hit.point + hit.normal * room;
            for (int round = 0; round < 2; round++)
            {
                bool moved = false;
                for (int i = 0; i < 6; i++)
                {
                    if (!Physics.Raycast(eye, Around[i], out hit, room * 1.7f, _ground, QueryTriggerInteraction.Ignore)) continue;
                    float near = room - Vector3.Dot(eye - hit.point, hit.normal);
                    if (near > 0.0005f) { eye += hit.normal * near; moved = true; }
                }
                if (!moved) break;
            }
            return Physics.CheckSphere(eye, room * 0.5f, _ground, QueryTriggerInteraction.Ignore) ? middle : eye;
        }

        private static bool Sound(Vector3 v) { float s = v.x + v.y + v.z; return !float.IsNaN(s) && !float.IsInfinity(s); }

        // ------------------------------------------------------------------ how heavy the limp body is

        private float _heavyWas = 1f;

        // Every physics step. The parts fall with the game's gravity as they are; the difference is added.
        private void Heavy()
        {
            float g = _gravity.Value;
            g = g >= 0f ? Mathf.Min(g, 3f) : float.IsNaN(g) ? 1f : 0f;
            bool changed = Mathf.Abs(g - _heavyWas) > 0.001f;
            _heavyWas = g;
            if (!changed && Mathf.Abs(g - 1f) < 0.001f) return;
            Vector3 extra = Physics.gravity * (g - 1f);
            float drag = g < 0.3f ? (0.3f - g) / 0.3f * 0.25f : 0f;             // floating: it drifts to a stop
            for (int i = 0; i < Parts; i++)
            {
                Rigidbody rb = _rb[i];
                if (rb == null || rb.isKinematic) continue;
                if (changed) rb.WakeUp();
                rb.AddForce(extra - rb.linearVelocity * drag, ForceMode.Acceleration);
            }
        }
    }
}
