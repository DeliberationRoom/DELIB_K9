using System;
using System.Collections.Generic;
using System.Text;

namespace DELIB_K9.Core
{
    public enum Specialty { Bite, Sniff }

    public sealed class BreedInfo
    {
        public readonly string Name;
        public readonly string Model;
        public BreedInfo(string name, string model) { Name = name; Model = model; }
    }

    /// <summary>All the numbers behind the K9 career. Pure math, no game calls, so it is unit-tested.</summary>
    public static class CareerRules
    {
        public const int MaxLevel = 20;
        public const int MaxNameLength = 16;

        // XP awards. XP only comes from real work (finds, takedowns, tracks) plus small treat XP.
        public const int XpFind = 100;
        public const int XpTakedown = 150;
        public const int XpApprehension = 50;   // bonus when a held suspect ends up arrested / handed over
        public const int XpTrack = 120;
        public const int XpTreat = 5;
        public const int BondPerTreat = 3;
        public const int TreatCooldownSeconds = 90;

        /// <summary>
        /// Breeds offered at creation. GTA V has no Belgian Malinois model; it uses the shepherd model.
        /// </summary>
        public static readonly BreedInfo[] Breeds =
        {
            new BreedInfo("German Shepherd", "a_c_shepherd"),
            new BreedInfo("Belgian Malinois", "a_c_shepherd"),
            new BreedInfo("Labrador Retriever", "a_c_retriever"),
            new BreedInfo("Golden Retriever", "a_c_retriever"),
            new BreedInfo("Rottweiler", "a_c_rottweiler"),
            new BreedInfo("Husky", "a_c_husky"),
        };

        public static string ModelForBreed(string breed)
        {
            foreach (BreedInfo b in Breeds)
                if (string.Equals(b.Name, breed, StringComparison.OrdinalIgnoreCase)) return b.Model;
            return "a_c_shepherd";
        }

        public static bool IsKnownBreed(string breed)
        {
            foreach (BreedInfo b in Breeds)
                if (string.Equals(b.Name, breed, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>XP needed to go from <paramref name="level"/> to level+1.</summary>
        public static int XpForNextLevel(int level)
        {
            if (level >= MaxLevel) return 0;
            if (level < 1) level = 1;
            return 300 + 150 * (level - 1);
        }

        /// <summary>Total XP at which <paramref name="level"/> starts (level 1 = 0).</summary>
        public static int XpAtLevelStart(int level)
        {
            if (level <= 1) return 0;
            if (level > MaxLevel) level = MaxLevel;
            int total = 0;
            for (int l = 1; l < level; l++) total += XpForNextLevel(l);
            return total;
        }

        public static int LevelForXp(long xp)
        {
            int level = 1;
            while (level < MaxLevel && xp >= XpAtLevelStart(level + 1)) level++;
            return level;
        }

        /// <summary>0 at level 1, 1 at max level.</summary>
        public static double LevelFraction(int level)
        {
            if (level <= 1) return 0;
            if (level >= MaxLevel) return 1;
            return (level - 1) / (double)(MaxLevel - 1);
        }

        /// <summary>
        /// Sniff dog: chance (0..1) that a sniff detects narcotics that ARE really there. 75% at level 1, 100% at max.
        /// There is never a false positive (no narcotics = no alert, at every level) and range never changes.
        /// </summary>
        public static double DetectionChance(int level)
        {
            return 0.75 + 0.25 * LevelFraction(level);
        }

        /// <summary>Sniff dog: multiplier on sniff animation time. 1.0 at level 1, 0.6 at max (faster).</summary>
        public static double SniffTimeFactor(int level)
        {
            return 1.0 - 0.4 * LevelFraction(level);
        }

        /// <summary>
        /// Bite dog: move-rate override (walk/run/sprint speed only). 1.0 at level 1, 1.15 at max.
        /// Bite effectiveness / hold strength is never changed by level.
        /// </summary>
        public static float MoveRate(int level)
        {
            return (float)(1.0 + 0.15 * LevelFraction(level));
        }

        /// <summary>Should a sniff alert? Only when contraband is really present AND the roll (0..1) is under the chance.</summary>
        public static bool SniffAlerts(bool contrabandPresent, int level, double roll01)
        {
            if (!contrabandPresent) return false;
            return roll01 < DetectionChance(level);
        }

        public static int Clamp100(double v)
        {
            if (v < 0) return 0;
            if (v > 100) return 100;
            return (int)Math.Round(v);
        }

        /// <summary>The five 0-100 bars on the profile card.</summary>
        public static List<KeyValuePair<string, int>> Stats(Specialty specialty, int level, int bond, int tracks)
        {
            double lf = LevelFraction(level);
            var stats = new List<KeyValuePair<string, int>>();
            bool sniff = specialty == Specialty.Sniff;
            stats.Add(new KeyValuePair<string, int>("Sniffing", Clamp100(sniff ? 75 + 25 * lf : 0)));
            stats.Add(new KeyValuePair<string, int>("Takedowns", Clamp100(sniff ? 0 : 50 + 50 * lf)));
            stats.Add(new KeyValuePair<string, int>("Speed", Clamp100(sniff ? 70 : 70 + 30 * lf)));
            stats.Add(new KeyValuePair<string, int>("Obedience", Clamp100(40 + 0.6 * bond)));
            stats.Add(new KeyValuePair<string, int>("Tracking", Clamp100(30 + 5 * tracks)));
            return stats;
        }

        /// <summary>Letters, spaces, hyphen and apostrophe; trimmed, collapsed, max 16 chars. Empty if nothing valid.</summary>
        public static string SanitizeName(string raw)
        {
            if (raw == null) return "";
            var sb = new StringBuilder();
            bool lastSpace = true;
            foreach (char c in raw.Trim())
            {
                if (char.IsLetter(c) || c == '-' || c == '\'')
                {
                    sb.Append(c);
                    lastSpace = false;
                }
                else if (c == ' ' && !lastSpace)
                {
                    sb.Append(' ');
                    lastSpace = true;
                }
                if (sb.Length >= MaxNameLength) break;
            }
            string s = sb.ToString().Trim();
            if (s.Length > 0) s = char.ToUpperInvariant(s[0]) + s.Substring(1);
            return s;
        }

        public static string FormatDuration(long seconds)
        {
            if (seconds < 0) seconds = 0;
            long h = seconds / 3600, m = (seconds % 3600) / 60;
            return h > 0 ? h + "h " + m.ToString("00") + "m" : m + "m";
        }
    }
}
