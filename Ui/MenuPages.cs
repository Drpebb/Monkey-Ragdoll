// The pages of the menu.

using System;
using System.Collections.Generic;

namespace MonkeyRagdoll
{
    internal sealed partial class MenuPage
    {
        private static readonly string[] MoveIds = { "limp", "mannequin", "backflip", "spaz", "handstand", "lookbody", "headspin", "spin" };
        private static readonly string[] MoveNames = { "Go limp", "Mannequin", "Backflip", "Spaz", "Handstand", "Follow look", "Head spin", "Spin" };
        private static readonly string[] MoveSays =
        {
            "You drop like a dead body.",
            "Your pose, frozen stiff. You tip over like a statue.",
            "One flip, from the ground or in the air.",
            "Your body and head twitch. Your hands stay yours.",
            "Upside down on your hands. You walk as always.",
            "Look down and you fold over. Look up and you lean back.",
            "Your head spins round and round. Your body stays.",
            "Your whole body spins, arms out. You still look ahead."
        };
        private static readonly string[] MoveStart = { "Go limp", "Freeze", "Backflip", "Start", "Start", "Switch on", "Start", "Start" };
        private static readonly string[] MoveEnd = { "Get up", "Get up", "Flipping", "Stop", "Stop", "Switch off", "Stop", "Stop" };
        private static readonly string[] Flips = { "Tuck", "On hands", "Surprise" };
        private static readonly string[] Views = { "Stay put", "Walk around", "Fly", "Ride along" };

        private static int MoveAt(string id) { return Array.IndexOf(MoveIds, id); }

        // ------------------------------------------------------------------ moves

        private int _move;

        private void MovesPage()
        {
            Header("Moves");
            const float gap = 14f, w = 188f, h = (Tall - gap) * 0.5f;
            for (int i = 0; i < 8; i++)
            {
                float x = Left + i % 4 * (w + gap), y = Top + i / 4 * (h + gap);
                bool on = _m.MoveOn(MoveIds[i]);
                if (Hit(MoveCards + i, x, y, w, h)) _move = i;
                float glow = Glow(MoveCards + i), sel = Turn(MoveCards + i, _move == i), in_ = Press(MoveCards + i) * 2f;
                _s.Box(x + in_, y + in_, w - in_ * 2f, h - in_ * 2f, 18f, Mix(Mix(Card, CardHot, glow), CardOn, sel));
                _s.PushCut(x, y, w, h);
                Show(i, MoveIds[i], x + w * 0.5f, y + 170f, w - 12f, 206f, 1.1f, 1.75f, on || Hot(MoveCards + i) || Hot(MovePlay + i), 1f, true);
                _s.PopCut();
                _s.Text(x + 18f, y + h - 60f, MoveNames[i], UiFont.Bold20, Ink);
                string[] binds = BindsOf(MoveIds[i]);
                _s.Text(x + 18f, y + h - 32f, binds.Length > 0 ? UiAssets.Fonts[UiFont.Thin15].Fit(binds[0], w - 30f) : "No bind", UiFont.Thin15, binds.Length > 0 ? Dim : Faint);
                if (RoundButton(MovePlay + i, x + w - 37f, y + 37f, 23f, on, Mix(0xFF262626, 0xFF3C3C3C, sel))) { _move = i; _m.DoMove(MoveIds[i]); }
            }
            MovePanel(_move);
        }

        private readonly UiScroll _panel = new UiScroll();

        private void MovePanel(int i)
        {
            const float x = ColBx, w = ColB, pad = 22f, inner = w - pad * 2f, ix = x + pad;
            string id = MoveIds[i];
            bool on = _m.MoveOn(id);
            _s.Box(x, Top, w, Tall, 18f, Card);

            // The picture takes what the settings leave over.
            float needs = PanelRest(i, ix, 0f, inner, false);
            float room = Tall - 56f - pad - 14f, picture = Math.Max(170f, Math.Min(330f, room - needs));
            if (_shownPanel != i && !_dry) { _shownPanel = i; _panel.At = _panel.Goal = 0f; }
            // The box that listens for a bind is the last thing: show it, also when there is no room for it.
            bool binding = _m.BindingId == id;
            if (binding && !_panelBinds) _panel.Goal = 1e6f;
            _panelBinds = binding;
            StartScroll(_panel, x, Top, w, room, picture + needs, false);
            float y = Top - MathF.Round(_panel.At);
            Show(BigClip, id, x + w * 0.5f, y + picture * 0.5f + 6f, w - 36f, picture - 28f, 1f, 2.4f, on || BigMoves(id) || (Over(x, Top, w, picture) && _held == 0), 1f, false, 1f);
            PanelRest(i, ix, y + picture, inner, true);
            EndScroll(_panel, Bars, x + w - 11f, Top + 14f, room - 24f);
            if (Button(MainBtn, ix, Bottom - pad - 56f, inner, 56f, on ? MoveEnd[i] : MoveStart[i], true)) _m.DoMove(id);
        }
        private int _shownPanel = -1;
        private bool _panelBinds;

        private bool Over(float x, float y, float w, float h) { return _layer == _topLayer && _x >= x && _x < x + w && _y >= y && _y < y + h; }

