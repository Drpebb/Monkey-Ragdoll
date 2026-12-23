// The self-test of the emote wheel and the studio: fake buttons, a fake stick, and hands moved by the test.

using System;
using System.Collections;
using System.Collections.Generic;
using GorillaLocomotion;
using UnityEngine;

namespace MonkeyRagdoll
{
    public sealed partial class Plugin
    {
        private IEnumerator TestStudio(List<string> wrong, string dir)
        {
            // Everything the test changes is put back at the end, also the owner's wheel (SaveWheel writes nothing during a test).
            List<string[]> pages = new List<string[]>();
            foreach (string[] p in _wheel) pages.Add((string[])p.Clone());
            List<Combo>[] binds = (List<Combo>[])_binds.Clone();
            WheelSide side = _wheelHand.Value;
            bool first = _wheelFirst;
            try
            {
                _wheelFirst = false;
                for (int a = 0; a < Acts; a++) _binds[a] = new List<Combo>();
                _binds[(int)Act.Wheel] = Parse("LeftY ; F7", false);
                _binds[(int)Act.Flip] = Parse("RightA+RightTrigger", false);
                _binds[(int)Act.Menu] = Parse("RightA+LeftX", false);
                Rewatch();
                _fakeDown = new HashSet<int>(); _fakeWheelStick = Vector2.zero; _fakeWheelClick = false; _fakeWorn = true; _fakeUpright = false;
                yield return TestWheel(wrong, dir);
                yield return TestRoom(wrong, dir);
            }
            finally
            {
                if (StudioOn) StudioDrop("the test is over");
                CloseWheel();
                _fakeDown = null; _fakeWheelStick = null; _fakeWheelClick = null; _fakeWorn = null; _fakeUpright = null; _fakeLive = null;
                for (int a = 0; a < Acts; a++) _binds[a] = binds[a];
                Rewatch();
                _wheel.Clear(); _wheel.AddRange(pages);
                _wheelFirst = first;
                _wheelHand.Value = side;
            }
        }

        private static WaitForSecondsRealtime Secs(float s) { return new WaitForSecondsRealtime(s); }

        // ------------------------------------------------------------------ the wheel

