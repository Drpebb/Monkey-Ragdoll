// The pieces every page is made of.

using System;
using System.Collections.Generic;

namespace MonkeyRagdoll
{
    internal sealed partial class MenuPage
    {
        private static float W(string s, int font) { return UiAssets.Fonts[font].Wide(s); }
        private void Mid(float cx, float y, string s, int font, uint color) { _s.Text(cx - W(s, font) * 0.5f, y, s, font, color); }
        private void End(float x, float y, string s, int font, uint color) { _s.Text(x - W(s, font), y, s, font, color); }

        /// <summary>Text in lines from the middle of the first one; returns how many lines.</summary>
        private int Para(float x, float y, float w, float line, string s, int font, uint color, int most = 9)
        {
            string[] all = UiAssets.Fonts[font].Lines(s, w);
            int n = Math.Min(most, all.Length);
            for (int i = 0; i < n; i++) _s.Text(x, y + i * line, all[i], font, color);
            return n;
        }

        /// <summary>A place that can be pressed. True once, when it was pressed and let go.</summary>
        private bool Hit(int id, float x, float y, float w, float h, bool slides = false)
        {
            if (!_dry) return _clicked == id && !_asleep;
            if (_asleep || _layer != _topLayer) return false;
            x += _s.Dx; y += _s.Dy;
            if (_x < x || _y < y || _x >= x + w || _y >= y + h || !_s.Cut.Has(_x, _y)) return false;
            _hot = id; _hotSlides = slides; _hotAt = new UiRect((int)x, (int)y, (int)(x + w), (int)(y + h));
            return false;
        }

        // ---- buttons

        /// <summary>white = the main thing to do here.</summary>
        private bool Button(int id, float x, float y, float w, float h, string says, bool white, int icon = -1, uint back = Btn)
        {
            bool click = Hit(id, x, y, w, h);
            float glow = Glow(id), press = Press(id), in_ = press * 1.5f;
            _s.Box(x + in_, y + in_, w - in_ * 2f, h - in_ * 2f, 13f, white ? Mix(White, 0xFFFFFFFF, glow) : Mix(back, BtnHot, glow));
            uint c = white ? Night : Ink;
            int font = UiFont.Bold17;
            float tw = W(says, font), full = tw + (icon >= 0 ? 30f : 0f), tx = x + (w - full) * 0.5f;
            if (icon >= 0) { _s.Icon(icon, tx + 10f, y + h * 0.5f, 22, 2f, c); tx += 30f; }
            _s.Text(tx, y + h * 0.5f, says, font, c);
            return click;
        }

        private static float ButtonWide(string says, bool icon) { return MathF.Ceiling(W(says, UiFont.Bold17) + (icon ? 30f : 0f) + 44f); }

        private bool IconButton(int id, float x, float y, float size, int icon, uint back, uint ink = Soft, int small = 22)
        {
            bool click = Hit(id, x, y, size, size);
            float glow = Glow(id), in_ = Press(id) * 1.5f;
            _s.Box(x + in_, y + in_, size - in_ * 2f, size - in_ * 2f, 13f, Mix(back, BtnHot, glow));
            _s.Icon(icon, x + size * 0.5f, y + size * 0.5f, small, 2f, Mix(ink, Ink, glow));
            return click;
        }

        /// <summary>The round button on a card: play, or white with a stop sign while it is on.</summary>
        private bool RoundButton(int id, float cx, float cy, float r, bool on, uint back)
        {
            bool click = Hit(id, cx - r - 6f, cy - r - 6f, r * 2f + 12f, r * 2f + 12f);
            float glow = Glow(id), t = Turn(id ^ 0x10000000, on);
            _s.Disc(cx, cy, r - Press(id) * 1.5f, Mix(Mix(back, 0xFF4A4A4A, glow), White, t));
            _s.Icon(on ? Ico.Stop : Ico.Play, cx + (on ? 0f : 1f), cy, (int)(r * 1.1f), 1.6f, t > 0.5f ? Night : Ink);
            return click;
        }

