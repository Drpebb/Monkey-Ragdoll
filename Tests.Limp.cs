// The self-test for what you do while limp (Views.cs), punches (Punch.cs) and the copies of your monkey (MonkeyCopy.cs).

using System;
using System.Collections;
using System.Collections.Generic;
using GorillaLocomotion;
using UnityEngine;

namespace MonkeyRagdoll
{
    public sealed partial class Plugin
    {
        private IEnumerator TestLimp(List<string> wrong, string dir)
        {
            LimpView viewKept = _view.Value; PunchDoes thenKept = _punchThen.Value;
            float speedKept = _flySpeed.Value, gravityKept = _gravity.Value, farKept = _punchFar.Value, afterKept = _upAfter.Value;
            bool punchKept = _punch.Value, pushKept = _push.Value, carryKept = _carry.Value, tagKept = _whenTagged.Value, saveKept = Config.SaveOnConfigSet;
            Config.SaveOnConfigSet = false;                                     // nothing the test sets may reach your settings
            _view.Value = LimpView.StayPut; _flySpeed.Value = 7f; _gravity.Value = 1f; _upAfter.Value = 0f; _punch.Value = false; _push.Value = true; _carry.Value = true; _whenTagged.Value = false;
            if (Limp) GetUp();
            _scale = Size();
            Vector3 home = _camT.position;
            if (!Open(home, 2.2f, out Vector3 spot, out _)) wrong.Add("no open ground for the limp tests");
            else
            {
                yield return TestCopies(wrong, dir, spot);
                yield return TestViews(wrong, dir, spot);
                yield return TestGravity(wrong, dir, spot);
                yield return TestPunches(wrong, dir, spot);
            }
            if (Limp) GetUp();
            _fakeOn = false; _testSticks = null; _testFast = 0f; _kick = null; _knockedUntil = 0f;
            _view.Value = viewKept; _flySpeed.Value = speedKept; _gravity.Value = gravityKept; _punchFar.Value = farKept; _punchThen.Value = thenKept; _upAfter.Value = afterKept;
            _punch.Value = punchKept; _push.Value = pushKept; _carry.Value = carryKept; _whenTagged.Value = tagKept;
            Config.SaveOnConfigSet = saveKept;
            Put(home);
            yield return new WaitForSeconds(0.3f);
        }

        private bool AsBefore(RigidbodyConstraints locks, bool pull, out string what)
        {
            Rigidbody rb = _player.playerRigidBody;
            what = (rb.constraints != locks ? "locks " : "") + (GTPlayerTransform.IgnoreGravityForce != pull ? "gravity " : "") + (rb.isKinematic ? "frozen body " : "") + (_self != null && _self.Shown ? "see-through monkey still there " : "")
                + (_shown.Count != 0 ? "head still shown " : "") + (!_rig.PostTickRunning ? "the game's monkey step is off " : "");
            return what.Length == 0;
        }

        // ------------------------------------------------------------------ copies

