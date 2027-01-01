# CS2 ZE Last Man Standing Fix

**ZeLmsFix** is a CounterStrikeSharp server plugin for the [P edition of Last Man Standing](https://steamcommunity.com/sharedfiles/filedetails/?id=3353304489) (`ze_last_man_standing_p`). It fixes stage progression, items, vehicles, collisions and HUDs in CS2 Zombie Escape.

## Choose an edition

**Install one edition.** Both use the same DLL path, configuration format and [map fixes](FIXES.md). Only the tank controls and version identifier differ.

| Download | Tank controls | Source |
| --- | --- | --- |
| **[91][r91] (recommended)** | Thrust adapts to speed and slope. In close view, tap to aim precisely or hold to turn faster. Releasing the steering key briefly brakes the turn. | [main][main] |
| [67][r67] | Keeps the earlier thrust, hill assist and steering impulses. | [pfix.67][old] |

Both editions include gameplay and visual changes. **Optional changes are enabled by default.** Review [Customizations](CUSTOMIZATIONS.md) before installing, especially Summoner gates, Predator jumps, Shockwave push strength, Alma's disarm behavior and sentry damage. The guide also identifies built-in changes that remain active when you turn off optional settings.

## Installation

1. Start with a working CS2 Zombie Escape server running Metamod:Source and CounterStrikeSharp with .NET 10 support. Stage migration requires a CS2Fixes build that provides `cs2f_mapmigrations_20260922`. Check [compatibility](#compatibility) before installing.
2. Download `ZeLmsFix-pfix.91.zip` or `ZeLmsFix-pfix.67.zip` from the release assets. Stop the server and back up the previous plugin outside the plugins directory.
3. Extract the ZIP into `game/csgo/`. The DLL should be at the path below.
4. Start the server, load `ze_last_man_standing_p` and run `css_plugins list` in the server console. Check for exactly one ZeLmsFix entry with version `1.1.2-pfix.91` or `1.1.2-pfix.67`.

```text
game/csgo/addons/counterstrikesharp/plugins/ZeLmsFix/ZeLmsFix.dll
```

To switch editions or roll back, stop the server, replace the DLL, then restart and reload the map. To uninstall, remove the plugin while the server is stopped and start with a fresh map. No client downloads, map repacking or Stripper configuration are required.

## Configuration

CounterStrikeSharp creates this file on first load. The release ZIP contains only the DLL, so updating preserves your configuration.

```text
game/csgo/addons/counterstrikesharp/configs/plugins/ZeLmsFix/ZeLmsFix.json
```

Use `TankChanges`, `MechChanges` and `SoldierChanges` to restore the map's original behavior for each group independently. All three default to `true`. Setting `EnableCustomizations` to `false` disables all [22 options](CUSTOMIZATIONS.md), including the three groups and their fixes, while preserving individual values.

Map fixes such as the [stage 5 lower-floor teleport](FIXES.md#stage5-lower-teleport) stay active. See the [default JSON](ZeLmsFix.example.json) and [instructions for applying changes](CUSTOMIZATIONS.md#configuration).

## Compatibility

- **Map edition.** The plugin checks the exact map name. It targets Workshop item `3353304489` only. The standard edition of LMS is unsupported. Map updates can change entity names, Hammer IDs, assets or coordinates. Test stage selection, items and endings on a separate server after updates.
- **Stage migration.** On this map the plugin sets `cs2f_mapmigrations_20260922` to `1` if the variable exists. On unload or map end it restores the saved value if its override is still active. No map-specific configuration is needed. If the variable is missing, warmup, stage selection and spawn routing may behave incorrectly.
- **Particle HUDs.** The 16 English objective overlays, dynamic countdowns and immediate red/blue title replacement require the exact Linux x64 binaries below, particle message ID `145` and matching map emitters. Keep the [binary checks](src/ZeLmsFix/ZeLmsFixPlugin.Countdowns.cs#L353-L380) in place. A matching API version alone does not establish compatibility.
- **Fallback behavior.** If particle binding fails, the plugin leaves native countdowns in place and uses the regular title path. Objectives or digits may be missing, and the choice prompt may overlap the answer. Other fixes remain active. Map tips or other plugins can also briefly cover item HUDs that share the hint channel.

| Linux x64 file | SHA-256 |
| --- | --- |
| `libnetworksystem.so` | `C8581E9699ADD928EE3CB6D618DACB0036152FCF90A84E7007355BD14F52711A` |
| `counterstrikesharp.so` | `25EBEEC1A6A7C1D37E7FC759F11A9B03182672F51D7CA5F241DAB8B99E8F859C` |

## Build

Check out tag `91` or `67` and run the following command from the repository root. The release packages were built with .NET SDK 10.0.405. The project targets `net10.0` and references `CounterStrikeSharp.API` 1.0.381.

```sh
dotnet build src/ZeLmsFix/ZeLmsFix.csproj -c Release -p:DebugType=None -p:DebugSymbols=false
```

The build produces `src/ZeLmsFix/bin/Release/net10.0/ZeLmsFix.dll`.

## Reporting issues

Include the edition, commit if known, stage, mode, server build, CounterStrikeSharp version and steps to reproduce. For display issues, include your resolution and a screenshot. Remove sensitive information from logs before sharing them.

[r91]: https://github.com/harennie/CS2-ZE-LastManStanding-Fix/releases/tag/91
[r67]: https://github.com/harennie/CS2-ZE-LastManStanding-Fix/releases/tag/67
[main]: https://github.com/harennie/CS2-ZE-LastManStanding-Fix/tree/main
[old]: https://github.com/harennie/CS2-ZE-LastManStanding-Fix/tree/pfix.67
