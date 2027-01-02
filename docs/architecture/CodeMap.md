# Battle Plan Code Map

Use this document as the first stop for code work. It records responsibility boundaries and the main runtime paths so a task can begin with a few targeted reads instead of another repository-wide survey.

The code remains the source of truth. Update this map in the same change whenever a major responsibility moves or a core flow changes.

## Architecture at a glance

Battle Plan is a Unity 6000.6 project using Netcode for GameObjects. The server owns match state, validation, movement, abilities, damage, cooldowns, stuns, walls, and smoke. Clients own planning input and presentation, then submit orders to the server.

| Area | Primary location | Responsibility |
| --- | --- | --- |
| Match orchestration | `Assets/Scripts/GameManager/GameLoop.cs` | Match setup, phases, order collection, server validation, dodge windows, execution, win conditions, cooldown progression, fog, smoke, and permanent wall state |
| Game modes | `MatchOptions.cs`, `GameLoop.cs`, `EscortSeries.cs` | Which mode is live, and the objective rules each one adds to the round loop |
| Planning | `Assets/Scripts/GameManager/PlanMovement*.cs`, `PathSelection.cs`, `PlanningPaths.cs` | Local unit selection, movement routes, ability targets, previews, commit/unlock state, and plan serialization |
| Grid and maps | `Assets/Scripts/GameManager/GridSystem.cs`, `Assets/Scripts/Map/` | Coordinate conversion, grid traversal, range/line queries, map definitions, active wall cells, and wall presentation |
| Units and combat | `Assets/Scripts/Units/` | Unit identity, health, movement, shooting, bullets, animation, replicated stun/cooldown state, and `UnitData` |
| Abilities | `Assets/Scripts/Abilities/` | One component per ability plus shared execution/interruption behavior in `BaseAbility.cs` |
| Networking | `Assets/Scripts/Multiplayer/` | Session lifetime, transport/relay, spawning helpers, reconnect state, and local multiplayer tooling |
| UI | `Assets/Scripts/Menus/` | Title/join/roster screens, HUD, unit cards, planning feedback, and battle reports |
| Presentation | `Assets/Scripts/VFX/`, `Assets/Scripts/Camera/` | Reusable gameplay VFX, camera effects, audio, mouse-to-world queries, and visibility-facing effects |
| Tutorial and development tools | `Assets/Scripts/Tutorial/`, `Assets/Scripts/GameManager/*Studio.cs`, `Dev*.cs`, `Sandbox*.cs`, `Assets/Scripts/Menus/SandboxPanel.cs` | Tutorial flow, deterministic developer input, E2E drivers, the sandbox, and capture tools |
| Editor checks | `Assets/Scripts/**/Editor/` | Edit-mode tests and editor-only validation close to the systems they cover |

`GameLoop.cs` is an intentional central controller. Add match-wide flow there rather than creating another manager. Smaller input, presentation, math, or component-owned behavior belongs beside the system that owns it.

## Round flow

1. Multiplayer/session code establishes the match and `GameLoop` spawns walls and units.
2. `GameLoop` enters `planning` and starts `PlanMovement.StartPlanning` on the local client.
3. Planning and dodging open with no selected unit. Seeded orders remain visible. During planning the selected unit shows a local, continuous aura while in ability mode. `PathSelection` edits movement routes. `PlanMovement` handles unit/card selection, ability targeting, previews, and commit state.
4. Plans travel as `PathsDict`. The tuple is `(abilityMode, path)`: movement plans contain a route; ability plans contain the caster cell and, when required, the selected target cell.
5. The server sanitizes submitted movement and ability plans in `GameLoop` before accepting them. Area abilities can target board edges. Smoke uses `GridSystem.GetBoardSquareFootprint` for targeting previews, bot scoring, telegraphs, deployment and replay. Only the covered board cells affect visibility.
6. When any ability activates, `RunDodgePhase` enters `Activating`, whether or not the ability threatens a unit. It waits about 0.6 seconds for the planning auras to fade, then runs a 1.95-second reveal. Each caster’s `AbilityActivationAura` rises around the unit, holds until the reveal ends, then fades over about 0.4 seconds. A shorter aura marks the cast during execution and replay. During planning, `AbilityActivationAura.Preview` flares up around the selected unit in ability mode and stays on every unit with a planned ability, including after lock-in, until the plan changes or planning ends. `Release` sinks it back into the deck. At 0.8 seconds into the reveal the client draws attack paths and target areas for 1.15 seconds. `Unit.CastVisible` shows casters through fog and smoke from activation until cancellation or the end of the cast, including in recorded execution frames. This visibility does not grant automatic fire a target. A reconnect during the reveal restores the final previews. If a unit is threatened, the server then enters `Dodging`, sends private alerts and starts the full movement-only response window. Otherwise execution starts straight after the reveal.
7. `GameLoop` enters `executing`, starts movement, and invokes each ability through `Ability.RunAbility`.
8. Execution waits for shooting, abilities, overlap resolution, and return-fire windows before the next round or match result.

