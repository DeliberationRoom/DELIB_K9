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

        // =============================================================== helpers (logical units)

        private Color A(Color c) { return _alpha >= 255 ? c : Color.FromArgb(c.A * _alpha / 255, c); }
        private int Sx(float lx) { return (int)Math.Round(_ox + lx * _u); }
        private int Sy(float ly) { return (int)Math.Round(_oy + ly * _u); }

        private void Box(float lx, float ly, float lw, float lh, Color c)
        {
            int x0 = Sx(lx), y0 = Sy(ly), x1 = Sx(lx + lw), y1 = Sy(ly + lh);
            _g.Rect(x0, y0, Math.Max(1, x1 - x0), Math.Max(1, y1 - y0), A(c));
        }

        private void Surf(float lx, float ly, float lw, float lh, Color c, float r = 6f, int corners = 15)
        {
            int x0 = Sx(lx), y0 = Sy(ly), x1 = Sx(lx + lw), y1 = Sy(ly + lh);
            int w = Math.Max(1, x1 - x0), h = Math.Max(1, y1 - y0);
            if (r <= 0f || corners == 0) { _g.Rect(x0, y0, w, h, A(c)); return; }
            _g.RoundRect(x0, y0, w, h, A(c), (float)Math.Round(r * _u), corners);
        }

        /// <summary>Bordered rounded panel: border colour outside, fill inside (1 unit border).</summary>
        private void Panel(float lx, float ly, float lw, float lh, Color fill, Color border, float r = 6f)
        {
            Surf(lx, ly, lw, lh, border, r);
            Surf(lx + 1f, ly + 1f, lw - 2f, lh - 2f, fill, Math.Max(0f, r - 1f));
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

        /// <summary>App icon: a known symbol, or a lettered disc.</summary>
        private void AppIcon(string icon, string title, float cx, float cy, float lsize, Color c, Color bg)
        {
            TabletSymbol s = TabletSymbols.FromName(icon);
            if (s != TabletSymbol.None) { Sym(s, cx - lsize / 2f, cy - lsize / 2f, lsize, c); return; }
            Surf(cx - lsize / 2f, cy - lsize / 2f, lsize, lsize, c, lsize / 2f);
            string letter = string.IsNullOrEmpty(title) ? "?" : title.Substring(0, 1).ToUpperInvariant();
            TxtCenter(letter, cx - lsize / 2f, cy - lsize / 2f, lsize, lsize, lsize * 0.62f, bg, true);
        }

        // =============================================================== frame

        internal void Draw(ITabletGfx g, TabletView v, float resW, float resH, float anim, int tick)
        {
            _g = g;
            float eased = TabletLayout.Ease(anim);
            _alpha = TabletLayout.QuantizeAlpha(eased, 6);
            if (_alpha <= 0) return;
            _u = TabletLayout.Unit(resW, resH);
            float slide = (1f - eased) * 14f * _u;
            _ox = (float)Math.Round((resW - TabletLayout.ScreenW * _u) / 2f);
            _oy = (float)Math.Round((resH - TabletLayout.ScreenH * _u) / 2f + slide);

            float dt = _lastTick == 0 ? 16f : unchecked(tick - _lastTick);
            _lastTick = tick;
            UpdateHighlight(v, dt);

            _g.Rect(0, 0, resW, resH, Color.FromArgb(Dim.A * _alpha / 255, Dim));

            DrawDevice(v);
            DrawSidebar(v);
            DrawHeader(v);
            DrawFooter(v);
            switch (v.Screen)
            {
                case TabletScreen.Home:
                    DrawHome(v, TabletLayout.BodyX, TabletLayout.BodyY, 440f, TabletLayout.BodyH);
                    DrawCard(v.Card, TabletLayout.BodyX + 452f, TabletLayout.BodyY, 300f, TabletLayout.BodyH);
                    break;
                case TabletScreen.K9:
                    DrawCard(v.Card, TabletLayout.BodyX, TabletLayout.BodyY, 300f, TabletLayout.BodyH);
                    DrawList(v, TabletLayout.BodyX + 312f, TabletLayout.BodyY, 440f, TabletLayout.BodyH);
                    break;
                default:
                    DrawList(v, TabletLayout.BodyX, TabletLayout.BodyY, TabletLayout.BodyW, TabletLayout.BodyH);
                    break;
            }
        }

        private void UpdateHighlight(TabletView v, float dt)
        {
            if (v.Screen == TabletScreen.Home) return;
            if (!_hlInit || _hlScreen != (int)v.Screen || Math.Abs(_hl - v.Selected) > 6f) { _hl = v.Selected; _hlInit = true; _hlScreen = (int)v.Screen; }
            else _hl = TabletLayout.Approach(_hl, v.Selected, dt, 55f);
        }

        private void DrawDevice(TabletView v)
        {
            // In-car monitor: bezel, camera housing and screws, then the screen.
            Surf(-12f, -12f, 984f, 564f, BezelEdge, 20f);
            Surf(-10f, -10f, 980f, 560f, Bezel, 18f);
            Surf(445f, -17f, 70f, 11f, BezelEdge, 5f);
            Surf(477f, -14f, 6f, 6f, Background, 3f);
            Surf(22f, -8f, 4f, 4f, BezelEdge, 2f);
            Surf(934f, -8f, 4f, 4f, BezelEdge, 2f);
            Surf(900f, 544f, 6f, 6f, Color.FromArgb(255, 36, 110, 74), 3f);
            Surf(0f, 0f, 960f, 540f, FrameColor, 12f);
            Surf(1f, 1f, 958f, 538f, Background, 11f);
            // Title bar
            Surf(1f, 1f, 958f, 24f, Sidebar, 11f, 3);
            Txt(Fit("LSPD MOBILE TERMINAL  /  " + v.Crumb, 9f, 560f, true), 14f, 7f, 9f, Muted, true);
            float cw = W(v.Clock, 10f, true);
            TxtRight(v.Clock, 946f, 1f, 24f, 10f, White, true);
            TxtRight(v.Date, 946f - cw - 10f, 1f, 24f, 9f, Muted);
            // Sidebar plate
            Surf(1f, 25f, 175f, 514f, Sidebar, 11f, 8);
            Box(176f, 25f, 1f, 514f, FrameColor);
        }

        private void DrawSidebar(TabletView v)
        {
            Surf(14f, 36f, 30f, 30f, Selection, 7f);
            Sym(TabletSymbol.Badge, 20f, 42f, 18f, Gold);
            Txt("LSPD", 54f, 34f, 16f, White, true);
            Txt("FIELD OPERATIONS", 54f, 55f, 8f, Muted);
            Txt("APPS", 20f, 80f, 8f, Muted, true);

            int count = v.Tiles.Count + 1;
            int focus = v.NavFocus >= 0 ? v.NavFocus : v.NavActive;
            int cap = TabletLayout.NavCapacity;
            int first = TabletLayout.NavFirst(count, cap, focus);
            if (first > 0) Sym(TabletSymbol.ChevUp, 156f, 82f, 10f, Muted);
            for (int slot = 0; slot < cap && first + slot < count; slot++)
            {
                int idx = first + slot;
                bool active = idx == v.NavActive;
                bool focused = idx == v.NavFocus && !active;
                if (idx == v.NavFocus) { active = false; focused = true; }
                float y = 98f + slot * 40f, x = 12f, w = 152f, h = 34f;
                Panel(x, y, w, h, active ? Selection : focused ? CardHover : CardC, focused ? Accent : active ? Selection : Border);
                if (active || focused) Surf(x + 5f, y + 5f, 2f, h - 10f, Accent, 1f);
                Color ink = active || focused ? White : Muted;
                if (idx == 0)
                {
                    Sym(TabletSymbol.Home, x + 11f, y + 9f, 16f, active || focused ? Accent : Muted);
                    TxtMid("HOME", x + 36f, y, h, 10f, ink, true);
                }
                else
                {
                    TabletTile t = v.Tiles[idx - 1];
                    AppIcon(t.Icon, t.Title, x + 19f, y + 17f, 16f, active || focused ? Accent : Muted, active ? Selection : CardC);
                    TxtMid(Fit(t.Upper, 10f, w - 36f - 10f, true), x + 36f, y, h, 10f, ink, true);
                }
            }
            if (first + cap < count) Sym(TabletSymbol.ChevDown, 156f, 458f, 10f, Muted);
            Box(14f, 478f, 148f, 1f, FrameColor);
            Txt("LOS SANTOS", 20f, 488f, 9f, White, true);
            Txt("POLICE DEPARTMENT", 20f, 504f, 8f, Muted);
        }

        private void DrawHeader(TabletView v)
        {
            float x = TabletLayout.BodyX, w = TabletLayout.BodyW;
            Txt(Fit("MOBILE DATA TERMINAL  /  " + v.Crumb, 9f, 440f), x, 34f, 9f, Muted);
            Txt(Fit(v.Title, 25f, 470f, true), x, 46f, 25f, White, true);
            float pw = Math.Max(120f, W(v.PillText, 9f, true) + 40f);
            Color tone = v.PillTone == 1 ? Green : v.PillTone == 2 ? Amber : v.PillTone == 3 ? Red : Muted;
            float px = x + w - pw, py = 38f;
            Panel(px, py, pw, 24f, CardC, Border, 12f);
            Surf(px + 10f, py + 9f, 6f, 6f, tone, 3f);
            TxtCenter(v.PillText, px + 20f, py, pw - 26f, 24f, 9f, tone, true);
            string off = Fit(v.Officer, 10f, 280f);
            TxtRight(off, x + w, 68f, 16f, 10f, Muted);
            Box(x, 92f, w, 1f, FrameColor);
        }

        private float KeyHint(float x, string key, string label)
        {
            float cap = W(key, 9f, true) + 14f;
            Panel(x, 513f, cap, 18f, CardC, Border, 4f);
            TxtCenter(key, x, 513f, cap, 18f, 9f, White, true);
            TxtMid(label, x + cap + 6f, 513f, 18f, 9f, Muted);
            return x + cap + 6f + W(label, 9f) + 18f;
        }

        private void DrawFooter(TabletView v)
        {
            float x = TabletLayout.BodyX, w = TabletLayout.BodyW;
            Box(x, 508f, w, 1f, FrameColor);
            float hx = x;
            hx = KeyHint(hx, "Up/Down", "Navigate");
            if (v.Adjust) hx = KeyHint(hx, "Left/Right", "Adjust");
            hx = KeyHint(hx, "Enter", "Select");
            hx = KeyHint(hx, "Backspace", v.Screen == TabletScreen.Home ? "Close" : "Back");
            KeyHint(hx, v.CloseKey, "Close");
            if (!string.IsNullOrEmpty(v.Status))
            {
                string s = Fit(v.Status, 10f, 300f, true);
                float sw = W(s, 10f, true);
                Surf(x + w - sw - 14f, 519f, 6f, 6f, Amber, 3f);
                TxtRight(s, x + w, 513f, 18f, 10f, Amber, true);
            }
            else TxtRight("LSPD  /  FIELD OPERATIONS", x + w, 513f, 18f, 8f, Muted);
        }

        // =============================================================== home

        private void DrawHome(TabletView v, float x, float y, float w, float h)
        {
            Surf(x, y, w, 32f, Sidebar, 6f);
            StripChip("TIME", v.Clock, x + 14f, 110f);
            StripChip("WEATHER", v.StripWeather, x + 118f, 150f);
            StripChip("K9", v.StripK9, x + 288f, 140f);

            Txt("APPS", x + 4f, y + 44f, 9f, Muted, true);
            float gy = y + 62f, tileH = 78f, gap = 10f, tw = (w - gap) / 2f;
            int rowsVisible = Math.Max(1, (int)((y + h - gy + gap) / (tileH + gap)));
            int firstRow = TabletLayout.GridFirstRow(v.NavFocus > 0 ? v.NavFocus - 1 : 0, rowsVisible);
            int sel = v.NavFocus - 1;
            for (int i = 0; i < v.Tiles.Count; i++)
            {
                int row = i / 2 - firstRow;
                if (row < 0 || row >= rowsVisible) continue;
                float tx = x + (i % 2) * (tw + gap), ty = gy + row * (tileH + gap);
                bool on = i == sel;
                TabletTile t = v.Tiles[i];
                Panel(tx, ty, tw, tileH, on ? Selection : CardC, on ? Accent : Border, 8f);
                if (on) Surf(tx + 6f, ty + 10f, 2f, tileH - 20f, Accent, 1f);
                Surf(tx + 16f, ty + (tileH - 40f) / 2f, 40f, 40f, on ? CardHover : Sidebar, 9f);
                AppIcon(t.Icon, t.Title, tx + 36f, ty + tileH / 2f, 22f, on ? Accent : Muted, on ? CardHover : Sidebar);
                Txt(Fit(t.Title, 12f, tw - 68f - 26f, true), tx + 66f, ty + 19f, 12f, White, true);
                Txt(Fit(t.Desc, 9f, tw - 68f - 26f), tx + 66f, ty + 41f, 9f, Muted);
                Sym(TabletSymbol.ChevRight, tx + tw - 22f, ty + tileH / 2f - 6f, 12f, on ? Accent : Border);
            }
            int totalRows = (v.Tiles.Count + 1) / 2;
            if (firstRow > 0) Sym(TabletSymbol.ChevUp, x + w - 16f, y + 40f, 12f, Muted);
            if (firstRow + rowsVisible < totalRows) Sym(TabletSymbol.ChevDown, x + w - 16f, y + h - 14f, 12f, Muted);
        }

        private void StripChip(string label, string value, float x, float width)
        {
            float y = TabletLayout.BodyY;
            Txt(label, x, y + 11f, 8f, Muted, true);
            float lw = W(label, 8f, true) + 7f;
            Txt(Fit(value, 11f, width - lw, true), x + lw, y + 8f, 11f, White, true);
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
            Surf(x, y, tw, 20f, color, 10f);
            Surf(x + 1f, y + 1f, tw - 2f, 18f, Background, 9f);
            TxtCenter(text, x, y, tw, 20f, 9f, color, true);
            return x + tw + 6f;
        }

        private void Bar(float x, float y, float w, float h, float fraction, Color fill)
        {
            if (fraction < 0f) fraction = 0f;
            if (fraction > 1f) fraction = 1f;
            Surf(x, y, w, h, Background, h / 2f);
            if (fraction > 0f) Surf(x, y, Math.Max(h, w * fraction), h, fill, h / 2f);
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
