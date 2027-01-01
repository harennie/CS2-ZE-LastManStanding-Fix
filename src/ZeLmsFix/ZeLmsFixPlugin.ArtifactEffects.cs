using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;

namespace ZeLmsFix;

public sealed partial class ZeLmsFixPlugin
{
    private const string PlasmaBody = "Zombie_Item_Predator_Plasma_Phy";
    private const string PlasmaHurt = "Zombie_Item_Predator_Plasma_Hurt";
    private const string PlasmaMeasure = "Zombie_Item_Predator_Plasma_Measure";
    private const string ShellBody = "Spawn_Projectile_Physic";

    private static bool ShellTouchesWall(CBaseEntity body, QAngle angles)
    {
        if (body.AbsOrigin is not { } pos) return false;
        // The shell is 32 x 8 x 8. Check its length with a little clearance for the physics contact margin.
        var axis = new Vector();
        NativeAPI.AngleVectors(angles.Handle, axis.Handle, IntPtr.Zero, IntPtr.Zero);
        var hit = Trace.TraceHullShape(pos - axis * 12, pos + axis * 12,
            new Vector(-5, -5, -5), new Vector(5, 5, 5), body, TankGround);
        return hit.IsAllSolid || hit.DidHit();
    }

    private static void AlignSupportItem(CBaseEntity gun)
    {
        if (gun.CBodyComponent?.SceneNode is not { Child: { } first } node ||
            gun.AbsOrigin is not { } origin || gun.AbsRotation is not { } angles) return;

        // The carried deagle can inherit the pawn's equipment attachment height.
        // P authored the children relative to the feet. On drop they use the gun again.
        float lift = gun.OwnerEntity.Value is { IsValid: true, DesignerName: "player", AbsOrigin: { } feet } owner &&
            node.PParent?.Owner?.Handle == owner.Handle ? origin.Z - feet.Z : 0;
        var forward = new Vector();
        var up = new Vector();
        NativeAPI.AngleVectors(angles.Handle, forward.Handle, IntPtr.Zero, up.Handle);
        for (var child = first; child != null; child = child.NextSibling)
        {
            if (child.Owner is not { IsValid: true } entity) continue;
            var part = entity.As<CBaseEntity>();
            var (x, height) = (part.Entity?.Name, part.UniqueHammerID) switch
            {
                ("Weapon_Gauss_UI", "183") => (8, 59),
                ("Weapon_M60_UI", "297") => (24, 32),
                ("Weapon_Mounted_Gun_Push", "4883") => (2176, 40),
                ("Weapon_Mine_UI", "376") => (20, 48),
                ("Weapon_Mine_Model", "370") => (-8, 42),
                ("Weapon_Mine_Projectile_Spawner", "369") => (32, 8),
                _ => (0, 0)
            };
            if (height == 0) continue;
            float z = height - lift;
            if (part.DesignerName == "func_button")
            {
                // Press moves even stationary buttons back to these local endpoints.
                var button = part.As<CBaseButton>();
                button.Position1.Z = button.Position2.Z = z;
            }
            var target = origin + forward * x + up * z;
            if ((child.AbsOrigin - target).Length() > 0.5f)
                part.Teleport(target, null, Vector.Zero);
        }
    }

