// The studio: a white room far above the map where you make your own emotes.
//
// Your monkey in the map stays where it was, sitting calmly, and that is what the others see. You float in the room (nothing to
// touch) or stand on its floor. The mirrors are no cameras: behind each glass is the same room once more, and in it a second
// monkey under a parent that is mirrored, so it costs little and looks right to both eyes.
//
// Right A records and stops, left X plays and stops. Floating, the left grip turns and lifts the whole monkey (StudioSteer).
// The sums (what a recorded moment is, how it is put back, smoothing, loops) are in StudioMath at the end, without the game.

using System;
using System.Collections.Generic;
using System.Reflection;
using GorillaLocomotion;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR;

namespace MonkeyRagdoll
{
    public sealed partial class Plugin
    {
        internal static bool StudioOn;                               // you are in the white room (and on the way back, until your monkey follows you again)
        internal static bool StudioHolds;                            // you hang still there (no floor): the game's own movement is skipped

        private const float StudioLongest = 20f, StudioBack = 0.2f, StudioCalm = 0.3f;

        // ---- the way back
        private Vector3 _sdHome;                                     // your eyes
        private float _sdHomeYaw, _sdHomeReach, _sdHomeGround;       // which way you looked; how far your lower hand hung below your eyes; the ground
        private bool _sdInRoom, _sdLeaving, _sdTagged, _sdLocked;
        private string _sdRoomName = "";
        private readonly List<GTZone> _sdZones = new List<GTZone>();
        private RigidbodyConstraints _sdLocks;
        private float _sdLeft, _sdCheckZones, _sdNoHeadset;

        // ---- your monkey: standing in the map, and as the game would show it at you
        private RigHold _sdFrom, _sdCalm, _sdLive;
        private Quaternion _sdNeck = Quaternion.identity;
        private float _sdCalmT, _sdScale;
        private StudioMath.Monkey _sdNow;                            // you, in world places, this frame
        private readonly VRMap[] _sdFingers = new VRMap[6];
        private readonly float[] _sdBent = new float[6], _sdShownBent = new float[6];
        private bool _sdStepFailed;

        // ---- the room and its monkeys
        private StudioRoom _sdRoom;
        private MonkeyCopy _sdSelf, _sdShown;                        // you as you see yourself; what the mirrors show
        private readonly MonkeyCopy[] _sdMirrors = new MonkeyCopy[4];
        private int _sdMade;
        private bool _sdNoCopies, _sdFloor;

        // ---- floating: turning and lifting the monkey
        private Quaternion _sdTilt = Quaternion.identity, _sdTiltNow = Quaternion.identity, _sdGripTurn = Quaternion.identity;
        private Vector3 _sdLift, _sdLiftNow, _sdGripAt;
        private float _sdFollowLook, _sdArmHeld, _sdTall;
        private bool _sdGrip, _sdLevel, _sdUprightWas;
        private EmotePose _sdArm;                                    // the left arm as it was when the grip closed
        private float _sdCalmThumb, _sdCalmIndex, _sdCalmMiddle;     // the left fingers before the hand closed around the grip
        private Func<bool> _sdMenuHasHands;

        // ---- the take
        private StudioState _sdState = StudioState.Off;
        private readonly EmotePose[] _sdTake = new EmotePose[(int)(StudioLongest * StudioMath.Rate) + 1], _sdSmooth = new EmotePose[(int)(StudioLongest * StudioMath.Rate) + 1];
        private EmotePose[] _sdBaked;
        private int _sdFrames;
        private float _sdClock, _sdCount, _sdFromT, _sdToT, _sdPlayT;
        private bool _sdPlaying, _sdLoop, _sdStale, _sdHaveLast;
        private EmotePose _sdLast;                                   // the monkey a frame ago, in the room
        private Vector3 _sdSpot; private float _sdYaw;               // where you stood and which way you faced when the recording started
        private Vector3 _sdStage; private float _sdStageYaw;         // review: where the monkey plays
        private Emote _sdPreview;
        private string _sdName = "";
        private StudioButton _sdA, _sdX;
        private bool _sdTouchL, _sdTouchR;

        private Func<StudioMath.Monkey, StudioMath.Monkey> _fakeLive;        // self-test only: you, moved by the test
        private bool? _fakeUpright;

        private StudioInfo StudioNow
        {
            get
            {
                StudioInfo i = default;
                i.State = StudioOn && !_sdLeaving ? _sdState : StudioState.Off;
                i.Countdown = Mathf.Max(0f, _sdCount);
                i.Recorded = i.State == StudioState.Recording ? Mathf.Min(_sdClock, StudioLongest) : 0f;
                i.Most = StudioLongest;
                i.Length = TakeLength; i.From = _sdFromT; i.To = _sdToT;
                i.Playhead = i.State == StudioState.Review && _sdPreview != null ? StudioMath.TakeTime(_sdPreview.Loop, _sdFromT, _sdToT, _sdPlayT) : 0f;
                i.Playing = _sdPlaying; i.Loop = _sdLoop; i.Floor = _sdFloor; i.Name = _sdName;
                return i;
            }
        }

        private float TakeLength { get { return _sdFrames < 2 ? 0f : (_sdFrames - 1) / StudioMath.Rate; } }

        private void SetUpStudio()
        {
            // Being tagged while you are away ends the studio. The game says so by calling this on your side.
            try { new Harmony("monkeyragdoll.studio").Patch(AccessTools.Method(AccessTools.TypeByName("RoomSystem"), "SetTaggedTime"), postfix: new HarmonyMethod(AccessTools.Method(typeof(Plugin), nameof(StudioTagged)))); }
            catch (Exception ex) { Logger.LogWarning("The studio will not notice when you are tagged (" + ex.Message + ")."); }
            // Hands on the studio's floor: the game would send each tap to the others as a sound at your standing monkey.
            try { new Harmony("monkeyragdoll.studio").Patch(AccessTools.Method(typeof(GorillaTagger), "ProcessHandTapping"), prefix: new HarmonyMethod(AccessTools.Method(typeof(Plugin), nameof(StudioTaps)))); }
            catch (Exception ex) { _sdNoFloor = true; Logger.LogWarning("The studio has no floor in this game version (" + ex.Message + ")."); }
            // While the hand is on the menu, the grip is meant for the menu.
            try
            {
                _sdMenuHasHands = () => MenuOpen && _menuView.Place != MenuPlace.Monitor && MenuView.OnMenu;
            }
            catch (Exception ex) { Logger.LogWarning("The studio cannot tell when your hand is on the menu (" + ex.Message + ")."); }
        }

        private bool _sdNoFloor;
        private static void StudioTagged() { if (_me != null && StudioOn) _me._sdTagged = true; }
        private static bool StudioTaps() { return !StudioOn; }

        // ------------------------------------------------------------------ going there

        private void EnterStudio()
        {
            if (StudioOn) return;
            string no;
            try { no = StudioOpen(); }
            catch (Exception ex)
            {
                no = ex.Message;
                if (StudioOn) StudioDrop("it could not be opened"); else StudioClear();
            }
            if (no == null) { _bindNote = ""; Logger.LogInfo("Studio open."); MenuAlong(); return; }
            _bindNote = "The studio did not open: " + no + ".";
            Logger.LogInfo(_bindNote);
        }