        /// <summary>A row of choices, the chosen one white. Returns the one pressed, or -1.</summary>
        private int Choices(int id, float x, float y, float w, float h, string[] says, int at, uint back, int font = UiFont.Bold15)
        {
            const float pad = 4f;
            int got = -1, n = says.Length;
            float each = (w - pad * 2f) / n;
            _s.Box(x, y, w, h, 14f, back);
            if (at >= 0 && at < n)
            {
                float mx = Slide(id ^ 0x10000000, at * each, 1f);
                _s.Box(x + pad + mx, y + pad, each, h - pad * 2f, 10.5f, White);
            }
            for (int i = 0; i < n; i++)
            {
                float bx = x + pad + i * each;
                if (Hit(id + i, bx, y, each, h) && i != at) got = i;
                float glow = i == at ? 0f : Glow(id + i);
                if (glow > 0f) _s.Box(bx, y + pad, each, h - pad * 2f, 10.5f, Fade(0xFF262626, glow));
                Mid(bx + each * 0.5f, y + h * 0.5f, says[i], font, i == at ? Night : Mix(Soft, Ink, glow));
            }
            return got;
        }

        private float ChoicesWide(string[] says, int font = UiFont.Bold15)
        {
            float most = 0f;
            foreach (string s in says) most = Math.Max(most, W(s, font));
            return MathF.Ceiling(Math.Max(52f, most + 32f)) * says.Length + 8f;
        }

        // ---- rows on a card. x, w = the inside of the card.

        private const float RowH = 74f, SlideH = 88f;

        private void Hairline(float x, float y, float w) { _s.Box(x, y, w, 1f, 0f, Hair); }

        private void SwitchAt(int id, float x, float y, bool on)
        {
            float t = Turn(id ^ 0x10000000, on), glow = Glow(id);
            _s.Box(x, y, 62f, 36f, 18f, Mix(Mix(0xFF2A2A2A, 0xFF363636, glow), White, t));
            _s.Disc(x + 18f + 26f * t, y + 18f, 14f, Mix(0xFF9A9A9A, Night, t));
        }

        /// <summary>A name and a switch; the whole row can be pressed.</summary>
        private bool Toggle(int id, float x, float y, float w, string says, string note, bool on)
        {
            bool click = Hit(id, x - 10f, y, w + 20f, RowH);
            _s.Text(x, y + (note == null ? RowH * 0.5f : RowH * 0.5f - 11f), says, UiFont.Bold17, Ink);
            if (note != null) _s.Text(x, y + RowH * 0.5f + 13f, note, UiFont.Thin15, Dim);
            SwitchAt(id, x + w - 62f, y + (RowH - 36f) * 0.5f, on);
            return click;
        }

        private void ToggleKey(string key, float x, float y, float w, string says, string note = null)
        {
            bool on = _m.Bool(key);
            if (Toggle(Key(key), x, y, w, says, note, on)) { _m.Set(key, !on); _m.SettingsDone(); }
        }

        /// <summary>Name left, choices right.</summary>
        private void ChoiceRow(string key, float x, float y, float w, string says, string[] names)
        {
            _s.Text(x, y + RowH * 0.5f, says, UiFont.Bold17, Ink);
            float cw = ChoicesWide(names);
            int got = Choices(Key(key), x + w - cw, y + 12f, cw, 50f, names, _m.Choice(key), Well);
            if (got >= 0) { _m.SetChoice(key, got); _m.SettingsDone(); }
        }

        /// <summary>Name above, choices under it over the full width.</summary>
        private const float BlockH = 98f;
        private void ChoiceBlock(string key, float x, float y, float w, string says, string[] names)
        {
            _s.Text(x, y + 20f, says, UiFont.Bold17, Ink);
            int got = Choices(Key(key), x, y + 38f, w, 50f, names, _m.Choice(key), Well);
            if (got >= 0) { _m.SetChoice(key, got); _m.SettingsDone(); }
        }

        // The value in words is asked for when the number changed, and now and then.
        private struct Said { public float Of; public int When; public string Text; }
        private readonly Dictionary<string, Said> _said = new Dictionary<string, Said>();
        private string Says(string key, float v)
        {
            if (_said.TryGetValue(key, out Said s) && s.Of == v && _fresh - s.When < 40 && _fresh >= s.When) return s.Text;
            s.Of = v; s.When = _fresh;
            string now = _m.Says(key);
            if (now != s.Text) s.Text = now;                         // keeps the old string when it is the same: quicker to compare
            _said[key] = s;
            return s.Text;
        }