The round progresses through `Planning`, optional `Activating` and `Dodging`, and `Executing`.

### Tutorial

The loopback tutorial runs three single-round boards. `TutorialSession` selects the crews and cells, and `TutorialDirector` guides the Soldier and scripts the opponent. Battling pauses in `Shooting.InitiateShooting` before the Soldier fires. Using Abilities isolates the grenade preview wall, and its scripted enemy dive waits 1.5 seconds after the reveal. Dodging Abilities pauses for 1.5 seconds, then starts with a committed hold and enemy grenade. The player's finished dodge stays drawn for 1.5 seconds after release before it is submitted. After execution, `GameLoopTemp` waits for the lesson card, then uses `RebuildPracticeBoard` to reset the map and crews or finishes the tutorial.

## Game modes

`MatchOptions.gameMode` selects the mode and is replicated, so both peers agree before either
validates anything. Every mode runs the same round flow above; a mode adds an arbitration step after
step 8 and nothing else.

| Mode | Arbitration | State |
| --- | --- | --- |
| Elimination | The post-loop `EndGame` resolves a survivor or a simultaneous-wipe draw | none |
| King of the Hill | `ResolveKingOfTheHillRound` advances a control streak | `replicatedHillControl` |
| Escort the President | `ResolveEscortRound` reads each president into a standing and asks `EscortSeries.ResolveLeg` | `replicatedEscortState` + the static `EscortSeries` |

The board carries all King of the Hill control information; the HUD hill readout stays hidden.
`GameLoop.HillControlDisplay` keeps the original `ObjectiveOutline` border, in the holder's color or
neutral when the hill is empty or contested. It adds a translucent fill that grows from the border
toward the centre, one third per round held. A contested hill fills completely in the neutral cream.
`UpdateKingOfTheHillOverlay` runs the `AnimateHillFill` coroutine, which moves the fill about 0.5 s
per round and crossfades its color over 0.35 s. A newly built display, such as after a reconnect,
snaps straight to the current state.

Enum ids are a wire contract. Id 2 was Capture the Flag and is retired — an older peer can still put
it on the wire, so `MatchOptions.Sanitized` must keep folding unknown ids back to Elimination, and a
new mode takes the next free id rather than reusing a retired one.

### Trophy road unlocks

`PlayerProfile.Road` is the single ordered list of `TrophyMilestone` rewards stored in PlayerPrefs:
units (`RoadReward.Unit`), modes (`RoadReward.Mode`), and per-mode fog of war (`RoadReward.Fog`).
Elimination with full visibility is the starter mode. `PlayerProfile.GameMode` falls back to the
starter mode while the stored mode is locked, and `PlayerProfile.FogOfWar` reads false until that
mode's fog entry is reached, so `BattleSession` and `JoinGameUIController` always get unlocked
options. The home mode modal disables locked modes and the fog toggle. Only the home Battle path
applies these locks: the Friendly battle screen still lets the player choose any mode and fog setting.
`TitleScreenUIController.ShowReward` draws a unit portrait, or a mode icon with a fog badge for fog
entries, on the road node, the next-unlock chip, and the unlock reveal card. In every build, holding
a road node for half a second without moving calls `PlayerProfile.SetProgress`.
That sets current and best trophies to the node's threshold, relocks everything above it, and plays
the reveal for the node landed on.

### Escort the President

A match is a *series* of legs rather than a single board. Leg 1 gives the host crew a president, leg 2
gives the opponent crew one, and a 1-1 split runs a decider that arms both. A leg is won by
extraction, by killing the president, by wiping the defence, or by the defence surviving
`EscortSeries.RoundsPerLeg` — which is a bound so a leg cannot run forever, not a pressure clock. The
decider is settled by whichever president covered more ground the moment either of them resolves.

