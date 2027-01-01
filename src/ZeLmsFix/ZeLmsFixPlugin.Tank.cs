using System.Globalization;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Timers;
using CounterStrikeSharp.API.Modules.Utils;

namespace ZeLmsFix;

public sealed partial class ZeLmsFixPlugin
{
    private const string TankDriverUi = "v_ui1";
    private static readonly Dictionary<string, string> ArtifactDriverUis = new(StringComparer.Ordinal)
    {
        ["zombie_alma"] = "Zombie_Item_Alma_UI",
        ["zombie_antlion"] = "Zombie_Item_Antlion_UI",
        ["zombie_boss"] = "Zombie_Item_Boss_Normal_UI",
        ["zombie_freezer"] = "Zombie_Item_Freezer_UI",
        ["zombie_jumper"] = GameUi,
        ["zombie_predator"] = "Zombie_Item_Predator_UI",
        ["zombie_shocker"] = "Zombie_Item_Shockwave_UI",
        ["zombie_summoner"] = "Zombie_Item_Summoner_UI",
        ["zombie_tank"] = "Zombie_Item_Tank_Game_UI",
        ["zombie_vortigaunt"] = "Zombie_Item_Vortigaunt_UI"
    };

    private sealed record TankDriverArtifact(string Role, byte Alpha, CHandle<CBaseEntity> ArtifactUi);

    private readonly Dictionary<uint, TankDriverArtifact> tankDriverArtifacts = [];

    private CHandle<CBaseEntity>? tankMeasure, tankActionCase;
    private int tankDirection, tankHeld, tankInputSerial;
    private CHandle<CBaseEntity>? tankHull, tankUpright, tankRamp;
    private float originalTankLimit;
    private (float X, float Y, float Z)? tankSample;
    private int nextTankStep;
    private static readonly TraceOptions TankGround = new() { InteractsWith = Masks.SolidBrushOnly, InteractsExclude = Contents.Debris };

    // The fifth-stage outer ridges have a cross-slope of up to 24 degrees on the driven route.
    private const float OuterBankLimit = 27f;
    private CHandle<CBaseEntity>? tankDrive, tankTurn, tankOuterField;
    private (float X, float Y, float Z, float Yaw)? tankTrail;
    private bool tankLeft, tankRight, tankCoasting;
    private int lastThrottle, lastSteer;
    private float tankSpeed, turnTrim;
    private float? aimYaw;
    private float aimSpeed;
    private int aimBrakeUntil;

    private bool OnOuterSlope(CBaseEntity hull, Vector pos, float dx, float dy, int throttle)
    {
        if (pos.Z is < 10600 or > 12416 || tankOuterField?.Value is not { IsValid: true })
            return false;

        // The leading roller can reach a bank before the centre, including on the core stairs.
        for (int ahead = 0; ahead <= (throttle == 0 ? 0 : 144); ahead += 144)
        {
            float x = pos.X + dx * ahead * throttle, y = pos.Y + dy * ahead * throttle;
            var hit = Trace.TraceHullShape(new Vector(x, y, pos.Z + 128), new Vector(x, y, pos.Z - 75),
                new Vector(-4, -4, -1), new Vector(4, 4, 1), hull, TankGround);
            if (!hit.IsAllSolid && hit.DidHit() && hit.Normal.Z is > 0.80f and < 0.997f)
                return true;
        }
        return false;
    }

