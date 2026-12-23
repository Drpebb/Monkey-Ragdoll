// The menu: opens the page in the headset or on the monitor, and connects every switch, slider and button on it to the mod.
//
// The page itself (Ui/) draws plain pixels and knows nothing of the game; the view (Vr/) hangs it up and sends it your finger,
// laser or mouse. Both only see the mod through IMenuModel below.

using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx.Configuration;
using UnityEngine;

namespace MonkeyRagdoll
{
    public sealed partial class Plugin
    {
        internal const string ModVersion = "0.8.0";

        internal enum MenuSpot { AboveHand, Floating }
        internal enum MenuPresses { Touch, Laser }
        private ConfigEntry<MenuSpot> _menuWhere;
        private ConfigEntry<MenuPresses> _menuPress;
        private ConfigEntry<bool> _menuStays;
        private ConfigEntry<float> _menuHandSize, _menuFloatSize, _menuTilt;
        private ConfigEntry<string> _menuAt;

        private MenuPage _menuPage;
        private MenuView _menuView;
        private MenuDoes _menuDoes;
        private PlayerBody _body;
        private bool _menuBroken, _menuSaid;
        private readonly bool[] _byPads = new bool[Acts];            // this move was asked for with a controller, not the keyboard

        private bool MenuOpen { get { return _menuView != null && _menuView.Open; } }

        private void SetUpMenu()
        {
            // Out of the box as in Slopalytics: above your left hand, pressed with your finger.
            _menuWhere = Config.Bind("Menu", "Where", MenuSpot.AboveHand, "Where the menu opens in the headset: AboveHand or Floating.");
            _menuPress = Config.Bind("Menu", "Press", MenuPresses.Touch, "Touch: with your fingertip. Laser: point and pull the trigger (touching works too).");
            _menuStays = Config.Bind("Menu", "Stays", false, "A floating menu stays where it is when you move. Off: it comes with you.");
            _menuHandSize = Config.Bind("Menu", "HandSize", 1f, "How big the menu above your hand is (0.5 to 2.5).");
            _menuFloatSize = Config.Bind("Menu", "FloatingSize", 1.4f, "How big the floating menu is (0.5 to 2.5).");
            _menuTilt = Config.Bind("Menu", "LaserAngle", 0f, "Tips the laser up (+) or down (-), in degrees.");
            _menuAt = Config.Bind("Menu", "FloatingAt", "", "Where you put the floating menu last. Written by the mod.");
            _body = new PlayerBody(Logger, () => HandsBusy);
            UiSurface.Say = s => Logger.LogWarning(s);
            MenuReady();                                                // made while the game loads: later it would cost a frame or two in the headset
        }

        /// <summary>Makes the page and the view the first time the menu opens.</summary>
        private bool MenuReady()
        {
            if (_menuView != null) return true;
            if (_menuBroken) return false;
            try
            {
                _menuDoes = new MenuDoes(this);
                _menuPage = new MenuPage(_menuDoes);
                _menuView = new MenuView(new Gate { Page = _menuPage, Me = this }, _body);
                MenuSettings s = _menuView.Settings;
                s.Spot = ReadSpot(_menuAt.Value);
                s.Changed = () =>
                {
                    _menuFloatSize.Value = s.SpotSize;
                    if (s.Spot.HasValue) _menuAt.Value = string.Format(CultureInfo.InvariantCulture, "{0:0.###} {1:0.###} {2:0.###}", s.Spot.Value.x, s.Spot.Value.y, s.Spot.Value.z);
                };
                MenuLikes();
                return true;
            }
            catch (Exception ex)
            {
                _menuBroken = true;
                Logger.LogError("The menu could not be made: " + ex);
                return false;
            }
        }

