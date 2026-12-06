using System;
using System.Windows.Forms;
using Rage;

namespace DELIB_K9
{
    internal static class Config
    {
        private const string IniPath = @"plugins\LSPDFR\DELIB_K9.ini";

        internal static Keys MenuKey = Keys.End;
        internal static Keys FollowKey = Keys.None;
        internal static Keys StayKey = Keys.None;
        internal static Keys TargetPedKey = Keys.None;
        internal static Keys TargetVehicleKey = Keys.None;
        internal static Keys BiteKey = Keys.None;
        internal static Keys ReleaseKey = Keys.None;
        internal static Keys RemoveKey = Keys.None;
        internal static string DrugIndicator = "Sit";

        internal static void Load()
        {
            try
            {
                var ini = new InitializationFile(IniPath);
                if (!ini.Exists()) ini.Create();

                MenuKey = ReadKey(ini, "General", "MenuKey", Keys.End);
                FollowKey = ReadKey(ini, "Keybinds", "Follow", Keys.None);
                StayKey = ReadKey(ini, "Keybinds", "Stay", Keys.None);
                TargetPedKey = ReadKey(ini, "Keybinds", "TargetPed", Keys.None);
                TargetVehicleKey = ReadKey(ini, "Keybinds", "TargetVehicle", Keys.None);
                BiteKey = ReadKey(ini, "Keybinds", "Bite", Keys.None);
                ReleaseKey = ReadKey(ini, "Keybinds", "Release", Keys.None);
                RemoveKey = ReadKey(ini, "Keybinds", "Remove", Keys.None);

                if (!ini.DoesKeyExist("DrugSearch", "Indicator")) ini.Write("DrugSearch", "Indicator", "Sit");
                string indicator = ini.ReadString("DrugSearch", "Indicator", "Sit");
                if (!indicator.Equals("Sit", StringComparison.OrdinalIgnoreCase) &&
                    !indicator.Equals("Bark", StringComparison.OrdinalIgnoreCase) &&
                    !indicator.Equals("Notification", StringComparison.OrdinalIgnoreCase))
                    indicator = "Sit";
                DrugIndicator = indicator;
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_K9] Failed to read config: " + ex);
            }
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

        private static Keys ReadKey(InitializationFile ini, string section, string key, Keys fallback)
        {
            if (!ini.DoesKeyExist(section, key)) ini.Write(section, key, fallback == Keys.None ? "None" : fallback.ToString());
            string value = ini.ReadString(section, key, fallback.ToString());
            Keys parsed;
            if (string.Equals(value, "None", StringComparison.OrdinalIgnoreCase)) return Keys.None;
            return Enum.TryParse(value, true, out parsed) ? parsed : fallback;
        }
    }
}
