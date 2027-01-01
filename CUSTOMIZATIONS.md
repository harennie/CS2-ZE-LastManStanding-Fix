# Customizations

[Installation and compatibility](README.md) · [Map fixes](FIXES.md) · [Default configuration](ZeLmsFix.example.json)

## Configuration

CounterStrikeSharp creates the following file the first time it loads ZeLmsFix. Edit it on each server and keep `ConfigVersion` unchanged.

```text
game/csgo/addons/counterstrikesharp/configs/plugins/ZeLmsFix/ZeLmsFix.json
```

- **Master switch.** Set `EnableCustomizations` to `false` to return all 19 options below to the map's behavior. Your individual settings are preserved. [Built-in behavior](#built-in-behavior) and [map fixes](FIXES.md) remain active.
- **Individual switches.** With the master switch on, set any option to `false` to disable it. The master switch and all individual options default to `true`, including keys missing from older configurations.
- **Tank controls.** Both editions use the same configuration format. Edition 91 reads `TankDrive91` and edition 67 reads `TankDrive67`. Both use `TankTerrainAssist` for step climbing and rollover recovery.
- **Trade-offs.** Disabling protection or dimming can bring back crush damage, trapping or bright flashes.

To apply changes, restart the server and load a fresh map. To apply them without a restart, switch away from LMS P, edit the file, run `css_plugins reload ZeLmsFix` in the server console, then load LMS P again. Existing entities can retain earlier changes until the map reloads.

This example restores the original Predator jump and Shockwave push strength while leaving other options at their defaults.

```json
{
  "EnableCustomizations": true,
  "PredatorJumpBoost": false,
  "ShockwaveBoost": false,
  "ConfigVersion": 1
}
```

## Optional settings

