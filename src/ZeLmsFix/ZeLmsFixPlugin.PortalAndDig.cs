using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Timers;
using CounterStrikeSharp.API.Modules.Utils;
using CounterStrikeSharp.API.Modules.Entities.Constants;

namespace ZeLmsFix;

public sealed partial class ZeLmsFixPlugin
{
    private const string SummonerUi = "Zombie_Item_Summoner_UI";
    private const string SummonerGate = "Zombie_Item_Summoner_Teleport_Brush";
    private const string SummonerGateParticle = "Zombie_Item_Summoner_Teleport_Model";
    private const string SummonerGateTrigger = "Zombie_Item_Summoner_Teleport_Trigger";
    private const string AntlionUi = "Zombie_Item_Antlion_UI";
    private const string AntlionModel = "Zombie_Item_Antlion_Model";
    private static readonly string[] SummonerPortalParts =
    [
        SummonerGateTrigger, "Zombie_Item_Summoner_Slow_Trigger",
        "Zombie_Item_Summoner_Teleport_Model", "Zombie_Item_Summoner_Teleport_Thruster",
        "Zombie_Item_Summoner_Teleport_Measure", "Zombie_Item_Summoner_Teleport_Fix",
        "Zombie_Item_Summoner_Teleport_Counter", "Zombie_Item_Summoner_Teleport_Brush"
    ];

    private CHandle<CBaseEntity>? antlionModel, antlionFlightSound;
    private int digGeneration;
    private uint? summonerOwner;
    private bool coreDestroyed;
    private bool summonerCastPending;
    private bool discardPendingGate;

