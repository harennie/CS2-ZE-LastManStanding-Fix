using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Timers;
using CounterStrikeSharp.API.Modules.Utils;

namespace ZeLmsFix;

public sealed partial class ZeLmsFixPlugin
{
    private const string StageTitleEffect = "particles/overlays/stages/stagename.vpcf";
    private const string CoreTitleEffect = "particles/overlays/core/core.vpcf";
    private const string BlueTitleEffect = "particles/overlays/core/core2.vpcf";
    private const string ModeTitleEffect = "particles/overlays/sextreme/sextreme.vpcf";
    private const string FinishTitleEffect = "particles/overlays/stage_complete/stagecomplete.vpcf";
    private const string Objective = "Global_GameText_Objective";
    private const string ObjectiveCase = "gametext_objective_case";
    private const string EndHint = "stage_5_end_hint";
    private const string CrateModel = "Item_Item_Crate_Model_2";
    private const string CrateChute = "Item_Item_Crate_Model_1";
    private const string InnerCoreText = "前进并跳入内核";
    private static readonly string[] CoreParticles =
    [
        "particles/lms_particles_new/custom_particle_048.vpcf",
        "particles/lms_particles_new/custom_particle_049.vpcf"
    ];
    private const string SelectionBlast = "spawn_explosion_nuke_particle_nolight";
    private const string BlueBlast = "spawn_explosion_nuke_particle";
    private const string MissingChuteModel = "models/props_survival/parachute/chute.vmdl";
    private const string CanopyModel = "models/cs_italy/props/umbrella/umbrella_cloth_open_01a.vmdl";

    // shortcut: 050 draws its own smoke and trails alongside 052. Use 070/073 until the map has a flare-free parent.
    private static readonly string[] SelectionParticles =
    [
        "particles/lms_particles_new/custom_particle_009.vpcf",
        "particles/lms_particles_new/custom_particle_010.vpcf",
        "particles/lms_particles_new/custom_particle_051_nolight.vpcf",
        "particles/lms_particles_new/custom_particle_053.vpcf",
        "particles/lms_particles_new/custom_particle_070.vpcf",
        "particles/lms_particles_new/custom_particle_073.vpcf"
    ];

    private static readonly string[] ObjectiveText =
    [
        "启动核心发电机", "启动发电机", "启动核弹", "前往核心发电机", "击败首领", "前往刀片工厂",
        "前往基因实验室", "前往能源室", "东侧增援抵达", "南侧增援抵达", "西侧增援抵达",
        "同步东侧发电机", "同步北侧发电机", "同步南侧发电机", "同步西侧发电机", "前往武器库"
    ];

    private CHandle<CEnvHudHint>? objectiveHint;
    private bool generatorObjectivesClosed;
    private enum TitleKind { Stage, Core, Mode, Finish }
    private readonly Dictionary<TitleKind, CHandle<CParticleSystem>> titles = [];
    private CHandle<CEnvHudHint>? stageFiveHint;
    private CHandle<CBaseEntity>? chargeZone;
    private CHandle<CBaseEntity>? chargeHint;
    private bool innerCoreHintShown;
    private string? activeCoreBlast;
    private readonly List<(CHandle<CBaseEntity> Crate, CHandle<CBaseModelEntity> Canopy, CHandle<CBeam>?[] Lines)> airborneCanopies = [];

