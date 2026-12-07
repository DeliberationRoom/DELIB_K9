using System;
using System.Collections.Generic;
using System.Drawing;
using LSPD_First_Response.Mod.API;
using Rage;
using Rage.Attributes;
using Rage.Native;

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

        internal static bool IsEquipped
        {
            get { return _partner != null && _partner.Exists() && !_partner.IsDead; }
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
                Game.DisplayNotification("~b~DELIB K9~w~: still in the vehicle. It will follow when you unload it.");
                return;
            }
            CancelTask();
            _biteTarget = null;
            _mode = PartnerMode.Following;
            ResetFollowState();
            _partner.Tasks.ClearImmediately();
            Game.DisplayNotification("~b~DELIB K9~w~: Following.");
        }

        [ConsoleCommand("Makes the DELIB_K9 partner stay at the current position.")]
        public static void DELIB_K9_Stay()
        {
            if (!IsEquipped) { Game.Console.Print("DELIB_K9: no partner equipped."); return; }
            if (IsInVehicle)
            {
                _mode = PartnerMode.Staying;
                Game.DisplayNotification("~b~DELIB K9~w~: staying in the vehicle.");
                return;
            }
            CancelTask();
            _biteTarget = null;
            _mode = PartnerMode.Staying;
            ResetFollowState();
            _stayPosition = _partner.Position;
            _partner.Tasks.ClearImmediately();
            try { NativeFunction.Natives.TASK_STAND_STILL(_partner, -1); } catch { }
            Game.DisplayNotification("~b~DELIB K9~w~: Staying.");
        }

        [ConsoleCommand("Releases the currently bitten suspect.")]
        public static void DELIB_K9_Release()
        {
            if (!IsEquipped) { Game.Console.Print("DELIB_K9: no partner equipped."); return; }
            _biteTarget = null;
            _partner.Tasks.ClearImmediately();
            _mode = PartnerMode.Following;
            ResetFollowState();
            Game.DisplayNotification("~b~DELIB K9~w~ released. The suspect may move away.");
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
                Game.DisplayNotification("~y~DELIB_K9~w~ already has one partner equipped.");
                return;
            }
            // Clean up a dead or stale partner before spawning a new one.
            Remove();

            var model = new Model(type == DogType.Bite ? "a_c_shepherd" : "a_c_retriever");
            if (!model.IsValid)
            {
                Game.DisplayNotification("~r~DELIB_K9~w~: dog model is not available.");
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
            _mode = PartnerMode.Following;
            _biteTarget = null;
            ResetFollowState();
            _lastPartnerPosition = _partner.Position;
            _partner.BlockPermanentEvents = true;
            _partner.Health = _partner.MaxHealth;
            MakeFriendlyToPlayerAndCops(_partner);
            ApplyBlip();

            Fibers.SafeAbort(ref _fiber);
            _fiber = GameFiber.StartNew(UpdateLoop, "DELIB_K9 partner");
            Game.DisplayNotification(type == DogType.Bite
                ? "~b~DELIB_K9~w~: German Shepherd bite K9 equipped."
                : "~b~DELIB_K9~w~: Labrador drug K9 equipped.");
        }

        internal static void Remove()
        {
            Ped protectedPed = _protectedTarget;
            _sendToken++;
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
                Game.DisplayNotification("~y~DELIB_K9~w~: equip the Labrador drug K9 for searches.");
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
                Game.DisplayNotification("~y~DELIB K9~w~: no K9 partner deployed.");
                return false;
            }
            if (_dogType != DogType.Drug)
            {
                Game.DisplayNotification("~y~DELIB K9~w~: sniff is only available with the Labrador drug K9.");
                return false;
            }
            if (IsBusy)
            {
                Game.DisplayNotification("~y~DELIB K9~w~: the dog is already busy.");
                return false;
            }
            if (IsInVehicle)
            {
                Game.DisplayNotification("~y~DELIB K9~w~: let the dog out of the vehicle first.");
                return false;
            }
            if (target == null || !target.Exists()) return false;
            if (PoliceCheck.IsPolice(target))
            {
                Game.DisplayNotification("~y~DELIB K9~w~: won't sniff police officers or police vehicles.");
                return false;
            }
            if (_partner.DistanceTo(target) > Config.MaxDogDistance)
            {
                Game.DisplayNotification("~y~DELIB K9~w~: the dog is too far away. Bring it closer first.");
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
            Game.DisplayNotification("~b~DELIB K9~w~: sniffing the " + kind + "...");

            if (ped != null)
            {
                if (!GoToEntity(ped, 1.2f, 15000))
                {
                    Game.DisplayNotification("~y~DELIB K9~w~: the dog couldn't reach the person.");
                    return;
                }
                try { NativeFunction.Natives.TASK_TURN_PED_TO_FACE_ENTITY(_partner, ped, 1000); } catch { }
                GameFiber.Sleep(800);
                PlaySniff(2500);
            }
            else if (vehicle != null)
            {
                foreach (Vector3 point in SniffPoints(vehicle))
                {
                    if (!vehicle.Exists() || !IsEquipped) return;
                    GoToCoord(point, 0.6f, 9000);
                    try { NativeFunction.Natives.TASK_TURN_PED_TO_FACE_ENTITY(_partner, vehicle, 700); } catch { }
                    GameFiber.Sleep(500);
                    PlaySniff(1300);
                }
            }
            else return;

            if (!IsEquipped || !target.Exists()) return;

            string found;
            bool hasContraband = ped != null
                ? PRBridge.PedHasSniffableItems(ped, Config.DetectWeapons, out found)
                : PRBridge.VehicleHasSniffableItems(vehicle, Config.DetectWeapons, out found);
            bool falseAlert = !hasContraband && Rng.Next(100) < Config.FalseAlertPercent;
            bool alert = hasContraband || falseAlert;

            Game.LogTrivial("[DELIB_K9] Sniff " + kind + ": contraband=" + hasContraband +
                (hasContraband ? " (" + found + ")" : "") + ", falseAlert=" + falseAlert);

            if (alert)
            {
                Indicate();
                Game.DisplayNotification("~r~DELIB K9 ALERT~w~: the dog gave a positive indication on the " + kind + ". Search it.");
                if (Config.AlertSitSeconds > 0) GameFiber.Sleep(Config.AlertSitSeconds * 1000);
            }
            else
            {
                Game.DisplayNotification("~b~DELIB K9~w~: no indication on the " + kind + ".");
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
                Game.DisplayNotification("~y~DELIB_K9~w~: equip the German Shepherd bite K9.");
                return;
            }
            if (target == null || !target.Exists() || target.IsDead)
            {
                Game.DisplayNotification("~y~DELIB_K9~w~: no valid suspect targeted.");
                return;
            }
            if (target == Game.LocalPlayer.Character || target == _partner)
            {
                Game.DisplayNotification("~y~DELIB_K9~w~: cannot target the player or the K9.");
                return;
            }
            if (IsInVehicle)
            {
                Game.DisplayNotification("~y~DELIB K9~w~: let the dog out of the vehicle first.");
                return;
            }

            CancelTask();
            _biteTarget = target;
            _mode = PartnerMode.Staying; // do not resume heel-follow mid-apprehend
            ResetFollowState();
            _busy = true;
            int token = ++_sendToken;
            _taskFiber = GameFiber.StartNew(delegate { RunApprehend(target, token); }, "DELIB_K9 apprehend");
            Game.DisplayNotification("~r~DELIB K9~w~: Sending the K9 after the suspect.");
        }

        private static int _sendToken;
        private static Ped _protectedTarget;
        private static int _meleeModDepth;

        /// <summary>
        /// Send: clear follow/stay, sprint straight to the chosen subject, engage, hold (suspect health is
        /// kept above a floor so the bite is a hold, not a kill), then hand the held suspect to Policing
        /// Redefined once the player is close. Stays on the suspect until Recall, arrest, or death.
        /// </summary>
        private static void RunApprehend(Ped target, int token)
        {
            bool endedNaturally = false;
            bool protectedApplied = false;
            try
            {
                if (!IsEquipped || target == null || !target.Exists()) return;
                ApplyKillProtection(target);
                protectedApplied = true;
                PrepareDogForAttack(target);
                _partner.Tasks.ClearImmediately();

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
                if (distance > 2.0f)
                {
                    try { NativeFunction.Natives.TASK_GO_TO_ENTITY(_partner, target, -1, 0.8f, 3.0f, 1073741824, 0); }
                    catch (Exception ex) { Game.LogTrivial("[DELIB_K9] send go-to failed: " + ex.Message); }
                    int deadline = Environment.TickCount + 20000;
                    int lastRetask = Environment.TickCount;
                    float before = _partner.DistanceTo(target);
                    while (IsEquipped && target.Exists() && Environment.TickCount < deadline)
                    {
                        ClampSuspectHealth(target);
                        if (target.IsDead)
                        {
                            Game.LogTrivial("[DELIB_K9] send: suspect died during approach handle=" + target.Handle + " " + PedHealth(target));
                            return;
                        }
                        float nowDist = _partner.DistanceTo(target);
                        if (nowDist <= 2.2f) break;
                        GameFiber.Yield();
                        if (!IsEquipped || !target.Exists()) return;
                        int now = Environment.TickCount;
                        if (unchecked(now - lastRetask) >= 250)
                        {
                            float after = _partner.DistanceTo(target);
                            if (after > before + 0.4f && _partner.Speed < 1f)
                            {
                                Game.LogTrivial("[DELIB_K9] send: dog not closing (" + before.ToString("0.0") + " -> " + after.ToString("0.0") + "); retasking go-to.");
                                try { _partner.Tasks.ClearImmediately(); } catch { }
                                try { NativeFunction.Natives.TASK_GO_TO_ENTITY(_partner, target, -1, 0.8f, 3.0f, 1073741824, 0); } catch { }
                            }
                            before = after;
                            lastRetask = now;
                        }
                    }
                }
                if (!IsEquipped || !target.Exists() || target.IsDead) return;

                try { _partner.Tasks.ClearImmediately(); } catch { }
                PrepareDogForAttack(target);
                try { NativeFunction.Natives.TASK_COMBAT_PED(_partner, target, 0, 16); }
                catch (Exception ex) { Game.LogTrivial("[DELIB_K9] send combat failed: " + ex.Message); }
                Game.LogTrivial("[DELIB_K9] send engaged handle=" + target.Handle
                    + " dist=" + _partner.DistanceTo(target).ToString("0.0")
                    + " " + PedHealth(target)
                    + " state=" + DogState());

                bool held = false;
                int contactMs = 0;
                int lastTick = Environment.TickCount;
                int lastHandoff = 0;
                bool refusedNotified = false;
                while (IsEquipped && _biteTarget == target && target.Exists())
                {
                    ClampSuspectHealth(target);
                    if (target.IsDead)
                    {
                        Game.LogTrivial("[DELIB_K9] send: suspect handle=" + target.Handle + " is dead; " + PedHealth(target) + "; ending send.");
                        Game.DisplayNotification("~y~DELIB K9~w~: the suspect is down. Partner released.");
                        endedNaturally = true;
                        break;
                    }
                    bool cuffed = false;
                    try { cuffed = Functions.IsPedArrested(target) || Functions.IsPedGettingArrested(target); } catch { }
                    cuffed = cuffed || PRBridge.IsPedArrested(target);
                    if (cuffed)
                    {
                        Game.LogTrivial("[DELIB_K9] send: suspect handle=" + target.Handle + " is arrested; " + PedHealth(target) + "; releasing the K9.");
                        Game.DisplayNotification("~g~DELIB K9~w~: suspect secured. Partner released.");
                        endedNaturally = true;
                        break;
                    }

                    int now = Environment.TickCount;
                    int dt = now - lastTick;
                    lastTick = now;
                    float dist = _partner.DistanceTo(target);
                    bool ragdoll = false;
                    try { ragdoll = NativeFunction.Natives.IS_PED_RAGDOLL<bool>(target); } catch { }
                    if (dist <= 2.8f) contactMs += dt; else contactMs = 0;

                    if (!held && (contactMs >= 1500 || (ragdoll && dist <= 4f)))
                    {
                        held = true;
                        BeginBarkAndHold(target);
                        Game.LogTrivial("[DELIB_K9] send: HOLD handle=" + target.Handle + " dist=" + dist.ToString("0.0")
                            + " ragdoll=" + ragdoll + " " + PedHealth(target));
                        Game.DisplayNotification("~b~DELIB K9~w~: suspect held. Walk up to make the arrest, or Recall.");
                    }
                    else if (held && dist > 6f && !ragdoll)
                    {
                        held = false;
                        contactMs = 0;
                        Game.LogTrivial("[DELIB_K9] send: hold lost handle=" + target.Handle + " dist=" + dist.ToString("0.0")
                            + " " + PedHealth(target));
                    }

                    Ped player = Game.LocalPlayer.Character;
                    if (held && player != null && player.Exists() && player.DistanceTo(target) <= Config.HandoffRange
                        && unchecked(now - lastHandoff) >= 3000)
                    {
                        lastHandoff = now;
                        // Combat must already be stopped so a leftover bite cannot land after we restore proofs.
                        BeginBarkAndHold(target);
                        bool ok = PRBridge.SetPedAsArrested(target);
                        if (ok)
                        {
                            int waitUntil = Environment.TickCount + 600;
                            while (Environment.TickCount < waitUntil)
                            {
                                ClampSuspectHealth(target);
                                GameFiber.Yield();
                            }
                            ok = target.Exists() && (PRBridge.IsPedArrested(target) || Functions.IsPedArrested(target));
                        }
                        Game.LogTrivial("[DELIB_K9] send: handoff to PR handle=" + target.Handle + " accepted=" + ok
                            + " playerDist=" + player.DistanceTo(target).ToString("0.0")
                            + " " + PedHealth(target));
                        if (ok)
                        {
                            Game.DisplayNotification("~g~DELIB K9~w~: handed the suspect to Policing Redefined (arrested). Partner released.");
                            endedNaturally = true;
                            break;
                        }
                        if (!refusedNotified)
                        {
                            refusedNotified = true;
                            Game.DisplayNotification("~y~DELIB K9~w~: Policing Redefined refused the handoff. Holding until Recall.");
                        }
                    }

                    if (!held)
                    {
                        bool inCombat = false;
                        try { inCombat = NativeFunction.Natives.IS_PED_IN_COMBAT<bool>(_partner, target); } catch { }
                        if (!inCombat)
                        {
                            PrepareDogForAttack(target);
                            try { NativeFunction.Natives.TASK_COMBAT_PED(_partner, target, 0, 16); } catch { }
                        }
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
                if (token == _sendToken)
                {
                    _busy = false;
                    ClearHate();
                    if (IsEquipped && _biteTarget == target)
                    {
                        _biteTarget = null;
                        try { _partner.Tasks.ClearImmediately(); } catch { }
                        _mode = PartnerMode.Following;
                        ResetFollowState();
                        if (endedNaturally) Game.LogTrivial("[DELIB_K9] send finished; dog returned to follow. " + PedHealth(target));
                    }
                }
                if (protectedApplied) RestoreKillProtection(target);
            }
        }

        private static string PedHealth(Ped p)
        {
            try
            {
                if (p == null || !p.Exists()) return "health=gone";
                return "health=" + p.Health + "/" + p.MaxHealth + " dead=" + p.IsDead;
            }
            catch { return "health=?"; }
        }

        /// <summary>Invincible + melee proofs + no critical hits + low AI melee damage, for the whole Send.</summary>
        private static void ApplyKillProtection(Ped target)
        {
            if (target == null || !target.Exists()) return;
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
                if (!target.Exists()) return;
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
                if (target != null && target.Exists())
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

        /// <summary>Stop attacking a downed/held suspect and stay next to them.</summary>
        private static void BeginBarkAndHold(Ped target)
        {
            if (!IsEquipped || target == null || !target.Exists()) return;
            try { _partner.Tasks.ClearImmediately(); } catch { }
            try { NativeFunction.Natives.CLEAR_PED_TASKS_IMMEDIATELY(_partner); } catch { }
            try
            {
                NativeFunction.Natives.TASK_FOLLOW_TO_OFFSET_OF_ENTITY(_partner, target, 0.9f, 0.0f, 0.0f, 1.0f, -1, 0.8f, true);
            }
            catch { }
            try { NativeFunction.Natives.TASK_LOOK_AT_ENTITY(_partner, target, -1, 2048, 2); } catch { }
            try { NativeFunction.Natives.PLAY_ANIMAL_VOCALIZATION(_partner, 3, "BARK"); } catch { }
        }


        /// <summary>
        /// Recall: stop the chase/hold (or a sniff), clear combat, return to follow and let the suspect go
        /// (an already-arrested suspect stays arrested). Safe to call any time.
        /// </summary>
        internal static bool Recall()
        {
            if (!IsEquipped)
            {
                Game.DisplayNotification("~y~DELIB_K9~w~: no K9 deployed.");
                return false;
            }
            if (IsInVehicle)
            {
                Game.DisplayNotification("~b~DELIB K9~w~: the K9 is in the vehicle; nothing to recall.");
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
            RestoreKillProtection(target);
            _sendToken++;           // an aborted send fiber must not touch state after this
            CancelTask();
            _biteTarget = null;
            try { _partner.Tasks.ClearImmediately(); } catch { }
            ClearHate();
            _mode = PartnerMode.Following;
            ResetFollowState();
            Game.LogTrivial("[DELIB_K9] recall: target " + desc + "; combat cleared, dog following.");
            Game.DisplayNotification("~b~DELIB K9~w~: recalled. Following.");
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
                NativeFunction.Natives.SET_CAN_ATTACK_FRIENDLY(_partner, true, false);
                NativeFunction.Natives.SET_PED_AS_ENEMY(_partner, false);
                try { NativeFunction.Natives.REGISTER_TARGET(_partner, target); } catch { }
                // Hate this subject only: give the dog a one-way Hate toward the target's group
                // would mark every civilian, so we use a dedicated temporary group on the dog side
                // and a one-target register. Also set the ped-to-ped relationship via a private group.
                HateTarget(target);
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
            while (_partner != null && _partner.Exists())
            {
                Ped player = Game.LocalPlayer.Character;
                if (player == null || !player.Exists())
                {
                    GameFiber.Sleep(500);
                    continue;
                }

                if (_partner.IsDead)
                {
                    HandlePartnerDeath();
                    return;
                }

                ApplyBlip();
                if (_biteTarget == null && _partner != null && _partner.Exists())
                    MakeFriendlyToPlayerAndCops(_partner);

                if (IsBusy)
                {
                    // A sniff / load / exit / apprehend fiber owns the dog's tasks right now.
                }
                else if (_vehicle != null)
                {
                    MaintainInVehicle(player);
                }
                else if (_biteTarget != null && _biteTarget.Exists())
                {
                    bool cuffed = false;
                    try { cuffed = Functions.IsPedArrested(_biteTarget) || Functions.IsPedGettingArrested(_biteTarget); } catch { }
                    cuffed = cuffed || PRBridge.IsPedArrested(_biteTarget);
                    if (cuffed || _biteTarget.IsDead)
                    {
                        _biteTarget = null;
                        _partner.Tasks.ClearImmediately();
                        _mode = PartnerMode.Following;
                        ResetFollowState();
                        Game.DisplayNotification("~g~DELIB K9~w~: suspect secured. Partner released.");
                    }
                    else
                    {
                        // Only re-issue combat if the dog dropped it; re-tasking every tick makes it stutter.
                        bool inCombat = false;
                        try { inCombat = NativeFunction.Natives.IS_PED_IN_COMBAT<bool>(_partner, _biteTarget); } catch { }
                        if (!inCombat)
                        {
                            try { NativeFunction.Natives.TASK_COMBAT_PED(_partner, _biteTarget, 0, 16); } catch { }
                        }
                    }
                }
                else
                {
                    _biteTarget = null;
                    if (_mode == PartnerMode.Following) UpdateFollow(player);
                }

                GameFiber.Sleep(500);
            }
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
            _mode = PartnerMode.Following;
            ClearVehicleState();
            Game.DisplayNotification("~r~DELIB_K9~w~: your K9 partner is down. You can equip a new partner.");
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
                _blip.Name = "K9";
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