| ID and key | Feature | When enabled | Source |
| --- | --- | --- | --- |
| 01 `TankDrive91` | Tank driving, 91 | Adjusts thrust to movement and slope with no fixed target speed limit in either direction. Release to coast or press the opposite key to brake. Far-view steering targets 50°/s. Close-view steering ramps from about 6°/s to 26°/s and briefly brakes on release. | [Tank91 66-168](https://github.com/harennie/CS2-ZE-LastManStanding-Fix/blob/91/src/ZeLmsFix/ZeLmsFixPlugin.Tank.cs#L66-L168) |
| 02 `TankDrive67` | Tank driving, 67 | Uses the earlier thrust sequence with a 1.5× drive multiplier, 2× assist on qualifying low-speed outdoor climbs and ±1.15 steering impulses. | [Tank67 42-83](https://github.com/harennie/CS2-ZE-LastManStanding-Fix/blob/67/src/ZeLmsFix/ZeLmsFixPlugin.Tank.cs#L42-L83)<br>[Tank67 179-193](https://github.com/harennie/CS2-ZE-LastManStanding-Fix/blob/67/src/ZeLmsFix/ZeLmsFixPlugin.Tank.cs#L179-L193) |
| 03 `TankTerrainAssist` | Tank terrain assist | Checks ground support and clearance before climbing steps up to 43 units high. Apply throttle to right a tank that has rolled onto its side or roof. | [Tank91 219-270](https://github.com/harennie/CS2-ZE-LastManStanding-Fix/blob/91/src/ZeLmsFix/ZeLmsFixPlugin.Tank.cs#L219-L270)<br>[Tank67 120-173](https://github.com/harennie/CS2-ZE-LastManStanding-Fix/blob/67/src/ZeLmsFix/ZeLmsFixPlugin.Tank.cs#L120-L173) |
| 07 `SummonerDeathGates` | Summoner death | Existing gates usually remain after death, with the exit one unit above the death position. Death inside `stage2_afk_teleport` clears the gates even when that evacuation trigger is disabled. | [PortalAndDig 176-193](src/ZeLmsFix/ZeLmsFixPlugin.PortalAndDig.cs#L176-L193)<br>[PortalAndDig 279-291](src/ZeLmsFix/ZeLmsFixPlugin.PortalAndDig.cs#L279-L291) |
| 08 `SummonerStageCleanup` | Summoner gate cleanup | Keeps gates during stage 2 evacuation. Clears them when the stage 3 rescue vehicles depart and when the Chosen One is selected after stage 5 core destruction. Includes casts still in the 0.75-second delay. | [PortalAndDig 150-173](src/ZeLmsFix/ZeLmsFixPlugin.PortalAndDig.cs#L150-L173)<br>[PortalAndDig 195-220](src/ZeLmsFix/ZeLmsFixPlugin.PortalAndDig.cs#L195-L220)<br>[PortalAndDig 293-312](src/ZeLmsFix/ZeLmsFixPlugin.PortalAndDig.cs#L293-L312) |
| 09 `SummonerGateVisuals` | Summoner gate appearance | A horizontal dark disc and purple rim follow the portal. Their diameters are approximately 94 and 108 units. The teleport area stays the same. | [PortalAndDig 370-434](src/ZeLmsFix/ZeLmsFixPlugin.PortalAndDig.cs#L370-L434) |
| 10 `PredatorJumpBoost` | Predator jump | Raises the initial vertical speed from 400 to 600 on a successful jump. The map controls the animation and cooldown. | [ArtifactEffects 165-172](src/ZeLmsFix/ZeLmsFixPlugin.ArtifactEffects.cs#L165-L172) |
| 12 `ShockwaveBoost` | Shockwave push | Raises all four push speeds from 500 to 750. Keeps the P edition's 2.65–2.85 s active window and 7 s cooldown. Jumper is a separate item. | [ArtifactEffects 233-237](src/ZeLmsFix/ZeLmsFixPlugin.ArtifactEffects.cs#L233-L237) |
| 16 `TurretDamageAndSweep` | Sentry damage and sweep | Each hit on a zombie deals 500 damage and ignores armor. The original damage volume sweeps horizontally with the turret. | [SoldierAndTurret 51-72](src/ZeLmsFix/ZeLmsFixPlugin.SoldierAndTurret.cs#L51-L72)<br>[SoldierAndTurret 123-134](src/ZeLmsFix/ZeLmsFixPlugin.SoldierAndTurret.cs#L123-L134) |
| 17 `TurretRecallDelay` | Sentry recall | Blocks recall with `E` for one real-time second after deployment, regardless of game speed. | [SoldierAndTurret 175-197](src/ZeLmsFix/ZeLmsFixPlugin.SoldierAndTurret.cs#L175-L197) |
| 18 `HideTurretFlash` | Sentry flash | Hides the muzzle flash. Disable this option to keep the flash while the sweep uses a separate marker. | [SoldierAndTurret 75-108](src/ZeLmsFix/ZeLmsFixPlugin.SoldierAndTurret.cs#L75-L108) |
| 20 `PortalGunOffset` | Portal gun | Places the launcher 64 units forward, 16 right and 40 up from the gun. Disable this option to restore the original position 40 units directly above the gun. Old portal destinations and trackers are still cleaned up. | [ArtifactEffects 239-261](src/ZeLmsFix/ZeLmsFixPlugin.ArtifactEffects.cs#L239-L261) |
| 24 `AlexContainerProtection` | Alex room spawn | Once the stage 3 spawn is active, zombies inside the container are protected from human weapon damage to their bodies. Item hitboxes and map damage remain active. Predator self-destruction identifies the player by knife ownership. | [StageFlow 200-208](src/ZeLmsFix/ZeLmsFixPlugin.StageFlow.cs#L200-L208)<br>[StageFlow 223-260](src/ZeLmsFix/ZeLmsFixPlugin.StageFlow.cs#L223-L260)<br>[StageFlow 483-484](src/ZeLmsFix/ZeLmsFixPlugin.StageFlow.cs#L483-L484) |
| 26 `RescueFlightPath` | Stage 4 rescue flight | Moves the helicopter's fifth waypoint so it climbs beside the raised warhead on the rescue route. | [StageFlow 178-185](src/ZeLmsFix/ZeLmsFixPlugin.StageFlow.cs#L178-L185) |
| 28 `GateAntiCrush` | Descending gates | Pauses a closing gate to free a trapped player, then resumes closing once the player moves clear. Applies only to vertical, unparented, zero-damage gates without forced closing. | [StageFlow 349-427](src/ZeLmsFix/ZeLmsFixPlugin.StageFlow.cs#L349-L427) |
| 29 `LiftAntiCrush` | Lifts | Blocks crush damage and tries to move a trapped rider to safety on the descending stage 2 energy lift and selected tubes in normal stage 3. | [StageFlow 209-214](src/ZeLmsFix/ZeLmsFixPlugin.StageFlow.cs#L209-L214)<br>[StageFlow 428-481](src/ZeLmsFix/ZeLmsFixPlugin.StageFlow.cs#L428-L481) |
| 39 `DimSelectionBlast` | Selection blast | Removes bright flares and adjusts the white screen fade's opacity, duration and hold time. Preserves the explosion sound and screen shake. | [MapPresentation 159-188](src/ZeLmsFix/ZeLmsFixPlugin.MapPresentation.cs#L159-L188)<br>[MapPresentation 412-440](src/ZeLmsFix/ZeLmsFixPlugin.MapPresentation.cs#L412-L440)<br>[MapPresentation 512-525](src/ZeLmsFix/ZeLmsFixPlugin.MapPresentation.cs#L512-L525) |
| 40 `DimEndingPulses` | Ending pulses | Starts the main light pulses and the blue blast partway through their animations. The factors 0.60 and 0.35 control particle start times. The brightness change varies by particle. | [MapPresentation 191-212](src/ZeLmsFix/ZeLmsFixPlugin.MapPresentation.cs#L191-L212) |
| 41 `BlueCoreEffect` | Blue core effect | Replaces effect 047 and its dynamic light with pairs of effects 048 and 049. Places eight pairs at height offset 0, four at 300 and four at 600. | [MapPresentation 493-510](src/ZeLmsFix/ZeLmsFixPlugin.MapPresentation.cs#L493-L510) |

## Built-in behavior

These changes stay active even when `EnableCustomizations` is `false`. The [stage 5 lower-floor teleport](FIXES.md#stage5-lower-teleport) also stays active because the map fails to clear its team filter.

| Feature | Behavior | Source |
| --- | --- | --- |
| Tank hull | Uses the standard LMS hull collision group. Players can pass through the entry button and gun pivot. Terrain collision stays active. | [StageFlow 262-295](src/ZeLmsFix/ZeLmsFixPlugin.StageFlow.cs#L262-L295)<br>[StageFlow 509-537](src/ZeLmsFix/ZeLmsFixPlugin.StageFlow.cs#L509-L537) |
| Tank contact damage | Protects living humans from the passive `slighttankhurt` trigger. Forced deaths and other damage still apply. | [StageFlow 216-221](src/ZeLmsFix/ZeLmsFixPlugin.StageFlow.cs#L216-L221) |
| South gate truck | Players can pass through the moving stage 5 supply truck. Model collision returns after the truck stops and nearby players move clear. | [StageFlow 297-331](src/ZeLmsFix/ZeLmsFixPlugin.StageFlow.cs#L297-L331) |
| Predator visibility | Twelve ticks after pickup, the plugin briefly switches to the map's translucent material to make the model visible in first person. It restores the normal material four ticks later unless the wearer has cloaked. Other players may see a brief flicker. This costs no energy. | [ArtifactHuds 28-51](src/ZeLmsFix/ZeLmsFixPlugin.ArtifactHuds.cs#L28-L51)<br>[ArtifactHuds 324-333](src/ZeLmsFix/ZeLmsFixPlugin.ArtifactHuds.cs#L324-L333) |
| Alma disarm | Keeps the lift and delayed execution. Replaces four weapon drops with forced knife selection at 0, 0.5, 1, 1.5 and 2 seconds after each victim is lifted. Victims keep their guns. | [Alma 67-82](src/ZeLmsFix/ZeLmsFixPlugin.Alma.cs#L67-L82)<br>[Alma 176-190](src/ZeLmsFix/ZeLmsFixPlugin.Alma.cs#L176-L190) |
| Jugger pickup | Removes only the old knife. The player keeps their guns and other equipment. The mech has its own inventory removal sequence. | [HumanSuits 107-147](src/ZeLmsFix/ZeLmsFixPlugin.HumanSuits.cs#L107-L147) |
| Chosen mech pilot | Recalls the mech before destruction when the pilot becomes the Chosen One. Cancels the pending teleport and explosion, removes infection protection and restores visibility and 100 HP. | [PortalAndDig 210-220](src/ZeLmsFix/ZeLmsFixPlugin.PortalAndDig.cs#L210-L220)<br>[HumanSuits 253-272](src/ZeLmsFix/ZeLmsFixPlugin.HumanSuits.cs#L253-L272) |
| Item ownership | Restricts 13 Desert Eagle item buttons to the gun owner. Bystanders cannot use them, and dropped guns cannot be activated. Restores the required item markers after selection. | [ArtifactEffects 116-149](src/ZeLmsFix/ZeLmsFixPlugin.ArtifactEffects.cs#L116-L149)<br>[ArtifactEffects 447-462](src/ZeLmsFix/ZeLmsFixPlugin.ArtifactEffects.cs#L447-L462) |
| Thundergun | Fires from the current eye position plus 48 units forward and 8 right. This corrects aim after movement and determines where shots originate near walls. | [ArtifactEffects 186-231](src/ZeLmsFix/ZeLmsFixPlugin.ArtifactEffects.cs#L186-L231) |
| Item hitboxes | Players can pass through Alma, Predator, Summoner gates, soldiers and the mech's body and arms. Damage and terrain collision still apply. Players are protected against crush damage when these entities spawn. | [PortalAndDig 104-127](src/ZeLmsFix/ZeLmsFixPlugin.PortalAndDig.cs#L104-L127)<br>[PortalAndDig 324-368](src/ZeLmsFix/ZeLmsFixPlugin.PortalAndDig.cs#L324-L368) |
| Stage order | Manual selection during warmup skips the extra stage increment. All Events keeps the route to EX1 after normal stage 5 and to the credits after EX5. The map still controls the replay after the credits. | [StageFlow 87-128](src/ZeLmsFix/ZeLmsFixPlugin.StageFlow.cs#L87-L128) |
| Alex warmup spawn | Moves Alex to one side of the warmup destination to leave room for the next zombie. | [HumanSuits 181-198](src/ZeLmsFix/ZeLmsFixPlugin.HumanSuits.cs#L181-L198) |
| Mech protection | Prevents Summoner gates from crushing the mech. Protects the body, arms and pilot from specific bridge and ladder crushes on the lower floor of stage 5. Scripted bridge deaths still apply. | [PortalAndDig 112-127](src/ZeLmsFix/ZeLmsFixPlugin.PortalAndDig.cs#L112-L127)<br>[PortalAndDig 314-321](src/ZeLmsFix/ZeLmsFixPlugin.PortalAndDig.cs#L314-L321) |
| Alma interruption | Shows everyone the remaining and total interrupts. The total is 1 plus 10 per lifted victim. The counter can share the hint area with Predator, Jugger or Alex status. | [Alma 219-255](src/ZeLmsFix/ZeLmsFixPlugin.Alma.cs#L219-L255) |
| Predator HUD | Shows the wearer a 16-segment energy bar during cloak and briefly after spending energy. Self-destruction displays a seven-second countdown in tenths of a second. | [ArtifactHuds 219-265](src/ZeLmsFix/ZeLmsFixPlugin.ArtifactHuds.cs#L219-L265) |
| Jugger HUD | Immediately shows the wearer the selected skill (`CHARGE` or `SLAM`) and both cooldowns, including shared lockouts. Core progress appears above. Map tips at 2 and 4 seconds can briefly cover the panel. | [ArtifactHuds 76-105](src/ZeLmsFix/ZeLmsFixPlugin.ArtifactHuds.cs#L76-L105)<br>[ArtifactHuds 164-213](src/ZeLmsFix/ZeLmsFixPlugin.ArtifactHuds.cs#L164-L213) |
| Alex HUD | Refreshes the selected attack for the wearer and skips placeholder text. | [ArtifactHuds 279-297](src/ZeLmsFix/ZeLmsFixPlugin.ArtifactHuds.cs#L279-L297) |
| Core charge | Extends the stage 5 hint down to Z 8192 within the same horizontal area. Uses the map's charge percentage. | [MapPresentation 391-410](src/ZeLmsFix/ZeLmsFixPlugin.MapPresentation.cs#L391-L410) |
| Short countdowns | Moves the four short captions and both digits down by 15 pixels at 1080p, scaled to screen height. `TOTAL DESTRUCTION` stays in its original position. | [Countdowns 401-410](src/ZeLmsFix/ZeLmsFixPlugin.Countdowns.cs#L401-L410) |
| Title timing | One-shot emitters start after 0.35 seconds, or one second for the warmup relay. On supported builds, a red or blue button press immediately replaces the question with a five-second result. | [MapPresentation 260-297](src/ZeLmsFix/ZeLmsFixPlugin.MapPresentation.cs#L260-L297)<br>[Countdowns 47-72](src/ZeLmsFix/ZeLmsFixPlugin.Countdowns.cs#L47-L72) |
| Supply drops | When the parachute is missing or broken, a stock umbrella canopy at 1.35× scale and eight suspension lines follow the drop. | [MapPresentation 571-647](src/ZeLmsFix/ZeLmsFixPlugin.MapPresentation.cs#L571-L647) |
| Generator objectives | Lists pending stage 5 generators in west, east, south, north order. Each completed row clears separately. Selecting the Chosen One clears the list. | [Countdowns 299-309](src/ZeLmsFix/ZeLmsFixPlugin.Countdowns.cs#L299-L309) |

## Preserved map behavior

The map controls `CHECKPOINT REACHED` and the TEAM ending's win conditions. `RESIST` and its digits can still overlap `GO GO GO`. Predator uses the map's original cloak material, which can be hard to see against some backgrounds.
