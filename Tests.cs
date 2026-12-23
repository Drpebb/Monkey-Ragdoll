// The self-test. Runs only when BepInEx\config\monkeyragdoll.selftest exists (tools/build_install.sh puts it there).

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx;
using GorillaLocomotion;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;

namespace MonkeyRagdoll
{
    public sealed partial class Plugin
    {
        // ------------------------------------------------------------------ self-test
        // The self-test never goes into a room. Moving about near the stump crosses the game's join triggers, and it then
        // joins a public lobby by itself (three test runs did, 2026-12-21). So for a test run every way into a room is shut
        // off: the game's own join calls, and below them Photon's. False = something was not found: do not test.
        private static bool NoJoin() { return false; }

        private bool NoJoining()
        {
            try
            {
                Harmony h = new Harmony("monkeyragdoll.selftest");
                HarmonyMethod no = new HarmonyMethod(typeof(Plugin).GetMethod(nameof(NoJoin), BindingFlags.Static | BindingFlags.NonPublic));
                HashSet<string> shut = new HashSet<string>();
                foreach (MethodInfo m in AccessTools.GetDeclaredMethods(typeof(GorillaNetworking.PhotonNetworkController)))
                    if (m.ReturnType == typeof(void) && m.Name.StartsWith("AttemptTo", StringComparison.Ordinal)) { h.Patch(m, prefix: no); shut.Add(m.Name); }
                foreach (MethodInfo m in AccessTools.GetDeclaredMethods(typeof(Photon.Pun.PhotonNetwork)))
                    if (m.ReturnType == typeof(bool) && !m.IsGenericMethod && (m.Name.StartsWith("Join", StringComparison.Ordinal) || m.Name == "CreateRoom" || m.Name.IndexOf("Rejoin", StringComparison.Ordinal) >= 0)
                        && m.Name != "JoinLobby") { h.Patch(m, prefix: no); shut.Add(m.Name); }
                Logger.LogInfo("[selftest] rooms are off for this run: " + string.Join(", ", shut) + ".");
                return shut.Contains("AttemptToJoinPublicRoom") && shut.Contains("JoinRandomRoom") && shut.Contains("JoinRoom") && shut.Contains("CreateRoom");
            }
            catch (Exception ex) { Logger.LogWarning("[selftest] rooms could not be switched off (" + ex.Message + ")."); return false; }
        }

        // Tested the way it comes, not with whatever you have set. Nothing of it is saved; the script that starts the test also puts your settings file back.
        private void OutOfTheBox()
        {
            Config.SaveOnConfigSet = false;
            int n = 0;
            foreach (BepInEx.Configuration.ConfigDefinition key in new List<BepInEx.Configuration.ConfigDefinition>(Config.Keys))
            {
                BepInEx.Configuration.ConfigEntryBase e = Config[key];
                if (!Equals(e.BoxedValue, e.DefaultValue)) { e.BoxedValue = e.DefaultValue; n++; }
            }
            Logger.LogInfo("[selftest] " + n + " of your settings are set aside for this run.");
        }

        // Should it get into a room all the same: close the game at once.
        private IEnumerator StayOut()
        {
            while (!Photon.Pun.PhotonNetwork.InRoom) yield return null;
            Logger.LogInfo("[selftest] FAILED: the game got into a room; closing it.");
            Application.Quit();
        }

        // Runs only when BepInEx\config\monkeyragdoll.selftest exists. Drops the monkey, watches the fall, checks
        // what would be sent to other players, gets up again, and writes PASSED or FAILED to the log.

