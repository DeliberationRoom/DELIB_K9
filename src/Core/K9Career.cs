using System;
using System.Collections.Generic;

namespace DELIB_K9.Core
{
    /// <summary>The career dog: identity (locked once created), XP/level, bond and service record. Pure data.</summary>
    public sealed class K9Career
    {
        public const int FileVersion = 1;

        public bool Created;
        public string Name = "";
        public string Breed = "";
        public Specialty Specialty = Specialty.Bite;
        public string CreatedRealTime = "";

        public long Xp;
        public int Bond;            // 0-100

        // Service record
        public int Sniffs;
        public int Finds;
        public int SuspectsBitten;
        public int Apprehensions;
        public int Shifts;
        public int Deployments;
        public int Treats;
        public long SecondsOnDuty;
        public int Tracks;

        public int Level { get { return CareerRules.LevelForXp(Xp); } }

        /// <summary>Creates and LOCKS the identity. Returns false (and changes nothing) if already created or invalid.</summary>
        public bool TryCreate(string name, string breed, Specialty specialty, string realTime, out string error)
        {
            error = null;
            if (Created) { error = "This K9's name, breed and specialty are locked."; return false; }
            string clean = CareerRules.SanitizeName(name);
            if (clean.Length < 2) { error = "Pick a name (2-16 letters)."; return false; }
            if (!CareerRules.IsKnownBreed(breed)) { error = "Pick a breed."; return false; }
            Name = clean;
            Breed = breed;
            Specialty = specialty;
            CreatedRealTime = realTime ?? "";
            Created = true;
            return true;
        }

        /// <summary>Adds XP. Returns the new level if this crossed a level boundary, otherwise 0.</summary>
        public int AddXp(int amount)
        {
            if (!Created || amount <= 0) return 0;
            int before = Level;
            Xp += amount;
            long cap = CareerRules.XpAtLevelStart(CareerRules.MaxLevel);
            if (Xp > cap) Xp = cap;
            int after = Level;
            return after > before ? after : 0;
        }

        public void AddBond(int amount)
        {
            Bond = Math.Max(0, Math.Min(100, Bond + amount));
        }

        /// <summary>XP into the current level and the size of that level (0/0 at max).</summary>
        public void LevelProgress(out int into, out int size)
        {
            int level = Level;
            size = CareerRules.XpForNextLevel(level);
            into = size == 0 ? 0 : (int)(Xp - CareerRules.XpAtLevelStart(level));
        }

        public Dictionary<string, object> ToJson()
        {
            var record = new Dictionary<string, object>
            {
                { "sniffs", Sniffs }, { "finds", Finds }, { "suspectsBitten", SuspectsBitten },
                { "apprehensions", Apprehensions }, { "shifts", Shifts }, { "deployments", Deployments },
                { "treats", Treats }, { "secondsOnDuty", SecondsOnDuty }, { "tracks", Tracks },
            };
            return new Dictionary<string, object>
            {
                { "version", FileVersion },
                { "created", Created },
                { "name", Name },
                { "breed", Breed },
                { "specialty", Specialty.ToString() },
                { "createdRealTime", CreatedRealTime },
                { "xp", Xp },
                { "bond", Bond },
                { "serviceRecord", record },
            };
        }

        public static K9Career FromJson(Dictionary<string, object> d)
        {
            var c = new K9Career();
            if (d == null) return c;
            c.Name = CareerRules.SanitizeName(JsonLite.GetString(d, "name", ""));
            c.Breed = JsonLite.GetString(d, "breed", "");
            Specialty sp;
            c.Specialty = Enum.TryParse(JsonLite.GetString(d, "specialty", "Bite"), true, out sp) ? sp : Specialty.Bite;
            c.CreatedRealTime = JsonLite.GetString(d, "createdRealTime", "");
            c.Created = JsonLite.GetBool(d, "created", false) && c.Name.Length >= 2 && CareerRules.IsKnownBreed(c.Breed);
            c.Xp = Math.Max(0, Math.Min(JsonLite.GetLong(d, "xp", 0), CareerRules.XpAtLevelStart(CareerRules.MaxLevel)));
            c.Bond = Math.Max(0, Math.Min(100, JsonLite.GetInt(d, "bond", 0)));
            var r = JsonLite.GetObject(d, "serviceRecord");
            c.Sniffs = JsonLite.GetInt(r, "sniffs", 0);
            c.Finds = JsonLite.GetInt(r, "finds", 0);
            c.SuspectsBitten = JsonLite.GetInt(r, "suspectsBitten", 0);
            c.Apprehensions = JsonLite.GetInt(r, "apprehensions", 0);
            c.Shifts = JsonLite.GetInt(r, "shifts", 0);
            c.Deployments = JsonLite.GetInt(r, "deployments", 0);
            c.Treats = JsonLite.GetInt(r, "treats", 0);
            c.SecondsOnDuty = JsonLite.GetLong(r, "secondsOnDuty", 0);
            c.Tracks = JsonLite.GetInt(r, "tracks", 0);
            return c;
        }
    }
}
