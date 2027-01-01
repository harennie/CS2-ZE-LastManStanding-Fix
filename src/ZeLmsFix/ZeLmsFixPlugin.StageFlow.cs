using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Cvars;
using CounterStrikeSharp.API.Modules.Entities.Constants;
using CounterStrikeSharp.API.Modules.Timers;
using CounterStrikeSharp.API.Modules.Utils;

namespace ZeLmsFix;

public sealed partial class ZeLmsFixPlugin
{
    private bool alexSpawnActive;
    private bool replayAfterCredits;
    private bool manualStageSelected;

    private const string MigrationMode = "cs2f_mapmigrations_20260922";
    private const string RewardTruck = "stage_x_reward_vehicle_with_weapons";
    private int? previousMigrationMode;

    private void EnableMapMigration()
    {
        if (ConVar<int>.Find(MigrationMode) is not { } mode || mode.Value == 1)
            return;
        previousMigrationMode = mode.Value;
        mode.Value = 1;
    }

    private void RestoreMapMigration()
    {
        if (previousMigrationMode is int saved && ConVar<int>.Find(MigrationMode) is { Value: 1 } mode)
            mode.Value = saved;
        previousMigrationMode = null;
    }

    private void LoadStageFlowFixes()
    {
        RegisterOutput("func_tracktrain", "OnStart", (_, _, _, caller, _, _) =>
        {
            if (caller is { IsValid: true, Entity.Name: RewardTruck } && Server.MapName == Map)
                UpdateRewardTruck(caller.As<CBaseModelEntity>());
            return HookResult.Continue;
        });
        RegisterOutput("path_track", "OnPass", (_, _, activator, caller, _, _) =>
        {
            if (caller is { IsValid: true, Entity.Name: RewardTruck + "_pth_5" } && Server.MapName == Map &&
                activator is { IsValid: true, DesignerName: "func_tracktrain", Entity.Name: RewardTruck })
            {
                var train = new CHandle<CBaseModelEntity>(activator.EntityHandle.Raw);
                Server.NextFrame(() => UpdateRewardTruck(train.Value));
            }
            return HookResult.Continue;
        });
        if (Server.MapName == Map)
        {
            CHandle<CBaseEntity>? truck = null;
            if (FindEntity("func_tracktrain", RewardTruck, ref truck) is { AbsOrigin.Y: > -8208 } train)
                UpdateRewardTruck(train.As<CBaseModelEntity>());
        }
        if (Options?.GateAntiCrush == true)
        {
            RegisterOutput("func_door", "OnBlockedClosing", OnGateBlocked);
            RegisterOutput("func_door", "OnBlockedOpening", OnGateBlocked);
            RegisterListener<Listeners.OnTick>(UpdateHeldGates);
            RegisterListener<Listeners.OnMapEnd>(heldGates.Clear);
        }
        // CS2Fixes loads its global cfg after OnMapStart. Auto2 reads Level_Counter on this output.
        RegisterOutput("logic_relay", "OnSpawn", (_, _, _, caller, _, _) =>
        {
            if (caller is { IsValid: true, Entity.Name: "Auto2" } && Server.MapName == Map)
                EnableMapMigration();
            return HookResult.Continue;
        });
        RegisterListener<Listeners.OnMapEnd>(RestoreMapMigration);
        RegisterEventHandler<EventRoundStart>((_, _) =>
        {
            manualStageSelected = false;
            alexSpawnActive = false;
            return HookResult.Continue;
        });
        RegisterEventHandler<EventRoundEnd>((_, _) =>
        {
            alexSpawnActive = false;
            return HookResult.Continue;
        });
        RegisterListener<Listeners.OnMapEnd>(() => alexSpawnActive = replayAfterCredits = manualStageSelected = false);

        RegisterOutput("func_button", "OnPressed", (_, _, _, caller, _, _) =>
        {
            if (Server.MapName != Map || caller is not { IsValid: true })
                return HookResult.Continue;

            var id = caller.As<CBaseEntity>().UniqueHammerID;
            if (id is "13111" or "13108" or "13097" or "13102" or "13094")
                manualStageSelected = true;
            else if (id == "13104")
                manualStageSelected = false;

            // The admin room's stage 5, all-events and reset buttons start a fresh run.
            if (id is "13094" or "13099" or "13104")
                replayAfterCredits = false;
            return HookResult.Continue;
        });

        // Warmup adds one to Level_Counter after the admin button already wrote the requested stage.
        RegisterOutput("logic_relay", "OnUser1", (_, _, activator, caller, _, _) =>
            manualStageSelected && caller is { IsValid: true, Entity.Name: "levelincrement" } &&
            activator is { IsValid: true, Entity.Name: "Warmup_Timer" } && Server.MapName == Map
                ? HookResult.Handled : HookResult.Continue);

        RegisterOutput("logic_relay", "OnUser4", (_, _, activator, caller, _, _) =>
        {
            if (replayAfterCredits || caller?.Entity?.Name != "levelincrement" || Server.MapName != Map)
                return HookResult.Continue;

            // All Events adds a delayed replay of stage 5. Normal already selected EX1 via OnUser2.
            CHandle<CBaseEntity>? extreme = null, events = null, level = null;
            if (FindEntity("logic_relay", "supreme_enable_all_events", ref events)?.As<CLogicRelay>().Disabled != false ||
                FindEntity("logic_relay", "stage_5_extreme_relay", ref extreme) is not { } mode)
                return HookResult.Continue;
            if (mode.As<CLogicRelay>().Disabled)
                return HookResult.Handled;

            // EX5 also queues the credits on this output. Keep that write and its original delay.
            if (FindEntity("math_counter", "Level_Counter", ref level) is not { } counter)
                return HookResult.Continue;
            counter.AddEntityIOEvent("SetValue", activator, caller, "0", 0.1f);
            return HookResult.Handled;
        });

        RegisterOutput("trigger_teleport", "OnUser1", (_, _, activator, caller, _, _) =>
        {
            if (caller?.Entity?.Name != "stage_5_lower_teleport" || activator?.Entity?.Name != "stage_x_main_lift" ||
                Server.MapName != Map)
                return HookResult.Continue;

            CHandle<CBaseEntity>? force = null, destination = null;
            if (FindEntity("trigger_teleport", "stage_5_lower_teleport_force", ref force)?.As<CTriggerTeleport>() is not { Disabled: true } zone)
                return HookResult.Continue;

            // Keep the upper gate's rotating destination intact on both passages of the lift.
            const string corridor = "zelms_ex5_corridor";
            if (FindEntity("info_teleport_destination", corridor, ref destination) == null)
            {
                var point = Utilities.CreateEntityByName<CBaseEntity>("info_teleport_destination");
                if (point is not { IsValid: true })
                    return HookResult.Continue;
                using var keys = new CEntityKeyValues();
                keys.SetString("targetname", corridor);
                point.DispatchSpawn(keys);
                point.Teleport(new Vector(4632, 5016, 10864), null, null);
            }

            // The earlier zombie pull is over. Fit its tall brush below the upper floor and short of the gate.
            zone.Target = corridor;
            zone.FilterName = "";
            zone.Filter.Raw = uint.MaxValue;
            zone.Teleport(new Vector(4608, -4728, 9868), null, null);
            zone.AddEntityIOEvent("Enable", activator, caller, delay: 0.5f);
            zone.AddEntityIOEvent("Disable", activator, caller, delay: 2f);
            return HookResult.Handled;
        });

        RegisterOutput("logic_relay", "OnTrigger", (_, _, _, caller, _, _) =>
        {
            if (Server.MapName != Map || caller is not { IsValid: true })
                return HookResult.Continue;

            int stage = caller.Entity?.Name switch
            {
                "Stage_Start_Stage_1" => 1,
                "Stage_Start_Stage_2" => 2,
                "Stage_Start_Stage_3" => 3,
                "Stage_Start_Stage_4" => 4,
                _ => 0
            };
            if (caller.Entity?.Name == "Supreme_Trigger")
                replayAfterCredits = true;
            if (Options?.RescueFlightPath == true && caller.Entity?.Name == "stage_x_end_rescue_helicopter")
            {
                // Climb beside the raised warhead. Account for the train stopping short of node 4.
                CHandle<CBaseEntity>? node = null;
                if (FindEntity("path_track", "stage_x_end_helicopter_track_5", ref node) is
                    { UniqueHammerID: "127", AbsOrigin: { X: 13088, Y: -9192, Z: 3936 } } turn)
                    turn.Teleport(new Vector(13080, -8400, 4524), null, null);
            }
            if (stage != 0)
            {
                replayAfterCredits = false;
                InitializeStageBrushes(stage, new CBaseEntity(caller.Handle));
            }
            return HookResult.Continue;
        }, HookMode.Pre);

        // The zombie artifact guard pushes riders out. Only the two inner teleporters should shrink them.
        RegisterOutput("trigger_push", "OnStartTouch", (_, _, _, caller, _, _) =>
            caller is { IsValid: true, Entity.Name: "stage_2_minificator_trigger" } &&
            caller.As<CBaseEntity>().UniqueHammerID == "646" && Server.MapName == Map
                ? HookResult.Handled : HookResult.Continue);

        // Checkpoint 34 moves the zombie respawn destination into the container.
        RegisterOutput("logic_case", "OnCase09", (_, _, _, caller, _, _) =>
        {
            if (caller?.Entity?.Name == "stage_positioner_teleport" && Server.MapName == Map)
                alexSpawnActive = Options?.AlexContainerProtection == true;
            return HookResult.Continue;
        }, HookMode.Pre);
        RegisterListener<Listeners.OnPlayerTakeDamagePre>((pawn, damage) =>
        {
            if (Options?.LiftAntiCrush == true && (damage.BitsDamageType & DamageTypes_t.DMG_CRUSH) != 0 &&
                (damage.DamageFlags & TakeDamageFlags_t.DFLAG_FORCE_DEATH) == 0 &&
                pawn is { IsValid: true, LifeState: 0 } && Server.MapName == Map &&
                damage.Inflictor.Value is { IsValid: true, DesignerName: "func_door" } door &&
                FreeLiftPassenger(pawn, door.As<CBaseDoor>()))
                return HookResult.Handled;

            // Only the P map's passive contact trigger. Keep other damage and forced deaths.
            if (TankEnabled && pawn is { IsValid: true, TeamNum: (byte)CsTeam.CounterTerrorist, LifeState: 0 } &&
                Server.MapName == Map && (damage.DamageFlags & TakeDamageFlags_t.DFLAG_FORCE_DEATH) == 0 &&
                damage.Inflictor.Value is { IsValid: true, DesignerName: "trigger_hurt" } trigger &&
                trigger.Entity?.Name == "slighttankhurt")
                return HookResult.Handled;

            if (!alexSpawnActive || pawn is not { IsValid: true, TeamNum: (byte)CsTeam.Terrorist, LifeState: 0 } ||
                (damage.DamageFlags & TakeDamageFlags_t.DFLAG_FORCE_DEATH) != 0 || Server.MapName != Map)
                return HookResult.Continue;

            // Armor breaks use self-inflicted SetHealth. Only shield the pawn from CT weapons.
            if (!InAlexContainer(pawn.AbsOrigin) ||
                damage.Attacker.Value is not { IsValid: true, DesignerName: "player", TeamNum: (byte)CsTeam.CounterTerrorist })
                return HookResult.Continue;

            var source = damage.Inflictor.Value?.DesignerName;
            bool direct = damage.Inflictor.Raw == damage.Attacker.Raw &&
                (damage.Ability.Value?.DesignerName.StartsWith("weapon_", StringComparison.Ordinal) == true ||
                 (damage.BitsDamageType & (DamageTypes_t.DMG_BULLET | DamageTypes_t.DMG_SLASH |
                     DamageTypes_t.DMG_BUCKSHOT | DamageTypes_t.DMG_SHOCK)) != 0);
            return direct || source == "inferno" || source?.EndsWith("_projectile", StringComparison.Ordinal) == true ||
                   source?.StartsWith("weapon_", StringComparison.Ordinal) == true
                ? HookResult.Handled : HookResult.Continue;
        });

        // ResetActivator renames the Predator before the map's delayed SetHealth targets zombie_predator.
        RegisterOutput("env_entity_maker", "OnEntitySpawned", (_, _, _, caller, _, _) =>
        {
            if (!alexSpawnActive || caller?.Entity?.Name != "Zombie_Item_Predator_Suicide_Maker" ||
                Server.MapName != Map || ArtifactHudWearer(predatorHudKnife, null) is not { } wearer ||
                !InAlexContainer(wearer.AbsOrigin))
                return HookResult.Continue;

            var knife = predatorHudKnife;
            uint owner = wearer.EntityHandle.Raw;
            // Let the blast and the map's own kill run first. Never target a replacement pawn.
            AddTickTimer(2, () =>
            {
                if (loaded && alexSpawnActive && ReferenceEquals(knife, predatorHudKnife) &&
                    ArtifactHudWearer(knife, null) is { } survivor && survivor.EntityHandle.Raw == owner)
                    survivor.CommitSuicide(false, true);
            }, TimerFlags.STOP_ON_MAPCHANGE);
            return HookResult.Continue;
        }, HookMode.Pre);

        // The 8-unit helper (Hammer 13897) builds its physics shape before OnEntitySpawned.
        // At creation its name is still blank. Match the P map's original template position.
        RegisterListener<Listeners.OnEntityCreated>(entity =>
        {
            if (!TankEnabled || entity.DesignerName != "func_rotating" || Server.MapName != Map)
                return;

            var helper = new CBaseEntity(entity.Handle);
            const uint notSolid = 64;
            if (helper.Spawnflags == 520 && helper.AbsOrigin is
                { X: >= -8848 and <= -8845, Y: >= 11325 and <= 11327, Z: >= -12545 and <= -12543 })
                helper.Spawnflags |= notSolid;
        });

        RegisterListener<Listeners.OnEntitySpawned>(entity =>
        {
            if (Server.MapName != Map)
                return;
            if (entity.DesignerName == "func_button" &&
                entity.Entity?.Name is "Weapon_ZeroGravity_UI" or "stage_4_button_3")
            {
                var button = new CHandle<CBaseModelEntity>(entity.EntityHandle.Raw);
                Server.NextFrame(() => FixMapButton(button.Value));
                return;
            }
            if (!TankEnabled || entity.DesignerName != "prop_physics" || entity.Entity?.Name != "v_model1")
                return;
            var hull = new CHandle<CBaseModelEntity>(entity.EntityHandle.Raw);
            Server.NextFrame(() => RestoreTankCollisionGroup(hull));
        });
        if (Server.MapName == Map)
            foreach (var button in Utilities.FindAllEntitiesByDesignerName<CBaseModelEntity>("func_button"))
                FixMapButton(button);
    }

