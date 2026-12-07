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
        public const int Version = 3;

        /// <summary>
        /// True when a K9 is spawned and alive. Uses the render-safe cached flag (no native ped reads).
        /// </summary>
        public static bool IsEquipped()
        {
            return K9Partner.IsEquippedCached;
        }

        /// <summary>True when Hanson's K9 is spawned and alive.</summary>
        public static bool IsPartnerDeployed()
        {
            return IsEquipped();
        }

        /// <summary>True when the Labrador drug K9 is deployed. Sniff is drug-dog only.</summary>
        public static bool IsDrugPartner()
        {
            return K9Partner.IsEquipped && K9Partner.Type == DogType.Drug;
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
                if (K9Partner.Type != DogType.Drug) return false;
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
        // ----- v3: self-menu hooks (Interactions Shift+Alt menu). Track/Send/Recall are stubs for now. -----

        /// <summary>Capability bits returned by <see cref="GetCapabilities"/>. A bit is only set once the feature is really built.</summary>
        public const int CapTrack = 1;
        public const int CapSend = 2;
        public const int CapRecall = 4;

        /// <summary>Which of Track / Send / Recall are implemented. 0 until they ship; the Interactions menu greys them out meanwhile.</summary>
        public static int GetCapabilities()
        {
            if (!K9Partner.IsEquipped) return 0;
            // Send is for the bite dog; Recall works for either. Track is still a stub.
            return CapRecall | (K9Partner.Type == DogType.Bite ? CapSend : 0);
        }

        /// <summary>STUB. Will send the dog to follow the scent trail to a hidden suspect (target may be null = auto).</summary>
        public static bool TrackSuspect(Ped target)
        {
            Game.DisplayNotification("~b~DELIB K9~w~: Track is coming soon.");
            return false;
        }

        /// <summary>STUB. Will send the dog to chase and hold a suspect (target may be null = auto).</summary>
        public static bool SendToApprehend(Ped target)
        {
            try
            {
                if (!K9Partner.IsEquipped) { Game.DisplayNotification("~y~DELIB_K9~w~: no K9 deployed."); return false; }
                if (K9Partner.Type != DogType.Bite)
                {
                    Game.DisplayNotification("~y~DELIB_K9~w~: Send is only for the German Shepherd bite K9.");
                    return false;
                }
                if (target != null)
                {
                    K9Partner.Bite(target);
                    return true;
                }
                return K9SendPicker.Begin(false);
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_K9] SendToApprehend failed: " + ex);
                return false;
            }
        }

        /// <summary>STUB. Will call the dog off a track or attack and bring it back to heel.</summary>
        public static bool Recall()
        {
            try { return K9Partner.Recall(); }
            catch (Exception ex) { Game.LogTrivial("[DELIB_K9] Recall failed: " + ex); return false; }
        }

        /// <summary>Sniffs the nearest valid target (non-police ped or vehicle) within range metres of the player.</summary>
        public static bool SniffNearest(float range)
        {
            try
            {
                Ped player = Game.LocalPlayer.Character;
                if (player == null || !player.Exists()) return false;
                if (!K9Partner.IsEquipped)
                {
                    Game.DisplayNotification("~y~DELIB_K9~w~: no K9 deployed.");
                    return false;
                }
                if (K9Partner.Type != DogType.Drug)
                {
                    Game.DisplayNotification("~y~DELIB_K9~w~: sniff is only available with the Labrador drug K9.");
                    return false;
                }
                if (range < 3f) range = 3f;
                if (range > 40f) range = 40f;

                Entity best = null;
                float bestDistance = float.MaxValue;
                foreach (Entity entity in World.GetEntities(player.Position, range,
                    GetEntitiesFlags.ConsiderAllPeds | GetEntitiesFlags.ConsiderAllVehicles))
                {
                    if (entity == null || !entity.Exists() || entity == player) continue;
                    if (!CanSniff(entity)) continue;
                    float d = entity.DistanceTo(player);
                    if (d < bestDistance) { best = entity; bestDistance = d; }
                }
                if (best == null)
                {
                    Game.DisplayNotification("~y~DELIB_K9~w~: nothing valid to sniff nearby (or the K9 is too far / busy).");
                    return false;
                }
                Ped ped = best as Ped;
                if (ped != null) return SniffPed(ped);
                return SniffVehicle(best as Vehicle);
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_K9] SniffNearest failed: " + ex);
                return false;
            }
        }

        /// <summary>True while a bite aim-picker or a look-at sniff picker is open.</summary>
        public static bool IsTargeting()
        {
            return K9Targeting.Active || K9SendPicker.Active;
        }

        /// <summary>
        /// Look-at sniff picker: camera-forward ray, highlight, ENTER confirms, ESC cancels.
        /// Player is kept unarmed; never free-aims. The vehicle argument is ignored (kept so older callers still compile).
        /// </summary>
        public static bool PickSniffTarget(bool vehicle)
        {
            return BeginLookSniff();
        }

        /// <summary>Look-at sniff picker (no weapon drawn, no aim pose). ENTER confirms, ESC cancels.</summary>
        public static bool BeginLookSniff()
        {
            try
            {
                if (!K9Partner.IsEquipped)
                {
                    Game.DisplayNotification("~y~DELIB_K9~w~: no K9 deployed.");
                    return false;
                }
                if (K9Partner.Type != DogType.Drug)
                {
                    Game.DisplayNotification("~y~DELIB_K9~w~: sniff is only available with the Labrador drug K9.");
                    return false;
                }
                K9Targeting.BeginLookSniff();
                return K9Targeting.Active;
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_K9] BeginLookSniff failed: " + ex);
                return false;
            }
        }
    }
}