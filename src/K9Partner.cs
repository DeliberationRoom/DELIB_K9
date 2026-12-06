using System;
using System.Drawing;
using LSPD_First_Response.Mod.API;
using Rage;
using Rage.Attributes;
using Rage.Native;

namespace DELIB_K9
{
    internal enum DogType
    {
        Bite,
        Drug
    }

    internal enum PartnerMode
    {
        Following,
        Staying
    }

    internal static class K9Partner
    {
        private static Ped _partner;
        private static Blip _blip;
        private static GameFiber _fiber;
        private static Ped _biteTarget;
        private static PartnerMode _mode = PartnerMode.Following;
        private static DogType _dogType;
        private static Vector3 _stayPosition;

        internal static bool IsEquipped
        {
            get { return _partner != null && _partner.Exists(); }
        }

        internal static DogType Type
        {
            get { return _dogType; }
        }

        [ConsoleCommand("Spawns a German Shepherd K9 partner for bite work.")]
        public static void DELIB_K9_EquipBite()
        {
            Equip(DogType.Bite);
        }

        [ConsoleCommand("Spawns a Labrador K9 partner for drug searches.")]
        public static void DELIB_K9_EquipDrug()
        {
            Equip(DogType.Drug);
        }

        [ConsoleCommand("Despawns the DELIB_K9 partner.")]
        public static void DELIB_K9_Remove()
        {
            Remove();
            Game.Console.Print("DELIB_K9: partner removed.");
        }

        [ConsoleCommand("Makes the DELIB_K9 partner follow the player.")]
        public static void DELIB_K9_Follow()
        {
            if (!IsEquipped) { Game.Console.Print("DELIB_K9: no partner equipped."); return; }
            _biteTarget = null;
            _mode = PartnerMode.Following;
            if (_partner.Tasks != null) _partner.Tasks.ClearImmediately();
            Game.DisplayNotification("~b~DELIB K9~w~: Following.");
        }

        [ConsoleCommand("Makes the DELIB_K9 partner stay at the current position.")]
        public static void DELIB_K9_Stay()
        {
            if (!IsEquipped) { Game.Console.Print("DELIB_K9: no partner equipped."); return; }
            _biteTarget = null;
            _mode = PartnerMode.Staying;
            _stayPosition = _partner.Position;
            if (_partner.Tasks != null) _partner.Tasks.ClearImmediately();
            try { NativeFunction.Natives.TASK_STAND_STILL(_partner, -1); } catch { }
            Game.DisplayNotification("~b~DELIB K9~w~: Staying.");
        }

        [ConsoleCommand("Releases the currently bitten suspect.")]
        public static void DELIB_K9_Release()
        {
            if (!IsEquipped) { Game.Console.Print("DELIB_K9: no partner equipped."); return; }
            _biteTarget = null;
            if (_partner.Tasks != null) _partner.Tasks.ClearImmediately();
            _mode = PartnerMode.Following;
            Game.DisplayNotification("~b~DELIB K9~w~ released. The suspect may move away.");
        }

        [ConsoleCommand("Shows the DELIB_K9 partner status.")]
        public static void DELIB_K9_Status()
        {
            if (!IsEquipped) { Game.Console.Print("DELIB_K9: partner not equipped."); return; }
            Game.Console.Print("DELIB_K9: " + _dogType + " partner equipped. Mode: " + _mode);
        }

        internal static void Equip(DogType type)
        {
            if (!Game.LocalPlayer.Character.Exists())
            {
                Game.Console.Print("DELIB_K9: player not available.");
                return;
            }
            if (IsEquipped)
            {
                Game.DisplayNotification("~y~DELIB_K9~w~ already has one partner equipped.");
                return;
            }

            var model = new Model(type == DogType.Bite ? "a_c_shepherd" : "a_c_retriever");
            var player = Game.LocalPlayer.Character;
            var position = player.Position + player.ForwardVector * -2f;
            _partner = new Ped(model, position, player.Heading);
            if (!_partner.Exists())
            {
                Game.Console.Print("DELIB_K9: failed to spawn the partner.");
                return;
            }

            _dogType = type;
            _mode = PartnerMode.Following;
            _biteTarget = null;
            _partner.BlockPermanentEvents = true;
            _partner.Health = _partner.MaxHealth;
            _blip = _partner.AttachBlip();
            _blip.Color = type == DogType.Bite ? Color.Red : Color.Blue;
            _blip.Name = type == DogType.Bite ? "DELIB K9 - Bite" : "DELIB K9 - Drug";

            if (_fiber != null) _fiber.Abort();
            _fiber = GameFiber.StartNew(UpdateLoop, "DELIB_K9 partner");
            Game.DisplayNotification(type == DogType.Bite
                ? "~b~DELIB_K9~w~: German Shepherd bite K9 equipped."
                : "~b~DELIB_K9~w~: Labrador drug K9 equipped.");
        }

        internal static void Remove()
        {
            if (_fiber != null) { _fiber.Abort(); _fiber = null; }
            _biteTarget = null;
            if (_blip != null && _blip.Exists()) _blip.Delete();
            _blip = null;
            if (_partner != null && _partner.Exists()) _partner.Delete();
            _partner = null;
            _mode = PartnerMode.Following;
        }