        private IEnumerator SelfTest()
        {
            string dir = Path.Combine(Path.GetDirectoryName(Info.Location) ?? ".", "selftest");
            Directory.CreateDirectory(dir);
            List<string> wrong = new List<string>();
            _testing = true;
            OutOfTheBox();
            Logger.LogInfo("[selftest] waiting for the game.");
            float t0 = Time.realtimeSinceStartup;
            bool ready = false;
            while (Time.realtimeSinceStartup - t0 < 240f)
            {
                yield return new WaitForSecondsRealtime(1f);
                GTPlayer p = GTPlayer.Instance; GorillaTagger tg = GorillaTagger.Instance; VRRig r = tg != null ? tg.offlineVRRig : null;
                if (p == null || r == null || p.mainCamera == null || !r.PostTickRunning) continue;
                if (Physics.Raycast(p.mainCamera.transform.position, Vector3.down, 30f, p.locomotionEnabledLayers.value, QueryTriggerInteraction.Ignore)) { ready = true; break; }
            }
            if (!ready) { Logger.LogInfo("[selftest] FAILED: the game never got ready (no player, no monkey, or no ground under it)."); yield break; }
            _settleFor = 0f;                                    // tested by itself; elsewhere the parts follow each other too fast for it
            string only = "";
            try { only = File.ReadAllText(Path.Combine(Paths.ConfigPath, "monkeyragdoll.selftest")).Trim(); } catch { }
            yield return new WaitForSecondsRealtime(only.Length > 0 && only != "trips" ? 4f : 10f);
            yield return new WaitForEndOfFrame();
            if (!_bound) { Logger.LogInfo("[selftest] FAILED: the mod did not find the player's parts."); yield break; }

            Neutral();
            if (only == "trips")
            {
                yield return Trips(wrong, _camT.position + Vector3.up * 0.3f);
                Logger.LogInfo(wrong.Count == 0 ? "[selftest] PASSED (trips only)" : "[selftest] FAILED (trips only): " + string.Join("; ", wrong));
                yield break;
            }

            if (only == "look")
            {
                yield return MenuLook(dir);
                Logger.LogInfo("[selftest] PASSED (picture of the menu only)");
                yield break;
            }
            if (only == "falls")
            {
                yield return Falls(wrong);
                Logger.LogInfo(wrong.Count == 0 ? "[selftest] PASSED (falls only)" : "[selftest] FAILED (falls only): " + string.Join("; ", wrong));
                yield break;
            }
            if (only == "flips")
            {
                yield return Backflips(wrong, dir, true);
                Logger.LogInfo(wrong.Count == 0 ? "[selftest] PASSED (backflips only)" : "[selftest] FAILED (backflips only): " + string.Join("; ", wrong));
                yield break;
            }
            if (only == "moves")
            {
                yield return NewMoves(wrong, dir);
                Logger.LogInfo(wrong.Count == 0 ? "[selftest] PASSED (moves only)" : "[selftest] FAILED (moves only): " + string.Join("; ", wrong));
                yield break;
            }

            // The parts new in 0.8, one alone or ("parts") all of them, each from a clean start.
            // Several with a space between ("limp flips") run one after the other in the same game.
            string[] asked = only.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (asked.Length > 1 || only == "stances" || only == "limp" || only == "panel" || only == "studio" || only == "parts")
            {
                foreach (string part in new[] { "panel", "stances", "limp", "studio", "flips", "moves" })
                {
                    if (Array.IndexOf(asked, part) < 0 && (only != "parts" || part == "flips" || part == "moves")) continue;
                    int before = wrong.Count;
                    Note("---- " + part);
                    Neutral();
                    yield return part == "stances" ? TestStances(wrong, dir) : part == "limp" ? TestLimp(wrong, dir) : part == "panel" ? TestPanel(wrong, dir) : part == "flips" ? Backflips(wrong, dir, true) : part == "moves" ? NewMoves(wrong, dir) : TestStudio(wrong, dir);
                    _fakeDown = null; _fakeOn = false; _kick = null; Time.captureFramerate = 0;
                    HideMenu(); if (StudioOn) LeaveStudio(); if (Limp) GetUp(); EndStances();
                    Note(part + ": " + (wrong.Count == before ? "good" : (wrong.Count - before) + " wrong"));
                    yield return new WaitForSeconds(0.5f);
                }
                if (only == "parts") yield return MenuLook(dir);
                Logger.LogInfo(wrong.Count == 0 ? "[selftest] PASSED (" + only + " only)" : "[selftest] FAILED (" + only + " only): " + string.Join("; ", wrong));
                yield break;
            }

            // Start in the air: the hold has to keep you there without freezing the body.
            float floorY = _camT.position.y;
            _player.TeleportTo(_player.transform.position + Vector3.up * 0.8f, _player.transform.rotation, false, false);
            yield return null; yield return new WaitForEndOfFrame();
            Logger.LogInfo("[selftest] dropping from " + (_camT.position.y - floorY).ToString("0.00") + " m up, physics step " + (Time.fixedDeltaTime * 1000f).ToString("0.0") + " ms, body frozen: " + _player.playerRigidBody.isKinematic);
            Vector3 startCam = _camT.position;
            Vector3 ahead = Vector3.ProjectOnPlane(_camT.forward, Vector3.up);
            if (ahead.sqrMagnitude < 0.01f) ahead = Vector3.forward;
            _kick = ahead.normalized * 3f + Vector3.up * 2f;
            bool dropped = GoLimp(false);
            _kick = null;
            Logger.LogInfo("[selftest] in a room: " + Photon.Pun.PhotonNetwork.InRoom + ", tags can be held: " + _tagsHeld + ", dropped: " + dropped + ", start " + startCam.ToString("0.00") + ", part layer " + _layer + ", head pieces shown: " + _shown.Count + (_headWasOff != null ? " + head switched on" : ""));
            if (!dropped) { Logger.LogInfo("[selftest] FAILED: the monkey did not drop."); yield break; }
            if (HoldTag()) wrong.Add("own tags are not held back while limp");

            Vector3 startBody = _go[Torso].transform.position, lastCentre = startBody;
            float worstRig = 0f, worstStay = 0f, worstReach = 0f, worstHand = 0f, worstElbow = 0f, sumElbow = 0f, worstWire = 0f, worstWireTurn = 0f, worstWireHand = 0f, lowest = startBody.y, endSpeed = 99f;
            int samples = 0;
            float worstWrist = 0f, worstTwist = 0f;
            string wristNow = "";
            string wireNote = null;
            for (int i = 1; i <= 16 && Limp; i++)
            {
                yield return new WaitForSeconds(0.5f);
                yield return new WaitForEndOfFrame();
                if (!Limp || _go[Torso] == null) break;
                _go[Torso].transform.GetPositionAndRotation(out Vector3 pos, out Quaternion rot);
                lastCentre = pos + rot * _bodyCentre;
                lowest = Mathf.Min(lowest, pos.y);
                endSpeed = _rb[Torso].linearVelocity.magnitude;
                samples++;
                worstRig = Mathf.Max(worstRig, Vector3.Distance(_rigT.position, pos), Quaternion.Angle(_rigT.rotation, rot) * 0.01f);
                worstStay = Mathf.Max(worstStay, Vector3.Distance(_camT.position, startCam));
                worstReach = Mathf.Max(worstReach, Vector3.Distance(_go[HandL].transform.position, _go[UpL].transform.position) - _reachL, Vector3.Distance(_go[HandR].transform.position, _go[UpR].transform.position) - _reachR);
                worstHand = Mathf.Max(worstHand, Vector3.Distance(_leftT.position, _go[HandL].transform.position), Vector3.Distance(_rightT.position, _go[HandR].transform.position));
                float elbow = Mathf.Max(Vector3.Distance(_elbowL.position, _go[ForeL].transform.position), Vector3.Distance(_elbowR.position, _go[ForeR].transform.position));
                worstElbow = Mathf.Max(worstElbow, elbow); sumElbow += elbow;
                for (int h = HandL; h <= HandR; h += 3)
                {
                    // the wrist as the game shows it: the hand target's turn against the drawn forearm
                    Wristed(h, (h == HandL ? _leftT : _rightT).rotation, out float bend, out float tip, out float twist);
                    float sideMost = _wristSide[h == HandL ? 0 : 1] + WristSlack;       // the range as shown: the wrist's own plus the slack
                    float most = Mathf.Sqrt(bend * bend / ((WristBend + WristSlack) * (WristBend + WristSlack)) + tip * tip / (sideMost * sideMost));
                    if (_rb[Torso].linearVelocity.magnitude < 0.5f && _rb[Torso].angularVelocity.magnitude < 1f) { worstWrist = Mathf.Max(worstWrist, most); worstTwist = Mathf.Max(worstTwist, Mathf.Abs(twist)); }
                    wristNow += (h == HandL ? " left " : ", right ") + bend.ToString("0") + "/" + tip.ToString("0") + "/" + twist.ToString("0");
                }
                if (i == 16) Logger.LogInfo("[selftest] wrists at rest (bent/tipped/twisted, deg):" + wristNow);
                wristNow = "";
                if (_rig.PostTickRunning) wrong.Add("the game's own monkey step is back on while limp");
                if (_player.playerRigidBody.isKinematic) wrong.Add("the player's body is frozen while limp (the game reports that in public rooms)");
                try
                {
                    // Exactly what the game would put on the wire for the other players right now.
                    object data = typeof(VRRig).GetMethod("SerializeWriteShared", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(_rig, null);
                    Type kind = data.GetType();
                    Vector3 wirePos = BitPackUtils.UnpackWorldPosFromNetwork((long)kind.GetField("position").GetValue(data));
                    Quaternion wireRot = BitPackUtils.UnpackQuaternionFromNetwork((int)kind.GetField("rotation").GetValue(data));
                    BitPackUtils.UnpackHandPosRotFromNetwork((long)kind.GetField("leftHandLong").GetValue(data), out Vector3 wl, out Quaternion wlq);
                    BitPackUtils.UnpackHandPosRotFromNetwork((long)kind.GetField("rightHandLong").GetValue(data), out Vector3 wr, out Quaternion wrq);
                    worstWire = Mathf.Max(worstWire, Vector3.Distance(wirePos, pos));
                    worstWireTurn = Mathf.Max(worstWireTurn, Quaternion.Angle(wireRot, rot));
                    worstWireHand = Mathf.Max(worstWireHand, Vector3.Distance(wl, _leftT.localPosition), Vector3.Distance(wr, _rightT.localPosition));
                }
                catch (Exception ex) { wireNote = (ex.InnerException ?? ex).Message; }
                Logger.LogInfo("[selftest] " + (i * 0.5f).ToString("0.0") + " s: body " + pos.ToString("0.00") + ", leaning " + Vector3.Angle(rot * Vector3.up, Vector3.up).ToString("0") + " deg, " + endSpeed.ToString("0.00") + " m/s, hands " + (_leftT.position - pos).magnitude.ToString("0.00") + " / " + (_rightT.position - pos).magnitude.ToString("0.00") + " m from the body, elbows " + elbow.ToString("0.00") + " m off the drawn ones");
                if (i == 6) Logger.LogInfo("[selftest] fit detail: " + _fitDetail);
                if (i == 1 || i == 3 || i == 8 || i == 16)
                {
                    Shot(dir, "fall-" + i + "-a", lastCentre, new Vector3(1.5f, 0.8f, 1.5f));
                    Shot(dir, "fall-" + i + "-b", lastCentre, new Vector3(-1.5f, 0.8f, -1.5f));
                    Shot(dir, "fall-" + i + "-yours", lastCentre, startCam - lastCentre);       // from where you stand
                }
            }
            if (!Limp) wrong.Add("the monkey got up by itself during the fall");
            if (Limp && _go[Torso] != null)
            {
                // Lying down, not held up: how far the body's own shape is off the ground, and whether any part still twitches.
                float gap = -1f, fastest = 0f;
                if (Physics.Raycast(lastCentre, Vector3.down, out RaycastHit under, 5f, _ground, QueryTriggerInteraction.Ignore)) gap = under.distance - _bodyRadius;
                for (int i = 0; i < Parts; i++) if (_rb[i] != null) fastest = Mathf.Max(fastest, _rb[i].linearVelocity.magnitude);
                float thick = 2f * Mathf.Max(Mathf.Max(_armRadius[UpL], _armRadius[UpR]), Mathf.Max(_armRadius[ForeL], _armRadius[ForeR]));
                Logger.LogInfo("[selftest] at rest: body " + gap.ToString("0.00") + " m off the ground (an arm under it would be " + thick.ToString("0.00") + " m), leaning " + Vector3.Angle(_go[Torso].transform.up, Vector3.up).ToString("0") + " deg, fastest part " + fastest.ToString("0.00") + " m/s"
                    + ", arms weigh " + (_rb[UpL].mass + _rb[ForeL].mass + _rb[HandL].mass).ToString("0.0") + " of " + _rb[Torso].mass.ToString("0") + " kg, part layer '" + LayerMask.LayerToName(_layer) + "'");
                if (gap > thick + 0.08f * _scale) wrong.Add("the body is held " + gap.ToString("0.00") + " m off the ground");
                if (fastest > 0.5f) wrong.Add("a part never came to rest (" + fastest.ToString("0.00") + " m/s after 8 s)");
            }
            float travelled = Vector3.ProjectOnPlane(lastCentre - startBody, Vector3.up).magnitude;
            Logger.LogInfo("[selftest] travelled " + travelled.ToString("0.00") + " m, lowest " + (lowest - startBody.y).ToString("0.00") + " m below the start, end speed " + endSpeed.ToString("0.00") + " m/s; worst: monkey off the body " + worstRig.ToString("0.000")
                + ", you moved " + worstStay.ToString("0.000") + " m, arm over length " + worstReach.ToString("0.000") + " m, hand off its part " + worstHand.ToString("0.000") + " m, elbows off the drawn ones " + worstElbow.ToString("0.00") + " m (average " + (samples > 0 ? sumElbow / samples : 0f).ToString("0.00")
                + "); on the wire: place " + worstWire.ToString("0.0000") + " m, turn " + worstWireTurn.ToString("0.0") + " deg, hands " + worstWireHand.ToString("0.000") + " m" + (wireNote != null ? " (wire check failed: " + wireNote + ")" : ""));
            Logger.LogInfo("[selftest] wrists: " + _wristNote + "; worst shown while lying: " + (worstWrist * 100f).ToString("0") + " % of the widest bend shown, twist " + worstTwist.ToString("0") + " of " + (WristTwist + WristSlack).ToString("0") + " deg");
            if (worstWrist > 1.12f) wrong.Add("a wrist was shown bent past its range (" + (worstWrist * 100f).ToString("0") + " %)");
            if (worstTwist > WristTwist + WristSlack + 10f) wrong.Add("a wrist was shown twisted past its range (" + worstTwist.ToString("0") + " deg)");
            if (_wristNote.IndexOf("from the mesh's own pose", StringComparison.Ordinal) < 0) Logger.LogInfo("[selftest] note: the straight-wrist pose did not come from the mesh.");
            if (travelled < 0.3f) wrong.Add("the body did not travel (" + travelled.ToString("0.00") + " m)");
            if (lowest - startBody.y < -6f) wrong.Add("the body fell through the ground");
            if (endSpeed > 0.5f) wrong.Add("the body never came to rest (" + endSpeed.ToString("0.00") + " m/s after 8 s)");
            if (worstRig > 0.002f) wrong.Add("the monkey is not on the limp body");
            if (worstStay > 0.05f) wrong.Add("you did not stay where you stood (" + worstStay.ToString("0.00") + " m)");
            if (worstReach > 0.06f) wrong.Add("an arm came apart (" + worstReach.ToString("0.00") + " m too long)");
            if (worstHand > 0.002f) wrong.Add("a hand is not on its part");
            if (samples > 0 && sumElbow / samples > 0.25f) wrong.Add("the elbows are far from where they are drawn (average " + (sumElbow / samples).ToString("0.00") + " m)");
            if (_fitNote.IndexOf("from the mesh", StringComparison.Ordinal) < 0) wrong.Add("the hit shapes were not fitted to the mesh" + _fitNote);
            if (wireNote != null) wrong.Add("what is sent to other players could not be read");
            if (_fitNote.IndexOf("by bone", StringComparison.Ordinal) < 0) wrong.Add("the hit shapes could not be sorted by bone" + _fitNote);
            if (_pts[HandL].Count < 10 || _pts[HandR].Count < 10) wrong.Add("the hands have no hit shape of their own (" + _pts[HandL].Count + " / " + _pts[HandR].Count + " points)");
            else
            {
                if (worstWire > 0.003f) wrong.Add("the place sent to other players is not the limp body's");
                if (worstWireTurn > 3f) wrong.Add("the turn sent to other players is not the limp body's");
                if (worstWireHand > 0.01f) wrong.Add("the hands sent to other players are not the limp hands");
            }

            _settleFor = 1f;
            GetUp();
            _settleFor = 0f;
            bool early = HoldTag() || MonkeyIsHere() || !SceneryHere(false);
            yield return new WaitForEndOfFrame();
            float landed = Vector3.Distance(_camT.position, lastCentre);
            yield return new WaitForSeconds(2f);
            yield return new WaitForEndOfFrame();
            if (Limp) wrong.Add("still limp after getting up");
            if (!_rig.PostTickRunning) wrong.Add("the game's own monkey step did not come back");
            if (_player.playerRigidBody.isKinematic) wrong.Add("the player is still held after getting up");
            if (Vector3.Angle(_rigT.rotation * Vector3.up, Vector3.up) > 20f) wrong.Add("the monkey is not upright after getting up");
            if (Vector3.Distance(_rigT.position, _camT.position) > 1f * _scale) wrong.Add("the monkey is not back at the player");
            if (landed > 1f * _scale) wrong.Add("getting up did not put you at the monkey (" + landed.ToString("0.00") + " m away)");
            float after = Vector3.ProjectOnPlane(_camT.position - lastCentre, Vector3.up).magnitude;
            if (after > 1.5f) wrong.Add("the player was pulled " + after.ToString("0.0") + " m away after getting up");
            if (early) wrong.Add("own tags are not held back for the first second after getting up");
            if (!HoldTag() || !MonkeyIsHere()) wrong.Add("own tags are still held back after getting up");
            if (_shown.Count != 0) wrong.Add("the head was not hidden again");
            Shot(dir, "up-a", _camT.position, new Vector3(1.5f, 0.6f, 1.5f));
            Logger.LogInfo("[selftest] got up " + landed.ToString("0.00") + " m from the monkey; 2 s later " + after.ToString("0.00") + " m (flat) from it.");
            yield return NewMoves(wrong, dir);
            yield return Trips(wrong, startCam);
            Logger.LogInfo(wrong.Count == 0 ? "[selftest] PASSED" : "[selftest] FAILED: " + string.Join("; ", wrong));
        }

        // Getting up far from where you stood, set up the way it is with a headset on: the player's root many metres from
        // your head, hands that count as real, walls in between. First without the guard (to see the pull), then with it.
        private IEnumerator Trips(List<string> wrong, Vector3 home)
        {
            Transform root = _player.transform;
            Vector3 away = new Vector3(-8.2f, 0f, 14.1f), head = _camT.position;
            _camT.position = head;
            root.position -= away; _camT.position = head;
            _player.TeleportTo(root.position, root.rotation, false, false);
            Component hands = _player.GetComponent("ConnectedControllerHandler");
            FieldInfo lv = hands != null ? AccessTools.Field(hands.GetType(), "leftValid") : null, rv = hands != null ? AccessTools.Field(hands.GetType(), "rightValid") : null;
            yield return new WaitForSeconds(0.3f);
            Logger.LogInfo("[selftest] trips: root to head " + (_camT.position - root.position).ToString("0.0") + ", hands forced valid: " + (lv != null && rv != null));
            int pulledBare = 0, bare = 0;
            // 0 = as it was, 1 = the anchor comes along but no guard, 2 = as you get it (both)
            float[] far = { 5f, 9f, 3f, 5f, 7f, 9f, 3f, 5f, 7f, 9f, 14f };
            int[] how = { 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 2 };
            int pulledNew = 0;
            for (int round = 0; round < far.Length; round++)
            {
                int set = how[round];
                _guardOff = set < 2; _anchorLeft = set == 0;
                float d = far[round];
                _player.TeleportTo(home, root.rotation, false, true);
                yield return new WaitForSeconds(0.25f);
                if (lv != null && rv != null) { lv.SetValue(hands, true); rv.SetValue(hands, true); }
                _kick = Vector3.up * 0.5f;
                bool ok = GoLimp(false);
                _kick = null;
                if (!ok) { wrong.Add("trip of " + d.ToString("0") + " m: the monkey did not drop"); continue; }
                yield return new WaitForSeconds(0.45f);
                yield return new WaitForEndOfFrame();
                if (!Limp) { wrong.Add("trip of " + d.ToString("0") + " m: got up by itself"); continue; }
                // Carry the limp body to a spot with room, that far away.
                Vector3 now = _go[Torso].transform.position, to = now; bool found = false, wall = false;
                for (int k = 0; k < 72 && !found; k++)
                {
                    Vector3 dir = Quaternion.Euler(0f, k * 35f, 0f) * Quaternion.Euler(-10f - (k / 12) * 12f, 0f, 0f) * Vector3.forward;
                    to = home + dir * d;
                    if (Physics.CheckSphere(to, 0.6f * _scale, _ground, QueryTriggerInteraction.Ignore)) continue;
                    if (!Physics.Raycast(to, Vector3.down, 40f, _ground, QueryTriggerInteraction.Ignore)) continue;
                    wall = Physics.Linecast(home, to, _ground, QueryTriggerInteraction.Ignore);
                    found = true;
                }
                if (!found) { Logger.LogInfo("[selftest] trip of " + d.ToString("0") + " m: no free spot, skipped"); GetUp(); continue; }
                for (int i = 0; i < Parts; i++)
                {
                    _go[i].transform.position += to - now; _rb[i].position = _go[i].transform.position;
                    _rb[i].linearVelocity = Vector3.zero; _rb[i].angularVelocity = Vector3.zero;
                }
                Physics.SyncTransforms();
                GetUp();
                Vector3 spot = _camT.position; float off = Vector3.Distance(spot, to), trip = Vector3.Distance(spot, home), seen = 0f; Vector3 was = spot;
                for (int f = 0; f < 45; f++)
                {
                    if (lv != null && rv != null) { lv.SetValue(hands, true); rv.SetValue(hands, true); }
                    yield return new WaitForEndOfFrame();
                    seen = Mathf.Max(seen, Vector3.Distance(_camT.position, was)); was = _camT.position;
                }
                Vector3 end = _camT.position; end.y = spot.y; float slid = Vector3.Distance(end, spot);
                Logger.LogInfo("[selftest] trip " + trip.ToString("0.0") + " m" + (wall ? " through a wall" : "") + (set == 0 ? ", as before" : set == 1 ? ", anchor only" : ", as you get it") + ": landed " + off.ToString("0.00") + " m from the body, biggest step after " + seen.ToString("0.00") + " m, ended " + slid.ToString("0.00") + " m (flat) from the landing; pulled " + _pulls + "x " + _pullWhere);
                if (set == 0) { bare++; if (_pulls > 0) pulledBare++; }
                else
                {
                    if (_pulls > 0) pulledNew++;
                    if (off > 1.1f * _scale) wrong.Add("trip of " + trip.ToString("0") + " m landed " + off.ToString("0.0") + " m from the body");
                    if (_pulls > 0 || seen > 0.25f || slid > 0.6f) wrong.Add("trip of " + trip.ToString("0") + " m did not stay at the monkey");
                }
                yield return new WaitForSeconds(0.3f);
            }
            _guardOff = false; _anchorLeft = false;
            Logger.LogInfo("[selftest] trips: pulled back in " + pulledBare + " of " + bare + " as it was, in " + pulledNew + " of " + (far.Length - bare) + " with the anchor brought along.");
        }

        // ------------------------------------------------------------------ binds, menu, mannequin, others, backflip, spaz, tagged

        private static readonly string[] MenuPages = { "moves", "emotes", "wheel", "hits", "body", "settings" };
        private IEnumerator MenuLook(string dir)
        {
            ShowMenu(MenuPlace.Monitor);
            StartRecording((int)Act.Flip);
            yield return new WaitForSecondsRealtime(0.5f);
            ScreenCapture.CaptureScreenshot(Path.Combine(dir, "menu.png"));
            yield return new WaitForSecondsRealtime(0.5f);
            _recording = -1;
            foreach (string page in MenuPages)
            {
                _menuPage?.GoTo(page);
                yield return new WaitForSecondsRealtime(0.5f);
                ScreenCapture.CaptureScreenshot(Path.Combine(dir, "menu-" + page + ".png"));
                yield return new WaitForSecondsRealtime(0.3f);
            }
            Note("cameras: " + string.Join(", ", Array.ConvertAll(Camera.allCameras, c => c.name + " depth " + c.depth + (c.targetTexture != null ? " to a picture" : "") + " display " + c.targetDisplay)) + "; window " + Screen.width + " x " + Screen.height + ", focused " + Application.isFocused + ", menu open " + MenuOpen);
            HideMenu();
            _kick = Vector3.zero;
            if (GoLimp(false)) { Rough(out Vector3 mid, out _, out _, out _, out _); Note("the body's middle in the monkey's own space, at size 1: " + (_bodyCentre / _scale).ToString("0.0000") + " (known as " + BodyMid.ToString("0.0000") + "; as the game's shape has it: " + (Quaternion.Inverse(_turn[Torso]) * (mid - _at[Torso]) / _scale).ToString("0.0000") + "), head " + (Quaternion.Inverse(_turn[Torso]) * (_at[Head] - _at[Torso]) / _scale).ToString("0.0000")); yield return new WaitForSeconds(0.5f); GetUp(); }
            _kick = null;
        }

        // Twenty falls, every other one with the arms as they were up to 0.5.1: how far the elbows are off, and is it calm.
        private IEnumerator Falls(List<string> wrong)
        {
            if (!Open(_camT.position, 2.2f, out Vector3 spot, out _)) { wrong.Add("no open ground"); yield break; }
            UnityEngine.Random.InitState(7);
            float[] sum = new float[2], worst = new float[2], restless = new float[2]; int[] bad = new int[2], n = new int[2];
            string all = "";
            for (int i = 0; i < 20; i++)
            {
                int set = i % 2;
                _oldElbows = set == 0;
                Put(spot + Vector3.up * 1.2f);
                yield return null; yield return null;
                _kick = Quaternion.Euler(0f, (i / 2) * 36f, 0f) * Vector3.forward * 3f + Vector3.up * 1.5f;
                bool ok = GoLimp(false); _kick = null;
                if (!ok) { wrong.Add("no drop"); continue; }
                yield return new WaitForSeconds(1.5f);
                float off = 0f, move = 0f; int k = 0;
                for (float t = 0f; t < 0.6f && Limp; t += Time.deltaTime)
                {
                    yield return new WaitForEndOfFrame();
                    off += Mathf.Max(Vector3.Distance(_elbowL.position, _go[ForeL].transform.position), Vector3.Distance(_elbowR.position, _go[ForeR].transform.position)); k++;
                    if (t > 0.35f) for (int p = 0; p < Parts; p++) move = Mathf.Max(move, _rb[p].linearVelocity.magnitude);
                }
                off /= Mathf.Max(1, k);
                sum[set] += off; n[set]++; worst[set] = Mathf.Max(worst[set], off); restless[set] = Mathf.Max(restless[set], move);
                if (off > 0.25f) bad[set]++;
                all += " " + (set == 0 ? "old " : "new ") + off.ToString("0.00") + "/" + move.ToString("0.0");
                GetUp();
                yield return new WaitForSeconds(0.15f);
            }
            _oldElbows = false;
            Note("elbows off the drawn ones, metres (and fastest part at the end, m/s):" + all);
            for (int s = 0; s < 2; s++) Note((s == 0 ? "as it was: " : "sliding:   ") + "average " + (sum[s] / Mathf.Max(1, n[s])).ToString("0.00") + " m, worst " + worst[s].ToString("0.00") + " m, " + bad[s] + " of " + n[s] + " falls over 0.25 m, fastest part once lying " + restless[s].ToString("0.0") + " m/s");
            if (bad[1] > 0) wrong.Add("elbows still far off after " + bad[1] + " falls");
            if (restless[1] > 1.5f && restless[1] > restless[0]) wrong.Add("a limp arm keeps twitching (" + restless[1].ToString("0.0") + " m/s)");
        }

        private void Note(string s) { Logger.LogInfo("[selftest] " + s); }

        // An open spot near `from`: room all round, ground not far below.
        private bool Open(Vector3 from, float room, out Vector3 spot, out float floor)
        {
            int ground = _player.locomotionEnabledLayers.value;
            spot = from; floor = from.y;
            for (int ring = 0; ring < 30; ring++)
                for (int k = 0; k < 24; k++)
                {
                    Vector3 p = from + Quaternion.Euler(0f, k * 15f, 0f) * Vector3.forward * (ring * 1f);
                    if (!Physics.Raycast(p + Vector3.up * 1f, Vector3.down, out RaycastHit hit, 40f, ground, QueryTriggerInteraction.Ignore)) continue;
                    if (hit.normal.y < 0.996f) continue;
                    Vector3 mid = hit.point + Vector3.up * (room + 0.15f);
                    if (Physics.CheckSphere(mid, room, ground, QueryTriggerInteraction.Ignore) || Physics.CheckSphere(mid + Vector3.up * room, room, ground, QueryTriggerInteraction.Ignore)) continue;
                    bool even = true;
                    for (int e = 0; e < 8 && even; e++)
                        even = Physics.Raycast(mid + Quaternion.Euler(0f, e * 45f, 0f) * Vector3.forward * (room * 0.8f), Vector3.down, out RaycastHit side, room + 1f, ground, QueryTriggerInteraction.Ignore) && Mathf.Abs(side.point.y - hit.point.y) < 0.12f;
                    if (!even) continue;
                    spot = hit.point; floor = hit.point.y;
                    return true;
                }
            return false;
        }

        // With no headset on the game leaves head and hands the way they last were, so each part would start in the pose the one
        // before it ended in. This puts them where the game would: the head from the eyes, the hands as they were at the start.
        private bool _restKnown;
        private Vector3 _restL, _restR; private Quaternion _restLT, _restRT;
        private void Neutral()
        {
            if (!_restKnown)
            {
                _restKnown = true;
                _leftT.GetLocalPositionAndRotation(out _restL, out _restLT); _rightT.GetLocalPositionAndRotation(out _restR, out _restRT);
            }
            if (Limp || Flipping || StanceOn || StudioOn) return;
            VRMap head = _rig.head;
            Quaternion turn = _camT.rotation * Quaternion.Euler(head.trackingRotationOffset);
            _headT.SetPositionAndRotation(_camT.position + turn * head.trackingPositionOffset * Size(), turn);
            _leftT.SetLocalPositionAndRotation(_restL, _restLT); _rightT.SetLocalPositionAndRotation(_restR, _restRT);
        }

        private void Put(Vector3 head) { _guarding = false; Neutral(); _player.TeleportTo(head, _player.transform.rotation, false, true); BringAnchor(); Fresh(_player.playerRigidBody, Vector3.zero); }

        private Seen Person(Vector3 hand, float grip, Vector3 body)
        {
            return new Seen { Body = body, Head = body + Vector3.up * 0.4f, Left = hand, Right = body + new Vector3(0.3f, 0f, 0f), BodyTurn = Quaternion.identity, LeftTurn = Quaternion.identity, RightTurn = Quaternion.identity, GripLeft = grip, GripRight = 0f, Scale = _scale };
        }

        private float Over()
        {
            Vector3 m = Middle();
            return Physics.Raycast(m + Vector3.up * 1.2f, Vector3.down, out RaycastHit hit, 5f, _ground, QueryTriggerInteraction.Ignore) ? m.y - hit.point.y : -9f;
        }

        private Vector3 Middle() { return _rb[Torso].position + _rb[Torso].rotation * _bodyCentre; }

        private IEnumerator NewMoves(List<string> wrong, string dir)
        {
            string[] kept = new string[Acts];
            for (int a = 0; a < Acts; a++) kept[a] = _bindText[a].Value;
            bool tagKept = _whenTagged.Value, pushKept = _push.Value, carryKept = _carry.Value;
            float powerKept = _spazPower.Value, afterKept = _upAfter.Value;
            Config.SaveOnConfigSet = false;                                     // nothing the test sets may reach your settings
            _push.Value = true; _carry.Value = true; _spazPower.Value = 1f; _upAfter.Value = 0f; _whenTagged.Value = false;
            _bindText[0].Value = "RightA+RightB ; F3"; _bindText[1].Value = "RightB+RightTrigger ; F4"; _bindText[2].Value = "RightA+RightB+RightGrip ; F5";

            if (!Open(_camT.position, 2.2f, out Vector3 spot, out float floor)) { wrong.Add("no open ground found for the new moves"); goto done; }
            Note("open ground at " + spot.ToString("0.0") + ", " + Vector3.Distance(spot, _camT.position).ToString("0") + " m away");
            Put(spot + Vector3.up * 0.7f);
            yield return new WaitForSeconds(0.5f);

            // ---- binds
            _fakeDown = new HashSet<int> { 0, 1 };
            yield return new WaitForSeconds(0.1f);
            bool early = Limp;
            yield return new WaitForSeconds(0.3f);
            bool dropped = Limp;
            yield return new WaitForSeconds(0.6f);
            bool stayed = Limp;                                                  // still held: must not get up again
            _fakeDown = new HashSet<int>();
            yield return null; yield return null;
            _fakeDown = new HashSet<int> { Keys + (int)Key.F3 };
            yield return null; yield return null;
            bool up = !Limp;
            _fakeDown = new HashSet<int>();
            yield return new WaitForSeconds(0.2f);
            _fakeDown = new HashSet<int> { 0, 1, 5 };
            yield return new WaitForSeconds(0.35f);
            bool longer = !Limp && Flipping;
            _fakeDown = new HashSet<int> { 0, 1 };                                // the third one let go first: still not the short bind
            yield return new WaitForSeconds(0.35f);
            bool quiet = !Limp;
            _fakeDown = new HashSet<int>();
            EndFlip();
            yield return null; yield return null;
            StartRecording((int)Act.Mannequin);
            yield return null;
            _fakeDown = new HashSet<int> { 2 }; yield return null; yield return null;
            _fakeDown = new HashSet<int> { 2, 4, Keys + (int)Key.G }; yield return null; yield return null;
            _fakeDown = new HashSet<int> { 4 }; yield return null;
            _fakeDown = new HashSet<int>(); yield return null; yield return null;
            string set = _bindText[1].Value;
            StartRecording((int)Act.Spaz); yield return null;
            _fakeDown = new HashSet<int> { Keys + (int)Key.F3 }; yield return null; yield return null;
            _fakeDown = new HashSet<int>(); yield return null; yield return null;
            string took = _bindText[0].Value + " / " + _bindText[3].Value;
            Note("binds: A+B early " + early + ", dropped " + dropped + ", stayed down " + stayed + ", F3 up " + up + "; longer bind won " + longer + ", no drop after it " + quiet + "; recorded '" + set + "'; F3 moved: '" + took + "' (" + _bindNote + ")");
            if (early || !dropped || !stayed || !up) wrong.Add("the drop bind did not work as it should");
            if (!longer || !quiet) wrong.Add("a longer bind did not win over a shorter one");
            if (set != "RightB+RightTrigger ; F4 ; LeftX+LeftGrip+G") wrong.Add("recording a bind gave '" + set + "'");
            if (took != "RightA+RightB / F6 ; F3") wrong.Add("a bind set twice did not move over (" + took + ")");
            if (Limp) GetUp();
            _fakeDown = null;

            // ---- the menu
            _fakeDown = new HashSet<int> { Keys + (int)Key.F2 };
            yield return null; yield return null; yield return null;
            bool opened = MenuOpen && _menuView.Place == MenuPlace.Monitor;
            _fakeDown = new HashSet<int>();
            yield return null; yield return null;
            bool tagWas = _whenTagged.Value;
            float farWas = _punchFar.Value, gripWas = _grip.Value;
            LimpView viewWas = _view.Value;
            bool clicked = false, listening = false, sets = false;
            if (opened)
            {
                _menuDoes.DoMove("tagged");
                yield return null; yield return null;
                clicked = _whenTagged.Value != tagWas;
                _menuDoes.StartBind("backflip");
                yield return null;
                listening = _menuDoes.BindingId == "backflip" && _recording == (int)Act.Flip;
                _menuDoes.StopBind();
                _menuDoes.Set(SettingKeys.PunchFar, 123456f); _menuDoes.Set(SettingKeys.LimpGrip, 0.333f); _menuDoes.SetChoice(SettingKeys.LimpView, 3);
                sets = _punchFar.Value == 120000f && Mathf.Abs(_grip.Value - 0.35f) < 1e-4f && _view.Value == LimpView.RideAlong && _menuDoes.Says(SettingKeys.PunchFar) == "120 km";
                Note("menu settings: far " + _punchFar.Value + " (" + _menuDoes.Says(SettingKeys.PunchFar) + "), grip " + _grip.Value + ", view " + _view.Value);
            }
            _whenTagged.Value = tagWas; _punchFar.Value = farWas; _grip.Value = gripWas; _view.Value = viewWas;
            _fakeDown = new HashSet<int> { Keys + (int)Key.F2 };
            yield return null; yield return null; yield return null;
            bool closed = !MenuOpen;
            _fakeDown = new HashSet<int>();
            yield return null; yield return null;
            // A + X opens it in the headset, whether or not a headset is on.
            _fakeDown = new HashSet<int> { 0, 2 };
            yield return new WaitForSeconds(_hold.Value + 0.2f);
            bool inGame = MenuOpen && _menuView.Place == InGame();
            _fakeDown = null;
            HideMenu();
            Note("menu: F2 opened " + opened + ", switch " + clicked + ", listens " + listening + ", F2 closed " + closed + ", A+X opened it in the game " + inGame);
            if (!opened || !closed) wrong.Add("F2 does not open and close the menu");
            if (!inGame) wrong.Add("A + X does not open the menu in the headset");
            if (!clicked || !listening || !sets) wrong.Add("the menu's switches and sliders do not work");
            _whenTagged.Value = false;
            Config.SaveOnConfigSet = false;

            // ---- mannequin: arms straight down, dropped from a little above the ground
            // Whether a statue stays up hangs on millimetres, so it gets three tries and has to stand in two of them.
            int stood = 0; float ground = Physics.Raycast(spot + Vector3.up * 0.5f, Vector3.down, out RaycastHit flat, 2f, _player.locomotionEnabledLayers.value, QueryTriggerInteraction.Ignore) ? Vector3.Angle(flat.normal, Vector3.up) : -1f;
            for (int go = 0; go < 3; go++)
            {
            Put(spot + Vector3.up * 0.62f);
            _testHands = true;
            yield return null; yield return null; yield return null;
            _kick = Vector3.zero;
            float from = (_rigT.position + _rigT.rotation * (WholeMid * Size())).y - floor; Quaternion facing = Quaternion.Inverse(_rigT.rotation);
            bool stiff = GoLimp(true);
            _kick = null; _testHands = false;                                   // (no nudge in the test: do planted arms hold it, yes or no)
            if (!stiff) wrong.Add("the mannequin did not drop");
            else
            {
                Vector3 l0 = _go[Torso].transform.InverseTransformPoint(_go[HandL].transform.position), r0 = _go[Torso].transform.InverseTransformPoint(_go[HandR].transform.position);
                float bend = 0f, highest = 0f, lean = 0f, upright = 0f; bool shot = false; string story = "";
                for (int i = 0; i < 30 && Limp; i++)
                {
                    yield return new WaitForSeconds(0.15f);
                    yield return new WaitForEndOfFrame();
                    bend = Mathf.Max(bend, (_go[Torso].transform.InverseTransformPoint(_go[HandL].transform.position) - l0).magnitude, (_rigT.InverseTransformPoint(_rightT.position) * _rigT.lossyScale.x - r0).magnitude);
                    float gap = Middle().y - floor - _bodyRadius;
                    lean = Vector3.Angle(_go[Torso].transform.up, Vector3.up);
                    if (i >= 3 && _rb[Torso].linearVelocity.magnitude < 0.4f) { highest = Mathf.Max(highest, gap); if (lean < 60f) upright += 0.15f; }
                    if (i % 4 == 3) { Vector3 to = facing * _go[Torso].transform.up; story += " " + gap.ToString("0.00") + "/" + lean.ToString("0") + (lean > 5f ? (Mathf.Abs(to.x) > Mathf.Abs(to.z) ? to.x > 0f ? " right" : " left" : to.z > 0f ? " forward" : " back") : ""); }
                    if (i == 1 && !shot) { shot = true; Shot(dir, "mannequin-early", Middle(), new Vector3(1.6f, 0.5f, 1.6f)); }
                }
                Shot(dir, "mannequin-end", Middle(), new Vector3(1.6f, 0.8f, 1.6f));
                Note("mannequin " + go + ": dropped from " + from.ToString("0.00") + " m on ground that slopes " + ground.ToString("0.0") + " deg, hands at the drop " + l0.ToString("0.00") + " and " + r0.ToString("0.00") + "; weight sits at " + _rb[Torso].centerOfMass.ToString("0.00") + "; pose changed by " + bend.ToString("0.0000") + " m, stood on its arms for " + upright.ToString("0.0") + " s, body up to " + highest.ToString("0.00") + " m off the ground (height/lean over time:" + story + "), one solid piece: " + (_rb[HandL] == null));
                if (bend > 0.01f) wrong.Add("the mannequin's pose changed (" + bend.ToString("0.000") + " m)");
                if (upright >= 1.5f) stood++;
                if (go < 2) { GetUp(); yield return new WaitForSeconds(0.5f); continue; }
                if (stood < 2) wrong.Add("the mannequin's arms hold it up in only " + stood + " of 3 tries");

                // ---- carried stiff, by the body
                yield return Carry(wrong, dir, Torso, "mannequin");
                GetUp();
                yield return new WaitForSeconds(0.3f);
            }
            }

            // ---- a shove, being leaned on, and carrying while limp
            Put(spot + Vector3.up * 0.9f);
            yield return new WaitForSeconds(0.2f);
            _kick = Vector3.zero;
            if (!GoLimp(false)) wrong.Add("no drop for the shove");
            _kick = null;
            yield return new WaitForSeconds(2f);
            if (Limp)
            {
                Vector3 lay = Middle(), from = lay + new Vector3(-0.9f, 0.05f, 0f);
                _fake = Person(from, 0f, from + new Vector3(-1.2f, 0.4f, 0f)); _fakeOn = true;
                yield return new WaitForFixedUpdate(); yield return new WaitForFixedUpdate();
                for (float t = 0f; t < 0.75f; t += Time.deltaTime) { Vector3 h = from + Vector3.right * (2.2f * t); _fake = Person(h, 0f, h + new Vector3(-1.2f, 0.4f, 0f)); yield return null; }
                float shoved = Vector3.ProjectOnPlane(Middle() - lay, Vector3.up).magnitude;
                _fake = Person(from + Vector3.up * 2f, 0f, from + Vector3.up * 3f);
                yield return new WaitForSeconds(0.7f);
                Note("shove: a hand at 2.2 m/s moved the body " + shoved.ToString("0.00") + " m, then it lies at " + _rb[Torso].linearVelocity.magnitude.ToString("0.00") + " m/s");
                if (shoved < 0.2f) wrong.Add("a shove did not move the body (" + shoved.ToString("0.00") + " m)");

                // someone stands on it
                Vector3 on = Middle();
                float deepest = 9f;
                for (float t = 0f; t < 1f; t += Time.deltaTime)
                {
                    Vector3 b = new Vector3(on.x, Mathf.Lerp(on.y + 0.8f, on.y - 0.05f, t * 1.6f), on.z);
                    _fake = Person(b + new Vector3(-0.35f, 0.1f, 0f), 0f, b);
                    deepest = Mathf.Min(deepest, Over());
                    yield return null;
                }
                _fake = Person(on + Vector3.up * 3f, 0f, on + Vector3.up * 3f);
                yield return new WaitForSeconds(0.5f);
                Note("stood on: lowest " + deepest.ToString("0.00") + " m over the ground, afterwards " + Over().ToString("0.00") + " m");
                if (deepest < 0f || Over() < 0.05f) wrong.Add("the body was pushed into the ground");

                yield return Carry(wrong, dir, Torso, "limp, by the body");
                yield return Carry(wrong, dir, HandL, "limp, by the hand");
                _fakeOn = false;
                yield return new WaitForFixedUpdate(); yield return new WaitForFixedUpdate();
                if (_others.Count != 0) wrong.Add("a player who left is still there");
                GetUp();
            }
            _fakeOn = false;
            yield return new WaitForSeconds(0.3f);

            yield return Backflips(wrong, dir, false);

            // ---- spaz
            Put(spot + Vector3.up * 0.7f);
            yield return null; yield return new WaitForEndOfFrame();
            Vector3 calmAt = _rigT.position + _rigT.rotation * (BodyMid * Size()) - _camT.position;
            float calmYaw = _rigT.eulerAngles.y; string driftNote = "";
            SetSpaz(true);
            float jerk = 0f, headJerk = 0f, drift = 0f, hands = 0f, calm = 999f; int frames = 0;
            for (float t = 0f; t < 4f; t += Time.deltaTime)
            {
                yield return new WaitForEndOfFrame();
                frames++;
                float now = Quaternion.Angle(_rigT.rotation, GTPlayerTransform.BodyRotation);
                jerk = Mathf.Max(jerk, now); calm = Mathf.Min(calm, now);
                headJerk = Mathf.Max(headJerk, Quaternion.Angle(_headJerk, Quaternion.identity));
                Vector3 mid = _rigT.position + _rigT.rotation * (BodyMid * Size());
                float d = (mid - _camT.position - calmAt).magnitude;
                if (d > drift) { drift = d; driftNote = " (at " + t.ToString("0.00") + " s, turned " + now.ToString("0") + " deg: " + (mid - _camT.position).ToString("0.000") + ", calm " + calmAt.ToString("0.000") + ", yaw " + GTPlayerTransform.BodyRotation.eulerAngles.y.ToString("0") + " / " + calmYaw.ToString("0") + ")"; }
                hands = Mathf.Max(hands, (_leftT.position - _spazLeft).magnitude, (_rightT.position - _spazRight).magnitude);
                if (frames == 40) Shot(dir, "spaz", mid, new Vector3(1.4f, 0.4f, 1.4f));
            }
            bool tagsFree = HoldTag();
            SetSpaz(false);
            yield return new WaitForSeconds(0.8f);
            yield return new WaitForEndOfFrame();
            float left = Quaternion.Angle(_rigT.rotation, GTPlayerTransform.BodyRotation);
            Note("spaz: body up to " + jerk.ToString("0") + " deg, head " + headJerk.ToString("0") + ", calmest " + calm.ToString("0.0") + "; body's middle moved " + drift.ToString("0.000") + " m" + driftNote + ", hands " + hands.ToString("0.000") + " m; off again: " + left.ToString("0.0") + " deg, tags stay yours " + tagsFree);
            if (jerk < 15f || headJerk < 15f) wrong.Add("the spaz hardly moves");
            if (drift > 0.03f || hands > 0.01f) wrong.Add("the spaz moves your body or hands away");
            if (left > 1f || !tagsFree) wrong.Add("the spaz does not end cleanly");

            // ---- tagged (the game's own call, no room needed)
            MethodInfo tagged = AccessTools.Method(AccessTools.TypeByName("RoomSystem"), "SetTaggedTime");
            tagged.Invoke(null, null);
            yield return new WaitForSeconds(0.25f);
            bool offStays = !Limp;
            _whenTagged.Value = true;
            tagged.Invoke(null, null);
            yield return new WaitForSeconds(0.25f);
            Note("tagged: with it off you stay up " + offStays + ", with it on you drop " + Limp);
            if (!offStays || !Limp) wrong.Add("dropping dead when tagged does not work");
            _upAfter.Value = 1f;
            yield return new WaitForSeconds(1.2f);
            if (Limp) { wrong.Add("getting up by yourself does not work"); GetUp(); }
            yield return new WaitForSeconds(0.3f);

            done:
            _fakeOn = false; _fakeDown = null; _testHands = false; _kick = null;
            if (Limp) GetUp();
            for (int a = 0; a < Acts; a++) _bindText[a].Value = kept[a];
            _whenTagged.Value = tagKept; _push.Value = pushKept; _carry.Value = carryKept; _spazPower.Value = powerKept; _upAfter.Value = afterKept;
        }

        // ---- the backflips: both kinds from the ground, in the air, low, under a roof, and into something

        private GameObject Block(Vector3 at, Vector3 size)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            int mask = _player.locomotionEnabledLayers.value;
            for (int i = 0; i < 32; i++) if ((mask & (1 << i)) != 0) { go.layer = i; break; }
            go.transform.position = at; go.transform.localScale = size;
            Physics.SyncTransforms();
            return go;
        }

