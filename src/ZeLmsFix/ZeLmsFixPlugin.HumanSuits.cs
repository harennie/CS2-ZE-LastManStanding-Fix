using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Timers;
using CounterStrikeSharp.API.Modules.Utils;

namespace ZeLmsFix;

public sealed partial class ZeLmsFixPlugin
{
    private sealed record HumanSuit(uint Body, uint Knife, bool Mech);
    private readonly Dictionary<uint, HumanSuit> humanSuits = [];
    private CHandle<CBaseEntity>? mechCameraKnife, alexCameraKnife;
    private CHandle<CCSPlayerPawn>? mechCameraPilot;

    private void ResetSuitTracking()
    {
        humanSuits.Clear();
        mechCameraKnife = alexCameraKnife = null;
        mechCameraPilot = null;
    }

    private void LoadMechAttacks()
    {
        static bool IsMechToggle(string? name) =>
            name is "Human_Item_Mech_Attack_Flamethrower" or "Human_Item_Mech_Attack_Minigun";

        void LoopAttack(CLogicCompare? weapon)
        {
            CHandle<CBaseEntity>? modelHandle = null;
            if (!loaded || Server.MapName != Map || weapon is not { IsValid: true, CompareValue: -1 } ||
                FindEntity("prop_dynamic", "Human_Item_Mech_Model", ref modelHandle) is not { } model)
                return;

            string animation = weapon.Entity?.Name == "Human_Item_Mech_Attack_Flamethrower" ? "UseFlameRun" : "ShootDualRun";
            model.AcceptInput("SetDefaultAnimationLooping", value: animation);
            model.AcceptInput("SetAnimationLooping", value: animation);
        }

        if (Server.MapName == Map)
            foreach (var attack in Utilities.FindAllEntitiesByDesignerName<CLogicCompare>("logic_compare"))
                if (attack.IsValid && IsMechToggle(attack.Entity?.Name))
                    LoopAttack(attack);

        RegisterOutput("logic_compare", "OnEqualTo", (_, _, activator, caller, _, _) =>
        {
            if (caller?.Entity?.Name is not { } name ||
                (!IsMechToggle(name) && name is not ("Human_Item_Mech_Attack_Punch" or "Human_Item_Mech_Attack_Rocketlauncher")) ||
                Server.MapName != Map)
                return HookResult.Continue;

            // A deselected but running weapon also compares equal (-1/-1). Only 0/0 starts an attack.
            if (caller.As<CLogicCompare>().InValue == -1)
                return HookResult.Handled;

            // Stop the old loop before the new animation, only after the new attack passes its cooldown.
            foreach (var attack in Utilities.FindAllEntitiesByDesignerName<CLogicCompare>("logic_compare"))
                if (attack.IsValid && IsMechToggle(attack.Entity?.Name) && attack.CompareValue == -1)
                {
                    attack.AcceptInput("SetValueCompare", activator, caller, "0");
                    attack.InValue = -1;
                }
            if (IsMechToggle(name))
            {
                // Both clips finish after 1.5 s. Override the map's one-shot inputs after they run.
                var weapon = new CHandle<CLogicCompare>(caller.EntityHandle.Raw);
                Server.NextFrame(() => LoopAttack(weapon.Value));
            }
            return HookResult.Continue;
        });
        RegisterOutput("logic_compare", "OnGreaterThan", (_, _, _, caller, _, _) =>
        {
            // A delayed stop of the already idle weapon would overwrite the new animation with Run.
            if (caller is { IsValid: true } && IsMechToggle(caller.Entity?.Name) && Server.MapName == Map &&
                caller.As<CLogicCompare>().CompareValue == 0)
                return HookResult.Handled;
            return HookResult.Continue;
        });
    }

