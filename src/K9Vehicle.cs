using System;
using Rage;
using Rage.Attributes;
using Rage.Native;

namespace DELIB_K9
{
    /// <summary>Loading the K9 into a vehicle, keeping it seated while you drive, and letting it out.</summary>
    internal static partial class K9Partner
    {
        // Same dictionary Policing Redefined uses for its K9 units (get_in / sit / get_out).
        private const string InVehicleDict = "creatures@rottweiler@in_vehicle@std_car";

        private static Vehicle _vehicle;
        private static int _seat = -2;
        private static uint _lastSitCheck;

        internal static bool IsInVehicle
        {
            get { return IsEquipped && _vehicle != null; }
        }

        internal static Vehicle CurrentVehicle
        {
            get { return IsInVehicle && _vehicle.Exists() ? _vehicle : null; }
        }

        private static void ClearVehicleState()
        {
            _vehicle = null;
            _seat = -2;
        }

        [ConsoleCommand("Loads the DELIB_K9 partner into the nearest police vehicle (works from outside).")]
        public static void DELIB_K9_LoadVehicle()
        {
            LoadIntoVehicle(FindNearestLoadVehicle());
        }

        [ConsoleCommand("Lets the DELIB_K9 partner out of the vehicle.")]
        public static void DELIB_K9_ExitVehicle()
        {
            ExitVehicle();
        }

        /// <summary>
        /// The dog only rides in police / emergency units: GTA's police flag or vehicle class 18 (Emergency).
        /// Stricter than PoliceCheck.IsPoliceVehicle, which also accepts model-name guesses.
        /// </summary>
        internal static bool IsK9CapableVehicle(Vehicle v)
        {
            if (v == null || !v.Exists()) return false;
            try { if (v.IsPoliceVehicle) return true; } catch { }
            try { return NativeFunction.Natives.GET_VEHICLE_CLASS<int>(v) == 18; }
            catch { return false; }
        }

        private const string NoPoliceVehicleText = "no police or emergency vehicle nearby.";

        private static bool IsUnsuitableVehicle(Vehicle v)
        {
            try
            {
                if (v.IsBike || v.IsBicycle) return true;
                int cls = NativeFunction.Natives.GET_VEHICLE_CLASS<int>(v);
                return cls == 8 || cls == 13 || cls == 14 || cls == 15 || cls == 16 || cls == 21;
            }
            catch { return true; }
        }

        /// <summary>Rear seats first (1 = rear left, 2 = rear right), then the front passenger seat.</summary>
        private static int FindSeat(Vehicle v)
        {
            try
            {
                int passengers = NativeFunction.Natives.GET_VEHICLE_MAX_NUMBER_OF_PASSENGERS<int>(v);
                foreach (int seat in new[] { 1, 2, 0 })
                    if (passengers > seat && v.IsSeatFree(seat)) return seat;
            }
            catch { }
            return -2;
        }

        /// <summary>
        /// Nearest police vehicle the dog can ride in, within MaxDogDistance of the dog (or the player
        /// if the dog isn't out). Prefers the player's current/last vehicle when it's a valid police unit.
        /// </summary>
        internal static Vehicle FindNearestLoadVehicle()
        {
            Ped player = Game.LocalPlayer.Character;
            if (player == null || !player.Exists()) return null;
            Vector3 origin = IsEquipped ? _partner.Position : player.Position;
            float range = Config.MaxDogDistance;

            Vehicle preferred = null;
            try { preferred = player.CurrentVehicle ?? player.LastVehicle; } catch { }
            if (preferred != null && preferred.Exists() && !preferred.IsDead &&
                IsK9CapableVehicle(preferred) && !IsUnsuitableVehicle(preferred) &&
                FindSeat(preferred) != -2 && preferred.Position.DistanceTo(origin) <= range)
                return preferred;

            Vehicle best = null;
            float bestDist = float.MaxValue;
            foreach (Entity e in World.GetEntities(origin, range, GetEntitiesFlags.ConsiderAllVehicles))
            {
                Vehicle v = e as Vehicle;
                if (v == null || !v.Exists() || v.IsDead || !IsK9CapableVehicle(v) || IsUnsuitableVehicle(v)) continue;
                if (FindSeat(v) == -2) continue;
                float dist = v.Position.DistanceTo(origin);
                if (dist < bestDist) { bestDist = dist; best = v; }
            }
            return best;
        }

