using System;
using System.Collections.Generic;
using System.Drawing;
using DELIB_K9.Core;

namespace DELIB_K9
{
    /// <summary>Drawing surface in screen pixels. Implemented over Rage.Graphics (game) and GDI+ (preview tool).</summary>
    internal interface ITabletGfx
    {
        void Rect(float x, float y, float w, float h, Color c);
        void RoundRect(float x, float y, float w, float h, Color c, float radius, int corners);   // corners: 1 TL, 2 TR, 4 BR, 8 BL
        void Text(string s, bool strong, float size, float x, float y, Color c);
        float Measure(string s, bool strong, float size);
        void Symbol(TabletSymbol symbol, float x, float y, float size, Color c);
    }

    /// <summary>
    /// Draws the tablet in the style of the Police Computer's expanded workspace: monitor bezel, sidebar, header,
    /// card panels, rounded rows. Pure drawing from an immutable TabletView; no game calls, low per-frame allocation
    /// (text widths and ellipsis fits are cached).
    /// </summary>
    internal sealed class TabletRenderer
    {
        // Palette (same values as the Police Computer MDT)
        internal static readonly Color FrameColor = Color.FromArgb(255, 36, 51, 74);
        internal static readonly Color Background = Color.FromArgb(255, 11, 18, 30);
        internal static readonly Color Sidebar = Color.FromArgb(255, 15, 24, 39);
        internal static readonly Color CardC = Color.FromArgb(255, 19, 30, 47);
        internal static readonly Color CardHover = Color.FromArgb(255, 29, 44, 67);
        internal static readonly Color Border = Color.FromArgb(255, 42, 59, 85);
        internal static readonly Color Accent = Color.FromArgb(255, 84, 164, 255);
        internal static readonly Color Selection = Color.FromArgb(255, 23, 47, 82);
        internal static readonly Color White = Color.FromArgb(255, 236, 242, 250);
        internal static readonly Color Muted = Color.FromArgb(255, 150, 167, 192);
        internal static readonly Color Amber = Color.FromArgb(255, 240, 182, 84);
        internal static readonly Color Red = Color.FromArgb(255, 236, 94, 94);
        internal static readonly Color Green = Color.FromArgb(255, 74, 206, 132);
        internal static readonly Color Gold = Color.FromArgb(255, 214, 172, 84);
        internal static readonly Color Bezel = Color.FromArgb(255, 20, 22, 27);
        internal static readonly Color BezelEdge = Color.FromArgb(255, 44, 47, 55);
        private static readonly Color Dim = Color.FromArgb(120, 0, 0, 0);

        private struct TKey : IEquatable<TKey>
        {
            public string S; public int A, B;
            public bool Equals(TKey o) { return A == o.A && B == o.B && string.Equals(S, o.S, StringComparison.Ordinal); }
            public override bool Equals(object o) { return o is TKey && Equals((TKey)o); }
            public override int GetHashCode() { unchecked { return (S == null ? 0 : S.GetHashCode()) * 31 + A * 7 + B; } }
        }

        private static readonly string[] Nums = MakeNums();
        private static string[] MakeNums() { var a = new string[101]; for (int i = 0; i <= 100; i++) a[i] = i.ToString(); return a; }
        private static string Num(int n) { return n >= 0 && n <= 100 ? Nums[n] : n.ToString(); }

        private ITabletGfx _g;
        private float _u, _ox, _oy;
        private int _alpha = 255;
        private readonly Dictionary<TKey, float> _measure = new Dictionary<TKey, float>();
        private readonly Dictionary<TKey, string> _fit = new Dictionary<TKey, string>();
        private float _hl;
        private int _hlScreen = -1;
        private bool _hlInit;
        private int _lastTick;

        /// <summary>Call when the tablet (re)opens: the selection highlight snaps instead of gliding.</summary>
        internal void ResetAnimation() { _hlInit = false; }

        // Extra palette for the iPad-style home screen.
        private static readonly Color WallTop = Color.FromArgb(255, 24, 44, 78);
        private static readonly Color WallBottom = Color.FromArgb(255, 8, 13, 24);
        private static readonly Color WidgetC = Color.FromArgb(255, 17, 29, 50);
        private static readonly Color WidgetEdge = Color.FromArgb(255, 46, 66, 98);
        private static readonly Color Shadow = Color.FromArgb(150, 0, 0, 0);
        private static readonly Color CursorEdge = Color.FromArgb(255, 10, 16, 26);

        // =============================================================== helpers (logical units, pixel-snapped)

        private Color A(Color c) { return _alpha >= 255 ? c : Color.FromArgb(c.A * _alpha / 255, c); }
        private int Sx(float lx) { return (int)Math.Round(_ox + lx * _u); }
        private int Sy(float ly) { return (int)Math.Round(_oy + ly * _u); }
        private int Bw { get { return Math.Max(1, (int)(_u * 0.6f)); } }

        private void Box(float lx, float ly, float lw, float lh, Color c)
        {
            int x0 = Sx(lx), y0 = Sy(ly), x1 = Sx(lx + lw), y1 = Sy(ly + lh);
            _g.Rect(x0, y0, Math.Max(1, x1 - x0), Math.Max(1, y1 - y0), A(c));
        }

