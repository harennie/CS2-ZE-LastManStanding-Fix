using System.Globalization;
using System.Runtime.InteropServices;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Entities;
using CounterStrikeSharp.API.Modules.Memory;
using CounterStrikeSharp.API.Modules.Utils;

namespace ZeLmsFix;

public sealed partial class ZeLmsFixPlugin : BasePlugin
{
    public override string ModuleName => "ZeLmsFix";
    public override string ModuleVersion => "1.1.2-pfix.67";

    private const string Map = "ze_last_man_standing_p";
    private const string GameUi = "Zombie_Item_Jumper_UI";
    private const string Jumper = "zombie_jumper";
    private const string Relay = "Zombie_Item_Jumper_Compare";
    private const string Push = "Zombie_Item_Jumper_Push";
    private const string Measure = "Zombie_Item_Jumper_MM";
    private const float PushHeight = 40f;
    private const string BossUi = "Zombie_Item_Boss_Normal_UI";
    private const string BossSelector = "Zombie_Item_Boss_Attack_Selector";
    private const string BossAttack = "Zombie_Item_Boss_Attack_Case";
    private const string PredatorCloak = "Zombie_Item_Predator_Invisible";
    private const string PredatorModel = "Zombie_Item_Predator_Model";
    private const string PredatorSuicide = "Zombie_Item_Predator_Suicide_2";
    private static readonly HashSet<string> PickupTriggers = new(StringComparer.Ordinal)
    {
        "Zombie_Item_Alma_Trigger",
        "Zombie_Item_Antlion_Trigger",
        "Zombie_Item_Freezer_Trigger",
        "Zombie_Item_Jumper_Trigger",
        "Zombie_Item_Predator_Knife_Trigger",
        "Zombie_Item_Shockwave_Trigger",
        "Zombie_Item_Summoner_Trigger",
        "Zombie_Item_Tank_Disarmer",
        "Zombie_Item_Vortigaunt_Trigger"
    };
    private static readonly HashSet<string> ArtifactKnives = new(StringComparer.Ordinal)
    {
        "Zombie_Item_Alma_Knife", "Zombie_Item_Antlion_Knife", "Zombie_Item_Boss_Knife",
        "Zombie_Item_Freezer_Knife", "Zombie_Item_Jumper_Knife", "Zombie_Item_Predator_Knife",
        "Zombie_Item_Shockwave_Knife", "Zombie_Item_Summoner_Knife", "Zombie_Item_Tank_Knife",
        "Zombie_Item_Vortigaunt_Knife"
    };
    private readonly HashSet<uint> pickedKnives = [];
    private CHandle<CBaseEntity>? cachedRelay;
    private CHandle<CBaseEntity>? cachedPush;
    private CHandle<CBaseEntity>? cachedMeasure;
    private CHandle<CBaseEntity>? cachedStripper;
    private CHandle<CBaseEntity>? cachedBossSelector;
    private CHandle<CBaseEntity>? cachedBossAttack;
    private CHandle<CBaseEntity>? cachedBossLabel;
    private CHandle<CBaseEntity>? cachedPredatorModel;
    private CHandle<CBaseEntity>? predatorDrainTimer, predatorRechargeTimer;
    private int? counterValueOffset;
    private bool loaded;