    private void UpdateRewardTruck(CBaseModelEntity? train)
    {
        if (!loaded || Server.MapName != Map ||
            train is not { IsValid: true, UniqueHammerID: "302", Entity.Name: RewardTruck, AbsOrigin: { } point } ||
            SuitChild(train.CBodyComponent?.SceneNode, "prop_dynamic", RewardTruck + "_model")?.Owner?.As<CBaseModelEntity>()
                is not { UniqueHammerID: "1242", AbsOrigin: { } origin } body)
            return;

        // The invisible train itself catches players 224 units ahead of the model origin.
        var collision = train.Collision;
        if (collision.CollisionAttribute.InteractsAs == 0x200C1)
        {
            collision.CollisionGroup = collision.CollisionAttribute.CollisionGroup =
                (byte)CollisionGroup.COLLISION_GROUP_DEBRIS;
            collision.CollisionAttribute.InteractsAs = 0x1000C1;
            Utilities.SetStateChanged(train, "CBaseModelEntity", "m_Collision");
        }
        if (point.Y < -4529)
        {
            body.AcceptInput("SetEnableCollisions", value: "0");
            return;
        }

        // At the last node the truck is within 4 degrees of axis aligned. Pad for yaw and player hulls.
        if (Utilities.GetPlayers().Any(p =>
            p.PlayerPawn.Value is { IsValid: true, LifeState: 0, AbsOrigin: { } feet } &&
            MathF.Abs(feet.X - origin.X) < 98 && feet.Y - origin.Y is > -164 and < 244 &&
            feet.Z - origin.Z is > -80 and < 130))
        {
            var handle = new CHandle<CBaseModelEntity>(train.EntityHandle.Raw);
            AddTimer(0.25f, () => UpdateRewardTruck(handle.Value), TimerFlags.STOP_ON_MAPCHANGE);
            return;
        }
        body.AcceptInput("SetEnableCollisions", value: "1");
    }

