using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;
using Stopwatch = System.Diagnostics.Stopwatch;
using Vector3 = System.Numerics.Vector3;

namespace ZeLmsFix;

public sealed partial class ZeLmsFixPlugin
{
    private const string SoldierCompare = "Weapon_NPC_Compare";
    private const string DeployedTurretButton = "Weapon_Turret_Deployed_Button";
    private const string TurretHurt = "Weapon_Turret_Deployed_DevBrush";
    private const string TurretModel = "Weapons_Turret_Model_Deployed";
    private const string TurretFlash = "Weapons_Turret_Model_Particle";
    private const string TurretHead = "ze_lmsfix_turret_head";
    private const float TurretHit = 500f;
    private static readonly TraceOptions SoldierTrace = new() { InteractsWith = Masks.Solid };
    private readonly Dictionary<uint, long> deployedTurretButtons = [];
    private readonly List<(CHandle<CTriggerHurt> Hurt, CHandle<CBaseEntity> Head)> scanningTurrets = [];

    private void LoadSoldierAndTurretFixes()
    {
        // OnNotEqualTo is placement. Only the map's deployed branch can recall a soldier.
        if (SoldierEnabled)
            RegisterOutput("logic_compare", "OnEqualTo", OnSoldierRecallPressed, HookMode.Pre);

        RegisterListener<Listeners.OnMapEnd>(deployedTurretButtons.Clear);
        RegisterListener<Listeners.OnMapEnd>(scanningTurrets.Clear);
        if (Options?.TurretDamageAndSweep == true)
            RegisterListener<Listeners.OnServerPostEntityThink>(SweepTurrets);
        if (Server.MapName == Map)
            foreach (var hurt in Utilities.FindAllEntitiesByDesignerName<CTriggerHurt>("trigger_hurt"))
                if (hurt.IsValid && hurt.Entity?.Name == TurretHurt)
                    ConfigureTurret(hurt);

        RegisterEventHandler<EventRoundStart>((_, _) =>
        {
            deployedTurretButtons.Clear();
            return HookResult.Continue;
        });
        RegisterListener<Listeners.OnEntitySpawned>(entity =>
        {
            if (Options?.TurretRecallDelay == true && entity.DesignerName == "func_button" && entity.Entity?.Name == DeployedTurretButton &&
                Server.MapName == Map)
                deployedTurretButtons[entity.EntityHandle.Raw] = Stopwatch.GetTimestamp();
            else if (entity.DesignerName == "trigger_hurt" && entity.Entity?.Name == TurretHurt &&
                     Server.MapName == Map)
                ConfigureTurret(entity.As<CTriggerHurt>());
        });
        RegisterOutput("func_button", "OnPressed", OnDeployedTurretPressed, HookMode.Pre);
        RegisterListener<Listeners.OnPlayerTakeDamagePre>((pawn, damage) =>
        {
            if (Options?.TurretDamageAndSweep == true && pawn.TeamNum == (byte)CsTeam.Terrorist &&
                damage.Inflictor.Value is { IsValid: true, DesignerName: "trigger_hurt" } source &&
                source.Entity?.Name == TurretHurt && Server.MapName == Map)
            {
                damage.Damage = TurretHit;
                damage.DamageFlags |= TakeDamageFlags_t.DFLAG_IGNORE_ARMOR;
            }
            return HookResult.Continue;
        });
    }

    private void ConfigureTurret(CTriggerHurt hurt)
    {
        // trigger_hurt uses damage per second, applied in half-second pulses.
        if (Options?.TurretDamageAndSweep == true)
            hurt.Damage = hurt.OriginalDamage = TurretHit * 2f;
        else if (Options?.HideTurretFlash != true)
            return;
        var handle = new CHandle<CTriggerHurt>(hurt.EntityHandle.Raw);
        Server.NextFrame(() => ConfigureDeployedTurret(handle));
    }

    private void ConfigureDeployedTurret(CHandle<CTriggerHurt> handle)
    {
        if (!loaded || Server.MapName != Map || handle.Value is not { IsValid: true } hurt ||
            hurt.CBodyComponent?.SceneNode is not { } node ||
            node.PParent?.Owner is not { IsValid: true } model || model.Entity?.Name != TurretModel)
            return;

        bool hideFlash = Options?.HideTurretFlash == true;
        var head = SuitChild(node.PParent, hideFlash ? "info_particle_system" : "info_target", TurretHead)?.Owner;
        if (head == null)
        {
            if (hideFlash)
            {
                head = SuitChild(node, "info_particle_system", TurretFlash)?.Owner;
                if (head == null) return;
                head.AcceptInput("KeyValues", value: $"targetname {TurretHead}");
                head.AcceptInput("DestroyImmediately");
                if (Options?.TurretDamageAndSweep != true) return;
            }
            else
            {
                // Read the attachment yaw without moving or renaming the live muzzle flash.
                var marker = Utilities.CreateEntityByName<CBaseEntity>("info_target");
                if (marker is not { IsValid: true }) return;
                using var keys = new CEntityKeyValues();
                keys.SetString("targetname", TurretHead);
                marker.DispatchSpawn(keys);
                head = marker;
            }
            head.AcceptInput("SetParent", model, model, "!activator");
            head.AcceptInput("SetParentAttachment", model, model, "turret");
        }
        scanningTurrets.Add((handle, new(head.EntityHandle.Raw)));
    }

