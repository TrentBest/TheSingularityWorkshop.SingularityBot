> **Implementation boundary (2027-01-01):** This document contains architectural direction and historical Queen/creep design notes. The current executable Zerg path is the bounded `zerg.zergling.v1` first-pair opener plus the currently wired worker, extractor, expansion-scout, Overlord creep-screen, and single-lane Queen Inject controllers. There is no live Queen creep-tumor controller; historical tumor sections below remain design notes, not shipped or launchable behavior. Do not infer tumor placement capability from the Overlord `GenerateCreep` screen.

# Zerg map-wide scouting architecture

## Status and intent

### Implementation boundary (December 26, 2026)

The match-local `ScoutJobCatalog` is now wired into the Zerg scout dispatcher rather than existing only as a unit-tested model.

Implemented in the current runtime:
- Map-derived natural-search objectives are always opened, even when resource clusters are already visible. Observed expansion sites are added alongside them; neither source suppresses or deletes the other.
- All nine spatial-map sector centers are opened as persistent `SectorSweep` checkpoints. These are first-pass coverage objectives, not yet perimeter patrol routes or terrain-feature jobs.
- Each job captures its original `NormalizedObservation.GameLoop` in `OpenedAtGameLoop`. Repeated discovery preserves the same ID and opening frame.
- Jobs move through reservation, in-progress, deferral, suspension, resumption, and completion. Rejection, damaged-scout retreat, lost units, and lost movement orders return work to the queue tail; jobs remain in the catalog.
- The Zergling military opener preempts scout dispatch. Active assignments are suspended while the military runtime owns the command channel, then resumed at the queue tail after that milestone completes.
- The dispatcher runs continuously during the bounded Zerg opening runtime and reconciles assignments against action results and observed movement orders. A short order-visibility grace period prevents immediate reassignment while SC2 catches up.
- Opening Overlord choreography is now explicit: Overlord 1 receives a start-axis adjacent-sector transit immediately, then its matching sector sweep; Overlord 2 is directed to another sector; Overlord 3 may scout the opponent half. Static map jobs are materialized one per observation frame, and observed resource-cluster jobs refresh at a bounded cadence after static seeding.
- If the first Overlord is already committed to an external order, the second eligible Overlord may fill the opening transit role; the third remains reserved as the first deliberate opponent-half scout. The home sector and opening sector are excluded from duplicate assignments.
- Overlord scouting has no unit-count gate. The first Overlord receives an immediate start-axis sector-center transit job, then its matching sector sweep; the second receives a distinct uncovered sector; the third is deliberately eligible for opponent-half sector reconnaissance without requiring an enemy-side town hall. Later Overlords claim distinct uncovered work. Existing external orders remain authoritative.
- Opponent-start jobs retain an Overseer capability requirement. Overseers can therefore take deeper opponent reconnaissance independently of Overlord territorial permissions. This is routing eligibility, not yet Overseer production.
- Job-kind priority is assigned by the catalog's central policy; the unit dispatcher supplies scope and capability constraints rather than inventing its own priority ranking.
- Queen Inject and creep-tumor ability resolution now selects the primary SC2 command (`LinkIndex=0`) using normalized `LinkName`, `FriendlyName`, or `ButtonName`. This matches the captured game data (`SpawnLarva` / `Effect InjectLarva`; `QueenBuild` / `Build CreepTumor Queen`) instead of searching for nonexistent link names. Live energy-spend/cast verification is still required.
- The December 27, 2026 Zerg Acolyte LE `OnStart` capture confirms Overlord `GenerateCreep` as the primary `LinkName=GenerateCreep`, `LinkIndex=0` command (ability 1692); the paired `LinkIndex=1` command (1693) is StopGenerateCreep. `Sc2GameDataCatalog.GenerateCreepAbilityId` now resolves the primary dynamically and fails closed if it is missing or ambiguous. Queen Inject and tumor-placement ability IDs are resolved from authoritative SC2 game data. A bounded Queen Inject controller is now live after the opening: it selects an available Queen with at least the SC2 Inject energy cost, targets a completed Hatchery/Lair/Hive without the Inject timer buff, correlates the action result, and waits for the observed buff before considering the task complete. Observed SC2 buff IDs are now preserved in normalized unit facts for this reconciliation. This is one Inject lane, not yet a full Queen distribution/economy policy. There is still no live Queen creep-tumor controller. The live Overlord creep screen remains a separate capability-gated controller behind the visible Zergling/Queen force. The Overlord command is latched until its order is observed, with bounded retry after rejection or missing order evidence. A screen Overlord withdraws to a completed base below 50% health; at exactly 50% it may continue screening. Tumor-aware multi-Overlord assignment and live activation/creep-growth verification remain outstanding.
- The economy controller uses a four-supply Overlord reserve. Drone production also preserves the resolved Queen mineral cost.

