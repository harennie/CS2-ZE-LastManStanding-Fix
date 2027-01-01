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
    private int tankDirection, tankInputSerial;
    private CHandle<CBaseEntity>? tankHull, tankUpright, tankRamp;
    private float originalTankLimit;
    private (float X, float Y, float Z)? tankSample;
    private int nextTankStep;
    private static readonly TraceOptions TankGround = new() { InteractsWith = Masks.SolidBrushOnly, InteractsExclude = Contents.Debris };

    // The fifth-stage outer ridges have a cross-slope of up to 24 degrees on the driven route.
    private const float OuterBankLimit = 27f;
    private CHandle<CBaseEntity>? tankDrive, tankOuterField;
    private (float X, float Y)? tankTrail;
    private bool tankClimbing;

    private bool FollowOuterSlope(CBaseEntity hull, Vector pos, float yaw, bool driving, bool stable)
    {
        bool hillside = false, boost = false;
        int sign = tankDirection == 1 ? 1 : -1;
        // Stage 5's diagonal approaches reach further inward than the straight sections.
        // The core approach rises from 12288 to 12416, above the zombie speed field.
        if (pos.Z is >= 10600 and <= 12416 && tankOuterField?.Value is { IsValid: true })
        {
            // The outdoor terrain is outside tankuprightfixer. Follow actual ground, not hull tilt.
            float radians = yaw * MathF.PI / 180;
            float dx = -sign * MathF.Sin(radians), dy = sign * MathF.Cos(radians);
            // The leading roller can hit a bank while the centre is still on flat ground.
            for (int ahead = 0; ahead <= (driving ? 144 : 0); ahead += 144)
            {
                float sx = pos.X + dx * ahead, sy = pos.Y + dy * ahead;
                var hit = Trace.TraceHullShape(new Vector(sx, sy, pos.Z + 128), new Vector(sx, sy, pos.Z - 75),
                    new Vector(-4, -4, -1), new Vector(4, 4, 1), hull, TankGround);
                if (hit.IsAllSolid || !hit.DidHit() || hit.Normal.Z is <= 0.80f or >= 0.997f)
                    continue;
                hillside = true;
                float grade = -(dx * hit.Normal.X + dy * hit.Normal.Y);
                // Use displacement because VPhysics does not expose the hull speed through AbsVelocity.
                // A sideways bank under the hull must not hide the climb under the leading roller.
                if (grade <= 0.06f) continue;
                if (driving && stable && tankTrail is { } last)
                {
                    float x = pos.X - last.X, y = pos.Y - last.Y;
                    float limit = (tankClimbing ? 260 : 190) * 2 * Server.TickInterval;
                    boost = x * x + y * y < limit * limit;
                }
                break;
            }
        }
        tankTrail = hillside && driving ? (pos.X, pos.Y) : null;
        if (boost != tankClimbing && tankDrive?.Value is { IsValid: true } motor)
        {
            float scale = driving ? sign * (boost ? 2f : 1.5f) : 0f;
            motor.AcceptInput("Scale", value: scale.ToString(CultureInfo.InvariantCulture));
        }
        tankClimbing = boost;
        return hillside;
    }

    private void EndTankRide()
    {
        if (Options?.TankTerrainAssist == true && tankUpright?.Value is { IsValid: true } controller)
        {
            controller.As<CKeepUpright>().AngularLimit = originalTankLimit;
            controller.AcceptInput(tankRamp?.Value?.As<CLogicBranch>().InValue == true ? "TurnOff" : "TurnOn");
        }
        if (tankClimbing && tankDrive?.Value is { IsValid: true } motor)
            motor.AcceptInput("Scale", value: "0");
        tankClimbing = false;
        tankTrail = null;
        tankDrive = tankOuterField = null;
        tankHull = tankUpright = tankRamp = null;
        tankSample = null;
        nextTankStep = 0;
    }

    private void AssistTank()
    {
        if (tankHull == null || Server.TickCount % 2 != 0 || Server.MapName != Map ||
            tankHull.Value is not { IsValid: true, AbsOrigin: { } pos, AbsRotation: { } angles } hull)
            return;

        // The model drives along local Y. Pitch is side lean, roll follows the ramp.
        float side = MathF.Abs(angles.X), slope = MathF.Abs(angles.Z);
        bool ramp = tankRamp?.Value?.As<CLogicBranch>().InValue == true;
        bool driving = tankDirection != 0 && tankMeasure?.Value?.As<CLogicMeasureMovement>().MeasureTarget.Value?.Entity?.Name == "v_destination1";
        bool hillside = FollowOuterSlope(hull, pos, angles.Y, driving, side < OuterBankLimit && slope < 45);
        ramp |= hillside;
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

        float yaw = angles.Y * MathF.PI / 180;
        int sign = tankDirection == 1 ? 1 : -1;
        float dx = -MathF.Sin(yaw) * sign, dy = MathF.Cos(yaw) * sign;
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

        if (Options?.TankDrive67 == true && name is "OnCase12" or "OnCase14")
        {
            CHandle<CBaseEntity>? steering = null;
            if (FindEntity("phys_thruster", "v_x1", ref steering) is not { UniqueHammerID: "13865" } thruster)
                return HookResult.Continue;

            // Retain the map's Scale and Activate sequence with a stronger steering impulse.
            thruster.AddEntityIOEvent("Scale", activator, caller, name == "OnCase12" ? "-1.15" : "1.15");
            thruster.AddEntityIOEvent("Activate", activator, caller, "1");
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
                if (FindEntity("trigger_multiple", "stage_5_top_speed_up", ref tankOuterField) != null && Options?.TankDrive67 == true)
                    FindEntity("phys_thruster", "v_y1", ref tankDrive);
            }
        }
        if (name == "OnCase16")
        {
            // Release the old thruster or cannon before replaying a held key in the new view.
            int held = tankDirection;
            if (held != 0)
                caller.AcceptInput("InValue", activator, caller, held == 1 ? "UnpressedForward" : "UnpressedBack");
            tankDirection = held;
        }
        else
            tankDirection = name switch { "OnCase11" => 1, "OnCase13" => 2, _ => 0 };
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
                // The map reapplies stock thrust on every new drive command, including a camera switch.
                tankClimbing = false;
                tankTrail = null;
                actions.AcceptInput("InValue", pawn, selector, ((near ? 10 : 0) + tankDirection).ToString(CultureInfo.InvariantCulture));
            }
        });
        return HookResult.Handled;
    }

    private void LoadTankArtifactFix()
    {
        foreach (string key in new[] { "OnCase01", "OnCase02", "OnCase11", "OnCase12", "OnCase13", "OnCase14",
            "OnCase16", "OnCase21", "OnCase23" })
            RegisterOutput("logic_case", key, OnTankKey);
        RegisterOutput("math_counter", "OutValue", OnTankSelection);
        if (Options is { TankDrive67: true } or { TankTerrainAssist: true })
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
