// The emote wheel. Hold its bind and a round menu hangs above your hand: that hand's stick picks, a click of the stick goes to the
// next page, letting go plays the pick. Without a headset it shows in the middle of the game window and the mouse picks.
//
// A slot holds the id of an emote (EmoteBook) or of a move (ActIds). The pages are kept in BepInEx\config\MonkeyRagdoll\wheel.txt.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using GorillaLocomotion;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit;

namespace MonkeyRagdoll
{
    public sealed partial class Plugin
    {
        internal enum WheelSide { Left, Right }
        private ConfigEntry<WheelSide> _wheelHand;
        private readonly List<string[]> _wheel = new List<string[]> { new string[8] };       // pages of 8 ids (emotes or moves), null = empty
        private static readonly string[] WheelMoves = { "backflip", "limp", "mannequin", "spaz", "handstand", "lookbody", "headspin", "spin" };
        private const float WheelWide = 0.30f, WheelAbove = 0.20f, WheelPop = 0.10f;          // metres, metres, seconds
        private const float PickKept = 0.12f;                                                 // letting go of button and stick together still counts

        private bool WheelOpen { get { return _wheelOpen; } }
        private bool _wheelOpen, _wheelAtHand, _wheelOnScreen, _wheelLeft, _wheelFirst, _wheelDrawn;
        private int _wheelPage, _wheelPick = -1, _wheelLast = -1;
        private float _wheelLastAt, _wheelPop, _wheelReset;
        private bool _wheelClicked, _wheelNoSteam;
        private WheelPage _wheelPicture;
        private Surface _wheelFace;
        private WheelScreen _wheelScreen;
        private string _wheelPlaying;
        private Vector2 _wheelMouseFrom, _wheelMouseMoved;
        private bool _wheelMouseMeant;
        private readonly StickHold _wheelStick = new StickHold();
        private LateStep _lateStep;

        private Vector2? _fakeWheelStick;                                                          // self-test only
        private bool? _fakeWheelClick, _fakeWorn;

        private void SetUpWheel()
        {
            _wheelHand = Config.Bind("Wheel", "Hand", WheelSide.Right, "Whose stick picks on the emote wheel; the wheel hangs at that hand.");
            if (!LoadWheel())
            {
                // The emotes may not be read yet: their page is filled in as soon as they are (WheelTick).
                _wheel.Clear();
                _wheel.Add(new string[8]);
                _wheel.Add((string[])WheelMoves.Clone());
                _wheelFirst = true;
            }
            _lateStep = gameObject.AddComponent<LateStep>();
            _lateStep.Me = this;
        }

        // ------------------------------------------------------------------ the pages on disk

        private static string WheelFile { get { return Path.Combine(Paths.ConfigPath, "MonkeyRagdoll", "wheel.txt"); } }

        private bool LoadWheel()
        {
            try
            {
                if (!File.Exists(WheelFile)) return false;
                List<string[]> pages = WheelMath.Read(File.ReadAllLines(WheelFile));
                if (pages.Count == 0) return false;
                _wheel.Clear(); _wheel.AddRange(pages);
                return true;
            }
            catch (Exception ex) { Logger.LogWarning("The emote wheel's file could not be read (" + ex.Message + "); starting with a fresh wheel."); return false; }
        }

        private void SaveWheel()                                     // after the menu changed _wheel
        {
            _wheelFirst = false;
            if (_testing) return;                                    // the owner's own wheel stays as it is during a test
            try
            {
                string file = WheelFile, fresh = file + ".new";
                Directory.CreateDirectory(Path.GetDirectoryName(file) ?? ".");
                File.WriteAllText(fresh, WheelMath.Written(_wheel), new UTF8Encoding(false));
                if (File.Exists(file)) File.Replace(fresh, file, null); else File.Move(fresh, file);
            }
            catch (Exception ex) { Logger.LogWarning("The emote wheel could not be saved (" + ex.Message + ")."); }
        }

        // First time: the first emotes on page one, the moves on page two.
        private void FillWheel()
        {
            if (EmoteBook.All.Count == 0) return;
            _wheelFirst = false;
            if (_wheel.Count > 0 && Array.TrueForAll(_wheel[0], id => id == null))
                for (int i = 0; i < 8 && i < EmoteBook.All.Count; i++) _wheel[0][i] = EmoteBook.All[i].Id;
            SaveWheel();
        }

        // ------------------------------------------------------------------ every frame

