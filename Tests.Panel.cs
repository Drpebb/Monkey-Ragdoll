// The self-test of the panel: a made-up page that writes down what it is sent, worked by made-up hands and a made-up mouse.
// Then the real hands: is what PlayerBody says where the game has your hand and finger?

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using GorillaLocomotion;
using HarmonyLib;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;

namespace MonkeyRagdoll
{
    public sealed partial class Plugin
    {
        private sealed class PanelPage : IPage
        {
            public const int W = 1440, H = 900, Glass = 40;         // the lowest rows are half see-through white
            public readonly byte[] Pixels = new byte[W * H * 4];
            public int Moves, Downs, Ups, Gones, First, End = H, Pictures;
            public float U, V, DownU, DownV, UpU, UpV, Lines;
            public bool Down;

            public PanelPage() { for (int y = 0; y < H; y++) Row(y, 24, 25, 28); }

            // Rows from the bottom: hair lines up and down every eighth pixel, a solid level line every 50, see-through at the very bottom.
            public void Row(int y, byte b, byte g, byte r)
            {
                for (int x = 0; x < W; x++)
                {
                    int i = (y * W + x) * 4;
                    bool line = x % 8 == 0 || y % 50 == 0, glass = y < Glass;
                    Pixels[i] = glass ? (byte)128 : line ? (byte)235 : b; Pixels[i + 1] = glass ? (byte)128 : line ? (byte)235 : g; Pixels[i + 2] = glass ? (byte)128 : line ? (byte)235 : r; Pixels[i + 3] = glass ? (byte)128 : (byte)255;
                }
            }
            public void Changed(int first, int end) { First = first; End = end; }

            public int Width { get { return W; } }
            public int Height { get { return H; } }
            public void PointerMove(float u, float v) { Moves++; U = u; V = v; }
            public void PointerDown(float u, float v) { Downs++; Down = true; DownU = u; DownV = v; }
            public void PointerUp(float u, float v) { Ups++; Down = false; UpU = u; UpV = v; }
            public void PointerGone() { Gones++; }
            public void Scroll(float lines) { Lines += lines; }
            public bool Picture(out byte[] pixels, out int firstRow, out int endRow)
            {
                pixels = Pixels; firstRow = First; endRow = End;
                if (End <= First) return false;
                First = End = 0; Pictures++;
                return true;
            }
        }

        private sealed class PanelBody : IBody
        {
            public Transform Head { get; set; }
            public Transform TurnFrame { get; set; }
            public int Buzzes;
            public string Said = "";
            private readonly Vector3[] _at = new Vector3[2], _tip = new Vector3[2], _along = new Vector3[2];
            private readonly bool[] _known = new bool[2];

            public void Away(bool left) { Set(left, Head.position + Vector3.down * 5f, Vector3.down); _known[0] &= !left; }
            public void Set(bool left, Vector3 tip, Vector3 along) { int i = left ? 0 : 1; _known[i] = true; _along[i] = along.normalized; _tip[i] = tip; _at[i] = tip - _along[i] * 0.12f; }
            public void Aim(bool left, Vector3 from, Vector3 to) { Set(left, from, to - from); }
            /// <summary>The middle of the hand is here (it takes hold with that).</summary>
            public void Hold(bool left, Vector3 middle, Vector3 along) { Set(left, middle + along.normalized * 0.12f, along); }

            public bool Hand(bool left, out Vector3 at, out Vector3 fingertip, out Vector3 beamFrom, out Vector3 beamAlong)
            {
                int i = left ? 0 : 1;
                at = _at[i]; fingertip = beamFrom = _tip[i]; beamAlong = _along[i];
                return _known[i];
            }
            public void Buzz(bool left, float strength, float seconds) { Buzzes++; }
            public void Say(string text) { Said += text + " "; }
        }

        // Some frames with the controllers held like this. The view is worked from here, not by the mod's own loop.
        private static IEnumerator Squeeze(MenuView view, int frames, float trigger, float grip, Vector2 stick = default, bool left = false)
        {
            for (int i = 0; i < frames; i++)
            {
                (left ? Pads.Left : Pads.Right).Feed(trigger, grip, stick);
                (left ? Pads.Right : Pads.Left).Feed(0f, 0f, Vector2.zero);
                view.Tick();
                yield return null;
            }
        }

