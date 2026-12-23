// The controls. Every move has any number of binds, and every bind is one or more buttons or keys held together,
// from the controllers, the keyboard and the mouse, mixed as you like.
//
// In the config file a move's binds look like this:   RightA+RightB ; F3 ; LeftCtrl+G

using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.InputSystem;

namespace MonkeyRagdoll
{
    public sealed partial class Plugin
    {
        private enum Act { Limp, Mannequin, Flip, Spaz, WhenTagged, Menu, Punch, Wheel, Handstand, LookBody, HeadSpin, Spin }
        private const int Acts = 12;
        private static readonly string[] ActIds = { "limp", "mannequin", "backflip", "spaz", "tagged", "menu", "punch", "wheel", "handstand", "lookbody", "headspin", "spin" };
        private static readonly string[] ActNames = { "Go limp", "Mannequin", "Backflip", "Spaz", "Drop dead when tagged", "This menu", "Punches send you flying", "Emote wheel", "Handstand", "Body follows your look", "Head spin", "Spin" };

        // Every input has a number: 0-7 controllers, 8-10 mouse, 16 and up the keyboard's keys.
        private const int Keys = 16, Inputs = Keys + 256;
        private static readonly string[] PadNames = { "RightA", "RightB", "LeftX", "LeftY", "LeftGrip", "RightGrip", "LeftTrigger", "RightTrigger", "Mouse3", "Mouse4", "Mouse5" };
        private static readonly string[] PadShown = { "Right A", "Right B", "Left X", "Left Y", "Left grip", "Right grip", "Left trigger", "Right trigger", "Middle mouse", "Mouse 4", "Mouse 5" };

        private sealed class Combo
        {
            public int[] Parts;
            public float HeldFor;
            public bool All;            // all of it is held right now
            public bool Pads;           // has a controller button in it: must be held a moment
            public string Says;         // in words, made when the menu first asks
        }

        private readonly ConfigEntry<string>[] _bindText = new ConfigEntry<string>[Acts];
        private readonly List<Combo>[] _binds = new List<Combo>[Acts];
        private readonly bool[] _fire = new bool[Acts], _ask = new bool[Acts];      // _ask: pressed in the menu
        private readonly bool[] _used = new bool[Inputs];                           // already did something: must be let go first
        private readonly List<int> _watchedInputs = new List<int>();
        private readonly List<int> _keyboard = new List<int>();
        private ConfigEntry<float> _hold;
        private HashSet<int> _fakeDown;                                             // self-test only

        // ---- setting a new bind
        private int _recording = -1;
        private readonly List<int> _recorded = new List<int>();
        private float _recordUntil;
        private bool _recordClean;
        private string _bindNote = "";

