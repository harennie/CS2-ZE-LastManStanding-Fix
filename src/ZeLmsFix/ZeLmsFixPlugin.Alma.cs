using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Timers;
using CounterStrikeSharp.API.Modules.Utils;
using Vector3 = System.Numerics.Vector3;

namespace ZeLmsFix;

public sealed partial class ZeLmsFixPlugin
{
    private const string AlmaUi = "Zombie_Item_Alma_UI";
    private const string AlmaRelay = "Zombie_Item_Alma_Relay";
    private const string AlmaAttackRelay = "Zombie_Item_Alma_Attack_Relay";
    private const string AlmaHurt = "Zombie_Item_Alma_Attack_Hurt";
    private const string AlmaVictimRelay = "Zombie_Item_Alma_Attack_Hurt_Relay";
    private const string AlmaBody = "Zombie_Item_Alma_Body_Health";
    private const string AlmaCounter = "Zombie_Item_Alma_Block_Attack";
    private CHandle<CBaseEntity>? almaDetector;
    private CHandle<CBaseEntity>? almaCounter;
    private CHandle<CBaseEntity>? almaAttack;
    private CHandle<CBaseEntity>? almaHurt;
    private CHandle<CBaseEntity>? almaVictimRelay;
    private CHandle<CBaseEntity>? almaClientCommand;
    private CHandle<CBaseEntity>? almaBody;
    private uint pendingAlmaHurt;
    private AlmaCast? almaCast;

    private sealed class AlmaCast(CCSPlayerPawn owner, uint? body, Vector position)
    {
        public readonly CHandle<CCSPlayerPawn> Owner = new(owner.EntityHandle.Raw);
        public readonly uint? Body = body;
        public readonly HashSet<uint> Victims = [];
        public CHandle<CEnvHudHint>? Hint;
        public string Hits = "";
        public float NextUpdate;
        public float NextRefresh;
        public Vector3 Position = new(position.X, position.Y, position.Z);
        public byte Interpolation = owner.InterpolationFrame;
    }