        // null = you are there, else why not.
        private string StudioOpen()
        {
            if (Limp) return "get up first";
            if (!_bound || _player != GTPlayer.Instance || _rig == null) return "the game is not ready yet";
            if (!(_fakeWorn ?? (XRSettings.isDeviceActive || _testing))) return "it needs the headset";
            Rigidbody prb = _player.playerRigidBody;
            if (prb == null || prb.isKinematic) return "the game is holding you right now";
            if (!_canHold || !Ticks()) return "you cannot be held in place in this game version";
            if (!_tagsHeld && Photon.Pun.PhotonNetwork.InRoom) return "your tags cannot be held back in this game version";
            if (MonkeyAway) return "another mod is holding your monkey, close its replay first";
            if (_player.isClimbing || _rig.grabbedRopeIndex != -1) return "let go of what you are holding first";
            if (GTPlayerTransform.Up.y < 0.999f) return "it only opens where down is down";
            float s = Mathf.Clamp(_rig.scaleFactor, 0.05f, 20f);
            if (!Physics.Raycast(_camT.position, Vector3.down, out RaycastHit ground, 3f * s, _player.locomotionEnabledLayers.value, QueryTriggerInteraction.Ignore)) return "stand on the ground first";
            Shader plain = Shader.Find("Universal Render Pipeline/Unlit");
            if (plain == null) return "this game version has nothing to draw it with";
            if (!StudioSpace(_camT.position, out Vector3 place)) return "no empty space was found for it";

            // What the others see now, and what they will see: your monkey sits down where it is.
            RigHold shown = RigHold.Of(this);
            CloseWheel();
            if (Flipping) EndFlip();
            _spaz = false; _spazMix = 0f; _bodyJerk = _headJerk = Quaternion.identity;
            EndStances();
            _taggedUntil = 0f; _guarding = false;
            if (_overlaid)                                           // the game's step has to start from your own turns, not the shown ones
            {
                _overlaid = false;
                _rigT.rotation = GTPlayerTransform.BodyRotation;
                _headT.rotation = _ownHead; _leftT.rotation = _ownLeft; _rightT.rotation = _ownRight;
            }
            Quaternion face = Quaternion.Euler(0f, StudioMath.Yaw(GTPlayerTransform.BodyRotation), 0f);
            _sdScale = s;
            _sdFrom = shown;
            _sdCalm = shown;
            _sdCalm.Turn = face;
            _sdCalm.At = new Vector3(shown.At.x, ground.point.y + (StudioMath.Stand - StudioMath.Middle.y) * s, shown.At.z);
            _sdCalm.HeadR = Quaternion.identity;
            _sdCalm.LeftP = new Vector3(-0.100f, -0.299f, 0.092f); _sdCalm.LeftR = new Quaternion(0.333f, 0.611f, 0.583f, -0.419f);     // a real monkey's resting hands
            _sdCalm.RightP = new Vector3(0.100f, -0.299f, 0.092f); _sdCalm.RightR = new Quaternion(-0.333f, 0.611f, 0.583f, 0.419f);
            _sdCalmT = 0f;
            VRMap[] all = { _rig.leftThumb, _rig.leftIndex, _rig.leftMiddle, _rig.rightThumb, _rig.rightIndex, _rig.rightMiddle };
            for (int i = 0; i < 6; i++) { _sdFingers[i] = all[i]; _sdBent[i] = all[i] != null ? all[i].calcT : 0f; }

            _sdHome = _camT.position; _sdHomeYaw = StudioMath.Yaw(_camT.rotation);
            _sdHomeGround = ground.point.y; _sdHomeReach = StudioReach();
            _sdInRoom = Photon.Pun.PhotonNetwork.InRoom;
            _sdRoomName = _sdInRoom ? Photon.Pun.PhotonNetwork.CurrentRoom.Name : "";
            _sdZones.Clear();
            if (ZoneManagement.instance != null) _sdZones.AddRange(ZoneManagement.instance.activeZones);
            _sdTagged = _sdLeaving = _sdStepFailed = _sdNoCopies = _sdFloor = false;
            _sdCheckZones = _sdNoHeadset = 0f; _sdMade = 0;
            _sdTilt = _sdTiltNow = Quaternion.identity; _sdLift = _sdLiftNow = Vector3.zero;
            _sdFollowLook = _sdArmHeld = 0f; _sdGrip = _sdLevel = false; _sdUprightWas = true;
            _sdFrames = 0; _sdPreview = null; _sdPlaying = false; _sdName = ""; _sdHaveLast = false;
            _sdA = _sdX = new StudioButton { Down = true };          // what is still held from the menu does not count
            _sdState = StudioState.Ready;

            _sdRoom = new StudioRoom(plain, place, face, s, StudioLayer(_player.locomotionEnabledLayers.value));
            if (!Follow(_rig, false)) { StudioClear(); return "your monkey could not be left standing"; }
            StudioOn = true;                                         // from here on your own tags are held back
            _sdLive = RigHold.Of(this); _sdNeck = _headT.rotation;
            if (!StudioLive(0f)) { StudioStand(0f); StudioDrop("the game's monkey step failed"); return "the game's monkey step failed"; }
            StudioStand(0f);
            Vector3 mid = _sdNow.Body + _sdNow.BodyTurn * (StudioMath.Middle * s);
            StudioGo(place + Vector3.up * (StudioMath.Stand * s + _camT.position.y - mid.y));
            StudioLock();
            StudioStand(0f);
            _sdTall = StudioMath.Stand;
            return null;
        }

        // A spot high above the map with nothing in it. To the side as well: Slopalytics builds its camera room straight above you.
        private static bool StudioSpace(Vector3 from, out Vector3 place)
        {
            foreach (float high in new[] { 1000f, 1700f, 2500f })
            {
                place = from + new Vector3(120f, high, 80f);
                if (!Physics.CheckSphere(place, 40f, ~0, QueryTriggerInteraction.Collide)) return true;
            }
            place = from;
            return false;
        }

        private static int StudioLayer(int stand)
        {
            for (int i = 0; i < 32; i++) if ((stand & (1 << i)) != 0) return i;
            return 0;
        }

        // How far below your eyes your lower hand hangs.
        private float StudioReach()
        {
            Transform l = _player.LeftHandRef.controllerTransform, r = _player.RightHandRef.controllerTransform;
            return l == null || r == null ? 0f : _camT.position.y - Mathf.Min(l.position.y, r.position.y);
        }

        // Your eyes to this place, everything the game remembers about where you were brought along.
        private void StudioGo(Vector3 eyes)
        {
            _player.TeleportTo(eyes, _player.transform.rotation, false, true);
            BringAnchor();
            Fresh(_player.playerRigidBody, Vector3.zero);
            StudioSweeps();
        }

        // The game looks for monkeys to tag between where your hands were and where they are. That line must not cross the map.
        private static FieldInfo[] _sdSweeps;
        private void StudioSweeps()
        {
            GorillaTagger t = GorillaTagger.Instance;
            if (t == null) return;
            try
            {
                if (_sdSweeps == null) _sdSweeps = new[] { AccessTools.Field(typeof(GorillaTagger), "lastLeftHandPositionForTag"), AccessTools.Field(typeof(GorillaTagger), "lastRightHandPositionForTag"), AccessTools.Field(typeof(GorillaTagger), "lastBodyPositionForTag"), AccessTools.Field(typeof(GorillaTagger), "lastHeadPositionForTag") };
                _sdSweeps[0]?.SetValue(t, t.leftHandTransform.position); _sdSweeps[1]?.SetValue(t, t.rightHandTransform.position);
                _sdSweeps[2]?.SetValue(t, _player.bodyCollider.transform.position); _sdSweeps[3]?.SetValue(t, _player.headCollider.transform.position);
            }
            catch (Exception ex) { if (_toldOf.Add("sweeps")) Logger.LogWarning("The game's tag reach could not be moved along (" + ex.Message + ")."); }
        }

        // Held still without being frozen: locked axes, as while limp (GoLimp).
        private void StudioLock()
        {
            Rigidbody prb = _player.playerRigidBody;
            if (!_sdLocked) { _sdLocks = prb.constraints; _sdLocked = true; }
            prb.linearVelocity = Vector3.zero; prb.angularVelocity = Vector3.zero;
            prb.constraints = RigidbodyConstraints.FreezeAll;
            StudioHolds = true;
        }

        private void StudioUnlock()
        {
            StudioHolds = false;
            if (!_sdLocked) return;
            _sdLocked = false;
            try { if (_player != null && _player.playerRigidBody != null) _player.playerRigidBody.constraints = _sdLocks; } catch { }
        }

        // ------------------------------------------------------------------ and back

        private void LeaveStudio()
        {
            if (!StudioOn || _sdLeaving) return;
            if (_player == null || _rig == null || _camT == null || _player != GTPlayer.Instance) { StudioDone(); return; }
            try
            {
                StudioHome();
                // For a moment the shown monkey runs from where it sat to where you are; then the game has it back.
                _sdLeaving = true; _sdLeft = 0f; _sdState = StudioState.Off;
                Logger.LogInfo("Back from the studio.");
            }
            catch (Exception ex) { Logger.LogWarning("Leaving the studio went wrong (" + ex.Message + ")."); StudioDone(); }
        }

        // You, back to where you stood and the way you faced, standing still.
        private void StudioHome()
        {
            StudioUnlock();
            StudioClear();
            _leftFrom = _camT.position;
            _player.Turn(Mathf.DeltaAngle(StudioMath.Yaw(_camT.rotation), _sdHomeYaw));
            // Hands that hang lower than when you left would be in the ground: then you come back that much higher, on your hands.
            float reach = StudioReach(), room = Mathf.Max(_sdHomeReach, _sdHome.y - _sdHomeGround);
            StudioGo(_sdHome + Vector3.up * Mathf.Clamp(reach - room, 0f, 0.6f * _sdScale));
            _seenHead = _camT.position; _landSpeed = Vector3.zero;
            _pulls = 0; _pullWorst = 0f; _pullWhere = "";
            _guarding = true; _guardUntil = Time.realtimeSinceStartup + 0.5f;
            _rig.syncPos = _sdCalm.At;
            RigHold.Between(_sdFrom, _sdCalm, Ease(_sdCalmT)).Put(this);             // the teleport moved your monkey along
            MenuAlong();
        }

        // A floating menu that stays where it is would be left behind in the other place.
        private void MenuAlong() { if (MenuOpen && _menuView.Place == MenuPlace.Floating && !_menuView.InSight) _menuView.PutInFront(); }

        private void StudioBackStep(float dt)
        {
            _sdLeft += dt / StudioBack;
            bool good = StudioLive(dt);
            if (!good || _sdLeft >= 1f || (_sdLive.At - _sdCalm.At).sqrMagnitude > 9f * _sdScale * _sdScale) { StudioDone(); return; }
            RigHold now = RigHold.Between(_sdCalm, _sdLive, Ease(_sdLeft));
            now.Put(this);
            _rig.syncPos = now.At;
        }

        // At once, whatever state it is in: your monkey is yours again and nothing is left.
        private void StudioDone()
        {
            StudioUnlock();
            StudioClear();
            _sdState = StudioState.Off; _sdLeaving = false;
            if (StudioOn) _settleUntil = Time.time + _settleFor;
            StudioOn = false;
            _watched = false; _overlaid = false;
            try { if (_rig != null && !_rig.PostTickRunning) Follow(_rig, true); }
            catch (Exception ex) { Logger.LogWarning("Your monkey could not be handed back to the game (" + ex.Message + ")."); }
        }

        /// <summary>For when something else ended it (the game moved you, the mod was switched off): no time for a smooth end.</summary>
        private void StudioDrop(string why)
        {
            if (!StudioOn) return;
            Logger.LogInfo("Studio closed: " + why + ".");
            try
            {
                bool there = _player != null && _rig != null && _camT != null && _sdRoom != null && _sdRoom.Root != null && (_camT.position - _sdRoom.Root.position).sqrMagnitude < 400f * _sdScale * _sdScale;
                if (there) StudioHome();                             // still in the room: not left up there
            }
            catch (Exception ex) { Logger.LogWarning("The way back from the studio failed (" + ex.Message + ")."); }
            StudioDone();
        }

