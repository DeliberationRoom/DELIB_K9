using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DELIB_K9.Core
{
    /// <summary>Result of loading the career file.</summary>
    public sealed class CareerLoadResult
    {
        public K9Career Career = new K9Career();
        /// <summary>File the career came from, or null when nothing was found.</summary>
        public string Source;
        public bool FromBackup;
        public bool Migrated;
        public bool Corrupt;
        public readonly List<string> Notes = new List<string>();
    }

    /// <summary>
    /// Disk handling for K9Career.json (pure .NET, no game types): absolute paths, atomic writes with a .bak copy,
    /// backup fallback when the main file is damaged, and migration from older locations.
    /// </summary>
    public static class CareerStore
    {
        public const string FileName = "K9Career.json";
        public const string RelativeDataDir = @"plugins\LSPDFR\DELIB_K9";

        /// <summary>
        /// Absolute DELIB_K9 data folder. The plugin DLL lives in &lt;game&gt;\plugins\LSPDFR, so the folder is next to it.
        /// Falls back to the app base folder, then the working directory (made absolute).
        /// </summary>
        public static string ResolveDataDir(string assemblyLocation, string baseDirectory, string currentDirectory)
        {
            try
            {
                if (!string.IsNullOrEmpty(assemblyLocation))
                {
                    string dir = Path.GetDirectoryName(Path.GetFullPath(assemblyLocation));
                    if (!string.IsNullOrEmpty(dir)) return Path.Combine(dir, "DELIB_K9");
                }
            }
            catch { }
            string root = !string.IsNullOrEmpty(baseDirectory) ? baseDirectory : currentDirectory;
            if (string.IsNullOrEmpty(root)) root = ".";
            return Path.GetFullPath(Path.Combine(root, RelativeDataDir));
        }

        /// <summary>
        /// Windows VirtualStore copy of a Program Files path (written there when a non-elevated process could not write
        /// to Program Files). Null when the path is not under Program Files or localAppData is unknown.
        /// </summary>
        public static string VirtualStorePath(string absolutePath, string localAppData)
        {
            if (string.IsNullOrEmpty(absolutePath) || string.IsNullOrEmpty(localAppData)) return null;
            string full;
            try { full = Path.GetFullPath(absolutePath); } catch { return null; }
            if (full.Length < 3 || full[1] != ':') return null;
            string rest = full.Substring(2).TrimStart('\\', '/');
            string lower = rest.ToLowerInvariant();
            if (!lower.StartsWith("program files\\") && !lower.StartsWith("program files (x86)\\")) return null;
            return Path.Combine(Path.Combine(localAppData, "VirtualStore"), rest);
        }

        /// <summary>True when the text parses as a career with a created dog.</summary>
        public static bool HasCreatedDog(string json)
        {
            try { return json != null && K9Career.FromJson(JsonLite.ParseObject(json)).Created; }
            catch { return false; }
        }

        private static bool TryParse(string path, out K9Career career, out string error)
        {
            career = null; error = null;
            try
            {
                string text = File.ReadAllText(path);
                if (text.Trim().Length == 0) { error = "empty file"; return false; }
                Dictionary<string, object> d = JsonLite.ParseObject(text);
                if (d == null) { error = "not a JSON object"; return false; }
                career = K9Career.FromJson(d);
                return true;
            }
            catch (Exception ex) { error = ex.Message; return false; }
        }

        /// <summary>
        /// Loads the career from dataDir\K9Career.json. A damaged main file falls back to K9Career.json.bak. When the
        /// main folder has no created dog, older copies (legacyCwdFile, VirtualStore) are checked and a created dog found
        /// there is migrated in. Never throws.
        /// </summary>
        public static CareerLoadResult Load(string dataDir, IEnumerable<string> legacyFiles)
        {
            var res = new CareerLoadResult();
            string main = Path.Combine(dataDir, FileName);
            string bak = main + ".bak";
            bool mainExists = File.Exists(main);
            bool mainOk = false;
            if (mainExists)
            {
                K9Career c; string err;
                if (TryParse(main, out c, out err)) { res.Career = c; res.Source = main; mainOk = true; }
                else
                {
                    res.Corrupt = true;
                    string bad = main + ".bad-" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
                    try { File.Copy(main, bad, true); } catch { }
                    res.Notes.Add("K9Career.json unreadable (" + err + "); kept a copy as " + Path.GetFileName(bad));
                }
            }
            if ((!mainOk || !res.Career.Created) && File.Exists(bak))
            {
                K9Career b; string err;
                if (TryParse(bak, out b, out err) && (b.Created || (!mainOk)))
                {
                    if (!mainOk || b.Created)
                    {
                        res.Career = b; res.Source = bak; res.FromBackup = true; mainOk = true;
                        res.Notes.Add("loaded from backup " + bak);
                    }
                }
            }
            if (!res.Career.Created && legacyFiles != null)
            {
                foreach (string legacy in legacyFiles)
                {
                    if (string.IsNullOrEmpty(legacy)) continue;
                    try { if (string.Equals(Path.GetFullPath(legacy), Path.GetFullPath(main), StringComparison.OrdinalIgnoreCase)) continue; }
                    catch { continue; }
                    if (!File.Exists(legacy)) continue;
                    K9Career l; string err;
                    if (TryParse(legacy, out l, out err) && l.Created)
                    {
                        res.Career = l; res.Source = legacy; res.Migrated = true; mainOk = true;
                        res.Notes.Add("migrated career from " + legacy);
                        break;
                    }
                }
            }
            if (!mainOk && !mainExists && res.Source == null) res.Notes.Add("no career file yet at " + main);
            if (res.Migrated || res.FromBackup)
            {
                try { Write(main, JsonLite.Serialize(res.Career.ToJson()), false); } catch (Exception ex) { res.Notes.Add("could not write recovered career: " + ex.Message); }
            }
            return res;
        }

        /// <summary>
        /// Atomic write: temp file, then replace. When keepBackup is true the previous main file becomes path.bak first
        /// (only if it parses and, when it holds a created dog, the new text does too or is itself valid).
        /// </summary>
        public static void Write(string path, string text, bool keepBackup)
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(path));
            Directory.CreateDirectory(dir);
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, text, new UTF8Encoding(false));
            if (File.Exists(path))
            {
                if (keepBackup)
                {
                    K9Career old; string err;
                    if (TryParse(path, out old, out err))
                    {
                        // Never let an empty career replace a created dog in the backup.
                        if (old.Created || !HasCreatedDog(SafeRead(path + ".bak")))
                        {
                            try { File.Copy(path, path + ".bak", true); } catch { }
                        }
                    }
                }
                try { File.Replace(tmp, path, null); return; }
                catch { File.Delete(path); }
            }
            File.Move(tmp, path);
        }

        private static string SafeRead(string path)
        {
            try { return File.Exists(path) ? File.ReadAllText(path) : null; } catch { return null; }
        }

        /// <summary>True when the file on disk holds a created dog.</summary>
        public static bool FileHasCreatedDog(string path)
        {
            return HasCreatedDog(SafeRead(path));
        }
    }
}