    private void LoadMapPresentationFixes(bool hotReload)
    {
        LoadCoreShellCollisionFix();
        LoadCountdownTitles();
        if (hotReload && Server.MapName == Map)
            Server.NextFrame(() =>
            {
                CHandle<CBaseEntity>? relay = null, counter = null;
                if (loaded && Server.MapName == Map &&
                    FindEntity("logic_relay", "stage_5_core_destroyed", ref relay) is { UniqueHammerID: "439" } &&
                    FindEntity("math_counter", "stage_5_core_counter", ref counter) == null)
                    EndGeneratorObjectives();
            });
        RegisterListener<Listeners.OnServerPrecacheResources>(manifest =>
        {
            if (Server.MapName == Map)
            {
                manifest.AddResource(CanopyModel);
                manifest.AddResource(StageTitleEffect);
                manifest.AddResource(CoreTitleEffect);
                manifest.AddResource(BlueTitleEffect);
                manifest.AddResource(ModeTitleEffect);
                manifest.AddResource(FinishTitleEffect);
                foreach (string effect in CoreParticles)
                    manifest.AddResource(effect);
                foreach (string effect in SelectionParticles)
                    manifest.AddResource(effect);
            }
        });
        RegisterEventHandler<EventRoundStart>((_, _) =>
        {
            innerCoreHintShown = false;
            generatorObjectivesClosed = false;
            activeCoreBlast = null;
            if (Server.MapName == Map)
                Server.NextFrame(() =>
                {
                    if (!HasObjectiveOverlay) EnsureMapHint(Objective, ref objectiveHint);
                });
            return HookResult.Continue;
        });
        RegisterListener<Listeners.OnMapEnd>(() =>
        {
            objectiveHint = null;
            generatorObjectivesClosed = false;
            titles.Clear();
            stageFiveHint = null;
            chargeZone = null;
            chargeHint = null;
            activeCoreBlast = null;
            airborneCanopies.Clear();
        });
        RegisterOutput("math_counter", "OutValue", (_, _, _, caller, _, _) =>
        {
            // Match the map's Enable pulse. Sync buttons can subtract again while the brush is active.
            if (caller?.Entity?.Name == "stage_5_core_counter" && Server.MapName == Map &&
                FindEntity("trigger_multiple", "corecountdowntrigger", ref chargeZone)?.As<CBaseTrigger>().Disabled == true)
                Server.NextFrame(ShowLowerCoreCharge);
            return HookResult.Continue;
        });
        CHandle<CBaseEntity>? objectiveSelector = null;
        RegisterOutput("logic_relay", "OnTrigger", (_, _, activator, caller, _, _) =>
        {
            if (Server.MapName != Map || caller is not { IsValid: true })
                return HookResult.Continue;

            switch (caller.Entity?.Name)
            {
                case "Stage_Start_Stage_5":
                    Server.NextFrame(() => EnsureMapHint(EndHint, ref stageFiveHint));
                    break;
                case "stage_5_core_destroyed":
                    DimCoreBlast(true);
                    if (caller.As<CBaseEntity>().UniqueHammerID == "439")
                        EndGeneratorObjectives();
                    break;
                case "stage_2_main_room_push_logic":
                    AimStageTwoWind();
                    break;
                default:
                    string? support = caller.Entity?.Name switch
                    {
                        "stage_5_lower_door_relay_reinforcements_1" when caller.As<CBaseEntity>().UniqueHammerID == "918" => "reinforcementswest",
                        "stage_5_lower_door_relay_reinforcements_5" when caller.As<CBaseEntity>().UniqueHammerID == "929" => "reinforcementseast",
                        "stage_5_lower_door_relay_reinforcements_7" when caller.As<CBaseEntity>().UniqueHammerID == "940" => "reinforcementssouth",
                        _ => null
                    };
                    // The one-shot relay is removed before its queued FireUser1 can select a title.
                    if (support != null &&
                        FindEntity("logic_case", ObjectiveCase, ref objectiveSelector) is { UniqueHammerID: "13238" } selector)
                        selector.AcceptInput("InValue", activator, selector, support);
                    break;
            }
            return HookResult.Continue;
        }, HookMode.Pre);
        RegisterOutput("prop_dynamic", "OnUser1", (_, _, _, caller, _, _) =>
        {
            // Fire plays once. Its fallback Fly uses the idle loop mode, not the spawn mode.
            if (caller?.Entity?.Name == "Zombie_Item_Freezer_Model" && Server.MapName == Map)
                caller.As<CDynamicProp>().IdleAnimLoopMode = AnimLoopMode_t.ANIM_LOOP_MODE_LOOPING;
            return HookResult.Continue;
        });
        RegisterOutput("func_button", "OnUser1", (_, _, _, caller, _, _) =>
        {
            if (caller?.Entity?.Name != "Weapon_ZeroGravity_UI" || Server.MapName != Map)
                return HookResult.Continue;

            // Particle 116 emits along local +Y. The gun's trigger lies along local +X.
            foreach (var jet in Utilities.FindAllEntitiesByDesignerName<CParticleSystem>("info_particle_system"))
                if (jet.IsValid && jet.Entity?.Name == "Weapon_ZeroGravity_Particle" &&
                    jet.CBodyComponent?.SceneNode?.PParent?.AbsRotation is { } gun)
                    jet.Teleport(null, new QAngle(0, gun.Y - 90, -gun.X), null);
            return HookResult.Continue;
        });
        RegisterOutput("trigger_once", "OnStartTouch", (_, _, _, caller, _, _) =>
        {
            if (caller?.Entity?.Name == "stage_5_nuke_inmuzer1" && Server.MapName == Map)
                DimCoreBlast(false);
            return HookResult.Continue;
        }, HookMode.Pre);
        RegisterOutput("point_soundevent", "OnUser1", (_, _, activator, caller, _, _) =>
        {
            if (caller?.Entity?.Name != "Global_Sound_Core_Broken" || Server.MapName != Map)
                return HookResult.Continue;

            // Hammer 4026 also queues a separate fade_nuke 2.5 s after the final hit.
            caller.AddEntityIOEvent("StartSound", activator, caller);
            foreach (var shake in Utilities.FindAllEntitiesByDesignerName<CBaseEntity>("env_shake"))
            {
                if (shake.Entity?.Name == "Global_LittleShake")
                    shake.AddEntityIOEvent("StartShake", activator, caller);
                else if (shake.Entity?.Name == "Global_Big_Shake")
                    shake.AddEntityIOEvent("StartShake", activator, caller, delay: 2.5f);
            }
            return HookResult.Handled;
        }, HookMode.Pre);
        RegisterOutput("info_particle_system", "OnUser1", (_, _, activator, caller, _, _) =>
        {
            if (caller?.Entity?.Name is not { } name || Server.MapName != Map)
                return HookResult.Continue;

            if (name == SelectionBlast && activeCoreBlast == SelectionBlast)
            {
                // Skip Start on 13853 before 050 can emit 052 and 008/011. Keep its sound and shakes.
                CHandle<CBaseEntity>? sound = null;
                FindEntity("point_soundevent", "Global_Sound_Nuke", ref sound)?.AddEntityIOEvent("FireUser1", activator, caller);
                if (caller.As<CParticleSystem>().AbsOrigin is { } origin)
                    PlaySelectionParticles(origin);
                return HookResult.Handled;
            }

            bool redPulse = name == "stage_5_core_light_2_end_bad";
            bool pulse = redPulse || name is "stage_5_core_light" or "stage_5_core_light_2";
            if (!pulse && name != BlueBlast)
                return HookResult.Continue;

            var blast = caller.As<CParticleSystem>();
            // 009 remaps birth alpha from 1 to 0 over 8 seconds.
            // shortcut: the other children have independent curves, use authored particles for exact scaling.
            float fraction = redPulse ? 0.60f : pulse ? 0.60f : 0.35f;
            float start = pulse || name == activeCoreBlast ? 8f * (1f - fraction) : 0f;
            if (blast.PreSimTime != start)
            {
                blast.PreSimTime = start;
                Utilities.SetStateChanged(blast, "CParticleSystem", "m_flPreSimTime");
            }
            // The red ending has its own 3 s Stop/Start cycle.
            if (start > 0 && !redPulse)
            {
                // Blue pulses start 0.1 s late. Clear lingering sprites before the next pulse at 2.5 s.
                float delay = pulse ? 0.1f : 0f;
                blast.AddEntityIOEvent("Stop", blast, blast, delay: delay + 1.6f);
                blast.AddEntityIOEvent("DestroyImmediately", blast, blast, delay: delay + 2.1f);
            }
            return HookResult.Continue;
        }, HookMode.Pre);

        // Keep the screen-space particle networked even when the world origin is outside the PVS.
        RegisterListener<Listeners.CheckTransmit>(clients =>
        {
            foreach (var handle in titles.Values)
                if (handle.Value is { IsValid: true } particle)
                    foreach (var (info, player) in clients)
                        if (player is { IsValid: true, IsBot: false, IsHLTV: false })
                            info.TransmitEntities.Add(particle);
        });

        static void StopNativeCoreTitles()
        {
            foreach (var glow in Utilities.FindAllEntitiesByDesignerName<CEnvParticleGlow>("env_particle_glow"))
                if (glow.IsValid && glow.Entity?.Name is "gametext_core" or "gametext_core2" or "gametext_core_getout")
                    glow.AcceptInput("DestroyImmediately");
        }

        bool PrepareTitle(TitleKind kind, int sequence, bool warmupRelay = false)
        {
            var (name, effect, target) = kind switch
            {
                TitleKind.Mode => ("gametext_sextreme", ModeTitleEffect, "zelms_mode_title"),
                TitleKind.Finish => ("gametext_stagecomplete", FinishTitleEffect, "zelms_finish_title"),
                TitleKind.Core when sequence == 4 => ("gametext_core2", BlueTitleEffect, "zelms_core_title"),
                TitleKind.Core when sequence == 6 => ("gametext_core_getout", CoreTitleEffect, "zelms_core_title"),
                TitleKind.Core => ("gametext_core", CoreTitleEffect, "zelms_core_title"),
                _ => ("gametext_stagename", StageTitleEffect, "zelms_stage_title")
            };
            CHandle<CBaseEntity>? source = null;
            var original = FindEntity("env_particle_glow", name, ref source)?.As<CEnvParticleGlow>();
            if (original != null && original.EffectName != effect)
                return false;
            // The rescue branch removes the tower emitter. Ignore late tower messages
            // without cancelling the separate evacuation title.
            if (kind == TitleKind.Core && original == null && sequence is 0 or 3 or 5)
                return true;
            if (kind == TitleKind.Mode)
            {
                if (original == null)
                    return false;
                sequence = original.AlphaScale == 1 ? 1 : 0;
            }

            if (kind == TitleKind.Core && clockBound && sequence is 1 or 2 or 4)
            {
                ClearStageTitle(kind);
                StopNativeCoreTitles();
                SetChoiceTitle(sequence);
                return true;
            }

            var particle = CreateParticle(target, effect, "env_particle_glow");
            if (particle == null)
                return false;
            particle.Teleport(new Vector(), new QAngle(0, 0, 0), null);
            particle.AcceptInput("SetAlphaScale", value: sequence.ToString());
            ClearStageTitle(kind);
            if (kind == TitleKind.Core)
            {
                SetChoiceTitle();
                StopNativeCoreTitles();
            }
            else if (original is { Active: true })
                original.AcceptInput("DestroyImmediately");
            // These relays also send Start directly, independently of the case output.
            if (warmupRelay || kind is TitleKind.Mode or TitleKind.Finish)
                original?.AcceptInput("Kill");
            var handle = titles[kind] = new CHandle<CParticleSystem>(particle.EntityHandle.Raw);
            float startDelay = warmupRelay ? 1f : 0.35f;
            AddTimer(startDelay, () =>
            {
                if (loaded && titles.GetValueOrDefault(kind) == handle && handle.Value is { IsValid: true } current)
                    current.AcceptInput("Start");
            }, TimerFlags.STOP_ON_MAPCHANGE);
            // The client draws this one-shot overlay after the emitter is removed.
            // Allow several snapshots to carry Start and the chosen frame first.
            AddTimer(startDelay + 0.55f, () =>
            {
                if (titles.GetValueOrDefault(kind) == handle)
                    ClearStageTitle(kind);
            }, TimerFlags.STOP_ON_MAPCHANGE);
            return true;
        }

        RegisterOutput("logic_relay", "OnTrigger", (_, _, _, caller, _, _) =>
        {
            if (Server.MapName != Map)
                return HookResult.Continue;
            if (caller?.Entity?.Name == "preload_stage0")
                PrepareTitle(TitleKind.Stage, 0, warmupRelay: true);
            else if (caller?.Entity?.Name == "EXTREME_PP_SPAWN")
                PrepareTitle(TitleKind.Mode, 0);
            return HookResult.Continue;
        });

        for (int i = 1; i <= 7; i++)
        {
            int sequence = i switch { 6 => 0, 7 => 6, _ => i };
            int frame = i - 1;
            RegisterOutput("logic_case", $"OnCase{i:00}", (_, _, _, caller, _, _) =>
            {
                if (Server.MapName != Map || caller is not { IsValid: true })
                    return HookResult.Continue;
                if (caller.Entity?.Name == "gametext_stagename_case")
                    return PrepareTitle(TitleKind.Stage, sequence) ? HookResult.Handled : HookResult.Continue;
                if (frame == 0 && caller.Entity?.Name == "gametext_stagecomplete_case" &&
                    caller.As<CBaseEntity>().UniqueHammerID == "13949")
                    return PrepareTitle(TitleKind.Finish, 0) ? HookResult.Handled : HookResult.Continue;
                if (caller.Entity?.Name == "gametext_core_case" && caller.As<CBaseEntity>().UniqueHammerID == "13447")
                {
                    if (PrepareTitle(TitleKind.Core, frame))
                        return HookResult.Handled;
                    ClearStageTitle(TitleKind.Core);
                }
                return HookResult.Continue;
            });
        }
        for (int i = 0; i < ObjectiveText.Length; i++)
        {
            string message = ObjectiveText[i];
            int frame = i;
            RegisterOutput("logic_case", $"OnCase{i + 1:00}", (_, _, _, caller, _, _) =>
            {
                if (Server.MapName == Map && caller?.Entity?.Name == ObjectiveCase)
                {
                    bool authoredObjective = caller.As<CBaseEntity>().UniqueHammerID == "13238";
                    if (authoredObjective && generatorObjectivesClosed && IsGeneratorObjective(frame))
                        return HookResult.Handled;
                    if (authoredObjective && HasObjectiveOverlay)
                    {
                        // Stage 5 replaces its buttons after a round restart. Refresh stale handles on the first sync.
                        if (IsGeneratorObjective(frame) && generatorButtons.All(button => button?.Value is not { IsValid: true }))
                            BindGeneratorButtons();
                        queuedObjectiveFrame = frame;
                        objectiveQueuedAt = Server.TickCount;
                    }
                    else if (!HasObjectiveOverlay)
                        ChangeHint(objectiveHint, message);
                }
                return HookResult.Continue;
            }, HookMode.Pre);
        }

        RegisterOutput("env_hudhint", "OnUser1", (_, _, _, caller, _, _) =>
        {
            if (Server.MapName == Map && !HasObjectiveOverlay && caller?.EntityHandle.Raw == objectiveHint?.Raw)
                ShowCurrentHint(objectiveHint);
            return HookResult.Continue;
        }, HookMode.Pre);
        RegisterOutput("env_hudhint", "OnUser4", (_, _, _, caller, _, _) =>
        {
            if (Server.MapName == Map && !HasObjectiveOverlay && caller?.EntityHandle.Raw == objectiveHint?.Raw)
                ChangeHint(objectiveHint, "");
            return HookResult.Continue;
        }, HookMode.Pre);

        HookEndHint("func_door_rotating", "OnOpen", "stage_x_bridge_to_core_2", "登上核心塔");
        HookEndHint("logic_relay", "OnTrigger", "stage_5_top_relay_core_working", "守住阵地");
        HookEndHint("filter_activator_team", "OnUser1", "stage_5_core_column_end_button_blue", "向下前往核心");
        HookEndHint("filter_activator_team", "OnPass", "stage_5_core_column_end_button_red", "守住阵地，活下来");
        HookEndHint("filter_activator_team", "OnPass", "stage_5_button_filter", "");

        RegisterOutput("trigger_multiple", "OnStartTouch", (_, _, activator, caller, _, _) =>
        {
            if (Server.MapName != Map)
                return HookResult.Continue;

            if (caller?.Entity?.Name == "corecountdowntrigger" && MergeJuggerCharge(activator))
                return HookResult.Handled;

            if (caller?.Entity?.Name == "stage_5_core_end_button" && !innerCoreHintShown)
            {
                innerCoreHintShown = true;
                ReplaceCoreParticles();
                var handle = stageFiveHint;
                ChangeHint(handle, InnerCoreText);
                AddTimer(10f, () =>
                {
                    if (loaded && Server.MapName == Map && handle?.Value is { IsValid: true, Message: InnerCoreText })
                        ChangeHint(handle, "");
                }, TimerFlags.STOP_ON_MAPCHANGE);
            }
            else if (caller?.Entity?.Name == "stage_5_helper" &&
                     stageFiveHint?.Value is { IsValid: true } hint &&
                     activator is { IsValid: true, DesignerName: "player" } && !string.IsNullOrWhiteSpace(hint.Message))
                hint.AcceptInput("ShowHudHint", activator, hint);
            return HookResult.Continue;
        }, HookMode.Pre);

        foreach (string output in new[] { "OnUser2", "OnUser3" })
        {
            RegisterOutput("env_hudhint", output, (_, _, _, caller, _, _) =>
            {
                if (Server.MapName == Map && caller?.EntityHandle.Raw == stageFiveHint?.Raw)
                    ShowCurrentHint(stageFiveHint);
                return HookResult.Continue;
            }, HookMode.Pre);
        }

        RegisterListener<Listeners.OnEntitySpawned>(entity =>
        {
            if (Server.MapName != Map || entity.DesignerName != "prop_dynamic" ||
                !MatchesSpawnedName(entity.Entity?.Name, CrateModel))
                return;

            var crate = new CHandle<CBaseEntity>(entity.EntityHandle.Raw);
            Server.NextFrame(() => RestoreCrateCanopy(crate));
        });
        RegisterListener<Listeners.OnTick>(FollowAirborneCrates);
        if (Server.MapName == Map)
        {
            foreach (var crate in Utilities.FindAllEntitiesByDesignerName<CBaseModelEntity>("prop_dynamic"))
                if (crate.IsValid && MatchesSpawnedName(crate.Entity?.Name, CrateModel))
                    RestoreCrateCanopy(new CHandle<CBaseEntity>(crate.EntityHandle.Raw), existingOnly: true);
        }
    }

