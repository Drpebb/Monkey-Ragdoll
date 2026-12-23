// What the parts of the mod agree on. Everybody builds against this file; only change it with the owner of the integration.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace MonkeyRagdoll
{
    // ------------------------------------------------------------------ emotes

    /// <summary>
    /// One moment of an emote, at monkey size 1. Game axes: x = the monkey's right, y = up, z = ahead.
    /// "Middle" is Plugin.WholeMid seen from the rig's own origin.
    /// </summary>
    internal struct EmotePose
    {
        public Vector3 Mid;                          // the monkey's middle, from the spot on the ground straight under you: x right, y above the ground, z ahead (the way you face)
        public Quaternion Body;                      // the body against "upright, facing ahead" (identity = standing as always)
        public Quaternion Head;                      // the head against the body
        public Vector3 Left, Right;                  // the wrists from the middle, in the body's own space
        public Quaternion LeftTurn, RightTurn;       // the hands in the body's own space; only meant when the emote has HandTurns
        public float LThumb, LIndex, LMiddle, RThumb, RIndex, RMiddle;       // how far each finger is closed, 0..1
    }

    /// <summary>A recorded or made animation of the monkey. Built-in ones come from Assets/emotes.bin, your own from files.</summary>
    internal sealed class Emote
    {
        public const int Wide = 31;                  // numbers per frame, in the order of EmotePose
        public string Id = "", Name = "";
        public bool Loop;                            // starts again at the end; else it plays once and stops by itself
        public bool ByWalking;                       // a walk: its steps go as fast as you move (slowly on the spot when you stand still)
        public bool HandTurns;                       // hand turns were recorded; else straight wrists are worked out
        public bool Mine;                            // made in the studio
        public float Rate = 30f;                     // frames a second
        public short[] Data = new short[0];          // Wide per frame: Mid mm x3, Body xyzw /32767, Head xyzw, Left mm x3, Right mm x3, LeftTurn xyzw, RightTurn xyzw, six fingers /1000
        public int Frames { get { return Data.Length / Wide; } }
        public float Seconds { get { return Frames < 2 ? 0f : (Loop ? Frames : Frames - 1) / Rate; } }

        /// <summary>The pose at this many seconds, blended between frames; a loop runs from its last frame into its first.</summary>
        public void At(float t, out EmotePose p)
        {
            p = default;
            int n = Frames;
            if (n == 0) { p.Body = p.Head = p.LeftTurn = p.RightTurn = Quaternion.identity; return; }
            float f = Mathf.Max(0f, t) * Rate;
            if (Loop) f = Mathf.Repeat(f, n); else f = Mathf.Min(f, n - 1);
            int a = Mathf.Min((int)f, n - 1), b = a + 1 < n ? a + 1 : Loop ? 0 : a;
            float k = f - a;
            p.Mid = Vector3.Lerp(V(a, 0), V(b, 0), k);
            p.Body = Q(a, b, 3, k); p.Head = Q(a, b, 7, k);
            p.Left = Vector3.Lerp(V(a, 11), V(b, 11), k); p.Right = Vector3.Lerp(V(a, 14), V(b, 14), k);
            p.LeftTurn = Q(a, b, 17, k); p.RightTurn = Q(a, b, 21, k);
            p.LThumb = F(a, b, 25, k); p.LIndex = F(a, b, 26, k); p.LMiddle = F(a, b, 27, k);
            p.RThumb = F(a, b, 28, k); p.RIndex = F(a, b, 29, k); p.RMiddle = F(a, b, 30, k);
        }

        private Vector3 V(int f, int at) { int i = f * Wide + at; return new Vector3(Data[i], Data[i + 1], Data[i + 2]) * 0.001f; }
        private float F(int a, int b, int at, float k) { return Mathf.Lerp(Data[a * Wide + at], Data[b * Wide + at], k) * 0.001f; }
        private Quaternion Q(int a, int b, int at, float k) { return Quaternion.Slerp(One(a * Wide + at), One(b * Wide + at), k); }
        private Quaternion One(int i)
        {
            Vector4 v = new Vector4(Data[i], Data[i + 1], Data[i + 2], Data[i + 3]);
            float m = v.magnitude;
            return m < 1f ? Quaternion.identity : new Quaternion(v.x / m, v.y / m, v.z / m, v.w / m);
        }

        /// <summary>Writes one moment into a frame (the studio builds its emotes with this).</summary>
        public static void Put(short[] data, int frame, in EmotePose p)
        {
            int i = frame * Wide;
            void S(float v) { data[i++] = (short)Mathf.Clamp(Mathf.RoundToInt(v), -32767, 32767); }
            void P(Vector3 v) { S(v.x * 1000f); S(v.y * 1000f); S(v.z * 1000f); }
            void R(Quaternion q) { q.Normalize(); S(q.x * 32767f); S(q.y * 32767f); S(q.z * 32767f); S(q.w * 32767f); }
            P(p.Mid); R(p.Body); R(p.Head); P(p.Left); P(p.Right); R(p.LeftTurn); R(p.RightTurn);
            S(p.LThumb * 1000f); S(p.LIndex * 1000f); S(p.LMiddle * 1000f); S(p.RThumb * 1000f); S(p.RIndex * 1000f); S(p.RMiddle * 1000f);
        }
    }

    // ------------------------------------------------------------------ pictures that can be pressed

    /// <summary>Something flat you can point at: the menu. Draws itself into plain pixels, away from Unity.</summary>
    internal interface IPage
    {
        int Width { get; }
        int Height { get; }
        /// <summary>Where the pointer is, 0..1 from the left and from the TOP.</summary>
        void PointerMove(float u, float v);
        void PointerDown(float u, float v);
        void PointerUp(float u, float v);
        void PointerGone();
        /// <summary>Lines, + = up.</summary>
        void Scroll(float lines);
        /// <summary>
        /// Call every frame while it shows. False = nothing changed. Else the finished picture: BGRA, 4 bytes a pixel, colour already
        /// multiplied by alpha, BOTTOM row first, and which rows [firstRow, endRow) changed since the last call. Must be quick:
        /// the drawing itself happens on the page's own thread. The array stays untouched until the next call.
        /// </summary>
        bool Picture(out byte[] pixels, out int firstRow, out int endRow);
    }

    // ------------------------------------------------------------------ what the menu shows and does

    internal struct EmoteInfo { public string Id, Name; public bool Mine, Loop; public float Seconds; }
    internal struct SettingRange { public float Min, Max, Step, Default; public bool Log; }
    internal enum StudioState { Off, Ready, Countdown, Recording, Review }
    internal struct StudioInfo
    {
        public StudioState State;
        public float Countdown;            // seconds until it records
        public float Recorded, Most;       // seconds recorded so far, and the longest it takes
        public float Length, From, To;     // review: the whole take, and the part that is kept
        public float Playhead;             // review: where the shown playback is, in the whole take
        public bool Playing, Loop, Floor;
        public string Name;
    }

    /// <summary>
    /// Everything the menu needs from the mod; no Unity types, so the menu also runs in the test bench on the desktop.
    /// Ids of moves: limp mannequin backflip spaz handstand lookbody headspin spin. Binds also: menu wheel tagged punch.
    /// </summary>
    internal interface IMenuModel
    {
        string Version { get; }
        uint Fur { get; }                                       // 0xRRGGBB, your monkey's colour
        bool InHeadset { get; }                                 // the menu hangs in the game world (else it is on the monitor)
        bool PunchPossible { get; }

        bool MoveOn(string id);                                 // switched on, or happening right now
        void DoMove(string id);                                 // do it / switch it over

        int BindCount(string id);
        string BindText(string id, int n);                      // "Right A + Left X"
        void RemoveBind(string id, int n);
        void StartBind(string id);                              // listens; holding buttons and letting go sets it
        void StopBind();
        string BindingId { get; }                               // the one listening now, or null
        string BindingSoFar { get; }                            // what is held so far, or ""
        string BindNote { get; }                                // a message about the last change, or ""

        // Settings by key (see SettingKeys).
        bool Bool(string key);
        void Set(string key, bool on);
        float Number(string key);
        void Set(string key, float value);
        int Choice(string key);
        void SetChoice(string key, int at);
        SettingRange Range(string key);
        string Says(string key);                                // the value in words: "2.5 m", "never"
        void SettingsDone();                                    // the slider was let go: save

        int EmoteCount { get; }
        EmoteInfo EmoteAt(int i);
        string PlayingEmote { get; }                            // id, or null
        void PlayEmote(string id);                              // the one that plays already: stops it
        void StopEmote();
        void RenameEmote(string id, string name);               // your own only
        void DeleteEmote(string id);                            // your own only

        int WheelPages { get; }
        string WheelSlot(int page, int slot);                   // emote or move id, or null; 8 slots a page, 0 = top, clockwise
        void SetWheelSlot(int page, int slot, string id);       // null empties it
        void AddWheelPage();
        void RemoveWheelPage(int page);

        StudioInfo Studio { get; }
        void OpenStudio();
        void CloseStudio();
        void StudioRecord();                                    // 3 2 1, then it records
        void StudioStop();
        void StudioPlay(bool on);
        void StudioTrim(float from, float to);
        void StudioLoop(bool on);
        void StudioFloor(bool on);
        void StudioName(string name);
        void StudioSave();
        void StudioThrowAway();

        void PutInFront();                                      // the floating menu comes in front of you
        void CloseMenu();
    }

    /// <summary>Every setting the menu can show.</summary>
    internal static class SettingKeys
    {
        public const string
            FlipStyle = "flip.style",          // choice: Tuck, On hands, Surprise me
            FlipHeight = "flip.height",        // m
            FlipFall = "flip.fall",            // bool, off by default: a flip into a wall ends in a fall
            SpazPower = "spaz.power",
            LookAmount = "look.amount",        // 0..1.5: how much of your look the body follows
            SpinSpeed = "spin.speed",          // turns a second
            HeadSpinSpeed = "headspin.speed",
            LimpView = "limp.view",            // choice: Stay put, Walk around, Fly, Ride along
            FlySpeed = "limp.flyspeed",
            LimpGravity = "limp.gravity",      // 0 = floats, 1 = normal, 3 = heavy
            LimpBounce = "limp.bounce", LimpGrip = "limp.grip", LimpTumble = "limp.tumble", LimpUpAfter = "limp.upafter",
            Tagged = "hit.tagged",             // bool: drop dead when tagged
            Punch = "hit.punch",               // bool: others' punches send you flying
            PunchFar = "hit.far",              // 0..1,000,000 m, log
            PunchThen = "hit.then",            // choice: Go limp, Go stiff, Stay up
            Push = "others.push", Carry = "others.carry",
            MenuWhere = "menu.where",          // choice: Above my hand, Floating
            MenuPress = "menu.press",          // choice: Touch, Laser
            MenuSize = "menu.size", MenuMove = "menu.move" /* choice: Comes with me, Stays there */, MenuTilt = "menu.tilt" /* degrees */, HoldFor = "menu.hold",
            WheelHand = "wheel.hand";          // choice: Left, Right: whose stick picks, and where the wheel hangs
    }

    // ------------------------------------------------------------------ the emote wheel's picture

    internal sealed class WheelLook
    {
        public string[] Ids = new string[8], Names = new string[8];     // null = empty slot
        public int Picked = -1;                                          // 0..7, -1 = none
        public int Page, Pages = 1;
        public string Playing;                                           // id of what plays now, or null
        public uint Fur = 0x3C78E6;
    }
}