        private void StudioClear()
        {
            _sdSelf?.Destroy(); _sdShown?.Destroy();
            _sdSelf = _sdShown = null;
            for (int i = 0; i < 4; i++) { _sdMirrors[i]?.Destroy(); _sdMirrors[i] = null; }
            _sdRoom?.Destroy();
            _sdRoom = null;
            _sdFloor = false;
        }

        // ------------------------------------------------------------------ every frame: buttons and clocks

        private struct StudioButton
        {
            public bool Down, Good; public float For;

            // Counts when it is let go, was not held long, and nothing else that makes it a bind (the menu's) was down with it.
            public bool Pressed(bool down, bool alone, float dt)
            {
                if (down && !Down) { Good = true; For = 0f; }
                if (down) { For += dt; if (!alone || For > 0.8f) Good = false; }
                bool hit = !down && Down && Good;
                Down = down;
                return hit;
            }
        }

        private void StudioTick(float dt)
        {
            if (_sdLeaving) return;
            GorillaTagger tagger = GorillaTagger.Instance;
            if (_player != GTPlayer.Instance || tagger == null || tagger.offlineVRRig != _rig || _sdRoom == null) { StudioDrop("the game changed your player"); return; }
            string over = StudioOver(dt);
            if (over != null) { Logger.LogInfo("Studio closed: " + over + "."); LeaveStudio(); return; }

            bool a = _sdA.Pressed(IsDown(0), !IsDown(1) && !IsDown(2) && !IsDown(3) && !IsDown(7) && !_used[0], dt);
            bool x = _sdX.Pressed(IsDown(2), !IsDown(0) && !IsDown(1) && !IsDown(3) && !IsDown(6) && !_used[2], dt);
            if (a) { if (_sdState == StudioState.Countdown || _sdState == StudioState.Recording) StudioStop(); else StudioRecord(); }
            else if (x && _sdState == StudioState.Review) StudioPlay(!_sdPlaying);

            if (_sdState == StudioState.Countdown)
            {
                int was = Mathf.CeilToInt(_sdCount);
                _sdCount -= dt;
                if (_sdCount <= 0f) StudioRoll();
                else if (Mathf.CeilToInt(_sdCount) != was) Buzz(tagger);
            }
            _sdRoom.Lamps(_sdState == StudioState.Countdown ? 4 - Mathf.Clamp(Mathf.CeilToInt(_sdCount), 1, 3) : _sdState == StudioState.Recording ? 3 : 0, _sdState == StudioState.Recording);

            // On the floor your hands feel it, as they do in the map (the game's own taps are off here).
            bool l = _sdFloor && _player.IsHandTouching(true), r = _sdFloor && _player.IsHandTouching(false);
            try
            {
                if (l && !_sdTouchL) tagger.StartVibration(true, tagger.tapHapticStrength * 0.5f, tagger.tapHapticDuration);
                if (r && !_sdTouchR) tagger.StartVibration(false, tagger.tapHapticStrength * 0.5f, tagger.tapHapticDuration);
            }
            catch { }
            _sdTouchL = l; _sdTouchR = r;
        }

        // Why it has to end, or null.
        private string StudioOver(float dt)
        {
            if (_sdTagged) return "you were tagged";
            bool inRoom = Photon.Pun.PhotonNetwork.InRoom;
            if (inRoom != _sdInRoom) return inRoom ? "you joined a lobby" : "you left the lobby";
            _sdCheckZones -= dt;
            if (_sdCheckZones <= 0f)
            {
                _sdCheckZones = 0.5f;
                if (inRoom && Photon.Pun.PhotonNetwork.CurrentRoom.Name != _sdRoomName) return "the lobby changed";
                if (ZoneManagement.instance != null)
                {
                    List<GTZone> now = ZoneManagement.instance.activeZones;
                    bool same = now.Count == _sdZones.Count;
                    for (int i = 0; same && i < now.Count; i++) same = now[i] == _sdZones[i];
                    if (!same) return "the map changed";
                }
            }
            _sdNoHeadset = _testing || (_fakeWorn ?? XRSettings.isDeviceActive) ? 0f : _sdNoHeadset + dt;
            if (_sdNoHeadset > 1f) return "the headset is gone";
            if (Mathf.Abs(_rig.scaleFactor - _sdScale) > 0.02f * _sdScale) return "your size changed";
            if (_player.playerRigidBody == null || _player.playerRigidBody.isKinematic) return "something else is holding you";
            return null;
        }

        // ------------------------------------------------------------------ every frame, once the game has moved you (from LateStep)

        private void StudioStep(float dt)
        {
            if (_player == null || _rig == null || _camT == null) { StudioDone(); return; }
            try
            {
                if (_sdLeaving) { StudioBackStep(dt); return; }
                if (_sdRoom == null || _sdRoom.Root == null) { StudioDrop("the room is gone"); return; }
                Vector3 eyes = _sdRoom.In(_camT.position);
                if (eyes.sqrMagnitude > 144f) { _sdRoom.Destroy(); _sdRoom = null; StudioDrop("the game took you somewhere else"); return; }
                if (_rig.PostTickRunning) { Follow(_rig, false); StudioStand(dt); LeaveStudio(); return; }      // another mod gave it back to the game
                if (StudioHolds) StudioHang(eyes, dt);
                else if (Mathf.Abs(eyes.x) > StudioRoom.Half + 0.2f || Mathf.Abs(eyes.z) > StudioRoom.Half + 0.2f || eyes.y < -0.1f || eyes.y > StudioRoom.High + 0.2f) StudioGo(StudioStanding(Vector3.zero));

                bool good = StudioLive(dt);
                StudioStand(dt);
                if (!good) { Logger.LogWarning("The studio cannot go on without the game's monkey step."); LeaveStudio(); return; }
                StudioCopies();
                StudioShow(dt);
            }
            catch (Exception ex)
            {
                Logger.LogWarning("The studio broke (" + ex.Message + ").");
                StudioDrop("something went wrong");
            }
        }

        // Floating. The game's own step does not run, so what it would keep up to date is done here: where your head was, the
        // monkey's hands, the body's turn. You are kept inside the room, and brought to standing height when asked to.
        private void StudioHang(Vector3 eyes, float dt)
        {
            Rigidbody prb = _player.playerRigidBody;
            Transform head = _player.headCollider.transform;
            Vector3 push = Vector3.zero;
            const float edge = StudioRoom.Half - 0.4f;
            push.x = Mathf.Clamp(eyes.x, -edge, edge) - eyes.x; push.z = Mathf.Clamp(eyes.z, -edge, edge) - eyes.z;
            if (_sdLevel)
            {
                float off = StudioMath.Stand - _sdTall;
                push.y = Mathf.Clamp(off, -0.8f * dt, 0.8f * dt);
                _sdTall += push.y;
                if (Mathf.Abs(off) < 0.001f) _sdLevel = false;
            }
            if (push.sqrMagnitude > 1e-10f)
            {
                Transform pt = _player.transform;
                pt.position += _sdRoom.Root.rotation * push * _sdScale;
                prb.position = pt.position;
            }
            _player.lastHeadPosition = head.position;
            ref readonly GTPlayer.HandState l = ref _player.LeftHandRef;
            ref readonly GTPlayer.HandState r = ref _player.RightHandRef;
            if (l.handFollower != null) l.handFollower.SetPositionAndRotation(l.GetCurrentHandPosition(), l.controllerTransform.rotation * l.handRotOffset);
            if (r.handFollower != null) r.handFollower.SetPositionAndRotation(r.GetCurrentHandPosition(), r.controllerTransform.rotation * r.handRotOffset);
            Transform body = _player.bodyCollider.transform;
            body.SetPositionAndRotation(head.position + head.rotation * _player.bodyOffset * _player.scale + GTPlayerTransform.Down * (_player.bodyCollider.height * 0.5f * _player.scale),
                Quaternion.FromToRotation(head.up, GTPlayerTransform.Up) * head.rotation);
        }

        // The game places your monkey at you: read that pose. It starts from the turns it left there a frame ago, not from the ones
        // of the monkey that stands in the map. Afterwards the monkey is at you: StudioStand has to follow in the same step.
        private bool StudioLive(float dt)
        {
            if (_sdStepFailed) return false;
            _sdLive.Put(this);
            Transform neck = _rig.headConstraint;
            Quaternion neckWas = neck != null ? neck.rotation : Quaternion.identity;
            if (neck != null) neck.rotation = _sdNeck;
            try { _rig.leftHandLink.RejectGrabsFor(0.5f); _rig.rightHandLink.RejectGrabsFor(0.5f); } catch { }
            try { _rig.PostTick(); }
            catch (Exception ex) { _sdStepFailed = true; Logger.LogWarning("The game's monkey step failed in the studio (" + ex.Message + ")."); }
            _sdLive = RigHold.Of(this);
            _sdNeck = _headT.rotation;
            if (neck != null) neck.rotation = neckWas;
            if (_sdStepFailed) return false;
            StudioMath.Monkey m = default;
            _rigT.GetPositionAndRotation(out m.Body, out m.BodyTurn);
            _headT.GetPositionAndRotation(out m.HeadAt, out m.Head);
            _leftT.GetPositionAndRotation(out m.Left, out m.LeftTurn);
            _rightT.GetPositionAndRotation(out m.Right, out m.RightTurn);
            float k = dt > 0f ? 1f - Mathf.Exp(-dt * 25f) : 1f;     // the game's own values jump between open and shut
            for (int i = 0; i < 6; i++) if (_sdFingers[i] != null) _sdBent[i] = Mathf.Lerp(_sdBent[i], Mathf.Clamp01(_sdFingers[i].calcT), k);
            m.LThumb = _sdBent[0]; m.LIndex = _sdBent[1]; m.LMiddle = _sdBent[2]; m.RThumb = _sdBent[3]; m.RIndex = _sdBent[4]; m.RMiddle = _sdBent[5];
            if (_fakeLive != null) m = _fakeLive(m);
            if (!m.Sane()) return true;                              // one bad frame from the tracking: the last good one stays
            _sdNow = m;
            return true;
        }