        private void WheelTick(float dt)
        {
            if (_wheelFirst) FillWheel();
            if (!_wheelOpen)
            {
                _wheelStick.LetGo(WheelStick(_wheelLeft).sqrMagnitude < 0.06f);
                if (_fire[(int)Act.Wheel]) OpenWheel(); else WheelAhead();
                return;
            }
            // Nothing else fires while it is open, and what is held now does nothing until it was let go.
            for (int i = 0; i < _watchedInputs.Count; i++) _used[_watchedInputs[i]] = true;
            for (int a = 0; a < Acts; a++) _fire[a] = false;

            if (Limp || StudioOn || !_bound || _player != GTPlayer.Instance || _recording >= 0 || WheelNotMeant()) { CloseWheel(); return; }
            if (!Holding(Act.Wheel))
            {
                int pick = _wheelPick >= 0 ? _wheelPick : Time.unscaledTime - _wheelLastAt < PickKept ? _wheelLast : -1;
                string id = pick >= 0 ? WheelId(_wheelPage, pick) : null;
                CloseWheel();
                if (id != null) WheelDo(id);
                return;
            }
            _wheelStick.Hold();

            // The next page: a click of the stick, or with the mouse a click or the wheel.
            bool click = WheelClick(_wheelLeft);
            int turn = click && !_wheelClicked ? 1 : 0;
            _wheelClicked = click;
            Vector2 at = WheelStick(_wheelLeft);
            if (_wheelOnScreen) WheelMouse(ref at, ref turn);
            if (turn != 0 && _wheel.Count > 1)
            {
                _wheelPage = ((_wheelPage + turn) % _wheel.Count + _wheel.Count) % _wheel.Count;
                WheelBuzz(0.4f, 0.04f);
                WheelShow();
            }

            int now = WheelMath.Pick(at.x, at.y, _wheelPick);
            if (now != _wheelPick)
            {
                if (_wheelPick >= 0) { _wheelLast = _wheelPick; _wheelLastAt = Time.unscaledTime; }
                _wheelPick = now;
                if (now >= 0) WheelBuzz(0.15f, 0.02f);
                WheelShow();
            }
            else if (WheelPlays() != _wheelPlaying) WheelShow();
            if (now < 0 && turn != 0) _wheelLast = -1;                // the kept pick was on the page before
        }

        // Left X and Y together open Slopalytics' menu: then this one was not meant. (Not when the wheel's own bind has both.)
        private bool WheelNotMeant()
        {
            if (!IsDown(2) || !IsDown(3)) return false;
            foreach (Combo b in _binds[(int)Act.Wheel]) if (Array.IndexOf(b.Parts, 2) >= 0 && Array.IndexOf(b.Parts, 3) >= 0) return false;
            return true;
        }

        private void OpenWheel()
        {
            if (_wheelOpen || Limp || StudioOn || !_bound || _player != GTPlayer.Instance || !Holding(Act.Wheel) || WheelNotMeant()) return;
            if (MonkeyAway) return;                                  // a Slopalytics replay has your monkey, and uses Y itself
            bool worn = _fakeWorn ?? XRSettings.isDeviceActive, keys = true;
            foreach (Combo b in _binds[(int)Act.Wheel])
            {
                bool all = true;
                foreach (int i in b.Parts) all &= IsDown(i);
                if (all && b.Pads) keys = false;
            }
            _wheelAtHand = worn;
            _wheelOnScreen = !worn || keys;                          // opened with the keyboard: you may be looking at the monitor
            _wheelLeft = _wheelHand.Value == WheelSide.Left;
            _wheelOpen = true; _wheelPop = 0f; _wheelPick = _wheelLast = -1; _wheelPage = 0;
            _wheelClicked = WheelClick(_wheelLeft);
            _wheelMouseMeant = false; _wheelMouseMoved = Vector2.zero;
            UnityEngine.InputSystem.Mouse m = UnityEngine.InputSystem.Mouse.current;
            _wheelMouseFrom = m != null ? m.position.ReadValue() : Vector2.zero;
            _wheelStick.Hold();
            for (int i = 0; i < _watchedInputs.Count; i++) _used[_watchedInputs[i]] = true;
            try
            {
                if (_wheelPicture == null) _wheelPicture = new WheelPage();
                if (_wheelFace == null) { _wheelFace = new Surface(WheelPage.Size, WheelPage.Size, "Wheel", s => Logger.LogWarning(s)); _wheelFace.Create(); }
            }
            catch (Exception ex) { Logger.LogWarning("The emote wheel cannot be drawn (" + ex.Message + "); it still works."); }
            if (_wheelOnScreen)
            {
                if (_wheelScreen == null) { _wheelScreen = gameObject.AddComponent<WheelScreen>(); _wheelScreen.Me = this; }
                _wheelScreen.enabled = true;
            }
            WheelShow();
            WheelBuzz(0.3f, 0.03f);
        }