    private void ShowLowerCoreCharge()
    {
        if (!loaded || Server.MapName != Map || chargeZone?.Value is not { IsValid: true, AbsOrigin: { } center } zone ||
            FindEntity("env_hudhint", "stage_5_core_hint", ref chargeHint) is not { } hint)
            return;

        // Extend Hammer 1575 down to the lower floor, using the percentage set by corehudhintcase.
        var brush = zone.As<CBaseTrigger>();
        var min = brush.Collision.Mins;
        var max = brush.Collision.Maxs;
        foreach (var player in Utilities.GetPlayers())
        {
            if (player.PawnIsAlive && player.PlayerPawn.Value is { IsValid: true, AbsOrigin: { } p } pawn &&
                p.Z >= 8192 && p.Z < center.Z + min.Z &&
                p.X >= center.X + min.X && p.X <= center.X + max.X &&
                p.Y >= center.Y + min.Y && p.Y <= center.Y + max.Y &&
                !brush.TouchingEntities.Any(h => h.Raw == pawn.EntityHandle.Raw) && !MergeJuggerCharge(pawn))
                hint.AcceptInput("ShowHudHint", pawn, zone);
        }
    }

    private void DimCoreBlast(bool selection)
    {
        activeCoreBlast = selection ? SelectionBlast : BlueBlast;
        AddTimer(0.5f, () => activeCoreBlast = null, TimerFlags.STOP_ON_MAPCHANGE);
        string secondary = selection ? "Global_Fade_White_From" : "checkpoint_fade";
        foreach (var fade in Utilities.FindAllEntitiesByDesignerName<CEnvFade>("env_fade"))
        {
            if (!fade.IsValid || fade.Entity?.Name is not { } name || (name != "fade_nuke" && name != secondary))
                continue;
            var handle = new CHandle<CEnvFade>(fade.EntityHandle.Raw);
            var color = fade.FadeColor;
            float duration = fade.Duration, hold = fade.HoldDuration;
            var (alpha, seconds) = selection
                ? (name == "Global_Fade_White_From" ? (102, 0.8f) : (128, 3f))
                : (24, 0.35f);
            fade.FadeColor = System.Drawing.Color.FromArgb(alpha, color);
            fade.Duration = seconds;
            // The chosen player reaches the teleport about 1.65 s after the two fades start.
            if (selection && name == "fade_nuke")
                fade.HoldDuration = 1.8f;
            AddTimer(0.5f, () =>
            {
                if (handle.Value is not { IsValid: true } current)
                    return;
                current.FadeColor = color;
                current.Duration = duration;
                current.HoldDuration = hold;
            }, TimerFlags.STOP_ON_MAPCHANGE);
        }
    }