        private int Rp(float r, int w, int h)
        {
            int rp = (int)Math.Round(r * _u);
            int max = Math.Min(w, h) / 2;
            return rp > max ? max : (rp < 0 ? 0 : rp);
        }

        /// <summary>Row 'yy' (0-based inside a w x h pixel box) of a rounded rect: left and right insets.</summary>
        private static void RowInsets(int yy, int h, int rp, int corners, out int l, out int r)
        {
            l = 0; r = 0;
            if (rp <= 0) return;
            if (yy < rp)
            {
                int ins = TabletLayout.RoundInset(rp, yy);
                if ((corners & 1) != 0) l = ins;
                if ((corners & 2) != 0) r = ins;
            }
            else if (yy >= h - rp)
            {
                int ins = TabletLayout.RoundInset(rp, h - 1 - yy);
                if ((corners & 8) != 0) l = ins;
                if ((corners & 4) != 0) r = ins;
            }
        }

        /// <summary>Filled rounded rect from 1px rows (runs of equal rows merged). Exact pixels, no textures.</summary>
        private void FillPx(int x0, int y0, int w, int h, Color c, int rp, int corners)
        {
            if (w <= 0 || h <= 0) return;
            if (rp <= 0 || corners == 0) { _g.Rect(x0, y0, w, h, c); return; }
            int runStart = 0, runL = -1, runR = -1;
            for (int yy = 0; yy <= h; yy++)
            {
                int l = -1, r = -1;
                if (yy < h) RowInsets(yy, h, rp, corners, out l, out r);
                if (yy == h || l != runL || r != runR)
                {
                    if (yy > 0 && runL >= 0 && w - runL - runR > 0) _g.Rect(x0 + runL, y0 + runStart, w - runL - runR, yy - runStart, c);
                    runStart = yy; runL = l; runR = r;
                }
            }
        }

        /// <summary>A bw-pixel rounded outline (outer edge = the rect, inner edge concentric). Only the ring is drawn.</summary>
        private void RingPx(int x0, int y0, int w, int h, Color c, int rp, int corners, int bw)
        {
            if (w <= 0 || h <= 0) return;
            if (bw * 2 >= w || bw * 2 >= h) { FillPx(x0, y0, w, h, c, rp, corners); return; }
            int irp = Math.Max(0, rp - bw), iw = w - 2 * bw, ih = h - 2 * bw;
            // segments per row: [a0,a1) and [b0,b1); merged over equal rows
            int runStart = 0, ra0 = -9, ra1 = -9, rb0 = -9, rb1 = -9;
            for (int yy = 0; yy <= h; yy++)
            {
                int a0 = -1, a1 = -1, b0 = -1, b1 = -1;
                if (yy < h)
                {
                    int ol, or;
                    RowInsets(yy, h, rp, corners, out ol, out or);
                    int iy = yy - bw;
                    if (iy >= 0 && iy < ih)
                    {
                        int il, ir;
                        RowInsets(iy, ih, irp, corners, out il, out ir);
                        a0 = ol; a1 = bw + il;
                        b0 = w - bw - ir; b1 = w - or;
                    }
                    else { a0 = ol; a1 = w - or; b0 = b1 = 0; }
                }
                if (yy == h || a0 != ra0 || a1 != ra1 || b0 != rb0 || b1 != rb1)
                {
                    int rows = yy - runStart;
                    if (yy > 0 && rows > 0)
                    {
                        if (ra1 > ra0) _g.Rect(x0 + ra0, y0 + runStart, ra1 - ra0, rows, c);
                        if (rb1 > rb0) _g.Rect(x0 + rb0, y0 + runStart, rb1 - rb0, rows, c);
                    }
                    runStart = yy; ra0 = a0; ra1 = a1; rb0 = b0; rb1 = b1;
                }
            }
        }

        private void Surf(float lx, float ly, float lw, float lh, Color c, float r = 6f, int corners = 15)
        {
            int x0 = Sx(lx), y0 = Sy(ly), x1 = Sx(lx + lw), y1 = Sy(ly + lh);
            int w = Math.Max(1, x1 - x0), h = Math.Max(1, y1 - y0);
            FillPx(x0, y0, w, h, A(c), Rp(r, w, h), corners);
        }

        private void Ring(float lx, float ly, float lw, float lh, Color c, float r = 6f, int bw = 0)
        {
            int x0 = Sx(lx), y0 = Sy(ly), x1 = Sx(lx + lw), y1 = Sy(ly + lh);
            int w = Math.Max(1, x1 - x0), h = Math.Max(1, y1 - y0);
            RingPx(x0, y0, w, h, A(c), Rp(r, w, h), 15, bw > 0 ? bw : Bw);
        }

        /// <summary>Bordered rounded panel: fill, then a concentric 1px ring on its edge (no inset second shape).</summary>
        private void Panel(float lx, float ly, float lw, float lh, Color fill, Color border, float r = 6f)
        {
            Surf(lx, ly, lw, lh, fill, r);
            Ring(lx, ly, lw, lh, border, r);
        }

        private float PxSize(float size) { return Math.Max(7f, (float)Math.Round(size * _u)); }

