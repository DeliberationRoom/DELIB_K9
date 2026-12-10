using System;
using System.Collections.Generic;

namespace DELIB_K9.Core
{
    /// <summary>One row of a registered app's screen (already copied out of the other mod's data).</summary>
    public sealed class AppRow
    {
        public string Text = "";
        public string Detail = "";
        public string Action;      // null = not selectable
        public string Style = "";  // "", header, muted, good, bad, gold

        public bool Selectable { get { return !string.IsNullOrEmpty(Action); } }

        public static AppRow FromMap(Dictionary<string, string> m)
        {
            var r = new AppRow();
            if (m == null) return r;
            string v;
            if (m.TryGetValue("text", out v) && v != null) r.Text = v;
            if (m.TryGetValue("detail", out v) && v != null) r.Detail = v;
            if (m.TryGetValue("action", out v) && !string.IsNullOrEmpty(v)) r.Action = v;
            if (m.TryGetValue("style", out v) && v != null) r.Style = v.ToLowerInvariant();
            return r;
        }
    }

    public sealed class RegisteredApp
    {
        public string Id;
        public string Title;
        public string Icon;
        public Func<List<Dictionary<string, string>>> GetRows;
        public Action<string> OnAction;
        public int Failures;
        public bool Disabled { get { return Failures >= TabletRegistry.MaxFailures; } }
    }

    public sealed class RegisteredToggle
    {
        public string Id;
        public string Label;
        public Func<bool> Get;
        public Action<bool> Set;
        public int Failures;
        public bool Disabled { get { return Failures >= TabletRegistry.MaxFailures; } }
    }

    /// <summary>
    /// Thread-safe store of app tiles and Settings toggles other mods registered. A callback that throws
    /// MaxFailures times in a row is disabled so one broken mod can't break the tablet.
    /// </summary>
    public sealed class TabletRegistry
    {
        public const int MaxApps = 12;
        public const int MaxToggles = 16;
        public const int MaxFailures = 3;
        public const int MaxRows = 60;

        private readonly object _lock = new object();
        private readonly List<RegisteredApp> _apps = new List<RegisteredApp>();
        private readonly List<RegisteredToggle> _toggles = new List<RegisteredToggle>();

        public static bool IsValidId(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > 64) return false;
            foreach (char c in id)
                if (!(char.IsLetterOrDigit(c) || c == '.' || c == '_' || c == '-')) return false;
            return true;
        }

        /// <summary>Adds or replaces (same id) an app tile. Returns false if invalid or full.</summary>
        public bool RegisterApp(string id, string title, string icon, Func<List<Dictionary<string, string>>> getRows, Action<string> onAction)
        {
            if (!IsValidId(id) || string.IsNullOrEmpty(title) || getRows == null) return false;
            if (IsReservedId(id)) return false;
            lock (_lock)
            {
                int idx = _apps.FindIndex(a => a.Id == id);
                if (idx < 0 && _apps.Count >= MaxApps) return false;
                var app = new RegisteredApp
                {
                    Id = id,
                    Title = title.Length > 18 ? title.Substring(0, 18) : title,
                    Icon = icon ?? "",
                    GetRows = getRows,
                    OnAction = onAction,
                };
                if (idx >= 0) _apps[idx] = app; else _apps.Add(app);
                return true;
            }
        }

        public bool RegisterToggle(string id, string label, Func<bool> get, Action<bool> set)
        {
            if (!IsValidId(id) || string.IsNullOrEmpty(label) || get == null || set == null) return false;
            if (IsReservedId(id)) return false;
            lock (_lock)
            {
                int idx = _toggles.FindIndex(t => t.Id == id);
                if (idx < 0 && _toggles.Count >= MaxToggles) return false;
                var t2 = new RegisteredToggle { Id = id, Label = label.Length > 40 ? label.Substring(0, 40) : label, Get = get, Set = set };
                if (idx >= 0) _toggles[idx] = t2; else _toggles.Add(t2);
                return true;
            }
        }

        /// <summary>Removes an app and/or toggle with this id. Returns true if anything was removed.</summary>
        public bool Unregister(string id)
        {
            lock (_lock)
            {
                int n = _apps.RemoveAll(a => a.Id == id) + _toggles.RemoveAll(t => t.Id == id);
                return n > 0;
            }
        }

        public bool Contains(string id)
        {
            lock (_lock) return _apps.Exists(a => a.Id == id) || _toggles.Exists(t => t.Id == id);
        }

        public List<RegisteredApp> Apps()
        {
            lock (_lock) return new List<RegisteredApp>(_apps);
        }

        public List<RegisteredToggle> Toggles()
        {
            lock (_lock) return new List<RegisteredToggle>(_toggles);
        }

        public RegisteredApp FindApp(string id)
        {
            lock (_lock) return _apps.Find(a => a.Id == id);
        }

        public List<string> Ids()
        {
            lock (_lock)
            {
                var ids = new List<string>();
                foreach (var a in _apps) ids.Add(a.Id);
                foreach (var t in _toggles) if (!ids.Contains(t.Id)) ids.Add(t.Id);
                return ids;
            }
        }

        /// <summary>The built-in K9 and Settings apps own these ids.</summary>
        public static bool IsReservedId(string id)
        {
            return string.Equals(id, "k9", StringComparison.OrdinalIgnoreCase) || string.Equals(id, "settings", StringComparison.OrdinalIgnoreCase);
        }

        // ----- safe invocation (callers run these on a game fiber, never the render thread) -----

        public static List<AppRow> SafeRows(RegisteredApp app, out string error)
        {
            error = null;
            var rows = new List<AppRow>();
            if (app == null || app.Disabled) { error = "This app stopped responding and was disabled."; return rows; }
            try
            {
                List<Dictionary<string, string>> raw = app.GetRows();
                if (raw != null)
                    foreach (var m in raw)
                    {
                        if (rows.Count >= MaxRows) break;
                        rows.Add(AppRow.FromMap(m));
                    }
                app.Failures = 0;
            }
            catch (Exception ex)
            {
                app.Failures++;
                error = "App error: " + ex.GetType().Name;
            }
            return rows;
        }

        public static bool SafeAction(RegisteredApp app, string action, out string error)
        {
            error = null;
            if (app == null || app.Disabled || app.OnAction == null || string.IsNullOrEmpty(action)) return false;
            try { app.OnAction(action); app.Failures = 0; return true; }
            catch (Exception ex) { app.Failures++; error = "App error: " + ex.GetType().Name; return false; }
        }

        /// <summary>Reads a toggle. Returns null when it failed (shown as "--").</summary>
        public static bool? SafeGet(RegisteredToggle t)
        {
            if (t == null || t.Disabled) return null;
            try { bool v = t.Get(); t.Failures = 0; return v; }
            catch { t.Failures++; return null; }
        }

        public static bool SafeSet(RegisteredToggle t, bool value)
        {
            if (t == null || t.Disabled) return false;
            try { t.Set(value); t.Failures = 0; return true; }
            catch { t.Failures++; return false; }
        }
    }
}
