using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Rage;

namespace DELIB_K9
{
    /// <summary>
    /// Optional link to DELIB_Bodycam by reflection on DELIB_Bodycam.Api (no DLL reference). When it is loaded
    /// the tablet gets a "Bodycam" log app and a Settings toggle for Real Recording (Rockstar Editor).
    /// When it is not loaded this registers nothing and does nothing.
    /// </summary>
    internal static class BodycamBridge
    {
        internal const string AppId = "delib.bodycam";
        internal const string ToggleId = "delib.bodycam.realrecording";

        private static Type _api;
        private static MethodInfo _getReal, _setReal, _getLog, _isRunning, _isRecording, _recSeconds, _start, _stop, _cameraId, _officer;
        private static int _lastCheck = int.MinValue / 2;
        private static string _expanded;
        private static bool _registered;

        /// <summary>Call on the tablet fiber. Cheap; re-scans at most every 5 s unless forced.</summary>
        internal static void Refresh(bool force)
        {
            int now = Environment.TickCount;
            if (!force && unchecked(now - _lastCheck) < 5000) return;
            _lastCheck = now;
            try
            {
                Type t = FindApi();
                if (t == null)
                {
                    if (_registered)
                    {
                        Tablet.Registry.Unregister(AppId);
                        Tablet.Registry.Unregister(ToggleId);
                        _registered = false;
                        Game.LogTrivial("[DELIB_K9] DELIB_Bodycam no longer loaded; tablet entries removed.");
                    }
                    _api = null;
                    return;
                }
                if (t != _api || !_registered) Bind(t);
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_K9] bodycam bridge failed: " + ex.Message);
            }
        }

        /// <summary>
        /// Hide / restore the bodycam HUD overlay while the tablet is open (recording is untouched). Uses
        /// DELIB_Bodycam.Api.SetHudSuppressed(owner, bool); no-op on older bodycam builds or when it isn't loaded.
        /// </summary>
        internal static void SetHudSuppressed(bool on)
        {
            Type t = _api ?? FindApi();
            if (t == null) return;
            MethodInfo m = M(t, "SetHudSuppressed", typeof(string), typeof(bool));
            if (m != null) m.Invoke(null, new object[] { "DELIB_K9.Tablet", on });
        }

