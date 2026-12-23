// MonkeyRagdoll: go limp in Gorilla Tag.
//
//   Go limp        A + B (right hand, held a moment) or F3; the same again to get up
//   Mannequin      B + trigger (right hand) or F4: your pose, frozen stiff, tipping over like a statue
//   Backflip       A + trigger (right hand) or F5: from the ground or in the air
//   Spaz F6, handstand, body follows your look, spins, emotes (hold left Y for the wheel), and the menu for all of it: A + X, or F2
//
// Files: Plugin.cs the limp body, Views.cs what you do meanwhile, MonkeyCopy.cs a second monkey that looks like yours, Punch.cs others' punches,
// People.cs others pushing and carrying you, Moves.cs spaz and tagged, Flips.cs the backflips (FlipData.cs: the recordings),
// Stances.cs emotes and held poses, Wheel.cs and Studio.cs, MenuModel.cs with Ui/ and Vr/ the menu, Binds.cs the controls, Tests*.cs the self-test.
//
// How it works. The game only tells other players four things about your monkey: where the body is and how
// it is turned, how the head is turned, and where the two hands are (and how they are turned). While you
// are limp, a physics copy of the monkey falls and tumbles in the real map: torso, head, both upper arms,
// both forearms and both hands, each with its own hit shape fitted to the monkey's real mesh, joined at
// neck, shoulders, elbows and wrists. The parts hit the map and each other. Its pose is written onto your
// own monkey every frame, and the game's normal sync sends that, so everyone sees it.
//
// You stay where you stood: the game's hand movement is off and you watch your monkey fall (or you walk about, fly or
// ride along: Views.cs). Getting up moves you to where the monkey ended. Others can tag the monkey where it lies. Your own tags are held back
// while you are limp (your real hands are nowhere near the monkey's).
//
// Config: BepInEx\config\monkeyragdoll.cfg

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using GorillaLocomotion;
using HarmonyLib;
using UnityEngine;

namespace MonkeyRagdoll
{
    [BepInPlugin("monkeyragdoll", "MonkeyRagdoll", ModVersion)]
    public sealed partial class Plugin : BaseUnityPlugin
    {
        /// <summary>True while the monkey is limp. The tag patch reads it.</summary>
        internal static bool Limp;

        private ConfigEntry<float> _bounce, _grip, _spin, _eyeHeight, _upAfter;

        // ---- what the game gave us, looked up again only when the player or the monkey changes
        private GTPlayer _player;
        private VRRig _rig;
        private Transform _camT, _rigT, _headT, _leftT, _rightT;
        private bool _bound;

        // ---- how you moved just before the drop (the fall starts with this)
        private Vector3 _pHead, _pLeft, _pRight, _vHead, _vLeft, _vRight;
        private bool _watched;

        // ---- the limp body. Parts: 0 torso, 1 head, 2/3/4 left upper arm, forearm, hand, 5/6/7 right.
        private const int Torso = 0, Head = 1, UpL = 2, ForeL = 3, HandL = 4, UpR = 5, ForeR = 6, HandR = 7, Parts = 8;
        private static readonly string[] PartNames = { "body", "head", "left upper arm", "left forearm", "left hand", "right upper arm", "right forearm", "right hand" };
        private readonly GameObject[] _go = new GameObject[Parts];
        private readonly Rigidbody[] _rb = new Rigidbody[Parts];
        private readonly Collider[] _col = new Collider[Parts];
        private readonly Vector3[] _at = new Vector3[Parts];             // where each part starts
        private readonly Quaternion[] _turn = new Quaternion[Parts];
        private Transform _elbowL, _elbowR;                              // the elbows as the game draws them
        private float _reachL, _reachR;

        // ---- wrists: each hand's turn is held against the forearm as the game draws it (index 0 left, 1 right)
        private readonly Quaternion[] _wristRest = { Quaternion.identity, Quaternion.identity };   // a straight hand, in the drawn forearm's space
        private readonly Vector3[] _wristLong = new Vector3[2], _wristFlat = new Vector3[2];        // in the hand's space: along the fingers, through the palm
        private readonly float[] _wristSide = new float[2];                                         // how far the hand tips sideways, degrees
        private const float WristBend = 70f, WristTwist = 70f, WristSlack = 15f;
        private string _wristNote = "";

        // ---- hit shapes, fitted to the monkey's mesh at each drop
        private readonly List<Vector3>[] _pts = new List<Vector3>[Parts];
        private readonly List<Vector3> _verts = new List<Vector3>(8192);
        private readonly List<float> _sorted = new List<float>(8192);
        private Mesh _baked;
        private readonly List<Vector3> _moved = new List<Vector3>(8192);
        private int[] _owner;
        private SkinnedMeshRenderer _ownerSkin;
        private bool _ownerGood, _testing;
        private Vector3 _bodyCentre, _headCentre;                        // in the torso's / the head's own space
        private float _bodyRadius, _bodyHeight, _headRadius;
        private readonly float[] _armRadius = new float[Parts];
        private readonly Vector3[] _handCentre = new Vector3[Parts], _handSize = new Vector3[Parts];
        private string _fitNote = "", _fitDetail = "";

        private Vector3 _headLocalPos;
        private readonly Quaternion[] _localWas = { Quaternion.identity, Quaternion.identity, Quaternion.identity };      // head and hands before the fall
        private float _scale, _since;
        private int _ground, _layer = -1;
        private bool _stepFailed;
        private bool _canHold, _movedByGame;         // held in place without freezing the body
        private Vector3 _holdAt;

        // ---- the first moments after getting up: the game is kept from pulling you back to the old spot
        private static Plugin _me;
        private Vector3 _leftFrom, _seenHead, _landSpeed, _clearAt;
        private float _guardUntil;
        private bool _guarding, _guardOff, _fixing;     // _guardOff: self-test only, to see the pull happen
        private Playspace _anchor;
        private Transform _anchorHead;
        private float _anchorLook;
        private bool _anchorLeft;                       // self-test only: leave the anchor behind, as versions up to 0.5.0 did
        private int _pulls;
        private float _pullWorst;
        private string _pullWhere = "";
        private RigidbodyConstraints _locksWere;
        private bool _locked;

        // ---- your own head is drawn while you watch yourself fall
        private readonly List<GameObject> _shown = new List<GameObject>();
        private readonly List<Collider> _hatShapes = new List<Collider>();
        private GameObject _headWasOff;
        private int _mirror = -1;

        private bool _tagsHeld;
        private MethodInfo _tickAdd, _tickRemove;
        private Vector3? _kick;                       // self-test only: the speed the fall starts with

        private void Awake()
        {
            _me = this;
            SetUpBinds();
            _bounce = Config.Bind("Body", "Bounce", 0.2f, "How much the body bounces off things (0 to 1).");
            _grip = Config.Bind("Body", "Grip", 0.55f, "How much the ground slows a sliding body (0 = ice, 1 = sticky).");
            _spin = Config.Bind("Body", "Spin", 1f, "How hard the body tumbles the way you were moving (0 = no extra tumble).");
            _eyeHeight = Config.Bind("Body", "ViewHeight", 0.2f, "Getting up: how far above the limp body your view lands, in metres.");
            for (int i = 0; i < Parts; i++) _pts[i] = new List<Vector3>(2048);
            _upAfter = Config.Bind("Body", "GetUpAfter", 0f, "Get up by yourself after this many seconds of lying there. 0 = only when you press it.");
            SetUpMoves();
            SetUpPeople();
            SetUpStances();
            SetUpViews();
            SetUpPunch();
            SetUpWheel();
            SetUpStudio();
            SetUpMenu();

            // Your own tags are held back while limp. Without this the mod does not run in a room.
            try
            {
                Type mode = AccessTools.TypeByName("GorillaGameModes.GameMode");
                MethodInfo report = mode != null ? AccessTools.Method(mode, "ReportTag") : null;
                if (report != null)
                {
                    new Harmony("monkeyragdoll").Patch(report, prefix: new HarmonyMethod(typeof(Plugin).GetMethod(nameof(HoldTag), BindingFlags.Static | BindingFlags.NonPublic)));
                    _tagsHeld = true;
                    // Touching somebody also counts for quests, launches (guardian) and knocks back: held back at the root.
                    MethodInfo touch = AccessTools.Method(typeof(GorillaTagger), "TryToTag", new[] { typeof(VRRig), typeof(Vector3), typeof(bool), typeof(bool), typeof(float), typeof(NetPlayer).MakeByRefType(), typeof(NetPlayer).MakeByRefType() });
                    if (touch != null) new Harmony("monkeyragdoll").Patch(touch, prefix: new HarmonyMethod(typeof(Plugin).GetMethod(nameof(HoldTouch), BindingFlags.Static | BindingFlags.NonPublic)));
                    else Logger.LogWarning("Touching others is not held back in this game version.");
                }
            }
            catch (Exception ex) { Logger.LogWarning("Tags could not be held back (" + ex.Message + "); the ragdoll only works outside rooms."); }

            // The same for what else your hands would do while your monkey is somewhere else: no ball is grabbed or thrown from
            // over there (Monke Ball), and a monkey that is flying past does not set off the scenery for others.
            try
            {
                Harmony away = new Harmony("monkeyragdoll.away");
                MethodInfo ball = AccessTools.Method(AccessTools.TypeByName("GameBallPlayerLocal"), "OnUpdateInteract"), scenery = AccessTools.Method(AccessTools.TypeByName("GorillaTag.Cosmetics.EnvironmentProximityReactorManager"), "BroadcastProximityState");
                HarmonyMethod here = new HarmonyMethod(typeof(Plugin).GetMethod(nameof(MonkeyIsHere), BindingFlags.Static | BindingFlags.NonPublic));
                if (ball != null) away.Patch(ball, prefix: here);
                if (scenery != null) away.Patch(scenery, prefix: new HarmonyMethod(typeof(Plugin).GetMethod(nameof(SceneryHere), BindingFlags.Static | BindingFlags.NonPublic)));
                if (ball == null || scenery == null) Logger.LogWarning("Not held back in this game version while you are limp: " + (ball == null ? "balls " : "") + (scenery == null ? "scenery" : ""));
            }
            catch (Exception ex) { Logger.LogWarning("Balls and scenery are not held back while you are limp (" + ex.Message + ")."); }

            // You are held in place while limp WITHOUT making your body kinematic. A kinematic body is what the
            // game itself looks for in public rooms: after 30 s of it, it reports you ("gravity disabled").
            // So the body stays a normal one with its axes locked (GoLimp); the game's own hand-movement step
            // is skipped, and its pushes are taken off again each physics step.
            try
            {
                Harmony hold = new Harmony("monkeyragdoll.hold");
                MethodInfo late = AccessTools.Method(typeof(GTPlayer), "LateUpdate"), physics = AccessTools.Method(typeof(GTPlayer), "FixedUpdate");
                if (late != null && physics != null)
                {
                    hold.Patch(late, prefix: new HarmonyMethod(typeof(Plugin).GetMethod(nameof(SkipStep), BindingFlags.Static | BindingFlags.NonPublic)),
                        postfix: new HarmonyMethod(typeof(Plugin).GetMethod(nameof(AfterStep), BindingFlags.Static | BindingFlags.NonPublic)));
                    hold.Patch(physics, prefix: new HarmonyMethod(typeof(Plugin).GetMethod(nameof(BeforePhysics), BindingFlags.Static | BindingFlags.NonPublic)),
                        postfix: new HarmonyMethod(typeof(Plugin).GetMethod(nameof(HoldStill), BindingFlags.Static | BindingFlags.NonPublic)));
                    _canHold = true;
                }
            }
            catch (Exception ex) { Logger.LogWarning("You cannot be held in place in this game version (" + ex.Message + "); the ragdoll is off."); }

            string flag = Path.Combine(Paths.ConfigPath, "monkeyragdoll.selftest");
            if (File.Exists(flag))
            {
                if (NoJoining()) { StartCoroutine(StayOut()); StartCoroutine(SelfTest()); }
                else { Logger.LogInfo("[selftest] waiting for the game."); Logger.LogInfo("[selftest] FAILED: joining rooms could not be switched off, so nothing was tested."); }
            }
        }

