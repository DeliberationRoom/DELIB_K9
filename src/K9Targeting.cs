using System;
using System.Runtime.ExceptionServices;
using System.Security;
using System.Windows.Forms;
using Rage;
using Rage.Native;

namespace DELIB_K9
{
    internal enum TargetKind
    {
        None,
        PedBite,
        LookSniff
    }

    /// <summary>
    /// Bite targeting still uses free-aim (pursuits). Sniff targeting is look-at only:
    /// a camera-forward ray with a marker, player kept unarmed, no aim pose and no
    /// suspect/PR stop call — so a normal encounter is not aggravated.
    /// </summary>
    internal static class K9Targeting
    {
        private const uint Unarmed = 0xA2719263u;
        private const float LookRange = 40f;
        private static readonly TraceFlags LookTrace =
            TraceFlags.IntersectWorld | TraceFlags.IntersectVehicles |
            TraceFlags.IntersectPeds | TraceFlags.IntersectPedsSimpleCollision;

        private static TargetKind _kind = TargetKind.None;
        private static GameFiber _fiber;
        private static bool _enterWasDown;
        private static bool _escapeWasDown;
        private static Entity _hovered;
        private static bool _markerOn;
        private static Vector3 _markerPos;
        private static float _markerHeight;

        private static uint _savedWeapon;
        private static bool _disarmed;
        private static bool _renderHooked;

        internal static bool Active
        {
            get { return _kind != TargetKind.None; }
        }

        /// <summary>Old entry: drugSearch now starts look-at sniff (no aim). Bite stays aim-based.</summary>
        internal static void BeginPedTarget(bool drugSearch)
        {
            if (drugSearch) BeginLookSniff();
            else BeginBiteTarget();
        }

        /// <summary>Old vehicle-search entry: now look-at sniff, never free-aim.</summary>
        internal static void BeginVehicleTarget()
        {
            BeginLookSniff();
        }

        internal static void BeginBiteTarget()
        {
            _kind = TargetKind.PedBite;
            _hovered = null;
            _enterWasDown = true;
            _escapeWasDown = true;
            Start();
        }

        /// <summary>Look-at sniff picker: camera ray, highlight, ENTER confirms, ESC cancels. Player stays unarmed.</summary>
        internal static void BeginLookSniff()
        {
            if (!K9Partner.IsEquipped)
            {
                Game.DisplayNotification("~y~DELIB_K9~w~: no K9 deployed.");
                return;
            }
            if (K9Partner.Type != DogType.Drug)
            {
                Game.DisplayNotification("~y~DELIB_K9~w~: sniff is only available with the Labrador drug K9.");
                return;
            }
            if (K9Partner.IsBusy)
            {
                Game.DisplayNotification("~y~DELIB K9~w~: the dog is already busy.");
                return;
            }
            if (K9Partner.IsInVehicle)
            {
                Game.DisplayNotification("~y~DELIB K9~w~: let the dog out of the vehicle first.");
                return;
            }
            _kind = TargetKind.LookSniff;
            _hovered = null;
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
            CleanupLookState();
            _kind = TargetKind.None;
            _hovered = null;
            Fibers.SafeAbort(ref _fiber);
        }

        private static void FinishFromFiber()
        {
            CleanupLookState();
            _kind = TargetKind.None;
            _hovered = null;
            _fiber = null;
        }