        private float PanelRest(int i, float x, float y, float w, bool draw)
        {
            float from = y;
            if (draw) _s.Text(x, y + 18f, i == 5 ? "Body follows your look" : MoveNames[i], UiFont.Bold27, Ink);
            y += 48f;
            int lines = UiAssets.Fonts[UiFont.Thin17].Lines(MoveSays[i], w).Length;
            if (draw) Para(x, y, w, 23f, MoveSays[i], UiFont.Thin17, Soft);
            y += lines * 23f + 6f;
            string slide = null, label = null;
            switch (i)
            {
                case 0: case 1:
                    if (draw) ViewPick(x, y, w);
                    y += 150f;
                    break;
                case 2:
                    if (draw)
                    {
                        ChoiceBlock(SettingKeys.FlipStyle, x, y, w, "Style", Flips);
                        SlideRow(SettingKeys.FlipHeight, x, y + BlockH, w, "Height");
                        ToggleKey(SettingKeys.FlipFall, x, y + BlockH + SlideH, w, "Fall when you hit a wall");
                    }
                    y += BlockH + SlideH + RowH - 6f;
                    break;
                case 3: slide = SettingKeys.SpazPower; label = "Strength"; break;
                case 5: slide = SettingKeys.LookAmount; label = "How much"; break;
                case 6: slide = SettingKeys.HeadSpinSpeed; label = "Speed"; break;
                case 7: slide = SettingKeys.SpinSpeed; label = "Speed"; break;
            }
            if (slide != null) { if (draw) SlideRow(slide, x, y, w, label); y += SlideH; }
            if (draw) _s.Text(x, y + 20f, "Binds", UiFont.Bold17, Ink);
            y += 40f;
            y += Binds(i, MoveIds[i], x, y, w, draw) + 8f;
            return y - from;
        }

        // What you do while your monkey is down, small.
        private void ViewPick(float x, float y, float w)
        {
            _s.Text(x, y + 20f, "While you are down", UiFont.Bold17, Ink);
            int at = _m.Choice(SettingKeys.LimpView), id = Key(SettingKeys.LimpView);
            float each = (w - 12f) * 0.5f;
            y += 38f;
            _s.Box(x, y, w, 100f, 14f, Well);
            float mx = Slide(id ^ 0x10000000, at % 2 * (each + 4f), 1f), my = Slide(id ^ 0x18000000, at / 2 * 48f, 1f);
            _s.Box(x + 4f + mx, y + 4f + my, each, 44f, 10.5f, White);
            for (int i = 0; i < 4; i++)
            {
                float bx = x + 4f + i % 2 * (each + 4f), by = y + 4f + i / 2 * 48f;
                if (Hit(id + i, bx, by, each, 44f) && i != at) { _m.SetChoice(SettingKeys.LimpView, i); _m.SettingsDone(); }
                float glow = i == at ? 0f : Glow(id + i);
                if (glow > 0f) _s.Box(bx, by, each, 44f, 10.5f, Fade(0xFF262626, glow));
                Mid(bx + each * 0.5f, by + 22f, Views[i], UiFont.Bold15, i == at ? Night : Mix(Soft, Ink, glow));
            }
        }

        // ------------------------------------------------------------------ emotes

        private static readonly string[] Tabs = { "All", "Built in", "Mine" };
        private int _tab;
        private string _emote;                                       // the one shown big
        private string _delete;                                      // pressed once: asks again
        private double _deleteUntil;
        private readonly UiScroll _emoteList = new UiScroll();
        private readonly List<int> _shown = new List<int>(64);

        private void EmotesPage()
        {
            Header("Emotes");
            float tx = Left + W("Emotes", UiFont.Bold27) + 28f, tw = ChoicesWide(Tabs);
            int got = Choices(EmoteTabs, tx, 24f, tw, 48f, Tabs, _tab, Card);
            if (got >= 0) { _tab = got; _emoteList.At = _emoteList.Goal = 0f; }
            float cw = ButtonWide("Create emote", true);
            if (Button(CreateBtn, Right - 60f - cw, 24f, cw, 48f, "Create emote", false, Ico.Plus)) _m.OpenStudio();

            int n = _m.EmoteCount;
            _shown.Clear();
            bool known = false;
            for (int i = 0; i < n; i++)
            {
                EmoteInfo e = _m.EmoteAt(i);
                if (_tab == 0 || (_tab == 2) == e.Mine) _shown.Add(i);
                if (e.Id == _emote) known = true;
            }
            string playing = _m.PlayingEmote;
            if (!known) _emote = playing ?? (n > 0 ? _m.EmoteAt(_shown.Count > 0 ? _shown[0] : 0).Id : null);

            if (_shown.Count == 0)
            {
                Mid(Left + ColA * 0.5f, 400f, _tab == 2 ? "None of your own yet" : "No emotes here", UiFont.Bold27, Ink);
                Mid(Left + ColA * 0.5f, 440f, "Create emote records you, and it shows up here.", UiFont.Thin17, Dim);
            }
            else EmoteGrid(playing);
            if (_emote != null) EmotePanel(playing);
            string no = _m.BindNote;                                 // why the studio did not open
            if (no != null && no.StartsWith("The studio", StringComparison.Ordinal)) Para(ColBx + 22f, Top + 26f, ColB - 44f, 20f, no, UiFont.Thin15, Ink);
        }

