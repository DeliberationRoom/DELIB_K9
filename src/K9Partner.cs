using System;
using System.Collections.Generic;
using System.Drawing;
using LSPD_First_Response.Mod.API;
using Rage;
using Rage.Attributes;
using Rage.Native;
using DELIB_K9.Core;

namespace DELIB_K9
{
    internal enum DogType
    {
        Bite,
        Drug
    }

    internal enum PartnerMode
    {
        Following,
        Staying
    }

    internal static partial class K9Partner
    {
        private const string IndicationDict = "creatures@rottweiler@indication@";
        private const string BarkDict = "creatures@rottweiler@amb@world_dog_barking@idle_a";
        private const string BarkClip = "idle_a";
        // Verified clips (gta.mics.dev / FiveForge): streamed_core takedown_from_front is the dog leap.
        // Fallback uses the unstreamed melee dict's dog_takedown_from_front.
        private const string LeapDict = "creatures@rottweiler@melee@streamed_core@";
        private const string LeapClip = "takedown_from_front";
        private const string LeapDictAlt = "creatures@rottweiler@melee@";
        private const string LeapClipAlt = "dog_takedown_from_front";
        // Plain on-stomach loop — not writhe, not dead, not combat@damage, not TASK_WRITHE.
        private const string ProneMaleDict = "amb@world_human_sunbathe@male@front@base";
        private const string ProneFemaleDict = "amb@world_human_sunbathe@female@front@base";
        private const string ProneClip = "base";

        private static Ped _partner;
        private static Blip _blip;
        private static GameFiber _fiber;
        private static GameFiber _taskFiber;
        private static volatile bool _busy;
        private static Ped _biteTarget;
        private static PartnerMode _mode = PartnerMode.Following;
        private static DogType _dogType;
        private static Vector3 _stayPosition;
        private static bool _followTaskActive;
        private static Vector3 _lastPartnerPosition;
        private static int _stuckTicks;
        private static readonly Random Rng = new Random();
        private static volatile bool _equippedCached;
        private static volatile bool _sendActive;
        private static volatile bool _careerDog;

        /// <summary>True when the dog out now is the tablet career dog (levels and the service record apply).</summary>
        internal static bool IsCareerDog
        {
            get { return _careerDog && _equippedCached; }
        }

        /// <summary>Safe for the render thread: only a cached flag, no native ped reads.</summary>
        internal static bool IsEquippedCached
        {
            get { return _equippedCached; }
        }

        internal static bool IsEquipped
        {
            get { return SafePed.Alive(_partner); }
        }

        private static void RefreshEquippedCache()
        {
            _equippedCached = SafePed.Alive(_partner);
        }

        internal static DogType Type
        {
            get { return _dogType; }
        }

        internal static bool IsBusy
        {
            get { return _busy && Fibers.IsRunning(_taskFiber); }
        }

        internal static Ped Partner
        {
            get { return IsEquipped ? _partner : null; }
        }

        internal static PartnerMode Mode
        {
            get { return _mode; }
        }

        [ConsoleCommand("Spawns a German Shepherd K9 partner for bite work.")]
        public static void DELIB_K9_EquipBite()
        {
            Equip(DogType.Bite);
        }

        [ConsoleCommand("Spawns a Labrador K9 partner for drug searches.")]
        public static void DELIB_K9_EquipDrug()
        {
            Equip(DogType.Drug);
        }

        [ConsoleCommand("Despawns the DELIB_K9 partner.")]
        public static void DELIB_K9_Remove()
        {
            Remove();
            Game.Console.Print("DELIB_K9: partner removed.");
        }

        [ConsoleCommand("Makes the DELIB_K9 partner follow the player.")]
        public static void DELIB_K9_Follow()
        {
            if (!IsEquipped) { Game.Console.Print("DELIB_K9: no partner equipped."); return; }
            if (IsInVehicle)
            {
                // Stay seated until an explicit Exit/Unload. Remember Follow for after unload.
                _mode = PartnerMode.Following;
                K9Ui.Notify(K9Ui.Tone.Info, "still in the vehicle. It will follow when you unload it.");
                return;
            }
            CancelTask();
            _biteTarget = null;
            _mode = PartnerMode.Following;
            ResetFollowState();
            _partner.Tasks.ClearImmediately();
            K9Ui.Notify(K9Ui.Tone.Info, "Following.");
        }

        [ConsoleCommand("Makes the DELIB_K9 partner stay at the current position.")]
        public static void DELIB_K9_Stay()
        {
            if (!IsEquipped) { Game.Console.Print("DELIB_K9: no partner equipped."); return; }
            if (IsInVehicle)
            {
                _mode = PartnerMode.Staying;
                K9Ui.Notify(K9Ui.Tone.Info, "staying in the vehicle.");
                return;
            }
            CancelTask();
            _biteTarget = null;
            _mode = PartnerMode.Staying;
            ResetFollowState();
            _stayPosition = _partner.Position;
            _partner.Tasks.ClearImmediately();
            try { NativeFunction.Natives.TASK_STAND_STILL(_partner, -1); } catch { }
            K9Ui.Notify(K9Ui.Tone.Info, "Staying.");
        }

        [ConsoleCommand("Releases the currently bitten suspect.")]
        public static void DELIB_K9_Release()
        {
            if (!IsEquipped) { Game.Console.Print("DELIB_K9: no partner equipped."); return; }
            _biteTarget = null;
            _partner.Tasks.ClearImmediately();
            _mode = PartnerMode.Following;
            ResetFollowState();
            K9Ui.Notify(K9Ui.Tone.Info, "released. The suspect may move away.");
        }

        [ConsoleCommand("Shows the DELIB_K9 partner status.")]
        public static void DELIB_K9_Status()
        {
            if (!IsEquipped) { Game.Console.Print("DELIB_K9: partner not equipped."); return; }
            Game.Console.Print("DELIB_K9: " + _dogType + " partner equipped. Mode: " + _mode + (IsBusy ? " (busy)" : ""));
        }

        internal static void Equip(DogType type)
        {
            Ped player = Game.LocalPlayer.Character;
            if (player == null || !player.Exists())
            {
                Game.Console.Print("DELIB_K9: player not available.");
                return;
            }
            if (IsEquipped)
            {
                K9Ui.Notify(K9Ui.Tone.Warn, "already has one partner equipped.");
                return;
            }
            // Clean up a dead or stale partner before spawning a new one.
            Remove();

            // The career dog (created in the tablet) uses its breed model when its specialty matches.
            bool career = CareerService.HasDog && CareerService.CareerDogType == type;
            string modelName = type == DogType.Bite ? "a_c_shepherd" : "a_c_retriever";
            if (career) modelName = CareerRules.ModelForBreed(CareerService.Current.Breed);
            var model = new Model(modelName);
            if (!model.IsValid)
            {
                K9Ui.Notify(K9Ui.Tone.Alert, "dog model is not available.");
                return;
            }
            model.LoadAndWait();
            Vector3 position = player.Position + player.ForwardVector * -2f;
            _partner = new Ped(model, position, player.Heading);
            if (_partner == null || !_partner.Exists())
            {
                _partner = null;
                Game.Console.Print("DELIB_K9: failed to spawn the partner.");
                return;
            }
            _partner.IsPersistent = true;
            _dogType = type;
            _careerDog = career;
            _mode = PartnerMode.Following;
            _biteTarget = null;
            ResetFollowState();
            _lastPartnerPosition = _partner.Position;
            _partner.BlockPermanentEvents = true;
            _partner.Health = _partner.MaxHealth;
            MakeFriendlyToPlayerAndCops(_partner);
            ApplyBlip();

            Fibers.SafeAbort(ref _fiber);
            RefreshEquippedCache();
            _fiber = GameFiber.StartNew(UpdateLoop, "DELIB_K9 partner");
            if (career)
            {
                CareerService.OnDeployed();
                K9Ui.Notify(K9Ui.Tone.Info, CareerService.Current.Name + " deployed (" + CareerService.Current.Breed + ", " +
                    CareerService.Current.Specialty + ", level " + CareerService.Level + ").");
            }
            else
                K9Ui.Notify(K9Ui.Tone.Info, type == DogType.Bite ? "German Shepherd bite K9 equipped." : "Labrador drug K9 equipped.");
        }

