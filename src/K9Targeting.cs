using System;
using System.Windows.Forms;
using Rage;
using Rage.Native;

namespace DELIB_K9
{
    internal enum TargetKind
    {
        None,
        Ped,
        Vehicle
    }

    internal static class K9Targeting
    {
        private static TargetKind _kind = TargetKind.None;
        private static bool _drugSearch;
        private static GameFiber _fiber;
        private static bool _enterWasDown;
        private static bool _escapeWasDown;

        internal static bool Active
        {
            get { return _kind != TargetKind.None; }
        }

        internal static void BeginPedTarget(bool drugSearch)
        {
            _kind = TargetKind.Ped;
            _drugSearch = drugSearch;
            _enterWasDown = true;
            _escapeWasDown = true;
            Start();
        }

        internal static void BeginVehicleTarget()
        {
            _kind = TargetKind.Vehicle;
            _drugSearch = true;
            _enterWasDown = true;
            _escapeWasDown = true;
            Start();
        }

        private static void Start()
        {
            Fibers.SafeAbort(ref _fiber);
            _fiber = GameFiber.StartNew(UpdateLoop, "DELIB_K9 targeting");
        }

        internal static void Cancel()
        {
            _kind = TargetKind.None;
            Fibers.SafeAbort(ref _fiber);
        }

        private static void UpdateLoop()
        {
            while (_kind != TargetKind.None)
            {
                Game.DisplayHelp("DELIB K9 targeting: aim at the "
                    + (_kind == TargetKind.Vehicle ? "vehicle" : "ped")
                    + " and press ~b~ENTER~w~ to confirm or ~b~ESC~w~ to cancel.");
                bool enter = Game.IsKeyDownRightNow(Keys.Enter);
                bool escape = Game.IsKeyDownRightNow(Keys.Escape);
                if (enter && !_enterWasDown)
                {
                    Confirm();
                    break;
                }
                if (escape && !_escapeWasDown)
                {
                    // Inside our own fiber: just stop the loop (Cancel() would abort this fiber).
                    _kind = TargetKind.None;
                    _fiber = null;
                    break;
                }
                _enterWasDown = enter;
                _escapeWasDown = escape;
                GameFiber.Sleep(25);
            }
        }

        private static void Confirm()
        {
            Vector3 origin = NativeFunction.Natives.GET_FINAL_RENDERED_CAM_COORD<Vector3>();
            Vector3 rotation = NativeFunction.Natives.GET_FINAL_RENDERED_CAM_ROT<Vector3>(2);
            double pitch = rotation.X * Math.PI / 180d;
            double yaw = rotation.Z * Math.PI / 180d;
            var direction = new Vector3(
                (float)(-Math.Sin(yaw) * Math.Cos(pitch)),
                (float)(Math.Cos(yaw) * Math.Cos(pitch)),
                (float)Math.Sin(pitch));

            var ray = World.TraceLine(origin, origin + direction * 55f, (TraceFlags)1);
            Vector3 aim = ray.HitPosition;
            if (!ray.Hit) aim = origin + direction * 55f;

            if (_kind == TargetKind.Ped)
            {
                Ped best = null;
                float bestDistance = float.MaxValue;
                foreach (Entity entity in World.GetEntities(aim, 7f, GetEntitiesFlags.ConsiderAllPeds))
                {
                    Ped ped = entity as Ped;
                    if (ped == null || !ped.Exists() || ped.IsDead || ped == Game.LocalPlayer.Character) continue;
                    float distance = ped.Position.DistanceTo(aim);
                    if (distance < bestDistance)
                    {
                        best = ped;
                        bestDistance = distance;
                    }
                }
                if (best == null)
                {
                    Game.DisplayNotification("~y~DELIB_K9~w~: aim closer to a suspect or pedestrian.");
                }
                else if (_drugSearch)
                {
                    K9Partner.StartTargetedSearch(best);
                }
                else
                {
                    K9Partner.Bite(best);
                }
            }
            else
            {
                Vehicle best = null;
                float bestDistance = float.MaxValue;
                foreach (Entity entity in World.GetEntities(aim, 9f, GetEntitiesFlags.ConsiderAllVehicles))
                {
                    Vehicle vehicle = entity as Vehicle;
                    if (vehicle == null || !vehicle.Exists()) continue;
                    float distance = vehicle.Position.DistanceTo(aim);
                    if (distance < bestDistance)
                    {
                        best = vehicle;
                        bestDistance = distance;
                    }
                }
                if (best == null)
                    Game.DisplayNotification("~y~DELIB_K9~w~: aim closer to a vehicle.");
                else
                    K9Partner.StartTargetedSearch(best);
            }
            _kind = TargetKind.None;
            _fiber = null;
        }
    }
}