        private void EmoteGrid(string playing)
        {
            const float gap = 11f, w = 150f, h = 194f, under = 900f - Top;
            int rows = (_shown.Count + 4) / 5;
            StartScroll(_emoteList, Left, Top, ColA + 1f, under, rows * (h + gap) - gap + 28f, true);
            float top = Top - MathF.Round(_emoteList.At);
            for (int k = 0; k < _shown.Count; k++)
            {
                float x = Left + k % 5 * (w + gap), y = top + k / 5 * (h + gap);
                if (y > 900f || y + h < Top) continue;
                EmoteInfo e = _m.EmoteAt(_shown[k]);
                int id = EmoteCards + _shown[k];
                bool plays = e.Id == playing;
                if (Hit(id, x, y, w, h)) { _emote = e.Id; _delete = null; _m.PlayEmote(e.Id); }
                float glow = Glow(id), sel = Turn(id, _emote == e.Id), in_ = Press(id) * 2f, on = Turn(id ^ 0x08000000, plays);
                _s.Box(x + in_, y + in_, w - in_ * 2f, h - in_ * 2f, 16f, Mix(Mix(Card, CardHot, glow), CardOn, sel));
                if (e.Mine) Dial(x + w * 0.5f, y + 80f, 52f, e.Seconds, plays);
                else { _s.PushCut(x, y, w, h); Show(100 + _shown[k], e.Id, x + w * 0.5f, y + 82f, w - 10f, 136f, 0.92f, 1.4f, plays || Hot(id), 1f, true); _s.PopCut(); }
                int font = W(e.Name, UiFont.Bold17) > w - 26f ? UiFont.Bold15 : UiFont.Bold17;
                _s.Text(x + 14f, y + h - 25f, UiAssets.Fonts[font].Fit(e.Name, w - 26f), font, Ink);
                if (on > 0f)
                {
                    _s.Ring(x, y, w, h, 16f, 3f, Fade(White, on));
                    _s.Disc(x + w - 25f, y + 25f, 14f, Fade(White, on));
                    _s.Icon(Ico.Stop, x + w - 25f, y + 25f, 18, 1.4f, Fade(Night, on));
                }
            }
            EndScroll(_emoteList, Bars + 1, Left + ColA + 8f, Top, Tall);
            if (_emoteList.At > 0f) _s.Box(Left, Top - 1f, ColA, 1f, 0f, Hair);
        }

        private EmoteInfo InfoOf(string id)
        {
            for (int i = 0, n = _m.EmoteCount; i < n; i++) { EmoteInfo e = _m.EmoteAt(i); if (e.Id == id) return e; }
            return default;
        }

        private int _wheelPage;
        private bool OnWheel(string id, out int page, out int slot)
        {
            for (page = 0; page < _m.WheelPages; page++)
                for (slot = 0; slot < 8; slot++) if (_m.WheelSlot(page, slot) == id) return true;
            page = slot = 0;
            return false;
        }

        private readonly Dictionary<string, KeyValuePair<float, string>> _facts = new Dictionary<string, KeyValuePair<float, string>>();
        private string Facts(ref EmoteInfo e)
        {
            float k = e.Loop ? -e.Seconds - 1f : e.Seconds;
            if (_facts.TryGetValue(e.Id, out KeyValuePair<float, string> f) && f.Key == k) return f.Value;
            string s = e.Loop ? "Goes on until you stop it" : "Plays once, " + SecondsText(e.Seconds) + " seconds";
            _facts[e.Id] = new KeyValuePair<float, string>(k, s);
            return s;
        }

        private void EmotePanel(string playing)
        {
            const float x = ColBx, w = ColB, pad = 22f, inner = w - pad * 2f, ix = x + pad;
            EmoteInfo e = InfoOf(_emote);
            if (e.Id == null) return;
            bool plays = playing == e.Id;
            float buttons = 56f + 10f + 52f + (e.Mine ? 62f : 0f), by = Bottom - pad - buttons, picture = Tall - buttons - pad - 106f;
            _s.Box(x, Top, w, Tall, 18f, Card);
            if (e.Mine) Dial(x + w * 0.5f, Top + picture * 0.5f + 8f, 118f, e.Seconds, plays);
            else
            {
                _s.PushCut(x, Top, w, picture + 20f);
                Show(BigClip, e.Id, x + w * 0.5f, Top + picture * 0.5f + 8f, w - 36f, picture - 50f, 1f, 2.6f, plays || BigMoves(e.Id) || (Over(x, Top, w, picture) && _held == 0), 1f, false, 1.1f);
                _s.PopCut();
            }
            float ty = by - 78f;
            _s.Text(ix, ty, UiAssets.Fonts[UiFont.Bold27].Fit(e.Name, inner), UiFont.Bold27, Ink);
            _s.Text(ix, ty + 34f, Facts(ref e), UiFont.Thin17, Soft);
            if (Button(EmoteBtns, ix, by, inner, 56f, plays ? "Stop" : "Play", true, plays ? Ico.Stop : Ico.Play)) _m.PlayEmote(e.Id);
            by += 66f;
            bool there = OnWheel(e.Id, out int page, out int slot);
            if (Button(EmoteBtns + 1, ix, by, inner, 52f, there ? "On your wheel" : "Put on the wheel", false, there ? Ico.Check : Ico.Wheel))
            {
                if (there) { _wheelPage = page; _slot = slot; Go(Wheel); }
                else { string id = e.Id; Go(Wheel); _inHand = id; _slot = -1; }
            }
            if (!e.Mine) return;
            by += 62f;
            float half = (inner - 10f) * 0.5f;
            if (_delete != null && (_delete != e.Id || _time > _deleteUntil)) _delete = null;
            bool sure = _delete == e.Id;
            if (sure)
            {
                if (Button(EmoteBtns + 2, ix, by, half, 52f, "Keep it", false)) _delete = null;
                if (Button(EmoteBtns + 3, ix + half + 10f, by, half, 52f, "Really delete", true)) { _delete = null; _m.DeleteEmote(e.Id); _emote = null; }
            }
            else
            {
                if (Button(EmoteBtns + 2, ix, by, half, 52f, "Rename", false, Ico.Pencil)) OpenKeys(e.Id, e.Name);
                if (Button(EmoteBtns + 4, ix + half + 10f, by, half, 52f, "Delete", false, Ico.Trash)) { _delete = e.Id; _deleteUntil = _time + 5.0; }
            }
        }

