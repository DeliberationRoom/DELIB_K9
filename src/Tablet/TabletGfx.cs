using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Rage;
using Graphics = Rage.Graphics;

namespace DELIB_K9
{
    /// <summary>
    /// ITabletGfx over Rage.Graphics. Rounded shapes are built from plain rectangles plus small cached
    /// quarter-circle textures (never a screen-sized texture), symbols are cached 96px textures.
    /// Render thread only (Dispose takes the same lock).
    /// </summary>
    internal sealed class RageTabletGfx : ITabletGfx, IDisposable
    {
        private sealed class Tex : IDisposable
        {
            internal Bitmap Bmp;
            internal BitmapData Data;
            internal Tex(Bitmap bmp)
            {
                Bmp = bmp;
                Data = bmp.LockBits(new Rectangle(Point.Empty, bmp.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            }
            public void Dispose() { try { Bmp.UnlockBits(Data); } catch { } Bmp.Dispose(); }
        }

        private readonly object _lock = new object();
        private readonly Dictionary<long, Tex> _corners = new Dictionary<long, Tex>();
        private readonly Dictionary<long, Tex> _symbols = new Dictionary<long, Tex>();
        private Graphics _g;

        internal void Begin(Graphics g) { _g = g; }

        internal object Lock { get { return _lock; } }

        public void Rect(float x, float y, float w, float h, Color c)
        {
            if (w <= 0f || h <= 0f) return;
            _g.DrawRectangle(new RectangleF(x, y, w, h), c);
        }

        public void RoundRect(float x, float y, float w, float h, Color c, float radius, int corners)
        {
            int r = (int)Math.Min(radius, Math.Min(w, h) / 2f);
            if (r < 2 || corners == 0) { Rect(x, y, w, h, c); return; }
            Rect(x + r, y, w - 2 * r, h, c);
            if (h - 2 * r > 0f)
            {
                Rect(x, y + r, r, h - 2 * r, c);
                Rect(x + w - r, y + r, r, h - 2 * r, c);
            }
            Corner(x, y, r, c, 0, (corners & 1) != 0);
            Corner(x + w - r, y, r, c, 1, (corners & 2) != 0);
            Corner(x + w - r, y + h - r, r, c, 2, (corners & 4) != 0);
            Corner(x, y + h - r, r, c, 3, (corners & 8) != 0);
        }

        private void Corner(float x, float y, int r, Color c, int idx, bool round)
        {
            if (!round) { Rect(x, y, r, r, c); return; }
            long key = ((long)(uint)c.ToArgb() << 24) | ((long)r << 4) | (long)idx;
            Tex t;
            if (!_corners.TryGetValue(key, out t))
            {
                if (_corners.Count > 600) Clear(_corners);
                var bmp = new Bitmap(r, r, PixelFormat.Format32bppArgb);
                using (System.Drawing.Graphics gg = System.Drawing.Graphics.FromImage(bmp))
                using (var brush = new SolidBrush(c))
                {
                    gg.SmoothingMode = SmoothingMode.AntiAlias;
                    gg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    float ox = (idx == 1 || idx == 2) ? -r : 0f, oy = (idx == 2 || idx == 3) ? -r : 0f;
                    gg.FillEllipse(brush, ox, oy, r * 2f, r * 2f);
                }
                t = new Tex(bmp);
                _corners[key] = t;
            }
            _g.DrawTexture(t.Bmp, t.Data.Stride, t.Data.Scan0, x, y, r, r);
        }

        public void Text(string s, bool strong, float size, float x, float y, Color c)
        {
            if (string.IsNullOrEmpty(s)) return;
            _g.DrawText(s, strong ? "Segoe UI Semibold" : "Segoe UI", size, new PointF(x, y), c);
        }

        public float Measure(string s, bool strong, float size)
        {
            if (string.IsNullOrEmpty(s)) return 0f;
            try { return Graphics.MeasureText(s, strong ? "Segoe UI Semibold" : "Segoe UI", size).Width; }
            catch { return s.Length * size * 0.55f; }
        }

        public void Symbol(TabletSymbol symbol, float x, float y, float size, Color c)
        {
            long key = ((long)symbol << 32) | (uint)c.ToArgb();
            Tex t;
            if (!_symbols.TryGetValue(key, out t))
            {
                if (_symbols.Count > 300) Clear(_symbols);
                var bmp = new Bitmap(TabletSymbols.BitmapSize, TabletSymbols.BitmapSize, PixelFormat.Format32bppArgb);
                TabletSymbols.PaintTo(bmp, symbol, c);
                t = new Tex(bmp);
                _symbols[key] = t;
            }
            _g.DrawTexture(t.Bmp, t.Data.Stride, t.Data.Scan0, x, y, size, size);
        }

        private static void Clear(Dictionary<long, Tex> d)
        {
            foreach (Tex t in d.Values) t.Dispose();
            d.Clear();
        }

        public void Dispose()
        {
            lock (_lock)
            {
                Clear(_corners);
                Clear(_symbols);
            }
        }
    }
}