    private void LoadAlmaFixes()
    {
        RegisterListener<Listeners.OnMapEnd>(ResetAlmaCast);
        RegisterEventHandler<EventRoundStart>((_, _) =>
        {
            ResetAlmaCast();
            return HookResult.Continue;
        });
        RegisterListener<Listeners.OnTick>(CheckAlmaOwner);

        RegisterOutput("logic_case", "OnCase16", (_, _, _, caller, _, _) =>
        {
            if (caller?.Entity?.Name != AlmaUi || Server.MapName != Map ||
                FindEntity("trigger_multiple", "Zombie_Item_Alma_Detector", ref almaDetector) is not { } detector)
                return HookResult.Continue;

            var trigger = new CBaseTrigger(detector.Handle);
            // The P relay reenables itself after cooldown even when nobody is in the detector.
            if (trigger.Disabled || !trigger.TouchingEntities.Any(handle =>
                    handle.Value is { IsValid: true, DesignerName: "player", LifeState: 0 } player &&
                    new CCSPlayerPawn(player.Handle).TeamNum == (byte)CsTeam.CounterTerrorist))
                return HookResult.Handled;

            return HookResult.Continue;
        }, HookMode.Pre);

        RegisterOutput("trigger_multiple", "OnStartTouch", (_, _, activator, caller, _, _) =>
        {
            if (caller?.Entity?.Name != AlmaHurt || Server.MapName != Map ||
                activator is not { IsValid: true, DesignerName: "player" } ||
                FindEntity("logic_relay", AlmaVictimRelay, ref almaVictimRelay) is not { } relay)
                return HookResult.Continue;

            // Preserve the P lift and execution relay without queuing its four drop commands.
            activator.AddEntityIOEvent("KeyValues", activator, caller, "gravity 0.00001");
            activator.AddEntityIOEvent("KeyValues", activator, caller, "speed 0.1");
            relay.AddEntityIOEvent("Trigger", activator, caller);
            activator.AddEntityIOEvent("KeyValues", activator, caller, "basevelocity 0 0 500", 0.05f);
            activator.AddEntityIOEvent("KeyValues", activator, caller, "gravity 1", 5f);
            activator.AddEntityIOEvent("KeyValues", activator, caller, "speed 1.15", 5f);
            return HookResult.Handled;
        }, HookMode.Pre);

        RegisterOutput("logic_relay", "OnTrigger", (_, _, activator, caller, _, _) =>
        {
            if (caller?.Entity?.Name == AlmaVictimRelay && Server.MapName == Map)
            {
                // A Trigger queued by OnStartTouch can arrive just after an interruption.
                if (activator is not { IsValid: true, DesignerName: "player" })
                    return HookResult.Continue;
                if (almaCast is not { } current)
                {
                    ReleaseAlmaVictim(activator.EntityHandle.Raw);
                    return HookResult.Handled;
                }
                if (current.Victims.Add(activator.EntityHandle.Raw))
                    StartAlmaDisarm(current, activator.EntityHandle.Raw);
                return HookResult.Continue;
            }
            if (caller?.Entity?.Name != AlmaRelay || Server.MapName != Map ||
                activator is not { IsValid: true, DesignerName: "player" } ||
                activator.Entity?.Name != "zombie_alma" ||
                activator.As<CCSPlayerPawn>() is not { AbsOrigin: { } position } owner)
                return HookResult.Continue;

            // The body loses its targetname before OnBreak. Keep the serial as well as the index.
            var body = FindEntity("func_physbox", AlmaBody, ref almaBody);
            if (almaCast is { } previous)
                ClearAlmaHud(previous);
            var cast = new AlmaCast(owner, body?.EntityHandle.Raw, position);
            almaCast = cast;
            // The volume accepts targets for 0.5s and each execution is delayed by 5s.
            AddTimer(5.6f, () =>
            {
                if (ReferenceEquals(almaCast, cast))
                    ResetAlmaCast();
            }, TimerFlags.STOP_ON_MAPCHANGE);

            // Hits can reach the counter on the same tick the original attack template spawns.
            if (FindEntity("math_counter", AlmaCounter, ref almaCounter) is { } counter)
            {
                counter.AcceptInput("Enable", activator, caller);
                counter.AcceptInput("SetValue", activator, caller, "1");
            }
            return HookResult.Continue;
        }, HookMode.Pre);

        RegisterListener<Listeners.OnEntitySpawned>(entity =>
        {
            if (entity.DesignerName != "trigger_multiple" || entity.Entity?.Name != AlmaHurt || Server.MapName != Map)
                return;

            // Let the template's delayed reset run before the volume registers any victims.
            var handle = new CHandle<CBaseEntity>(entity.EntityHandle.Raw);
            pendingAlmaHurt = handle.Raw;
            entity.AcceptInput("Disable");
            AddTimer(0.05f, () =>
            {
                if (!loaded || almaCast == null || pendingAlmaHurt != handle.Raw)
                    return;
                pendingAlmaHurt = 0;
                if (handle.Value is { IsValid: true } hurt)
                    hurt.AcceptInput("Enable");
            }, TimerFlags.STOP_ON_MAPCHANGE);
        });
        RegisterOutput("math_counter", "OnHitMin", (_, _, _, caller, _, _) =>
        {
            if (caller?.Entity?.Name == AlmaCounter && Server.MapName == Map)
                EndAlmaAttack(mapFiresCleanup: true);
            return HookResult.Continue;
        }, HookMode.Pre);

        RegisterOutput("logic_case", "OnCase02", (_, _, _, caller, _, _) =>
        {
            if (caller?.Entity?.Name == AlmaUi && Server.MapName == Map)
                EndAlmaAttack();
            return HookResult.Continue;
        }, HookMode.Pre);
        RegisterOutput("func_physbox", "OnBreak", (_, _, _, caller, _, _) =>
        {
            if (almaCast is { } cast && caller is { IsValid: true } &&
                (cast.Body == caller.EntityHandle.Raw || caller.Entity?.Name == AlmaBody))
                EndAlmaAttack(mapFiresCleanup: true);
            return HookResult.Continue;
        }, HookMode.Pre);

        RegisterEventHandler<EventPlayerDeath>((gameEvent, _) =>
        {
            if (almaCast is { } cast && gameEvent.Userid is { IsValid: true } controller &&
                controller.PlayerPawn.Raw == cast.Owner.Raw)
                EndAlmaAttack();
            return HookResult.Continue;
        }, HookMode.Pre);
    }

    private void StartAlmaDisarm(AlmaCast cast, uint raw)
    {
        void SwitchToKnife()
        {
            if (!loaded || !ReferenceEquals(almaCast, cast) || LiftedAlmaVictim(raw) is not { } victim)
                return;
            var console = FindEntity("point_clientcommand", "consolaCli", ref almaClientCommand);
            console?.AcceptInput("Command", victim, console, "slot3");
        }

        // Normal LMS forces slot 3 five times, relative to each victim's own lift.
        SwitchToKnife();
        for (int i = 1; i <= 4; i++)
            AddTimer(i * 0.5f, SwitchToKnife, TimerFlags.STOP_ON_MAPCHANGE);
    }