        // Your monkey in the map: sitting where it was, hands at rest.
        private void StudioStand(float dt)
        {
            _sdCalmT = Mathf.Min(1f, _sdCalmT + dt / StudioCalm);
            RigHold now = RigHold.Between(_sdFrom, _sdCalm, Ease(_sdCalmT));
            now.Put(this);
            _rig.syncPos = now.At;
            for (int i = 0; i < 6; i++) if (_sdFingers[i] != null) { _sdFingers[i].calcT = 0f; _sdFingers[i].LerpFinger(1f, false); }
        }

        // The monkeys of the room, one a frame so that nothing stutters.
        private void StudioCopies()
        {
            if (_sdNoCopies || _sdMade >= 6) return;
            int n = _sdMade++;
            MonkeyCopy c = MonkeyCopy.Make(_rig, false, n < 2 ? _sdRoom.Root : _sdRoom.Mirrors[n - 2], s => Logger.LogInfo(s));
            if (c == null)
            {
                _sdNoCopies = true;
                Logger.LogWarning("The studio has no monkeys in this game version: you can record, but not see it in the mirrors.");
                return;
            }
            if (n == 0) { _sdShown = c; c.Show(false); }
            else if (n == 1) { _sdSelf = c; c.ShowHead(false); }
            else { _sdMirrors[n - 2] = c; c.ShowHead(true); }
        }

        private void StudioShow(float dt)
        {
            Transform root = _sdRoom.Root;
            EmotePose raw = StudioMath.From(_sdNow, root.position, root.rotation, _sdScale);
            _sdTall = Mathf.Max(raw.Mid.y, _sdTall - 0.04f * dt);    // how high you stand at your tallest, lately
            EmotePose own = StudioSteer(raw, dt);
            if (_sdState == StudioState.Recording) StudioTape(own, raw, dt);
            _sdLast = own; _sdHaveLast = true;

            EmotePose shown = own;
            Vector3 headAt = _sdLive.HeadP;
            if (_sdState == StudioState.Review)
            {
                if (_sdStale) StudioBake();
                float length = _sdPreview.Seconds;
                if (_sdPlaying)
                {
                    _sdPlayT += dt;
                    if (_sdPreview.Loop) { if (length > 0f) _sdPlayT = Mathf.Repeat(_sdPlayT, length); }
                    else if (_sdPlayT > length + 0.7f) _sdPlayT = 0f;                                        // a short rest at the end, then again
                }
                _sdPreview.At(_sdPlayT, out EmotePose p);
                shown = StudioMath.HandsUp(StudioMath.Unbase(p, _sdStage, _sdStageYaw));
                headAt = _sdCalm.HeadP;
            }

            if (_sdSelf != null)
            {
                for (int i = 0; i < 6; i++) _sdShownBent[i] = _sdBent[i];
                _sdSelf.Pose(_sdNow.Body, _sdNow.BodyTurn, _sdNow.HeadAt, _sdNow.Head, _sdNow.Left, _sdNow.LeftTurn, _sdNow.Right, _sdNow.RightTurn, _sdScale, _sdShownBent);
            }
            StudioMath.Monkey m = StudioMath.Place(shown, root.position, root.rotation, _sdScale, headAt);
            if (_sdShown != null)
            {
                _sdShownBent[0] = m.LThumb; _sdShownBent[1] = m.LIndex; _sdShownBent[2] = m.LMiddle; _sdShownBent[3] = m.RThumb; _sdShownBent[4] = m.RIndex; _sdShownBent[5] = m.RMiddle;
                _sdShown.Pose(m.Body, m.BodyTurn, m.HeadAt, m.Head, m.Left, m.LeftTurn, m.Right, m.RightTurn, _sdScale, _sdShownBent);
                _sdShown.Show(_sdState == StudioState.Review);
                for (int i = 0; i < 4; i++) _sdMirrors[i]?.Like(_sdShown);
            }
            _sdRoom.Marks(shown.Mid, shown.Mid + shown.Body * shown.Left, shown.Mid + shown.Body * shown.Right);
        }

        // ------------------------------------------------------------------ floating: turning and lifting the monkey

        // Nobody can do a flip in a headset. So while you float: hold the left grip, and turning that hand turns the whole monkey about
        // its middle (three times as far), moving it lifts and moves the monkey (twice as far). With the left trigger too, the body
        // tips the way you look instead. The left arm stays as it was meanwhile. A click of the left stick sets the monkey upright.
        private EmotePose StudioSteer(in EmotePose raw, float dt)
        {
            bool may = StudioHolds && _sdState != StudioState.Review;
            bool grip = may && IsDown(4) && (_sdGrip || _sdMenuHasHands == null || !_sdMenuHasHands());
            bool look = grip && IsDown(6);
            Transform turn = _player.turnParent.transform;           // seen from here, the stick turning you is not the hand turning
            Quaternion toRoom = Quaternion.Inverse(_sdRoom.Root.rotation) * turn.rotation;
            Quaternion back = Quaternion.Inverse(turn.rotation);
            Vector3 at = back * (_sdNow.Left - turn.position) / _sdScale; Quaternion hand = back * _sdNow.LeftTurn;
            if (raw.LMiddle < 0.2f) { _sdCalmThumb = raw.LThumb; _sdCalmIndex = raw.LIndex; _sdCalmMiddle = raw.LMiddle; }
            if (grip && !_sdGrip) { _sdArm = raw; _sdArm.LThumb = _sdCalmThumb; _sdArm.LIndex = _sdCalmIndex; _sdArm.LMiddle = _sdCalmMiddle; }
            else if (grip)
            {
                if (!look) _sdTilt = (toRoom * Quaternion.SlerpUnclamped(Quaternion.identity, hand * Quaternion.Inverse(_sdGripTurn), 3f) * Quaternion.Inverse(toRoom) * _sdTilt).normalized;
                _sdLift += toRoom * (at - _sdGripAt) * 2f;
                _sdLift = new Vector3(Mathf.Clamp(_sdLift.x, -0.7f, 0.7f), Mathf.Clamp(_sdLift.y, -0.5f, 1.6f), Mathf.Clamp(_sdLift.z, -0.7f, 0.7f));
            }
            else if (_sdGrip && Quaternion.Angle(_sdTilt, Quaternion.identity) < 10f && _sdLift.magnitude < 0.08f) { _sdTilt = Quaternion.identity; _sdLift = Vector3.zero; }
            _sdGrip = grip; _sdGripAt = at; _sdGripTurn = hand;

            bool upright = may && (_fakeUpright ?? WheelClick(true));
            if ((upright && !_sdUprightWas) || !StudioHolds) { _sdTilt = Quaternion.identity; _sdLift = Vector3.zero; }
            _sdUprightWas = upright;

            float k = 1f - Mathf.Exp(-dt * (grip ? 22f : 9f));
            _sdTiltNow = Quaternion.Slerp(_sdTiltNow, _sdTilt, k); _sdLiftNow = Vector3.Lerp(_sdLiftNow, _sdLift, k);
            _sdFollowLook = Mathf.MoveTowards(_sdFollowLook, look ? 1f : 0f, dt / 0.25f);
            _sdArmHeld = grip ? 1f : Mathf.MoveTowards(_sdArmHeld, 0f, dt / 0.25f);

            EmotePose p = StudioMath.Steered(raw, _sdTiltNow, _sdLiftNow, Ease(_sdFollowLook), _lookAmount != null ? _lookAmount.Value : 1f);
            if (_sdArmHeld > 0f)
            {
                float held = Ease(_sdArmHeld);
                p.Left = Vector3.Lerp(p.Left, _sdArm.Left, held); p.LeftTurn = Quaternion.Slerp(p.LeftTurn, _sdArm.LeftTurn, held);
                p.LThumb = Mathf.Lerp(p.LThumb, _sdArm.LThumb, held); p.LIndex = Mathf.Lerp(p.LIndex, _sdArm.LIndex, held); p.LMiddle = Mathf.Lerp(p.LMiddle, _sdArm.LMiddle, held);
            }
            if (StudioHolds) p.Mid.y = Mathf.Max(p.Mid.y, StudioMath.Need(p));         // you touch nothing, but the monkey never sinks into the ground
            return StudioMath.HandsUp(p);
        }

        // ------------------------------------------------------------------ recording

        private void StudioRecord()
        {
            if (!StudioOn || _sdLeaving || (_sdState != StudioState.Ready && _sdState != StudioState.Review)) return;
            _sdState = StudioState.Countdown;                        // a take you have is kept until the new one starts
            _sdCount = 3f; _sdPlaying = false;
            _sdLevel = StudioHolds;                                  // your tallest of the last seconds becomes the monkey's normal height
            Buzz(GorillaTagger.Instance);
        }

        // The countdown is over: it records.
        private void StudioRoll()
        {
            _sdState = StudioState.Recording;
            _sdFrames = 0; _sdClock = 0f; _sdPreview = null; _sdLevel = false;
            GorillaTagger t = GorillaTagger.Instance;
            try { t.StartVibration(true, 0.6f, 0.2f); t.StartVibration(false, 0.6f, 0.2f); } catch { }
        }

        // Thirty moments a second out of however many frames there are.
        private void StudioTape(in EmotePose now, in EmotePose raw, float dt)
        {
            if (_sdFrames == 0)
            {
                _sdSpot = new Vector3(now.Mid.x, 0f, now.Mid.z); _sdYaw = StudioMath.Yaw(raw.Body);
                _sdTake[0] = StudioMath.Rebase(now, _sdSpot, _sdYaw);
                _sdFrames = 1;
                return;
            }
            float was = _sdClock;
            _sdClock += dt;
            EmotePose a = StudioMath.Rebase(_sdHaveLast ? _sdLast : now, _sdSpot, _sdYaw), b = StudioMath.Rebase(now, _sdSpot, _sdYaw);
            while (_sdFrames < _sdTake.Length && _sdFrames / StudioMath.Rate <= _sdClock)
            {
                _sdTake[_sdFrames] = StudioMath.Between(a, b, dt > 1e-6f ? (_sdFrames / StudioMath.Rate - was) / dt : 1f);
                _sdFrames++;
            }
            if (_sdFrames >= _sdTake.Length) StudioCut(false);
        }

