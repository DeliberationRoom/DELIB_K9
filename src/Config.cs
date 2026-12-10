using System;
using System.Globalization;
using System.Windows.Forms;
using Rage;

namespace DELIB_K9
{
    internal static class Config
    {
        private const string IniPath = @"plugins\LSPDFR\DELIB_K9.ini";

        // Letters, numbers (top row or numpad digits) or F13-F24, plus End (Hanson's explicit exception for the menu).
        internal const Keys DefaultMenuKey = Keys.End;

        internal static Keys MenuKey = DefaultMenuKey;
        // [Tablet] F18 opens/closes the tablet (F13-F24 are Stream Deck keys).
        internal static Keys TabletKey = Keys.F18;
        internal static string TabletOfficerLine = "Ofc. H. Gardner, Patrol Division";
        internal static Keys FollowKey = Keys.None;
        internal static Keys StayKey = Keys.None;
        internal static Keys TargetPedKey = Keys.None;
        internal static Keys TargetVehicleKey = Keys.None;
        internal static Keys BiteKey = Keys.None;
        internal static Keys ReleaseKey = Keys.None;
        internal static Keys RemoveKey = Keys.None;
        internal static string DrugIndicator = "Sit";

        // [Sniff]
        internal static int FalseAlertPercent = 3;
        internal static bool DetectWeapons = true;
        internal static bool AllowBiteDog = true;
        internal static float MaxDogDistance = 30f;
        internal static int AlertSitSeconds = 6;

        // [Blip] police/friendly blue (HUD colour 3) and Chop dog sprite (442).
        // [Send] slow-motion bite picker, hold and Recall
        internal static Keys SendPickKey = Keys.T;
        internal static Keys RecallKey = Keys.None;
        internal static float SendTimeScale = 0.3f;
        internal static float MaxSendRange = 80f;
        internal static int SendMinSuspectHealth = 125;   // the hold never lets the suspect drop below this (dead at 100)
        internal static float HandoffRange = 15f;         // player within this of a held suspect => hand off to PR
        internal static bool KillProtection = true;       // invincible + melee proofs + health clamp; a Send must not kill

        internal static int BlipColor = 3;
        internal static int BlipSprite = 442;
        internal static float BlipScale = 0.7f;

        internal static void Load()
        {
            try
            {
                var ini = new InitializationFile(IniPath);
                if (!ini.Exists()) ini.Create();

                MenuKey = ReadKey(ini, "General", "MenuKey", DefaultMenuKey, DefaultMenuKey);
                TabletKey = ReadKey(ini, "Tablet", "TabletKey", Keys.F18, Keys.F18);
                if (!ini.DoesKeyExist("Tablet", "OfficerLine")) ini.Write("Tablet", "OfficerLine", TabletOfficerLine);
                TabletOfficerLine = ini.ReadString("Tablet", "OfficerLine", TabletOfficerLine);
                FollowKey = ReadKey(ini, "Keybinds", "Follow", Keys.None, Keys.None);
                StayKey = ReadKey(ini, "Keybinds", "Stay", Keys.None, Keys.None);
                TargetPedKey = ReadKey(ini, "Keybinds", "TargetPed", Keys.None, Keys.None);
                TargetVehicleKey = ReadKey(ini, "Keybinds", "TargetVehicle", Keys.None, Keys.None);
                BiteKey = ReadKey(ini, "Keybinds", "Bite", Keys.None, Keys.None);
                ReleaseKey = ReadKey(ini, "Keybinds", "Release", Keys.None, Keys.None);
                RemoveKey = ReadKey(ini, "Keybinds", "Remove", Keys.None, Keys.None);

                if (!ini.DoesKeyExist("DrugSearch", "Indicator")) ini.Write("DrugSearch", "Indicator", "Sit");
                string indicator = ini.ReadString("DrugSearch", "Indicator", "Sit");
                if (!indicator.Equals("Sit", StringComparison.OrdinalIgnoreCase) &&
                    !indicator.Equals("Bark", StringComparison.OrdinalIgnoreCase) &&
                    !indicator.Equals("Notification", StringComparison.OrdinalIgnoreCase))
                    indicator = "Sit";
                DrugIndicator = indicator;

                FalseAlertPercent = (int)ReadNumber(ini, "Sniff", "FalseAlertPercent", 3f, 0f, 50f);
                DetectWeapons = ReadBool(ini, "Sniff", "DetectWeapons", true);
                AllowBiteDog = ReadBool(ini, "Sniff", "AllowBiteDog", true);
                MaxDogDistance = ReadNumber(ini, "Sniff", "MaxDogDistance", 30f, 5f, 100f);
                AlertSitSeconds = (int)ReadNumber(ini, "Sniff", "AlertSitSeconds", 6f, 0f, 60f);

                // Sniff is drug-dog only. AllowBiteDog is still read so Hanson's INI is not rewritten, but it is not honored.
                if (AllowBiteDog)
                    Game.LogTrivial("[DELIB_K9] AllowBiteDog is true in the INI but sniff is drug-dog only; the setting is ignored.");
                // Same for DetectWeapons: the drug dog alerts on narcotics only, never weapons or other contraband.
                if (DetectWeapons)
                    Game.LogTrivial("[DELIB_K9] DetectWeapons is true in the INI but the drug dog alerts on narcotics only; the setting is ignored.");

                SendPickKey = ReadKey(ini, "Send", "SendPickKey", Keys.T, Keys.T);
                RecallKey = ReadKey(ini, "Send", "RecallKey", Keys.None, Keys.None);
                SendTimeScale = ReadNumber(ini, "Send", "TimeScale", 0.3f, 0.05f, 0.9f);
                MaxSendRange = ReadNumber(ini, "Send", "MaxSendRange", 80f, 10f, 200f);
                SendMinSuspectHealth = (int)ReadNumber(ini, "Send", "MinSuspectHealth", 125f, 101f, 199f);
                HandoffRange = ReadNumber(ini, "Send", "HandoffRange", 15f, 5f, 50f);
                KillProtection = ReadBool(ini, "Send", "KillProtection", true);

                BlipColor = (int)ReadNumber(ini, "Blip", "BlipColor", 3f, 0f, 85f);
                BlipSprite = (int)ReadNumber(ini, "Blip", "BlipSprite", 442f, 1f, 826f);
                BlipScale = ReadNumber(ini, "Blip", "BlipScale", 0.7f, 0.4f, 1.5f);
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_K9] Failed to read config: " + ex);
            }
        }

