# CS2 ZE Last Man Standing Fix

**ZeLmsFix** · CounterStrikeSharp server plugin for [ze_last_man_standing_p](https://steamcommunity.com/sharedfiles/filedetails/?id=3353304489) · 仅适配工坊 P 版

Fixes stage progression, items, vehicles, collisions and map HUDs. Both editions also include gameplay and visual changes. See [Customizations / 非必要改动](CUSTOMIZATIONS.md) and [Fixes / 故障修复](FIXES.md) before installing.

两版都包含关卡、神器、载具、碰撞和 HUD 修复，也都保留了玩法调整与额外提示。**请先看[非必要改动清单](CUSTOMIZATIONS.md)**，尤其是巫师留门、铁血强化跳、Push 狗、女鬼缴械和哨戒炮台。可选改动默认开启，可用总开关或逐项关闭。[第五关下层传送](FIXES.md#stage5-lower-teleport)修复了原图未能解除的阵营过滤，不受开关影响。

| Download / 下载 | Tank controls / 坦克驾驶 | Source / 源码 |
| --- | --- | --- |
| **[91][r91]** | Speed feedback, progressive close-view aim and braking on release. 速度反馈控制，近瞄轻点微调、长按加速、松手制动。 | [main][main] |
| [67][r67] | Earlier thrust, hill assist and steering impulses. 保留旧版推进、爬坡辅助和转向脉冲。 | [pfix.67][old] |

67 and 91 share all other fixes. Both install as `ZeLmsFix.dll`. **Install one only.** The branch number identifies the control scheme. The release tags pin the exact source.

67 同步包含后续公共修复。两版只有驾驶实现和版本标识不同，安装路径相同，**二选一**。需要复现某次构建时请使用对应发布标签。

## Installation / 安装

1. Start with a working CS2 ZE server running Metamod:Source and CounterStrikeSharp with .NET 10 support. The project targets `net10.0` and references `CounterStrikeSharp.API 1.0.381`. For stage migration use CS2Fixes with `cs2f_mapmigrations_20260922`. Read the [compatibility notes](#compatibility) below.
2. Download `ZeLmsFix-pfix.91.zip` or `ZeLmsFix-pfix.67.zip` from the release assets. Stop the server for installation and back up the existing plugin outside the plugins directory.
3. Extract the ZIP into `game/csgo/`. Check the path below. Start the server, load `ze_last_man_standing_p` and run `css_plugins list` in the server console. Look for one ZeLmsFix entry with the selected version.
4. To switch or roll back, replace the DLL while stopped and load the map afresh. Removing the plugin and restarting with a fresh map removes its changes. No extra client download, map repack or Stripper configuration is required.

1. 先准备能正常运行 ZE 的 CS2 服务器、Metamod:Source 和支持 .NET 10 的 CounterStrikeSharp。编译引用 `CounterStrikeSharp.API 1.0.381`。选关兼容功能依赖提供对应变量的 CS2Fixes，详见下方说明。
2. 从 Release 的 Assets 下载 **ZeLmsFix 开头的安装包**。停服后将旧插件备份到插件目录外。
3. 将 ZIP 解压到 `game/csgo/`，确认下列路径。开服载入 P 图，在服务端控制台执行 `css_plugins list`，应只看到一个 ZeLmsFix，版本尾号与所选包一致。
4. 换版或回退时停服替换 DLL，再重新加载地图。移除插件后重新开图即可撤销改动。无需新增客户端资源、重打地图或另装 Stripper 配置。

```text
game/csgo/addons/counterstrikesharp/plugins/ZeLmsFix/ZeLmsFix.dll
```

## Configuration / 配置

`game/csgo/addons/counterstrikesharp/configs/plugins/ZeLmsFix/ZeLmsFix.json`

CounterStrikeSharp creates this file on first load. Options default to `true`. Set `EnableCustomizations` to `false` for the map's behavior on the [19 listed options](CUSTOMIZATIONS.md). Other fixes stay enabled. [Default JSON](ZeLmsFix.example.json)

首次加载自动生成配置。默认全开。将 `EnableCustomizations` 设为 `false` 可关闭[清单中的 19 项定制](CUSTOMIZATIONS.md)，其他修复照常生效。两版共用配置格式。修改后重启并重新载入地图，或按清单中的换图步骤生效。安装包仅含 DLL，更新时保留已有配置。[默认配置示例](ZeLmsFix.example.json)

<a id="compatibility"></a>
## Compatibility / 兼容范围

- **Map** · The plugin checks the exact map name. Entity names, Hammer IDs, assets and coordinates refer to Workshop item `3353304489`. Map updates can invalidate them. 普通版 LMS 不在适配范围。工坊更新后请在测试服复查选关、神器和结局。
- **Stage migration** · On this map the plugin sets `cs2f_mapmigrations_20260922` to `1` if present. On unload or map end it restores the saved value if its override is still in effect. 缺少该变量时跳过处理，热身、选关与出生分流可能异常。无需单独写专图配置。
- **Objectives, countdowns and red/blue title replacement** · These features depend on the exact Linux x64 binaries below, particle message ID `145` and matching map emitters. An API version alone cannot guarantee compatibility. If binding fails the plugin leaves native countdowns in place and uses the regular title path. Objective overlays may be unavailable. Digits may be missing and the question may overlap its answer. The other fixes do not require this particle binding.
- **英文目标、倒计时和红蓝标题即时替换**依赖下列 Linux x64 库的精确版本、粒子消息编号与地图实体。库更新后即使插件加载成功，也可能缺少目标提示，退回原图倒计时与普通标题流程，出现数字缺失或提问与结局短暂重叠。请保留[源码中的构建检查](src/ZeLmsFix/ZeLmsFixPlugin.Countdowns.cs#L353-L380)。更新后先在隔离环境验证。
- The 16 objective overlays use the original English artwork on supported builds. Some item HUDs share the map hint channel. 支持的构建使用原图 16 张英文目标图，部分 HUD 共用提示通道，其他插件或原图提示可能短暂覆盖它们。

| Linux x64 file / 文件 | SHA-256 |
| --- | --- |
| `libnetworksystem.so` | `C8581E9699ADD928EE3CB6D618DACB0036152FCF90A84E7007355BD14F52711A` |
| `counterstrikesharp.so` | `25EBEEC1A6A7C1D37E7FC759F11A9B03182672F51D7CA5F241DAB8B99E8F859C` |

## Build / 编译

Use the .NET 10 SDK at the root of the selected tag. 在所选标签的仓库根目录执行，发布包采用 .NET SDK 10.0.405。

```sh
dotnet build src/ZeLmsFix/ZeLmsFix.csproj -c Release -p:DebugType=None -p:DebugSymbols=false
```

Output / 输出文件　`src/ZeLmsFix/bin/Release/net10.0/ZeLmsFix.dll`

For bug reports, include the release tag, stage, mode, server build, CounterStrikeSharp version and steps to reproduce. For display issues, add the resolution and a screenshot. 反馈问题时请注明版本、关卡、模式、服务端构建、框架版本及复现步骤，显示问题请附分辨率和截图。请先移除日志中的敏感信息。

[r91]: https://github.com/harennie/CS2-ZE-LastManStanding-Fix/releases/tag/91
[r67]: https://github.com/harennie/CS2-ZE-LastManStanding-Fix/releases/tag/67
[main]: https://github.com/harennie/CS2-ZE-LastManStanding-Fix/tree/main
[old]: https://github.com/harennie/CS2-ZE-LastManStanding-Fix/tree/pfix.67