    private void SweepTurrets()
    {
        for (int i = scanningTurrets.Count - 1; i >= 0; i--)
        {
            var (hurt, head) = scanningTurrets[i];
            if (hurt.Value is not { IsValid: true } brush || head.Value is not { IsValid: true, AbsRotation: { } angles } ||
                brush.CBodyComponent?.SceneNode?.PParent is not { } model)
            {
                if (head.Value is { IsValid: true } marker)
                    marker.AcceptInput("Kill");
                scanningTurrets.RemoveAt(i);
                continue;
            }
            // The map unparents the model when it freezes the base and begins scanning.
            if (model.PParent != null)
                continue;

            // Hammer 4948 is at (0, -3, 24), brush 4949 at (800, 0, -8).
            var (baseSin, baseCos) = MathF.SinCos(model.AbsRotation.Y * (MathF.PI / 180f));
            var pivot = (Vector3)model.AbsOrigin + new Vector3(-3 * baseSin, 3 * baseCos, -32);
            float yaw = angles.Y;
            var (sin, cos) = MathF.SinCos(yaw * (MathF.PI / 180f));
            brush.Teleport(pivot + new Vector3(800 * cos, 800 * sin, 0), new Vector3(0, yaw, 0), null);
        }
    }

    private HookResult OnSoldierRecallPressed(CEntityIOOutput output, string outputName,
        CEntityInstance? activator, CEntityInstance? caller, CVariant value, float delay)
    {
        if (caller?.Entity?.Name is not { } name || !IsSpawnedPart(name, SoldierCompare) ||
            Server.MapName != Map || activator is not { IsValid: true, DesignerName: "player" })
            return HookResult.Continue;

        var pawn = new CCSPlayerPawn(activator.Handle);
        if (pawn is not { LifeState: 0, TeamNum: (byte)CsTeam.CounterTerrorist, AbsOrigin: { } origin })
            return HookResult.Continue;

        var offset = pawn.ViewOffset;
        var eye = new Vector(origin.X + offset.X, origin.Y + offset.Y, origin.Z + offset.Z);
        var trace = Trace.TraceShape(eye, pawn.EyeAngles, pawn, SoldierTrace);
        if (!trace.DidHit() || trace.HitEntity() is not { IsValid: true, DesignerName: "func_physbox" } hit ||
            !IsSpawnedPart(hit.Entity?.Name, "NPC_Soldier_Body"))
            return HookResult.Continue;

        // The carried item and its soldier come from two different numbered templates.
        string suffix = name[SoldierCompare.Length..];
        var maker = Utilities.FindAllEntitiesByDesignerName<CEnvEntityMaker>("env_entity_maker")
            .FirstOrDefault(e => e.IsValid && e.Entity?.Name == "Weapon_NPC_Maker" + suffix);
        var body = new CBaseEntity(hit.Handle);
        if (maker?.CurrentInstance.Value is not { IsValid: true } model ||
            body.CBodyComponent?.SceneNode?.PParent?.Owner?.Handle != model.Handle)
            return HookResult.Handled;

        var follower = Utilities.FindAllEntitiesByDesignerName<CBaseEntity>("prop_dynamic")
            .FirstOrDefault(e => e.IsValid && e.Entity?.Name == "Weapon_NPC_Model" + suffix);
        if (follower is null)
            return HookResult.Continue;

        // Mirror all three outputs of Weapon_NPC_Picker for this one body.
        follower.AcceptInput("Enable", body, caller);
        caller.AcceptInput("SetValue", body, caller, "0");
        body.AcceptInput("FireUser1", body, caller);
        return HookResult.Handled;
    }

    private HookResult OnDeployedTurretPressed(CEntityIOOutput output, string outputName,
        CEntityInstance? activator, CEntityInstance? caller, CVariant value, float delay)
    {
        if (caller?.Entity?.Name != DeployedTurretButton || Server.MapName != Map)
            return HookResult.Continue;

        if (deployedTurretButtons.TryGetValue(caller.EntityHandle.Raw, out long deployedAt))
        {
            // Use real time even under !speed.
            if (Stopwatch.GetElapsedTime(deployedAt) < TimeSpan.FromSeconds(1))
                return HookResult.Handled;
            deployedTurretButtons.Remove(caller.EntityHandle.Raw);
        }

        // The winner cannot also be named player_turret_carrier. Mirror only that filter's OnPass.
        if (ChosenCarrier(activator) is { WeaponServices: { } weapons } pawn &&
            weapons.MyWeapons.Any(w => w.Value is { IsValid: true, DesignerName: "weapon_deagle" } gun &&
                gun.OwnerEntity.Raw == pawn.EntityHandle.Raw &&
                SuitChild(gun.CBodyComponent?.SceneNode, "func_button", "Weapon_Turret_UI") != null))
        {
            CHandle<CBaseEntity>? model = null;
            FindEntity("prop_dynamic", "Weapons_Turret_Model", ref model)?.AcceptInput("FireUser2", pawn, caller);
            return HookResult.Handled;
        }
        return HookResult.Continue;
    }
}