    public override void Load(bool hotReload)
    {
        loaded = true;
        RegisterListener<Listeners.OnMapEnd>(() =>
        {
            cachedRelay = null;
            cachedPush = null;
            cachedMeasure = null;
            cachedStripper = null;
            cachedBossSelector = null;
            cachedBossAttack = null;
            cachedBossLabel = null;
            cachedPredatorModel = predatorDrainTimer = predatorRechargeTimer = null;
            pickedKnives.Clear();
        });
        RegisterEventHandler<EventRoundStart>((_, _) =>
        {
            pickedKnives.Clear();
            return HookResult.Continue;
        });
        RegisterOutput("weapon_knife", "OnPlayerPickup", (_, _, _, caller, _, _) =>
        {
            if (caller?.Entity?.Name is { } name && ArtifactKnives.Contains(name) && Server.MapName == Map)
                pickedKnives.Add(caller.EntityHandle.Raw);
            return HookResult.Continue;
        }, HookMode.Pre);
        RegisterOutput("trigger_multiple", "OnStartTouch", OnZombiePickupTouch, HookMode.Pre);
        RegisterOutput("trigger_once", "OnStartTouch", OnZombiePickupTouch, HookMode.Pre);
        RegisterOutput("logic_case", "OnCase15", OnBossAttackPressed, HookMode.Pre);
        RegisterOutput("math_counter", "OutValue", OnBossSelectionValue, HookMode.Pre);
        LoadAlmaFixes();
        LoadArtifactEffectFixes(hotReload);
        LoadSoldierAndTurretFixes();
        LoadHumanSuitFixes();
        LoadArtifactHuds(hotReload);
        LoadPortalAndDigFixes();
        LoadMapPresentationFixes(hotReload);
        LoadAmmoFix();
        if (TankEnabled)
            LoadTankArtifactFix();
        LoadStageFlowFixes();
        if (hotReload && Server.MapName == Map)
            EnableMapMigration();
        RegisterOutput("logic_compare", "OnEqualTo", OnPredatorCloakEnabled, HookMode.Pre);
        RegisterOutput("logic_compare", "OnLessThan", (_, _, _, caller, _, _) =>
        {
            if (caller?.Entity?.Name == PredatorSuicide && Server.MapName == Map)
            {
                // On armor break the activator can be the attacker.
                var wearer = ArtifactHudWearer(predatorHudKnife, "zombie_predator");
                if (wearer is not null)
                    StartPredatorExplosionHud(wearer);
                CHandle<CBaseEntity>? sound = null;
                if (FindEntity("point_soundevent", "Zombie_Item_Predator_SoundLaugh", ref sound)?.As<CSoundEventEntity>() is { } laugh)
                {
                    if (wearer is not null)
                        laugh.Source.Raw = wearer.EntityHandle.Raw;
                    else if (FindEntity("prop_dynamic", PredatorModel, ref cachedPredatorModel) is { AbsOrigin: { } origin })
                        laugh.Teleport(origin, null, null);
                }
            }
            return HookResult.Continue;
        }, HookMode.Pre);
        RegisterOutput("logic_case", "OnCase16", (_, _, activator, caller, _, _) =>
        {
            if (caller?.Entity?.Name != GameUi || activator?.Entity?.Name != Jumper || Server.MapName != Map)
                return HookResult.Continue;

            var wearer = new CHandle<CCSPlayerPawn>(activator.EntityHandle.Raw);
            var ui = new CHandle<CBaseEntity>(caller.EntityHandle.Raw);
            Server.NextFrame(() => TriggerPounce(wearer, ui));
            return HookResult.Continue;
        });
        RegisterOutput("logic_relay", "OnTrigger", (_, _, activator, caller, _, _) =>
        {
            if (caller?.Entity?.Name != Relay || activator?.Entity?.Name != Jumper || Server.MapName != Map)
                return HookResult.Continue;

            var pawn = new CCSPlayerPawn(activator.Handle);
            if (pawn is { IsValid: true, TeamNum: (byte)CsTeam.Terrorist, LifeState: 0, AbsOrigin: { } position } &&
                FindEntity("trigger_push", Push, ref cachedPush) is { } push)
            {
                // The original measure entity can leave this brush at its last position after pickup.
                FindEntity("logic_measure_movement", Measure, ref cachedMeasure)?.AcceptInput("Disable");
                push.Teleport(new Vector(position.X, position.Y, position.Z + PushHeight),
                    new QAngle(0, pawn.EyeAngles.Y, 0), null);
            }
            return HookResult.Continue;
        });
    }

    private readonly List<(string ClassName, string Output, EntityIO.EntityOutputHandler Callback, HookMode Mode)> outputHooks = [];