        private void SlideRow(string key, float x, float y, float w, string says)
        {
            float v = _m.Number(key);
            _s.Text(x, y + 24f, says, UiFont.Bold17, Ink);
            End(x + w, y + 24f, Says(key, v), UiFont.Bold17, Ink);
            Slider(key, v, x, y + 58f, w);
        }

        /// <summary>The line, the handle, and the arrow back to the usual value.</summary>
        private void Slider(string key, float v, float x, float cy, float w)
        {
            SettingRange r = _m.Range(key);
            int id = Key(key), reset = Key(key, 1);
            const float knob = 15f, back = 44f;
            float tw = w - back - 16f, from = x + knob, span = tw - knob * 2f;
            Hit(id, x - 8f, cy - 24f, tw + 16f, 48f, true);
            if (!_dry && _held == id && _x > -9000f)
            {
                float n = FromT(ref r, Math.Max(0f, Math.Min(1f, (_x - _s.Dx - from) / span)));
                if (n != v) { _m.Set(key, n); v = n; }
            }
            float t = Slide(id ^ 0x10000000, ToT(ref r, v) * span, 0.5f);
            if (_held == id && !_dry) { t = ToT(ref r, v) * span; _slides[id ^ 0x10000000] = t; }     // under the finger it does not lag
            float glow = Math.Max(Glow(id), _held == id ? 1f : 0f), kx = from + t;
            _s.Box(x, cy - 4f, tw, 8f, 4f, 0xFF2A2A2A);
            _s.Box(x, cy - 4f, kx - x, 8f, 4f, White);
            _s.Disc(kx, cy, knob + glow * 2f, White);
            bool same = Math.Abs(v - r.Default) <= Math.Max(1e-5f, Math.Abs(r.Step) * 0.5f);
            float bx = x + w - back, by = cy - back * 0.5f;
            if (!same && Hit(reset, bx, by, back, back)) { _m.Set(key, r.Default); _m.SettingsDone(); }
            float ch = Turn(reset ^ 0x10000000, !same);
            if (ch > 0f) _s.Box(bx, by, back, back, 13f, Fade(Mix(Btn, BtnHot, Glow(reset)), ch));
            _s.Icon(Ico.Reset, bx + back * 0.5f, cy, 20, 2f, Mix(0xFF3E3E3E, Ink, ch));
        }

        // Where a value sits on its line, 0..1. A long scale (Log) has "none" at its very start when it begins at 0.
        private const float NoneT = 0.035f;
        private static float Low(ref SettingRange r) { return r.Min > 0f ? r.Min : r.Step > 0f ? r.Step : 1f; }
        internal static float ToT(ref SettingRange r, float v)
        {
            if (r.Max <= r.Min) return 0f;
            if (!r.Log) return Math.Max(0f, Math.Min(1f, (v - r.Min) / (r.Max - r.Min)));
            float low = Low(ref r), none = r.Min > 0f ? 0f : NoneT;
            if (v < low) return 0f;
            return Math.Min(1f, none + (1f - none) * MathF.Log(v / low) / MathF.Log(r.Max / low));
        }

        internal static float FromT(ref SettingRange r, float t)
        {
            float v;
            if (!r.Log) v = r.Min + (r.Max - r.Min) * t;
            else
            {
                float low = Low(ref r), none = r.Min > 0f ? 0f : NoneT;
                if (t < none * 0.6f) return r.Min;
                v = low * MathF.Pow(r.Max / low, Math.Max(0f, (t - none) / (1f - none)));
                // two digits are enough on a long scale
                float ten = MathF.Pow(10f, MathF.Floor(MathF.Log10(v) + 1e-4f) - 1f);
                v = MathF.Round(v / ten) * ten;
            }
            if (r.Step > 0f) v = r.Min + MathF.Round((v - r.Min) / r.Step) * r.Step;
            return Math.Max(r.Min, Math.Min(r.Max, (float)Math.Round(v, 4)));
        }