    private void SteerTank(int steer, float yaw, bool far)
    {
        float dt = (far ? 2 : 1) * Server.TickInterval;
        float previous = (far ? tankTrail?.Yaw : aimYaw) ?? yaw;
        aimYaw = far ? null : yaw;
        if (steer != lastSteer || far) aimSpeed = 0;
        if (steer != lastSteer || !far) turnTrim = 0;
        if (tankTurn?.Value is not { IsValid: true } turn || (steer == 0 && lastSteer == 0)) return;
        float yawRate = MathF.IEEERemainder(yaw - previous, 360) / dt;
        if (far) aimBrakeUntil = 0;
        // On uneven ground the rollers can keep spinning after a tap. Never brake past zero.
        if (steer == 0 && Server.TickCount <= aimBrakeUntil && yawRate * lastSteer > 8)
        {
            float brake = Math.Clamp(0.026f * yawRate, -1.05f, 1.05f);
            turn.AcceptInput("Scale", value: brake.ToString(CultureInfo.InvariantCulture));
            return;
        }
        if (steer == 0)
            turn.AcceptInput("Deactivate");
        else
        {
            float torque;
            if (far)
            {
                float error = 50 * steer - yawRate;
                turnTrim = Math.Clamp(turnTrim + 0.07f * error * dt, -5, 5);
                torque = Math.Clamp(1.1f * steer + 0.043f * error + turnTrim, -8, 8);
            }
            else
            {
                // Give short sight corrections little momentum, then build up to a sustained sweep.
                aimBrakeUntil = Server.TickCount + 4;
                aimSpeed = Math.Min(26, Math.Max(6, aimSpeed) + 34 * dt);
                torque = Math.Clamp(1.1f * steer + 0.029f * (aimSpeed * steer - yawRate), -1.9f, 1.9f);
            }
            turn.AcceptInput("Scale", value: (-torque).ToString(CultureInfo.InvariantCulture));
            if (lastSteer == 0) turn.AcceptInput("Activate");
        }
        lastSteer = steer;
    }

    private void DriveTank(Vector pos, QAngle angles, float dx, float dy, int throttle, int steer, bool far, bool ramp)
    {
        var previous = tankTrail;
        tankTrail = (pos.X, pos.Y, pos.Z, angles.Y);
        if (previous is not { } p) return;

        // Measure VPhysics motion in the hull frame. AbsVelocity reads zero on this prop.
        float dt = 2 * Server.TickInterval;
        float vx = (pos.X - p.X) / dt, vy = (pos.Y - p.Y) / dt, vz = (pos.Z - p.Z) / dt;
        var (sin, cos) = MathF.SinCos(angles.Z * MathF.PI / 180);
        float along = (vx * dx + vy * dy) * cos + vz * sin;
        float lateral = vx * dy - vy * dx;
        float speed = MathF.CopySign(MathF.Sqrt(along * along + lateral * lateral), along);
        bool stable = MathF.Abs(angles.X) < 60 && MathF.Abs(angles.Z) < 60;

        if (tankDrive?.Value is not { IsValid: true } motor) return;
        if (!far || !stable)
        {
            if (lastThrottle != 0 || tankCoasting || throttle != 0) motor.AcceptInput("Scale", value: "0");
            lastThrottle = 0;
            tankCoasting = false;
            return;
        }
        if (throttle != lastThrottle)
        {
            tankSpeed = speed;
            tankCoasting = throttle == 0 && MathF.Abs(speed) > 3;
            lastThrottle = throttle;
        }
        if (throttle == 0 && !tankCoasting) return;

        // Keep the map's thrust during a step impulse so feedback cannot brake the airborne rollers.
        if (Server.TickCount < nextTankStep && throttle * along > 0)
        {
            tankSpeed = speed;
            motor.AcceptInput("Scale", value: throttle > 0 ? "1.5" : "-1.5");
            return;
        }

        // Limit stored error against a wall, never road speed. A collision also ends a coast.
        tankSpeed = Math.Clamp(tankSpeed, speed - 60, speed + 60);
        if (throttle == 0 || speed * throttle < -8 || tankSpeed * throttle < 0)
        {
            float step = (throttle == 0 ? 240 : 450) * dt;
            tankSpeed -= Math.Clamp(tankSpeed, -step, step);
            if (throttle == 0 && (MathF.Abs(speed) < 4 || tankSpeed * speed <= 0))
            {
                motor.AcceptInput("Scale", value: "0");
                tankCoasting = false;
                return;
            }
        }
        else
            tankSpeed += 300 * dt * throttle;

        float traction = Math.Clamp(tankSpeed / 55, -1, 1);
        float drive = (1.26f + 0.55f * Math.Abs(steer)) * traction + sin * (sin * traction < 0 ? 2.12f : 1.03f);
        // Sustained high force against a vertical face can lift a stationary hull.
        float force = !ramp && MathF.Abs(angles.Z) < 2 && MathF.Abs(along) < 8 ? 1.5f : 4.5f;
        float scale = Math.Clamp(drive + 0.045f * (tankSpeed - speed), -force, force);
        motor.AcceptInput("Scale", value: scale.ToString(CultureInfo.InvariantCulture));
    }