        // Another mod holds your monkey. Slopalytics keeps it in place during a replay from inside the game's own step, with that step left on.
        private static FieldInfo _replayHas;
        private static bool _replayLooked;
        private bool MonkeyAway
        {
            get
            {
                if (!_rig.PostTickRunning) return true;
                if (!_replayLooked)
                {
                    _replayLooked = true;
                    try { Type t = AccessTools.TypeByName("MonkeyStats.ReplayStage"); if (t != null) _replayHas = AccessTools.Field(t, "_stepFor"); } catch { }
                }
                return _replayHas != null && _replayHas.GetValue(null) != null;
            }
        }

        // Your own tags are held back whenever the hands others see are not where your hands are.
        // The same for a moment after a punch or a throw has sent you flying: being shot at somebody is no way to win.
        // And for a second after getting up: other games still have to hear where you are now.
        private static bool HoldTag() { return !Flipping && MonkeyIsHere() && !(_me != null && _me.HandsBusy); }
        private static bool MonkeyIsHere() { return !Limp && !StudioOn && !(_me != null && (Time.time < _me._knockedUntil || Time.time < _me._settleUntil)); }
        private static bool SceneryHere(bool isBelow) { return !isBelow || MonkeyIsHere(); }                       // leaving is always told, or it would stay on for them
        private float _settleUntil, _settleFor = 1f;
        private static bool HoldTouch(ref bool __result, out NetPlayer taggedPlayer, out NetPlayer touchedPlayer)
        {
            taggedPlayer = touchedPlayer = null;
            if (HoldTag()) return true;
            return __result = false;
        }

        // The game's hand-movement step does not run while limp (it is the same early exit the game takes for a held player).
        private static bool SkipStep()
        {
            if ((Limp && !ViewMoves) || StudioHolds) return false;
            if (_me != null) _me.Guard("between the physics step and the hand step");
            return true;
        }

        // Walking about or flying while limp: the game has just moved you, so your see-through self goes where you are now.
        private static void AfterStep()
        {
            if (_me == null) return;
            if (!Limp) { _me.Guard("in the hand step"); return; }
            if (!ViewMoves) return;
            try { _me.ShowLimp(); }
            catch (Exception ex) { _me.ViewFails(ex); }
        }
        private static void BeforePhysics() { if (!Limp && _me != null) _me.Guard("between frames"); }

        // After the game's physics step has added its pushes (gravity, wind, water): take them off again and stand still.
        private static void HoldStill(GTPlayer __instance)
        {
            if (!(Limp && !ViewMoves) && !StudioHolds) { if (_me != null) _me.Guard("in the physics step"); return; }
            Rigidbody rb = __instance.playerRigidBody;
            if (rb == null || rb.isKinematic) return;
            rb.AddForce(-rb.GetAccumulatedForce(), ForceMode.Force);
            rb.AddTorque(-rb.GetAccumulatedTorque(), ForceMode.Force);
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
        }

        private void OnDisable() { GetUp(); Hard(); EndFlip(); EndStances(); _spaz = false; }
        private void OnDestroy() { GetUp(); EndMenu(); _self?.Destroy(); _self = null; }

        // ------------------------------------------------------------------ every frame

        private void LateUpdate()
        {
            float dt = Time.deltaTime;
            ReadBinds(dt);
            if (_fire[(int)Act.Punch])
            {
                _punch.Value = !_punch.Value;
                Logger.LogInfo("Punches: " + (_punch.Value ? "on." : "off."));
                Buzz(GorillaTagger.Instance);
            }
            if (_fire[(int)Act.WhenTagged])
            {
                _whenTagged.Value = !_whenTagged.Value;
                Logger.LogInfo("Drop dead when tagged: " + (_whenTagged.Value ? "on." : "off."));
                Buzz(GorillaTagger.Instance);
            }
            GTPlayer player = GTPlayer.Instance;
            GorillaTagger tagger = GorillaTagger.Instance;
            VRRig rig = tagger != null ? tagger.offlineVRRig : null;
            if (player == null || rig == null) { if (Limp) GetUp(); if (StudioOn) LeaveStudio(); EndStances(); _bound = false; Flipping = _flipHead = false; return; }
            if (Limp && !StudioOn && rig == _rig && player == _player) RideTick(dt);     // first of all: the menu and the wheel hang on your view
            MenuTick(dt);
            WheelTick(dt);
            if (StudioOn) { StudioTick(dt); return; }

            bool limp = _fire[(int)Act.Limp], stiff = _fire[(int)Act.Mannequin];
            if (Limp)
            {
                if (rig != _rig || player != _player) { GetUp(); return; }
                if ((limp || stiff) && _since > 0.4f) { GetUp(); Buzz(tagger); return; }
                if (_upAfter.Value > 0f && _since > _upAfter.Value && _holds == 0 && _overAt <= 0f) { GetUp(); return; }
                PunchTick(dt);
                Pose(dt);
                return;
            }
            if (!_bound || rig != _rig || player != _player) { Flipping = _flipHead = false; if (!Bind(player, rig)) return; }
            if (dt > 0f) Watch(dt);
            ReadySelf();
            if (_fire[(int)Act.Spaz]) { SetSpaz(!_spaz); Buzz(tagger); }
            if (_fire[(int)Act.Flip]) AskFlip();
            StanceTick(dt);
            if (_spaz || _spazMix > 0f) Twitch(dt);
            Flips(dt);
            if (!Limp) PunchTick(dt);
            if (Limp) return;                                                   // the flip ended in a fall
            if (_taggedUntil > 0f)
            {
                if (Time.time > _taggedUntil) _taggedUntil = 0f;
                else if (GoLimp(false)) { _taggedUntil = 0f; Logger.LogInfo("Tagged: dropped dead."); return; }
            }
            if ((limp && GoLimp(false)) || (stiff && GoLimp(true))) Buzz(tagger);
        }

        private PhysicsMaterial _skinNow, _slickNow;    // what the limp body is made of: bounce and grip can be changed while it lies there

        private void FixedUpdate()
        {
            if (_softUntil > 0f && Time.time > _softUntil) Hard();
            if (!Limp) return;
            if (_skinNow != null && _slickNow != null)
            {
                float bounce = Mathf.Clamp01(_bounce.Value) * (_stiff ? 0.25f : 1f), slide = Mathf.Max(Mathf.Clamp01(_grip.Value), _stiff ? 0.75f : 0f);
                if (_skinNow.bounciness != bounce) _skinNow.bounciness = _slickNow.bounciness = bounce;
                if (_skinNow.dynamicFriction != slide) { _skinNow.dynamicFriction = slide; _skinNow.staticFriction = Mathf.Max(Mathf.Clamp01(_grip.Value), _stiff ? 0.85f : 0f); }
            }
            try { People(); }
            catch (Exception ex) { Logger.LogWarning("Others can no longer push or carry you this session (" + ex.Message + ")."); Nobody(); _layer2 = -1; }
            Swivel(ForeL, _elbowL);
            Swivel(ForeR, _elbowR);
            Heavy();
            Caught();
            Rejoin();
        }