Still outstanding before calling the whole scouting/economy system operational:
- Expand incremental job seeding beyond natural-search, observed expansion, sector checkpoints, and opponent-start objectives to destructibles, towers, terrain platforms, perches, chokepoints, and buildable regions.
- Connect Zergling/military jobs to the same catalog and implement shared defense/attack preemption with resume semantics.
- Add Overseer production and validate opponent-side routing in a live match.
- Improve route/risk ranking beyond straight-line distance and add visibility freshness/contact uncertainty.
- Extend the bounded per-frame seed queue to all dynamic terrain/landmark producers and add measured maximum frame-cost acceptance thresholds.
- Verify Inject ability resolution and observed energy spend, Queen creep tumor placement, and natural Hatchery completion in a controlled match.

The current catalog is match-local in-memory state. It is durable across assignment lifecycle transitions within a match, not serialized across matches. A shared `ZergTownHallFootprintReservations` authority is now wired into the live host: it refreshes observed own Hatchery/Lair/Hive footprints from visible SC2 units, records the pending SC2-approved expansion center, and rasterizes each authoritative build-ability `FootprintRadius` onto the captured SC2 placement grid. Own-townhall and pending-expansion cell sets are compared directly against the candidate tumor footprint's rasterized cells; missing grid or footprint evidence fails closed. This currently enforces direct footprint-cell non-overlap; a separate clearance margin still needs a defined policy. The authority is exposed to future Queen/tumor consumers. The live Queen Inject controller does not place tumors; no live tumor consumer is registered yet. SC2 placement queries remain the final legality check.

This document defines the target scouting architecture and the first implementation sequence. It is a design contract, not a claim that every map feature, job producer, or unit behavior below is already implemented or match-verified.

Scouting is a persistent map-intelligence service. It creates work from map geometry and observed events, keeps that work available independently of any particular unit, and lets capable idle units claim it. A scout is not sent to one fixed rally point and then forgotten. The bot continuously improves its knowledge of the entire map.

The public mental model is:

```csharp
scoutJobs.EntireMap
    .HighestPriority(...)
    .ByScoutsLocation();

scoutJobs.BotSide
    .HighestPriority(...)
    .ByScoutsLocation();

scoutJobs.OpponentsSide
    .HighestPriority(...)
    .ByScoutsLocation();
```

These are query scopes over a shared job board, not three separate maps or queues. Every location carries the same spatial identity and evidence model.

## 1. One match map, built early

During the first observations, construct the match's static spatial index and seed its initial scouting catalog. Do not wait until a unit asks for work to discover the map.

Inputs are authoritative match data, not per-map constants:

- `ResponseGameInfo.StartRaw.PlayableArea`, `MapSize`, and `StartLocations`.
- SC2 pathing, placement, and terrain-height image layers.
- Match game data for unit/building footprints, movement capabilities, sight, and weapon ranges.
- Normalized observations for friendly/enemy/neutral units, resources, destructibles, towers, and structures.
- Later observations for visibility, discoveries, destruction, and contact updates.

The existing `SpatialMapFactory`, `Sc2SpatialTerrainFactory`, `SpatialTerrain`, and `SpatialTopology` are the foundation. Build immutable geometry once; update observed occupancy and intelligence incrementally. Do not insert a second frame scheduler or let individual controllers reconstruct their own map.

The static catalog should be ready before the first Overlord or Zergling asks for a scouting job. It is acceptable for some map objects to be unresolved until vision reveals them. A hidden resource field is not a known resource field.

### Geometry attached to every location

Each job location is tagged with:

- **Side:** Bot, Opponent, Neutral, or Unknown. The side axis is derived from actual spawn anchors, not an assumed left/right map split. Preserve multiple opponent-start candidates until evidence resolves them.
- **Quadrant:** one of the map's four broad quadrants.
- **Sector:** stable 3x3 sector identity, plus neighboring sectors.
- **Terrain region/platform:** connected pathing region and, where available, connected buildable surface / height band.
- **Position and footprint:** world-space point or region, plus the relevant unit/building footprint where applicable.
- **Evidence:** source, first-known game loop, last-verified game loop, visibility state, confidence, and any unresolved alternatives.

These tags are cached geometry/intelligence metadata. They do not assert ownership or control.

## 2. Initial scout-job catalog

Seed jobs in deterministic order, then refresh them as new observations arrive. The first catalog includes:

