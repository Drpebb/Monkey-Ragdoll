// The backflips. They are real ones: recorded people (FlipData.cs), carried over to the monkey by flip/bake.py.
//
// Only how your monkey is shown changes, after the game has put it where you are. From the ground it plays the whole
// thing: crouch, arms back, jump, flip, hands down, sit up. In the air it skips the crouch, and your own jump is the jump.

using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using GorillaLocomotion;
using UnityEngine;

namespace MonkeyRagdoll
{
    internal sealed partial class Flip
    {
        internal const int Turn = 0, Base = 1, Need = 2, Ahead = 3, Nod = 4, Left = 5, Right = 8, Fist = 11, Planted = 12, Wide = 13;

        internal readonly string Name;
        internal readonly float Leaves, Lands, Ends, Height;                 // seconds: feet off, hands down, over; metres of jump
        internal readonly Vector3 PlantLeft, PlantRight;                     // where the hands stand on the ground, from under your middle
        private readonly short[] _rows;
        private readonly int _count;

        private Flip(string name, float leaves, float lands, float ends, float height, Vector3 left, Vector3 right, short[] rows)
        {
            Name = name; Leaves = leaves; Lands = lands; Ends = ends; Height = height; PlantLeft = left; PlantRight = right;
            _rows = rows; _count = rows.Length / Wide;
        }

        internal float At(int what, float t)
        {
            float f = Mathf.Clamp(t * 60f, 0f, _count - 1);
            int i = Mathf.Min((int)f, _count - 2);
            return Mathf.Lerp(_rows[i * Wide + what], _rows[(i + 1) * Wide + what], f - i) * (what == Turn || what == Nod ? 0.1f : 0.001f);
        }

        internal Vector3 Wrist(int side, float t) { return new Vector3(At(side, t), At(side + 1, t), At(side + 2, t)); }

        /// <summary>How far above your own place the monkey is, with a jump of this height.</summary>
        internal float Lift(float t, float jump)
        {
            float x = (t - Leaves) / (Lands - Leaves);
            return At(Base, t) + (x > 0f && x < 1f ? 4f * jump * x * (1f - x) : 0f);
        }
    }

    public sealed partial class Plugin
    {
        internal enum FlipStyle { Tuck, OnHands, Surprise }

        /// <summary>True while the monkey is mid-flip. Your own tags are held back then, as while limp.</summary>
        internal static bool Flipping;

        private ConfigEntry<float> _flipHeight;
        private ConfigEntry<FlipStyle> _flipStyle;
        private ConfigEntry<bool> _flipFall;

        // Every monkey is the same model: the middle of the whole monkey, seen from its own origin at size 1.
        private static readonly Vector3 WholeMid = new Vector3(0f, -0.15f, -0.01f);
        private const float WristUp = 0.07f, FlipIn = 0.12f, FlipOut = 0.22f;

        private Flip _flip = Flip.Tuck;
        private float _flipT, _flipSince, _flipRate = 1f, _flipShare = 1f, _flipJump, _flipTurn0;      // place in the recording, seconds shown, speed in the air, share of the height, jump, turn it starts with
        private Vector3 _flipMid, _flipSpeed;                    // where the monkey's middle is shown, and how fast it goes
        private bool _flipPosed, _flipHead;
        private GorillaIK _flipArms;
        private SkinnedMeshRenderer _flipSkin;
        private readonly Quaternion[] _flipWrist = new Quaternion[2];     // a straight hand in the forearm's space
        private bool _flipWrists;
        private readonly Collider[] _touches = new Collider[16], _around = new Collider[16];
        private readonly HashSet<Collider> _notSolid = new HashSet<Collider>();
        private readonly HashSet<string> _toldOf = new HashSet<string>();
        private Collider _touch;                                 // what the shown monkey is in, for how many frames in a row, and where that was
        private int _touchFor;
        private Vector3 _touchAt;