- `EscortSeries` is a static session in the mould of `TutorialSession`/`SandboxSession`: a leg boundary
  reloads the Game scene, so the bookkeeping has to outlive the `GameLoop` that recorded it. The crew
  each side fields changes when the president changes hands, so the board is rebuilt rather than
  patched. The host owns it; clients follow through `SyncFromServer` off `replicatedEscortState`.
- Every leg rule, the extraction geometry, and the payload spawn layout are pure static functions
  there, covered by `EscortSeriesEditModeTests`.
- The president is never picked. He is substituted into the middle crew slot at spawn time by
  `GameLoop.ResolveFieldedCatalogIndex`, so `RosterRules` validation and `ConfigureTeam` are
  untouched and his `UnitData` stays `unavailableForRoster`. `GameLoop.GetPresident` finds him by his
  `PresidentialRecall` component rather than by slot index.
- Both crews use the map's normal back-rank spawn cells. The president substitution changes the
  escorting crew's middle unit, not either crew's deployment geometry.
- A wiped crew is a leg result rather than a match result, so the round loop's elimination break is
  skipped for this mode and arbitration gets the round first.
- The full-screen `escort-alert` carries the two moments worth interrupting for: the leg clock's last
  call at `EscortSeries.FinalWarningRounds` (`ShowEscortClockCall`), and a leg's verdict during the
  intermission (`ShowEscortLegVerdict`, headline plus series score, toned win/loss). A deciding leg
  goes to the results overlay instead, so the two never stack.
- The first-leg role coin toss starts in the centre of the briefing. Once it lands, the coin slides
  to the right as the local player's role verdict enters on the left.
- The bot does not walk its whole crew at one objective here. `BotPlayer.ResolveEscortRoles` splits
  it: the president plans first, his crew guards the cell he committed to,
  and a defending crew takes the ground between him and his zone (`BuildEscortInterceptTargets`).
  `WouldAbandonHill` is King of the Hill only. The defence reads the president's position out of
  `BotKnowledge`, never off the board, and guards the zone until it has seen him.
- `ChoosePresidentCell` trades ground gained against the fire he would take. `PredictShooter` spreads
  each enemy over the cells it could fire from, walls and smoke close lanes, and the crew's best
  reachable posts (`TryChooseGuardPost`) cover the rest: fully when a guard stands in the lane, partly
  when he is only the nearer target. `EscortStepValue` raises the worth of each step as the leg clock
  runs down, so he waits for cover early and runs late. Guards avoid the zone and never take a post that
  would lengthen his walk by more than a step.

## Bot planning

`BotPlayer.CreatePlanningContribution` reserves movement routes first. It uses teammates’ predicted
positions to score screens, firing lanes, exposed escape cells and landing sites. Projectile scoring
traces the live wall and shield colliders, using the team bullet radius for volleys and barrages.
Breach needs a visible enemy before the first obstruction. Blast cover is checked from the impact
point, so a grenade can clear a wall and still land on the exposed side. A single cast can
replace a route if it beats the cost of cooldown, a lost shot and objective progress. The bar it must
clear (`AbilityPatience`) rises after a cast and eases each round the crew holds back.
`GameLoop.RunDodgePhase` passes the committed orders to `BotPlayer.CreateDodgeContribution`, which
reads its own crew’s orders and the revealed attacks. A dive must improve the predicted outcome
after accounting for exposure, lost casts, objectives and lost shots. `FiringCommitment` weighs a
mutual duel most, each extra diver costs more, and a small random term varies close calls. A threat
that could kill the unit outweighs those costs. Skipping a dive preserves the original order.

## Planning layout

`PlanMovement` is one Unity `MonoBehaviour` split into partial files. `PlanMovement.cs` retains the filename-matching component and its stable `.meta` GUID.

| File | Contents |
| --- | --- |
| `PlanMovement.cs` | Unity lifecycle plus planning-session, timer, lock-in, unlock, submission, and commit orchestration |
| `PlanMovement.AbilityTargeting.cs` | Ability target input, validation reasons, feedback, target previews, path previews, and preview cleanup |
| `PlanMovement.Routes.cs` | Route hit-testing, team discovery, occupied destination handling, and route trimming |
| `PlanMovement.UnitSelection.cs` | Unit cards, board selection, movement/ability mode switching, and selected-unit overlays |
| `PlanMovement.Visuals.cs` | Route ribbons, lane mapping, range overlays, outlines, and planning visual lifecycle |
| `PlanningPaths.cs` | `PathsDict` network serialization |
| `PathSelection.cs` | Mouse drag lifecycle and incremental movement-route editing |