        // The first picture takes a moment (fonts and all). It is drawn ahead of time, so the wheel is there at once when you first ask for it.
        private bool _wheelAhead;
        private void WheelAhead()
        {
            if (_wheelAhead || !_bound || _rig == null || _wheelFirst) return;
            _wheelAhead = true;
            try { if (_wheelPicture == null) { _wheelPicture = new WheelPage(); WheelShow(); } }
            catch (Exception ex) { _wheelPicture = null; Logger.LogWarning("The emote wheel could not be drawn ahead of time (" + ex.Message + ")."); }
        }

        private void CloseWheel()
        {
            if (!_wheelOpen) return;
            _wheelOpen = false; _wheelPick = -1;
            _wheelFace?.Show(false);
            if (_wheelScreen != null) _wheelScreen.enabled = false;
            _wheelStick.Ending();
        }

        private void WheelDo(string id)
        {
            Emote e = EmoteBook.Find(id);
            if (e != null) { PlayEmote(e); return; }                 // the one that plays already: PlayEmote stops it
            int act = Array.IndexOf(ActIds, id);
            if (act >= 0 && act != (int)Act.Wheel) _ask[act] = true; // done on the next frame, as if pressed in the menu
        }

        private string WheelId(int page, int slot)
        {
            if (page < 0 || page >= _wheel.Count || _wheel[page] == null || slot >= _wheel[page].Length) return null;
            string id = _wheel[page][slot];
            return id != null && (EmoteBook.Find(id) != null || Array.IndexOf(ActIds, id) >= 0) ? id : null;
        }

        private string WheelPlays()
        {
            if (Playing != null) return Playing.Id;
            for (int a = (int)Act.Handstand; a <= (int)Act.Spin; a++) if (MoveIsOn((Act)a)) return ActIds[a];
            return Flipping ? "backflip" : _spaz ? "spaz" : null;
        }

        // A new look for the picture. Only when something changed: the page draws on its own thread and keeps the last one.
        private void WheelShow()
        {
            WheelLook look = new WheelLook { Picked = _wheelPick, Page = _wheelPage, Pages = _wheel.Count, Playing = _wheelPlaying = WheelPlays() };
            for (int i = 0; i < 8; i++)
            {
                string id = WheelId(_wheelPage, i);
                if (id == null) continue;
                Emote e = EmoteBook.Find(id);
                look.Ids[i] = id; look.Names[i] = e != null ? e.Name : ActNames[Array.IndexOf(ActIds, id)];
            }
            Color32 fur = _rig.playerColor;
            look.Fur = (uint)(fur.r << 16 | fur.g << 8 | fur.b);
            _wheelPicture?.Set(look);
        }

        // ------------------------------------------------------------------ stick and mouse

        private Vector2 WheelStick(bool left)
        {
            if (_fakeWheelStick.HasValue) return _fakeWheelStick.Value;
            ControllerInputPoller p = ControllerInputPoller.instance;
            return p == null ? Vector2.zero : left ? p.leftControllerPrimary2DAxis : p.rightControllerPrimary2DAxis;
        }

        // The game asks SteamVR for this one; other headset software tells it the plain way.
        private bool WheelClick(bool left)
        {
            if (_fakeWheelClick.HasValue) return _fakeWheelClick.Value;
            if (!_wheelNoSteam)
            {
                try { if (SteamClick(left)) return true; }
                catch (Exception) { _wheelNoSteam = true; }
            }
            return InputDevices.GetDeviceAtXRNode(left ? XRNode.LeftHand : XRNode.RightHand).TryGetFeatureValue(UnityEngine.XR.CommonUsages.primary2DAxisClick, out bool down) && down;
        }

        private static bool SteamClick(bool left)
        {
            return left ? Valve.VR.SteamVR_Actions.gorillaTag_LeftJoystickClick.GetState(Valve.VR.SteamVR_Input_Sources.LeftHand)
                        : Valve.VR.SteamVR_Actions.gorillaTag_RightJoystickClick.GetState(Valve.VR.SteamVR_Input_Sources.RightHand);
        }

