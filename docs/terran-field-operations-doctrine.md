# Terran Field Operations Doctrine

Status: implementation target and integration checklist. This document does not claim that the behavior is already live-match complete.

## Command and evidence boundaries

- The Production Advisor remains the sole production-command authority. Production requests are reconciled against observed prerequisites, game data, mineral/gas/supply reservations, producer/add-on state, and pending orders.
- The Military/Intelligence domains publish unit jobs. A job owns intent; a unit FSM owns the lifecycle; the action translator emits only validated SC2 commands.
- An accepted command is not completion. Confirm orders, construction progress, completed units, research, and visibility changes from later observations.
- Missing game data, pathing, terrain, target visibility, or order evidence must fail closed and expose a reason.

## Opening: experimental schedule

This is the requested schedule to test against match evidence, not a fixed game-loop script.

1. Start the first Supply Depot with its builder.
2. Once the Depot is observed under construction, allow one additional SCV training order if the starting Command Center is idle, the SCV is affordable, supply permits, and higher-priority reservations remain intact. Then pause additional SCV starts until the first Barracks is observed under construction.
3. While the first Barracks is under construction, allow a small worker refill window (target two or three SCVs total in this window). Admit each order only when its observed/estimated completion plus handoff buffer precedes the Orbital handoff. Stop the queue early enough for the Command Center to be idle and the 150-mineral Orbital morph to begin immediately when the first Barracks completes.
4. Treat the observed Orbital morph order (or observed Orbital form) as the handoff fact. Only then unlock the first Marine and the configured Refinery progression. Do not wait for the Marine to finish before beginning Marine production.
5. Start the second Barracks as soon as its reserved cost and placement/worker constraints are satisfied. As soon as the second Barracks is observed under construction, begin evaluating the 400-mineral expansion Command Center. Start it at the first safe affordability window after Orbital, supply, gas, and active construction reservations; do not wait for the second Barracks to finish solely because of a blanket completion gate.
6. Once the expansion Command Center is observed under construction, start the Factory at the earliest legal and affordable opportunity. Factory construction must not steal the builder or resources already committed to the Command Center, required Depots, Orbital, or current Refinery.
7. Continue the existing production/tech ladder as prerequisites and resources allow: additional Barracks, add-ons, Engineering Bay, infantry upgrades, Starport, Armory, Ghost Academy, Fusion Core, defensive structures, and the unit roster. The goal is to expose the full supported Terran arsenal progressively, not to queue every unit regardless of composition or economy.

### Opening acceptance evidence

Record, per match: Depot build start/completion; SCV order start/completion; Barracks build start/completion; SCV queue pauses/resumes and reasons; Orbital command submission and first observed order; first Marine order/completion; second Barracks start; first moment 400 unreserved minerals are available; expansion builder dispatch and Command Center start; Factory builder dispatch and start. Compare actual mineral bank, reservations, producer availability, and game loops rather than judging only by the final build order.

## Persistent unit jobs

Every controllable combat unit should have one current job and one authoritative lifecycle. The minimum states are:

- **Idle** — no active job; eligible for assignment.
- **Assigned** — job accepted and unit reserved exclusively.
- **Executing** — job-specific movement/observation/combat behavior is active.
- **Suspended** — a higher-priority threat, missing observation, or invalid route temporarily pauses the job.
- **Regrouping** — unit is withdrawing toward the safest useful friendly concentration.
- **Completed / Released** — job is finished, reservation is released, and the unit may be reassigned.

The initial job kinds are Scout, Escort, and MilitaryEngagement. A unit cannot be simultaneously owned by two jobs. Job ownership changes must be explicit and observable; fog-of-war alone is not evidence that a unit died or that a job completed.

## Scout job doctrine

- Scout movement uses explicit Move commands to assigned observation points. Do not use attack-move for scouting.
- Sweep the sectors adjacent to the starting sector, including diagonal sectors where the map topology supports them. Prefer pathable high-ground observation points that reveal approaches without crossing into the enemy's primary base.
- After the initial cheese/early-pressure sweep, move the scout to a forward observation post with the enemy ramp/approach in vision. Maintain vision coverage; a sector must not remain stale indefinitely. Refresh or rotate scouts when vision age exceeds the configured coverage interval.
- A scout is an observer and skirmisher, not an independent attacker. It may fire only on a currently visible, valid target and only when its weapon is ready and the target is in authoritative weapon range. While its weapon is cooling down, issue movement to preserve distance and vision; resume observation movement once safe.
- If an enemy closes inside the configured danger distance (initial experiment: 9 world units), withdraw toward the nearest safe friendly concentration. Choose the route using friendly force strength and threat direction, not simply geometric distance. Prefer the larger friendly group, but never choose a regroup point that moves deeper into the threat envelope.
- Nearby units in adjacent sectors may receive a cover/escort job when the scout is threatened, unless they are already committed to a higher-priority engagement or objective.

## Escort job doctrine

An escort protects a moving asset or group, not merely follows its position.