Keep new planning behavior in the matching partial. Shared session state can remain in `PlanMovement.cs`; avoid adding another planning manager.

Ram Charge draws predicted shoves in `PlanMovement.ShowShoveArrows`. Planning and
execution share `AbilityKnockback.TryGetLandingCell`. Planning uses visible occupancy
and execution resolves again on contact.

## Sandbox

`Battle Plan/Plays/Ram Charge + Area Lock` opens a temporary setup. `SandboxLauncher`
supplies the crew and first pair of orders through `PlanMovement.ApplySeededPlans`.
Edits during that session stay out of the regular sandbox preferences.

An editor-only tool, not a game mode: `Battle Plan/Sandbox` enters Play mode, stands up a loopback
host and drops onto a board the designer composes from inside the running match. It is a real match —
same round loop, same planning, same server validation — with four things added.

| Piece | Responsibility |
| --- | --- |
| `SandboxSession.cs` | The setup: two `SandboxCrew`s (characters, cells, immortality) and the board's wall set, plus every rule about them as a pure function. Edit-mode tested |
| `SandboxDirector.cs` | Host-side runtime: keeps the panel on the live HUD, holds the HUD in its sandbox presentation, owns the board-edit drag and wall taps |
| `SandboxPanel.cs` | The in-game panel (`Assets/UI/Game/SandboxPanel.uxml`), docked inside the HUD's own tree so it picks like the HUD does |
| `SandboxLauncher.cs` | The menu item, the loopback launch, and setup persistence in `EditorPrefs` |

- **Both crews are the designer's.** `PlanMovement` runs over two control groups rather than one team
  (`DualControl`), the enemy card strip becomes a second dock, and one lock-in submits both. The
  submit RPC only ever accepts the sender's own team, so the opponent's half of the session is left
  on `SandboxSession` and read back server-side as planning closes. Anything unplanned holds.
- **Crew composition is on the cards**, one per fielded unit on either strip. Pressing a
  character's portrait offers every other character for that slot or takes it off the board; an add
  tile closes each strip. The portrait sits inside the card's own press, which orders the ability, so
  that press is claimed and stopped at the portrait.
- **Any character can be fielded**, the president included. The roster names exactly who is on the
  board, and `SetupUnitsAndCards` skips the `RosterRules` eligibility rule for a sandbox board rather
  than standing an eligible substitute in for a restricted pick. Substitution was tried and dropped:
  the roster is built on the join screen before any catalog is loaded, so there was nothing to test
  eligibility against and a restricted pick reached spawning unchecked — and it lied to everything
  that names a unit from its roster slot, the cards and the battle report included. What every crew
  still has to do, sandbox or not, is name a catalog entry that has a model.
- **Every board change goes through the round loop.** `GameLoop.RequestSandboxRebuild` sets a flag
  the loop serves at the next round boundary, so a rebuild never lands mid-execution; a finished
  match is served immediately instead, since no loop is left to serve it. Reset, Clear crews and
  every roster edit are all that one path.
- **Board-edit mode** suspends planning input and drags a unit between squares
  (`GameLoop.SandboxPlaceUnitAtCell`). The setup follows the unit, so the square it is dropped on is
  the square a rebuild puts it back on. `SandboxSession.IsBoardEditLive` is the single gate: armed,
  and between rounds — so leaving the mode on never costs the designer a dodge.
- **Wall editing is board-edit mode's second tool** (`SandboxSession.WallEditActive`). A tap raises a
  wall on an empty square or clears one, never on a crew's square, and requests a rebuild. Clear walls
  empties the board, and Set map lays out any catalog map's walls (`SandboxSession.SetMapWalls`),
  moving a unit standing on one of them to the nearest open square. `GameLoop.ApplySandboxWalls` lays the setup's walls over the restored map
  through the wall-destruction clone as `StartGame` begins, so pathing, sight, fog and the respawned
  wall colliders all read them. Walls persist beside the crews in `EditorPrefs`; a setup saved without
  them keeps the map's own walls.
