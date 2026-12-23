// The studio's own page (it takes the whole menu while you are in the white room), and the on-screen keys.

using System;
using System.Collections.Generic;

namespace MonkeyRagdoll
{
    internal sealed partial class MenuPage
    {
        // ------------------------------------------------------------------ the studio

        private static readonly string[] Digits = { "0", "1", "2", "3", "4", "5", "6", "7", "8", "9" };

        private void StudioPage(ref StudioInfo s)
        {
            const float cx = 720f;
            _s.Text(44f, 52f, s.State == StudioState.Review ? "Your take" : "Studio", UiFont.Bold27, Ink);
            if (s.State != StudioState.Recording && s.State != StudioState.Countdown)
            {
                float lw = ButtonWide("Leave", true);
                if (Button(StudioBtns, 1396f - lw, 28f, lw, 48f, "Leave", false, Ico.Out, Card)) _m.CloseStudio();
            }
            switch (s.State)
            {
                case StudioState.Ready:
                    if (Big(StudioBtns + 1, cx, 360f, 104f, Ico.Dot)) _m.StudioRecord();
                    Mid(cx, 516f, "Record", UiFont.Bold27, Ink);
                    Mid(cx, 554f, UpTo(s.Most), UiFont.Thin20, Dim);
                    _s.Box(cx - 270f, 640f, 540f, 96f, 18f, Card);
                    if (Toggle(StudioBtns + 2, cx - 242f, 651f, 484f, "Floor", s.Floor ? "You stand on it" : "You hang still in the air", s.Floor)) _m.StudioFloor(!s.Floor);
                    Mid(cx, 786f, s.Floor ? "Right A records and stops too." : "Hold the left grip and turn or move that hand: your whole monkey goes with it.", UiFont.Thin17, Dim);
                    if (!s.Floor) Mid(cx, 814f, "Click the left stick to be upright again. Right A records and stops too.", UiFont.Thin17, Dim);
                    break;
                case StudioState.Countdown:
                    Mid(cx, 430f, Digits[Math.Max(0, Math.Min(9, (int)MathF.Ceiling(s.Countdown)))], UiFont.Bold330, Ink);
                    Mid(cx, 640f, "Get ready", UiFont.Bold27, Dim);
                    break;
                case StudioState.Recording:
                {
                    Mid(cx, 310f, ClockText(s.Recorded), UiFont.Bold120, Ink);
                    float part = s.Most > 0f ? Math.Min(1f, s.Recorded / s.Most) : 0f;
                    _s.Box(cx - 300f, 408f, 600f, 10f, 5f, 0xFF242424);
                    _s.Box(cx - 300f, 408f, Math.Max(10f, MathF.Round(600f * part)), 10f, 5f, White);
                    if (Big(StudioBtns + 3, cx, 590f, 84f, Ico.Stop)) _m.StudioStop();
                    Mid(cx, 720f, "Stop", UiFont.Bold27, Ink);
                    break;
                }
                case StudioState.Review: Review(ref s); break;
            }
        }

        private float _upToOf = -1f;
        private string _upTo = "";
        private string UpTo(float most)
        {
            if (_upToOf != most) { _upToOf = most; _upTo = "3, 2, 1, then up to " + (int)MathF.Round(most) + " seconds"; }
            return _upTo;
        }

        /// <summary>One very big round white button.</summary>
        private bool Big(int id, float cx, float cy, float r, int icon)
        {
            bool click = Hit(id, cx - r, cy - r, r * 2f, r * 2f);
            float glow = Glow(id), press = Press(id);
            _s.Ring(cx - r, cy - r, r * 2f, r * 2f, r, 5f, Mix(0xFF4A4A4A, 0xFF8A8A8A, glow));
            _s.Disc(cx, cy, r - 14f - press * 3f, Mix(White, 0xFFFFFFFF, glow));
            if (icon == Ico.Stop) _s.Box(cx - r * 0.26f, cy - r * 0.26f, r * 0.52f, r * 0.52f, 7f, Night);
            return click;
        }

