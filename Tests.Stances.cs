// The self-test for emotes and poses. Nobody wears the headset then, so the test plays the head and the hands itself (TestOwn).

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace MonkeyRagdoll
{
    public sealed partial class Plugin
    {
        private bool _testOwn;                                   // the test's head and hands count as yours
        private float _testNod, _testTremble;                    // looking down by this much; hands trembling by this many metres
        private Vector3 _testL, _testR;                          // the hands, in the world

        private void TestOwn()
        {
            Quaternion face = Quaternion.LookRotation(Vector3.ProjectOnPlane(_ownTurn * Vector3.forward, Vector3.up), Vector3.up), down = face * Quaternion.Euler(80f, 0f, 0f);
            Vector3 shake = new Vector3(Mathf.Sin(Time.time * 47f), Mathf.Sin(Time.time * 53f), 0f) * _testTremble;
            _mine.Head = face * Quaternion.Euler(_testNod, 0f, 0f);
            _mine.LeftAt = _testL + shake; _mine.RightAt = _testR - shake; _mine.Left = _mine.Right = down;
        }

        // What was seen of the monkey, frame by frame, since StSeen was called: the biggest steps, and what must never happen.
        private int _stFrames, _stHeads;
        private float _stMid, _stHand, _stBody, _stHeadTurn, _stLow, _stWrist, _stSpin, _stWire;
        private bool _stHas, _stHeadWas, _stNaN, _stTagsFree, _stTagsHeld;
        private string _stWireNote, _stDeep;
        private Vector3 _stM, _stL, _stR; private Quaternion _stB, _stH;
        private Mesh _stSkin; private readonly List<Vector3> _stPoints = new List<Vector3>(8192);

        private void StSeen()
        {
            _stFrames = _stHeads = 0; _stMid = _stHand = _stBody = _stHeadTurn = _stWrist = _stSpin = _stWire = 0f; _stLow = 99f;
            _stHas = _stNaN = _stTagsFree = _stTagsHeld = false; _stWireNote = null; _stDeep = "";
        }

        private IEnumerator StWatch(float seconds, float floor)
        {
            GorillaIK ik = _rig.GetComponent<GorillaIK>();
            float s = Size();
            for (float t = 0f; t < seconds && !Limp; t += Time.deltaTime)
            {
                yield return new WaitForEndOfFrame();
                _stFrames++;
                Quaternion b = _rigT.rotation, h = _headT.rotation;
                Vector3 m = _rigT.position + b * (WholeMid * s), l = _leftT.position, r = _rightT.position;
                float all = m.x + m.y + m.z + b.x + b.y + b.z + b.w + h.x + h.y + h.z + h.w + l.x + l.y + l.z + r.x + r.y + r.z;
                if (float.IsNaN(all) || float.IsInfinity(all)) { _stNaN = true; continue; }
                if (_stHas)
                {
                    _stMid = Mathf.Max(_stMid, (m - _stM).magnitude / s); _stHand = Mathf.Max(_stHand, (l - _stL).magnitude / s, (r - _stR).magnitude / s);
                    _stBody = Mathf.Max(_stBody, Quaternion.Angle(b, _stB)); _stHeadTurn = Mathf.Max(_stHeadTurn, Quaternion.Angle(h, _stH));
                    _stSpin += Mathf.DeltaAngle(0f, (Quaternion.Inverse(_stB) * b).eulerAngles.y);
                    if (_flipHead != _stHeadWas) _stHeads++;
                }
                _stHas = true; _stHeadWas = _flipHead; _stM = m; _stL = l; _stR = r; _stB = b; _stH = h;
                if (HoldTag()) _stTagsFree = true; else _stTagsHeld = true;
                if (ik != null) _stWrist = Mathf.Max(_stWrist, (ik.leftHand.position - l).magnitude / s, (ik.rightHand.position - r).magnitude / s);
                if (_stFrames % 4 != 0) continue;
                if (_stSkin == null) _stSkin = new Mesh();
                _stSkin.Clear(); _rig.mainSkin.BakeMesh(_stSkin, true); _stSkin.GetVertices(_stPoints);
                Matrix4x4 to = _rig.mainSkin.transform.localToWorldMatrix;
                int deepest = -1;
                for (int i = 0; i < _stPoints.Count; i++) { float y = to.MultiplyPoint3x4(_stPoints[i]).y - floor; if (y < _stLow) { _stLow = y; deepest = i; } }
                if (deepest >= 0) _stDeep = Named(deepest, _stPoints.Count, to.MultiplyPoint3x4(_stPoints[deepest])) + (Playing != null ? " in " + Playing.Id + " at " + _emoteT.ToString("0.00") : "") + ", middle " + (m.y - floor).ToString("0.00") + " m up";
                try
                {
                    // Exactly what the game would send to the others now.
                    object data = typeof(VRRig).GetMethod("SerializeWriteShared", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(_rig, null);
                    Type kind = data.GetType();
                    Vector3 at = BitPackUtils.UnpackWorldPosFromNetwork((long)kind.GetField("position").GetValue(data));
                    BitPackUtils.UnpackHandPosRotFromNetwork((long)kind.GetField("leftHandLong").GetValue(data), out Vector3 wl, out _);
                    BitPackUtils.UnpackHandPosRotFromNetwork((long)kind.GetField("rightHandLong").GetValue(data), out Vector3 wr, out _);
                    Quaternion turn = BitPackUtils.UnpackQuaternionFromNetwork((int)kind.GetField("rotation").GetValue(data));
                    _stWire = Mathf.Max(_stWire, Mathf.Max((at - _rigT.position).magnitude, Quaternion.Angle(turn, b) * 0.005f), Mathf.Max((wl - _leftT.localPosition).magnitude, (wr - _rightT.localPosition).magnitude) * 0.5f);
                }
                catch (Exception ex) { _stWireNote = (ex.InnerException ?? ex).Message; }
            }
        }

        // How low each emote gets and with what, all the way through.
        private IEnumerator EmoteLows(List<string> wrong, Emote[] all, float floor, string dir)
        {
            const int Looks = 16;
            foreach (Emote e in all)
            {
                if (Playing != e) PlayEmote(e);
                yield return Secs(0.4f);                                  // the way over from the one before
                float low = 9f; string deep = "";
                for (int k = 0; k < Looks && Playing == e; k++)
                {
                    _emoteT = e.Seconds * (k + 0.5f) / Looks;
                    yield return new WaitForEndOfFrame();
                    if (Playing != e) break;
                    if (_stSkin == null) _stSkin = new Mesh();
                    _stSkin.Clear(); _rig.mainSkin.BakeMesh(_stSkin, true); _stSkin.GetVertices(_stPoints);
                    Matrix4x4 to = _rig.mainSkin.transform.localToWorldMatrix;
                    int deepest = -1;
                    for (int i = 0; i < _stPoints.Count; i++) { float y = to.MultiplyPoint3x4(_stPoints[i]).y - floor; if (y < low) { low = y; deepest = i; } }
                    if (deepest >= 0) deep = Named(deepest, _stPoints.Count, to.MultiplyPoint3x4(_stPoints[deepest])) + " at " + _emoteT.ToString("0.00");
                }
                Note("lowest in " + e.Id + ": " + low.ToString("0.000") + " m, " + deep);
                if (low < -0.035f) wrong.Add("the emote " + e.Name + " goes " + (-low).ToString("0.00") + " m into the ground");
                if (e.Id == "lounge") { Note("lounge: " + PartLows(floor)); Shot(dir, "lounge", _rigT.position, _rigT.rotation * new Vector3(0f, 0f, 1.5f)); }
            }
        }

        private void KnowParts()
        {
            if (_baked == null) _baked = new Mesh { name = "MonkeyRagdoll fit", hideFlags = HideFlags.HideAndDontSave };
            _rig.mainSkin.BakeMesh(_baked, true); _baked.GetVertices(_verts);
            Owners(_rig.mainSkin, _rig.GetComponent<GorillaIK>());
        }

        private string PartLows(float floor)
        {
            if (_stSkin == null) _stSkin = new Mesh();
            _stSkin.Clear(); _rig.mainSkin.BakeMesh(_stSkin, true); _stSkin.GetVertices(_stPoints);
            Matrix4x4 to = _rig.mainSkin.transform.localToWorldMatrix; float[] low = new float[PartNames.Length]; string said = "";
            for (int i = 0; i < low.Length; i++) low[i] = 9f;
            if (_owner == null || _owner.Length != _stPoints.Count) return "parts not known";
            for (int i = 0; i < _stPoints.Count; i++) low[_owner[i]] = Mathf.Min(low[_owner[i]], to.MultiplyPoint3x4(_stPoints[i]).y - floor);
            for (int i = 0; i < low.Length; i++) said += (i > 0 ? ", " : "") + PartNames[i] + " " + low[i].ToString("0.000");
            return said;
        }

        private string StSaid()
        {
            return "in " + _stFrames + " frames at most " + _stMid.ToString("0.000") + " m a frame for the middle, " + _stHand.ToString("0.000") + " for a hand, " + _stBody.ToString("0.0") + " deg for the body, " + _stHeadTurn.ToString("0.0") + " for the head; lowest point "
                + _stLow.ToString("0.000") + " m over the ground (" + _stDeep + "), drawn wrist off " + _stWrist.ToString("0.000") + " m, sent off by " + _stWire.ToString("0.000") + ", own head shown or hidden " + _stHeads + " times" + (_stWireNote != null ? ", could not read what is sent: " + _stWireNote : "");
        }

        private void StJudge(List<string> wrong, string what)
        {
            Note(what + ": " + StSaid());
            if (_stNaN) wrong.Add(what + ": a place that is no number");
            if (_stMid > 0.13f || _stHand > 0.45f || _stBody > 26f) wrong.Add(what + ": it jumps");
            if (_stWrist > 0.05f) wrong.Add(what + ": the arms are not drawn where they were put");
            if (_stWire > 0.02f || _stWireNote != null) wrong.Add(what + ": what is sent to the others is not what shows");
            if (_stLow < -0.045f) wrong.Add(what + ": it goes " + (-_stLow).ToString("0.00") + " m into the ground");
        }

        // Is the monkey exactly where the game put it, and does nothing of ours linger?
        private string StOwn(Dictionary<GameObject, int> layers)
        {
            string bad = "";
            if (StanceOn || HandsBusy || _flipHead || !HoldTag()) bad += " still on";
            if (StTurned() > 0.5f) bad += " body turn off by " + StTurned().ToString("0.0") + " deg";
            if ((_rigT.position - _camT.position).magnitude > 0.5f * Size()) bad += " monkey " + (_rigT.position - _camT.position).magnitude.ToString("0.00") + " m from your eyes";
            foreach (KeyValuePair<GameObject, int> k in layers) if (k.Key != null && k.Key.layer != k.Value) { bad += " " + k.Key.name + " is on layer " + LayerMask.LayerToName(k.Key.layer) + ", not " + LayerMask.LayerToName(k.Value); break; }
            return bad;
        }

        private float StTurned() { return Quaternion.Angle(_rigT.rotation, GorillaLocomotion.GTPlayerTransform.BodyRotation); }

        private IEnumerator TestStances(List<string> wrong, string dir)
        {
            bool saved = Config.SaveOnConfigSet; Config.SaveOnConfigSet = false;
            float amount = _lookAmount.Value, spin = _spinSpeed.Value, head = _headSpinSpeed.Value;
            _lookAmount.Value = 1f; _spinSpeed.Value = 1.5f; _headSpinSpeed.Value = 1f;
            Dictionary<GameObject, int> layers = new Dictionary<GameObject, int>();
            Vector3 aside = new Vector3(-1.7f, 0.35f, 1.3f);
            string bad;

            if (!Open(_camT.position, 2.2f, out Vector3 spot, out float floor)) { wrong.Add("no open ground for the emotes and poses"); goto over; }
            Time.captureFramerate = 60;
            Put(spot + Vector3.up * 0.7f);
            yield return new WaitForSeconds(1f);
            yield return new WaitForEndOfFrame();
            foreach (Renderer r in _rigT.GetComponentsInChildren<Renderer>(true)) layers[r.gameObject] = r.gameObject.layer;
            Vector3 face = Vector3.ProjectOnPlane(_camT.forward, Vector3.up).normalized, side = Vector3.Cross(Vector3.up, face);
            _testL = new Vector3(_camT.position.x, floor + 0.07f, _camT.position.z) + face * 0.22f - side * 0.3f; _testR = _testL + side * 0.6f;
            _testNod = 20f; _testTremble = 0f;
            Note("emotes: " + EmoteBook.All.Count + "; the skin's fur " + (_rig.mainSkin.sharedMaterial != null && _rig.mainSkin.sharedMaterial.HasProperty("_Cull") ? "culls " + _rig.mainSkin.sharedMaterial.GetFloat("_Cull") : "does not say how it culls")
                + "; the head target is the head constraint: " + (_rig.headConstraint == _headT) + "; the monkey is drawn at size " + Drawn().ToString("0.00") + " of " + Size().ToString("0.00"));

            // ---- emotes: every one for a moment, straight from one into the next, then a clean end
            if (EmoteBook.All.Count == 0) wrong.Add("there are no emotes");
            else
            {
                KnowParts();
                StSeen();
                Emote[] all = EmoteBook.All.ToArray();
                for (int i = 0; i < all.Length; i++)
                {
                    PlayEmote(all[i]);
                    if (Playing != all[i]) { wrong.Add("the emote " + all[i].Name + " did not start"); continue; }
                    yield return StWatch(0.9f, floor);
                    if (i % 3 == 0) Shot(dir, "emote-" + all[i].Id, _rigT.position, aside);
                }
                StJudge(wrong, "emotes, one into the next");
                yield return EmoteLows(wrong, all, floor, dir);
                if (_stTagsFree) wrong.Add("own tags are not held back while an emote shows");
                Emote once = null; foreach (Emote e in all) if (!e.Loop) once = e;
                if (once != null)
                {
                    if (Playing != once) PlayEmote(once); else { StopEmote(); yield return null; PlayEmote(once); }
                    StSeen(); yield return StWatch(once.Seconds + 0.7f, floor);
                    StJudge(wrong, "the one-shot " + once.Name);
                    if (Playing != null) wrong.Add("a one-shot does not end by itself");
                }
                else { StopEmote(); StSeen(); yield return StWatch(0.7f, floor); }
                bad = StOwn(layers); if (bad.Length > 0) wrong.Add("after the emotes:" + bad);

                // two metres aside at once, and a jump off a block: it stands on the ground under you
                PlayEmote(all[0]); yield return StWatch(0.6f, floor);
                GameObject step = Block(spot + side * 1.6f + Vector3.up * 0.15f, new Vector3(1.2f, 0.3f, 1.2f));
                Put(spot + side * 1.6f + Vector3.up * 1f); yield return null; yield return new WaitForEndOfFrame();
                float high = _rigT.position.y + (_rigT.rotation * WholeMid).y - floor; StSeen(); yield return StWatch(0.6f, floor);
                Note("an emote on a block 0.3 m high: middle " + high.ToString("0.00") + " m over the ground right after the teleport, then " + (_stM.y - floor).ToString("0.00"));
                if (_stM.y - floor < 0.45f) wrong.Add("an emote does not stand on a block");
                Destroy(step); StSeen(); yield return StWatch(0.8f, floor); StJudge(wrong, "an emote when the block is taken away");
                StopEmote(); yield return StWatch(0.5f, floor);
                Put(spot + Vector3.up * 0.7f); yield return new WaitForSeconds(0.6f);
            }

            // ---- the poses, with the test's own head and hands
            Act[] acts = { Act.Handstand, Act.LookBody, Act.Spin, Act.HeadSpin };
            string[] names = { "handstand", "body follows your look", "spin", "head spin" };
            _testOwn = true;
            for (int k = 0; k < 4; k++)
            {
                StSeen(); _testNod = 20f; _testTremble = k == 0 ? 0.003f : 0f;
                _ask[(int)acts[k]] = true;
                yield return StWatch(1f, floor);
                if (!MoveIsOn(acts[k])) { wrong.Add(names[k] + " did not start"); continue; }
                bool still = HandsBusy;
                if (still != (k == 2)) wrong.Add(names[k] + ": hands busy is " + still);
                if (k != 2)
                {
                    float off = Mathf.Max((_leftT.position - _mine.LeftAt).magnitude, (_rightT.position - _mine.RightAt).magnitude, Mathf.Max(Quaternion.Angle(_leftT.rotation, _mine.Left), Quaternion.Angle(_rightT.rotation, _mine.Right)) * 0.01f);
                    if (off > 0.002f) wrong.Add(names[k] + ": the hands are not your own (off by " + off.ToString("0.000") + ")");
                }
                if (k == 0)
                {
                    float over = Vector3.Angle(_rigT.up, Vector3.down), reach = (_rig.GetComponent<GorillaIK>().leftUpperArm.position - _leftT.position).magnitude / Size();
                    Note("handstand: " + over.ToString("0") + " deg from upside down, shoulder to hand " + reach.ToString("0.00") + " m, clothes hidden from your own eyes " + _bare.Count);
                    if (over > 15f || reach < 0.6f || reach > 0.82f) wrong.Add("the handstand does not stand on its hands");
                }
                if (k == 1)
                {
                    float worst = 0f;
                    for (int f = 0; f < 240; f++)
                    {
                        _testNod = 20f + 150f * Mathf.Sin(f / 240f * Mathf.PI);
                        yield return StWatch(0.001f, floor);
                        worst = Mathf.Max(worst, (_rigT.position + _rigT.rotation * (_neck * Size()) - (_ownAt + _ownTurn * (_neck * Size()))).magnitude);
                        if (f == 50) Shot(dir, "stance-look-down", _rigT.position, aside);
                        if (f == 120) Shot(dir, "stance-look-over", _rigT.position, aside);
                    }
                    Note("body follows your look: down to 170 deg and back, the neck moves " + worst.ToString("0.000") + " m");
                    if (worst > 0.01f) wrong.Add("body follows your look: the neck does not stay where it is");
                }
                if (k == 3)
                {
                    float drift = 0f, turned = 0f; Quaternion was = _headT.rotation;
                    for (int i = 0; i < 60; i++)
                    {
                        yield return StWatch(0.001f, floor);
                        turned += Quaternion.Angle(was, _headT.rotation); was = _headT.rotation;
                        drift = Mathf.Max(drift, (_rigT.position - _ownAt).magnitude);
                    }
                    Note("head spin: " + turned.ToString("0") + " deg in a second, the body moves " + drift.ToString("0.000") + " m");
                    if (turned < 250f || drift > 0.03f) wrong.Add("the head spin is not right");
                }
                else yield return StWatch(k == 2 ? 2f : 0.8f, floor);
                if (k == 2) { Note("spin: turned " + _stSpin.ToString("0") + " deg"); if (Mathf.Abs(_stSpin) < 700f) wrong.Add("it does not spin"); }
                Shot(dir, "stance-" + acts[k], _rigT.position + Vector3.up * 0.2f, aside);
                Shot(dir, "stance-" + acts[k] + "-yours", _camT.position + _camT.forward, -_camT.forward);
                _testNod = 20f;
                _ask[(int)acts[k]] = true;
                yield return StWatch(1.3f, floor);
                StJudge(wrong, names[k]);
                if (k == 2 ? !_stTagsHeld : _stTagsHeld) wrong.Add(names[k] + ": own tags are " + (k == 2 ? "not " : "") + "held back");
                _testOwn = false; yield return null; yield return null; yield return new WaitForEndOfFrame();
                bad = StOwn(layers); if (bad.Length > 0) wrong.Add("after the " + names[k] + ":" + bad);
                _testOwn = true;
            }

            // ---- from pose to pose, a flip on top, the spaz on top
            StSeen();
            foreach (Act a in new[] { Act.Handstand, Act.LookBody, Act.Spin, Act.Handstand }) { _ask[(int)a] = true; yield return StWatch(0.5f, floor); }
            StJudge(wrong, "one pose into the next");
            bool flew = AskFlip();
            StSeen(); yield return StWatch(_flip.Leaves + 1.4f, floor);
            for (int i = 0; i < 120 && Flipping; i++) yield return StWatch(0.001f, floor);
            yield return StWatch(0.6f, floor);
            Note("a backflip out of a handstand: began " + flew + ", fell " + Limp + ", " + StSaid());
            if (!flew || Limp || !MoveIsOn(Act.Handstand) || Vector3.Angle(_rigT.up, Vector3.down) > 15f) wrong.Add("the handstand does not come back after a backflip");
            if (_stNaN || _stMid > 0.15f || _stBody > 30f) wrong.Add("a backflip out of a handstand jumps");
            _ask[(int)Act.Spaz] = true; StSeen(); yield return StWatch(1f, floor); _ask[(int)Act.Spaz] = true;
            Note("the spaz on a handstand: " + StSaid());
            if (_stNaN || _overlayBroken) wrong.Add("the spaz does not go with a handstand");
            yield return StWatch(0.6f, floor);

            // ---- a fall out of a handstand: at once, and everything is put back
            Vector3 at0 = _rigT.position + _rigT.rotation * (BodyMid * Size());
            _testOwn = false;
            bool dropped = GoLimp(false);
            float moved = dropped && _go[Torso] != null ? (_go[Torso].transform.position + _go[Torso].transform.rotation * _bodyCentre - at0).magnitude : 99f;
            yield return new WaitForSeconds(0.7f);
            bool off0 = !StanceOn;
            if (Limp) GetUp();
            yield return new WaitForSeconds(0.6f); yield return new WaitForEndOfFrame();
            bad = StOwn(layers);
            Note("a fall out of a handstand: fell " + dropped + ", starts " + moved.ToString("0.00") + " m from where the body was shown, pose off " + off0 + (bad.Length > 0 ? ", afterwards:" + bad : ", all put back"));
            if (!dropped || !off0 || moved > 0.15f || bad.Length > 0) wrong.Add("a fall out of a handstand is not right");
            if (_overlayBroken) wrong.Add("the poses were switched off by an error");

            over:
            Time.captureFramerate = 0;
            _testOwn = false; _testTremble = 0f;
            EndStances();
            if (_stSkin != null) { Destroy(_stSkin); _stSkin = null; }
            _lookAmount.Value = amount; _spinSpeed.Value = spin; _headSpinSpeed.Value = head;
            Config.SaveOnConfigSet = saved;
        }
    }
}
