using System;
using System.IO;
using DELIB_K9.Core;
using Rage;
using Rage.Native;

namespace DELIB_K9
{
    /// <summary>
    /// Tablet Settings: weather, time, freeze, separate day / night length (saved to Settings.json).
    /// Custom lengths work by pausing GTA's clock and advancing it ourselves at our own ms-per-game-minute,
    /// which switches between the day rate (06:00-20:59) and the night rate (21:00-05:59).
    /// With both lengths on Default and freeze off, GTA's clock is left completely alone.
    /// </summary>
    internal static class WorldControl
    {
        private static readonly string SettingsFile = System.IO.Path.Combine(CareerService.DataDir, "Settings.json");
        private const ulong SET_WEATHER_TYPE_OVERTIME_PERSIST = 0xFB5045B7C42B75BF;
        private const ulong CLEAR_OVERRIDE_WEATHER = 0x338D2E3477711050;
        private const ulong GET_MILLISECONDS_PER_GAME_MINUTE = 0x2F8B4D1C595B11DB;
        internal const float WeatherTransitionSeconds = 15f;

        internal static readonly string[] WeatherNames = { "Clear", "Extra Sunny", "Clouds", "Overcast", "Rain", "Thunder", "Fog", "Smog", "Snow", "Xmas", "Clearing" };
        private static readonly string[] WeatherIds = { "CLEAR", "EXTRASUNNY", "CLOUDS", "OVERCAST", "RAIN", "THUNDER", "FOGGY", "SMOG", "SNOW", "XMAS", "CLEARING" };
        private static readonly WeatherType[] WeatherEnums = { WeatherType.Clear, WeatherType.ExtraSunny, WeatherType.Clouds, WeatherType.Overcast, WeatherType.Rain, WeatherType.Thunder, WeatherType.Foggy, WeatherType.Smog, WeatherType.Snow, WeatherType.Xmas, WeatherType.Clearing };

        private static TabletSettings _s = new TabletSettings();
        private static GameFiber _fiber;
        private static volatile bool _running;
        private static bool _weFroze;
        private static double _carrySeconds;
        private static int _lastSetSecond = -1;
        internal static int GameDefaultMs = ClockRules.GtaDefaultMsPerGameMinute;

        // Cached for the render thread.
        internal static volatile string ClockText = "--:--";
        internal static volatile string DateText = "";
        internal static volatile int Hour = 12;
        internal static volatile int Minute;

        internal static TabletSettings Settings { get { return _s; } }

        internal static void Start()
        {
            Load();
            _running = true;
            Fibers.SafeAbort(ref _fiber);
            _fiber = GameFiber.StartNew(Loop, "DELIB_K9 world");
        }

        internal static void Stop()
        {
            _running = false;
            Fibers.SafeAbort(ref _fiber);
            ReleaseClock();
        }

        private static void ReleaseClock()
        {
            if (!_weFroze) return;
            try { World.IsTimeOfDayFrozen = false; } catch { }
            _weFroze = false;
        }

        private static void Load()
        {
            try
            {
                _s = File.Exists(SettingsFile) ? TabletSettings.FromJson(JsonLite.ParseObject(File.ReadAllText(SettingsFile))) : new TabletSettings();
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_K9] Settings.json unreadable (" + ex.Message + "); using defaults.");
                _s = new TabletSettings();
            }
        }

        private static void Save()
        {
            try { CareerService.WriteAtomic(SettingsFile, JsonLite.Serialize(_s.ToJson())); }
            catch (Exception ex) { Game.LogTrivial("[DELIB_K9] settings save failed: " + ex.Message); }
        }

        // ----- actions (tablet fiber) -----

