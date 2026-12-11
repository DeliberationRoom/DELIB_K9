using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using DELIB_K9.Core;

namespace DELIB_K9
{
    /// <summary>
    /// Links the tablet's HUD Layout editor to the shared DELIB_HudLayout.json (plugins\LSPDFR, next to this DLL) and
    /// to the other DELIB HUD mods: which are installed (their DLL is in the same folder) and how big their overlay is
    /// right now (each mod's DelibHudReport.GetSize(), read by reflection; nominal sizes otherwise).
    /// Plain file / reflection work: call from the tablet fiber.
    /// </summary>
    internal static class HudLayoutBridge
    {
        private static readonly string[][] ReportTypes =
        {
            new[] { DelibHudLayout.Bodycam, "DELIB_Bodycam", "DELIB_Bodycam.Core.DelibHudReport" },
            new[] { DelibHudLayout.Callout, "DLIB_callouts", "DLIB_callouts.Util.DelibHudReport" },
            new[] { DelibHudLayout.Radar, "DELIB_SpeedEnforcement", "DELIB_SpeedEnforcement.DelibHudReport" },
            new[] { DelibHudLayout.Mdt, "PoliceComputer", "PoliceComputer.DelibHudReport" },
        };

        private static string _dir;
        private static List<string> _installed = new List<string>();
        private static int _installedAt = int.MinValue / 2;

        /// <summary>
        /// plugins\LSPDFR. LSPDFR loads plugin DLLs from memory, so Assembly.Location is "" at runtime; the folder then
        /// comes from the game folder (app base directory, then working directory) plus plugins\LSPDFR.
        /// </summary>
        internal static string PluginDir
        {
            get
            {
                if (_dir != null) return _dir;
                string loc = null, baseDir = null, cwd = null;
                try { loc = typeof(HudLayoutBridge).Assembly.Location; } catch { }
                try { baseDir = AppDomain.CurrentDomain.BaseDirectory; } catch { }
                try { cwd = Environment.CurrentDirectory; } catch { }
                try { _dir = DelibHudLayout.ResolvePluginDir(loc, baseDir, cwd) ?? ""; } catch { _dir = ""; }
                LogResolvedPath(loc);
                return _dir;
            }
        }

        private static void LogResolvedPath(string assemblyLocation)
        {
            try
            {
                string path = _dir.Length == 0 ? null : Path.Combine(_dir, DelibHudLayout.FileName);
                Rage.Game.LogTrivial("[DELIB_K9] HUD layout file: " + (path ?? "(unresolved)") + " (assembly location " +
                    (string.IsNullOrEmpty(assemblyLocation) ? "empty, using the game folder" : "known") + ", exists: " + (path != null && File.Exists(path)) + ")");
            }
            catch { }
        }

        internal static string LayoutPath
        {
            get { string d = PluginDir; return d.Length == 0 ? null : Path.Combine(d, DelibHudLayout.FileName); }
        }

        /// <summary>Installed HUD mods in canonical order (re-checked at most every 3 s unless forced).</summary>
        internal static List<string> Installed(bool force)
        {
            int now = Environment.TickCount;
            if (!force && unchecked(now - _installedAt) < 3000) return _installed;
            _installedAt = now;
            string dir = PluginDir;
            // Installed = the DLL is in plugins\LSPDFR, or the mod's assembly is loaded in this AppDomain.
            HashSet<string> loaded = LoadedAssemblyNames();
            var found = new List<string>();
            foreach (string[] md in HudLayoutEditor.ModDlls)
            {
                bool onDisk = false;
                if (dir.Length > 0) { try { onDisk = File.Exists(Path.Combine(dir, md[1])); } catch { } }
                string asmName = Path.GetFileNameWithoutExtension(md[1]);
                if (onDisk || loaded.Contains(asmName)) found.Add(md[0]);
            }
            _installed = found;
            return _installed;
        }

        private static HashSet<string> LoadedAssemblyNames()
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    try { names.Add(a.GetName().Name); } catch { }
                }
            }
            catch { }
            return names;
        }

        internal static DelibHudLayout Load() { _cached = DelibHudLayout.Load(LayoutPath); _cachedAt = Environment.TickCount; return _cached; }

        private static DelibHudLayout _cached;
        private static int _cachedAt;

        /// <summary>Layout for the Settings list (re-read at most once a second; the list rebuilds several times a second).</summary>
        internal static DelibHudLayout LoadCached()
        {
            if (_cached != null && unchecked(Environment.TickCount - _cachedAt) < 1000) return _cached;
            return Load();
        }

        internal static bool Save(DelibHudLayout layout, out string error)
        {
            error = null;
            string path = LayoutPath;
            if (path == null) { error = "Plugin folder not found."; return false; }
            try { DelibHudLayout.SaveAtomic(path, layout); _cached = layout.Clone(); _cachedAt = Environment.TickCount; return true; }
            catch (Exception ex) { error = ex.Message; Rage.Game.LogTrivial("[DELIB_K9] HUD layout save failed: " + ex); return false; }
        }

        /// <summary>The live overlay size a mod reported, or null.</summary>
        internal static float[] ReportedSize(string mod)
        {
            foreach (string[] rt in ReportTypes)
            {
                if (!string.Equals(rt[0], mod, StringComparison.OrdinalIgnoreCase)) continue;
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    try
                    {
                        if (a.GetName().Name != rt[1]) continue;
                        Type t = a.GetType(rt[2], false);
                        if (t == null) continue;
                        MethodInfo m = t.GetMethod("GetSize", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
                        if (m == null) continue;
                        float[] s = m.Invoke(null, null) as float[];
                        if (s != null && s.Length >= 2) return s;
                    }
                    catch { }
                }
            }
            return null;
        }
    }
}
