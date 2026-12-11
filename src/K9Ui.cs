using System;
using System.Drawing;
using System.Runtime.ExceptionServices;
using System.Security;
using Rage;
using Rage.Native;
using Graphics = Rage.Graphics;

namespace DELIB_K9
{
    /// <summary>Shared navy / gold look for the tablet, the End menu and notifications.</summary>
    internal static class K9Ui
    {
        internal enum Tone { Info, Warn, Alert, Good }

        // Palette: the same MDT navy + blue accent as the F18 tablet (TabletRenderer) and the other DELIB mods.
        internal static readonly Color Backdrop = Color.FromArgb(150, 0, 0, 0);
        internal static readonly Color Frame = Color.FromArgb(255, 42, 59, 85);        // 1px border around panels
        internal static readonly Color Panel = Color.FromArgb(246, 11, 18, 30);
        internal static readonly Color Card = Color.FromArgb(255, 19, 30, 47);
        internal static readonly Color Tile = Color.FromArgb(255, 19, 30, 47);
        internal static readonly Color TileHi = Color.FromArgb(255, 29, 44, 67);
        internal static readonly Color Selection = Color.FromArgb(255, 23, 47, 82);
        internal static readonly Color Line = Color.FromArgb(255, 42, 59, 85);
        internal static readonly Color Accent = Color.FromArgb(255, 84, 164, 255);
        internal static readonly Color Gold = Color.FromArgb(255, 214, 172, 84);       // career / rank only
        internal static readonly Color GoldDim = Color.FromArgb(255, 150, 120, 52);
        internal static readonly Color Ink = Color.FromArgb(255, 11, 18, 30);
        internal static readonly Color Text = Color.FromArgb(255, 236, 242, 250);
        internal static readonly Color Muted = Color.FromArgb(255, 150, 167, 192);
        internal static readonly Color Amber = Color.FromArgb(255, 240, 182, 84);
        internal static readonly Color Good = Color.FromArgb(255, 74, 206, 132);
        internal static readonly Color Bad = Color.FromArgb(255, 236, 94, 94);
        internal static readonly Color BarBack = Color.FromArgb(255, 42, 59, 85);
        internal const string Font = "Segoe UI";
        internal const string FontStrong = "Segoe UI Semibold";

        private const string NotifyTxd = "web_lossantospolicedept";
        private static bool _txdRequested;

        /// <summary>Notification with the K9 UNIT header (police icon). Call from a GameFiber, not the render thread.</summary>
        internal static void Notify(Tone tone, string text)
        {
            if (!string.IsNullOrEmpty(text) && char.IsLower(text[0])) text = char.ToUpperInvariant(text[0]) + text.Substring(1);
            string color = tone == Tone.Alert ? "~r~" : tone == Tone.Warn ? "~y~" : tone == Tone.Good ? "~g~" : "~s~";
            string sub = CareerService.HasDog ? CareerService.DisplayName : "DELIB K9";
            try
            {
                if (TxdReady())
                {
                    Game.DisplayNotification(NotifyTxd, NotifyTxd, "~y~K9 UNIT", sub, color + text);
                    return;
                }
            }
            catch { }
            try { Game.DisplayNotification("~y~K9 UNIT~s~ | " + color + text); } catch { }
        }

        private static bool TxdReady()
        {
            try
            {
                if (NativeFunction.Natives.HAS_STREAMED_TEXTURE_DICT_LOADED<bool>(NotifyTxd)) return true;
                if (!_txdRequested)
                {
                    _txdRequested = true;
                    NativeFunction.Natives.REQUEST_STREAMED_TEXTURE_DICT(NotifyTxd, false);
                }
            }
            catch { }
            return false;
        }

        internal static void PlayFrontend(string sound, string set)
        {
            try { NativeFunction.Natives.PLAY_SOUND_FRONTEND(-1, sound, set, true); } catch { }
        }

        // ---------------- drawing helpers (render thread: no natives, no ped reads) ----------------

        internal static void Rect(Graphics g, float x, float y, float w, float h, Color c)
        {
            g.DrawRectangle(new RectangleF(x, y, w, h), c);
        }