    private void FixMapButton(CBaseModelEntity? button)
    {
        if (!loaded || Server.MapName != Map || button is not { IsValid: true })
            return;

        if (button.Entity?.Name == "stage_4_button_3" && button.UniqueHammerID == "21" &&
            button.AbsOrigin is { X: 8342, Y: 80, Z: 3391 })
        {
            // The usable face is flush with the wall in P, so the wall wins the use trace.
            button.Teleport(new Vector(8336, 80, 3391), null, null);
        }
        else if (button.Entity?.Name == "Weapon_ZeroGravity_UI" &&
            button.CBodyComponent?.SceneNode?.PParent?.Owner is { IsValid: true, DesignerName: "weapon_deagle" } gun)
            MakeChildPassable(button, gun.As<CBaseEntity>());
    }

    private readonly Dictionary<uint, (CHandle<CBaseDoor> Door, float Speed, float Goal)> heldGates = [];

    private static float GateHeadGap(CBaseDoor gate, CCSPlayerPawn pawn, Vector feet, float bottom)
    {
        var box = pawn.Collision;
        var head = feet + new Vector(0, 0, box.Maxs.Z);
        float gap = bottom - head.Z;
        if (gap >= -4)
            return gap;

        // A multi-brush door can have a higher sill over this player than its bounds suggest.
        var hit = Trace.TraceHullShape(head - new Vector(0, 0, 6), head + new Vector(0, 0, 5),
            new Vector(box.Mins.X, box.Mins.Y, -1), new Vector(box.Maxs.X, box.Maxs.Y, 0), pawn,
            new TraceOptions { InteractsWith = Masks.PlayerSolid });
        return hit.DidHit() && hit.HitEntity()?.Index == gate.Index ? hit.EndPos.Z - head.Z : gap;
    }

