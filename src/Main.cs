using System;
using Rage;
using LSPD_First_Response.Mod.API;
using System.Windows.Forms;

namespace DELIB_K9
{
    public class Main : Plugin
    {
        private static bool _running;
        private static GameFiber _updateFiber;

        public override void Initialize()
        {
            Config.Load();
            K9Menu.Initialize();
            Functions.OnOnDutyStateChanged += OnOnDutyStateChanged;
            _running = true;
            _updateFiber = GameFiber.StartNew(UpdateLoop, "DELIB_K9 main");
            Game.LogTrivial("[DELIB_K9] v" + typeof(Main).Assembly.GetName().Version + " loaded.");
        }

        public override void Finally()
        {
            _running = false;
            Functions.OnOnDutyStateChanged -= OnOnDutyStateChanged;
            K9Targeting.Cancel();
            K9Menu.Cleanup();
            K9Partner.Remove();
            if (_updateFiber != null) { _updateFiber.Abort(); _updateFiber = null; }
            Game.LogTrivial("[DELIB_K9] unloaded.");
        }

        private static void OnOnDutyStateChanged(bool onDuty)
        {
            if (!onDuty)
            {
                K9Partner.Remove();
                Game.DisplayNotification("~b~DELIB_K9~w~: partner removed for off-duty.");
            }
        }

        private static void UpdateLoop()
        {
            bool endWasDown = true;
            bool followWasDown = true;
            bool stayWasDown = true;
            bool targetPedWasDown = true;
            bool targetVehicleWasDown = true;
            bool biteWasDown = true;
            bool releaseWasDown = true;
            bool removeWasDown = true;

            while (_running)
            {
                if (PRBridge.IsLoaded())
                {
                    if (Game.IsKeyDownRightNow(Config.MenuKey) && !endWasDown)
                    {
                        if (K9Targeting.Active) K9Targeting.Cancel();
                        else K9Menu.Toggle();
                    }
                    endWasDown = Game.IsKeyDownRightNow(Config.MenuKey);

                    if (Config.FollowKey != Keys.None && Game.IsKeyDownRightNow(Config.FollowKey) && !followWasDown)
                        K9Partner.DELIB_K9_Follow();
                    followWasDown = Config.FollowKey == Keys.None || Game.IsKeyDownRightNow(Config.FollowKey);

                    if (Config.StayKey != Keys.None && Game.IsKeyDownRightNow(Config.StayKey) && !stayWasDown)
                        K9Partner.DELIB_K9_Stay();
                    stayWasDown = Config.StayKey == Keys.None || Game.IsKeyDownRightNow(Config.StayKey);

                    if (Config.TargetPedKey != Keys.None && Game.IsKeyDownRightNow(Config.TargetPedKey) && !targetPedWasDown)
                    {
                        if (K9Partner.IsEquipped)
                            K9Targeting.BeginPedTarget(K9Partner.Type == DogType.Drug);
                    }
                    targetPedWasDown = Config.TargetPedKey == Keys.None || Game.IsKeyDownRightNow(Config.TargetPedKey);

                    if (Config.TargetVehicleKey != Keys.None && Game.IsKeyDownRightNow(Config.TargetVehicleKey) && !targetVehicleWasDown)
                    {
                        if (K9Partner.IsEquipped && K9Partner.Type == DogType.Drug)
                            K9Targeting.BeginVehicleTarget();
                    }
                    targetVehicleWasDown = Config.TargetVehicleKey == Keys.None || Game.IsKeyDownRightNow(Config.TargetVehicleKey);

                    if (Config.BiteKey != Keys.None && Game.IsKeyDownRightNow(Config.BiteKey) && !biteWasDown)
                    {
                        if (K9Partner.IsEquipped && K9Partner.Type == DogType.Bite)
                            K9Targeting.BeginPedTarget(false);
                    }
                    biteWasDown = Config.BiteKey == Keys.None || Game.IsKeyDownRightNow(Config.BiteKey);

                    if (Config.ReleaseKey != Keys.None && Game.IsKeyDownRightNow(Config.ReleaseKey) && !releaseWasDown)
                        K9Partner.DELIB_K9_Release();
                    releaseWasDown = Config.ReleaseKey == Keys.None || Game.IsKeyDownRightNow(Config.ReleaseKey);

                    if (Config.RemoveKey != Keys.None && Game.IsKeyDownRightNow(Config.RemoveKey) && !removeWasDown)
                        K9Partner.DELIB_K9_Remove();
                    removeWasDown = Config.RemoveKey == Keys.None || Game.IsKeyDownRightNow(Config.RemoveKey);
                }
                else
                {
                    if (Game.GameTime % 15000 < 50)
                        Game.DisplayNotification("~r~DELIB_K9~w~ requires ~b~Policing Redefined~w~.");
                }
                GameFiber.Sleep(25);
            }
        }
    }
}
