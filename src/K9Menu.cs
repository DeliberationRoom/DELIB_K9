using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.ExceptionServices;
using System.Security;
using System.Windows.Forms;
using Rage;

namespace DELIB_K9
{
    internal static class K9Menu
    {
        private static bool _open;
        private static bool _keyCapture;
        private static string _captureCommand;
        private static int _selected;
        private static bool _wasUp;
        private static bool _wasDown;
        private static bool _wasEnter;
        private static bool _wasEscape;
        private static bool _wasBack;
        private static bool _keybindMode;
        private static GameFiber _fiber;

        internal static bool Open
        {
            get { return _open; }
        }

        internal static void Toggle()
        {
            if (_open) { Close(); return; }
            _open = true;
            _selected = 0;
            // Swallow the keys that may still be held from opening the menu.
            _wasUp = _wasDown = _wasEnter = _wasEscape = _wasBack = true;
            Fibers.SafeAbort(ref _fiber);
            _fiber = GameFiber.StartNew(UpdateLoop, "DELIB_K9 menu");
        }

        internal static void Close()
        {
            _open = false;
            _keyCapture = false;
            _keybindMode = false;
            Fibers.SafeAbort(ref _fiber);
        }

        /// <summary>Close from inside the menu fiber: just end the loop (aborting ourselves would kill the caller).</summary>
        private static void CloseFromMenu()
        {
            _open = false;
            _keyCapture = false;
            _keybindMode = false;
        }

        internal static void Initialize()
        {
            Game.RawFrameRender += Render;
        }

        internal static void Cleanup()
        {
            Close();
            Game.RawFrameRender -= Render;
        }

        private static void UpdateLoop()
        {
            while (_open)
            {
                if (_keyCapture)
                {
                    Keys captured = CaptureKey();
                    if (captured != Keys.None)
                    {
                        ApplyCapture(_captureCommand, captured);
                        _keyCapture = false;
                        _captureCommand = null;
                    }
                    if (Game.IsKeyDownRightNow(Keys.Escape))
                    {
                        _keyCapture = false;
                        _captureCommand = null;
                    }
                }
                else
                {
                    bool up = Game.IsKeyDownRightNow(Keys.Up);
                    bool down = Game.IsKeyDownRightNow(Keys.Down);
                    bool enter = Game.IsKeyDownRightNow(Keys.Enter);
                    bool escape = Game.IsKeyDownRightNow(Keys.Escape);
                    bool back = Game.IsKeyDownRightNow(Keys.Back);
                    List<string> items = Items();
                    if (_selected >= items.Count) _selected = 0;

                    if (up && !_wasUp) _selected = (_selected - 1 + items.Count) % items.Count;
                    if (down && !_wasDown) _selected = (_selected + 1) % items.Count;
                    if (enter && !_wasEnter) Activate(items[_selected]);
                    if ((escape && !_wasEscape) || (back && !_wasBack))
                    {
                        if (_keybindMode && !_keyCapture)
                        {
                            _keybindMode = false;
                            _selected = 0;
                        }
                        else CloseFromMenu();
                    }

                    _wasUp = up;
                    _wasDown = down;
                    _wasEnter = enter;
                    _wasEscape = escape;
                    _wasBack = back;
                }
                GameFiber.Sleep(25);
            }
        }

        private static List<string> Items()
        {
            var items = new List<string>();
            if (_keybindMode)
            {
                items.Add("Follow: " + KeyName(Config.FollowKey));
                items.Add("Stay: " + KeyName(Config.StayKey));
                items.Add("TargetPed: " + KeyName(Config.TargetPedKey));
                items.Add("TargetVehicle: " + KeyName(Config.TargetVehicleKey));
                items.Add("Bite: " + KeyName(Config.BiteKey));
                items.Add("Release: " + KeyName(Config.ReleaseKey));
                items.Add("Remove: " + KeyName(Config.RemoveKey));
                items.Add("Back");
                return items;
            }
            if (!K9Partner.IsEquippedCached)
            {
                if (CareerService.HasDog)
                    items.Add("Deploy " + CareerService.Current.Name + " (" + CareerService.Current.Specialty + ", L" + CareerService.Level + ")");
                else
                {
                    items.Add("Equip Bite K9 - German Shepherd");
                    items.Add("Equip Drug K9 - Labrador");
                }
            }
            else
            {
                items.Add("Follow");
                items.Add("Stay");
                if (K9Partner.Type == DogType.Bite)
                {
                    items.Add("Send: slow-mo pick");
                    items.Add("Target Ped and Bite");
                }
                items.Add("Recall");
                if (K9Partner.Type == DogType.Drug)
                {
                    items.Add("Sniff nearest");
                    items.Add("Sniff what I'm looking at");
                }
                items.Add("Release Bite");
                items.Add("Remove K9");
            }
            items.Add("Drug Indicator: " + Config.DrugIndicator);
            items.Add("Keybind Settings");
            items.Add("Open Tablet (" + Config.TabletKey + ")");
            items.Add("Close");
            return items;
        }