1. **Opponent start candidates.** Add every SC2 start location other than our resolved start. Until the opponent is identified, retain each as a candidate rather than inventing an enemy base. Tag side, quadrant, and sector.
2. **Sectors.** Add sector sweep jobs, initially ordered by route cost from our start and then outward. Keep sector identity stable even as side classification is unresolved.
3. **Expansion candidates.** Add each confirmed resource-cluster expansion as soon as the mineral/geyser evidence is observed. Also create *search* jobs for plausible expansion/buildable regions so an Overlord can reveal resource clusters that are not initially visible. A search region is not yet a confirmed expansion.
4. **Destructibles.** Add each observed destructible as an intelligence landmark. Track its current state; remove or complete the job only after destruction is observed.
5. **Overlord perches.** Identify candidate cells that are inaccessible to ground movement but reachable to flyers. Prefer positions with useful sight, a safe escape route, and low known anti-air exposure. A non-pathable cell alone is not proof of safety.
6. **Buildable 3x3 structure areas.** Derive candidate regions that can fit an authoritative 3x3 footprint. Rank by proximity to our start for the initial friendly-side sweep, then include the rest of the map. Use footprint-aware placement cells, not a loose bounding box.
7. **High-ground platforms without resources.** Add connected high-ground surfaces that are not already explained by a resource site. Do not discard small shelves or pockets merely because a larger platform exists.
8. **Low-ground platforms without resources.** Add lower surfaces as well; proxy structures and hidden movement can use them.
9. **Chokepoints.** Derive narrow pathing connections between larger regions and retain both the choke location and the regions it connects.
10. **Xel'Naga towers.** Add each tower as an observation objective and track whether it is currently controlled/visible. Do not assume a tower exists on every map.

Map-derived candidates and observed objects have different evidence states. For example, a terrain-derived buildable region is a search objective; an observed mineral line plus a legal Hatchery placement is a confirmed expansion candidate.

### No hard-coded expansion coordinates

Do not maintain a hand-authored coordinate list for each map.

Use SC2 start locations and map grids for static geometry. Use observed neutral mineral/geyser clusters to identify actual resource sites. Use pathing/terrain geometry to seed search jobs when the resource site is hidden. Once the Overlord reveals the area, associate the newly observed resources with the search region, derive a Hatchery anchor behind the mineral line, and ask SC2's placement query to validate the footprint.

This breaks the previous circular dependency: the scout must not require a fully observed mineral cluster before it can receive a job that reveals that cluster. If the first natural is not yet known, assign the Overlord a map-derived search/approach objective toward the best reachable candidate region. Promote it to a confirmed expansion only after resource and placement evidence arrives.

A map may have several possible starting locations. That is not the same thing as knowing all expansion locations. Keep those concepts separate.

The first implementation seeds four map-relative search waypoints along the corridor from our actual friendly start toward the playable-map center (18%, 30%, 42%, and 49% of that vector). These are ordered reconnaissance waypoints only: they are not labeled as Hatchery anchors, do not assert that a mineral line exists there, and do not bypass SC2 placement validation. The fractions scale with map dimensions and automatically rotate with spawn orientation; they are not per-map coordinates. Once visible resource evidence is available, the existing resource-cluster planner takes precedence and supplies candidate town-hall anchors for placement validation.

## 3. Job model and query surface

A scouting job is a durable record independent of its assigned unit. Minimum fields:

- Stable job ID and job kind.
- Target point, region, or entity identity.
- Side, quadrant, sector, and optional terrain-region IDs.
- Priority within the scouting domain.
- Created/updated game loop and last successful verification loop.
- Status: Available, Reserved, InProgress, VerificationPending, Completed, Invalidated, or Suspended.
- Required evidence to complete it.
- Current reservation/owner and lease expiry.
- Risk policy and allowed unit capabilities.
- Provenance and confidence.

The board supports the fluent query shape above. Scope filters the same catalog; `HighestPriority` ranks eligible jobs within that scope; `ByScoutsLocation` uses the requesting scout's position, movement mode, route cost, and risk tolerance to break ties. It must not mean straight-line distance only.

The query should rank by, in order:

1. Urgent intelligence / verification work.
2. Unvisited and stale objectives, with never-visited work ahead of recently verified work.
3. Strategic value (opponent start, likely proxy region, expansion, choke, tower, platform).
4. Reachability and route cost for this unit's movement class.
5. Expected information gain and safe escape.
6. Stable deterministic tie-breakers.

A job's strategic importance and a unit's ability to reach it are separate facts. A ground-only Zergling cannot claim a flyer-only perch. An Overlord can claim it, subject to anti-air risk.

## 4. Contact memory and uncertainty

When an enemy unit is first encountered, create or update a contact record and a verification job. Retain:

- Unit tag when known, unit type, owner, and movement class.
- Last observed position and game loop.
- Last observed health/shields and relevant capabilities when available.
- Last-seen visibility provenance.
- Estimated maximum movement speed and uncertainty radius.
- Candidate sectors/regions intersecting the uncertainty envelope.

While the unit is unseen, grow the uncertainty radius from elapsed game loops and its maximum plausible movement speed:

`radius(t) = initialUncertainty + maxSpeed * elapsedGameLoops / loopsPerSecond`