    private void ClearStageTitle()
    {
        ClearCountdownTitles();
        foreach (var kind in titles.Keys.ToArray())
            ClearStageTitle(kind);
    }

    private void ClearStageTitle(TitleKind kind)
    {
        if (titles.Remove(kind, out var handle) && handle.Value is { IsValid: true } particle)
        {
            particle.AcceptInput("DestroyImmediately");
            particle.AcceptInput("Kill");
        }
    }

    private static CParticleSystem? CreateParticle(string name, string effect, string classname = "info_particle_system")
    {
        if (Utilities.CreateEntityByName<CParticleSystem>(classname) is not { IsValid: true } particle)
            return null;
        using var keys = new CEntityKeyValues();
        keys.SetString("targetname", name);
        keys.SetString("effect_name", effect);
        if (classname == "env_particle_glow")
            keys.SetString("start_active", "0");
        particle.DispatchSpawn(keys);
        if (!particle.IsValid)
            return null;
        if (particle.EffectIndex.Value != 0 && (classname != "env_particle_glow" || particle.EffectName == effect))
            return particle;
        particle.AcceptInput("Kill");
        return null;
    }

    private static void AimStageTwoWind()
    {
        // Use the original LMS emitter angles until the escape template reverses the push.
        bool reverse = Utilities.FindAllEntitiesByDesignerName<CTriggerPush>("trigger_push")
            .Any(push => push.IsValid && MatchesSpawnedName(push.Entity?.Name, "stage_2_main_room_push2"));
        foreach (var wind in Utilities.FindAllEntitiesByDesignerName<CParticleSystem>("info_particle_system"))
        {
            if (!wind.IsValid || wind.Entity?.Name != "stage_2_push_particle_1")
                continue;
            if (wind.UniqueHammerID == "1344")
                wind.Teleport(null, new QAngle(0, reverse ? 315 : 120, 0), null);
            else if (wind.UniqueHammerID == "1598")
                wind.Teleport(null, new QAngle(0, reverse ? 45 : 230, 0), null);
        }
    }