        internal static bool CanLoadInto(Vehicle v, out string reason)
        {
            reason = null;
            if (!IsEquipped) { reason = "no K9 partner deployed."; return false; }
            if (IsBusy) { reason = "the dog is busy."; return false; }
            if (IsInVehicle) { reason = "the dog is already in a vehicle."; return false; }
            if (_biteTarget != null && _biteTarget.Exists()) { reason = "the dog is on a bite. Release it first."; return false; }
            if (v == null || !v.Exists() || v.IsDead) { reason = NoPoliceVehicleText; return false; }
            if (!IsK9CapableVehicle(v)) { reason = "the dog only rides in police or emergency vehicles."; return false; }
            if (IsUnsuitableVehicle(v)) { reason = "the dog can't ride in that vehicle."; return false; }
            if (FindSeat(v) == -2) { reason = "no free seat for the dog."; return false; }
            if (_partner.DistanceTo(v) > Config.MaxDogDistance) { reason = "the dog is too far from the vehicle."; return false; }
            return true;
        }

        internal static bool LoadIntoVehicle(Vehicle v)
        {
            string reason;
            if (!CanLoadInto(v, out reason))
            {
                Game.LogTrivial("[DELIB_K9] load refused: " + reason);
                Game.DisplayNotification("~y~DELIB K9~w~: " + reason);
                return false;
            }
            Game.LogTrivial("[DELIB_K9] load starting into " + v.Model.Name + " seat " + FindSeat(v) + ".");
            int seat = FindSeat(v);
            _busy = true;
            _biteTarget = null;
            ResetFollowState();
            Fibers.SafeAbort(ref _taskFiber);
            _taskFiber = GameFiber.StartNew(delegate
            {
                try { RunLoad(v, seat); }
                catch (System.Threading.ThreadAbortException) { }
                catch (Exception ex) { Game.LogTrivial("[DELIB_K9] load into vehicle failed: " + ex); }
                finally { _busy = false; ResetFollowState(); }
            }, "DELIB_K9 load vehicle");
            return true;
        }

        private static int DoorForSeat(int seat)
        {
            switch (seat)
            {
                case 0: return 1; // front right
                case 1: return 2; // rear left
                case 2: return 3; // rear right
                default: return -1;
            }
        }

        private static string BoneForDoor(int door)
        {
            switch (door)
            {
                case 1: return "door_pside_f";
                case 2: return "door_dside_r";
                case 3: return "door_pside_r";
                default: return null;
            }
        }

        /// <summary>A spot on the ground just outside the seat's door.</summary>
        private static Vector3 DoorSpot(Vehicle v, int seat, float outward)
        {
            Vector3 min, max;
            v.Model.GetDimensions(out min, out max);
            bool left = seat == 1;
            float x = left ? min.X - outward : max.X + outward;
            float y = seat == 0 ? max.Y * 0.1f : min.Y * 0.25f;
            try
            {
                string bone = BoneForDoor(DoorForSeat(seat));
                int index = bone == null ? -1 : NativeFunction.Natives.GET_ENTITY_BONE_INDEX_BY_NAME<int>(v, bone);
                if (index != -1)
                {
                    Vector3 world = NativeFunction.Natives.GET_WORLD_POSITION_OF_ENTITY_BONE<Vector3>(v, index);
                    Vector3 local = NativeFunction.Natives.GET_OFFSET_FROM_ENTITY_GIVEN_WORLD_COORDS<Vector3>(v, world.X, world.Y, world.Z);
                    y = local.Y - 0.5f; // the door opening is just behind its hinge
                }
            }
            catch { }
            return v.GetOffsetPosition(new Vector3(x, y, 0f));
        }

        private static float AnimSeconds(string dict, string clip, float fallback)
        {
            try
            {
                float d = NativeFunction.Natives.GET_ANIM_DURATION<float>(dict, clip);
                if (d > 0.05f) return d;
            }
            catch { }
            return fallback;
        }

