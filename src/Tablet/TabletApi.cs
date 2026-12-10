using System;
using System.Collections.Generic;
using DELIB_K9.Core;

namespace DELIB_K9
{
    /// <summary>
    /// Public API for other DELIB mods to add an app tile to the F18 tablet's home screen or a toggle to its
    /// Settings app. Uses only BCL types, so callers need NO reference to DELIB_K9.dll; call it by reflection:
    ///
    ///   var t = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "DELIB_K9")
    ///           ?.GetType("DELIB_K9.TabletApi");
    ///   if (t != null) t.GetMethod("RegisterApp").Invoke(null, new object[] {
    ///       "delib.myapp", "My App", "radar",
    ///       (Func&lt;List&lt;Dictionary&lt;string,string&gt;&gt;&gt;)MyRows,   // rows for the app screen
    ///       (Action&lt;string&gt;)MyAction });                       // Enter on a row with an "action"
    ///
    /// Rows are maps with keys: "text" (required), "detail" (right-aligned value), "action" (makes the row
    /// selectable; the string is passed to onAction), "style" (header | muted | good | bad | gold).
    /// Icons: paw, gear, camera, shield, radar, computer, or anything else = first letter of the title.
    ///
    /// Callbacks run on DELIB_K9's tablet GameFiber (never the render thread), only while the tablet shows
    /// them: getRows about every 0.5 s on that app's screen, toggle getters while Settings is open.
    /// A callback that throws 3 times in a row is disabled until it is registered again.
    /// Registrations live until Unregister or the game closes (they survive LSPDFR duty toggles).
    /// If DELIB_K9 is not loaded yet, retry later; every method is static and never throws.
    /// </summary>
    public static class TabletApi
    {
        public const int Version = 1;

        public static int GetApiVersion() { return Version; }

        /// <summary>Adds (or replaces, same id) an app tile. id: letters, digits, '.', '_', '-' (max 64); "k9"/"settings" are reserved.</summary>
        public static bool RegisterApp(string id, string title, string icon,
            Func<List<Dictionary<string, string>>> getRows, Action<string> onAction)
        {
            try { return Tablet.Registry.RegisterApp(id, title, icon, getRows, onAction); }
            catch { return false; }
        }

        /// <summary>Adds (or replaces, same id) an ON/OFF row in Settings under "Other mods".</summary>
        public static bool RegisterSettingToggle(string id, string label, Func<bool> get, Action<bool> set)
        {
            try { return Tablet.Registry.RegisterToggle(id, label, get, set); }
            catch { return false; }
        }

        /// <summary>Removes the app and/or toggle with this id.</summary>
        public static bool Unregister(string id)
        {
            try { return Tablet.Registry.Unregister(id); }
            catch { return false; }
        }

        public static bool IsRegistered(string id)
        {
            try { return Tablet.Registry.Contains(id); }
            catch { return false; }
        }

        public static string[] GetRegisteredIds()
        {
            try { return Tablet.Registry.Ids().ToArray(); }
            catch { return new string[0]; }
        }

        /// <summary>True while the tablet is on screen.</summary>
        public static bool IsOpen()
        {
            return Tablet.IsOpen;
        }

        /// <summary>Opens the tablet on the home screen, or straight to a registered app id. Returns false if not running.</summary>
        public static bool Open(string appId)
        {
            try { return Tablet.OpenTo(appId); }
            catch { return false; }
        }

        public static void Close()
        {
            try { Tablet.Close(); } catch { }
        }
    }
}