        private IEnumerator TestWheel(List<string> wrong, string dir)
        {
            const int A = 0, X = 2, Y = 3, Trigger = 7;
            Emote emote = EmoteBook.All.Count > 0 ? EmoteBook.All[0] : null;
            _wheel.Clear();
            _wheel.Add((string[])WheelMoves.Clone());                                                // 3 = spaz
            _wheel.Add(new[] { emote?.Id, "no-such-emote", null, null, null, null, null, null });

            foreach (WheelSide hand in new[] { WheelSide.Right, WheelSide.Left })
            {
                _wheelHand.Value = hand;
                _fakeDown.Add(Y);
                float asked = Time.unscaledTime; while (!WheelOpen && Time.unscaledTime - asked < _hold.Value + 0.5f) yield return null;
                float open = Time.unscaledTime; while (WheelOpen && !_wheelDrawn && Time.unscaledTime - open < 2f) yield return null;
                float took = Time.unscaledTime - open;
                Note("wheel: picture " + (took * 1000f).ToString("0") + " ms after it opened");
                if (took > 0.15f) wrong.Add("the wheel's picture comes late (" + took.ToString("0.00") + " s)");
                yield return Secs(0.25f);
                yield return new WaitForEndOfFrame();
                if (!WheelOpen) { wrong.Add("the wheel does not open"); _fakeDown.Clear(); yield break; }
                if (!_wheelStick.On) wrong.Add("the stick still turns you while the wheel is open");
                Transform real = hand == WheelSide.Left ? _player.LeftHandRef.controllerTransform : _player.RightHandRef.controllerTransform, face = _wheelFace?.Transform;
                // Without a headset the game keeps both controllers straight under your eyes. Looked at there first, then held out in front.
                if (face != null)
                {
                    float under = Vector3.Angle(face.forward, face.position - _camT.position);
                    Note("wheel straight under your eyes: " + under.ToString("0.0") + " deg off them");
                    if (under > 2f) wrong.Add("the wheel under your eyes does not face you");
                    real.position = _camT.position + _camT.rotation * new Vector3(hand == WheelSide.Left ? -0.22f : 0.22f, -0.30f, 0.38f) * _player.scale;
                    WheelPlace(0f);
                }
                if (face == null) wrong.Add("the wheel is not drawn");
                else
                {
                    float off = Vector3.Distance(face.position, real.position + Vector3.up * WheelAbove * _player.scale), turned = Vector3.Angle(face.forward, face.position - _camT.position);
                    Vector3 from = Quaternion.Inverse(_camT.rotation) * (real.position - _camT.position);
                    Note("wheel at the " + hand + " hand (held at " + from.ToString("0.00") + " from your eyes): " + (off * 100f).ToString("0.0") + " cm off its place, " + turned.ToString("0.0") + " deg off your eyes, " + _wheelFace.WidthM.ToString("0.00") + " m wide, picture: " + (_wheelDrawn ? "yes" : "none yet"));
                    if (off > 0.02f || turned > 2f || Mathf.Abs(_wheelFace.WidthM - WheelWide * _player.scale) > 0.01f) wrong.Add("the wheel hangs in the wrong place (" + hand + ")");
                    if (!_wheelDrawn) wrong.Add("the wheel has no picture");
                }
                string got = "";
                for (int i = 0; i < 8; i++)
                {
                    float a = i * 45f * Mathf.Deg2Rad;
                    _fakeWheelStick = new Vector2(Mathf.Sin(a), Mathf.Cos(a)) * 0.9f;
                    yield return null; yield return null;
                    got += _wheelPick;
                    if (i == 1 && face != null) { yield return Secs(0.2f); Shot(dir, "wheel-" + hand, face.position, _camT.position - face.position); }
                }
                if (got != "01234567") wrong.Add("the stick picks the wrong slots (" + got + ")");
                _fakeWheelStick = Vector2.zero;
                yield return Secs(PickKept + 0.05f);
                _fakeDown.Remove(Y);
                yield return null; yield return null; yield return null;
                if (WheelOpen || _spaz || Flipping || Playing != null) wrong.Add("letting go with the stick at rest did something");
                if (_wheelStick.On) wrong.Add("the stick does not turn you again after the wheel closed");
            }

            // Pick and let go: a move, and the same again.
            for (int round = 0; round < 2; round++)
            {
                _fakeDown.Add(Y);
                yield return Secs(_hold.Value + 0.1f);
                float a = 3 * 45f * Mathf.Deg2Rad;
                _fakeWheelStick = new Vector2(Mathf.Sin(a), Mathf.Cos(a));
                yield return null; yield return null;
                _fakeWheelStick = Vector2.zero;                                                      // stick first, button right after: still meant
                yield return null;
                _fakeDown.Remove(Y);
                yield return null; yield return null; yield return null;
                if (_spaz != (round == 0)) wrong.Add("the wheel does not switch the spaz " + (round == 0 ? "on" : "off again"));
            }
            SetSpaz(false);

            // The next page with a click, one page for one click however long it is held; an emote; the same emote again stops it.
            for (int round = 0; round < 2; round++)
            {
                _fakeDown.Add(Y);
                yield return Secs(_hold.Value + 0.1f);
                _fakeWheelClick = true;
                yield return null; yield return null; yield return null; yield return null;
                _fakeWheelClick = false;
                yield return null;
                if (_wheelPage != 1) wrong.Add("a click of the stick went to page " + (_wheelPage + 1) + " instead of 2");
                if (WheelId(1, 1) != null || _wheel[1][1] != "no-such-emote") wrong.Add("an emote that is gone does not show as an empty slot, or was thrown away");
                _fakeWheelStick = Vector2.up;
                yield return null; yield return null;
                if (_wheelPick != 0) wrong.Add("the stick picks nothing on page 2");
                _fakeDown.Remove(Y);
                yield return null; yield return null;
                _fakeWheelStick = Vector2.zero;
                yield return Secs(0.2f);
                if (emote == null) { Note("no emotes in the book: playing one from the wheel was not tested"); break; }
                if ((Playing == emote) != (round == 0)) wrong.Add(round == 0 ? "the wheel does not play the emote" : "picking the playing emote does not stop it");
            }
            EndStances();

            // X as well: that was meant for Slopalytics' menu.
            _fakeDown.Add(Y);
            yield return Secs(_hold.Value + 0.1f);
            _fakeWheelStick = Vector2.up;
            yield return null; yield return null;
            _fakeDown.Add(X);
            yield return null; yield return null;
            if (WheelOpen) wrong.Add("the wheel stays open when X is pressed too");
            _fakeDown.Remove(X);
            yield return Secs(_hold.Value + 0.2f);
            if (WheelOpen) wrong.Add("the wheel comes back while Y is still held");
            if (Flipping || _spaz || Playing != null) wrong.Add("the wheel played something although X was pressed");
            _fakeDown.Clear(); _fakeWheelStick = Vector2.zero;
            yield return Secs(0.1f);

            // Other binds rest while it is open, and what is held then stays without effect until it was let go.
            _fakeDown.Add(Y);
            yield return Secs(_hold.Value + 0.1f);
            _fakeDown.Add(A); _fakeDown.Add(Trigger);
            yield return Secs(_hold.Value + 0.15f);
            bool flew = Flipping;
            _fakeDown.Remove(Y);
            yield return Secs(_hold.Value + 0.15f);
            if (flew || Flipping) wrong.Add("another bind fired while the wheel was open");
            _fakeDown.Clear();
            yield return Secs(0.1f);
            Note("wheel done");
        }

