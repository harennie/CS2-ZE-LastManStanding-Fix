using CounterStrikeSharp.API.Core;

namespace ZeLmsFix;

public sealed class ZeLmsFixConfig : BasePluginConfig
{
    public bool EnableCustomizations { get; set; } = true;
    public bool TankChanges { get; set; } = true;
    public bool MechChanges { get; set; } = true;
    public bool SoldierChanges { get; set; } = true;
    public bool TankDrive91 { get; set; } = true;
    public bool TankDrive67 { get; set; } = true;
    public bool TankTerrainAssist { get; set; } = true;
    public bool SummonerDeathGates { get; set; } = true;
    public bool SummonerStageCleanup { get; set; } = true;
    public bool SummonerGateVisuals { get; set; } = true;
    public bool PredatorJumpBoost { get; set; } = true;
    public bool ShockwaveBoost { get; set; } = true;
    public bool TurretDamageAndSweep { get; set; } = true;
    public bool TurretRecallDelay { get; set; } = true;
    public bool HideTurretFlash { get; set; } = true;
    public bool PortalGunOffset { get; set; } = true;
    public bool AlexContainerProtection { get; set; } = true;
    public bool RescueFlightPath { get; set; } = true;
    public bool GateAntiCrush { get; set; } = true;
    public bool LiftAntiCrush { get; set; } = true;
    public bool DimSelectionBlast { get; set; } = true;
    public bool DimEndingPulses { get; set; } = true;
    public bool BlueCoreEffect { get; set; } = true;
}

public sealed partial class ZeLmsFixPlugin : IPluginConfig<ZeLmsFixConfig>
{
    public ZeLmsFixConfig Config { get; set; } = new();
    private ZeLmsFixConfig? Options => Config.EnableCustomizations ? Config : null;

    private bool TankEnabled => Options?.TankChanges == true;
    private bool MechEnabled => Options?.MechChanges == true;
    private bool SoldierEnabled => Options?.SoldierChanges == true;

    public void OnConfigParsed(ZeLmsFixConfig config) => Config = config;
}
