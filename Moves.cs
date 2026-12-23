// The moves you do while still on your feet: the spaz here, the backflip in Flips.cs, emotes and poses in Stances.cs. They only change
// how your monkey is shown, after the game has put it where you are. How you move, where you are and what your hands do stays the game's.
// Dropping dead when tagged starts here too.

using System;
using BepInEx.Configuration;
using GorillaLocomotion;
using HarmonyLib;
using UnityEngine;

namespace MonkeyRagdoll
{
    public sealed partial class Plugin
    {
        private ConfigEntry<bool> _whenTagged;
        private ConfigEntry<float> _spazPower;
        private bool _canOverlay, _overlayBroken, _overlaid;
        private Quaternion _ownHead, _ownLeft, _ownRight;       // your own turns, as the game set them this frame (their places: _mine in Stances.cs)

        // Every monkey is the same model: the middle of its body, seen from its own origin at size 1.
        private static readonly Vector3 BodyMid = new Vector3(0f, -0.2386f, -0.0209f);

        private bool _spaz;
        private float _spazMix, _burstEnds, _calmEnds, _nextTwitch;
        private Quaternion _bodyJerk = Quaternion.identity, _headJerk = Quaternion.identity, _bodyAim = Quaternion.identity, _headAim = Quaternion.identity;

        private Vector3 _spazLeft, _spazRight;                  // for the self-test: where your real hands are

        private float _taggedUntil;
        private bool _testHands;                                // self-test only: sitting, leaning back on both hands

        private void SetUpMoves()
        {
            _whenTagged = Config.Bind("Moves", "DropDeadWhenTagged", false, "Go limp when someone tags you.");
            _spazPower = Config.Bind("Moves", "SpazStrength", 1f, "How hard the spaz twitches (0.2 to 2).");
            SetUpFlips();
            try
            {
                new Harmony("monkeyragdoll.moves").Patch(AccessTools.Method(typeof(VRRig), "PostTick"), prefix: new HarmonyMethod(AccessTools.Method(typeof(Plugin), nameof(BeforeMonkey))), postfix: new HarmonyMethod(AccessTools.Method(typeof(Plugin), nameof(AfterMonkey))));
                _canOverlay = true;
            }
            catch (Exception ex) { Logger.LogWarning("Backflip, spaz, emotes and poses are off in this game version (" + ex.Message + ")."); }
            try { new Harmony("monkeyragdoll.tagged").Patch(AccessTools.Method(AccessTools.TypeByName("RoomSystem"), "SetTaggedTime"), postfix: new HarmonyMethod(AccessTools.Method(typeof(Plugin), nameof(WasTagged)))); }
            catch (Exception ex) { Logger.LogWarning("Dropping dead when tagged is off in this game version (" + ex.Message + ")."); }
        }

        // The game tells you that you were tagged by calling this on your side.
        private static void WasTagged()
        {
            if (_me != null && _me._whenTagged.Value && !Limp) _me._taggedUntil = Time.time + 1f;
        }

        // ------------------------------------------------------------------ spaz

        private void SetSpaz(bool on)
        {
            if (_spaz == on || (on && !_canOverlay)) return;
            _spaz = on;
            _calmEnds = _burstEnds = _nextTwitch = 0f;
            Logger.LogInfo(on ? "Spaz on." : "Spaz off.");
        }

        // Bursts of twitching with calm in between.
        private void Twitch(float dt)
        {
            float now = Time.time, power = Mathf.Clamp(_spazPower.Value, 0.1f, 2f);
            if (_spaz && now > _burstEnds && now > _calmEnds)
            {
                _burstEnds = now + UnityEngine.Random.Range(0.4f, 1.4f);
                _calmEnds = _burstEnds + UnityEngine.Random.Range(0.15f, 1.1f);
            }
            bool jerking = _spaz && now < _burstEnds;
            if (!jerking) { _bodyAim = _headAim = Quaternion.identity; _nextTwitch = 0f; }
            else if (now >= _nextTwitch)
            {
                _nextTwitch = now + UnityEngine.Random.Range(0.06f, 0.14f);
                _bodyAim = Quaternion.Euler(Any(32f) * power, Any(45f) * power, Any(32f) * power);
                _headAim = Quaternion.Euler(Any(45f) * power, Any(65f) * power, Any(40f) * power);
            }
            float to = 1f - Mathf.Exp(-dt * (jerking ? 32f : 12f));
            _bodyJerk = Quaternion.Slerp(_bodyJerk, _bodyAim, to);
            _headJerk = Quaternion.Slerp(_headJerk, _headAim, to);
            _spazMix = Mathf.Max(Quaternion.Angle(_bodyJerk, Quaternion.identity), Quaternion.Angle(_headJerk, Quaternion.identity));
            if (!_spaz && _spazMix < 0.5f) { _spazMix = 0f; _bodyJerk = _headJerk = Quaternion.identity; }
        }

        private static float Any(float most) { return UnityEngine.Random.Range(-most, most); }

        // ------------------------------------------------------------------ on top of the game's own monkey

        // The game places the monkey, its head and its hands with the turns they still have from the frame before. Those
        // must be your own, not the flipped or twitching ones, or the body swings up to 35 cm off its place.
        private static void BeforeMonkey(VRRig __instance)
        {
            Plugin me = _me;
            if (me == null || !me._overlaid || Limp || !ReferenceEquals(__instance, me._rig)) return;
            me._overlaid = false;
            me._rigT.rotation = GTPlayerTransform.BodyRotation;
            me._headT.SetPositionAndRotation(me._mine.HeadAt, me._ownHead);
            me._leftT.SetPositionAndRotation(me._mine.LeftAt, me._ownLeft);
            me._rightT.SetPositionAndRotation(me._mine.RightAt, me._ownRight);
        }