        private float _flipLow, _flipTop, _flipTurned, _flipWristOff, _flipForeOff, _flipSlide, _flipStep, _flipHandStep, _flipYou, _flipTook, _flipAside;
        private string _flipWhere, _flipDeep;

        // Which part of the monkey this point of its skin is on, and where on a hand. Known after the first fall.
        private string Named(int i, int count, Vector3 at)
        {
            if (_owner == null || _owner.Length != count) return "unknown";
            int part = _owner[i];
            Transform h = part == HandL ? _leftT : part == HandR ? _rightT : null;
            return PartNames[part] + (h != null ? " " + (Quaternion.Inverse(h.rotation) * (at - h.position)).ToString("0.00") + ", its fingers point " + (h.up.y > 0f ? "up " : "down ") + (Mathf.Asin(Mathf.Abs(h.up.y)) * Mathf.Rad2Deg).ToString("0") + " deg, wrist " + h.position.y.ToString("0.00") : "");
        }

        // The shape of the hands in their own space, fingers open, half and shut: tools can work out from it how high a hand has to be.
        private void KeepHands(string dir)
        {
            VRMap[] all = { _rig.leftThumb, _rig.leftIndex, _rig.leftMiddle, _rig.rightThumb, _rig.rightIndex, _rig.rightMiddle };
            Mesh skin = new Mesh(); List<Vector3> points = new List<Vector3>(8192); System.Text.StringBuilder to = new System.Text.StringBuilder();
            System.Globalization.CultureInfo plain = System.Globalization.CultureInfo.InvariantCulture;
            foreach (float shut in new[] { 0f, 0.5f, 1f })
            {
                foreach (VRMap f in all) if (f != null) { f.calcT = shut; f.LerpFinger(1f, false); }
                skin.Clear(); _rig.mainSkin.BakeMesh(skin, true); skin.GetVertices(points);
                Matrix4x4 m = _rig.mainSkin.transform.localToWorldMatrix; GorillaIK ik = _rig.GetComponent<GorillaIK>();
                if (_owner == null || _owner.Length != points.Count) { Note("hand shapes not kept: the parts are not known yet"); break; }
                for (int i = 0; i < points.Count; i++)
                {
                    int part = _owner[i]; if (part != HandL && part != HandR) continue;
                    Transform h = part == HandL ? _leftT : _rightT;
                    Vector3 p = Quaternion.Inverse(h.rotation) * (m.MultiplyPoint3x4(points[i]) - h.position) / Size();
                    to.Append(part == HandL ? "L" : "R").Append(' ').Append(shut.ToString(plain)).Append(' ').Append(p.x.ToString("0.0000", plain)).Append(' ').Append(p.y.ToString("0.0000", plain)).Append(' ').Append(p.z.ToString("0.0000", plain)).Append('\n');
                }
            }
            Destroy(skin);
            File.WriteAllText(Path.Combine(dir, "hands.txt"), to.ToString());
        }