        private void SetUpFlips()
        {
            _flipStyle = Config.Bind("Moves", "BackflipStyle", FlipStyle.Tuck, "Tuck: jumps high and pulls in. OnHands: goes over on its hands. Surprise: either one. In the air it is always the tuck.");
            _flipHeight = Config.Bind("Moves", "BackflipHeight", 0.5f, "How high a backflip from the ground jumps, in metres (0.2 to 1.5).");
            _flipFall = Config.Bind("Moves", "BackflipFall", false, "A backflip into a wall ends in a fall. Off: it always finishes.");
        }

        // ------------------------------------------------------------------ start and end

        private bool AskFlip()
        {
            if (!_canOverlay || _overlayBroken || Limp || Flipping || !_bound) return false;
            float s = Size();
            int ground = _player.locomotionEnabledLayers.value;
            Vector3 mid = StanceOn ? _ownAt + _ownTurn * (WholeMid * s) : _rigT.position + _rigT.rotation * (WholeMid * s);
            float under = Physics.Raycast(mid, Vector3.down, out RaycastHit hit, 12f * s, ground, QueryTriggerInteraction.Ignore) ? hit.distance / s : 99f;
            float up = _player.playerRigidBody != null ? _player.playerRigidBody.linearVelocity.y : 0f;
            bool standing = under < 1.05f && Mathf.Abs(up) < 1.2f;

            _flip = standing && (_flipStyle.Value == FlipStyle.OnHands || (_flipStyle.Value == FlipStyle.Surprise && UnityEngine.Random.value < 0.5f)) ? Flip.Hands : Flip.Tuck;
            _flipJump = Mathf.Clamp(_flipHeight.Value, 0.2f, 1.5f) * _flip.Height / Flip.Tuck.Height;
            float air;
            if (standing)
            {
                // Under a low roof it jumps lower.
                if (Physics.SphereCast(mid, 0.2f * s, Vector3.up, out RaycastHit roof, 4f * s, ground, QueryTriggerInteraction.Ignore))
                    _flipJump = Mathf.Clamp((roof.distance + 0.2f * s) / s - 0.6f, 0.15f, _flipJump);
                _flipT = 0f; _flipShare = 1f;
                air = Mathf.Sqrt(8f * _flipJump / 9.81f);                        // a true jump: how long it takes follows from how high it goes
            }
            else
            {
                // Your own flight is the jump. Too little of it left: the monkey is given the rest.
                float left = (up + Mathf.Sqrt(up * up + 2f * 9.81f * Mathf.Max(0f, under - 0.5f) * s)) / 9.81f;
                air = Mathf.Clamp(left, 0.55f, 0.8f);
                _flipShare = Mathf.Clamp01(1.2f - left / 0.5f);
                _flipT = _flip.Leaves - 0.05f;
            }
            _flipRate = (_flip.Lands - _flip.Leaves) / air;
            _flipTurn0 = _flip.At(Flip.Turn, _flipT);
            _flipSince = 0f; _flipPosed = false; _flipSpeed = Vector3.zero; _touch = null; _touchFor = 0; _notSolid.Clear();
            StraightHands();
            Flipping = true;
            Logger.LogInfo("Backflip (" + _flip.Name + (standing ? ", from the ground, " + _flipJump.ToString("0.00") + " m" : ", in the air, share " + _flipShare.ToString("0.00")) + ").");
            Buzz(GorillaTagger.Instance);
            return true;
        }

        private void EndFlip()
        {
            Flipping = false;
            if (_flipHead) { _flipHead = false; if (!Limp) ShowHead(false); }
        }

        private float FlipSpeed() { return _flipT > _flip.Leaves && _flipT < _flip.Lands ? _flipRate : 1f; }

        // How fast the monkey is turning right now, as a turn vector: a fall that starts out of a flip keeps it.
        private Vector3 FlipSpin()
        {
            float rate = (_flip.At(Flip.Turn, _flipT + 0.02f) - _flip.At(Flip.Turn, _flipT - 0.02f)) / 0.04f * FlipSpeed();
            return GTPlayerTransform.BodyRotation * Vector3.left * (rate * Mathf.Deg2Rad);
        }

