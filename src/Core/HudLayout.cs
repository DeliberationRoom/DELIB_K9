using System;

namespace DELIB_K9.Core
{
    /// <summary>
    /// Pure screen-space layout shared by the K9 overlays (slow-mo picker hint, labels) so they line up with the
    /// tablet / MDT look. Pixels in, pixels out; no game calls (unit-tested).
    /// </summary>
    public static class HudLayout
    {
        /// <summary>Scale for 1080p-authored overlay sizes (never below 0.6 so text stays readable).</summary>
        public static float Scale(float resHeight)
        {
            float s = resHeight / 1080f;
            return s < 0.6f ? 0.6f : s;
        }

        /// <summary>
        /// Bottom-centre hint bar sized to its text: returns {x, y, w, h, textX, textY}. The bar keeps a margin from
        /// the screen edges and the text is vertically centred from its measured height (RAGE draws text from the top
        /// of the line box, so centring on the measured height avoids the usual low/high offset).
        /// </summary>
        public static float[] HintBar(float resW, float resH, float textW, float textH, float scale)
        {
            if (scale <= 0f) scale = 1f;
            float padX = 18f * scale, padY = 7f * scale, accent = 3f * scale, margin = 24f * scale;
            float w = textW + padX * 2f + accent;
            float maxW = Math.Max(40f, resW - margin * 2f);
            if (w > maxW) w = maxW;
            float h = textH + padY * 2f;
            float x = (float)Math.Round((resW - w) / 2f);
            float y = (float)Math.Round(resH - h - 44f * scale);
            float tx = x + accent + padX;
            float ty = CenterTextY(y, h, textH);
            return new[] { x, y, w, h, tx, ty };
        }

        /// <summary>Top of a text line of height textH centred in a box.</summary>
        public static float CenterTextY(float boxY, float boxH, float textH)
        {
            return (float)Math.Round(boxY + (boxH - textH) / 2f);
        }

        /// <summary>
        /// A label pill above a box (e.g. "SEND K9" over a ped): returns {x, y, w, h}. Clamped to the screen so it
        /// never runs off the left/right edge, and flipped below the box when there is no room above.
        /// </summary>
        public static float[] LabelAbove(float boxX, float boxY, float boxW, float boxH, float labelW, float labelH,
            float resW, float resH, float scale)
        {
            if (scale <= 0f) scale = 1f;
            float pad = 8f * scale, gap = 6f * scale;
            float w = labelW + pad * 2f, h = labelH + 4f * scale;
            float x = boxX + boxW / 2f - w / 2f;
            if (x + w > resW - 4f) x = resW - 4f - w;
            if (x < 4f) x = 4f;
            float y = boxY - gap - h;
            if (y < 4f) y = Math.Min(resH - h - 4f, boxY + boxH + gap);
            return new[] { (float)Math.Round(x), (float)Math.Round(y), (float)Math.Round(w), (float)Math.Round(h) };
        }

        /// <summary>Alpha (0..255) for an overlay that fades in over inMs after it appears.</summary>
        public static int FadeIn(int baseAlpha, float elapsedMs, float inMs)
        {
            if (baseAlpha <= 0) return 0;
            if (inMs <= 0f || elapsedMs >= inMs) return Math.Min(255, baseAlpha);
            if (elapsedMs <= 0f) return 0;
            return (int)Math.Round(Math.Min(255, baseAlpha) * TabletLayout.Ease(elapsedMs / inMs));
        }
    }
}