        /// <summary>Puts the dog in a seat and stops the game ejecting the animal ped.</summary>
        private static bool SeatDog(Vehicle v, int seat)
        {
            if (!IsEquipped || v == null || !v.Exists()) return false;
            try
            {
                _partner.BlockPermanentEvents = true;
                NativeFunction.Natives.SET_PED_CAN_RAGDOLL(_partner, false);
                NativeFunction.Natives.SET_PED_CAN_BE_KNOCKED_OFF_VEHICLE(_partner, 1); // never
                NativeFunction.Natives.SET_PED_CONFIG_FLAG(_partner, 32, false);  // don't fly through windscreen
                NativeFunction.Natives.SET_PED_CONFIG_FLAG(_partner, 281, true);  // die in vehicle? keep seated on crash
                NativeFunction.Natives.SET_PED_KEEP_TASK(_partner, true);
            }
            catch { }
            try { NativeFunction.Natives.SET_PED_INTO_VEHICLE(_partner, v, seat); } catch { }
            GameFiber.Sleep(100);
            if (!_partner.IsInVehicle(v, false))
            {
                try { _partner.WarpIntoVehicle(v, seat); } catch { }
                GameFiber.Sleep(100);
            }
            return _partner.Exists() && v.Exists() && _partner.IsInVehicle(v, false);
        }

        private static void PlaySit()
        {
            if (!IsEquipped || !LoadDict(InVehicleDict)) return;
            // Flag 1 = loop so the sit pose holds while driving.
            try { NativeFunction.Natives.TASK_PLAY_ANIM(_partner, InVehicleDict, "sit", 2f, -2f, -1, 1, 0f, false, false, false); } catch { }
        }

        private static void RunLoad(Vehicle v, int seat)
        {
            _partner.Tasks.ClearImmediately();
            Game.DisplayNotification("~b~DELIB K9~w~: loading the dog into the vehicle...");
            Vector3 spot = DoorSpot(v, seat, 0.9f);
            GoToCoord(spot, 0.6f, 12000);
            if (!IsEquipped || !v.Exists() || v.IsDead) return;
            if (!v.IsSeatFree(seat))
            {
                seat = FindSeat(v);
                if (seat == -2) { Game.DisplayNotification("~y~DELIB K9~w~: no free seat for the dog."); return; }
            }

            int door = DoorForSeat(seat);
            bool doorValid = false;
            try { doorValid = door >= 0 && NativeFunction.Natives.GET_IS_DOOR_VALID<bool>(v, door); } catch { }
            if (doorValid)
            {
                try { NativeFunction.Natives.SET_VEHICLE_DOOR_OPEN(v, door, false, false); } catch { }
                try { NativeFunction.Natives.TASK_TURN_PED_TO_FACE_ENTITY(_partner, v, 800); } catch { }
                GameFiber.Sleep(800);
            }
            if (!IsEquipped || !v.Exists()) return;

            // Animal peds can't use TASK_ENTER_VEHICLE. Warp/SET_PED_INTO_VEHICLE, then the sit
            // loop — do NOT play "get_in" after seating; that clip is an enter-from-outside anim
            // and kicks the dog back out.
            if (!SeatDog(v, seat))
            {
                Game.LogTrivial("[DELIB_K9] load: SET_PED_INTO_VEHICLE / warp failed for seat " + seat + ".");
                Game.DisplayNotification("~r~DELIB K9~w~: couldn't seat the dog.");
                return;
            }
            PlaySit();
            if (doorValid && v.Exists())
            {
                GameFiber.Sleep(300);
                try { NativeFunction.Natives.SET_VEHICLE_DOOR_SHUT(v, door, false); } catch { }
            }

            if (IsEquipped && v.Exists() && _partner.IsInVehicle(v, false))
            {
                _vehicle = v;
                _seat = seat;
                Game.LogTrivial("[DELIB_K9] load: dog seated in " + v.Model.Name + " seat " + seat + ".");
                Game.DisplayNotification("~g~DELIB K9~w~: dog loaded. It stays in the vehicle until you let it out.");
            }
            else
            {
                Game.LogTrivial("[DELIB_K9] load: ped was not IsInVehicle after seating.");
                Game.DisplayNotification("~r~DELIB K9~w~: couldn't seat the dog.");
            }
        }

