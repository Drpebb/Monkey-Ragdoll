// Your real head and hands in the real game, wherever the monkey's are.
using System;
using GorillaLocomotion;
using UnityEngine;

namespace MonkeyRagdoll
{
    /// <summary>
    /// The hands come from the controllers. Where the monkey's hand, its fingertip and its finger's line sit against the controller is
    /// measured once, in a calm moment while the monkey's hands are at yours, and then kept against the controller: the menu, the dot and
    /// the laser stay at your fingers while the monkey lies on the ground or dances. Until then the game's own offsets are used.
    /// </summary>
    internal sealed class PlayerBody : IBody
    {
        private sealed class Side
        {
            public bool Measured, Line, Said;
            public Vector3 Wrist, Middle, Tip;          // the hand target from the controller; the hand's middle and the game's fingertip from that target. At size 1.
            public Quaternion Turn = Quaternion.identity;
            public Vector3 LineTip, Along;
            // what it was measured with
            public Transform Controller;
            public Vector3 Offset; public Quaternion OffsetTurn;
            public int Calm;
            public float LookAgain;
        }

        private const int CalmFrames = 12;

        private readonly Side[] _side = { new Side(), new Side() };
        private readonly Action<string> _say;
        private readonly Func<bool> _elsewhere;
        private VRRig _rig;

        /// <summary>elsewhere: is the mod showing the monkey's hands somewhere else than at yours right now?</summary>
        public PlayerBody(Action<string> say, Func<bool> elsewhere) { _say = say ?? (s => { }); _elsewhere = elsewhere; }
        public PlayerBody(BepInEx.Logging.ManualLogSource log, Func<bool> elsewhere = null) : this(s => log.LogInfo(s), elsewhere) { }

        public Transform Head { get { GTPlayer p = GTPlayer.Instance; return p != null && p.mainCamera != null ? p.mainCamera.transform : null; } }
        public Transform TurnFrame { get { GTPlayer p = GTPlayer.Instance; return p == null ? null : p.turnParent != null ? p.turnParent.transform : p.transform; } }
        public void Say(string text) { _say(text); }
        public bool Known(bool left) { return _side[left ? 0 : 1].Measured; }

        public void Buzz(bool left, float strength, float seconds)
        {
            GorillaTagger t = GorillaTagger.Instance;
            if (t == null || ControllerInputPoller.instance == null) return;
            t.StartVibration(left, Mathf.Clamp01(strength), Mathf.Clamp(seconds, 0.005f, 1f));
        }

        public bool Hand(bool left, out Vector3 at, out Vector3 fingertip, out Vector3 beamFrom, out Vector3 beamAlong)
        {
            at = fingertip = beamFrom = Vector3.zero; beamAlong = Vector3.forward;
            GTPlayer p = GTPlayer.Instance;
            if (p == null) return false;
            ref readonly GTPlayer.HandState h = ref (left ? ref p.LeftHandRef : ref p.RightHandRef);
            Transform c = h.controllerTransform;
            if (c == null) return false;
            Look(p, left, h);
            Side s = _side[left ? 0 : 1];
            float scale = p.scale;
            c.GetPositionAndRotation(out Vector3 cAt, out Quaternion cTurn);
            Vector3 wrist = cAt + cTurn * s.Wrist * scale;
            Quaternion turn = cTurn * s.Turn;
            at = wrist + turn * s.Middle * scale;
            beamAlong = s.Line ? turn * s.Along : cTurn * Vector3.forward;
            beamFrom = s.Line ? wrist + turn * s.LineTip * scale : at + beamAlong * (0.1f * scale);
            fingertip = s.Measured ? wrist + turn * s.Tip * scale : beamFrom;
            return true;
        }

        /// <summary>Call this every frame, also while the menu is closed: it measures as soon as the monkey's hands are at yours, and costs next to nothing after.</summary>
        public void Watch()
        {
            GTPlayer p = GTPlayer.Instance;
            if (p == null) return;
            Look(p, true, p.LeftHandRef);
            Look(p, false, p.RightHandRef);
        }

