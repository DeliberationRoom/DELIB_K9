using System;
using System.Runtime.ExceptionServices;
using System.Security;
using Rage;

namespace DELIB_K9
{
    /// <summary>
    /// Safe ped/entity reads for render and tick paths. Rage Entity.Health / IsDead can throw
    /// AccessViolationException (a corrupted-state exception) when a handle is stale; a normal
    /// catch (Exception) does not catch that on .NET 4 and will take LSPDFR down with it.
    /// </summary>
    internal static class SafePed
    {
        internal static bool Valid(Entity entity)
        {
            try
            {
                return entity != null && entity.IsValid() && entity.Exists();
            }
            catch
            {
                return false;
            }
        }

        [HandleProcessCorruptedStateExceptions]
        [SecurityCritical]
        internal static bool Alive(Ped ped)
        {
            try
            {
                if (!Valid(ped)) return false;
                return !ped.IsDead;
            }
            catch
            {
                return false;
            }
        }

        [HandleProcessCorruptedStateExceptions]
        [SecurityCritical]
        internal static bool TryPosition(Entity entity, out Vector3 position)
        {
            position = Vector3.Zero;
            try
            {
                if (!Valid(entity)) return false;
                position = entity.Position;
                return true;
            }
            catch
            {
                position = Vector3.Zero;
                return false;
            }
        }

        [HandleProcessCorruptedStateExceptions]
        [SecurityCritical]
        internal static string Health(Ped ped)
        {
            try
            {
                if (!Valid(ped)) return "health=gone";
                return "health=" + ped.Health + "/" + ped.MaxHealth + " dead=" + ped.IsDead;
            }
            catch
            {
                return "health=?";
            }
        }
    }
}