        private void Flips(float dt)
        {
            if (!Flipping) return;
            _flipT += dt * FlipSpeed(); _flipSince += dt;
            if (_flipT >= _flip.Ends) { EndFlip(); return; }
            if (!_flipFall.Value || !_flipPosed || _flipT <= _flip.Leaves + 0.05f || _flipT >= _flip.Lands - 0.05f || !FlipHits()) return;
            string what = Told(_touch) + Touching(_touch);
            if (GoLimp(false)) { Logger.LogInfo("Backflip hit " + what + "."); Buzz(GorillaTagger.Instance); }
        }

        private bool FlipHits()
        {
            Collider hit = FlipTouch();
            if (hit == null || hit != _touch) { _touch = hit; _touchFor = 0; if (hit != null) _touchAt = hit.transform.position; return false; }
            // Something that goes along with you or with somebody else is no wall. In a headset nothing on you is ever perfectly still.
            if ((hit.transform.position - _touchAt).sqrMagnitude > 1e-9f) { NotSolid(hit, "it moves"); _touch = null; return false; }
            return ++_touchFor >= 2;
        }

        // The middle of the head as it is drawn: on the shown body's neck. (The game's head target need not sit there.)
        private Vector3 ShownHead(float s) { return _rigT.position + _rigT.rotation * ((WholeMid + new Vector3(0f, 0.1488f, 0.0320f)) * s) + _headT.rotation * (new Vector3(0f, 0.1322f, 0.0108f) * s); }

        // The first solid thing the shown body or head is in. Your own monkey, other players and loose things do not count, nor does anything you yourself stand in.
        private Collider FlipTouch()
        {
            float s = Size();
            int ground = _player.locomotionEnabledLayers.value;
            Rough(out Vector3 own, out float radius, out float height, out Vector3 ownHead, out float skull);
            float half = Mathf.Max(0f, height * 0.5f - radius);
            Vector3 mid = _rigT.position + _rigT.rotation * (BodyMid * s), up = _rigT.up * half;
            for (int part = 0; part < 2; part++)
            {
                int n = part == 0 ? Physics.OverlapCapsuleNonAlloc(mid - up, mid + up, radius * 0.7f, _touches, ground, QueryTriggerInteraction.Ignore)
                                  : Physics.OverlapSphereNonAlloc(ShownHead(s), skull * 0.65f, _touches, ground, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < n; i++)
                {
                    Collider c = _touches[i];
                    if (_notSolid.Contains(c)) continue;
                    string why = c.attachedRigidbody != null ? "it is loose" : c.transform.IsChildOf(_rigT) ? "it is your own monkey" : c.transform.IsChildOf(_player.transform) || c.transform.IsChildOf(_camT) ? "it is on you"
                        : c.GetComponentInParent<VRRig>() != null ? "it is a player" : null;
                    if (why == null)
                    {
                        int m = Physics.OverlapCapsuleNonAlloc(own - Vector3.up * half, ownHead, radius * 0.5f, _around, ground, QueryTriggerInteraction.Ignore);
                        for (int k = 0; k < m; k++) if (_around[k] == c) why = "you stand in it";
                    }
                    if (why == null && Brushes(c, part, mid, up, radius, skull, s, ground)) continue;
                    if (why == null) return c;
                    NotSolid(c, why);
                }
            }
            return null;
        }

        // Low over the ground the head or the back only brushes the floor: a hand's breadth higher it would be free. That is no wall,
        // and a wall or a roof still counts at that height. The floor and the walls can be one and the same shape, so it asks each time.
        private bool Brushes(Collider c, int part, Vector3 mid, Vector3 up, float radius, float skull, float s, int ground)
        {
            Vector3 lift = Vector3.up * (0.14f * s), at = part == 0 ? mid : ShownHead(s);
            if (!Physics.Raycast(at + lift, Vector3.down, out RaycastHit floor, 0.6f * s, ground, QueryTriggerInteraction.Ignore) || floor.normal.y < 0.6f) return false;
            int n = part == 0 ? Physics.OverlapCapsuleNonAlloc(mid - up + lift, mid + up + lift, radius * 0.7f, _around, ground, QueryTriggerInteraction.Ignore)
                              : Physics.OverlapSphereNonAlloc(at + lift, skull * 0.65f, _around, ground, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++) if (_around[i] == c) return false;
            return true;
        }

