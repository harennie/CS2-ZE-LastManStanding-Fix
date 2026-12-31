using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;

namespace ZeLmsFix;

public sealed partial class ZeLmsFixPlugin
{
    private void LoadAmmoFix()
    {
        var zones = new[] { "weap_filters", "heli_weap_filters", "core_weap_filters", "blueending_weap_filters" };
        var filters = new CHandle<CBaseEntity>?[zones.Length];
        RegisterListener<Listeners.OnMapEnd>(() => Array.Clear(filters));

        // TestActivator fires OnPass synchronously. Only accept the filter and weapon being tested.
        CBaseEntity? activeFilter = null, candidate = null;
        bool passed = false;
        RegisterOutput("filter_multi", "OnPass", (_, _, activator, caller, _, _) =>
        {
            if (activeFilter != null && caller?.Handle == activeFilter.Handle && activator?.Handle == candidate?.Handle)
                passed = true;
            return HookResult.Continue;
        });

        RegisterOutput("logic_timer", "OnTimer", (_, _, _, caller, _, _) =>
        {
            int zone = caller?.Entity?.Name switch
            {
                "w_ammo_timer" => 0,
                "heli_w_ammo_timer" => 1,
                "core_w_ammo_timer" => 2,
                "blueending_w_ammo_timer" => 3,
                _ => -1
            };
            if (zone < 0 || Server.MapName != Map || activeFilter != null ||
                FindEntity("filter_multi", zones[zone], ref filters[zone]) is not { } filter)
                return HookResult.Continue;

            // Preserve the map's moving proximity filters and 128-weapon cap without 128 world scans.
            int remaining = 128;
            activeFilter = filter;
            try
            {
                foreach (var weapon in Utilities.FindAllEntitiesByDesignerName<CBaseEntity>("weapon_"))
                {
                    if (!weapon.IsValid || !weapon.DesignerName.StartsWith("weapon_", StringComparison.Ordinal))
                        continue;
                    candidate = weapon;
                    passed = false;
                    filter.AcceptInput("TestActivator", weapon, filter);
                    if (!passed || !weapon.IsValid)
                        continue;
                    weapon.AcceptInput("SetAmmoAmount", weapon, filter, "999");
                    weapon.AcceptInput("AddContext", weapon, filter, "hasAmmo:1");
                    weapon.AddEntityIOEvent("RemoveContext", weapon, filter, "hasAmmo", 0.01f);
                    if (--remaining == 0)
                        break;
                }
            }
            finally
            {
                activeFilter = candidate = null;
            }
            return HookResult.Handled;
        });
    }
}
