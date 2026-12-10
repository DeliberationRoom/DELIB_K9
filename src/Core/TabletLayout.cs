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
    }
}