        private float Meas(string s, float px, bool strong)
        {
            if (string.IsNullOrEmpty(s)) return 0f;
            var k = new TKey { S = s, A = (int)px, B = strong ? 1 : 0 };
            float w;
            if (_measure.TryGetValue(k, out w)) return w;
            w = _g.Measure(s, strong, px);
            if (_measure.Count > 1500) _measure.Clear();
            _measure[k] = w;
            return w;
        }

        private float W(string s, float size, bool strong = false) { return Meas(s, PxSize(size), strong) / _u; }

        private string Fit(string s, float size, float maxW, bool strong = false)
        {
            if (string.IsNullOrEmpty(s)) return s;
            float px = PxSize(size);
            float maxPx = maxW * _u;
            if (Meas(s, px, strong) <= maxPx) return s;
            var k = new TKey { S = s, A = (int)px, B = ((int)maxPx << 1) | (strong ? 1 : 0) };
            string r;
            if (_fit.TryGetValue(k, out r)) return r;
            r = TabletLayout.FitText(s, maxPx, t => Meas(t, px, strong));
            if (_fit.Count > 800) _fit.Clear();
            _fit[k] = r;
            return r;
        }

        private void Txt(string s, float lx, float ly, float size, Color c, bool strong = false)
        {
            if (string.IsNullOrEmpty(s)) return;
            _g.Text(s, strong, PxSize(size), (float)Math.Round(_ox + lx * _u), (float)Math.Round(_oy + ly * _u), A(c));
        }

        private void TxtShadow(string s, float lx, float ly, float size, Color c, bool strong = false)
        {
            if (string.IsNullOrEmpty(s)) return;
            float px = PxSize(size);
            float x = (float)Math.Round(_ox + lx * _u), y = (float)Math.Round(_oy + ly * _u);
            float d = Math.Max(1f, (float)Math.Round(_u * 0.5f));
            _g.Text(s, strong, px, x + d, y + d, A(Shadow));
            _g.Text(s, strong, px, x, y, A(c));
        }

        private void TxtMid(string s, float lx, float ly, float lh, float size, Color c, bool strong = false)
        {
            Txt(s, lx, ly + lh / 2f - size * 0.71f, size, c, strong);
        }

        private void TxtRight(string s, float rightLx, float ly, float lh, float size, Color c, bool strong = false)
        {
            if (string.IsNullOrEmpty(s)) return;
            TxtMid(s, rightLx - W(s, size, strong), ly, lh, size, c, strong);
        }

        private void TxtCenter(string s, float lx, float ly, float lw, float lh, float size, Color c, bool strong = false)
        {
            if (string.IsNullOrEmpty(s)) return;
            TxtMid(s, lx + (lw - W(s, size, strong)) / 2f, ly, lh, size, c, strong);
        }

        private void Sym(TabletSymbol s, float lx, float ly, float lsize, Color c)
        {
            if (s == TabletSymbol.None) return;
            _g.Symbol(s, (float)Math.Round(_ox + lx * _u), (float)Math.Round(_oy + ly * _u), (float)Math.Round(lsize * _u), A(c));
        }

        /// <summary>App icon glyph: a known symbol, or a lettered disc.</summary>
        private void AppIcon(string icon, string title, float cx, float cy, float lsize, Color c, Color bg)
        {
            TabletSymbol s = TabletSymbols.FromName(icon);
            if (s != TabletSymbol.None) { Sym(s, cx - lsize / 2f, cy - lsize / 2f, lsize, c); return; }
            Surf(cx - lsize / 2f, cy - lsize / 2f, lsize, lsize, c, lsize / 2f);
            string letter = string.IsNullOrEmpty(title) ? "?" : title.Substring(0, 1).ToUpperInvariant();
            TxtCenter(letter, cx - lsize / 2f, cy - lsize / 2f, lsize, lsize, lsize * 0.62f, bg, true);
        }

        /// <summary>iPad-style coloured tile per app.</summary>
        internal static Color AppColor(string icon)
        {
            switch ((icon ?? "").ToLowerInvariant())
            {
                case "paw": return Color.FromArgb(255, 204, 138, 52);
                case "camera": return Color.FromArgb(255, 214, 66, 72);
                case "gear": case "settings": return Color.FromArgb(255, 104, 116, 136);
                case "radar": return Color.FromArgb(255, 36, 150, 112);
                case "computer": return Color.FromArgb(255, 44, 104, 196);
                case "shield": case "badge": return Color.FromArgb(255, 58, 78, 160);
                default: return Color.FromArgb(255, 70, 132, 220);
            }
        }

        // =============================================================== frame

        internal void Draw(ITabletGfx g, TabletView v, float resW, float resH, float anim, int tick)
        {
            Draw(g, v, resW, resH, anim, tick, 0f, 0f, false);
        }

