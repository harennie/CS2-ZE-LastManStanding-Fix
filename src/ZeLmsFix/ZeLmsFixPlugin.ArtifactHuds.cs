using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Timers;
using CounterStrikeSharp.API.Modules.Utils;

namespace ZeLmsFix;

public sealed partial class ZeLmsFixPlugin
{
    private const string PredatorEnergyHud = "zelms_predator_energy";
    private CHandle<CBaseEntity>? predatorHudKnife, alexHudKnife;
    private CHandle<CBaseEntity>? predatorEnergyCounter, predatorCloakCompare, alexAttackHint;
    private CHandle<CBaseEntity>? refreshingPredatorModel;
    private CHandle<CEnvHudHint>? predatorEnergyHint;
    private CHandle<CCSPlayerPawn>? predatorHudViewer, alexHudViewer;
    private int? lastPredatorEnergy;
    private float predatorHudUntil;
    private CHandle<CCSPlayerPawn>? explodingPredator;
    private float predatorExplosionUntil;
    private CHandle<CBaseEntity>? juggerKnife, juggerBranch, juggerRush, juggerSlam;
    private CHandle<CEnvHudHint>? juggerHint;
    private CHandle<CCSPlayerPawn>? juggerViewer;
    private float rushUntil, slamUntil, juggerLockUntil, juggerChargeUntil;
    private string juggerCharge = "";

    private void LoadArtifactHuds(bool hotReload)
    {
        void InitializePredatorModel()
        {
            // Let the client attach the knife before replaying the map's material transition.
            var knife = predatorHudKnife;
            AddTickTimer(12, () =>
            {
                if (!loaded || Server.MapName != Map || !ReferenceEquals(knife, predatorHudKnife) ||
                    ArtifactHudWearer(knife, "zombie_predator") is not { } wearer ||
                    FindEntity("logic_compare", PredatorCloak, ref predatorCloakCompare)?.As<CLogicCompare>().CompareValue != 1)
                    return;

                var node = SuitChild(knife?.Value?.CBodyComponent?.SceneNode, "prop_dynamic", PredatorModel);
                if (node?.Owner?.As<CBaseEntity>() is not { UniqueHammerID: "335" } model ||
                    node.GetSkeletonInstance()?.MaterialGroup.Value is not (1055040020 or 1977497166))
                    return;

                // Both normal groups use identical materials. Only switch the model, never the ability.
                var pending = refreshingPredatorModel = new CHandle<CBaseEntity>(model.EntityHandle.Raw);
                model.AcceptInput("SetMaterialGroup", wearer, wearer, "1");
                AddTickTimer(4, () =>
                {
                    if (ReferenceEquals(refreshingPredatorModel, pending))
                        FinishPredatorRefresh();
                }, TimerFlags.STOP_ON_MAPCHANGE);
            }, TimerFlags.STOP_ON_MAPCHANGE);
        }

        RegisterOutput("weapon_knife", "OnPlayerPickup", (_, _, _, caller, _, _) =>
        {
            if (Server.MapName != Map || caller is not { IsValid: true })
                return HookResult.Continue;

            if (caller.Entity?.Name == "Zombie_Item_Predator_Knife")
            {
                predatorHudKnife = new(caller.EntityHandle.Raw);
                InitializePredatorModel();
                explodingPredator = null;
                lastPredatorEnergy = CurrentPredatorEnergy();
                predatorHudUntil = 0;
            }
            else if (caller.Entity?.Name == "Zombie_Item_Boss_Knife")
                alexHudKnife = new(caller.EntityHandle.Raw);
            else if (caller.Entity?.Name == "wpn_jugger")
                BindJuggerHud(caller);
            return HookResult.Continue;
        });
        RegisterOutput("logic_compare", "OnEqualTo", (_, _, activator, caller, _, _) =>
        {
            // Only a successful attack starts both its own cooldown and the shorter shared lock.
            if (Server.MapName != Map || juggerKnife is null || caller is null)
                return HookResult.Continue;
            string attackSound;
            string soundId;
            if (caller.EntityHandle.Raw == juggerRush?.Raw)
            {
                attackSound = "wpn_jugger_snd_2";
                soundId = "715";
                rushUntil = Server.CurrentTime + 10f;
                juggerLockUntil = Server.CurrentTime + 3.3f;
            }
            else if (caller.EntityHandle.Raw == juggerSlam?.Raw)
            {
                attackSound = "wpn_jugger_snd_1";
                soundId = "714";
                slamUntil = Server.CurrentTime + 6.3f;
                juggerLockUntil = Server.CurrentTime + 5f;
            }
            else
                return HookResult.Continue;

            if (ArtifactHudWearer(juggerKnife, null, CsTeam.CounterTerrorist) is { } wearer &&
                activator?.EntityHandle.Raw == wearer.EntityHandle.Raw)
            {
                // The worn knife can retain its pickup transform, so use the player as the sound source.
                FollowJuggerSound(attackSound, soundId, wearer);
                FollowJuggerSound("wpn_jugger_snd_3", "713", wearer);
            }
            return HookResult.Continue;
        });
        RegisterEventHandler<EventRoundStart>((_, _) =>
        {
            ResetArtifactHuds();
            return HookResult.Continue;
        });
        RegisterListener<Listeners.OnMapEnd>(ResetArtifactHuds);

        if (hotReload && Server.MapName == Map)
        {
            // The map clears the picked-up knife's name, but the model remains its child.
            foreach (var knife in Utilities.FindAllEntitiesByDesignerName<CBaseEntity>("weapon_knife"))
            {
                if (!knife.IsValid || knife.OwnerEntity.Value is not { IsValid: true, DesignerName: "player" })
                    continue;
                var node = knife.CBodyComponent?.SceneNode;
                if (SuitChild(node, "prop_dynamic", PredatorModel) is not null)
                    predatorHudKnife = new(knife.EntityHandle.Raw);
                if (SuitChild(node, "prop_dynamic", "Zombie_Item_Boss_Normal_Model") is not null)
                    alexHudKnife = new(knife.EntityHandle.Raw);
                if (SuitChild(node, "func_physbox", "wpn_jugger_phys") is not null)
                    BindJuggerHud(knife);
            }
            if (predatorHudKnife is not null)
            {
                lastPredatorEnergy = CurrentPredatorEnergy();
                InitializePredatorModel();
            }
        }

        AddTimer(0.25f, RefreshArtifactHuds, TimerFlags.REPEAT);
        AddTimer(0.1f, RefreshJuggerHud, TimerFlags.REPEAT);
    }