        private bool Bind(GTPlayer player, VRRig rig)
        {
            _bound = false; _watched = false;
            Camera cam = player.mainCamera;
            if (cam == null || rig.head == null || rig.leftHand == null || rig.rightHand == null) return false;
            _camT = cam.transform; _rigT = rig.transform;
            _headT = rig.head.rigTarget; _leftT = rig.leftHand.rigTarget; _rightT = rig.rightHand.rigTarget;
            if (_headT == null || _leftT == null || _rightT == null) return false;
            _player = player; _rig = rig;
            _maps[0] = rig.leftThumb; _maps[1] = rig.leftIndex; _maps[2] = rig.leftMiddle; _maps[3] = rig.rightThumb; _maps[4] = rig.rightIndex; _maps[5] = rig.rightMiddle;
            _bound = true;
            return true;
        }

        // Head and hand speed while you are up, so the fall carries on the way you were moving.
        private void Watch(float dt)
        {
            Vector3 h = _camT.position, l = _leftT.position, r = _rightT.position;
            if (_watched) { Speed(ref _vHead, h - _pHead, dt); Speed(ref _vLeft, l - _pLeft, dt); Speed(ref _vRight, r - _pRight, dt); }
            _pHead = h; _pLeft = l; _pRight = r; _watched = true;
        }

        private static void Speed(ref Vector3 v, Vector3 moved, float dt)
        {
            if (moved.sqrMagnitude > 4f) { v = Vector3.zero; return; }       // two metres in one frame is a teleport, not movement
            v = Vector3.Lerp(v, moved / dt, 0.4f);
        }

        private static void Buzz(GorillaTagger tagger)
        {
            try { tagger.StartVibration(true, 0.35f, 0.07f); tagger.StartVibration(false, 0.35f, 0.07f); } catch { }
        }

        // ------------------------------------------------------------------ dropping

        private bool _stiff;                            // a mannequin: one solid piece in the pose you had
        private readonly float[] _fingers = new float[6];
        private readonly VRMap[] _maps = new VRMap[6];  // thumb, index, middle left, then right

        private bool GoLimp(bool stiff)
        {
            if (Limp || !_bound) return false;
            GTPlayer player = _player; VRRig rig = _rig;
            try
            {
                if (!_tagsHeld && Photon.Pun.PhotonNetwork.InRoom) { Logger.LogWarning("Not dropping: tags cannot be held back in this game version."); return false; }
                Rigidbody prb = player.playerRigidBody;
                if (prb == null || prb.isKinematic) return false;                       // the game (or another mod) is holding the player
                if (!_canHold) { Logger.LogWarning("Not dropping: you cannot be held in place in this game version."); return false; }
                if (MonkeyAway) return false;                                           // another mod is holding the monkey (a replay)
                if (player.isClimbing || rig.grabbedRopeIndex != -1) return false;      // not from a rope or a climb
                if (!Ticks()) { Logger.LogWarning("Not dropping: this game version does not let the monkey be posed."); return false; }
                GorillaIK ik = rig.GetComponent<GorillaIK>();
                if (ik == null || ik.leftUpperArm == null || ik.leftLowerArm == null || ik.leftHand == null || ik.rightUpperArm == null || ik.rightLowerArm == null || ik.rightHand == null)
                { Logger.LogWarning("Not dropping: the monkey's arm bones were not found."); return false; }

                _scale = Mathf.Clamp(rig.scaleFactor, 0.05f, 20f);
                _ground = player.locomotionEnabledLayers.value;
                if (_layer < 0)
                {
                    // Two layers nothing in the running game sits on: one for the limp body, one for other players' hands.
                    _layer = FreeLayer(-1);
                    _layer2 = FreeLayer(_layer);
                    if (_layer < 0) _layer = 2;
                    if (_layer2 < 0) Logger.LogWarning("No free layer left: others cannot push or carry you.");
                }
                _rigT.GetPositionAndRotation(out Vector3 pos, out Quaternion rot);
                Vector3 up = rot * Vector3.up;

                // Where every part is right now, from the monkey's own bones.
                _at[Torso] = pos; _turn[Torso] = rot;
                _at[Head] = ik.headBone != null ? ik.headBone.position : _headT.position; _turn[Head] = _headT.rotation;
                Limb(UpL, ik.leftUpperArm.position, ik.leftLowerArm.position, ik.leftHand.position, _leftT.rotation, rot, out _reachL);
                Limb(UpR, ik.rightUpperArm.position, ik.rightLowerArm.position, ik.rightHand.position, _rightT.rotation, rot, out _reachR);
                _elbowL = ik.leftLowerArm; _elbowR = ik.rightLowerArm;

                // A first guess at the body from the game's own body capsule, then the real shapes from the mesh.
                Rough(out Vector3 centre, out float radius, out float height, out Vector3 skullAt, out float skullRadius);
                bool posed = Flipping || StanceOn;
                if (posed) { centre = pos + rot * (BodyMid * _scale); skullAt = _headT.position; }        // the monkey is upside down or so, the game's own shapes are not
                if ((centre - pos).sqrMagnitude > 4f * _scale * _scale) centre = pos;   // nonsense: keep it on the monkey
                Fit(rig, ik, centre, radius, height, skullAt, skullRadius);
                _fitScale = _scale;

                // Start free of the ground: lift everything until the body's capsule touches nothing.
                Vector3 mid = pos + rot * _bodyCentre;
                float half = Mathf.Max(0f, _bodyHeight * 0.5f - _bodyRadius);
                Vector3 lift = Vector3.zero;
                for (int i = 0; i < 25 && Physics.CheckCapsule(mid + lift - up * half, mid + lift + up * half, _bodyRadius * 0.97f, _ground, QueryTriggerInteraction.Ignore); i++)
                    lift += Vector3.up * (0.02f * _scale);

                Vector3 v = _launch ?? _kick ?? _vHead, vl = _launch ?? _kick ?? _vLeft, vr = _launch ?? _kick ?? _vRight;
                if (Flipping && _launch == null) v = vl = vr = _flipSpeed;              // knocked out of a flip: it flies on
                Vector3 flat = Vector3.ProjectOnPlane(v, Vector3.up);
                Vector3 spin = Vector3.Cross(Vector3.up, flat) * (1.6f * Mathf.Max(0f, _spin.Value) / _scale) + UnityEngine.Random.insideUnitSphere * 1.5f;
                spin = Vector3.ClampMagnitude(spin, 12f);
                // A statue is only given a nudge: whether and how it goes over is up to the pose.
                if (stiff) spin = Vector3.ClampMagnitude(Vector3.Cross(Vector3.up, flat) * (0.4f / _scale), 3f) + Quaternion.AngleAxis(UnityEngine.Random.Range(0f, 360f), Vector3.up) * Vector3.forward * (_testHands ? 0f : 0.5f);
                if (Flipping && _launch == null) spin = FlipSpin();
                _stiff = stiff;
                _fingers[0] = rig.leftThumb.calcT; _fingers[1] = rig.leftIndex.calcT; _fingers[2] = rig.leftMiddle.calcT;
                _fingers[3] = rig.rightThumb.calcT; _fingers[4] = rig.rightIndex.calcT; _fingers[5] = rig.rightMiddle.calcT;

                PhysicsMaterial skin = new PhysicsMaterial("MonkeyRagdoll")
                {
                    // A statue lands hard and stands firm: hardly any bounce, hands that do not slide away.
                    bounciness = Mathf.Clamp01(_bounce.Value) * (stiff ? 0.25f : 1f),
                    dynamicFriction = Mathf.Max(Mathf.Clamp01(_grip.Value), stiff ? 0.75f : 0f),
                    staticFriction = Mathf.Max(Mathf.Clamp01(_grip.Value), stiff ? 0.85f : 0f)
                };

                // The arms (not the hands) slide freely. Lying still they stuck to the ground, bent the other way round than drawn.
                PhysicsMaterial slick = new PhysicsMaterial("MonkeyRagdoll arms") { bounciness = skin.bounciness, dynamicFriction = 0.02f, staticFriction = 0.02f, frictionCombine = PhysicsMaterialCombine.Minimum };
                _skinNow = skin; _slickNow = slick;

                // The parts, each with its own hit shape.
                for (int i = 0; i < Parts; i++)
                {
                    GameObject go = new GameObject("MonkeyRagdoll " + PartNames[i]) { layer = _layer };
                    go.transform.SetPositionAndRotation(_at[i] + lift, _turn[i]);
                    DontDestroyOnLoad(go);
                    _go[i] = go;
                    if (i == Torso)
                    {
                        CapsuleCollider c = go.AddComponent<CapsuleCollider>();
                        c.direction = 1; c.center = _bodyCentre; c.radius = _bodyRadius; c.height = _bodyHeight;
                        _col[i] = c;
                    }
                    else if (i == Head)
                    {
                        SphereCollider c = go.AddComponent<SphereCollider>();
                        c.center = _headCentre; c.radius = _headRadius;
                        _col[i] = c;
                    }
                    else if (i == HandL || i == HandR)
                    {
                        BoxCollider c = go.AddComponent<BoxCollider>();
                        c.center = _handCentre[i]; c.size = _handSize[i];
                        _col[i] = c;
                    }
                    else
                    {
                        float length = Vector3.Distance(_at[i], _at[i + 1]);                // an arm piece runs along its own Z to the next joint
                        CapsuleCollider c = go.AddComponent<CapsuleCollider>();
                        c.direction = 2; c.radius = _armRadius[i]; c.center = new Vector3(0f, 0f, length * 0.5f);
                        c.height = Mathf.Max(length + _armRadius[i], _armRadius[i] * 2f);
                        _col[i] = c;
                    }
                    Touches(_col[i], !stiff && !_oldElbows && (i == UpL || i == ForeL || i == UpR || i == ForeR) ? slick : skin, player);
                    if (stiff && i != Torso) { go.transform.SetParent(_go[Torso].transform, true); continue; }    // part of the one solid piece
                    Rigidbody rb = go.AddComponent<Rigidbody>();
                    // Arms are light and loose: they are solid (the body can lie on one) but they never carry the body.
                    rb.mass = i == Torso ? 10f : i == Head ? 1.5f : i == HandL || i == HandR ? 0.2f : i == UpL || i == UpR ? 0.5f : 0.4f;
                    rb.linearDamping = i == Torso ? 0.03f : 0.1f;
                    rb.angularDamping = i == Torso ? 0.5f : i == Head ? 3f : 0.8f;
                    rb.interpolation = RigidbodyInterpolation.Interpolate;
                    rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                    rb.maxAngularVelocity = i == Torso ? 25f : 20f;
                    rb.maxDepenetrationVelocity = 2f * _scale;
                    rb.solverIterations = 16; rb.solverVelocityIterations = 4;
                    _rb[i] = rb;
                }
                if (stiff) _rb[Torso].mass = 13f;
                else
                {
                // The upper arms start inside the head's and each other's reach at the shoulders: those pairs never hit.
                Physics.IgnoreCollision(_col[UpL], _col[Head]); Physics.IgnoreCollision(_col[UpR], _col[Head]);
                Physics.IgnoreCollision(_col[UpL], _col[UpR]);

                Link(Head, Torso, _at[Head] + lift, 40f);                 // neck
                Link(UpL, Torso, _at[UpL] + lift, -1f);                   // shoulders: free, the body itself stops the arm
                Link(UpR, Torso, _at[UpR] + lift, -1f);
                Link(ForeL, UpL, _at[ForeL] + lift, -1f);                 // elbows
                Link(ForeR, UpR, _at[ForeR] + lift, -1f);
                Link(HandL, ForeL, _at[HandL] + lift, -1f);               // wrists: held at the joint only; how far they turn is
                Link(HandR, ForeR, _at[HandR] + lift, -1f);               // kept against the drawn forearm (Wrist), not this piece
                }
                _wristNote = "";
                Straight(0, rig.mainSkin, ik.leftLowerArm, ik.leftHand, HandL);
                Straight(1, rig.mainSkin, ik.rightLowerArm, ik.rightHand, HandR);

                _rb[Torso].linearVelocity = v; _rb[Torso].angularVelocity = spin;
                if (!stiff)
                {
                    _rb[Head].linearVelocity = v;
                    _rb[UpL].linearVelocity = v; _rb[ForeL].linearVelocity = (v + vl) * 0.5f; _rb[HandL].linearVelocity = vl;
                    _rb[UpR].linearVelocity = v; _rb[ForeR].linearVelocity = (v + vr) * 0.5f; _rb[HandR].linearVelocity = vr;
                }

                _headLocalPos = _headT.localPosition;
                if (!posed && _spazMix <= 0f) { _localWas[0] = _headT.localRotation; _localWas[1] = _leftT.localRotation; _localWas[2] = _rightT.localRotation; }

                if (!Follow(rig, false)) { Scrap(); Logger.LogWarning("Not dropping: the monkey could not be taken over."); return false; }
                try { rig.leftHandLink.BreakLink(); rig.rightHandLink.BreakLink(); } catch { }
                // You stay here. The body is NOT frozen (see Awake): it only stands still.
                _holdAt = prb.position; _movedByGame = false; _guarding = false;
                _clearAt = _camT.position;
                FlightStart(mid + lift, _camT.position);
                ViewStart(prb.linearVelocity);
                prb.linearVelocity = Vector3.zero; prb.angularVelocity = Vector3.zero;
                _locksWere = prb.constraints; _locked = true;
                prb.constraints = RigidbodyConstraints.FreezeAll;                        // gravity comes from another script each step; locked axes ignore it
                EndStances();                                                            // first: it puts your own head and hats back the way they were
                if (_flipHead) { _flipHead = false; ShowHead(false); }
                ShowHead(true);
                _since = 0f; _stepFailed = false;
                Limp = true; Flipping = false; _overlaid = false;
                Logger.LogInfo((stiff ? "Mannequin" : "Limp") + ", falling at " + v.magnitude.ToString("0.0") + " m/s. Hit shapes" + _fitNote + ": body " + _bodyRadius.ToString("0.00") + " x " + _bodyHeight.ToString("0.00") + " m, head " + _headRadius.ToString("0.00")
                    + " m, upper arms " + _armRadius[UpL].ToString("0.000") + " / " + _armRadius[UpR].ToString("0.000") + " m thick, forearms " + _armRadius[ForeL].ToString("0.000") + " / " + _armRadius[ForeR].ToString("0.000")
                    + " m, hands " + _handSize[HandL].ToString("0.00") + " / " + _handSize[HandR].ToString("0.00") + " m, arms " + _reachL.ToString("0.00") + " / " + _reachR.ToString("0.00") + " m long.");
                return true;
            }
            catch (Exception ex)
            {
                Scrap();
                Logger.LogWarning("Not dropping (" + ex.Message + ").");
                return false;
            }
        }