        internal void Draw(ITabletGfx g, TabletView v, float resW, float resH, float anim, int tick, float cursorX, float cursorY, bool cursor)
        {
            _g = g;
            float eased = TabletLayout.Ease(anim);
            _alpha = TabletLayout.QuantizeAlpha(eased, 6);
            if (_alpha <= 0) return;
            _u = TabletLayout.Unit(resW, resH);
            float slide = (float)Math.Round((1f - eased) * 14f * _u);
            _ox = (float)Math.Round((resW - TabletLayout.ScreenW * _u) / 2f);
            _oy = (float)Math.Round((resH - TabletLayout.ScreenH * _u) / 2f) + slide;

            float dt = _lastTick == 0 ? 16f : unchecked(tick - _lastTick);
            _lastTick = tick;
            UpdateHighlight(v, dt);

            _g.Rect(0, 0, resW, resH, Color.FromArgb(Dim.A * _alpha / 255, Dim));

            DrawDevice(v);
            if (v.Screen == TabletScreen.Home)
            {
                DrawStatusBar(v, false);
                DrawHome(v);
            }
            else
            {
                DrawStatusBar(v, true);
                DrawAppHeader(v);
                switch (v.Screen)
                {
                    case TabletScreen.K9:
                        LRect ca = TabletLayout.CardArea, sl = TabletLayout.SideList;
                        DrawCard(v.Card, ca.X, ca.Y, ca.W, ca.H);
                        DrawList(v, sl.X, sl.Y, sl.W, sl.H);
                        break;
                    default:
                        LRect fl = TabletLayout.FullList;
                        DrawList(v, fl.X, fl.Y, fl.W, fl.H);
                        break;
                }
                DrawFooter(v);
            }
            DrawHomeBar(v);
            if (cursor && _alpha >= 255) DrawCursor((int)Math.Round(cursorX), (int)Math.Round(cursorY), resH);
        }

        private void UpdateHighlight(TabletView v, float dt)
        {
            if (v.Screen == TabletScreen.Home) return;
            if (!_hlInit || _hlScreen != (int)v.Screen || Math.Abs(_hl - v.Selected) > 6f) { _hl = v.Selected; _hlInit = true; _hlScreen = (int)v.Screen; }
            else _hl = TabletLayout.Approach(_hl, v.Selected, dt, 55f);
        }

        private void DrawDevice(TabletView v)
        {
            // In-car monitor: rounded bezel, camera housing; the screen itself is square with a 1px frame line.
            Surf(-12f, -12f, 984f, 564f, BezelEdge, 20f);
            Surf(-10f, -10f, 980f, 560f, Bezel, 18f);
            Surf(445f, -17f, 70f, 11f, BezelEdge, 5f, 3);
            Surf(477f, -14f, 6f, 6f, Background, 3f);
            Surf(900f, 545f, 6f, 6f, Color.FromArgb(255, 36, 110, 74), 3f);
            Box(-1f, -1f, 962f, 542f, FrameColor);
            if (v.Screen == TabletScreen.Home) Wallpaper();
            else Box(0f, 0f, 960f, 540f, Background);
        }

        private void Wallpaper()
        {
            // Vertical navy gradient in contiguous pixel bands (no gaps, no overlap), plus a soft accent glow band.
            int y0 = Sy(0f), y1 = Sy(540f), x0 = Sx(0f), x1 = Sx(960f);
            const int bands = 36;
            for (int i = 0; i < bands; i++)
            {
                int a = y0 + (y1 - y0) * i / bands, b = y0 + (y1 - y0) * (i + 1) / bands;
                float t = (i + 0.5f) / bands;
                Color c = Color.FromArgb(255,
                    (int)(WallTop.R + (WallBottom.R - WallTop.R) * t),
                    (int)(WallTop.G + (WallBottom.G - WallTop.G) * t),
                    (int)(WallTop.B + (WallBottom.B - WallTop.B) * t));
                _g.Rect(x0, a, x1 - x0, b - a, A(c));
            }
            Sym(TabletSymbol.Badge, 600f, 150f, 260f, Color.FromArgb(10, 255, 255, 255));
        }

        private void DrawStatusBar(TabletView v, bool solid)
        {
            float h = TabletLayout.StatusH;
            if (solid)
            {
                Box(0f, 0f, 960f, h, Sidebar);
                Box(0f, h, 960f, 1f, FrameColor);
            }
            float tx = 18f;
            TxtMid(v.Clock, tx, 0f, h, 11f, White, true);
            float cw = W(v.Clock, 11f, true);
            TxtMid(v.Date, tx + cw + 10f, 0f, h, 10f, Muted);
            TxtCenter(Fit("LSPD MOBILE TERMINAL", 9f, 260f, true), 350f, 0f, 260f, h, 9f, solid ? Muted : White, true);
            float rx = 942f;
            string k9 = "K9 " + v.StripK9;
            Color dot = v.PillTone == 1 ? Green : v.PillTone == 2 ? Amber : Muted;
            float kw = W(k9, 10f, true);
            TxtRight(k9, rx, 0f, h, 10f, White, true);
            Surf(rx - kw - 12f, h / 2f - 3f, 6f, 6f, dot, 3f);
            float wx = rx - kw - 24f;
            string wx1 = Fit(v.StripWeather, 10f, 160f);
            TxtRight(wx1, wx, 0f, h, 10f, Muted);
            Sym(TabletSymbol.Sun, wx - W(wx1, 10f) - 18f, h / 2f - 7f, 14f, Amber);
        }