    private HookResult OnGateBlocked(CEntityIOOutput output, string outputName, CEntityInstance? activator,
        CEntityInstance? caller, CVariant value, float delay)
    {
        if (Server.MapName != Map || caller is not { IsValid: true, Entity.Name: { } name } ||
            activator is not { IsValid: true, DesignerName: "player" } ||
            !name.StartsWith("stage_", StringComparison.Ordinal) || !name.Contains("door", StringComparison.OrdinalIgnoreCase) ||
            heldGates.ContainsKey(caller.EntityHandle.Raw))
            return HookResult.Continue;

        var door = caller.As<CBaseDoor>();
        if (door.BlockDamage != 0 || door.ForceClosed || door.AbsVelocity.Z >= 0 ||
            door.Position1.X != door.Position2.X || door.Position1.Y != door.Position2.Y ||
            door.CBodyComponent?.SceneNode?.PParent != null)
            return HookResult.Continue;

        var handle = new CHandle<CBaseDoor>(door.EntityHandle.Raw);
        var player = new CHandle<CCSPlayerPawn>(activator.EntityHandle.Raw);
        Server.NextFrame(() =>
        {
            if (!loaded || handle.Value is not { IsValid: true, AbsOrigin: { } origin } gate ||
                player.Value is not { IsValid: true, LifeState: 0, AbsOrigin: { } feet } pawn ||
                gate.AbsVelocity.Z >= 0 || gate.FinalDest.Z >= origin.Z || heldGates.ContainsKey(handle.Raw))
                return;

            // A blocked pusher can already overlap the head by one physics step.
            float gap = GateHeadGap(gate, pawn, feet, origin.Z + gate.Collision.Mins.Z);
            if (gap < -4 || gap > 3)
                return;
            heldGates[handle.Raw] = (handle, gate.AbsVelocity.Z, gate.FinalDest.Z);
            gate.Teleport(origin + new Vector(0, 0, Math.Max(0, 2 - gap)), null, Vector.Zero);
            gate.MoveDoneTime = -1;
        });
        return HookResult.Continue;
    }