    private void LoadPortalAndDigFixes()
    {
        if (Server.MapName == Map)
        {
            // CanDie disables the failure relay when rescue begins. Also cover a mid-rescue reload.
            CHandle<CBaseEntity>? failure = null;
            if (FindEntity("logic_relay", "stage_3_end_boss_explosion", ref failure)?.As<CLogicRelay>().Disabled == true)
                MakeAlexCameraPassable();

            foreach (var box in Utilities.FindAllEntitiesByDesignerName<CBaseModelEntity>("func_physbox"))
                if (box.IsValid && (IsSoldierOrMechHitbox(box.Entity?.Name) || IsDogSupplyBox(box)))
                    ConfigureArtifactBox(new CHandle<CBaseModelEntity>(box.EntityHandle.Raw));
        }

        if (Options?.SummonerGateVisuals == true)
            RegisterListener<Listeners.OnTick>(FollowSummonerPortalFaces);
        RegisterListener<Listeners.OnEntitySpawned>(entity =>
        {
            if (entity is not { IsValid: true, DesignerName: "func_physbox" or "info_particle_system" or "math_counter" } ||
                Server.MapName != Map)
                return;
            var name = entity.Entity?.Name;
            if (entity.DesignerName == "math_counter")
            {
                const string counter = "Zombie_Item_Summoner_Teleport_Counter";
                if (name != null && MatchesSpawnedName(name, counter) && name.Length > counter.Length &&
                    uint.TryParse(name.AsSpan(counter.Length + 1), out _))
                {
                    // The map retires only this gate on its third count. Keep the other two intact.
                    var suffix = name[counter.Length..];
                    entity.AcceptInput("AddOutput", value: $"OnHitMax>Zombie_Item_Summoner_Teleport_Fix{suffix}>Kill>>0>1");
                    entity.AcceptInput("AddOutput", value: $"OnHitMax>Zombie_Item_Summoner_Teleport_Measure{suffix}>Kill>>0>1");
                    entity.AcceptInput("AddOutput", value: "OnHitMax>!self>Kill>>0>1");
                }
                return;
            }
            if (entity.DesignerName == "func_physbox" &&
                name is "Weapon_PortalGun_Portal_1_Phys" or "Weapon_PortalGun_Portal_2_Phys")
            {
                // OnUser1 removes the body but the map targets a nonexistent *_Measure.
                int side = name == "Weapon_PortalGun_Portal_1_Phys" ? 1 : 2;
                entity.AcceptInput("AddOutput", value: $"OnUser1>portalmm{side}>Kill>>0>1");
                entity.AcceptInput("AddOutput", value: $"OnUser1>Weapon_PortalGun_Portal_{side}_Destination>Kill>>0>1");
                return;
            }
            if (entity.DesignerName == "func_physbox" && IsPassableArtifactBox(entity))
            {
                var handle = new CHandle<CBaseModelEntity>(entity.EntityHandle.Raw);
                Server.NextFrame(() => ConfigureArtifactBox(handle));
            }
            else if (Options?.SummonerGateVisuals == true && entity.DesignerName == "info_particle_system" &&
                     MatchesSpawnedName(entity.Entity?.Name, SummonerGateParticle))
            {
                var handle = new CHandle<CParticleSystem>(entity.EntityHandle.Raw);
                entity.As<CParticleSystem>().StartActive = false;
                entity.AcceptInput("DestroyImmediately");
                Server.NextFrame(() => ReplaceSummonerGateParticle(handle));
            }
        });
        RegisterOutput("func_physbox", "OnUser1", (_, _, _, caller, _, _) =>
        {
            // Keep +use until the map releases the crate. Both the hull and its skin block players.
            if (caller is { IsValid: true, Entity.Name: "stage_x_crane_breakable" } && Server.MapName == Map &&
                caller.As<CBaseModelEntity>() is { UniqueHammerID: "348" } crate)
            {
                MakePhysBoxPassable(crate);
                if (SuitChild(crate.CBodyComponent?.SceneNode, "prop_dynamic", "stage_x_crane_crate")?.Owner
                    ?.As<CBaseModelEntity>() is { UniqueHammerID: "899" } model)
                    model.AcceptInput("SetEnableCollisions", value: "0");
            }
            return HookResult.Continue;
        });
        RegisterListener<Listeners.OnPlayerTakeDamagePre>((_, damage) =>
        {
            // A freshly spawned physics body can hit a player before its next-frame filter refresh.
            return Server.MapName == Map && (damage.BitsDamageType & DamageTypes_t.DMG_CRUSH) != 0 &&
                damage.Inflictor.Value is { IsValid: true, DesignerName: "func_physbox" } source &&
                IsPassableArtifactBox(source)
                    ? HookResult.Handled : HookResult.Continue;
        });
        RegisterListener<Listeners.OnEntityTakeDamagePre>((target, damage) =>
        {
            if (!MechEnabled || (damage.BitsDamageType & DamageTypes_t.DMG_CRUSH) == 0 || Server.MapName != Map ||
                target is not { IsValid: true } || damage.Inflictor.Value is not { IsValid: true } source)
                return HookResult.Continue;

            bool body = target.DesignerName == "func_physbox" && target.Entity?.Name == "Human_Item_Mech_Body";
            if (body && source.DesignerName == "func_physbox" && MatchesSpawnedName(source.Entity?.Name, SummonerGate))
                return HookResult.Handled;
            if ((damage.DamageFlags & TakeDamageFlags_t.DFLAG_FORCE_DEATH) != 0 || !IsLowerBridge(source))
                return HookResult.Continue;

            if (body || (target.DesignerName == "func_physbox" && target.Entity?.Name is "Human_Item_Mech_Left_Arm" or "Human_Item_Mech_RightArm"))
                return HookResult.Handled;
            return target.DesignerName == "player" && ProtectMechRider(target.As<CCSPlayerPawn>())
                ? HookResult.Handled : HookResult.Continue;
        });
        RegisterListener<Listeners.OnMapEnd>(() =>
        {
            portalFaces.Clear();
            ResetSummonerRound();
            antlionModel = antlionFlightSound = null;
            digGeneration++;
        });
        RegisterEventHandler<EventRoundStart>((_, _) =>
        {
            ResetSummonerRound();
            digGeneration++;
            return HookResult.Continue;
        });

        RegisterOutput("logic_case", "OnCase01", (_, _, activator, caller, _, _) =>
        {
            if (caller?.Entity?.Name == SummonerUi && Server.MapName == Map &&
                activator is { IsValid: true, DesignerName: "player" })
                summonerOwner = activator.EntityHandle.Raw;
            return HookResult.Continue;
        }, HookMode.Pre);
        RegisterOutput("logic_relay", "OnTrigger", (_, _, activator, caller, _, _) =>
        {
            if (Server.MapName != Map)
                return HookResult.Continue;

            if (caller?.Entity?.Name == "Zombie_Item_Summoner_Relay" &&
                activator is { IsValid: true, DesignerName: "player" })
            {
                summonerOwner = activator.EntityHandle.Raw;
                summonerCastPending = true;
                discardPendingGate = false;
            }
            else if (caller?.Entity?.Name == "stage_5_core_destroyed")
                coreDestroyed = true;
            return HookResult.Continue;
        }, HookMode.Pre);
        RegisterOutput("env_entity_maker", "OnEntitySpawned", (_, _, _, caller, _, _) =>
        {
            if (caller?.Entity?.Name == "Zombie_Item_Summoner_Teleport_Maker" && Server.MapName == Map)
            {
                summonerCastPending = false;
                if (discardPendingGate)
                    ClearSummonerGates();
            }
            return HookResult.Continue;
        }, HookMode.Pre);
        RegisterEventHandler<EventPlayerDeath>((ev, _) =>
        {
            if (Options?.SummonerDeathGates != true || Server.MapName != Map || ev.Userid?.PlayerPawn.Value is not { IsValid: true, AbsOrigin: { } pos } pawn ||
                (summonerOwner != pawn.EntityHandle.Raw && pawn.Entity?.Name != "zombie_summoner"))
                return HookResult.Continue;
            summonerOwner = null;
            if (InSummonerEvacuationZone(pos))
                ClearSummonerGates();
            else
            {
                // The native destination normally tracks the knife. Leave it at the death location.
                CHandle<CBaseEntity>? measure = null, destination = null;
                FindEntity("logic_measure_movement", "Zombie_Item_Summoner_Measure", ref measure)?.AcceptInput("Disable");
                FindEntity("info_teleport_destination", "Zombie_Item_Summoner_Destination", ref destination)?
                    .Teleport(new Vector(pos.X, pos.Y, pos.Z + 1), null, Vector.Zero);
            }
            return HookResult.Continue;
        }, HookMode.Pre);

        // This output only kills all summoner triggers. Keep the separate OnStartTouch evacuation I/O.
        RegisterOutput("trigger_once", "OnTrigger", (_, _, _, caller, _, _) =>
            Options?.SummonerStageCleanup == true && caller?.Entity?.Name == "stage_2_end_trigger" && Server.MapName == Map
                ? HookResult.Handled : HookResult.Continue, HookMode.Pre);
        RegisterOutput("func_tracktrain", "OnUser1", (_, _, _, caller, _, _) =>
        {
            // The stage 3 boss defeat starts this truck. Its OnUser2 belongs to a different event.
            if (caller?.Entity?.Name == "stage_x2_escape_vehicle" && Server.MapName == Map)
            {
                MakeAlexCameraPassable();
                if (Options?.SummonerStageCleanup == true)
                    ClearSummonerGates();
            }
            return HookResult.Continue;
        }, HookMode.Pre);
        RegisterOutput("trigger_once", "OnStartTouch", (_, _, activator, caller, _, _) =>
        {
            if (caller?.Entity?.Name != "stage_5_last_man_detect" || Server.MapName != Map)
                return HookResult.Continue;
            if (Options?.SummonerStageCleanup == true && coreDestroyed)
                ClearSummonerGates();
            if (MechEnabled && activator is { IsValid: true, DesignerName: "player" })
            {
                // Multiple CTs can touch together. The map marks the winner at 0.15s and breaks the suit at 0.5s.
                var candidate = new CHandle<CCSPlayerPawn>(activator.EntityHandle.Raw);
                AddTimer(0.25f, () => ReleaseChosenMech(candidate), TimerFlags.STOP_ON_MAPCHANGE);
            }
            return HookResult.Continue;
        }, HookMode.Pre);

        RegisterOutput("logic_case", "OnCase02", (_, _, _, caller, _, _) =>
        {
            if (caller?.Entity?.Name == AntlionUi && Server.MapName == Map)
            {
                if (antlionFlightSound?.Value is { IsValid: true } flight)
                    flight.AcceptInput("StopSound");
                antlionFlightSound = null;
                int generation = ++digGeneration;
                if (antlionModel?.Value is { IsValid: true } model)
                    ApplyDigRender(new(model.EntityHandle.Raw), generation, RenderMode_t.kRenderNormal);
            }
            return HookResult.Continue;
        }, HookMode.Pre);

        RegisterOutput("logic_compare", "OnEqualTo", (_, _, activator, caller, _, _) =>
        {
            var relay = caller?.Entity?.Name;
            if (relay is not ("Zombie_Item_Antlion_Dig_Relay" or "Zombie_Item_Antlion_Water_Relay") ||
                activator?.Entity?.Name != "zombie_antlion" || Server.MapName != Map)
                return HookResult.Continue;

            // P's Volume inputs never start these events. The map already plays digdown1 on emergence.
            bool flying = relay == "Zombie_Item_Antlion_Water_Relay";
            CHandle<CBaseEntity>? sound = null;
            var name = flying ? "Zombie_Item_Antlion_Water_Fly" : "Zombie_Item_Antlion_Water_Dig";
            if (FindEntity("point_soundevent", name, ref sound)?.As<CSoundEventEntity>() is { } audio)
            {
                audio.Source.Raw = activator.EntityHandle.Raw;
                audio.AcceptInput("StartSound", activator, caller);
                if (flying)
                {
                    antlionFlightSound = sound;
                    audio.AddEntityIOEvent("StopSound", activator, caller, delay: 10f);
                }
            }

            if (!flying && FindEntity("prop_dynamic", AntlionModel, ref antlionModel) is { } model)
            {
                int generation = ++digGeneration;
                var handle = new CHandle<CBaseModelEntity>(model.EntityHandle.Raw);
                // Run past the original Source 1 render-mode input and keep its emergence timing.
                AddTimer(1.55f, () => ApplyDigRender(handle, generation, RenderMode_t.kRenderNone), TimerFlags.STOP_ON_MAPCHANGE);
                AddTimer(9.05f, () => ApplyDigRender(handle, generation, RenderMode_t.kRenderNormal), TimerFlags.STOP_ON_MAPCHANGE);
            }
            return HookResult.Continue;
        }, HookMode.Pre);
    }

