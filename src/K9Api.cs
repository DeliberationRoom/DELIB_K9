using System;
using Rage;

namespace DELIB_K9
{
    /// <summary>
    /// Public API for other plugins (DELIB_Interactions uses it through reflection, so neither
    /// plugin needs the other to be installed). Safe to call from any GameFiber.
    /// </summary>
    public static class K9Api
    {
        /// <summary>Bump when the method shapes below change.</summary>
        public const int Version = 2;

        /// <summary>True when Hanson's K9 is spawned and alive.</summary>
        public static bool IsPartnerDeployed()
        {
            return K9Partner.IsEquipped;
        }

        /// <summary>True while the dog is running a sniff.</summary>
        public static bool IsBusy()
        {
            return K9Partner.IsBusy;
        }

        /// <summary>Distance from the dog to an entity, or -1 if no dog is deployed.</summary>
        public static float PartnerDistanceTo(Entity entity)
        {
            Ped dog = K9Partner.Partner;
            if (dog == null || entity == null || !entity.Exists()) return -1f;
            return dog.DistanceTo(entity);
        }

        /// <summary>Whether a sniff on this target could start right now (dog deployed, idle, close enough, target not police).</summary>
        public static bool CanSniff(Entity target)
        {
            try
            {
                if (!K9Partner.IsEquipped || K9Partner.IsBusy || K9Partner.IsInVehicle) return false;
                if (K9Partner.Type == DogType.Bite && !Config.AllowBiteDog) return false;
                if (target == null || !target.Exists()) return false;
                Ped ped = target as Ped;
                if (ped != null && (!ped.IsHuman || ped.IsDead || ped == Game.LocalPlayer.Character || ped.IsInAnyVehicle(false))) return false;
                if (PoliceCheck.IsPolice(target)) return false;
                float distance = PartnerDistanceTo(target);
                return distance >= 0f && distance <= Config.MaxDogDistance;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>Starts a sniff on a ped. Returns false (with a notification) if it can't start.</summary>
        public static bool SniffPed(Ped ped)
        {
            return K9Partner.BeginSniff(ped, false);
        }

        /// <summary>Starts a sniff around a vehicle. Returns false (with a notification) if it can't start.</summary>
        public static bool SniffVehicle(Vehicle vehicle)
        {
            return K9Partner.BeginSniff(vehicle, false);
        }

        // ----- v2: vehicle and stay/follow -----

        /// <summary>The K9 ped, or null if none is deployed.</summary>
        public static Ped GetPartner()
        {
            return K9Partner.Partner;
        }

        public static bool IsPartnerInVehicle()
        {
            return K9Partner.IsInVehicle;
        }

        /// <summary>The vehicle the dog is riding in, or null.</summary>
        public static Vehicle GetPartnerVehicle()
        {
            return K9Partner.CurrentVehicle;
        }

        public static bool IsPartnerStaying()
        {
            return K9Partner.IsEquipped && K9Partner.Mode == PartnerMode.Staying;
        }

        /// <summary>Whether the dog could be loaded into this vehicle right now.</summary>
        public static bool CanLoadInto(Vehicle vehicle)
        {
            try { string reason; return K9Partner.CanLoadInto(vehicle, out reason); }
            catch { return false; }
        }

        /// <summary>Nearest police vehicle the dog can be loaded into, or null.</summary>
        public static Vehicle FindNearestLoadVehicle()
        {
            try { return K9Partner.FindNearestLoadVehicle(); }
            catch { return null; }
        }

        /// <summary>Dog walks to a free rear (or front passenger) door and gets in. Returns false (with a notification) if it can't start.</summary>
        public static bool LoadIntoVehicle(Vehicle vehicle)
        {
            return K9Partner.LoadIntoVehicle(vehicle ?? K9Partner.FindNearestLoadVehicle());
        }

        /// <summary>Lets the dog out of its vehicle. Returns false (with a notification) if it can't start.</summary>
        public static bool ExitVehicle()
        {
            return K9Partner.ExitVehicle();
        }

        /// <summary>Follow if staying, stay if following. Returns true if the dog is now staying.</summary>
        public static bool ToggleStayFollow()
        {
            return K9Partner.ToggleStayFollow();
        }
    }
}