    private void LoadHumanSuitFixes()
    {
        if (MechEnabled)
            LoadMechAttacks();
        RegisterListener<Listeners.OnMapEnd>(ResetSuitTracking);
        RegisterEventHandler<EventRoundStart>((_, _) =>
        {
            ResetSuitTracking();
            // A surviving rider can skip the knife removal check between rounds.
            if (Server.MapName == Map)
            {
                if (MechEnabled)
                    ResetSuitCamera(true);
                ResetSuitCamera(false);
            }
            return HookResult.Continue;
        });
        RegisterListener<Listeners.OnTick>(() =>
        {
            if ((mechCameraKnife == null && alexCameraKnife == null) || Server.TickCount % 8 != 0 || Server.MapName != Map)
                return;
            ReleaseSuitCamera(ref mechCameraKnife, true);
            ReleaseSuitCamera(ref alexCameraKnife, false);
        });
        RegisterEventHandler<EventPlayerSpawn>((ev, _) =>
        {
            if (ev.Userid?.PlayerPawn.Value is { IsValid: true } pawn)
                humanSuits.Remove(pawn.EntityHandle.Raw);
            return HookResult.Continue;
        });

        RegisterOutput("trigger_multiple", "OnStartTouch", (_, _, activator, caller, _, _) =>
        {
            if (caller?.Entity?.Name is not ("wpn_jugger_strip" or "Human_Item_Mech_Trigger") ||
                (!MechEnabled && caller.Entity.Name == "Human_Item_Mech_Trigger") ||
                Server.MapName != Map || activator is not { IsValid: true, DesignerName: "player" })
                return HookResult.Continue;

            var pawn = activator.As<CCSPlayerPawn>();
            if (pawn is not { LifeState: 0, TeamNum: (byte)CsTeam.CounterTerrorist, WeaponServices: { } weapons })
                return HookResult.Continue;

            // The queued strip can delete an already picked-up suit and its breakable body.
            if (humanSuits.TryGetValue(pawn.EntityHandle.Raw, out var worn) &&
                weapons.MyWeapons.Any(w => w.Raw == worn.Knife))
                return HookResult.Handled;
            if (caller.Entity.Name == "wpn_jugger_strip")
            {
                var suit = caller.As<CBaseEntity>().CBodyComponent?.SceneNode?.PParent?.Owner;
                foreach (var slot in weapons.MyWeapons)
                {
                    if (slot.Value is not { IsValid: true, DesignerName: "weapon_knife" or "weapon_knife_t" } knife ||
                        knife.Handle == suit?.Handle || knife.OwnerEntity.Raw != pawn.EntityHandle.Raw)
                        continue;
                    // DropActivePlayerWeapon always drops the held weapon, even when passed a holstered knife.
                    var old = slot.Raw;
                    if (weapons.ActiveWeapon.Raw == old && pawn.ItemServices is { } items)
                        items.As<CCSPlayer_ItemServices>().DropActivePlayerWeapon(knife);
                    if (weapons.LastWeapon.Raw == old)
                        weapons.LastWeapon.Raw = uint.MaxValue;
                    var saved = weapons.As<CCSPlayer_WeaponServices>().SavedWeapon;
                    if (saved.Raw == old)
                        saved.Raw = uint.MaxValue;
                    if (knife.IsValid)
                        knife.AcceptInput("Kill");
                    break;
                }
                return HookResult.Handled;
            }
            if (FindEntity("game_player_equip", "Global_Weapon_Strip", ref cachedStripper) is not { } strip)
                return HookResult.Continue;
            if (weapons.MyWeapons.Count > 0)
                strip.AcceptInput("TriggerForActivatedPlayer", pawn, caller);
            return HookResult.Handled;
        }, HookMode.Pre);

        RegisterOutput("weapon_knife", "OnPlayerPickup", (_, _, activator, caller, _, _) =>
        {
            // The map clears the knife's name after the first pickup, including on handoff.
            if (Server.MapName == Map && caller != null && caller.EntityHandle.Raw == mechCameraKnife?.Raw &&
                activator is { IsValid: true, DesignerName: "player" })
                mechCameraPilot = new(activator.EntityHandle.Raw);

            if (caller?.Entity?.Name is not ("Human_Item_Mech_Knife" or "wpn_jugger" or "Zombie_Item_Boss_Knife") ||
                (!MechEnabled && caller.Entity.Name == "Human_Item_Mech_Knife") ||
                Server.MapName != Map || activator is not { IsValid: true, DesignerName: "player" })
                return HookResult.Continue;
            if (caller.Entity.Name == "Zombie_Item_Boss_Knife")
            {
                alexCameraKnife = new(caller.EntityHandle.Raw);
                return HookResult.Continue;
            }
            if (activator.As<CCSPlayerPawn>().TeamNum != (byte)CsTeam.CounterTerrorist)
                return HookResult.Continue;

            // Both knife and body lose their names before OnBreak. Bind the full handles now.
            bool mech = caller.Entity.Name == "Human_Item_Mech_Knife";
            var root = caller.As<CBaseEntity>().CBodyComponent?.SceneNode;
            if (mech)
            {
                mechCameraKnife = new(caller.EntityHandle.Raw);
                mechCameraPilot = new(activator.EntityHandle.Raw);
                root = SuitChild(root, "prop_dynamic", "Human_Item_Mech_Model");
            }
            if (SuitChild(root, "func_physbox", mech ? "Human_Item_Mech_Body" : "wpn_jugger_phys")?.Owner is { } body)
                humanSuits[activator.EntityHandle.Raw] = new(body.EntityHandle.Raw, caller.EntityHandle.Raw, mech);
            return HookResult.Continue;
        }, HookMode.Pre);

        RegisterOutput("trigger_once", "OnStartTouch", (_, _, activator, caller, _, _) =>
        {
            if (caller?.Entity?.Name != "Zombie_Item_Boss_Leave" || Server.MapName != Map ||
                activator is not { IsValid: true, DesignerName: "player", Entity.Name: "zombie_boss" })
                return HookResult.Continue;

            // Stage 3 shares this exit. Wait for the queued warmup origin (-7872, 12200, -5204).
            var owner = new CHandle<CCSPlayerPawn>(activator.EntityHandle.Raw);
            AddTickTimer(2, () =>
            {
                if (loaded && Server.MapName == Map && alexCameraKnife?.Value?.OwnerEntity.Raw == owner.Raw &&
                    owner.Value is { IsValid: true, LifeState: 0, TeamNum: (byte)CsTeam.Terrorist,
                        AbsOrigin: { X: >= -7888 and <= -7856, Y: >= 12184 and <= 12216, Z: >= -5268 and <= -5204 } } pawn)
                    // Keep Alex's solid health box 48 units clear of the next zombie's landing line.
                    pawn.Teleport(new Vector(-7808, 12202.75f, -12322.36f), null, new Vector(0, 0, pawn.AbsVelocity.Z));
            });
            return HookResult.Continue;
        });

        (uint Attacker, int Tick) mechBreak = default;
        RegisterOutput("func_physbox", "OnBreak", (_, _, activator, caller, _, _) =>
        {
            if (caller is not { IsValid: true } || Server.MapName != Map)
                return HookResult.Continue;

            // The body loses its name before OnBreak, even when the pilot boarded before hot reload.
            if (MechEnabled && activator is { IsValid: true, DesignerName: "player" } &&
                activator.As<CCSPlayerPawn>().TeamNum == (byte)CsTeam.Terrorist &&
                caller.As<CBaseEntity>().UniqueHammerID == "235")
                mechBreak = (activator.EntityHandle.Raw, Server.TickCount);

            uint body = caller.EntityHandle.Raw;
            foreach (var (id, suit) in humanSuits)
            {
                if (suit.Body != body)
                    continue;
                var owner = new CHandle<CCSPlayerPawn>(id);
                if (!suit.Mech && SuitOwner(owner, suit) is { } pawn)
                    ClearSuitFilter(pawn);
                // Let the map play its destruction sequence and resolve the normal named outputs.
                AddTimer(2.05f, () => FinishSuitBreak(owner, suit), TimerFlags.STOP_ON_MAPCHANGE);
                break;
            }
            return HookResult.Continue;
        }, HookMode.Pre);

        RegisterOutput("player", "OnUser1", (_, _, activator, caller, _, _) =>
        {
            // Only redirect the break's delayed FireUser1. Both speed 0 and speed 1 use !activator.
            if (mechBreak.Attacker == 0 || Server.TickCount - mechBreak.Tick is < 0 or > 2 ||
                activator is not { IsValid: true } || activator.EntityHandle.Raw != mechBreak.Attacker ||
                caller is not { IsValid: true, DesignerName: "player", Entity.Name: "human_mech" } ||
                caller.As<CCSPlayerPawn>().TeamNum != (byte)CsTeam.CounterTerrorist || Server.MapName != Map)
                return HookResult.Continue;

            mechBreak = default;
            caller.AcceptInput("FireUser1", caller, caller);
            return HookResult.Handled;
        }, HookMode.Pre);
    }