    private void ResetSummonerRound()
    {
        summonerOwner = null;
        coreDestroyed = summonerCastPending = discardPendingGate = false;
    }

    private static bool InSummonerEvacuationZone(Vector pos)
    {
        // The axis-aligned stage 2 brush is only enabled for one second. Use its bounds even while disabled.
        CHandle<CBaseEntity>? zone = null;
        if (FindEntity("trigger_multiple", "stage2_afk_teleport", ref zone) is not { AbsOrigin: { } origin } entity)
            return false;
        var collision = entity.As<CBaseTrigger>().Collision;
        var min = collision.Mins;
        var max = collision.Maxs;
        return pos.X >= origin.X + min.X && pos.X <= origin.X + max.X &&
               pos.Y >= origin.Y + min.Y && pos.Y <= origin.Y + max.Y &&
               pos.Z >= origin.Z + min.Z && pos.Z <= origin.Z + max.Z;
    }

    private void ClearSummonerGates()
    {
        // A cast queues ForceSpawn 0.75s ahead. Discard that cast too, without changing the cooldown.
        discardPendingGate = summonerCastPending;
        var parts = Utilities.GetAllEntities()
            .Where(e => e.IsValid && e.Entity?.Name is { } name &&
                SummonerPortalParts.Any(part => MatchesSpawnedName(name, part)))
            .Select(e => new CHandle<CBaseEntity>(e.EntityHandle.Raw)).ToArray();
        foreach (var part in parts)
            if (part.Value is { IsValid: true, DesignerName: "trigger_teleport" or "trigger_multiple" } trigger)
                trigger.AcceptInput("Disable");
        Server.NextFrame(() =>
        {
            if (!loaded || Server.MapName != Map)
                return;
            foreach (var part in parts)
                if (part.Value is { IsValid: true } effect)
                    effect.AcceptInput("Kill");
        });
    }