        private IEnumerator TestCopies(List<string> wrong, string dir, Vector3 spot)
        {
            Put(spot + Vector3.up * 0.7f);
            yield return new WaitForSeconds(0.4f);
            // What you wear is loaded some time after the start.
            List<MeshRenderer> hats = new List<MeshRenderer>();
            for (int i = 0; i < 50 && hats.Count == 0; i++)
            {
                foreach (MeshRenderer m in _player.CosmeticsHeadTarget.GetComponentsInChildren<MeshRenderer>(false)) if (m.enabled && m.bounds.size.magnitude < 1.6f && m.GetComponent<MeshFilter>() != null) hats.Add(m);
                if (hats.Count == 0) yield return new WaitForSeconds(0.5f);
            }
            System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
            Vector3 mirrorAt = spot + new Vector3(1.6f, 0f, 0f);
            GameObject side = new GameObject("MonkeyRagdoll test side"), glass = new GameObject("MonkeyRagdoll test mirror");
            side.transform.position = glass.transform.position = mirrorAt;
            glass.transform.localScale = new Vector3(-1f, 1f, 1f);
            MonkeyCopy copy = MonkeyCopy.Make(_rig, false, side.transform, Note);
            float first = (float)watch.Elapsed.TotalMilliseconds; watch.Restart();
            MonkeyCopy twin = copy != null ? MonkeyCopy.Make(_rig, false, glass.transform, Note) : null;
            float second = (float)watch.Elapsed.TotalMilliseconds;
            if (copy == null || twin == null) { wrong.Add("no copy of the monkey could be made"); Destroy(side); Destroy(glass); yield break; }
            GorillaIK ik = _rig.GetComponent<GorillaIK>();
            Vector3 beside = new Vector3(1f, 0f, 0f);
            float[] fingers = { 0f, 1f, 0f, 1f, 0f, 1f };
            float hands = 0f, flip = 0f, hatOff = 0f, hatFlip = 0f; int hatsSeen = 0;
            for (int i = 0; i < 20; i++)
            {
                yield return new WaitForEndOfFrame();
                copy.Pose(_rigT.position + beside, _rigT.rotation, _headT.position + beside, _headT.rotation, _leftT.position + beside, _leftT.rotation, _rightT.position + beside, _rightT.rotation, Size(), fingers);
                twin.Like(copy);
                hands = Mathf.Max(hands, Vector3.Distance(copy.LeftHand - beside, ik.leftHand.position), Vector3.Distance(copy.RightHand - beside, ik.rightHand.position));
                hands = Mathf.Max(hands, Vector3.Distance(copy.HeadAt - beside, ik.headBone.position));
                foreach (MeshRenderer hat in hats)
                    foreach (MeshRenderer on in side.GetComponentsInChildren<MeshRenderer>())
                    {
                        if (on.name != "worn " + hat.name) continue;
                        hatsSeen++; hatOff = Mathf.Max(hatOff, Vector3.Distance(on.bounds.center - beside, hat.bounds.center), (on.bounds.size - hat.bounds.size).magnitude);
                        Vector3 c = on.bounds.center - mirrorAt; c.x = -c.x; float best = 99f;
                        foreach (MeshRenderer too in glass.GetComponentsInChildren<MeshRenderer>()) if (too.name == on.name) best = Mathf.Min(best, Vector3.Distance(too.bounds.center - mirrorAt, c));
                        hatFlip = Mathf.Max(hatFlip, best);
                    }
                Vector3 l = copy.LeftHand - mirrorAt, r = copy.RightHand - mirrorAt;
                l.x = -l.x; r.x = -r.x;
                flip = Mathf.Max(flip, Vector3.Distance(twin.LeftHand - mirrorAt, l), Vector3.Distance(twin.RightHand - mirrorAt, r));
            }
            string alive = copy.Alive ?? twin.Alive;
            bool fur = copy.Root.GetComponentInChildren<SkinnedMeshRenderer>().sharedMaterial == _rig.mainSkin.sharedMaterial;
            Note("copies: made in " + first.ToString("0") + " ms, the next in " + second.ToString("0") + " ms; hands and head up to " + (hands * 100f).ToString("0.0") + " cm from the monkey's own, mirrored hands " + (flip * 100f).ToString("0.0") + " cm off, " + copy.Drawn + " parts drawn, hat pieces " + copy.Hats + " of " + hats.Count + ", up to " + (hatOff * 100f).ToString("0.0") + " cm off, mirrored " + (hatFlip * 100f).ToString("0.0") + " cm, same fur " + fur + ", alive on it: " + (alive ?? "nothing"));
            if (hands > 0.03f) wrong.Add("the copy's hands are not where the monkey's are (" + hands.ToString("0.00") + " m)");
            if (flip > 0.005f) wrong.Add("the mirrored copy is not a mirror image (" + flip.ToString("0.00") + " m)");
            if (alive != null) wrong.Add("something of the game is still alive on a copy (" + alive + ")");
            if (!fur) wrong.Add("the copy has another fur");
            Shot(dir, "copy-front", mirrorAt + Vector3.up * 0.6f, new Vector3(0f, 0.3f, 2.4f));
            Shot(dir, "copy-back", mirrorAt + Vector3.up * 0.6f, new Vector3(0f, 0.3f, -2.4f));
            copy.Colour(new Color(0.1f, 0.8f, 0.2f), 1f);
            copy.ShowHead(false);
            Shot(dir, "copy-green-no-head", mirrorAt + Vector3.up * 0.6f, new Vector3(0f, 0.3f, 2.4f));
            if (hats.Count == 0) Note("nothing on your head: the hat on the copies is not tested");
            else if (copy.Hats != hats.Count || hatsSeen == 0 || hatOff > 0.03f || hatFlip > 0.01f) wrong.Add("your hat is not on the copy's head as it is on yours");
            if (_rig.mainSkin.sharedMaterial == copy.Root.GetComponentInChildren<SkinnedMeshRenderer>().sharedMaterial) wrong.Add("colouring a copy colours your own monkey");
            copy.Show(false);
            if (copy.Shown) wrong.Add("a copy cannot be hidden");
            copy.Destroy(); twin.Destroy();
            Destroy(side); Destroy(glass);
        }