    private static void ReplaceCoreParticles()
    {
        const string name = "fixed_core_particle";
        CHandle<CBaseEntity>? source = null;
        if (FindEntity("info_particle_system", name, ref source) is not { AbsOrigin: { } origin } old ||
            old.As<CParticleSystem>().EffectName != "particles/lms_particles_new/custom_particle_047.vpcf")
            return;

        // Keep the base twice as dense as either upper layer, without 047's dynamic light.
        foreach (var (height, pairs) in new[] { (0, 8), (300, 4), (600, 4) })
        {
            var position = new Vector(origin.X, origin.Y, origin.Z + height);
            for (int i = 0; i < pairs; i++)
                foreach (string effect in CoreParticles)
                    CreateParticle(name, effect)?.Teleport(position, null, null);
        }
        old.AcceptInput("Kill");
    }

    private static void PlaySelectionParticles(Vector origin)
    {
        foreach (string effect in SelectionParticles)
        {
            if (CreateParticle("zelms_selection_fx", effect) is not { } particle)
                continue;
            particle.Teleport(origin, null, null);
            particle.AcceptInput("Start");
            // Relay 439 starts at +0.1 s, stops at +5 s and clears at +10 s.
            particle.AddEntityIOEvent("Stop", particle, particle, delay: 4.9f);
            particle.AddEntityIOEvent("DestroyImmediately", particle, particle, delay: 9.9f);
            particle.AddEntityIOEvent("Kill", particle, particle, delay: 10f);
        }
    }