        private void MenuLikes()
        {
            MenuSettings s = _menuView.Settings;
            s.Floating = _menuWhere.Value == MenuSpot.Floating;
            s.Laser = _menuPress.Value == MenuPresses.Laser;
            s.Stays = _menuStays.Value;
            s.HandSize = Mathf.Clamp(_menuHandSize.Value, 0.5f, 2.5f);
            s.SpotSize = Mathf.Clamp(_menuFloatSize.Value, 0.5f, 2.5f);
            s.Tilt = Mathf.Clamp(_menuTilt.Value, -45f, 45f);
        }

        private static Vector3? ReadSpot(string text)
        {
            string[] p = (text ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (p.Length != 3) return null;
            float[] v = new float[3];
            for (int i = 0; i < 3; i++) if (!float.TryParse(p[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i]) || float.IsNaN(v[i]) || Mathf.Abs(v[i]) > 20f) return null;
            return new Vector3(v[0], v[1], v[2]);
        }

        private MenuPlace InGame() { return _menuWhere.Value == MenuSpot.Floating ? MenuPlace.Floating : MenuPlace.Hand; }

        /// <summary>The bind was pressed. On the controllers it opens in the headset, on the keyboard on the monitor.</summary>
        private void SwitchMenu(bool headset)
        {
            if (!MenuReady()) return;
            MenuPlace to = headset ? InGame() : MenuPlace.Monitor;
            if (_menuView.Open && _menuView.Place == to)
            {
                if (to == MenuPlace.Floating && !_menuView.InSight) _menuView.PutInFront();          // it hangs somewhere behind you
                else HideMenu();
                return;
            }
            ShowMenu(to);
        }

        private void ShowMenu(MenuPlace where)
        {
            if (!MenuReady()) return;
            MenuLikes();
            _recording = -1; _bindNote = "";
            _menuView.Show(where);
        }

        private void HideMenu()
        {
            _recording = -1; _bindNote = "";
            if (!MenuOpen) return;
            _menuView.Hide();
            MenuView.OnMenu = MenuView.StickBusy = false;
            SaveSettings();
        }

        private void MenuTick(float dt)
        {
            if (_fire[(int)Act.Menu]) SwitchMenu(_byPads[(int)Act.Menu]);
            _body.Watch();                                              // learns once where your fingertip sits, while the monkey's hands are at yours
            if (!MenuOpen) { SticksTaken = false; return; }
            try
            {
                _menuView.Tick();
                if (!MenuOpen) { _recording = -1; SaveSettings(); }                     // it closed itself
                SticksTaken = MenuOpen && _menuView.Place != MenuPlace.Monitor && (MenuView.OnMenu || MenuView.StickBusy);
            }
            catch (Exception ex)
            {
                if (!_menuSaid) Logger.LogError("The menu closed itself: " + ex);
                _menuSaid = true;
                HideMenu();
            }
        }

        private void EndMenu()
        {
            HideMenu();
            _menuView?.Destroy(); _menuPage?.Destroy();
            _menuView = null; _menuPage = null;
        }

        // A slider sets its value many times a second: the file is written once, when it is let go.
        private void HoldSettings() { Config.SaveOnConfigSet = false; }
        private void SaveSettings()
        {
            if (Config.SaveOnConfigSet) return;
            Config.SaveOnConfigSet = true;
            try { Config.Save(); } catch (Exception ex) { Logger.LogWarning("The settings could not be saved: " + ex.Message); }
        }

        /// <summary>While a new bind is being pressed, the laser's trigger belongs to the bind and not to the menu.</summary>
        private sealed class Gate : IPage
        {
            internal IPage Page; internal Plugin Me;
            private bool _shut;
            public int Width { get { return Page.Width; } }
            public int Height { get { return Page.Height; } }
            public void PointerMove(float u, float v) { Page.PointerMove(u, v); }
            public void PointerDown(float u, float v)
            {
                _shut = Me._recording >= 0 && (Me.IsDown(6) || Me.IsDown(7));
                if (!_shut) Page.PointerDown(u, v);
            }
            public void PointerUp(float u, float v) { if (!_shut) Page.PointerUp(u, v); _shut = false; }
            public void PointerGone() { _shut = false; Page.PointerGone(); }
            public void Scroll(float lines) { Page.Scroll(lines); }
            public bool Picture(out byte[] pixels, out int firstRow, out int endRow) { return Page.Picture(out pixels, out firstRow, out endRow); }
        }

        // ------------------------------------------------------------------ what the page sees

        private sealed class MenuDoes : IMenuModel
        {
            private readonly Plugin Me;
            private readonly Dictionary<string, One> _set = new Dictionary<string, One>();

            /// <summary>One setting. Its words are made again only when its value changed: the page asks every frame.</summary>
            private sealed class One
            {
                internal Func<float> Get; internal Action<float> Put; internal SettingRange Range; internal Func<float, string> Words;
                private float _for = float.NaN; private string _said = "";
                internal string Says() { float v = Get(); if (v != _for) { _for = v; _said = Words != null ? Words(v) : ""; } return _said; }
            }

            private static readonly CultureInfo Plain = CultureInfo.InvariantCulture;
            private static string Percent(float v) { return Mathf.RoundToInt(v * 100f).ToString(Plain) + "%"; }
            private static string Turns(float v) { return v.ToString("0.0", Plain) + " turns a second"; }
            private static string Metres(float v) { return v < 0.05f ? "none" : v < 1000f ? v.ToString(v < 10f ? "0.#" : "0", Plain) + " m" : (v / 1000f).ToString("#,0.#", Plain) + " km"; }
        private static string Times(float v) { return v.ToString("0.00", Plain) + "x"; }

            private void Slide(string key, ConfigEntry<float> e, float min, float max, float step, Func<float, string> words, bool log = false)
            {
                _set[key] = new One
                {
                    Get = () => e.Value, Put = v => { if (Mathf.Abs(v - e.Value) > 1e-5f) e.Value = v; }, Words = words,
                    Range = new SettingRange { Min = min, Max = max, Step = step, Default = (float)e.DefaultValue, Log = log }
                };
            }

            private void Yes(string key, ConfigEntry<bool> e)
            {
                _set[key] = new One { Get = () => e.Value ? 1f : 0f, Put = v => e.Value = v > 0.5f, Range = new SettingRange { Max = 1f, Step = 1f, Default = (bool)e.DefaultValue ? 1f : 0f } };
            }

            private void Pick(string key, int count, int first, Func<int> get, Action<int> put)
            {
                _set[key] = new One { Get = () => get(), Put = v => put(Mathf.Clamp(Mathf.RoundToInt(v), 0, count - 1)), Range = new SettingRange { Max = count - 1, Step = 1f, Default = first } };
            }

            internal MenuDoes(Plugin me)
            {
                Me = me;
                Pick(SettingKeys.FlipStyle, 3, 0, () => (int)me._flipStyle.Value, i => me._flipStyle.Value = (FlipStyle)i);
                Slide(SettingKeys.FlipHeight, me._flipHeight, 0.2f, 1.5f, 0.05f, v => v.ToString("0.00", Plain) + " m");
                Yes(SettingKeys.FlipFall, me._flipFall);
                Slide(SettingKeys.SpazPower, me._spazPower, 0.2f, 2f, 0.05f, Percent);
                Slide(SettingKeys.LookAmount, me._lookAmount, 0.2f, 1.5f, 0.05f, Percent);
                Slide(SettingKeys.SpinSpeed, me._spinSpeed, 0.2f, 2f, 0.1f, Turns);
                Slide(SettingKeys.HeadSpinSpeed, me._headSpinSpeed, 0.2f, 2f, 0.1f, Turns);

                Pick(SettingKeys.LimpView, 4, 0, () => (int)me._view.Value, i => me._view.Value = (LimpView)i);
                Slide(SettingKeys.FlySpeed, me._flySpeed, 2f, 20f, 0.5f, v => v.ToString("0.#", Plain) + " m/s");
                Slide(SettingKeys.LimpGravity, me._gravity, 0f, 3f, 0.05f, v => v < 0.01f ? "floats" : Mathf.Abs(v - 1f) < 0.01f ? "normal" : v.ToString("0.0#", Plain) + "x");
                Slide(SettingKeys.LimpBounce, me._bounce, 0f, 1f, 0.05f, Percent);
                Slide(SettingKeys.LimpGrip, me._grip, 0f, 1f, 0.05f, Percent);
                Slide(SettingKeys.LimpTumble, me._spin, 0f, 3f, 0.05f, Percent);
                Slide(SettingKeys.LimpUpAfter, me._upAfter, 0f, 30f, 1f, v => v < 0.5f ? "never" : "after " + v.ToString("0", Plain) + " s");

                Yes(SettingKeys.Tagged, me._whenTagged);
                Yes(SettingKeys.Punch, me._punch);
                Slide(SettingKeys.PunchFar, me._punchFar, 0f, 1000000f, 0.1f, Metres, true);
                Pick(SettingKeys.PunchThen, 3, 0, () => (int)me._punchThen.Value, i => me._punchThen.Value = (PunchDoes)i);
                Yes(SettingKeys.Push, me._push);
                Yes(SettingKeys.Carry, me._carry);

                Pick(SettingKeys.MenuWhere, 2, 0, () => (int)me._menuWhere.Value, i =>
                {
                    me._menuWhere.Value = (MenuSpot)i;
                    if (me._menuView.Place != MenuPlace.Monitor && me._menuView.Open) me.ShowMenu(me.InGame());
                });
                Pick(SettingKeys.MenuPress, 2, 0, () => (int)me._menuPress.Value, i => { me._menuPress.Value = (MenuPresses)i; me.MenuLikes(); });
                Pick(SettingKeys.MenuMove, 2, 0, () => me._menuStays.Value ? 1 : 0, i => { me._menuStays.Value = i == 1; me.MenuLikes(); });
                Slide(SettingKeys.MenuTilt, me._menuTilt, -45f, 45f, 5f, v => Mathf.Abs(v) < 0.5f ? "straight" : Mathf.Abs(v).ToString("0", Plain) + "\u00b0 " + (v > 0f ? "up" : "down"));
                Slide(SettingKeys.HoldFor, me._hold, 0f, 1f, 0.05f, v => v.ToString("0.00", Plain) + " s");
                // The two places have a size each; the slider shows the one that is chosen.
                _set[SettingKeys.MenuSize] = new One
                {
                    Get = () => (me._menuWhere.Value == MenuSpot.Floating ? me._menuFloatSize : me._menuHandSize).Value,
                    Put = v =>
                    {
                        (me._menuWhere.Value == MenuSpot.Floating ? me._menuFloatSize : me._menuHandSize).Value = v;
                        me.MenuLikes();
                        if (me._menuView.Open && me._menuView.Place == me.InGame()) me._menuView.Size = v;
                    },
                    Words = Times, Range = new SettingRange { Min = 0.5f, Max = 2.5f, Step = 0.05f, Default = 1f }
                };
                Pick(SettingKeys.WheelHand, 2, 1, () => (int)me._wheelHand.Value, i => me._wheelHand.Value = (WheelSide)i);
            }

            public string Version { get { return ModVersion; } }
            public bool InHeadset { get { return Me.MenuOpen && Me._menuView.Place != MenuPlace.Monitor; } }
            public bool PunchPossible { get { return true; } }
            public uint Fur
            {
                get
                {
                    if (Me._rig == null) return 0x3C78E6;
                    Color32 c = Me._rig.playerColor;
                    return (uint)(c.r << 16 | c.g << 8 | c.b);
                }
            }

            // ---- moves

            private static int ActOf(string id) { return Array.IndexOf(ActIds, id); }

            public bool MoveOn(string id)
            {
                switch (ActOf(id))
                {
                    case (int)Act.Limp: return Limp && !Me._stiff;
                    case (int)Act.Mannequin: return Limp && Me._stiff;
                    case (int)Act.Flip: return Flipping;
                    case (int)Act.Spaz: return Me._spaz;
                    case (int)Act.WhenTagged: return Me._whenTagged.Value;
                    case (int)Act.Punch: return Me._punch.Value;
                    case (int)Act.Menu: return Me.MenuOpen;
                    case (int)Act.Wheel: return Me.WheelOpen;
                    case -1: return false;
                    default: return Me.MoveIsOn((Act)ActOf(id));
                }
            }

            public void DoMove(string id)
            {
                int a = ActOf(id);
                if (a < 0 || a == (int)Act.Menu || a == (int)Act.Wheel) return;
                if (Limp && a != (int)Act.Limp && a != (int)Act.Mannequin && a != (int)Act.WhenTagged && a != (int)Act.Punch) Me.GetUp();      // as with an emote
                Me._ask[a] = true;
            }

            // ---- binds

            private string _soFar = ""; private int _soFarCount = -1;
            public int BindCount(string id) { int a = ActOf(id); return a < 0 ? 0 : Me._binds[a].Count; }
            public string BindText(string id, int n)
            {
                int a = ActOf(id);
                if (a < 0 || n < 0 || n >= Me._binds[a].Count) return "";
                Combo c = Me._binds[a][n];
                return c.Says ?? (c.Says = Shown(c.Parts));
            }
            public void RemoveBind(string id, int n) { int a = ActOf(id); if (a >= 0) Me.RemoveBind(a, n); }
            public void StartBind(string id) { int a = ActOf(id); if (a >= 0) { _soFarCount = -1; Me.StartRecording(a); } }
            public void StopBind() { Me._recording = -1; }
            public string BindingId { get { return Me._recording < 0 ? null : ActIds[Me._recording]; } }
            public string BindingSoFar
            {
                get
                {
                    if (Me._recording < 0 || Me._recorded.Count == 0) return "";
                    if (_soFarCount != Me._recorded.Count) { _soFarCount = Me._recorded.Count; _soFar = Shown(Me._recorded); }
                    return _soFar;
                }
            }
            public string BindNote { get { return Me._bindNote; } }

            // ---- settings

            private One At(string key) { return _set.TryGetValue(key, out One o) ? o : null; }
            public bool Bool(string key) { One o = At(key); return o != null && o.Get() > 0.5f; }
            public void Set(string key, bool on) { At(key)?.Put(on ? 1f : 0f); }
            public float Number(string key) { One o = At(key); return o != null ? o.Get() : 0f; }
            public void Set(string key, float value)
            {
                One o = At(key);
                if (o == null || float.IsNaN(value)) return;
                value = Mathf.Clamp(value, o.Range.Min, o.Range.Max);
                if (o.Range.Log && value >= 10f)                            // a slider up to a million: two whole digits are enough
                {
                    float ten = Mathf.Pow(10f, Mathf.Floor(Mathf.Log10(value) + 1e-4f) - 1f);
                    value = Mathf.Min(Mathf.Round(value / ten) * ten, o.Range.Max);
                }
                else if (o.Range.Step > 0f) value = Mathf.Clamp(o.Range.Min + Mathf.Round((value - o.Range.Min) / o.Range.Step) * o.Range.Step, o.Range.Min, o.Range.Max);
                Me.HoldSettings();
                o.Put(value);
                if (key == SettingKeys.MenuTilt) Me.MenuLikes();
            }
            public int Choice(string key) { One o = At(key); return o != null ? Mathf.RoundToInt(o.Get()) : 0; }
            public void SetChoice(string key, int at) { At(key)?.Put(at); }
            public SettingRange Range(string key)
            {
                One o = At(key);
                if (o == null) return default;
                SettingRange r = o.Range;
                if (key == SettingKeys.MenuSize) r.Default = Me._menuWhere.Value == MenuSpot.Floating ? 1.4f : 1f;
                return r;
            }
            public string Says(string key) { One o = At(key); return o != null ? o.Says() : ""; }
            public void SettingsDone() { Me.SaveSettings(); }

            // ---- emotes

            public int EmoteCount { get { return EmoteBook.All.Count; } }
            public EmoteInfo EmoteAt(int i)
            {
                if (i < 0 || i >= EmoteBook.All.Count) return default;
                Emote e = EmoteBook.All[i];
                return new EmoteInfo { Id = e.Id, Name = e.Name, Mine = e.Mine, Loop = e.Loop, Seconds = e.Seconds };
            }
            public string PlayingEmote { get { Emote e = Me.Playing; return e != null ? e.Id : null; } }
            public void PlayEmote(string id)
            {
                Emote e = EmoteBook.Find(id);
                if (e == null) return;
                if (Limp) Me.GetUp();                                       // picked while lying there: up you get, and on with it
                Me.PlayEmote(e);
            }
            public void StopEmote() { Me.StopEmote(); }
            public void RenameEmote(string id, string name)
            {
                Emote e = EmoteBook.Find(id);
                name = (name ?? "").Trim();
                if (e != null && e.Mine && name.Length > 0) EmoteBook.Rename(id, name);
            }
            public void DeleteEmote(string id)
            {
                Emote e = EmoteBook.Find(id);
                if (e == null || !e.Mine) return;
                if (Me.Playing == e) Me.StopEmote();
                EmoteBook.Delete(id);
                foreach (string[] page in Me._wheel) for (int i = 0; i < page.Length; i++) if (page[i] == id) page[i] = null;
                Me.SaveWheel();
            }

            // ---- the wheel

            private const int MostPages = 8;
            public int WheelPages { get { return Me._wheel.Count; } }
            public string WheelSlot(int page, int slot)
            {
                if (page < 0 || page >= Me._wheel.Count || slot < 0 || slot > 7) return null;
                string id = Me._wheel[page][slot];
                return id != null && (ActOf(id) >= 0 || EmoteBook.Find(id) != null) ? id : null;
            }
            public void SetWheelSlot(int page, int slot, string id)
            {
                if (page < 0 || page >= Me._wheel.Count || slot < 0 || slot > 7) return;
                Me._wheel[page][slot] = id;
                Me.SaveWheel();
            }
            public void AddWheelPage() { if (Me._wheel.Count < MostPages) { Me._wheel.Add(new string[8]); Me.SaveWheel(); } }
            public void RemoveWheelPage(int page)
            {
                if (page < 0 || page >= Me._wheel.Count || Me._wheel.Count < 2) return;
                Me._wheel.RemoveAt(page);
                Me.SaveWheel();
            }

            // ---- the studio

            public StudioInfo Studio { get { return Me.StudioNow; } }
            public void OpenStudio() { if (Limp) Me.GetUp(); Me.EnterStudio(); }
            public void CloseStudio() { Me.LeaveStudio(); }
            public void StudioRecord() { Me.StudioRecord(); }
            public void StudioStop() { Me.StudioStop(); }
            public void StudioPlay(bool on) { Me.StudioPlay(on); }
            public void StudioTrim(float from, float to) { Me.StudioTrim(from, to); }
            public void StudioLoop(bool on) { Me.StudioLoop(on); }
            public void StudioFloor(bool on) { Me.StudioFloor(on); }
            public void StudioName(string name) { Me.StudioName(name); }
            public void StudioSave() { Me.StudioSave(); }
            public void StudioThrowAway() { Me.StudioThrowAway(); }

            // ---- the menu itself

            public void PutInFront()
            {
                if (Me._menuWhere.Value != MenuSpot.Floating) return;
                if (InHeadset) Me._menuView.PutInFront(); else Me.ShowMenu(MenuPlace.Floating);
            }
            public void CloseMenu() { Me.HideMenu(); }
        }
    }
}