        // The two build-time layers, else an unnamed one.
        private static int FreeLayer(int taken)
        {
            int l = LayerMask.NameToLayer("Bake");
            if (l >= 0 && l != taken) return l;
            l = LayerMask.NameToLayer("MeshBakerAtlas");
            if (l >= 0 && l != taken) return l;
            for (int i = 31; i >= 3; i--) if (i != taken && string.IsNullOrEmpty(LayerMask.LayerToName(i))) return i;
            return -1;
        }

        // One arm: shoulder, elbow, wrist. Each piece looks along itself to the next joint; the hand keeps its own turn.
        private void Limb(int first, Vector3 shoulder, Vector3 elbow, Vector3 wrist, Quaternion handTurn, Quaternion rot, out float reach)
        {
            _at[first] = shoulder; _turn[first] = Along(elbow - shoulder, rot);
            _at[first + 1] = elbow; _turn[first + 1] = Along(wrist - elbow, rot);
            _at[first + 2] = wrist; _turn[first + 2] = handTurn;
            reach = Vector3.Distance(shoulder, elbow) + Vector3.Distance(elbow, wrist);
        }

        private static Quaternion Along(Vector3 dir, Quaternion rot)
        {
            if (dir.sqrMagnitude < 1e-8f) return rot;
            dir.Normalize();
            Vector3 hint = rot * Vector3.up;
            if (Mathf.Abs(Vector3.Dot(dir, hint)) > 0.98f) hint = rot * Vector3.forward;
            return Quaternion.LookRotation(dir, hint);
        }

        // The limp body touches the ground the game lets you walk on, its own parts, and the shapes that stand for other
        // players (People.cs). Nothing else in the game, and not you.
        private void Touches(Collider c, PhysicsMaterial skin, GTPlayer player)
        {
            int with = _ground | (1 << _layer) | (_layer2 >= 0 ? 1 << _layer2 : 0);
            c.sharedMaterial = skin;
            c.includeLayers = with;
            c.excludeLayers = ~with;
            if (player.bodyCollider != null) Physics.IgnoreCollision(c, player.bodyCollider);
            if (player.headCollider != null) Physics.IgnoreCollision(c, player.headCollider);
        }

        // A joint that holds two parts together at one point. swing > 0 limits how far it bends from how it is now, in degrees.
        private void Link(int child, int parent, Vector3 at, float swing)
        {
            ConfigurableJoint j = _go[child].AddComponent<ConfigurableJoint>();
            j.connectedBody = _rb[parent];
            j.autoConfigureConnectedAnchor = false;
            j.anchor = _go[child].transform.InverseTransformPoint(at);
            j.connectedAnchor = _go[parent].transform.InverseTransformPoint(at);
            _hangsOn[child] = parent; _hangsAt[child] = j.connectedAnchor;
            j.xMotion = j.yMotion = j.zMotion = ConfigurableJointMotion.Locked;
            if (swing > 0f)
            {
                j.angularXMotion = j.angularYMotion = j.angularZMotion = ConfigurableJointMotion.Limited;
                j.lowAngularXLimit = new SoftJointLimit { limit = -swing };
                j.highAngularXLimit = new SoftJointLimit { limit = swing };
                j.angularYLimit = new SoftJointLimit { limit = swing };
                j.angularZLimit = new SoftJointLimit { limit = swing };
            }
            j.enableCollision = false;                                    // two parts joined to each other always overlap at the joint
        }

        private void Scrap()
        {
            Nobody();
            for (int i = Parts - 1; i >= 0; i--)
            {
                if (_go[i] != null) Destroy(_go[i]);
                _go[i] = null; _rb[i] = null; _col[i] = null;
            }
        }

        // ------------------------------------------------------------------ hit shapes from the real mesh