    private static bool IsGeneratorObjective(int frame) => frame is >= 11 and <= 14;

    private void EndGeneratorObjectives()
    {
        if (generatorObjectivesClosed) return;
        generatorObjectivesClosed = true;
        nextClockTick = 0;
        ClearGeneratorObjective();

        // A Start may already be queued by the map's 0.02-second objective delay.
        AddTimer(0.06f, ClearGeneratorObjective, TimerFlags.STOP_ON_MAPCHANGE);
    }

    private void ClearGeneratorObjective()
    {
        if (!loaded || Server.MapName != Map || !generatorObjectivesClosed)
            return;

        CHandle<CBaseEntity>? source = null;
        if (FindEntity("env_particle_glow", "gametext_objectives", ref source)?
                .As<CEnvParticleGlow>() is { UniqueHammerID: "13241" } glow &&
            IsGeneratorObjective((int)glow.AlphaScale))
        {
            glow.AcceptInput("DestroyImmediately");
            glow.AcceptInput("Stop");
        }

        if (objectiveHint?.Value is { IsValid: true } hint &&
            IsGeneratorObjective(Array.IndexOf(ObjectiveText, hint.Message)))
        {
            hint.Message = "";
            SendHint(hint, "HideHudHint");
        }
    }

    private void HookEndHint(string classname, string output, string source, string text)
    {
        RegisterOutput(classname, output, (_, _, _, caller, _, _) =>
        {
            if (Server.MapName == Map && caller?.Entity?.Name == source)
                ChangeHint(stageFiveHint, text);
            return HookResult.Continue;
        }, HookMode.Pre);
    }