        // Seconds as "12.3", from a minute on as "1:02.3".
        private readonly Dictionary<int, string> _clock = new Dictionary<int, string>();
        private string ClockText(float seconds)
        {
            int k = Math.Max(0, (int)(seconds * 10f));
            if (_clock.TryGetValue(k, out string s)) return s;
            if (_clock.Count > 700) _clock.Clear();
            return _clock[k] = k < 600 ? k / 10 + "." + k % 10 : k / 600 + ":" + (k / 10 % 60).ToString("00") + "." + k % 10;
        }

        private void Review(ref StudioInfo s)
        {
            const float x = 44f, w = 1352f, by = 212f, bh = 168f;
            // where it is, and how much is kept
            string now = ClockText(s.Playhead), kept = ClockText(Math.Max(0f, (s.To > 0f ? s.To : s.Length) - s.From));
            _s.Text(x, 150f, now, UiFont.Bold44, Ink);
            _s.Text(x + W(now, UiFont.Bold44) + 10f, 158f, "seconds", UiFont.Thin17, Dim);
            End(x + w, 158f, "seconds kept", UiFont.Thin17, Dim);
            End(x + w - W("seconds kept", UiFont.Thin17) - 10f, 150f, kept, UiFont.Bold44, Ink);

            // the whole take, the kept part light, its two ends to pull
            const float handle = 26f, line = w - handle * 2f, from = x + handle;
            float length = Math.Max(0.1f, s.Length), a = s.From, b = s.To > 0f ? s.To : length;
            int left = StudioBtns + 4, right = StudioBtns + 5;
            float ax = from + line * a / length, bx = from + line * b / length;
            Hit(left, ax - handle - 14f, by - 10f, handle + 28f, bh + 20f, true);
            Hit(right, bx - 14f, by - 10f, handle + 28f, bh + 20f, true);
            if (!_dry && _x > -9000f && (_held == left || _held == right))
            {
                float at = Math.Max(0f, Math.Min(length, (_x - _s.Dx - from + (_held == left ? handle : -handle) * 0.5f) / line * length));
                float na = a, nb = b;
                if (_held == left) na = Math.Min(at, b - 0.3f); else nb = Math.Max(at, a + 0.3f);
                na = Math.Max(0f, na); nb = Math.Min(length, nb);
                if (na != a || nb != b) { _m.StudioTrim(na, nb); a = na; b = nb; ax = from + line * a / length; bx = from + line * b / length; }
            }
            _s.Box(x, by, w, bh, 16f, Card);
            _s.Box(ax - handle, by, bx - ax + handle * 2f, bh, 16f, 0xFF2C2C2C);
            // a mark for every tenth of a second, a tall one for every second
            int step = length > 20f ? 5 : length > 9f ? 2 : 1, tenths = (int)(length * 10f);
            for (int i = 0; i <= tenths; i += step)
            {
                float mx = from + line * i * 0.1f / length;
                bool whole = i % 10 == 0, keeps = i * 0.1f >= a && i * 0.1f <= b;
                float mh = whole ? 56f : 20f;
                _s.Box(MathF.Round(mx) - 1f, by + bh * 0.5f - mh * 0.5f, 2f, mh, 1f, keeps ? whole ? 0xFFB0B0B0 : 0xFF707070 : whole ? 0xFF484848 : 0xFF2E2E2E);
            }
            Grip(left, ax - handle, by, handle, bh, true);
            Grip(right, bx, by, handle, bh, false);
            float px = from + line * Math.Max(0f, Math.Min(1f, s.Playhead / length));
            _s.Box(MathF.Round(px) - 2f, by - 12f, 4f, bh + 24f, 2f, White);
            _s.Disc(MathF.Round(px), by - 14f, 8f, White);
            Mid(ax - handle * 0.5f < 80f ? 80f : ax - handle * 0.5f, by + bh + 26f, ClockText(a), UiFont.Thin17, Dim);
            Mid(bx + handle * 0.5f > 1360f ? 1360f : bx + handle * 0.5f, by + bh + 26f, ClockText(b), UiFont.Thin17, Dim);

            // play
            const float row = 456f, rh = 100f, round = rh + 7f, nx = x + round * 2f + 28f, nw = w - round * 2f - 28f;
            if (Big(StudioBtns + 6, x + round, row + round, round, -1)) _m.StudioPlay(!s.Playing);
            _s.Icon(s.Playing ? Ico.Pause : Ico.Play, x + round + (s.Playing ? 0f : 6f), row + round, 72, 2f, Night);
            // its name
            bool click = Hit(StudioBtns + 8, nx, row, nw, rh);
            float glow = Glow(StudioBtns + 8);
            _s.Box(nx, row, nw, rh, 18f, Mix(Card, CardHot, glow));
            bool named = !string.IsNullOrEmpty(s.Name);
            _s.Text(nx + 28f, row + 34f, "Name", UiFont.Thin17, Dim);
            _s.Text(nx + 28f, row + 66f, named ? UiAssets.Fonts[UiFont.Bold27].Fit(s.Name, nw - 130f) : "Press to name it", UiFont.Bold27, named ? Ink : Soft);
            _s.Icon(Ico.Pencil, nx + nw - 59f, row + rh * 0.5f, 28, 2f, Mix(Soft, Ink, glow));
            if (click) OpenKeys(null, s.Name ?? "");
            _s.Box(nx, row + rh + 14f, nw, rh, 18f, Card);
            if (Toggle(StudioBtns + 7, nx + 28f, row + rh + 14f + (rh - RowH) * 0.5f, nw - 56f, "Loop", s.Loop ? "Starts again at the end" : "Plays once", s.Loop)) _m.StudioLoop(!s.Loop);

            const float dy = 780f;
            if (Button(StudioBtns + 9, x, dy, round * 2f, 76f, "Try again", false, Ico.Reset)) _m.StudioThrowAway();
            if (Button(StudioBtns + 10, nx, dy, nw, 76f, "Save", true, Ico.Check)) _m.StudioSave();
        }

