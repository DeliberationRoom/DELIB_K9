using System;
using Rage;
using Rage.Attributes;
using Rage.Native;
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
            StartSession();
        }

        /// <summary>LSPDFR calls this on a later on-duty after Finally; the base method is a no-op.</summary>
        public override void InitializeAgain()
        {
            StartSession();
        }

        public override void Finally()
        {
            StopSession();
            Game.LogTrivial("[DELIB_K9] unloaded.");
        }

        private static void StartSession()
        {
            StopSession();
            Config.Load();
            K9Menu.Initialize();
            CareerService.Start();
            WorldControl.Start();
            Tablet.Initialize();
            try { string hudDir = HudLayoutBridge.PluginDir; } catch { }   // logs the resolved DELIB_HudLayout.json path once
            Functions.OnOnDutyStateChanged -= OnOnDutyStateChanged;
            Functions.OnOnDutyStateChanged += OnOnDutyStateChanged;
            _running = true;
            _updateFiber = GameFiber.StartNew(UpdateLoop, "DELIB_K9 main");
            Game.LogTrivial("[DELIB_K9] v" + typeof(Main).Assembly.GetName().Version + " loaded. Menu key: " + Config.MenuKey +
                " (console: DELIB_K9_Menu). Tablet key: " + Config.TabletKey + " (console: DELIB_K9_Tablet).");
        }

        private static void StopSession()
        {
            _running = false;
            try { Functions.OnOnDutyStateChanged -= OnOnDutyStateChanged; } catch { }
            try { K9Targeting.Cancel(); } catch { }
            try { K9SendPicker.Cancel(); } catch { }
            try { K9Menu.Cleanup(); } catch { }
            try { Tablet.Cleanup(); } catch { }
            try { WorldControl.Stop(); } catch { }
            try { CareerService.Stop(); } catch { }
            try { K9Partner.Remove(); } catch { }
            Fibers.SafeAbort(ref _updateFiber);
        }

        [ConsoleCommand("Opens or closes the DELIB_K9 menu.")]
        public static void DELIB_K9_Menu()
        {
            K9Menu.Toggle();
        }

        [ConsoleCommand("Opens or closes the DELIB K9 tablet.")]
        public static void DELIB_K9_Tablet()
        {
            if (K9Menu.Open) K9Menu.Close();
            Tablet.Toggle();
        }

        private static void OnOnDutyStateChanged(bool onDuty)
        {
            if (!onDuty)
            {
                try { CareerService.Save("off duty"); } catch { }
                K9Partner.Remove();
                K9Ui.Notify(K9Ui.Tone.Info, "partner removed for off-duty.");
            }
        }

        /// <summary>Don't react to hotkeys while the console, pause menu, a cutscene or the phone is up.</summary>
        internal static bool IsInputBlocked()
        {
            try
            {
                if (Game.Console.IsOpen || Game.IsPaused) return true;
                if (NativeFunction.Natives.IS_PAUSE_MENU_ACTIVE<bool>()) return true;
                if (NativeFunction.Natives.IS_CUTSCENE_PLAYING<bool>()) return true;
                Ped player = Game.LocalPlayer.Character;
                if (player != null && player.Exists() && NativeFunction.Natives.IS_PED_RUNNING_MOBILE_PHONE_TASK<bool>(player)) return true;
            }
            catch { }
            return false;
        }

        internal static bool AnyModifierDown()
        {
            return Game.IsKeyDownRightNow(Keys.LShiftKey) || Game.IsKeyDownRightNow(Keys.RShiftKey) ||
                   Game.IsKeyDownRightNow(Keys.LControlKey) || Game.IsKeyDownRightNow(Keys.RControlKey) ||
                   Game.IsKeyDownRightNow(Keys.LMenu) || Game.IsKeyDownRightNow(Keys.RMenu);
        }

        private static bool Pressed(Keys key, ref bool wasDown)
        {
            bool down = key != Keys.None && Game.IsKeyDownRightNow(key);
            bool pressed = down && !wasDown;
            wasDown = key == Keys.None || down;
            return pressed;
        }

        private static void UpdateLoop()
        {
            bool menuWasDown = true;
            bool tabletWasDown = true;
            bool followWasDown = true;
            bool stayWasDown = true;
            bool targetPedWasDown = true;
            bool targetVehicleWasDown = true;
            bool biteWasDown = true;
            bool sendWasDown = true;
            bool recallWasDown = true;
            uint lastSendHint = 0;
            bool releaseWasDown = true;
            bool removeWasDown = true;
            uint lastPrWarning = 0;

            while (_running)
            {
                // Safety net: never leave the world in slow motion if the picker died without cleaning up.
                K9SendPicker.EnsureRestored();

                if (IsInputBlocked())
                {
                    GameFiber.Sleep(100);
                    continue;
                }

                // Tablet (F18) works without Policing Redefined too: Settings does not need it.
                if (Pressed(Config.TabletKey, ref tabletWasDown) && !K9Targeting.Active && !K9SendPicker.Active)
                {
                    if (K9Menu.Open) K9Menu.Close();
                    Tablet.Toggle();
                }

                if (PRBridge.IsLoaded())
                {
                    if (Pressed(Config.MenuKey, ref menuWasDown))
                    {
                        if (K9Targeting.Active) K9Targeting.Cancel();
                        else
                        {
                            if (Tablet.IsOpen) Tablet.Close();
                            K9Menu.Toggle();
                        }
                    }

                    if (Tablet.IsOpen) { GameFiber.Sleep(25); continue; }

                    if (Pressed(Config.FollowKey, ref followWasDown)) K9Partner.DELIB_K9_Follow();
                    if (Pressed(Config.StayKey, ref stayWasDown)) K9Partner.DELIB_K9_Stay();

                    if (Pressed(Config.TargetPedKey, ref targetPedWasDown) && K9Partner.IsEquipped)
                    {
                        if (K9Partner.Type == DogType.Bite) K9Targeting.BeginBiteTarget();
                        else K9Targeting.BeginLookSniff();
                    }

                    if (Pressed(Config.TargetVehicleKey, ref targetVehicleWasDown) && K9Partner.IsEquipped
                        && K9Partner.Type == DogType.Drug)
                        K9Targeting.BeginLookSniff();

                    if (Pressed(Config.BiteKey, ref biteWasDown) && K9Partner.IsEquipped && K9Partner.Type == DogType.Bite)
                        K9Targeting.BeginBiteTarget();

                    // Hold the Send key (default T) for the slow-mo picker. Not with Shift/Ctrl/Alt (PR tackle, Custom Pullover use those).
                    bool sendDown = Config.SendPickKey != Keys.None && Game.IsKeyDownRightNow(Config.SendPickKey) && !AnyModifierDown();
                    if (sendDown && !sendWasDown && !K9SendPicker.Active)
                    {
                        if (K9Partner.IsEquipped && K9Partner.Type == DogType.Bite) K9SendPicker.Begin(true);
                        else if (K9Partner.IsEquipped && Game.GameTime - lastSendHint > 4000)
                        {
                            lastSendHint = Game.GameTime;
                            K9Ui.Notify(K9Ui.Tone.Warn, "Send is only for a Bite K9.");
                        }
                    }
                    sendWasDown = sendDown;

                    if (Pressed(Config.RecallKey, ref recallWasDown)) K9Partner.Recall();

                    if (Pressed(Config.ReleaseKey, ref releaseWasDown)) K9Partner.DELIB_K9_Release();
                    if (Pressed(Config.RemoveKey, ref removeWasDown)) K9Partner.DELIB_K9_Remove();
                }
                else if (Game.GameTime - lastPrWarning > 15000)
                {
                    lastPrWarning = Game.GameTime;
                    K9Ui.Notify(K9Ui.Tone.Alert, "DELIB K9 requires ~b~Policing Redefined~s~.");
                }
                GameFiber.Sleep(25);
            }
        }
    }
}