Use map pathing/region connectivity and known movement constraints to refine the envelope; a flyer and a ground unit do not share the same reachable space. The circular radius is a conservative outer bound, not a claim that the enemy can move through cliffs or walls.

On re-observation:
- If the same unit is visible, update its last-seen position/time, reset the uncertainty envelope, and continue tracking.
- If the location is currently visible and the unit is absent, mark the old location as disproven for that observation; do not infer destruction unless death/destruction evidence exists.
- If the unit is seen elsewhere, update its track and keep a verification job for the new last-known location as appropriate.
- If its tag is explicitly dead, retire the live contact and complete or close its tracking job with destruction evidence.
- If visibility is absent, retain the remembered contact. Fog of war is not evidence of death.

This is how we detect a Medivac taking an alternate route: a sighting creates a high-value air-contact record, a response job is created for nearby capable units, and if it disappears the search envelope expands through plausible air routes until vision verifies or invalidates the old position.

## 5. Unit job arbitration

Every eligible unit should have useful work, but it must have only one authoritative movement/command owner at a time.

Scouting is the lowest-priority general assignment. It fills otherwise idle time:

- The starting Overlord receives an immediate opening-transit job to the center of the first adjacent sector along the start-location axis. On arrival it claims that sector's durable sweep job. Natural/expansion discovery continues independently in the background.
- Newly morphed Zerglings and other military units become eligible for scouting when they have no higher-priority order.
- Idle Mutalisks, Overlords/Overseers, and ground units claim only jobs compatible with their movement and vision capabilities.
- Units spread across distinct jobs; avoid sending every scout to the same waypoint or sector.
- Completed or invalid jobs return to the board only when their evidence/refresh policy says they should.

When a military job appears, it preempts a unit's scout reservation immediately. The unit releases or suspends its scouting job, keeps its progress and evidence, and joins the military job. After the military commitment completes, it can claim another scouting job (or resume its prior one if still valuable). A scout must never continue a low-priority sweep while a concrete urgent defense/attack assignment is waiting.

The arbitration order is conceptually:

1. Survival / emergency retreat.
2. Immediate defense and urgent military response.
3. Assigned attack, escort, or tactical maneuver.
4. Strategic production, construction, and economy commitments.
5. Scouting and map coverage.

The exact ordering is owned by the shared job/commander policy, not duplicated inside the Overlord controller.

## 6. Creep-tumor placement must respect townhall footprints

This is a hard placement invariant for any future Queen/tumor or other creep-tumor placement controller:

- Never place an own creep tumor on, inside, or in the reserved footprint/clearance of an own planned or existing Hatchery, Lair, or Hive site. This includes expansion sites selected by the townhall planner before a structure is visible, not only completed bases.
- Treat an own expansion reservation as authoritative until the expansion is cancelled, invalidated by fresh placement evidence, or completed. A creep controller must query the shared expansion/site reservation authority rather than maintain a competing list of candidate bases.
- Enemy-side denial is an explicit exception only when the opponent race is confirmed as Zerg and the objective is to deny or delay that opponent's Hatchery/Lair/Hive expansion. In that case, a tumor may deliberately occupy a legal enemy expansion footprint or its critical approach/placement cells when SC2 placement rules permit it.
- Do not apply the denial exception to an unknown opponent race, a non-Zerg opponent, or a speculative enemy site without sufficient map/expansion evidence.
- A blocked tumor candidate must be rejected before command submission and recorded with a reason such as `OwnTownHallFootprint`, `OwnExpansionReservation`, or `EnemyZergExpansionDenial`. Never rely on SC2 rejecting a bad placement as the safety mechanism.

The policy should be implemented as a shared, footprint-aware placement decision used by both expansion planning and tumor placement. Point-distance checks alone are insufficient: use authoritative building footprints/placement cells and retain the expansion planner's reservation while the Drone is travelling or the Hatchery build is pending.

Current status: this is a design invariant, not a claim of implemented tumor behavior. The executable source currently has an Overlord `GenerateCreep` screen, but no Queen/tumor placement controller. Integration and tests must cover own existing townhalls, pending friendly expansion reservations, non-Zerg opponents, confirmed Zerg opponents, and cancellation/release of a reserved expansion site.

## 7. Safe map coverage and opponent-side doctrine

The goal is persistent map vision, not donating units to the opponent.

On our side, use overlapping routes and distinct scouts to keep vision current across likely attack lanes, expansion approaches, and resource sites. Keep lings moving through the back country and between sectors so a long alternate route does not become a blind corridor.

On the opponent's side, scout from safe edges, sector boundaries, perches, and retreat-connected positions. Do not enter the enemy main base merely because it is the next geometric waypoint. A deep incursion is permitted only when the unit has a sufficiently safe, pathable/flight-valid exit route under current threat evidence. Otherwise, sweep back and forth outside the lethal envelope and let broad map coverage expose movement.

