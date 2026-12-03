# Unit Services, Spatial Intelligence, Jobs, and Action Lifecycle

## Status

Architecture direction for the next SingularityBot runtime evolution. This document records the intended contracts and migration sequence; it does not claim that the proposed services or behaviors are already implemented.

## 1. Runtime boundary and shared services

The SC2 runtime is the only layer that consumes raw protocol observations and submits protocol actions. It normalizes incoming state and publishes it through bot-owned services. Commanders and unit controllers must not accept `ResponseObservation`, raw SC2 unit objects, or protocol action objects as their public API.

The shared service surface is injected into commanders:

- `IUnitService`: unit identity, normalized facts, current/remembered visibility, positions, orders, capabilities, and queries.
- `ISpatialService`: map side, quadrant, sector membership, adjacency, occupancy, and route-aware spatial queries.
- `IIntelligenceService`: observed facts and remembered contacts, including freshness and confidence.
- `IThreatService`: known weapon ranges, threat envelopes, and risk assessments.
- `IPathingService`: reachability, route estimates, terrain and visibility constraints.
- `IJobService`: discoverable work and its lifecycle; job creation is not assignment.
- `IActionService`: command construction, submission tracking, result reconciliation, and observation acknowledgement.

These services share one normalized world model. They must not independently reconstruct contradictory views of the match.

## 2. Spatial membership is incremental

Map geometry is built once per match. Half/side, quadrant, and sector objects own their immutable bounds and precomputed adjacency.

Each located unit retains its current `MapSide`, `MapQuadrant`, and `SectorId`. On an update:

1. Test whether the point remains inside its current sector.
2. If it has crossed a boundary, test the current sector's adjacent sectors in the direction indicated by the violated X/Y bound.
3. Apply the same cached-membership rule to quadrant membership.
4. Reclassify the map side only when the point crosses its current side's dividing boundary (including the neutral tolerance).
5. If a unit teleports, is first observed, or crosses beyond an immediate neighbor, use the map's direct classifier as a safe fallback.
6. Move the unit between occupancy indexes only when its membership changes. Update its stored position and other facts without rebuilding every area index.

The ordinary movement path should be constant-time boundary checks and should not sort or scan all known contacts. Four-way sector adjacency is the default movement topology (up, left, right, down); diagonal adjacency may be exposed separately for tactical queries, but must not imply path connectivity.

Each sector, quadrant, and side maintains current occupancy and exposes counts and queryable members by alliance and visibility. Occupancy is a location fact, not a safety verdict.

### Safety and escape selection

A flee decision evaluates reachable candidate sectors along valid routes, not just the nearest cell. Its score should consider:

- visible and remembered enemies, with last-seen freshness;
- enemy weapon capabilities and attack ranges;
- friendly presence and available support;
- pathing connectivity, terrain and chokepoints;
- distance and travel time to shelter or a safer destination;
- uncertainty and the possibility that a remembered enemy has moved.

A sector with many friendlies may be safer, but raw occupancy alone cannot establish safety. The route and destination must both be evaluated.

## 3. Observation-backed unit API

The runtime ingests each SC2 observation and updates `IUnitService`. Consumers query stable bot-owned unit identities and typed facts. The service distinguishes:

- currently visible units;
- remembered units at their last known location;
- confirmed destroyed units;
- unknown or stale information.

A remembered enemy retains its unit definition/type, tag, last known position, and last-seen game loop. It is not treated as currently visible or as a valid live command target.

Commanders query units by predicates such as alliance, sector, capability, visibility, unit type, and ownership. SC2 protocol types remain behind the runtime adapter.

## 4. Commanders, orders, jobs, and unit execution

The hierarchy has three execution tiers:

1. **Supreme Commander(s)** create strategic orders describing a common desired outcome.
2. **Subordinate Commander(s)** interpret those orders and create, maintain, complete, or withdraw jobs.
3. **Unit FSM(s) and controllers** discover eligible jobs, select work, and execute it.

