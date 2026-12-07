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
        public const int Version = 1;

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
                if (!K9Partner.IsEquipped || K9Partner.IsBusy) return false;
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
    }
}