    private void RegisterOutput(string className, string output, EntityIO.EntityOutputHandler handler, HookMode mode = HookMode.Pre)
    {
        // The API tracks by delegate and its automatic cleanup defaults to Pre.
        EntityIO.EntityOutputHandler callback = (sender, name, activator, caller, value, delay) =>
            handler(sender, name, activator, caller, value, delay);
        HookEntityOutput(className, output, callback, mode);
        outputHooks.Add((className, output, callback, mode));
    }

    public override void Unload(bool hotReload)
    {
        loaded = false;
        UpdateHeldGates();
        RestoreMapMigration();
        EndTankRide();
        ClearStageTitle();
        foreach (var drop in airborneCanopies)
            RemoveSuspensionLines(drop.Lines);
        ResetAlmaCast();
        ResetArtifactHuds();
        foreach (var (className, output, callback, mode) in outputHooks)
            UnhookEntityOutput(className, output, callback, mode);
        outputHooks.Clear();
    }

    private HookResult OnPredatorCloakEnabled(CEntityIOOutput output, string outputName,
        CEntityInstance? activator, CEntityInstance? caller, CVariant value, float delay)
    {
        if (caller?.Entity?.Name != PredatorCloak || Server.MapName != Map)
            return HookResult.Continue;

        // Starting at zero disables recharge without another OnHitMin to end the cloak.
        if (CurrentPredatorEnergy() == 0)
            return HookResult.Handled;

        if (activator is not { IsValid: true, DesignerName: "player", Entity.Name: "zombie_predator" } ||
            FindEntity("prop_dynamic", PredatorModel, ref cachedPredatorModel) is not { } model ||
            FindEntity("logic_timer", "Zombie_Item_Predator_Cloack_On", ref predatorDrainTimer) is not { } drain ||
            FindEntity("logic_timer", "Zombie_Item_Predator_Ammo_Reload", ref predatorRechargeTimer) is not { } recharge)
            return HookResult.Continue;

        // Keep the map's immediate outputs but omit its unconditional Skin 0 at +16s across casts.
        caller.AddEntityIOEvent("SetCompareValue", activator, caller, "2");
        model.AddEntityIOEvent("SetMaterialGroup", activator, caller, "1");
        drain.AddEntityIOEvent("Enable", activator, caller);
        recharge.AddEntityIOEvent("Disable", activator, caller);
        return HookResult.Handled;
    }

    private HookResult OnZombiePickupTouch(CEntityIOOutput output, string outputName,
        CEntityInstance? activator, CEntityInstance? caller, CVariant value, float delay)
    {
        if (caller?.Entity?.Name is not { } triggerName ||
            !PickupTriggers.Contains(triggerName) || Server.MapName != Map ||
            activator is not { IsValid: true, DesignerName: "player" })
            return HookResult.Continue;

        var pawn = new CCSPlayerPawn(activator.Handle);
        if (pawn.TeamNum != (byte)CsTeam.Terrorist || pawn.LifeState != 0 ||
            pawn.WeaponServices is not { } weapons ||
            FindEntity("game_player_equip", "Global_Weapon_Strip", ref cachedStripper) is not { } stripper)
            return HookResult.Continue;

        // A queued strip can run after pickup and remove the knife and all of its children.
        if (!weapons.MyWeapons.Any(handle => pickedKnives.Contains(handle.Raw) ||
                handle.Value?.Entity?.Name is { } name && ArtifactKnives.Contains(name)))
            stripper.AcceptInput("TriggerForActivatedPlayer", pawn, caller);

        return HookResult.Handled;
    }

