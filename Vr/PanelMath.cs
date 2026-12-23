// The menu's sums, without anything that needs the game: tried in a small console program (out\paneltest).
using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace MonkeyRagdoll
{
    internal static class PanelMath
    {
        public const float NormalWidth = 0.48f;             // metres, at size 1
        public const float SizeMin = 0.5f, SizeMax = 2.5f;     // as the size slider goes
        public const float Reach = 0.55f;                   // a menu you touch must hang no further from your eyes than this
        public const float InSight = 65f, TooFar = 4f;      // further to the side (degrees) or away (metres): it has to be fetched

        public static float Size(float s) { return float.IsNaN(s) ? 1f : Mathf.Clamp(s, SizeMin, SizeMax); }

        /// <summary>How much of the way is gone in this frame.</summary>
        public static float Ease(float perSecond, float dt) { return 1f - Mathf.Exp(-perSecond * Mathf.Max(0f, dt)); }

        // ---- where it hangs

        /// <summary>The way you face, level. Looking straight up or down, the top of your head says it.</summary>
        public static Vector3 Ahead(Vector3 forward, Vector3 up)
        {
            Vector3 f = new Vector3(forward.x, 0f, forward.z);
            if (f.sqrMagnitude < 0.01f) { Vector3 top = forward.y > 0f ? -up : up; f = new Vector3(top.x, 0f, top.z); }
            return f.sqrMagnitude > 0.0001f ? f.normalized : Vector3.forward;
        }

        /// <summary>A place seen from your eyes when looking level (right, up, ahead), in the world; and back.</summary>
        public static Vector3 FromEyes(Vector3 eyes, Vector3 ahead, Vector3 off) { return eyes + Vector3.Cross(Vector3.up, ahead) * off.x + Vector3.up * off.y + ahead * off.z; }
        public static Vector3 ToEyes(Vector3 eyes, Vector3 ahead, Vector3 at)
        {
            Vector3 d = at - eyes;
            return new Vector3(Vector3.Dot(d, Vector3.Cross(Vector3.up, ahead)), d.y, Vector3.Dot(d, ahead));
        }

        public static bool GoodSpot(Vector3 s) { return !float.IsNaN(s.sqrMagnitude) && s.magnitude >= 0.15f && s.magnitude <= 6f; }

        /// <summary>Where and how big a menu comes in front of you: as you had it last, else at arm's length to touch, further off and larger to point at.</summary>
        public static void Place(Vector3? spot, float spotSize, bool laser, out Vector3 off, out float size)
        {
            bool had = spot.HasValue && GoodSpot(spot.Value);
            off = had ? spot.Value : laser ? new Vector3(0f, -0.1f, 0.85f) : new Vector3(0f, -0.12f, 0.5f);
            size = had || laser ? Size(spotSize) : 1f;
            float far = off.magnitude;
            if (laser || far <= Reach) return;
            // Placed for the laser, touched now: brought within reach, shrunk to look the same.
            off *= Reach / far;
            size = Size(size * Reach / far);
        }

        // ---- pointing

        /// <summary>How far along a ray it meets the menu's flat. False when it runs away from it or comes from behind.</summary>
        public static bool Meets(Vector3 from, Vector3 dir, Vector3 middle, Vector3 forward, out float away)
        {
            away = 0f;
            float facing = Vector3.Dot(dir, forward);
            if (facing < 0.05f) return false;
            away = Vector3.Dot(middle - from, forward) / facing;
            return away > 0f && away <= 12f;
        }

        private const float CalmHz = 1.5f;                  // how hard a still hand is smoothed (lower = calmer)
        private const float QuickHz = 0.04f;                // how fast that lets go: this much more for every degree a second the hand turns

        /// <summary>A still hand shakes by half a degree, a whole button at arm's length: slow turning is smoothed a lot, quick turning hardly.</summary>
        public static Vector3 Calm(Vector3 was, Vector3 want, float dt)
        {
            if (dt <= 0f) return was;
            float hz = CalmHz + QuickHz * (Vector3.Angle(was, want) / dt);
            Vector3 d = was + (want - was) * Ease(2f * Mathf.PI * hz, dt);
            return d.sqrMagnitude > 0.01f ? d.normalized : want;
        }

        // ---- holding it

        /// <summary>Its corner was `from` off the middle when it was taken, and is `now` off it: the new size.</summary>
        public static float Sized(float before, float from, float now) { return Size(before * now / Mathf.Max(0.03f, from)); }

        /// <summary>The stick pushes a held menu away and pulls it in.</summary>
        public static float Pushed(float away, float stick, float dt) { return Mathf.Clamp(away * Mathf.Exp(stick * 1.8f * dt), 0.25f, TooFar - 0.5f); }

        // ---- on the monitor

        /// <summary>Where the page goes on a window: in the middle, on whole pixels, each page pixel one screen pixel (2 or more on a large screen). Too small a window: shrunk to fit.</summary>
        public static Rect OnWindow(int windowW, int windowH, int pageW, int pageH, out float each)
        {
            float fit = Mathf.Min(windowW / (float)pageW, windowH / (float)pageH);
            each = fit >= 1f ? Mathf.Floor(fit) : fit;
            float w = pageW * each, h = pageH * each, x = (windowW - w) * 0.5f, y = (windowH - h) * 0.5f;
            return fit >= 1f ? new Rect(Mathf.Ceil(x), Mathf.Floor(y), w, h) : new Rect(x, y, w, h);
        }

        // ---- see-through pixels

        /// <summary>
        /// [alpha * 256 + value] for see-through pixels. The page's colours are multiplied by alpha as they are written; the graphics
        /// card decodes them to light first and then blends, so every soft edge came out too dark. For `linear` the table gives the value
        /// that decodes to exactly colour * alpha. Without `premultiplied` (a stand-in shader) it takes the alpha out again.
        /// Null = nothing to do.
        /// </summary>
        public static byte[] BlendTable(bool premultiplied, bool linear)
        {
            if (premultiplied && !linear) return null;
            byte[] t = new byte[65536];
            for (int a = 1; a < 256; a++)
                for (int v = 0; v < 256; v++)
                {
                    double c = Math.Min(1.0, v / (double)a);
                    if (premultiplied)
                    {
                        double light = (c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4)) * a / 255.0;
                        c = light <= 0.0031308 ? light * 12.92 : 1.055 * Math.Pow(light, 1 / 2.4) - 0.055;
                    }
                    t[a * 256 + v] = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(c * 255)));
                }
            return t;
        }

        /// <summary>Puts see-through BGRA pixels through the table. Solid and empty ones are passed over eight at a time.</summary>
        public static void Blend(Span<byte> px, byte[] table)
        {
            const ulong alphas = 0xFF000000FF000000UL;
            Span<ulong> q = MemoryMarshal.Cast<byte, ulong>(px);
            int i = 0;
            for (; i + 4 <= q.Length; i += 4)
            {
                ulong a = q[i], b = q[i + 1], c = q[i + 2], d = q[i + 3];
                if ((a & b & c & d & alphas) == alphas || ((a | b | c | d) & alphas) == 0) continue;
                Some(px.Slice(i * 8, 32), table);
            }
            Some(px.Slice(i * 8), table);
        }

        private static void Some(Span<byte> px, byte[] table)
        {
            for (int i = 0; i + 3 < px.Length; i += 4)
            {
                int a = px[i + 3];
                if (a == 0 || a == 255) continue;
                a <<= 8;
                px[i] = table[a + px[i]]; px[i + 1] = table[a + px[i + 1]]; px[i + 2] = table[a + px[i + 2]];
            }
        }
    }
}
