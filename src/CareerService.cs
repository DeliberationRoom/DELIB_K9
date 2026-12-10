using System;
using System.IO;
using DELIB_K9.Core;
using Rage;
using Rage.Native;

namespace DELIB_K9
{
    /// <summary>
    /// Owns the career dog: loads/saves plugins\LSPDFR\DELIB_K9\K9Career.json, counts the service record,
    /// awards XP with a level-up notification, and applies the level bonuses (bite: move speed only;
    /// sniff: faster sniff + higher real-narcotics detection, never false positives, never more range).
    /// No wear, fatigue or injury exists.
    /// </summary>
    internal static class CareerService
    {
        internal const string DataDir = @"plugins\LSPDFR\DELIB_K9";
        private const string CareerFile = DataDir + @"\K9Career.json";

        private static readonly object Lock = new object();
        private static K9Career _career = new K9Career();
        private static volatile bool _dirty;
        private static volatile bool _running;
        private static GameFiber _fiber;
        private static int _lastTreatTick = int.MinValue / 2;
        private static bool _treatUsed;

        /// <summary>Snapshot reference; fields are plain values, fine to read for display.</summary>
        internal static K9Career Current { get { return _career; } }
        internal static bool HasDog { get { return _career.Created; } }
        internal static string DisplayName { get { return _career.Created ? "K9 " + _career.Name : "DELIB K9"; } }
        internal static DogType CareerDogType { get { return _career.Specialty == Specialty.Sniff ? DogType.Drug : DogType.Bite; } }

        /// <summary>True when the dog on scene is the career dog (bonuses and the record apply only then).</summary>
        internal static bool CareerDogOut { get { return HasDog && K9Partner.IsCareerDog && K9Partner.IsEquippedCached; } }

        internal static int Level { get { return _career.Created ? _career.Level : 1; } }

        internal static void Start()
        {
            Load();
            lock (Lock)
            {
                if (_career.Created) { _career.Shifts++; _dirty = true; }
            }
            _running = true;
            Fibers.SafeAbort(ref _fiber);
            _fiber = GameFiber.StartNew(Loop, "DELIB_K9 career");
        }

        internal static void Stop()
        {
            _running = false;
            Fibers.SafeAbort(ref _fiber);
            Save();
        }

        internal static void Load()
        {
            try
            {
                if (!File.Exists(CareerFile)) { _career = new K9Career(); return; }
                string text = File.ReadAllText(CareerFile);
                _career = K9Career.FromJson(JsonLite.ParseObject(text));
                Game.LogTrivial("[DELIB_K9] career loaded: " + (_career.Created ? _career.Name + " L" + _career.Level : "no dog yet"));
            }
            catch (Exception ex)
            {
                // Keep the bad file for recovery instead of overwriting it with an empty career.
                Game.LogTrivial("[DELIB_K9] K9Career.json unreadable (" + ex.Message + "); backing it up and starting fresh.");
                try { File.Copy(CareerFile, CareerFile + ".bad-" + DateTime.Now.ToString("yyyyMMdd_HHmmss"), true); } catch { }
                _career = new K9Career();
            }
        }

        internal static void Save()
        {
            try
            {
                string json;
                lock (Lock) { json = JsonLite.Serialize(_career.ToJson()); _dirty = false; }
                WriteAtomic(CareerFile, json);
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_K9] career save failed: " + ex.Message);
            }
        }