        // ------------------------------------------------------------------ the studio

        private IEnumerator TestRoom(List<string> wrong, string dir)
        {
            const int A = 0, X = 2, Grip = 4, Look = 6;
            Rigidbody prb = _player.playerRigidBody;
            for (float t = 0f; t < 4f && prb.linearVelocity.magnitude > 0.02f; t += 0.1f) yield return Secs(0.1f);
            yield return new WaitForEndOfFrame();
            Vector3 home = _camT.position, sat = _rigT.position;
            float yaw = StudioMath.Yaw(_camT.rotation);
            RigidbodyConstraints locks = prb.constraints;
            float began = Time.realtimeSinceStartup;
            EnterStudio();
            Note("studio opened in " + ((Time.realtimeSinceStartup - began) * 1000f).ToString("0") + " ms");
            if (!StudioOn) { wrong.Add("the studio does not open: " + _bindNote); yield break; }
            yield return Secs(1.2f);
            yield return new WaitForEndOfFrame();

            // You float there; your monkey sits at home.
            if (!StudioHolds || prb.constraints != RigidbodyConstraints.FreezeAll || prb.isKinematic) wrong.Add("you are not held in the studio the way it should be");
            if (HoldTag()) wrong.Add("own tags are not held back in the studio");
            if (_rig.PostTickRunning) wrong.Add("the monkey still follows you in the studio");
            if (Physics.CheckSphere(_camT.position, 1.2f, _player.locomotionEnabledLayers.value, QueryTriggerInteraction.Ignore)) wrong.Add("there is something to touch although the floor is off");
            float aside = Vector2.Distance(new Vector2(sat.x, sat.z), new Vector2(_rigT.position.x, _rigT.position.z));
            Vector3 mid = _rigT.position + _rigT.rotation * (WholeMid * _sdScale);
            Note("your monkey at home: " + (aside * 100f).ToString("0.0") + " cm aside, its middle " + (mid.y - _sdHomeGround).ToString("0.00") + " m above the ground, " + Vector3.Distance(home, _camT.position).ToString("0") + " m from you");
            if (aside > 0.02f || Mathf.Abs(mid.y - _sdHomeGround - StudioMath.Stand * _sdScale) > 0.03f) wrong.Add("your monkey does not sit where you left it");
            Vector3 hang = _camT.position;
            yield return Secs(1f);
            float drift = Vector3.Distance(hang, _camT.position);
            if (drift > 0.005f) wrong.Add("you drift in the studio (" + (drift * 100f).ToString("0.0") + " cm in a second)");
            Vector3 now = _sdRoom.In(_sdNow.Body + _sdNow.BodyTurn * (StudioMath.Middle * _sdScale));
            if (Mathf.Abs(now.y - StudioMath.Stand) > 0.03f) wrong.Add("you do not float at standing height (" + now.y.ToString("0.00") + " m)");

            // The mirrors.
            if (_sdNoCopies || _sdShown == null || _sdMirrors[3] == null) wrong.Add("no monkeys in the mirrors");
            else yield return TestMirrors(wrong, "live");
            Vector3 ahead = _sdRoom.Root.rotation * Vector3.forward, right = _sdRoom.Root.rotation * Vector3.right;
            Shot(dir, "studio-ahead", _camT.position + ahead * 2f - Vector3.up * 0.2f, -ahead * 2f + Vector3.up * 0.2f);
            Shot(dir, "studio-corner", _camT.position + ahead + right - Vector3.up * 0.2f, -ahead - right + Vector3.up * 0.2f);
            Shot(dir, "studio-above", _sdRoom.Out(new Vector3(0.3f, 0.2f, 0.4f)), _sdRoom.Root.rotation * new Vector3(-1.7f, 2.2f, -1.7f));

            // The left grip and a turn of the hand by 60 degrees: the monkey is turned three times that. It stays, and a click sets it up again.
            float roll = 0f;
            _fakeLive = m => { m.LeftTurn = Quaternion.AngleAxis(roll, ahead) * m.LeftTurn; return m; };
            _fakeDown.Add(Grip);
            yield return null; yield return null;
            while (roll < 60f) { roll = Mathf.Min(60f, roll + Time.unscaledDeltaTime * 90f); yield return null; }
            yield return Secs(0.4f);
            _fakeDown.Remove(Grip);
            yield return Secs(0.3f);
            float tipped = Quaternion.Angle(_sdTiltNow, Quaternion.identity);
            Note("turned with the grip: " + tipped.ToString("0") + " deg, middle " + _sdLast.Mid.y.ToString("0.00") + " m up, needs " + StudioMath.Need(_sdLast).ToString("0.00"));
            if (Mathf.Abs(tipped - 180f) > 12f) wrong.Add("turning the hand by 60 degrees turned the monkey by " + tipped.ToString("0") + " instead of 180");
            if (_sdLast.Mid.y < StudioMath.Need(_sdLast) - 0.005f) wrong.Add("the turned monkey is in the ground");
            Shot(dir, "studio-upside-down", _camT.position + ahead * 2f - Vector3.up * 0.2f, -ahead * 2f + Vector3.up * 0.2f);
            _fakeUpright = true;
            yield return null; yield return null;
            _fakeUpright = false;
            yield return Secs(1f);
            if (Quaternion.Angle(_sdTiltNow, Quaternion.identity) > 2f) wrong.Add("the click does not set the monkey upright");
            // With the trigger as well: the body goes with the look.
            _fakeLive = m => { m.Head = m.BodyTurn * Quaternion.Euler(60f, 0f, 0f); return m; };
            _fakeDown.Add(Grip); _fakeDown.Add(Look);
            yield return Secs(0.6f);
            float leans = Quaternion.Angle(_sdLast.Body, Quaternion.identity), meant = 60f * _lookAmount.Value;
            _fakeDown.Clear(); _fakeLive = null;
            if (Mathf.Abs(leans - meant) > 6f) wrong.Add("the body leans " + leans.ToString("0") + " degrees with your look instead of " + meant.ToString("0"));
            yield return Secs(0.6f);
            _fakeUpright = true; yield return null; yield return null; _fakeUpright = false;

            // The menu's bind is not a press of A or X.
            _fakeDown.Add(A); yield return null; _fakeDown.Add(X); yield return Secs(0.1f); _fakeDown.Clear();
            yield return null; yield return null;
            if (_sdState != StudioState.Ready) wrong.Add("the menu's buttons started a recording");

            // A made-up movement, recorded with A.
            Vector3 L(float t) { return new Vector3(-0.35f, 0.25f + 0.2f * Mathf.Sin(t * 4f), 0.3f); }
            Vector3 R(float t) { return new Vector3(0.35f, 0.25f + 0.2f * Mathf.Cos(t * 3f), 0.3f); }
            _fakeLive = m =>
            {
                float t = _sdState == StudioState.Recording && _sdFrames > 0 ? _sdClock + Mathf.Min(Time.unscaledDeltaTime, 0.25f) : 0f;
                Vector3 c = m.Body + m.BodyTurn * (StudioMath.Middle * _sdScale);
                m.Left = c + m.BodyTurn * L(t) * _sdScale; m.Right = c + m.BodyTurn * R(t) * _sdScale;
                return m;
            };
            yield return Press(A);
            if (_sdState != StudioState.Countdown) { wrong.Add("A does not start the countdown"); yield break; }
            yield return Secs(1f);
            yield return Press(A);
            if (_sdState != StudioState.Ready) wrong.Add("A does not stop the countdown");
            yield return Press(A);
            float asked = Time.realtimeSinceStartup;
            while (_sdState == StudioState.Countdown && Time.realtimeSinceStartup - asked < 5f) yield return null;
            Note("countdown took " + (Time.realtimeSinceStartup - asked).ToString("0.00") + " s");
            if (_sdState != StudioState.Recording) { wrong.Add("it does not record after the countdown"); yield break; }
            asked = Time.realtimeSinceStartup;
            yield return Secs(3f);
            Shot(dir, "studio-recording", _camT.position + ahead * 2f - Vector3.up * 0.2f, -ahead * 2f + Vector3.up * 0.2f);
            yield return Press(A);
            float took = Time.realtimeSinceStartup - asked;
            if (_sdState != StudioState.Review) { wrong.Add("A does not stop the recording"); yield break; }
            float worst = 0f;
            for (int i = 0; i < _sdFrames; i++) worst = Mathf.Max(worst, (_sdTake[i].Left - L(i / StudioMath.Rate)).magnitude, (_sdTake[i].Right - R(i / StudioMath.Rate)).magnitude);
            Note("recorded " + TakeLength.ToString("0.00") + " s in " + took.ToString("0.00") + " s, hands at most " + (worst * 1000f).ToString("0.0") + " mm off");
            if (Mathf.Abs(TakeLength - took) > 0.15f) wrong.Add("the recording is " + TakeLength.ToString("0.00") + " s long instead of " + took.ToString("0.00"));
            if (worst > 0.02f) wrong.Add("the recording is off by " + (worst * 100f).ToString("0.0") + " cm");
            if (new Vector2(_sdTake[0].Mid.x, _sdTake[0].Mid.z).magnitude > 0.001f || Quaternion.Angle(_sdTake[0].Body, Quaternion.identity) > 1f) wrong.Add("the recording does not start on its spot, facing ahead");

            // Review: it plays in front of you and in the mirrors.
            yield return Secs(0.4f);
            yield return new WaitForEndOfFrame();
            if (_sdShown != null)
            {
                Vector3 there = _sdShown.Root.position - _camT.position; there.y = 0f;
                Note("the take plays " + there.magnitude.ToString("0.00") + " m from you");
                if (!_sdShown.Shown || there.magnitude < 0.5f || there.magnitude > 2f) wrong.Add("the take does not play in front of you");
                yield return TestMirrors(wrong, "review");
            }
            Shot(dir, "studio-review", _camT.position + ahead * 1.5f - Vector3.up * 0.25f, -ahead * 1.5f + Vector3.up * 0.25f);
            float at = StudioNow.Playhead;
            yield return Secs(0.3f);
            if (Mathf.Abs(StudioNow.Playhead - at) < 0.05f) wrong.Add("the take stands still in the review");
            yield return Press(X);
            at = StudioNow.Playhead;
            yield return Secs(0.2f);
            if (StudioNow.Playing || StudioNow.Playhead != at) wrong.Add("X does not stop the playback");
            yield return Press(X);
            StudioTrim(0.5f, 2.5f); StudioLoop(true);
            yield return null; yield return null;
            StudioInfo info = StudioNow;
            if (Mathf.Abs(info.From - 0.5f) > 0.01f || Mathf.Abs(info.To - 2.5f) > 0.01f || !info.Loop || !_sdPreview.Loop || Mathf.Abs(_sdPreview.Seconds - 1.8f) > 0.12f) wrong.Add("trimming or the loop does not work (" + info.From + " to " + info.To + ", " + _sdPreview.Seconds.ToString("0.00") + " s)");

            // Kept: in the book and on the wheel.
            string name = "Self-test emote";
            StudioName(name);
            HashSet<string> had = new HashSet<string>();
            foreach (Emote e in EmoteBook.All) had.Add(e.Id);
            StudioSave();
            Emote saved = null;
            foreach (Emote e in EmoteBook.All) if (e.Name == name && !had.Contains(e.Id)) saved = e;
            if (saved == null || _sdState != StudioState.Ready) wrong.Add("the emote was not saved");
            else
            {
                bool wheel = false;
                foreach (string[] p in _wheel) wheel |= Array.IndexOf(p, saved.Id) >= 0;
                if (!wheel) wrong.Add("the new emote is not on the wheel");
                if (!saved.Loop || !saved.HandTurns || !saved.Mine) wrong.Add("the new emote lost its loop or its hands");
            }
            _fakeLive = null;

            // The floor: you stand on it by the game's own rules, and cannot leave.
            StudioFloor(true);
            yield return Secs(1.5f);
            yield return new WaitForEndOfFrame();
            Vector3 eyes = _sdRoom != null ? _sdRoom.In(_camT.position) : Vector3.zero;
            now = _sdRoom != null ? _sdRoom.In(_sdNow.Body + _sdNow.BodyTurn * (StudioMath.Middle * _sdScale)) : Vector3.zero;
            Note("on the floor: eyes " + eyes.ToString("0.00") + ", middle " + now.y.ToString("0.00") + " m up, speed " + prb.linearVelocity.magnitude.ToString("0.00") + " m/s");
            if (StudioHolds || prb.constraints != locks) wrong.Add("you are still held although the floor is on");
            if (now.y < 0.2f || now.y > 1f || prb.linearVelocity.magnitude > 0.3f) wrong.Add("you do not stand on the studio's floor");
            Shot(dir, "studio-floor", _camT.position + ahead * 2f - Vector3.up * 0.5f, -ahead * 2f + Vector3.up * 0.5f);
            prb.linearVelocity = right * 5f;
            yield return Secs(1f);
            eyes = _sdRoom != null ? _sdRoom.In(_camT.position) : Vector3.one * 99f;
            if (Mathf.Abs(eyes.x) > StudioRoom.Half + 0.1f || Mathf.Abs(eyes.z) > StudioRoom.Half + 0.1f) wrong.Add("you got out through a wall of the studio (" + eyes.ToString("0.0") + ")");
            StudioFloor(false);
            yield return Secs(0.3f);
            if (!StudioHolds || prb.constraints != RigidbodyConstraints.FreezeAll) wrong.Add("you do not float again after the floor was switched off");

            // Home.
            LeaveStudio();
            float jump = 0f; Vector3 was = _leftT.position, body = _rigT.position;
            for (float t = 0f; t < 0.5f; t += Time.unscaledDeltaTime)
            {
                yield return new WaitForEndOfFrame();
                jump = Mathf.Max(jump, Vector3.Distance(_leftT.position, was) / Mathf.Max(0.008f, Time.unscaledDeltaTime), Vector3.Distance(_rigT.position, body) / Mathf.Max(0.008f, Time.unscaledDeltaTime));
                was = _leftT.position; body = _rigT.position;
            }
            float flat = Vector2.Distance(new Vector2(home.x, home.z), new Vector2(_camT.position.x, _camT.position.z)), up = _camT.position.y - home.y, turnedBy = Mathf.Abs(Mathf.DeltaAngle(yaw, StudioMath.Yaw(_camT.rotation)));
            Note("back: " + (flat * 100f).ToString("0.0") + " cm aside, " + (up * 100f).ToString("0.0") + " cm up, " + turnedBy.ToString("0.0") + " deg turned; the shown monkey moved at most " + jump.ToString("0.0") + " m/s");
            if (flat > 0.01f || Mathf.Abs(up) > 0.03f || turnedBy > 1f) wrong.Add("you do not come back to where you stood");
            if (StudioOn || StudioHolds || prb.constraints != locks || prb.isKinematic) wrong.Add("the studio left you held");
            if (!_rig.PostTickRunning) wrong.Add("the monkey does not follow you after the studio");
            if (!HoldTag()) wrong.Add("own tags are still held back after the studio");
            if (_sdRoom != null || _sdShown != null || GameObject.Find("MonkeyRagdoll studio") != null) wrong.Add("something of the studio was left behind");
            if (jump > 15f) wrong.Add("the shown monkey jumped on the way back (" + jump.ToString("0") + " m/s)");
            yield return Secs(0.3f);
            if (Vector3.Distance(_rigT.position, _camT.position) > 0.8f * Size()) wrong.Add("the monkey is not where you are after the studio");

            // Played by the emote player: the hands go as high as they did in the studio.
            if (saved != null)
            {
                float high = -9f, meantHigh = -9f; string when = "";
                for (int i = 0; i < saved.Frames; i++) { saved.At(i / saved.Rate, out EmotePose p); meantHigh = Mathf.Max(meantHigh, p.Mid.y + (p.Body * p.Left).y); }
                PlayEmote(saved);
                yield return Secs(0.4f);
                if (Playing != saved) wrong.Add("the new emote does not play");
                if (HoldTag()) wrong.Add("own tags are not held back while the new emote plays");
                bool hit = Physics.Raycast(_camT.position, Vector3.down, out RaycastHit ground, 3f, _player.locomotionEnabledLayers.value, QueryTriggerInteraction.Ignore);
                for (float t = 0f; t < saved.Seconds + 0.2f; t += Time.unscaledDeltaTime) { yield return new WaitForEndOfFrame(); float h = (_leftT.position.y - ground.point.y) / Size(); if (h > high) { high = h; when = t.ToString("0.00") + " s, playing " + (Playing == saved) + ", middle " + (_rigT.position.y + (_rigT.rotation * WholeMid).y - ground.point.y).ToString("0.00") + " m up, eyes " + (_camT.position.y - ground.point.y).ToString("0.00") + ", ground under the middle " + (_floorY - ground.point.y).ToString("0.00"); } }
                Shot(dir, "studio-emote-played", _rigT.position, _rigT.rotation * new Vector3(0.6f, 0.3f, 1.6f));
                Note("the new emote in the map: left hand up to " + high.ToString("0.00") + " m (at " + when + "), in the studio " + meantHigh.ToString("0.00") + " m");
                if (hit && Mathf.Abs(high - meantHigh) > 0.04f) wrong.Add("the new emote looks different in the map (" + high.ToString("0.00") + " m instead of " + meantHigh.ToString("0.00") + ")");
                StopEmote();
                yield return Secs(0.5f);
                EmoteBook.Delete(saved.Id);
                if (EmoteBook.Find(saved.Id) != null) wrong.Add("the test's emote could not be deleted");
            }

            // Tagged while you are away: out at once, and cleanly.
            EnterStudio();
            yield return Secs(0.4f);
            if (!StudioOn) wrong.Add("the studio does not open a second time: " + _bindNote);
            StudioTagged();
            yield return Secs(0.6f);
            if (StudioOn || StudioHolds || !_rig.PostTickRunning || prb.constraints != locks) wrong.Add("being tagged does not end the studio cleanly");
            if (Vector3.Distance(_camT.position, home) > 0.1f) wrong.Add("being tagged in the studio did not bring you back to your place");
            Note("studio done");
        }