        private void StudioStop()
        {
            if (!StudioOn || _sdLeaving) return;
            if (_sdState == StudioState.Countdown)
            {
                _sdLevel = false;
                _sdState = _sdPreview != null ? StudioState.Review : StudioState.Ready;
                Buzz(GorillaTagger.Instance);
            }
            else if (_sdState == StudioState.Recording) StudioCut(true);
        }

        private void StudioCut(bool pressed)
        {
            Buzz(GorillaTagger.Instance);
            if (_sdFrames < 15) { _sdFrames = 0; _sdState = StudioState.Ready; Logger.LogInfo("Nothing recorded: it was shorter than half a second."); return; }
            StudioMath.Smooth(_sdTake, _sdFrames, _sdSmooth);
            _sdFromT = 0f; _sdToT = TakeLength - (pressed && TakeLength > 1f ? 0.2f : 0f);      // the last moment is your thumb going for the button
            _sdLoop = false; _sdPlaying = true; _sdPlayT = 0f;
            if (string.IsNullOrEmpty(_sdName)) _sdName = StudioFreeName();
            // It plays in front of you, looking at you, away from the glass.
            Quaternion yaw = Quaternion.Euler(0f, StudioMath.Yaw(_sdLast.Body), 0f);
            Vector3 you = StudioMath.From(_sdNow, _sdRoom.Root.position, _sdRoom.Root.rotation, _sdScale).Mid;
            Vector3 ahead = Quaternion.Inverse(_sdRoom.Root.rotation) * Vector3.ProjectOnPlane(_camT.forward, Vector3.up);
            ahead = ahead.sqrMagnitude > 0.01f ? ahead.normalized : yaw * Vector3.forward;
            const float edge = StudioRoom.Half - 0.45f;
            Vector3 at = you + ahead * 1.15f;
            at = new Vector3(Mathf.Clamp(at.x, -edge, edge), 0f, Mathf.Clamp(at.z, -edge, edge));
            Vector3 gap = new Vector3(at.x - you.x, 0f, at.z - you.z);
            if (gap.magnitude < 0.85f) { at = -at.normalized * 0.5f; gap = new Vector3(at.x - you.x, 0f, at.z - you.z); }       // you stand at the glass: the middle of the room has the space
            _sdStage = at; _sdStageYaw = gap.sqrMagnitude > 1e-4f ? Mathf.Atan2(-gap.x, -gap.z) * Mathf.Rad2Deg : 180f;
            _sdState = StudioState.Review;
            StudioBake();
            Logger.LogInfo("Recorded " + TakeLength.ToString("0.0") + " s.");
        }

        private void StudioBake()
        {
            _sdStale = false;
            if (_sdBaked == null) _sdBaked = new EmotePose[_sdTake.Length + 8];
            int n = StudioMath.Bake(_sdSmooth, _sdFrames, _sdFromT, _sdToT, _sdLoop, _sdBaked);
            short[] data = new short[n * Emote.Wide];
            for (int i = 0; i < n; i++) Emote.Put(data, i, _sdBaked[i]);
            _sdPreview = new Emote { Loop = _sdLoop, HandTurns = true, Mine = true, Rate = StudioMath.Rate, Data = data };
        }

        // ------------------------------------------------------------------ review

        private void StudioPlay(bool on)
        {
            if (_sdState != StudioState.Review || _sdPlaying == on) return;
            _sdPlaying = on;
            if (on && _sdPreview != null && !_sdPreview.Loop && _sdPlayT >= _sdPreview.Seconds) _sdPlayT = 0f;
        }

        private void StudioTrim(float from, float to)
        {
            if (_sdState != StudioState.Review || float.IsNaN(from) || float.IsNaN(to)) return;
            const float least = 0.4f;
            from = Mathf.Clamp(from, 0f, Mathf.Max(0f, TakeLength - least)); to = Mathf.Clamp(to, Mathf.Min(from + least, TakeLength), TakeLength);
            if (from == _sdFromT && to == _sdToT) return;
            bool end = from == _sdFromT;
            _sdFromT = from; _sdToT = to;
            StudioBake();
            _sdPlayT = end ? Mathf.Max(0f, _sdPreview.Seconds - 0.6f) : 0f;                   // what you just moved is what you see
        }

        private void StudioLoop(bool on)
        {
            if (_sdState != StudioState.Review || _sdLoop == on) return;
            _sdLoop = on; _sdPlayT = 0f;
            _sdStale = true;
        }

        private void StudioName(string name)
        {
            name = (name ?? "").Trim();
            _sdName = name.Length > 0 ? name : StudioFreeName();
        }

        private static string StudioFreeName()
        {
            for (int n = 1; ; n++)
            {
                string name = "My emote " + n;
                bool taken = false;
                foreach (Emote e in EmoteBook.All) taken |= string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase);
                if (!taken) return name;
            }
        }

        private void StudioSave()
        {
            if (_sdState != StudioState.Review || _sdFrames < 2) return;
            StudioBake();
            Emote e = _sdPreview;
            e.Id = EmoteBook.FreshId(); e.Name = string.IsNullOrEmpty(_sdName) ? StudioFreeName() : _sdName;
            if (!EmoteBook.Save(e)) { Logger.LogWarning("Your emote could not be saved; it is still here."); return; }
            int page = -1, slot = -1;
            for (int p = 0; p < _wheel.Count && page < 0; p++) for (int i = 0; i < 8 && page < 0; i++) if (_wheel[p][i] == null) { page = p; slot = i; }
            if (page < 0) { page = _wheel.Count; slot = 0; _wheel.Add(new string[8]); }
            _wheel[page][slot] = e.Id;
            SaveWheel();
            Logger.LogInfo("Saved \"" + e.Name + "\" (" + e.Seconds.ToString("0.0") + " s). It is on page " + (page + 1) + " of the wheel.");
            Buzz(GorillaTagger.Instance);
            StudioFreshTake();
        }

        private void StudioThrowAway()
        {
            if (_sdState != StudioState.Review) return;
            StudioFreshTake();
        }

        private void StudioFreshTake()
        {
            _sdState = StudioState.Ready; _sdFrames = 0; _sdPreview = null; _sdPlaying = false; _sdName = ""; _sdFromT = _sdToT = _sdPlayT = 0f; _sdLoop = false;
        }

        // ------------------------------------------------------------------ the floor

        private void StudioFloor(bool on)
        {
            if (!StudioOn || _sdLeaving || _sdRoom == null || _sdFloor == on || (on && _sdNoFloor) || _sdState == StudioState.Countdown || _sdState == StudioState.Recording) return;
            try
            {
                Vector3 eyes = _sdRoom.In(_camT.position);
                _sdFloor = on;
                _sdTouchL = _sdTouchR = false;
                _sdRoom.Floor(on);
                Physics.SyncTransforms();
                if (on)
                {
                    StudioUnlock();
                    StudioGo(StudioStanding(eyes));
                }
                else
                {
                    Vector3 mid = _sdNow.Body + _sdNow.BodyTurn * (StudioMath.Middle * _sdScale);
                    float high = StudioMath.Stand + (_camT.position.y - mid.y) / _sdScale;
                    StudioGo(_sdRoom.Out(new Vector3(eyes.x, Mathf.Clamp(high, 0.3f, 1.2f), eyes.z)));
                    StudioLock();
                    _sdTall = StudioMath.Stand;
                }
                StudioStand(0f);                                     // the teleport moved your monkey along
            }
            catch (Exception ex) { Logger.LogWarning("The studio's floor could not be switched (" + ex.Message + ")."); LeaveStudio(); }
        }

        // Where your eyes go so that body and hands are just above the floor.
        private Vector3 StudioStanding(Vector3 eyes)
        {
            const float edge = StudioRoom.Half - 0.5f;
            Vector3 mid = _sdNow.Body + _sdNow.BodyTurn * (StudioMath.Middle * _sdScale);
            float body = StudioMath.Stand + 0.03f + (_camT.position.y - mid.y) / _sdScale, hands = StudioReach() / _sdScale + 0.1f;
            return _sdRoom.Out(new Vector3(Mathf.Clamp(eyes.x, -edge, edge), Mathf.Clamp(Mathf.Max(body, hands), 0.3f, 1.8f), Mathf.Clamp(eyes.z, -edge, edge)));
        }

        // ------------------------------------------------------------------ the monkey's four moving parts

        /// <summary>Where the rig, its head and its hands are: the rig in the world, the rest from the rig.</summary>
        private struct RigHold
        {
            public Vector3 At, HeadP, LeftP, RightP;
            public Quaternion Turn, HeadR, LeftR, RightR;

            public static RigHold Of(Plugin me)
            {
                RigHold h = default;
                me._rigT.GetPositionAndRotation(out h.At, out h.Turn);
                me._headT.GetLocalPositionAndRotation(out h.HeadP, out h.HeadR);
                me._leftT.GetLocalPositionAndRotation(out h.LeftP, out h.LeftR);
                me._rightT.GetLocalPositionAndRotation(out h.RightP, out h.RightR);
                return h;
            }

            public void Put(Plugin me)
            {
                me._rigT.SetPositionAndRotation(At, Turn);
                me._headT.SetLocalPositionAndRotation(HeadP, HeadR);
                me._leftT.SetLocalPositionAndRotation(LeftP, LeftR);
                me._rightT.SetLocalPositionAndRotation(RightP, RightR);
            }