    private static void FollowJuggerSound(string name, string hammerId, CCSPlayerPawn wearer)
    {
        CHandle<CBaseEntity>? handle = null;
        if (FindEntity("point_soundevent", name, ref handle)?.As<CSoundEventEntity>() is { } sound &&
            sound.UniqueHammerID == hammerId)
            sound.Source.Raw = wearer.EntityHandle.Raw;
    }

    private void BindJuggerHud(CEntityInstance knife)
    {
        if (juggerKnife?.Raw == knife.EntityHandle.Raw)
            return;
        juggerKnife = new(knife.EntityHandle.Raw);
        rushUntil = slamUntil = juggerLockUntil = juggerChargeUntil = 0;
        FindEntity("logic_branch", "wpn_jugger_branch", ref juggerBranch);
        FindEntity("logic_compare", "wpn_jugger_relay_2", ref juggerRush);
        FindEntity("logic_compare", "wpn_jugger_relay_1", ref juggerSlam);
    }

    private bool MergeJuggerCharge(CEntityInstance? player)
    {
        if (juggerViewer is null || player?.EntityHandle.Raw != juggerViewer.Raw ||
            juggerKnife?.Value?.OwnerEntity.Raw != juggerViewer.Raw ||
            FindEntity("env_hudhint", "stage_5_core_hint", ref chargeHint) is null)
            return false;

        // Snapshot only this player's pulse after the map has set the percentage.
        var viewer = juggerViewer;
        Server.NextFrame(() =>
        {
            if (loaded && ReferenceEquals(juggerViewer, viewer) && chargeHint?.Value is { IsValid: true } current)
            {
                juggerCharge = current.As<CEnvHudHint>().Message + "\n";
                juggerChargeUntil = Server.CurrentTime + 1.5f;
            }
        });
        return true;
    }