        internal static void Remove()
        {
            Ped protectedPed = _protectedTarget;
            _sendToken++;
            EndCompliantHold();
            CancelTask();
            RestoreKillProtection(protectedPed);
            try { K9SendPicker.Cancel(); } catch { }
            Fibers.SafeAbort(ref _fiber);
            _biteTarget = null;
            try
            {
                if (_blip != null && _blip.Exists()) _blip.Delete();
                if (_partner != null && _partner.Exists()) _partner.Delete();
            }
            catch (Exception ex) { Game.LogTrivial("[DELIB_K9] remove failed: " + ex.Message); }
            _blip = null;
            _partner = null;
            _sendActive = false;
            _equippedCached = false;
            _careerDog = false;
            _mode = PartnerMode.Following;
            ClearHate();
            ClearVehicleState();
            ResetFollowState();
        }

        private static void CancelTask()
        {
            Fibers.SafeAbort(ref _taskFiber);
            _busy = false;
        }

        // ----- Searches / sniffs -------------------------------------------------------

        /// <summary>Menu/keybind targeted search (drug dog only, as before).</summary>
        internal static void StartTargetedSearch(Entity target)
        {
            if (!IsEquipped) return;
            if (_dogType != DogType.Drug)
            {
                K9Ui.Notify(K9Ui.Tone.Warn, "deploy a Sniff (drug) K9 for searches.");
                return;
            }
            BeginSniff(target, true);
        }

        /// <summary>
        /// Sends the dog to sniff a ped or vehicle. Returns false (with a notification) if it can't start.
        /// </summary>
        internal static bool BeginSniff(Entity target, bool fromMenu)
        {
            if (!IsEquipped)
            {
                K9Ui.Notify(K9Ui.Tone.Warn, "no K9 partner deployed.");
                return false;
            }
            if (_dogType != DogType.Drug)
            {
                K9Ui.Notify(K9Ui.Tone.Warn, "sniff needs a Sniff (drug) K9.");
                return false;
            }
            if (IsBusy)
            {
                K9Ui.Notify(K9Ui.Tone.Warn, "the dog is already busy.");
                return false;
            }
            if (IsInVehicle)
            {
                K9Ui.Notify(K9Ui.Tone.Warn, "let the dog out of the vehicle first.");
                return false;
            }
            if (target == null || !target.Exists()) return false;
            if (PoliceCheck.IsPolice(target))
            {
                K9Ui.Notify(K9Ui.Tone.Warn, "won't sniff police officers or police vehicles.");
                return false;
            }
            if (_partner.DistanceTo(target) > Config.MaxDogDistance)
            {
                K9Ui.Notify(K9Ui.Tone.Warn, "the dog is too far away. Bring it closer first.");
                return false;
            }

            _busy = true;
            _biteTarget = null;
            _mode = PartnerMode.Following;
            ResetFollowState();
            Fibers.SafeAbort(ref _taskFiber);
            _taskFiber = GameFiber.StartNew(delegate
            {
                try { RunSniff(target); }
                catch (System.Threading.ThreadAbortException) { }
                catch (Exception ex) { Game.LogTrivial("[DELIB_K9] sniff failed: " + ex); }
                finally
                {
                    _busy = false;
                    ResetFollowState();
                }
            }, "DELIB_K9 sniff");
            return true;
        }

        private static void RunSniff(Entity target)
        {
            Ped ped = target as Ped;
            Vehicle vehicle = target as Vehicle;
            string kind = ped != null ? "person" : "vehicle";
            _partner.Tasks.ClearImmediately();
            K9Ui.Notify(K9Ui.Tone.Info, "sniffing the " + kind + "...");

            if (ped != null)
            {
                if (!GoToEntity(ped, 1.2f, 15000))
                {
                    K9Ui.Notify(K9Ui.Tone.Warn, "the dog couldn't reach the person.");
                    return;
                }
                try { NativeFunction.Natives.TASK_TURN_PED_TO_FACE_ENTITY(_partner, ped, 1000); } catch { }
                double f = CareerService.SniffTimeFactor;   // career sniff dog: faster with level (1.0 -> 0.6)
                GameFiber.Sleep((int)(800 * f));
                PlaySniff((int)(2500 * f));
            }
            else if (vehicle != null)
            {
                foreach (Vector3 point in SniffPoints(vehicle))
                {
                    if (!vehicle.Exists() || !IsEquipped) return;
                    GoToCoord(point, 0.6f, 9000);
                    try { NativeFunction.Natives.TASK_TURN_PED_TO_FACE_ENTITY(_partner, vehicle, 700); } catch { }
                    double f = CareerService.SniffTimeFactor;
                    GameFiber.Sleep((int)(500 * f));
                    PlaySniff((int)(1300 * f));
                }
            }
            else return;

            if (!IsEquipped || !target.Exists()) return;

            string found;
            // Drug dog: narcotics only. Config.DetectWeapons is ignored (weapons never alert).
            bool hasContraband = ped != null
                ? PRBridge.PedHasSniffableItems(ped, false, out found)
                : PRBridge.VehicleHasSniffableItems(vehicle, false, out found);
            bool career = IsCareerDog;
            bool falseAlert;
            bool alert;
            if (career)
            {
                // Career sniff dog: detection of narcotics that are REALLY present scales 75% -> 100% with level.
                // Never a false positive, and the sniff range is unchanged.
                falseAlert = false;
                alert = CareerRules.SniffAlerts(hasContraband, CareerService.Level, Rng.NextDouble());
                CareerService.OnSniff();
            }
            else
            {
                falseAlert = !hasContraband && Rng.Next(100) < Config.FalseAlertPercent;
                alert = hasContraband || falseAlert;
            }

            Game.LogTrivial("[DELIB_K9] Sniff " + kind + ": contraband=" + hasContraband +
                (hasContraband ? " (" + found + ")" : "") + ", falseAlert=" + falseAlert + ", alert=" + alert +
                (career ? ", career L" + CareerService.Level : ""));
            if (career && alert && hasContraband) CareerService.OnFind();

            if (alert)
            {
                Indicate();
                K9Ui.Notify(K9Ui.Tone.Alert, "the dog gave a positive indication on the " + kind + ". Search it.");
                if (Config.AlertSitSeconds > 0) GameFiber.Sleep(Config.AlertSitSeconds * 1000);
            }
            else
            {
                K9Ui.Notify(K9Ui.Tone.Info, "no indication on the " + kind + ".");
            }
            if (IsEquipped) _partner.Tasks.ClearImmediately();
        }

