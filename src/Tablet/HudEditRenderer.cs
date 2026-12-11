using System;
using System.Collections.Generic;
using System.Drawing;
using DELIB_K9.Core;

namespace DELIB_K9
{
    /// <summary>Immutable snapshot of the HUD Layout editor, built on the tablet fiber and drawn on the render thread.</summary>
    internal sealed class HudEditView
    {
        public float ResW = 1920f, ResH = 1080f;
        public List<HudEditBox> Boxes = new List<HudEditBox>();
        public int Hover = -1, Drag = -1;
        public int ToolbarHover = HudLayoutEditor.ToolbarNone;
        public bool Dirty;
        public string Status = "";
        public float CursorX = -1f, CursorY = -1f;
        public bool CursorOn;
    }

    /// <summary>Draws the HUD Layout editor: labelled frames for the installed HUD mods and the floating toolbar. No game calls.</summary>
    internal sealed class HudEditRenderer
    {
        private static readonly Color Dim = Color.FromArgb(70, 4, 8, 16);
        private static readonly Color Panel = Color.FromArgb(240, 11, 18, 30);
        private static readonly Color Edge = Color.FromArgb(255, 42, 59, 85);
        private static readonly Color Accent = Color.FromArgb(255, 84, 164, 255);
        private static readonly Color Gold = Color.FromArgb(255, 240, 182, 84);
        private static readonly Color White = Color.FromArgb(255, 236, 242, 250);
        private static readonly Color Muted = Color.FromArgb(255, 150, 167, 192);
        private static readonly Color Btn = Color.FromArgb(255, 19, 30, 47);
        private static readonly Color BtnHot = Color.FromArgb(255, 29, 44, 67);
        private static readonly Color Primary = Color.FromArgb(255, 40, 122, 232);
        private static readonly Color CursorEdge = Color.FromArgb(255, 10, 16, 26);

        internal void Draw(ITabletGfx g, HudEditView v)
        {
            if (g == null || v == null) return;
            float W = v.ResW, H = v.ResH;
            float k = HudLayoutEditor.UiScale(H);
            g.Rect(0, 0, W, H, Dim);

            // frames
            for (int i = 0; i < v.Boxes.Count; i++)
            {
                HudEditBox b = v.Boxes[i];
                bool drag = i == v.Drag, hot = i == v.Hover;
                Color line = drag ? Gold : hot ? White : Accent;
                Color fill = Color.FromArgb(drag ? 90 : hot ? 75 : 55, line);
                float t = Math.Max(2f, (float)Math.Round(2f * k));
                g.Rect(b.X, b.Y, b.W, b.H, fill);
                g.Rect(b.X, b.Y, b.W, t, line);
                g.Rect(b.X, b.Y + b.H - t, b.W, t, line);
                g.Rect(b.X, b.Y, t, b.H, line);
                g.Rect(b.X + b.W - t, b.Y, t, b.H, line);
                float size = 15f * k;
                float pad = 10f * k;
                string label = b.Label ?? "";
                float lw = g.Measure(label, true, size);
                float chipW = Math.Min(b.W - t * 2f, lw + pad * 2f), chipH = size * 1.6f;
                if (chipW > 8f && chipH < b.H)
                {
                    g.Rect(b.X + t, b.Y + t, chipW, chipH, Panel);
                    g.Text(label, true, size, b.X + t + pad, b.Y + t + (chipH - size * 1.35f) / 2f, White);
                }
                string sub = b.Custom ? "custom" : "default";
                float ss = 11f * k;
                if (b.H > chipH + ss * 2.2f) g.Text(sub, false, ss, b.X + t + pad, b.Y + b.H - t - ss * 1.6f, Muted);
            }

            // toolbar
            float[] tb = HudLayoutEditor.Toolbar(W, H);
            float r = 10f * k;
            g.RoundRect(tb[0] - 1f, tb[1] - 1f, tb[2] + 2f, tb[3] + 2f, Edge, r + 1f, 15);
            g.RoundRect(tb[0], tb[1], tb[2], tb[3], Panel, r, 15);
            g.Rect(tb[0] + r, tb[1], tb[2] - r * 2f, Math.Max(2f, 3f * k), Accent);
            string hint = string.IsNullOrEmpty(v.Status) ? HudLayoutEditor.DragHint : v.Status;
            float hs = 13f * k;
            float hw = g.Measure(hint, false, hs);
            float pad14 = 14f * k;
            g.Text(hint, false, hs, tb[0] + Math.Max(pad14, (tb[2] - hw) / 2f), tb[1] + pad14 + (22f * k - hs * 1.35f) / 2f, string.IsNullOrEmpty(v.Status) ? Muted : Gold);
            for (int i = 0; i < 3; i++)
            {
                float[] bb = HudLayoutEditor.ToolbarButton(i, W, H);
                bool hot = v.ToolbarHover == i;
                Color fill = i == HudLayoutEditor.ToolbarSave ? (hot ? Accent : Primary) : (hot ? BtnHot : Btn);
                g.RoundRect(bb[0], bb[1], bb[2], bb[3], hot ? White : Edge, 7f * k, 15);
                g.RoundRect(bb[0] + 1f, bb[1] + 1f, bb[2] - 2f, bb[3] - 2f, fill, 6f * k, 15);
                string lbl = HudLayoutEditor.ToolbarLabels[i] + (i == HudLayoutEditor.ToolbarSave && v.Dirty ? " *" : "");
                float bs = 13f * k;
                float bw = g.Measure(lbl, true, bs);
                g.Text(lbl, true, bs, bb[0] + (bb[2] - bw) / 2f, bb[1] + (bb[3] - bs * 1.35f) / 2f, White);
            }

            if (v.CursorOn) DrawCursor(g, (int)Math.Round(v.CursorX), (int)Math.Round(v.CursorY), H);
        }

        /// <summary>Same arrow cursor as the tablet / MDT (dark outline, white fill).</summary>
        private static void DrawCursor(ITabletGfx g, int x, int y, float resH)
        {
            float s = Math.Max(1f, resH / 1080f);
            int hgt = (int)Math.Round(19f * s);
            for (int yy = 0; yy <= hgt; yy++)
            {
                float t = yy / s;
                float wOut = t <= 13f ? t * 0.72f + 1.4f : Math.Max(0f, 10.8f - (t - 13f) * 1.9f);
                int wo = (int)Math.Round(wOut * s);
                if (wo > 0) g.Rect(x, y + yy, wo, 1, CursorEdge);
            }
            int inset = Math.Max(1, (int)Math.Round(1.4f * s));
            for (int yy = inset * 2; yy <= hgt - inset * 2; yy++)
            {
                float t = yy / s;
                float wOut = t <= 13f ? t * 0.72f + 1.4f : Math.Max(0f, 10.8f - (t - 13f) * 1.9f);
                int wi = (int)Math.Round(wOut * s) - inset * 2;
                if (wi > 0) g.Rect(x + inset, y + yy, wi, 1, Color.White);
            }
        }
    }
}