A job existing on the board does not mean it has been assigned to a unit. Assignment is a separate reservation/ownership decision. A unit can inspect available jobs and choose one according to capability, priority, travel cost, risk, and current commitments.

Commander ownership remains explicit: one authoritative commander owns a unit at a time. Transfers are explicit and observable. Group commanders may coordinate many units; single-unit and group command are roles, not additional hierarchy tiers.

The current advisor board can be migrated as the job-discovery mechanism, but its current scout postings are tied to a particular unit. The target model must support location-based jobs independent of the unit that eventually performs them.

## 5. Scouting jobs are location and evidence records

The scouting service maintains a dictionary keyed by known base location (and, where necessary, a stable location identity). Each entry records the base classification and a scouting job containing the last successful scouting game loop, if any.

- Unscouted locations sort before previously scouted locations.
- Previously scouted locations sort by oldest `LastScoutedGameLoop` first.
- Discovering an enemy base reclassifies that location from an unowned/unknown base candidate to an enemy base and retains a verification/scouting job.
- Discovering an enemy unit records its type/definition, tag, last known position, and last-seen loop, then creates a job to revisit that location.
- A scouting job is created independently of assigning a scout. Units discover and select available scouting work through the job service.
- A visit updates the last-scouted time only when the required evidence was actually obtained. Merely issuing a move command is not a successful scout.

Scouting a remembered enemy contact is a verification task: confirm whether the unit remains, moved, or was destroyed. The bot must not silently convert remembered position into current visibility.

## 6. Capability-driven FSMs and action vocabulary

Do not author a separate hard-coded FSM for every unit/action pairing. The runtime has an authoritative catalogue of commands and the unit capabilities that permit each command.

The catalogue is derived from match game data and bot-owned wrappers. It records, at minimum:

- stable bot-owned command identity;
- underlying SC2 ability identity and parameters;
- eligible unit types/capabilities;
- target requirements and legal target kinds;
- cost, range, prerequisites, and other known constraints;
- the wrapper that validates, logs, submits, and tracks the request.

A unit receives FSM capabilities from its declared/observed capabilities. An FSM state that wants to `Move`, `Attack`, `Gather`, `ReturnCargo`, `Build`, `Train`, `CallDownMule`, or another command invokes the bot-owned command wrapper through `IActionService`. It does not construct a raw SC2 action itself.

The catalogue must fail closed when ability metadata is absent, ambiguous, or incompatible with the unit. Unknown commands are not guessed.

## 7. Action lifecycle, acknowledgement, retries, and pooling

Every requested action is retained by the action service with a unique request identity and enough data to correlate it with the SC2 response and subsequent observations.

An action lifecycle distinguishes:

1. **Created** — validated domain intent.
2. **Submitted** — included in an SC2 action request.
3. **API accepted/rejected/unknown** — correlated with the per-action response result.
4. **Observed** — the expected order or state transition appears in a later normalized observation.
5. **Completed, superseded, expired, or failed** — the requested effect is resolved or no longer applicable.

API success means the request was accepted by the API; it does not necessarily mean the desired game-state effect has occurred. Observation acknowledgement is therefore a separate configurable policy.

Each request can specify its acknowledgement and retry policy, for example:

- response-only acknowledgement;
- wait until the expected order is observed;
- wait until a state transition is observed;
- retry after a configured number of game loops if no acknowledgement arrives;
- bounded attempts and expiry;
- no retry for non-idempotent or unsafe-to-repeat commands.

Retry must be suppressed when the effect is already observed, the unit is no longer eligible, the target is invalid, or a newer command supersedes the request. A retry policy must never create an unbounded action storm.

Resolved trackers are returned to an object pool. Pooling must not allow a reused tracker to inherit stale unit tags, targets, callbacks, or request identities. Logs and diagnostics retain immutable request records/identifiers even after the mutable tracker is recycled.