        private static Type FindApi()
        {
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    if (a.GetName().Name != "DELIB_Bodycam") continue;
                    Type t = a.GetType("DELIB_Bodycam.Api", false);
                    if (t != null) return t;
                }
                catch { }
            }
            return null;
        }

        private static MethodInfo M(Type t, string name, params Type[] args)
        {
            try { return t.GetMethod(name, BindingFlags.Public | BindingFlags.Static, null, args, null); } catch { return null; }
        }

        private static void Bind(Type t)
        {
            _api = t;
            _getReal = M(t, "GetRealRecording");
            _setReal = M(t, "SetRealRecording", typeof(bool));
            _getLog = M(t, "GetLog", typeof(int));
            _isRunning = M(t, "IsRunning");
            _isRecording = M(t, "IsRecording");
            _recSeconds = M(t, "GetRecordingSeconds");
            _start = M(t, "StartRecording");
            _stop = M(t, "StopRecording");
            _cameraId = M(t, "GetCameraId");
            _officer = M(t, "GetOfficerName");

            bool any = false;
            if (_getReal != null && _setReal != null)
                any |= Tablet.Registry.RegisterToggle(ToggleId, "Bodycam: Real Recording (Rockstar Editor)",
                    () => (bool)_getReal.Invoke(null, null),
                    v => _setReal.Invoke(null, new object[] { v }));
            if (_getLog != null)
                any |= Tablet.Registry.RegisterApp(AppId, "Bodycam", "camera", Rows, OnAction);
            _registered = any;
            Game.LogTrivial("[DELIB_K9] DELIB_Bodycam found; tablet log app " + (_getLog != null) + ", real-recording toggle " + (_getReal != null && _setReal != null) + ".");
        }

        private static T Call<T>(MethodInfo m, T fallback)
        {
            if (m == null) return fallback;
            object r = m.Invoke(null, null);
            return r is T ? (T)r : fallback;
        }

        private static Dictionary<string, string> Row(string text, string detail, string action, string style)
        {
            var d = new Dictionary<string, string> { { "text", text ?? "" } };
            if (!string.IsNullOrEmpty(detail)) d["detail"] = detail;
            if (!string.IsNullOrEmpty(action)) d["action"] = action;
            if (!string.IsNullOrEmpty(style)) d["style"] = style;
            return d;
        }

        private static string Get(Dictionary<string, string> m, string key)
        {
            string v;
            return m != null && m.TryGetValue(key, out v) && v != null ? v : "";
        }

        private static string ShortReal(string iso)
        {
            DateTimeOffset dto;
            if (DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.None, out dto))
                return dto.LocalDateTime.ToString("MM/dd HH:mm");
            return iso.Length > 16 ? iso.Substring(0, 16) : iso;
        }

        private static List<Dictionary<string, string>> Rows()
        {
            var rows = new List<Dictionary<string, string>>();
            bool running = Call(_isRunning, false);
            bool recording = Call(_isRecording, false);
            int secs = Call(_recSeconds, 0);
            rows.Add(Row("CAMERA", null, null, "header"));
            rows.Add(Row("Status", recording ? "REC " + (secs / 60).ToString("00") + ":" + (secs % 60).ToString("00") : running ? "Standby" : "Off duty",
                null, recording ? "bad" : running ? "good" : "muted"));
            string cam = Call(_cameraId, ""), officer = Call(_officer, "");
            if (cam.Length > 0 || officer.Length > 0) rows.Add(Row("Unit", (officer + "  " + cam).Trim(), null, "muted"));
            if (running && _start != null && _stop != null)
                rows.Add(Row(recording ? "Stop Recording" : "Start Recording", null, recording ? "stop" : "start", null));
            if (_getReal != null) rows.Add(Row("Real Recording (Rockstar Editor)", Call(_getReal, false) ? "ON" : "OFF", "real", null));

            rows.Add(Row("RECORDING LOG", null, null, "header"));
            var log = _getLog.Invoke(null, new object[] { 30 }) as List<Dictionary<string, string>>;
            if (log == null || log.Count == 0) { rows.Add(Row("No recordings yet.", null, null, "muted")); return rows; }
            foreach (var e in log)
            {
                string id = Get(e, "id");
                string trig = Get(e, "trigger");
                string where = Get(e, "location");
                if (where.Length == 0) where = (Get(e, "street") + " " + Get(e, "zone")).Trim();
                rows.Add(Row(ShortReal(Get(e, "startRealTime")) + "  " + trig + (where.Length > 0 ? "  -  " + where : ""), Get(e, "length"), "e:" + id, null));
                if (_expanded == id)
                {
                    rows.Add(Row("   Game time", Get(e, "startGameTime"), null, "muted"));
                    if (Get(e, "reason").Length > 0) rows.Add(Row("   Reason", Get(e, "reason"), null, "muted"));
                    if (Get(e, "reportNumber").Length > 0) rows.Add(Row("   Report #", Get(e, "reportNumber"), null, "muted"));
                    if (Get(e, "realRecordingClip").Length > 0) rows.Add(Row("   Editor clip", Get(e, "realRecordingClip"), null, "gold"));
                    rows.Add(Row("   Camera / officer", (Get(e, "cameraId") + "  " + Get(e, "officer")).Trim(), null, "muted"));
                }
            }
            return rows;
        }

        private static void OnAction(string action)
        {
            if (action == "start" && _start != null) _start.Invoke(null, null);
            else if (action == "stop" && _stop != null) _stop.Invoke(null, null);
            else if (action == "real" && _getReal != null && _setReal != null)
                _setReal.Invoke(null, new object[] { !Call(_getReal, false) });
            else if (action.StartsWith("e:")) { string id = action.Substring(2); _expanded = _expanded == id ? null : id; }
        }
    }
}
