// Other players against your limp body: they can shove it about and carry it.
//
// Each player near the body gets four plain shapes here, on your side only: two hands, a head and a body, kept
// where that player's monkey is. They hit the limp body and nothing else. Closing a hand (the grip) on the body
// holds on to that spot until the hand opens. Where the body goes is worked out in your game and sent as your
// monkey's place, so everyone sees it, with the usual bit of lag.

using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;

namespace MonkeyRagdoll
{
    public sealed partial class Plugin
    {
        private ConfigEntry<bool> _push, _carry;
        private int _layer2 = -1;

        // One player as this frame shows them.
        private struct Seen
        {
            public Vector3 Body, Head, Left, Right;
            public Quaternion BodyTurn, LeftTurn, RightTurn;
            public float GripLeft, GripRight, Scale;
        }

        private sealed class Other
        {
            public readonly GameObject[] Go = new GameObject[4];                // left hand, right hand, head, body
            public readonly Rigidbody[] Rb = new Rigidbody[4];
            public readonly Collider[] Col = new Collider[4];
            public readonly bool[] Closed = new bool[2];
            public readonly float[] ClosedAt = { -99f, -99f };
            public readonly ConfigurableJoint[] Hold = new ConfigurableJoint[2], Rope = new ConfigurableJoint[2];
            public readonly Rigidbody[] Held = new Rigidbody[2];
            public bool Placed;
            public int Stamp;
        }

        private readonly Dictionary<object, Other> _others = new Dictionary<object, Other>();
        private readonly List<object> _left = new List<object>();
        private int _stamp, _holds;
        private float _fitScale;                       // your size when the shapes were measured (0 = not yet)
        private bool _fakeOn;                          // self-test only: a made-up player
        private Seen _fake;
        private string _lastHold = "";

        private void SetUpPeople()
        {
            _push = Config.Bind("Others", "CanPushYou", true, "Other players can shove your limp body about.");
            _carry = Config.Bind("Others", "CanCarryYou", true, "Other players can pick your limp body up by gripping it, carry it and throw it.");
        }

        // Every physics step while limp.
        private void People()
        {
            if (_layer2 < 0 || _rb[Torso] == null) return;
            if (!_push.Value && !_carry.Value) { if (_others.Count > 0) Nobody(); return; }
            _stamp++;
            Vector3 here = _rb[Torso].position;
            if (_fakeOn) Meet(this, _fake);
            else
            {
                IReadOnlyList<VRRig> rigs = VRRigCache.ActiveRigs;
                for (int i = 0; i < rigs.Count; i++)
                {
                    VRRig r = rigs[i];
                    if (r == null || r.isLocal || r.isOfflineVRRig || ReferenceEquals(r, _rig)) continue;
                    float reach = 4f * Mathf.Max(_scale, r.scaleFactor);
                    if ((r.transform.position - here).sqrMagnitude > reach * reach || !r.gameObject.activeInHierarchy) continue;
                    if (Look(r, out Seen s)) Meet(r, s);
                }
            }
            _left.Clear();
            foreach (KeyValuePair<object, Other> o in _others) if (o.Value.Stamp != _stamp) _left.Add(o.Key);
            for (int i = 0; i < _left.Count; i++) { Dismiss(_others[_left[i]]); _others.Remove(_left[i]); }
        }

        // Everyone is the same monkey: the sizes measured on yours fit theirs. Before your first drop nothing is measured yet
        // (punches look at others while you are up): then the known middle of the body, and the wrists.
        private bool Look(VRRig r, out Seen s)
        {
            s = default;
            if (r.head == null || r.leftHand == null || r.rightHand == null) return false;
            Transform h = r.head.rigTarget, a = r.leftHand.rigTarget, b = r.rightHand.rigTarget;
            if (h == null || a == null || b == null) return false;
            bool measured = _fitScale > 0f;
            float size = Mathf.Clamp(r.scaleFactor, 0.05f, 20f), k = measured ? size / _fitScale : 0f;
            r.transform.GetPositionAndRotation(out Vector3 pos, out Quaternion rot);
            s.Scale = size;
            s.BodyTurn = rot; s.Body = pos + rot * (measured ? _bodyCentre * k : BodyMid * size);
            s.Head = h.position + h.rotation * (_headCentre * k);
            s.LeftTurn = a.rotation; s.Left = a.position + s.LeftTurn * (_handCentre[HandL] * k);
            s.RightTurn = b.rotation; s.Right = b.position + s.RightTurn * (_handCentre[HandR] * k);
            s.GripLeft = r.leftMiddle != null ? r.leftMiddle.calcT : 0f;
            s.GripRight = r.rightMiddle != null ? r.rightMiddle.calcT : 0f;
            Vector3 sum = s.Body + s.Head + s.Left + s.Right;
            return !(float.IsNaN(sum.x) || float.IsNaN(sum.y) || float.IsNaN(sum.z));
        }