        /// <summary>Letters A-Z, digits 0-9 (top row or numpad), F13-F24, and End. Keys.None means unbound. Other OEM/symbol keys are rejected.</summary>
        internal static bool IsAllowedKey(Keys key)
        {
            if (key == Keys.None) return true;
            if (key == Keys.End) return true; // explicit exception: K9 menu key
            if (key >= Keys.A && key <= Keys.Z) return true;
            if (key >= Keys.D0 && key <= Keys.D9) return true;
            if (key >= Keys.NumPad0 && key <= Keys.NumPad9) return true;
            if (key >= Keys.F13 && key <= Keys.F24) return true;
            return false;
        }

        internal static void SaveKey(string command, Keys key)
        {
            try
            {
                var ini = new InitializationFile(IniPath);
                ini.Write("Keybinds", command, key == Keys.None ? "None" : key.ToString());
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_K9] Failed to save keybind: " + ex);
            }
        }

        internal static void SaveIndicator(string indicator)
        {
            try
            {
                var ini = new InitializationFile(IniPath);
                ini.Write("DrugSearch", "Indicator", indicator);
                DrugIndicator = indicator;
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_K9] Failed to save indicator: " + ex);
            }
        }

        private static Keys ReadKey(InitializationFile ini, string section, string key, Keys fallback, Keys ruleFallback)
        {
            if (!ini.DoesKeyExist(section, key)) ini.Write(section, key, fallback == Keys.None ? "None" : fallback.ToString());
            string value = ini.ReadString(section, key, fallback.ToString());
            if (string.Equals(value, "None", StringComparison.OrdinalIgnoreCase)) return Keys.None;
            Keys parsed;
            if (!Enum.TryParse(value, true, out parsed)) return fallback;
            if (!IsAllowedKey(parsed))
            {
                // Rebind keys that break the letters/numbers/F13-F24/End rule, and say so in the log.
                ini.Write(section, key, ruleFallback == Keys.None ? "None" : ruleFallback.ToString());
                Game.LogTrivial("[DELIB_K9] " + section + "/" + key + "=" + parsed +
                    " is not a letter, number, End or F13-F24 key; changed to " + ruleFallback + ".");
                return ruleFallback;
            }
            return parsed;
        }

        private static float ReadNumber(InitializationFile ini, string section, string key, float fallback, float min, float max)
        {
            if (!ini.DoesKeyExist(section, key)) ini.Write(section, key, fallback.ToString(CultureInfo.InvariantCulture));
            float value;
            if (!float.TryParse(ini.ReadString(section, key, fallback.ToString(CultureInfo.InvariantCulture)),
                NumberStyles.Float, CultureInfo.InvariantCulture, out value)) value = fallback;
            return Math.Max(min, Math.Min(max, value));
        }

        private static bool ReadBool(InitializationFile ini, string section, string key, bool fallback)
        {
            if (!ini.DoesKeyExist(section, key)) ini.Write(section, key, fallback ? "true" : "false");
            bool value;
            return bool.TryParse(ini.ReadString(section, key, fallback ? "true" : "false"), out value) ? value : fallback;
        }
    }
}