        internal static void SetWeather(int index)
        {
            if (index < 0 || index >= WeatherIds.Length) return;
            try
            {
                NativeFunction.CallByHash<uint>(CLEAR_OVERRIDE_WEATHER);
                NativeFunction.CallByHash<uint>(SET_WEATHER_TYPE_OVERTIME_PERSIST, WeatherIds[index], WeatherTransitionSeconds);
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_K9] weather native failed (" + ex.Message + "); using RPH transition.");
                try { World.TransitionToWeather(WeatherEnums[index], WeatherTransitionSeconds); } catch { }
            }
            _s.LastWeather = WeatherIds[index];
            Save();
            K9Ui.Notify(K9Ui.Tone.Info, "Weather changing to " + WeatherNames[index] + ".");
        }

        internal static void SetTime(int hour, int minute)
        {
            hour = ((hour % 24) + 24) % 24;
            minute = ((minute % 60) + 60) % 60;
            try { SetClock(hour * 3600 + minute * 60); } catch (Exception ex) { Game.LogTrivial("[DELIB_K9] set time failed: " + ex.Message); }
            _carrySeconds = 0;
            _lastSetSecond = -1;
            RefreshCache();
        }

        internal static void SetFreeze(bool freeze)
        {
            _s.FreezeTime = freeze;
            Save();
            Apply();
        }

        internal static void SetDayPreset(int preset)
        {
            if (!ClockRules.IsValidPreset(ClockRules.DayPresets, preset)) return;
            _s.DayLengthPreset = preset;
            Save();
            Apply();
        }

        internal static void SetNightPreset(int preset)
        {
            if (!ClockRules.IsValidPreset(ClockRules.NightPresets, preset)) return;
            _s.NightLengthPreset = preset;
            Save();
            Apply();
        }

        private static bool WeShouldHoldClock()
        {
            return _s.FreezeTime || ClockRules.NeedsCustomClock(_s.DayLengthPreset, _s.NightLengthPreset);
        }

        private static void Apply()
        {
            try
            {
                if (WeShouldHoldClock())
                {
                    if (!World.IsTimeOfDayFrozen) World.IsTimeOfDayFrozen = true;
                    _weFroze = true;
                }
                else ReleaseClock();
            }
            catch { }
        }

        /// <summary>Game clock as seconds since midnight, read with the clock natives (seconds included).</summary>
        private static int ReadClock()
        {
            int h = NativeFunction.Natives.GET_CLOCK_HOURS<int>();
            int m = NativeFunction.Natives.GET_CLOCK_MINUTES<int>();
            int sec = NativeFunction.Natives.GET_CLOCK_SECONDS<int>();
            return ((h * 3600 + m * 60 + sec) % 86400 + 86400) % 86400;
        }

        /// <summary>SET_CLOCK_TIME with seconds, so slow custom rates still move the clock smoothly.</summary>
        private static void SetClock(int secondsOfDay)
        {
            secondsOfDay = ((secondsOfDay % 86400) + 86400) % 86400;
            NativeFunction.Natives.SET_CLOCK_TIME(secondsOfDay / 3600, (secondsOfDay / 60) % 60, secondsOfDay % 60);
        }

        private static void RefreshCache()
        {
            try
            {
                TimeSpan t = TimeSpan.FromSeconds(ReadClock());
                Hour = t.Hours;
                Minute = t.Minutes;
                ClockText = t.Hours.ToString("00") + ":" + t.Minutes.ToString("00");
                DateTime d = World.DateTime;
                DateText = d.ToString("MM/dd/yy");
            }
            catch { }
        }

        private static void Loop()
        {
            try { int ms = NativeFunction.CallByHash<int>(GET_MILLISECONDS_PER_GAME_MINUTE); if (ms >= 100 && ms <= 600000) GameDefaultMs = ms; } catch { }
            Apply();
            int last = Environment.TickCount;
            int lastAssert = last;
            while (_running)
            {
                try
                {
                    int now = Environment.TickCount;
                    int elapsed = unchecked(now - last);
                    last = now;
                    if (elapsed < 0 || elapsed > 5000) elapsed = 0;   // loading screens / hitches

                    if (WeShouldHoldClock())
                    {
                        // Re-assert our pause every second in case something else unpaused it.
                        if (unchecked(now - lastAssert) >= 1000) { lastAssert = now; Apply(); }

                        if (!_s.FreezeTime && !Game.IsPaused && elapsed > 0)
                        {
                            int curSecond = ReadClock();
                            // If someone else moved the clock since our last write, drop the fractional carry.
                            if (curSecond != _lastSetSecond) _carrySeconds = 0;
                            double next = ClockRules.Advance(curSecond + _carrySeconds, elapsed, _s.DayLengthPreset, _s.NightLengthPreset, GameDefaultMs);
                            int whole = (int)Math.Floor(next) % 86400;
                            _carrySeconds = next - Math.Floor(next);
                            if (whole != curSecond)
                            {
                                SetClock(whole);
                            }
                            _lastSetSecond = whole;
                        }
                    }
                    else if (_weFroze) ReleaseClock();

                    RefreshCache();
                }
                catch (Exception ex)
                {
                    Game.LogTrivial("[DELIB_K9] world tick failed: " + ex.Message);
                    GameFiber.Sleep(1000);
                }
                GameFiber.Sleep(100);
            }
        }
    }
}