            public static RigHold Between(in RigHold a, in RigHold b, float t)
            {
                return new RigHold
                {
                    At = Vector3.Lerp(a.At, b.At, t), Turn = Quaternion.Slerp(a.Turn, b.Turn, t),
                    HeadP = Vector3.Lerp(a.HeadP, b.HeadP, t), HeadR = Quaternion.Slerp(a.HeadR, b.HeadR, t),
                    LeftP = Vector3.Lerp(a.LeftP, b.LeftP, t), LeftR = Quaternion.Slerp(a.LeftR, b.LeftR, t),
                    RightP = Vector3.Lerp(a.RightP, b.RightP, t), RightR = Quaternion.Slerp(a.RightR, b.RightR, t)
                };
            }
        }
    }

    /// <summary>The white room: four mirrors, the floor, the soft marks under the monkey, the lamps. All sizes at monkey size 1.</summary>
    internal sealed class StudioRoom
    {
        public const float Half = 1.5f, High = 3f;                   // from the middle to the glass; the unseen ceiling
        private const float Edge = Half - 0.08f, Low = 0.03f, Top = 1.95f, Bar = 0.02f;     // the glass: half its width, its lower and upper edge; the frame's thickness

        public Transform Root;
        /// <summary>The parents of the mirrored monkeys: right, left, ahead, behind. Whatever hangs under one is where a mirror shows it.</summary>
        public readonly Transform[] Mirrors = new Transform[4];

        private readonly float _s;
        private readonly Shader _plain;
        private readonly List<UnityEngine.Object> _made = new List<UnityEngine.Object>();
        private readonly GameObject _grid, _solid;
        private readonly GameObject[] _lamps = new GameObject[3];
        private readonly Material _lampMat;
        private readonly Material[] _markMats = new Material[3];
        private readonly Transform[] _marks = new Transform[15];     // body, left hand, right hand: in the room, then in each mirror
        private int _lit = -1; private bool _red;
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        // ---- a shape being put together
        private readonly List<Vector3> _v = new List<Vector3>();
        private readonly List<Vector2> _uv = new List<Vector2>();
        private readonly List<int> _tri = new List<int>();

        public StudioRoom(Shader plain, Vector3 at, Quaternion turn, float scale, int layer)
        {
            _s = scale; _plain = plain;
            Root = Thing("MonkeyRagdoll studio", null, at).transform;
            UnityEngine.Object.DontDestroyOnLoad(Root.gameObject);
            Root.rotation = turn;

            // Everything white is one big box seen from inside; the walls are only there to hide what is behind the glass.
            Color white = Color.white, frame = new Color(0.66f, 0.67f, 0.69f), line = new Color(0.80f, 0.81f, 0.83f);
            Inside(new Vector3(-9f, -3f, -9f), new Vector3(9f, 9f, 9f));
            Part("white", Solid(white, null, 1990));
            for (int k = 0; k < 4; k++)
            {
                Flat(k, Half, -Half, Half, Top, 6f);
                Flat(k, Half, -Half, -Edge, 0f, Top); Flat(k, Half, Edge, Half, 0f, Top);
            }
            Part("walls", Solid(white, null, 2000));

            // The frames, and the frames you see in the mirrors: the far wall's and the two side walls'.
            for (int k = 0; k < 4; k++) { Frame(k, Half - 0.01f, 0f); Frame(k, Half * 3f, 0f); }
            for (int k = 0; k < 4; k++) for (int side = -1; side <= 1; side += 2) { Frame(k, Half, Half * 2f * side); }
            Part("frames", Solid(frame, null, 2001));

            // Glass in the glass: only its tint, a reflection of a reflection would be white in white.
            for (int k = 0; k < 4; k++)
            {
                Flat(k, Half * 3f, -Edge, Edge, Low, Top);
                for (int side = -1; side <= 1; side += 2) Flat(k, Half + 0.004f, Half * 2f * side - Edge, Half * 2f * side + Edge, Low, Top);
            }
            Part("far glass", Solid(new Color(0.925f, 0.95f, 0.96f), null, 2000));
            for (int k = 0; k < 4; k++) Flat(k, Half, -Edge, Edge, Low, Top);
            Part("glass", Clear(new Color(0.62f, 0.76f, 0.82f), Sheen(), 3000));

            // The floor with its grid goes on behind the glass; a line falls exactly on it, so both halves fit together.
            Quad(new Vector3(-Half * 3f, 0f, -Half * 3f), new Vector3(0f, 0f, Half * 6f), new Vector3(Half * 6f, 0f, 0f));
            for (int i = 0; i < _v.Count; i++) _uv[i] = new Vector2((_v[i].x / _s - Half) / 0.5f, (_v[i].z / _s - Half) / 0.5f);
            _grid = Part("floor", Solid(white, Grid(white, line), 1995));
            _grid.SetActive(false);

            _solid = Thing("floor and walls to touch", Root, Vector3.zero);
            _solid.layer = layer;
            Box(new Vector3(0f, -0.5f, 0f), new Vector3(Half * 2f + 2f, 1f, Half * 2f + 2f));
            Box(new Vector3(0f, High + 0.5f, 0f), new Vector3(Half * 2f + 2f, 1f, Half * 2f + 2f));
            for (int side = -1; side <= 1; side += 2)
            {
                Box(new Vector3((Half + 0.5f) * side, High * 0.5f, 0f), new Vector3(1f, High + 2f, Half * 2f + 2f));
                Box(new Vector3(0f, High * 0.5f, (Half + 0.5f) * side), new Vector3(Half * 2f + 2f, High + 2f, 1f));
            }
            _solid.SetActive(false);

            for (int k = 0; k < 4; k++)
            {
                Transform m = Thing("mirror " + k, Root, Out0(k < 2 ? new Vector3(k == 0 ? Half * 2f : -Half * 2f, 0f, 0f) : new Vector3(0f, 0f, k == 2 ? Half * 2f : -Half * 2f))).transform;
                m.localRotation = k < 2 ? Quaternion.identity : new Quaternion(0f, 1f, 0f, 0f);         // half a turn and left for right: ahead for behind
                m.localScale = new Vector3(-1f, 1f, 1f);
                Mirrors[k] = m;
            }

            // Three small lamps on each glass at eye height, for the countdown.
            _lampMat = Solid(Color.white, null, 2002);
            for (int n = 0; n < 3; n++)
            {
                for (int k = 0; k < 4; k++) Flat(k, Half - 0.02f, (n - 1) * 0.09f - 0.025f, (n - 1) * 0.09f + 0.025f, 1.175f, 1.225f);
                _lamps[n] = Part("lamp", _lampMat);
                _lamps[n].SetActive(false);
            }

            Texture2D soft = Soft();
            for (int n = 0; n < 3; n++) _markMats[n] = Clear(Color.black, soft, 2990);
            float[] wide = { 0.62f, 0.22f, 0.22f };
            for (int i = 0; i < 15; i++)
            {
                float w = wide[i % 3] * 0.5f;
                Quad(new Vector3(-w, 0f, -w), new Vector3(0f, 0f, w * 2f), new Vector3(w * 2f, 0f, 0f));
                GameObject g = Part("mark", _markMats[i % 3]);
                if (i >= 3) g.transform.SetParent(Mirrors[i / 3 - 1], false);
                _marks[i] = g.transform;
            }
        }

        /// <summary>A world place, seen from the middle of the floor, at monkey size 1; and back.</summary>
        public Vector3 In(Vector3 world) { return Quaternion.Inverse(Root.rotation) * (world - Root.position) / _s; }
        public Vector3 Out(Vector3 room) { return Root.position + Root.rotation * room * _s; }
        private Vector3 Out0(Vector3 room) { return room * _s; }

        public void Floor(bool on) { _grid.SetActive(on); _solid.SetActive(on); }

        public void Lamps(int lit, bool red)
        {
            if (lit == _lit && red == _red) return;
            _lit = lit; _red = red;
            _lampMat.SetColor(BaseColor, red ? new Color(0.90f, 0.14f, 0.12f) : new Color(0.25f, 0.26f, 0.28f));
            for (int i = 0; i < 3; i++) _lamps[i].SetActive(i < lit);
        }

        /// <summary>The soft dark spots on the ground under the body and the hands: darker the nearer they are.</summary>
        public void Marks(Vector3 body, Vector3 left, Vector3 right)
        {
            Mark(0, body, Mathf.InverseLerp(1.3f, 0.25f, body.y) * 0.34f);
            Mark(1, left, Mathf.InverseLerp(0.30f, 0.06f, left.y) * 0.30f);
            Mark(2, right, Mathf.InverseLerp(0.30f, 0.06f, right.y) * 0.30f);
        }

        private void Mark(int n, Vector3 at, float dark)
        {
            _markMats[n].SetColor(BaseColor, new Color(0f, 0f, 0f, dark));
            Vector3 p = new Vector3(at.x, 0.004f + n * 0.001f, at.z) * _s;
            for (int i = n; i < 15; i += 3) _marks[i].localPosition = p;
        }

        public void Destroy()
        {
            if (Root != null) UnityEngine.Object.Destroy(Root.gameObject);
            for (int i = 0; i < _made.Count; i++) if (_made[i] != null) UnityEngine.Object.Destroy(_made[i]);
            _made.Clear();
            Root = null;
        }

        // ------------------------------------------------------------------ the shapes

        private T Keep<T>(T thing) where T : UnityEngine.Object { thing.hideFlags = HideFlags.HideAndDontSave; _made.Add(thing); return thing; }

        private static GameObject Thing(string name, Transform under, Vector3 at)
        {
            GameObject go = new GameObject(name) { hideFlags = HideFlags.HideAndDontSave };
            if (under != null) go.transform.SetParent(under, false);
            go.transform.localPosition = at;
            return go;
        }

        // What was put together so far becomes one piece.
        private GameObject Part(string name, Material mat)
        {
            Mesh mesh = Keep(new Mesh { name = "MonkeyRagdoll studio " + name });
            mesh.SetVertices(_v); mesh.SetUVs(0, _uv); mesh.SetTriangles(_tri, 0);
            mesh.RecalculateBounds();
            _v.Clear(); _uv.Clear(); _tri.Clear();
            GameObject go = Thing(name, Root, Vector3.zero);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false;
            r.lightProbeUsage = LightProbeUsage.Off; r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return go;
        }

        private void Quad(Vector3 corner, Vector3 up, Vector3 right)
        {
            int o = _v.Count;
            _v.Add(corner * _s); _v.Add((corner + up) * _s); _v.Add((corner + up + right) * _s); _v.Add((corner + right) * _s);
            _uv.Add(new Vector2(0f, 0f)); _uv.Add(new Vector2(0f, 1f)); _uv.Add(new Vector2(1f, 1f)); _uv.Add(new Vector2(1f, 0f));
            _tri.Add(o); _tri.Add(o + 1); _tri.Add(o + 2); _tri.Add(o); _tri.Add(o + 2); _tri.Add(o + 3);
        }

        // Which way wall k looks from the middle, and its sideways.
        private static Vector3 Away(int k) { return k == 0 ? Vector3.right : k == 1 ? Vector3.left : k == 2 ? Vector3.forward : Vector3.back; }
        private static Vector3 Side(int k) { return Vector3.Cross(Vector3.up, Away(k)); }

        // A flat piece on wall k, this far out: from a to b sideways, from low to high.
        private void Flat(int k, float outAt, float a, float b, float low, float high)
        {
            Quad(Away(k) * outAt + Side(k) * a + Vector3.up * low, Vector3.up * (high - low), Side(k) * (b - a));
        }

        private void Frame(int k, float outAt, float middle)
        {
            Vector3 at = Away(k) * outAt + Side(k) * middle, side = Side(k);
            float tall = (Low + Top) * 0.5f, height = Top - Low;
            Beam(at + side * Edge + Vector3.up * tall, k, Bar, height + Bar); Beam(at - side * Edge + Vector3.up * tall, k, Bar, height + Bar);
            Beam(at + Vector3.up * Top, k, Edge * 2f + Bar, Bar); Beam(at + Vector3.up * Low, k, Edge * 2f + Bar, Bar);
        }

        private void Beam(Vector3 mid, int k, float wide, float high)
        {
            Vector3 x = Side(k) * wide * 0.5f, y = Vector3.up * high * 0.5f, z = Away(k) * 0.012f;
            Quad(mid - x - y - z, y * 2f, x * 2f); Quad(mid - x - y + z, y * 2f, x * 2f);
            Quad(mid - x - y - z, y * 2f, z * 2f); Quad(mid + x - y - z, y * 2f, z * 2f);
            Quad(mid - x - y - z, z * 2f, x * 2f); Quad(mid - x + y - z, z * 2f, x * 2f);
        }

        private void Inside(Vector3 lo, Vector3 hi)
        {
            Vector3 x = new Vector3(hi.x - lo.x, 0f, 0f), y = new Vector3(0f, hi.y - lo.y, 0f), z = new Vector3(0f, 0f, hi.z - lo.z);
            Quad(lo, y, x); Quad(lo + z, y, x); Quad(lo, y, z); Quad(lo + x, y, z); Quad(lo, z, x); Quad(lo + y, z, x);
        }

        private void Box(Vector3 mid, Vector3 size)
        {
            BoxCollider c = _solid.AddComponent<BoxCollider>();
            c.center = mid * _s; c.size = size * _s;
        }

        // The game's plain shader, the same for both eyes. Drawn from both sides: a mirrored piece is inside out.
        private Material Solid(Color color, Texture tex, int queue)
        {
            Material m = Keep(new Material(_plain) { renderQueue = queue });
            m.SetColor(BaseColor, color);
            m.SetFloat("_Cull", 0f);
            if (tex != null) m.SetTexture("_BaseMap", tex);
            return m;
        }

        private Material Clear(Color color, Texture tex, int queue)
        {
            Material m = Solid(color, tex, queue);
            m.SetFloat("_Surface", 1f); m.SetFloat("_Blend", 0f);
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha); m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One); m.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.SetOverrideTag("RenderType", "Transparent");
            m.SetShaderPassEnabled("DepthOnly", false);
            m.SetShaderPassEnabled("ShadowCaster", false);
            m.renderQueue = queue;
            return m;
        }

        private Texture2D Picture(int size, bool repeat, Func<float, float, Color> dot)
        {
            Texture2D t = Keep(new Texture2D(size, size, TextureFormat.RGBA32, true) { wrapMode = repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 8 });
            Color32[] px = new Color32[size * size];
            for (int y = 0; y < size; y++) for (int x = 0; x < size; x++) px[y * size + x] = dot((x + 0.5f) / size, (y + 0.5f) / size);
            t.SetPixels32(px);
            t.Apply(true, true);
            return t;
        }

        // One square of half a metre, its line shared with the next: together 8 mm thick.
        private Texture2D Grid(Color ground, Color line)
        {
            return Picture(128, true, (x, y) => Mathf.Min(Mathf.Min(x, 1f - x), Mathf.Min(y, 1f - y)) < 1f / 128f ? line : ground);
        }

        private Texture2D Soft()
        {
            return Picture(64, false, (x, y) =>
            {
                float r = Mathf.Sqrt((x - 0.5f) * (x - 0.5f) + (y - 0.5f) * (y - 0.5f)) * 2f, a = Mathf.Clamp01(1f - r);
                return new Color(1f, 1f, 1f, a * a * (3f - 2f * a));
            });
        }

        // The glass: a very light tint with two faint slanted streaks, which is what says "mirror" in a white room.
        private Texture2D Sheen()
        {
            return Picture(256, false, (x, y) =>
            {
                float d = x * 0.8f + y * 0.6f, streak = Mathf.Max(Hump(d, 0.42f, 0.10f), Hump(d, 0.60f, 0.035f));
                return new Color(1f, 1f, 1f, 0.115f - 0.075f * streak);
            });
        }
        private static float Hump(float at, float mid, float half) { float t = Mathf.Clamp01(1f - Mathf.Abs(at - mid) / half); return t * t * (3f - 2f * t); }
    }

    // <studio maths> (out\mathtest takes everything from here to the end and runs it without the game)
    /// <summary>The studio's sums. Nothing here touches the game, so they can be checked outside it.</summary>
    internal static class StudioMath
    {
        public const float Rate = 30f;
        public const float Stand = 0.30f;                             // how high the middle is when the body sits on the ground
        public static readonly Vector3 Middle = new Vector3(0f, -0.15f, -0.01f);        // Plugin.WholeMid

        /// <summary>A monkey in the world: where the rig, its head and its hands are, and how closed the fingers are.</summary>
        internal struct Monkey
        {
            public Vector3 Body, HeadAt, Left, Right;
            public Quaternion BodyTurn, Head, LeftTurn, RightTurn;
            public float LThumb, LIndex, LMiddle, RThumb, RIndex, RMiddle;

            public bool Sane()
            {
                float all = Body.x + Body.y + Body.z + Left.x + Left.y + Left.z + Right.x + Right.y + Right.z + HeadAt.x + HeadAt.y + HeadAt.z
                    + BodyTurn.x + BodyTurn.y + BodyTurn.z + BodyTurn.w + Head.x + Head.y + Head.z + Head.w + LeftTurn.x + LeftTurn.y + LeftTurn.z + LeftTurn.w + RightTurn.x + RightTurn.y + RightTurn.z + RightTurn.w;
                return !float.IsNaN(all) && !float.IsInfinity(all);
            }
        }

        /// <summary>Which way something looks, in degrees around the vertical. Straight up or down: where its top points.</summary>
        public static float Yaw(Quaternion q)
        {
            Vector3 f = q * new Vector3(0f, 0f, 1f);
            if (f.x * f.x + f.z * f.z < 0.02f) { Vector3 u = q * new Vector3(0f, 1f, 0f); f = f.y > 0f ? u * -1f : u; }
            return Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
        }

        private static Quaternion Turn(float yaw) { return Quaternion.AngleAxis(yaw, new Vector3(0f, 1f, 0f)); }

        /// <summary>A monkey in the world as an emote's moment, seen from this spot on the ground, facing this way. s = the monkey's size.</summary>
        public static EmotePose From(in Monkey m, Vector3 ground, Quaternion face, float s)
        {
            Quaternion back = Quaternion.Inverse(face), body = Quaternion.Inverse(m.BodyTurn);
            Vector3 mid = m.Body + m.BodyTurn * (Middle * s);
            EmotePose p = default;
            p.Mid = back * (mid - ground) / s; p.Body = back * m.BodyTurn; p.Head = body * m.Head;
            p.Left = body * (m.Left - mid) / s; p.Right = body * (m.Right - mid) / s;
            p.LeftTurn = body * m.LeftTurn; p.RightTurn = body * m.RightTurn;
            p.LThumb = m.LThumb; p.LIndex = m.LIndex; p.LMiddle = m.LMiddle; p.RThumb = m.RThumb; p.RIndex = m.RIndex; p.RMiddle = m.RMiddle;
            return p;
        }

        /// <summary>The other way round. headAt = where the head sits, seen from the rig.</summary>
        public static Monkey Place(in EmotePose p, Vector3 ground, Quaternion face, float s, Vector3 headAt)
        {
            Monkey m = default;
            m.BodyTurn = face * p.Body;
            Vector3 mid = ground + face * (p.Mid * s);
            m.Body = mid - m.BodyTurn * (Middle * s);
            m.HeadAt = m.Body + m.BodyTurn * (headAt * s); m.Head = m.BodyTurn * p.Head;
            m.Left = mid + m.BodyTurn * (p.Left * s); m.Right = mid + m.BodyTurn * (p.Right * s);
            m.LeftTurn = m.BodyTurn * p.LeftTurn; m.RightTurn = m.BodyTurn * p.RightTurn;
            m.LThumb = p.LThumb; m.LIndex = p.LIndex; m.LMiddle = p.LMiddle; m.RThumb = p.RThumb; m.RIndex = p.RIndex; m.RMiddle = p.RMiddle;
            return m;
        }

        /// <summary>The same moment seen from another spot and heading (what a recording keeps), and back again.</summary>
        public static EmotePose Rebase(EmotePose p, Vector3 spot, float yaw)
        {
            Quaternion back = Turn(-yaw);
            p.Mid = back * (p.Mid - spot); p.Body = back * p.Body;
            return p;
        }
        public static EmotePose Unbase(EmotePose p, Vector3 spot, float yaw)
        {
            Quaternion face = Turn(yaw);
            p.Mid = spot + face * p.Mid; p.Body = face * p.Body;
            return p;
        }

        /// <summary>
        /// The whole monkey turned about its middle and lifted. look 0..1: how much the body follows the head instead (amount: how far
        /// it goes with it); then head and hands stay where yours are.
        /// </summary>
        public static EmotePose Steered(EmotePose p, Quaternion tilt, Vector3 lift, float look, float amount)
        {
            p.Mid += lift;
            Quaternion body = tilt * p.Body;
            if (look <= 0f) { p.Body = body; return p; }
            Quaternion was = p.Body, head = was * p.Head;
            Quaternion follow = was * Quaternion.SlerpUnclamped(Quaternion.identity, p.Head, amount);
            p.Body = Quaternion.Slerp(body, follow, look);
            Quaternion back = Quaternion.Inverse(p.Body), hands = back * Quaternion.Slerp(tilt, Quaternion.identity, look) * was;
            p.Head = back * Quaternion.Slerp(tilt * head, head, look);
            p.Left = hands * p.Left; p.Right = hands * p.Right;
            p.LeftTurn = hands * p.LeftTurn; p.RightTurn = hands * p.RightTurn;
            return p;
        }

        /// <summary>How high the middle has to be so that body, head and hands are not in the ground. Balls fitted to the monkey's shape (about 1 cm off).</summary>
        public static float Need(in EmotePose p)
        {
            float need = Mathf.Max(Plugin.BodyNeed(p.Body, p.Body * p.Head), LeftUp(p) - (p.Body * p.Left).y);
            return Mathf.Max(need, RightUp(p) - (p.Body * p.Right).y);
        }
        // how high the wrists have to be
        private static float LeftUp(in EmotePose p) { return Plugin.HandNeed(0, p.Body * p.LeftTurn, Plugin.Shut(new Vector3(p.LThumb, p.LIndex, p.LMiddle))); }
        private static float RightUp(in EmotePose p) { return Plugin.HandNeed(1, p.Body * p.RightTurn, Plugin.Shut(new Vector3(p.RThumb, p.RIndex, p.RMiddle))); }

        /// <summary>Hands lie on the ground, never in it. The emote player does the same, so the mirror has to show it too.</summary>
        public static EmotePose HandsUp(EmotePose p)
        {
            float l = LeftUp(p) - p.Mid.y - (p.Body * p.Left).y, r = RightUp(p) - p.Mid.y - (p.Body * p.Right).y;
            if (l > 0f) p.Left += Quaternion.Inverse(p.Body) * new Vector3(0f, l, 0f);
            if (r > 0f) p.Right += Quaternion.Inverse(p.Body) * new Vector3(0f, r, 0f);
            return p;
        }

        public static EmotePose Between(in EmotePose a, in EmotePose b, float t)
        {
            EmotePose p = default;
            p.Mid = Vector3.Lerp(a.Mid, b.Mid, t); p.Left = Vector3.Lerp(a.Left, b.Left, t); p.Right = Vector3.Lerp(a.Right, b.Right, t);
            p.Body = Quaternion.Slerp(a.Body, b.Body, t); p.Head = Quaternion.Slerp(a.Head, b.Head, t);
            p.LeftTurn = Quaternion.Slerp(a.LeftTurn, b.LeftTurn, t); p.RightTurn = Quaternion.Slerp(a.RightTurn, b.RightTurn, t);
            p.LThumb = Mathf.Lerp(a.LThumb, b.LThumb, t); p.LIndex = Mathf.Lerp(a.LIndex, b.LIndex, t); p.LMiddle = Mathf.Lerp(a.LMiddle, b.LMiddle, t);
            p.RThumb = Mathf.Lerp(a.RThumb, b.RThumb, t); p.RIndex = Mathf.Lerp(a.RIndex, b.RIndex, t); p.RMiddle = Mathf.Lerp(a.RMiddle, b.RMiddle, t);
            return p;
        }

        // Each moment averaged with the two before and the two after it: the tremble of a real hand goes, the movement stays.
        private static readonly float[] Bell = { 0.0545f, 0.2442f, 0.4026f, 0.2442f, 0.0545f };        // together 1
        public static void Smooth(EmotePose[] from, int n, EmotePose[] to)
        {
            for (int i = 0; i < n; i++)
            {
                EmotePose p = default, mid = from[i];
                Vector4 body = default, head = default, lt = default, rt = default;
                int reach = Mathf.Min(2, Mathf.Min(i, n - 1 - i));   // near the ends fewer, but as many before as after: else they are pulled inwards
                float all = reach == 2 ? 1f : reach == 1 ? 0.891f : 0.4026f;
                for (int k = 2 - reach; k <= 2 + reach; k++)
                {
                    EmotePose q = from[i + k - 2];
                    float w = Bell[k] / all;
                    p.Mid += q.Mid * w; p.Left += q.Left * w; p.Right += q.Right * w;
                    Add(ref body, q.Body, mid.Body, w); Add(ref head, q.Head, mid.Head, w); Add(ref lt, q.LeftTurn, mid.LeftTurn, w); Add(ref rt, q.RightTurn, mid.RightTurn, w);
                    p.LThumb += q.LThumb * w; p.LIndex += q.LIndex * w; p.LMiddle += q.LMiddle * w; p.RThumb += q.RThumb * w; p.RIndex += q.RIndex * w; p.RMiddle += q.RMiddle * w;
                }
                p.Body = One(body); p.Head = One(head); p.LeftTurn = One(lt); p.RightTurn = One(rt);
                to[i] = p;
            }
        }

        // A turn and the same turn with all signs swapped look alike: added up only with the signs of the middle one.
        private static void Add(ref Vector4 sum, Quaternion q, Quaternion like, float w)
        {
            if (q.x * like.x + q.y * like.y + q.z * like.z + q.w * like.w < 0f) w = -w;
            sum.x += q.x * w; sum.y += q.y * w; sum.z += q.z * w; sum.w += q.w * w;
        }
        private static Quaternion One(Vector4 v)
        {
            float m = Mathf.Sqrt(v.x * v.x + v.y * v.y + v.z * v.z + v.w * v.w);
            return m < 1e-6f ? Quaternion.identity : new Quaternion(v.x / m, v.y / m, v.z / m, v.w / m);
        }

        private const float Soft = 0.2f, Joined = 0.25f;             // seconds: starting and stopping gently; the end of a loop running into its start

        /// <summary>The kept part, ready to be played: a loop joined up, anything else starting and stopping gently. Gives back how many frames.</summary>
        public static int Bake(EmotePose[] take, int n, float from, float to, bool loop, EmotePose[] made)
        {
            int a = Mathf.Clamp(Mathf.RoundToInt(from * Rate), 0, n - 1), b = Mathf.Clamp(Mathf.RoundToInt(to * Rate), a, n - 1), all = b - a + 1;
            if (all < 2) { made[0] = take[a]; return 1; }
            if (loop)
            {
                int join = Mathf.Min(Mathf.RoundToInt(Joined * Rate), all / 3), left = all - join;
                for (int i = 0; i < left; i++)
                    made[i] = i < join ? Between(take[a + left + i], take[a + i], Smoothed((i + 1f) / (join + 1f))) : take[a + i];
                return left;
            }
            float length = (all - 1) / Rate, soft = Mathf.Min(Soft, length), whole = length + soft;
            int frames = Mathf.Min(Mathf.RoundToInt(whole * Rate) + 1, made.Length);
            for (int i = 0; i < frames; i++)
            {
                float f = Mathf.Clamp(Warp(i * whole / (frames - 1), length, soft) * Rate, 0f, all - 1f);
                int k = Mathf.Min((int)f, all - 2);
                made[i] = Between(take[a + k], take[a + k + 1], f - k);
            }
            return frames;
        }

        private static float Smoothed(float t) { return t * t * (3f - 2f * t); }

        // Played time to recorded time: it gathers speed for the first `soft` seconds and slows down for the last.
        private static float Warp(float t, float length, float soft)
        {
            float whole = length + soft;
            if (soft <= 0f) return t;
            if (t < soft) return t * t / (2f * soft);
            if (t > whole - soft) return length - (whole - t) * (whole - t) / (2f * soft);
            return t - soft * 0.5f;
        }

        /// <summary>Where in the whole take the playback is, at this many seconds of it.</summary>
        public static float TakeTime(bool loop, float from, float to, float t)
        {
            float length = Mathf.Max(0.001f, to - from);
            if (loop) return Mathf.Clamp(from + t * length / Mathf.Max(0.001f, length - Mathf.Min(Joined, length / 3f)), from, to);
            float soft = Mathf.Min(Soft, length);
            return from + Warp(Mathf.Clamp(t, 0f, length + soft), length, soft);
        }
    }
}