        private void DrawHomeBar(TabletView v)
        {
            LRect b = TabletLayout.HomeBar;
            bool hot = v.HoverZone == 2;
            Color c = v.Screen == TabletScreen.Home ? Color.FromArgb(hot ? 255 : 150, 255, 255, 255) : (hot ? White : Muted);
            Surf(b.X, b.Y, b.W, b.H, c, b.H / 2f);
        }

        /// <summary>Arrow cursor drawn last (pixel rows: dark outline, white fill), same shape as the MDT / wheel cursor.</summary>
        private void DrawCursor(int x, int y, float resH)
        {
            float s = Math.Max(1f, resH / 1080f);
            int hgt = (int)Math.Round(19f * s);
            for (int yy = 0; yy <= hgt; yy++)
            {
                float t = yy / s;
                float wOut = t <= 13f ? t * 0.72f + 1.4f : Math.Max(0f, 10.8f - (t - 13f) * 1.9f);
                int wo = (int)Math.Round(wOut * s);
                if (wo > 0) _g.Rect(x, y + yy, wo, 1, CursorEdge);
            }
            int inset = Math.Max(1, (int)Math.Round(1.4f * s));
            for (int yy = inset * 2; yy <= hgt - inset * 2; yy++)
            {
                float t = yy / s;
                float wOut = t <= 13f ? t * 0.72f + 1.4f : Math.Max(0f, 10.8f - (t - 13f) * 1.9f);
                int wi = (int)Math.Round(wOut * s) - inset * 2;
                if (wi > 0) _g.Rect(x + inset, y + yy, wi, 1, Color.White);
            }
        }

        // =============================================================== home (iPad style)

        private void DrawHome(TabletView v)
        {
            DrawClockWidget(v, TabletLayout.ClockWidget);
            DrawK9Widget(v, TabletLayout.K9Widget, v.HoverZone == 3);

            int count = v.Tiles.Count;
            int sel = v.NavFocus - 1;
            int page = Math.Max(0, v.HomePage);   // follows the selection, or the page the wheel turned to
            int first = page * TabletLayout.PerPage, last = Math.Min(count, first + TabletLayout.PerPage);
            for (int i = first; i < last; i++)
            {
                TabletTile t = v.Tiles[i];
                LRect ic = TabletLayout.HomeIcon(i), lb = TabletLayout.HomeLabel(i);
                bool on = i == sel;
                if (on) Ring(ic.X - 4f, ic.Y - 4f, ic.W + 8f, ic.H + 8f, Color.FromArgb(235, 255, 255, 255), TabletLayout.IconRadius + 4f, Math.Max(2, Bw * 2));
                Color bg = AppColor(t.Icon);
                Surf(ic.X, ic.Y, ic.W, ic.H, bg, TabletLayout.IconRadius);
                // subtle top sheen (top third, lighter), keeps the flat iOS look
                Surf(ic.X, ic.Y, ic.W, ic.H * 0.42f, Color.FromArgb(28, 255, 255, 255), TabletLayout.IconRadius, 3);
                AppIcon(t.Icon, t.Title, ic.X + ic.W / 2f, ic.Y + ic.H / 2f, 40f, Color.White, bg);
                string label = Fit(t.Title, 11f, lb.W, true);
                float lw = W(label, 11f, true);
                TxtShadow(label, lb.X + (lb.W - lw) / 2f, lb.Y + lb.H / 2f - 11f * 0.71f, 11f, Color.White, true);
            }
            int pages = TabletLayout.HomePages(count);
            if (pages > 1)
            {
                float dw = 14f, dx = TabletLayout.GridX + (TabletLayout.GridCols * TabletLayout.CellW - pages * dw) / 2f;
                for (int p = 0; p < pages; p++)
                    Surf(dx + p * dw + 4f, 452f, 6f, 6f, Color.FromArgb(p == page ? 240 : 90, 255, 255, 255), 3f);
            }
            TxtShadow("Click an app  /  Arrows + Enter  /  " + v.CloseKey + " or Backspace to close", 36f, 500f, 9f, Color.FromArgb(200, 210, 222, 240));
            if (!string.IsNullOrEmpty(v.Status))
            {
                string s = Fit(v.Status, 10f, 360f, true);
                TxtRight(s, 924f, 492f, 18f, 10f, Amber, true);
            }
        }

        private void DrawClockWidget(TabletView v, LRect r)
        {
            Panel(r.X, r.Y, r.W, r.H, WidgetC, WidgetEdge, 18f);
            Txt("TIME", r.X + 18f, r.Y + 14f, 9f, Muted, true);
            Txt(v.Clock, r.X + 16f, r.Y + 30f, 38f, White, true);
            Txt(v.Date, r.X + 18f, r.Y + 82f, 11f, Muted);
            Box(r.X + 16f, r.Y + 104f, r.W - 32f, 1f, WidgetEdge);
            Sym(TabletSymbol.Sun, r.X + 16f, r.Y + 112f, 16f, Amber);
            TxtMid(Fit(v.StripWeather, 11f, r.W - 60f, true), r.X + 40f, r.Y + 108f, 24f, 11f, White, true);
        }