    private void EnsureMapHint(string name, ref CHandle<CEnvHudHint>? handle)
    {
        if (!loaded || Server.MapName != Map ||
            Utilities.FindAllEntitiesByDesignerName<CEnvHudHint>("env_hudhint")
                .Any(e => e.IsValid && e.Entity?.Name == name) ||
            Utilities.CreateEntityByName<CEnvHudHint>("env_hudhint") is not { IsValid: true } hint)
            return;

        using var keys = new CEntityKeyValues();
        keys.SetString("targetname", name);
        keys.SetString("message", "");
        hint.DispatchSpawn(keys);
        if (hint.IsValid)
            handle = new(hint.EntityHandle.Raw);
    }

    private void ChangeHint(CHandle<CEnvHudHint>? handle, string message)
    {
        Server.NextFrame(() =>
        {
            if (!loaded || Server.MapName != Map || handle?.Value is not { IsValid: true } hint)
                return;

            hint.Message = message;
            if (message.Length > 0)
                ShowCurrentHint(handle);
            else
                SendHint(hint, "HideHudHint");
        });
    }

    private static void ShowCurrentHint(CHandle<CEnvHudHint>? handle)
    {
        if (handle?.Value is { IsValid: true } hint && !string.IsNullOrWhiteSpace(hint.Message))
            SendHint(hint, "ShowHudHint");
    }

    private static void SendHint(CEnvHudHint hint, string input)
    {
        foreach (var player in Utilities.GetPlayers())
        {
            if (player is { PawnIsAlive: true, TeamNum: (byte)CsTeam.CounterTerrorist } &&
                player.PlayerPawn.Value is { IsValid: true } pawn)
                hint.AcceptInput(input, pawn, hint);
        }
    }