        private void Look(GTPlayer p, bool left, in GTPlayer.HandState h)
        {
            Side s = _side[left ? 0 : 1];
            GorillaTagger tagger = GorillaTagger.Instance;
            VRRig rig = tagger != null ? tagger.offlineVRRig : null;
            Transform c = h.controllerTransform;
            if (rig == null || c == null) return;
            if (rig != _rig) { _rig = rig; _side[0].Controller = _side[1].Controller = null; }
            VRMap map = left ? rig.leftHand : rig.rightHand;
            VRMapIndex finger = left ? rig.leftIndex : rig.rightIndex;
            if (map == null || map.rigTarget == null) return;
            // New controllers (the game gives them other offsets) or another player: from the start.
            if (s.Controller != c || s.Offset != h.handOffset || s.OffsetTurn != h.handRotOffset)
            {
                s.Controller = c; s.Offset = h.handOffset; s.OffsetTurn = h.handRotOffset;
                s.Measured = false; s.Calm = 0; s.LookAgain = 0f;
                Guess(s, map, h, p.scale);
            }
            float scale = Mathf.Max(0.01f, p.scale);
            if (!s.Line && Time.unscaledTime >= s.LookAgain)
            {
                s.LookAgain = Time.unscaledTime + 2f;
                s.Line = PointLine.Read(rig, left, out Vector3 tip, out Vector3 along, out string why);
                if (s.Line) { s.LineTip = tip / scale; s.Along = along; }
                else if (!s.Said) { s.Said = true; _say("The laser follows your controller: " + why + "."); }
            }
            if (s.Measured) return;

            // Not while the hand is stuck to a wall or a handhold, the finger is curled, or the monkey is posed by something else.
            if (!rig.PostTickRunning || p.inOverlay || h.isColliding || h.wasColliding || map.handholdOverrideTarget != null || (finger != null && finger.calcT > 0.2f) || Plugin.Limp || Plugin.Flipping || Plugin.StudioOn || (_elsewhere != null && _elsewhere())) { s.Calm = 0; return; }
            Transform middle = left ? tagger.leftHandTransform : tagger.rightHandTransform;
            GameObject touch = left ? tagger.leftHandTriggerCollider : tagger.rightHandTriggerCollider;
            c.GetPositionAndRotation(out Vector3 cAt, out Quaternion cTurn);
            map.rigTarget.GetPositionAndRotation(out Vector3 tAt, out Quaternion tTurn);
            Quaternion back = Quaternion.Inverse(cTurn), unturn = Quaternion.Inverse(tTurn);
            Vector3 wrist = back * (tAt - cAt) / scale;
            Quaternion turn = back * tTurn;
            Vector3 mid = middle != null ? unturn * (middle.position - tAt) / scale : Vector3.zero;
            Vector3 fingertip = touch != null ? unturn * (touch.transform.position - tAt) / scale : mid;
            // The same for some frames on end: a hand that moves fast is drawn a frame behind the controller.
            bool same = (wrist - s.Wrist).sqrMagnitude < 4e-6f && Quaternion.Angle(turn, s.Turn) < 0.8f && (fingertip - s.Tip).sqrMagnitude < 4e-6f && (mid - s.Middle).sqrMagnitude < 4e-6f;
            if (!same)
            {
                s.Calm = 0;
                // The offset the game itself works with cannot be far out: anything else is a monkey that is not at your hands.
                Guess(s, map, h, scale);
                if ((wrist - s.Wrist).magnitude > 0.15f || mid.magnitude > 0.6f || fingertip.magnitude > 0.6f) return;
                s.Wrist = wrist; s.Turn = turn; s.Middle = mid; s.Tip = fingertip;
                return;
            }
            if (++s.Calm >= CalmFrames) s.Measured = true;
        }

        // The game's own sum for the hand target (VRMap.MapMine), from the controller.
        private static void Guess(Side s, VRMap map, in GTPlayer.HandState h, float scale)
        {
            bool offset = map.overrideTarget != null && map.overrideTarget != h.controllerTransform;       // it follows the hand the game moves with, else the controller itself
            s.Turn = (offset ? h.handRotOffset : Quaternion.identity) * Quaternion.Euler(map.trackingRotationOffset);
            s.Wrist = (offset ? h.handOffset : Vector3.zero) + s.Turn * map.trackingPositionOffset;
            s.Middle = s.Tip = Vector3.zero;
        }
    }
}