        internal static void StartTargetedSearch(Ped ped)
        {
            if (!IsEquipped) return;
            if (_dogType != DogType.Drug)
            {
                Game.DisplayNotification("~y~DELIB_K9~w~: equip the Labrador drug K9 for searches.");
                return;
            }
            if (ped == null || !ped.Exists()) return;

            _mode = PartnerMode.Following;
            if (_partner.Tasks != null) _partner.Tasks.ClearImmediately();
            try { NativeFunction.Natives.TASK_GO_TO_ENTITY(_partner, ped, -1, 2f, 1f, 1073741824, 0); } catch { }

            GameFiber.StartNew(delegate
            {
                GameFiber.Sleep(2500);
                if (!IsEquipped || !ped.Exists()) return;
                bool positive = PRBridge.IsPedHigh(ped) || PRBridge.PedHasDrugSearchItems(ped);
                ShowSearchResult(ped, positive, "ped");
            }, "DELIB_K9 ped search");
        }

        internal static void StartTargetedSearch(Vehicle vehicle)
        {
            if (!IsEquipped) return;
            if (_dogType != DogType.Drug)
            {
                Game.DisplayNotification("~y~DELIB_K9~w~: equip the Labrador drug K9 for searches.");
                return;
            }
            if (vehicle == null || !vehicle.Exists()) return;

            _mode = PartnerMode.Following;
            if (_partner.Tasks != null) _partner.Tasks.ClearImmediately();
            try { NativeFunction.Natives.TASK_GO_TO_ENTITY(_partner, vehicle, -1, 2f, 1f, 1073741824, 0); } catch { }

            GameFiber.StartNew(delegate
            {
                GameFiber.Sleep(2500);
                if (!IsEquipped || !vehicle.Exists()) return;
                bool positive = PRBridge.VehicleHasDrugSearchItems(vehicle);
                ShowSearchResult(vehicle, positive, "vehicle");
            }, "DELIB_K9 vehicle search");
        }

        internal static void Bite(Ped target)
        {
            if (!IsEquipped) return;
            if (_dogType != DogType.Bite)
            {
                Game.DisplayNotification("~y~DELIB_K9~w~: equip the German Shepherd bite K9.");
                return;
            }
            if (target == null || !target.Exists() || target.IsDead)
            {
                Game.DisplayNotification("~y~DELIB_K9~w~: no valid suspect targeted.");
                return;
            }
            if (target == Game.LocalPlayer.Character)
            {
                Game.DisplayNotification("~y~DELIB_K9~w~: cannot target the player.");
                return;
            }

            _biteTarget = target;
            _mode = PartnerMode.Following;
            try
            {
                NativeFunction.Natives.TASK_COMBAT_PED(_partner, target, 0, 16);
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_K9] Bite task failed: " + ex);
            }
            Game.DisplayNotification("~r~DELIB K9~w~: Apprehending targeted suspect.");
        }

        private static void ShowSearchResult(Entity target, bool positive, string targetType)
        {
            if (positive)
            {
                if (string.Equals(Config.DrugIndicator, "Bark", StringComparison.OrdinalIgnoreCase))
                {
                    try { NativeFunction.Natives.PLAY_PAIN(_partner, 4, 0.0f, 0); } catch { }
                }
                else if (string.Equals(Config.DrugIndicator, "Sit", StringComparison.OrdinalIgnoreCase))
                {
                    try { NativeFunction.Natives.TASK_START_SCENARIO_IN_PLACE(_partner, "WORLD_DOG_SITTING", 0, true); } catch { }
                }

                Game.DisplayNotification("~r~DELIB K9~w~ indicates possible drugs on the targeted " + targetType + ". Search normally.");
                Game.LogTrivial("[DELIB_K9] Drug indication: " + targetType + " at " + target.Position);
            }
            else
            {
                Game.DisplayNotification("~b~DELIB K9~w~ found no indication on the targeted " + targetType + ".");
                Game.LogTrivial("[DELIB_K9] No drug indication: " + targetType + " at " + target.Position);
            }
        }

        private static void UpdateLoop()
        {
            while (IsEquipped)
            {
                Ped player = Game.LocalPlayer.Character;
                if (_partner == null || !_partner.Exists() || player == null || !player.Exists())
                {
                    GameFiber.Sleep(500);
                    continue;
                }

                if (_biteTarget != null && _biteTarget.Exists())
                {
                    bool cuffed = Functions.IsPedArrested(_biteTarget) ||
                        Functions.IsPedGettingArrested(_biteTarget) ||
                        PRBridge.IsPedArrested(_biteTarget);
                    if (cuffed || _biteTarget.IsDead)
                    {
                        _biteTarget = null;
                        if (_partner.Tasks != null) _partner.Tasks.ClearImmediately();
                        _mode = PartnerMode.Following;
                        Game.DisplayNotification("~g~DELIB K9~w~: suspect secured. Partner released.");
                    }
                    else
                    {
                        try { NativeFunction.Natives.TASK_COMBAT_PED(_partner, _biteTarget, 0, 16); } catch { }
                    }
                }
                else if (_mode == PartnerMode.Following)
                {
                    float distance = _partner.DistanceTo(player);
                    if (distance > 3.5f)
                    {
                        try { NativeFunction.Natives.TASK_GO_TO_ENTITY(_partner, player, -1, 2f, 2f, 1073741824, 0); } catch { }
                    }
                }

                GameFiber.Sleep(500);
            }
        }
    }
}