    private void EndTankRide()
    {
        if (Options?.TankTerrainAssist == true && tankUpright?.Value is { IsValid: true } controller)
        {
            controller.As<CKeepUpright>().AngularLimit = originalTankLimit;
            controller.AcceptInput(tankRamp?.Value?.As<CLogicBranch>().InValue == true ? "TurnOff" : "TurnOn");
        }
        if (tankDrive?.Value is { IsValid: true } motor) motor.AcceptInput("Scale", value: "0");
        if (tankTurn?.Value is { IsValid: true } turn) turn.AcceptInput("Deactivate");
        tankInputSerial++;
        tankHeld = tankDirection = lastThrottle = lastSteer = 0;
        tankLeft = tankRight = tankCoasting = false;
        tankSpeed = turnTrim = 0;
        aimYaw = null;
        aimSpeed = 0;
        aimBrakeUntil = 0;
        tankTrail = null;
        tankDrive = tankTurn = tankOuterField = null;
        tankHull = tankUpright = tankRamp = null;
        tankSample = null;
        nextTankStep = 0;
    }

    private void AssistTank()
    {
        if (tankHull == null || Server.MapName != Map ||
            tankHull.Value is not { IsValid: true, AbsOrigin: { } pos, AbsRotation: { } angles } hull)
            return;

        // The model drives along local Y. Pitch is side lean, roll follows the ramp.
        float side = MathF.Abs(angles.X), slope = MathF.Abs(angles.Z);
        bool far = tankMeasure?.Value?.As<CLogicMeasureMovement>().MeasureTarget.Value?.Entity?.Name == "v_destination1";
        bool driveTick = Server.TickCount % 2 == 0;
        int steer = tankLeft == tankRight ? 0 : tankLeft ? 1 : -1;
        if (Options?.TankDrive91 == true && (!far || (driveTick && tankTrail != null)))
            SteerTank(side < 60 && slope < 60 ? steer : 0, angles.Y, far);
        if (!driveTick) return;
        bool ramp = tankRamp?.Value?.As<CLogicBranch>().InValue == true;
        bool driving = far && tankDirection != 0;
        int throttle = !driving ? 0 : tankDirection == 1 ? 1 : -1;
        var (sin, cos) = MathF.SinCos(angles.Y * MathF.PI / 180);
        bool hillside = OnOuterSlope(hull, pos, -sin, cos, throttle);
        ramp |= hillside;
        if (Options?.TankDrive91 == true)
            DriveTank(pos, angles, -sin, cos, throttle, steer, far, ramp);
        if (Options?.TankTerrainAssist != true) return;
        if (tankUpright?.Value is { IsValid: true } controller)
        {
            var upright = controller.As<CKeepUpright>();
            // Resist a developing roll. Once on its side or roof, wait for the driver's throttle.
            bool balance = side >= 70 || slope >= 70 ? driving :
                !ramp || side > (hillside ? OuterBankLimit : 18) || slope > 50 || (upright.Active && (side >= 10 || slope >= 30));
            if (balance != upright.Active)
                upright.AcceptInput(balance ? "TurnOn" : "TurnOff");
        }

        if (!driving || side > 8 || slope > 8 || Server.TickCount < nextTankStep)
        {
            tankSample = null;
            return;
        }

        // VPhysics reports zero AbsVelocity even while driving. Measure travel over eight ticks.
        if (Server.TickCount % 8 != 0) return;
        var last = tankSample;
        tankSample = (pos.X, pos.Y, pos.Z);
        if (last is not { } prev || MathF.Abs(pos.Z - prev.Z) > 1)
            return;
        float travel = MathF.Max(MathF.Abs(pos.X - prev.X), MathF.Abs(pos.Y - prev.Y));
        if (travel > 15) return;

        float dx = -sin * throttle, dy = cos * throttle;
        // The M1A2 underside is 15.53 units above its origin. Ignore both debris-group rollers.
        float Ground(float ahead, float across, float half)
        {
            float x = pos.X + dx * ahead - dy * across, y = pos.Y + dy * ahead + dx * across;
            var hit = Trace.TraceHullShape(new Vector(x, y, pos.Z + 64), new Vector(x, y, pos.Z - 6),
                new Vector(-half, -half, -1), new Vector(half, half, 1), hull, TankGround);
            return hit.IsAllSolid || !hit.DidHit() ? float.NaN : hit.EndPos.Z - pos.Z - 16.53f;
        }
        // The nose can already be partway up a lip when the rollers jam.
        float edge = Ground(160, 0, 64), floor = Ground(0, 0, 24);
        float rise = edge - floor;
        if (!(floor is >= -21 and <= 2 && edge is >= -0.5f and <= 43 && rise is >= 2 and <= 43))
            return;

        // Lift just before contact on taller steps so the front roller cannot wedge under the lip.
        if (travel > 2 && rise <= 19) return;
        if (rise > 19 || edge > 19 || ramp)
        {
            // A taller step needs support beyond the lip under both tracks and space above it.
            if (!(Ground(80, 0, 8) - floor < rise * 0.4f &&
                MathF.Abs(Ground(238, -42, 8) - edge) <= 10 && MathF.Abs(Ground(238, 42, 8) - edge) <= 10))
                return;
            float z = pos.Z + edge + 28;
            var room = Trace.TraceHullShape(new Vector(pos.X, pos.Y, z), new Vector(pos.X + dx * 272, pos.Y + dy * 272, z),
                new Vector(-48, -48, 0), new Vector(48, 48, 100), hull, TankGround);
            if (room.IsAllSolid || room.DidHit()) return;
        }
        float push = rise > 19 ? 135 : 90;
        hull.Teleport(null, null, new Vector(dx * push, dy * push, MathF.Sqrt(2 * 805 * (edge + 4))));
        nextTankStep = Server.TickCount + 48;
    }