        // Where the mouse is, seen from the middle of the window; a mouse caught by the game: how far it was moved.
        // It only counts once it was moved, or whatever it happened to lie on would be picked.
        private void WheelMouse(ref Vector2 at, ref int turn)
        {
            UnityEngine.InputSystem.Mouse m = UnityEngine.InputSystem.Mouse.current;
            if (m == null || !Application.isFocused || _fakeWheelStick.HasValue) return;
            if (m.leftButton.wasPressedThisFrame) turn = 1;
            float roll = m.scroll.ReadValue().y;
            if (roll != 0f) turn = roll < 0f ? 1 : -1;
            float half = WheelRect().width * 0.5f;
            Vector2 pointer;
            if (Cursor.lockState == CursorLockMode.Locked) pointer = _wheelMouseMoved = Vector2.ClampMagnitude(_wheelMouseMoved + m.delta.ReadValue(), half * 0.7f);
            else
            {
                Vector2 now = m.position.ReadValue();
                if (!_wheelMouseMeant && (now - _wheelMouseFrom).sqrMagnitude < 25f) return;
                _wheelMouseMeant = true;
                pointer = now - new Vector2(Screen.width, Screen.height) * 0.5f;
            }
            pointer /= Mathf.Max(1f, half);
            if (pointer.sqrMagnitude > at.sqrMagnitude) at = pointer;
        }

        private void WheelBuzz(float strength, float seconds)
        {
            GorillaTagger t = GorillaTagger.Instance;
            if (t != null && _wheelAtHand) try { t.StartVibration(_wheelLeft, strength, seconds); } catch { }
        }

        // ------------------------------------------------------------------ where it shows

        private static Rect WheelRect()
        {
            float most = Mathf.Min(Screen.width, Screen.height) * 0.85f, side = Mathf.Floor(most >= WheelPage.Size ? WheelPage.Size : most);
            return new Rect(Mathf.Floor((Screen.width - side) * 0.5f), Mathf.Floor((Screen.height - side) * 0.5f), side, side);
        }

        // Late in the frame, when the game has moved you and your hands.
        private void WheelPlace(float dt)
        {
            if (!_wheelOpen || _wheelFace == null || _player == null || _camT == null) return;
            if (_wheelPicture != null && _wheelPicture.Picture(out byte[] pixels, out int first, out int end)) { _wheelFace.Upload(pixels, first, end); _wheelDrawn = true; }
            Transform face = _wheelFace.Transform;
            if (face == null || !_wheelAtHand) return;
            _wheelPop = Mathf.Min(1f, _wheelPop + dt / WheelPop);
            float s = Mathf.Clamp(_player.scale, 0.05f, 20f);
            Transform hand = _wheelLeft ? _player.LeftHandRef.controllerTransform : _player.RightHandRef.controllerTransform;   // your real hand: the monkey's may be somewhere else
            if (hand == null) return;
            Vector3 up = GTPlayerTransform.Up, at = hand.position + up * (WheelAbove * s), away = at - _camT.position;
            if (away.sqrMagnitude < 1e-6f) away = _camT.forward;
            // Straight under or over your eyes: its top is the far side, so it still faces you.
            if (Vector3.Cross(away.normalized, up).sqrMagnitude < 1e-4f) up = Vector3.Cross(away.normalized, _camT.forward).sqrMagnitude > 0.05f ? _camT.forward * -Mathf.Sign(Vector3.Dot(away, up)) : _camT.up;
            face.SetPositionAndRotation(at, Quaternion.LookRotation(away, up));
            _wheelFace.SetWidth(WheelWide * s * Mathf.Lerp(0.35f, 1f, Ease(_wheelPop)));
            _wheelFace.Show(_wheelDrawn);
        }

        /// <summary>Runs after everything else that moves you in a frame: the wheel at your hand, and the studio's monkeys.</summary>
        [DefaultExecutionOrder(9000)]
        private sealed class LateStep : MonoBehaviour
        {
            internal Plugin Me;

            private void LateUpdate()
            {
                if (Me == null) return;
                if (!Me.isActiveAndEnabled) { Me.CloseWheel(); Me._wheelStick.LetGo(true); Me.StudioDrop("the mod was switched off"); return; }
                Me.WheelPlace(Time.unscaledDeltaTime);
                if (StudioOn) Me.StudioStep(Mathf.Min(Time.unscaledDeltaTime, 0.25f));
            }

            private void OnDisable() { if (Me != null) { Me.CloseWheel(); Me._wheelStick.LetGo(true); Me.StudioDrop("the mod was switched off"); } }
        }

        /// <summary>The wheel on the monitor. Only switched on while it shows, so it costs nothing otherwise.</summary>
        private sealed class WheelScreen : MonoBehaviour
        {
            internal Plugin Me;
            private Material _exact;
            private bool _looked;