        private void Meet(object who, Seen s)
        {
            if (!_others.TryGetValue(who, out Other o))
            {
                o = Stand(s);
                // A hand that was already closed before the body was there does not grab it.
                o.Closed[0] = s.GripLeft > 0.6f; o.Closed[1] = s.GripRight > 0.6f;
                _others.Add(who, o);
            }
            o.Stamp = _stamp;
            // A punch has just sent the body off: that hand neither shoves it on nor takes hold of it.
            bool muted = Muted(who), solid = _push.Value && !muted;
            if (muted) o.ClosedAt[_punchHand] = -99f;
            Track(o, 0, s.Left, s.LeftTurn, solid, s.Scale);
            Track(o, 1, s.Right, s.RightTurn, solid, s.Scale);
            Track(o, 2, s.Head, s.BodyTurn, solid, s.Scale);
            Track(o, 3, s.Body, s.BodyTurn, solid, s.Scale);
            o.Placed = true;
            Grip(o, 0, s.GripLeft, s.Scale);
            Grip(o, 1, s.GripRight, s.Scale);
        }

        private Other Stand(Seen s)
        {
            Other o = new Other();
            float k = s.Scale / _scale;
            for (int i = 0; i < 4; i++)
            {
                GameObject go = new GameObject("MonkeyRagdoll other " + i) { layer = _layer2 };
                DontDestroyOnLoad(go);
                go.transform.SetPositionAndRotation(i == 0 ? s.Left : i == 1 ? s.Right : i == 2 ? s.Head : s.Body, i == 0 ? s.LeftTurn : i == 1 ? s.RightTurn : s.BodyTurn);
                Collider c;
                if (i == 3) { CapsuleCollider cap = go.AddComponent<CapsuleCollider>(); cap.direction = 1; cap.radius = _bodyRadius * k; cap.height = _bodyHeight * k; c = cap; }
                else { SphereCollider ball = go.AddComponent<SphereCollider>(); ball.radius = i == 2 ? _headRadius * k : 0.08f * s.Scale; c = ball; }
                c.includeLayers = 1 << _layer;
                c.excludeLayers = ~(1 << _layer);                                // the limp body, nothing else in the game
                Rigidbody rb = go.AddComponent<Rigidbody>();
                // They have a weight and are steered, not nailed down: pressed against the floor the body is squeezed, not pushed through.
                rb.mass = i < 2 ? 4f : i == 2 ? 6f : 15f;
                rb.useGravity = false; rb.linearDamping = 0f; rb.angularDamping = 0f;
                rb.maxAngularVelocity = 30f;
                rb.maxDepenetrationVelocity = 2f * _scale;
                rb.collisionDetectionMode = i < 2 ? CollisionDetectionMode.ContinuousDynamic : CollisionDetectionMode.Discrete;
                o.Go[i] = go; o.Col[i] = c; o.Rb[i] = rb;
            }
            return o;
        }

        private void Track(Other o, int i, Vector3 at, Quaternion turn, bool solid, float size)
        {
            Rigidbody rb = o.Rb[i];
            if (rb == null) return;
            if (o.Col[i].enabled != solid) o.Col[i].enabled = solid;
            float dt = Time.fixedDeltaTime;
            Vector3 off = at - rb.position;
            if (!o.Placed || off.sqrMagnitude > size * size)
            {
                // First seen, or gone further than a hand moves in a step: a teleport. Not a slap.
                if (i < 2) LetGo(o, i, "teleported");
                rb.position = at; rb.rotation = turn;
                rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero;
                return;
            }
            rb.linearVelocity = Vector3.ClampMagnitude(off * (0.5f / dt), 16f * size);
            (turn * Quaternion.Inverse(rb.rotation)).ToAngleAxis(out float angle, out Vector3 axis);
            if (angle > 180f) angle -= 360f;
            rb.angularVelocity = float.IsNaN(axis.x) || float.IsInfinity(axis.x) ? Vector3.zero : axis * (angle * Mathf.Deg2Rad * 0.5f / dt);
        }