    private HookResult OnTankKey(CEntityIOOutput output, string name, CEntityInstance? activator,
        CEntityInstance? caller, CVariant value, float delay)
    {
        if (caller?.Entity?.Name != TankDriverUi || Server.MapName != Map)
            return HookResult.Continue;

        if (Options?.TankDrive91 == true && name is "OnCase12" or "OnCase14" or "OnCase22" or "OnCase24")
        {
            if (tankTurn?.Value is not { IsValid: true }) return HookResult.Continue;
            if (name is "OnCase12" or "OnCase22") tankLeft = name == "OnCase12";
            else tankRight = name == "OnCase14";
            return HookResult.Handled;
        }

        if (name is "OnCase01" or "OnCase02")
        {
            EndTankRide();
            if (name == "OnCase02" && activator is { IsValid: true, DesignerName: "player" })
            {
                // One second after exit the map zeros the body angles. The eyes still hold the driver's aim this tick.
                var driver = new CHandle<CCSPlayerPawn>(activator.EntityHandle.Raw);
                Server.RunOnTick(Server.TickCount + (int)MathF.Round(1f / Server.TickInterval), () =>
                {
                    if (loaded && Server.MapName == Map && driver.Value is { IsValid: true, LifeState: 0 } pawn &&
                        pawn.Entity?.Name != "driver1" && pawn.AbsRotation is { X: 0, Y: 0, Z: 0 })
                        pawn.Teleport(null, new QAngle(pawn.EyeAngles.X, pawn.EyeAngles.Y, 0), null);
                });
            }
            if (name == "OnCase01" && FindEntity("prop_physics", "v_model1", ref tankHull) != null &&
                FindEntity("phys_keepupright", "tankkeepupright", ref tankUpright)?.As<CKeepUpright>() is { } upright)
            {
                originalTankLimit = upright.AngularLimit;
                if (Options?.TankTerrainAssist == true)
                    upright.AngularLimit = 40;
                FindEntity("logic_branch", "tankonramp", ref tankRamp);
                FindEntity("trigger_multiple", "stage_5_top_speed_up", ref tankOuterField);
                FindEntity("logic_measure_movement", "v_measure1", ref tankMeasure);
                if (Options?.TankDrive91 == true)
                {
                    if (FindEntity("phys_thruster", "v_y1", ref tankDrive)?.UniqueHammerID != "13866") tankDrive = null;
                    if (FindEntity("phys_thruster", "v_x1", ref tankTurn)?.UniqueHammerID != "13865") tankTurn = null;
                }
            }
        }
        if (name == "OnCase16")
        {
            // Release the old thruster or cannon before replaying a held key in the new view.
            int held = tankHeld, direction = tankDirection;
            tankHeld = 0;
            if (direction != 0)
                caller.AcceptInput("InValue", activator, caller, direction == 1 ? "UnpressedForward" : "UnpressedBack");
            tankHeld = held;
            tankDirection = direction;
        }
        else if (name is "OnCase11" or "OnCase13")
        {
            tankDirection = name == "OnCase11" ? 1 : 2;
            tankHeld |= tankDirection;
        }
        else if (name is "OnCase21" or "OnCase23")
        {
            tankHeld &= ~(name == "OnCase21" ? 1 : 2);
            tankDirection = tankHeld;
            // A release stops both map actions. Replay the other key if still held.
            if (tankDirection != 0)
                caller.AcceptInput("InValue", activator, caller, tankDirection == 1 ? "PressedForward" : "PressedBack");
        }
        return HookResult.Continue;
    }