    private static (CBaseEntity Knife, CBaseEntity Model)? WornMech(CCSPlayerPawn pawn)
    {
        // Other items can rename the pilot, and recall leaves an ordinary knife.
        if (pawn.WeaponServices is { } weapons)
            foreach (var weapon in weapons.MyWeapons)
                if (weapon.Value is { IsValid: true, DesignerName: "weapon_knife" } knife &&
                    SuitChild(knife.CBodyComponent?.SceneNode, "prop_dynamic", "Human_Item_Mech_Model")?.Owner is { } model)
                    return (knife, model.As<CBaseEntity>());
        return null;
    }

    private void ReleaseChosenMech(CHandle<CCSPlayerPawn> candidate)
    {
        if (!loaded || Server.MapName != Map ||
            candidate.Value is not { IsValid: true, LifeState: 0, TeamNum: (byte)CsTeam.CounterTerrorist } pawn ||
            pawn.Entity?.Name != "last_man_standing" || WornMech(pawn) is not { } mech)
            return;

        // Use the map's recall cleanup before Break can arm either delayed death path.
        humanSuits.Remove(candidate.Raw);
        mechCameraKnife = new(mech.Knife.EntityHandle.Raw);
        mechCameraPilot = candidate;
        CHandle<CBaseEntity>? recall = null;
        FindEntity("logic_relay", "Human_Item_Mech_Teleportation", ref recall)?.AcceptInput("CancelPending");
        SuitChild(mech.Knife.CBodyComponent?.SceneNode, "env_entity_maker", "Human_Item_Mech_Explosion")?
            .Owner?.As<CBaseEntity>().AcceptInput("Kill");
        mech.Model.AcceptInput("FireUser1", pawn, pawn);
        ClearSuitFilter(pawn);
        pawn.AcceptInput("Alpha", pawn, pawn, "255");
        pawn.AcceptInput("KeyValues", pawn, pawn, "health 100");
    }