        // ------------------------------------------------------------------ the wheel

        private int _slot;                                           // which one is being filled, -1 = none yet
        private string _inHand;                                      // an emote that waits for its slot
        private int _pick;                                           // 0 emotes, 1 moves
        private readonly WheelLook _look = new WheelLook();
        private readonly UiScroll _pickList = new UiScroll();
        private static readonly string[] PickNames = { "Emotes", "Moves" }, Hands = { "Left", "Right" };
        private static readonly string[] PageNumbers = { "1", "2", "3", "4", "5", "6", "7", "8" };

        private string NameOf(string id)
        {
            if (id == null) return null;
            int m = MoveAt(id);
            return m >= 0 ? MoveNames[m] : InfoOf(id).Name;
        }

        private void WheelsPage()
        {
            Header("Wheel");
            int pages = Math.Max(1, _m.WheelPages);
            _wheelPage = Math.Max(0, Math.Min(pages - 1, _wheelPage));

            // pages: 1 2 3 +
            float x = Left + W("Wheel", UiFont.Bold27) + 28f;
            int shown = Math.Min(pages, PageNumbers.Length);
            _s.Box(x, 24f, shown * 52f + 8f, 48f, 14f, Card);
            float mark = Slide(WheelTabs + 30, _wheelPage * 52f, 1f);
            _s.Box(x + 4f + mark, 28f, 52f, 40f, 10.5f, White);
            for (int i = 0; i < shown; i++)
            {
                float bx = x + 4f + i * 52f;
                if (Hit(WheelTabs + i, bx, 24f, 52f, 48f)) _wheelPage = i;
                Mid(bx + 26f, 48f, PageNumbers[i], UiFont.Bold17, i == _wheelPage ? Night : Mix(Soft, Ink, Glow(WheelTabs + i)));
            }
            x += shown * 52f + 20f;
            if (pages < PageNumbers.Length && IconButton(WheelBtns, x, 24f, 48f, Ico.Plus, Card)) { _m.AddWheelPage(); _wheelPage = pages; _slot = _inHand != null ? -1 : 0; }
            if (pages > 1)
            {
                float rw = ButtonWide("Remove page", false);
                if (Button(WheelBtns + 1, Left + ColA - rw, 24f, rw, 48f, "Remove page", false, -1, Card)) { _m.RemoveWheelPage(_wheelPage); _wheelPage = Math.Max(0, _wheelPage - 1); }
            }

            // the wheel itself, as in the game
            const float cx = Left + ColA * 0.5f, cy = Top + 306f, r = 300f;
            for (int i = 0; i < 8; i++) { _look.Ids[i] = _m.WheelSlot(_wheelPage, i); _look.Names[i] = NameOf(_look.Ids[i]); }
            _look.Page = _wheelPage; _look.Pages = pages; _look.Playing = _m.PlayingEmote; _look.Fur = _m.Fur;
            int over = -1;
            for (int i = 0; i < 8; i++)
            {
                if (_dry)
                {
                    // Pressed by its real shape, not a box.
                    float dx = _x - _s.Dx - cx, dy = _y - _s.Dy - cy, len = MathF.Sqrt(dx * dx + dy * dy);
                    if (_layer == _topLayer && len > r * WheelArt.Inner && len < r && WheelArt.At(dx, dy) == i) { _hot = WheelSlots + i; _hotSlides = false; _hotAt = new UiRect((int)_x - 20, (int)_y - 20, (int)_x + 20, (int)_y + 20); }
                }
                else if (_clicked == WheelSlots + i)
                {
                    if (_inHand != null) { _m.SetWheelSlot(_wheelPage, i, _inHand); _inHand = null; }
                    _slot = i;
                }
                if (Hot(WheelSlots + i)) over = i;
            }
            WheelDraw(cx, cy, r, over);

            // how it opens, and whose stick picks
            const float by = Bottom - 148f;
            _s.Box(Left, by, ColA, 148f, 18f, Card);
            _s.Text(Left + 24f, by + 38f, "Hold to open", UiFont.Bold17, Ink);
            float used = Binds(20, "wheel", Left + 196f, by + 16f, ColA - 220f, true);
            if (used < 58f)
            {
                Hairline(Left + 24f, by + 74f, ColA - 48f);
                ChoiceRow(SettingKeys.WheelHand, Left + 24f, by + 74f, ColA - 48f, "Which stick picks", Hands);
            }
            PickPanel();
        }