        // Watches one flip as it is drawn, frame by frame, at an even 60 a second. film: a picture of every frame.
        private IEnumerator WatchFlip(Vector3 spot, string film, string dir)
        {
            _flipLow = 99f; _flipTop = -99f; _flipTurned = _flipWristOff = _flipForeOff = _flipSlide = _flipStep = _flipHandStep = _flipYou = _flipTook = _flipAside = 0f; _flipWhere = _flipDeep = "";
            Mesh skin = new Mesh(); List<Vector3> points = new List<Vector3>(8192);
            GorillaIK ik = _rig.GetComponent<GorillaIK>();
            Vector3 you = _camT.position, lastMid = Vector3.zero, lastL = Vector3.zero, lastR = Vector3.zero, first = Vector3.zero; Quaternion last = Quaternion.identity;
            bool seen = false; float began = 0f, wasPlanted = 0f; int n = 0, after = 0;
            while (after < 6 && n < 400 && !Limp)
            {
                yield return new WaitForEndOfFrame();
                n++;
                if (!Flipping) after++;
                Vector3 mid = _rigT.position + _rigT.rotation * (WholeMid * Size()), l = _leftT.position, r = _rightT.position;
                if (Flipping) _flipTook = _flipSince;
                skin.Clear(); _rig.mainSkin.BakeMesh(skin, true); skin.GetVertices(points);
                Matrix4x4 m = _rig.mainSkin.transform.localToWorldMatrix;
                float low = 99f;
                int lowest = 0;
                for (int i = 0; i < points.Count; i++) { float y = m.MultiplyPoint3x4(points[i]).y; if (y < low) { low = y; lowest = i; } }
                if (seen)
                {
                    _flipTurned += Quaternion.Angle(last, _rigT.rotation);
                    float step = (mid - lastMid).magnitude * 60f, hands = Mathf.Max((l - lastL).magnitude, (r - lastR).magnitude) * 60f;
                    if (step > _flipStep) { _flipStep = step; _flipWhere = "fastest at " + _flipT.ToString("0.00"); }
                    _flipHandStep = Mathf.Max(_flipHandStep, hands);
                    float planted = _flip.At(Flip.Planted, _flipT) * _flipShare;
                    if (Flipping && planted > 0.98f && wasPlanted > 0.98f) _flipSlide = Mathf.Max(_flipSlide, hands);
                    wasPlanted = planted;
                }
                else { first = mid; began = Time.time; }
                if (low - spot.y < _flipLow) { _flipLow = low - spot.y; _flipDeep = "; lowest point at " + _flipT.ToString("0.00") + ": " + Named(lowest, points.Count, m.MultiplyPoint3x4(points[lowest])) + ", middle " + (mid.y - spot.y).ToString("0.00") + " m up"; }
                _flipTop = Mathf.Max(_flipTop, mid.y - first.y);
                _flipAside = Mathf.Max(_flipAside, (mid - _camT.position - (first - you)).magnitude);
                if (ik != null && Flipping)
                {
                    _flipWristOff = Mathf.Max(_flipWristOff, (ik.leftHand.position - l).magnitude, (ik.rightHand.position - r).magnitude);
                    if (_flipWrists) _flipForeOff = Mathf.Max(_flipForeOff, Quaternion.Angle(Forearm(0, l), ik.leftLowerArm.rotation), Quaternion.Angle(Forearm(1, r), ik.rightLowerArm.rotation));
                }
                _flipYou = Mathf.Max(_flipYou, (_camT.position - you).magnitude);
                seen = true; last = _rigT.rotation; lastMid = mid; lastL = l; lastR = r;
                if (film != null) Shot(dir, film + "-" + n.ToString("000"), spot + Vector3.up * 0.75f, _camT.rotation * Vector3.zero + GTPlayerTransform.BodyRotation * new Vector3(-2.15f, 0.25f, 0.85f));
            }
            Destroy(skin);
        }

