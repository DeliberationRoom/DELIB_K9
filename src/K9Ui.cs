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

        // Palette (matches the tablet v2 mockup)
        internal static readonly Color Backdrop = Color.FromArgb(150, 0, 0, 0);
        internal static readonly Color Frame = Color.FromArgb(255, 9, 13, 22);
        internal static readonly Color Panel = Color.FromArgb(250, 15, 22, 36);
        internal static readonly Color Card = Color.FromArgb(255, 21, 30, 48);
        internal static readonly Color Tile = Color.FromArgb(255, 30, 41, 62);
        internal static readonly Color TileHi = Color.FromArgb(255, 38, 52, 78);
        internal static readonly Color Line = Color.FromArgb(255, 44, 56, 80);
        internal static readonly Color Gold = Color.FromArgb(255, 212, 170, 72);
        internal static readonly Color GoldDim = Color.FromArgb(255, 150, 120, 52);
        internal static readonly Color Ink = Color.FromArgb(255, 18, 22, 30);
        internal static readonly Color Text = Color.FromArgb(255, 236, 240, 246);
        internal static readonly Color Muted = Color.FromArgb(255, 150, 162, 182);
        internal static readonly Color Good = Color.FromArgb(255, 96, 200, 120);
        internal static readonly Color Bad = Color.FromArgb(255, 226, 88, 80);
        internal static readonly Color BarBack = Color.FromArgb(255, 48, 58, 78);
        internal const string Font = "Arial";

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

        /// <summary>Key-cap hint like [Enter] Select.</summary>
        internal static float KeyHint(Graphics g, string key, string label, float x, float y, float s)
        {
            float size = 12f * s;
            float kw = Width(key, size) + 12f * s;
            Rect(g, x, y - 2f * s, kw, 20f * s, Text);
            Txt(g, key, size, x + 6f * s, y, Ink);
            x += kw + 6f * s;
            Txt(g, label, size, x, y, Muted);
            return x + Width(label, size) + 20f * s;
        }
    }
}