        private void NotSolid(Collider c, string why)
        {
            _notSolid.Add(c);
            if (_toldOf.Add(c.name)) Logger.LogInfo("Backflip goes through " + Told(c) + ": " + why + ".");
        }

        // Where the shown monkey touches it, for the log.
        private string Touching(Collider c)
        {
            float s = Size(), near = 0.8f; string where = "";
            for (int part = 0; part < 2; part++)
            {
                Vector3 at = part == 0 ? _rigT.position + _rigT.rotation * (BodyMid * s) : ShownHead(s);
                for (int x = -1; x <= 1; x++) for (int y = -1; y <= 1; y++) for (int z = -1; z <= 1; z++)
                {
                    if ((x == 0 && y == 0 && z == 0) || !Physics.Raycast(at, new Vector3(x, y, z), out RaycastHit hit, near * s, _player.locomotionEnabledLayers.value, QueryTriggerInteraction.Ignore) || hit.collider != c) continue;
                    near = hit.distance / s;
                    where = ", " + near.ToString("0.00") + " m from its " + (part == 0 ? "body" : "head") + " towards " + (Quaternion.Inverse(GTPlayerTransform.BodyRotation) * (hit.point - at).normalized).ToString("0.0");
                }
            }
            return where + ", its middle " + (_flipMid.y - _camT.position.y).ToString("0.00") + " m over your eyes at " + _flipT.ToString("0.00") + ((_rigT.position + _rigT.rotation * (WholeMid * s) - _flipMid).magnitude > 0.05f * s ? ", not where it is shown" : "");
        }

        private static string Told(Collider c)
        {
            if (c == null) return "something";
            string path = c.name;
            Transform t = c.transform.parent;
            for (int i = 0; i < 5 && t != null; i++, t = t.parent) path = t.name + "/" + path;
            return path + " (" + c.GetType().Name + ", layer " + LayerMask.LayerToName(c.gameObject.layer) + ")";
        }

        // ------------------------------------------------------------------ the pose, every frame

        private static float Ease(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }

        /// <summary>How high the monkey's middle has to be so that neither body nor head is in the ground, at size 1. Balls fitted to its shape (about 1 cm off).</summary>
        internal static float BodyNeed(Quaternion body, Quaternion head)
        {
            float upright = Mathf.Max(0f, (body * new Vector3(0f, 1f, 0f)).y);
            upright *= upright;
            float need = 0.1797f - 0.0255f * upright * upright - (body * new Vector3(0f, -0.1458f, -0.0033f)).y;      // the seat is flatter than a ball
            need = Mathf.Max(need, 0.0925f - (body * new Vector3(-0.0138f, 0.0502f, -0.0074f)).y);
            need = Mathf.Max(need, 0.1522f - (body * new Vector3(0f, -0.0145f, 0.0136f)).y);
            float neck = (body * new Vector3(0f, 0.1488f, 0.0320f)).y;
            need = Mathf.Max(need, 0.1258f - neck - (head * new Vector3(0f, 0.1322f, 0.0108f)).y);
            return Mathf.Max(need, 0.0754f - neck - (head * new Vector3(0f, 0.0002f, 0.1096f)).y);
        }

        // The right hand's shape seen from its wrist, at size 1, as balls (x, y, z, how big): open, half shut and shut. Within 1 cm of
        // the real one all round. The fingertips are not in line with the wrist but 7 cm to the palm's side. Left is the mirror image.
        private static readonly Vector4[][] HandBalls =
        {
            new[] { new Vector4(0.003f, 0.002f, 0.009f, 0.032f), new Vector4(0.009f, 0.014f, -0.011f, 0.038f), new Vector4(0.066f, 0.170f, -0.008f, 0.022f), new Vector4(0.046f, 0.058f, 0.088f, 0.011f), new Vector4(0.033f, 0.087f, 0.016f, 0.034f) },
            new[] { new Vector4(0.044f, 0.077f, 0.003f, 0.050f), new Vector4(0.004f, 0.004f, 0.010f, 0.034f), new Vector4(0.067f, 0.090f, 0.002f, 0.043f), new Vector4(0.009f, 0.013f, -0.011f, 0.037f), new Vector4(0.061f, 0.025f, 0.060f, 0.021f) },
            new[] { new Vector4(0.048f, 0.030f, 0.047f, 0.017f), new Vector4(0.033f, 0.082f, 0.009f, 0.036f), new Vector4(0.009f, 0.013f, -0.010f, 0.038f), new Vector4(0.004f, 0.004f, 0.010f, 0.034f), new Vector4(0.037f, 0.070f, -0.002f, 0.045f) },
        };

