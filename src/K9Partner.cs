using System;
using Rage;
using Rage.Native;
using Rage.Attributes;

namespace DELIB_K9
{
    public static class K9Partner
    {
        private static Ped _partner;
        private static Blip _blip;
        private static GameFiber _fiber;

        [ConsoleCommand("Spawns the DELIB_K9 partner beside the player.")]
        public static void DELIB_K9_Equip()
        {
            if (!Game.LocalPlayer.Character.Exists())
            {
                Game.Console.Print("DELIB_K9: player not available.");
                return;
            }

            if (_partner != null && _partner.Exists())
            {
                Game.Console.Print("DELIB_K9: partner is already equipped.");
                return;
            }

            var model = new Model("a_c_shepherd");
            if (!model.IsValid)
            {
                model = new Model("a_c_retriever");
            }

            var player = Game.LocalPlayer.Character;
            var position = player.Position + player.ForwardVector * -2f;
            _partner = new Ped(model, position, player.Heading);

            if (!_partner.Exists())
            {
                Game.Console.Print("DELIB_K9: failed to spawn the partner.");
                return;
            }

            _partner.BlockPermanentEvents = true;
            _partner.Health = _partner.MaxHealth;
            _blip = _partner.AttachBlip();
            _blip.Color = System.Drawing.Color.Blue;
            _blip.Name = "DELIB K9";

            _fiber = GameFiber.StartNew(FollowPlayer, "DELIB_K9 partner");
            Game.DisplayNotification("~b~DELIB_K9~w~ partner equipped.");
            Game.Console.Print("DELIB_K9: partner equipped.");
        }

        [ConsoleCommand("Despawns the DELIB_K9 partner.")]
        public static void DELIB_K9_Remove()
        {
            Remove();
            Game.Console.Print("DELIB_K9: partner removed.");
        }

        [ConsoleCommand("Shows the DELIB_K9 partner status.")]
        public static void DELIB_K9_Status()
        {
            Game.Console.Print(_partner != null && _partner.Exists()
                ? "DELIB_K9: partner equipped."
                : "DELIB_K9: partner not equipped.");
        }

        public static void Remove()
        {
            if (_fiber != null)
            {
                _fiber.Abort();
                _fiber = null;
            }
            if (_blip != null && _blip.Exists()) _blip.Delete();
            _blip = null;
            if (_partner != null && _partner.Exists()) _partner.Delete();
            _partner = null;
        }

        private static void FollowPlayer()
        {
            var player = Game.LocalPlayer.Character;
            while (_partner != null && _partner.Exists() && player != null && player.Exists())
            {
                float distance = _partner.DistanceTo(player);
                if (distance > 3f)
                {
                    NativeFunction.Natives.TASK_GO_TO_ENTITY(
                        _partner, player, -1, 2f, 2f, 1073741824, 0);
                }
                GameFiber.Sleep(500);
            }
        }
    }

}