        // The monkey's skin is baked in its current pose; every point of it goes to the part it sits on, and each
        // part's shape is measured from its points. Where the mesh cannot be read, the sizes fall back to the
        // game's own body and head sizes and plain arm thicknesses.
        private void Fit(VRRig rig, GorillaIK ik, Vector3 bodyMid, float bodyRadius, float bodyHeight, Vector3 skullAt, float skullRadius)
        {
            float s = _scale;
            Quaternion backBody = Quaternion.Inverse(_turn[Torso]), backHead = Quaternion.Inverse(_turn[Head]);
            _bodyCentre = backBody * (bodyMid - _at[Torso]); _bodyRadius = bodyRadius; _bodyHeight = bodyHeight;
            _headCentre = backHead * (skullAt - _at[Head]); _headRadius = skullRadius;
            _armRadius[UpL] = _armRadius[UpR] = 0.055f * s; _armRadius[ForeL] = _armRadius[ForeR] = 0.06f * s;
            for (int h = HandL; h <= HandR; h += 3)
            {
                Vector3 along = _at[h] - _at[h - 1];
                _handCentre[h] = Quaternion.Inverse(_turn[h]) * (along.sqrMagnitude > 1e-8f ? along.normalized * (0.05f * s) : Vector3.zero);
                _handSize[h] = Vector3.one * (0.11f * s);
            }
            _fitNote = " (mesh not read, plain sizes)";
            try
            {
                SkinnedMeshRenderer skin = rig.mainSkin;
                if (skin == null || skin.sharedMesh == null) return;
                if (_baked == null) _baked = new Mesh { name = "MonkeyRagdoll fit", hideFlags = HideFlags.HideAndDontSave };
                skin.BakeMesh(_baked, true);
                _baked.GetVertices(_verts);
                if (_verts.Count < 100) return;
                for (int i = 0; i < Parts; i++) _pts[i].Clear();
                bool byBone = Owners(skin, ik);
                Transform st = skin.transform;
                Matrix4x4 world = Matrix4x4.TRS(st.position, st.rotation, Vector3.one);
                Vector3 up = _turn[Torso] * Vector3.up;
                float half = Mathf.Max(0f, bodyHeight * 0.5f - bodyRadius);
                Vector3 bodyA = bodyMid - up * half, bodyB = bodyMid + up * half;
                Vector3 palmL = _at[HandL] + _turn[HandL] * _handCentre[HandL], palmR = _at[HandR] + _turn[HandR] * _handCentre[HandR];
                for (int n = 0; n < _verts.Count; n++)
                {
                    Vector3 p = world.MultiplyPoint3x4(_verts[n]);
                    if (byBone)
                    {
                        int owner = _owner[n];
                        _pts[owner].Add(Quaternion.Inverse(_turn[owner]) * (p - _at[owner]));
                        continue;
                    }
                    // How far outside each part's rough shape the point is; it belongs to the nearest.
                    int best = Torso; float least = ToLine(p, bodyA, bodyB) - 0.17f * s;
                    Nearer(Head, (p - skullAt).magnitude - 0.13f * s, ref best, ref least);
                    Nearer(UpL, ToLine(p, _at[UpL], _at[ForeL]) - 0.055f * s, ref best, ref least);
                    Nearer(ForeL, ToLine(p, _at[ForeL], _at[HandL]) - 0.06f * s, ref best, ref least);
                    Nearer(HandL, (p - palmL).magnitude - 0.08f * s, ref best, ref least);
                    Nearer(UpR, ToLine(p, _at[UpR], _at[ForeR]) - 0.055f * s, ref best, ref least);
                    Nearer(ForeR, ToLine(p, _at[ForeR], _at[HandR]) - 0.06f * s, ref best, ref least);
                    Nearer(HandR, (p - palmR).magnitude - 0.08f * s, ref best, ref least);
                    _pts[best].Add(Quaternion.Inverse(_turn[best]) * (p - _at[best]));      // kept in the part's own space
                }

                // Body: an upright capsule around the middle of its points.
                List<Vector3> b = _pts[Torso];
                if (b.Count >= 50)
                {
                    Vector3 mean = Vector3.zero;
                    for (int i = 0; i < b.Count; i++) mean += b[i];
                    mean /= b.Count;
                    _sorted.Clear();
                    for (int i = 0; i < b.Count; i++) { float dx = b[i].x - mean.x, dz = b[i].z - mean.z; _sorted.Add(Mathf.Sqrt(dx * dx + dz * dz)); }
                    _bodyRadius = Mathf.Clamp(Part(0.85f), 0.10f * s, 0.28f * s);
                    Span(b, 1, out float low, out float high);
                    _bodyHeight = Mathf.Clamp(high - low, _bodyRadius * 2f + 0.01f * s, 0.9f * s);
                    _bodyCentre = new Vector3(mean.x, (low + high) * 0.5f, mean.z);
                }
                // Head: a ball around the middle of its points.
                List<Vector3> hd = _pts[Head];
                if (hd.Count >= 30)
                {
                    Vector3 mean = Vector3.zero;
                    for (int i = 0; i < hd.Count; i++) mean += hd[i];
                    mean /= hd.Count;
                    _sorted.Clear();
                    for (int i = 0; i < hd.Count; i++) _sorted.Add((hd[i] - mean).magnitude);
                    _headRadius = Mathf.Clamp(Part(0.85f), 0.08f * s, 0.2f * s);
                    _headCentre = mean;
                }
                if (_testing)
                {
                    _fitDetail = "";
                    for (int a = UpL; a <= HandR; a++)
                    {
                        if (_pts[a].Count < 3) continue;
                        _sorted.Clear();
                        for (int i = 0; i < _pts[a].Count; i++) { Vector3 q = _pts[a][i]; _sorted.Add(Mathf.Sqrt(q.x * q.x + q.y * q.y)); }
                        float r50 = Part(0.5f), r90 = Part(0.9f);
                        Span(_pts[a], 0, out float x0, out float x1); Span(_pts[a], 1, out float y0, out float y1); Span(_pts[a], 2, out float z0, out float z1);
                        _fitDetail += PartNames[a] + " n=" + _pts[a].Count + " r50=" + r50.ToString("0.000") + " r90=" + r90.ToString("0.000") + " x=" + x0.ToString("0.00") + ".." + x1.ToString("0.00") + " y=" + y0.ToString("0.00") + ".." + y1.ToString("0.00") + " z=" + z0.ToString("0.00") + ".." + z1.ToString("0.00")
                            + (a == HandL || a == HandR ? "" : " len=" + Vector3.Distance(_at[a], _at[a + 1]).ToString("0.00")) + "; ";
                    }
                }
                // Arm pieces: as thick as their points are far from the bone.
                for (int a = UpL; a <= ForeR; a++)
                {
                    if (a == HandL || _pts[a].Count < 10) continue;
                    _sorted.Clear();
                    for (int i = 0; i < _pts[a].Count; i++) { Vector3 q = _pts[a][i]; _sorted.Add(Mathf.Sqrt(q.x * q.x + q.y * q.y)); }
                    _armRadius[a] = Mathf.Clamp(Part(0.9f), 0.03f * s, 0.13f * s);
                }
                // Hands: a box around the palm and fingers, in the hand's own directions.
                for (int h = HandL; h <= HandR; h += 3)
                {
                    if (_pts[h].Count < 10) continue;
                    Vector3 lo = Vector3.zero, hi = Vector3.zero;
                    for (int axis = 0; axis < 3; axis++) { Span(_pts[h], axis, out float l, out float u); lo[axis] = l; hi[axis] = u; }
                    Vector3 size = hi - lo;
                    for (int axis = 0; axis < 3; axis++) size[axis] = Mathf.Clamp(size[axis], 0.03f * s, 0.3f * s);
                    _handSize[h] = size;
                    _handCentre[h] = Vector3.ClampMagnitude((lo + hi) * 0.5f, 0.2f * s);
                }
                _fitNote = " (from the mesh" + (byBone ? " by bone" : " by nearest part") + ", " + _verts.Count + " points: " + _pts[Torso].Count + " body, " + _pts[Head].Count + " head, " + (_pts[UpL].Count + _pts[ForeL].Count + _pts[UpR].Count + _pts[ForeR].Count) + " arms, " + (_pts[HandL].Count + _pts[HandR].Count) + " hands)";
            }
            catch (Exception ex) { _fitNote = " (mesh not read: " + ex.Message + "; plain sizes)"; }
        }

        // Which part every point of the skin hangs on, found once per mesh: each part's bone is moved aside in turn
        // and the skin baked again; the points that went with it belong to that part. _verts holds the unmoved skin.
        private bool Owners(SkinnedMeshRenderer skin, GorillaIK ik)
        {
            int count = _verts.Count;
            if (_owner != null && _ownerSkin == skin && _owner.Length == count) return _ownerGood;
            _ownerSkin = skin; _owner = new int[count]; _ownerGood = false;
            for (int n = 0; n < count; n++) _owner[n] = -1;
            Transform[] bones = { ik.leftHand, ik.rightHand, ik.leftLowerArm, ik.rightLowerArm, ik.leftUpperArm, ik.rightUpperArm, ik.headBone };
            int[] parts = { HandL, HandR, ForeL, ForeR, UpL, UpR, Head };      // outermost first: a moved arm takes its hand along
            const float aside = 4f;
            int found = 0;
            for (int k = 0; k < bones.Length; k++)
            {
                Transform t = bones[k];
                if (t == null) continue;
                Vector3 was = t.localPosition;
                try
                {
                    t.position += Vector3.up * aside;
                    skin.BakeMesh(_baked, true);
                    _baked.GetVertices(_moved);
                }
                finally { t.localPosition = was; }
                if (_moved.Count != count) return false;
                for (int n = 0; n < count; n++)
                    if (_owner[n] < 0 && (_moved[n] - _verts[n]).sqrMagnitude > aside * aside * 0.25f) { _owner[n] = parts[k]; found++; }
            }
            for (int n = 0; n < count; n++) if (_owner[n] < 0) _owner[n] = Torso;
            _ownerGood = found > count / 20 && found < count;                  // nothing moved, or everything did: not usable
            return _ownerGood;
        }

        private static void Nearer(int part, float d, ref int best, ref float least)
        {
            if (d < least) { least = d; best = part; }
        }

        private static float ToLine(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(1e-8f, ab.sqrMagnitude));
            return (p - (a + ab * t)).magnitude;
        }

        // The value below which the given share of _sorted lies.
        private float Part(float share)
        {
            _sorted.Sort();
            return _sorted[Mathf.Clamp(Mathf.RoundToInt((_sorted.Count - 1) * share), 0, _sorted.Count - 1)];
        }