    private void RestoreCrateCanopy(CHandle<CBaseEntity> handle, bool existingOnly = false)
    {
        if (!loaded || Server.MapName != Map || handle.Value is not { IsValid: true, AbsOrigin: { } origin } crate ||
            crate.Entity?.Name is not { } crateName || !MatchesSpawnedName(crateName, CrateModel))
            return;

        string name = CrateChute + crateName[CrateModel.Length..];
        var canopy = Utilities.FindAllEntitiesByDesignerName<CBaseModelEntity>("prop_dynamic")
            .FirstOrDefault(e => e.IsValid && e.Entity?.Name == name);
        if (canopy is not null)
        {
            var model = canopy.CBodyComponent?.SceneNode?.GetSkeletonInstance()?.ModelState.ModelName;
            if (model != CanopyModel)
            {
                if (existingOnly || !string.IsNullOrEmpty(model) && model != MissingChuteModel && model != "models/error.vmdl")
                    return;
                canopy.SetModel(CanopyModel);
            }
        }
        else
        {
            if (existingOnly)
                return;
            canopy = Utilities.CreateEntityByName<CBaseModelEntity>("prop_dynamic");
            if (canopy is not { IsValid: true })
                return;
            using var keys = new CEntityKeyValues();
            keys.SetString("targetname", name);
            keys.SetString("model", CanopyModel);
            keys.SetString("solid", "0");
            canopy.DispatchSpawn(keys);
        }

        if (canopy.IsValid)
        {
            // The compiled model's pole extends along local +Y, so roll it onto world +Z.
            if (canopy.CBodyComponent?.SceneNode?.PParent?.Owner is { IsValid: true })
                canopy.AcceptInput("ClearParent");
            var anchor = CrateCanopyAnchor(crate, origin);
            canopy.Teleport(anchor, new QAngle(0, 0, 90), null);
            canopy.AcceptInput("SetScale", value: "1.35");
            canopy.AcceptInput("SetEnableCollisions", value: "0");
            var lines = new CHandle<CBeam>?[8];
            MoveSuspensionLines(lines, anchor);
            airborneCanopies.Add((handle, new(canopy.EntityHandle.Raw), lines));
        }
    }

    private static void MoveSuspensionLines(CHandle<CBeam>?[] lines, Vector anchor)
    {
        // The scaled canopy has eight ribs at radius 74 and height 113.74.
        for (int i = 0; i < lines.Length; ++i)
        {
            var line = lines[i]?.Value;
            bool spawn = line is not { IsValid: true };
            if (spawn)
                line = Utilities.CreateEntityByName<CBeam>("beam");
            if (line is not { IsValid: true })
                continue;

            var (sin, cos) = MathF.SinCos(i * MathF.PI / 4);
            line.Teleport(new Vector(anchor.X + 5.4f * cos, anchor.Y + 5.4f * sin, anchor.Z));
            var end = line.EndPos;
            end.X = anchor.X + 74 * cos;
            end.Y = anchor.Y + 74 * sin;
            end.Z = anchor.Z + 113.74f;
            if (spawn)
            {
                line.Width = line.EndWidth = 1.65f;
                line.Render = System.Drawing.Color.FromArgb(150, 143, 125);
                line.DispatchSpawn();
                lines[i] = new(line.EntityHandle.Raw);
            }
            else
                Utilities.SetStateChanged(line, "CBeam", "m_vecEndPos");
        }
    }

    private static void RemoveSuspensionLines(CHandle<CBeam>?[] lines)
    {
        foreach (var line in lines)
            if (line?.Value is { IsValid: true } beam)
                beam.Remove();
    }

    private static Vector CrateCanopyAnchor(CBaseEntity crate, Vector origin)
    {
        // The visible crate is 16 units above its moving parent. Its cached transform can lag.
        float top = (crate.Collision?.Maxs.Z ?? 12) - 5;
        if (crate.CBodyComponent?.SceneNode?.PParent?.Owner is { IsValid: true, DesignerName: "func_physbox" } owner &&
            owner.As<CBaseEntity>() is { AbsOrigin: { } center } box)
        {
            crate = box;
            origin = center;
            top += 16;
        }
        if (crate.AbsRotation is not { } angles || (angles.X == 0 && angles.Z == 0))
            return new Vector(origin.X, origin.Y, origin.Z + top);
        var up = new Vector();
        NativeAPI.AngleVectors(angles.Handle, IntPtr.Zero, IntPtr.Zero, up.Handle);
        return origin + up * top;
    }

    private void FollowAirborneCrates()
    {
        if (!loaded || airborneCanopies.Count == 0 || Server.MapName != Map)
            return;

        for (int i = airborneCanopies.Count - 1; i >= 0; i--)
        {
            var (crate, canopy, lines) = airborneCanopies[i];
            var prop = canopy.Value;
            if (prop is not { IsValid: true } || crate.Value is not { IsValid: true, AbsOrigin: { } origin } box)
            {
                RemoveSuspensionLines(lines);
                if (prop is { IsValid: true })
                    prop.AcceptInput("Kill");
                airborneCanopies.RemoveAt(i);
            }
            else if (prop.AbsOrigin is { } previous)
            {
                var anchor = CrateCanopyAnchor(box, origin);
                if (MathF.Abs(previous.X - anchor.X) + MathF.Abs(previous.Y - anchor.Y) + MathF.Abs(previous.Z - anchor.Z) > 1)
                {
                    prop.Teleport(anchor, null, null);
                    MoveSuspensionLines(lines, anchor);
                }
            }
        }
    }
}