        // ------------------------------------------------------------------ views

        private IEnumerator Down(LimpView view, Vector3 spot, Vector3 kick, bool stiff = false)
        {
            if (Limp) GetUp();
            Put(spot + Vector3.up * 0.7f);
            _view.Value = view;
            yield return new WaitForSeconds(0.35f);
            _kick = kick;
            GoLimp(stiff);
            _kick = null;
        }

        private IEnumerator TestViews(List<string> wrong, string dir, Vector3 spot)
        {
            Rigidbody prb = _player.playerRigidBody;
            RigidbodyConstraints locks = prb.constraints; bool pull = GTPlayerTransform.IgnoreGravityForce;
            Vector3 kick = new Vector3(1.5f, 1f, 0f);
            string left;

            // ---- you stay put
            yield return Down(LimpView.StayPut, spot, kick);
            Vector3 cam = _camT.position; float most = 0f;
            for (float t = 0f; t < 1.2f; t += Time.deltaTime) { yield return new WaitForEndOfFrame(); most = Mathf.Max(most, Vector3.Distance(cam, _camT.position)); }
            Note("stay put: moved " + most.ToString("0.000") + " m, limp " + Limp);
            if (!Limp || most > 0.03f || ViewMoves || (_self != null && _self.Shown)) wrong.Add("staying put while down is not as it was");
            GetUp(); yield return new WaitForEndOfFrame();
            if (!AsBefore(locks, pull, out left)) wrong.Add("after staying put: " + left);

            // ---- you walk around: thrown up and sideways like a jump, you move and come down again, the body stays
            yield return Down(LimpView.WalkAround, spot, kick);
            yield return new WaitForSeconds(1.2f);
            Vector3 body = Middle(); cam = _camT.position;
            bool moves = ViewMoves, free = prb.constraints == locks;
            Fresh(prb, new Vector3(-1.5f, 3f, 0f));
            float top = 0f, off = 0f, near = 0f, sent = 0f;
            for (float t = 0f; t < 1.2f && Limp; t += Time.deltaTime)
            {
                yield return new WaitForEndOfFrame();
                top = Mathf.Max(top, _camT.position.y - cam.y);
                off = Mathf.Max(off, Vector3.Distance(_rigT.position, _go[Torso].transform.position));
                sent = Mathf.Max(sent, Vector3.Distance(_rig.syncPos, _rigT.position));
                if (_self != null && _self.Root != null) near = Mathf.Max(near, Vector3.Distance(_self.Root.position, _camT.position));
                if (t > 0.3f && t < 0.3f + Time.deltaTime * 1.5f) Shot(dir, "walk-you", _camT.position + Vector3.down * 0.2f, new Vector3(0.6f, 0.4f, 1.6f));
            }
            float went = Vector3.ProjectOnPlane(_camT.position - cam, Vector3.up).magnitude, slid = Limp ? Vector3.Distance(Middle(), body) : 99f;
            Shot(dir, "walk-body", body, new Vector3(1.4f, 0.8f, 1.4f));
            Note("walk around: free " + (moves && free) + ", went " + went.ToString("0.00") + " m and up " + top.ToString("0.00") + " m, came down to " + (_camT.position.y - cam.y).ToString("0.00") + " m; the body moved " + slid.ToString("0.00") + " m, shown " + off.ToString("0.000") + " m off it, sent " + sent.ToString("0.000") + " m off that; see-through monkey " + (_self != null && _self.Shown) + ", up to " + near.ToString("0.00") + " m from your eyes");
            if (!moves || !free || went < 0.5f || top < 0.2f) wrong.Add("walking around while down does not move you");
            if (_camT.position.y - cam.y > top * 0.6f + 0.05f) wrong.Add("walking around while down has no gravity");
            if (slid > 0.3f || off > 0.003f || sent > 0.003f) wrong.Add("the limp body does not stay on its own while you walk around");
            if (_self == null || !_self.Shown || near > 1f * _scale) wrong.Add("your see-through monkey is not where you are");
            if (HoldTag()) wrong.Add("own tags are not held back while walking around");
            body = Limp ? Middle() : body;
            GetUp(); yield return new WaitForEndOfFrame();
            float to = Vector3.Distance(_camT.position, body);
            if (to > 1.1f * _scale) wrong.Add("getting up after walking around did not take you to the body (" + to.ToString("0.0") + " m)");
            if (!AsBefore(locks, pull, out left)) wrong.Add("after walking around: " + left);

            // ---- you fly
            yield return Down(LimpView.Fly, spot, kick);
            yield return new WaitForSeconds(0.3f);
            cam = _camT.position;
            _testSticks = new Vector3(0f, 0f, 1f);
            yield return new WaitForSeconds(0.6f);
            float up = _camT.position.y - cam.y;
            _testSticks = Vector3.zero;
            yield return new WaitForSeconds(0.8f);
            yield return new WaitForEndOfFrame();
            Vector3 hover = _camT.position; float drift = 0f;
            for (float t = 0f; t < 0.7f; t += Time.deltaTime) { yield return new WaitForEndOfFrame(); drift = Mathf.Max(drift, Vector3.Distance(hover, _camT.position)); }
            Vector3 ahead = Vector3.ProjectOnPlane(_camT.forward, Vector3.up).normalized;
            Shot(dir, "fly-you", _camT.position + Vector3.down * 0.2f, new Vector3(0.6f, 0.4f, 1.6f));
            _testSticks = new Vector3(0f, 1f, 0f);
            yield return new WaitForSeconds(0.25f);
            float along = Vector3.Dot(_camT.position - hover, ahead);
            _testSticks = Vector3.zero;
            Note("fly: up " + up.ToString("0.00") + " m in 0.6 s, standing still moved " + (drift * 1000f).ToString("0.0") + " mm, ahead " + along.ToString("0.00") + " m in 0.25 s, limp " + Limp);
            if (!Limp || up < 1.5f) wrong.Add("flying while down does not climb (" + up.ToString("0.0") + " m)");
            if (drift > 0.01f) wrong.Add("flying with the sticks at rest does not stand still (" + drift.ToString("0.000") + " m)");
            if (along < 0.4f) wrong.Add("flying ahead does not work");
            GetUp(); _testSticks = null; yield return new WaitForEndOfFrame();
            if (!AsBefore(locks, pull, out left)) wrong.Add("after flying: " + left);

            // ---- you ride along, limp and stiff: eyes at the head, upright, never in the ground, no jump at the end
            for (int k = 0; k < 2; k++)
            {
                yield return Down(LimpView.RideAlong, spot, new Vector3(3f, 3f, 0f), k == 1);
                string name = k == 0 ? "ride along" : "ride along, stiff";
                Quaternion turn = _player.transform.rotation;
                float worst = 0f, end = 0f, tilt = 0f, step = 0f; int inWall = 0; Vector3 was = Vector3.zero;
                yield return null;
                for (float t = 0f; t < 3f && Limp; t += Time.deltaTime)
                {
                    yield return new WaitForEndOfFrame();
                    if (!Limp) break;
                    Vector3 head = _go[Head].transform.position + _go[Head].transform.rotation * _headCentre;
                    float d = Vector3.Distance(head, _camT.position);
                    worst = Mathf.Max(worst, d); end = d;
                    tilt = Mathf.Max(tilt, Quaternion.Angle(turn, _player.transform.rotation));
                    if (t > 0f) step = Mathf.Max(step, Vector3.Distance(was, _camT.position) / Mathf.Max(Time.deltaTime, 0.001f));
                    was = _camT.position;
                    if (Physics.CheckSphere(_camT.position, 0.07f * _scale, _ground, QueryTriggerInteraction.Ignore)) inWall++;
                }
                Note(name + ": eyes up to " + worst.ToString("0.00") + " m from the head on the way, " + end.ToString("0.000") + " m at rest, turned " + tilt.ToString("0.0") + " deg, fastest " + step.ToString("0.0") + " m/s, in a wall " + inWall + " frames, limp " + Limp + ", head hidden " + (_shown.Count == 0));
                if (!Limp) { wrong.Add(name + ": got up by itself"); continue; }
                if (end > 0.14f) wrong.Add(name + ": the eyes are not at the head (" + end.ToString("0.00") + " m)");
                if (worst > 0.5f) wrong.Add(name + ": the eyes lose the head (" + worst.ToString("0.00") + " m)");
                if (tilt > 0.5f) wrong.Add(name + " turns you");
                if (inWall > 0) wrong.Add(name + ": the eyes were in a wall or the ground");
                if (_shown.Count != 0) wrong.Add(name + ": your own head is in the way");
                cam = _camT.position;
                GetUp();
                float jump = Vector3.Distance(cam, _camT.position), next = 0f; was = _camT.position; float stepsAt = Time.fixedTime; string rose = ""; int rises = 0;
                // Two physics steps can fall into one short frame: the speed is measured over whichever of the two took longer.
                float roseTo = _camT.position.y, upFor = 0f;
                for (float t = 0f; t < 1.2f; t += Time.deltaTime) { yield return new WaitForEndOfFrame(); int f = Mathf.RoundToInt(t / 0.08f); if (_camT.position.y > roseTo + 0.002f) { roseTo = _camT.position.y; upFor = t; } next = Mathf.Max(next, Vector3.Distance(was, _camT.position) / Mathf.Max(Time.deltaTime, Time.fixedTime - stepsAt, 0.001f)); if (f >= rises) { rises = f + 1; rose += " " + ((_camT.position.y - cam.y) * 100f).ToString("0") + "/" + _player.playerRigidBody.linearVelocity.y.ToString("0.0"); } was = _camT.position; stepsAt = Time.fixedTime; }
                Note(name + ", getting up: jumped " + jump.ToString("0.000") + " m, then at most " + next.ToString("0.0") + " m/s; eyes rose " + ((roseTo - cam.y) * 100f).ToString("0") + " cm in " + upFor.ToString("0.00") + " s (every 0.08 s, cm/speed:" + rose + ")");
                if (jump > 0.02f || next > 6f) wrong.Add(name + ": getting up jumps");
                if (!AsBefore(locks, pull, out left)) wrong.Add("after " + name + ": " + left);
            }

            // ---- changed while down
            yield return Down(LimpView.StayPut, spot, kick);
            LimpView[] order = { LimpView.Fly, LimpView.WalkAround, LimpView.RideAlong, LimpView.Fly, LimpView.StayPut };
            string bad = "";
            foreach (LimpView v in order)
            {
                yield return new WaitForSeconds(0.3f);
                _view.Value = v;
                yield return new WaitForSeconds(0.3f);
                yield return new WaitForEndOfFrame();
                bool roams = v == LimpView.Fly || v == LimpView.WalkAround;
                if (!Limp || _viewNow != v || ViewMoves != roams || GTPlayerTransform.IgnoreGravityForce != (v == LimpView.Fly || pull) || (prb.constraints == RigidbodyConstraints.FreezeAll) == roams || (_self != null && _self.Shown) != roams || (_shown.Count == 0) != (v == LimpView.RideAlong)) bad += v + " ";
            }
            Note("views changed while down: " + (bad.Length == 0 ? "all right" : "wrong at " + bad));
            if (bad.Length > 0) wrong.Add("changing the view while down goes wrong at " + bad);
            GetUp(); yield return new WaitForEndOfFrame();
            if (!AsBefore(locks, pull, out left)) wrong.Add("after changing views: " + left);
            _view.Value = LimpView.StayPut;
        }