        // A short press, the way a thumb does it.
        private IEnumerator Press(int input)
        {
            _fakeDown.Add(input);
            yield return Secs(0.08f);
            _fakeDown.Remove(input);
            yield return null; yield return null;
        }

        // Every mirrored monkey has to be where a true mirror would show the one in the room, left and right swapped.
        private IEnumerator TestMirrors(List<string> wrong, string when)
        {
            yield return new WaitForEndOfFrame();
            float worst = 0f; bool swapped = true;
            Vector3 own = _sdRoom.In(_sdShown.Root.position), ownUp = _sdRoom.In(_sdShown.Root.TransformPoint(new Vector3(0.1f, 0.2f, 0.3f)));
            for (int k = 0; k < 4; k++)
            {
                if (_sdMirrors[k] == null) continue;
                worst = Mathf.Max(worst, Vector3.Distance(_sdRoom.In(_sdMirrors[k].Root.position), Mirrored(own, k)), Vector3.Distance(_sdRoom.In(_sdMirrors[k].Root.TransformPoint(new Vector3(0.1f, 0.2f, 0.3f))), Mirrored(ownUp, k)));
                swapped &= _sdMirrors[k].Root.localToWorldMatrix.determinant < 0f && _sdMirrors[k].Shown;
            }
            Note("mirrors (" + when + "): at most " + (worst * 1000f).ToString("0.0") + " mm off");
            if (worst > 0.002f || !swapped) wrong.Add("the mirrors do not show the monkey in its mirrored place (" + when + ", " + (worst * 100f).ToString("0.0") + " cm)");
        }

        private static Vector3 Mirrored(Vector3 p, int k)
        {
            float w = StudioRoom.Half * 2f;
            return k < 2 ? new Vector3((k == 0 ? w : -w) - p.x, p.y, p.z) : new Vector3(p.x, p.y, (k == 2 ? w : -w) - p.z);
        }
    }
}