The existing `OnActionResult` callback and normalized observations are the two reconciliation inputs. Replace controller-specific positional result bookkeeping incrementally with request-identity mappings; do not correlate results by guessed list order.

## 8. Terran opening: Orbital, Marines, and MULEs

The first Barracks may be constructed as part of the opening, but it must not start Marine production until the starting Command Center's Orbital morph has been observed as started (the Orbital order or resulting Orbital type is present). This is an observation-backed gate, not a timer.

The current opening controller already receives `allowMarineTraining: orbitalMorphingObserved`; preserve and test that invariant while migrating production to jobs and command wrappers. The second Barracks and subsequent production remain governed by their own strategic gates.

The current `Sc2OrbitalSupportController` already contains direct MULE call-down logic. It requires a known MULE ability ID, usable cast-range metadata, an Orbital with sufficient unreserved energy, and a mineral target within cast range. A failed or missing call-down therefore needs evidence-based diagnosis; do not assume the ability is absent solely because a match produced no MULE.

The current `UnitDefinitions` initial set does not include a MULE definition. MULE and other spawned units should enter the unit service through normal unit discovery and receive capabilities from the command/capability catalogue. The Orbital's call-down command and the spawned MULE's subsequent lifecycle are distinct responsibilities.

## 9. Migration sequence

Implement and validate in narrow slices:

1. Add the shared service contracts and make the normalized runtime the only observation ingestion boundary.
2. Add cached adjacency and incremental spatial membership/occupancy; compare incremental results against the existing direct classifiers in tests.
3. Expose unit and spatial queries through the services facade.
4. Introduce the generic action wrapper and lifecycle ledger, initially instrumenting existing commands without changing their decisions.
5. Add observation acknowledgement and bounded retry policies, then pool resolved trackers.
6. Move scout planning to location-based jobs, preserving the existing planner/executor during the transition.
7. Move Marine and Orbital/MULE actions onto the command catalogue and job model.
8. Migrate commanders to the Supreme/Subordinate/Unit-FSM hierarchy and retire duplicate direct-observation decision paths only after parity tests pass.

## 10. Validation requirements

- Spatial incremental membership must match direct map classification for ordinary movement, exact boundaries, diagonal movement, multi-cell jumps, teleport-like updates, and map-edge positions.
- Sector occupancy counts must reconcile after movement, visibility changes, destruction, and alliance/type changes.
- Threat and flee decisions must distinguish visible from remembered enemies and respect pathing connectivity.
- Scout jobs must exist without a unit assignment, sort by never/least-recently scouted time, and update only after evidence is gathered.
- Action requests must correlate to the correct per-action response even when multiple controllers submit actions in one frame.
- Retries must stop on observed order/state, rejection, supersession, ineligibility, or expiry, and must be bounded.
- Orbital/Marine tests must prove that the first Barracks does not train Marines before the Orbital morph is observed.
- MULE tests must cover missing ability metadata, missing cast range, insufficient/reserved energy, no in-range mineral target, API rejection, and successful observation of the spawned MULE.
- No migration step may autonomously publish, deploy, or delete branches.

## 11. Scheduled Unit Services and event-backed evaluation

Unit Services are persistent FSM instances that coordinate cross-unit concerns. They are not replacements for per-unit capability FSMs or commanders. A service observes the shared normalized world model, maintains durable facts/jobs, and publishes intents for the appropriate commander or job executor.

Examples include Worker Economy, Construction Coordination, Production Coordination, Scouting, Threat Assessment, and Town Hall Coordination.

A service may use a slower processing cadence (for example, an evaluation every 100 game loops) when its responsibility does not require frame-level reaction. Before adopting a cadence, verify the FSM_API process-rate contract and test exact first-run and subsequent-run timing. Do not infer that a configured value means 100 frames without a test.

The cadence controls evaluation frequency only. It must not control event capture or erase events that occur between evaluations:

