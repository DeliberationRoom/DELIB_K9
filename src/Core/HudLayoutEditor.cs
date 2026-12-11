using System;
using System.Collections.Generic;

namespace DELIB_K9.Core
{
    /// <summary>One draggable frame in the HUD Layout editor (pixels).</summary>
    public sealed class HudEditBox
    {
        public string Mod = "";
        public string Label = "";
        public float X, Y, W, H;
        /// <summary>True when the box has a saved / dragged position; false = follows the mod's default.</summary>
        public bool Custom;

        public bool Contains(float px, float py) { return px >= X && py >= Y && px <= X + W && py <= Y + H; }
        public HudEditBox Copy() { return new HudEditBox { Mod = Mod, Label = Label, X = X, Y = Y, W = W, H = H, Custom = Custom }; }
    }

    /// <summary>
    /// Pure model behind the tablet's click-and-drag HUD Layout editor: boxes for the installed DELIB HUD mods only, drag
    /// with clamping to the screen, reset to defaults, and conversion to / from DELIB_HudLayout.json. No game calls.
    /// </summary>
    public sealed class HudLayoutEditor
    {
        /// <summary>DLL file name per HUD mod (same plugins\LSPDFR folder as the tablet DLL).</summary>
        public static readonly string[][] ModDlls =
        {
            new[] { DelibHudLayout.Bodycam, "DELIB_Bodycam.dll" },
            new[] { DelibHudLayout.Callout, "DLIB_callouts.dll" },
            new[] { DelibHudLayout.Radar, "DELIB_SpeedEnforcement.dll" },
            new[] { DelibHudLayout.Mdt, "PoliceComputer.dll" },
        };

        public const int ToolbarNone = -1, ToolbarSave = 0, ToolbarCancel = 1, ToolbarReset = 2;
        public static readonly string[] ToolbarLabels = { "Save", "Cancel", "Reset Defaults" };
        public const string DragHint = "Drag a box to move it.  Enter = Save,  Esc = Cancel";

        private readonly List<HudEditBox> _boxes = new List<HudEditBox>();
        private readonly float _resW, _resH;
        private int _drag = -1;
        private float _grabDx, _grabDy;

        public bool Dirty { get; private set; }
        public float ResW { get { return _resW; } }
        public float ResH { get { return _resH; } }
        public int DraggingIndex { get { return _drag; } }
        public IList<HudEditBox> Boxes { get { return _boxes.AsReadOnly(); } }

        /// <summary>Mods whose DLL exists (fileExists gets the bare DLL file name).</summary>
        public static List<string> InstalledMods(Func<string, bool> fileExists)
        {
            var mods = new List<string>();
            if (fileExists == null) return mods;
            foreach (string[] md in ModDlls)
            {
                bool ok;
                try { ok = fileExists(md[1]); } catch { ok = false; }
                if (ok) mods.Add(md[0]);
            }
            return mods;
        }

        public HudLayoutEditor(DelibHudLayout saved, IList<string> installedMods, float resW, float resH, Func<string, float[]> sizeOf)
        {
            _resW = DelibHudLayout.Finite(resW) && resW > 0f ? resW : 1920f;
            _resH = DelibHudLayout.Finite(resH) && resH > 0f ? resH : 1080f;
            if (saved == null) saved = new DelibHudLayout();
            if (installedMods == null) return;
            foreach (string mod in DelibHudLayout.Mods)
            {
                if (!Contains(installedMods, mod)) continue;
                float[] size = null;
                if (sizeOf != null) { try { size = sizeOf(mod); } catch { size = null; } }
                if (size == null || size.Length < 2 || !DelibHudLayout.Finite(size[0]) || !DelibHudLayout.Finite(size[1]) || size[0] <= 1f || size[1] <= 1f)
                    size = DelibHudLayout.NominalSize(mod, _resW, _resH);
                float w = Math.Min(size[0], _resW), h = Math.Min(size[1], _resH);
                float[] o = saved.Resolve(mod, _resW, _resH, w, h);
                _boxes.Add(new HudEditBox { Mod = mod, Label = DelibHudLayout.DisplayName(mod), X = o[0], Y = o[1], W = w, H = h, Custom = saved.Has(mod) });
            }
        }