- Maintain a protected body around the asset and place faster units at forward, lateral, and rear observation positions.
- Preserve flank coverage and report threats early; do not allow every escort unit to collapse onto one waypoint.
- Match the convoy's progress to the protected asset's safe movement speed. Faster Marines may advance to observation points, then return to the moving screen.
- Use the same weapon-cooldown movement doctrine as scouts. During a firing pass, units fire when ready and reposition during cooldown; do not issue uncontrolled attack-move orders.
- For a Tank convoy, Marines screen and observe while the Tank advances at its own safe pace. Formation spacing and pathability must prevent the Marines from blocking the Tank or crossing its firing lane.

## Military engagement doctrine

Engagement jobs authorize combat. A visible enemy alone does not authorize a scout or escort to abandon its job.

- Build a current target set from visible enemy units and authoritative game data.
- Allocate fire teams across targets. Estimate effective volley damage using weapon attacks, damage bonuses, armor, upgrades, shields, health, and target attributes. Assign enough attackers to meet the chosen kill threshold while minimizing overkill.
- Spread initial volleys across as many valuable targets as practical; retain a small cleanup reserve for damaged survivors and targets whose health falls below the planned volley.
- Recompute assignments when target health, upgrades, weapon cooldowns, unit membership, or visibility changes. Never issue attacks against stale or invisible targets.
- Hold formation and engagement boundaries unless the commander explicitly authorizes pursuit. Scouts and escorts keep their own rules of engagement until their job is changed.
- Withdrawal is toward the nearest safe concentration of greater friendly strength, with hysteresis to prevent advance/retreat oscillation.

## Terran roster and capability rollout

The existing roster/tech controllers are the starting inventory, not proof of completed operational behavior. Bring capabilities online in dependency order and verify each through observed orders and completed units:

1. Barracks infantry: Marine, Reaper, Marauder, Ghost.
2. Factory: Hellion, Widow Mine, Siege Tank, Cyclone, Thor.
3. Starport: Viking, Liberator, Banshee, Raven, Medivac, Battlecruiser.
4. Add-ons and research: Reactor, Tech Lab, Combat Shield, infantry weapons/armor, and each supported unit's prerequisites.
5. Defensive/economic capabilities: Bunker, Missile Turret, Sensor Tower, repair assignments, MULE lifecycle, expansions, and air/ground mode changes.

The roster scheduler must not treat "one unit observed" as a standing composition target. Use explicit desired counts and composition goals. Avoid starving the Marine production baseline or critical upgrades just to demonstrate a unit type.

## Implementation status at the current development baseline

The repository already contains production, expansion, Orbital/MULE, tech-structure, upgrade, specialist-roster, Marine-combat, scouting, squad, and per-unit FSM components. However, the current strategic job planner explicitly executes Scout postings only; other job kinds are rejected until validated executors are registered. The current Marine combat planner selects one shared focus target for all Marines, so it does not yet implement the requested distributed volley/cleanup allocation. Dedicated Scout reservations are excluded from combat target damage estimates, and the action translator limits retreat regrouping to Marines with active combat decisions so a Scout cannot steer the fighting squad's retreat vector. The combat cooldown translator still does not implement the full job-aware scout/escort behavior above.

The opening orchestration now enables ordinary expansion production after the starting Orbital morph is observed and at least two Barracks are observed; the second Barracks does not need to be complete. A designated streaming expansion area continues to use its explicit streaming state as the gate. The expansion controller receives a separate reservation that excludes its own Command Center cost while preserving other pending opening commitments (including follow-up Depot/SCV, Orbital, and first-Refinery reserves). It does not reserve a builder or request placement until the bank covers the 400-mineral Command Center cost above those commitments. Deterministic coverage verifies that the builder remains unreserved below that threshold. This is implemented on development; repeatable match traces are still required to prove the first safe affordability window and actual construction start before changing the SCV timing schedule.

## Delivery order and acceptance

1. **Opening schedule** — add explicit Depot-start, Barracks-start, Orbital-handoff, and expansion-affordability phases. Unit tests cover exact boundary loops, unavailable build-time metadata, supply blocks, reservation conflicts, and duplicate/pending orders.
2. **Early expansion gate** — implemented on development: admit the Command Center while Barracks two is observed (without waiting for completion), only after the 400-mineral cost is genuinely unreserved and the builder/site are valid. Deterministic tests cover the unreserved-cost boundary; match traces must still confirm Orbital, required Depots, and gas progression retain priority.
3. **Generic job lifecycle** — add typed Scout, Escort, and MilitaryEngagement assignments with exclusive reservations, preemption rules, expiry, and observable state transitions.
4. **Scout sector sweep** — derive adjacent/diagonal sectors from map topology and visibility age; validate high-ground/pathable observation positions; test the 9-unit threat response and strength-weighted regrouping.
5. **Escort and convoy screen** — test forward/flank/rear observation roles, protected-asset pacing, and no duplicate unit ownership.
6. **Distributed fire control** — replace single-focus allocation with damage-aware target groups, one-volley assignment, and cleanup reserve. Validate against game-data-driven weapon/armor/upgrade cases.
7. **Roster and tech integration** — prove every supported unit can be produced through observed prerequisites, add-ons, resources, and producer availability; then prove its field behavior rather than stopping at production.
8. **Headless/live evaluation** — run repeatable ServerSC2 matches and compare opening traces, job transitions, vision coverage, target allocation, losses, production throughput, and completed tech.

Passing unit tests or CI is not proof of live-match behavior. Every milestone needs both deterministic tests and match evidence.