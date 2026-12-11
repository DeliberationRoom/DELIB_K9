using System;
using System.Reflection;

namespace DELIB_K9
{
    /// <summary>
    /// Optional link to Hanson's Police Computer (PoliceComputer.dll, LSPDFRPoliceComputer repo) by reflection:
    /// hides the compact "LSPD PATROL MONITOR" while the tablet is open and restores it on close through
    /// PoliceComputer.PoliceComputerApi.SetMonitorSuppressed(owner, bool). Doesn't touch the player's own
    /// show/hide toggle. No-op when the Police Computer isn't loaded or is an older build without that method.
    /// </summary>
    internal static class PoliceComputerBridge
    {
        private const string Owner = "DELIB_K9.Tablet";
        private static MethodInfo _set;
        private static bool _searched;

        internal static void SetMonitorSuppressed(bool on)
        {
            MethodInfo m = Find();
            if (m != null) m.Invoke(null, new object[] { Owner, on });
        }

        private static MethodInfo Find()
        {
            if (_set != null) return _set;
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    if (a.GetName().Name != "PoliceComputer") continue;
                    Type t = a.GetType("PoliceComputer.PoliceComputerApi", false);
                    if (t == null) continue;
                    _set = t.GetMethod("SetMonitorSuppressed", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string), typeof(bool) }, null);
                    if (_set != null) return _set;
                }
                catch { }
            }
            if (!_searched) { _searched = true; Rage.Game.LogTrivial("[DELIB_K9] Police Computer monitor hide API not found (not loaded or older build); patrol monitor stays as is."); }
            return null;
        }
    }
}
