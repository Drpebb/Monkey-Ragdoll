// Other players' punches send you flying.
//
// Every other player's hands are watched while they are near. A hand that comes at your shown body or head with speed,
// measured against that player's own body and against you, is a punch. Other hands arrive about ten times a second and
// are smoothed by the game, so their speed is taken over the last tenth of a second.
//
// Also here: how a body that was sent far away is kept whole, and when its flight is over.

using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;

namespace MonkeyRagdoll
{
    // The sums of a punch. Plain numbers, so they are tested outside the game.
    internal static class PunchMath
    {
        // m/s, as other hands arrive here: smoothed, a real swing of 6 m/s is seen as 3 to 3.5, one of 9 as about 4.
        // Faster than the last one is no use: after 300 m the flight is over anyway.
        internal const float Slow = 2f, SlowLying = 3f, Hard = 4.2f, Fastest = 1000f;
        private const float BodyReach = 0.37f, HeadReach = 0.34f;                         // from the middle: body or head, plus the hand, plus how far a smoothed hand lags behind

        /// <summary>Where something was over the last moments.</summary>
        internal sealed class Trail
        {
            private const int Size = 24;
            private readonly Vector3[] _at = new Vector3[Size];
            private readonly float[] _when = new float[Size];
            private int _count, _next;

            internal void Clear() { _count = 0; _next = 0; }
            internal bool Known { get { return _count > 0; } }
            internal Vector3 Last { get { return _at[(_next + Size - 1) % Size]; } }

            /// <summary>jump: further than this in one go is a teleport, not movement.</summary>
            internal void Add(float now, Vector3 at, float jump)
            {
                if (_count > 0)
                {
                    int last = (_next + Size - 1) % Size;
                    if (now - _when[last] > 0.2f || now < _when[last] || !((at - _at[last]).sqrMagnitude < jump * jump)) Clear();
                    else if (now - _when[last] < 0.001f) { _at[last] = at; return; }
                }
                _at[_next] = at; _when[_next] = now;
                _next = (_next + 1) % Size;
                if (_count < Size) _count++;
            }

            /// <summary>The speed over the last tenth of a second. False = not watched for long enough.</summary>
            internal bool Speed(out Vector3 v)
            {
                v = Vector3.zero;
                if (_count < 2) return false;
                int last = (_next + Size - 1) % Size, from = last;
                for (int k = 1; k < _count; k++)
                {
                    int i = (last - k + Size) % Size;
                    if (_when[last] - _when[i] > 0.105f) break;
                    from = i;
                }
                float dt = _when[last] - _when[from];
                if (dt < 0.04f) return false;
                v = (_at[last] - _at[from]) / dt;
                return true;
            }
        }

        /// <summary>
        /// Did this hand hit? from, to: where it was a frame ago and is now. hand, them, you: speeds of the hand, of that player's
        /// body and of yours. mid, skull: your shown body and head. hard: how fast it hit. way: which way it went, seen from you.
        /// </summary>
        internal static bool Hits(Vector3 from, Vector3 to, Vector3 hand, Vector3 them, Vector3 you, Vector3 mid, Vector3 skull, float size, float least, out float hard, out Vector3 way)
        {
            Vector3 rel = hand - you;
            float past = rel.magnitude;
            hard = Mathf.Min(past, (hand - them).magnitude);
            way = Vector3.zero;
            if (!(hard >= least)) return false;
            way = rel / past;
            float body = Gap(from, to, mid) - BodyReach * size, head = Gap(from, to, skull) - HeadReach * size;
            if (!(Mathf.Min(body, head) <= 0f)) return false;
            Vector3 at = (body <= head ? mid : skull) - from;
            return at.sqrMagnitude < 1e-6f || Vector3.Dot(way, at.normalized) > 0.35f;             // towards you, not away or past
        }

        private static float Gap(Vector3 a, Vector3 b, Vector3 p)
        {
            Vector3 ab = b - a;
            float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(1e-8f, ab.sqrMagnitude));
            return (p - (a + ab * t)).magnitude;
        }

        /// <summary>How far this hit carries: the setting, times 0.6 for a tap up to 1.4 for a full swing.</summary>
        internal static float Metres(float setting, float hard)
        {
            if (!(setting > 0f)) return 0f;
            return Mathf.Min(setting, 1000000f) * Mathf.Lerp(0.6f, 1.4f, Mathf.InverseLerp(Slow, Hard, hard));
        }

        /// <summary>The speed that carries a thrown body this far, at the best angle.</summary>
        internal static float SpeedFor(float metres) { return Mathf.Min(Fastest, Mathf.Sqrt(9.81f * Mathf.Max(0f, metres))); }

