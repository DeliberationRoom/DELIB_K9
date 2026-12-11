using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.ExceptionServices;
using System.Security;
using System.Windows.Forms;
using LSPD_First_Response.Mod.API;
using Rage;
using Rage.Native;

namespace DELIB_K9
{
    /// <summary>
    /// Slow-motion Send picker for the bite K9. Hold the Send key (default T): time slows, nearby non-cop peds are
    /// boxed (red = fleeing / in a pursuit / fighting you, white = everyone else), the mouse cursor is shown and a
    /// click on a ped sends the dog. Releasing the key without a click cancels. Attack and aim are suppressed so
    /// the click never shoots. The time scale is always restored (finally, cancel, death, unload, watchdog).
    /// Menu mode (hold = false): no key to hold; click, or Enter for the ped you are looking at; Esc / right click cancels.
    /// </summary>
    internal static class K9SendPicker
    {
        private sealed class Entry
        {
            internal Ped Ped;
            internal bool Suspect;
            internal RectangleF Box;
            internal bool Hovered;
        }

        private const ulong SetMouseCursorActiveThisFrame = 0xAAE7CE1D63167423;

        private static readonly object Sync = new object();
        private static GameFiber _fiber;
        private static volatile bool _active;
        private static bool _scaleChanged;
        private static float _savedScale = 1f;
        private static bool _renderHooked;
        private static List<Entry> _snapshot = new List<Entry>();
        private static bool _holdMode;
        private static int _shownAt;

        internal static bool Active { get { return _active; } }

        /// <summary>Starts the picker. hold=true ends when the Send key is released; false is the menu / console mode.</summary>
        internal static bool Begin(bool hold)
        {
            try
            {
                if (_active) return true;
                Ped player = Game.LocalPlayer.Character;
                if (!K9Partner.IsEquipped)
                {
                    K9Ui.Notify(K9Ui.Tone.Warn, "no K9 deployed.");
                    return false;
                }
                if (K9Partner.Type != DogType.Bite)
                {
                    K9Ui.Notify(K9Ui.Tone.Warn, "Send is only for a Bite K9.");
                    return false;
                }
                if (K9Partner.IsInVehicle)
                {
                    K9Ui.Notify(K9Ui.Tone.Warn, "let the dog out of the vehicle first.");
                    return false;
                }
                if (!SafePed.Alive(player) || player.IsInAnyVehicle(false))
                {
                    K9Ui.Notify(K9Ui.Tone.Warn, "get out of the vehicle to send the K9.");
                    return false;
                }
                _holdMode = hold;
                _active = true;
                Fibers.SafeAbort(ref _fiber);
                _fiber = GameFiber.StartNew(Loop, "DELIB_K9 send picker");
                return true;
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_K9] send picker start failed: " + ex);
                _active = false;
                return false;
            }
        }

        internal static void Cancel()
        {
            _active = false;
            Fibers.SafeAbort(ref _fiber);
            RestoreTime();
            HookRender(false);
            lock (Sync) { _snapshot = new List<Entry>(); }
        }

        /// <summary>Watchdog from the main loop: if the picker is gone but the time scale is still changed, put it back.</summary>
        internal static void EnsureRestored()
        {
            if (!_active && _scaleChanged)
            {
                RestoreTime();
                HookRender(false);
            }
        }

        // ------------------------------------------------------------------