Safety is unit-specific:
- Ground scouts need a connected ground route and a known retreat path.
- Flyers need a flight route and anti-air threat assessment; ground-inaccessible perches may still be exposed to anti-air.
- A low-health Overlord should retreat before accepting a new exploration job.
- A Zergling can trade some survival for information only when the strategic policy explicitly values that information; scouting is not a blanket suicide order.

Coverage is measured by observed visibility over cells/footprints and by last-verified time, not by a unit merely reaching a waypoint. A sector is not "clear" because one scout visited its center.

## 7. Dynamic response jobs

Enemy sightings feed the same board and job arbitration system.

Examples:
- **Medivac / air transport sighting:** create an air-contact track and a response/containment job. Evaluate friendly units within a route-aware response radius; assign nearby anti-air-capable units, while retaining the expanding last-seen envelope if the target escapes vision.
- **Enemy ground force:** create a threat contact and a defense/engagement job for units able to respond. Keep its last-known location and uncertainty region for follow-up.
- **Enemy structure or builder in an unexpected region:** create a proxy-investigation job. Classify it as suspected until evidence proves the structure's role and location.
- **New expansion/resource cluster:** create or promote an expansion intelligence job and refresh nearby sector priorities.
- **Destructible removed / tower captured / region newly visible:** update or complete only the corresponding evidence-backed job.

The contact record is intelligence. The response job is military work. Do not conflate them: the enemy can leave, but the bot still needs to remember where it was last seen and what area remains uncertain.

## 8. Acceptance and implementation sequence

Build this in slices, preserving the working Terran behavior and current action lifecycle.

### Slice 1 — Map catalog and location-based jobs
- Build the map catalog from `StartRaw`, terrain grids, topology, and normalized observations during startup.
- Add stable side/quadrant/sector tags to each job.
- Add location-based scout jobs independent of unit assignment.
- Add query scopes for EntireMap, BotSide, and OpponentsSide.
- Add tests for spawn-orientation independence, multiple opponent-start candidates, deterministic ordering, and jobs existing before a scout is assigned.

### Slice 2 — Break the first-natural discovery deadlock
- Seed search jobs from reachable map geometry before requiring hidden mineral clusters.
- Derive candidate expansion anchors from observed neutral resource clusters when available.
- Send the starting Overlord to the best first-natural search target in the current controlled-match experiment.
- Record candidate source, route cost, placement query, observed resources, and final acceptance/rejection.
- No map-specific coordinate tables.

### Slice 3 — Unit assignment and preemption
- Make Zergling, Overlord, Overseer, and other eligible military units claim jobs when otherwise idle.
- Add reservations/leases and deterministic distinct-job assignment.
- Suspend scout work immediately when a military/survival job wins; preserve progress and resume later.
- Prove one accepted owner/action per unit per frame.

### Slice 4 — Contact tracking and response
- Track last-seen contacts with speed-bounded uncertainty envelopes and movement-class path constraints.
- Generate response jobs for enemy units and structures.
- Verify/invalidate old locations only from current visibility or explicit destruction evidence.
- Add the Medivac alternate-route scenario to recorded-observation tests.

### Slice 5 — Terrain-derived coverage objectives
- Add footprint-aware 3x3 buildable regions, high/low-ground platforms, perches, chokepoints, destructibles, and Xel'Naga towers.
- Maintain per-cell/per-footprint visibility evidence and freshness.
- Add risk-aware route planning and retreat/escape validation.

### Match acceptance
A live controlled match must show, with game-loop evidence:
- Initial map catalog creation and Overlord assignment before a hidden-resource dependency stalls it.
- Overlord moves to the selected map-derived first-natural search target.
- Mineral/geyser discovery promotes the search target into a validated expansion candidate without a map-specific coordinate.
- Zerglings and other idle military units claim distinct scouting jobs and maintain broad vision.
- A newly observed enemy contact creates a response job; the response preempts scouting and joins the correct units.
- Last-seen uncertainty grows while hidden and is corrected by new vision.
- Opponent-side scouts avoid unsafe deep entries and retain viable exits.
- Terran regression behavior remains unchanged.

A build or passing unit test proves only the software contract exercised. Persistent map vision, safe opponent-side sweeps, and successful combat response require recorded-observation and live-match evidence.


## 9. Zerg territorial scouting and air-superiority doctrine

The live Overlord rule is deliberately simple and does not depend on how many Overlords exist:

1. An Overlord may claim friendly-side and neutral scouting jobs.
2. An Overlord may not claim an opponent-side job merely because it is idle or because another Overlord is already scouting.
3. A completed friendly Hatchery, Lair, or Hive in an opponent-side sector establishes that sector as bot-owned.
4. Once that ownership exists, Overlords may claim scouting jobs in sectors immediately adjacent to the owned sector, including diagonal neighbors. The rule is recalculated from current observed town halls each frame.
5. Overseers retain the deeper opponent-side reconnaissance role; their greater speed and sight range should be represented as explicit movement/vision capabilities in the job cost and observation model, not as a guessed fixed bonus.

This is not an Overlord-count policy. The only Overlord restriction is territorial eligibility plus survival and higher-priority action arbitration.

### Desired Zerg macro sequence

The next strategic acceptance target is:

1. Spawning Pool early, justified by the need to start Queen Injects. Prefer a legal 3x3 site on the outside edge of the mineral line beside the geyser, biased into the corridor between that geyser and the Hatchery so the Pool can serve as an initial obstruction against units approaching the worker line.
2. While the Pool constructs, once the construction Drone is confirmed consumed and its replacement Drone Egg is observed, resume Larva production toward 14 total Drones (one or two additional workers depending on the live count and supply). Supply restoration and the Queen mineral reserve remain higher-priority gates.
3. Natural expansion.
4. One Drone.
5. First Queen.
6. Overlord supply as required by actual free supply.
7. Extractor.
8. Two Drones.
9. Queen at the new expansion.
10. Morph the primary Hatchery to Lair as soon as the authoritative mineral/gas costs and prerequisite state allow.
11. Research Zergling speed.
12. Grow toward 30 Drones.
13. Grow toward approximately 16 Queens, using the natural and later bases as production locations while preserving the stationary Inject assignment at each base as appropriate.
14. Evolution Chamber, then Spores and Spine/Sunken defenses according to observed threats.

The Spawning Pool placement planner generates map-relative candidates, then ranks them toward the observed mineral-line geyser and the corridor between that geyser and the main Hatchery. SC2's placement query remains the final legality check. This is a geyser-side placement preference, not yet a proven ramp/chokepoint blocker: exact ramp-facing orientation and pathing-based choke coverage still require terrain/pathing evidence and controlled-match validation. The order is a priority schedule, not a blind fixed script: supply, resources, prerequisites, placement validation, and action-result/observation reconciliation remain authoritative. A queued action is not a completed structure or unit. The production target policies now enforce a global ceiling of 30 Drones and a strategic ceiling of 16 Queens. These are total army-wide targets, not per-base quotas; resource, supply, prerequisite, and action-evidence gates still determine when an order can be issued.

### Overseer contamination and overwatch FSM doctrine

Overseers are the preferred deep reconnaissance and production-disruption aircraft because they are faster and have longer sight than Overlords. The intended behavior is an FSM-driven operation, not a one-shot attack command:

- Maintain a live map of enemy structures, their production value, defensive coverage, anti-air threats, and last-verified visibility.
- Estimate the number of Overseers needed per target building; the current planning heuristic is eight Overseers per building for a coordinated suppression attempt. This is a planning target to validate, not a hard-coded SC2 ability mechanic.
- An energy-bearing caster Overseer is the strike unit. Other Overseers and, when justified, Overlords form a disposable/rotating screen to draw defensive fire and open a short safe approach window.
- Before entry, estimate the target's defensive envelope and a survivable exit route. If the target cannot be approached and exited within the risk budget, abort the cast and continue overwatch; do not feed the caster into certain loss.
- After Contamination is accepted, immediately transition the caster to egress. Choose the safest route among map corner, map-edge midpoint, or map center using current anti-air threat, path distance, and observed visibility.
- Once outside the immediate threat envelope, follow the map perimeter to the map midline, traverse the midline, then sweep the opponent half while avoiding known attack ranges and maximizing vision.
- Use the Overseer's longer-range vision mode for observation and route planning. Advance by bounded legs: move roughly halfway toward the next useful observation point, re-evaluate threats and visibility, then continue or divert.
- Screen units peel away when their health falls below 50%, return to a safe recovery area, and resume scouting after recovery. Overlords may participate as screen/vision units only when their territorial and survival policies permit it.
- Every movement, cast, screen, retreat, and resume transition is owned by an explicit FSM state with observation-confirmed completion, action-result reconciliation, timeout/recovery behavior, and a single command owner per unit.

The eight-per-building estimate, bait/screen behavior, 50% peel threshold, map-edge escape choices, and overwatch sweep are strategic doctrine to implement and tune. They are not yet implemented or match-verified. In particular, the current code must not claim Contamination, Overseer production, long-range vision mode, or healing/recharge cycles are operational until a controlled match demonstrates them.


## Expansion placement retries and stable scout identity

Observed expansion scout jobs use integer-quantized coordinates for both their
stable ID and stored target. Resource-cluster estimates can move fractionally
between observations; storing a raw floating-point target under a rounded ID
would reopen the same job with conflicting geometry.

