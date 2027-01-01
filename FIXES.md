# 修复清单 / Fixes

[安装与兼容性 / Installation](README.md) · [玩法、保护范围与显示调整 / Customizations](CUSTOMIZATIONS.md)

两版共享以下修复。部分处理同时改变玩法或画面，详见[非必要改动](CUSTOMIZATIONS.md)。下列源码位置对应本次发布快照。
Both editions share these repairs. See [Customizations](CUSTOMIZATIONS.md) for the gameplay and presentation choices that go with them.

## 关卡与载具 / Stages and vehicles

| 项目 / Feature | 实际效果 | Behavior | 源码 / Code |
| --- | --- | --- | --- |
| 地图加载 / Map load | 在地图读取关卡计数前启用兼容变量，卸载或换图时有条件恢复。第一至四关按各自默认状态初始化分路墙、梯子和传送带。 | Sets the migration cvar before level selection and conditionally restores it. Applies the correct starting state to route walls, ladders and conveyor brushes in stages 1–4. | [StageFlow 16-33](src/ZeLmsFix/ZeLmsFixPlugin.StageFlow.cs#L16-L33)<br>[StageFlow 66-73](src/ZeLmsFix/ZeLmsFixPlugin.StageFlow.cs#L66-L73)<br>[StageFlow 486-507](src/ZeLmsFix/ZeLmsFixPlugin.StageFlow.cs#L486-L507) |
| 第一关 / Stage 1 | 保留吊箱的按 E 交互，释放时同步处理箱体和外观模型，避免机械狗箱子下落夹人。 | Preserves use on the hanging crate and makes both the body and model passable when released. | [PortalAndDig 91-103](src/ZeLmsFix/ZeLmsFixPlugin.PortalAndDig.cs#L91-L103) |
| 第二关 / Stage 2 | 缩小室外推力区只推开玩家，缩小留给内部传送。风柱粒子对准推力方向。 | Leaves shrinking to the inner teleporters. Aligns the wind effect with the push. | [StageFlow 194-199](src/ZeLmsFix/ZeLmsFixPlugin.StageFlow.cs#L194-L199)<br>[MapPresentation 477-492](src/ZeLmsFix/ZeLmsFixPlugin.MapPresentation.cs#L477-L492) |
| 第三关 / Stage 3 | 救援车启动时让 Alex 镜头的门和按钮可以穿过，避免拖住乘客。 | Makes the two trailing Alex camera components passable during rescue. | [StageFlow 539-552](src/ZeLmsFix/ZeLmsFixPlugin.StageFlow.cs#L539-L552)<br>[PortalAndDig 199-209](src/ZeLmsFix/ZeLmsFixPlugin.PortalAndDig.cs#L199-L209) |
| 第四关 / Stage 4 | 第三个按钮从墙面移出 6 单位，避免使用射线先撞墙。 | Moves the third button six units away from the wall so the use trace can reach it. | [StageFlow 333-343](src/ZeLmsFix/ZeLmsFixPlugin.StageFlow.cs#L333-L343) |
| 第五关机械狗空投 / Stage 5 Jugger drop | 让玩家能穿过吊箱和外观模型，防止落下时压死人或把人卡住。保留箱子落地、破箱和机械狗生成时序。关闭定制后仍生效。 | Players can pass through the crate and its model during the drop. Ground collision, break timing and Jugger spawning are preserved even with customizations off. | [PortalAndDig 104-111](src/ZeLmsFix/ZeLmsFixPlugin.PortalAndDig.cs#L104-L111)<br>[PortalAndDig 324-368](src/ZeLmsFix/ZeLmsFixPlugin.PortalAndDig.cs#L324-L368) |
| 第五关 / Stage 5 | 两段核心外壳缺少有效碰撞时，按对应模型补随动碰撞。验证尺寸后才移除错误占位。 | Restores moving collision for two core shell segments when bounds are missing. Validates the replacement before retiring an error placeholder. | [CoreShell 29-111](src/ZeLmsFix/ZeLmsFixPlugin.CoreShell.cs#L29-L111) |
| 坦克控制 / Tank state | 切换视角时同步 W/S、推进器和炮管。处理抢先登车被锁、离坡不复位、下车朝向和僵尸神器身份丢失。 | Resynchronizes held movement and gun controls across views. Handles early boarding, ramp exit, exit aim and zombie role restoration. | [Tank91 293-480](https://github.com/harennie/CS2-ZE-LastManStanding-Fix/blob/91/src/ZeLmsFix/ZeLmsFixPlugin.Tank.cs#L293-L480)<br>[Tank67 200-372](https://github.com/harennie/CS2-ZE-LastManStanding-Fix/blob/67/src/ZeLmsFix/ZeLmsFixPlugin.Tank.cs#L200-L372) |
| 炮弹 / Shells | 坦克和机甲炮弹擦斜墙偏转时补测墙面接触，触发该弹原有爆炸并停止继续滑动。 | Checks for wall contact after deflection and fires the original explosion logic for that tank or mech shell. | [ArtifactEffects 14-23](src/ZeLmsFix/ZeLmsFixPlugin.ArtifactEffects.cs#L14-L23)<br>[ArtifactEffects 264-282](src/ZeLmsFix/ZeLmsFixPlugin.ArtifactEffects.cs#L264-L282)<br>[ArtifactEffects 306-324](src/ZeLmsFix/ZeLmsFixPlugin.ArtifactEffects.cs#L306-L324) |

<a id="stage5-lower-teleport"></a>
### 第五关下层传送 / Stage 5 lower-floor teleport

**普通 5 和 EX5 都有这项修复，关闭 `EnableCustomizations` 后仍生效。** 原图在升降台到顶后向 `stage_5_lower_teleport` 写入 `filtername nada`，尝试移除阵营限制。实测传送区开启时仍绑定 `team_filter_zombies`，同一区域的僵尸能被送走，人类却留在下层。

| 计时起点 / Reference | 原图时段 / Window | 修复后的行为 / Result |
| --- | --- | --- |
| 按下升降按钮 / Lift button pressed | +20–21 s | 保留原图的僵尸传送，人类不受影响。The earlier zombie-only teleport stays unchanged. |
| 升降台首次到顶 / Lift first reaches the top | +16.5–18 s、+21.5–23 s | 两次均将下层范围内的人类和僵尸送至通道。Both windows send humans and zombies in the lower zone to the corridor. |

原传送区只覆盖 Z 9216–9728，漏掉了较高的平台。[插件](src/ZeLmsFix/ZeLmsFixPlugin.StageFlow.cs#L130-L161)在后两次窗口复用已停用的较高传送区（Hammer 421），清空过滤器名称及实体引用，覆盖下层平台。落点沿用原通道坐标 `(4632, 5016, 10864)`，使用独立目标，保留上层入口的轮换落点。

**This fix applies to normal and EX stage 5 even with customizations disabled.** The map sends `filtername nada` to clear the team restriction, but the active trigger still references `team_filter_zombies`. Humans in the same area were left behind. The original trigger also spans only Z 9216–9728, missing raised platforms. During the two later windows the plugin reuses the taller, now idle trigger (Hammer 421), clears both the filter name and the entity reference, and covers the lower platforms. A separate target at the original corridor coordinates keeps the upper gate’s rotating destinations intact.

## 角色与神器 / Roles and items

| 项目 / Feature | 实际效果 | Behavior | 源码 / Code |
| --- | --- | --- | --- |
| 拾取 / Pickup | 先清装再拾取，防止后到的清枪指令删掉僵尸神器及其子实体。机械狗持枪拾取时避免误丢当前枪，并清除旧刀引用。 | Orders zombie inventory removal before pickup. Clears stale knife references on Jugger pickup while keeping the active gun and view intact. | [Main 203-222](src/ZeLmsFix/ZeLmsFixPlugin.cs#L203-L222)<br>[HumanSuits 107-148](src/ZeLmsFix/ZeLmsFixPlugin.HumanSuits.cs#L107-L148) |
| 跳扑狗 / Jumper | 将扑击交回原中继，按当前持有者的位置和朝向重置推力区。 | Uses the original pounce relay and aligns its push volume to the current wearer. | [Main 122-148](src/ZeLmsFix/ZeLmsFixPlugin.cs#L122-L148)<br>[Main 292-303](src/ZeLmsFix/ZeLmsFixPlugin.cs#L292-L303) |
| Alex | 按计数器的实际值更新招式文字和触发攻击，保留地图的禁用与冷却判断。 | Reads the selected attack from the counter for both the label and the attack, respecting disabled and cooldown states. | [Main 224-273](src/ZeLmsFix/ZeLmsFixPlugin.cs#L224-L273) |
| 女鬼 / Alma | 无有效人类时阻止空放。修正打断和多人抬升时序。死亡、破皮、传送或中断时取消残留处决并释放受害者。 | Requires a valid CT, handles simultaneous lifts and cancels stale executions on interruption, death, suit break or teleport. | [Alma 51-171](src/ZeLmsFix/ZeLmsFixPlugin.Alma.cs#L51-L171)<br>[Alma 192-220](src/ZeLmsFix/ZeLmsFixPlugin.Alma.cs#L192-L220)<br>[Alma 257-307](src/ZeLmsFix/ZeLmsFixPlugin.Alma.cs#L257-L307) |
| 铁血 / Predator | 空能量时避免锁死回复，避免上次隐身的延迟显形影响下一次。修复自爆笑声位置和破甲时误定身攻击者。 | Prevents zero-energy recharge lock and stale decloak timers. Moves the laugh with the wearer and avoids freezing the armor breaker. | [Main 104-121](src/ZeLmsFix/ZeLmsFixPlugin.cs#L104-L121)<br>[Main 178-201](src/ZeLmsFix/ZeLmsFixPlugin.cs#L178-L201)<br>[ArtifactEffects 153-164](src/ZeLmsFix/ZeLmsFixPlugin.ArtifactEffects.cs#L153-L164) |
| 等离子炮 / Plasma | 将伤害区绑定到对应弹体，命中、碰撞或回收时同步清理。 | Pairs each damage brush with the correct projectile and cleans up both on impact or removal. | [ArtifactEffects 403-438](src/ZeLmsFix/ZeLmsFixPlugin.ArtifactEffects.cs#L403-L438) |
| 蚁狮与浮游 / Antlion and Freezer | 恢复钻地隐藏、出土显形、钻地与飞行音效，结束飞行时停音。修正冰冻攻击后的飞行动画循环。 | Repairs burrow visibility, dig and flight sounds, flight stop and the Freezer idle loop after firing. | [PortalAndDig 225-269](src/ZeLmsFix/ZeLmsFixPlugin.PortalAndDig.cs#L225-L269)<br>[MapPresentation 134-140](src/ZeLmsFix/ZeLmsFixPlugin.MapPresentation.cs#L134-L140) |
| 机甲 / Mech | 火焰与机枪持续动画切换时停止上一招。破甲时定身正确对象。机甲、机械狗按持有者与实体配对处理破损和免抓清理。 | Stops the previous sustained attack when switching. Resolves the right target on armor break. Tracks mech and Jugger owners through renames for death or release and filter cleanup. | [HumanSuits 23-89](src/ZeLmsFix/ZeLmsFixPlugin.HumanSuits.cs#L23-L89)<br>[HumanSuits 200-239](src/ZeLmsFix/ZeLmsFixPlugin.HumanSuits.cs#L200-L239)<br>[HumanSuits 334-364](src/ZeLmsFix/ZeLmsFixPlugin.HumanSuits.cs#L334-L364) |
| 镜头 / Cameras | 机甲丢刀时保留仍在使用的镜头，退装后复位机甲与 Alex 的镜头按钮，避免黑屏或挡住交互。 | Keeps the active mech camera through a knife drop and resets mech or Alex camera buttons when released. | [HumanSuits 288-325](src/ZeLmsFix/ZeLmsFixPlugin.HumanSuits.cs#L288-L325) |
| 支援 / Support | 按持有和落地状态校正高斯、M60、地雷及按钮的相对高度。地雷按持枪者标记回收，兼容机械狗与天选身份。 | Corrects Gauss, M60 and mine attachment heights. Uses carrier context for mine recovery through Jugger and chosen role changes. | [ArtifactEffects 25-113](src/ZeLmsFix/ZeLmsFixPlugin.ArtifactEffects.cs#L25-L113)<br>[ArtifactEffects 325-332](src/ZeLmsFix/ZeLmsFixPlugin.ArtifactEffects.cs#L325-L332) |
| 高斯与风枪 / Gauss and Thundergun | 伤害启用前同步高斯射线，风枪声音跟随射手，风环跟随弹体并在停止后清理。 | Syncs Gauss damage to the beam before activation. Restores the firing sound and follows the moving Thundergun shot with rings that stop when it stalls. | [ArtifactEffects 174-231](src/ZeLmsFix/ZeLmsFixPlugin.ArtifactEffects.cs#L174-L231)<br>[ArtifactEffects 334-348](src/ZeLmsFix/ZeLmsFixPlugin.ArtifactEffects.cs#L334-L348)<br>[ArtifactEffects 380-390](src/ZeLmsFix/ZeLmsFixPlugin.ArtifactEffects.cs#L380-L390) |
| 零重力枪 / Zero gravity | 修正喷流朝向，防止交互按钮挡人。 | Aligns the jet and makes its button passable. | [MapPresentation 141-152](src/ZeLmsFix/ZeLmsFixPlugin.MapPresentation.cs#L141-L152)<br>[StageFlow 344-347](src/ZeLmsFix/ZeLmsFixPlugin.StageFlow.cs#L344-L347) |
| 传送门 / Portals | 按编号清理传送枪旧出口和测量实体。巫师门计数到上限时仅清理对应那一扇的辅助实体。 | Cleans up the correct portal destination and movement tracker. Retires individual Summoner gate helpers by instance. | [PortalAndDig 54-75](src/ZeLmsFix/ZeLmsFixPlugin.PortalAndDig.cs#L54-L75) |
| 士兵和炮台 / Soldier and sentry | 士兵瞄准回收核对归属，防止收错。天选者仍可回收自己的炮台。 | Pairs soldiers with their own recall controls and preserves sentry recall after selection. | [SoldierAndTurret 136-172](src/ZeLmsFix/ZeLmsFixPlugin.SoldierAndTurret.cs#L136-L172)<br>[SoldierAndTurret 189-198](src/ZeLmsFix/ZeLmsFixPlugin.SoldierAndTurret.cs#L189-L198) |
| 补弹 / Ammo | 四种补弹区按地图原过滤器一次遍历武器，每次最多处理 128 件，合格武器补至 999。 | Scans once per ammo pulse using the four original zone filters. Keeps the 128-weapon limit and refills eligible weapons to 999. | [Ammo 9-66](src/ZeLmsFix/ZeLmsFixPlugin.Ammo.cs#L9-L66) |

## 地图 HUD / Map HUD

| 项目 / Feature | 实际效果 | Behavior | 源码 / Code |
| --- | --- | --- | --- |
| 单次标题 / Titles | 恢复关卡、模式、通关和核心剧情粒子的选帧和可见性，保留地图触发条件。 | Restores stage, mode, completion and core overlay frames on the map's own events. | [MapPresentation 217-332](src/ZeLmsFix/ZeLmsFixPlugin.MapPresentation.cs#L217-L332) |
| 倒计时 / Timers | 同步四组短倒计时、十位和个位及总钟。新加入者补发当前状态。天选红蓝结果撤掉旧问题。 | Tracks four short countdowns, both digits and the total clock. Sends current state to new viewers. Red and blue choices retire the old question. | [Countdowns 45-215](src/ZeLmsFix/ZeLmsFixPlugin.Countdowns.cs#L45-L215)<br>[Countdowns 260-338](src/ZeLmsFix/ZeLmsFixPlugin.Countdowns.cs#L260-L338) |
| 英文目标 / Objectives | 用原图 16 张英文粒子，按原实体启停和选帧。门按钮、目标切换、回合结束和卸载分别处理。 | Uses all 16 English objective frames, following the native emitter through door presses, replacement, round end and unload. | [Countdowns 12-39](src/ZeLmsFix/ZeLmsFixPlugin.Countdowns.cs#L12-L39)<br>[Countdowns 194-212](src/ZeLmsFix/ZeLmsFixPlugin.Countdowns.cs#L194-L212)<br>[Countdowns 278-338](src/ZeLmsFix/ZeLmsFixPlugin.Countdowns.cs#L278-L338)<br>[MapPresentation 334-356](src/ZeLmsFix/ZeLmsFixPlugin.MapPresentation.cs#L334-L356) |
| 第五关三路支援 / Stage 5 support objectives | 东、南、西三路支援中继触发时，及时选择原图英文目标。开关门和超时只清除同方向提示。 | Selects the original East, South and West reinforcement overlays when the one-shot relays trigger. Door use and expiry clear only the objective for their own direction. | [MapPresentation 101-134](src/ZeLmsFix/ZeLmsFixPlugin.MapPresentation.cs#L101-L134) |