    private void LoadArtifactEffectFixes(bool hotReload)
    {
        var supplies = new List<CHandle<CBaseEntity>>();
        CHandle<CBaseEntity>? mineGun = null, mineFilter = null;
        CHandle<CCSPlayerPawn>? mineCarrier = null;
        void TrackSupportItem(CEntityInstance gun)
        {
            if (Server.MapName != Map || gun.As<CBaseEntity>().UniqueHammerID is not ("182" or "292" or "371"))
                return;
            supplies.Add(new(gun.EntityHandle.Raw));
            if (gun.As<CBaseEntity>().UniqueHammerID == "371")
                mineGun = supplies[^1];
        }

        // The suit and the last man both replace targetname. Use the mine button's context for recovery too.
        void BindMinePickup(CBaseTrigger trigger)
        {
            if (trigger is not { IsValid: true, UniqueHammerID: "731" } ||
                !IsSpawnedPart(trigger.Entity?.Name, "Weapon_Mine_Projectile_Trigger_Pickup") ||
                FindEntity("filter_activator_context", "context_mine", ref mineFilter) is not { UniqueHammerID: "13453" } filter)
                return;
            trigger.FilterName = "context_mine";
            trigger.Filter.Raw = filter.EntityHandle.Raw;
        }

        void SyncMineCarrier()
        {
            if (mineGun?.Value is not { IsValid: true } || Server.MapName != Map)
                mineGun = null;
            var owner = mineGun?.Value?.OwnerEntity.Value is { IsValid: true, DesignerName: "player",
                LifeState: 0, Health: > 0, TeamNum: (byte)CsTeam.CounterTerrorist } player ? player : null;
            if (mineCarrier?.Raw == owner?.EntityHandle.Raw)
                return;
            if (mineCarrier?.Value is { IsValid: true } previous)
                previous.AcceptInput("RemoveContext", value: "mineuser");
            mineCarrier = owner is null ? null : new(owner.EntityHandle.Raw);
            owner?.AcceptInput("AddContext", value: "mineuser:1");
        }

        RegisterOutput("logic_relay", "OnTrigger", (_, _, activator, caller, _, _) =>
        {
            // ResetActivator clears contexts before #499 assigns the winner's name.
            if (mineCarrier != null && activator?.EntityHandle.Raw == mineCarrier.Raw && caller?.Entity?.Name == "ResetActivator")
                Server.NextFrame(() =>
                {
                    if (loaded && mineCarrier?.Value is { IsValid: true } pawn && mineGun?.Value?.OwnerEntity.Raw == mineCarrier.Raw)
                        pawn.AcceptInput("AddContext", value: "mineuser:1");
                });
            return HookResult.Continue;
        });

        // All 13 carried buttons are stationary. OnPressed precedes the engine's state change;
        // OnIn follows it in the same use, even for the one-shot (wait = -1) boost.
        var rejected = new HashSet<uint>();
        RegisterOutput("func_button", "OnPressed", (_, _, activator, caller, _, _) =>
        {
            if (caller is not { IsValid: true } || ItemContext(caller.Entity?.Name) is not { } context ||
                Server.MapName != Map)
                return HookResult.Continue;

            if (activator is not { IsValid: true, DesignerName: "player" } ||
                caller.As<CBaseEntity>().CBodyComponent?.SceneNode?.PParent?.Owner is not
                    { IsValid: true, DesignerName: "weapon_deagle" } gun ||
                gun.As<CBaseEntity>().OwnerEntity.Raw != activator.EntityHandle.Raw)
            {
                rejected.Add(caller.EntityHandle.Raw);
                return HookResult.Handled;
            }

            // ResetActivator clears the winner's item contexts.
            if (ChosenCarrier(activator) is { } pawn)
                pawn.AcceptInput("AddContext", pawn, caller, context);
            return HookResult.Continue;
        }, HookMode.Pre);

        RegisterOutput("func_button", "OnIn", (_, _, _, caller, _, _) =>
        {
            if (caller is not { IsValid: true } || !rejected.Remove(caller.EntityHandle.Raw))
                return HookResult.Continue;

            var button = caller.As<CBaseButton>();
            button.Toggle_state = TOGGLE_STATE.TS_AT_BOTTOM;
            button.State = 0;
            button.Activator.Raw = uint.MaxValue;
            button.NextThinkTick = -1;
            return HookResult.Handled;
        }, HookMode.Pre);

        RegisterOutput("player", "OnUser4", (_, _, activator, caller, _, _) =>
        {
            // The broken armor forwards the attacker as !activator for the Predator's speed 0.
            if (caller is not { IsValid: true, DesignerName: "player" } || caller.Entity?.Name != "zombie_predator" ||
                activator is not { IsValid: true, DesignerName: "player" } || activator.Handle == caller.Handle ||
                activator.As<CCSPlayerPawn>().TeamNum != (byte)CsTeam.CounterTerrorist || Server.MapName != Map)
                return HookResult.Continue;

            caller.AcceptInput("FireUser4", caller, caller);
            return HookResult.Handled;
        }, HookMode.Pre);

        RegisterOutput("logic_compare", "OnLessThan", (_, _, activator, caller, _, _) =>
        {
            // Queue after the map's 400 impulse, leaving its jump cooldown and animation intact.
            if (Options?.PredatorJumpBoost == true && caller?.Entity?.Name == "Zombie_Item_Predator_Jump" && Server.MapName == Map &&
                activator is { IsValid: true, DesignerName: "player" })
                activator.AddEntityIOEvent("KeyValues", activator, caller, "basevelocity 0 0 600");
            return HookResult.Continue;
        }, HookMode.Post);

        RegisterOutput("trigger_hurt", "OnUser1", (_, _, _, caller, _, _) =>
        {
            if (caller is { IsValid: true } && caller.Entity?.Name == "Weapon_Gauss_Hurt" && Server.MapName == Map)
            {
                // gaussmm moves the model, but the disabled trigger can still hit at its spawn transform.
                // Sync its physics to the beam just before the map's OnUser1 enables damage.
                var beam = caller.As<CTriggerHurt>();
                beam.Teleport(beam.AbsOrigin, beam.AbsRotation, null);
            }
            return HookResult.Continue;
        }, HookMode.Pre);

        RegisterOutput("math_counter", "OutValue", (_, _, activator, caller, _, _) =>
        {
            if (Server.MapName != Map || caller?.Entity?.Name != "Weapon_Thundergun_Ammo" ||
                activator is not { IsValid: true, DesignerName: "player" })
                return HookResult.Continue;

            bool BelongsToShooter(CBaseEntity attachment) =>
                attachment.CBodyComponent?.SceneNode?.PParent?.Owner is { IsValid: true, DesignerName: "weapon_deagle" } gun &&
                gun.As<CBaseEntity>().OwnerEntity.Raw == activator.EntityHandle.Raw;

            var shooter = activator.As<CCSPlayerPawn>();
            CHandle<CBaseEntity>? templateHandle = null;
            if (shooter is not { LifeState: 0, AbsOrigin: { } feet } ||
                !Utilities.FindAllEntitiesByDesignerName<CBaseEntity>("info_teleport_destination")
                    .Any(e => e.IsValid && e.Entity?.Name == "Weapon_Thundergun_Projectyle_Maker" && BelongsToShooter(e)) ||
                FindEntity("point_template", "w_thunder_t", ref templateHandle) is not
                    { UniqueHammerID: "28", AbsOrigin: { } originalOrigin, AbsRotation: { } originalAngles } template)
                return HookResult.Continue;

            // The attached destination keeps its last teleport transform when the carrier walks or turns.
            var view = shooter.ViewOffset;
            var eye = new Vector(feet.X + view.X, feet.Y + view.Y, feet.Z + view.Z);
            var angles = shooter.EyeAngles;
            var forward = new Vector();
            var right = new Vector();
            NativeAPI.AngleVectors(angles.Handle, forward.Handle, right.Handle, IntPtr.Zero);
            var origin = eye + forward * 48 + right * 8;

            // Teleporting the projectile after creation keeps its thrust in the old world direction.
            var savedOrigin = new Vector(originalOrigin.X, originalOrigin.Y, originalOrigin.Z);
            var savedAngles = new QAngle(originalAngles.X, originalAngles.Y, originalAngles.Z);
            template.Teleport(origin, angles, null);
            try
            {
                template.AcceptInput("ForceSpawn", activator, caller);
            }
            finally
            {
                template.Teleport(savedOrigin, savedAngles, null);
            }

            Utilities.FindAllEntitiesByDesignerName<CBaseEntity>("point_soundevent")
                .FirstOrDefault(e => e.IsValid && e.Entity?.Name == "Weapon_Thundergun_FireSound" && BelongsToShooter(e))?
                .AcceptInput("StartSound", activator, caller);
            return HookResult.Handled;
        }, HookMode.Pre);

        void SetShockwaveSpeed(CEntityInstance push)
        {
            if (Options?.ShockwaveBoost == true && push.Entity?.Name == "Zombie_Item_Shockwave_Push" && Server.MapName == Map)
                push.As<CTriggerPush>().Speed = 750;
        }

        void AlignPortalLauncher(CEntityInstance entity)
        {
            if (Options?.PortalGunOffset != true || entity.Entity?.Name != "Weapon_PortalGun_Projectile_Spawner" || Server.MapName != Map)
                return;

            var handle = new CHandle<CBaseEntity>(entity.EntityHandle.Raw);
            Server.NextFrame(() =>
            {
                if (!loaded || Server.MapName != Map || handle.Value is not { IsValid: true } launcher ||
                    launcher.CBodyComponent?.SceneNode?.PParent?.Owner is not
                        { IsValid: true, DesignerName: "weapon_deagle" } parent)
                    return;

                // Keep the P template launcher height while shifting it forward and right.
                var gun = parent.As<CBaseEntity>();
                if (gun.AbsOrigin is not { } origin || gun.AbsRotation is not { } angles)
                    return;
                var forward = new Vector();
                var right = new Vector();
                var up = new Vector();
                NativeAPI.AngleVectors(angles.Handle, forward.Handle, right.Handle, up.Handle);
                launcher.Teleport(origin + forward * 64 + right * 16 + up * 40, null, null);
            });
        }

        bool sharedShells = TankEnabled && MechEnabled;
        bool splitShells = TankEnabled != MechEnabled;
        var shells = new List<(CHandle<CBaseEntity> Body, float Pitch, float Yaw, bool Triggered)>();
        CHandle<CBaseEntity>? pendingShell = null;
        void TrackShell(CEntityInstance entity)
        {
            if (IsSpawnedPart(entity.Entity?.Name, ShellBody) && Server.MapName == Map &&
                entity.As<CBaseEntity>() is { UniqueHammerID: "13512", AbsRotation: { } a })
                shells.Add((new(entity.EntityHandle.Raw), a.X, a.Y, false));
        }

        // Both makers use the same synchronous template. Its body spawns just before the maker output.
        if (splitShells)
            RegisterOutput("env_entity_maker", "OnEntitySpawned", (_, _, _, caller, _, _) =>
            {
                if (pendingShell?.Value is not { IsValid: true } body ||
                    caller?.Entity?.Name is not ("Spawn_Tank_Projectile_Maker" or "Human_Item_Mech_Model_Rocketlauncher"))
                    return HookResult.Continue;

                pendingShell = null;
                if (TankEnabled == (caller.Entity.Name == "Spawn_Tank_Projectile_Maker"))
                    TrackShell(body);
                return HookResult.Continue;
            });

        RegisterOutput("func_physbox", "OnUser4", (_, _, _, caller, _, _) =>
        {
            if (caller?.Entity?.Name is { } name && IsSpawnedPart(name, ShellBody) && Server.MapName == Map &&
                caller.As<CBaseEntity>().UniqueHammerID == "13512" &&
                (sharedShells || shells.Any(s => s.Body.Raw == caller.EntityHandle.Raw)))
            {
                // The map samples !caller two ticks later. Queue behind any same-tick EnableMotion from the timer.
                FindSpawnedPart("logic_timer", "Spawn_Projectile_Waker" + name[ShellBody.Length..])?.AcceptInput("Kill");
                caller.AddEntityIOEvent("DisableMotion", caller, caller);
            }
            return HookResult.Continue;
        });

        if (hotReload && Server.MapName == Map)
        {
            if (sharedShells)
                foreach (var shell in Utilities.FindAllEntitiesByDesignerName<CBaseEntity>("func_physbox"))
                    TrackShell(shell);
            foreach (var weapon in Utilities.FindAllEntitiesByDesignerName<CBaseEntity>("weapon_deagle"))
                TrackSupportItem(weapon);
            foreach (var trigger in Utilities.FindAllEntitiesByDesignerName<CBaseTrigger>("trigger_once"))
                BindMinePickup(trigger);
            if (mineGun != null)
            {
                foreach (var player in Utilities.GetPlayers())
                    if (player.PlayerPawn.Value is { IsValid: true } pawn && pawn.EntityHandle.Raw != mineGun.Value?.OwnerEntity.Raw)
                        pawn.AcceptInput("RemoveContext", value: "mineuser");
                SyncMineCarrier();
            }
            foreach (var push in Utilities.FindAllEntitiesByDesignerName<CTriggerPush>("trigger_push"))
                SetShockwaveSpeed(push);
            foreach (var maker in Utilities.FindAllEntitiesByDesignerName<CBaseEntity>("env_entity_maker"))
                AlignPortalLauncher(maker);
        }

        var waves = new List<(CHandle<CBaseEntity> Body, CHandle<CParticleSystem> Effect, int LastMove)>();
        RegisterListener<Listeners.OnServerPostEntityThink>(() =>
        {
            if (mineGun != null || mineCarrier != null)
                SyncMineCarrier();
            for (int i = shells.Count - 1; i >= 0; i--)
            {
                var (handle, pitch, yaw, triggered) = shells[i];
                if (handle.Value is { IsValid: true, AbsRotation: { } a } body &&
                    Server.MapName == Map && body.Entity?.Name is { } name)
                {
                    // A glancing hit can deflect an undamaged shell without firing OnHealthChanged.
                    if (triggered || body.Health != 999999 ||
                        (MathF.Abs(a.X - pitch) < 0.05f && MathF.Abs(MathF.IEEERemainder(a.Y - yaw, 360)) < 0.05f) ||
                        !ShellTouchesWall(body, a)) continue;
                    // Keep the handle until deletion so the queued OnUser4 can identify this shot.
                    shells[i] = (handle, pitch, yaw, true);
                    FindSpawnedPart("logic_relay", "Spawn_Projectile_Logic" + name[ShellBody.Length..])?
                        .AcceptInput("Trigger", body, body);
                }
                else
                    shells.RemoveAt(i);
            }
            if (supplies.Count != 0 && Server.TickCount % 4 == 0)
            {
                for (int i = supplies.Count - 1; i >= 0; i--)
                    if (supplies[i].Value is { IsValid: true } gun && Server.MapName == Map)
                        AlignSupportItem(gun);
                    else
                        supplies.RemoveAt(i);
            }
            for (int i = waves.Count - 1; i >= 0; i--)
            {
                var (body, effect, lastMove) = waves[i];
                if (effect.Value is not { IsValid: true, AbsOrigin: { } at } fx)
                    waves.RemoveAt(i);
                else if (body.Value is { IsValid: true, AbsOrigin: { } pos } &&
                         MathF.Abs(pos.X - at.X) + MathF.Abs(pos.Y - at.Y) + MathF.Abs(pos.Z - at.Z) > 1)
                {
                    fx.Teleport(pos, null, null);
                    waves[i] = (body, effect, Server.TickCount);
                }
                else if (body.Value is not { IsValid: true } || Server.TickCount - lastMove >= 6)
                {
                    // The original rings emit continuously, even after the shot gets stuck against a wall.
                    fx.AcceptInput("Stop");
                    waves.RemoveAt(i);
                }
            }
        });

        RegisterListener<Listeners.OnEntitySpawned>(entity =>
        {
            if (entity.DesignerName == "trigger_once" && Server.MapName == Map &&
                IsSpawnedPart(entity.Entity?.Name, "Weapon_Mine_Projectile_Trigger_Pickup"))
            {
                var pickup = new CHandle<CBaseTrigger>(entity.EntityHandle.Raw);
                Server.NextFrame(() =>
                {
                    if (loaded && pickup.Value is { } trigger)
                        BindMinePickup(trigger);
                });
                return;
            }
            if (entity.DesignerName == "func_physbox")
            {
                if (sharedShells)
                    TrackShell(entity);
                else if (splitShells && Server.MapName == Map && IsSpawnedPart(entity.Entity?.Name, ShellBody))
                    pendingShell = new(entity.EntityHandle.Raw);
                return;
            }
            if (entity.DesignerName == "weapon_deagle")
            {
                TrackSupportItem(entity);
                return;
            }
            if (entity.DesignerName == "info_particle_system" && IsSpawnedPart(entity.Entity?.Name, "w_thunder_3") &&
                Server.MapName == Map)
            {
                var wave = new CHandle<CParticleSystem>(entity.EntityHandle.Raw);
                Server.NextFrame(() =>
                {
                    if (!loaded || wave.Value is not { IsValid: true, UniqueHammerID: "27" } fx ||
                        fx.CBodyComponent?.SceneNode?.PParent?.Owner is not { IsValid: true, DesignerName: "func_physbox" } body ||
                        !IsSpawnedPart(body.Entity?.Name, "w_thunder_2"))
                        return;

                    // Network the original emitter's world position, independent of the invisible physics parent.
                    fx.AcceptInput("ClearParent");
                    fx.AddEntityIOEvent("Kill", fx, fx, delay: 8f);
                    waves.Add((new(body.EntityHandle.Raw), wave, Server.TickCount));
                });
                return;
            }
            if (entity.DesignerName == "env_entity_maker")
            {
                AlignPortalLauncher(entity);
                return;
            }
            if (entity.DesignerName == "trigger_push")
            {
                SetShockwaveSpeed(entity);
                return;
            }
            if (entity.DesignerName != "trigger_hurt" || !IsSpawnedPart(entity.Entity?.Name, PlasmaHurt) ||
                Server.MapName != Map)
                return;

            var handle = new CHandle<CBaseEntity>(entity.EntityHandle.Raw);
            Server.NextFrame(() =>
            {
                if (!loaded || Server.MapName != Map || handle.Value is not { IsValid: true } hurt ||
                    hurt.Entity?.Name is not { } name)
                    return;

                string suffix = name[PlasmaHurt.Length..];
                var body = FindSpawnedPart("func_physbox", PlasmaBody + suffix);
                if (body is null)
                {
                    hurt.AcceptInput("Kill");
                    return;
                }

                // Keep the damage brush with the projectile, as in the ordinary map's template.
                FindSpawnedPart("logic_measure_movement", PlasmaMeasure + suffix)?.AcceptInput("Disable");
                hurt.AcceptInput("SetParent", body, body, "!activator");
            });
        });
        RegisterOutput("func_physbox", "OnUser1", (_, _, _, caller, _, _) =>
        {
            if (caller?.Entity?.Name is { } name && IsSpawnedPart(name, PlasmaBody) && Server.MapName == Map)
                FindSpawnedPart("trigger_hurt", PlasmaHurt + name[PlasmaBody.Length..])?.AcceptInput("Kill");
            return HookResult.Continue;
        }, HookMode.Pre);
        RegisterOutput("trigger_hurt", "OnHurtPlayer", (_, _, activator, caller, _, _) =>
        {
            if (caller?.Entity?.Name is { } name && IsSpawnedPart(name, PlasmaHurt) && Server.MapName == Map)
                FindSpawnedPart("func_physbox", PlasmaBody + name[PlasmaHurt.Length..])?
                    .AcceptInput("FireUser1", activator, caller);
            return HookResult.Continue;
        }, HookMode.Pre);
    }