        /// <summary>Minus, the value, plus.</summary>
        private void StepRow(string key, float x, float y, float w, string says, string note)
        {
            _s.Text(x, y + RowH * 0.5f - 11f, says, UiFont.Bold17, Ink);
            _s.Text(x, y + RowH * 0.5f + 13f, note, UiFont.Thin15, Dim);
            float v = _m.Number(key), bw = 196f, bx = x + w - bw, by = y + 12f;
            SettingRange r = _m.Range(key);
            float step = r.Step > 0f ? r.Step : 1f;
            _s.Box(bx, by, bw, 50f, 14f, Well);
            if (Step(Key(key, 1), bx + 4f, by + 4f, Ico.Minus, v > r.Min + 1e-4f)) { _m.Set(key, Math.Max(r.Min, v - step)); _m.SettingsDone(); }
            if (Step(Key(key, 2), bx + bw - 52f, by + 4f, Ico.Plus, v < r.Max - 1e-4f)) { _m.Set(key, Math.Min(r.Max, v + step)); _m.SettingsDone(); }
            Mid(bx + bw * 0.5f, by + 25f, Says(key, v), UiFont.Bold17, Ink);
        }

        private bool Step(int id, float x, float y, int icon, bool can)
        {
            bool click = can && Hit(id, x, y - 4f, 48f, 50f);
            float glow = can ? Glow(id) : 0f;
            _s.Box(x, y, 48f, 42f, 10.5f, Mix(Btn, BtnHot, glow));
            _s.Icon(icon, x + 24f, y + 21f, 20, 2.2f, can ? Ink : Faint);
            return click;
        }

        // ---- binds

        private struct Bound { public int When; public string[] Text; }
        private readonly Dictionary<string, Bound> _bound = new Dictionary<string, Bound>();
        private static readonly string[] NoBinds = new string[0];
        private string _lastBind;

        private string[] BindsOf(string id)
        {
            int n = _m.BindCount(id);
            if (_bound.TryGetValue(id, out Bound b) && b.Text.Length == n && _fresh - b.When < 30 && _fresh >= b.When) return b.Text;
            string[] t = n == 0 ? NoBinds : b.Text != null && b.Text.Length == n ? b.Text : new string[n];
            for (int i = 0; i < n; i++) t[i] = _m.BindText(id, i);
            b.Text = t; b.When = _fresh;
            _bound[id] = b;
            return t;
        }

        private const float ChipH = 44f, ChipGap = 8f;