- **Copy round and Load round are inverses** (`SandboxRoundSummary.Build` / `TryLoad`). Once a
  round's orders are committed, the copy lists every unit as it stood before that round executed
  (`GameLoop.RoundStartUnits`, `RoundStartWalls`), beside the committed orders and the dives. Loading
  rewrites the setup to that board (walls minus cover already destroyed, fog, living crews,
  immortality) and requests a rebuild; health, cooldowns, orders and dives wait in `SandboxSession`
  until the rebuilt board's first planning opens, where `GameLoop.ApplySandboxLoadedRound` restores
  them and seeds the orders into planning. The dives are handed to that round's dodge window
  (`OpenSandboxDodgeWindow`, `SandboxSession.TakeLoadedDives`). A copy taken in the dodge window skips
  planning instead: both crews' orders are committed at once, so the board resumes in that window.
- **The dodge window works the same way.** It is open-ended, one seat is handed every alerted unit
  on the board (`OpenSandboxDodgeWindow`), and one confirm answers for both crews
  (`PlanMovement.dodgeCommitAvailable`, `GameHUDController.ShowDodgeCommitReady`). A dive has no
  lock/unlock protocol — the server takes one and closes the window — so that chip is a plain submit,
  and pressing it with nothing drawn is how a dodge is declined. The opponent's dives ride
  `SandboxSession`'s dodge slot and are taken by `AcceptDodgeResponse`, which is also what keeps a
  team that was never alerted from registering a response it had nothing to give.

The bot is frozen (`BotFrozenUnits`) and, in the sandbox, silent: it must not enter a stand-still
dodge for the crew the designer is about to dive, because the first response closes the window.

## Ability lifecycle and stun interruption

Every ability derives from `Ability` in `BaseAbility.cs` and implements `ExecuteAbility`.

- `GameLoop` calls `Ability.RunAbility`, which tracks the running coroutine.
- An ability calls `BeginInterruptibleAbilityAction` when it enters the portion that a stun should cancel. This also pauses ordinary shooting.
- `Unit.ApplyStun` calls `Ability.InterruptForStun`, which stops the tracked coroutine and runs `OnAbilityInterrupted` cleanup.
- A normal finish calls `CompleteInterruptibleAbilityAction`, which releases the ability-owned shooting pause.
- Long-lived effects must override `OnAbilityInterrupted` when stopping the coroutine alone would leave spawned state, movement state, or VFX behind.

Do not add parallel “is interrupted” polling flags to individual abilities. The coroutine lifecycle is the interruption mechanism.

A stun is not the only way an ability ends early. `Ability.CancelForDisplacement` stops one whether or
not it reached an interruptible window; a round starts every ability on the same frame, so one that
has not begun has declared nothing interruptible and the stun path would pass over it. An ability that
cancels its own crew's orders declares `CancelsAlliedOrders`, which makes the round resolve it first,
and hands the spent charge back through `GameLoop.RefundAbilityCharge`. `PresidentialRecall` is the
only one, and the only caller.

`PresidentialRecall` commits every ally's cell, cancellation and refund up front, then animates the
arrival: a beckon beat, then one staggered arc per ally over `AbilityTrajectory.SampleLob`, colliders
off in flight the way `ShatterLeap` does it. Landing is what applies each ally's guard. The whole
rally is under a second and `OnAbilityInterrupted` lands every ally not yet down, so the round resolves
on the same cells whether or not the animation finishes. Disabling a caster mid-ability (the president
dying mid-rally) runs `OnAbilityInterrupted` too, whether or not the ability was in an interruptible
window.

`AreaLock` re-raycasts its beam end every frame while the lock holds. When a wall it stopped at is
destroyed (or a blocking shield drops), the server beam, the client beams through
`MoveLaserEndClientRpc` and the replay `LaserBeam` cue all extend to the next blocker.

Planning previews ask an ability for optional path points through `BuildPlannedPath`. Runtime effect code remains in the concrete ability.

## Shooting and projectile flow

`Shooting` owns target acquisition, line-of-sight checks, firing cadence, ammunition, and bullet creation.

1. The server resolves a shot and creates the authoritative `Bullet`.
2. `FireBulletClientRpc` creates non-authoritative visual copies on other peers.
3. `Bullet` advances with transform velocity and swept collision queries. It gates damage and area impact behind `isAuthoritative`; every peer still handles local tracer movement and impact presentation.
4. Per-shot exceptions must travel through both creation paths so host and clients see the same collision behavior.

