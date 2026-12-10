using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.ExceptionServices;
using System.Security;
using System.Windows.Forms;
using DELIB_K9.Core;
using Rage;
using Rage.Native;
using Graphics = Rage.Graphics;

namespace DELIB_K9
{
    /// <summary>
    /// F18 tablet: a flat navy/gold screen overlay (no prop, no hands, no animation). Arrows navigate,
    /// Enter selects, Backspace/Esc goes back, F18 opens/closes. Home has K9 Unit + Settings tiles plus
    /// any tiles other mods registered through <see cref="TabletApi"/>.
    ///
    /// Threading: everything that touches the game (natives, peds, other mods' callbacks) runs on the
    /// tablet GameFiber, which builds an immutable View. The render callback only draws that View.
    /// </summary>
    internal static class Tablet
    {
        internal static readonly TabletRegistry Registry = new TabletRegistry();

        private enum Screen { Home, K9, K9Record, K9Create, Settings, App }
        private enum Kind { Header, Info, Action, Cycle, Toggle }

        private sealed class Item
        {
            public string Text = "";
            public string Value = "";
            public Kind Kind;
            public string Style = "";
            public Action Enter;
            public Action<int> Cycle;
            public bool Selectable { get { return Kind == Kind.Action || Kind == Kind.Cycle || Kind == Kind.Toggle; } }
        }

        private sealed class Tile
        {
            public string Id;
            public string Title;
            public string Icon;
        }

        private sealed class Card
        {
            public bool Created;
            public string Name = "", Breed = "", Specialty = "", Status = "", Bonus = "";
            public int Level, XpInto, XpSize, Bond;
            public long Xp;
            public List<KeyValuePair<string, int>> Stats = new List<KeyValuePair<string, int>>();
        }

        private sealed class View
        {
            public Screen Screen;
            public string Title = "";
            public List<Tile> Tiles = new List<Tile>();
            public List<Item> Items = new List<Item>();
            public int Selected;
            public int Scroll;
            public string Status = "";
            public Card Card;
            public string Officer = "";
        }

        private sealed class KeyState
        {
            public readonly Keys Key;
            public bool Down = true;
            public int Since, LastRepeat;
            public KeyState(Keys key) { Key = key; }
        }

        private static volatile View _view;
        private static volatile bool _open;
        private static volatile bool _keyboard;
        private static GameFiber _fiber;

        private static Screen _screen = Screen.Home;
        private static int _sel;
        private static string _appId;
        private static string _pendingAppId;
        private static string _status = "";
        private static int _statusUntil;
        private static int _lastBuild;
        private static List<AppRow> _appRows = new List<AppRow>();
        private static string _appError;
        private static int _lastAppPoll = int.MinValue / 2;
        private static int _listRowsVisible = 12;

        // K9 creation
        private static string _cName = "";
        private static int _cBreed;
        private static Specialty _cSpec = Specialty.Bite;
        private static bool _cConfirm;

        // Settings
        private static int _wIdx;
        private static int _hour = 12, _minute;
        private static int _preset;
        private static readonly string[] PresetNames = { "Morning", "Noon", "Evening", "Night" };
        private static readonly int[] PresetHours = { 7, 12, 18, 22 };

        private static readonly KeyState KUp = new KeyState(Keys.Up), KDown = new KeyState(Keys.Down),
            KLeft = new KeyState(Keys.Left), KRight = new KeyState(Keys.Right), KEnter = new KeyState(Keys.Enter),
            KBack = new KeyState(Keys.Back), KEsc = new KeyState(Keys.Escape);
        private static readonly KeyState[] AllKeys = { KUp, KDown, KLeft, KRight, KEnter, KBack, KEsc };

        // Phone, pause and frontend controls the arrows / Enter / Esc / Backspace would trigger.
        private static readonly int[] BlockedControls = { 27, 172, 173, 174, 175, 176, 177, 178, 179, 180, 181, 187, 188, 189, 190, 191, 194, 199, 200, 201, 202 };

        internal static bool IsOpen { get { return _open; } }

        internal static void Initialize()
        {
            Game.RawFrameRender -= Render;
            Game.RawFrameRender += Render;
        }

        internal static void Cleanup()
        {
            Close();
            Game.RawFrameRender -= Render;
        }

        internal static void Toggle()
        {
            if (_open) Close();
            else OpenTo(null);
        }

        internal static bool OpenTo(string appId)
        {
            if (_open)
            {
                if (!string.IsNullOrEmpty(appId)) _pendingAppId = appId;
                return true;
            }
            _pendingAppId = appId;
            _screen = Screen.Home;
            _sel = 0;
            foreach (KeyState k in AllKeys) k.Down = true;   // swallow keys still held
            _open = true;
            Fibers.SafeAbort(ref _fiber);
            _fiber = GameFiber.StartNew(Loop, "DELIB_K9 tablet");
            return true;
        }

        internal static void Close()
        {
            _open = false;
            _view = null;
            // The fiber ends itself (it may be the caller), so no abort here.
        }