        /// <summary>The binds of one thing as small boxes, and the button for one more. Returns the height; draw = false only measures.</summary>
        private float Binds(int place, string id, float x, float y, float w, bool draw, uint chip = 0xFF1E1E1E)
        {
            string[] binds = BindsOf(id);
            int baseId = Binding + place * 40;
            bool listening = _m.BindingId == id;
            if (listening) _lastBind = id;
            float cx = x, cy = y;
            for (int n = 0; n < binds.Length; n++)
            {
                string says = UiAssets.Fonts[UiFont.Thin17].Fit(binds[n], w - 62f);
                float cw = MathF.Ceiling(W(says, UiFont.Thin17)) + 58f;
                if (cx > x && cx + cw > x + w) { cx = x; cy += ChipH + ChipGap; }
                if (draw)
                {
                    int off = baseId + n;
                    _s.Box(cx, cy, cw, ChipH, 12f, chip);
                    _s.Text(cx + 15f, cy + ChipH * 0.5f, says, UiFont.Thin17, Ink);
                    if (Hit(off, cx + cw - 42f, cy, 42f, ChipH)) { _m.RemoveBind(id, n); _lastBind = id; _bound.Clear(); return cy + ChipH - y; }
                    float glow = Glow(off);
                    if (glow > 0f) _s.Box(cx + cw - 39f, cy + 5f, 34f, 34f, 9f, Fade(0xFF3A3A3A, glow));
                    _s.Icon(Ico.X, cx + cw - 22f, cy + ChipH * 0.5f, 18, 2f, Mix(Dim, Ink, glow));
                }
                cx += cw + ChipGap;
            }
            int add = baseId + 38, stop = baseId + 39;
            if (!listening)
            {
                float aw = W("Add bind", UiFont.Bold15) + 56f;
                if (cx > x && cx + aw > x + w) { cx = x; cy += ChipH + ChipGap; }
                if (draw)
                {
                    if (Hit(add, cx, cy, aw, ChipH)) { _m.StartBind(id); _lastBind = id; }
                    float glow = Glow(add);
                    _s.Ring(cx, cy, aw, ChipH, 12f, 1.5f, Mix(0xFF343434, 0xFF6A6A6A, glow));
                    _s.Icon(Ico.Plus, cx + 23f, cy + ChipH * 0.5f, 18, 2f, Mix(Soft, Ink, glow));
                    _s.Text(cx + 39f, cy + ChipH * 0.5f, "Add bind", UiFont.Bold15, Mix(Soft, Ink, glow));
                }
                cy += ChipH;
            }
            else
            {
                if (cx > x) cy += ChipH + ChipGap;
                float lw = Math.Min(w, 460f);
                if (draw)
                {
                    string far = _m.BindingSoFar;
                    bool some = !string.IsNullOrEmpty(far);
                    _s.Box(x, cy, lw, 64f, 14f, 0xFF1A1A1A);
                    _s.Ring(x, cy, lw, 64f, 14f, 2f, White);
                    _s.Text(x + 16f, cy + 21f, some ? UiAssets.Fonts[UiFont.Bold17].Fit(far, lw - 110f) : "Hold your buttons", UiFont.Bold17, Ink);
                    _s.Text(x + 16f, cy + 44f, some ? "Let go to set it" : "or keys, then let go", UiFont.Thin15, Soft);
                    if (Button(stop, x + lw - 84f, cy + 10f, 74f, 44f, "Stop", false, -1, 0xFF2C2C2C)) _m.StopBind();
                }
                cy += 64f;
            }
            string note = _lastBind == id ? _m.BindNote : null;
            if (!string.IsNullOrEmpty(note))
            {
                if (draw) Para(x, cy + 22f, w, 20f, note, UiFont.Thin15, Soft);
                cy += 12f + 20f * UiAssets.Fonts[UiFont.Thin15].Lines(note, w).Length;
            }
            return cy - y;
        }

        // ---- moving pictures

        private readonly Dictionary<int, float> _clipAt = new Dictionary<int, float>();
        private string _shownBig;
        private double _bigUntil;

        /// <summary>
        /// A picture that rests on its most telling frame and moves while asked to, as big as fits around this middle (between least and most
        /// times its own size). stand: all of them stand on one line at the bottom of that space. False = there is none.
        /// While it moves it may reach over that space (UiClip.Frame), so the caller cuts it off at its card.
        /// </summary>
        private bool Show(int id, string clipId, float cx, float cy, float w, float h, float least, float most, bool moves, float solid = 1f, bool stand = false, float over = 1.3f)
        {
            UiClip c = UiClips.Find(clipId);
            if (c == null) return false;
            if (_dry) return true;
            bool ready = UiClips.Ready(c, false, out bool asked);
            if (asked) _screen.Wake();
            float in_ = ready ? 1f : 0f;
            if (!_slides.TryGetValue(Clips + id, out float v)) v = 0f;
            v += (in_ - v) * _ease; if (in_ - v < 0.03f) v = in_;
            _slides[Clips + id] = v;
            if (!ready || v <= 0f) return true;
            c.Frame(w, h, least, most, over, stand, out float k, out float mx, out float my);
            _s.Pic(c, FrameOf(id, c, moves), MathF.Round(cx - mx * k), MathF.Round((stand ? cy + h * 0.5f : cy) - my * k), c.Size * k, _m.Fur, solid * v);
            return true;
        }

        private int FrameOf(int id, UiClip c, bool moves)
        {
            bool going = _clipAt.TryGetValue(id, out float t);
            if (!going && !moves) return UiClip.Rest;
            bool all = UiClips.Ready(c, true, out bool asked);
            if (asked) _screen.Wake();
            if (!all) return UiClip.Rest;                            // a few milliseconds, then it starts
            if (!going) t = c.Loops ? c.Still / (float)c.Rate : 0f;
            float was = t;
            t += _step;
            int f = (int)(t * c.Rate);
            if (c.Loops)
            {
                // It rests where it always rests, so it plays on until it gets there.
                if (!moves && Passed(c, was, t)) { _clipAt.Remove(id); return UiClip.Rest; }
                f %= c.Frames;
            }
            else if (f >= c.Frames)
            {
                f = c.Frames - 1;
                if (!moves) { _clipAt.Remove(id); return UiClip.Rest; }
                if (t > c.Seconds + 0.6f) t = 0f;
            }
            _clipAt[id] = t;
            return f;
        }