    private static bool IsLowerBridge(CBaseEntity source)
    {
        if (source.DesignerName == "prop_dynamic")
            return source.Entity?.Name == "stage_5_lower_bridges";
        const string bridge = "stage_x_lower_bridges_tracktrain";
        return source.DesignerName == "func_door" && source.Entity?.Name is
            bridge or bridge + "1" or bridge + "2" or bridge + "3" or
            bridge + "_ladder" or bridge + "1_ladder" or bridge + "2_ladder" or bridge + "3_ladder";
    }

    private static bool IsDogSupplyBox(CEntityInstance box) =>
        box.Entity?.Name == "stage_x_box_phy" && box.As<CBaseEntity>().UniqueHammerID == "13724";

    private bool IsPassableArtifactBox(CEntityInstance box)
    {
        var name = box.Entity?.Name;
        return name is AlmaBody or "Zombie_Item_Predator_Health" || MatchesSpawnedName(name, SummonerGate) ||
            IsSoldierOrMechHitbox(name) || IsDogSupplyBox(box);
    }

    private bool IsSoldierOrMechHitbox(string? name) =>
        MechEnabled && name is ("Human_Item_Mech_Body" or "Human_Item_Mech_Left_Arm" or "Human_Item_Mech_RightArm") ||
        SoldierEnabled && (IsSpawnedPart(name, "Weapon_NPC_Body") || IsSpawnedPart(name, "NPC_Soldier_Body"));

