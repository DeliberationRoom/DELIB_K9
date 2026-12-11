using System;

namespace DELIB_K9.Core
{
    /// <summary>
    /// Game-independent layout and animation math for the F18 tablet (logical units: the screen is
    /// ScreenW x ScreenH, the renderer multiplies by Unit(resolution)). Kept here so it is unit-tested.
    /// </summary>
    public static class TabletLayout
    {
        public const float ScreenW = 960f, ScreenH = 540f, Bezel = 12f;
        public const float TitleBarH = 24f, SidebarW = 176f;
        public const float BodyX = 192f, BodyY = 100f, BodyW = 752f, BodyH = 402f;
        public const float RowPitch = 32f;
        public const int NavCapacity = 9;
        public const float FadeInMs = 150f, FadeOutMs = 120f;

        /// <summary>Pixels per logical unit: the whole device (bezel included) takes ~86% of the screen.</summary>
        public static float Unit(float resWidth, float resHeight)
        {
            float u = Math.Min(resWidth * 0.86f / (ScreenW + Bezel * 2f), resHeight * 0.86f / (ScreenH + Bezel * 2f));
            return u < 0.5f ? 0.5f : u;
        }

        /// <summary>How many 32-unit list rows fit a panel of this height (8 units padding top and bottom).</summary>
        public static int ListRows(float panelHeight)
        {
            return Math.Max(3, (int)((panelHeight - 16f) / RowPitch));
        }

        /// <summary>First visible sidebar entry so that "focus" is on screen (stateless, no jitter).</summary>
        public static int NavFirst(int count, int capacity, int focus)
        {
            if (count <= capacity || capacity <= 0) return 0;
            if (focus < 0) focus = 0;
            if (focus >= count) focus = count - 1;
            int first = focus < capacity ? 0 : focus - capacity + 1;
            return Math.Max(0, Math.Min(first, count - capacity));
        }

        /// <summary>Rows of the home tile grid (2 columns) that fit, and the first visible row for the selected tile.</summary>
        public static int GridFirstRow(int selected, int rowsVisible)
        {
            int selRow = selected / 2;
            return Math.Max(0, selRow - Math.Max(1, rowsVisible) + 1);
        }

        public static float Ease(float t)
        {
            if (t <= 0f) return 0f;
            if (t >= 1f) return 1f;
            float k = 1f - t;
            return 1f - k * k * k;
        }

        /// <summary>Fade alpha 0..255 snapped to 'steps' levels so cached textures are reused during a fade.</summary>
        public static int QuantizeAlpha(float fraction, int steps)
        {
            if (steps < 1) steps = 1;
            if (fraction <= 0f) return 0;
            if (fraction >= 1f) return 255;
            int level = (int)Math.Round(fraction * steps);
            return Math.Min(255, level * 255 / steps);
        }

        /// <summary>Exponential approach (frame-rate independent): moves 'current' toward 'target'.</summary>
        public static float Approach(float current, float target, float dtMs, float tauMs)
        {
            if (dtMs <= 0f) return current;
            if (dtMs > 100f) dtMs = 100f;
            float k = 1f - (float)Math.Exp(-dtMs / Math.Max(1f, tauMs));
            float next = current + (target - current) * k;
            return Math.Abs(target - next) < 0.01f ? target : next;
        }

        /// <summary>Truncates with "..." so measure(result) fits maxWidth (binary search, no per-char re-measure loop).</summary>
        public static string FitText(string s, float maxWidth, Func<string, float> measure)
        {
            if (string.IsNullOrEmpty(s) || maxWidth <= 0f) return maxWidth <= 0f ? "" : s;
            if (measure(s) <= maxWidth) return s;
            int lo = 0, hi = s.Length - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (measure(s.Substring(0, mid).TrimEnd() + "...") <= maxWidth) lo = mid; else hi = mid - 1;
            }
            return lo <= 0 ? "..." : s.Substring(0, lo).TrimEnd() + "...";
        }

        /// <summary>Strips the "&lt;  x  &gt;" cycler decoration used by the item values.</summary>
        public static string CycleChip(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            string v = value.Trim();
            if (v.Length >= 2 && v[0] == '<' && v[v.Length - 1] == '>') v = v.Substring(1, v.Length - 2).Trim();
            return v;
        }
        // ================================================================== v3: iPad-style home + app chrome

