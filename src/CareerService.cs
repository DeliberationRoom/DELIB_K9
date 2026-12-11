using System;
using System.Collections.Generic;
using System.IO;
using DELIB_K9.Core;
using Rage;
using Rage.Native;

namespace DELIB_K9
{
    /// <summary>
    /// Owns the career dog: loads/saves <game>\plugins\LSPDFR\DELIB_K9\K9Career.json (absolute path next to the plugin DLL),
    /// counts the service record, awards XP with a level-up notification, and applies the level bonuses (bite: move speed only;
    /// sniff: faster sniff + higher real-narcotics detection, never false positives, never more range).
    /// Saving: every change is written within ~2 s (create / XP / treat save at once), plus on off-duty, LSPDFR Finally,
    /// plugin unload and game exit. Writes are atomic and keep the previous file as K9Career.json.bak.
    /// No wear, fatigue or injury exists.
    /// </summary>
    internal static class CareerService
    {
        /// <summary>Absolute data folder (plugins\LSPDFR\DELIB_K9 next to DELIB_K9.dll).</summary>
        internal static readonly string DataDir = ResolveDir();
        private static readonly string CareerFile = Path.Combine(DataDir, CareerStore.FileName);

        private const int DebounceMs = 2000;

        private static readonly object Lock = new object();
        private static readonly object SaveLock = new object();
        private static K9Career _career = new K9Career();
        private static volatile bool _dirty;
        private static volatile bool _running;
        private static volatile bool _loaded;
        private static int _dirtySince;
        private static GameFiber _fiber;
        private static int _lastTreatTick = int.MinValue / 2;
        private static bool _treatUsed;
        private static bool _exitHooked;

        private static string ResolveDir()
        {
            string asm = null;
            try { asm = typeof(CareerService).Assembly.Location; } catch { }
            string baseDir = null;
            try { baseDir = AppDomain.CurrentDomain.BaseDirectory; } catch { }
            string cwd = null;
            try { cwd = Directory.GetCurrentDirectory(); } catch { }
            return CareerStore.ResolveDataDir(asm, baseDir, cwd);
        }

        /// <summary>Snapshot reference; fields are plain values, fine to read for display.</summary>
        internal static K9Career Current { get { return _career; } }
        internal static bool HasDog { get { return _career.Created; } }
        internal static string DisplayName { get { return _career.Created ? "K9 " + _career.Name : "DELIB K9"; } }
        internal static DogType CareerDogType { get { return _career.Specialty == Specialty.Sniff ? DogType.Drug : DogType.Bite; } }

        /// <summary>True when the dog on scene is the career dog (bonuses and the record apply only then).</summary>
        internal static bool CareerDogOut { get { return HasDog && K9Partner.IsCareerDog && K9Partner.IsEquippedCached; } }

        internal static int Level { get { return _career.Created ? _career.Level : 1; } }

        private static void MarkDirty()
        {
            if (!_dirty) _dirtySince = Environment.TickCount;
            _dirty = true;
        }

        /// <summary>Called on Initialize and InitializeAgain (every on-duty). Always reloads from disk.</summary>
        internal static void Start()
        {
            HookExit();
            Load();
            lock (Lock)
            {
                if (_career.Created) { _career.Shifts++; MarkDirty(); }
            }
            _running = true;
            Fibers.SafeAbort(ref _fiber);
            _fiber = GameFiber.StartNew(Loop, "DELIB_K9 career");
        }

        /// <summary>Off duty / unload: save (only if a career was loaded, so an empty default never overwrites the file).</summary>
        internal static void Stop()
        {
            _running = false;
            Fibers.SafeAbort(ref _fiber);
            Save("duty end / unload");
        }

        private static void HookExit()
        {
            if (_exitHooked) return;
            _exitHooked = true;
            try
            {
                AppDomain.CurrentDomain.ProcessExit += delegate { try { Save("game exit"); } catch { } };
                AppDomain.CurrentDomain.DomainUnload += delegate { try { Save("plugin unload"); } catch { } };
            }
            catch { }
        }

        private static List<string> LegacyFiles()
        {
            var list = new List<string>();
            // Old builds used a path relative to the working directory.
            try { list.Add(Path.GetFullPath(Path.Combine(CareerStore.RelativeDataDir, CareerStore.FileName))); } catch { }
            try { list.Add(Path.GetFullPath(Path.Combine(Path.Combine(Environment.CurrentDirectory, CareerStore.RelativeDataDir), CareerStore.FileName))); } catch { }
            try
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string vs = CareerStore.VirtualStorePath(CareerFile, local);
                if (vs != null) { list.Add(vs); list.Add(vs + ".bak"); }
            }
            catch { }
            return list;
        }