    private bool ProtectMechRider(CCSPlayerPawn pawn)
    {
        if (WornMech(pawn) is not { } mech)
            return false;

        // The moving deck pushes the pilot into their own solid camera button.
        mechCameraKnife = new(mech.Knife.EntityHandle.Raw);
        mechCameraPilot = new(pawn.EntityHandle.Raw);
        CHandle<CBaseEntity>? proxy = null;
        if (FindEntity("func_button", "mechcamproxy", ref proxy) is { } button)
            button.OwnerEntity.Raw = pawn.EntityHandle.Raw;
        return true;
    }

    private void ReleaseSuitCamera(ref CHandle<CBaseEntity>? tracked, bool mech)
    {
        if (tracked == null)
            return;
        var knife = tracked.Value;
        if (mech)
        {
            // Dropping the knife does not end the pilot's camera. Recall removes the model.
            if (mechCameraPilot?.Value is { IsValid: true, LifeState: 0, Health: > 0 } pilot &&
                (pilot.CameraServices?.ViewEntity.Value?.Entity?.Name == "mechcam" ||
                 (knife is { IsValid: true } &&
                  SuitChild(knife.CBodyComponent?.SceneNode, "prop_dynamic", "Human_Item_Mech_Model") != null)))
                return;
            mechCameraPilot = null;
        }
        else if (knife is { IsValid: true } &&
                 knife.OwnerEntity.Value is { IsValid: true, DesignerName: "player", LifeState: 0, Health: > 0 })
            return;

        tracked = null;
        ResetSuitCamera(mech);
    }

    private static void ResetSuitCamera(bool mech)
    {
        CHandle<CBaseEntity>? measure = null, proxy = null;
        FindEntity("logic_measure_movement", mech ? "mechcammm" : "alexcammm", ref measure)?.AcceptInput("Disable");
        // A disabled measure leaves its locked button at eye level. Restore the authored pose.
        if (FindEntity("func_button", mech ? "mechcamproxy" : "alexcamproxy", ref proxy) is not { } button)
            return;
        if (mech)
            button.OwnerEntity.Raw = uint.MaxValue;
        button.Teleport(
            mech ? new Vector(-13568, 11264, 9216) : new Vector(-12992, 13312, 11264),
            new QAngle(25, mech ? 0 : 180, 0), Vector.Zero);
    }

    private static CGameSceneNode? SuitChild(CGameSceneNode? node, string type, string name)
    {
        for (var child = node?.Child; child != null; child = child.NextSibling)
            if (child.Owner is { IsValid: true } entity && entity.DesignerName == type && entity.Entity?.Name == name)
                return child;
        return null;
    }

    private static CCSPlayerPawn? SuitOwner(CHandle<CCSPlayerPawn> owner, HumanSuit suit) =>
        owner.Value is { IsValid: true, LifeState: 0, Health: > 0, TeamNum: (byte)CsTeam.CounterTerrorist } pawn &&
        pawn.WeaponServices?.MyWeapons.Any(w => w.Raw == suit.Knife && w.Value?.OwnerEntity.Raw == owner.Raw) == true
            ? pawn : null;

    private static void ClearSuitFilter(CCSPlayerPawn pawn)
    {
        if (pawn.DamageFilter.Value?.Entity?.Name == "filter_no_zombies")
            pawn.AcceptInput("SetDamageFilter");
    }

    private void FinishSuitBreak(CHandle<CCSPlayerPawn> owner, HumanSuit suit)
    {
        if (!loaded || Server.MapName != Map || !humanSuits.TryGetValue(owner.Raw, out var current) ||
            !ReferenceEquals(suit, current))
            return;
        humanSuits.Remove(owner.Raw);
        if (SuitOwner(owner, suit) is not { } pawn)
            return;

        // Item pickups can replace human_mech / monster. Keep the item's name intact.
        if (suit.Mech)
        {
            ClearSuitFilter(pawn);
            pawn.AcceptInput("SetHealth", pawn, pawn, "-1");
        }
        else if (pawn.Render.A == 0 || pawn.Health > 100)
        {
            pawn.AcceptInput("Alpha", pawn, pawn, "255");
            pawn.AcceptInput("KeyValues", pawn, pawn, "health 100");
        }
    }
}