    private void RefreshJuggerHud()
    {
        if (juggerKnife is null || !loaded || Server.MapName != Map)
            return;
        if (ArtifactHudWearer(juggerKnife, null, CsTeam.CounterTerrorist) is not { } wearer ||
            juggerBranch?.Value is not { IsValid: true } branch ||
            juggerRush?.Value is not { IsValid: true } rush || juggerSlam?.Value is not { IsValid: true } slam)
        {
            RefreshArtifactHint(juggerHint?.Value, null, ref juggerViewer);
            juggerChargeUntil = 0;
            if (juggerKnife.Value is not { IsValid: true } || juggerBranch?.Value is not { IsValid: true })
                juggerKnife = null;
            return;
        }
        if (juggerHint?.Value is not { IsValid: true })
            EnsureMapHint("zelms_jugger_skills", ref juggerHint);
        if (juggerHint?.Value is not { IsValid: true } hint)
            return;

        float now = Server.CurrentTime;
        string Status(CLogicCompare gate, float deadline)
        {
            if (gate.InValue == gate.CompareValue)
                return "READY";
            float left = Math.Max(gate.InValue == 0 ? 0 : deadline, gate.CompareValue < 0 ? juggerLockUntil : 0) - now;
            // A hot reload can join an attack already in progress with no start time.
            return left > 0 ? $"{MathF.Ceiling(left * 10) / 10:0.0}s" : "CD";
        }

        bool charging = branch.As<CLogicBranch>().InValue;
        string core = now < juggerChargeUntil ? juggerCharge : "";
        hint.Message = $"{core}{(charging ? "[CHARGE]" : "CHARGE")} {Status(rush.As<CLogicCompare>(), rushUntil)}" +
                       $"  |  {(charging ? "SLAM" : "[SLAM]")} {Status(slam.As<CLogicCompare>(), slamUntil)}";
        RefreshArtifactHint(hint, wearer, ref juggerViewer);
    }

    private int? CurrentPredatorEnergy() =>
        FindEntity("math_counter", "Zombie_Item_Predator_Energy", ref predatorEnergyCounter) is { } counter
            ? ReadArtifactCounter(counter)
            : null;

    private void StartPredatorExplosionHud(CCSPlayerPawn wearer)
    {
        // The map clears the role and energy counter as soon as the seven-second fuse starts.
        explodingPredator = new(wearer.EntityHandle.Raw);
        predatorExplosionUntil = Server.CurrentTime + 7;
        RefreshPredatorHud();
    }

    private void RefreshPredatorHud()
    {
        var explosion = explodingPredator;
        float remaining = predatorExplosionUntil - Server.CurrentTime;
        if (remaining > 0 && explosion?.Value is { IsValid: true, LifeState: 0, Health: > 0, TeamNum: (byte)CsTeam.Terrorist } wearer)
        {
            float tenths = MathF.Ceiling(remaining * 10);
            ShowPredatorHint(wearer, FormattableString.Invariant($"Explosion {tenths / 10:F1}"));
            // Schedule from the fuse deadline so tick rounding cannot accumulate.
            float delay = remaining - (tenths - 1) / 10;
            AddTickTimer(Math.Max(1, (int)MathF.Ceiling(delay / Server.TickInterval)), () =>
            {
                if (loaded && ReferenceEquals(explodingPredator, explosion))
                    RefreshPredatorHud();
            });
            return;
        }
        explodingPredator = null;

        var predator = ArtifactHudWearer(predatorHudKnife, "zombie_predator");
        if (predator is not null && CurrentPredatorEnergy() is int energy)
        {
            if (lastPredatorEnergy is int previous && energy < previous)
                predatorHudUntil = Server.CurrentTime + 2;
            lastPredatorEnergy = energy;
            bool invisible = energy > 0 && FindEntity("logic_compare", PredatorCloak, ref predatorCloakCompare)?
                .As<CLogicCompare>().CompareValue == 2;
            if (invisible || Server.CurrentTime < predatorHudUntil)
            {
                string bar = new string('■', energy) + new string('□', 16 - energy);
                ShowPredatorHint(predator, invisible ? $"Invisible {bar}" : bar);
                return;
            }
        }
        else
        {
            lastPredatorEnergy = null;
            predatorHudUntil = 0;
        }
        RefreshArtifactHint(predatorEnergyHint?.Value, null, ref predatorHudViewer);
    }

