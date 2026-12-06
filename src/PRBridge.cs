using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using LSPD_First_Response.Mod.API;
using Rage;

namespace DELIB_K9
{
    internal static class PRBridge
    {
        private static bool? _loaded;
        private static int _lastCheckTick;
        private const int RecheckMs = 5000;

        internal static bool IsLoaded()
        {
            if (_loaded == true) return true;
            if (_loaded == false && unchecked(Environment.TickCount - _lastCheckTick) < RecheckMs) return false;
            _lastCheckTick = Environment.TickCount;
            try
            {
                var plugin = Functions.GetAllUserPlugins()
                    .FirstOrDefault(a => a != null && string.Equals(a.GetName().Name, "PolicingRedefined", StringComparison.OrdinalIgnoreCase));
                _loaded = plugin != null;
                Game.LogTrivial("[DELIB_K9] Policing Redefined detected: " + _loaded.Value);
            }
            catch
            {
                _loaded = false;
            }
            return _loaded.Value;
        }

        internal static bool IsPedArrested(Ped ped)
        {
            if (!IsLoaded() || !ped.Exists()) return false;
            try { return IsPedArrestedInternal(ped); }
            catch (Exception ex) { Log("IsPedArrested", ex); return false; }
        }

        internal static bool IsPedHigh(Ped ped)
        {
            if (!IsLoaded() || !ped.Exists()) return false;
            try
            {
                object result = InvokeStatic("PolicingRedefined.API.PedAPI", "IsPedHigh", ped);
                if (result is bool) return (bool)result;

                result = InvokeStatic("PolicingRedefined.API.PedAPI", "IsPedHighOnDrugs", ped);
                if (result is bool) return (bool)result;

                result = InvokeStatic("PolicingRedefined.API.PedAPI", "GetDrugsPedIsOn", ped);
                if (result is bool) return (bool)result;
                if (result != null)
                {
                    IEnumerable items = result as System.Collections.IEnumerable;
                    if (items != null)
                    {
                        foreach (object item in items) return item != null;
                    }
                    return !IsZeroOrFalse(result);
                }
                return false;
            }
            catch (Exception ex) { Log("IsPedHigh", ex); return false; }
        }

        internal static bool PedHasDrugSearchItems(Ped ped)
        {
            if (!IsLoaded() || !ped.Exists()) return false;
            try
            {
                object result = InvokeStatic("PolicingRedefined.API.SearchItemsAPI", "GetDrugsFromPedData", ped);
                if (HasDetectedItems(result)) return true;
                result = InvokeStatic("PolicingRedefined.API.SearchItemsAPI", "GetPedSearchItems", ped);
                return HasDrugItem(result);
            }
            catch (Exception ex) { Log("PedDrugSearch", ex); return false; }
        }

        internal static bool VehicleHasDrugSearchItems(Vehicle vehicle)
        {
            if (!IsLoaded() || !vehicle.Exists()) return false;
            try
            {
                object result = InvokeStatic("PolicingRedefined.API.SearchItemsAPI", "GetVehicleSearchItems", vehicle);
                return HasDrugItem(result);
            }
            catch (Exception ex) { Log("VehicleDrugSearch", ex); return false; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsPedArrestedInternal(Ped ped)
        {
            return PolicingRedefined.API.PedAPI.IsPedArrested(ped);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static object InvokeStatic(string typeName, string methodName, params object[] arguments)
        {
            Assembly assembly = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(a => a.GetName().Name.Equals("PolicingRedefined", StringComparison.OrdinalIgnoreCase));
            if (assembly == null) return null;
            Type type = assembly.GetType(typeName, false);
            if (type == null) return null;

            foreach (MethodInfo method in type.GetMethods(BindingFlags.Public | BindingFlags.Static))
            {
                if (!method.Name.Equals(methodName, StringComparison.OrdinalIgnoreCase)) continue;
                ParameterInfo[] parameters = method.GetParameters();
                if (parameters.Length != arguments.Length) continue;
                try { return method.Invoke(null, arguments); }
                catch { }
            }
            return null;
        }

        private static bool HasDetectedItems(object result)
        {
            if (result == null) return false;
            if (result is bool) return (bool)result;
            if (result is System.Collections.IEnumerable)
            {
                foreach (object item in (System.Collections.IEnumerable)result)
                    if (item != null) return true;
            }
            return !IsZeroOrFalse(result);
        }

        private static bool HasDrugItem(object result)
        {
            if (result == null) return false;
            if (result is bool) return (bool)result;
            var enumerable = result as System.Collections.IEnumerable;
            if (enumerable == null) return !IsZeroOrFalse(result);

            foreach (object item in enumerable)
            {
                if (item == null) continue;
                string typeName = item.GetType().Name;
                if (typeName.IndexOf("Drug", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    typeName.IndexOf("Cannabis", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    typeName.IndexOf("Cocaine", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    typeName.IndexOf("Meth", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    typeName.IndexOf("Heroin", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    typeName.IndexOf("Pill", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    typeName.IndexOf("Oxy", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;

                string text = item.ToString();
                if (text != null && (text.IndexOf("drug", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    text.IndexOf("cannabis", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    text.IndexOf("cocaine", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    text.IndexOf("meth", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    text.IndexOf("heroin", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    text.IndexOf("pill", StringComparison.OrdinalIgnoreCase) >= 0))
                    return true;
            }
            return false;
        }

        private static bool IsZeroOrFalse(object value)
        {
            if (value is int) return (int)value == 0;
            if (value is uint) return (uint)value == 0;
            if (value is long) return (long)value == 0;
            if (value is short) return (short)value == 0;
            if (value is byte) return (byte)value == 0;
            if (value is float) return (float)value == 0;
            if (value is double) return (double)value == 0;
            return false;
        }

        private static void Log(string call, Exception ex)
        {
            Game.LogTrivial("[DELIB_K9] PR " + call + " failed: " + ex.GetType().Name + ": " + ex.Message);
        }
    }
}