        private void DrawK9Widget(TabletView v, LRect r, bool hot)
        {
            Panel(r.X, r.Y, r.W, r.H, hot ? CardHover : WidgetC, hot ? Accent : WidgetEdge, 18f);
            Sym(TabletSymbol.Paw, r.X + 16f, r.Y + 13f, 16f, Gold);
            Txt("K9 UNIT", r.X + 40f, r.Y + 14f, 9f, Muted, true);
            TabletCard c = v.Card;
            if (c == null || !c.Created)
            {
                TxtCenter("No K9 yet", r.X, r.Y + 80f, r.W, 30f, 18f, White, true);
                TxtCenter(Fit("Open K9 Unit to create your partner.", 10f, r.W - 30f), r.X, r.Y + 112f, r.W, 18f, 10f, Muted);
                return;
            }
            Color tone = c.OnScene ? Green : Muted;
            float sw = W(c.Status, 9f, true);
            TxtRight(c.Status, r.Right - 16f, r.Y + 10f, 16f, 9f, tone, true);
            Surf(r.Right - 16f - sw - 12f, r.Y + 15f, 6f, 6f, tone, 3f);
            Txt(Fit(c.Name, 22f, r.W - 32f, true), r.X + 16f, r.Y + 36f, 22f, White, true);
            Txt(Fit(c.Breed + "  /  " + c.Specialty, 10f, r.W - 32f), r.X + 16f, r.Y + 68f, 10f, Muted);
            Txt(c.LevelText, r.X + 16f, r.Y + 96f, 10f, Gold, true);
            TxtRight(Fit(c.XpText, 9f, 140f), r.Right - 16f, r.Y + 94f, 16f, 9f, Muted);
            Bar(r.X + 16f, r.Y + 116f, r.W - 32f, 6f, c.XpSize > 0 ? c.XpInto / (float)c.XpSize : 1f, Gold);
            Txt(c.BondText, r.X + 16f, r.Y + 136f, 10f, Muted, true);
            Bar(r.X + 16f, r.Y + 156f, r.W - 32f, 6f, c.Bond / 100f, Accent);
            Box(r.X + 16f, r.Bottom - 46f, r.W - 32f, 1f, WidgetEdge);
            TxtMid(Fit(c.Bonus, 9f, r.W - 60f), r.X + 16f, r.Bottom - 45f, 44f, 9f, Muted);
            Sym(TabletSymbol.ChevRight, r.Right - 26f, r.Bottom - 29f, 12f, hot ? Accent : Muted);
        }

        // =============================================================== app chrome

        private void DrawAppHeader(TabletView v)
        {
            LRect hb = TabletLayout.HomeButton;
            bool hot = v.HoverZone == 1;
            Panel(hb.X, hb.Y, hb.W, hb.H, hot ? CardHover : CardC, hot ? Accent : Border, hb.H / 2f);
            Sym(TabletSymbol.ChevLeft, hb.X + 10f, hb.Y + hb.H / 2f - 7f, 14f, hot ? Accent : White);
            TxtMid(Fit(v.BackLabel, 11f, hb.W - 36f, true), hb.X + 28f, hb.Y, hb.H, 11f, White, true);

            float tx = hb.Right + 16f;
            TxtMid(Fit(v.Title, 20f, 470f, true), tx, hb.Y - 1f, hb.H, 20f, White, true);

            float pw = Math.Max(120f, W(v.PillText, 9f, true) + 40f);
            Color tone = v.PillTone == 1 ? Green : v.PillTone == 2 ? Amber : v.PillTone == 3 ? Red : Muted;
            float px = 940f - pw, py = hb.Y + 3f;
            Panel(px, py, pw, 24f, CardC, Border, 12f);
            Surf(px + 10f, py + 9f, 6f, 6f, tone, 3f);
            TxtCenter(v.PillText, px + 20f, py, pw - 26f, 24f, 9f, tone, true);
            Box(20f, 84f, 920f, 1f, FrameColor);
        }

        private float KeyHint(float x, string key, string label)
        {
            float y = 500f;
            float cap = W(key, 9f, true) + 14f;
            Panel(x, y, cap, 18f, CardC, Border, 4f);
            TxtCenter(key, x, y, cap, 18f, 9f, White, true);
            TxtMid(label, x + cap + 6f, y, 18f, 9f, Muted);
            return x + cap + 6f + W(label, 9f) + 18f;
        }

        private void DrawFooter(TabletView v)
        {
            Box(20f, 496f, 920f, 1f, FrameColor);
            float hx = 20f;
            hx = KeyHint(hx, "Click", "Select");
            hx = KeyHint(hx, "Up/Down", "Navigate");
            if (v.Adjust) hx = KeyHint(hx, "Left/Right", "Adjust");
            hx = KeyHint(hx, "Enter", "Select");
            hx = KeyHint(hx, "Backspace", v.BackLabel == "Home" ? "Home" : "Back");
            KeyHint(hx, v.CloseKey, "Close");
            if (!string.IsNullOrEmpty(v.Status))
            {
                string s = Fit(v.Status, 10f, 280f, true);
                float sw = W(s, 10f, true);
                Surf(940f - sw - 14f, 506f, 6f, 6f, Amber, 3f);
                TxtRight(s, 940f, 500f, 18f, 10f, Amber, true);
            }
        }

        // =============================================================== K9 card