    private void ConfigureArtifactBox(CHandle<CBaseModelEntity> handle)
    {
        if (!loaded || Server.MapName != Map || handle.Value is not { IsValid: true } box ||
            !IsPassableArtifactBox(box))
            return;

        // The drop hull only needs to collide with the world, not to receive hits.
        bool cargo = IsDogSupplyBox(box);
        MakePhysBoxPassable(box, cargo ? 0x3004C0UL : 0x3004C1UL);
        // The stage 5 cargo skin has its own solid hull even though the map specifies solid 0.
        if (cargo && SuitChild(box.CBodyComponent?.SceneNode, "prop_dynamic", "stage_5_box")?.Owner
            ?.As<CBaseModelEntity>() is { UniqueHammerID: "13726" } model)
        {
            model.Collision.SolidType = SolidType_t.SOLID_NONE;
            model.AcceptInput("SetEnableCollisions", value: "0");
            Utilities.SetStateChanged(model, "CBaseModelEntity", "m_Collision");
        }
    }

    private static void MakePhysBoxPassable(CBaseModelEntity box, ulong interactsAs = 0x3004C1)
    {
        // Keep world collision, damage boxes and child triggers without blocking players.
        var collision = box.Collision;
        collision.CollisionGroup = collision.CollisionAttribute.CollisionGroup =
            (byte)CollisionGroup.COLLISION_GROUP_DEBRIS;
        collision.CollisionAttribute.InteractsAs = interactsAs;
        Utilities.SetStateChanged(box, "CBaseModelEntity", "m_Collision");
        box.AcceptInput("SetEnableCollisions", value: "0");
        box.AcceptInput("SetEnableCollisions", value: "1");
    }

    private void ReplaceSummonerGateParticle(CHandle<CParticleSystem> handle)
    {
        if (!loaded || Server.MapName != Map || handle.Value is not { IsValid: true, AbsOrigin: not null } old ||
            !MatchesSpawnedName(old.Entity?.Name, SummonerGateParticle))
            return;
        var parent = old.CBodyComponent?.SceneNode?.PParent?.Owner;
        if (parent is not { IsValid: true } || !MatchesSpawnedName(parent.Entity?.Name, SummonerGate))
            return;

        // Each cast has its own trigger. Its symmetric bounds are +/-32, +/-32, +/-8.
        // Its local Z offset also becomes an XY offset when the brush tumbles.
        var gate = new CHandle<CBaseEntity>(parent.EntityHandle.Raw);
        if (gate.Value is not { IsValid: true, AbsOrigin: { } body } brush)
            return;
        CHandle<CBaseEntity>? trigger = null;
        for (var node = brush.CBodyComponent?.SceneNode?.Child; node != null; node = node.NextSibling)
        {
            if (node.Owner is { IsValid: true, DesignerName: "trigger_teleport" } child &&
                MatchesSpawnedName(child.Entity?.Name, SummonerGateTrigger))
            {
                trigger = new(child.EntityHandle.Raw);
                break;
            }
        }

        var center = trigger?.Value?.AbsOrigin ?? body;
        var name = old.Entity!.Name!;
        var disk = CreateSummonerPortalText(name, DiskLayer, center, body.Z);
        if (disk is { IsValid: true })
        {
            // Lift the overlapping rim slightly to prevent coplanar pixels flickering.
            var rim = CreateSummonerPortalText(name + "_Rim", RimLayer, center, body.Z + RimLift);
            portalFaces.Add(new PortalFace(gate, trigger, new(disk.EntityHandle.Raw),
                rim is { IsValid: true } ? new(rim.EntityHandle.Raw) : null));
        }

        old.AcceptInput("DestroyImmediately");
        old.AcceptInput("Kill");
    }

    private sealed record PortalFace(CHandle<CBaseEntity> Gate, CHandle<CBaseEntity>? Trigger,
        CHandle<CPointWorldText> Disk, CHandle<CPointWorldText>? Rim);

    private readonly List<PortalFace> portalFaces = [];