Breach’s standard rockets are team variants of the ordinary bullet built by `ProjectileBuilder.BuildBreachRockets`. The first material takes the local team tint. The casing, fins and exhaust keep their own materials. Bunker Buster uses its separate ability prefab.

A unit settled in its cell leans its gun out when it already has a clear shot and a neighbouring wall
crowds the lane. A wall that blocks the shot from the unit's centre still blocks it. `Shooting.TryFindShot` tries each lean from `PeekOptions`, and `PeekOffset` moves only
the muzzle; the collider stays put. On an exact diagonal the last options lean to the open side but keep
the muzzle on the lane, since a sideways muzzle would run into a wall beside the target. `peek` replicates the side,
`HitReactionDriver.SetPeek` sidesteps the body upright on its base and swings the torso, arms and gun out further, and `ReplaySample.peek` carries it into replays. Fog still
decides which enemies can be targeted.

Suppressing Fire is the current example of a narrow collision exception: its bullets ignore every wall in the caster's eight adjacent cells. Ordinary bullets and later walls keep normal collision behavior. Its planning preview and dodge telegraph draw the barrage as a ground cone matching the ability's spread and the unit's ordinary bullet range, rather than a line laser. Salvo aims it the way Breach aims Bunker Buster: the target square can be anywhere on the board except the caster's own cell, and `SuppressingFire.ResolveBarrageDirection` points the cone and the barrage from the caster through that square.

Voltaic's `ArcSurge` hits enemies within the full radius unless an enemy shield intercepts the arc.
One or more walls between caster and target reduce damage by 40% once (130 to 78 or 70 to 42).
Stun duration and the circular planning and dodge previews stay unchanged.

## Unit composition and data

A networked unit prefab normally combines:

- `Unit`: replicated team, roster slot, cooldown, and stun state.
- `Movement`: routes, rotation, locomotion, and transition back to shooting. The private Dodge cue precedes a committed dive. `AnimationHandler` replicates Dive and DiveRecovery, which `HitReactionDriver` layers over the visual body on live units and replay copies. The rise and rig clip follow the replicated dive recovery progress, or stun progress if a stun interrupts the dive. Replays use the recorded status interval.
- `Shooting`: weapon cadence, targeting, and projectile creation.
- `Health`: authoritative damage and death, plus the round-scoped damage guard `GameLoop` clears at
  the round boundary alongside move-speed boosts. `GuardOrbVisual` is its indicator: an additive
  `BattlePlan/GuardOrb` capsule shell sized to the unit's `CapsuleCollider`, parented to the unit so
  host-side fog suppression reaches it with the rest of the unit's renderers.
- One concrete `Ability` component when the unit has an active ability.
- `AnimationHandler` and presentation components as needed.

Static tuning lives in `UnitData` assets under `Assets/UnitStats/`. Prefab wiring lives under `Assets/Prefabs/Units/`; projectile prefabs live under `Assets/Prefabs/Projectiles/`. When changing a character, inspect its ability script, `UnitData` asset, unit prefab, and relevant projectile prefab together.

Important `UnitData` targeting fields include `selectAbilitySquare`, `selectAbilityDirection`, `abilityFixedDistance`, `abilitySquareRange`, `abilityRadius`, `responseRange`, and `responseDistLine`. Planning and server sanitation both depend on these values.

`blueAbilityProjectilePrefab` and `redAbilityProjectilePrefab` are optional and fall back to the regular bullet prefabs. Triple Volley and its replay copies resolve them through `UnitData.GetAbilityProjectilePrefab`. `ProjectileBuilder.BuildFarsightArrows` generates both Farsight arrow meshes, the volley prefab variants and this wiring; submesh 0 takes the team tint.

### Unit previews

`UnitInfoPopup` loops the clips in `UnitData.previews` from `Assets/UnitPreviews`. Farsight and Sniper
each have a separate basic attack and ability clip. Every clip shows only the unit in use, with no
before/after comparison or badge. The sandbox setups live in `docs/unitPreviews.md`.

### Character models