        internal static void Load()
        {
            try
            {
                CareerLoadResult r = CareerStore.Load(DataDir, LegacyFiles());
                lock (Lock) { _career = r.Career; _dirty = false; }
                _loaded = true;
                foreach (string n in r.Notes) Game.LogTrivial("[DELIB_K9] career: " + n);
                string who = r.Career.Created ? r.Career.Name + " L" + r.Career.Level + " XP " + r.Career.Xp + " bond " + r.Career.Bond : "no dog yet";
                Game.LogTrivial("[DELIB_K9] career loaded: " + who + " from " + (r.Source ?? Path.Combine(DataDir, CareerStore.FileName)) +
                                (r.FromBackup ? " (backup)" : "") + (r.Migrated ? " (migrated)" : ""));
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_K9] career load failed (" + ex.Message + "); keeping the in-memory career, saving disabled until a load succeeds.");
            }
        }

        internal static void Save() { Save("change"); }

        internal static void Save(string why)
        {
            if (!_loaded) return;   // never write before the career has been read from disk
            lock (SaveLock)
            {
                try
                {
                    string json;
                    lock (Lock) { json = JsonLite.Serialize(_career.ToJson()); }
                    bool created;
                    lock (Lock) created = _career.Created;
                    if (!created && CareerStore.FileHasCreatedDog(CareerFile))
                    {
                        Game.LogTrivial("[DELIB_K9] career save skipped (" + why + "): refusing to overwrite a saved dog with an empty career at " + CareerFile);
                        lock (Lock) _dirty = false;
                        return;
                    }
                    CareerStore.Write(CareerFile, json, true);
                    lock (Lock) _dirty = false;
                }
                catch (Exception ex)
                {
                    Game.LogTrivial("[DELIB_K9] career save failed (" + why + ") at " + CareerFile + ": " + ex.Message);
                }
            }
        }

        internal static void WriteAtomic(string path, string text)
        {
            CareerStore.Write(path, text, false);
        }

        /// <summary>Creates and locks the career dog. Only possible once.</summary>
        internal static bool Create(string name, string breed, Specialty specialty, out string error)
        {
            bool ok;
            lock (Lock) ok = _career.TryCreate(name, breed, specialty, DateTime.Now.ToString("yyyy-MM-dd HH:mm"), out error);
            if (ok)
            {
                Save("created");
                Game.LogTrivial("[DELIB_K9] career created: " + _career.Name + " (" + _career.Breed + ", " + _career.Specialty + "), saved to " + CareerFile);
                K9Ui.PlayFrontend("RANK_UP", "HUD_AWARDS");
                K9Ui.Notify(K9Ui.Tone.Good, _career.Name + " (" + _career.Breed + ", " + _career.Specialty + ") joined the K9 unit.");
            }
            return ok;
        }

        // ----- events from K9Partner (all called on game fibers) -----

        internal static void OnDeployed()
        {
            if (!HasDog) return;
            lock (Lock) { _career.Deployments++; MarkDirty(); }
        }

        internal static void OnSniff()
        {
            if (!CareerDogOut) return;
            lock (Lock) { _career.Sniffs++; MarkDirty(); }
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
            lock (Lock) { newLevel = _career.AddXp(xp); MarkDirty(); }
            Game.LogTrivial("[DELIB_K9] career +" + xp + " XP (" + why + "), total " + _career.Xp);
            if (newLevel > 0)
            {
                K9Ui.PlayFrontend("RANK_UP", "HUD_AWARDS");
                K9Ui.Notify(K9Ui.Tone.Good, "~y~LEVEL UP!~s~ " + _career.Name + " reached level " + newLevel + ". " + BonusText());
            }
            Save("xp");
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
                MarkDirty();
            }
            K9Ui.PlayFrontend("PICK_UP", "HUD_FRONTEND_DEFAULT_SOUNDSET");
            message = "Good dog! +" + CareerRules.XpTreat + " XP, bond " + _career.Bond;
            K9Ui.Notify(K9Ui.Tone.Good, message);
            if (newLevel > 0)
            {
                K9Ui.PlayFrontend("RANK_UP", "HUD_AWARDS");
                K9Ui.Notify(K9Ui.Tone.Good, "~y~LEVEL UP!~s~ " + _career.Name + " reached level " + newLevel + ". " + BonusText());
            }
            Save("treat");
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

        /// <summary>Per-frame: bite career dog gets its level move-rate (speed only). Also counts deployed time and saves changes within ~2 s.</summary>
        private static void Loop()
        {
            int lastSecond = Environment.TickCount;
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
                            lock (Lock) { _career.SecondsOnDuty += secs; MarkDirty(); }
                    }
                    if (_dirty && unchecked(now - _dirtySince) >= DebounceMs)
                        Save("autosave");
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