        /// <summary>How high a wrist has to be so that no part of the hand is in the ground, at size 1. turn: the hand's, in the world. shut: 0 open .. 1 a fist.</summary>
        internal static float HandNeed(int side, Quaternion turn, float shut)
        {
            float half = Mathf.Clamp01(shut) * 2f;
            int from = half < 1f ? 0 : 1;
            return Mathf.Lerp(Deep(HandBalls[from]), Deep(HandBalls[from + 1]), half - from);

            float Deep(Vector4[] balls)
            {
                float need = 0f;
                foreach (Vector4 b in balls) need = Mathf.Max(need, b.w - (turn * new Vector3(side == 0 ? -b.x : b.x, b.y, b.z)).y);
                return need;
            }
        }
        /// <summary>How shut a hand is: thumb, index and the rest, as the game keeps them.</summary>
        internal static float Shut(Vector3 fingers) { return Mathf.Clamp01(fingers.y) * 0.4f + Mathf.Clamp01(fingers.z) * 0.6f; }

        // pos, rot: your monkey as the game placed it. The hands are still where yours are.
        private void FlipPose(Vector3 pos, Quaternion rot)
        {
            float s = Size(), t = _flipT, share = _flipShare;
            Flip f = _flip;
            float w = Ease(_flipSince / FlipIn) * (1f - Ease((t - f.Ends + FlipOut) / FlipOut));
            _leftT.GetPositionAndRotation(out Vector3 lp, out Quaternion lr);
            _rightT.GetPositionAndRotation(out Vector3 rp, out Quaternion rr);
            Vector3 real = pos + rot * (WholeMid * s);
            bool floor = Physics.Raycast(real, Vector3.down, out RaycastHit under, 6f * s, _player.locomotionEnabledLayers.value, QueryTriggerInteraction.Ignore);
            float ground = floor ? under.point.y : real.y - 100f * s;

            float turn = f.At(Flip.Turn, t) - _flipTurn0 * (1f - Ease(_flipSince / 0.2f));           // started in the air it comes in half-way: no jump there
            Quaternion turned = rot * Quaternion.AngleAxis(-turn, Vector3.right);
            Vector3 mid = real + rot * Vector3.forward * (f.At(Flip.Ahead, t) * share * s);
            mid.y = real.y + f.Lift(t, _flipJump) * share * s;
            Quaternion head = Quaternion.Slerp(turned * (Quaternion.Inverse(rot) * _ownHead), turned * Quaternion.AngleAxis(f.At(Flip.Nod, t), Vector3.right), w);
            // Never into the ground: a person's knees give way on landing, a monkey without legs would sink into the floor.
            mid.y = Mathf.Max(mid.y, Mathf.Lerp(real.y, ground + Mathf.Max(f.At(Flip.Need, t), BodyNeed(turned, head)) * s, w));
            if (_flipPosed && Time.deltaTime > 1e-4f) _flipSpeed = Vector3.Lerp(_flipSpeed, Vector3.ClampMagnitude((mid - _flipMid) / Time.deltaTime, 9f), 0.5f);
            _flipMid = mid; _flipPosed = true;

            Vector3 to = mid - turned * (WholeMid * s);
            _rigT.SetPositionAndRotation(to, turned);
            _rig.syncPos = to;
            _headT.rotation = head;

            float planted = f.At(Flip.Planted, t) * share * (floor ? 1f : 0f), fist = f.At(Flip.Fist, t);
            FlipHand(0, _leftT, lp, lr, f.Wrist(Flip.Left, t), f.PlantLeft, planted, w, real, rot, mid, turned, ground, s, Bent(_rig.leftIndex, _rig.leftMiddle), fist);
            FlipHand(1, _rightT, rp, rr, f.Wrist(Flip.Right, t), f.PlantRight, planted, w, real, rot, mid, turned, ground, s, Bent(_rig.rightIndex, _rig.rightMiddle), fist);
            VRMap[] all = { _rig.leftThumb, _rig.leftIndex, _rig.leftMiddle, _rig.rightThumb, _rig.rightIndex, _rig.rightMiddle };
            for (int i = 0; i < all.Length; i++) if (all[i] != null) { all[i].calcT = Mathf.Lerp(all[i].calcT, fist, w); all[i].LerpFinger(1f, false); }

            // From your own eyes the game hides your head. Once the monkey is away from your eyes, it is drawn.
            bool away = (_headT.position - _camT.position).sqrMagnitude > (_flipHead ? 0.09f : 0.16f) * s * s;
            if (away != _flipHead) { _flipHead = away; _scale = s; ShowHead(away); }
        }