        internal static void Txt(Graphics g, string s, float size, float x, float y, Color c)
        {
            if (string.IsNullOrEmpty(s)) return;
            g.DrawText(s, Font, size, new PointF(x, y), c);
        }

        internal static float Width(string s, float size)
        {
            if (string.IsNullOrEmpty(s)) return 0f;
            try { return Graphics.MeasureText(s, Font, size).Width; } catch { return s.Length * size * 0.55f; }
        }

        internal static void TxtRight(Graphics g, string s, float size, float right, float y, Color c)
        {
            Txt(g, s, size, right - Width(s, size), y, c);
        }

        internal static void TxtCenter(Graphics g, string s, float size, float cx, float y, Color c)
        {
            Txt(g, s, size, cx - Width(s, size) / 2f, y, c);
        }

        internal static string Fit(string s, float size, float maxWidth)
        {
            if (string.IsNullOrEmpty(s) || Width(s, size) <= maxWidth) return s;
            while (s.Length > 1 && Width(s + "...", size) > maxWidth) s = s.Substring(0, s.Length - 1);
            return s + "...";
        }

        internal static void Bar(Graphics g, float x, float y, float w, float h, float fraction, Color fill)
        {
            if (fraction < 0f) fraction = 0f;
            if (fraction > 1f) fraction = 1f;
            Rect(g, x, y, w, h, BarBack);
            if (fraction > 0f) Rect(g, x, y, w * fraction, h, fill);
        }

        internal static void Circle(Graphics g, float x, float y, float r, Color c)
        {
            g.DrawFilledCircle(new Vector2(x, y), r, c);
        }

        /// <summary>Simple vector icons: paw, gear, camera, shield, radar, computer; anything else = first letter.</summary>
        internal static void Icon(Graphics g, string icon, string fallbackLetter, float cx, float cy, float s, Color fg, Color bg)
        {
            switch ((icon ?? "").ToLowerInvariant())
            {
                case "paw":
                    Circle(g, cx, cy + 6f * s, 10f * s, fg);
                    Circle(g, cx - 13f * s, cy - 5f * s, 5f * s, fg);
                    Circle(g, cx - 5f * s, cy - 12f * s, 5f * s, fg);
                    Circle(g, cx + 5f * s, cy - 12f * s, 5f * s, fg);
                    Circle(g, cx + 13f * s, cy - 5f * s, 5f * s, fg);
                    return;
                case "gear":
                    for (int i = 0; i < 8; i++)
                    {
                        double a = i * Math.PI / 4.0;
                        Circle(g, cx + (float)Math.Cos(a) * 13f * s, cy + (float)Math.Sin(a) * 13f * s, 4.5f * s, fg);
                    }
                    Circle(g, cx, cy, 12f * s, fg);
                    Circle(g, cx, cy, 5f * s, bg);
                    return;
                case "camera":
                    Rect(g, cx - 16f * s, cy - 10f * s, 24f * s, 20f * s, fg);
                    Rect(g, cx + 9f * s, cy - 6f * s, 8f * s, 12f * s, fg);
                    Circle(g, cx - 9f * s, cy - 4f * s, 3f * s, Bad);
                    return;
                case "shield":
                    Rect(g, cx - 9f * s, cy - 10f * s, 18f * s, 11f * s, fg);
                    Circle(g, cx, cy + 1f * s, 9f * s, fg);
                    Rect(g, cx - 5f * s, cy - 6f * s, 10f * s, 7f * s, bg);
                    Circle(g, cx, cy + 1f * s, 5f * s, bg);
                    return;
                case "radar":
                    Circle(g, cx, cy, 15f * s, fg);
                    Circle(g, cx, cy, 11f * s, bg);
                    Circle(g, cx, cy, 7f * s, fg);
                    Circle(g, cx, cy, 3f * s, bg);
                    return;
                case "computer":
                    Rect(g, cx - 16f * s, cy - 12f * s, 32f * s, 20f * s, fg);
                    Rect(g, cx - 13f * s, cy - 9f * s, 26f * s, 14f * s, bg);
                    Rect(g, cx - 3f * s, cy + 8f * s, 6f * s, 4f * s, fg);
                    Rect(g, cx - 10f * s, cy + 12f * s, 20f * s, 3f * s, fg);
                    return;
                default:
                    Circle(g, cx, cy, 15f * s, fg);
                    string letter = string.IsNullOrEmpty(fallbackLetter) ? "?" : fallbackLetter.Substring(0, 1).ToUpperInvariant();
                    TxtCenter(g, letter, 16f * s, cx, cy - 11f * s, bg);
                    return;
            }
        }