        private static void SetStatus(string text)
        {
            _status = text ?? "";
            _statusUntil = Environment.TickCount + 3500;
        }

        // =====================================================================================
        // Fiber
        // =====================================================================================

        private static void Loop()
        {
            try
            {
                K9Ui.PlayFrontend("NAV_UP_DOWN", "HUD_FRONTEND_DEFAULT_SOUNDSET");
                BodycamBridge.Refresh(true);
                Rebuild();
                while (_open)
                {
                    if (_keyboard) { GameFiber.Yield(); continue; }
                    if (Main.IsInputBlocked()) { _open = false; break; }
                    DisableControls();

                    if (_pendingAppId != null)
                    {
                        string id = _pendingAppId;
                        _pendingAppId = null;
                        if (Registry.FindApp(id) != null) OpenApp(id);
                        else if (id == "k9") Go(Screen.K9);
                        else if (id == "settings") Go(Screen.Settings);
                    }

                    bool input = HandleInput();
                    int now = Environment.TickCount;
                    if (input || unchecked(now - _lastBuild) >= 200)
                    {
                        BodycamBridge.Refresh(false);
                        Rebuild();
                    }
                    GameFiber.Yield();
                }
            }
            catch (System.Threading.ThreadAbortException) { }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_K9] tablet failed: " + ex);
            }
            finally
            {
                _open = false;
                _keyboard = false;
                _view = null;
            }
        }

        private static void DisableControls()
        {
            foreach (int c in BlockedControls)
            {
                try { NativeFunction.Natives.DISABLE_CONTROL_ACTION(0, c, true); } catch { }
            }
        }

        private static bool Hit(KeyState k, bool repeat)
        {
            bool down = Game.IsKeyDownRightNow(k.Key);
            int now = Environment.TickCount;
            bool fire = false;
            if (down && !k.Down) { fire = true; k.Since = now; k.LastRepeat = now; }
            else if (down && repeat && unchecked(now - k.Since) > 400 && unchecked(now - k.LastRepeat) > 110) { fire = true; k.LastRepeat = now; }
            k.Down = down;
            return fire;
        }

        private static bool HandleInput()
        {
            bool up = Hit(KUp, true), down = Hit(KDown, true), left = Hit(KLeft, true), right = Hit(KRight, true);
            bool enter = Hit(KEnter, false), back = Hit(KBack, false) | Hit(KEsc, false);
            if (!(up || down || left || right || enter || back)) return false;
            if (up || down || left || right) K9Ui.PlayFrontend("NAV_UP_DOWN", "HUD_FRONTEND_DEFAULT_SOUNDSET");
            if (enter) K9Ui.PlayFrontend("SELECT", "HUD_FRONTEND_DEFAULT_SOUNDSET");
            if (back) K9Ui.PlayFrontend("BACK", "HUD_FRONTEND_DEFAULT_SOUNDSET");

            if (back)
            {
                switch (_screen)
                {
                    case Screen.Home: _open = false; break;
                    case Screen.K9Record:
                    case Screen.K9Create: Go(Screen.K9); break;
                    default: Go(Screen.Home); break;
                }
                return true;
            }

            if (_screen == Screen.Home)
            {
                List<Tile> tiles = Tiles();
                int n = tiles.Count;
                if (n == 0) return true;
                if (_sel >= n) _sel = n - 1;
                if (left && _sel % 2 == 1) _sel--;
                if (right && _sel % 2 == 0 && _sel + 1 < n) _sel++;
                if (up && _sel - 2 >= 0) _sel -= 2;
                if (down && _sel + 2 < n) _sel += 2;
                else if (down && _sel % 2 == 1 && _sel + 1 < n) _sel++;
                if (enter) OpenTile(tiles[_sel]);
                return true;
            }

            List<Item> items = BuildItems();
            if (items.Count == 0) return true;
            ClampSelection(items, 1);
            if (up) Move(items, -1);
            if (down) Move(items, 1);
            Item it = items[_sel];
            if ((left || right) && it.Kind == Kind.Cycle && it.Cycle != null) Run(() => it.Cycle(left ? -1 : 1));
            if (enter)
            {
                if (it.Enter != null) Run(it.Enter);
                else if (it.Kind == Kind.Cycle && it.Cycle != null) Run(() => it.Cycle(1));
            }
            return true;
        }

        private static void Run(Action a)
        {
            try { a(); }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_K9] tablet action failed: " + ex);
                SetStatus("That didn't work (see RagePluginHook.log).");
            }
        }

        private static void ClampSelection(List<Item> items, int dir)
        {
            if (_sel < 0) _sel = 0;
            if (_sel >= items.Count) _sel = items.Count - 1;
            if (items[_sel].Selectable) return;
            for (int i = 0; i < items.Count; i++)
            {
                int j = _sel + (dir > 0 ? i : -i);
                if (j >= 0 && j < items.Count && items[j].Selectable) { _sel = j; return; }
            }
            for (int i = 0; i < items.Count; i++) if (items[i].Selectable) { _sel = i; return; }
        }

        private static void Move(List<Item> items, int dir)
        {
            int j = _sel;
            for (int step = 0; step < items.Count; step++)
            {
                j += dir;
                if (j < 0 || j >= items.Count) return;   // no wrap: stop at the ends
                if (items[j].Selectable) { _sel = j; return; }
            }
        }

        private static void Go(Screen screen)
        {
            Screen from = _screen;
            _screen = screen;
            _sel = 0;
            _cConfirm = false;
            if (screen == Screen.Settings)
            {
                _hour = WorldControl.Hour;
                _minute = WorldControl.Minute - WorldControl.Minute % 5;
            }
            if (screen == Screen.Home && from != Screen.Home)
            {
                // Return to the tile we came from.
                List<Tile> tiles = Tiles();
                string id = from == Screen.Settings ? "settings" : from == Screen.App ? _appId : "k9";
                int idx = tiles.FindIndex(t => t.Id == id);
                _sel = idx >= 0 ? idx : 0;
            }
        }

        private static void OpenTile(Tile t)
        {
            if (t.Id == "k9") Go(Screen.K9);
            else if (t.Id == "settings") Go(Screen.Settings);
            else OpenApp(t.Id);
        }

        private static void OpenApp(string id)
        {
            _appId = id;
            _appRows = new List<AppRow>();
            _appError = null;
            _lastAppPoll = int.MinValue / 2;
            Go(Screen.App);
        }

        private static List<Tile> Tiles()
        {
            var tiles = new List<Tile>
            {
                new Tile { Id = "k9", Title = "K9 Unit", Icon = "paw" },
                new Tile { Id = "settings", Title = "Settings", Icon = "gear" },
            };
            foreach (RegisteredApp a in Registry.Apps())
                if (!a.Disabled) tiles.Add(new Tile { Id = a.Id, Title = a.Title, Icon = a.Icon });
            return tiles;
        }

        // =====================================================================================
        // Screens (built on the fiber)
        // =====================================================================================

        private static Item Header(string text, string value = "") { return new Item { Text = text, Value = value, Kind = Kind.Header }; }
        private static Item Info(string text, string value = "", string style = "") { return new Item { Text = text, Value = value, Kind = Kind.Info, Style = style }; }
        private static Item Act(string text, Action a, string value = "", string style = "") { return new Item { Text = text, Value = value, Kind = Kind.Action, Enter = a, Style = style }; }
        private static Item Cyc(string text, string value, Action<int> cycle, Action enter = null) { return new Item { Text = text, Value = value, Kind = Kind.Cycle, Cycle = cycle, Enter = enter }; }
        private static Item Tog(string text, bool? on, Action a) { return new Item { Text = text, Value = on == null ? "--" : on.Value ? "ON" : "OFF", Kind = Kind.Toggle, Enter = a, Style = on == true ? "good" : "" }; }

        private static List<Item> BuildItems()
        {
            switch (_screen)
            {
                case Screen.K9: return K9Items();
                case Screen.K9Record: return RecordItems();
                case Screen.K9Create: return CreateItems();
                case Screen.Settings: return SettingsItems();
                case Screen.App: return AppItems();
                default: return new List<Item>();
            }
        }

        private static List<Item> K9Items()
        {
            var items = new List<Item>();
            K9Career c = CareerService.Current;
            bool equipped = K9Partner.IsEquipped;
            if (!c.Created)
            {
                items.Add(Header("NO K9 YET"));
                items.Add(Info("Create your career partner. Name, breed and", "", "muted"));
                items.Add(Info("specialty are permanent once created.", "", "muted"));
                items.Add(Act("Create your K9", () => { _cName = ""; _cBreed = 0; _cSpec = Specialty.Bite; Go(Screen.K9Create); }, "", "gold"));
                if (equipped)
                {
                    items.Add(Header("ON SCENE"));
                    items.Add(Info("A non-career " + K9Partner.Type + " K9 is out.", "", "muted"));
                    items.Add(Act("Stand down (remove)", () => K9Partner.DELIB_K9_Remove()));
                }
                return items;
            }

            items.Add(Header("DOG CONTROLS", equipped ? (K9Partner.IsBusy ? "Busy" : K9Partner.IsInVehicle ? "In vehicle" : K9Partner.Mode.ToString()) : "Not deployed"));
            if (equipped && !K9Partner.IsCareerDog)
            {
                items.Add(Info("A non-career K9 is out. Stand it down to deploy " + c.Name + ".", "", "muted"));
                items.Add(Act("Stand down (remove)", () => K9Partner.DELIB_K9_Remove()));
            }
            else if (!equipped)
            {
                items.Add(Act("Deploy " + c.Name, () => K9Partner.Equip(CareerService.CareerDogType), "", "gold"));
            }
            else
            {
                if (K9Partner.IsInVehicle)
                {
                    items.Add(Act("Let out of vehicle", () => K9Api.ExitVehicle()));
                }
                else
                {
                    items.Add(Act("Follow", () => K9Partner.DELIB_K9_Follow()));
                    items.Add(Act("Stay", () => K9Partner.DELIB_K9_Stay()));
                    items.Add(Act("Load into nearest vehicle", () => K9Api.LoadIntoVehicle(null)));
                    if (c.Specialty == Specialty.Sniff)
                    {
                        items.Add(Act("Sniff nearest", () => K9Api.SniffNearest(30f)));
                        items.Add(Act("Sniff what I'm looking at", () => { _open = false; K9Targeting.BeginLookSniff(); }));
                    }
                    else
                    {
                        items.Add(Act("Send: slow-mo pick", () => { _open = false; K9SendPicker.Begin(false); }));
                    }
                }
                items.Add(Act("Recall", () => K9Partner.Recall()));
                items.Add(Act("Stand down (remove)", () => K9Partner.DELIB_K9_Remove()));
            }

            items.Add(Header("CARE"));
            int wait = CareerService.TreatSecondsLeft();
            items.Add(Act("Give Treat", () => { string msg; CareerService.GiveTreat(out msg); SetStatus(msg); },
                wait > 0 ? wait + "s" : "+" + CareerRules.XpTreat + " XP, +" + CareerRules.BondPerTreat + " bond"));
            items.Add(Header("CAREER"));
            items.Add(Act("Service Record", () => Go(Screen.K9Record)));
            return items;
        }

        private static List<Item> RecordItems()
        {
            K9Career c = CareerService.Current;
            var items = new List<Item>();
            items.Add(Header("SERVICE RECORD", c.Name));
            items.Add(Info("Total sniffs", c.Sniffs.ToString()));
            items.Add(Info("Narcotics finds", c.Finds.ToString()));
            items.Add(Info("Suspects bitten / held", c.SuspectsBitten.ToString()));
            items.Add(Info("Apprehensions", c.Apprehensions.ToString()));
            items.Add(Info("Tracks", c.Tracks.ToString()));
            items.Add(Info("Shifts", c.Shifts.ToString()));
            items.Add(Info("Deployments", c.Deployments.ToString()));
            items.Add(Info("Treats", c.Treats.ToString()));
            items.Add(Info("Time on duty (deployed)", CareerRules.FormatDuration(c.SecondsOnDuty)));
            items.Add(Header("PROFILE"));
            items.Add(Info("Breed / specialty", c.Breed + " / " + c.Specialty));
            items.Add(Info("Level bonus", CareerService.BonusText()));
            items.Add(Info("Bond", c.Bond + " / 100"));
            items.Add(Info("In service since", c.CreatedRealTime));
            items.Add(Act("Back", () => Go(Screen.K9)));
            return items;
        }

        private static List<Item> CreateItems()
        {
            var items = new List<Item>();
            BreedInfo breed = CareerRules.Breeds[_cBreed];
            items.Add(Header("CREATE YOUR K9", "permanent"));
            items.Add(Act("Name", PromptName, _cName.Length > 0 ? _cName : "Enter to type"));
            items.Add(Cyc("Breed", "<  " + breed.Name + "  >", d => { _cBreed = (_cBreed + d + CareerRules.Breeds.Length) % CareerRules.Breeds.Length; _cConfirm = false; }));
            items.Add(Cyc("Specialty", "<  " + _cSpec + "  >", d => { _cSpec = _cSpec == Specialty.Bite ? Specialty.Sniff : Specialty.Bite; _cConfirm = false; }));
            items.Add(Info(_cSpec == Specialty.Bite
                ? "Bite: Send / takedowns. Levels raise run speed only."
                : "Sniff: narcotics. Levels = faster sniffs, better detection.", "", "muted"));
            if (breed.Name == "Belgian Malinois") items.Add(Info("GTA has no Malinois model; it uses the shepherd model.", "", "muted"));
            items.Add(Act(_cConfirm ? "Press Enter again to lock in " + (_cName.Length > 0 ? _cName : "your K9") : "Create & Lock", () =>
            {
                if (CareerRules.SanitizeName(_cName).Length < 2) { SetStatus("Pick a name first (2-16 letters)."); return; }
                if (!_cConfirm) { _cConfirm = true; return; }
                string err;
                if (CareerService.Create(_cName, CareerRules.Breeds[_cBreed].Name, _cSpec, out err)) Go(Screen.K9);
                else SetStatus(err);
            }, "", "gold"));
            items.Add(Act("Cancel", () => Go(Screen.K9)));
            return items;
        }

        private static void PromptName()
        {
            _keyboard = true;
            try
            {
                NativeFunction.Natives.DISPLAY_ONSCREEN_KEYBOARD(6, "FMMC_KEY_TIP8", "", _cName ?? "", "", "", "", CareerRules.MaxNameLength + 4);
                int state;
                while ((state = NativeFunction.Natives.UPDATE_ONSCREEN_KEYBOARD<int>()) == 0) GameFiber.Yield();
                if (state == 1)
                {
                    string raw = NativeFunction.Natives.GET_ONSCREEN_KEYBOARD_RESULT<string>();
                    string clean = CareerRules.SanitizeName(raw);
                    if (clean.Length >= 2) _cName = clean;
                    else SetStatus("Names use letters only (2-16).");
                }
                _cConfirm = false;
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_K9] name keyboard failed: " + ex.Message);
            }
            finally
            {
                foreach (KeyState k in AllKeys) k.Down = true;
                _keyboard = false;
            }
        }

        private static List<Item> SettingsItems()
        {
            TabletSettings s = WorldControl.Settings;
            var items = new List<Item>();
            items.Add(Header("WEATHER", s.LastWeather.Length > 0 ? "last set: " + WeatherLabel(s.LastWeather) : ""));
            items.Add(Cyc("Weather", "<  " + WorldControl.WeatherNames[_wIdx] + "  >",
                d => _wIdx = (_wIdx + d + WorldControl.WeatherNames.Length) % WorldControl.WeatherNames.Length,
                () => { WorldControl.SetWeather(_wIdx); SetStatus("Weather: " + WorldControl.WeatherNames[_wIdx] + " (smooth 15 s change)"); }));

            items.Add(Header("TIME", WorldControl.ClockText + (s.FreezeTime ? "  frozen" : "")));
            items.Add(Cyc("Hour", "<  " + _hour.ToString("00") + "  >", d => _hour = (_hour + d + 24) % 24));
            items.Add(Cyc("Minute", "<  " + _minute.ToString("00") + "  >", d => _minute = (_minute + d * 5 + 60) % 60));
            items.Add(Act("Set Time", () => { WorldControl.SetTime(_hour, _minute); SetStatus("Time set to " + _hour.ToString("00") + ":" + _minute.ToString("00")); },
                _hour.ToString("00") + ":" + _minute.ToString("00")));
            items.Add(Cyc("Preset", "<  " + PresetNames[_preset] + " " + PresetHours[_preset].ToString("00") + ":00  >",
                d => _preset = (_preset + d + PresetNames.Length) % PresetNames.Length,
                () => { _hour = PresetHours[_preset]; _minute = 0; WorldControl.SetTime(_hour, 0); SetStatus(PresetNames[_preset] + ": " + _hour.ToString("00") + ":00"); }));
            items.Add(Tog("Freeze Time", s.FreezeTime, () => WorldControl.SetFreeze(!s.FreezeTime)));

            items.Add(Header("DAY / NIGHT LENGTH", "real time per phase"));
            items.Add(Cyc("Day Length (06:00-21:00)", "<  " + ClockRules.PresetLabel(s.DayLengthPreset, true, WorldControl.GameDefaultMs) + "  >",
                d => WorldControl.SetDayPreset(ClockRules.NextPreset(ClockRules.DayPresets, s.DayLengthPreset, d))));
            items.Add(Cyc("Night Length (21:00-06:00)", "<  " + ClockRules.PresetLabel(s.NightLengthPreset, false, WorldControl.GameDefaultMs) + "  >",
                d => WorldControl.SetNightPreset(ClockRules.NextPreset(ClockRules.NightPresets, s.NightLengthPreset, d))));

            List<RegisteredToggle> toggles = Registry.Toggles();
            if (toggles.Count > 0)
            {
                items.Add(Header("OTHER MODS"));
                foreach (RegisteredToggle t in toggles)
                {
                    RegisteredToggle tt = t;
                    bool? on = TabletRegistry.SafeGet(tt);
                    items.Add(Tog(tt.Label, on, () =>
                    {
                        bool? cur = TabletRegistry.SafeGet(tt);
                        if (cur == null || !TabletRegistry.SafeSet(tt, !cur.Value)) SetStatus(tt.Label + " didn't respond.");
                    }));
                }
            }
            return items;
        }

        private static string WeatherLabel(string id)
        {
            switch (id)
            {
                case "EXTRASUNNY": return "Extra Sunny";
                case "FOGGY": return "Fog";
                default: return id.Length > 1 ? id.Substring(0, 1) + id.Substring(1).ToLowerInvariant() : id;
            }
        }

        private static List<Item> AppItems()
        {
            var items = new List<Item>();
            RegisteredApp app = Registry.FindApp(_appId);
            if (app == null) { items.Add(Info("This app is no longer available.", "", "muted")); return items; }
            int now = Environment.TickCount;
            if (unchecked(now - _lastAppPoll) >= 500)
            {
                _lastAppPoll = now;
                string err;
                _appRows = TabletRegistry.SafeRows(app, out err);
                _appError = err;
            }
            if (_appError != null) items.Add(Info(_appError, "", "bad"));
            foreach (AppRow r in _appRows)
            {
                AppRow row = r;
                if (row.Style == "header") items.Add(Header(row.Text, row.Detail));
                else if (row.Selectable)
                    items.Add(Act(row.Text, () =>
                    {
                        string err;
                        TabletRegistry.SafeAction(app, row.Action, out err);
                        if (err != null) SetStatus(err);
                        _lastAppPoll = int.MinValue / 2;   // refresh rows right after an action
                    }, row.Detail, row.Style));
                else items.Add(Info(row.Text, row.Detail, row.Style));
            }
            if (items.Count == 0) items.Add(Info("Nothing to show.", "", "muted"));
            return items;
        }

        private static Card BuildCard()
        {
            K9Career c = CareerService.Current;
            var card = new Card { Created = c.Created };
            if (!c.Created) return card;
            card.Name = c.Name;
            card.Breed = c.Breed;
            card.Specialty = c.Specialty.ToString();
            card.Level = c.Level;
            card.Xp = c.Xp;
            card.Bond = c.Bond;
            int into, size;
            c.LevelProgress(out into, out size);
            card.XpInto = into;
            card.XpSize = size;
            card.Stats = CareerRules.Stats(c.Specialty, c.Level, c.Bond, c.Tracks);
            card.Bonus = CareerService.BonusText();
            card.Status = K9Partner.IsEquipped && K9Partner.IsCareerDog ? "On scene" : "In kennel";
            return card;
        }

        private static void Rebuild()
        {
            _lastBuild = Environment.TickCount;
            var v = new View { Screen = _screen, Officer = Config.TabletOfficerLine };
            v.Card = BuildCard();
            if (unchecked(Environment.TickCount - _statusUntil) < 0) v.Status = _status;
            switch (_screen)
            {
                case Screen.Home: v.Title = "Home"; break;
                case Screen.K9: v.Title = "K9 Unit"; break;
                case Screen.K9Record: v.Title = "Service Record"; break;
                case Screen.K9Create: v.Title = "New K9"; break;
                case Screen.Settings: v.Title = "Settings"; break;
                case Screen.App: { RegisteredApp a = Registry.FindApp(_appId); v.Title = a != null ? a.Title : "App"; break; }
            }
            if (_screen == Screen.Home)
            {
                v.Tiles = Tiles();
                if (_sel >= v.Tiles.Count) _sel = v.Tiles.Count - 1;
                if (_sel < 0) _sel = 0;
            }
            else
            {
                v.Items = BuildItems();
                if (v.Items.Count > 0) ClampSelection(v.Items, 1);
                int visible = Math.Max(3, _listRowsVisible);
                int scroll = _view != null && _view.Screen == _screen ? _view.Scroll : 0;
                if (_sel < scroll) scroll = _sel;
                if (_sel >= scroll + visible) scroll = _sel - visible + 1;
                // Keep a header directly above the selection visible when possible.
                if (scroll > 0 && scroll == _sel && v.Items[scroll - 1].Kind == Kind.Header) scroll--;
                if (scroll > Math.Max(0, v.Items.Count - visible)) scroll = Math.Max(0, v.Items.Count - visible);
                v.Scroll = scroll;
            }
            v.Selected = _sel;
            _view = v;
        }

        // =====================================================================================
        // Render (render thread: draw the View only)
        // =====================================================================================

        [HandleProcessCorruptedStateExceptions]
        [SecurityCritical]
        private static void Render(object sender, GraphicsEventArgs e)
        {
            View v = _view;
            if (!_open || _keyboard || v == null) return;
            try
            {
                Graphics g = e.Graphics;
                Size res = Game.Resolution;
                float s = res.Height / 1080f;
                float W = Math.Min(1000f * s, res.Width * 0.92f);
                float H = 700f * s;
                float x0 = (res.Width - W) / 2f, y0 = (res.Height - H) / 2f;

                K9Ui.Rect(g, x0 - 8f * s, y0 - 8f * s, W + 16f * s, H + 16f * s, K9Ui.Frame);
                K9Ui.Rect(g, x0, y0, W, H, K9Ui.Panel);

                // Header
                K9Ui.Icon(g, "shield", "", x0 + 34f * s, y0 + 33f * s, 1.0f * s, K9Ui.Text, K9Ui.Panel);
                K9Ui.Txt(g, "LSPD Mobile", 20f * s, x0 + 58f * s, y0 + 20f * s, K9Ui.Text);
                if (v.Screen != Screen.Home)
                    K9Ui.Txt(g, "/  " + v.Title, 16f * s, x0 + 64f * s + K9Ui.Width("LSPD Mobile", 20f * s), y0 + 24f * s, K9Ui.Gold);
                K9Ui.TxtRight(g, WorldControl.ClockText, 18f * s, x0 + W - 26f * s, y0 + 12f * s, K9Ui.Text);
                K9Ui.TxtRight(g, WorldControl.DateText, 11f * s, x0 + W - 26f * s, y0 + 40f * s, K9Ui.Muted);
                K9Ui.Rect(g, x0, y0 + 66f * s, W, 1.5f * s, K9Ui.Line);

                // Footer
                float fy = y0 + H - 50f * s;
                K9Ui.Rect(g, x0, fy, W, 1.5f * s, K9Ui.Line);
                float hx = x0 + 26f * s, hy = fy + 17f * s;
                hx = K9Ui.KeyHint(g, "Arrows", "Navigate", hx, hy, s);
                hx = K9Ui.KeyHint(g, "Enter", "Select", hx, hy, s);
                hx = K9Ui.KeyHint(g, "Backspace", v.Screen == Screen.Home ? "Close" : "Back", hx, hy, s);
                K9Ui.KeyHint(g, Config.TabletKey.ToString(), "Close", hx, hy, s);
                if (!string.IsNullOrEmpty(v.Status))
                    K9Ui.TxtRight(g, K9Ui.Fit(v.Status, 12f * s, W * 0.36f), 12f * s, x0 + W - 26f * s, hy, K9Ui.Gold);

                float bx = x0 + 24f * s, by = y0 + 84f * s, bw = W - 48f * s, bh = fy - by - 16f * s;

                switch (v.Screen)
                {
                    case Screen.Home:
                    {
                        float lw = bw * 0.48f;
                        DrawHome(g, v, bx, by, lw, bh, s);
                        DrawCard(g, v.Card, bx + lw + 20f * s, by, bw - lw - 20f * s, bh, s);
                        break;
                    }
                    case Screen.K9:
                    {
                        float lw = bw * 0.46f;
                        DrawCard(g, v.Card, bx, by, lw, bh, s);
                        DrawList(g, v, bx + lw + 20f * s, by, bw - lw - 20f * s, bh, s);
                        break;
                    }
                    default:
                        DrawList(g, v, bx, by, bw, bh, s);
                        break;
                }
            }
            catch (AccessViolationException) { }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_K9] tablet render failed: " + ex.Message);
            }
        }

        private static void DrawHome(Graphics g, View v, float x, float y, float w, float h, float s)
        {
            K9Ui.Txt(g, v.Officer, 15f * s, x + 4f * s, y, K9Ui.Text);
            float top = y + 36f * s;
            float gap = 12f * s;
            float tw = (w - gap) / 2f, th = 104f * s;
            int rowsVisible = Math.Max(1, (int)((h - 36f * s + gap) / (th + gap)));
            int selRow = v.Selected / 2;
            int firstRow = Math.Max(0, selRow - rowsVisible + 1);
            for (int i = 0; i < v.Tiles.Count; i++)
            {
                int row = i / 2 - firstRow;
                if (row < 0 || row >= rowsVisible) continue;
                float tx = x + (i % 2) * (tw + gap), ty = top + row * (th + gap);
                bool sel = i == v.Selected;
                Color bg = sel ? K9Ui.Gold : K9Ui.Tile;
                Color fg = sel ? K9Ui.Ink : K9Ui.Text;
                K9Ui.Rect(g, tx, ty, tw, th, bg);
                Tile t = v.Tiles[i];
                K9Ui.Icon(g, t.Icon, t.Title, tx + tw / 2f, ty + 40f * s, s, fg, bg);
                K9Ui.TxtCenter(g, K9Ui.Fit(t.Title, 15f * s, tw - 12f * s), 15f * s, tx + tw / 2f, ty + th - 32f * s, fg);
            }
            int totalRows = (v.Tiles.Count + 1) / 2;
            if (totalRows > rowsVisible)
                K9Ui.TxtCenter(g, (firstRow + rowsVisible < totalRows ? "more  v" : "^  more"), 11f * s, x + w / 2f, y + h - 14f * s, K9Ui.Muted);
        }

        private static void DrawCard(Graphics g, Card c, float x, float y, float w, float h, float s)
        {
            K9Ui.Rect(g, x, y, w, h, K9Ui.Card);
            float px = x + 18f * s;
            K9Ui.Txt(g, "K9 UNIT", 16f * s, px, y + 14f * s, K9Ui.Gold);
            if (c == null || !c.Created)
            {
                K9Ui.Txt(g, "No K9 yet", 20f * s, px, y + 60f * s, K9Ui.Text);
                K9Ui.Txt(g, "Open K9 Unit to create your partner.", 13f * s, px, y + 92f * s, K9Ui.Muted);
                return;
            }
            float pic = 112f * s;
            float py = y + 46f * s;
            K9Ui.Rect(g, px, py, pic, pic, K9Ui.Tile);
            K9Ui.Rect(g, px, py + pic - 4f * s, pic, 4f * s, K9Ui.Gold);
            K9Ui.Icon(g, "paw", "", px + pic / 2f, py + pic / 2f - 2f * s, 1.6f * s, K9Ui.Gold, K9Ui.Tile);

            float ix = px + pic + 16f * s, iw = x + w - 18f * s - ix;
            K9Ui.Txt(g, K9Ui.Fit(c.Name, 22f * s, iw), 22f * s, ix, py, K9Ui.Text);
            K9Ui.Txt(g, "Level " + c.Level + (c.Level >= CareerRules.MaxLevel ? "  (max)" : ""), 14f * s, ix, py + 34f * s, K9Ui.Gold);
            K9Ui.Bar(g, ix, py + 62f * s, iw, 9f * s, c.XpSize > 0 ? c.XpInto / (float)c.XpSize : 1f, K9Ui.Gold);
            K9Ui.Txt(g, c.XpSize > 0 ? "XP " + c.XpInto.ToString("N0") + " / " + c.XpSize.ToString("N0") : "XP " + c.Xp.ToString("N0"), 12f * s, ix, py + 78f * s, K9Ui.Muted);
            K9Ui.Txt(g, K9Ui.Fit(c.Breed + "  |  " + c.Specialty + "  |  " + c.Status, 11f * s, iw), 11f * s, ix, py + 96f * s, K9Ui.Muted);

            float sy = py + pic + 18f * s;
            K9Ui.Rect(g, x, sy - 8f * s, w, 1.5f * s, K9Ui.Line);
            K9Ui.Txt(g, "STATS", 14f * s, px, sy, K9Ui.Text);
            sy += 30f * s;
            float labelW = 110f * s;
            float barX = px + labelW, barW = x + w - 18f * s - 40f * s - barX;
            float rowH = Math.Min(30f * s, (y + h - 56f * s - sy) / Math.Max(1, c.Stats.Count));
            foreach (var kv in c.Stats)
            {
                K9Ui.Txt(g, kv.Key, 13f * s, px, sy, K9Ui.Text);
                K9Ui.Bar(g, barX, sy + 6f * s, barW, 7f * s, kv.Value / 100f, K9Ui.Gold);
                K9Ui.TxtRight(g, kv.Value.ToString(), 13f * s, x + w - 18f * s, sy, K9Ui.Text);
                sy += rowH;
            }
            K9Ui.Rect(g, x, y + h - 40f * s, w, 1.5f * s, K9Ui.Line);
            K9Ui.Txt(g, K9Ui.Fit(c.Bonus, 11f * s, w * 0.62f), 11f * s, px, y + h - 28f * s, K9Ui.Muted);
            K9Ui.TxtRight(g, "Bond " + c.Bond, 11f * s, x + w - 18f * s, y + h - 28f * s, K9Ui.Muted);
        }

        private static void DrawList(Graphics g, View v, float x, float y, float w, float h, float s)
        {
            float rowH = 34f * s;
            int visible = Math.Max(3, (int)(h / rowH));
            _listRowsVisible = visible;   // read by the fiber on the next build
            int start = Math.Max(0, Math.Min(v.Scroll, Math.Max(0, v.Items.Count - visible)));
            float ry = y;
            for (int i = start; i < v.Items.Count && i < start + visible; i++)
            {
                Item it = v.Items[i];
                bool sel = i == v.Selected && it.Selectable;
                if (it.Kind == Kind.Header)
                {
                    K9Ui.Txt(g, it.Text, 12f * s, x + 6f * s, ry + 12f * s, K9Ui.Gold);
                    if (!string.IsNullOrEmpty(it.Value)) K9Ui.TxtRight(g, K9Ui.Fit(it.Value, 11f * s, w * 0.5f), 11f * s, x + w - 8f * s, ry + 13f * s, K9Ui.Muted);
                    K9Ui.Rect(g, x, ry + rowH - 4f * s, w, 1f * s, K9Ui.Line);
                    ry += rowH;
                    continue;
                }
                if (sel) K9Ui.Rect(g, x, ry + 1f * s, w, rowH - 3f * s, K9Ui.Gold);
                else if (it.Selectable) K9Ui.Rect(g, x, ry + 1f * s, w, rowH - 3f * s, K9Ui.Tile);

                Color fg = sel ? K9Ui.Ink : StyleColor(it.Style, it.Kind == Kind.Info ? K9Ui.Muted : K9Ui.Text);
                Color vg = sel ? K9Ui.Ink : StyleColor(it.Style, it.Kind == Kind.Info ? K9Ui.Text : K9Ui.Muted);
                if (it.Kind == Kind.Toggle && !sel) vg = it.Value == "ON" ? K9Ui.Good : K9Ui.Muted;
                float valueW = string.IsNullOrEmpty(it.Value) ? 0f : Math.Min(K9Ui.Width(it.Value, 14f * s), w * 0.48f);
                K9Ui.Txt(g, K9Ui.Fit(it.Text, 15f * s, w - valueW - 40f * s), 15f * s, x + 14f * s, ry + 7f * s, fg);
                if (valueW > 0f) K9Ui.TxtRight(g, K9Ui.Fit(it.Value, 14f * s, w * 0.48f), 14f * s, x + w - 14f * s, ry + 8f * s, vg);
                ry += rowH;
            }
            if (start > 0) K9Ui.TxtRight(g, "^", 12f * s, x + w, y - 18f * s, K9Ui.Muted);
            if (start + visible < v.Items.Count) K9Ui.TxtRight(g, "more  v", 11f * s, x + w, y + h - 4f * s, K9Ui.Muted);
        }

        private static Color StyleColor(string style, Color fallback)
        {
            switch (style)
            {
                case "gold": return K9Ui.Gold;
                case "good": return K9Ui.Good;
                case "bad": return K9Ui.Bad;
                case "muted": return K9Ui.Muted;
                default: return fallback;
            }
        }
    }
}