        private static void Loop()
        {
            Ped picked = null;
            try
            {
                BeginSlowMo();
                HookRender(true);
                bool wasMouseDown = true;      // swallow a button already held
                bool enterWasDown = true;
                bool escWasDown = true;
                int started = Environment.TickCount;
                int lastScan = 0;
                var peds = new List<Ped>();
                var suspects = new HashSet<uint>();

                while (_active)
                {
                    if (Main.IsInputBlocked()) break;
                    Ped player = Game.LocalPlayer.Character;
                    if (!SafePed.Alive(player) || player.IsInAnyVehicle(false)) break;
                    if (!K9Partner.IsEquipped || K9Partner.Type != DogType.Bite || K9Partner.IsInVehicle) break;
                    if (_holdMode)
                    {
                        if (!Game.IsKeyDownRightNow(Config.SendPickKey) || Main.AnyModifierDown()) break;
                    }
                    else if (Environment.TickCount - started > 30000) break;

                    SuppressControls();

                    int now = Environment.TickCount;
                    if (lastScan == 0 || unchecked(now - lastScan) > 300)
                    {
                        lastScan = now;
                        Rescan(player, peds, suspects);
                    }

                    Size res = Game.Resolution;
                    float cx = NativeFunction.Natives.GET_CONTROL_NORMAL<float>(0, 239) * res.Width;
                    float cy = NativeFunction.Natives.GET_CONTROL_NORMAL<float>(0, 240) * res.Height;
                    var cursor = new PointF(cx, cy);

                    var entries = ProjectAll(peds, suspects, res);
                    Entry hover = null;
                    float best = 70f;
                    foreach (Entry e in entries)
                    {
                        float dx = (e.Box.X + e.Box.Width / 2f) - cx;
                        float dy = (e.Box.Y + e.Box.Height / 2f) - cy;
                        float d = (float)Math.Sqrt(dx * dx + dy * dy);
                        bool inside = e.Box.Contains(cursor);
                        if (inside) d = Math.Min(d, 1f);
                        if (d < best) { best = d; hover = e; }
                    }
                    if (hover != null) hover.Hovered = true;
                    lock (Sync) { _snapshot = entries; }

                    MouseState mouse = Game.GetMouseState();
                    bool click = mouse.IsLeftButtonDown && !wasMouseDown;
                    wasMouseDown = mouse.IsLeftButtonDown;
                    if (click && hover != null)
                    {
                        picked = hover.Ped;
                        break;
                    }
                    if (click && hover == null)
                    {
                        Game.DisplaySubtitle("~y~Click on a person (boxed).", 1200);
                    }

                    if (!_holdMode)
                    {
                        bool enter = Game.IsKeyDownRightNow(Keys.Enter);
                        bool esc = Game.IsKeyDownRightNow(Keys.Escape);
                        if (enter && !enterWasDown)
                        {
                            Ped looked = FindLookedAtPed(player, peds);
                            if (looked != null) { picked = looked; break; }
                            Game.DisplaySubtitle("~y~Nobody to send at here. Look at a person or click one.", 1500);
                        }
                        if (esc && !escWasDown) break;
                        if (mouse.IsRightButtonDown) break;
                        enterWasDown = enter;
                        escWasDown = esc;
                    }

                    GameFiber.Yield();
                }
            }
            catch (System.Threading.ThreadAbortException) { }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_K9] send picker failed: " + ex);
            }
            finally
            {
                _active = false;
                HookRender(false);
                lock (Sync) { _snapshot = new List<Entry>(); }
                RestoreTime();
                _fiber = null;
            }

            if (picked != null)
            {
                try
                {
                    if (SafePed.Alive(picked))
                    {
                        string model = "unknown";
                        try { model = picked.Model.Name; } catch { }
                        Game.LogTrivial("[DELIB_K9] picker chose handle=" + picked.Handle + " model=" + model
                            + " dist=" + Game.LocalPlayer.Character.DistanceTo(picked).ToString("0.0"));
                        K9Partner.Bite(picked);
                    }
                }
                catch (Exception ex) { Game.LogTrivial("[DELIB_K9] send after pick failed: " + ex); }
            }
            else
            {
                Game.LogTrivial("[DELIB_K9] send picker closed without a pick.");
            }
        }

        // ----- time -----------------------------------------------------------

        private static void BeginSlowMo()
        {
            try
            {
                float current = 1f;
                try { current = Game.TimeScale; } catch { }
                _savedScale = (current > 0.05f && current <= 1.0f) ? current : 1f;
                NativeFunction.Natives.SET_TIME_SCALE(Config.SendTimeScale);
                _scaleChanged = true;
                Game.LogTrivial("[DELIB_K9] send picker: time scale " + _savedScale.ToString("0.00") + " -> " + Config.SendTimeScale.ToString("0.00"));
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_K9] slow-mo failed: " + ex.Message);
            }
        }

        private static void RestoreTime()
        {
            if (!_scaleChanged) return;
            try { NativeFunction.Natives.SET_TIME_SCALE(_savedScale > 0.05f ? _savedScale : 1f); }
            catch (Exception ex) { Game.LogTrivial("[DELIB_K9] time-scale restore failed: " + ex.Message); }
            _scaleChanged = false;
            Game.LogTrivial("[DELIB_K9] send picker: time scale restored to " + _savedScale.ToString("0.00"));
        }

        private static void SuppressControls()
        {
            try
            {
                NativeFunction.CallByHash<int>(SetMouseCursorActiveThisFrame);
                // look (1, 2), attack/aim/melee/weapon wheel/cover etc. so the click never shoots or turns the camera
                int[] controls = { 1, 2, 14, 15, 16, 17, 19, 24, 25, 37, 44, 45, 68, 69, 70, 91, 92, 114, 140, 141, 142, 257, 263, 264, 331 };
                for (int i = 0; i < controls.Length; i++)
                    NativeFunction.Natives.DISABLE_CONTROL_ACTION(0, controls[i], true);
            }
            catch { }
        }

        // ----- targets --------------------------------------------------------

        private static void Rescan(Ped player, List<Ped> peds, HashSet<uint> suspects)
        {
            DropStalePeds(peds);
            peds.Clear();
            suspects.Clear();
            try
            {
                LHandle pursuit = Functions.GetActivePursuit();
                if (pursuit != null)
                {
                    Ped[] list = Functions.GetPursuitPeds(pursuit);
                    if (list != null)
                        foreach (Ped p in list)
                            if (SafePed.Alive(p)) suspects.Add((uint)p.Handle.Value);
                }
            }
            catch { }

            Ped dog = K9Partner.Partner;
            foreach (Entity entity in World.GetEntities(player.Position, Config.MaxSendRange, GetEntitiesFlags.ConsiderAllPeds))
            {
                Ped ped = entity as Ped;
                if (!SafePed.Alive(ped)) continue;
                if (ped == player || ped == dog || !ped.IsHuman) continue;
                if (ped.IsInAnyVehicle(false)) continue;
                if (PoliceCheck.IsPolice(ped)) continue;
                if (PRBridge.IsBackupPed(ped) || PRBridge.IsPedArrested(ped)) continue;
                peds.Add(ped);
                try
                {
                    if (NativeFunction.Natives.IS_PED_FLEEING<bool>(ped) ||
                        NativeFunction.Natives.IS_PED_IN_COMBAT<bool>(ped, player))
                        suspects.Add((uint)ped.Handle.Value);
                }
                catch { }
            }
        }

        private static List<Entry> ProjectAll(List<Ped> peds, HashSet<uint> suspects, Size res)
        {
            DropStalePeds(peds);
            var result = new List<Entry>();
            Vector3 camPos = NativeFunction.Natives.GET_FINAL_RENDERED_CAM_COORD<Vector3>();
            Vector3 camRot = NativeFunction.Natives.GET_FINAL_RENDERED_CAM_ROT<Vector3>(2);
            float fov = NativeFunction.Natives.GET_FINAL_RENDERED_CAM_FOV<float>();
            double pitch = camRot.X * Math.PI / 180d;
            double yaw = camRot.Z * Math.PI / 180d;
            var forward = new Vector3(
                (float)(-Math.Sin(yaw) * Math.Cos(pitch)),
                (float)(Math.Cos(yaw) * Math.Cos(pitch)),
                (float)Math.Sin(pitch));
            var right = new Vector3((float)Math.Cos(yaw), (float)Math.Sin(yaw), 0f);
            Vector3 up = Vector3.Cross(right, forward);
            float tanY = (float)Math.Tan(fov * Math.PI / 360d);
            float tanX = tanY * res.Width / (float)res.Height;

            foreach (Ped ped in peds)
            {
                if (!SafePed.Alive(ped)) continue;
                Vector3 pos = ped.Position;
                PointF head, feet;
                if (!Project(pos + new Vector3(0f, 0f, 0.85f), camPos, right, forward, up, tanX, tanY, res, out head)) continue;
                if (!Project(pos + new Vector3(0f, 0f, -0.95f), camPos, right, forward, up, tanX, tanY, res, out feet)) continue;
                float h = Math.Max(24f, feet.Y - head.Y);
                float w = Math.Max(14f, h * 0.45f);
                float cx = (head.X + feet.X) / 2f;
                result.Add(new Entry
                {
                    Ped = ped,
                    Suspect = suspects.Contains((uint)ped.Handle.Value),
                    Box = new RectangleF(cx - w / 2f, head.Y - 4f, w, h + 8f)
                });
            }
            return result;
        }

        private static bool Project(Vector3 world, Vector3 camPos, Vector3 right, Vector3 forward, Vector3 up,
            float tanX, float tanY, Size res, out PointF screen)
        {
            screen = PointF.Empty;
            Vector3 rel = world - camPos;
            float depth = Vector3.Dot(rel, forward);
            if (depth < 0.2f) return false;
            float lateral = Vector3.Dot(rel, right);
            float vertical = Vector3.Dot(rel, up);
            float nx = 0.5f + 0.5f * (lateral / (depth * tanX));
            float ny = 0.5f - 0.5f * (vertical / (depth * tanY));
            if (nx < -0.05f || nx > 1.05f || ny < -0.05f || ny > 1.05f) return false;
            screen = new PointF(nx * res.Width, ny * res.Height);
            return true;
        }

        /// <summary>Menu mode Enter: the ped nearest the camera's centre line (never aims or draws a weapon).</summary>
        private static Ped FindLookedAtPed(Ped player, List<Ped> peds)
        {
            Vector3 origin = NativeFunction.Natives.GET_FINAL_RENDERED_CAM_COORD<Vector3>();
            Vector3 rot = NativeFunction.Natives.GET_FINAL_RENDERED_CAM_ROT<Vector3>(2);
            double pitch = rot.X * Math.PI / 180d;
            double yaw = rot.Z * Math.PI / 180d;
            var dir = new Vector3(
                (float)(-Math.Sin(yaw) * Math.Cos(pitch)),
                (float)(Math.Cos(yaw) * Math.Cos(pitch)),
                (float)Math.Sin(pitch));
            Ped best = null;
            float bestOff = 1.8f;
            foreach (Ped ped in peds)
            {
                if (!SafePed.Alive(ped)) continue;
                Vector3 p = ped.Position;
                float along = Vector3.Dot(p - origin, dir);
                if (along < 1f || along > Config.MaxSendRange) continue;
                float off = p.DistanceTo(origin + dir * along);
                if (off < bestOff) { bestOff = off; best = ped; }
            }
            return best;
        }

        // ----- drawing --------------------------------------------------------

        private static void DropStalePeds(List<Ped> peds)
        {
            if (peds == null) return;
            for (int i = peds.Count - 1; i >= 0; i--)
            {
                if (!SafePed.Alive(peds[i])) peds.RemoveAt(i);
            }
        }

        private static void HookRender(bool on)
        {
            if (on)
            {
                if (_renderHooked) return;
                _shownAt = Environment.TickCount;
                Game.RawFrameRender += Render;
                _renderHooked = true;
            }
            else if (_renderHooked)
            {
                Game.RawFrameRender -= Render;
                _renderHooked = false;
            }
        }

        [HandleProcessCorruptedStateExceptions]
        [SecurityCritical]
        private static void Render(object sender, GraphicsEventArgs e)
        {
            if (!_active) return;
            List<Entry> entries;
            lock (Sync) { entries = _snapshot; }
            try
            {
                Rage.Graphics g = e.Graphics;
                Size res = Game.Resolution;
                int alpha = Core.HudLayout.FadeIn(255, unchecked(Environment.TickCount - _shownAt), 140f);
                float s = Core.HudLayout.Scale(res.Height);
                Entry hovered = null;
                foreach (Entry en in entries)
                {
                    // red = suspect, white = everyone else (same meaning as before, MDT red / white)
                    Color c = K9Ui.Fade(en.Suspect ? K9Ui.Bad : K9Ui.Text, alpha);
                    float t = (en.Hovered ? 2.5f : 1.5f) * Math.Max(1f, s);
                    RectangleF b = en.Box;
                    if (en.Hovered) { g.DrawRectangle(b, Color.FromArgb(45 * alpha / 255, c.R, c.G, c.B)); hovered = en; }
                    // corner brackets read cleaner than a full box and keep the ped visible
                    float arm = Math.Min(b.Width, b.Height) * 0.28f;
                    g.DrawRectangle(new RectangleF(b.X, b.Y, arm, t), c);
                    g.DrawRectangle(new RectangleF(b.X, b.Y, t, arm), c);
                    g.DrawRectangle(new RectangleF(b.Right - arm, b.Y, arm, t), c);
                    g.DrawRectangle(new RectangleF(b.Right - t, b.Y, t, arm), c);
                    g.DrawRectangle(new RectangleF(b.X, b.Bottom - t, arm, t), c);
                    g.DrawRectangle(new RectangleF(b.X, b.Bottom - arm, t, arm), c);
                    g.DrawRectangle(new RectangleF(b.Right - arm, b.Bottom - t, arm, t), c);
                    g.DrawRectangle(new RectangleF(b.Right - t, b.Bottom - arm, t, arm), c);
                }
                if (hovered != null)
                    K9Ui.LabelPill(g, hovered.Suspect ? "SEND K9  -  SUSPECT" : "SEND K9", hovered.Box,
                        hovered.Suspect ? K9Ui.Bad : K9Ui.Accent, res);

                string text = _holdMode
                    ? "K9 SEND   Click a person to send the dog   |   Release " + Config.SendPickKey + " to cancel   |   Red = suspect"
                    : "K9 SEND   Click a person, or Enter for who you look at   |   Esc to cancel   |   Red = suspect";
                K9Ui.HintBar(g, text, res, alpha);
            }
            catch { }
        }
    }
}