            private void Awake() { useGUILayout = false; }

            private void OnGUI()
            {
                if (Event.current.type != EventType.Repaint || Me == null || !Me._wheelDrawn || Me._wheelFace == null || Me._wheelFace.Picture == null) return;
                if (!_looked)
                {
                    _looked = true;
                    Shader s = Shader.Find("Legacy Shaders/Particles/Alpha Blended Premultiply");
                    if (s == null) s = Shader.Find("Particles/Alpha Blended Premultiply");
                    if (s != null) _exact = new Material(s) { hideFlags = HideFlags.HideAndDontSave };
                }
                GUI.depth = 800;
                if (_exact == null) { GUI.DrawTexture(WheelRect(), Me._wheelFace.Picture, ScaleMode.StretchToFill, true); return; }
                bool was = GL.sRGBWrite;
                GL.sRGBWrite = QualitySettings.activeColorSpace == ColorSpace.Linear;
                Graphics.DrawTexture(WheelRect(), Me._wheelFace.Picture, new Rect(0f, 0f, 1f, 1f), 0, 0, 0, 0, Color.white, _exact);
                GL.sRGBWrite = was;
            }

            private void OnDestroy() { if (_exact != null) Destroy(_exact); }
        }

        /// <summary>
        /// Keeps the game from turning you while the stick picks: the game's own list of things that need the stick (arcade machines,
        /// toy cars). Once the wheel is gone you turn again when the stick was back in the middle, or after two seconds.
        /// </summary>
        private sealed class StickHold : ISnapTurnOverride
        {
            private GorillaSnapTurn _turn;
            private bool _on;
            private float _until;

            public bool On { get { return _on; } }

            public void Hold()
            {
                _until = float.MaxValue;
                if (_on && _turn != null) return;
                GorillaTagger t = GorillaTagger.Instance;
                _turn = t != null ? t.GetComponent<GorillaSnapTurn>() : null;
                if (_turn == null) return;
                _turn.SetTurningOverride(this);
                _on = true;
            }

            public void Ending() { _until = Time.unscaledTime + 2f; }

            public void LetGo(bool rest)
            {
                if (!_on || (!rest && Time.unscaledTime < _until)) return;
                _on = false;
                if (_turn != null) _turn.UnsetTurningOverride(this);
            }

            public bool TurnOverrideActive() { return _on; }         // asked by the game every frame; LetGo takes it off the list first
        }
    }

    /// <summary>The wheel's sums, without the game: which slice, and the file.</summary>
    internal static class WheelMath
    {
        private const float In = 0.38f, Out = 0.32f, Slack = 6f;     // the middle is left at In and reached again at Out; a slice is held 6 degrees past its edge

        /// <summary>Which of the 8 slices the stick points at: 0 = up, then clockwise; -1 = at rest. was = the slice until now.</summary>
        public static int Pick(float x, float y, int was)
        {
            float far = Mathf.Sqrt(x * x + y * y);
            if (!(far >= (was < 0 ? In : Out))) return -1;           // also when the stick reports no number
            float angle = Mathf.Atan2(x, y) * Mathf.Rad2Deg;
            if (was >= 0 && Mathf.Abs(Mathf.DeltaAngle(was * 45f, angle)) < 22.5f + Slack) return was;
            return (Mathf.RoundToInt(angle / 45f) + 8) % 8;
        }

        /// <summary>One page a line, eight ids with commas between them, - for an empty slot. Lines that start with # are notes.</summary>
        public static List<string[]> Read(string[] lines)
        {
            List<string[]> pages = new List<string[]>();
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                string[] ids = line.Split(','), page = new string[8];
                for (int i = 0; i < 8 && i < ids.Length; i++) { string id = ids[i].Trim(); page[i] = id.Length == 0 || id == "-" ? null : id; }
                pages.Add(page);
            }
            return pages;
        }

        public static string Written(List<string[]> pages)
        {
            StringBuilder s = new StringBuilder();
            s.Append("# The emote wheel. One line is one page: eight slots, starting at the top and going round to the right.\r\n");
            s.Append("# A slot is the id of an emote or a move; - is an empty slot. Easier to change in the menu, on the page Wheel.\r\n");
            foreach (string[] page in pages)
            {
                for (int i = 0; i < 8; i++) { if (i > 0) s.Append(", "); s.Append(page != null && i < page.Length && page[i] != null ? page[i] : "-"); }
                s.Append("\r\n");
            }
            return s.ToString();
        }
    }
}