        private void Grip(int id, float x, float y, float w, float h, bool left)
        {
            float glow = Math.Max(Glow(id), _held == id ? 1f : 0f);
            // round outside, straight inside
            _s.PushCut(x, y - 1f, w, h + 2f);
            _s.Box(left ? x : x - 20f, y, w + 20f, h, 16f, Mix(0xFFD8D8D8, 0xFFFFFFFF, glow));
            _s.PopCut();
            _s.Box(x + w * 0.5f - 1.5f, y + h * 0.5f - 15f, 3f, 30f, 1.5f, 0xFF3A3A3A);
        }

        // ------------------------------------------------------------------ on-screen keys

        private const int MostLetters = 20;
        private string _keysFor;                                     // the emote that gets the name, "" = the studio's take, null = closed
        private string _typed = "";
        private bool _shift;
        private float _keysIn;
        private static readonly string[] KeyRows = { "1234567890", "qwertyuiop", "asdfghjkl", "zxcvbnm" };
        private static readonly Dictionary<char, string> Caps = new Dictionary<char, string>(), Smalls = new Dictionary<char, string>();

        static MenuPage()
        {
            foreach (string row in KeyRows) foreach (char c in row) { Smalls[c] = c.ToString(); Caps[c] = char.ToUpperInvariant(c).ToString(); }
        }

        private void OpenKeys(string emote, string text)
        {
            _keysFor = emote ?? ""; _typed = text; _shift = text.Length == 0; _keysIn = 0f;
        }

        private void Type(string s)
        {
            if (_typed.Length >= MostLetters || (s == " " && (_typed.Length == 0 || _typed[_typed.Length - 1] == ' '))) return;
            _typed += s;
            _shift = s == " ";
        }

