using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace DELIB_K9
{
    internal enum TabletSymbol { None, Badge, Home, Paw, Gear, Camera, Radar, Computer, ChevLeft, ChevRight, ChevUp, ChevDown, Sun }

    /// <summary>Vector symbols painted with GDI+ onto 24x24 art (scaled 4x into a 96px bitmap by callers). No game types.</summary>
    internal static class TabletSymbols
    {
        internal const int BitmapSize = 96;

        internal static TabletSymbol FromName(string icon)
        {
            switch ((icon ?? "").ToLowerInvariant())
            {
                case "paw": return TabletSymbol.Paw;
                case "gear": case "settings": return TabletSymbol.Gear;
                case "camera": return TabletSymbol.Camera;
                case "shield": case "badge": return TabletSymbol.Badge;
                case "radar": return TabletSymbol.Radar;
                case "computer": return TabletSymbol.Computer;
                case "home": return TabletSymbol.Home;
                case "sun": case "weather": return TabletSymbol.Sun;
                default: return TabletSymbol.None;
            }
        }

        /// <summary>Paints into a fresh 96x96 ARGB bitmap in the given colour.</summary>
        internal static void PaintTo(Bitmap bmp, TabletSymbol symbol, Color color)
        {
            using (Graphics g = Graphics.FromImage(bmp))
            using (var pen = new Pen(color, 1.7f))
            using (var brush = new SolidBrush(color))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.ScaleTransform(BitmapSize / 24f, BitmapSize / 24f);
                pen.StartCap = pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                Paint(g, pen, brush, symbol);
            }
        }

        private static void Lines(Graphics g, Pen p, params float[] c)
        {
            var pts = new PointF[c.Length / 2];
            for (int i = 0; i < pts.Length; i++) pts[i] = new PointF(c[i * 2], c[i * 2 + 1]);
            g.DrawLines(p, pts);
        }

        private static void Paint(Graphics g, Pen p, Brush b, TabletSymbol symbol)
        {
            switch (symbol)
            {
                case TabletSymbol.Badge:
                    g.DrawPolygon(p, new[] { new PointF(3, 5), new PointF(7, 3), new PointF(12, 4), new PointF(17, 3), new PointF(21, 5),
                        new PointF(20, 13), new PointF(17, 18), new PointF(12, 22), new PointF(7, 18), new PointF(4, 13) });
                    var star = new PointF[12];
                    for (int i = 0; i < star.Length; i++)
                    {
                        double a = -Math.PI / 2 + i * Math.PI / 6;
                        float r = i % 2 == 0 ? 5 : 2.4f;
                        star[i] = new PointF(12 + (float)Math.Cos(a) * r, 11.5f + (float)Math.Sin(a) * r);
                    }
                    g.FillPolygon(b, star);
                    break;
                case TabletSymbol.Home:
                    g.DrawRectangle(p, 3, 3, 7, 7); g.DrawRectangle(p, 14, 3, 7, 7);
                    g.DrawRectangle(p, 3, 14, 7, 7); g.DrawRectangle(p, 14, 14, 7, 7);
                    break;
                case TabletSymbol.Paw:
                    g.FillEllipse(b, 3f, 8.5f, 4.4f, 5.6f);
                    g.FillEllipse(b, 7.2f, 3.6f, 4.4f, 5.8f);
                    g.FillEllipse(b, 12.4f, 3.6f, 4.4f, 5.8f);
                    g.FillEllipse(b, 16.6f, 8.5f, 4.4f, 5.6f);
                    g.FillEllipse(b, 6.2f, 11.5f, 11.6f, 9.6f);
                    break;
                case TabletSymbol.Gear:
                    g.DrawEllipse(p, 5, 5, 14, 14); g.DrawEllipse(p, 9, 9, 6, 6);
                    for (int i = 0; i < 8; i++)
                    {
                        double a = i * Math.PI / 4;
                        g.DrawLine(p, 12 + (float)Math.Cos(a) * 7, 12 + (float)Math.Sin(a) * 7, 12 + (float)Math.Cos(a) * 10, 12 + (float)Math.Sin(a) * 10);
                    }
                    break;
                case TabletSymbol.Camera:
                    g.DrawRectangle(p, 2.5f, 6.5f, 14, 11);
                    g.FillPolygon(b, new[] { new PointF(17.5f, 10.5f), new PointF(22, 7.5f), new PointF(22, 16.5f), new PointF(17.5f, 13.5f) });
                    g.FillEllipse(b, 5, 9, 3.2f, 3.2f);
                    break;
                case TabletSymbol.Radar:
                    g.DrawEllipse(p, 3, 3, 18, 18); g.DrawEllipse(p, 7.5f, 7.5f, 9, 9);
                    g.FillEllipse(b, 10.5f, 10.5f, 3, 3);
                    g.DrawLine(p, 12, 12, 18.5f, 5.5f);
                    break;
                case TabletSymbol.Computer:
                    g.DrawRectangle(p, 2.5f, 4, 19, 12.5f);
                    g.DrawLine(p, 12, 16.5f, 12, 20); g.DrawLine(p, 7, 20, 17, 20);
                    break;
                case TabletSymbol.ChevLeft: Lines(g, p, 15, 5, 8, 12, 15, 19); break;
                case TabletSymbol.ChevRight: Lines(g, p, 9, 5, 16, 12, 9, 19); break;
                case TabletSymbol.ChevUp: Lines(g, p, 5, 15, 12, 8, 19, 15); break;
                case TabletSymbol.ChevDown: Lines(g, p, 5, 9, 12, 16, 19, 9); break;
                case TabletSymbol.Sun:
                    g.FillEllipse(b, 7.5f, 7.5f, 9, 9);
                    for (int i = 0; i < 8; i++)
                    {
                        double a = i * Math.PI / 4;
                        g.DrawLine(p, 12 + (float)Math.Cos(a) * 7, 12 + (float)Math.Sin(a) * 7, 12 + (float)Math.Cos(a) * 9.5f, 12 + (float)Math.Sin(a) * 9.5f);
                    }
                    break;
            }
        }
    }
}