    private void UpdateHeldGates()
    {
        if (heldGates.Count == 0)
            return;
        foreach (var (id, entry) in heldGates)
        {
            if (entry.Door.Value is { IsValid: true, AbsOrigin: { } origin } door &&
                door.MoveDoneTime == -1 && door.FinalDest.Z == entry.Goal)
            {
                var low = origin + door.Collision.Mins;
                var high = origin + door.Collision.Maxs;
                if (loaded && Server.MapName == Map && Utilities.GetPlayers().Any(p =>
                    p.PlayerPawn.Value is { IsValid: true, LifeState: 0, AbsOrigin: { } feet } pawn &&
                    feet.Z < high.Z && feet.Z + pawn.Collision.Maxs.Z >= low.Z - 4 &&
                    feet.X + pawn.Collision.Maxs.X > low.X && feet.X + pawn.Collision.Mins.X < high.X &&
                    feet.Y + pawn.Collision.Maxs.Y > low.Y && feet.Y + pawn.Collision.Mins.Y < high.Y &&
                    GateHeadGap(door, pawn, feet, low.Z) is >= -4 and <= 4))
                    continue;

                // Preserve the original completion callback, including locked doors and one-shot outputs.
                door.Teleport(null, null, new Vector(0, 0, entry.Speed));
                door.MoveDoneTime = door.LocalTime + (entry.Goal - origin.Z) / entry.Speed;
            }
            heldGates.Remove(id);
        }
    }