    private void ShowPredatorHint(CCSPlayerPawn wearer, string message)
    {
        if (predatorEnergyHint?.Value is not { IsValid: true })
            EnsureMapHint(PredatorEnergyHud, ref predatorEnergyHint);
        if (predatorEnergyHint?.Value is { IsValid: true } hint)
            hint.Message = message;
        RefreshArtifactHint(predatorEnergyHint?.Value, wearer, ref predatorHudViewer);
    }

    private void RefreshArtifactHuds()
    {
        if (!loaded || Server.MapName != Map)
            return;

        if (explodingPredator is null)
            RefreshPredatorHud();
        var alex = ArtifactHudWearer(alexHudKnife, "zombie_boss");
        if (alex is not null || alexHudViewer is not null)
        {
            var hint = FindEntity("env_hudhint", "Zombie_Item_Boss_Attack_Selected", ref alexAttackHint)?.As<CEnvHudHint>();
            if (alex is not null && hint is { Message: "test" } &&
                FindEntity("logic_case", BossAttack + "_Text", ref cachedBossLabel) is { } label &&
                FindEntity("math_counter", BossSelector, ref cachedBossSelector) is { } selector &&
                ReadBossSelection(selector) is { } selection)
                label.AcceptInput("InValue", alex, selector, selection);
            RefreshArtifactHint(hint, hint is { Message: not ("" or "test") } ? alex : null, ref alexHudViewer);
        }
    }

    private static CCSPlayerPawn? ArtifactHudWearer(CHandle<CBaseEntity>? knife, string? role, CsTeam team = CsTeam.Terrorist) =>
        knife?.Value is { IsValid: true } item &&
        item.OwnerEntity.Value is { IsValid: true, DesignerName: "player", LifeState: 0, Health: > 0 } owner &&
        (role is null || owner.Entity?.Name == role) && owner.As<CCSPlayerPawn>() is { } pawn && pawn.TeamNum == (byte)team &&
        pawn.WeaponServices?.MyWeapons.Any(h => h.Raw == knife.Raw) == true ? pawn : null;

    private void RefreshArtifactHint(CEnvHudHint? hint, CCSPlayerPawn? wearer, ref CHandle<CCSPlayerPawn>? viewer)
    {
        if (hint is not { IsValid: true })
        {
            viewer = null;
            return;
        }
        if (viewer?.Raw != wearer?.EntityHandle.Raw)
        {
            if (viewer?.Value is { IsValid: true } previous)
                hint.AcceptInput("HideHudHint", previous, hint);
            viewer = wearer is null ? null : new(wearer.EntityHandle.Raw);
        }
        if (wearer is not null && almaCast is { Hint.Value: { IsValid: true } overlay } cast)
            ShowAlmaHint(cast, overlay, wearer);
        else if (wearer is not null)
            hint.AcceptInput("ShowHudHint", wearer, hint);
    }

    private void FinishPredatorRefresh()
    {
        var pending = refreshingPredatorModel;
        refreshingPredatorModel = null;
        // A real cloak can start while the pickup transition is visible.
        if (pending?.Value is { IsValid: true } model &&
            predatorCloakCompare?.Value is { IsValid: true } cloak && cloak.As<CLogicCompare>().CompareValue == 1 &&
            model.CBodyComponent?.SceneNode?.GetSkeletonInstance()?.MaterialGroup.Value == 628863847)
            model.AcceptInput("Skin", value: "0");
    }

    private void ResetArtifactHuds()
    {
        FinishPredatorRefresh();
        RefreshArtifactHint(juggerHint?.Value, null, ref juggerViewer);
        if (juggerHint?.Value is { IsValid: true } skills)
            skills.AcceptInput("Kill");
        juggerHint = null;
        juggerKnife = juggerBranch = juggerRush = juggerSlam = null;
        RefreshArtifactHint(predatorEnergyHint?.Value, null, ref predatorHudViewer);
        RefreshArtifactHint(alexAttackHint?.Value?.As<CEnvHudHint>(), null, ref alexHudViewer);
        if (predatorEnergyHint?.Value is { IsValid: true } hint)
            hint.AcceptInput("Kill");
        predatorHudKnife = alexHudKnife = predatorEnergyCounter = predatorCloakCompare = alexAttackHint = null;
        predatorEnergyHint = null;
        explodingPredator = null;
        lastPredatorEnergy = null;
        predatorHudUntil = 0;
    }
}