    private HookResult OnTankSelection(CEntityIOOutput output, string name, CEntityInstance? activator,
        CEntityInstance? caller, CVariant value, float delay)
    {
        if (caller?.Entity?.Name != "Tank_Action_Selector" || Server.MapName != Map ||
            FindEntity("logic_measure_movement", "v_measure1", ref tankMeasure) is null ||
            FindEntity("logic_case", "Tank_Action_Selector_Case", ref tankActionCase) is null)
            return HookResult.Continue;

        // W/S and right-click can add to the same counter in one tick. Let the camera relays settle first.
        int serial = ++tankInputSerial;
        var counter = new CHandle<CBaseEntity>(caller.EntityHandle.Raw);
        var driver = activator is null ? null : new CHandle<CBaseEntity>(activator.EntityHandle.Raw);
        Server.NextFrame(() =>
        {
            if (!loaded || serial != tankInputSerial || Server.MapName != Map ||
                counter.Value is not { IsValid: true } selector || tankMeasure?.Value is not { IsValid: true } camera ||
                tankActionCase?.Value is not { IsValid: true } actions)
                return;

            var target = camera.As<CLogicMeasureMovement>().MeasureTarget.Value?.Entity?.Name;
            if (target is not ("v_destination1" or "v_destination_driver1"))
                return;
            bool near = target == "v_destination_driver1";
            selector.AcceptInput("SetValueNoFire", value: near ? "10" : "0");
            if (tankDirection != 0 && driver?.Value is { IsValid: true } pawn)
            {
                actions.AcceptInput("InValue", pawn, selector, ((near ? 10 : 0) + tankDirection).ToString(CultureInfo.InvariantCulture));
            }
        });
        return HookResult.Handled;
    }