1. The observation boundary detects state changes and publishes immutable, deduplicated facts with game-loop identity (for example, BarracksCompleted, WorkerBecameIdle, WorkerProduced, or TownHallBecameAvailable).
2. An event journal or durable service state retains relevant facts until acknowledged, expired by policy, or superseded.
3. A service FSM evaluates its pending facts and current world state on its scheduled tick.
4. It creates or updates jobs/intents; it does not directly bypass commander ownership or the action lifecycle.
5. The job/action layers reserve eligible units, submit commands, and reconcile results with later observations.

A service must be deterministic for the same ordered observation/event sequence. Event identity must prevent duplicate processing, and consumers must define whether they need edge-triggered events, persistent conditions, or both. A one-time event such as Barracks completion should normally create a durable condition/demand; a later service tick can act when resources, prerequisites, and reservations permit.

Processing groups are the execution contract. Assign each service to a named group based on responsibility and urgency, document the group order, and avoid hidden cross-group dependencies. Data synchronization and event publication must precede service evaluation; service/commander planning must precede job assignment; action submission and action-result reconciliation must have explicit positions in the frame pipeline. Slow services should not delay high-frequency combat or immediate safety behaviors.

## 12. Idle-worker detection and recovery

The SC2 protocol exposes PlayerCommon.idle_worker_count, the same aggregate concept documented by the reference SC2 API as workers that currently have no orders. This is authoritative aggregate evidence and should be normalized alongside minerals, supply, and other player-common values.

The aggregate count alone cannot identify which worker is idle. Individual identification comes from the raw unit observation: a currently visible friendly worker with a captured order list containing zero orders is an idle-worker candidate. The worker classifier must use authoritative unit metadata/profiles, not guessed unit-type IDs. Never classify a unit as idle when order data was not captured, the unit is not currently visible, or its identity is not known to be a worker.

Maintain both views:
- SC2 aggregate idle-worker count from PlayerCommon.
- The bot's individually identified visible idle-worker tags.

Reconcile them and record the difference as diagnostic evidence. A mismatch may indicate incomplete worker classification, selective-observation configuration, a worker type missing from profiles, or an API/normalization discrepancy. Do not silently treat the bot's partial visible list as the authoritative total.

An idle-worker service should:
- detect transitions into and out of idle state, not repeatedly emit the same event every observation;
- retain an idle worker as an actionable candidate until it receives a valid job, leaves visibility, is destroyed, or is otherwise resolved;
- first restore an interrupted valid commitment when appropriate (return cargo, resume a construction job, or restore a resource assignment), rather than blindly sending every idle worker to minerals;
- otherwise discover available jobs and select by capability, priority, resource/economic value, travel time, safety, and reservation state;
- use one authoritative assignment owner and idempotent job reservations;
- confirm recovery from a subsequent observed order/state, not merely from successful API submission;
- expose idle count, identified tags, age of idleness, selected job, rejection/retry reason, and reconciliation delta in diagnostics and Bot Studio.

The first implementation slice should be observational: normalize the aggregate count, derive per-worker idle candidates from captured raw orders, and compare both counts in tests and match diagnostics. Only after parity is established should automatic reassignment be enabled. This avoids masking detection defects with actions.

## 13. Validation additions

- A scheduled service runs at the verified configured cadence and does not run early or drift across game-loop gaps.
- Events occurring between service ticks are retained and processed exactly once.
- Event ordering across DataSync, Strategy, SubStrategy, Production, ActionResolution, HighDPS, and LowDPS is explicit and tested for dependencies.
- Idle-worker aggregate normalization handles missing PlayerCommon data without fabricating zero as a confirmed count.
- Per-worker idle classification requires a visible friendly worker and captured empty order list.
- Workers with gathering, return-cargo, movement, construction, repair, or other observed orders are not classified as idle.
- Aggregate idle count and individually identified worker count are reconciled with a diagnostic delta; incomplete observations remain explicitly incomplete.
- Idle-worker recovery is idempotent, respects existing jobs/reservations and safety, and completes only after an observed order/state acknowledgement.