        public const float StatusH = 26f;
        public const float ContentY = 94f, ContentH = 400f;
        public const int GridCols = 5, GridRows = 3;
        public const float GridX = 330f, GridY = 52f, CellW = 118f, CellH = 128f, IconSize = 72f, IconRadius = 17f;

        public static readonly LRect ClockWidget = new LRect(36f, 52f, 266f, 140f);
        public static readonly LRect K9Widget = new LRect(36f, 206f, 266f, 230f);
        public static readonly LRect HomeBar = new LRect(400f, 526f, 160f, 5f);
        public static readonly LRect HomeBarHit = new LRect(370f, 512f, 220f, 28f);
        public static readonly LRect HomeButton = new LRect(20f, 40f, 104f, 30f);
        public static readonly LRect CardArea = new LRect(20f, ContentY, 300f, ContentH);
        public static readonly LRect SideList = new LRect(332f, ContentY, 608f, ContentH);
        public static readonly LRect FullList = new LRect(20f, ContentY, 920f, ContentH);
        public static readonly LRect Screen = new LRect(0f, 0f, ScreenW, ScreenH);

        public static int PerPage { get { return GridCols * GridRows; } }

        public static int HomePages(int count) { return Math.Max(1, (count + PerPage - 1) / PerPage); }

        public static int PageOf(int index) { return index < 0 ? 0 : index / PerPage; }

        /// <summary>Grid cell of app 'index' (on its page).</summary>
        public static LRect HomeCell(int index)
        {
            int i = index < 0 ? 0 : index % PerPage;
            return new LRect(GridX + (i % GridCols) * CellW, GridY + (i / GridCols) * CellH, CellW, CellH);
        }

        /// <summary>The rounded app icon square inside a cell (icon on top, label under it).</summary>
        public static LRect HomeIcon(int index)
        {
            LRect c = HomeCell(index);
            return new LRect(c.X + (CellW - IconSize) / 2f, c.Y + 8f, IconSize, IconSize);
        }

        /// <summary>The label line under an icon.</summary>
        public static LRect HomeLabel(int index)
        {
            LRect c = HomeCell(index);
            return new LRect(c.X + 4f, c.Y + 8f + IconSize + 7f, CellW - 8f, 18f);
        }

        /// <summary>App index under a logical point on the home screen (icon or its label), or -1.</summary>
        public static int HomeHit(float lx, float ly, int count, int page)
        {
            if (count <= 0) return -1;
            if (lx < GridX || ly < GridY) return -1;
            int col = (int)((lx - GridX) / CellW), row = (int)((ly - GridY) / CellH);
            if (col < 0 || col >= GridCols || row < 0 || row >= GridRows) return -1;
            int index = page * PerPage + row * GridCols + col;
            if (index >= count) return -1;
            LRect icon = HomeIcon(index), label = HomeLabel(index);
            if (icon.Inflate(6f).Contains(lx, ly) || label.Contains(lx, ly)) return index;
            return -1;
        }

        /// <summary>Arrow-key move in the home grid; stays put at the edges.</summary>
        public static int HomeMove(int sel, int count, int dx, int dy)
        {
            if (count <= 0) return 0;
            if (sel < 0) sel = 0;
            if (sel >= count) sel = count - 1;
            int col = sel % GridCols;
            if (dx < 0 && col > 0) sel--;
            if (dx > 0 && col < GridCols - 1 && sel + 1 < count) sel++;
            if (dy < 0 && sel - GridCols >= 0) sel -= GridCols;
            if (dy > 0)
            {
                if (sel + GridCols < count) sel += GridCols;
                else if ((sel / GridCols) < (count - 1) / GridCols) sel = count - 1;   // short last row
            }
            return sel;
        }

        /// <summary>Pixel -> logical tablet coordinates (the inverse of the renderer's placement, fully open).</summary>
        public static void ToLogical(float resW, float resH, float px, float py, out float lx, out float ly)
        {
            float u = Unit(resW, resH);
            float ox = (float)Math.Round((resW - ScreenW * u) / 2f);
            float oy = (float)Math.Round((resH - ScreenH * u) / 2f);
            lx = (px - ox) / u;
            ly = (py - oy) / u;
        }

        /// <summary>Rows moved per mouse-wheel notch.</summary>
        public const int WheelRows = 3;