        private static float Bent(VRMap index, VRMap middle) { return Shut(new Vector3(0f, index != null ? index.calcT : 0f, middle != null ? middle.calcT : 0f)); }

        private readonly int[] _handSeen = { -9, -9 };
        private readonly Quaternion[] _handWas = { Quaternion.identity, Quaternion.identity };
        private void FlipHand(int side, Transform hand, Vector3 own, Quaternion ownTurn, Vector3 wrist, Vector3 plant, float planted, float w, Vector3 real, Quaternion rot, Vector3 mid, Quaternion turned, float ground, float s, float ownShut, float shut)
        {
            Quaternion back = Quaternion.Inverse(rot);
            Vector3 at = mid + turned * (wrist * s);
            if (planted > 0f)
            {
                Vector3 stands = new Vector3(real.x, ground, real.z) + rot * new Vector3(plant.x, 0f, plant.z) * s;
                stands.y = ground + plant.y * s;
                at = Vector3.Lerp(at, stands, planted);
            }
            at = Vector3.Lerp(mid + turned * (back * (own - real)), at, w);                 // yours at both ends
            float low = ground + WristUp * s;
            if (at.y < low) at.y = Mathf.Lerp(at.y, low, w);

            Quaternion carried = turned * (back * ownTurn), turn = carried;
            if (_flipWrists)
            {
                turn = Forearm(side, at) * _flipWrist[side];
                // At the ground the hand lies on it: fingers ahead, palm down.
                Vector3 palm = side == 0 ? Vector3.left : Vector3.right;
                float over = (at.y - ground) / s, tip = over + Mathf.Min((turn * Vector3.up).y, 0f) * 0.19f;
                float lies = Ease((0.10f - tip) / 0.10f * Mathf.Clamp01((0.34f - over) / 0.14f));
                if (lies > 0f)
                {
                    Vector3 fingers = rot * new Vector3(side == 0 ? -0.25f : 0.25f, -0.05f, 1f);
                    Quaternion flat = Quaternion.LookRotation(fingers, Vector3.down) * Quaternion.Inverse(Quaternion.LookRotation(Vector3.up, palm));
                    turn = Quaternion.Slerp(turn, flat, lies);
                }
            }
            // Where the elbow swings over to the other side the straight wrist turns half round at once: a hand takes a moment for that.
            Quaternion seen = Quaternion.Inverse(turned) * turn;
            if (Time.frameCount - _handSeen[side] <= 1) seen = Quaternion.RotateTowards(_handWas[side], seen, 1500f * Time.deltaTime);
            _handSeen[side] = Time.frameCount; _handWas[side] = seen;
            turn = Quaternion.Slerp(carried, (turned * seen).normalized, w);
            // No part of the hand goes through the ground: the hand is lifted by what would. At both ends it may be as low as your own hand is.
            float bare = own.y - HandNeed(side, ownTurn, ownShut) * s;
            at.y = Mathf.Max(at.y, Mathf.Lerp(Mathf.Min(bare, ground), ground, Ease(w * 4f)) + HandNeed(side, turn, Mathf.Lerp(ownShut, shut, w)) * s);
            hand.SetPositionAndRotation(at, turn);
        }