Blitz, Breach, Farsight, Outrider, President, Salvo, Sentinel and Voltaic are generated rather than
modelled. `Assets/Editor/CharacterBuilder.cs` is the source of truth for their geometry, the same way
`ArenaBuilder` is for the board and `ProjectileBuilder` is for rounds: **Battle Plan > Art > Build
Characters** writes the meshes under `Assets/Meshes/Characters/` and rebuilds the `Body` subtree on
each unit prefab, and **Build Character Portraits** re-shoots `Assets/Images/Portraits/` from those
same models through `ModelHeadshotRenderer`. Edit the builder, not the prefab — a hand-edit to the
`Body` subtree is overwritten by the next build. Soldier, Commander, Sniper, Ramrod and PogoRider are
hand-authored FBX and are not touched by any of this.

Four things about a generated model are contract rather than art, and `CharacterModelEditModeTests`
covers each:

- The whole model hangs off one child named `Body`, because `HitReaction.Collect` treats every
  unrecognised direct child of the unit root as a body part to shove. The ability slab child named `Shield` is excluded so a hit never poses a raised shield.
- `Body/Anchors/LeftHand` and `Body/Anchors/RightHand` exist, because `ArcSurge` resolves its
  lightning origin through those paths by name.
- Surfaces are URP/Lit with a flat `_BaseColor` and no albedo map, because `HitFlash`, `StunPulse`
  and `DiveRecoveryPulse` tint a body by pushing `_BaseColor` through a property block.
- Exactly one node carries the `TeamIndicatorProp` tag and its own renderer, which
  `Unit.SetTeamIndicators` swaps to the team material.

Models are authored feet-at-zero and parented at the top of the unit's base plate, not at the root:
`NetworkHelper` spawns a unit on the grid and `Helper.heightOffset` then lifts it by half its
capsule's world height, so a model sitting at the root hovers over the board by exactly that much.

## Grid, walls, smoke, and visibility

- `GridSystem` owns coordinate conversion and reusable grid math.
- `MapCatalog.Active` exposes the current `MapDefinition`; `GameLoop.wallLayout` is its live wall-cell set and
  `GameLoop.KingOfTheHillCells` its hill. The catalog holds four 11x8 boards, Concourse Compact,
  Concourse Spine, Runway and Switchback. `docs/design/MapPlan.md` has their layouts. The lobby's map picker lists the catalog;
  bot battles draw one with `MapCatalog.PickRandom`, weighted by `MapDefinition.RandomPickWeight`
  (Spine 40%, Compact 10%, Runway 25%, Switchback 25%). `MatchOptions.mapId` replicates the choice so both peers resolve the same board.
- Grid size is the board's: `GridSystem.ColumnCount`/`RowCount` read `MapCatalog.Active`. `MapDefinition.Scratch`
  builds an off-catalog 15x10 board for tests and tools. `ArenaBuilder` bakes the arena floor to the shipped board.
- Objective cells are drawn on the deck by `GameLoop.ObjectiveOutline`, shared by the hill pad and the
  escort extraction zones. It outlines a cell set; it owns no gameplay rule.
- `CoverVariant` chooses a wall's visual form. It does not own gameplay blocking.
- `GameLoop` owns permanent wall removal, the sandbox's edited wall set (`ApplySandboxWalls`), and the cell-to-wall-instance registry.
- Smoke is server-authored denial state, not a physical wall. It affects visibility and bullet-path checks without entering wall pathfinding.
- Client presentation thins the smoke bank over cells the local crew can see into, and hides occupants of smoked cells that remain unseen so gear cannot poke through the opaque bank.

Prefer cell-based rules for planning and validation. Use physics when the actual projectile or collision shape matters.

## Camera and pointer input

`BoardCameraController` owns local pan and zoom. Desktop navigation uses the wheel, right/middle
drag, or WASD/arrows; mobile navigation uses a two-finger pan/pinch so one finger remains available
for unit selection and route drawing. `Mouse` is the shared primary-pointer abstraction and blocks
planning picks for the complete lifetime of a camera gesture. `ImpactCamera` restores its temporary
shake offset before navigation changes the resting camera pose, then continues the shake from that
new pose.

## Running on mobile

In Unity, **Battle Plan → Phone Preview** switches the Game view to the handheld layout for the
current editor session. A plain preview at 1.9:1 or wider reserves 12% of the screen height at each
side and 5% at the bottom; a 16:9 one reserves nothing, like the phones of that shape. The HUD's
`phone` class starts below 1000 units on a handheld and 1120 elsewhere, so 16:9 and notched phones
share one layout. Device Simulator and phones use their own safe areas.