        // The lowest point of the drawn monkey right now.
        private float Lowest()
        {
            Mesh skin = new Mesh(); List<Vector3> points = new List<Vector3>(8192);
            _rig.mainSkin.BakeMesh(skin, true); skin.GetVertices(points); Destroy(skin);
            Matrix4x4 m = _rig.mainSkin.transform.localToWorldMatrix; float low = 99f;
            for (int i = 0; i < points.Count; i++) low = Mathf.Min(low, m.MultiplyPoint3x4(points[i]).y);
            return low;
        }

        private string Watched() { return "turned " + _flipTurned.ToString("0") + " deg in " + _flipTook.ToString("0.00") + " s, up " + _flipTop.ToString("0.00") + " m, lowest point " + _flipLow.ToString("0.000") + " m over the ground, planted hands move " + _flipSlide.ToString("0.00") + " m/s, fastest middle " + _flipStep.ToString("0.0") + " and hand " + _flipHandStep.ToString("0.0") + " m/s" + _flipDeep + ", drawn wrist off " + _flipWristOff.ToString("0.000") + " m, forearm off " + _flipForeOff.ToString("0.0") + " deg, you moved " + _flipYou.ToString("0.000") + " m (" + _flipWhere + ")"; }

        private IEnumerator Backflips(List<string> wrong, string dir, bool film)
        {
            FlipStyle styleKept = _flipStyle.Value; float heightKept = _flipHeight.Value; bool fallKept = _flipFall.Value;
            bool saved = Config.SaveOnConfigSet; Config.SaveOnConfigSet = false;
            _flipHeight.Value = 0.5f; _flipFall.Value = true;                    // all of it is tested with the fall switched on
            if (!Open(_camT.position, 2.2f, out Vector3 spot, out float floor)) { wrong.Add("no open ground for the backflips"); goto over; }
            Time.captureFramerate = 60;
            Put(spot + Vector3.up * 0.7f);
            yield return new WaitForSeconds(1f); yield return new WaitForEndOfFrame();
            KeepHands(dir);
            for (int k = 0; k < 2; k++)
            {
                _flipStyle.Value = k == 0 ? FlipStyle.Tuck : FlipStyle.OnHands;
                string name = k == 0 ? "tuck" : "hands";
                Put(spot + Vector3.up * 0.7f);
                yield return new WaitForSeconds(1f);
                yield return new WaitForEndOfFrame();
                float rest = Lowest() - spot.y;                          // nobody wears the headset: the hands hang down, their fingers a little in the ground
                bool began = AskFlip(), held = !HoldTag(), right = _flip.Name == (k == 0 ? "Tuck" : "Hands");
                Note("before the " + name + " flip: your middle " + (_rigT.position.y + (_rigT.rotation * WholeMid).y - spot.y).ToString("0.00") + " m over the ground, hands " + (_rigT.InverseTransformPoint(_leftT.position)).ToString("0.00") + ", lowest point standing " + rest.ToString("0.000") + " m, straight wrists known " + _flipWrists);
                yield return WatchFlip(spot, film ? "film-" + name : null, dir);
                float upright = Vector3.Angle(_rigT.up, Vector3.up);
                Note("backflip " + name + " from the ground: " + Watched() + "; upright again to " + upright.ToString("0.0") + " deg, own tags held " + held + ", fell " + Limp);
                if (!began || !right || Limp || _flipTurned < 340f || _flipTop < 0.4f || upright > 3f || !held || !HoldTag()) wrong.Add("the backflip (" + name + ") is not right");
                if (_flipLow < Mathf.Min(-0.03f, rest - 0.02f)) wrong.Add("the backflip (" + name + ") goes " + (-_flipLow).ToString("0.00") + " m into the ground");
                if (_flipSlide > 0.5f) wrong.Add("planted hands slide (" + name + ")");
                if (_flipStep > 7f || _flipHandStep > 32f) wrong.Add("the backflip (" + name + ") jumps");
                if (_flipWristOff > 0.05f || _flipForeOff > 5f) wrong.Add("the arms are not drawn where they were put (" + name + ")");
                if (_flipYou > 0.05f) wrong.Add("the backflip moves you");
                if (Limp) { yield return new WaitForSeconds(0.6f); GetUp(); }
            }
            _flipStyle.Value = FlipStyle.Tuck;

            // Low over the ground the body brushes the floor on the way round, which is no reason to fall. Deep in it, or in a wall, is.
            if (!Physics.Raycast(spot + Vector3.up * 0.5f, Vector3.down, out RaycastHit under, 2f, _player.locomotionEnabledLayers.value, QueryTriggerInteraction.Ignore)) wrong.Add("no floor for the brush check");
            else
            {
                float size = Size(), ball = 0.2f * size;             // a ball of this size, times 0.7 as in the check
                GameObject side = Block(under.point + new Vector3(0.6f, 0.5f, 0f), new Vector3(0.4f, 1f, 1f));
                yield return new WaitForFixedUpdate();
                Vector3 On(float deep) { return under.point + Vector3.up * (ball * 0.7f - deep * size); }
                bool brush = Brushes(under.collider, 0, On(0.05f), Vector3.zero, ball, 0f, size, _player.locomotionEnabledLayers.value), sunk = Brushes(under.collider, 0, On(0.2f), Vector3.zero, ball, 0f, size, _player.locomotionEnabledLayers.value);
                bool wallToo = Brushes(side.GetComponent<Collider>(), 0, On(0.05f) + Vector3.right * 0.35f, Vector3.zero, ball, 0f, size, _player.locomotionEnabledLayers.value);
                Note("a touch that is no wall: floor by 5 cm " + brush + ", floor by 20 cm " + sunk + ", a wall " + wallToo);
                if (!brush || sunk || wallToo) wrong.Add("floor and wall are not told apart in a backflip");
                Destroy(side);
            }

            Put(spot + Vector3.up * 3.6f);
            yield return null; yield return new WaitForEndOfFrame();
            AskFlip();
            yield return WatchFlip(spot, null, dir);
            Note("backflip in the air: share " + _flipShare.ToString("0.00") + ", off your own path by " + _flipAside.ToString("0.000") + " m, " + Watched() + ", fell " + Limp);
            float stands = Mathf.Min(-0.03f, Lowest() - spot.y - 0.02f);       // it has landed by now: as low as standing there is
            if (Limp || _flipTurned < 330f || _flipShare > 0f || _flipLow < stands) wrong.Add("the backflip in the air is not right");
            if (Limp) { yield return new WaitForSeconds(0.6f); GetUp(); }

            for (int k = 0; k < 4; k++)
            {
                Put(spot + Vector3.up * (1.3f + k * 0.12f));
                yield return null; yield return null;
                Fresh(_player.playerRigidBody, Vector3.down * 1.5f);
                yield return new WaitForEndOfFrame();
                AskFlip();
                yield return WatchFlip(spot, null, dir);
                Note("backflip close to the ground, " + k + ": head target on the monkey at " + _headT.localPosition.ToString("0.000") + ", drawn head " + _rigT.InverseTransformPoint(ShownHead(Size())).ToString("0.000") + ", share " + _flipShare.ToString("0.00") + ", " + Watched() + ", fell " + Limp);
                if (Limp || _flipLow < stands || _flipTurned < 330f) wrong.Add("a low backflip (" + k + ") did not come round");
                if (Limp) { yield return new WaitForSeconds(0.6f); GetUp(); yield return new WaitForSeconds(0.6f); }
            }

            Put(spot + Vector3.up * 0.7f);
            yield return new WaitForSeconds(1f);
            GameObject roof = Block(spot + Vector3.up * 1.4f, new Vector3(2.5f, 0.4f, 2.5f));                     // its underside is at 1.2 m
            yield return new WaitForEndOfFrame();
            AskFlip();
            float jump = _flipJump;
            yield return WatchFlip(spot, null, dir);
            Note("backflip under a roof at 1.2 m: jump " + jump.ToString("0.00") + " m, " + Watched() + ", fell " + Limp);
            if (Limp || jump > 0.49f) wrong.Add("the backflip does not duck under a roof");
            Destroy(roof);
            if (Limp) { yield return new WaitForSeconds(0.6f); GetUp(); }
            yield return new WaitForSeconds(0.2f);

            // A solid hat, something floating along over you, and a loose thing in the way: none of them ends a flip.
            for (int k = 0; k < 3; k++)
            {
                Put(spot + Vector3.up * 0.7f);
                yield return new WaitForSeconds(1f);
                if (k > 0) AskFlip();                                    // there before the jump it would be a roof, and the jump lower
                GameObject odd = Block(k == 0 ? _headT.position + Vector3.up * 0.1f : _camT.position + Vector3.up * 0.5f, new Vector3(0.3f, 0.3f, 0.3f));
                if (k == 0) { odd.transform.SetParent(_headT, true); odd.layer = LayerMask.NameToLayer("MirrorOnly"); }
                if (k == 2) { Rigidbody loose = odd.AddComponent<Rigidbody>(); loose.isKinematic = true; }
                if (k == 0) AskFlip();
                bool hatOff = false, shown = false; Vector3 at = odd.transform.position;
                for (int i = 0; i < 300 && Flipping; i++)
                {
                    if (k == 1) { odd.transform.position = at + Vector3.right * (0.002f * Mathf.Sin(i)); Physics.SyncTransforms(); }
                    yield return new WaitForEndOfFrame();
                    if (_flipHead) { shown = true; hatOff |= !odd.GetComponent<Collider>().enabled; }
                }
                bool fell = Limp, hatBack = odd.GetComponent<Collider>().enabled && (k > 0 || odd.layer == LayerMask.NameToLayer("MirrorOnly"));
                string kind = k == 0 ? "with a solid hat" : k == 1 ? "through something that floats along" : "through a loose thing";
                Note("backflip " + kind + ": fell " + fell + ", head shown " + shown + (k == 0 ? ", hat not solid while shown " + hatOff + ", as before after " + hatBack : ""));
                if (fell || (k == 0 && (!shown || !hatOff || !hatBack))) wrong.Add("a backflip " + kind + " is not right");
                Destroy(odd);
                if (Limp) { yield return new WaitForSeconds(0.6f); GetUp(); }
                yield return new WaitForSeconds(0.2f);
            }

            Put(spot + Vector3.up * 0.7f);
            yield return new WaitForSeconds(1f);
            AskFlip();
            // In the way of the monkey, but over your own head: what you yourself stand in does not count.
            Vector3 High() { return _rigT.position + _rigT.rotation * (BodyMid * Size()); }
            for (int i = 0; i < 200 && Flipping && High().y < _camT.position.y + 0.15f; i++) yield return null;
            Note("a block in the way, middle " + (High().y - _camT.position.y).ToString("0.00") + " m over your eyes at " + _flipT.ToString("0.00"));
            GameObject wall = Block(High() + Vector3.up * 0.2f, new Vector3(0.4f, 0.4f, 0.4f));
            for (int i = 0; i < 20 && !Limp; i++) yield return null;
            Destroy(wall);
            float spinning = Limp ? _rb[Torso].angularVelocity.magnitude : 0f, flying = Limp ? _rb[Torso].linearVelocity.magnitude : 0f;
            Note("backflip into something: went limp " + Limp + ", still turning at " + spinning.ToString("0.0") + " rad/s and flying at " + flying.ToString("0.0") + " m/s");
            if (!Limp || spinning < 1f) wrong.Add("a backflip into something did not end in a fall");
            yield return new WaitForSeconds(0.8f);
            GetUp();
            yield return new WaitForSeconds(0.3f);

            // The same with the fall switched off, as it is out of the box: it goes on and comes round.
            _flipFall.Value = false;
            Put(spot + Vector3.up * 0.7f);
            yield return new WaitForSeconds(1f);
            AskFlip();
            for (int i = 0; i < 200 && Flipping && High().y < _camT.position.y + 0.15f; i++) yield return null;
            wall = Block(High() + Vector3.up * 0.2f, new Vector3(0.4f, 0.4f, 0.4f));
            for (int i = 0; i < 300 && Flipping && !Limp; i++) yield return null;
            Destroy(wall);
            Note("backflip into something with the fall switched off: went limp " + Limp + ", upright again to " + Vector3.Angle(_rigT.up, Vector3.up).ToString("0.0") + " deg");
            if (Limp) { wrong.Add("a backflip fell although that is switched off"); yield return new WaitForSeconds(0.6f); GetUp(); }

            over:
            Time.captureFramerate = 0;
            EndFlip();
            _flipStyle.Value = styleKept; _flipHeight.Value = heightKept; _flipFall.Value = fallKept;
            Config.SaveOnConfigSet = saved;
        }