Hatchery placement now sweeps 33 candidates around each resource-derived
anchor: the original 3×3 near-site order, followed by a coarse 5×5 outer grid
reaching eight world units along both axes. This reaches buildable footprints
that can sit beyond an unbuildable mineral-line anchor. SC2 remains authoritative: a Hatchery is submitted only at a candidate
accepted by the placement query. If the full sweep is rejected, the controller
records each candidate/result and waits 32 game loops before reacquiring a
Drone and retrying, rather than flooding the host with the same query every
frame.


## Opening timing: pre-position the natural Drone and accelerate Lair

The first natural expansion controller begins preparation when the mineral bank
is approximately 50 minerals below the authoritative Hatchery cost (350 on the
current ruleset), or when the staged worker milestone is reached. It reserves a
Drone, requests SC2 placement validation, and issues a Move order to the approved
site while the remaining minerals accumulate. It waits for the Drone to arrive
and its Move order to clear before submitting the Hatchery command at the full
cost. This overlaps travel with resource banking instead of starting the trip
after the bank reaches 350.

After the first Queen is actually completed, the opener starts the main-base
Extractor as soon as the natural Hatchery is observed constructing. Once that
Extractor is complete and the primary Hatchery can afford the morph, it submits
the Lair upgrade before queuing Queens two and three. The fourth-Queen milestone
still follows the first completed Lair.

The current Pool site policy is only a geyser/mineral-line preference. It does
not yet know whether the selected geyser faces the main ramp, the natural, or a
pocket-expansion approach. A future map-layout pass must classify the main ramp
and natural route from SC2 pathing/height topology before claiming the Pool
forms a defensive wall. The owner's Acolyte LE run is specifically useful for
testing whether the nearest geyser-side Pool site was oriented toward a pocket
rather than the natural/main access.

The spatial topology now also exposes adjacent walkable-cell height transitions.
At match start the bot reports their count and the strongest eight height steps,
including world-space midpoints. Because each reported edge joins two pathable
cells, these are traversable elevation changes rather than arbitrary cliff
boundaries. They are evidence for ramp discovery, not a complete ramp/choke
classifier: transition edges still need clustering, route association from main
to natural, and corridor-width measurement before the Pool preference changes.

## 11. Frame-budgeted scouting and opening Overlord choreography

The scout manager is a persistent, incremental planner. It must never rebuild, score, and sort the entire map catalog synchronously in one observation frame.

### Planning budget

- Separate immutable map preparation from observation-driven job discovery.
- Cache the map's sector geometry, start-location axis, neighbor graph, and candidate sector centers once.
- Advance job discovery through a deterministic cursor. Each game frame performs a bounded amount of work (for example, one sector or a small fixed batch of candidates), then yields.
- Maintain cached queue-order and priority indexes for the job board. Rebuild those indexes only when a job is opened or changes lifecycle state; scouts filter the cached order instead of sorting the full board on every observation.
- Cache resource-cluster extraction and refresh it only when relevant neutral/resource observations change; do not repeatedly recluster every visible mineral field on every frame.
- Keep the job board usable while it is being populated. Dispatch from the already-built portion immediately; later frames extend the queue.
- Keep per-frame work bounded and predictable. No blocking wait, full-map rescan, or all-candidates sort in the action path.
- Preserve stable job IDs and original opening game loops across incremental discovery. A partially built catalog is a valid state, not an error.
- Add diagnostics for planning items processed, elapsed planning time, pending work, and maximum frame cost. Tests should prove the work budget is honored over multiple calls.

### Opening Overlord assignments

The starting Overlord is a live strategic asset from the first observation. It must receive a move command immediately when map geometry and the unit are available; it must not wait for the second Overlord, a complete job catalog, or the natural-expansion scan.

1. Resolve the friendly and opponent start-location candidates and derive the start-to-start axis. If the enemy start is unresolved, use the candidate corridor rather than inventing a resolved enemy base.
2. Select the center of the first traversable-by-flyer sector adjacent to the friendly start sector and lying along that axis toward the opponent. Create a dedicated opening-transit job at that sector center and dispatch it to Overlord 1.
3. Arrival at that center completes both the opening-transit record and its matching sector-center checkpoint in the same observation. The Overlord then moves on to the next uncovered intelligence objective; it must not receive a redundant Move command to the same point.
3. On arrival, complete the transit checkpoint and let the Overlord claim the corresponding normal `SectorSweep` job. This keeps opening movement and durable intelligence work in one job system.
4. Overlord 2 receives a distinct next-best sector-center checkpoint, not the first Overlord's destination. Job selection must account for assignments already in progress so scouts spread out.
5. Overlord 3 is the first deliberate opponent-half scout. Its initial target is the best safe sector center on the opponent side along the start axis, with a route/retreat policy and no requirement to own an enemy-side Hatchery first. Opponent-start confirmation remains a separate, higher-value intelligence job.
   If the enemy spawn is not resolved, derive a provisional axis from the remaining SC2 start candidates and mark the corresponding far-side sectors as candidate-opponent intelligence; do not claim that a candidate is the confirmed enemy base.
