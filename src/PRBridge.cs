using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using LSPD_First_Response.Mod.API;
using Rage;

namespace DELIB_K9
{
    /// <summary>
    /// Policing Redefined (1.0.0.5) access. Every PR call sits in a NoInlining method that is only
    /// reached when PR is loaded, so the plugin still runs (and fails gracefully) without PR.
    /// </summary>
    internal static class PRBridge
    {
        private static bool? _loaded;
        private static int _lastCheckTick;
        private const int RecheckMs = 5000;

        private static readonly Regex DrugWords = new Regex(
            @"\b(drugs?|narcotics?|cannabis|marijuana|weed|joints?|blunts?|cocaine|coke|crack|meth|methamphetamine|heroin|fentanyl|" +
            @"oxy\w*|pills?|xanax|mdma|ecstasy|lsd|acid tabs?|mushrooms?|psilocybin|pcp|codeine|morphine|hydrocodone|adderall|" +
            @"opioids?|baggies?|syringes?|needles?|crystal|kush|edibles?|vyvanse|ritalin|concerta|mescaline)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        internal static bool IsLoaded()
        {
            if (_loaded == true) return true;
            if (_loaded == false && unchecked(Environment.TickCount - _lastCheckTick) < RecheckMs) return false;
            _lastCheckTick = Environment.TickCount;
            try
            {
                _loaded = Functions.GetAllUserPlugins().Any(a => a != null &&
                    string.Equals(a.GetName().Name, "PolicingRedefined", StringComparison.OrdinalIgnoreCase));
            }
            catch
            {
                _loaded = false;
            }
            Game.LogTrivial("[DELIB_K9] Policing Redefined detected: " + _loaded.Value);
            return _loaded.Value;
        }

        internal static bool IsPedArrested(Ped ped)
        {
            if (!IsLoaded() || ped == null || !ped.Exists()) return false;
            try { return PrIsPedArrested(ped); }
            catch (Exception ex) { Log("IsPedArrested", ex); return false; }
        }

        /// <summary>PR's public handoff: marks the ped arrested (no cuffing anim). False if PR is missing or throws.</summary>
        internal static bool SetPedAsArrested(Ped ped)
        {
            if (!IsLoaded() || ped == null || !ped.Exists()) return false;
            try { PrSetPedAsArrested(ped); return true; }
            catch (Exception ex) { Log("SetPedAsArrested", ex); return false; }
        }

        internal static bool IsBackupPed(Ped ped)
        {
            if (!IsLoaded() || ped == null || !ped.Exists()) return false;
            try { return PrIsBackupPed(ped); }
            catch { return false; }
        }

        /// <summary>True if PR's generated pat-down items include drugs (or weapons when enabled).</summary>
        internal static bool PedHasSniffableItems(Ped ped, bool includeWeapons, out string found)
        {
            found = null;
            if (ped == null || !ped.Exists()) return false;
            if (IsLoaded())
            {
                try { return PrPedHasSniffable(ped, includeWeapons, out found); }
                catch (Exception ex) { Log("PedSearchItems", ex); }
            }
            // Without PR, fall back to LSPDFR's own contraband flag.
            try
            {
                if (Functions.IsPedCarryingContraband(ped)) { found = "LSPDFR contraband"; return true; }
            }
            catch { }
            return false;
        }

        /// <summary>Vehicle contents plus everyone sitting in it.</summary>
        internal static bool VehicleHasSniffableItems(Vehicle vehicle, bool includeWeapons, out string found)
        {
            found = null;
            if (vehicle == null || !vehicle.Exists()) return false;
            if (IsLoaded())
            {
                try { if (PrVehicleHasSniffable(vehicle, includeWeapons, out found)) return true; }
                catch (Exception ex) { Log("VehicleSearchItems", ex); }
            }
            try
            {
                foreach (Ped occupant in vehicle.Occupants)
                {
                    if (occupant == null || !occupant.Exists()) continue;
                    if (PedHasSniffableItems(occupant, includeWeapons, out found))
                    {
                        found = "occupant: " + found;
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        internal static bool IsDrugText(string text)
        {
            return !string.IsNullOrEmpty(text) && DrugWords.IsMatch(text);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrIsPedArrested(Ped ped) { return PolicingRedefined.API.PedAPI.IsPedArrested(ped); }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PrSetPedAsArrested(Ped ped) { PolicingRedefined.API.PedAPI.SetPedAsArrested(ped, false); }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrIsBackupPed(Ped ped) { return PolicingRedefined.API.PedAPI.IsPedBackupPed(ped); }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrPedHasSniffable(Ped ped, bool includeWeapons, out string found)
        {
            return Match(PolicingRedefined.API.SearchItemsAPI.GetPedSearchItems(ped), includeWeapons, out found);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrVehicleHasSniffable(Vehicle vehicle, bool includeWeapons, out string found)
        {
            return Match(PolicingRedefined.API.SearchItemsAPI.GetVehicleSearchItems(vehicle), includeWeapons, out found);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool Match(List<PolicingRedefined.Interaction.Assets.SearchItem> items, bool includeWeapons, out string found)
        {
            found = null;
            if (items == null) return false;
            foreach (var item in items)
            {
                if (item == null) continue;
                if (includeWeapons && item is PolicingRedefined.Interaction.Assets.WeaponItem)
                {
                    found = item.Value;
                    return true;
                }
                if (IsDrugText(item.Value))
                {
                    found = item.Value;
                    return true;
                }
            }
            return false;
        }

        private static void Log(string call, Exception ex)
        {
            Game.LogTrivial("[DELIB_K9] PR " + call + " failed: " + ex.GetType().Name + ": " + ex.Message);
        }
    }
}