        /// <summary>Key-cap hint like [Enter] Select (bordered navy key cap, white key, muted label).</summary>
        internal static float KeyHint(Graphics g, string key, string label, float x, float y, float s)
        {
            float size = 12f * s;
            float kw = Width(key, size) + 14f * s;
            float capH = 20f * s;
            float th = Height(size);
            Rect(g, x, y - 2f * s, kw, capH, Line);
            Rect(g, x + 1f, y - 2f * s + 1f, kw - 2f, capH - 2f, TileHi);
            Txt(g, key, size, x + 7f * s, Core.HudLayout.CenterTextY(y - 2f * s, capH, th), Text);
            x += kw + 6f * s;
            Txt(g, label, size, x, Core.HudLayout.CenterTextY(y - 2f * s, capH, th), Muted);
            return x + Width(label, size) + 20f * s;
        }

        internal static float Height(string font, float size)
        {
            try { return Graphics.MeasureText("Ag", font, size).Height; } catch { return size * 1.3f; }
        }

        internal static float Height(float size) { return Height(Font, size); }

        /// <summary>
        /// Bottom-centre hint bar in the MDT style: navy panel, 1px border, accent stripe on the left, text sized and
        /// centred from its measured box. Render thread only.
        /// </summary>
        internal static void HintBar(Graphics g, string text, System.Drawing.Size res, int alpha)
        {
            if (string.IsNullOrEmpty(text)) return;
            float s = Core.HudLayout.Scale(res.Height);
            float size = 13f * s;
            float tw = Width(text, size), th = Height(size);
            float[] r = Core.HudLayout.HintBar(res.Width, res.Height, tw, th, s);
            float maxText = r[2] - (r[4] - r[0]) - 18f * s;
            string shown = Fit(text, size, maxText);
            Rect(g, r[0] - 1f, r[1] - 1f, r[2] + 2f, r[3] + 2f, Fade(Line, alpha));
            Rect(g, r[0], r[1], r[2], r[3], Fade(Panel, alpha));
            Rect(g, r[0], r[1], 3f * s, r[3], Fade(Accent, alpha));
            Txt(g, shown, size, r[4], r[5], Fade(Text, alpha));
        }

        /// <summary>Small label pill above a screen box (clamped to the screen).</summary>
        internal static void LabelPill(Graphics g, string text, RectangleF box, Color accent, System.Drawing.Size res)
        {
            if (string.IsNullOrEmpty(text)) return;
            float s = Core.HudLayout.Scale(res.Height);
            float size = 12f * s;
            float tw = WidthStrong(text, size), th = Height(FontStrong, size);
            float[] r = Core.HudLayout.LabelAbove(box.X, box.Y, box.Width, box.Height, tw, th, res.Width, res.Height, s);
            Rect(g, r[0], r[1], r[2], r[3], Panel);
            Rect(g, r[0], r[1] + r[3] - 2f * s, r[2], 2f * s, accent);
            g.DrawText(text, FontStrong, size, new PointF(r[0] + 8f * s, Core.HudLayout.CenterTextY(r[1], r[3] - 2f * s, th)), accent);
        }

        internal static float WidthStrong(string s, float size)
        {
            if (string.IsNullOrEmpty(s)) return 0f;
            try { return Graphics.MeasureText(s, FontStrong, size).Width; } catch { return s.Length * size * 0.58f; }
        }

        internal static void TxtStrong(Graphics g, string s, float size, float x, float y, Color c)
        {
            if (string.IsNullOrEmpty(s)) return;
            g.DrawText(s, FontStrong, size, new PointF(x, y), c);
        }

        internal static Color Fade(Color c, int alpha)
        {
            if (alpha >= 255) return c;
            if (alpha <= 0) return Color.FromArgb(0, c);
            return Color.FromArgb(c.A * alpha / 255, c);
        }
    }
}