        private static void AfterMonkey(VRRig __instance)
        {
            Plugin me = _me;
            if (me == null || !ReferenceEquals(__instance, me._rig)) return;
            if (Limp) { me.EndStances(); return; }
            if (!me._bound || me._overlayBroken || me.MonkeyAway) return;               // (not running and still called: another mod has the monkey)
            if (!Flipping && !me.StanceOn && !me._spaz && me._spazMix <= 0f && !me._testHands) return;
            try { me.Overlay(); }
            catch (Exception ex)
            {
                me._overlayBroken = true;
                try { me.EndFlip(); me.EndStances(); me.OwnPose(); } catch { }
                me._spaz = false;
                me.Logger.LogWarning("Backflip, spaz, emotes and poses are switched off (" + ex.Message + ").");
            }
        }

        private void Overlay()
        {
            _overlaid = true;
            _rigT.GetPositionAndRotation(out Vector3 pos, out Quaternion rot);
            _ownAt = pos; _ownTurn = rot;
            _headT.GetPositionAndRotation(out _mine.HeadAt, out _ownHead);
            _leftT.GetPositionAndRotation(out _mine.LeftAt, out _ownLeft);
            _rightT.GetPositionAndRotation(out _mine.RightAt, out _ownRight);
            _mine.Head = _ownHead; _mine.Left = _ownLeft; _mine.Right = _ownRight;
            if (_testing && _testOwn) TestOwn();
            if (_testHands)
            {
                float s = Size();
                _leftT.position = pos + rot * new Vector3(-0.4f, -0.37f, -0.3f) * s;
                _rightT.position = pos + rot * new Vector3(0.4f, -0.37f, -0.3f) * s;
                return;
            }
            bool stance = StanceOn;
            if (stance)
            {
                Know();
                _mine.FL = Fingers(0); _mine.FR = Fingers(3);
            }
            if (Flipping)
            {
                if (stance) Dress();
                FlipPose(pos, rot);
                if (stance) StancePose(pos, rot);                           // the flip wins; into it and out of it the pose under it melts over
                return;
            }
            if (stance)
            {
                StancePose(pos, rot);
                if (!_spaz && _spazMix <= 0f) return;
                _rigT.GetPositionAndRotation(out pos, out rot);              // the spaz goes on top
            }
            // Spaz: the body jerks about its own middle, so it stays exactly as easy to tag. The hands stay where they are shown.
            _leftT.GetPositionAndRotation(out Vector3 lp, out Quaternion lr);
            _rightT.GetPositionAndRotation(out Vector3 rp, out Quaternion rr);
            Quaternion head = _headT.rotation;
            Vector3 middle = pos + rot * (BodyMid * (stance ? Drawn() : Size()));
            _spazLeft = lp; _spazRight = rp;
            Quaternion jerk = rot * _bodyJerk * Quaternion.Inverse(rot);
            Vector3 at = middle + jerk * (pos - middle);
            _rigT.SetPositionAndRotation(at, jerk * rot);
            _rig.syncPos = at;
            _headT.rotation = head * _headJerk;
            _leftT.SetPositionAndRotation(lp, lr);
            _rightT.SetPositionAndRotation(rp, rr);
        }

        // The monkey as the game had put it this frame.
        private void OwnPose()
        {
            _rigT.SetPositionAndRotation(_ownAt, _ownTurn);
            _rig.syncPos = _ownAt;
            _headT.SetPositionAndRotation(_mine.HeadAt, _ownHead);
            _leftT.SetPositionAndRotation(_mine.LeftAt, _ownLeft);
            _rightT.SetPositionAndRotation(_mine.RightAt, _ownRight);
        }

        private float Size() { return Mathf.Clamp(_rig.scaleFactor, 0.05f, 20f); }

        // The monkey's body as the game itself measures it (at full height: it shrinks its own shape near the ground).
        private void Rough(out Vector3 middle, out float radius, out float height, out Vector3 skullAt, out float skullRadius)
        {
            float s = Size();
            CapsuleCollider body = _player.bodyCollider;
            radius = Hidden(ref _fieldRadius, "bodyInitialRadius", body.radius) * s;
            height = Hidden(ref _fieldHeight, "_bodyInitialHeight", body.height) * s;
            if (!(radius > 0.03f * s && radius < 0.5f * s)) radius = 0.15f * s;
            if (!(height < 1.5f * s)) height = 0.4f * s;
            height = Mathf.Max(height, radius * 2f + 0.02f * s);
            Vector3 up = body.transform.up;
            Vector3 top = body.transform.TransformPoint(body.center) + up * (body.height * Mathf.Abs(body.transform.lossyScale.y) * 0.5f);
            middle = top - up * (height * 0.5f);
            SphereCollider skull = _player.headCollider;
            skullAt = skull.transform.position;
            skullRadius = Mathf.Clamp(skull.radius * Mathf.Abs(skull.transform.lossyScale.x), 0.04f * s, 0.3f * s);
        }

        private System.Reflection.FieldInfo _fieldRadius, _fieldHeight;
        private float Hidden(ref System.Reflection.FieldInfo field, string name, float otherwise)
        {
            try
            {
                if (field == null) field = AccessTools.Field(typeof(GTPlayer), name);
                return field != null ? (float)field.GetValue(_player) : otherwise;
            }
            catch { return otherwise; }
        }
    }
}
