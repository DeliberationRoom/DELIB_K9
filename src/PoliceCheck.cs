using System;
using System.Collections.Generic;
using LSPD_First_Response.Mod.API;
using Rage;
using Rage.Native;

namespace DELIB_K9
{
    /// <summary>Is this a cop, or a police/emergency vehicle? Used so the dog never sniffs colleagues.</summary>
    public static class PoliceCheck
    {
        private static readonly HashSet<string> CopModels = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "s_m_y_cop_01", "s_f_y_cop_01", "s_m_y_sheriff_01", "s_f_y_sheriff_01", "s_m_y_hwaycop_01",
            "s_m_m_snowcop_01", "s_m_y_swat_01", "s_m_y_ranger_01", "s_f_y_ranger_01", "s_m_m_fibsec_01",
            "mp_m_fibsec_01", "s_m_m_ciasec_01", "s_m_y_uscg_01", "s_m_m_prisguard_01", "csb_cop",
            "s_m_m_armoured_01", "s_m_m_armoured_02", "s_m_y_blackops_01", "s_m_y_blackops_02", "s_m_y_blackops_03",
            "s_m_y_marine_01", "s_m_y_marine_02", "s_m_y_marine_03", "s_m_m_marine_01", "s_m_m_marine_02",
            "s_m_m_paramedic_01", "s_m_y_fireman_01"
        };

        private static readonly string[] PoliceVehicleWords =
        {
            "police", "sheriff", "fbi", "pranger", "riot", "polmav", "predator", "lguard", "ambulance", "firetruk", "pbus"
        };

        public static bool IsPolice(Entity entity)
        {
            Ped ped = entity as Ped;
            if (ped != null) return IsCop(ped);
            Vehicle vehicle = entity as Vehicle;
            if (vehicle != null) return IsPoliceVehicle(vehicle);
            return false;
        }

        public static bool IsCop(Ped ped)
        {
            if (ped == null || !ped.Exists()) return false;
            try { if (Functions.IsPedACop(ped)) return true; } catch { }
            try { if (ped.RelationshipGroup == RelationshipGroup.Cop) return true; } catch { }
            try { if (NativeFunction.Natives.GET_PED_TYPE<int>(ped) == 6) return true; } catch { } // PED_TYPE_COP
            try { if (CopModels.Contains(ped.Model.Name)) return true; } catch { }
            if (PRBridge.IsBackupPed(ped)) return true;
            return false;
        }

        public static bool IsPoliceVehicle(Vehicle vehicle)
        {
            if (vehicle == null || !vehicle.Exists()) return false;
            try { if (vehicle.Class == VehicleClass.Emergency) return true; } catch { }
            try { if (vehicle.IsPoliceVehicle) return true; } catch { }
            try { if (vehicle.HasSiren) return true; } catch { }
            try
            {
                string name = vehicle.Model.Name ?? string.Empty;
                foreach (string word in PoliceVehicleWords)
                    if (name.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            catch { }
            try
            {
                Ped driver = vehicle.Driver;
                if (driver != null && driver.Exists() && IsCop(driver)) return true;
            }
            catch { }
            return false;
        }
    }
}