        // ------------------------------------------------------------------ gravity

        private IEnumerator TestGravity(List<string> wrong, string dir, Vector3 spot)
        {
            _gravity.Value = 0f;
            yield return Down(LimpView.StayPut, spot, new Vector3(0.6f, 0f, 0f));
            yield return new WaitForSeconds(0.2f);
            float y = Middle().y, fast = _rb[Torso].linearVelocity.magnitude;
            yield return new WaitForSeconds(1.5f);
            float sank = y - Middle().y, slow = _rb[Torso].linearVelocity.magnitude;
            _gravity.Value = 3f;
            yield return new WaitForFixedUpdate();
            float v0 = _rb[Torso].linearVelocity.y; int steps = 5;
            for (int i = 0; i < steps; i++) yield return new WaitForFixedUpdate();
            float pull = (v0 - _rb[Torso].linearVelocity.y) / (steps * Time.fixedDeltaTime);
            Note("gravity 0: sank " + sank.ToString("0.00") + " m in 1.5 s, drifting at " + fast.ToString("0.00") + " then " + slow.ToString("0.00") + " m/s; set to 3 while down: falls with " + pull.ToString("0.0") + " m/s2 (29.4 would be right)");
            if (Mathf.Abs(sank) > 0.1f + fast * 1.5f) wrong.Add("the body does not float without gravity");
            if (slow > fast * 0.9f + 0.05f) wrong.Add("a floating body never slows down");
            if (pull < 20f || pull > 36f) wrong.Add("three times the gravity is not three times (" + pull.ToString("0.0") + ")");

            // Heavy, and still carried in a hand.
            yield return new WaitForSeconds(0.8f);
            _fake = Person(Middle() + Vector3.up * 3f, 0f, Middle() + new Vector3(0f, 3.5f, 0f)); _fakeOn = true;
            yield return Carry(wrong, dir, Torso, "three times as heavy, by the body");
            _fakeOn = false; _gravity.Value = 1f;
            GetUp();
            yield return new WaitForEndOfFrame();
        }