        private void WheelDraw(float cx, float cy, float r, int over)
        {
            for (int i = 0; i < 8; i++)
            {
                bool lit = i == _slot && _inHand == null;
                _lift[i] = Turn(WheelSlots + i, lit);
                _warm[i] = Glow(WheelSlots + i);
            }
            WheelArt.Base(_s, cx, cy, r);
            for (int i = 0; i < 8; i++)
            {
                WheelArt.Slot(_s, cx, cy, r, i, _look, _lift[i], _warm[i], out float px, out float py, out float size);
                string id = _look.Ids[i];
                if (id == null) { if (_inHand != null || i == _slot) _s.Icon(Ico.Plus, px, py, 30, 2f, i == _slot && _inHand == null ? Night : Soft); continue; }
                bool moves = over == i || id == _look.Playing;
                if (!Show(9000 + i, id, px, py, size, size, 0.6f, 1.45f, moves, 1f, false, 1.15f)) WheelArt.Name(_s, px, py, r, _look.Names[i], _lift[i] > 0.5f);
            }
            int say = over >= 0 ? over : _inHand != null ? -1 : _slot;
            WheelArt.Middle(_s, cx, cy, r, _inHand != null && over < 0 ? "Pick a slot" : say >= 0 ? _look.Names[say] ?? "Empty" : "", _look, false);
        }
        private readonly float[] _lift = new float[8], _warm = new float[8];

        private static readonly string[] SlotNames = { "Top", "Top right", "Right", "Bottom right", "Bottom", "Bottom left", "Left", "Top left" };

        private void PickPanel()
        {
            const float x = ColBx, w = ColB, pad = 18f, inner = w - pad * 2f, ix = x + pad;
            _s.Box(x, Top, w, Tall, 18f, Card);
            if (_inHand != null)
            {
                // Came here from the emotes with one in hand.
                Show(BigClip, _inHand, x + w * 0.5f, Top + 230f, w - 36f, 330f, 1f, 2.5f, BigMoves(_inHand), 1f, false, 1.05f);
                EmoteInfo e = InfoOf(_inHand);
                if (e.Mine) Dial(x + w * 0.5f, Top + 230f, 118f, e.Seconds, false);
                Mid(x + w * 0.5f, Top + 440f, NameOf(_inHand), UiFont.Bold27, Ink);
                Mid(x + w * 0.5f, Top + 476f, "Press the slot where it goes", UiFont.Thin17, Soft);
                if (Button(WheelBtns + 2, ix + 4f, Bottom - 78f, inner - 8f, 56f, "Never mind", false)) { _inHand = null; _slot = 0; }
                return;
            }
            if (_slot < 0) _slot = 0;
            string now = _m.WheelSlot(_wheelPage, _slot);
            _s.Text(ix + 4f, Top + 32f, SlotNames[_slot], UiFont.Bold20, Ink);
            _s.Text(ix + 4f, Top + 57f, now == null ? "Empty" : UiAssets.Fonts[UiFont.Thin15].Fit(NameOf(now) ?? "Gone", inner - 120f), UiFont.Thin15, Dim);
            if (now != null)
            {
                float cw = ButtonWide("Clear", false);
                if (Button(WheelBtns + 3, x + w - pad - cw, Top + 20f, cw, 46f, "Clear", false)) _m.SetWheelSlot(_wheelPage, _slot, null);
            }
            int got = Choices(PickTabs, ix, Top + 82f, inner, 50f, PickNames, _pick, Well);
            if (got >= 0) { _pick = got; _pickList.At = _pickList.Goal = 0f; }

            const float rowH = 68f, ly = Top + 146f, lh = Bottom - ly - 10f;
            int n = _pick == 0 ? _m.EmoteCount : MoveIds.Length;
            StartScroll(_pickList, x + 8f, ly, w - 16f, lh, n * rowH, true);
            float top = ly - MathF.Round(_pickList.At);
            for (int i = 0; i < n; i++)
            {
                float y = top + i * rowH;
                if (y > ly + lh || y + rowH < ly) continue;
                string id, name;
                bool mine = false;
                float seconds = 0f;
                if (_pick == 0) { EmoteInfo e = _m.EmoteAt(i); id = e.Id; name = e.Name; mine = e.Mine; seconds = e.Seconds; }
                else { id = MoveIds[i]; name = MoveNames[i]; }
                int row = WheelList + _pick * 500 + i;
                bool on = id == now;
                if (Hit(row, x + 10f, y, w - 34f, rowH - 4f)) _m.SetWheelSlot(_wheelPage, _slot, on ? null : id);
                float glow = Glow(row);
                if (on || glow > 0f) _s.Box(x + 10f, y, w - 34f, rowH - 4f, 13f, on ? CardOn : Fade(0xFF1C1C1C, glow));
                if (mine) Dial(x + 46f, y + 32f, 25f, seconds, on);
                else Show(_pick * 500 + 2000 + i, id, x + 48f, y + 32f, 66f, 56f, 0.4f, 0.75f, Hot(row), 1f, false, 1.1f);
                _s.Text(x + 90f, y + 32f, UiAssets.Fonts[UiFont.Bold17].Fit(name, w - 170f), UiFont.Bold17, on ? Ink : Mix(0xFFD6D6D6, Ink, glow));
                if (on) { _s.Disc(x + w - 50f, y + 32f, 14f, White); _s.Icon(Ico.Check, x + w - 50f, y + 32f, 18, 2.6f, Night); }
            }
            EndScroll(_pickList, Bars + 2, x + w - 13f, ly, lh - 4f);
        }

