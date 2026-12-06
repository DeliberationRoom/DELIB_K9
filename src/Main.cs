using System;
using Rage;
using LSPD_First_Response.Mod.API;

namespace DELIB_K9
{
    public class Main : Plugin
    {
        public override void Initialize()
        {
            Game.LogTrivial("[DELIB_K9] v" + typeof(Main).Assembly.GetName().Version + " loaded.");
        }

        public override void Finally()
        {
            K9Partner.Remove();
            Game.LogTrivial("[DELIB_K9] unloaded.");
        }
    }
}
