using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace DELIB_K9.Core
{
    /// <summary>
    /// Shared DELIB HUD layout (DELIB_HudLayout.json next to the DLLs in plugins\LSPDFR). The same file is copied into
    /// every DELIB HUD mod (K9 tablet editor, Bodycam, Callouts, Speed Enforcement radar, Police Computer monitor).
    /// Positions are normalized top-left corners: x = left / screen width, y = top / screen height, each in [0, 1].
    /// A mod without a saved entry uses its non-overlapping default. Pure .NET (no game calls) so it is unit-tested
    /// and safe on any thread; the file is only touched from game fibers.
    /// </summary>
    public sealed class DelibHudLayout
    {
        public const int SchemaVersion = 1;
        public const string FileName = "DELIB_HudLayout.json";
        public const string Bodycam = "bodycam", Callout = "callout", Radar = "radar", Mdt = "mdt";
        public static readonly string[] Mods = { Bodycam, Callout, Radar, Mdt };

        /// <summary>Default bodycam banner size relative to the screen (Bodycam: 18 % of the width, height = width * 0.31).</summary>
        public const float BodycamWidthFraction = 0.18f, BodycamAspect = 0.31f;

        public int Schema = SchemaVersion;
        private readonly Dictionary<string, float[]> _slots = new Dictionary<string, float[]>(StringComparer.OrdinalIgnoreCase);

        public static bool IsKnownMod(string mod)
        {
            if (string.IsNullOrEmpty(mod)) return false;
            foreach (string m in Mods) if (string.Equals(m, mod, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public int Count { get { return _slots.Count; } }

        public bool Has(string mod) { return mod != null && _slots.ContainsKey(mod); }

        public bool TryGet(string mod, out float nx, out float ny)
        {
            nx = ny = 0f;
            float[] v;
            if (mod == null || !_slots.TryGetValue(mod, out v)) return false;
            nx = v[0]; ny = v[1];
            return true;
        }

        /// <summary>Stores a normalized position (clamped to [0, 1]); ignores unknown mods and NaN / infinity.</summary>
        public bool Set(string mod, float nx, float ny)
        {
            if (!IsKnownMod(mod) || !Finite(nx) || !Finite(ny)) return false;
            _slots[mod.ToLowerInvariant()] = new[] { Clamp(nx, 0f, 1f), Clamp(ny, 0f, 1f) };
            return true;
        }

        public void Remove(string mod) { if (mod != null) _slots.Remove(mod); }

        public void Clear() { _slots.Clear(); }

        public DelibHudLayout Clone()
        {
            var c = new DelibHudLayout { Schema = Schema };
            foreach (KeyValuePair<string, float[]> kv in _slots) c._slots[kv.Key] = new[] { kv.Value[0], kv.Value[1] };
            return c;
        }

        // ------------------------------------------------------------------ geometry (pixels)

        /// <summary>Clean edge margin: 24 px at 1080p, scaled with the screen height.</summary>
        public static float Margin(float resH)
        {
            if (!Finite(resH) || resH <= 0f) return 24f;
            return (float)Math.Round(24f * resH / 1080f);
        }

        /// <summary>Default bodycam banner height in pixels (used to stack the callout card below it).</summary>
        public static float BodycamDefaultHeight(float resW)
        {
            if (!Finite(resW) || resW <= 0f) resW = 1920f;
            return resW * BodycamWidthFraction * BodycamAspect;
        }

        /// <summary>
        /// Non-overlapping default top-left {x, y} in pixels for a w x h overlay. Top-left stays clear for GTA's help box:
        /// bodycam top-right, callout card top-right below the bodycam, radar bottom-centre, MDT bottom-right.
        /// </summary>
        public static float[] DefaultOrigin(string mod, float resW, float resH, float w, float h)
        {
            if (!Finite(resW) || resW <= 0f) resW = 1920f;
            if (!Finite(resH) || resH <= 0f) resH = 1080f;
            if (!Finite(w) || w < 0f) w = 0f;
            if (!Finite(h) || h < 0f) h = 0f;
            float m = Margin(resH);
            float x, y;
            switch ((mod ?? "").ToLowerInvariant())
            {
                case Bodycam: x = resW - w - m; y = m; break;
                case Callout: x = resW - w - m; y = m + BodycamDefaultHeight(resW) + m * 0.75f; break;
                case Radar: x = (resW - w) / 2f; y = resH - h - m * 2f; break;
                case Mdt: x = resW - w - m; y = resH - h - m * 1.5f; break;
                default: x = m; y = m; break;
            }
            return ClampPixels(x, y, w, h, resW, resH);
        }

        /// <summary>Top-left in pixels: the saved position for the mod, or its default. Always fully on screen.</summary>
        public float[] Resolve(string mod, float resW, float resH, float w, float h)
        {
            float nx, ny;
            if (!TryGet(mod, out nx, out ny)) return DefaultOrigin(mod, resW, resH, w, h);
            if (!Finite(resW) || resW <= 0f) resW = 1920f;
            if (!Finite(resH) || resH <= 0f) resH = 1080f;
            return ClampPixels(nx * resW, ny * resH, w, h, resW, resH);
        }

        /// <summary>Static helper for code that may hold a null layout.</summary>
        public static float[] ResolveOrDefault(DelibHudLayout layout, string mod, float resW, float resH, float w, float h)
        {
            return layout != null ? layout.Resolve(mod, resW, resH, w, h) : DefaultOrigin(mod, resW, resH, w, h);
        }

        /// <summary>Keeps a w x h box fully on a resW x resH screen (top-left wins when the box is bigger than the screen).</summary>
        public static float[] ClampPixels(float x, float y, float w, float h, float resW, float resH)
        {
            if (!Finite(x)) x = 0f;
            if (!Finite(y)) y = 0f;
            if (!Finite(w) || w < 0f) w = 0f;
            if (!Finite(h) || h < 0f) h = 0f;
            if (x + w > resW) x = resW - w;
            if (y + h > resH) y = resH - h;
            if (x < 0f) x = 0f;
            if (y < 0f) y = 0f;
            return new[] { (float)Math.Round(x), (float)Math.Round(y) };
        }

        /// <summary>Pixel top-left to the normalized form stored in the file (after clamping the box on screen).</summary>
        public static float[] ToNormalized(float x, float y, float w, float h, float resW, float resH)
        {
            if (!Finite(resW) || resW <= 0f) resW = 1920f;
            if (!Finite(resH) || resH <= 0f) resH = 1080f;
            float[] p = ClampPixels(x, y, w, h, resW, resH);
            return new[] { Clamp(p[0] / resW, 0f, 1f), Clamp(p[1] / resH, 0f, 1f) };
        }

        /// <summary>Approximate overlay size in pixels for a mod at its default settings (layout editor fallback).</summary>
        public static float[] NominalSize(string mod, float resW, float resH)
        {
            if (!Finite(resW) || resW <= 0f) resW = 1920f;
            if (!Finite(resH) || resH <= 0f) resH = 1080f;
            float k = resH / 1080f;
            switch ((mod ?? "").ToLowerInvariant())
            {
                case Bodycam: return new[] { (float)Math.Round(resW * BodycamWidthFraction), (float)Math.Round(BodycamDefaultHeight(resW)) };
                case Callout:
                {
                    float font = Math.Max(15f, resH / 62f);   // matches the callout card's compact layout
                    return new[] { (float)Math.Round(Math.Max(300f, Math.Min(resW * 0.24f, font * 17f))), (float)Math.Round(font * 6.4f) };
                }
                case Radar: return new[] { (float)Math.Round(340f * k), (float)Math.Round(230f * k) };   // radar + street line at PanelScale 1
                case Mdt:
                {
                    float u = 0.75f * Math.Min(resW / 1600f, resH / 900f);   // compact Police Computer card (520 x 440 units) at Scale 1
                    return new[] { (float)Math.Round(520f * u), (float)Math.Round(440f * u) };
                }
                default: return new[] { 200f * k, 100f * k };
            }
        }

        public static string DisplayName(string mod)
        {
            switch ((mod ?? "").ToLowerInvariant())
            {
                case Bodycam: return "Bodycam";
                case Callout: return "Callout card";
                case Radar: return "Radar / lidar";
                case Mdt: return "Patrol monitor";
                default: return mod ?? "";
            }
        }

        // ------------------------------------------------------------------ JSON

        public string ToJson()
        {
            var sb = new StringBuilder();
            sb.Append("{\r\n  \"schema\": ").Append(SchemaVersion.ToString(CultureInfo.InvariantCulture)).Append(",\r\n  \"mods\": {");
            bool first = true;
            foreach (string m in Mods)
            {
                float[] v;
                if (!_slots.TryGetValue(m, out v)) continue;
                sb.Append(first ? "\r\n" : ",\r\n");
                first = false;
                sb.Append("    \"").Append(m).Append("\": { \"x\": ").Append(v[0].ToString("0.#####", CultureInfo.InvariantCulture))
                  .Append(", \"y\": ").Append(v[1].ToString("0.#####", CultureInfo.InvariantCulture)).Append(" }");
            }
            sb.Append(first ? "}\r\n}\r\n" : "\r\n  }\r\n}\r\n");
            return sb.ToString();
        }

        /// <summary>Tolerant parse: garbage, unknown mods and bad numbers are ignored (never throws). Null text = empty layout.</summary>
        public static DelibHudLayout Parse(string json)
        {
            var layout = new DelibHudLayout();
            if (string.IsNullOrWhiteSpace(json)) return layout;
            object root;
            try { int i = 0; root = MiniJson.Value(json, ref i); }
            catch { return layout; }
            var obj = root as Dictionary<string, object>;
            if (obj == null) return layout;
            object sv;
            if (obj.TryGetValue("schema", out sv) && sv is double) layout.Schema = (int)(double)sv;
            object mods;
            if (!obj.TryGetValue("mods", out mods)) return layout;
            var md = mods as Dictionary<string, object>;
            if (md == null) return layout;
            foreach (KeyValuePair<string, object> kv in md)
            {
                var e = kv.Value as Dictionary<string, object>;
                if (e == null) continue;
                object xo, yo;
                if (!e.TryGetValue("x", out xo) || !e.TryGetValue("y", out yo)) continue;
                if (!(xo is double) || !(yo is double)) continue;
                layout.Set(kv.Key, (float)(double)xo, (float)(double)yo);
            }
            return layout;
        }

        // ------------------------------------------------------------------ file


        /// <summary>
        /// plugins\LSPDFR folder, resolved like CareerStore.ResolveDataDir. LSPDFR loads plugin DLLs from memory, so
        /// Assembly.Location is "" at runtime; then the game folder (app base directory, then working directory) plus
        /// plugins\LSPDFR is used. Returns null when nothing is available.
        /// </summary>
        public static string ResolvePluginDir(string assemblyLocation, string baseDirectory, string currentDirectory)
        {
            try
            {
                if (!string.IsNullOrEmpty(assemblyLocation))
                {
                    string dir = Path.GetDirectoryName(Path.GetFullPath(assemblyLocation));
                    if (!string.IsNullOrEmpty(dir)) return dir;
                }
            }
            catch { }
            try
            {
                if (!string.IsNullOrEmpty(baseDirectory))
                    return Path.Combine(Path.GetFullPath(baseDirectory), "plugins", "LSPDFR");
            }
            catch { }
            try
            {
                if (!string.IsNullOrEmpty(currentDirectory))
                    return Path.Combine(Path.GetFullPath(currentDirectory), "plugins", "LSPDFR");
            }
            catch { }
            return null;
        }

        /// <summary>Full path of DELIB_HudLayout.json in the resolved plugins\LSPDFR folder (null when it cannot be resolved).</summary>
        public static string ResolvePath(string assemblyLocation, string baseDirectory, string currentDirectory)
        {
            string dir = ResolvePluginDir(assemblyLocation, baseDirectory, currentDirectory);
            return string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, FileName);
        }

        /// <summary>Same, from this assembly's location (often "" when LSPDFR loaded it from memory), AppDomain.CurrentDomain.BaseDirectory and Environment.CurrentDirectory.</summary>
        public static string ResolvePathFor(System.Reflection.Assembly assembly)
        {
            string loc = null, baseDir = null, cwd = null;
            try { if (assembly != null) loc = assembly.Location; } catch { }
            try { baseDir = AppDomain.CurrentDomain.BaseDirectory; } catch { }
            try { cwd = Environment.CurrentDirectory; } catch { }
            return ResolvePath(loc, baseDir, cwd);
        }
        /// <summary>DELIB_HudLayout.json in the folder of the given assembly path (plugins\LSPDFR), never the CWD.</summary>
        public static string PathNextTo(string assemblyLocation)
        {
            if (string.IsNullOrEmpty(assemblyLocation)) return null;
            try
            {
                string dir = Path.GetDirectoryName(Path.GetFullPath(assemblyLocation));
                return string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, FileName);
            }
            catch { return null; }
        }

        /// <summary>Reads the layout; a missing or unreadable file gives an empty layout (all defaults).</summary>
        public static DelibHudLayout Load(string path)
        {
            if (string.IsNullOrEmpty(path)) return new DelibHudLayout();
            try
            {
                if (!File.Exists(path)) return new DelibHudLayout();
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var sr = new StreamReader(fs, Encoding.UTF8))
                    return Parse(sr.ReadToEnd());
            }
            catch { return new DelibHudLayout(); }
        }

        /// <summary>Atomic save: write path.tmp, then replace (readers see the old or the new file, never half of one).</summary>
        public static void SaveAtomic(string path, DelibHudLayout layout)
        {
            if (string.IsNullOrEmpty(path)) throw new ArgumentException("path");
            if (layout == null) layout = new DelibHudLayout();
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, layout.ToJson(), new UTF8Encoding(false));
            Exception last = null;
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    if (File.Exists(path)) File.Replace(tmp, path, null, true);
                    else File.Move(tmp, path);
                    return;
                }
                catch (Exception ex) { last = ex; System.Threading.Thread.Sleep(20); }
            }
            try { File.Copy(tmp, path, true); File.Delete(tmp); return; }
            catch (Exception ex) { last = ex; }
            throw new IOException("Could not save " + path + ": " + (last != null ? last.Message : "unknown"), last);
        }

        // ------------------------------------------------------------------ helpers

        public static bool Finite(float v) { return !float.IsNaN(v) && !float.IsInfinity(v); }

        public static float Clamp(float v, float lo, float hi)
        {
            if (float.IsNaN(v)) return lo;
            return v < lo ? lo : v > hi ? hi : v;
        }

        /// <summary>Minimal JSON reader (objects, arrays, strings, numbers, true/false/null).</summary>
        private static class MiniJson
        {
            internal static object Value(string s, ref int i)
            {
                Ws(s, ref i);
                if (i >= s.Length) throw new FormatException("eof");
                char c = s[i];
                if (c == '{') return Obj(s, ref i);
                if (c == '[') return Arr(s, ref i);
                if (c == '"') return Str(s, ref i);
                if (c == 't' && Lit(s, ref i, "true")) return true;
                if (c == 'f' && Lit(s, ref i, "false")) return false;
                if (c == 'n' && Lit(s, ref i, "null")) return null;
                return Num(s, ref i);
            }

            private static void Ws(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }

            private static bool Lit(string s, ref int i, string lit)
            {
                if (string.CompareOrdinal(s, i, lit, 0, lit.Length) != 0) throw new FormatException("literal");
                i += lit.Length;
                return true;
            }

            private static Dictionary<string, object> Obj(string s, ref int i)
            {
                var d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                i++;
                Ws(s, ref i);
                if (i < s.Length && s[i] == '}') { i++; return d; }
                for (int guard = 0; guard < 10000; guard++)
                {
                    Ws(s, ref i);
                    string k = Str(s, ref i);
                    Ws(s, ref i);
                    if (i >= s.Length || s[i] != ':') throw new FormatException(":");
                    i++;
                    d[k] = Value(s, ref i);
                    Ws(s, ref i);
                    if (i >= s.Length) throw new FormatException("eof");
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == '}') { i++; return d; }
                    throw new FormatException("obj");
                }
                throw new FormatException("too big");
            }

            private static List<object> Arr(string s, ref int i)
            {
                var l = new List<object>();
                i++;
                Ws(s, ref i);
                if (i < s.Length && s[i] == ']') { i++; return l; }
                for (int guard = 0; guard < 10000; guard++)
                {
                    l.Add(Value(s, ref i));
                    Ws(s, ref i);
                    if (i >= s.Length) throw new FormatException("eof");
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == ']') { i++; return l; }
                    throw new FormatException("arr");
                }
                throw new FormatException("too big");
            }

            private static string Str(string s, ref int i)
            {
                if (i >= s.Length || s[i] != '"') throw new FormatException("str");
                i++;
                var sb = new StringBuilder();
                while (i < s.Length)
                {
                    char c = s[i++];
                    if (c == '"') return sb.ToString();
                    if (c == '\\' && i < s.Length)
                    {
                        char e = s[i++];
                        switch (e)
                        {
                            case 'n': sb.Append('\n'); break;
                            case 't': sb.Append('\t'); break;
                            case 'r': sb.Append('\r'); break;
                            case 'b': sb.Append('\b'); break;
                            case 'f': sb.Append('\f'); break;
                            case 'u':
                                if (i + 4 > s.Length) throw new FormatException("u");
                                sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                                i += 4;
                                break;
                            default: sb.Append(e); break;
                        }
                    }
                    else sb.Append(c);
                }
                throw new FormatException("unterminated");
            }

            private static double Num(string s, ref int i)
            {
                int start = i;
                while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
                if (i == start) throw new FormatException("num");
                return double.Parse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture);
            }
        }
    }

    /// <summary>
    /// Polls DELIB_HudLayout.json's last-write time (at most every intervalMs) and reloads when it changes.
    /// Call Poll() from a game fiber only; Current is safe to read from any thread (immutable once published).
    /// </summary>
    public sealed class DelibHudLayoutWatcher
    {
        private readonly string _path;
        private readonly int _intervalMs;
        private int _lastPoll;
        private bool _polled;
        private long _stamp = long.MinValue;
        private volatile DelibHudLayout _current = new DelibHudLayout();

        public DelibHudLayoutWatcher(string path, int intervalMs = 750)
        {
            _path = path;
            _intervalMs = intervalMs < 100 ? 100 : intervalMs;
        }

        public string FilePath { get { return _path; } }
        public DelibHudLayout Current { get { return _current; } }

        /// <summary>Returns true when a new layout was loaded. Never throws.</summary>
        public bool Poll(int nowTick, bool force = false)
        {
            if (!force && _polled && unchecked(nowTick - _lastPoll) < _intervalMs) return false;
            _polled = true;
            _lastPoll = nowTick;
            try
            {
                long stamp = 0;
                if (!string.IsNullOrEmpty(_path) && File.Exists(_path)) stamp = File.GetLastWriteTimeUtc(_path).Ticks ^ new FileInfo(_path).Length;
                if (stamp == _stamp && !force) return false;
                _stamp = stamp;
                _current = stamp == 0 ? new DelibHudLayout() : DelibHudLayout.Load(_path);
                return true;
            }
            catch { return false; }
        }
    }

    /// <summary>
    /// The size this mod's HUD overlay was last laid out at, in screen pixels (written by the mod, read by the K9 tablet's
    /// HUD Layout editor through reflection so its drag frames match the real overlay). Plain floats: no game calls.
    /// </summary>
    public static class DelibHudReport
    {
        private static volatile float[] _size;

        public static void Report(float w, float h)
        {
            if (!DelibHudLayout.Finite(w) || !DelibHudLayout.Finite(h) || w <= 0f || h <= 0f) return;
            float[] cur = _size;
            if (cur != null && Math.Abs(cur[0] - w) < 0.5f && Math.Abs(cur[1] - h) < 0.5f) return;
            _size = new[] { w, h };
        }

        /// <summary>{w, h} in pixels, or null when the overlay has not been laid out yet.</summary>
        public static float[] GetSize()
        {
            float[] s = _size;
            return s == null ? null : new[] { s[0], s[1] };
        }
    }
}