        // ------------------------------------------------------------------ getting hit

        private static readonly string[] Thens = { "Go limp", "Go stiff", "Stay up" }, ThenSays = { "You drop when it lands", "You fly like a statue", "Private rooms only" }, ThenPics = { "limp", "mannequin", "float" };
        private static readonly float[] Marks = { 0f, 10f, 1000f, 100000f, 1000000f };
        private static readonly string[] MarkNames = { "none", "10 m", "1 km", "100 km", "1000 km" };

        private void HitsPage()
        {
            Header("Getting hit");
            const float x = Left, w = ColA, ix = x + 24f, iw = w - 48f;
            bool can = _m.PunchPossible, on = can && _m.Bool(SettingKeys.Punch);

            _s.Box(x, Top, w, 344f, 18f, Card);
            _asleep = !can;
            if (Toggle(Key(SettingKeys.Punch), ix, Top + 8f, iw, "Punches send you flying", can ? "When another player hits you with a fast hand" : "Not in this version of the game", on)) { _m.Set(SettingKeys.Punch, !on); _m.SettingsDone(); }
            _asleep = !on;
            float was = _s.Alpha;
            _s.Alpha = was * (0.35f + 0.65f * Turn(Key(SettingKeys.PunchFar, 3), on));
            float far = _m.Number(SettingKeys.PunchFar);
            _s.Text(ix, Top + 126f, Says(SettingKeys.PunchFar, far), UiFont.Bold44, Ink);
            _s.Text(ix, Top + 166f, "how far a good punch sends you", UiFont.Thin17, Dim);
            Slider(SettingKeys.PunchFar, far, ix, Top + 212f, iw);
            SettingRange r = _m.Range(SettingKeys.PunchFar);
            float span = iw - 60f - 30f;
            for (int i = 0; i < Marks.Length; i++)
            {
                float mx = ix + 15f + ToT(ref r, Marks[i]) * span, half = W(MarkNames[i], UiFont.Thin15) * 0.5f;
                Mid(Math.Max(ix + half, Math.Min(ix + iw - 60f - half, mx)), Top + 246f, MarkNames[i], UiFont.Thin15, Dim);
            }
            _s.Alpha = was; _asleep = false;
            Hairline(ix, Top + 268f, iw);
            _asleep = !can; if (!can) _s.Alpha = was * 0.42f;
            _s.Text(ix, Top + 306f, "Switch it with", UiFont.Bold17, Ink);
            Binds(21, "punch", ix + 172f, Top + 284f, iw - 172f, true);
            _s.Alpha = was;

            _asleep = !on;
            _s.Alpha = was * (0.42f + 0.58f * Turn(Key(SettingKeys.PunchFar, 3), on));
            const float hy = Top + 344f;
            _s.Text(x + 4f, hy + 30f, "What it does to you", UiFont.Bold17, Dim);
            float cw = (w - 28f) / 3f, ch = Bottom - hy - 52f;
            int at = _m.Choice(SettingKeys.PunchThen);
            for (int i = 0; i < 3; i++)
            {
                float cx = x + i * (cw + 14f);
                if (ArtCard(Key(SettingKeys.PunchThen) + i, cx, hy + 52f, cw, ch, Thens[i], ThenSays[i], i == at, out uint ink)) { _m.SetChoice(SettingKeys.PunchThen, i); _m.SettingsDone(); }
                Show(700 + i, ThenPics[i], cx + cw * 0.5f, hy + 52f + (ch - 76f) * 0.5f, cw - 44f, ch - 130f, 1f, 2f, on && Hot(Key(SettingKeys.PunchThen) + i), i == at ? 1f : 0.72f, false, 1.15f);
            }
            _s.Alpha = was; _asleep = false;

            const float bx = ColBx, bw = ColB, bi = bx + 22f, bn = bw - 44f;
            float used = Binds(22, "tagged", bi, 0f, bn, false);
            _s.Box(bx, Top, bw, 144f + used, 18f, Card);
            ToggleKey(SettingKeys.Tagged, bi, Top + 8f, bn, "Drop dead when tagged");
            Hairline(bi, Top + 82f, bn);
            _s.Text(bi, Top + 106f, "Switch it with", UiFont.Bold17, Ink);
            Binds(22, "tagged", bi, Top + 124f, bn, true);
            float oy = Top + 144f + used;
            _s.Text(bx + 4f, oy + 30f, "Other players", UiFont.Bold17, Dim);
            _s.Box(bx, oy + 52f, bw, RowH * 2f + 16f, 18f, Card);
            ToggleKey(SettingKeys.Push, bi, oy + 60f, bn, "Can push you", "while you lie there");
            Hairline(bi, oy + 60f + RowH, bn);
            ToggleKey(SettingKeys.Carry, bi, oy + 60f + RowH, bn, "Can carry you", "with their grip");
        }

        // ------------------------------------------------------------------ big choices with a picture