        /// <summary>Largest scroll offset for a list of 'count' rows showing 'visible' rows.</summary>
        public static int MaxScroll(int count, int visible) { return Math.Max(0, count - Math.Max(1, visible)); }

        /// <summary>Clamps a scroll offset into [0, MaxScroll].</summary>
        public static int ClampScroll(int scroll, int count, int visible)
        {
            return Math.Max(0, Math.Min(scroll, MaxScroll(count, visible)));
        }

        /// <summary>Scroll offset after turning the wheel 'notches' (positive = wheel down = toward the end), 'step' rows each.</summary>
        public static int ScrollBy(int scroll, int notches, int step, int count, int visible)
        {
            return ClampScroll(scroll + notches * Math.Max(1, step), count, visible);
        }

        /// <summary>Scroll offset that keeps row 'sel' visible (keyboard navigation), keeping a header right above it when possible.</summary>
        public static int FollowSelection(int scroll, int sel, int count, int visible, bool headerAbove)
        {
            scroll = ClampScroll(scroll, count, visible);
            if (sel < 0) return scroll;
            if (sel < scroll) scroll = sel;
            if (sel >= scroll + visible) scroll = sel - visible + 1;
            if (headerAbove && scroll > 0 && scroll == sel) scroll--;
            return ClampScroll(scroll, count, visible);
        }

        /// <summary>
        /// Whole wheel notches from a raw wheel delta (Windows units: 120 per notch, positive = wheel up), accumulating
        /// fractions in 'accum'. Small values (|delta| < 10) are treated as whole notches already. Positive = wheel up.
        /// </summary>
        public static int WheelNotches(int delta, ref int accum)
        {
            if (delta == 0) return 0;
            if (Math.Abs(delta) < 10) return Math.Sign(delta);
            accum += delta;
            int n = accum / 120;
            accum -= n * 120;
            return n;
        }

        /// <summary>List item index under a logical point for a list panel at 'area' scrolled to 'scroll', or -1.</summary>
        public static int ListHit(LRect area, int scroll, int count, float lx, float ly)
        {
            if (count <= 0 || !area.Contains(lx, ly)) return -1;
            int visible = ListRows(area.H);
            int start = Math.Max(0, Math.Min(scroll, Math.Max(0, count - visible)));
            float top = area.Y + 8f;
            if (ly < top + 2f) return -1;
            int slot = (int)((ly - top) / RowPitch);
            if (slot < 0 || slot >= visible) return -1;
            float inRow = ly - top - slot * RowPitch;
            if (inRow < 2f || inRow > 30f) return -1;            // the 2-unit gaps between rows
            int i = start + slot;
            return i < count ? i : -1;
        }

        /// <summary>Cycle row click: -1 on the left half of the value zone, +1 on the right half, 0 on the label.</summary>
        public static int CycleHit(LRect area, float lx)
        {
            float rowX = area.X + 8f, rowW = area.W - 16f;
            float zone = rowX + rowW * 0.58f;
            if (lx < zone) return 0;
            float mid = (zone + rowX + rowW) / 2f;
            return lx < mid ? -1 : 1;
        }

        /// <summary>
        /// Horizontal inset of row 'row' (0 = the outermost row) of a pixel-exact rounded corner of radius r pixels.
        /// Concentric radii give a clean ring, and no textures are used, so nothing is sampled or scaled.
        /// </summary>
        public static int RoundInset(int r, int row)
        {
            if (r <= 0 || row >= r) return 0;
            if (row < 0) row = 0;
            double dy = r - row - 0.5;
            double dx = Math.Sqrt(Math.Max(0.0, (double)r * r - dy * dy));
            int inset = (int)Math.Round(r - dx);
            return inset < 0 ? 0 : (inset > r ? r : inset);
        }
    }

    /// <summary>Logical rectangle (tablet units).</summary>
    public struct LRect
    {
        public float X, Y, W, H;
        public LRect(float x, float y, float w, float h) { X = x; Y = y; W = w; H = h; }
        public float Right { get { return X + W; } }
        public float Bottom { get { return Y + H; } }
        public bool Contains(float px, float py) { return px >= X && py >= Y && px < X + W && py < Y + H; }
        public LRect Inflate(float d) { return new LRect(X - d, Y - d, W + 2f * d, H + 2f * d); }
    }
}