        // A made-up player grips a part, lifts the body, walks off with it, and lets go.
        private IEnumerator Carry(List<string> wrong, string dir, int part, string what)
        {
            Vector3 PartAt() { return part == Torso ? Middle() : _go[part].transform.position + _go[part].transform.rotation * _handCentre[part]; }
            Vector3 hand = PartAt();
            Vector3 away = new Vector3(0f, 0.9f, -1.3f);
            _fake = Person(hand, 0f, hand + away); _fakeOn = true;
            yield return new WaitForFixedUpdate(); yield return new WaitForFixedUpdate(); yield return new WaitForFixedUpdate();
            hand = PartAt();
            _fake = Person(hand, 1f, hand + away);
            yield return new WaitForFixedUpdate(); yield return new WaitForFixedUpdate(); yield return new WaitForFixedUpdate();
            bool took = _holds == 1;
            string by = _lastHold;
            Vector3 start = hand; float worst = 0f, stretch = 0f, low = 99f;
            Vector3 side = Vector3.right * 1.2f;
            for (float t = 0f; t < 2.2f; t += Time.deltaTime)
            {
                Vector3 h = start + Vector3.up * ((part == HandL ? 1.9f : 1.35f) * Mathf.Clamp01(t / 0.9f)) + side * Mathf.Clamp01((t - 0.9f) / 0.9f);
                _fake = Person(h, 1f, h + away);
                yield return new WaitForEndOfFrame();
                if (_holds == 0) break;
                if (t > 1f) { worst = Mathf.Max(worst, (PartAt() - h).magnitude); low = Mathf.Min(low, Middle().y - start.y); }
                if (!_stiff) stretch = Mathf.Max(stretch, Vector3.Distance(_go[HandL].transform.position, _go[UpL].transform.position) - _reachL, Vector3.Distance(_go[HandR].transform.position, _go[UpR].transform.position) - _reachR);
            }
            bool kept = _holds == 1;
            Shot(dir, "carry-" + (_stiff ? "mannequin" : part == Torso ? "body" : "hand"), Middle(), new Vector3(1.7f, 0.3f, 1.7f));
            Vector3 top = Middle();
            Seen open = _fake; open.GripLeft = 0f; _fake = open;
            yield return new WaitForFixedUpdate(); yield return new WaitForFixedUpdate();
            bool free = _holds == 0;
            _fake = Person(top + Vector3.up * 3f, 0f, top + Vector3.up * 3.5f);
            yield return new WaitForSeconds(1.2f);
            float drop = top.y - Middle().y;
            Note("carried " + what + ": taken " + took + " (" + by + "), kept " + kept + ", grip point off the hand by up to " + worst.ToString("0.00") + " m, body raised at least " + low.ToString("0.00") + " m, arm over length " + stretch.ToString("0.000") + " m; let go " + free + ", then fell " + drop.ToString("0.00") + " m");
            if (!took || !kept || !free) wrong.Add("carrying (" + what + ") did not hold or let go");
            if (worst > 0.3f || low < 0.2f) wrong.Add("the carried body (" + what + ") does not follow the hand");
            if (stretch > 0.12f) wrong.Add("an arm stretched while carried (" + stretch.ToString("0.00") + " m)");
            if (drop < 0.3f) wrong.Add("the body stayed in the air after letting go (" + what + ")");
        }