        /// <summary>A big card to choose: lighter with a check when it is the chosen one. What is on it comes after, in the colour it gives.</summary>
        private bool ArtCard(int id, float x, float y, float w, float h, string name, string note, bool on, out uint ink)
        {
            bool click = Hit(id, x, y, w, h) && !on;
            float t = Turn(id ^ 0x10000000, on), glow = on ? 0f : Glow(id), in_ = on ? 0f : Press(id) * 2.5f;
            _s.Box(x + in_, y + in_, w - in_ * 2f, h - in_ * 2f, 20f, Mix(Mix(Card, CardHot, glow), CardOn, t));
            ink = Mix(Mix(0xFFA8A8A8, 0xFFDCDCDC, glow), White, t);
            _s.Text(x + 22f, y + h - 56f, name, UiFont.Bold20, ink);
            _s.Text(x + 22f, y + h - 29f, note, UiFont.Thin15, Mix(ink, 0xFF000000, 0.06f));
            if (t > 0f) { _s.Disc(x + w - 36f, y + h - 42f, 18f, Fade(White, t)); _s.Icon(Ico.Check, x + w - 36f, y + h - 42f, 24, 2.8f, Fade(Night, t)); }
            return click;
        }

        // ------------------------------------------------------------------ while you are down

        private static readonly string[] ViewSays = { "You stand and watch", "See-through, on your feet", "See-through, with the sticks", "You go along with it" };

        private void BodyPage()
        {
            Header("While you are down");
            const float gap = 16f, w = (Wide - gap * 3f) / 4f, row = 98f, h = Tall - 52f - row * 3f - 16f;
            int at = _m.Choice(SettingKeys.LimpView), id = Key(SettingKeys.LimpView);
            for (int i = 0; i < 4; i++)
            {
                float x = Left + i * (w + gap);
                if (ArtCard(id + i, x, Top, w, h, Views[i], ViewSays[i], i == at, out uint ink)) { _m.SetChoice(SettingKeys.LimpView, i); _m.SettingsDone(); }
                ViewArt(i, x + w * 0.5f, Top + (h - 78f) * 0.5f, ink, i == at);
            }
            const float cy = Top + h + 52f, inner = 510f, lx = Left + 24f, rx = Right - 24f - inner, first = cy + 13f;
            _s.Text(Left + 4f, Top + h + 30f, "Your body", UiFont.Bold17, Dim);
            _s.Box(Left, cy, Wide, row * 3f + 16f, 18f, Card);
            SlideRow(SettingKeys.LimpGravity, lx, first, inner, "Gravity");
            SlideRow(SettingKeys.LimpBounce, lx, first + row, inner, "Bounce");
            SlideRow(SettingKeys.LimpGrip, lx, first + row * 2f, inner, "Grip on the ground");
            SlideRow(SettingKeys.LimpTumble, rx, first, inner, "Tumble");
            SlideRow(SettingKeys.LimpUpAfter, rx, first + row, inner, "Get up by yourself");
            if (at == 2) SlideRow(SettingKeys.FlySpeed, rx, first + row * 2f, inner, "Flying speed");
        }

        // You and your fallen body, made of the monkey's own pictures. Solid = what everyone sees, faint = you, seen by nobody else.
        private void ViewArt(int kind, float cx, float cy, uint ink, bool on)
        {
            float solid = on ? 1f : 0.72f, ghost = on ? 0.5f : 0.42f;
            uint soft = Fade(ink, 0.6f), line = Fade(ink, 0.22f);
            float ground = cy + 66f;
            if (kind != 3) _s.Line(cx - 108f, ground + 1f, cx + 108f, ground + 1f, 2.4f, line);
            switch (kind)
            {
                case 0: One(UiClip.First, cx - 58f, ground, solid, ink); One(UiClip.Last, cx + 60f, ground, solid, ink); break;
                case 1:
                    One(UiClip.Last, cx + 60f, ground, solid, ink); One(UiClip.First, cx - 58f, ground, ghost, ink);
                    _s.Icon(Ico.Across, cx - 58f, ground + 28f, 48, 2.4f, soft);
                    break;
                case 2:
                    One(UiClip.Last, cx, ground, solid, ink); One(UiClip.First, cx - 6f, ground - 88f, ghost, ink);
                    _s.Icon(Ico.UpDown, cx + 84f, ground - 136f, 48, 2.4f, soft);
                    break;
                default:
                    // The way it flies, dot by dot, and your eyes that go with it.
                    for (int i = 0; i < 9; i++) { float t = i / 11f; _s.Disc(cx - 112f + 130f * t, cy + 92f - 150f * t * (1.5f - t), 2.4f + 0.14f * i, Fade(ink, 0.16f + 0.06f * i)); }
                    One(UiClip.Last, cx + 34f, cy + 58f, solid, ink);
                    _s.Icon(Ico.Eye, cx + 34f, cy - 84f, 56, 2.4f, soft);
                    break;
            }
        }

        // The monkey as it stands or as it lies in the end, its feet at this height.
        private void One(int frame, float cx, float ground, float solid, uint ink)
        {
            const float k = 1.22f;
            UiClip c = UiClips.Find("limp");
            if (c == null) { _s.Icon(frame == UiClip.First ? Ico.Person : Ico.Lying, cx, ground - 50f, 96, 2.4f, Fade(ink, solid)); return; }
            if (_dry) return;
            if (!UiClips.Ready(c, false, out bool asked)) { if (asked) _screen.Wake(); return; }
            float middle = frame == UiClip.First ? 81f : 101f, floor = frame == UiClip.First ? 147f : 156f;
            _s.Pic(c, frame, MathF.Round(cx - middle * k), MathF.Round(ground - floor * k), c.Size * k, _m.Fur, solid);
        }

        // ------------------------------------------------------------------ settings