        // Where the points lie along one axis, leaving out the outermost 2 percent at each end.
        private void Span(List<Vector3> pts, int axis, out float low, out float high)
        {
            _sorted.Clear();
            for (int i = 0; i < pts.Count; i++) _sorted.Add(pts[i][axis]);
            _sorted.Sort();
            low = _sorted[Mathf.RoundToInt((_sorted.Count - 1) * 0.02f)];
            high = _sorted[Mathf.RoundToInt((_sorted.Count - 1) * 0.98f)];
        }

        // ------------------------------------------------------------------ wrists

        // The game draws the forearm from the hand's place alone and the hand from its own turn, so the wrist
        // everyone sees is the hand's turn against that drawn forearm. The falling forearm piece cannot serve:
        // it is round and rolls about its own length. So the straight-wrist turn is worked out once per drop,
        // and the hand is kept within a wrist's range of it: bending, tipping sideways, and twisting.
        private void Straight(int side, SkinnedMeshRenderer skin, Transform fore, Transform hand, int part)
        {
            Quaternion foreTurn = fore.rotation, handTurn = _turn[part];
            Vector3 along = _at[part] - _at[part - 1];
            // Along the fingers, in the hand's own space: the long way of the hand's shape, away from the wrist.
            Vector3 size = _handSize[part], mid = _handCentre[part];
            int longest = size.x >= size.y && size.x >= size.z ? 0 : size.y >= size.z ? 1 : 2;
            int a1 = (longest + 1) % 3, a2 = (longest + 2) % 3;
            Vector3 longAxis = Vector3.zero;
            if (size[longest] > 1.25f * Mathf.Max(size[a1], size[a2]) && Mathf.Abs(mid[longest]) > 1e-4f) longAxis[longest] = Mathf.Sign(mid[longest]);
            else longAxis = mid.sqrMagnitude > 1e-6f ? mid.normalized : Quaternion.Inverse(handTurn) * along.normalized;
            // Through the palm: the thinner of the hand's two other directions.
            int thin = size[a1] <= size[a2] ? a1 : a2, wide = thin == a1 ? a2 : a1;
            bool told = size[thin] < size[wide] * 0.85f;
            _wristSide[side] = told ? 30f : 50f;                  // palm side unknown: the same range all round

            // Straight wrist, best source first: the pose the mesh was built in (hand in line with the forearm).
            string how = "from the pose at the drop";
            Quaternion rest = Quaternion.identity; bool have = false;
            try
            {
                if (skin != null && skin.sharedMesh != null)
                {
                    Transform[] bones = skin.bones; Matrix4x4[] bind = skin.sharedMesh.bindposes;
                    string fName = "none", hName = "none";
                    if (bind != null && Built(bones, bind, fore, out Quaternion foreBuilt, out fName) && Built(bones, bind, hand, out Quaternion handBuilt, out hName))
                    {
                        rest = Quaternion.Inverse(foreBuilt) * handBuilt;
                        // Only believed if it really lays the fingers along the forearm.
                        float off = along.sqrMagnitude > 1e-8f ? Vector3.Angle(foreTurn * rest * longAxis, along) : 180f;
                        have = off < 35f;
                        how = (have ? "from the mesh's own pose (" + off.ToString("0") + " deg off the forearm's line" : "from the pose at the drop (the mesh's own pose was " + off.ToString("0") + " deg off") + ", bones " + fName + " / " + hName + ")";
                    }
                    else how = "from the pose at the drop (skin bones " + fName + " / " + hName + " of " + (bind != null ? bind.Length : 0) + ")";
                }
            }
            catch (Exception ex) { have = false; how = "from the pose at the drop (" + ex.Message + ")"; }
            if (!have)
            {
                // Otherwise: the hand as it is now, swung into line with the forearm (its twist stays as it is).
                Quaternion inLine = along.sqrMagnitude > 1e-8f ? Quaternion.FromToRotation(handTurn * longAxis, along) * handTurn : handTurn;
                rest = Quaternion.Inverse(foreTurn) * inLine;
            }
            // The forearm's own line (the bone looks along its Y to the hand), seen from the straight hand.
            Vector3 line = along.sqrMagnitude > 1e-8f ? (Quaternion.Inverse(foreTurn * rest) * along).normalized : longAxis;
            Vector3 flat = Vector3.zero; flat[thin] = 1f;
            flat = Vector3.ProjectOnPlane(flat, line);
            if (flat.sqrMagnitude < 1e-4f) flat = Vector3.Cross(line, Mathf.Abs(line.x) < 0.9f ? Vector3.right : Vector3.up);
            _wristLong[side] = line; _wristFlat[side] = flat.normalized;
            _wristRest[side] = rest;
            Wristed(part, handTurn, out float bend, out float tip, out float twist);
            _wristNote += (side == 0 ? "left " : "; right ") + how + ", palm " + (told ? "known" : "not known") + ", at the drop bent " + bend.ToString("0") + " tipped " + tip.ToString("0") + " twisted " + twist.ToString("0") + " deg";
        }

        // The skin's own bone at or just under a rig bone, and from it the rig bone's turn in the pose the mesh was built in.
        private static bool Built(Transform[] bones, Matrix4x4[] bind, Transform rigBone, out Quaternion turn, out string name)
        {
            turn = Quaternion.identity; name = "none";
            int best = -1, bestDepth = 99;
            for (int i = 0; i < bones.Length && i < bind.Length; i++)
            {
                int depth = 0;
                for (Transform t = bones[i]; t != null && depth < 4; t = t.parent, depth++)
                    if (t == rigBone) { if (depth < bestDepth) { best = i; bestDepth = depth; } break; }
            }
            if (best < 0) return false;
            // skin bone = rig bone turned by `local`, so the rig bone then = the skin bone's built turn with `local` taken off again
            Quaternion local = Quaternion.Inverse(rigBone.rotation) * bones[best].rotation;
            turn = bind[best].inverse.rotation * Quaternion.Inverse(local);
            name = bones[best].name + (bestDepth > 0 ? "(+" + bestDepth + ")" : "");
            return true;
        }

        // The hand's turn against a straight wrist: bend (palm to back), tip (side to side), twist, in degrees.
        private void Wristed(int part, Quaternion turn, out float bend, out float tip, out float twist)
        {
            Split(part, turn, out _, out Vector3 swing, out twist);
            int side = part == HandL ? 0 : 1;
            Vector3 a = _wristLong[side], n = _wristFlat[side];
            bend = Vector3.Dot(swing, Vector3.Cross(a, n)); tip = Vector3.Dot(swing, n);
        }

        // turn = straight * swing * twist: the twist about the fingers' line, the swing as a turn vector (degrees) across it.
        private void Split(int part, Quaternion turn, out Quaternion straight, out Vector3 swing, out float twist)
        {
            int side = part == HandL ? 0 : 1;
            Transform fore = part == HandL ? _elbowL : _elbowR;
            straight = (fore != null ? fore.rotation : turn) * _wristRest[side];
            Quaternion rel = Quaternion.Inverse(straight) * turn;
            if (rel.w < 0f) rel = new Quaternion(-rel.x, -rel.y, -rel.z, -rel.w);
            Vector3 a = _wristLong[side];
            float along = Vector3.Dot(new Vector3(rel.x, rel.y, rel.z), a);
            float size = Mathf.Sqrt(along * along + rel.w * rel.w);
            Quaternion q = size > 1e-6f ? new Quaternion(a.x * along / size, a.y * along / size, a.z * along / size, rel.w / size) : Quaternion.identity;
            twist = 2f * Mathf.Atan2(along, rel.w) * Mathf.Rad2Deg;
            if (twist > 180f) twist -= 360f; else if (twist < -180f) twist += 360f;
            (rel * Quaternion.Inverse(q)).ToAngleAxis(out float angle, out Vector3 axis);
            if (angle > 180f) angle -= 360f;
            swing = float.IsNaN(axis.x) || float.IsInfinity(axis.x) ? Vector3.zero : axis * angle;
        }

        // The same turn, brought back inside a wrist's range (plus some slack).
        private Quaternion WristHeld(int part, Quaternion turn, float slack)
        {
            int side = part == HandL ? 0 : 1;
            if ((part == HandL ? _elbowL : _elbowR) == null) return turn;
            Split(part, turn, out Quaternion straight, out Vector3 swing, out float twist);
            Vector3 a = _wristLong[side], n = _wristFlat[side], w = Vector3.Cross(a, n);
            float bend = Vector3.Dot(swing, w), tip = Vector3.Dot(swing, n);
            float over = Mathf.Sqrt(bend * bend / ((WristBend + slack) * (WristBend + slack)) + tip * tip / ((_wristSide[side] + slack) * (_wristSide[side] + slack)));
            bool changed = false;
            if (over > 1f) { bend /= over; tip /= over; changed = true; }
            if (Mathf.Abs(twist) > WristTwist + slack) { twist = Mathf.Sign(twist) * (WristTwist + slack); changed = true; }
            if (!changed) return turn;
            Vector3 v = w * bend + n * tip;
            Quaternion swung = v.sqrMagnitude > 1e-8f ? Quaternion.AngleAxis(v.magnitude, v.normalized) : Quaternion.identity;
            return straight * swung * Quaternion.AngleAxis(twist, a);
        }

        // A soft stop: past its range the hand is turned back, as a wrist's end stop would. Inside it, the hand hangs free.
        private void Wrist(int part)
        {
            Rigidbody rb = _rb[part], body = _rb[Torso];
            if (rb == null || body == null) return;
            Quaternion now = rb.rotation;
            (WristHeld(part, now, 0f) * Quaternion.Inverse(now)).ToAngleAxis(out float angle, out Vector3 axis);
            if (angle > 180f) angle -= 360f;
            if (Mathf.Abs(angle) < 0.5f || float.IsNaN(axis.x) || float.IsInfinity(axis.x)) return;
            rb.AddTorque(axis * (angle * Mathf.Deg2Rad * 400f) - (rb.angularVelocity - body.angularVelocity) * 30f, ForceMode.Acceleration);
        }