        private static List<Vector3> SniffPoints(Vehicle vehicle)
        {
            var points = new List<Vector3>();
            Vector3 min, max;
            vehicle.Model.GetDimensions(out min, out max);
            float halfLen = Math.Max(Math.Abs(min.Y), Math.Abs(max.Y)) + 0.8f;
            float halfWid = Math.Max(Math.Abs(min.X), Math.Abs(max.X)) + 0.7f;
            // Front, passenger side, rear, driver side: a lap around the vehicle.
            points.Add(vehicle.GetOffsetPosition(new Vector3(0f, halfLen, 0f)));
            points.Add(vehicle.GetOffsetPosition(new Vector3(halfWid, 0f, 0f)));
            points.Add(vehicle.GetOffsetPosition(new Vector3(0f, -halfLen, 0f)));
            points.Add(vehicle.GetOffsetPosition(new Vector3(-halfWid, 0f, 0f)));
            return points;
        }

        private static bool GoToEntity(Entity target, float stopRange, int timeoutMs)
        {
            try { NativeFunction.Natives.TASK_GO_TO_ENTITY(_partner, target, -1, stopRange, 2f, 1073741824, 0); } catch { return false; }
            uint deadline = Game.GameTime + (uint)timeoutMs;
            while (Game.GameTime < deadline)
            {
                if (!IsEquipped || !target.Exists()) return false;
                if (_partner.DistanceTo(target) <= stopRange + 0.8f) return true;
                GameFiber.Sleep(100);
            }
            return IsEquipped && target.Exists() && _partner.DistanceTo(target) <= stopRange + 1.5f;
        }

        private static void GoToCoord(Vector3 point, float stopRange, int timeoutMs)
        {
            try
            {
                NativeFunction.Natives.TASK_FOLLOW_NAV_MESH_TO_COORD(_partner, point.X, point.Y, point.Z, 1.6f, -1, stopRange, 0, 0f);
            }
            catch { return; }
            uint deadline = Game.GameTime + (uint)timeoutMs;
            while (Game.GameTime < deadline && IsEquipped)
            {
                if (_partner.Position.DistanceTo2D(point) <= stopRange + 0.6f) return;
                GameFiber.Sleep(100);
            }
        }

        private static bool LoadDict(string dict)
        {
            try
            {
                NativeFunction.Natives.REQUEST_ANIM_DICT(dict);
                uint deadline = Game.GameTime + 1500;
                while (!NativeFunction.Natives.HAS_ANIM_DICT_LOADED<bool>(dict) && Game.GameTime < deadline)
                    GameFiber.Yield();
                return NativeFunction.Natives.HAS_ANIM_DICT_LOADED<bool>(dict);
            }
            catch { return false; }
        }

        private static void PlaySniff(int ms)
        {
            if (!IsEquipped) return;
            if (LoadDict(IndicationDict))
            {
                try { NativeFunction.Natives.TASK_PLAY_ANIM(_partner, IndicationDict, "indicate_low", 4f, -4f, ms, 1, 0f, false, false, false); } catch { }
            }
            GameFiber.Sleep(ms);
        }

        private static void Indicate()
        {
            if (!IsEquipped) return;
            if (string.Equals(Config.DrugIndicator, "Sit", StringComparison.OrdinalIgnoreCase))
            {
                string scenario = _dogType == DogType.Bite ? "WORLD_DOG_SITTING_SHEPHERD" : "WORLD_DOG_SITTING_RETRIEVER";
                try { NativeFunction.Natives.TASK_START_SCENARIO_IN_PLACE(_partner, scenario, 0, true); } catch { }
            }
            else if (string.Equals(Config.DrugIndicator, "Bark", StringComparison.OrdinalIgnoreCase))
            {
                if (LoadDict(BarkDict))
                {
                    try { NativeFunction.Natives.TASK_PLAY_ANIM(_partner, BarkDict, "idle_a", 4f, -4f, 3000, 1, 0f, false, false, false); } catch { }
                }
                try { NativeFunction.Natives.PLAY_PAIN(_partner, 4, 0.0f, 0); } catch { }
            }
        }

        internal static void Bite(Ped target)
        {
            if (!IsEquipped) return;
            if (_dogType != DogType.Bite)
            {
                K9Ui.Notify(K9Ui.Tone.Warn, "deploy a Bite K9.");
                return;
            }
            if (!SafePed.Alive(target))
            {
                K9Ui.Notify(K9Ui.Tone.Warn, "no valid suspect targeted.");
                return;
            }
            if (target == Game.LocalPlayer.Character || target == _partner)
            {
                K9Ui.Notify(K9Ui.Tone.Warn, "cannot target the player or the K9.");
                return;
            }
            if (IsInVehicle)
            {
                K9Ui.Notify(K9Ui.Tone.Warn, "let the dog out of the vehicle first.");
                return;
            }

            CancelTask();
            _biteTarget = target;
            _mode = PartnerMode.Staying; // do not resume heel-follow mid-apprehend
            ResetFollowState();
            ClearDogTasks();
            _sendActive = true;
            _busy = true;
            int token = ++_sendToken;
            _taskFiber = GameFiber.StartNew(delegate { RunApprehend(target, token); }, "DELIB_K9 apprehend");
            K9Ui.Notify(K9Ui.Tone.Alert, "Sending the K9 after the suspect.");
        }

        private static int _sendToken;
        private static Ped _protectedTarget;
        private static int _meleeModDepth;