        private static readonly string[] Wheres = { "Above my hand", "Floating" }, WhereSays = { "Follows your left hand", "Grab it by its bar" };
        private static readonly string[] Presses = { "Touch", "Laser" }, PressSays = { "Poke it with your finger", "Point and pull the trigger" };
        private static readonly string[] MenuMoves = { "Comes with me", "Stays there" };

        private void SettingsPage()
        {
            Header("Settings");
            const float gap = 14f, w = 272f, h = (Tall - 24f - 24f - 28f) * 0.5f, second = Top + h + 52f;
            _s.Text(Left + 4f, Top + 8f, "Where it is", UiFont.Bold17, Dim);
            _s.Text(Left + 4f, second + 8f, "How you press it", UiFont.Bold17, Dim);
            int where = _m.Choice(SettingKeys.MenuWhere), press = _m.Choice(SettingKeys.MenuPress);
            for (int i = 0; i < 2; i++)
            {
                float x = Left + i * (w + gap);
                if (ArtCard(Key(SettingKeys.MenuWhere) + i, x, Top + 28f, w, h - 4f, Wheres[i], WhereSays[i], where == i, out uint ink)) { _m.SetChoice(SettingKeys.MenuWhere, i); _m.SettingsDone(); }
                MenuArt(i, x + w * 0.5f, Top + 28f, ink);
                if (ArtCard(Key(SettingKeys.MenuPress) + i, x, second + 28f, w, h - 4f, Presses[i], PressSays[i], press == i, out ink)) { _m.SetChoice(SettingKeys.MenuPress, i); _m.SettingsDone(); }
                MenuArt(2 + i, x + w * 0.5f, second + 28f, ink);
            }

            const float rx = Left + 2f * w + gap + 28f, rw = Right - rx, ix = rx + 24f, iw = rw - 48f;
            bool floats = where == 1, laser = press == 1;
            _s.Text(rx + 4f, Top + 8f, "Size and place", UiFont.Bold17, Dim);
            float y = Top + 28f, box = SlideH + 10f + (floats ? RowH * 2f : 0f) + (laser ? RowH : 0f);
            _s.Box(rx, y, rw, box, 18f, Card);
            y += 4f;
            SlideRow(SettingKeys.MenuSize, ix, y, iw, "Size"); y += SlideH;
            if (floats) { Hairline(ix, y, iw); ChoiceRow(SettingKeys.MenuMove, ix, y, iw, "When you move", MenuMoves); y += RowH; }
            if (laser) { Hairline(ix, y, iw); StepRow(SettingKeys.MenuTilt, ix, y, iw, "Laser angle", "if the beam is not where you point"); y += RowH; }
            if (floats)
            {
                Hairline(ix, y, iw);
                _s.Text(ix, y + RowH * 0.5f, "Lost it?", UiFont.Bold17, Ink);
                float bw = ButtonWide("Put it in front of me", false);
                if (Button(StudioBtns - 1, ix + iw - bw, y + 12f, bw, 50f, "Put it in front of me", false)) _m.PutInFront();
                y += RowH;
            }
            y = Top + 28f + box + 24f;
            _s.Text(rx + 4f, y + 8f, "Opening it", UiFont.Bold17, Dim);
            y += 28f;
            float used = Binds(23, "menu", ix, 0f, iw, false);
            _s.Box(rx, y, rw, used + 66f + SlideH + 8f, 18f, Card);
            _s.Text(ix, y + 28f, "Binds", UiFont.Bold17, Ink);
            Binds(23, "menu", ix, y + 48f, iw, true);
            y += used + 66f;
            Hairline(ix, y, iw);
            SlideRow(SettingKeys.HoldFor, ix, y + 4f, iw, "Hold buttons for");
        }

        // The same four pictures as on Slopalytics' page, in its 280 x 200 grid.
        private void MenuArt(int kind, float cx, float top, uint c)
        {
            float x = cx - 140f, y = top + 40f;
            uint soft = Fade(c, 0.16f), mid = Fade(c, 0.32f);
            _s.Box(x + 66f, y + 34f, 148f, 86f, 12f, soft);
            _s.Ring(x + 64.8f, y + 32.8f, 150.4f, 88.4f, 13f, 2.4f, c);
            for (int i = 0; i < 3; i++) _s.Line(x + 84f, y + 54f + i * 16f, x + 106f, y + 54f + i * 16f, 2.4f, c);
            _s.Box(x + 124f, y + 52f, 72f, 20f, 5f, mid);
            _s.Box(x + 124f, y + 82f, 32f, 20f, 5f, mid);
            switch (kind)
            {
                case 0: _s.Icon(Ico.Hand, x + 140f, y + 160f, 50, 2.5f, c); break;
                case 1:
                    _s.Line(x + 112f, y + 140f, x + 168f, y + 140f, 7f, c);
                    _s.Arc(x + 197f, y + 109f, 30f, 0.1f, 1.45f, 6f, c);
                    break;
                case 2: _s.Box(x + 164f, y + 82f, 32f, 20f, 5f, c); _s.Icon(Ico.Point, x + 194f, y + 118f, 56, 2.5f, c); break;
                default:
                    _s.Box(x + 164f, y + 82f, 32f, 20f, 5f, Fade(c, 0.5f));
                    _s.Line(x + 181f, y + 93f, x + 246f, y + 158f, 3.6f, c);
                    _s.Disc(x + 180f, y + 92f, 7f, c);
                    break;
            }
        }
    }
}