        // ------------------------------------------------------------------ while limp

        // Other players' games draw the elbow from the hand's place alone. The falling arm is nudged toward that
        // same elbow, so its hit shapes sit where the arm is drawn.
        private void Swivel(int fore, Transform drawn)
        {
            Rigidbody arm = _rb[fore], body = _rb[Torso];
            if (arm == null || body == null || drawn == null) return;
            Vector3 at = arm.position, pull = drawn.position - at;
            if (pull.sqrMagnitude > 1f * _scale * _scale) return;                     // farther than an elbow can be flipped: the drawn arm is somewhere else entirely
            Vector3 drift = arm.GetPointVelocity(at) - body.GetPointVelocity(at);
            // Never more than the arm's own weight (a twelfth of the whole body's): enough to turn a loose arm
            // about its own length, far too little to prop anything. The body gets the same push back.
            Vector3 push = Vector3.ClampMagnitude(pull * 50f - drift * 4f, _oldElbows ? 5f : 9f);
            arm.AddForceAtPosition(push, at, ForceMode.Force);
            body.AddForceAtPosition(-push, at, ForceMode.Force);
        }

        private bool _oldElbows;                        // self-test only: the arms as they were up to 0.5.1

        private void Pose(float dt)
        {
            Rigidbody prb = _player.playerRigidBody;
            if (_go[Torso] == null || _go[Head] == null || _go[HandL] == null || _go[HandR] == null || prb == null) { GetUp(); return; }
            // The game moved the player itself (a teleport, a moving floor): stand up where it put you.
            if (!ViewMoves && (prb.position - _holdAt).sqrMagnitude > 0.09f * _scale * _scale) { _movedByGame = true; GetUp(); return; }
            if (_rig.grabbedRopeIndex != -1) { _movedByGame = true; GetUp(); return; }           // the game hangs you on a rope: that is where you are now
            _since += dt;
            _go[Torso].transform.GetPositionAndRotation(out Vector3 pos, out Quaternion rot);
            Vector3 middle = pos + rot * _bodyCentre;
            if (!Whole()) { GetUp(); return; }
            if (!Physics.CheckSphere(middle, _headRadius, _ground, QueryTriggerInteraction.Ignore)) _clearAt = middle;
            if (Flown(middle, dt) || Elsewhere(middle)) return;
            LimpView was = _viewNow;
            ViewSwitch();
            if (ViewMoves)
            {
                if (_viewNow == LimpView.Fly) Flying(dt);
                if (was == _viewNow && Time.frameCount - _shownFrame <= 1) return;       // the game's hand step puts the pose on (AfterStep)
            }
            else _player.lastHeadPosition = _player.headCollider.transform.position;     // the game's own note of where your head is (you may walk about your room)
            ShowLimp();
        }

        // Every part is somewhere: a room must never see a place that is not a number.
        private bool Whole()
        {
            for (int i = 0; i < Parts; i++) if (_go[i] == null || !Sound(_go[i].transform.position)) return false;
            return true;
        }

        // Puts the limp pose on your monkey, and your see-through self where you are.
        private void ShowLimp()
        {
            if (!Whole()) return;                                   // Pose gets you up
            _shownFrame = Time.frameCount;
            _go[Torso].transform.GetPositionAndRotation(out Vector3 pos, out Quaternion rot);

            // The game's own step for your monkey (fingers, fur, speed) runs, then the limp pose goes on top.
            if (!_stepFailed)
            {
                // It works out your place from the turns the monkey has: they must be your own, not the limp ones.
                Transform neck = _rig.headConstraint;
                Quaternion neckWas = neck != null ? neck.rotation : Quaternion.identity;
                _rigT.rotation = GTPlayerTransform.BodyRotation;
                _headT.localRotation = _localWas[0]; _leftT.localRotation = _localWas[1]; _rightT.localRotation = _localWas[2];
                if (neck != null) neck.rotation = _liveNeck;
                // The game's own hand-holding is off while limp: gripping your hand picks the body up instead.
                try { _rig.leftHandLink.RejectGrabsFor(0.5f); _rig.rightHandLink.RejectGrabsFor(0.5f); } catch { }
                try { _rig.PostTick(); }
                catch (Exception ex) { _stepFailed = true; Logger.LogWarning("The game's monkey step failed while limp (" + ex.Message + "); carrying on without it."); }
                _liveNeck = _headT.rotation;
                _localWas[0] = _headT.localRotation; _localWas[1] = _leftT.localRotation; _localWas[2] = _rightT.localRotation;
                if (neck != null) neck.rotation = neckWas;
                if (ViewMoves) ShowSelf();
            }
            if (_stiff) Fingers();
            _rig.mountedMovingSurfaceId = -1;                       // the floor you stand on yourself is not the limp body's
            _go[HandL].transform.GetPositionAndRotation(out Vector3 lp, out Quaternion lr);
            _go[HandR].transform.GetPositionAndRotation(out Vector3 rp, out Quaternion rr);
            // A hand is never shown further from its shoulder than the arm is long, and nothing further out than the game can send.
            lp = OnArm(UpL, lp, _reachL); rp = OnArm(UpR, rp, _reachR);
            Vector3 at = Within(pos);
            lp += at - pos; rp += at - pos;
            _rigT.SetPositionAndRotation(at, rot);
            _rig.syncPos = at;
            _headT.localPosition = _headLocalPos;
            _headT.rotation = _go[Head].transform.rotation;
            // What is shown never passes what a wrist can do, even with the body lying on the hand.
            _leftT.SetPositionAndRotation(lp, _stiff ? lr : WristHeld(HandL, lr, WristSlack));
            _rightT.SetPositionAndRotation(rp, _stiff ? rr : WristHeld(HandR, rr, WristSlack));
        }

        private readonly int[] _hangsOn = new int[Parts];           // which part each part hangs on, and where on it
        private readonly Vector3[] _hangsAt = new Vector3[Parts];

        // Every physics step. At a very high speed one part can be stopped by a wall while the others fly on, metres apart
        // before the joints pull again: such a part is put back where it belongs at once.
        private void Rejoin()
        {
            if (_stiff || _rb[Torso] == null || _rb[Torso].isKinematic) return;
            float most = 0.3f * _scale;
            for (int i = 0; i < Parts; i++)
            {
                if (i == Torso || _rb[i] == null) continue;
                Rigidbody on = _rb[_hangsOn[i]];                    // earlier in the list, so already in its place
                if (on == null) continue;
                Vector3 at = on.position + on.rotation * _hangsAt[i];
                if (!Sound(at) || (_rb[i].position - at).sqrMagnitude < most * most) continue;
                _rb[i].position = at; _rb[i].linearVelocity = on.linearVelocity; _rb[i].angularVelocity = Vector3.zero;
                _rejoined++;
            }
        }
        private int _rejoined;                                      // for the self-test

        // Measured from the shoulder on the body, not from the upper arm: that can be off the body itself for a moment.
        private Vector3 OnArm(int shoulder, Vector3 hand, float arm)
        {
            Vector3 from = _stiff ? _go[shoulder].transform.position : _go[Torso].transform.TransformPoint(_hangsAt[shoulder]), d = hand - from;
            float most = arm + 0.15f * _scale;                      // a little stretch in a hard hit is fine and always was there
            return d.sqrMagnitude > most * most ? from + d.normalized * most : hand;
        }

        // A mannequin's fingers stay as they were too.
        private void Fingers()
        {
            for (int i = 0; i < 6; i++) if (_maps[i] != null) { _maps[i].calcT = _fingers[i]; _maps[i].LerpFinger(1f, false); }
        }

        // You see your own monkey from outside now, so its head (which the game hides from your own eyes) is drawn.
        private void ShowHead(bool show)
        {
            try
            {
                if (show)
                {
                    _shown.Clear(); _headWasOff = null;
                    _mirror = LayerMask.NameToLayer("MirrorOnly");
                    int seen = _rig.mainSkin != null ? _rig.mainSkin.gameObject.layer : 0;
                    if (_rig.headMesh != null && !_rig.headMesh.activeSelf) { _rig.headMesh.SetActive(true); _headWasOff = _rig.headMesh; }
                    if (_mirror < 0 || seen == _mirror) return;
                    GorillaIK ik = _rig.GetComponent<GorillaIK>();
                    Vector3 headAt = ik != null && ik.headBone != null ? ik.headBone.position : _headT.position;
                    float reach = 0.6f * _scale;
                    foreach (Renderer r in _rigT.GetComponentsInChildren<Renderer>(false))
                        if (r.gameObject.layer == _mirror && Mathf.Min((r.bounds.center - headAt).sqrMagnitude, (r.bounds.center - _headT.position).sqrMagnitude) < reach * reach)
                        {
                            // A hat with a solid shape would be solid ground on that layer, for your own body and hands too.
                            foreach (Collider c in r.GetComponents<Collider>()) if (c.enabled) { c.enabled = false; _hatShapes.Add(c); if (_toldOf.Add("hat " + c.name)) Logger.LogInfo("Solid piece on your head, switched off while your head shows: " + Told(c) + (c.isTrigger ? ", a trigger." : ".")); }
                            r.gameObject.layer = seen; _shown.Add(r.gameObject);
                        }
                }
                else
                {
                    for (int i = 0; i < _shown.Count; i++) if (_shown[i] != null) _shown[i].layer = _mirror;
                    _shown.Clear();
                    for (int i = 0; i < _hatShapes.Count; i++) if (_hatShapes[i] != null) _hatShapes[i].enabled = true;
                    _hatShapes.Clear();
                    if (_headWasOff != null) _headWasOff.SetActive(false);
                    _headWasOff = null;
                }
            }
            catch (Exception ex) { Logger.LogWarning("Your monkey's head could not be " + (show ? "shown" : "hidden again") + " (" + ex.Message + ")."); }
        }