        private void Shot(string dir, string name, Vector3 lookAt, Vector3 from)
        {
            GameObject go = null; RenderTexture rt = null; Texture2D tex = null;
            try
            {
                go = new GameObject("MonkeyRagdoll test camera");
                Camera cam = go.AddComponent<Camera>();
                cam.enabled = false; cam.fieldOfView = 55f; cam.nearClipPlane = 0.05f; cam.farClipPlane = 300f;
                cam.cullingMask = ~0; cam.stereoTargetEye = StereoTargetEyeMask.None;
                rt = new RenderTexture(960, 540, 24);
                cam.targetTexture = rt;
                go.transform.position = lookAt + from;
                go.transform.LookAt(lookAt);
                cam.Render();
                RenderTexture was = RenderTexture.active;
                RenderTexture.active = rt;
                tex = new Texture2D(960, 540, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, 960, 540), 0, 0);
                tex.Apply();
                RenderTexture.active = was;
                File.WriteAllBytes(Path.Combine(dir, name + ".png"), tex.EncodeToPNG());
            }
            catch (Exception ex) { Logger.LogInfo("[selftest] picture " + name + " failed (" + ex.Message + ")."); }
            finally
            {
                if (go != null) Destroy(go);
                if (rt != null) { rt.Release(); Destroy(rt); }
                if (tex != null) Destroy(tex);
            }
        }
    }
}