        private static void Activate(string item)
        {
            if (_keybindMode)
            {
                if (item == "Back")
                {
                    _keybindMode = false;
                    _selected = 0;
                    return;
                }
                int separator = item.IndexOf(':');
                if (separator > 0)
                {
                    _captureCommand = item.Substring(0, separator).Trim();
                    _keyCapture = true;
                }
                return;
            }
            if (item.StartsWith("Deploy ")) { K9Partner.Equip(CareerService.CareerDogType); CloseFromMenu(); return; }
            if (item.StartsWith("Open Tablet")) { CloseFromMenu(); Tablet.OpenTo(null); return; }
            if (item.StartsWith("Equip Bite")) { K9Partner.Equip(DogType.Bite); CloseFromMenu(); return; }
            if (item.StartsWith("Equip Drug")) { K9Partner.Equip(DogType.Drug); CloseFromMenu(); return; }
            if (item == "Follow") { K9Partner.DELIB_K9_Follow(); CloseFromMenu(); return; }
            if (item == "Stay") { K9Partner.DELIB_K9_Stay(); CloseFromMenu(); return; }
            if (item == "Send: slow-mo pick") { CloseFromMenu(); K9SendPicker.Begin(false); return; }
            if (item == "Recall") { K9Partner.Recall(); CloseFromMenu(); return; }
            if (item == "Target Ped and Bite") { CloseFromMenu(); K9Targeting.BeginBiteTarget(); return; }
            if (item == "Sniff nearest") { CloseFromMenu(); K9Api.SniffNearest(30f); return; }
            if (item == "Sniff what I'm looking at") { CloseFromMenu(); K9Targeting.BeginLookSniff(); return; }
            if (item == "Release Bite") { K9Partner.DELIB_K9_Release(); CloseFromMenu(); return; }
            if (item == "Remove K9") { K9Partner.DELIB_K9_Remove(); CloseFromMenu(); return; }
            if (item.StartsWith("Drug Indicator"))
            {
                if (Config.DrugIndicator.Equals("Sit", StringComparison.OrdinalIgnoreCase)) Config.SaveIndicator("Bark");
                else if (Config.DrugIndicator.Equals("Bark", StringComparison.OrdinalIgnoreCase)) Config.SaveIndicator("Notification");
                else Config.SaveIndicator("Sit");
                return;
            }
            if (item == "Keybind Settings")
            {
                _keybindMode = true;
                _selected = 0;
                return;
            }
            if (item == "Close") CloseFromMenu();
        }

        private static Keys CaptureKey()
        {
            // Letters, numbers (top row / numpad digits), F13-F24, and End.
            for (int i = 8; i <= 254; i++)
            {
                Keys key = (Keys)i;
                if (!Config.IsAllowedKey(key) || key == Keys.None) continue;
                if (Game.IsKeyDownRightNow(key)) return key;
            }
            return Keys.None;
        }

        private static void ApplyCapture(string command, Keys key)
        {
            Config.SaveKey(command, key);
            switch (command)
            {
                case "Follow": Config.FollowKey = key; break;
                case "Stay": Config.StayKey = key; break;
                case "TargetPed": Config.TargetPedKey = key; break;
                case "TargetVehicle": Config.TargetVehicleKey = key; break;
                case "Bite": Config.BiteKey = key; break;
                case "Release": Config.ReleaseKey = key; break;
                case "Remove": Config.RemoveKey = key; break;
            }
            K9Ui.Notify(K9Ui.Tone.Info, command + " key set to " + key);
        }

        private static string KeyName(Keys key)
        {
            return key == Keys.None ? "None" : key.ToString();
        }