        /// <summary>Runs from the partner loop while the dog rides along: keep it seated and sitting.</summary>
        private static void MaintainInVehicle(Ped player)
        {
            if (_vehicle == null) return;
            if (!_vehicle.Exists() || _vehicle.IsDead)
            {
                ClearVehicleState();
                _mode = PartnerMode.Following;
                ResetFollowState();
                try { _partner.Tasks.ClearImmediately(); } catch { }
                if (player != null && player.Exists()) TeleportToPlayer(player);
                Game.DisplayNotification("~y~DELIB K9~w~: the vehicle is gone; the dog is back with you.");
                return;
            }
            if (!_partner.IsInVehicle(_vehicle, false))
            {
                if (_seat != -2 && _vehicle.IsSeatFree(_seat) && SeatDog(_vehicle, _seat))
                {
                    PlaySit();
                }
                else
                {
                    Game.LogTrivial("[DELIB_K9] load: dog left the vehicle and couldn't be reseated (seat=" + _seat + ").");
                    ClearVehicleState();
                    ResetFollowState();
                    return;
                }
            }
            if (Game.GameTime - _lastSitCheck > 2000)
            {
                _lastSitCheck = Game.GameTime;
                bool sitting = false;
                try { sitting = NativeFunction.Natives.IS_ENTITY_PLAYING_ANIM<bool>(_partner, InVehicleDict, "sit", 3); } catch { }
                if (!sitting) PlaySit();
            }
        }

        internal static bool ExitVehicle()
        {
            if (!IsInVehicle)
            {
                Game.DisplayNotification("~y~DELIB K9~w~: the dog isn't in a vehicle.");
                return false;
            }
            if (IsBusy)
            {
                Game.DisplayNotification("~y~DELIB K9~w~: the dog is busy.");
                return false;
            }
            Vehicle v = _vehicle;
            int seat = _seat;
            _busy = true;
            Fibers.SafeAbort(ref _taskFiber);
            _taskFiber = GameFiber.StartNew(delegate
            {
                try { RunExit(v, seat); }
                catch (System.Threading.ThreadAbortException) { }
                catch (Exception ex) { Game.LogTrivial("[DELIB_K9] exit vehicle failed: " + ex); }
                finally { _busy = false; ResetFollowState(); }
            }, "DELIB_K9 exit vehicle");
            return true;
        }

        private static void RunExit(Vehicle v, int seat)
        {
            int door = DoorForSeat(seat);
            bool doorValid = false;
            if (v != null && v.Exists())
            {
                try { doorValid = door >= 0 && NativeFunction.Natives.GET_IS_DOOR_VALID<bool>(v, door); } catch { }
                if (doorValid)
                {
                    try { NativeFunction.Natives.SET_VEHICLE_DOOR_OPEN(v, door, false, false); } catch { }
                    GameFiber.Sleep(400);
                }
                if (LoadDict(InVehicleDict))
                {
                    try { NativeFunction.Natives.TASK_PLAY_ANIM(_partner, InVehicleDict, "get_out", 4f, -2f, -1, 0, 0f, false, false, false); } catch { }
                    GameFiber.Sleep((int)(Math.Min(2.0f, AnimSeconds(InVehicleDict, "get_out", 1.0f)) * 1000));
                }
            }
            if (!IsEquipped) return;

            Vector3 spot = v != null && v.Exists() ? DoorSpot(v, seat, 0.8f) : Game.LocalPlayer.Character.Position;
            _partner.Tasks.ClearImmediately(); // takes the dog out of the seat
            try
            {
                float groundZ;
                if (NativeFunction.Natives.GET_GROUND_Z_FOR_3D_COORD<bool>(spot.X, spot.Y, spot.Z + 1.5f, out groundZ, false, false))
                    spot = new Vector3(spot.X, spot.Y, groundZ);
            }
            catch { }
            _partner.Position = spot;
            if (v != null && v.Exists()) _partner.Heading = v.Heading + (seat == 1 ? 90f : -90f);
            _lastPartnerPosition = _partner.Position;
            ClearVehicleState();

            if (doorValid && v.Exists())
            {
                GameFiber.Sleep(700);
                try { NativeFunction.Natives.SET_VEHICLE_DOOR_SHUT(v, door, false); } catch { }
            }
            if (_mode == PartnerMode.Staying)
            {
                _stayPosition = _partner.Position;
                try { NativeFunction.Natives.TASK_STAND_STILL(_partner, -1); } catch { }
                Game.DisplayNotification("~b~DELIB K9~w~: dog is out and staying.");
            }
            else
            {
                Game.DisplayNotification("~b~DELIB K9~w~: dog is out and following.");
            }
        }

        /// <summary>Follow if staying, stay if following. Returns true if the dog is now staying.</summary>
        internal static bool ToggleStayFollow()
        {
            if (!IsEquipped) { Game.DisplayNotification("~y~DELIB K9~w~: no K9 partner deployed."); return false; }
            if (_mode == PartnerMode.Staying) { DELIB_K9_Follow(); return false; }
            DELIB_K9_Stay();
            return true;
        }
    }
}