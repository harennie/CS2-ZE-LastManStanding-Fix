# Map fixes

[Installation and compatibility](README.md) · [Customizations](CUSTOMIZATIONS.md)

Both editions include these fixes. The [customization guide](CUSTOMIZATIONS.md) explains which gameplay and visual changes you can disable. Each source link points to the relevant implementation.

## Stages and vehicles

| Feature | Behavior | Source |
| --- | --- | --- |
| Map loading | Sets the migration variable before the map reads its stage counter. Restores the previous value on unload or map change if the override is still active. Initializes route walls, ladders and conveyor brushes to their intended states in stages 1–4. | [StageFlow 16-33](src/ZeLmsFix/ZeLmsFixPlugin.StageFlow.cs#L16-L33)<br>[StageFlow 66-73](src/ZeLmsFix/ZeLmsFixPlugin.StageFlow.cs#L66-L73)<br>[StageFlow 486-507](src/ZeLmsFix/ZeLmsFixPlugin.StageFlow.cs#L486-L507) |
| Stage 1 | Keeps the hanging Jugger crate usable with `E`. When released, both its physical body and visible model let players pass through. | [PortalAndDig 91-103](src/ZeLmsFix/ZeLmsFixPlugin.PortalAndDig.cs#L91-L103) |
| Stage 2 | The outer push zone only pushes players away. The inner teleporters handle shrinking. The wind effect follows the push direction. | [StageFlow 194-199](src/ZeLmsFix/ZeLmsFixPlugin.StageFlow.cs#L194-L199)<br>[MapPresentation 477-492](src/ZeLmsFix/ZeLmsFixPlugin.MapPresentation.cs#L477-L492) |
| Stage 3 | When the rescue vehicles depart, players can pass through the door and button attached to Alex's camera so neither can drag passengers off the vehicles. | [StageFlow 539-552](src/ZeLmsFix/ZeLmsFixPlugin.StageFlow.cs#L539-L552)<br>[PortalAndDig 199-209](src/ZeLmsFix/ZeLmsFixPlugin.PortalAndDig.cs#L199-L209) |
| Stage 4 | Moves the third button six units away from the wall so players can interact with it. | [StageFlow 333-343](src/ZeLmsFix/ZeLmsFixPlugin.StageFlow.cs#L333-L343) |
| Stage 5 Jugger drop | Players can pass through the falling crate and its model without being crushed or trapped. The crate still lands on the platform, spawns Jugger and breaks on the map's schedule. | [PortalAndDig 104-111](src/ZeLmsFix/ZeLmsFixPlugin.PortalAndDig.cs#L104-L111)<br>[PortalAndDig 324-368](src/ZeLmsFix/ZeLmsFixPlugin.PortalAndDig.cs#L324-L368) |
| Stage 5 core | Restores collision on two core shell sections when their bounds are missing. The collision moves with each model. The plugin checks the replacement dimensions before removing an error placeholder. | [CoreShell 29-111](src/ZeLmsFix/ZeLmsFixPlugin.CoreShell.cs#L29-L111) |
| Tank controls | Keeps held movement keys, thrusters and the barrel in sync across camera changes. Fixes control lock after early boarding, resets the tank after leaving a slope and restores the player's facing direction and zombie role on exit. | [Tank91 293-480](https://github.com/harennie/CS2-ZE-LastManStanding-Fix/blob/91/src/ZeLmsFix/ZeLmsFixPlugin.Tank.cs#L293-L480)<br>[Tank67 200-372](https://github.com/harennie/CS2-ZE-LastManStanding-Fix/blob/67/src/ZeLmsFix/ZeLmsFixPlugin.Tank.cs#L200-L372) |
| Tank and mech shells | Checks for contact when a sloped wall deflects a shell. Triggers that shell's original explosion immediately to prevent it from sliding along the wall. | [ArtifactEffects 14-23](src/ZeLmsFix/ZeLmsFixPlugin.ArtifactEffects.cs#L14-L23)<br>[ArtifactEffects 264-282](src/ZeLmsFix/ZeLmsFixPlugin.ArtifactEffects.cs#L264-L282)<br>[ArtifactEffects 306-324](src/ZeLmsFix/ZeLmsFixPlugin.ArtifactEffects.cs#L306-L324) |

<a id="stage5-lower-teleport"></a>
### Stage 5 lower-floor teleport

**This fix stays active in normal stage 5 and EX5 even when `EnableCustomizations` is `false`.**

After the lift reaches the top, the map sends `filtername nada` to `stage_5_lower_teleport` to remove the team restriction. In testing, the trigger still referenced `team_filter_zombies` when it activated. Zombies teleported to the corridor while humans in the same area stayed behind.

| Timing reference | Active window | Result |
| --- | --- | --- |
| Lift button pressed | +20–21 s | The original zombie-only teleport runs unchanged. |
| Lift first reaches the top | +16.5–18 s and +21.5–23 s | Both humans and zombies in the lower zone teleport to the corridor. |

The original trigger covers only Z 9216–9728 and misses the raised platforms. During the two later windows, the [plugin](src/ZeLmsFix/ZeLmsFixPlugin.StageFlow.cs#L130-L161) reuses a taller, inactive trigger (Hammer ID 421) and clears both the filter name and the entity reference. A separate target at the original corridor coordinates `(4632, 5016, 10864)` preserves the upper entrance's rotating destinations.

## Roles and items

| Feature | Behavior | Source |
| --- | --- | --- |
| Pickup | Clears zombie inventory before pickup so a late strip command cannot delete a new item and its children. Jugger pickup clears stale knife references while preserving the active gun and camera. | [Main 203-222](src/ZeLmsFix/ZeLmsFixPlugin.cs#L203-L222)<br>[HumanSuits 107-148](src/ZeLmsFix/ZeLmsFixPlugin.HumanSuits.cs#L107-L148) |
| Jumper | Uses the original pounce relay and aligns the push volume with the current wearer's position and facing direction. | [Main 122-148](src/ZeLmsFix/ZeLmsFixPlugin.cs#L122-L148)<br>[Main 292-303](src/ZeLmsFix/ZeLmsFixPlugin.cs#L292-L303) |
| Alex | Reads the selected attack from the same counter for both the HUD and the attack itself. Respects the map's cooldown and disabled states. | [Main 224-273](src/ZeLmsFix/ZeLmsFixPlugin.cs#L224-L273) |
| Alma | Requires a valid human target. Corrects timing when lifting multiple players. Interruption, death, suit destruction or teleportation cancels pending executions and releases victims. | [Alma 51-171](src/ZeLmsFix/ZeLmsFixPlugin.Alma.cs#L51-L171)<br>[Alma 192-220](src/ZeLmsFix/ZeLmsFixPlugin.Alma.cs#L192-L220)<br>[Alma 257-307](src/ZeLmsFix/ZeLmsFixPlugin.Alma.cs#L257-L307) |
| Predator | Restores energy regeneration after depletion. Prevents an old decloak timer from ending a new cloak. The self-destruct laugh follows the wearer. Breaking the armor no longer freezes the attacker. | [Main 104-121](src/ZeLmsFix/ZeLmsFixPlugin.cs#L104-L121)<br>[Main 178-201](src/ZeLmsFix/ZeLmsFixPlugin.cs#L178-L201)<br>[ArtifactEffects 153-164](src/ZeLmsFix/ZeLmsFixPlugin.ArtifactEffects.cs#L153-L164) |
| Plasma | Pairs each damage volume with its own projectile and removes both on impact or cleanup. | [ArtifactEffects 403-438](src/ZeLmsFix/ZeLmsFixPlugin.ArtifactEffects.cs#L403-L438) |
| Antlion and Freezer | Hides Antlion underground and reveals it when it emerges. Restores burrowing and flight sounds, stops the sound when flight ends and restores Freezer's flight loop after firing. | [PortalAndDig 225-269](src/ZeLmsFix/ZeLmsFixPlugin.PortalAndDig.cs#L225-L269)<br>[MapPresentation 134-140](src/ZeLmsFix/ZeLmsFixPlugin.MapPresentation.cs#L134-L140) |
| Mech | Stops the previous sustained attack animation when switching between the flamethrower and machine gun. Freezes the correct target on armor break. Tracks mech and Jugger owners through name changes so suit destruction and release clear the correct protection. | [HumanSuits 23-89](src/ZeLmsFix/ZeLmsFixPlugin.HumanSuits.cs#L23-L89)<br>[HumanSuits 200-239](src/ZeLmsFix/ZeLmsFixPlugin.HumanSuits.cs#L200-L239)<br>[HumanSuits 334-364](src/ZeLmsFix/ZeLmsFixPlugin.HumanSuits.cs#L334-L364) |
| Cameras | Keeps the active mech camera when the knife drops. Resets the mech and Alex camera buttons on release to prevent black screens and blocked interactions. | [HumanSuits 288-325](src/ZeLmsFix/ZeLmsFixPlugin.HumanSuits.cs#L288-L325) |
| Support items | Corrects the height of the Gauss gun, M60, mines and their buttons when carried or dropped. Mine recovery tracks the gun owner through Jugger pickup and Chosen One selection. | [ArtifactEffects 25-113](src/ZeLmsFix/ZeLmsFixPlugin.ArtifactEffects.cs#L25-L113)<br>[ArtifactEffects 325-332](src/ZeLmsFix/ZeLmsFixPlugin.ArtifactEffects.cs#L325-L332) |
| Gauss and Thundergun | Aligns the Gauss damage volume with the beam before activation. The Thundergun firing sound follows the shooter. Its rings follow the projectile and disappear when it stops. | [ArtifactEffects 174-231](src/ZeLmsFix/ZeLmsFixPlugin.ArtifactEffects.cs#L174-L231)<br>[ArtifactEffects 334-348](src/ZeLmsFix/ZeLmsFixPlugin.ArtifactEffects.cs#L334-L348)<br>[ArtifactEffects 380-390](src/ZeLmsFix/ZeLmsFixPlugin.ArtifactEffects.cs#L380-L390) |
| Zero-gravity gun | Corrects the jet direction and lets players pass through the button. | [MapPresentation 141-152](src/ZeLmsFix/ZeLmsFixPlugin.MapPresentation.cs#L141-L152)<br>[StageFlow 344-347](src/ZeLmsFix/ZeLmsFixPlugin.StageFlow.cs#L344-L347) |
| Portals | Cleans up old portal gun destinations and movement trackers by portal number. When a Summoner gate reaches its limit, only that gate's helper entities are removed. | [PortalAndDig 54-75](src/ZeLmsFix/ZeLmsFixPlugin.PortalAndDig.cs#L54-L75) |
| Soldiers and sentries | Checks ownership when recalling a soldier by aiming at it. The Chosen One can still recall their own sentry. | [SoldierAndTurret 136-172](src/ZeLmsFix/ZeLmsFixPlugin.SoldierAndTurret.cs#L136-L172)<br>[SoldierAndTurret 189-198](src/ZeLmsFix/ZeLmsFixPlugin.SoldierAndTurret.cs#L189-L198) |
| Ammo | Scans weapons once per ammo pulse, using the four original zone filters. Processes up to 128 weapons per pulse and refills eligible weapons to 999. | [Ammo 9-66](src/ZeLmsFix/ZeLmsFixPlugin.Ammo.cs#L9-L66) |

## Map HUD

| Feature | Behavior | Source |
| --- | --- | --- |
| Titles | Restores the correct particle frames for stage, mode, completion and core story titles. The map controls when they appear. | [MapPresentation 217-332](src/ZeLmsFix/ZeLmsFixPlugin.MapPresentation.cs#L217-L332) |
| Timers and choices | Synchronizes the four short countdowns, both digits and the total timer. Sends the current state to new viewers. Pressing the red or blue button replaces the question with the result. | [Countdowns 45-215](src/ZeLmsFix/ZeLmsFixPlugin.Countdowns.cs#L45-L215)<br>[Countdowns 260-338](src/ZeLmsFix/ZeLmsFixPlugin.Countdowns.cs#L260-L338) |
| Objectives | Restores all 16 English objective images using the map's emitter and frame selection. Updates or clears them on door use, objective changes, round end and plugin unload. | [Countdowns 12-39](src/ZeLmsFix/ZeLmsFixPlugin.Countdowns.cs#L12-L39)<br>[Countdowns 194-212](src/ZeLmsFix/ZeLmsFixPlugin.Countdowns.cs#L194-L212)<br>[Countdowns 278-338](src/ZeLmsFix/ZeLmsFixPlugin.Countdowns.cs#L278-L338)<br>[MapPresentation 334-356](src/ZeLmsFix/ZeLmsFixPlugin.MapPresentation.cs#L334-L356) |
| Stage 5 support | Shows the original East, South or West reinforcement prompt when its relay fires. Door use and timeouts clear only the prompt for that direction. | [MapPresentation 101-134](src/ZeLmsFix/ZeLmsFixPlugin.MapPresentation.cs#L101-L134) |
