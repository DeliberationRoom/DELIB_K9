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
    /// F18 tablet: an in-car monitor style overlay. It always opens on an iPad-style Home screen (wallpaper, status bar,
    /// widgets and a grid of app icons: K9 Unit, Settings, plus any apps other mods registered through <see cref="TabletApi"/>).
    /// Mouse-driven like the Police Computer's expanded view: a cursor is shown, camera look / attack are disabled while
    /// open, hover highlights and left click activates; the wheel scrolls lists. Keyboard still works: arrows navigate,
    /// Enter selects, Backspace/Esc goes back (Home closes), F18 opens/closes. While open, the bodycam HUD and the
    /// Police Computer patrol monitor are hidden (both restored on close).
    ///
    /// Threading: everything that touches the game (natives, peds, other mods' callbacks) runs on the
    /// tablet GameFiber, which builds an immutable TabletView. The render callback only draws that TabletView.
    /// </summary>
    internal static class Tablet
    {
        internal static readonly TabletRegistry Registry = new TabletRegistry();

        private sealed class KeyState
        {
            public readonly Keys Key;
            public bool Down = true;
            public int Since, LastRepeat;
            public KeyState(Keys key) { Key = key; }
        }

        private static volatile TabletView _view;
        private static volatile bool _open;
        private static volatile bool _keyboard;
        private static GameFiber _fiber;

        private static TabletScreen _screen = TabletScreen.Home;
        private static int _sel;
        private static string _appId;
        private static string _pendingAppId;
        private static string _status = "";
        private static int _statusUntil;
        private static int _lastBuild;
        private static List<AppRow> _appRows = new List<AppRow>();
        private static string _appError;
        private static int _lastAppPoll = int.MinValue / 2;
        private static int _listRowsVisible = TabletLayout.ListRows(TabletLayout.ContentH);

        // Mouse (RawCanvasUI / MDT style): position in screen pixels for the render thread, hover zone for the view.
        private const ulong SetMouseCursorActiveThisFrame = 0xAAE7CE1D63167423;
        private static volatile bool _cursorOn;
        private static float _curX = -1f, _curY = -1f;
        private static float _lastMx = -1f, _lastMy = -1f;
        private static bool _leftWasDown = true;
        private static int _hoverZone;
        // Wheel scrolling: the list keeps its own scroll offset; keyboard navigation pulls it back to the selection.
        private static int _scroll;
        private static bool _followSel = true;
        private static int _wheelAccum;
        private static int _homeWheelPage = -1;   // >= 0 while the wheel has turned the home grid to another page
        // Screen size, read on the fiber only (the render thread must never call Game.Resolution).
        private static float _resW = 1920f, _resH = 1080f;

        // HUD Layout editor (Settings > HUD LAYOUT > Edit HUD Layout): while active the tablet frame is hidden and the
        // installed DELIB HUD mods are shown as draggable frames with a Save / Cancel / Reset Defaults toolbar.
        private static HudLayoutEditor _hudEdit;
        private static DelibHudLayout _hudEditBase;
        private static volatile HudEditView _editView;
        private static int _editHover = -1, _editToolbarHover = HudLayoutEditor.ToolbarNone;
        private static string _editStatus = "";
        private static int _editStatusUntil;
        private static readonly HudEditRenderer EditRenderer = new HudEditRenderer();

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
        private static readonly int[] BlockedControls = { 27, 172, 173, 174, 175, 176, 177, 178, 179, 180, 181, 187, 188, 189, 190, 191, 194, 199, 200, 201, 202,
            // camera look, attack / aim / melee, weapon wheel and weapon scroll, vehicle and passenger aim / attack
            1, 2, 14, 15, 16, 17, 24, 25, 37, 44, 45, 68, 69, 70, 91, 92, 99, 100, 106, 114, 140, 141, 142, 257, 263, 264, 331 };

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
            try { Gfx.Dispose(); } catch { }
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
            _screen = TabletScreen.Home;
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
                SuppressOverlays(true);
                _leftWasDown = true;          // a click still held from opening never activates anything
                _scroll = 0; _followSel = true; _wheelAccum = 0; _homeWheelPage = -1;
                try { Game.GetMouseState(); } catch { }   // prime the wheel delta so an old notch is not replayed
                _lastMx = _lastMy = -1f;
                _hoverZone = 0;
                Rebuild();
                while (_open)
                {
                    if (_keyboard) { _cursorOn = false; GameFiber.Yield(); continue; }
                    if (Main.IsInputBlocked()) { _open = false; break; }
                    DisableControls();
                    ReadResolution();
                    if (_hudEdit != null)
                    {
                        HudEditTick();
                        GameFiber.Yield();
                        continue;
                    }

                    if (_pendingAppId != null)
                    {
                        string id = _pendingAppId;
                        _pendingAppId = null;
                        if (Registry.FindApp(id) != null) OpenApp(id);
                        else if (id == "k9") Go(TabletScreen.K9);
                        else if (id == "settings") Go(TabletScreen.Settings);
                    }

                    bool input = HandleInput();
                    if (_open && HandleMouse()) input = true;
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
                _cursorOn = false;
                _view = null;
                _hudEdit = null;
                _hudEditBase = null;
                _editView = null;
                SuppressOverlays(false);
            }
        }

        /// <summary>Hide the bodycam HUD and the Police Computer patrol monitor while the tablet is up (both restore on close).</summary>
        private static void SuppressOverlays(bool on)
        {
            try { BodycamBridge.SetHudSuppressed(on); } catch (Exception ex) { Game.LogTrivial("[DELIB_K9] bodycam HUD suppress failed: " + ex.Message); }
            try { PoliceComputerBridge.SetMonitorSuppressed(on); } catch (Exception ex) { Game.LogTrivial("[DELIB_K9] patrol monitor suppress failed: " + ex.Message); }
        }

        // =====================================================================================
        // Mouse
        // =====================================================================================

        /// <summary>Cursor, hover and click. Returns true when the view should rebuild.</summary>
        private static bool HandleMouse()
        {
            float mx, my;
            Size res;
            try
            {
                NativeFunction.CallByHash<int>(SetMouseCursorActiveThisFrame);
                res = Game.Resolution;
                mx = NativeFunction.Natives.GET_CONTROL_NORMAL<float>(0, 239) * res.Width;
                my = NativeFunction.Natives.GET_CONTROL_NORMAL<float>(0, 240) * res.Height;
            }
            catch { _cursorOn = false; return false; }
            _curX = mx; _curY = my; _cursorOn = true;

            bool moved = Math.Abs(mx - _lastMx) > 0.5f || Math.Abs(my - _lastMy) > 0.5f;
            _lastMx = mx; _lastMy = my;
            bool left = false;
            try { left = Game.GetMouseState().IsLeftButtonDown; } catch { }
            bool click = left && !_leftWasDown;
            _leftWasDown = left;
            int wheel = ReadWheel();
            if (!moved && !click && wheel == 0) return false;

            float lx, ly;
            TabletLayout.ToLogical(res.Width, res.Height, mx, my, out lx, out ly);
            int zone = 0;
            bool changed = false;

            if (_screen == TabletScreen.Home)
            {
                List<TabletTile> tiles = Tiles();
                int pages = TabletLayout.HomePages(tiles.Count);
                int page = _homeWheelPage >= 0 ? Math.Min(_homeWheelPage, pages - 1) : TabletLayout.PageOf(_sel);
                if (wheel != 0 && pages > 1)
                {
                    int np = Math.Max(0, Math.Min(pages - 1, page + wheel));
                    if (np != page) { _homeWheelPage = np; page = np; changed = true; }
                }
                int hit = TabletLayout.HomeHit(lx, ly, tiles.Count, page);
                if (TabletLayout.K9Widget.Contains(lx, ly)) zone = 3;
                else if (TabletLayout.HomeBarHit.Contains(lx, ly)) zone = 2;
                if (moved && hit >= 0 && hit != _sel) { _sel = hit; _homeWheelPage = -1; changed = true; }
                if (click)
                {
                    if (hit >= 0) { K9Ui.PlayFrontend("SELECT", "HUD_FRONTEND_DEFAULT_SOUNDSET"); _sel = hit; _homeWheelPage = -1; OpenTile(tiles[hit]); zone = 0; changed = true; }
                    else if (zone == 3) { K9Ui.PlayFrontend("SELECT", "HUD_FRONTEND_DEFAULT_SOUNDSET"); Go(TabletScreen.K9); zone = 0; changed = true; }
                }
            }
            else
            {
                if (TabletLayout.HomeButton.Contains(lx, ly)) zone = 1;
                else if (TabletLayout.HomeBarHit.Contains(lx, ly)) zone = 2;
                LRect area = _screen == TabletScreen.K9 ? TabletLayout.SideList : TabletLayout.FullList;
                TabletView view = _view;
                int scroll = view != null && view.Screen == _screen ? view.Scroll : 0;
                List<TabletItem> items = (moved || click || wheel != 0) ? BuildItems() : null;
                // Wheel anywhere over the tablet scrolls its list (the side list on the K9 screen, the full list elsewhere).
                if (wheel != 0 && items != null && lx >= 0f && ly >= 0f && lx <= TabletLayout.ScreenW && ly <= TabletLayout.ScreenH)
                {
                    int visible = Math.Max(3, TabletLayout.ListRows(area.H));
                    int ns = TabletLayout.ScrollBy(scroll, wheel, TabletLayout.WheelRows, items.Count, visible);
                    if (ns != scroll) { _scroll = ns; _followSel = false; scroll = ns; changed = true; }
                }
                int idx = items == null ? -1 : TabletLayout.ListHit(area, scroll, items.Count, lx, ly);
                if (idx >= 0 && !items[idx].Selectable) idx = -1;
                if (moved && idx >= 0 && idx != _sel) { _sel = idx; changed = true; }
                if (click)
                {
                    if (zone == 1) { K9Ui.PlayFrontend("BACK", "HUD_FRONTEND_DEFAULT_SOUNDSET"); Back(); zone = 0; changed = true; }
                    else if (zone == 2) { K9Ui.PlayFrontend("BACK", "HUD_FRONTEND_DEFAULT_SOUNDSET"); Go(TabletScreen.Home); zone = 0; changed = true; }
                    else if (idx >= 0)
                    {
                        _sel = idx;
                        TabletItem it = items[idx];
                        K9Ui.PlayFrontend("SELECT", "HUD_FRONTEND_DEFAULT_SOUNDSET");
                        int d = it.Kind == TabletKind.Cycle ? TabletLayout.CycleHit(area, lx) : 0;
                        if (d != 0 && it.Cycle != null) Run(() => it.Cycle(d));
                        else if (it.Enter != null) Run(it.Enter);
                        else if (it.Kind == TabletKind.Cycle && it.Cycle != null) Run(() => it.Cycle(1));
                        changed = true;
                    }
                }
            }
            if (zone != _hoverZone) { _hoverZone = zone; changed = true; }
            return changed;
        }

        /// <summary>
        /// Mouse wheel notches this frame, positive = wheel down (scroll toward the end of the list). Reads RAGE's raw
        /// wheel delta first (the cursor scroll controls 241/242 do not fire reliably while the tablet blocks controls),
        /// then falls back to the cursor scroll and weapon-scroll controls, including their disabled state.
        /// </summary>
        private static int ReadWheel()
        {
            int up = 0;
            try
            {
                int delta = Game.GetMouseState().MouseWheelDelta;
                up = TabletLayout.WheelNotches(delta, ref _wheelAccum);
            }
            catch { }
            if (up == 0)
            {
                try
                {
                    // 241/242 cursor scroll up/down, 15/17 weapon wheel prev / select previous weapon (wheel up), 14/16 next (wheel down)
                    if (Pressed(241) || Pressed(15) || Pressed(17)) up = 1;
                    else if (Pressed(242) || Pressed(14) || Pressed(16)) up = -1;
                }
                catch { }
            }
            return -up;
        }

        private static bool Pressed(int control)
        {
            return NativeFunction.Natives.IS_DISABLED_CONTROL_JUST_PRESSED<bool>(0, control) || NativeFunction.Natives.IS_CONTROL_JUST_PRESSED<bool>(0, control);
        }

        /// <summary>Backspace / Esc / header button: up one level, Home closes.</summary>
        private static void Back()
        {
            switch (_screen)
            {
                case TabletScreen.Home: _open = false; break;
                case TabletScreen.K9Record:
                case TabletScreen.K9Create: Go(TabletScreen.K9); break;
                default: Go(TabletScreen.Home); break;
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
            if (up || down || left || right || enter) { _followSel = true; _homeWheelPage = -1; }
            if (enter) K9Ui.PlayFrontend("SELECT", "HUD_FRONTEND_DEFAULT_SOUNDSET");
            if (back) K9Ui.PlayFrontend("BACK", "HUD_FRONTEND_DEFAULT_SOUNDSET");

            if (back)
            {
                Back();
                return true;
            }

            if (_screen == TabletScreen.Home)
            {
                List<TabletTile> tiles = Tiles();
                int n = tiles.Count;
                if (n == 0) return true;
                _sel = TabletLayout.HomeMove(_sel, n, left ? -1 : right ? 1 : 0, up ? -1 : down ? 1 : 0);
                if (enter) OpenTile(tiles[_sel]);
                return true;
            }

            List<TabletItem> items = BuildItems();
            if (items.Count == 0) return true;
            ClampSelection(items, 1);
            if (up) Move(items, -1);
            if (down) Move(items, 1);
            TabletItem it = items[_sel];
            if ((left || right) && it.Kind == TabletKind.Cycle && it.Cycle != null) Run(() => it.Cycle(left ? -1 : 1));
            if (enter)
            {
                if (it.Enter != null) Run(it.Enter);
                else if (it.Kind == TabletKind.Cycle && it.Cycle != null) Run(() => it.Cycle(1));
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

        private static void ClampSelection(List<TabletItem> items, int dir)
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

        private static void Move(List<TabletItem> items, int dir)
        {
            int j = _sel;
            for (int step = 0; step < items.Count; step++)
            {
                j += dir;
                if (j < 0 || j >= items.Count) return;   // no wrap: stop at the ends
                if (items[j].Selectable) { _sel = j; return; }
            }
        }

        private static void Go(TabletScreen screen)
        {
            TabletScreen from = _screen;
            _screen = screen;
            _hoverZone = 0;
            _scroll = 0; _followSel = true; _homeWheelPage = -1;
            _sel = 0;
            _cConfirm = false;
            if (screen == TabletScreen.Settings)
            {
                _hour = WorldControl.Hour;
                _minute = WorldControl.Minute - WorldControl.Minute % 5;
            }
            if (screen == TabletScreen.Home && from != TabletScreen.Home)
            {
                // Return to the tile we came from.
                List<TabletTile> tiles = Tiles();
                string id = from == TabletScreen.Settings ? "settings" : from == TabletScreen.App ? _appId : "k9";
                int idx = tiles.FindIndex(t => t.Id == id);
                _sel = idx >= 0 ? idx : 0;
            }
        }

        private static void OpenTile(TabletTile t)
        {
            if (t.Id == "k9") Go(TabletScreen.K9);
            else if (t.Id == "settings") Go(TabletScreen.Settings);
            else OpenApp(t.Id);
        }

        private static void OpenApp(string id)
        {
            _appId = id;
            _appRows = new List<AppRow>();
            _appError = null;
            _lastAppPoll = int.MinValue / 2;
            Go(TabletScreen.App);
        }

        private static List<TabletTile> Tiles()
        {
            var tiles = new List<TabletTile>
            {
                new TabletTile { Id = "k9", Title = "K9 Unit", Upper = "K9 UNIT", Icon = "paw", Desc = "Partner, controls and service record" },
                new TabletTile { Id = "settings", Title = "Settings", Upper = "SETTINGS", Icon = "gear", Desc = "Weather, time and mod toggles" },
            };
            foreach (RegisteredApp a in Registry.Apps())
                if (!a.Disabled) tiles.Add(new TabletTile { Id = a.Id, Title = a.Title, Upper = (a.Title ?? "").ToUpperInvariant(), Icon = a.Icon, Desc = "DELIB mod app" });
            return tiles;
        }

        // =====================================================================================
        // Screens (built on the fiber)
        // =====================================================================================

        private static TabletItem Header(string text, string value = "") { return new TabletItem { Text = text, Value = value, Kind = TabletKind.Header }; }
        private static TabletItem Info(string text, string value = "", string style = "") { return new TabletItem { Text = text, Value = value, Kind = TabletKind.Info, Style = style }; }
        private static TabletItem Act(string text, Action a, string value = "", string style = "") { return new TabletItem { Text = text, Value = value, Kind = TabletKind.Action, Enter = a, Style = style }; }
        private static TabletItem Cyc(string text, string value, Action<int> cycle, Action enter = null) { return new TabletItem { Text = text, Value = value, Kind = TabletKind.Cycle, Cycle = cycle, Enter = enter }; }
        private static TabletItem Tog(string text, bool? on, Action a) { return new TabletItem { Text = text, Value = on == null ? "--" : on.Value ? "ON" : "OFF", Kind = TabletKind.Toggle, Enter = a, Style = on == true ? "good" : "" }; }

        private static List<TabletItem> BuildItems()
        {
            switch (_screen)
            {
                case TabletScreen.K9: return K9Items();
                case TabletScreen.K9Record: return RecordItems();
                case TabletScreen.K9Create: return CreateItems();
                case TabletScreen.Settings: return SettingsItems();
                case TabletScreen.App: return AppItems();
                default: return new List<TabletItem>();
            }
        }

        private static List<TabletItem> K9Items()
        {
            var items = new List<TabletItem>();
            K9Career c = CareerService.Current;
            bool equipped = K9Partner.IsEquipped;
            if (!c.Created)
            {
                items.Add(Header("NO K9 YET"));
                items.Add(Info("Create your career partner. Name, breed and", "", "muted"));
                items.Add(Info("specialty are permanent once created.", "", "muted"));
                items.Add(Act("Create your K9", () => { _cName = ""; _cBreed = 0; _cSpec = Specialty.Bite; Go(TabletScreen.K9Create); }, "", "gold"));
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
            items.Add(Act("Service Record", () => Go(TabletScreen.K9Record)));
            return items;
        }

        private static List<TabletItem> RecordItems()
        {
            K9Career c = CareerService.Current;
            var items = new List<TabletItem>();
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
            items.Add(Act("Back", () => Go(TabletScreen.K9)));
            return items;
        }

        private static List<TabletItem> CreateItems()
        {
            var items = new List<TabletItem>();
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
                if (CareerService.Create(_cName, CareerRules.Breeds[_cBreed].Name, _cSpec, out err)) Go(TabletScreen.K9);
                else SetStatus(err);
            }, "", "gold"));
            items.Add(Act("Cancel", () => Go(TabletScreen.K9)));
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

        private static List<TabletItem> SettingsItems()
        {
            TabletSettings s = WorldControl.Settings;
            var items = new List<TabletItem>();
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

            AddHudLayoutItems(items);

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

        // =====================================================================================
        // HUD Layout editor
        // =====================================================================================

        private static void AddHudLayoutItems(List<TabletItem> items)
        {
            List<string> installed = HudLayoutBridge.Installed(false);
            items.Add(Header("HUD LAYOUT", installed.Count + " of " + DelibHudLayout.Mods.Length + " HUD mods installed"));
            if (installed.Count == 0)
            {
                items.Add(Info("No DELIB HUD mods found in plugins\\LSPDFR.", "", "muted"));
                return;
            }
            DelibHudLayout saved = HudLayoutBridge.LoadCached();
            foreach (string mod in installed)
                items.Add(Info(DelibHudLayout.DisplayName(mod), saved.Has(mod) ? "Custom spot" : "Default spot"));
            var missing = new List<string>();
            foreach (string mod in DelibHudLayout.Mods)
                if (!installed.Contains(mod)) missing.Add(DelibHudLayout.DisplayName(mod));
            if (missing.Count > 0) items.Add(Info("Not installed: " + string.Join(", ", missing.ToArray()), "", "muted"));
            items.Add(Act("Edit HUD Layout", BeginHudEdit, "drag on screen", "gold"));
        }

        private static void ReadResolution()
        {
            try
            {
                Size r = Game.Resolution;
                if (r.Width >= 320 && r.Height >= 240) { _resW = r.Width; _resH = r.Height; }
            }
            catch { }
        }

        private static void BeginHudEdit()
        {
            List<string> installed = HudLayoutBridge.Installed(true);
            if (installed.Count == 0) { SetStatus("No DELIB HUD mods installed."); return; }
            ReadResolution();
            _hudEditBase = HudLayoutBridge.Load();
            _hudEdit = new HudLayoutEditor(_hudEditBase, installed, _resW, _resH, mod => HudLayoutBridge.ReportedSize(mod));
            _editHover = -1;
            _editToolbarHover = HudLayoutEditor.ToolbarNone;
            _editStatus = "";
            _leftWasDown = true;          // the click that pressed the button never grabs a box
            _view = null;
            // Show the real overlays underneath while editing; they are hidden again when the tablet comes back.
            SuppressOverlays(false);
            BuildEditView();
        }

        private static void EndHudEdit(string status)
        {
            _hudEdit = null;
            _hudEditBase = null;
            _editView = null;
            _leftWasDown = true;
            SuppressOverlays(true);
            if (_screen != TabletScreen.Settings) Go(TabletScreen.Settings);
            if (!string.IsNullOrEmpty(status)) SetStatus(status);
            Rebuild();
        }

        private static void SetEditStatus(string text)
        {
            _editStatus = text ?? "";
            _editStatusUntil = Environment.TickCount + 3000;
        }

        private static void SaveHudEdit(bool stay)
        {
            HudLayoutEditor ed = _hudEdit;
            if (ed == null) return;
            DelibHudLayout layout = ed.ToLayout(_hudEditBase);
            string err;
            if (!HudLayoutBridge.Save(layout, out err))
            {
                K9Ui.PlayFrontend("ERROR", "HUD_FRONTEND_DEFAULT_SOUNDSET");
                SetEditStatus("Could not save the layout: " + err);
                return;
            }
            ed.MarkSaved();
            _hudEditBase = layout;
            K9Ui.PlayFrontend("SELECT", "HUD_FRONTEND_DEFAULT_SOUNDSET");
            if (stay) SetEditStatus("Defaults restored and saved.");
            else EndHudEdit("HUD layout saved.");
        }

        /// <summary>One fiber tick of the editor: cursor, drag, toolbar and keys. Never touches the render thread.</summary>
        private static void HudEditTick()
        {
            HudLayoutEditor ed = _hudEdit;
            if (ed == null) return;
            bool enter = Hit(KEnter, false), back = Hit(KBack, false) | Hit(KEsc, false);
            Hit(KUp, false); Hit(KDown, false); Hit(KLeft, false); Hit(KRight, false);
            if (back) { K9Ui.PlayFrontend("BACK", "HUD_FRONTEND_DEFAULT_SOUNDSET"); EndHudEdit("HUD layout unchanged."); return; }
            if (enter) { SaveHudEdit(false); return; }

            float mx, my;
            try
            {
                NativeFunction.CallByHash<int>(SetMouseCursorActiveThisFrame);
                mx = NativeFunction.Natives.GET_CONTROL_NORMAL<float>(0, 239) * _resW;
                my = NativeFunction.Natives.GET_CONTROL_NORMAL<float>(0, 240) * _resH;
                _curX = mx; _curY = my; _cursorOn = true;
            }
            catch { _cursorOn = false; BuildEditView(); return; }
            bool left = false;
            try { left = Game.GetMouseState().IsLeftButtonDown; } catch { }
            bool click = left && !_leftWasDown;
            bool release = !left && _leftWasDown;
            _leftWasDown = left;

            _editToolbarHover = HudLayoutEditor.ToolbarHit(mx, my, ed.ResW, ed.ResH);
            if (click)
            {
                if (_editToolbarHover == HudLayoutEditor.ToolbarSave) { SaveHudEdit(false); return; }
                if (_editToolbarHover == HudLayoutEditor.ToolbarCancel) { K9Ui.PlayFrontend("BACK", "HUD_FRONTEND_DEFAULT_SOUNDSET"); EndHudEdit("HUD layout unchanged."); return; }
                if (_editToolbarHover == HudLayoutEditor.ToolbarReset) { ed.ResetDefaults(); SaveHudEdit(true); BuildEditView(); return; }
                if (!HudLayoutEditor.InToolbar(mx, my, ed.ResW, ed.ResH) && ed.BeginDrag(mx, my)) K9Ui.PlayFrontend("NAV_UP_DOWN", "HUD_FRONTEND_DEFAULT_SOUNDSET");
            }
            else if (left && ed.DraggingIndex >= 0) ed.DragTo(mx, my);
            if (release) ed.EndDrag();
            _editHover = ed.DraggingIndex >= 0 ? ed.DraggingIndex : ed.HitTest(mx, my);
            BuildEditView();
        }

        private static void BuildEditView()
        {
            HudLayoutEditor ed = _hudEdit;
            if (ed == null) { _editView = null; return; }
            _editView = new HudEditView
            {
                ResW = ed.ResW,
                ResH = ed.ResH,
                Boxes = ed.Snapshot(),
                Hover = _editHover,
                Drag = ed.DraggingIndex,
                ToolbarHover = _editToolbarHover,
                Dirty = ed.Dirty,
                Status = unchecked(Environment.TickCount - _editStatusUntil) < 0 ? _editStatus : "",
                CursorX = _curX,
                CursorY = _curY,
                CursorOn = _cursorOn,
            };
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

        private static List<TabletItem> AppItems()
        {
            var items = new List<TabletItem>();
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

        private static TabletCard BuildCard()
        {
            K9Career c = CareerService.Current;
            var card = new TabletCard { Created = c.Created };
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
            card.OnScene = K9Partner.IsEquipped && K9Partner.IsCareerDog;
            card.Status = card.OnScene ? "On scene" : "In kennel";
            card.LevelText = "LEVEL " + c.Level + (c.Level >= CareerRules.MaxLevel ? "  (MAX)" : "");
            card.XpText = size > 0 ? "XP " + into.ToString("N0") + " / " + size.ToString("N0") : "XP " + c.Xp.ToString("N0");
            card.BondText = "BOND " + c.Bond;
            return card;
        }

        private static void Rebuild()
        {
            _lastBuild = Environment.TickCount;
            TabletSettings ws = WorldControl.Settings;
            var v = new TabletView
            {
                Screen = _screen,
                Officer = Config.TabletOfficerLine,
                Clock = WorldControl.ClockText,
                Date = WorldControl.DateText,
                CloseKey = Config.TabletKey.ToString(),
                ResW = _resW,
                ResH = _resH,
            };
            v.Card = BuildCard();
            v.Tiles = Tiles();
            v.StripWeather = ws.LastWeather.Length > 0 ? WeatherLabel(ws.LastWeather) : "--";
            v.StripK9 = v.Card.Created ? v.Card.Name : "None";
            if (unchecked(Environment.TickCount - _statusUntil) < 0) v.Status = _status;

            string activeId = null;
            switch (_screen)
            {
                case TabletScreen.Home: v.Title = "Home"; v.Crumb = "HOME"; break;
                case TabletScreen.K9: v.Title = "K9 unit"; v.Crumb = "K9 UNIT"; activeId = "k9"; break;
                case TabletScreen.K9Record: v.Title = "Service record"; v.Crumb = "K9 UNIT  /  SERVICE RECORD"; activeId = "k9"; break;
                case TabletScreen.K9Create: v.Title = "New K9 partner"; v.Crumb = "K9 UNIT  /  NEW K9"; activeId = "k9"; break;
                case TabletScreen.Settings: v.Title = "Settings"; v.Crumb = "SETTINGS"; activeId = "settings"; break;
                case TabletScreen.App:
                {
                    RegisteredApp a = Registry.FindApp(_appId);
                    v.Title = a != null ? a.Title : "App";
                    v.Crumb = v.Title.ToUpperInvariant();
                    activeId = _appId;
                    break;
                }
            }

            if (_screen == TabletScreen.Settings) { v.PillText = ws.FreezeTime ? "TIME FROZEN" : "WORLD CONTROL"; v.PillTone = ws.FreezeTime ? 2 : 0; }
            else if (_screen == TabletScreen.App) { v.PillText = _appError != null ? "APP ERROR" : "MOD APP"; v.PillTone = _appError != null ? 3 : 0; }
            else if (!v.Card.Created) { v.PillText = "NO K9 YET"; v.PillTone = 2; }
            else { v.PillText = v.Card.OnScene ? "K9 ON SCENE" : "K9 IN KENNEL"; v.PillTone = v.Card.OnScene ? 1 : 0; }

            int ai = activeId == null ? -1 : v.Tiles.FindIndex(t => t.Id == activeId);
            v.NavActive = ai >= 0 ? ai + 1 : 0;

            if (_screen == TabletScreen.Home)
            {
                if (_sel >= v.Tiles.Count) _sel = v.Tiles.Count - 1;
                if (_sel < 0) _sel = 0;
                v.NavFocus = v.Tiles.Count > 0 ? _sel + 1 : -1;
            }
            else
            {
                v.Items = BuildItems();
                foreach (TabletItem it in v.Items)
                    if (it.Kind == TabletKind.Cycle) it.Chip = TabletLayout.CycleChip(it.Value);
                if (v.Items.Count > 0) ClampSelection(v.Items, 1);
                int visible = Math.Max(3, _listRowsVisible);
                int scroll;
                if (_followSel)
                {
                    int prev = _view != null && _view.Screen == _screen ? _view.Scroll : 0;
                    // Keep a header directly above the selection visible when possible.
                    bool headerAbove = _sel > 0 && _sel < v.Items.Count && v.Items[_sel - 1].Kind == TabletKind.Header;
                    scroll = TabletLayout.FollowSelection(prev, _sel, v.Items.Count, visible, headerAbove);
                }
                else scroll = TabletLayout.ClampScroll(_scroll, v.Items.Count, visible);   // wheel scrolled away from the selection
                _scroll = scroll;
                v.Scroll = scroll;
                v.Adjust = v.Items.Count > 0 && _sel < v.Items.Count && v.Items[_sel].Kind == TabletKind.Cycle;
            }
            v.Selected = _sel;
            v.BackLabel = _screen == TabletScreen.K9Record || _screen == TabletScreen.K9Create ? "K9 Unit" : "Home";
            v.HoverZone = _hoverZone;
            v.HomePage = _homeWheelPage >= 0 ? Math.Min(_homeWheelPage, TabletLayout.HomePages(v.Tiles.Count) - 1) : TabletLayout.PageOf(_sel);
            _view = v;
        }

        // =====================================================================================
        // Render (render thread: draw the View only; fades in and out)
        // =====================================================================================

        private static readonly TabletRenderer Renderer = new TabletRenderer();
        private static readonly RageTabletGfx Gfx = new RageTabletGfx();
        private static bool _wasVisible, _renderFailLogged;
        private static int _shownAt, _hiddenAt;
        private static TabletView _ghost;

        [HandleProcessCorruptedStateExceptions]
        [SecurityCritical]
        private static void Render(object sender, GraphicsEventArgs e)
        {
            int now = Environment.TickCount;
            HudEditView ev = _editView;
            if (_open && ev != null && !_keyboard)
            {
                // HUD Layout editor owns the screen; the tablet frame is hidden until it closes.
                _wasVisible = false;
                _ghost = null;
                try
                {
                    lock (Gfx.Lock)
                    {
                        Gfx.Begin(e.Graphics);
                        EditRenderer.Draw(Gfx, ev);
                    }
                }
                catch (AccessViolationException) { }
                catch (Exception ex)
                {
                    if (!_renderFailLogged) { _renderFailLogged = true; Game.LogTrivial("[DELIB_K9] HUD layout editor render failed: " + ex); }
                }
                return;
            }
            TabletView v = _view;
            float anim;
            if (_open)
            {
                if (_keyboard || v == null) { _wasVisible = false; return; }   // on-screen keyboard owns the screen
                if (!_wasVisible) { _wasVisible = true; _shownAt = now; Renderer.ResetAnimation(); }
                _ghost = v;
                anim = unchecked(now - _shownAt) / TabletLayout.FadeInMs;
                if (anim > 1f) anim = 1f;
            }
            else
            {
                if (_wasVisible) { _wasVisible = false; _hiddenAt = now; }
                if (_ghost == null) return;
                // No fade-out over the slow-mo Send picker or the look-at marker: they own the screen straight away.
                if (K9SendPicker.Active || K9Targeting.Active) { _ghost = null; return; }
                float t = unchecked(now - _hiddenAt) / TabletLayout.FadeOutMs;
                if (t >= 1f || t < 0f) { _ghost = null; return; }
                v = _ghost;
                anim = 1f - t;
            }
            try
            {
                // Render thread: screen size comes from the view the fiber built (no Game.Resolution here).
                float rw = v.ResW >= 320f ? v.ResW : 1920f, rh = v.ResH >= 240f ? v.ResH : 1080f;
                lock (Gfx.Lock)
                {
                    Gfx.Begin(e.Graphics);
                    bool cur = _open && _cursorOn && !_keyboard;
                    Renderer.Draw(Gfx, v, rw, rh, anim, now, _curX, _curY, cur);
                }
            }
            catch (AccessViolationException) { }
            catch (Exception ex)
            {
                if (!_renderFailLogged) { _renderFailLogged = true; Game.LogTrivial("[DELIB_K9] tablet render failed: " + ex); }
            }
        }
    }
}