`MobileDisplay` fits the shared `BattlePlanPanelSettings` panel to the device. A handheld is
measured in density-independent units instead of against the authored 1920x1080 reference, which is
what makes the `phone` and `short` breakpoints engage and their 44px touch targets come out at the
size they were drawn as; the resulting panel width is clamped so a device that misreports its
density — a web build reports none at all — still lands inside a layout that was authored. It also
hands each registered screen the panel-space inset of any display cutout. Menu screens take that as
padding on their opaque `screen` element, so the ground still reaches the display edge. `GameHUD`
cannot use that route: `FitBoardViewport` gives the camera only the band between the enemy strip and
the dock and nothing paints the edge a shrunken bar would uncover, so the bars stay full-bleed and
their contents carry the inset.

Player settings are landscape-only, Android keeps content inside the cutout region itself, and the
`BattlePlan` WebGL template withdraws the canvas from browser scroll and pinch-zoom so the game's
own two-finger gestures survive a mobile browser.

## Networking rules

- Server-authoritative components derive from `NetworkBehaviour`.
- Network-dependent setup belongs in `OnNetworkSpawn`/`OnNetworkDespawn`.
- Mutating gameplay begins on the server or through a `MethodNameServerRpc`.
- Client-only presentation uses `MethodNameClientRpc` or replicated state callbacks.
- Team index and roster slot are logical gameplay identity; NGO ownership identifies the controlling connection. Do not substitute one for the other.
- Visual copies may simulate locally, but damage and lasting state changes stay authoritative.

## Where to make common changes

| Change | Start here | Also inspect |
| --- | --- | --- |
| Round phases, win rules, dodge windows | `GameLoop.cs` | `DevInput.cs`, relevant editor checks |
| Game mode rule or a new mode | `MatchOptions.cs`, then the mode's own arbitration in `GameLoop.cs` | `EscortSeries.cs` for the objective-series pattern, `JoinGameUIController`, `GameHUDController`, `BotPlayer.GetStrategicTargets` |
| Planning interaction or target validation | Matching `PlanMovement` partial | `PathSelection.cs`, `GameLoop.SanitizeAbilityPlan` |
| Grid/path rule | `GridSystem.cs` | Planning validation and server sanitation callers |
| New or changed ability | Concrete file in `Abilities/` | `BaseAbility.cs`, unit prefab, `UnitData`, planning preview |
| Stun behavior | `Unit.cs`, `BaseAbility.cs` | Ability-specific `OnAbilityInterrupted` cleanup |
| Weapon cadence or targeting | `Shooting.cs` | `UnitData`, projectile prefab, `Bullet.cs` |
| Bullet collision/damage | `Bullet.cs` | Both bullet creation paths in `Shooting.cs` |
| Character tuning | `Assets/UnitStats/*.asset` | Unit prefab and balance/editor checks |
| Wall or map behavior | `GameLoop.cs`, `GridSystem.cs`, `Assets/Scripts/Map/` | Wall prefab and map definitions |
| HUD/card feedback | `GameHUDController.cs`, `UnitCardElement.cs` | `PlanMovement` callers |
| Sandbox behaviour | `SandboxSession.cs` for a setup rule, `SandboxPanel.cs` for a control | `SandboxDirector.cs`, the sandbox block in `GameLoop.cs`, `SandboxEditModeTests` |
| Session/reconnect issue | `NetworkHandler.cs`, `ReconnectSession.cs`, `ReconnectGrace.cs` | `GameLoop` phase/state restoration |

## Working and verification agreement

For ordinary feature work, the current handoff requirement is a successful Unity script compile with zero relevant console errors. The user handles feature testing unless they explicitly request automated or play-mode verification.

Do not enter Play mode merely to validate a code change. If runtime verification is requested later, follow the editor-lease and minimal-Play-mode rules in `CLAUDE.md` / `AGENTS.md`.

## Keeping this useful

Update this document when:

- a major class is split, merged, or renamed;
- ownership moves between systems;
- the round, planning, ability, projectile, wall, smoke, or networking flow changes;
- a new persistent data or prefab location becomes part of normal feature work.

Do not add every helper or every concrete ability. Record stable boundaries and high-value entry points.