        // ------------------------------------------------------------------ getting up

        private void Unlock()
        {
            if (!_locked) return;
            _locked = false;
            try { if (_player != null && _player.playerRigidBody != null) _player.playerRigidBody.constraints = _locksWere; } catch { }
        }


        private void GetUp()
        {
            if (!Limp) return;
            bool there = _viewNow == LimpView.RideAlong && !_rideLost;              // your eyes are at the body already
            if (_overAt > 0f || _lostFor > 0f) _upAt = _backAt;                     // it is out of the map or far away: not after it
            Limp = false;
            _settleUntil = Time.time + _settleFor;
            EndView();
            Unlock();
            Vector3 v = Vector3.zero, land = Vector3.zero;
            bool haveBody = _go[Torso] != null && _rb[Torso] != null && _camT != null;
            if (haveBody)
            {
                v = _rb[Torso].linearVelocity;
                _go[Torso].transform.GetPositionAndRotation(out Vector3 pos, out Quaternion rot);
                Vector3 centre = pos + rot * _bodyCentre;
                if (_upAt.HasValue) { land = _upAt.Value; v = Vector3.zero; }
                else if (there)
                {
                    land = _camT.position;
                    v = Vector3.ProjectOnPlane(v, Vector3.up) + Vector3.up * Mathf.Max(v.y, Hop());
                }
                else land = Landing(centre);
                if (!Sound(land)) haveBody = false;
                if (!Sound(v)) v = Vector3.zero;
                v = Vector3.ClampMagnitude(v, PunchMath.SpeedFor(StandingMost));            // out of a wild flight you do not carry on at any speed
                if (v.magnitude > 8f) _knockedUntil = Time.time + 3f;
            }
            _upAt = null; _overAt = _lostFor = 0f;
            Scrap();
            ShowHead(false);
            try { if (_rig != null && !_rig.PostTickRunning) Follow(_rig, true); }
            catch (Exception ex) { Logger.LogWarning("The monkey could not be handed back to the game (" + ex.Message + ")."); }
            try
            {
                Rigidbody prb = _player != null ? _player.playerRigidBody : null;
                if (prb != null && !_movedByGame)
                {
                    // The game's own teleport: it puts your view on the spot and restarts hands, head and body from there.
                    Transform pt = _player.transform;
                    _leftFrom = _camT.position;
                    if (haveBody) _player.TeleportTo(land, pt.rotation, false, true);
                    else _player.TeleportTo(pt.position, pt.rotation, false, false);
                    BringAnchor();
                    Fresh(prb, v);
                    if (haveBody && there) Softly(prb);
                    _seenHead = _camT.position; _landSpeed = v;
                    _pulls = 0; _pullWorst = 0f; _pullWhere = "";
                    _guarding = haveBody && !there; _guardUntil = Time.realtimeSinceStartup + 0.5f;
                }
                if (_rig != null && _rigT != null)
                {
                    // The game's step starts from the turns the monkey has: upright and as before the fall, not lying.
                    _rigT.rotation = GTPlayerTransform.BodyRotation;
                    _headT.localRotation = _localWas[0]; _leftT.localRotation = _localWas[1]; _rightT.localRotation = _localWas[2];
                    if (_rig.headConstraint != null) _rig.headConstraint.rotation = _headT.rotation;
                    _rig.PostTick();
                }
            }
            catch (Exception ex)
            {
                Logger.LogWarning("Getting up went wrong (" + ex.Message + ").");
            }
            _watched = false; _vHead = v; _vLeft = v; _vRight = v;
            Logger.LogInfo("Up again.");
        }

        // Where your view lands: above the limp body, high enough that your real hands are not in the floor, and
        // always at a spot with room for your head. Walls between you and the monkey do not matter.
        private Vector3 Landing(Vector3 centre)
        {
            float want = Mathf.Max(0f, _eyeHeight.Value) * _scale, room = _headRadius;
            try
            {
                float low = Mathf.Min(_player.LeftHandRef.controllerTransform.position.y, _player.RightHandRef.controllerTransform.position.y);
                float need = Mathf.Clamp(_camT.position.y - low, 0f, 0.85f * _scale) + 0.08f * _scale;
                if (Physics.Raycast(centre, Vector3.down, out RaycastHit floor, 1.5f * _scale, _ground, QueryTriggerInteraction.Ignore))
                    want = Mathf.Clamp(floor.point.y + need - centre.y, want, 0.9f * _scale);
            }
            catch { }
            for (float h = want; h > -0.001f; h -= 0.1f * _scale)
            {
                Vector3 p = centre + Vector3.up * h;
                if (!Physics.CheckSphere(p, room, _ground, QueryTriggerInteraction.Ignore) && !Physics.Linecast(centre, p, _ground, QueryTriggerInteraction.Ignore)) return p;
            }
            // No room right at the body: the last spot on its way there that had some.
            return (_clearAt - centre).sqrMagnitude < 4f * _scale * _scale ? _clearAt : centre;
        }

        // The game keeps an invisible anchor (Playspace) that follows your head at a limited speed. Within 10 m of it
        // you are held to 1 m from it, so after getting up you were dragged back to where the anchor still was.
        // It comes along now.
        private void BringAnchor()
        {
            if (_anchorLeft) return;
            try
            {
                if (_anchor == null)
                {
                    if (Time.unscaledTime < _anchorLook) return;                    // not there: looked for again now and then, not every frame
                    _anchorLook = Time.unscaledTime + 5f;
                    _anchor = FindFirstObjectByType<Playspace>();
                    GameObject head = _anchor != null ? AccessTools.Field(typeof(Playspace), "_localGorillaHead")?.GetValue(_anchor) as GameObject : null;
                    _anchorHead = head != null ? head.transform : null;
                }
                if (_anchor != null && _anchorHead != null) _anchor.transform.position = _anchorHead.position;
            }
            catch (Exception ex) { Logger.LogWarning("The game's anchor could not be moved along (" + ex.Message + ")."); }
        }

        // The game remembers your last few speeds and throws you with them when a hand touches something.
        // They are set to the speed you land with, so nothing from before the jump is left in there.
        // Getting up with your eyes at a body on the ground: the game's teleport gives you your standing height back, and that
        // shape is deep in the ground until it has shrunk a frame later. Physics would throw you out of there at up to 10 m/s.
        private Rigidbody _soft;
        private float _softWas, _softUntil;
        private void Softly(Rigidbody prb)
        {
            if (_soft == null) { _soft = prb; _softWas = prb.maxDepenetrationVelocity; }
            prb.maxDepenetrationVelocity = Mathf.Min(_softWas, 1.5f * _scale);
            _softUntil = Time.time + 0.7f;
        }
        private void Hard()
        {
            if (_soft != null) _soft.maxDepenetrationVelocity = _softWas;
            _soft = null; _softUntil = 0f;
        }

        private void Fresh(Rigidbody prb, Vector3 v)
        {
            prb.linearVelocity = v;
            try { _player.SetPlayerVelocity(v); } catch { }
        }

        // For half a second after getting up: a jump of more than half a metre in one step, back towards where you
        // stood, is not you moving. You are put back at once, in the same step, so you never see it.
        private void Guard(string where)
        {
            if (!_guarding || _fixing) return;
            if (_player == null || _camT == null || Time.realtimeSinceStartup > _guardUntil)
            {
                _guarding = false;
                if (_pulls > 0) Logger.LogInfo("Landing: pulled back " + _pulls + "x (up to " + _pullWorst.ToString("0.0") + " m, " + _pullWhere + ")" + (_guardOff ? ", left alone for the test." : ", put right each time."));
                return;
            }
            Vector3 head = _camT.position, step = head - _seenHead;
            float limit = 0.5f * _scale;
            bool back = step.sqrMagnitude > limit * limit && (head - _leftFrom).magnitude < (_seenHead - _leftFrom).magnitude - limit * 0.8f;
            if (!back) { _seenHead = head; return; }
            _pulls++;
            if (step.magnitude > _pullWorst) _pullWorst = step.magnitude;
            if (_pullWhere.IndexOf(where, StringComparison.Ordinal) < 0) _pullWhere += (_pullWhere.Length > 0 ? " and " : "") + where;
            if (_guardOff || _pulls > 40) { _seenHead = head; return; }
            _fixing = true;
            try
            {
                Transform pt = _player.transform;
                _player.TeleportTo(_seenHead, pt.rotation, false, true);
                BringAnchor();
                Fresh(_player.playerRigidBody, _landSpeed);
            }
            catch (Exception ex) { _guarding = false; Logger.LogWarning("Landing could not be kept (" + ex.Message + ")."); }
            _fixing = false;
        }

        // ------------------------------------------------------------------ the game's monkey step

        // Your monkey follows you in one step the game runs every frame. Taking that step out lets the limp
        // pose stay on the monkey; everything else about it (network link, fur, cosmetics) is untouched.
        private bool Ticks()
        {
            if (_tickAdd != null && _tickRemove != null) return true;
            try
            {
                Type open = typeof(VRRig).Assembly.GetType("TickSystem`1");
                if (open == null) return false;
                Type closed = open.MakeGenericType(typeof(object));
                const BindingFlags any = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
                _tickAdd = closed.GetMethod("AddPostTickCallback", any);
                _tickRemove = closed.GetMethod("RemovePostTickCallback", any);
            }
            catch { }
            return _tickAdd != null && _tickRemove != null;
        }

        private bool Follow(VRRig rig, bool follow)
        {
            if (!Ticks()) return false;
            (follow ? _tickAdd : _tickRemove).Invoke(null, new object[] { rig });
            return rig.PostTickRunning == follow;
        }
    }
}