    private bool FreeLiftPassenger(CCSPlayerPawn pawn, CBaseDoor lift)
    {
        bool energy = lift.Entity?.Name == "stage_x_energy_elevator";
        bool core = false;
        if (energy)
        {
            // GroundEntity can be empty while descending. Match the rider's feet to the deck, never its underside.
            if (lift.AbsVelocity.Z >= 0 || pawn.AbsOrigin is not { } pos ||
                lift.AbsOrigin is not { } deck || MathF.Abs(pos.Z - deck.Z) > 1 ||
                MathF.Abs(pos.X - deck.X) >= lift.Collision.Maxs.X + pawn.Collision.Maxs.X ||
                MathF.Abs(pos.Y - deck.Y) >= lift.Collision.Maxs.Y + pawn.Collision.Maxs.Y)
                return false;
        }
        else
        {
            if (!MatchesSpawnedName(lift.Entity?.Name, "stage_x_vertical_tube_door"))
                return false;
            // Template spawns have fractional offsets (6720.01). Exclude the boss room's copies.
            var start = lift.Position1;
            core = MathF.Abs(start.X - 6720) < 1 && MathF.Abs(start.Y - 3768) < 1;
            if (!core && !(MathF.Abs(start.X - 4156) < 1 &&
                (MathF.Abs(start.Y - 768) < 1 || MathF.Abs(start.Y - 1600) < 1)))
                return false;
            CHandle<CBaseEntity>? mode = null;
            if (FindEntity("logic_branch", "extreme_enable", ref mode)?.As<CLogicBranch>().InValue != false)
                return false;
        }

        // Blocking damage alone leaves the lift pinned. Move only the crushed rider after physics.
        var rider = new CHandle<CCSPlayerPawn>(pawn.EntityHandle.Raw);
        var platform = new CHandle<CBaseDoor>(lift.EntityHandle.Raw);
        Server.NextFrame(() =>
        {
            if (!loaded || Server.MapName != Map || rider.Value is not { IsValid: true, LifeState: 0, AbsOrigin: { } feet } player ||
                platform.Value is not { IsValid: true, AbsOrigin: { } origin } mover ||
                MathF.Abs(feet.X - origin.X) > 155 || MathF.Abs(feet.Y - origin.Y) > 155)
                return;

            bool atExit = core && feet.Z >= 1192;
            foreach (int offset in new[] { 0, -36, 36 })
            {
                var spot = energy ? new Vector(origin.X - 12, origin.Y + offset, origin.Z + 2)
                    : atExit ? new Vector(6656 + offset, 3632, 1202)
                    : new Vector(origin.X - 32, origin.Y + offset, origin.Z + 28);
                var room = Trace.TraceHullShape(spot, spot + new Vector(0, 0, 2),
                    new Vector(-16, -16, 0), new Vector(16, 16, 72), player,
                    new TraceOptions { InteractsWith = Masks.PlayerSolid });
                if (room.DidHit() || room.IsAllSolid) continue;
                player.Teleport(spot, null, energy ? mover.AbsVelocity : Vector.Zero);
                return;
            }
        });
        return true;
    }

    private static bool InAlexContainer(Vector? feet) =>
        feet is { X: >= 655 and <= 757, Y: >= 1849 and <= 1969, Z: >= 1405 and < 1496 };