    // The visible glyph is offset on both axes from the centered text box. The
    // offsets are in font pixels, measured against the 64/128-unit trigger outlines
    // with 128px YaHei and zero world angles. Scale them together with the glyph.
    private sealed record PortalLayer(string Glyph, float Scale, float OffsetX, float OffsetY,
        System.Drawing.Color Color)
    {
        public float X(float centerX) => centerX + OffsetX * Scale;
        public float Y(float centerY) => centerY + OffsetY * Scale;
        public Vector Anchor(Vector center, float bodyZ) => new(X(center.X), Y(center.Y), bodyZ + 3f);
    }

    // Approximate visible diameters of 94 and 108 units. Leave the gameplay volumes intact.
    private const float RimLift = 0.125f;
    private static readonly PortalLayer DiskLayer = new("●", 2.08f, 8.45f, 12.12f,
        System.Drawing.Color.FromArgb(255, 8, 7, 11));
    private static readonly PortalLayer RimLayer = new("○", 2.36f, 8.89f, 12.18f,
        System.Drawing.Color.FromArgb(255, 104, 89, 125));

    private static CPointWorldText? CreateSummonerPortalText(
        string name, PortalLayer layer, Vector center, float bodyZ)
    {
        if (Utilities.CreateEntityByName<CPointWorldText>("point_worldtext") is not { IsValid: true } text)
            return null;

        text.Entity!.Name = name;
        text.MessageText = layer.Glyph;
        text.FontName = "Microsoft YaHei";
        text.FontSize = 128;
        text.WorldUnitsPerPx = layer.Scale;
        text.Fullbright = true;
        text.Enabled = true;
        text.Color = layer.Color;
        text.JustifyHorizontal = PointWorldTextJustifyHorizontal_t.POINT_WORLD_TEXT_JUSTIFY_HORIZONTAL_CENTER;
        text.JustifyVertical = PointWorldTextJustifyVertical_t.POINT_WORLD_TEXT_JUSTIFY_VERTICAL_CENTER;
        text.ReorientMode = PointWorldTextReorientMode_t.POINT_WORLD_TEXT_REORIENT_NONE;
        text.Teleport(layer.Anchor(center, bodyZ), new QAngle(0, 0, 0), null);
        text.DispatchSpawn();
        return text;
    }

    private void FollowSummonerPortalFaces()
    {
        if (portalFaces.Count == 0 || !loaded || Server.TickCount % 2 != 0)
            return;

        for (int i = portalFaces.Count - 1; i >= 0; --i)
        {
            var entry = portalFaces[i];
            var disk = entry.Disk.Value;
            var rim = entry.Rim?.Value;
            var trigger = entry.Trigger?.Value;
            if (entry.Gate.Value is not { IsValid: true, AbsOrigin: { } body } ||
                (entry.Trigger != null && trigger is not { IsValid: true }) ||
                disk is not { IsValid: true, AbsOrigin: { } current })
            {
                if (disk is { IsValid: true }) disk.Remove();
                if (rim is { IsValid: true }) rim.Remove();
                portalFaces.RemoveAt(i);
                continue;
            }

            // Don't transmit stationary markers. Keep tracking for later pushes or removal.
            var pos = trigger?.AbsOrigin ?? body;
            float dx = DiskLayer.X(pos.X) - current.X;
            float dy = DiskLayer.Y(pos.Y) - current.Y;
            float dz = body.Z + 3f - current.Z;
            if (dx * dx + dy * dy + dz * dz < 0.0625f)
                continue;

            disk.Teleport(DiskLayer.Anchor(pos, body.Z), null, null);
            if (rim is { IsValid: true }) rim.Teleport(RimLayer.Anchor(pos, body.Z + RimLift), null, null);
        }
    }

    private static bool MatchesSpawnedName(string? name, string root) => name == root ||
        name is not null && name.StartsWith(root, StringComparison.Ordinal) &&
        name.Length > root.Length && name[root.Length] is '&' or '_';

    private void ApplyDigRender(CHandle<CBaseModelEntity> handle, int generation, RenderMode_t mode)
    {
        if (!loaded || Server.MapName != Map || generation != digGeneration ||
            handle.Value is not { IsValid: true } model || model.Entity?.Name != AntlionModel)
            return;

        model.RenderMode = mode;
        Utilities.SetStateChanged(model, "CBaseModelEntity", "m_nRenderMode");
    }
}
