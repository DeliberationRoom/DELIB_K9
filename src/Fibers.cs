using System;
using Rage;

namespace DELIB_K9
{
    internal static class Fibers
    {
        /// <summary>
        /// Aborts another fiber if it is still running. Never call this for the fiber you are
        /// running on (aborting yourself kills the code after the call); the menu and targeting
        /// loops use their own "close from inside" paths for that.
        /// </summary>
        internal static void SafeAbort(ref GameFiber fiber)
        {
            GameFiber target = fiber;
            fiber = null;
            if (target == null) return;
            try
            {
                if (target.IsAlive) target.Abort();
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_K9] fiber abort failed: " + ex.Message);
            }
        }

        internal static bool IsRunning(GameFiber fiber)
        {
            return fiber != null && fiber.IsAlive;
        }
    }
}