        private void Grip(Other o, int i, float grip, float size)
        {
            bool closed = grip > (o.Closed[i] ? 0.35f : 0.6f);
            if (closed && !o.Closed[i]) o.ClosedAt[i] = Time.time;
            o.Closed[i] = closed;
            if (o.Hold[i] != null)
            {
                if (!closed || !_carry.Value) { LetGo(o, i, "let go"); return; }
                Rigidbody part = o.Held[i];
                if (part == null || (part.position + part.rotation * o.Hold[i].anchor - o.Rb[i].position).sqrMagnitude > 0.25f * size * size) LetGo(o, i, "slipped");
                return;
            }
            if (!closed || !_carry.Value || Time.time - o.ClosedAt[i] > 0.5f) return;

            // The part under the hand.
            Vector3 palm = o.Rb[i].position;
            int best = -1; float least = 0.2f * size;
            for (int p = 0; p < Parts; p++)
            {
                if (_col[p] == null) continue;
                float d = (_col[p].ClosestPoint(palm) - palm).magnitude;
                if (d < least) { least = d; best = p; }
            }
            if (best >= 0) Hold(o, i, best, palm);
        }

        private void Hold(Other o, int i, int part, Vector3 palm)
        {
            Rigidbody rb = _col[part].attachedRigidbody, hand = o.Rb[i];
            if (rb == null) return;
            for (int p = 0; p < Parts; p++) if (_col[p] != null) Physics.IgnoreCollision(o.Col[i], _col[p], true);      // the holding hand does not push as well
            hand.mass = 20f;
            ConfigurableJoint j = rb.gameObject.AddComponent<ConfigurableJoint>();
            j.connectedBody = hand;
            j.autoConfigureConnectedAnchor = false;
            j.anchor = Quaternion.Inverse(rb.rotation) * (palm - rb.position);
            j.connectedAnchor = Vector3.zero;
            j.xMotion = j.yMotion = j.zMotion = ConfigurableJointMotion.Locked;
            j.rotationDriveMode = RotationDriveMode.Slerp;
            j.slerpDrive = new JointDrive { positionSpring = 0f, positionDamper = rb == _rb[Torso] ? 3f : 0.2f, maximumForce = 60f };   // it swings from the hand, but not for ever
            o.Hold[i] = j; o.Held[i] = rb;

            // Held by an arm: the light arm pieces do not have to carry the body. A line from the hand to the shoulder does.
            if (rb != _rb[Torso] && part != Head && part != Torso)
            {
                int up = part <= HandL ? UpL : UpR;
                Vector3 shoulder = _rb[up].position;
                float line = part == up ? (palm - shoulder).magnitude
                    : part == up + 1 ? (_rb[up + 1].position - shoulder).magnitude + (palm - _rb[up + 1].position).magnitude
                    : (up == UpL ? _reachL : _reachR) + (palm - _rb[up + 2].position).magnitude;
                Rigidbody body = _rb[Torso];
                ConfigurableJoint r = body.gameObject.AddComponent<ConfigurableJoint>();
                r.connectedBody = hand;
                r.autoConfigureConnectedAnchor = false;
                r.anchor = Quaternion.Inverse(body.rotation) * (shoulder - body.position);
                r.connectedAnchor = Vector3.zero;
                r.xMotion = r.yMotion = r.zMotion = ConfigurableJointMotion.Limited;
                r.linearLimit = new SoftJointLimit { limit = line };
                o.Rope[i] = r;
            }
            _holds++;
            _rb[Torso].angularDamping = 1.5f;
            _lastHold = PartNames[part];
            Logger.LogInfo("Picked up by the " + PartNames[part] + ".");
            Buzz(GorillaTagger.Instance);
        }

        private void LetGo(Other o, int i, string why)
        {
            if (o.Hold[i] == null && o.Rope[i] == null && o.Held[i] == null) return;
            if (o.Hold[i] != null) Destroy(o.Hold[i]);
            if (o.Rope[i] != null) Destroy(o.Rope[i]);
            o.Hold[i] = null; o.Rope[i] = null; o.Held[i] = null;
            _holds = Mathf.Max(0, _holds - 1);
            if (o.Rb[i] != null) o.Rb[i].mass = 4f;
            if (o.Col[i] != null) for (int p = 0; p < Parts; p++) if (_col[p] != null) Physics.IgnoreCollision(o.Col[i], _col[p], false);
            if (_rb[Torso] != null)
            {
                if (_holds == 0) _rb[Torso].angularDamping = 0.5f;
                Logger.LogInfo("Put down (" + why + "), at " + _rb[Torso].linearVelocity.magnitude.ToString("0.0") + " m/s.");
            }
        }

        private void Dismiss(Other o)
        {
            LetGo(o, 0, "gone"); LetGo(o, 1, "gone");
            for (int i = 0; i < 4; i++) if (o.Go[i] != null) Destroy(o.Go[i]);
        }

        private void Nobody()
        {
            foreach (KeyValuePair<object, Other> o in _others) Dismiss(o.Value);
            _others.Clear(); _holds = 0;
        }
    }
}