    private static CCSPlayerPawn? ChosenCarrier(CEntityInstance? activator) =>
        activator is { IsValid: true, DesignerName: "player" } && activator.Entity?.Name == "last_man_standing" &&
        Server.MapName == Map && activator.As<CCSPlayerPawn>() is
            { LifeState: 0, Health: > 0, TeamNum: (byte)CsTeam.CounterTerrorist } pawn ? pawn : null;

    private static string? ItemContext(string? button) => button switch
    {
        "Weapon_Gauss_UI" => "gaussuser:1",
        "Weapon_M60_UI" => "m60user:1",
        "Weapon_Mine_UI" => "mineuser:1",
        "Weapon_ZeroGravity_UI" => "zerogravityuser:1",
        "Weapon_Inmunizer_UI" => "inmunizeuser:1",
        "Weapon_Turbo_Device_UI" => "hyperuser:1",
        "Weapon_Extra_Unlimmited_UI" => "ammouser:1",
        "Weapon_Extra_Inmunizer_UI" => "extrainmunizeruser:1",
        "Weapon_Turret_UI" => "turretuser:1",
        "Weapon_Thundergun_GameUI" => "thunderuser:1",
        "Weapon_PortalGun_UI" => "portaluser:1",
        "Weapon_Mutator_UI" => "mutatoruser:1",
        "paranoidgun_button" => "paranoidgunuser:1",
        _ => null
    };

    private static CBaseEntity? FindSpawnedPart(string className, string name) =>
        Utilities.FindAllEntitiesByDesignerName<CBaseEntity>(className)
            .FirstOrDefault(entity => entity.IsValid && entity.Entity?.Name == name);

    private static bool IsSpawnedPart(string? name, string root)
    {
        if (name is null || !name.StartsWith(root, StringComparison.Ordinal))
            return false;

        var suffix = name.AsSpan(root.Length);
        return suffix.IsEmpty || suffix[0] is '_' or '&';
    }
}