        /// <summary>The way the hand went, a bit away from the hand and a bit up; never along the ground, never straight up.</summary>
        internal static Vector3 Launch(Vector3 way, Vector3 away, float speed)
        {
            Vector3 d = way + away * 0.35f + Vector3.up * 0.85f;
            Vector3 flat = new Vector3(d.x, 0f, d.z);
            if (flat.sqrMagnitude < 0.0025f) flat = new Vector3(away.x, 0f, away.z);
            if (flat.sqrMagnitude < 0.0025f) flat = Vector3.forward;
            float climb = Mathf.Clamp(Mathf.Atan2(d.y, flat.magnitude), 32f * Mathf.Deg2Rad, 60f * Mathf.Deg2Rad);
            return (flat.normalized * Mathf.Cos(climb) + Vector3.up * Mathf.Sin(climb)) * speed;
        }
    }

    public sealed partial class Plugin
    {
        internal enum PunchDoes { GoLimp, GoStiff, StayUp }
        private ConfigEntry<bool> _punch;
        private ConfigEntry<float> _punchFar;
        private ConfigEntry<PunchDoes> _punchThen;

        private const float StandingMost = 60f;         // metres: nobody is thrown out of the map standing
        private const float FlightEnds = 300f;          // metres
        private const float MostPlace = 1000f;          // the game can only send places up to 1024 m from the middle of the world

        private sealed class Puncher
        {
            public readonly PunchMath.Trail Body = new PunchMath.Trail();
            public readonly PunchMath.Trail[] Hand = { new PunchMath.Trail(), new PunchMath.Trail() };
            public readonly bool[] Closed = new bool[2];
            public readonly float[] ClosedAt = { -99f, -99f };
        }

        private readonly Dictionary<object, Puncher> _punchers = new Dictionary<object, Puncher>();
        private readonly PunchMath.Trail _youTrail = new PunchMath.Trail();
        private float _punchNext, _knockedUntil, _punchMute;
        private object _punchWho;                       // whose punch it was: that player's shapes let the body go for a moment
        private int _punchHand;
        private bool _punchBroken;
        private Vector3? _launch;                       // the speed the fall starts with
        private int _punches;                           // for the self-test
        private Vector3 _punchSpeed;

        private void SetUpPunch()
        {
            _punch = Config.Bind("Punch", "On", false, "Other players' punches send you flying.");
            _punchFar = Config.Bind("Punch", "HowFar", 10f, "How far a good punch sends you, in metres (0 to 1000000).");
            _punchThen = Config.Bind("Punch", "Then", PunchDoes.GoLimp, "What a punch does to you: GoLimp, GoStiff or StayUp (only in private rooms; in public ones you go limp).");
        }

        // Every frame, on your feet and while limp. May call GoLimp.
        private void PunchTick(float dt)
        {
            if (_punchBroken || !_punch.Value || StudioOn || !_bound) return;
            try { WatchPunches(); }
            catch (Exception ex) { _punchBroken = true; Logger.LogWarning("Punches are off this session (" + ex.Message + ")."); }
        }

        private void WatchPunches()
        {
            // Your monkey as everyone sees it right now, also mid-flip or in an emote.
            float now = Time.time, size = Size();
            Vector3 mid, skull;
            if (Limp)
            {
                if (_go[Torso] == null || _go[Head] == null) return;
                _go[Torso].transform.GetPositionAndRotation(out Vector3 p, out Quaternion q);
                _go[Head].transform.GetPositionAndRotation(out Vector3 h, out Quaternion hq);
                mid = p + q * _bodyCentre; skull = h + hq * _headCentre;
            }
            else
            {
                _rigT.GetPositionAndRotation(out Vector3 p, out Quaternion q);
                mid = p + q * (BodyMid * size); skull = _headT.position;
            }
            _youTrail.Add(now, mid, 3f * size + 15f);
            bool known = _youTrail.Speed(out Vector3 you);
            if (Limp && _rb[Torso] != null) you = _rb[Torso].linearVelocity;
            bool open = known && now >= _punchNext && _holds == 0 && _overAt <= 0f;
            if (_fakeOn) { Watch(this, _fake, now, size, mid, skull, you, open); return; }
            IReadOnlyList<VRRig> rigs = VRRigCache.ActiveRigs;
            for (int i = 0; i < rigs.Count; i++)
            {
                VRRig r = rigs[i];
                if (r == null || r.isLocal || r.isOfflineVRRig || ReferenceEquals(r, _rig)) continue;
                float near = 4f * Mathf.Max(size, r.scaleFactor);
                if ((r.transform.position - mid).sqrMagnitude > near * near || !r.gameObject.activeInHierarchy) continue;
                if (Look(r, out Seen s) && Watch(r, s, now, size, mid, skull, you, open)) return;
            }
        }

        private bool Watch(object who, in Seen s, float now, float size, Vector3 mid, Vector3 skull, Vector3 you, bool open)
        {
            if (!_punchers.TryGetValue(who, out Puncher p)) _punchers.Add(who, p = new Puncher());
            p.Body.Add(now, s.Body, 2f * s.Scale);
            bool walks = p.Body.Speed(out Vector3 them);
            for (int i = 0; i < 2; i++)
            {
                Vector3 at = i == 0 ? s.Left : s.Right;
                PunchMath.Trail t = p.Hand[i];
                Vector3 from = t.Known ? t.Last : at;
                t.Add(now, at, 2f * s.Scale);
                float grip = i == 0 ? s.GripLeft : s.GripRight;
                bool closed = grip > (p.Closed[i] ? 0.35f : 0.6f);
                if (closed && !p.Closed[i]) p.ClosedAt[i] = now;
                p.Closed[i] = closed;
                if (!open || !walks || !t.Speed(out Vector3 v)) continue;
                if (Limp && closed && now - p.ClosedAt[i] < 0.25f) continue;                      // it is taking hold of the body
                if (!PunchMath.Hits(from, at, v, them, you, mid, skull, size, (Limp ? PunchMath.SlowLying : PunchMath.Slow) * Mathf.Clamp(size, 0.3f, 1f), out float hard, out Vector3 way)) continue;
                Punched(who, i, way, (mid - at).normalized, hard, now);
                return true;
            }
            return false;
        }

        private void Punched(object who, int hand, Vector3 way, Vector3 away, float hard, float now)
        {
            _punchNext = now + 0.6f;
            float metres = PunchMath.Metres(_punchFar.Value, hard);
            PunchDoes then = _punchThen.Value;
            if (then == PunchDoes.StayUp && !StayUpHere) then = PunchDoes.GoLimp;
            bool lying = Limp;
            if (!lying && then == PunchDoes.StayUp) metres = Mathf.Min(metres, StandingMost);
            Vector3 v = PunchMath.Launch(way, away, PunchMath.SpeedFor(metres));
            // The same hand must not shove or grab the body as well.
            _punchWho = who; _punchHand = hand; _punchMute = now + 0.4f;
            if (lying) Knock(v);
            else if (then == PunchDoes.StayUp)
            {
                float speed = v.magnitude;
                if (speed > 0.01f) _player.ApplyKnockback(v / speed, speed, true);
                _knockedUntil = now + 3f;                                                       // thrown at somebody: that is no tag
            }
            else
            {
                _launch = v;
                bool down;
                try { down = GoLimp(then == PunchDoes.GoStiff); }
                finally { _launch = null; }
                if (!down) return;
            }
            _punches++; _punchSpeed = v;
            BigBuzz();
            Logger.LogInfo("Punched at " + hard.ToString("0.0") + " m/s: " + (lying ? "the body goes" : then == PunchDoes.StayUp ? "knocked back" : "down you go") + ", at " + v.magnitude.ToString("0.0") + " m/s.");
        }

        // Flying off on your feet really moves you, and could get you away from a tagger: not among strangers.
        private static bool StayUpHere
        {
            get
            {
                try { return !Photon.Pun.PhotonNetwork.InRoom || !Photon.Pun.PhotonNetwork.CurrentRoom.IsVisible; }
                catch { return false; }
            }
        }

        // The body is already down: off it goes again, all of it.
        private void Knock(Vector3 v)
        {
            Vector3 spin = Vector3.ClampMagnitude(Vector3.Cross(Vector3.up, new Vector3(v.x, 0f, v.z)) * (1.6f * Mathf.Max(0f, _spin.Value) / _scale) + UnityEngine.Random.insideUnitSphere * 1.5f, _stiff ? 5f : 12f);
            for (int i = 0; i < Parts; i++)
            {
                if (_rb[i] == null) continue;
                _rb[i].WakeUp();
                _rb[i].linearVelocity = v;
            }
            _rb[Torso].angularVelocity = spin;
            _go[Torso].transform.GetPositionAndRotation(out Vector3 p, out Quaternion q);
            _flewFrom = p + q * _bodyCentre; _backAt = _clearAt; _lostFor = 0f;
        }

        private static void BigBuzz()
        {
            GorillaTagger tagger = GorillaTagger.Instance;
            if (tagger == null) return;
            try { tagger.StartVibration(true, 1f, 0.35f); tagger.StartVibration(false, 1f, 0.35f); } catch { }
        }

        // The punching player's shapes are not solid for the body for a moment (People.cs asks).
        private bool Muted(object who) { return ReferenceEquals(who, _punchWho) && Time.time < _punchMute; }

        // ------------------------------------------------------------------ the flight

        private Vector3 _flewFrom, _backAt, _midWas;    // where the flight started, where you stand when it ends badly, the middle a physics step ago
        private Vector3? _upAt;                         // getting up goes here instead of to the body
        private float _overAt, _lostFor;                // when you are back on your feet; how long there has been no ground
        private bool _midKnown;
        private float _fastWas;
        private int _caught;                            // for the self-test: how often the body was stopped from going through something

        private void FlightStart(Vector3 middle, Vector3 eyes)
        {
            _flewFrom = middle; _backAt = eyes; _upAt = null; _overAt = 0f; _lostFor = 0f; _midKnown = false;
        }

        // Every frame while limp. True = the flight is over and you are up again.
        private bool Flown(Vector3 middle, float dt)
        {
            if (_overAt > 0f)
            {
                if (Time.time < _overAt) return false;
                _upAt = _backAt;
                GetUp();
                return true;
            }
            Vector3 v = _rb[Torso].linearVelocity;
            // Carried, or lying somewhere: a flight starts from here.
            if (_holds > 0) { _flewFrom = middle; _backAt = _clearAt; }
            else if (v.sqrMagnitude < 0.25f && (middle - _flewFrom).sqrMagnitude > 1f && Physics.Raycast(middle, Vector3.down, 1.5f * _scale, _ground, QueryTriggerInteraction.Ignore)) { _flewFrom = middle; _backAt = _clearAt; }
            bool far = !((middle - _flewFrom).sqrMagnitude < FlightEnds * FlightEnds) || Mathf.Abs(middle.x) > MostPlace || Mathf.Abs(middle.y) > MostPlace || Mathf.Abs(middle.z) > MostPlace;
            // Under the map: well below where it started, going down, and nothing there to land on.
            if (!far && middle.y < _flewFrom.y - 20f && v.y < -1f && !Physics.Raycast(middle, Vector3.down, 200f, _ground, QueryTriggerInteraction.Ignore)) _lostFor += dt;
            else _lostFor = 0f;
            if (!far && _lostFor < 1.5f) return false;
            // It hangs there for a second, then you are back where you were hit.
            for (int i = 0; i < Parts; i++) if (_rb[i] != null) { _rb[i].linearVelocity = Vector3.zero; _rb[i].angularVelocity = Vector3.zero; _rb[i].isKinematic = true; }
            _overAt = Time.time + 1f;
            Logger.LogInfo(far ? "Your monkey flew " + Mathf.Min((middle - _flewFrom).magnitude, 99999f).ToString("0") + " m: that is far enough." : "Your monkey fell out of the map.");
            return false;
        }

        // Every physics step. Very fast bodies: should the middle have gone through a wall or the ground after all, the whole
        // body is put back in front of it and bounces off.
        private void Caught()
        {
            Rigidbody body = _rb[Torso];
            if (body == null || body.isKinematic) { _midKnown = false; return; }
            Vector3 mid = body.position + body.rotation * _bodyCentre, from = _midWas;
            float fast = body.linearVelocity.magnitude, most = Mathf.Max(fast, _fastWas) * Time.fixedDeltaTime * 1.5f + 0.1f * _scale;
            bool known = _midKnown;
            _midWas = mid; _midKnown = Sound(mid); _fastWas = fast;
            if (!known || !_midKnown) return;
            Vector3 step = mid - from;
            float far = step.magnitude;
            if (far < 0.12f * _scale || far > most) return;                 // slow, or put somewhere else rather than flown
            if (!Physics.Linecast(from, mid, out RaycastHit hit, _ground, QueryTriggerInteraction.Ignore)) return;
            Vector3 back = hit.point + hit.normal * (_bodyRadius + 0.03f * _scale) - mid;
            Vector3 v = body.linearVelocity;
            float into = Vector3.Dot(v, hit.normal);
            Vector3 bounce = into < 0f ? hit.normal * (-into * (1f + Mathf.Clamp01(_bounce.Value))) : Vector3.zero;
            for (int i = 0; i < Parts; i++)
            {
                if (_rb[i] == null) continue;
                _rb[i].position += back;
                _rb[i].linearVelocity = v + bounce;
            }
            _midWas = mid + back;
            _caught++;
        }

        // The place that is shown and sent: never further out than the game can send.
        private static Vector3 Within(Vector3 p)
        {
            return new Vector3(Mathf.Clamp(p.x, -MostPlace, MostPlace), Mathf.Clamp(p.y, -MostPlace, MostPlace), Mathf.Clamp(p.z, -MostPlace, MostPlace));
        }
    }
}
