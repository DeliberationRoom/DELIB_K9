using System;
using System.Collections.Generic;

namespace DELIB_K9.Core
{
    /// <summary>
    /// Day / night length math. "Day" is 06:00-20:59 (15 game hours), "night" is 21:00-05:59 (9 game hours).
    /// A length is how many REAL minutes that whole phase lasts. 0 = GTA default (game's own ms per game minute).
    /// </summary>
    public static class ClockRules
    {
        public const int DayStartHour = 6;
        public const int NightStartHour = 21;
        public const int DayGameMinutes = (NightStartHour - DayStartHour) * 60;     // 900
        public const int NightGameMinutes = 24 * 60 - DayGameMinutes;                // 540
        public const int GtaDefaultMsPerGameMinute = 2000;
        public const int RealTime = -1;   // preset value meaning 1 game minute = 1 real minute

        /// <summary>Presets in real minutes for the phase; 0 = GTA default, -1 = real time.</summary>
        public static readonly int[] DayPresets = { 12, 20, 0, 45, 60, 90, 120, 180, 240, 360, RealTime };
        public static readonly int[] NightPresets = { 12, 0, 30, 45, 60, 90, 120, 180, 240, RealTime };

        public static bool IsDay(int hour)
        {
            hour = ((hour % 24) + 24) % 24;
            return hour >= DayStartHour && hour < NightStartHour;
        }

        /// <summary>Real milliseconds per game minute for a phase length preset (0 = default, uses gameDefaultMs).</summary>
        public static double MsPerGameMinute(int presetMinutes, bool day, int gameDefaultMs)
        {
            if (presetMinutes == RealTime) return 60000.0;
            if (presetMinutes <= 0) return gameDefaultMs > 0 ? gameDefaultMs : GtaDefaultMsPerGameMinute;
            return presetMinutes * 60000.0 / (day ? DayGameMinutes : NightGameMinutes);
        }

        public static double MsPerGameMinuteAt(int hour, int dayPreset, int nightPreset, int gameDefaultMs)
        {
            bool day = IsDay(hour);
            return MsPerGameMinute(day ? dayPreset : nightPreset, day, gameDefaultMs);
        }

        /// <summary>True when the plugin must drive the clock itself (any non-default length).</summary>
        public static bool NeedsCustomClock(int dayPreset, int nightPreset)
        {
            return dayPreset != 0 || nightPreset != 0;
        }

        /// <summary>
        /// Advances a clock (seconds since midnight, 0..86399) by elapsedRealMs, switching rate at the day/night
        /// boundaries. Returns the new time of day in seconds.
        /// </summary>
        public static double Advance(double secondsOfDay, double elapsedRealMs, int dayPreset, int nightPreset, int gameDefaultMs)
        {
            double t = ((secondsOfDay % 86400) + 86400) % 86400;
            double remaining = elapsedRealMs;
            int guard = 0;
            while (remaining > 0 && guard++ < 8)
            {
                int hour = (int)(t / 3600) % 24;
                double msPerGameSecond = MsPerGameMinuteAt(hour, dayPreset, nightPreset, gameDefaultMs) / 60.0;
                // Seconds until the next phase boundary.
                double boundary = IsDay(hour) ? NightStartHour * 3600.0 : (hour >= NightStartHour ? 86400 + DayStartHour * 3600.0 : DayStartHour * 3600.0);
                double toBoundary = boundary - t;
                double canAdvance = remaining / msPerGameSecond;
                if (canAdvance < toBoundary)
                {
                    t += canAdvance;
                    remaining = 0;
                }
                else
                {
                    t += toBoundary;
                    remaining -= toBoundary * msPerGameSecond;
                }
                t %= 86400;
            }
            return t;
        }

        public static string PresetLabel(int preset, bool day, int gameDefaultMs)
        {
            if (preset == RealTime) return "Real-time";
            if (preset == 0)
            {
                double ms = gameDefaultMs > 0 ? gameDefaultMs : GtaDefaultMsPerGameMinute;
                int mins = (int)Math.Round(ms * (day ? DayGameMinutes : NightGameMinutes) / 60000.0);
                return "Default (" + mins + " min)";
            }
            if (preset < 60) return preset + " min";
            if (preset % 60 == 0) return (preset / 60) + " h";
            return (preset / 60) + " h " + (preset % 60) + " min";
        }

        public static int NextPreset(int[] presets, int current, int direction)
        {
            int idx = Array.IndexOf(presets, current);
            if (idx < 0) idx = Array.IndexOf(presets, 0);
            idx = (idx + direction + presets.Length) % presets.Length;
            return presets[idx];
        }

        public static bool IsValidPreset(int[] presets, int value)
        {
            return Array.IndexOf(presets, value) >= 0;
        }
    }

    /// <summary>Settings app state saved to Settings.json.</summary>
    public sealed class TabletSettings
    {
        public int DayLengthPreset;      // 0 = GTA default
        public int NightLengthPreset;    // 0 = GTA default
        public bool FreezeTime;
        public string LastWeather = "";  // informational; weather is not re-applied on load

        public Dictionary<string, object> ToJson()
        {
            return new Dictionary<string, object>
            {
                { "version", 1 },
                { "dayLengthMinutes", DayLengthPreset },
                { "nightLengthMinutes", NightLengthPreset },
                { "freezeTime", FreezeTime },
                { "lastWeather", LastWeather },
                { "_note", "Length = real minutes the whole day (06:00-20:59) or night (21:00-05:59) lasts. 0 = GTA default, -1 = real-time." },
            };
        }

        public static TabletSettings FromJson(Dictionary<string, object> d)
        {
            var s = new TabletSettings();
            if (d == null) return s;
            int day = JsonLite.GetInt(d, "dayLengthMinutes", 0);
            int night = JsonLite.GetInt(d, "nightLengthMinutes", 0);
            s.DayLengthPreset = ClockRules.IsValidPreset(ClockRules.DayPresets, day) ? day : 0;
            s.NightLengthPreset = ClockRules.IsValidPreset(ClockRules.NightPresets, night) ? night : 0;
            s.FreezeTime = JsonLite.GetBool(d, "freezeTime", false);
            s.LastWeather = JsonLite.GetString(d, "lastWeather", "");
            return s;
        }
    }
}