        /// <summary>
        /// Send: clear follow/stay, sprint straight to the chosen subject, engage, hold (suspect health is
        /// kept above a floor so the bite is a hold, not a kill). Once the player is close the dog lets go and
        /// the suspect stays prone/compliant (RunCompliantHold) until PR arrests or grabs them. No auto-arrest.
        /// </summary>
        private static void RunApprehend(Ped target, int token)
        {
            bool endedNaturally = false;
            bool protectedApplied = false;
            bool handedToCompliant = false; // kill protection + prone pose pass to RunCompliantHold
            try
            {
                if (!IsEquipped || !SafePed.Alive(target)) return;
                ApplyKillProtection(target);
                protectedApplied = true;
                PrepareDogForAttack(target);
                ClearDogTasks();

                float distance = _partner.DistanceTo(target);
                string model = "unknown";
                try { model = target.Model.Name; } catch { }
                Game.LogTrivial("[DELIB_K9] send target handle=" + target.Handle
                    + " model=" + model
                    + " dist=" + distance.ToString("0.0")
                    + " dogHandle=" + _partner.Handle
                    + " " + PedHealth(target)
                    + " killProtection=" + Config.KillProtection
                    + " state=" + DogState());

                // Close the gap at sprint speed first; combat alone can leave the previous follow task running.
                // Do not ClearImmediately on a tight timer: that was resetting the dog's speed to 0 every 250 ms
                // whenever a fleeing suspect opened the gap while the dog was still accelerating.
                if (distance > 1.5f)
                {
                    TaskSprintTo(target);
                    int deadline = Environment.TickCount + 20000;
                    int graceUntil = Environment.TickCount + 1800;
                    int lastCheck = Environment.TickCount;
                    int lastRetask = 0;
                    float marked = distance;
                    while (IsEquipped && SafePed.Valid(target) && Environment.TickCount < deadline)
                    {
                        ClampSuspectHealth(target);
                        if (!SafePed.Alive(target))
                        {
                            Game.LogTrivial("[DELIB_K9] send: suspect died during approach handle=" + target.Handle + " " + PedHealth(target));
                            return;
                        }
                        float nowDist = _partner.DistanceTo(target);
                        if (nowDist <= 1.5f) break;
                        GameFiber.Yield();
                        if (!IsEquipped || !SafePed.Valid(target)) return;
                        int now = Environment.TickCount;
                        if (unchecked(now - lastCheck) >= 500)
                        {
                            float after = _partner.DistanceTo(target);
                            float speed = 0f;
                            try { speed = _partner.Speed; } catch { }
                            // Retask only after a grace period, and only if the dog is still nearly stopped.
                            // A growing gap alone is not enough — the suspect may simply be sprinting.
                            bool overdue = lastRetask == 0 || unchecked(now - lastRetask) >= 2000;
                            if (now >= graceUntil && overdue && speed < 1.2f && after >= marked - 0.2f)
                            {
                                Game.LogTrivial("[DELIB_K9] send: dog still not moving (dist " + marked.ToString("0.0")
                                    + " -> " + after.ToString("0.0") + " speed=" + speed.ToString("0.0") + "); one retask.");
                                ClearDogTasks();
                                TaskSprintTo(target);
                                lastRetask = now;
                                graceUntil = now + 1800;
                            }
                            marked = after;
                            lastCheck = now;
                        }
                    }
                }
                if (!IsEquipped || !SafePed.Alive(target)) return;

                // Scripted takedown only — never TASK_COMBAT (that hated a whole civilian group and let
                // invincible suspects keep running, so the hold never stuck and nearby peds got attacked).
                ClearHate();
                ClearDogTasks();
                PreloadTakedownAnims();
                Game.LogTrivial("[DELIB_K9] send reached handle=" + target.Handle
                    + " dist=" + _partner.DistanceTo(target).ToString("0.0")
                    + " " + PedHealth(target)
                    + " state=" + DogState());

                bool held = PlayScriptedTakedown(target);
                if (!held)
                {
                    Game.LogTrivial("[DELIB_K9] send: takedown failed handle=" + target.Handle + "; aborting.");
                    K9Ui.Notify(K9Ui.Tone.Warn, "the K9 could not hold the suspect.");
                    return;
                }
                K9Ui.Notify(K9Ui.Tone.Info, "suspect held. Walk up to make the arrest, or Recall.");
                CareerService.OnTakedown();

                int lastHandoff = 0;
                while (IsEquipped && _biteTarget == target && SafePed.Valid(target))
                {
                    ClampSuspectHealth(target);
                    if (!SafePed.Alive(target))
                    {
                        Game.LogTrivial("[DELIB_K9] send: suspect handle=" + target.Handle + " is dead; " + PedHealth(target) + "; ending send.");
                        K9Ui.Notify(K9Ui.Tone.Warn, "the suspect is down. Partner released.");
                        endedNaturally = true;
                        break;
                    }
                    bool cuffed = false;
                    try { cuffed = Functions.IsPedArrested(target) || Functions.IsPedGettingArrested(target); } catch { }
                    cuffed = cuffed || PRBridge.IsPedArrested(target);
                    if (cuffed)
                    {
                        Game.LogTrivial("[DELIB_K9] send: suspect handle=" + target.Handle + " is arrested; " + PedHealth(target) + "; releasing the K9.");
                        K9Ui.Notify(K9Ui.Tone.Good, "suspect secured. Partner released.");
                        CareerService.OnApprehension();
                        endedNaturally = true;
                        break;
                    }

                    KeepSuspectProne(target);
                    KeepDogBarking(target);

                    int now = Environment.TickCount;
                    Ped player = Game.LocalPlayer.Character;
                    if (player != null && SafePed.Alive(player) && player.DistanceTo(target) <= Config.HandoffRange
                        && unchecked(now - lastHandoff) >= 3000)
                    {
                        lastHandoff = now;
                        // No auto-arrest any more (was PR SetPedAsArrested here). The dog lets go and the suspect
                        // stays down, compliant and kill-protected (RunCompliantHold) until Policing Redefined
                        // reports them arrested or grabbed, or the officer walks 30+ m away.
                        Game.LogTrivial("[DELIB_K9] send: officer arrived (playerDist=" + player.DistanceTo(target).ToString("0.0")
                            + "); dog releases, suspect stays prone and compliant until PR arrest/grab. handle=" + target.Handle
                            + " " + PedHealth(target));
                        K9Ui.Notify(K9Ui.Tone.Info, "suspect is down and compliant. Arrest them with Policing Redefined. Partner released.");
                        handedToCompliant = true;
                        CareerService.OnApprehension();
                        endedNaturally = true;
                        break;
                    }
                    GameFiber.Yield();
                }
            }
            catch (System.Threading.ThreadAbortException) { }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_K9] send failed: " + ex);
            }
            finally
            {
                // Stop the dog first, then drop protection, so a leftover melee hit cannot land on an unprotected ped.
                bool compliant = handedToCompliant && token == _sendToken && SafePed.Alive(target);
                if (token == _sendToken)
                {
                    _busy = false;
                    _sendActive = false;
                    if (!compliant) ReleaseSuspectPose(target);
                    ClearHate();
                    if (IsEquipped && _biteTarget == target)
                    {
                        _biteTarget = null;
                        ClearDogTasks();
                        _mode = PartnerMode.Following;
                        ResetFollowState();
                        if (endedNaturally) Game.LogTrivial("[DELIB_K9] send finished; dog returned to follow. " + PedHealth(target));
                    }
                }
                else
                    ReleaseSuspectPose(target);
                if (compliant && protectedApplied) StartCompliantHold(target);
                else if (protectedApplied) RestoreKillProtection(target);
            }
        }

        // ---------------- Post-takedown compliant hold (no auto-arrest) ----------------
        private const float CompliantReleaseDistance = 30f; // officer walks this far away => let the suspect go
        private static int _compliantToken;
        private static Ped _compliantTarget;

        /// <summary>Takes over the Send's kill protection (one melee-modifier depth unit) and prone pose.</summary>
        private static void StartCompliantHold(Ped target)
        {
            int token = ++_compliantToken;
            _compliantTarget = target;
            GameFiber.StartNew(delegate { RunCompliantHold(target, token); }, "DELIB_K9 compliant hold");
        }

        /// <summary>Ends any compliant hold (Remove / unload). The fiber restores protection and pose itself.</summary>
        internal static void EndCompliantHold()
        {
            _compliantToken++;
        }

        private static bool PrHasTakenOver(Ped target)
        {
            bool taken = false;
            try { taken = Functions.IsPedArrested(target) || Functions.IsPedGettingArrested(target) || Functions.IsPedBeingGrabbed(target); } catch { }
            return taken || PRBridge.IsPedArrested(target) || PRBridge.IsPedGrabbed(target);
        }

        /// <summary>
        /// Suspect stays prone and compliant (no flee, no ragdoll, kill protection kept) after the dog lets go.
        /// Ends when PR/LSPDFR reports them arrested, being arrested or grabbed (PR then owns the ped: we only
        /// drop our flags, we never clear PR's tasks), when the officer is 30+ m away (suspect released),
        /// when the suspect dies or despawns, when a new Send takes this ped, or on Remove.
        /// While PR has the ped stopped we pause the prone re-assert so PR's own stop/arrest anims can play.
        /// </summary>
        private static void RunCompliantHold(Ped target, int token)
        {
            string reason = "unknown";
            bool restoreFlagsAndPose = true;  // false when PR took over (don't clear PR's tasks)
            bool newSendTookOver = false;
            try
            {
                int lostSince = 0;
                while (true)
                {
                    if (token != _compliantToken) { reason = "hold cancelled"; break; }
                    if (!SafePed.Valid(target)) { reason = "suspect gone"; restoreFlagsAndPose = false; break; }
                    if (!SafePed.Alive(target)) { reason = "suspect dead"; break; }
                    if (_biteTarget == target && _sendActive) { reason = "new Send on the same suspect"; newSendTookOver = true; break; }
                    if (PrHasTakenOver(target)) { reason = "Policing Redefined arrested/grabbed the suspect"; restoreFlagsAndPose = false; break; }

                    Ped player = Game.LocalPlayer.Character;
                    if (player == null || !SafePed.Valid(player) || !SafePed.Alive(player)) { reason = "officer down or gone"; break; }
                    float dist = player.DistanceTo(target);
                    if (dist >= CompliantReleaseDistance)
                    {
                        reason = "officer walked away (" + dist.ToString("0.0") + " m)";
                        K9Ui.Notify(K9Ui.Tone.Warn, "you walked away; the suspect is no longer held.");
                        break;
                    }

                    ClampSuspectHealth(target);
                    bool prStopped = PRBridge.IsPedStopped(target);
                    if (prStopped || IsPlaying(target, _proneDict, ProneClip))
                    {
                        lostSince = 0;
                    }
                    else
                    {
                        // Pose lost and PR doesn't own the ped: give PR ~1.5 s to flag an arrest/grab, then put them back down.
                        int now = Environment.TickCount;
                        if (lostSince == 0) lostSince = now;
                        else if (unchecked(now - lostSince) >= 1500)
                        {
                            KeepSuspectProne(target);
                            lostSince = 0;
                        }
                    }
                    if (!prStopped)
                    {
                        try { NativeFunction.Natives.SET_BLOCKING_OF_NON_TEMPORARY_EVENTS(target, true); } catch { }
                        try { NativeFunction.Natives.SET_PED_FLEE_ATTRIBUTES(target, 0, false); } catch { }
                    }
                    GameFiber.Sleep(100);
                }
            }
            catch (System.Threading.ThreadAbortException) { reason = "fiber aborted"; }
            catch (Exception ex) { reason = "error: " + ex.Message; }
            finally
            {
                if (_compliantTarget == target && token == _compliantToken) _compliantTarget = null;
                if (newSendTookOver)
                {
                    // The new Send applied its own protection (and depth unit); only give back ours.
                    if (_meleeModDepth > 0) _meleeModDepth--;
                }
                else
                {
                    if (SafePed.Valid(target))
                    {
                        if (restoreFlagsAndPose) ReleaseSuspectPose(target);
                        else
                        {
                            // PR owns the ped now: drop only our flags, keep PR's tasks/anims.
                            try { NativeFunction.Natives.SET_PED_CAN_RAGDOLL(target, true); } catch { }
                            try { NativeFunction.Natives.SET_PED_KEEP_TASK(target, false); } catch { }
                            if (_poseTarget == target) _poseTarget = null;
                        }
                    }
                    RestoreCompliantProtection(target);
                }
                Game.LogTrivial("[DELIB_K9] compliant hold ended: " + reason + ". " + PedHealth(target));
            }
        }

        /// <summary>Like RestoreKillProtection, but always returns this hold's own melee-modifier depth unit.</summary>
        private static void RestoreCompliantProtection(Ped target)
        {
            try
            {
                if (SafePed.Valid(target))
                {
                    try { NativeFunction.Natives.SET_ENTITY_INVINCIBLE(target, false); } catch { }
                    try { NativeFunction.Natives.SET_ENTITY_CAN_BE_DAMAGED(target, true); } catch { }
                    try { NativeFunction.Natives.SET_ENTITY_PROOFS(target, false, false, false, false, false, false, false, false); } catch { }
                    try { NativeFunction.Natives.SET_PED_SUFFERS_CRITICAL_HITS(target, true); } catch { }
                }
            }
            catch { }
            if (_protectedTarget == target) _protectedTarget = null;
            if (_meleeModDepth > 0) _meleeModDepth--;
            if (_meleeModDepth <= 0)
            {
                _meleeModDepth = 0;
                try { NativeFunction.Natives.SET_AI_MELEE_WEAPON_DAMAGE_MODIFIER(1.0f); } catch { }
            }
        }

        private static string PedHealth(Ped p)
        {
            return SafePed.Health(p);
        }

        /// <summary>Drop follow / stay / combat / bark-and-hold so a new Send can issue a fresh sprint.</summary>
        private static void ClearDogTasks()
        {
            _followTaskActive = false;
            if (_partner == null) return;
            try { if (SafePed.Valid(_partner)) _partner.Tasks.ClearImmediately(); } catch { }
            try { if (SafePed.Valid(_partner)) NativeFunction.Natives.CLEAR_PED_TASKS_IMMEDIATELY(_partner); } catch { }
            try { if (SafePed.Valid(_partner)) NativeFunction.Natives.CLEAR_PED_SECONDARY_TASK(_partner); } catch { }
        }

        private static void TaskSprintTo(Ped target)
        {
            if (!IsEquipped || !SafePed.Valid(target)) return;
            try { NativeFunction.Natives.SET_BLOCKING_OF_NON_TEMPORARY_EVENTS(_partner, true); } catch { }
            try { NativeFunction.Natives.SET_PED_KEEP_TASK(_partner, true); } catch { }
            try { NativeFunction.Natives.TASK_GO_TO_ENTITY(_partner, target, -1, 0.8f, 4.0f, 1073741824, 0); }
            catch (Exception ex) { Game.LogTrivial("[DELIB_K9] send go-to failed: " + ex.Message); }
        }

        /// <summary>Invincible + melee proofs + no critical hits + low AI melee damage, for the whole Send.</summary>
        private static void ApplyKillProtection(Ped target)
        {
            if (!SafePed.Valid(target)) return;
            _protectedTarget = target;
            _meleeModDepth++;
            if (!Config.KillProtection) return;
            try
            {
                int floor = Config.SendMinSuspectHealth;
                if (target.MaxHealth < floor) target.MaxHealth = floor;
                if (target.Health < floor) target.Health = floor;
            }
            catch { }
            try { NativeFunction.Natives.SET_ENTITY_INVINCIBLE(target, true); } catch { }
            try { NativeFunction.Natives.SET_ENTITY_CAN_BE_DAMAGED(target, false); } catch { }
            // bullet, fire, explosion, collision, melee, steam, p7, drown — melee proof on, others off so they can still ragdoll.
            try { NativeFunction.Natives.SET_ENTITY_PROOFS(target, false, false, false, false, true, false, false, false); } catch { }
            try { NativeFunction.Natives.SET_PED_SUFFERS_CRITICAL_HITS(target, false); } catch { }
            try { NativeFunction.Natives.SET_AI_MELEE_WEAPON_DAMAGE_MODIFIER(0.01f); } catch { }
            Game.LogTrivial("[DELIB_K9] send: kill protection applied handle=" + target.Handle + " " + PedHealth(target));
        }

        private static void ClampSuspectHealth(Ped target)
        {
            if (!Config.KillProtection || target == null) return;
            try
            {
                if (!SafePed.Valid(target)) return;
                // Re-assert per-tick: some natives (AI melee modifier in particular) can reset, and a one-hit
                // takedown can land between a Sleep interval — so this runs on every Yield.
                try { NativeFunction.Natives.SET_ENTITY_INVINCIBLE(target, true); } catch { }
                try { NativeFunction.Natives.SET_ENTITY_CAN_BE_DAMAGED(target, false); } catch { }
                try { NativeFunction.Natives.SET_ENTITY_PROOFS(target, false, false, false, false, true, false, false, false); } catch { }
                try { NativeFunction.Natives.SET_AI_MELEE_WEAPON_DAMAGE_MODIFIER(0.01f); } catch { }
                int floor = Config.SendMinSuspectHealth;
                if (target.MaxHealth < floor) target.MaxHealth = floor;
                int health = target.Health;
                if (health < floor)
                {
                    target.Health = floor;
                    Game.LogTrivial("[DELIB_K9] send: health clamp " + health + " -> " + floor + " handle=" + target.Handle);
                }
            }
            catch { }
        }

        /// <summary>Restore invincibility / proofs / melee modifier. Idempotent. Safe if the ped is already gone.</summary>
        private static void RestoreKillProtection(Ped target)
        {
            try
            {
                if (SafePed.Valid(target))
                {
                    try { NativeFunction.Natives.SET_ENTITY_INVINCIBLE(target, false); } catch { }
                    try { NativeFunction.Natives.SET_ENTITY_CAN_BE_DAMAGED(target, true); } catch { }
                    try { NativeFunction.Natives.SET_ENTITY_PROOFS(target, false, false, false, false, false, false, false, false); } catch { }
                    try { NativeFunction.Natives.SET_PED_SUFFERS_CRITICAL_HITS(target, true); } catch { }
                    Game.LogTrivial("[DELIB_K9] send: kill protection restored handle=" + target.Handle + " " + PedHealth(target));
                }
            }
            catch { }
            // Idempotent: Recall/Remove may restore, then the aborted fiber's finally restores again.
            // A newer Send may already own _protectedTarget; do not drop that Send's melee limiter.
            bool ours = (_protectedTarget == target);
            if (ours) _protectedTarget = null;
            if (ours && _meleeModDepth > 0) _meleeModDepth--;
            if (_meleeModDepth <= 0)
            {
                _meleeModDepth = 0;
                try { NativeFunction.Natives.SET_AI_MELEE_WEAPON_DAMAGE_MODIFIER(1.0f); } catch { }
            }
        }

        private static Ped _poseTarget;
        private static string _proneDict = ProneMaleDict;

        private static void PreloadTakedownAnims()
        {
            LoadDict(LeapDict);
            LoadDict(LeapDictAlt);
            LoadDict(ProneMaleDict);
            LoadDict(ProneFemaleDict);
            LoadDict(BarkDict);
        }

        /// <summary>
        /// Scripted leap + prone hold. No TASK_COMBAT, no health change, no writhe/blood/injury clipset.
        /// </summary>
        private static bool PlayScriptedTakedown(Ped target)
        {
            if (!IsEquipped || !SafePed.Alive(target)) return false;
            try
            {
                try { NativeFunction.Natives.TASK_TURN_PED_TO_FACE_ENTITY(_partner, target, 400); } catch { }
                try { NativeFunction.Natives.TASK_TURN_PED_TO_FACE_ENTITY(target, _partner, 400); } catch { }
                GameFiber.Sleep(400);
                if (!IsEquipped || !SafePed.Alive(target)) return false;

                ClearDogTasks();
                try { NativeFunction.Natives.CLEAR_PED_TASKS_IMMEDIATELY(target); } catch { }
                try { NativeFunction.Natives.SET_BLOCKING_OF_NON_TEMPORARY_EVENTS(target, true); } catch { }
                try { NativeFunction.Natives.SET_PED_FLEE_ATTRIBUTES(target, 0, false); } catch { }
                try { NativeFunction.Natives.SET_PED_CAN_RAGDOLL(target, false); } catch { }
                try { NativeFunction.Natives.CLEAR_PED_BLOOD_DAMAGE(target); } catch { }

                string leapDict = LeapDict;
                string leapClip = LeapClip;
                bool leapt = PlayAnim(_partner, leapDict, leapClip, 4600, 0);
                if (!leapt)
                {
                    leapDict = LeapDictAlt;
                    leapClip = LeapClipAlt;
                    leapt = PlayAnim(_partner, leapDict, leapClip, 6300, 0);
                }

                if (!KeepSuspectProne(target))
                {
                    Game.LogTrivial("[DELIB_K9] send: prone pose failed to start handle=" + target.Handle);
                    return false;
                }

                Game.LogTrivial("[DELIB_K9] send: HOLD (scripted) handle=" + target.Handle
                    + " dist=" + _partner.DistanceTo(target).ToString("0.0")
                    + " leap=" + (leapt ? leapDict + "/" + leapClip : "none")
                    + " prone=" + _proneDict + "/" + ProneClip
                    + " bark=" + BarkDict + "/" + BarkClip
                    + " " + PedHealth(target));

                int wait = leapt ? (leapDict == LeapDict ? 2600 : 3200) : 400;
                int until = Environment.TickCount + wait;
                while (Environment.TickCount < until && IsEquipped && SafePed.Alive(target))
                {
                    ClampSuspectHealth(target);
                    KeepSuspectProne(target);
                    GameFiber.Yield();
                }

                KeepDogBarking(target);
                return SafePed.Alive(target);
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_K9] scripted takedown failed: " + ex.Message);
                return SafePed.Valid(target) && _poseTarget == target;
            }
        }

        private static bool KeepSuspectProne(Ped target)
        {
            if (!SafePed.Valid(target)) return false;
            _poseTarget = target;
            try { NativeFunction.Natives.SET_BLOCKING_OF_NON_TEMPORARY_EVENTS(target, true); } catch { }
            try { NativeFunction.Natives.SET_PED_FLEE_ATTRIBUTES(target, 0, false); } catch { }
            try { NativeFunction.Natives.SET_PED_CAN_RAGDOLL(target, false); } catch { }
            try { NativeFunction.Natives.CLEAR_PED_BLOOD_DAMAGE(target); } catch { }
            bool female = false;
            try { female = !NativeFunction.Natives.IS_PED_MALE<bool>(target); } catch { }
            _proneDict = female ? ProneFemaleDict : ProneMaleDict;
            if (IsPlaying(target, _proneDict, ProneClip)) return true;
            if (PlayAnim(target, _proneDict, ProneClip, -1, 1)) return true;
            _proneDict = female ? ProneMaleDict : ProneFemaleDict;
            return PlayAnim(target, _proneDict, ProneClip, -1, 1);
        }

        private static void KeepDogBarking(Ped target)
        {
            if (!IsEquipped || !SafePed.Valid(target)) return;
            float dist = 0f;
            try { dist = _partner.DistanceTo(target); } catch { return; }
            if (dist > 2.5f)
            {
                try { NativeFunction.Natives.TASK_GO_TO_ENTITY(_partner, target, -1, 0.8f, 2.0f, 1073741824, 0); } catch { }
                return;
            }
            if (IsPlaying(_partner, BarkDict, BarkClip)) return;
            PlayAnim(_partner, BarkDict, BarkClip, -1, 1);
            try { NativeFunction.Natives.PLAY_ANIMAL_VOCALIZATION(_partner, 3, "BARK"); } catch { }
        }

        /// <summary>Clear the prone pose so the ped can stand normally (PR arrest or Recall). No injury clipset.</summary>
        private static void ReleaseSuspectPose(Ped target)
        {
            if (target == null) target = _poseTarget;
            try
            {
                if (SafePed.Valid(target))
                {
                    try { NativeFunction.Natives.STOP_ANIM_TASK(target, _proneDict, ProneClip, 2f); } catch { }
                    try { NativeFunction.Natives.CLEAR_PED_TASKS(target); } catch { }
                    try { NativeFunction.Natives.SET_BLOCKING_OF_NON_TEMPORARY_EVENTS(target, false); } catch { }
                    try { NativeFunction.Natives.SET_PED_CAN_RAGDOLL(target, true); } catch { }
                    try { NativeFunction.Natives.SET_PED_KEEP_TASK(target, false); } catch { }
                    try { NativeFunction.Natives.CLEAR_PED_BLOOD_DAMAGE(target); } catch { }
                }
            }
            catch { }
            if (_poseTarget == target) _poseTarget = null;
        }

        private static bool PlayAnim(Ped ped, string dict, string clip, int duration, int flags)
        {
            if (!SafePed.Valid(ped) || string.IsNullOrEmpty(dict) || !LoadDict(dict)) return false;
            try
            {
                NativeFunction.Natives.TASK_PLAY_ANIM(ped, dict, clip, 8f, -8f, duration, flags, 0f, false, false, false);
                NativeFunction.Natives.SET_PED_KEEP_TASK(ped, true);
                return true;
            }
            catch { return false; }
        }

        private static bool IsPlaying(Ped ped, string dict, string clip)
        {
            try
            {
                return SafePed.Valid(ped) && NativeFunction.Natives.IS_ENTITY_PLAYING_ANIM<bool>(ped, dict, clip, 3);
            }
            catch { return false; }
        }


        /// <summary>
        /// Recall: stop the chase/hold (or a sniff), clear combat, return to follow and let the suspect go
        /// (an already-arrested suspect stays arrested). Safe to call any time.
        /// </summary>
        internal static bool Recall()
        {
            if (!IsEquipped)
            {
                K9Ui.Notify(K9Ui.Tone.Warn, "no K9 deployed.");
                return false;
            }
            if (IsInVehicle)
            {
                K9Ui.Notify(K9Ui.Tone.Info, "the K9 is in the vehicle; nothing to recall.");
                return false;
            }
            Ped target = _biteTarget;
            string desc = "none";
            if (target != null && target.Exists())
            {
                string model = "unknown";
                try { model = target.Model.Name; } catch { }
                desc = "handle=" + target.Handle + " model=" + model + " dist=" + _partner.DistanceTo(target).ToString("0.0");
            }
            // Only the suspect of an active Send is let go; a post-takedown compliant hold (dog already
            // released) is not touched by Recall (pass null would release the last posed ped).
            if (target != null) ReleaseSuspectPose(target);
            RestoreKillProtection(target);
            _sendToken++;           // an aborted send fiber must not touch state after this
            _sendActive = false;
            CancelTask();
            _biteTarget = null;
            ClearDogTasks();
            ClearHate();
            try { _partner.Tasks.ClearImmediately(); } catch { }
            ClearHate();
            _mode = PartnerMode.Following;
            ResetFollowState();
            Game.LogTrivial("[DELIB_K9] recall: target " + desc + "; combat cleared, dog following.");
            K9Ui.Notify(K9Ui.Tone.Info, "recalled. Following.");
            return true;
        }

        [ConsoleCommand("Recalls the K9: stops a chase/hold or sniff and returns to follow.")]
        public static void DELIB_K9_Recall()
        {
            Recall();
        }

        [ConsoleCommand("Starts the slow-motion Send picker (bite K9). Click a person, Enter picks what you look at, Esc cancels.")]
        public static void DELIB_K9_Send()
        {
            K9SendPicker.Begin(false);
        }

        private static void PrepareDogForAttack(Ped target)
        {
            try
            {
                MakeFriendlyToPlayerAndCops(_partner);
                NativeFunction.Natives.SET_PED_FLEE_ATTRIBUTES(_partner, 0, false);
                NativeFunction.Natives.SET_PED_COMBAT_ATTRIBUTES(_partner, 5, true);   // always fight
                NativeFunction.Natives.SET_PED_COMBAT_ATTRIBUTES(_partner, 13, false);  // not always flee
                NativeFunction.Natives.SET_PED_COMBAT_ATTRIBUTES(_partner, 46, true);  // fight armed peds
                NativeFunction.Natives.SET_PED_COMBAT_ATTRIBUTES(_partner, 17, true);  // can pursue
                NativeFunction.Natives.SET_PED_COMBAT_MOVEMENT(_partner, 2);           // offensive
                NativeFunction.Natives.SET_PED_COMBAT_ABILITY(_partner, 2);
                NativeFunction.Natives.SET_PED_COMBAT_RANGE(_partner, 0);
                NativeFunction.Natives.SET_BLOCKING_OF_NON_TEMPORARY_EVENTS(_partner, true);
                NativeFunction.Natives.SET_PED_KEEP_TASK(_partner, true);
                NativeFunction.Natives.SET_CAN_ATTACK_FRIENDLY(_partner, false, false);
                NativeFunction.Natives.SET_PED_AS_ENEMY(_partner, false);
                try { NativeFunction.Natives.REGISTER_TARGET(_partner, target); } catch { }
                // Do not call HateTarget: SET_RELATIONSHIP_BETWEEN_GROUPS against the suspect's
                // civilian group made the dog attack every ped in that group (the 1:31 AM rampage).
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_K9] PrepareDogForAttack: " + ex.Message);
            }
        }

        private static uint _hateGroup;
        private static bool _hateGroupReady;
        private static uint _hateTargetGroup;

        /// <summary>The dog hates the subject's group only for the chase (cleared by ClearHate). Player and cops stay friendly.</summary>
        private static void HateTarget(Ped target)
        {
            try
            {
                if (!_hateGroupReady)
                {
                    uint group = 0;
                    NativeFunction.Natives.ADD_RELATIONSHIP_GROUP("DELIB_K9_HATE", out group);
                    _hateGroup = group;
                    _hateGroupReady = _hateGroup != 0;
                }
                if (!_hateGroupReady || target == null || !target.Exists()) return;
                uint targetGroup = NativeFunction.Natives.GET_PED_RELATIONSHIP_GROUP_HASH<uint>(target);
                if (_hateTargetGroup != 0 && _hateTargetGroup != targetGroup)
                    NativeFunction.Natives.CLEAR_RELATIONSHIP_BETWEEN_GROUPS(5, _hateGroup, _hateTargetGroup);
                NativeFunction.Natives.SET_RELATIONSHIP_BETWEEN_GROUPS(5, _hateGroup, targetGroup);
                _hateTargetGroup = targetGroup;
                NativeFunction.Natives.SET_PED_RELATIONSHIP_GROUP_HASH(_partner, _hateGroup);
                Ped player = Game.LocalPlayer.Character;
                if (player != null && player.Exists())
                {
                    uint playerGroup = NativeFunction.Natives.GET_PED_RELATIONSHIP_GROUP_HASH<uint>(player);
                    NativeFunction.Natives.SET_RELATIONSHIP_BETWEEN_GROUPS(0, _hateGroup, playerGroup);
                    NativeFunction.Natives.SET_RELATIONSHIP_BETWEEN_GROUPS(0, playerGroup, _hateGroup);
                }
                uint cop = Game.GetHashKey("COP");
                NativeFunction.Natives.SET_RELATIONSHIP_BETWEEN_GROUPS(0, _hateGroup, cop);
                NativeFunction.Natives.SET_RELATIONSHIP_BETWEEN_GROUPS(0, cop, _hateGroup);
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_K9] HateTarget: " + ex.Message);
            }
        }

        /// <summary>Undo HateTarget and put the dog back in its friendly group.</summary>
        private static void ClearHate()
        {
            try
            {
                if (_hateGroupReady && _hateTargetGroup != 0)
                    NativeFunction.Natives.CLEAR_RELATIONSHIP_BETWEEN_GROUPS(5, _hateGroup, _hateTargetGroup);
            }
            catch (Exception ex) { Game.LogTrivial("[DELIB_K9] ClearHate: " + ex.Message); }
            _hateTargetGroup = 0;
            try { if (IsEquipped) MakeFriendlyToPlayerAndCops(_partner); } catch { }
        }

        private static string DogState()
        {
            try
            {
                bool combat = NativeFunction.Natives.IS_PED_IN_COMBAT<bool>(_partner, 0);
                return "speed=" + _partner.Speed.ToString("0.0") + ",inCombat=" + combat + ",follow=" + _followTaskActive + ",mode=" + _mode;
            }
            catch { return "n/a"; }
        }

        // ----- Main loop ---------------------------------------------------------------

        private static void UpdateLoop()
        {
            while (SafePed.Valid(_partner))
            {
                try
                {
                    RefreshEquippedCache();
                    if (!SafePed.Alive(_partner))
                    {
                        HandlePartnerDeath();
                        return;
                    }

                    Ped player = Game.LocalPlayer.Character;
                    if (!SafePed.Alive(player))
                    {
                        GameFiber.Sleep(500);
                        continue;
                    }

                    ApplyBlip();
                    if (_biteTarget == null && SafePed.Valid(_partner))
                        MakeFriendlyToPlayerAndCops(_partner);

                    if (_sendActive || IsBusy)
                    {
                        // A sniff / load / exit / apprehend fiber owns the dog's tasks right now.
                    }
                    else if (_vehicle != null)
                    {
                        MaintainInVehicle(player);
                    }
                    else
                    {
                        // Never TASK_COMBAT here: a leftover bite target plus group hate is what
                        // sent the dog after untargeted civilians. Send owns the picked handle.
                        if (_biteTarget != null)
                        {
                            ReleaseSuspectPose(_biteTarget);
                            _biteTarget = null;
                            ClearHate();
                            ClearDogTasks();
                        }
                        if (_mode == PartnerMode.Following) UpdateFollow(player);
                    }
                }
                catch (Exception ex)
                {
                    Game.LogTrivial("[DELIB_K9] partner tick failed: " + ex.Message);
                }

                GameFiber.Sleep(500);
            }
            _equippedCached = false;
        }

        private static void HandlePartnerDeath()
        {
            CancelTask();
            _biteTarget = null;
            ResetFollowState();
            try
            {
                if (_blip != null && _blip.Exists()) _blip.Delete();
                if (_partner != null && _partner.Exists()) _partner.Dismiss();
            }
            catch { }
            _blip = null;
            _partner = null;
            _fiber = null;
            _sendActive = false;
            _equippedCached = false;
            _mode = PartnerMode.Following;
            ClearVehicleState();
            K9Ui.Notify(K9Ui.Tone.Alert, "your K9 partner is down. You can equip a new partner.");
            Game.LogTrivial("[DELIB_K9] Partner died and was cleaned up.");
        }

        private static void ApplyBlip()
        {
            try
            {
                if (!IsEquipped) return;
                if (_blip == null || !_blip.Exists())
                {
                    _blip = _partner.AttachBlip();
                    if (_blip == null || !_blip.Exists()) return;
                }
                NativeFunction.Natives.SET_BLIP_SPRITE(_blip, Config.BlipSprite);
                NativeFunction.Natives.SET_BLIP_COLOUR(_blip, Config.BlipColor);
                NativeFunction.Natives.SET_BLIP_SCALE(_blip, Config.BlipScale);
                NativeFunction.Natives.SET_BLIP_AS_FRIENDLY(_blip, true);
                _blip.Name = IsCareerDog ? "K9 " + CareerService.Current.Name : "K9";
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_K9] blip failed: " + ex.Message);
            }
        }

        private static uint _k9Group;
        private static bool _k9GroupReady;

        /// <summary>Keep the dog in a friendly group so the game does not re-tint the blip red as an enemy.</summary>
        private static void MakeFriendlyToPlayerAndCops(Ped dog)
        {
            if (dog == null || !dog.Exists()) return;
            try
            {
                NativeFunction.Natives.SET_PED_AS_ENEMY(dog, false);
                try { NativeFunction.Natives.SET_CAN_ATTACK_FRIENDLY(dog, false, false); } catch { }
                if (!_k9GroupReady)
                {
                    uint group = 0;
                    NativeFunction.Natives.ADD_RELATIONSHIP_GROUP("DELIB_K9", out group);
                    _k9Group = group;
                    _k9GroupReady = _k9Group != 0;
                }
                if (_k9GroupReady)
                    NativeFunction.Natives.SET_PED_RELATIONSHIP_GROUP_HASH(dog, _k9Group);
                Ped player = Game.LocalPlayer.Character;
                if (player != null && player.Exists())
                {
                    uint playerGroup = NativeFunction.Natives.GET_PED_RELATIONSHIP_GROUP_HASH<uint>(player);
                    if (_k9GroupReady)
                    {
                        NativeFunction.Natives.SET_RELATIONSHIP_BETWEEN_GROUPS(0, _k9Group, playerGroup);
                        NativeFunction.Natives.SET_RELATIONSHIP_BETWEEN_GROUPS(0, playerGroup, _k9Group);
                    }
                    else
                    {
                        try { dog.RelationshipGroup = player.RelationshipGroup; } catch { }
                    }
                }
                uint cop = Game.GetHashKey("COP");
                if (_k9GroupReady)
                {
                    NativeFunction.Natives.SET_RELATIONSHIP_BETWEEN_GROUPS(0, _k9Group, cop);
                    NativeFunction.Natives.SET_RELATIONSHIP_BETWEEN_GROUPS(0, cop, _k9Group);
                }
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_K9] relationship setup failed: " + ex.Message);
            }
        }

        private static void ResetFollowState()
        {
            _followTaskActive = false;
            _stuckTicks = 0;
        }

        private static void UpdateFollow(Ped player)
        {
            if (player.IsInAnyVehicle(false))
            {
                // Don't drag the dog across the map while driving; it waits until you're back on foot.
                return;
            }
            float distance = _partner.DistanceTo(player);
            if (distance <= 3.5f)
            {
                _stuckTicks = 0;
                _lastPartnerPosition = _partner.Position;
                return;
            }

            if (_partner.Position.DistanceTo(_lastPartnerPosition) < 0.3f) _stuckTicks++;
            else _stuckTicks = 0;
            _lastPartnerPosition = _partner.Position;

            if (distance > 80f || _stuckTicks >= 12)
            {
                TeleportToPlayer(player);
                return;
            }

            if (!_followTaskActive || _stuckTicks == 6)
            {
                if (_followTaskActive) _partner.Tasks.ClearImmediately();
                try
                {
                    NativeFunction.Natives.TASK_FOLLOW_TO_OFFSET_OF_ENTITY(
                        _partner, player, 0f, -1.5f, 0f, 3f, -1, 2.5f, true);
                    _followTaskActive = true;
                }
                catch (Exception ex)
                {
                    Game.LogTrivial("[DELIB_K9] Follow task failed: " + ex);
                }
            }
        }

        private static void TeleportToPlayer(Ped player)
        {
            ResetFollowState();
            _partner.Tasks.ClearImmediately();
            _partner.Position = player.Position + player.ForwardVector * -2f;
            _partner.Heading = player.Heading;
            _lastPartnerPosition = _partner.Position;
        }
    }
}