        private static int PanelThings()
        {
            int n = 0;
            foreach (GameObject g in Resources.FindObjectsOfTypeAll<GameObject>()) if (g != null && g.name.StartsWith("MonkeyRagdoll.", StringComparison.Ordinal)) n++;
            foreach (Material m in Resources.FindObjectsOfTypeAll<Material>()) if (m != null && m.name.StartsWith("MonkeyRagdoll.", StringComparison.Ordinal)) n++;
            foreach (Texture t in Resources.FindObjectsOfTypeAll<Texture>()) if (t != null && t.name.StartsWith("MonkeyRagdoll.", StringComparison.Ordinal)) n++;
            foreach (Mesh m in Resources.FindObjectsOfTypeAll<Mesh>()) if (m != null && m.name.StartsWith("MonkeyRagdoll.", StringComparison.Ordinal)) n++;
            return n;
        }

        private IEnumerator TestPanel(List<string> wrong, string dir)
        {
            Transform head = GTPlayer.Instance.mainCamera.transform, frame = GTPlayer.Instance.turnParent.transform;
            int before = PanelThings(), wrongs = wrong.Count, checks = 0;
            void Check(bool ok, string what) { checks++; if (!ok) wrong.Add("panel: " + what); }
            PanelPage page = new PanelPage();
            PanelBody body = new PanelBody { Head = head, TurnFrame = frame };
            MenuView view = new MenuView(page, body);
            MenuSettings set = view.Settings;
            int saved = 0;
            set.Changed = () => saved++;
            CursorLockMode lockWas = Cursor.lockState;
            bool shownWas = Cursor.visible;
            Quaternion turnWas = frame.localRotation; Vector3 atWas = frame.localPosition;
            Pads.Testing = true;
            try
            {
                Surface panel = view.Panel;
                Func<Vector3> seen = () => PanelMath.ToEyes(head.position, PanelMath.Ahead(head.forward, head.up), panel.Transform.position);
                Func<float> offFace = () => Vector3.Angle(panel.Transform.forward, panel.Transform.position - head.position);
                body.Away(true); body.Away(false);
                Check(!view.Open && !MenuView.OnMenu && !MenuView.StickBusy, "not closed at the start");

                // ---- touch, in front of you
                set.Laser = false;
                view.Show(MenuPlace.Floating);
                yield return Squeeze(view, 3, 0f, 0f);
                if (!panel.Created) { wrong.Add("panel: the picture could not be made: " + body.Said); yield break; }
                Transform t = panel.Transform;
                Check(view.Open && view.Place == MenuPlace.Floating && panel.Shown, "did not open floating");
                Check(Mathf.Abs(seen().magnitude - 0.514f) < 0.02f && Mathf.Abs(panel.WidthM - 0.48f) < 0.001f, "to touch: " + seen().magnitude.ToString("0.00") + " m off, " + panel.WidthM.ToString("0.00") + " m wide");
                Check(offFace() < 1f, "not facing you, " + offFace().ToString("0.0") + " deg");
                Check(view.InSight, "in front of you, but not in sight");
                Check(view.Frame.BarLook == WindowFrame.Look.Idle && view.Frame.CornerLook == WindowFrame.Look.Idle, "handles not shown");
                PanelPicture(panel, page, Check);

                float u = 0.3f, v = 0.4f;
                Vector3 spot = panel.PageToWorld(u, v), look = t.forward;
                Vector3 Tip(float off) { Vector3 sight = (panel.PageToWorld(u, v) - head.position).normalized; return panel.PageToWorld(u, v) - sight * (0.04f + off); }     // the dot is 4 cm past the fingertip
                for (int i = 0; i <= 12; i++) { body.Set(false, Tip(0.12f - i * 0.01f), spot - head.position); yield return Squeeze(view, 1, 0f, 0f); }
                Check(page.Downs == 1 && page.Down, "touching it pressed " + page.Downs + " times");
                Check(Mathf.Abs(page.DownU - u) < 0.004f && Mathf.Abs(page.DownV - v) < 0.006f, "touched at " + page.DownU.ToString("0.000") + ", " + page.DownV.ToString("0.000") + " instead of " + u + ", " + v);
                Check(MenuView.OnMenu && body.Buzzes == 1, "no buzz, or it does not know a finger is on it (" + body.Buzzes + ")");
                Shot(dir, "panel-touch", t.position, (head.position - t.position) * 1.3f + head.right * 0.25f);
                for (int i = 0; i <= 12; i++) { body.Set(false, Tip(i * 0.01f), spot - head.position); yield return Squeeze(view, 1, 0f, 0f); }
                Check(page.Ups == 1 && Mathf.Abs(page.UpU - page.DownU) < 1e-4f, "lifting it did not let go on the same spot");
                Check(page.Gones == 1 && !MenuView.OnMenu, "the finger never left");
                // Through it and back out: one press, not two.
                body.Set(false, Tip(-0.04f), spot - head.position); yield return Squeeze(view, 2, 0f, 0f);
                for (int i = 0; i <= 10; i++) { body.Set(false, Tip(-0.04f + i * 0.015f), spot - head.position); yield return Squeeze(view, 1, 0f, 0f); }
                Check(page.Downs == page.Ups && page.Downs <= 2, "coming back out pressed again (" + page.Downs + ")");
                body.Away(false);

                // ---- turning with the stick: it comes round with you; or it stays
                Vector3 was = seen(), turnedFrom = head.forward;
                frame.RotateAround(head.position, Vector3.up, 90f);
                yield return Squeeze(view, 2, 0f, 0f);
                Check((seen() - was).magnitude < 0.03f, "left behind by a turn, " + (seen() - was).magnitude.ToString("0.00") + " m");
                set.Stays = true;
                yield return Squeeze(view, 2, 0f, 0f);
                Vector3 put = t.position;
                frame.RotateAround(head.position, Vector3.up, -90f);
                yield return Squeeze(view, 2, 0f, 0f);
                Check((t.position - put).magnitude < 0.01f, "did not stay, moved " + (t.position - put).magnitude.ToString("0.00") + " m");
                Check(!view.InSight, "thinks it is in sight beside you");
                Vector3 eyes = head.position, fetched = PanelMath.FromEyes(eyes, PanelMath.Ahead(head.forward, head.up), was);
                view.Show(MenuPlace.Floating);
                yield return Squeeze(view, 2, 0f, 0f);
                Check(view.InSight && (t.position - fetched).magnitude < 0.03f, "was not fetched (in sight " + view.InSight + ", " + (t.position - fetched).magnitude.ToString("0.000") + " m off, your head moved " + (head.position - eyes).magnitude.ToString("0.000") + " m, turned " + Vector3.Angle(head.forward, turnedFrom).ToString("0.0") + " deg)");
                set.Stays = false;
                yield return Squeeze(view, 2, 0f, 0f);

                // ---- by hand: a fist on the page does nothing, a fist on the bar takes it
                body.Aim(false, t.position - t.forward * 0.2f, t.position);
                yield return Squeeze(view, 2, 0f, 0f); yield return Squeeze(view, 3, 0f, 1f);
                Check(view.Held == "", "a fist on the page took it");
                Vector3 bar = t.TransformPoint(view.Frame.BarAt), mid = t.position;
                look = t.forward;
                body.Hold(false, bar, look);
                yield return Squeeze(view, 3, 0f, 0f);
                Check(view.Frame.BarLook == WindowFrame.Look.Lit, "the bar did not light up for the hand");
                yield return Squeeze(view, 2, 0f, 1f);
                Check(view.Held == "hand", "the bar was not taken by hand");
                Check((t.position - mid).magnitude < 0.02f, "jumped when taken, " + (t.position - mid).magnitude.ToString("0.000") + " m");
                Vector3 to = bar + head.right * 0.25f + Vector3.up * 0.1f;
                for (int i = 1; i <= 20; i++) { body.Hold(false, Vector3.Lerp(bar, to, i / 20f), look); yield return Squeeze(view, 1, 0f, 1f); }
                for (int i = 0; i < 150 && offFace() > 2f; i++) yield return Squeeze(view, 1, 0f, 1f);
                float off = (t.TransformPoint(view.Frame.BarAt) - to).magnitude;
                Check(off < 0.03f && offFace() < 3f, "held bar " + off.ToString("0.00") + " m from the hand, " + offFace().ToString("0.0") + " deg from facing you");
                int savedWas = saved;
                yield return Squeeze(view, 3, 0f, 0f);
                Check(view.Held == "" && saved == savedWas + 1 && set.Spot.HasValue, "not let go, or its place was not saved");
                body.Away(false);
                Vector3 stayed = t.position;
                view.Hide(); yield return Squeeze(view, 2, 0f, 0f);
                Check(!panel.Shown && !view.Open, "still shown after closing");
                view.Show(MenuPlace.Floating); yield return Squeeze(view, 2, 0f, 0f);
                Check((t.position - stayed).magnitude < 0.01f, "came back " + (t.position - stayed).magnitude.ToString("0.00") + " m from where it was");

                // ---- the laser: further off and larger
                view.Hide();
                set.Laser = true; set.Spot = null; set.SpotSize = 1.4f;
                view.PutInFront();
                view.Show(MenuPlace.Floating);
                Vector3 hand = PanelMath.FromEyes(head.position, PanelMath.Ahead(head.forward, head.up), new Vector3(0.22f, -0.32f, 0.3f));
                Check(Mathf.Abs(view.Size - 1.4f) < 0.01f, "laser size " + view.Size.ToString("0.00"));
                spot = PanelSpot(view, 0.7f, 0.3f);
                body.Aim(false, hand, spot);
                yield return Squeeze(view, 90, 0f, 0f);
                Check(Mathf.Abs(seen().magnitude - 0.856f) < 0.03f, "laser distance " + seen().magnitude.ToString("0.00"));
                Check(view.Beam.Shown && MenuView.OnMenu, "no beam on the menu");
                Check(Mathf.Abs(page.U - 0.7f) < 0.004f && Mathf.Abs(page.V - 0.3f) < 0.006f, "the beam is at " + page.U.ToString("0.000") + ", " + page.V.ToString("0.000") + " instead of 0.7, 0.3");
                Shot(dir, "panel-laser", t.position, (head.position - t.position) * 1.2f + head.right * 0.3f);
                int downs = page.Downs, ups = page.Ups;
                for (int i = 1; i <= 8; i++) { body.Set(false, hand, Quaternion.AngleAxis(0.12f * i, head.right) * (spot - hand)); yield return Squeeze(view, 1, i / 8f, 0f); }       // the hand nods a degree as it pulls
                Check(page.Downs == downs + 1 && Mathf.Abs(page.DownU - 0.7f) < 0.01f && Mathf.Abs(page.DownV - 0.3f) < 0.015f, "the trigger pressed at " + page.DownU.ToString("0.000") + ", " + page.DownV.ToString("0.000") + " (" + (page.Downs - downs) + " times)");
                // Dragged past the right edge: held on the edge until the trigger is let go.
                Vector3 past = t.TransformPoint(new Vector3(panel.WidthM * 0.62f, panel.HeightM * 0.2f, 0f));
                for (int i = 1; i <= 20; i++) { body.Aim(false, hand, Vector3.Lerp(spot, past, i / 20f)); yield return Squeeze(view, 1, 1f, 0f); }
                yield return Squeeze(view, 60, 1f, 0f);
                Check(page.Down && page.U > 0.999f, "a drag past the edge ended at " + page.U.ToString("0.000") + (page.Down ? "" : ", let go"));
                yield return Squeeze(view, 3, 0f, 0f);
                Check(!page.Down && page.Ups == ups + 1 && !view.Beam.Shown, "beside the menu: still pressed, or a beam");

                // ---- the stick scrolls, and the game does not turn you meanwhile
                GorillaSnapTurn turner = GorillaTagger.Instance.GetComponent<GorillaSnapTurn>();
                HashSet<ISnapTurnOverride> list = turner != null ? AccessTools.Field(typeof(GorillaSnapTurn), "turningOverriders").GetValue(turner) as HashSet<ISnapTurnOverride> : null;
                int holders = list != null ? list.Count : -1;
                body.Aim(false, hand, spot);
                yield return Squeeze(view, 60, 0f, 0f);
                page.Lines = 0f;
                float t0 = Time.unscaledTime;
                yield return Squeeze(view, 30, 0f, 0f, new Vector2(0.1f, -1f));
                float each = page.Lines / Mathf.Max(0.01f, Time.unscaledTime - t0);
                Check(each < -20f && each > -60f, "scrolled " + each.ToString("0") + " lines a second");
                Check(MenuView.StickBusy && list != null && list.Count == holders + 1, "the game still turns you while you scroll (" + (list != null ? list.Count.ToString() : "no list") + ")");
                yield return Squeeze(view, 2, 0f, 0f, new Vector2(0.9f, 0f));
                Check(MenuView.StickBusy, "a stick rolled to the side turns you before it was let go");
                yield return Squeeze(view, 2, 0f, 0f);
                Check(!MenuView.StickBusy && list != null && list.Count == holders, "the game's turning did not come back");

                // ---- moved at the end of the beam, pushed away, sized by its corner
                bar = t.TransformPoint(view.Frame.BarAt);
                body.Aim(false, hand, bar);
                yield return Squeeze(view, 60, 0f, 0f);
                Check(view.Frame.BarLook == WindowFrame.Look.Lit, "the bar did not light up for the laser");
                yield return Squeeze(view, 2, 0f, 1f);
                Check(view.Held == "laser", "the bar was not taken by laser (" + view.Held + ")");
                for (int i = 1; i <= 25; i++) { body.Set(false, hand, Quaternion.AngleAxis(-i, Vector3.up) * (bar - hand)); yield return Squeeze(view, 1, 0f, 1f); }
                yield return Squeeze(view, 150, 0f, 1f);
                float beside = Vector3.Angle(Quaternion.AngleAxis(-25f, Vector3.up) * (bar - hand), t.TransformPoint(view.Frame.BarAt) - hand);
                Check(beside < 2f && offFace() < 3f, "held by laser: " + beside.ToString("0.0") + " deg off the beam, " + offFace().ToString("0.0") + " deg from facing you");
                Shot(dir, "panel-moved", t.position, (head.position - t.position) * 1.4f);
                float far = (t.position - hand).magnitude;
                yield return Squeeze(view, 20, 0f, 1f, new Vector2(0f, 1f));
                Check((t.position - hand).magnitude > far + 0.01f && MenuView.StickBusy, "the stick did not push it away");
                yield return Squeeze(view, 3, 0f, 0f);
                Check(view.Held == "", "the laser did not let go");

                Vector2 corner = view.Frame.CornerAt;
                float size = view.Size; mid = t.position;
                Vector3 full = t.TransformPoint(corner), pulled = t.TransformPoint(corner * 1.4f);
                body.Aim(false, hand, full);
                yield return Squeeze(view, 60, 0f, 0f);
                Check(view.Frame.CornerLook == WindowFrame.Look.Lit, "the corner did not light up");
                yield return Squeeze(view, 2, 1f, 0f);
                Check(view.Held == "laser size", "the corner was not taken (" + view.Held + ")");
                for (int i = 1; i <= 20; i++) { body.Aim(false, hand, Vector3.Lerp(full, pulled, i / 20f)); yield return Squeeze(view, 1, 1f, 0f); }
                yield return Squeeze(view, 90, 1f, 0f);
                Check(Mathf.Abs(view.Size / size - 1.4f) < 0.04f && Mathf.Abs(panel.WidthM - 0.48f * view.Size) < 0.002f, "pulled to 1.4 times, became " + (view.Size / size).ToString("0.00"));
                Check((t.position - mid).magnitude < 0.005f, "moved while it was sized");
                yield return Squeeze(view, 3, 0f, 0f);
                Check(Mathf.Abs(set.SpotSize - view.Size) < 0.001f, "its size was not saved");
                Shot(dir, "panel-sized", t.position, (head.position - t.position) * 1.6f);

                // Switched to touching while it hangs out of reach: it comes to you and looks the same size.
                set.Laser = false;
                yield return Squeeze(view, 2, 0f, 0f);
                Check(seen().magnitude < PanelMath.Reach + 0.01f, "out of reach after switching to touch, " + seen().magnitude.ToString("0.00") + " m");
                set.Laser = true;

                // ---- above the left hand
                body.Away(false);
                Vector3 leftAt = PanelMath.FromEyes(head.position, PanelMath.Ahead(head.forward, head.up), new Vector3(-0.15f, -0.4f, 0.45f));
                body.Hold(true, leftAt, head.forward);
                set.HandSize = 0.9f;
                view.Show(MenuPlace.Hand);
                yield return Squeeze(view, 3, 0f, 0f);
                Check(Mathf.Abs(panel.WidthM - 0.48f * 0.9f) < 0.001f, "above the hand it kept another size");
                Check((t.position - leftAt - Vector3.up * (panel.HeightM * 0.5f + 0.09f)).magnitude < 0.005f && offFace() < 1f, "not above the hand");
                body.Hold(true, leftAt + head.right * 0.1f, head.forward);
                yield return Squeeze(view, 1, 0f, 0f);
                float behind = (t.position - leftAt - head.right * 0.1f - Vector3.up * (panel.HeightM * 0.5f + 0.09f)).magnitude;
                yield return Squeeze(view, 80, 0f, 0f);
                float after = (t.position - leftAt - head.right * 0.1f - Vector3.up * (panel.HeightM * 0.5f + 0.09f)).magnitude;
                Check(behind > 0.02f && after < 0.005f, "following the hand: " + behind.ToString("0.000") + " m behind at first, " + after.ToString("0.000") + " after");
                Shot(dir, "panel-hand", t.position, (head.position - t.position) * 1.5f);
                body.Aim(false, t.position - t.forward * 0.35f, t.position);
                yield return Squeeze(view, 20, 0f, 0f); yield return Squeeze(view, 3, 0f, 1f);
                Check(view.Place == MenuPlace.Hand && view.Held == "", "a fist pulled it off the hand");
                yield return Squeeze(view, 3, 0f, 0f);
                bar = t.TransformPoint(view.Frame.BarAt);
                body.Hold(false, bar, t.forward);
                yield return Squeeze(view, 3, 0f, 0f); yield return Squeeze(view, 2, 0f, 1f);
                Check(view.Place == MenuPlace.Floating && view.Held == "hand" && (t.TransformPoint(view.Frame.BarAt) - bar).magnitude < 0.02f, "the bar did not take it off the hand");
                yield return Squeeze(view, 3, 0f, 0f);
                body.Away(true); body.Away(false);

                // ---- what a frame costs
                yield return Squeeze(view, 2, 0f, 0f);
                body.Aim(false, hand, t.position);
                Stopwatch clock = new Stopwatch();
                view.Tick();
                long bytes = GC.GetTotalMemory(false);
                clock.Start(); for (int i = 0; i < 300; i++) view.Tick(); clock.Stop();
                bytes = GC.GetTotalMemory(false) - bytes;
                double idle = clock.Elapsed.TotalMilliseconds / 300;
                clock.Reset(); clock.Start(); for (int i = 0; i < 20; i++) { page.Changed(400, 520); view.Tick(); } clock.Stop();
                double some = clock.Elapsed.TotalMilliseconds / 20;
                clock.Reset(); clock.Start(); for (int i = 0; i < 10; i++) { page.Changed(0, PanelPage.H); view.Tick(); } clock.Stop();
                Note("panel: a frame costs " + idle.ToString("0.000") + " ms, " + some.ToString("0.00") + " ms when 120 rows changed, " + (clock.Elapsed.TotalMilliseconds / 10).ToString("0.00") + " ms when all of it did; 300 frames made " + bytes + " bytes of rubbish.");
                Check(bytes < 65536, "every frame leaves rubbish (" + bytes + " bytes in 300)");
                body.Away(false);

                // ---- on the monitor
                view.Show(MenuPlace.Monitor);
                Check(Cursor.lockState == CursorLockMode.None, "the mouse is not free");
                Check(!panel.Shown && !view.Beam.Shown, "still hangs in the world too");
                view.FakeMouse = true; view.FakeAt = new Vector2(-50f, -50f);
                yield return Squeeze(view, 2, 0f, 0f);
                yield return PanelOnMonitor(view, page, Check, dir);
                Rect r = view.Monitor.Where;
                Vector2 Px(float x, float y) { return new Vector2(r.x + x * view.Monitor.Each, Screen.height - r.y - y * view.Monitor.Each); }
                downs = page.Downs; ups = page.Ups; int gones = page.Gones;
                view.FakeAt = Px(720f, 225f); yield return Squeeze(view, 1, 0f, 0f);
                Check(Mathf.Abs(page.U - 0.5f) < 0.0005f && Mathf.Abs(page.V - 0.25f) < 0.0005f && MenuView.OnMenu, "the mouse is at " + page.U + ", " + page.V);
                view.FakeButton = true; yield return Squeeze(view, 2, 0f, 0f);
                Check(page.Downs == downs + 1 && page.Down, "the mouse did not press");
                view.FakeAt = Px(2000f, 225f); yield return Squeeze(view, 1, 0f, 0f);
                Check(page.Down && page.U == 1f, "a mouse drag past the edge");
                view.FakeButton = false; yield return Squeeze(view, 2, 0f, 0f);
                Check(page.Ups == ups + 1 && page.Gones == gones + 1 && !MenuView.OnMenu, "the mouse did not let go outside");
                page.Lines = 0f; view.FakeAt = Px(720f, 225f); view.FakeWheel = 1f; yield return Squeeze(view, 2, 0f, 0f);
                Check(page.Lines == 3f, "one notch of the wheel scrolled " + page.Lines + " lines");

                // ---- closed: nothing goes on, nothing is left
                view.Hide();
                Check(Cursor.lockState == lockWas && Cursor.visible == shownWas, "the mouse is not as it was");
                int pictures = page.Pictures; page.Changed(0, 10);
                yield return Squeeze(view, 3, 1f, 1f);
                Check(page.Pictures == pictures && !MenuView.OnMenu && !view.Monitor.enabled, "still at work while closed");
                view.Destroy();
                yield return null; yield return null;
                int left = PanelThings() - before;
                Check(left <= 0, left + " things left behind");
                Check(body.Said == "", "it complained: " + body.Said);
            }
            finally
            {
                Pads.Testing = false;
                view.Destroy();
                frame.SetLocalPositionAndRotation(atWas, turnWas);
            }

            // ---- your real hands
            PlayerBody real = new PlayerBody(s => Note("panel: " + s), () => Limp || Flipping || StudioOn || HandsBusy);
            for (int i = 0; i < 200 && !(real.Known(true) && real.Known(false)); i++) { real.Watch(); yield return new WaitForEndOfFrame(); }
            GorillaTagger tagger = GorillaTagger.Instance; VRRig rig = tagger.offlineVRRig;
            for (int i = 0; i < 2; i++)
            {
                bool left = i == 0;
                string which = left ? "left" : "right";
                Check(real.Known(left), "the " + which + " hand was never measured");
                if (!real.Hand(left, out Vector3 at, out Vector3 tip, out Vector3 from, out Vector3 along)) { Check(false, "no " + which + " hand"); continue; }
                Vector3 gameTip = (left ? tagger.leftHandTriggerCollider : tagger.rightHandTriggerCollider).transform.position;
                VRMapIndex finger = left ? rig.leftIndex : rig.rightIndex;
                float miss = (tip - gameTip).magnitude, beam = (from - gameTip).magnitude, turned = Vector3.Angle(finger.fingerBone3.position - finger.fingerBone1.position, along);
                Note("panel: " + which + " hand " + (at - (left ? tagger.leftHandTransform : tagger.rightHandTransform).position).magnitude.ToString("0.000") + " m off the game's, fingertip " + miss.ToString("0.000") + ", the laser starts " + beam.ToString("0.000") + " m from it and runs " + turned.ToString("0") + " deg off the finger as drawn");
                if (!real.Known(left)) continue;
                Check(miss < 0.01f, "the " + which + " fingertip is " + miss.ToString("0.000") + " m off");
                Check(beam < 0.05f && turned < 12f, "the " + which + " laser starts " + beam.ToString("0.000") + " m from the finger, " + turned.ToString("0") + " deg off it");
            }
            Note("panel: " + checks + " checks, " + (wrong.Count - wrongs) + " wrong.");
        }

