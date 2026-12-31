using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;

namespace ZeLmsFix;

public sealed partial class ZeLmsFixPlugin
{
    private static readonly string[] CoreMovers = ["stage_x_core_column_mv_1", "stage_x_core_column_mv_2"];
    private const string CoreModelPrefix = "models/compressedshitv2/rafuron/lms/lms_stage_5_core_column_";
    private const float MinimumShellWidth = 600f;
    private readonly CHandle<CBaseModelEntity>?[] coreShellCollisions = new CHandle<CBaseModelEntity>?[CoreMovers.Length];

    private void LoadCoreShellCollisionFix()
    {
        RegisterEventHandler<EventRoundStart>((_, _) =>
        {
            foreach (var collision in coreShellCollisions)
                if (collision?.Value is { IsValid: true } proxy)
                    proxy.AcceptInput("Kill");
            Array.Clear(coreShellCollisions);
            return HookResult.Continue;
        });
        RegisterListener<Listeners.OnMapEnd>(() => Array.Clear(coreShellCollisions));
        RegisterOutput("func_door", "OnOpen", OnCoreMover);
        RegisterOutput("func_door", "OnFullyOpen", OnCoreMover, HookMode.Post);
    }

    private HookResult OnCoreMover(CEntityIOOutput output, string outputName, CEntityInstance? activator,
        CEntityInstance? caller, CVariant value, float delay)
    {
        if (!loaded || caller is not { IsValid: true } || caller.Entity?.Name is not { } name || Server.MapName != Map)
            return HookResult.Continue;

        foreach (string mover in CoreMovers)
        {
            if (!MatchesSpawnedName(name, mover))
                continue;

            // The second door rides the first before its own OnOpen fires.
            string suffix = name[mover.Length..];
            for (int i = 0; i < CoreMovers.Length; i++)
                RestoreCoreShellCollision(i, suffix);
            break;
        }
        return HookResult.Continue;
    }

    private void RestoreCoreShellCollision(int index, string suffix)
    {
        if (coreShellCollisions[index]?.Value is { IsValid: true })
            return;

        int segment = index + 1;
        string brushName = $"stage_x_core_column_collision_{segment}{suffix}";
        string shellName = $"stage_x_core_column_models_{segment}{suffix}";
        string modelName = $"{CoreModelPrefix}{segment}.vmdl";
        var brush = Utilities.FindAllEntitiesByDesignerName<CBaseModelEntity>("func_door")
            .FirstOrDefault(e => e.IsValid && e.Entity?.Name == brushName);
        var shell = Utilities.FindAllEntitiesByDesignerName<CBaseModelEntity>("prop_dynamic")
            .FirstOrDefault(e => e.IsValid && e.Entity?.Name == shellName);
        if (brush is null || HasCoreShellBounds(brush) ||
            shell is not { AbsOrigin: { } origin, AbsRotation: { } angles } || HasCoreShellBounds(shell) ||
            shell.CBodyComponent?.SceneNode?.GetSkeletonInstance()?.ModelState.ModelName != modelName ||
            Utilities.CreateEntityByName<CBaseModelEntity>("prop_dynamic") is not { IsValid: true } collision)
            return;

        using var keys = new CEntityKeyValues();
        keys.SetString("targetname", $"ze_lmsfix_core_shell_{segment}");
        keys.SetString("model", modelName);
        keys.SetString("solid", "6");
        collision.Teleport(origin, angles, null);
        collision.DispatchSpawn(keys);
        if (!collision.IsValid)
            return;

        if (!HasCoreShellBounds(collision))
        {
            collision.AcceptInput("Kill");
            Console.WriteLine($"[ZeLmsFix] Core shell {segment} did not produce valid model collision.");
            return;
        }

        collision.RenderMode = RenderMode_t.kRenderNone;
        collision.AcceptInput("SetParent", shell, shell, "!activator");
        coreShellCollisions[index] = new(collision.EntityHandle.Raw);
        var original = new CHandle<CBaseModelEntity>(brush.EntityHandle.Raw);
        var replacement = coreShellCollisions[index];
        AddTickTimer(8, () =>
        {
            if (loaded && Server.MapName == Map && replacement?.Value is { IsValid: true } proxy &&
                HasCoreShellBounds(proxy) && original.Value is { IsValid: true } oldBrush &&
                IsCoreBrushErrorPlaceholder(oldBrush))
            {
                oldBrush.AcceptInput("Kill");
                Console.WriteLine($"[ZeLmsFix] Removed the ERROR placeholder for core shell {segment}.");
            }
        });
        Console.WriteLine($"[ZeLmsFix] Restored model collision for core shell {segment}.");
    }

    // The missing brush models fall back to the ERROR model and its small collision box.
    private static bool IsCoreBrushErrorPlaceholder(CBaseModelEntity brush) =>
        brush.Collision is { Mins: { } mins, Maxs: { } maxs } &&
        MathF.Abs(maxs.X - mins.X - 10f) < 1f &&
        MathF.Abs(maxs.Y - mins.Y - 100f) < 1f &&
        MathF.Abs(maxs.Z - mins.Z - 25f) < 1f;

    private static bool HasCoreShellBounds(CBaseModelEntity entity) =>
        entity.Collision is { SolidType: SolidType_t.SOLID_VPHYSICS, Mins: { } mins, Maxs: { } maxs } &&
        maxs.X - mins.X >= MinimumShellWidth && maxs.Y - mins.Y >= MinimumShellWidth;
}