        private static void UpdateLoop()
        {
            try
            {
                if (_kind == TargetKind.LookSniff) HolsterPlayer();

                while (_kind != TargetKind.None)
                {
                    if (_kind == TargetKind.LookSniff) LookSniffFrame();
                    else BiteFrame();

                    bool enter = Game.IsKeyDownRightNow(Keys.Enter);
                    bool escape = Game.IsKeyDownRightNow(Keys.Escape);
                    if (enter && !_enterWasDown)
                    {
                        if (_kind == TargetKind.LookSniff) ConfirmLookSniff();
                        else ConfirmBite();
                        break;
                    }
                    if (escape && !_escapeWasDown)
                    {
                        break;
                    }
                    _enterWasDown = enter;
                    _escapeWasDown = escape;
                    GameFiber.Yield();
                }
            }
            catch (System.Threading.ThreadAbortException) { }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_K9] targeting failed: " + ex);
            }
            finally
            {
                FinishFromFiber();
            }
        }

        // ----- Bite (free-aim is intended; pursuits) --------------------------------

        private static void BiteFrame()
        {
            Game.DisplayHelp("DELIB K9 targeting: aim at the ped and press ~b~ENTER~w~ to bite or ~b~ESC~w~ to cancel.");
        }

        private static void ConfirmBite()
        {
            Vector3 origin, direction;
            CameraRay(out origin, out direction);
            Ped dog = K9Partner.Partner;
            Ped best = null;
            // Prefer a ped the camera ray actually hits; IntersectWorld-only used to pass through the
            // subject and pick someone around a far ground point (or miss and get a stale/wrong ped).
            try
            {
                var ray = World.TraceLine(origin, origin + direction * 55f,
                    TraceFlags.IntersectWorld | TraceFlags.IntersectPeds | TraceFlags.IntersectPedsSimpleCollision);
                if (ray.Hit)
                {
                    try
                    {
                        Ped hitPed = ray.HitEntity as Ped;
                        if (SafePed.Alive(hitPed)
                            && hitPed != Game.LocalPlayer.Character && hitPed != dog && hitPed.IsHuman)
                            best = hitPed;
                    }
                    catch { }
                }
                Vector3 aim = ray.Hit ? ray.HitPosition : origin + direction * 55f;
                if (best == null)
                {
                    float bestDistance = float.MaxValue;
                    foreach (Entity entity in World.GetEntities(aim, 7f, GetEntitiesFlags.ConsiderAllPeds))
                    {
                        Ped ped = entity as Ped;
                        if (!SafePed.Alive(ped)) continue;
                        if (ped == Game.LocalPlayer.Character || ped == dog || !ped.IsHuman) continue;
                        float distance = ped.Position.DistanceTo(aim);
                        if (distance < bestDistance)
                        {
                            best = ped;
                            bestDistance = distance;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_K9] ConfirmBite ray failed: " + ex.Message);
            }
            if (best == null)
                Game.DisplayNotification("~y~DELIB_K9~w~: aim closer to a suspect or pedestrian.");
            else
                K9Partner.Bite(best);
        }

        // ----- Look-at sniff (no weapon, no aim pose) --------------------------------

        private static void LookSniffFrame()
        {
            KeepUnarmedAndUnaimed();
            _hovered = FindLookTarget();
            CacheLookMarker(_hovered);
            if (SafePed.Valid(_hovered))
            {
                string kind = (_hovered is Vehicle) ? "vehicle" : "person";
                Game.DisplayHelp("DELIB K9: sniff this " + kind + ". ~b~ENTER~w~ to confirm, ~b~ESC~w~ to cancel. Do not aim a weapon.");
            }
            else
            {
                Game.DisplayHelp("DELIB K9: look at a person or vehicle (not police, do not aim). ~b~ENTER~w~ to sniff, ~b~ESC~w~ to cancel.");
            }
        }

        private static void ConfirmLookSniff()
        {
            Entity target = _hovered;
            if (!SafePed.Valid(target))
                target = FindLookTarget();
            if (!SafePed.Valid(target))
            {
                Game.DisplayNotification("~y~DELIB_K9~w~: look at a person or vehicle first (not police).");
                return;
            }
            K9Partner.BeginSniff(target, true);
        }

        private static Entity FindLookTarget()
        {
            Vector3 origin, direction;
            CameraRay(out origin, out direction);
            Vector3 end = origin + direction * LookRange;

            try
            {
                var ray = World.TraceLine(origin, end, LookTrace);
                if (ray.Hit)
                {
                    Entity hit = null;
                    try { hit = ray.HitEntity; } catch { hit = null; }
                    Entity resolved = ResolveSniffEntity(hit);
                    if (resolved != null) return resolved;
                    end = ray.HitPosition;
                }
            }
            catch { }

            Entity best = null;
            float bestScore = 3.2f;
            float span = origin.DistanceTo(end) + 4f;
            Vector3 mid = origin + direction * (span * 0.5f);
            foreach (Entity entity in World.GetEntities(mid, span,
                GetEntitiesFlags.ConsiderAllPeds | GetEntitiesFlags.ConsiderAllVehicles))
            {
                Entity resolved = ResolveSniffEntity(entity);
                if (resolved == null) continue;
                Vector3 point = resolved.Position;
                float along = Vector3.Dot(point - origin, direction);
                if (along < 0.6f || along > LookRange) continue;
                float off = point.DistanceTo(origin + direction * along);
                float limit = (resolved is Vehicle) ? 3.2f : 1.7f;
                if (off <= limit && off < bestScore)
                {
                    bestScore = off;
                    best = resolved;
                }
            }
            return best;
        }

        /// <summary>A sniffable ped or vehicle, or the vehicle a looked-at occupant is in. Never cops or police cars.</summary>
        private static Entity ResolveSniffEntity(Entity entity)
        {
            if (!SafePed.Valid(entity)) return null;
            Ped ped = entity as Ped;
            if (ped != null)
            {
                if (!SafePed.Alive(ped) || ped == Game.LocalPlayer.Character || !ped.IsHuman) return null;
                if (ped.IsInAnyVehicle(false))
                {
                    Vehicle ridden = null;
                    try { ridden = ped.CurrentVehicle; } catch { }
                    if (SafePed.Valid(ridden) && IsSniffableVehicle(ridden)) return ridden;
                    return null;
                }
                if (PoliceCheck.IsPolice(ped)) return null;
                return ped;
            }
            Vehicle vehicle = entity as Vehicle;
            if (vehicle != null && IsSniffableVehicle(vehicle)) return vehicle;
            return null;
        }

        private static bool IsSniffableVehicle(Vehicle vehicle)
        {
            return SafePed.Valid(vehicle) && !PoliceCheck.IsPolice(vehicle);
        }

        private static void HolsterPlayer()
        {
            _disarmed = false;
            _savedWeapon = 0;
            try
            {
                Ped player = Game.LocalPlayer.Character;
                if (player == null || !player.Exists()) return;
                try
                {
                    NativeFunction.Natives.SET_PLAYER_FORCED_AIM(Game.LocalPlayer, false);
                }
                catch { }
                WeaponDescriptor equipped = player.Inventory.EquippedWeapon;
                if (equipped != null)
                {
                    uint hash = (uint)equipped.Hash;
                    if (hash != 0 && hash != Unarmed) _savedWeapon = hash;
                }
                NativeFunction.Natives.SET_CURRENT_PED_WEAPON(player, Unarmed, true);
                _disarmed = true;
            }
            catch (Exception ex)
            {
                Game.LogTrivial("[DELIB_K9] look-sniff holster failed: " + ex.Message);
            }
            HookRender(true);
        }

        /// <summary>Stay unarmed and never enter an aim pose. Does not mark peds or call PR.</summary>
        private static void KeepUnarmedAndUnaimed()
        {
            try
            {
                Ped player = Game.LocalPlayer.Character;
                if (player != null && player.Exists())
                {
                    NativeFunction.Natives.SET_CURRENT_PED_WEAPON(player, Unarmed, true);
                    try { NativeFunction.Natives.SET_PLAYER_FORCED_AIM(Game.LocalPlayer, false); } catch { }
                }
                // Attack, aim, melee, weapon wheel. Look (1, 2) stays enabled so the camera can be used.
                int[] controls = { 19, 24, 25, 37, 45, 68, 69, 70, 92, 114, 140, 141, 142, 257, 263, 264, 331 };
                for (int i = 0; i < controls.Length; i++)
                    NativeFunction.Natives.DISABLE_CONTROL_ACTION(0, controls[i], true);
            }
            catch { }
        }

        private static void CleanupLookState()
        {
            HookRender(false);
            _markerOn = false;
            if (!_disarmed) { _savedWeapon = 0; return; }
            _disarmed = false;
            try
            {
                Ped player = Game.LocalPlayer.Character;
                if (player != null && player.Exists() && _savedWeapon != 0 && _savedWeapon != Unarmed)
                    NativeFunction.Natives.SET_CURRENT_PED_WEAPON(player, _savedWeapon, true);
            }
            catch { }
            _savedWeapon = 0;
        }

        private static void HookRender(bool on)
        {
            if (on)
            {
                if (_renderHooked) return;
                Game.RawFrameRender += RenderLookMarker;
                _renderHooked = true;
            }
            else if (_renderHooked)
            {
                Game.RawFrameRender -= RenderLookMarker;
                _renderHooked = false;
            }
        }

        private static void CacheLookMarker(Entity ent)
        {
            _markerOn = false;
            Vector3 pos;
            if (!SafePed.TryPosition(ent, out pos)) return;
            float height = (ent is Vehicle) ? 1.7f : 1.15f;
            try
            {
                Vector3 min, max;
                NativeFunction.Natives.GET_MODEL_DIMENSIONS(ent.Model.Hash, out min, out max);
                height = Math.Max(0.7f, max.Z + 0.3f);
            }
            catch { }
            _markerPos = pos;
            _markerHeight = height;
            _markerOn = true;
        }

        [HandleProcessCorruptedStateExceptions]
        [SecurityCritical]
        private static void RenderLookMarker(object sender, GraphicsEventArgs e)
        {
            // Draw only from a cache filled on the game fiber — do not read Entity on the render thread.
            if (_kind != TargetKind.LookSniff || !_markerOn) return;
            try
            {
                Vector3 pos = _markerPos;
                float height = _markerHeight;
                NativeFunction.Natives.DRAW_MARKER(2, pos.X, pos.Y, pos.Z + height,
                    0f, 0f, 0f, 0f, 180f, 0f, 0.38f, 0.38f, 0.38f,
                    57, 130, 181, 230, true, true, 2, false, null, null, false);
                NativeFunction.Natives.DRAW_MARKER(1, pos.X, pos.Y, pos.Z - 0.95f,
                    0f, 0f, 0f, 0f, 0f, 0f, 0.85f, 0.85f, 0.28f,
                    57, 130, 181, 130, false, false, 2, false, null, null, false);
            }
            catch { }
        }

        private static void CameraRay(out Vector3 origin, out Vector3 direction)
        {
            origin = NativeFunction.Natives.GET_FINAL_RENDERED_CAM_COORD<Vector3>();
            Vector3 rotation = NativeFunction.Natives.GET_FINAL_RENDERED_CAM_ROT<Vector3>(2);
            double pitch = rotation.X * Math.PI / 180d;
            double yaw = rotation.Z * Math.PI / 180d;
            direction = new Vector3(
                (float)(-Math.Sin(yaw) * Math.Cos(pitch)),
                (float)(Math.Cos(yaw) * Math.Cos(pitch)),
                (float)Math.Sin(pitch));
        }
    }
}