        internal static void WriteAtomic(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, text);
            if (File.Exists(path))
            {
                try { File.Replace(tmp, path, null); return; } catch { File.Delete(path); }
            }
            File.Move(tmp, path);
        }

        /// <summary>Creates and locks the career dog. Only possible once.</summary>
        internal static bool Create(string name, string breed, Specialty specialty, out string error)
        {
            bool ok;
            lock (Lock) ok = _career.TryCreate(name, breed, specialty, DateTime.Now.ToString("yyyy-MM-dd HH:mm"), out error);
            if (ok)
            {
                Save();
                K9Ui.PlayFrontend("RANK_UP", "HUD_AWARDS");
                K9Ui.Notify(K9Ui.Tone.Good, _career.Name + " (" + _career.Breed + ", " + _career.Specialty + ") joined the K9 unit.");
            }
            return ok;
        }

        // ----- events from K9Partner (all called on game fibers) -----

        internal static void OnDeployed()
        {
            if (!HasDog) return;
            lock (Lock) { _career.Deployments++; _dirty = true; }
        }

        internal static void OnSniff()
        {
            if (!CareerDogOut) return;
            lock (Lock) { _career.Sniffs++; _dirty = true; }
        }

        internal static void OnFind()
        {
            if (!CareerDogOut) return;
            lock (Lock) _career.Finds++;
            Award(CareerRules.XpFind, "narcotics find");
        }

        internal static void OnTakedown()
        {
            if (!CareerDogOut) return;
            lock (Lock) _career.SuspectsBitten++;
            Award(CareerRules.XpTakedown, "takedown");
        }

        internal static void OnApprehension()
        {
            if (!CareerDogOut) return;
            lock (Lock) _career.Apprehensions++;
            Award(CareerRules.XpApprehension, "apprehension");
        }

        /// <summary>Called when a track succeeds (Track itself is still a stub in K9Api).</summary>
        internal static void OnTrack()
        {
            if (!CareerDogOut) return;
            lock (Lock) _career.Tracks++;
            Award(CareerRules.XpTrack, "track");
        }

        private static void Award(int xp, string why)
        {
            int newLevel;
            lock (Lock) { newLevel = _career.AddXp(xp); _dirty = true; }
            Game.LogTrivial("[DELIB_K9] career +" + xp + " XP (" + why + "), total " + _career.Xp);
            if (newLevel > 0)
            {
                K9Ui.PlayFrontend("RANK_UP", "HUD_AWARDS");
                K9Ui.Notify(K9Ui.Tone.Good, "~y~LEVEL UP!~s~ " + _career.Name + " reached level " + newLevel + ". " + BonusText());
            }
            Save();
        }

        internal static string BonusText()
        {
            int level = Level;
            if (_career.Specialty == Specialty.Sniff)
                return "Detection " + (int)Math.Round(CareerRules.DetectionChance(level) * 100) + "%, sniffs " +
                       (int)Math.Round((1 - CareerRules.SniffTimeFactor(level)) * 100) + "% faster.";
            return "Speed +" + (int)Math.Round((CareerRules.MoveRate(level) - 1f) * 100) + "%.";
        }

        /// <summary>Treat from the tablet: small XP and bond, needs the career dog out and nearby (15 m).</summary>
        internal static bool GiveTreat(out string message)
        {
            message = null;
            if (!HasDog) { message = "Create your K9 first."; return false; }
            if (!CareerDogOut) { message = "Deploy " + _career.Name + " first."; return false; }
            int wait = TreatSecondsLeft();
            if (wait > 0) { message = _career.Name + " just had one. " + wait + "s"; return false; }
            Ped dog = K9Partner.Partner;
            Ped player = Game.LocalPlayer.Character;
            if (dog == null || !SafePed.Alive(player) || dog.DistanceTo(player) > 15f) { message = "Get closer to " + _career.Name + "."; return false; }
            _lastTreatTick = Environment.TickCount;
            _treatUsed = true;
            int newLevel;
            lock (Lock)
            {
                _career.Treats++;
                _career.AddBond(CareerRules.BondPerTreat);
                newLevel = _career.AddXp(CareerRules.XpTreat);
                _dirty = true;
            }
            K9Ui.PlayFrontend("PICK_UP", "HUD_FRONTEND_DEFAULT_SOUNDSET");
            message = "Good dog! +" + CareerRules.XpTreat + " XP, bond " + _career.Bond;
            K9Ui.Notify(K9Ui.Tone.Good, message);
            if (newLevel > 0)
            {
                K9Ui.PlayFrontend("RANK_UP", "HUD_AWARDS");
                K9Ui.Notify(K9Ui.Tone.Good, "~y~LEVEL UP!~s~ " + _career.Name + " reached level " + newLevel + ". " + BonusText());
            }
            Save();
            return true;
        }

        internal static int TreatSecondsLeft()
        {
            if (!_treatUsed) return 0;
            int elapsed = unchecked(Environment.TickCount - _lastTreatTick) / 1000;
            int left = CareerRules.TreatCooldownSeconds - elapsed;
            return left > 0 ? left : 0;
        }

        // ----- level bonuses -----

        internal static double SniffTimeFactor { get { return CareerDogOut ? CareerRules.SniffTimeFactor(Level) : 1.0; } }

        /// <summary>Per-frame: bite career dog gets its level move-rate (speed only). Also counts deployed time and autosaves.</summary>
        private static void Loop()
        {
            int lastSecond = Environment.TickCount;
            int lastSave = Environment.TickCount;
            while (_running)
            {
                try
                {
                    if (CareerDogOut && _career.Specialty == Specialty.Bite)
                    {
                        float rate = CareerRules.MoveRate(Level);
                        if (rate > 1.001f)
                        {
                            Ped dog = K9Partner.Partner;
                            if (dog != null) NativeFunction.Natives.SET_PED_MOVE_RATE_OVERRIDE(dog, rate);
                        }
                    }
                    int now = Environment.TickCount;
                    if (unchecked(now - lastSecond) >= 1000)
                    {
                        int secs = unchecked(now - lastSecond) / 1000;
                        lastSecond += secs * 1000;
                        if (CareerDogOut && !Game.IsPaused)
                            lock (Lock) { _career.SecondsOnDuty += secs; _dirty = true; }
                    }
                    if (_dirty && unchecked(now - lastSave) >= 60000)
                    {
                        lastSave = now;
                        Save();
                    }
                }
                catch (Exception ex)
                {
                    Game.LogTrivial("[DELIB_K9] career tick failed: " + ex.Message);
                    GameFiber.Sleep(1000);
                }
                GameFiber.Yield();
            }
        }
    }
}