        // ------------------------------------------------------------------ punches

        // A made-up player beside you swings a hand at your body.
        private IEnumerator Swing(float speed, Vector3 side)
        {
            Vector3 mid = Limp ? Middle() : _rigT.position + _rigT.rotation * (BodyMid * _scale), from = mid + side * (0.95f * _scale), body = mid + side * (1.35f * _scale);
            int before = _punches;
            _fakeOn = true;
            for (float t = -0.3f; t < 0.95f * _scale / speed + 0.1f && _punches == before; t += Time.deltaTime)
            {
                _fake = Person(Vector3.Lerp(from, mid, Mathf.Clamp01(t * speed / (0.95f * _scale))), 0f, body);
                _fake.Right = body + side * 0.3f;
                yield return null;
            }
        }

        private IEnumerator TestPunches(List<string> wrong, string dir, Vector3 spot)
        {
            Rigidbody prb = _player.playerRigidBody;
            RigidbodyConstraints locks = prb.constraints; bool pull = GTPlayerTransform.IgnoreGravityForce;
            Vector3 side = Vector3.right, stand = spot + Vector3.up * 0.7f;
            string left;
            float[] fars = { 1f, 10f, 1000f, 1000000f };
            _punch.Value = false;
            Put(stand); yield return new WaitForSeconds(0.4f);
            int none = _punches;
            yield return Swing(5f, side);
            bool offCounts = _punches != none || Limp;
            _punch.Value = true; _punchFar.Value = 10f; _punchThen.Value = PunchDoes.GoLimp;
            yield return Swing(1f, side);
            bool slowCounts = _punches != none || Limp;
            Note("punches: counted while off " + offCounts + ", a slow touch counted " + slowCounts);
            if (offCounts) wrong.Add("punches count while they are switched off");
            if (slowCounts) wrong.Add("a slow touch counts as a punch");
            if (Limp) GetUp();

            foreach (PunchDoes then in new[] { PunchDoes.GoLimp, PunchDoes.GoStiff, PunchDoes.StayUp })
                foreach (float far in fars)
                {
                    string name = "punch of " + far.ToString("0") + " m, " + then;
                    if (Limp) GetUp();
                    _fakeOn = false; _punchThen.Value = then; _punchFar.Value = far;
                    Put(stand);
                    yield return new WaitForSeconds(0.7f);
                    Vector3 hitAt = _camT.position; int before = _punches, caught = _caught, joined = _rejoined;
                    yield return Swing(4f, side);
                    if (_punches == before) { wrong.Add(name + ": did not count"); continue; }
                    float v = _punchSpeed.magnitude, low = PunchMath.SpeedFor(far * 0.59f), high = PunchMath.SpeedFor(far * 1.41f);
                    if (then == PunchDoes.StayUp) { low = Mathf.Min(low, PunchMath.SpeedFor(StandingMost)); high = Mathf.Min(high, PunchMath.SpeedFor(StandingMost)); }
                    if (v < low - 0.1f || v > high + 0.1f || _punchSpeed.x > 0f || _punchSpeed.y <= 0f) wrong.Add(name + ": sent off wrongly, " + _punchSpeed.ToString("0.0"));
                    if (then == PunchDoes.StayUp)
                    {
                        yield return new WaitForFixedUpdate(); yield return new WaitForEndOfFrame();
                        float got = prb.linearVelocity.magnitude;
                        yield return new WaitForSeconds(0.12f);
                        float went = Vector3.Distance(_camT.position, hitAt);
                        Note(name + ": " + v.ToString("0.0") + " m/s, you go at " + got.ToString("0.0") + " m/s, " + went.ToString("0.00") + " m after a moment, limp " + Limp + ", own tags held " + !HoldTag());
                        if (Limp) wrong.Add(name + ": you fell");
                        if (got > PunchMath.SpeedFor(StandingMost) + 1.5f || went < Mathf.Min(0.02f * v, 0.05f)) wrong.Add(name + ": not knocked back right (" + got.ToString("0.0") + " m/s)");
                        if (HoldTag()) wrong.Add(name + ": own tags are not held back");
                        continue;
                    }
                    if (!Limp || _stiff != (then == PunchDoes.GoStiff)) { wrong.Add(name + ": you did not go down that way"); continue; }
                    Vector3 from = Middle(); float most = 0f, out_ = 0f, stretch = 0f, time = 0f; bool garbage = false, frozen = false;
                    float wait = far > 100f ? 9f : 2.6f;
                    while (Limp && time < wait)
                    {
                        yield return new WaitForEndOfFrame();
                        time += Time.deltaTime;
                        if (!Limp || _go[Torso] == null) break;
                        Vector3 p = _rigT.position, l = _leftT.localPosition, r = _rightT.localPosition;
                        if (!Sound(p) || !Sound(l) || !Sound(r) || !Sound(_go[Torso].transform.position)) { garbage = true; break; }
                        most = Mathf.Max(most, Vector3.Distance(_go[Torso].transform.position, from));
                        out_ = Mathf.Max(out_, Mathf.Abs(p.x), Mathf.Abs(p.y), Mathf.Abs(p.z));
                        stretch = Mathf.Max(stretch, l.magnitude, r.magnitude);
                        frozen |= prb.isKinematic;
                        if (far == 10f && time > 0.35f && time < 0.35f + Time.deltaTime) Shot(dir, "punch-" + then, Middle(), new Vector3(0f, 1f, 3f));
                    }
                    bool over = !Limp;
                    yield return new WaitForEndOfFrame();
                    float back = Vector3.Distance(_camT.position, hitAt);
                    Note(name + ": " + v.ToString("0.0") + " m/s, " + (over ? "over after " + time.ToString("0.0") + " s, back " + back.ToString("0.00") + " m from where you were hit" : "lies " + Vector3.Distance(Middle(), from).ToString("0.0") + " m away") + ", furthest " + most.ToString("0") + " m, sent places up to " + out_.ToString("0") + " m, hands up to " + stretch.ToString("0.00") + " m from the monkey, stopped from going through something " + (_caught - caught) + "x, parts put back on " + (_rejoined - joined) + "x");
                    if (garbage) wrong.Add(name + ": a place is not a number");
                    if (frozen) wrong.Add(name + ": your own body was frozen");
                    if (out_ > MostPlace + 0.5f) wrong.Add(name + ": a place was shown that cannot be sent (" + out_.ToString("0") + " m)");
                    if (stretch > 1.9f * _scale) wrong.Add(name + ": the arms came off (" + stretch.ToString("0.0") + " m)");
                    if (over && back > 1.5f * _scale) wrong.Add(name + ": you did not come back to where you were hit (" + back.ToString("0.0") + " m)");
                    if (over && far <= 10f) wrong.Add(name + ": was over by itself");
                    if (!over && far == 10f && (most < 2f || most > 25f)) Note(name + ": went " + most.ToString("0.0") + " m; look whether something stood in the way");
                    if (!over) GetUp();
                    yield return new WaitForSeconds(0.2f);
                    if (!AsBefore(locks, pull, out left)) wrong.Add("after " + name + ": " + left);
                }

            // ---- already down: it goes on again; and a hand that takes hold still carries
            Put(stand); _fakeOn = false; _punchThen.Value = PunchDoes.GoLimp; _punchFar.Value = 4f;
            yield return Down(LimpView.StayPut, spot, Vector3.zero);
            yield return new WaitForSeconds(1.5f);
            Vector3 lay = Middle(); int count = _punches;
            yield return Swing(5f, side);
            yield return new WaitForSeconds(1.5f);
            float moved = Vector3.Distance(lay, Middle());
            Note("punched while down: counted " + (_punches - count) + "x, moved " + moved.ToString("0.0") + " m, at " + _punchSpeed.magnitude.ToString("0.0") + " m/s");
            if (_punches != count + 1 || moved < 1f) wrong.Add("a punch does not knock the limp body on");
            yield return Carry(wrong, dir, Torso, "with punches on, by the body");
            _fakeOn = false; _punch.Value = false;
            GetUp();
            yield return new WaitForEndOfFrame();
            if (!AsBefore(locks, pull, out left)) wrong.Add("after the punches: " + left);
        }
    }
}