6. Every subsequent Overlord receives the highest-value uncovered sector/expansion/perch job that is not already reserved or recently verified. Do not encode a permanent one-unit-per-sector limit; revisit stale or strategically important sectors when their evidence expires.
7. A damaged scout, urgent threat, or explicit higher-priority order can preempt scouting. Preserve the job and return it to the queue rather than losing progress.

The first three roles are opening priorities, not permanent hard-coded unit identities. If an Overlord dies or is unavailable, the next eligible Overlord fills the earliest uncovered role.

## 12. Forward creep network

Creep is a strategic map-control system. The desired result is fast, dense, connected coverage toward the opponent, with useful overlap from rearward sources rather than wasteful repeated casts in the same small area.

### Queen doctrine

- Keep a small home-defense reserve near mineral lines and town halls; do not park the entire Queen force there.
- The forward Queen group advances with the creep edge. It places tumors at the maximum legal forward reach from existing creep, subject to placement validation, energy, safety, and spacing.
- Prefer tumor locations that extend connected coverage toward the opponent and fill meaningful gaps. Avoid placing a new tumor where its useful coverage is almost entirely redundant with active tumors.
- Use the actual resolved Queen tumor ability and SC2 placement/creep validation. Do not assume a fixed 10/11 range if game data or query results establish a different legal range.
- Inject is still important: maintain enough Queens to inject productive town halls while assigning the majority of the available spread capacity to forward creep. Inject and creep roles should be explicit, observable, and reassignable as the map develops.
- Queens should not be left idle after a tumor. Once their command/energy/safety state allows, they advance to the next frontier position or support the forward group.

### Tumor lifecycle and coverage

- Track every observed active Creep Tumor by tag, position, owner, build/active state, cooldown/ability readiness when observable, and last successful spread.
- A newly planted tumor is not treated as immediately available for another cast. Keep its cooldown/planting lifecycle explicit.
- As soon as a tumor is active, create a coverage task for its next useful spread opportunity. A rear tumor should help fill the gaps behind the forward edge while forward Queens establish new depth.
- Reconcile predicted coverage with observed creep/placement evidence. Never claim a tile is covered merely because a cast was requested.
- Prefer connected frontier growth and gap filling. Overlap is useful when it closes a gap or protects a corridor; otherwise score it as diminishing information/coverage value.
- Reopen stale or invalidated coverage tasks when creep disappears, a tumor dies, or a previously legal location becomes unavailable.

### Overlord-assisted creep (capability-gated)

Create a dedicated Overlord creep-support manager, but activate it only when the active SC2 game data and researched/available abilities prove that the current Overlord can deploy creep. Standard Overlords must not be issued a guessed or unsupported ability.

When that capability is present:
- Assign eligible Overlords to active tumors or forward Queen tumor sites as mobile creep-support units.
- For an active tumor, position the Overlord at the farthest legal useful point within its verified deployment range, while preserving a safe egress route. It should be in position before the tumor's cooldown/planting window ends so deployment does not add avoidable idle time.
- For a forward Queen, position the Overlord near the maximum verified support range beyond the Queen's default reach, allowing the Queen and Overlord to create complementary coverage rather than identical circles.
- Keep assignments distinct and persistent; do not send several Overlords to the same tumor unless the coverage planner demonstrates a real gap or threat.
- Recompute the desired position when the tumor/Queen moves, the creep frontier changes, an enemy threat appears, or the ability/placement query rejects the candidate.
- Record requested, accepted, and observed deployment separately. A successful command response is not proof that creep appeared.

### Strategic operating picture

The default posture is forward spread with a limited home-defense reserve. Inject sustains the Drone engine; forward Queens create the advancing tumor chain; rear tumors and, when capability exists, Overlord support fill coverage gaps and reduce wasted cooldown time. The objective is comprehensive connected creep coverage as quickly as safe placement and the available energy/cooldowns permit—not simply the largest count of Queens or tumors.



## Mobile military scout participation

The scout-job catalog is the shared source of map-intelligence work. Zerglings and other mobile military units should become eligible for its jobs when not preempted by a higher-priority military operation. Zergling-specific sector sweep, dispersion, contact convergence, and bite-and-run behavior is specified in [zergling-capability-fsm.md](zergling-capability-fsm.md). The current Overlord-only dispatcher described above is an existing implementation boundary, not the desired final unit eligibility policy. Integrating ground-unit jobs must add ground-pathing/risk constraints and preserve the same reservation, action-result, observed-order, suspend, and resume lifecycle.