        private void SetUpBinds()
        {
            _hold = Config.Bind("Controls", "HoldSeconds", 0.2f, "How long controller buttons must be held. Keyboard keys work at once.");
            // Up to 0.5.1 there was one set of buttons and one key: whatever was set there carries over.
            ConfigEntry<string> oldButtons = Config.Bind("Controls", "Buttons", "A+B", ""), oldKey = Config.Bind("Controls", "Key", "F3", "");
            string limp = "";
            string[] old = { "A", "B", "X", "Y", "LGRIP", "RGRIP", "LTRIGGER", "RTRIGGER" };
            foreach (string part in (oldButtons.Value ?? "").Split(new[] { '+', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int i = Array.IndexOf(old, part.Trim().ToUpperInvariant());
                if (i >= 0) limp += (limp.Length > 0 ? "+" : "") + PadNames[i];
            }
            string key = (oldKey.Value ?? "").Trim();
            if (key.Length > 0 && !key.Equals("None", StringComparison.OrdinalIgnoreCase)) limp += (limp.Length > 0 ? " ; " : "") + key;
            Config.Remove(oldButtons.Definition); Config.Remove(oldKey.Definition);

            string[] names = { "GoLimp", "Mannequin", "Backflip", "Spaz", "DropDeadWhenTaggedSwitch", "Menu", "PunchSwitch", "EmoteWheel", "Handstand", "BodyFollowsLook", "HeadSpin", "Spin" };
            string[] first = { limp, "RightB+RightTrigger ; F4", "RightA+RightTrigger ; F5", "F6", "", "RightA+LeftX ; F2", "", "LeftY ; F7", "", "", "", "" };       // X+Y opens the Slopalytics panel: left alone
            for (int a = 0; a < Acts; a++)
            {
                int act = a;
                _bindText[a] = Config.Bind("Binds", names[a], first[a], a > 0 ? "" : "Any number of binds, split by ; and each one or more of these joined with +: " + string.Join(" ", PadNames) + " and any keyboard key (F1, G, LeftCtrl, Digit1 ...). Easier in the menu (F2).");
                _binds[a] = Parse(_bindText[a].Value, true);
                _bindText[a].SettingChanged += (s, e) => { _binds[act] = Parse(_bindText[act].Value, true); Rewatch(); };
            }
            // Up to 0.7 the menu only opened on the monitor: the headset buttons are added once.
            ConfigEntry<int> seen = Config.Bind("Controls", "BindsVersion", 0, "Written by the mod.");
            if (seen.Value < 8)
            {
                seen.Value = 8;
                Combo open = Made(new List<int> { 0, 2 });
                bool taken = false;
                foreach (List<Combo> have in _binds) foreach (Combo c in have) taken |= Same(c.Parts, open.Parts);
                if (!taken) { _binds[(int)Act.Menu].Insert(0, open); _bindText[(int)Act.Menu].Value = Written(_binds[(int)Act.Menu]); }
            }
            Rewatch();
        }

        /// <summary>Is a bind of this move held down right now (after its hold time)? For things that last as long as you hold.</summary>
        private bool Holding(Act act)
        {
            if (_recording >= 0) return false;
            foreach (Combo b in _binds[(int)act])
            {
                bool all = true;
                for (int i = 0; i < b.Parts.Length && all; i++) all = IsDown(b.Parts[i]);
                if (all) return true;
            }
            return false;
        }

        private List<Combo> Parse(string text, bool warn)
        {
            List<Combo> list = new List<Combo>();
            foreach (string one in (text ?? "").Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                List<int> parts = new List<int>();
                bool good = true;
                foreach (string raw in one.Split(new[] { '+' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string name = raw.Trim();
                    if (name.Length == 0) continue;
                    int at = Array.FindIndex(PadNames, n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
                    if (at < 0 && !char.IsDigit(name[0]) && Enum.TryParse(name, true, out Key k) && k != Key.None && (int)k < 256) at = Keys + (int)k;
                    if (at < 0) { good = false; if (warn) Logger.LogWarning("Binds: '" + name + "' is not a button or key."); break; }
                    if (!parts.Contains(at)) parts.Add(at);
                }
                if (good && parts.Count > 0) list.Add(Made(parts));
            }
            return list;
        }

        private static Combo Made(List<int> parts)
        {
            parts.Sort();
            return new Combo { Parts = parts.ToArray(), Pads = parts[0] < 8 };
        }

        private static string Written(List<Combo> binds)
        {
            string s = "";
            foreach (Combo b in binds)
            {
                if (s.Length > 0) s += " ; ";
                for (int i = 0; i < b.Parts.Length; i++) s += (i > 0 ? "+" : "") + (b.Parts[i] < Keys ? PadNames[b.Parts[i]] : ((Key)(b.Parts[i] - Keys)).ToString());
            }
            return s;
        }

        private static string Shown(int input)
        {
            if (input < Keys) return PadShown[input];
            string n = ((Key)(input - Keys)).ToString();
            if (n == "Backquote") return "`";
            if (n.StartsWith("Digit", StringComparison.Ordinal)) return n.Substring(5);
            string s = "";
            for (int i = 0; i < n.Length; i++) s += (i > 0 && char.IsUpper(n[i]) && !char.IsUpper(n[i - 1]) ? " " : "") + n[i];
            return s;
        }

        private static string Shown(IList<int> parts)
        {
            string s = "";
            for (int i = 0; i < parts.Count; i++) s += (i > 0 ? " + " : "") + Shown(parts[i]);
            return s;
        }

        private void Rewatch()
        {
            _watchedInputs.Clear();
            for (int a = 0; a < Acts; a++)
                if (_binds[a] != null) foreach (Combo b in _binds[a]) foreach (int i in b.Parts) if (!_watchedInputs.Contains(i)) _watchedInputs.Add(i);
        }

        private bool IsDown(int input)
        {
            if (_fakeDown != null) return _fakeDown.Contains(input);
            if (input < 8)
            {
                ControllerInputPoller p = ControllerInputPoller.instance;
                if (p == null) return false;
                switch (input)
                {
                    case 0: return p.rightControllerPrimaryButton;
                    case 1: return p.rightControllerSecondaryButton;
                    case 2: return p.leftControllerPrimaryButton;
                    case 3: return p.leftControllerSecondaryButton;
                    case 4: return p.leftControllerGripFloat > 0.7f;
                    case 5: return p.rightControllerGripFloat > 0.7f;
                    case 6: return p.leftControllerIndexFloat > 0.7f;
                    default: return p.rightControllerIndexFloat > 0.7f;
                }
            }
            if (!Application.isFocused) return false;                           // typing in another window is not for the game
            if (input < Keys)
            {
                Mouse m = Mouse.current;
                if (m == null) return false;
                return input == 8 ? m.middleButton.isPressed : input == 9 ? m.backButton.isPressed : input == 10 && m.forwardButton.isPressed;
            }
            Keyboard kb = Keyboard.current;
            if (kb == null) return false;
            var key = kb[(Key)(input - Keys)];
            return key != null && (key.isPressed || key.wasPressedThisFrame);
        }

        // Fills _fire: what was asked for this frame. The bind with the most buttons wins, so A+B and A+B+grip can both be set.
        private void ReadBinds(float dt)
        {
            for (int a = 0; a < Acts; a++) { _fire[a] = _ask[a]; _ask[a] = false; _byPads[a] = false; }
            if (_recording >= 0) { Record(); return; }
            // The trigger that presses the menu presses nothing else, also not when you point away before letting go.
            if (MenuOpen && _menuView.Place != MenuPlace.Monitor && MenuView.OnMenu) for (int i = 6; i < 8; i++) if (IsDown(i)) _used[i] = true;
            for (int i = 0; i < _watchedInputs.Count; i++) if (_used[_watchedInputs[i]] && !IsDown(_watchedInputs[i])) _used[_watchedInputs[i]] = false;
            for (int a = 0; a < Acts; a++)
                for (int n = 0; n < _binds[a].Count; n++)
                {
                    Combo b = _binds[a][n];
                    b.All = true;
                    for (int i = 0; i < b.Parts.Length && b.All; i++) b.All = !_used[b.Parts[i]] && IsDown(b.Parts[i]);
                    b.HeldFor = b.All ? b.HeldFor + dt : 0f;
                }
            for (int a = 0; a < Acts; a++)
                for (int n = 0; n < _binds[a].Count; n++)
                {
                    Combo b = _binds[a][n];
                    if (!b.All || (b.Pads && b.HeldFor < _hold.Value) || Outdone(b)) continue;
                    _fire[a] = true; _byPads[a] = b.Pads;
                    foreach (int i in b.Parts) _used[i] = true;
                    foreach (List<Combo> rest in _binds) foreach (Combo r in rest) foreach (int i in b.Parts) if (Array.IndexOf(r.Parts, i) >= 0) { r.All = false; break; }
                }
        }

        // A longer bind with all of this one's buttons in it is held too: that one is meant.
        private bool Outdone(Combo b)
        {
            for (int a = 0; a < Acts; a++)
                for (int n = 0; n < _binds[a].Count; n++)
                {
                    Combo o = _binds[a][n];
                    if (!o.All || o.Parts.Length <= b.Parts.Length) continue;
                    bool inside = true;
                    for (int i = 0; i < b.Parts.Length && inside; i++) inside = Array.IndexOf(o.Parts, b.Parts[i]) >= 0;
                    if (inside) return true;
                }
            return false;
        }

        // ------------------------------------------------------------------ setting a new bind (from the menu)

        private void StartRecording(int act)
        {
            _recording = act; _recorded.Clear(); _recordClean = false; _bindNote = "";
            _recordUntil = Time.realtimeSinceStartup + 20f;
            if (_keyboard.Count == 0 && Keyboard.current != null)
                foreach (Key k in Enum.GetValues(typeof(Key)))
                {
                    if (k == Key.None || (int)k >= 256 || _keyboard.Contains(Keys + (int)k)) continue;
                    try { if (Keyboard.current[k] != null) _keyboard.Add(Keys + (int)k); } catch { }
                }
        }

        // Everything held together goes in; letting go of all of it sets the bind.
        private void Record()
        {
            int escape = Keys + (int)Key.Escape;
            if (IsDown(escape) || Time.realtimeSinceStartup > _recordUntil) { _recording = -1; _used[escape] = true; return; }
            bool any = false;
            for (int n = 0; n < 11 + _keyboard.Count; n++)
            {
                int i = n < 11 ? n : _keyboard[n - 11];
                if (!IsDown(i)) continue;
                any = true;
                if (_recordClean && _recorded.Count < 5 && !_recorded.Contains(i)) _recorded.Add(i);
            }
            if (!_recordClean) { _recordClean = !any; return; }                 // whatever was still held when you clicked does not count
            if (any || _recorded.Count == 0) return;
            int act = _recording;
            _recording = -1;
            // The laser's own trigger, pulled alone, means "stop": as a bind it would go off with every press on the menu.
            if (_recorded.Count == 1 && (_recorded[0] == 6 || _recorded[0] == 7)) { _bindNote = "A trigger alone presses the menu. Hold it together with another button."; return; }
            AddBind(act, new List<int>(_recorded));
        }

        private void AddBind(int act, List<int> parts)
        {
            Combo made = Made(parts);
            string said = Shown(made.Parts);
            if (act != (int)Act.Menu && _binds[(int)Act.Menu].Count == 1 && Same(_binds[(int)Act.Menu][0].Parts, made.Parts))
            { _bindNote = said + " is the only bind that opens the menu. Give the menu another one first."; return; }
            // One bind does one thing: taken away from the move that had it.
            for (int a = 0; a < Acts; a++)
            {
                int gone = _binds[a].RemoveAll(b => Same(b.Parts, made.Parts));
                if (gone > 0 && a != act) { _bindNote = said + " was on \"" + ActNames[a] + "\", now it is on \"" + ActNames[act] + "\"."; _bindText[a].Value = Written(_binds[a]); }
            }
            _binds[act].Add(made);
            _bindText[act].Value = Written(_binds[act]);
        }

        private void RemoveBind(int act, int index)
        {
            if (index < 0 || index >= _binds[act].Count) return;
            if (act == (int)Act.Menu && _binds[act].Count == 1) { _bindNote = "The menu keeps one bind, or you could not open it again."; return; }
            _binds[act].RemoveAt(index);
            _bindNote = "";
            _bindText[act].Value = Written(_binds[act]);
        }

        private static bool Same(int[] a, int[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }
    }
}