        private static bool Passed(UiClip c, float a, float b)
        {
            int still = c.Still, fa = (int)(a * c.Rate), fb = (int)(b * c.Rate);
            for (int f = fa; f <= fb; f++) if (f % c.Frames == still) return true;
            return false;
        }

        /// <summary>The big picture beside the cards moves for a moment when something else is chosen, then rests.</summary>
        private bool BigMoves(string id)
        {
            if (!_dry && _shownBig != id)
            {
                _shownBig = id;
                UiClip c = UiClips.Find(id);
                _bigUntil = _time + (c == null ? 0f : Math.Max(2.2f, Math.Min(6f, c.Seconds)));
                _clipAt.Remove(BigClip);
            }
            return _time < _bigUntil;
        }
        private const int BigClip = 9999;

        /// <summary>Your own emotes have no picture: a dial that shows how long they are, one mark for every tenth of a second.</summary>
        private void Dial(float cx, float cy, float r, float seconds, bool on)
        {
            int lit = Math.Max(1, (int)MathF.Round(seconds * 10f));
            const int marks = 60;
            _s.Dial(cx, cy, r, marks, Math.Min(marks, lit), on ? White : 0xFF9A9A9A, 0xFF2C2C2C);
            int font = r > 90f ? UiFont.Bold44 : r > 44f ? UiFont.Bold27 : UiFont.Bold17;
            string s = SecondsText(seconds);
            Mid(cx, cy - (r > 44f ? r * 0.08f : 0f), s, font, on ? Ink : 0xFFD8D8D8);
            if (r > 44f) Mid(cx, cy + r * 0.28f, "seconds", UiFont.Thin15, Dim);
        }

        private readonly Dictionary<int, string> _tenths = new Dictionary<int, string>();
        private string SecondsText(float seconds)
        {
            int k = (int)MathF.Round(seconds * 10f);
            if (_tenths.TryGetValue(k, out string s)) return s;
            if (_tenths.Count > 400) _tenths.Clear();
            return _tenths[k] = k / 10 + "." + k % 10;
        }

        // ---- lists that scroll

        private void StartScroll(UiScroll s, float x, float y, float w, float h, float content, bool main)
        {
            s.Most = Math.Max(0f, content - h);
            if (s.Goal > s.Most) s.Goal = s.Most;
            if (s.At > s.Most) s.At = s.Most;
            if (main) _scrollMain = s;
            if (_dry)
            {
                if (_layer == _topLayer && _x >= x && _x < x + w && _y >= y && _y < y + h) _scrollHot = s;
            }
            else if (_scrolling != s && s.At != s.Goal)
            {
                s.At += (s.Goal - s.At) * Math.Min(1f, _ease * 0.75f);
                if (Math.Abs(s.Goal - s.At) < 0.6f) s.At = s.Goal;
            }
            _s.PushCut(x, y, w, h);
        }

        /// <summary>The bar beside it; can be pulled.</summary>
        private void EndScroll(UiScroll s, int bar, float x, float y, float h)
        {
            _s.PopCut();
            if (s.Most <= 0f) return;
            float len = Math.Max(48f, h * h / (h + s.Most)), room = h - len;
            Hit(bar, x - 9f, y, 22f, h, true);
            if (!_dry && _held == bar && _x > -9000f) s.At = s.Goal = Math.Max(0f, Math.Min(1f, (_y - _s.Dy - y - len * 0.5f) / room)) * s.Most;
            float glow = Math.Max(Glow(bar), _held == bar ? 1f : 0f);
            _s.Box(x, y, 5f, h, 2.5f, 0xFF161616);
            _s.Box(x - glow, y + room * s.At / s.Most, 5f + glow * 2f, len, 3.5f, Mix(0xFF4A4A4A, 0xFFB0B0B0, glow));
        }
    }
}