    private static void InitializeStageBrushes(int stage, CBaseEntity relay)
    {
        // The load event fires before the submap's brushes are ready. Queue their
        // own OnUser4 defaults before the stage relay queues any Extreme changes.
        foreach (var brush in Utilities.FindAllEntitiesByDesignerName<CFuncBrush>("func_brush"))
        {
            if (!brush.IsValid || brush.Disabled != 0)
                continue;
            // Stage 3 uses the same name for the side door (Disable) and
            // both Extreme barriers (Enable). Each brush owns its own default.
            bool needsDefault = stage switch
            {
                1 => brush.Entity?.Name is "stage_1_wall_extreme" or "stage_1_ladder" or "stage_1_fucking_hack",
                2 => brush.Entity?.Name is "stage_2_extreme_wall" or "stage_2_conveyor_1",
                3 => brush.Entity?.Name is "stage_3_wall_extreme_to_disable" or "stage_3_ladder_to_top",
                4 => brush.Entity?.Name == "stage_4_extreme_walls",
                _ => false
            };
            if (needsDefault)
                brush.AcceptInput("FireUser4", relay, relay);
        }
    }

    private void RestoreTankCollisionGroup(CHandle<CBaseModelEntity> handle)
    {
        if (!loaded || Server.MapName != Map || handle.Value is not { IsValid: true } hull ||
            hull.Entity?.Name != "v_model1" ||
            hull.CBodyComponent?.SceneNode?.GetSkeletonInstance()?.ModelState.ModelName !=
                "models/nirrti/bfp4f/vehicles/land/m1a2_modified.vmdl")
            return;

        var collision = hull.Collision;
        var attr = collision.CollisionAttribute;
        if (collision.CollisionGroup != (byte)CollisionGroup.COLLISION_GROUP_PROPS ||
            attr.CollisionGroup != (byte)CollisionGroup.COLLISION_GROUP_PROPS || attr.InteractsAs != 0x2200C1)
            return;

        // Ordinary LMS uses group 5 and this interaction mask on the physics hull.
        // Refresh the simulation's cached filter without removing world collision.
        collision.CollisionGroup = attr.CollisionGroup = (byte)CollisionGroup.COLLISION_GROUP_DEBRIS;
        attr.InteractsAs = 0x3000C1;
        Utilities.SetStateChanged(hull, "CBaseModelEntity", "m_Collision");
        hull.AcceptInput("SetEnableCollisions", value: "0");
        hull.AcceptInput("SetEnableCollisions", value: "1");

        foreach (var button in Utilities.FindAllEntitiesByDesignerName<CBaseModelEntity>("func_button"))
        {
            if (button.IsValid && button.Entity?.Name == "v_button1" &&
                button.CBodyComponent?.SceneNode?.PParent?.Owner?.Handle == hull.Handle)
                MakeChildPassable(button, hull);
        }
    }

    private static void MakeAlexCameraPassable()
    {
        // Both parts trail Alex far enough to catch passengers on the moving trucks.
        CHandle<CBaseEntity>? proxy = null;
        if (FindEntity("func_button", "alexcamproxy", ref proxy) is not { UniqueHammerID: "13918" } root ||
            SuitChild(root.CBodyComponent?.SceneNode, "func_door", "Zombie_Item_Boss_Cam_Pos")?.Owner?.As<CBaseModelEntity>()
                is not { UniqueHammerID: "147" } door ||
            SuitChild(door.CBodyComponent?.SceneNode, "func_button", "alexcam")?.Owner?.As<CBaseModelEntity>()
                is not { UniqueHammerID: "13916" } camera)
            return;

        MakeChildPassable(door, root);
        MakeChildPassable(camera, door);
    }

    private static void MakeChildPassable(CBaseModelEntity child, CBaseEntity parent)
    {
        var collision = child.Collision;
        bool door = child.DesignerName == "func_door";
        if (collision.CollisionGroup != (byte)CollisionGroup.COLLISION_GROUP_DEFAULT ||
            collision.CollisionAttribute.InteractsAs != (door ? 0x4204C1UL : 0x8200C1UL))
            return;

        // Reattach to refresh the physics filter without changing the camera or native Use.
        collision.CollisionGroup = collision.CollisionAttribute.CollisionGroup =
            (byte)CollisionGroup.COLLISION_GROUP_DEBRIS;
        collision.CollisionAttribute.InteractsAs = door ? 0x5004C1UL : 0x9000C1UL;
        Utilities.SetStateChanged(child, "CBaseModelEntity", "m_Collision");
        child.AcceptInput("ClearParent");
        child.AcceptInput("SetParent", parent, parent, "!activator");
    }
}