        // ------------------------------------------------------------------ arms and wrists

        // The hand's turn against the forearm in the pose the monkey was built in: a straight wrist.
        private void StraightHands()
        {
            if (_flipWrists && _flipArms != null && _flipSkin == _rig.mainSkin) return;
            _flipWrists = false;
            try
            {
                _flipArms = _rig.GetComponent<GorillaIK>(); _flipSkin = _rig.mainSkin;
                if (_flipArms == null || _flipSkin == null || _flipSkin.sharedMesh == null) return;
                Transform[] bones = _flipSkin.bones; Matrix4x4[] bind = _flipSkin.sharedMesh.bindposes;
                if (bind == null || !Built(bones, bind, _flipArms.leftLowerArm, out Quaternion lf, out _) || !Built(bones, bind, _flipArms.leftHand, out Quaternion lh, out _)
                    || !Built(bones, bind, _flipArms.rightLowerArm, out Quaternion rf, out _) || !Built(bones, bind, _flipArms.rightHand, out Quaternion rh, out _)) return;
                _flipWrist[0] = Quaternion.Inverse(lf) * lh; _flipWrist[1] = Quaternion.Inverse(rf) * rh;
                _flipWrists = true;
            }
            catch (Exception ex) { Logger.LogWarning("Backflip: the hands keep their own turn (" + ex.Message + ")."); }
        }

        private static readonly Vector3 UpperAt = new Vector3(0f, 0.1454885f, -0.02598158f), ForeAt = new Vector3(0f, 0.4061671f, 0f), HandAt = new Vector3(0f, 0.3816895f, 0f);

        // The forearm's turn as the game is about to draw it for this wrist: its own sums (GorillaIKMgr.IKJob), done a moment early.
        private Quaternion Forearm(int side, Vector3 wrist)
        {
            Transform shoulder = (side == 0 ? _flipArms.leftUpperArm : _flipArms.rightUpperArm).parent;
            Quaternion upper = side == 0 ? _flipArms.initialUpperLeft : _flipArms.initialUpperRight, lower = side == 0 ? _flipArms.initialLowerLeft : _flipArms.initialLowerRight, both = upper * lower;
            Vector3 a = UpperAt, e = a + upper * ForeAt, h = e + both * HandAt, target = shoulder.InverseTransformPoint(wrist);
            float m1 = (a - e).magnitude, m2 = (e - h).magnitude;
            Vector3 toHand = (h - a).normalized, toElbow = (e - a).normalized, onward = (h - e).normalized, toTarget = (target - a).normalized;
            float d = Mathf.Clamp((target - a).magnitude, 0.001f, m1 + m2 - 0.001f);
            float was1 = Angle(Vector3.Dot(toHand, toElbow)), was2 = Angle(Vector3.Dot(-toElbow, onward)), swing = Angle(Vector3.Dot(toHand, toTarget));
            float now1 = Angle((m2 * m2 - m1 * m1 - d * d) / (-2f * m1 * d)), now2 = Angle((d * d - m1 * m1 - m2 * m2) / (-2f * m1 * m2));
            Vector3 bend = Vector3.Cross(toHand, toElbow).normalized, aim = Vector3.Cross(toHand, toTarget).normalized;
            Quaternion u = upper * Quaternion.AngleAxis(swing, Quaternion.Inverse(upper) * aim) * Quaternion.AngleAxis(now1 - was1, Quaternion.Inverse(upper) * bend);
            Quaternion l = lower * Quaternion.AngleAxis(now2 - was2, Quaternion.Inverse(both) * bend);
            return shoulder.rotation * u * l;
        }

        private static float Angle(float cos) { return Mathf.Acos(Mathf.Clamp(cos, -1f, 1f)) * Mathf.Rad2Deg; }
    }
}