    private HookResult OnBossAttackPressed(CEntityIOOutput output, string outputName,
        CEntityInstance? activator, CEntityInstance? caller, CVariant value, float delay)
    {
        if (caller?.Entity?.Name != BossUi || activator?.Entity?.Name != "zombie_boss" ||
            activator is not { IsValid: true, DesignerName: "player" } || Server.MapName != Map)
            return HookResult.Continue;

        var player = new CHandle<CCSPlayerPawn>(activator.EntityHandle.Raw);
        Server.NextFrame(() =>
        {
            if (!loaded || Server.MapName != Map ||
                player.Value is not { IsValid: true, LifeState: 0, TeamNum: (byte)CsTeam.Terrorist } boss ||
                boss.Entity?.Name != "zombie_boss" ||
                FindEntity("math_counter", BossSelector, ref cachedBossSelector) is not { } selector ||
                new CMathCounter(selector.Handle).Disabled)
                return;

            // The map renames its attack case while an attack is on cooldown.
            var attack = FindEntity("logic_case", BossAttack, ref cachedBossAttack);
            if (attack is not null && ReadBossSelection(selector) is { } selection)
                attack.AcceptInput("InValue", boss, selector, selection);
        });
        return HookResult.Handled;
    }

    private HookResult OnBossSelectionValue(CEntityIOOutput output, string outputName,
        CEntityInstance? activator, CEntityInstance? caller, CVariant value, float delay)
    {
        if (caller?.Entity?.Name != BossSelector || Server.MapName != Map ||
            ReadBossSelection(caller) is not { } selection ||
            FindEntity("logic_case", BossAttack + "_Text", ref cachedBossLabel) is not { } label)
            return HookResult.Continue;

        label.AcceptInput("InValue", activator, caller, selection);
        return HookResult.Handled;
    }

    private string? ReadBossSelection(CEntityInstance counter) =>
        ReadArtifactCounter(counter)?.ToString(CultureInfo.InvariantCulture);

    private int? ReadArtifactCounter(CEntityInstance counter, int maximum = 16)
    {
        // CEntityOutputTemplate<float> stores the counter's value after its CEntityIOOutput base.
        // The entity-output hook's variant is unreliable for this float output on the live build.
        if (counterValueOffset is null)
        {
            counterValueOffset = -1;
            try
            {
                int output = Schema.GetSchemaOffset("CMathCounter", "m_OutValue");
                int getValue = Schema.GetSchemaOffset("CMathCounter", "m_OnGetValue");
                int outputSize = Schema.GetClassSize("CEntityIOOutput");
                if (output > 0 && outputSize > 0 && getValue - output == ((outputSize + sizeof(float) + 7) & ~7))
                    counterValueOffset = output + outputSize;
            }
            catch (NativeException exception)
            {
                Console.WriteLine($"[ZeLmsFix] Could not read the artifact counter schema: {exception.Message}");
            }
        }

        if (counterValueOffset is not int offset || offset < 0)
            return null;
        float selection = BitConverter.Int32BitsToSingle(Marshal.ReadInt32(counter.Handle, offset));
        if (!(selection >= 0 && selection <= maximum) || selection != MathF.Truncate(selection))
            return null;
        return (int)selection;
    }

    private void TriggerPounce(CHandle<CCSPlayerPawn> wearer, CHandle<CBaseEntity> ui)
    {
        if (!loaded || Server.MapName != Map ||
            wearer.Value is not { IsValid: true, TeamNum: (byte)CsTeam.Terrorist, LifeState: 0, Health: > 0 } pawn ||
            pawn.Entity?.Name != Jumper || ui.Value is not { IsValid: true } gameUi ||
            gameUi.Entity?.Name != GameUi)
            return;

        // Keep the map's animation, push and cooldown on its original relay.
        FindEntity("logic_relay", Relay, ref cachedRelay)?.AcceptInput("Trigger", pawn, gameUi);
    }

    private static CBaseEntity? FindEntity(string designerName, string targetName, ref CHandle<CBaseEntity>? cache)
    {
        if (cache?.Value is { IsValid: true } existing && existing.Entity?.Name == targetName)
            return existing;
        var entity = Utilities.FindAllEntitiesByDesignerName<CBaseEntity>(designerName)
            .FirstOrDefault(candidate => candidate.IsValid && candidate.Entity?.Name == targetName);
        cache = entity is null ? null : new(entity.EntityHandle.Raw);
        return entity;
    }
}