        [HandleProcessCorruptedStateExceptions]
        [SecurityCritical]
        private static void Render(object sender, GraphicsEventArgs e)
        {
            if (!_open) return;

            try
            {
                var res = Game.Resolution;
                float sc = res.Height / 1080f;
                List<string> items = Items();
                float w = Math.Min(430f * sc, res.Width * 0.34f);
                float rowH = 34f * sc;
                float h = 96f * sc + items.Count * rowH + 46f * sc;
                float x = res.Width - w - 26f * sc;
                float y = 70f * sc;
                var g = e.Graphics;
                // MDT style: 1px border, navy panel, accent stripe, selection row with accent bar (same as the F18 tablet).
                K9Ui.Rect(g, x - 1f, y - 1f, w + 2f, h + 2f, K9Ui.Frame);
                K9Ui.Rect(g, x, y, w, h, K9Ui.Panel);
                K9Ui.Rect(g, x, y, w, 3f * sc, K9Ui.Accent);

                K9Ui.Icon(g, "paw", "", x + 32f * sc, y + 39f * sc, 0.8f * sc, K9Ui.Accent, K9Ui.Panel);
                K9Ui.TxtStrong(g, "K9 UNIT", 19f * sc, x + 58f * sc, y + 16f * sc, K9Ui.Text);
                string sub = K9Partner.IsEquippedCached
                    ? (K9Partner.IsCareerDog ? CareerService.Current.Name + "  |  Level " + CareerService.Level : K9Partner.Type + " partner equipped")
                    : (CareerService.HasDog ? CareerService.Current.Name + " in kennel" : "No partner equipped");
                K9Ui.Txt(g, K9Ui.Fit(sub, 12f * sc, w - 72f * sc), 12f * sc, x + 58f * sc, y + 46f * sc, K9Ui.Muted);
                K9Ui.Rect(g, x + 14f * sc, y + 76f * sc, w - 28f * sc, Math.Max(1f, sc), K9Ui.Line);

                float rowY = y + 86f * sc;
                float rowTextH = K9Ui.Height(14f * sc);
                for (int i = 0; i < items.Count; i++)
                {
                    bool selected = i == _selected;
                    float rh = rowH - 4f * sc;
                    K9Ui.Rect(g, x + 14f * sc, rowY, w - 28f * sc, rh, selected ? K9Ui.Selection : K9Ui.Tile);
                    if (selected) K9Ui.Rect(g, x + 14f * sc, rowY, 3f * sc, rh, K9Ui.Accent);
                    K9Ui.Txt(g, K9Ui.Fit(items[i], 14f * sc, w - 56f * sc), 14f * sc, x + 28f * sc,
                        Core.HudLayout.CenterTextY(rowY, rh, rowTextH), selected ? K9Ui.Text : K9Ui.Muted);
                    rowY += rowH;
                }

                K9Ui.Rect(g, x + 14f * sc, y + h - 40f * sc, w - 28f * sc, Math.Max(1f, sc), K9Ui.Line);
                float hx = x + 18f * sc, hy = y + h - 28f * sc;
                hx = K9Ui.KeyHint(g, "Up/Down", "Move", hx, hy, sc);
                hx = K9Ui.KeyHint(g, "Enter", "Select", hx, hy, sc);
                K9Ui.KeyHint(g, "Esc", "Close", hx, hy, sc);

                if (_keyCapture)
                {
                    float cy = y + h - 84f * sc, ch = 38f * sc;
                    K9Ui.Rect(g, x + 14f * sc, cy, w - 28f * sc, ch, K9Ui.Selection);
                    K9Ui.Rect(g, x + 14f * sc, cy, 3f * sc, ch, K9Ui.Amber);
                    string cap = "Press a letter, number, End or F13-F24 for " + (_captureCommand ?? "command");
                    K9Ui.Txt(g, K9Ui.Fit(cap, 13f * sc, w - 56f * sc), 13f * sc, x + 28f * sc,
                        Core.HudLayout.CenterTextY(cy, ch, K9Ui.Height(13f * sc)), K9Ui.Amber);
                }
            }
            catch (AccessViolationException)
            {
                // A stale ped handle on the render thread must not take LSPDFR down.
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_K9] Menu render failed: " + ex.Message);
            }
        }
    }
}