        private void KeysWindow()
        {
            if (!_dry && _keysIn < 1f) { _keysIn += (1f - _keysIn) * _ease; if (_keysIn > 0.985f) _keysIn = 1f; }
            _s.Alpha = _keysIn;
            _s.Box(0f, 0f, 1440f, 900f, 24f, 0xD0000000);
            _s.Dy = MathF.Round((1f - _keysIn) * 14f);
            const float kw = 72f, kh = 66f, gap = 8f, w = 10f * kw + 9f * gap + 64f, h = 126f + 5f * kh + 4f * gap + 32f, x = 720f - w * 0.5f, y = 450f - h * 0.5f, ix = x + 32f, iw = w - 64f;
            _s.Box(x, y, w, h, 24f, 0xFF141414);

            // what was typed, with the caret behind it
            _s.Box(ix, y + 30f, iw, 76f, 14f, Well);
            float tx = ix + 24f, ty = y + 68f;
            if (_typed.Length == 0) _s.Text(tx + 8f, ty, "Name", UiFont.Bold27, 0xFF4A4A4A);
            else _s.Text(tx, ty, _typed, UiFont.Bold27, Ink);
            if (_time % 1.0 < 0.55) _s.Box(MathF.Round(tx + W(_typed, UiFont.Bold27) + (_typed.EndsWith(" ") ? 0f : 2f)), ty - 17f, 3f, 34f, 1.5f, White);
            End(ix + iw - 22f, ty, _left[Math.Max(0, Math.Min(MostLetters, MostLetters - _typed.Length))], UiFont.Thin17, Faint);

            float ky = y + 126f;
            for (int r = 0; r < 4; r++)
            {
                string row = KeyRows[r];
                float kx = ix + (iw - row.Length * (kw + gap) + gap) * 0.5f;
                if (r == 3)
                {
                    if (KeyCap(Keyboard + 50, ix, ky, kw * 1.5f, kh, null, Ico.Shift, _shift)) _shift = !_shift;
                    if (KeyCap(Keyboard + 51, ix + iw - kw * 1.5f, ky, kw * 1.5f, kh, null, Ico.Back, false) && _typed.Length > 0) { _typed = _typed.Substring(0, _typed.Length - 1); if (_typed.Length == 0) _shift = true; }
                }
                for (int i = 0; i < row.Length; i++, kx += kw + gap)
                {
                    string cap = (_shift ? Caps : Smalls)[row[i]];
                    if (KeyCap(Keyboard + r * 10 + i, kx, ky, kw, kh, cap, -1, false)) Type(cap);
                }
                ky += kh + gap;
            }
            // the last row: away, space, done
            if (Button(Keyboard + 52, ix, ky, 168f, kh, "Cancel", false)) _keysFor = null;
            if (KeyCap(Keyboard + 53, ix + 176f, ky, iw - 352f, kh, "space", -1, false)) Type(" ");
            _asleep = _typed.Trim().Length == 0;
            if (Button(Keyboard + 54, ix + iw - 168f, ky, 168f, kh, "Done", !_asleep, -1, 0xFF1C1C1C))
            {
                if (_keysFor == "") _m.StudioName(_typed.Trim()); else _m.RenameEmote(_keysFor, _typed.Trim());
                _keysFor = null;
            }
            _asleep = false;
            _s.Alpha = 1f; _s.Dy = 0f;
        }

        private static readonly string[] _left = Left_();
        private static string[] Left_() { var t = new string[MostLetters + 1]; for (int i = 0; i < t.Length; i++) t[i] = i + " left"; return t; }

        private bool KeyCap(int id, float x, float y, float w, float h, string says, int icon, bool on)
        {
            bool click = Hit(id, x - 4f, y - 4f, w + 8f, h + 8f);
            float glow = Glow(id), press = Press(id), in_ = press * 2f;
            _s.Box(x + in_, y + in_, w - in_ * 2f, h - in_ * 2f, 13f, on ? White : Mix(Mix(0xFF222222, 0xFF303030, glow), 0xFF484848, press));
            uint c = on ? Night : Ink;
            if (icon >= 0) _s.Icon(icon, x + w * 0.5f, y + h * 0.5f, 28, 2f, c);
            else Mid(x + w * 0.5f, y + h * 0.5f, says, says.Length > 1 ? UiFont.Thin17 : UiFont.Bold20, says.Length > 1 ? Soft : c);
            return click;
        }
    }
}