        private static Vector3 PanelSpot(MenuView view, float u, float v) { view.Tick(); return view.Panel.PageToWorld(u, v); }

        // What the graphics card has against what the page drew: whole pictures and changed rows, solid and see-through.
        private void PanelPicture(Surface panel, PanelPage page, Action<bool, string> check)
        {
            for (int y = 300; y < 310; y++) page.Row(y, 200, 90, 40);
            panel.Upload(page.Pixels, 300, 310);
            RenderTexture rt = panel.Picture as RenderTexture;
            if (rt == null) { Note("panel: drawn without smaller versions, picture not compared."); return; }
            RenderTexture was = RenderTexture.active;
            Texture2D got = new Texture2D(PanelPage.W, PanelPage.H, TextureFormat.RGBA32, false, false);
            RenderTexture.active = rt;
            got.ReadPixels(new Rect(0, 0, PanelPage.W, PanelPage.H), 0, 0, false);
            RenderTexture.active = was;
            Color32[] px = got.GetPixels32();
            Destroy(got);
            int solid = 0;
            for (int i = PanelPage.Glass * PanelPage.W; i < px.Length; i++)
                if (Mathf.Abs(px[i].b - page.Pixels[i * 4]) > 1 || Mathf.Abs(px[i].g - page.Pixels[i * 4 + 1]) > 1 || Mathf.Abs(px[i].r - page.Pixels[i * 4 + 2]) > 1) solid++;
            Color32 glass = px[10 * PanelPage.W + 5];
            int want = QualitySettings.activeColorSpace == ColorSpace.Linear ? 188 : 128;
            check(solid == 0, solid + " pixels are not as the page drew them");
            check(glass.a == 128 && Mathf.Abs(glass.r - want) <= 1, "see-through white is " + glass + " and should be " + want);
        }