    private void CheckAlmaOwner()
    {
        if (almaCast is not { } cast)
            return;
        if (cast.Owner.Value is not { IsValid: true, LifeState: 0, Health: > 0,
                TeamNum: (byte)CsTeam.Terrorist, AbsOrigin: { } origin } owner)
        {
            EndAlmaAttack();
            return;
        }

        // Both trigger_teleport and the stage 3 "KeyValues origin" outputs reset interpolation.
        // A rotation or a same-position resync must not interrupt the attack.
        Vector3 position = new(origin.X, origin.Y, origin.Z);
        if (owner.InterpolationFrame != cast.Interpolation && Vector3.DistanceSquared(position, cast.Position) > 8 * 8)
        {
            EndAlmaAttack();
            return;
        }
        cast.Position = position;
        cast.Interpolation = owner.InterpolationFrame;
        if (cast.Victims.Count > 0 && Server.CurrentTime >= cast.NextUpdate)
            UpdateAlmaHud(cast);
    }

    private void UpdateAlmaHud(AlmaCast cast)
    {
        cast.NextUpdate = Server.CurrentTime + 0.1f;
        // Count every lift, including late arrivals after the first shots have landed.
        int total = 1 + 10 * cast.Victims.Count;
        if (almaCounter?.Value is not { IsValid: true } counter ||
            ReadArtifactCounter(counter, total) is not int left || left == 0 ||
            !cast.Victims.Any(id => LiftedAlmaVictim(id) is not null))
        {
            ClearAlmaHud(cast);
            return;
        }

        string hits = $"{left}/{total}";
        if (hits == cast.Hits && Server.CurrentTime < cast.NextRefresh)
            return;
        if (cast.Hint?.Value is not { IsValid: true })
            EnsureMapHint("zelms_alma_interrupt", ref cast.Hint);
        if (cast.Hint?.Value is not { IsValid: true } hint)
            return;
        hint.Message = cast.Hits = hits;
        cast.NextRefresh = Server.CurrentTime + 0.4f;
        foreach (var player in Utilities.GetPlayers())
            if (!player.IsHLTV && player.PlayerPawn.Value is { IsValid: true } pawn)
                ShowAlmaHint(cast, hint, pawn);
    }

    private void ShowAlmaHint(AlmaCast cast, CEnvHudHint hint, CCSPlayerPawn pawn)
    {
        // Shared HUD channel: keep the wearer's own status on a separate line.
        uint id = pawn.EntityHandle.Raw;
        string? personal = predatorHudViewer?.Raw == id ? predatorEnergyHint?.Value?.Message :
            juggerViewer?.Raw == id ? juggerHint?.Value?.Message :
            alexHudViewer?.Raw == id ? alexAttackHint?.Value?.As<CEnvHudHint>().Message : null;
        if (!string.IsNullOrEmpty(personal))
            hint.Message = $"{cast.Hits}\n{personal}";
        hint.AcceptInput("ShowHudHint", pawn, hint);
        if (!string.IsNullOrEmpty(personal))
            hint.Message = cast.Hits;
    }

    private static void ClearAlmaHud(AlmaCast cast)
    {
        if (cast.Hint?.Value is not { IsValid: true } hint)
            return;
        foreach (var player in Utilities.GetPlayers())
            if (!player.IsHLTV && player.PlayerPawn.Value is { IsValid: true } pawn)
                hint.AcceptInput("HideHudHint", pawn, hint);
        hint.AcceptInput("Kill");
        cast.Hint = null;
        cast.Hits = "";
    }

    private void ResetAlmaCast()
    {
        if (almaCast is { } cast)
            ClearAlmaHud(cast);
        almaCast = null;
        pendingAlmaHurt = 0;
    }

    private void EndAlmaAttack(bool mapFiresCleanup = false)
    {
        if (almaCast is not { } cast)
            return;
        ResetAlmaCast();

        // The execution queue lives on a separate relay which outlives the body and attack template.
        FindEntity("logic_relay", AlmaVictimRelay, ref almaVictimRelay)?.AcceptInput("CancelPending");
        FindEntity("trigger_multiple", AlmaHurt, ref almaHurt)?.AcceptInput("Disable");
        if (FindEntity("logic_relay", AlmaAttackRelay, ref almaAttack) is { } attack)
        {
            attack.AcceptInput("CancelPending");
            if (!mapFiresCleanup)
                attack.AcceptInput("FireUser1", attack, attack);
        }
        foreach (uint victim in cast.Victims)
            ReleaseAlmaVictim(victim);
    }

    private static CCSPlayerPawn? LiftedAlmaVictim(uint raw) =>
        new CHandle<CCSPlayerPawn>(raw).Value is { IsValid: true, LifeState: 0,
            TeamNum: (byte)CsTeam.CounterTerrorist, GravityScale: > 0 and < 0.00002f } victim ? victim : null;

    private static void ReleaseAlmaVictim(uint raw)
    {
        if (LiftedAlmaVictim(raw) is not { } victim)
            return;
        victim.AcceptInput("KeyValues", victim, victim, "gravity 1");
        victim.AcceptInput("KeyValues", victim, victim, "speed 1.15");
    }
}