    private void LoadTankArtifactFix()
    {
        foreach (string key in new[] { "OnCase01", "OnCase02", "OnCase11", "OnCase12", "OnCase13", "OnCase14",
            "OnCase16", "OnCase21", "OnCase22", "OnCase23", "OnCase24" })
            RegisterOutput("logic_case", key, OnTankKey);
        RegisterOutput("math_counter", "OutValue", OnTankSelection);
        if (Options is { TankDrive91: true } or { TankTerrainAssist: true })
            RegisterListener<Listeners.OnTick>(AssistTank);
        RegisterListener<Listeners.OnMapEnd>(EndTankRide);

        // Stage 5 parks the tank two seconds after the east door opens, even if a driver boarded early.
        RegisterOutput("func_door", "OnFullyOpen", (_, _, _, caller, _, _) =>
        {
            if (Server.MapName != Map || caller?.Entity?.Name != "stage_x_lower_door_5" ||
                caller.As<CBaseEntity>().UniqueHammerID != "930")
                return HookResult.Continue;

            var door = new CHandle<CBaseEntity>(caller.EntityHandle.Raw);
            Server.RunOnTick(Server.TickCount + (int)MathF.Round(2f / Server.TickInterval) + 1, () =>
            {
                if (loaded && Server.MapName == Map && door.Value is { IsValid: true } &&
                    tankHull?.Value is { IsValid: true, UniqueHammerID: "13860" } hull)
                    hull.AcceptInput("EnableMotion");
            });
            return HookResult.Continue;
        }, HookMode.Post);

        // Hammer 14012 uses OnEndTouchX instead of OnEndTouch for both exit actions.
        RegisterOutput("trigger_multiple", "OnEndTouch", (_, _, activator, caller, _, _) =>
        {
            if (caller?.Entity?.Name == "tankuprightfixer" && activator?.Entity?.Name == "v_model1" &&
                Server.MapName == Map && caller.As<CBaseEntity>().UniqueHammerID == "14012")
            {
                CHandle<CBaseEntity>? controller = null, ramp = null;
                FindEntity("phys_keepupright", "tankkeepupright", ref controller)?.AcceptInput("TurnOn", activator, caller);
                FindEntity("logic_branch", "tankonramp", ref ramp)?.AcceptInput("SetValue", activator, caller, "0");
            }
            return HookResult.Continue;
        });

        RegisterListener<Listeners.OnMapEnd>(tankDriverArtifacts.Clear);
        RegisterEventHandler<EventRoundStart>((_, _) =>
        {
            EndTankRide();
            tankDriverArtifacts.Clear();
            return HookResult.Continue;
        });
        RegisterEventHandler<EventPlayerSpawn>((ev, _) =>
        {
            if (ev.Userid?.PlayerPawn.Value is { IsValid: true } pawn)
                tankDriverArtifacts.Remove(pawn.EntityHandle.Raw);
            return HookResult.Continue;
        });

        RegisterOutput("logic_case", "OnCase01", (_, _, activator, caller, _, _) =>
        {
            if (Server.MapName != Map || caller?.Entity?.Name != TankDriverUi ||
                activator is not { IsValid: true, DesignerName: "player" })
                return HookResult.Continue;

            var pawn = new CCSPlayerPawn(activator.Handle);
            uint id = pawn.EntityHandle.Raw;
            tankDriverArtifacts.Remove(id);
            if (pawn is { LifeState: 0, TeamNum: (byte)CsTeam.Terrorist } &&
                pawn.Entity?.Name is { } role && ArtifactDriverUis.TryGetValue(role, out var uiName))
            {
                CHandle<CBaseEntity>? cache = null;
                if (FindEntity("logic_case", uiName, ref cache) is { } ui)
                    tankDriverArtifacts[id] = new(role, pawn.Render.A, new(ui.EntityHandle.Raw));
            }
            return HookResult.Continue;
        }, HookMode.Pre);

        RegisterOutput("logic_case", "OnCase02", (_, _, activator, caller, _, _) =>
        {
            if (Server.MapName != Map || activator is not { IsValid: true, DesignerName: "player" } ||
                !tankDriverArtifacts.TryGetValue(activator.EntityHandle.Raw, out var artifact))
                return HookResult.Continue;

            if (caller?.EntityHandle.Raw == artifact.ArtifactUi.Raw)
                tankDriverArtifacts.Remove(activator.EntityHandle.Raw);
            if (caller?.Entity?.Name != TankDriverUi || activator.Entity?.Name != "driver1")
                return HookResult.Continue;

            var player = new CHandle<CCSPlayerPawn>(activator.EntityHandle.Raw);
            // The tank writes nodriver 0.3 seconds after exiting.
            AddTimer(0.4f, () => RestoreTankArtifact(player, artifact), TimerFlags.STOP_ON_MAPCHANGE);
            return HookResult.Continue;
        }, HookMode.Pre);
    }

    private void RestoreTankArtifact(CHandle<CCSPlayerPawn> handle, TankDriverArtifact artifact)
    {
        if (!loaded || Server.MapName != Map ||
            !tankDriverArtifacts.TryGetValue(handle.Raw, out var current) || !ReferenceEquals(current, artifact))
            return;

        tankDriverArtifacts.Remove(handle.Raw);
        if (handle.Value is not { IsValid: true, LifeState: 0, TeamNum: (byte)CsTeam.Terrorist } pawn ||
            pawn.Entity?.Name != "nodriver" || artifact.ArtifactUi.Value is not { IsValid: true })
            return;

        pawn.AcceptInput("KeyValues", pawn, pawn, "targetname " + artifact.Role);
        pawn.AcceptInput("Alpha", pawn, pawn, artifact.Alpha.ToString(CultureInfo.InvariantCulture));
    }
}