        private static bool Contains(IList<string> list, string mod)
        {
            foreach (string s in list) if (string.Equals(s, mod, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>Topmost box under the point (later boxes draw on top), or -1.</summary>
        public int HitTest(float px, float py)
        {
            for (int i = _boxes.Count - 1; i >= 0; i--) if (_boxes[i].Contains(px, py)) return i;
            return -1;
        }

        public bool BeginDrag(float px, float py)
        {
            int i = HitTest(px, py);
            if (i < 0) { _drag = -1; return false; }
            _drag = i;
            _grabDx = px - _boxes[i].X;
            _grabDy = py - _boxes[i].Y;
            return true;
        }

        /// <summary>Moves the dragged box so the grab point follows the cursor; the box stays fully on screen.</summary>
        public bool DragTo(float px, float py)
        {
            if (_drag < 0 || _drag >= _boxes.Count) return false;
            HudEditBox b = _boxes[_drag];
            float[] p = DelibHudLayout.ClampPixels(px - _grabDx, py - _grabDy, b.W, b.H, _resW, _resH);
            if (Math.Abs(p[0] - b.X) < 0.5f && Math.Abs(p[1] - b.Y) < 0.5f) return false;
            b.X = p[0]; b.Y = p[1];
            b.Custom = true;
            Dirty = true;
            return true;
        }

        public void EndDrag() { _drag = -1; }

        /// <summary>Every installed box back to its default spot (the saved file then drops their entries).</summary>
        public void ResetDefaults()
        {
            foreach (HudEditBox b in _boxes)
            {
                float[] o = DelibHudLayout.DefaultOrigin(b.Mod, _resW, _resH, b.W, b.H);
                b.X = o[0]; b.Y = o[1];
                b.Custom = false;
            }
            _drag = -1;
            Dirty = true;
        }

        /// <summary>
        /// Layout to save: entries of mods that are not installed are kept from baseLayout untouched; installed boxes
        /// with a custom position are stored normalized, the rest are removed so they follow their defaults.
        /// </summary>
        public DelibHudLayout ToLayout(DelibHudLayout baseLayout)
        {
            DelibHudLayout l = baseLayout != null ? baseLayout.Clone() : new DelibHudLayout();
            l.Schema = DelibHudLayout.SchemaVersion;
            foreach (HudEditBox b in _boxes)
            {
                if (!b.Custom) { l.Remove(b.Mod); continue; }
                float[] n = DelibHudLayout.ToNormalized(b.X, b.Y, b.W, b.H, _resW, _resH);
                l.Set(b.Mod, n[0], n[1]);
            }
            return l;
        }

        public void MarkSaved() { Dirty = false; }

        public List<HudEditBox> Snapshot()
        {
            var list = new List<HudEditBox>(_boxes.Count);
            foreach (HudEditBox b in _boxes) list.Add(b.Copy());
            return list;
        }

        // ------------------------------------------------------------------ toolbar (top-centre, pixels)

        public static float UiScale(float resH)
        {
            if (!DelibHudLayout.Finite(resH) || resH <= 0f) return 1f;
            float k = resH / 1080f;
            return k < 0.6f ? 0.6f : k;
        }

        /// <summary>Floating toolbar {x, y, w, h}: hint line on top, then Save / Cancel / Reset Defaults.</summary>
        public static float[] Toolbar(float resW, float resH)
        {
            float k = UiScale(resH);
            float pad = 14f * k, bw = 132f * k, gap = 10f * k, hintH = 22f * k, bh = 34f * k;
            float w = bw * 3f + gap * 2f + pad * 2f;
            float h = pad + hintH + 8f * k + bh + pad;
            float x = (float)Math.Round((resW - w) / 2f), y = (float)Math.Round(16f * k);
            return new[] { x, y, (float)Math.Round(w), (float)Math.Round(h) };
        }

        /// <summary>Button {x, y, w, h} (0 Save, 1 Cancel, 2 Reset Defaults).</summary>
        public static float[] ToolbarButton(int index, float resW, float resH)
        {
            float k = UiScale(resH);
            float[] t = Toolbar(resW, resH);
            float pad = 14f * k, bw = 132f * k, gap = 10f * k, hintH = 22f * k, bh = 34f * k;
            float x = t[0] + pad + index * (bw + gap);
            float y = t[1] + pad + hintH + 8f * k;
            return new[] { (float)Math.Round(x), (float)Math.Round(y), (float)Math.Round(bw), (float)Math.Round(bh) };
        }

        public static int ToolbarHit(float px, float py, float resW, float resH)
        {
            for (int i = 0; i < 3; i++)
            {
                float[] b = ToolbarButton(i, resW, resH);
                if (px >= b[0] && py >= b[1] && px <= b[0] + b[2] && py <= b[1] + b[3]) return i;
            }
            return ToolbarNone;
        }

        public static bool InToolbar(float px, float py, float resW, float resH)
        {
            float[] t = Toolbar(resW, resH);
            return px >= t[0] && py >= t[1] && px <= t[0] + t[2] && py <= t[1] + t[3];
        }
    }
}