        private void DrawCard(TabletCard c, float x, float y, float w, float h)
        {
            Panel(x, y, w, h, CardC, Border, 7f);
            Sym(TabletSymbol.Paw, x + 14f, y + 12f, 16f, Accent);
            Txt("K9 UNIT", x + 38f, y + 15f, 10f, Muted, true);
            Box(x + 10f, y + 40f, w - 20f, 1f, Border);
            if (c == null || !c.Created)
            {
                Surf(x + w / 2f - 40f, y + 92f, 80f, 80f, Sidebar, 14f);
                Sym(TabletSymbol.Paw, x + w / 2f - 24f, y + 108f, 48f, Border);
                TxtCenter("No K9 yet", x, y + 190f, w, 26f, 18f, White, true);
                TxtCenter(Fit("Open K9 Unit to create your partner.", 10f, w - 28f), x, y + 218f, w, 18f, 10f, Muted);
                return;
            }
            float px = x + 14f, py = y + 54f, pic = 88f;
            Panel(px, py, pic, pic, Sidebar, Border, 9f);
            Sym(TabletSymbol.Paw, px + pic / 2f - 22f, py + pic / 2f - 22f, 44f, Gold);
            Surf(px + 10f, py + pic - 8f, pic - 20f, 3f, Gold, 1.5f);

            float ix = px + pic + 14f, iw = x + w - 14f - ix;
            Txt(Fit(c.Name, 18f, iw, true), ix, py - 2f, 18f, White, true);
            Txt(c.LevelText, ix, py + 26f, 10f, Gold, true);
            Bar(ix, py + 48f, iw, 7f, c.XpSize > 0 ? c.XpInto / (float)c.XpSize : 1f, Gold);
            Txt(Fit(c.XpText, 9f, iw), ix, py + 62f, 9f, Muted);

            float tgx = px, tgy = py + pic + 12f, right = x + w - 14f;
            tgx = Tag(tgx, tgy, right, c.Breed, Muted);
            tgx = Tag(tgx, tgy, right, c.Specialty, Accent);
            Tag(tgx, tgy, right, c.Status, c.OnScene ? Green : Muted);

            float sy = tgy + 34f;
            Txt("STATS", px, sy, 9f, Muted, true);
            Box(px + 44f, sy + 7f, w - 28f - 44f, 1f, Border);
            sy += 20f;
            float footTop = y + h - 36f;
            int n = Math.Max(1, c.Stats.Count);
            float rowH = Math.Min(26f, (footTop - sy - 4f) / n);
            float labelW = 86f, barX = px + labelW, barW = x + w - 14f - 30f - barX;
            for (int i = 0; i < c.Stats.Count; i++)
            {
                KeyValuePair<string, int> kv = c.Stats[i];
                TxtMid(Fit(kv.Key, 10f, labelW - 6f), px, sy, rowH, 10f, White);
                Bar(barX, sy + rowH / 2f - 3f, barW, 6f, kv.Value / 100f, Accent);
                TxtRight(Num(kv.Value), x + w - 14f, sy, rowH, 10f, White, true);
                sy += rowH;
            }
            Box(x + 10f, footTop, w - 20f, 1f, Border);
            TxtMid(Fit(c.Bonus, 9f, w * 0.6f), px, footTop, 36f, 9f, Muted);
            TxtRight(c.BondText, x + w - 14f, footTop, 36f, 9f, Gold, true);
        }

        private float Tag(float x, float y, float right, string text, Color color)
        {
            if (string.IsNullOrEmpty(text)) return x;
            float tw = W(text, 9f, true) + 18f;
            if (x + tw > right) return x;
            Surf(x, y, tw, 20f, Background, 10f);
            Ring(x, y, tw, 20f, color, 10f);
            TxtCenter(text, x, y, tw, 20f, 9f, color, true);
            return x + tw + 6f;
        }

        private void Bar(float x, float y, float w, float h, float fraction, Color fill)
        {
            if (fraction < 0f) fraction = 0f;
            if (fraction > 1f) fraction = 1f;
            Surf(x, y, w, h, Background, h / 2f);
            if (fraction > 0f) Surf(x, y, Math.Min(w, Math.Max(h, w * fraction)), h, fill, h / 2f);
        }

        // =============================================================== list