        private IEnumerator PanelOnMonitor(MenuView view, PanelPage page, Action<bool, string> check, string dir)
        {
            yield return new WaitForEndOfFrame();
            Texture2D shot = ScreenCapture.CaptureScreenshotAsTexture();
            if (shot == null) { check(false, "no picture of the window"); yield break; }
            try { File.WriteAllBytes(Path.Combine(dir, "panel-monitor.png"), shot.EncodeToPNG()); } catch (Exception ex) { Note("panel: " + ex.Message); }
            Rect r = view.Monitor.Where;
            float each = view.Monitor.Each;
            Note("panel: on a " + Screen.width + " x " + Screen.height + " window the menu is at " + r + ", " + each.ToString("0.00") + " screen pixels a pixel.");
            check(r.x >= -0.01f && r.y >= -0.01f && r.xMax <= Screen.width + 0.01f && r.yMax <= Screen.height + 0.01f, "the menu sticks out of the window");
            if (each >= 1f && shot.width == Screen.width && shot.height == Screen.height)
            {
                Color32[] px = shot.GetPixels32();
                int off = 0, k = (int)each;
                for (int y = PanelPage.Glass; y < PanelPage.H; y++)
                    for (int x = 0; x < PanelPage.W; x++)
                    {
                        int row = Screen.height - 1 - ((int)r.y + (PanelPage.H - 1 - y) * k + k / 2), i = (y * PanelPage.W + x) * 4;
                        Color32 c = px[row * shot.width + (int)r.x + x * k + k / 2];
                        if (Mathf.Abs(c.b - page.Pixels[i]) > 3 || Mathf.Abs(c.g - page.Pixels[i + 1]) > 3 || Mathf.Abs(c.r - page.Pixels[i + 2]) > 3) off++;
                    }
                check(off < 200, off + " pixels on the monitor are not as the page drew them (or another mod draws there, see panel-monitor.png)");
            }
            else Note("panel: the window is smaller than the page, pixels not compared.");
            Destroy(shot);
        }
    }
}