        private void DrawList(TabletView v, float x, float y, float w, float h)
        {
            Panel(x, y, w, h, Sidebar, Border, 7f);
            int visible = TabletLayout.ListRows(h);
            int count = v.Items.Count;
            int start = Math.Max(0, Math.Min(v.Scroll, Math.Max(0, count - visible)));
            int end = Math.Min(count, start + visible);
            bool bar = count > visible;
            float rx = x + 8f, rw = w - 16f - (bar ? 8f : 0f), ry0 = y + 8f, P = TabletLayout.RowPitch;
            if (count == 0) return;

            // Pass 1: backgrounds
            for (int i = start; i < end; i++)
            {
                TabletItem it = v.Items[i];
                float top = ry0 + (i - start) * P;
                if (it.Kind == TabletKind.Info && it.Value.Length > 0 && ((i - start) & 1) == 0) Surf(rx, top + 2f, rw, 28f, Background, 5f);
                else if (it.Selectable && i != v.Selected) Panel(rx, top + 2f, rw, 28f, CardC, Border, 6f);
            }
            bool selOk = v.Selected >= 0 && v.Selected < count && v.Items[v.Selected].Selectable && v.Selected >= start && v.Selected < end;
            if (selOk)
            {
                float pos = Math.Max(start, Math.Min(end - 1, _hl));
                float hy = ry0 + (pos - start) * P;
                Panel(rx, hy + 2f, rw, 28f, Selection, Accent, 6f);
                Surf(rx + 5f, hy + 7f, 2f, 18f, Accent, 1f);
            }

            // Pass 2: content
            for (int i = start; i < end; i++)
            {
                TabletItem it = v.Items[i];
                float top = ry0 + (i - start) * P;
                bool sel = i == v.Selected && it.Selectable;
                if (it.Kind == TabletKind.Header) { DrawHeaderRow(it, rx, top, rw); continue; }
                Color ink = StyleColor(it.Style, sel ? White : it.Kind == TabletKind.Info ? Muted : White);
                if (it.Kind == TabletKind.Info)
                {
                    if (it.Value.Length == 0) { TxtMid(Fit(it.Text, 10f, rw - 16f), rx + 8f, top, P, 10f, ink); continue; }
                    Color vc = StyleColor(it.Style, White);
                    string val = Fit(it.Value, 11f, rw * 0.5f, true);
                    TxtMid(Fit(it.Text, 11f, rw - W(val, 11f, true) - 40f), rx + 12f, top, P, 11f, Muted);
                    TxtRight(val, rx + rw - 12f, top, P, 11f, vc, true);
                    continue;
                }
                float rightEdge = rx + rw - 12f;
                float valueW = 0f;
                if (it.Kind == TabletKind.Toggle)
                {
                    bool unknown = it.Value == "--";
                    bool on = it.Value == "ON";
                    if (unknown) { TxtRight("--", rightEdge, top, P, 10f, Muted, true); valueW = W("--", 10f, true); }
                    else
                    {
                        float tx = rightEdge - 34f, ty = top + 8f;
                        Surf(tx, ty, 34f, 16f, on ? Green : Border, 8f);
                        Surf(on ? tx + 20f : tx + 2f, ty + 2f, 12f, 12f, White, 6f);
                        TxtRight(on ? "ON" : "OFF", tx - 8f, top, P, 9f, on ? Green : Muted, true);
                        valueW = 34f + 8f + W(on ? "ON" : "OFF", 9f, true);
                    }
                }
                else if (it.Kind == TabletKind.Cycle)
                {
                    string chip = Fit(it.Chip, 11f, rw * 0.5f, true);
                    float cw = W(chip, 11f, true);
                    Color chev = sel ? Accent : Muted;
                    Sym(TabletSymbol.ChevRight, rightEdge - 12f, top + 10f, 12f, chev);
                    TxtRight(chip, rightEdge - 16f, top, P, 11f, White, true);
                    Sym(TabletSymbol.ChevLeft, rightEdge - 16f - cw - 14f, top + 10f, 12f, chev);
                    valueW = cw + 34f;
                }
                else if (it.Value.Length > 0)
                {
                    string val = Fit(it.Value, 10f, rw * 0.42f);
                    TxtRight(val, rightEdge, top, P, 10f, sel ? White : Muted);
                    valueW = W(val, 10f);
                }
                Color labelInk = it.Style == "gold" ? Gold : ink;
                TxtMid(Fit(it.Text, 11f, rw - 24f - valueW - 12f, true), rx + 14f, top, P, 11f, labelInk, true);
            }

            if (bar)
            {
                float th = visible * P - 4f, ty0 = ry0 + 2f;
                Surf(x + w - 9f, ty0, 3f, th, Border, 1.5f);
                float thumb = Math.Max(24f, th * visible / count);
                float tt = ty0 + (th - thumb) * start / Math.Max(1, count - visible);
                Surf(x + w - 9f, tt, 3f, thumb, Muted, 1.5f);
            }
        }

        private void DrawHeaderRow(TabletItem it, float rx, float top, float rw)
        {
            Surf(rx + 2f, top + 11f, 3f, 11f, Accent, 1.5f);
            string label = Fit(it.Text, 9f, rw * 0.6f, true);
            TxtMid(label, rx + 12f, top + 2f, 28f, 9f, Muted, true);
            float lw = W(label, 9f, true);
            string val = string.IsNullOrEmpty(it.Value) ? "" : Fit(it.Value, 9f, rw * 0.4f);
            float vw = val.Length > 0 ? W(val, 9f) : 0f;
            float lineL = rx + 12f + lw + 10f, lineR = rx + rw - 4f - (vw > 0f ? vw + 10f : 0f);
            if (lineR > lineL) Box(lineL, top + 17f, lineR - lineL, 1f, Border);
            if (val.Length > 0) TxtRight(val, rx + rw - 4f, top + 2f, 28f, 9f, Muted);
        }

        private static Color StyleColor(string style, Color fallback)
        {
            switch (style)
            {
                case "gold": return Gold;
                case "good": return Green;
                case "bad": return Red;
                case "muted": return Muted;
                default: return fallback;
            }
        }
    }
}
