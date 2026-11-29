# Atomic actions, composition, and construction timing

## 1. The action boundary

A strategy should describe what a unit should do. The SC2 adapter should decide whether that intent can be represented safely in the current observation and then construct the raw protocol command.

`Sc2AtomicActionTranslator` is the primitive boundary. Its action vocabulary includes:

| Atom | Target | Purpose |
|---|---|---|
| Move | world position | Navigate to a point |
| MoveToUnit | visible unit | Follow or approach a moving unit |
| AttackMove | world position | Advance while engaging encountered enemies |
| AttackUnit | visible enemy unit | Focus a specific enemy |
| Patrol | world position | Establish a patrol endpoint |
| Stop | none | Stop the current order |
| HoldPosition | none | Hold the current position |
| SmartTarget | visible unit | Delegate contextual interaction to SC2 |
| RepairTarget | visible damaged friendly unit | Repair a friendly mechanical target |
| CastAtPosition | world position | Cast a position-targeted ability |
| CastOnUnit | visible unit | Cast a unit-targeted ability |
| CastOnSelf | self | Activate a self-targeted ability such as cloak |

Move, attack, stop, smart and repair abilities are resolved from the match's SC2 game data. Generic casts must supply an ability ID present in that same game-data response. Missing or ambiguous abilities fail closed. Issuers must be live, visible friendly units; unit targets must be live and visible. Attack-unit additionally requires an enemy target.

The target representation is a SC2 protobuf one-of: a unit tag and a world-space position are mutually exclusive. The translator sets only the selected alternative, preventing a null position assignment from clearing a valid unit target.

## 2. Composition

A composite behavior is an observation-driven sequence of atomic intents. Each step has:

- a completion predicate evaluated against normalized SC2 observations;
- an optional eligibility predicate;
- an intent factory that emits at most one atomic action;
- a retry interval for accepted commands whose completion has not yet been observed.

`Sc2CompositeActionRuntime` advances only when a step's completion predicate becomes true. A rejected action can be retried immediately; an accepted action waits for observation evidence or its retry window. A step can pause without issuing a command when its eligibility condition is false.

For example, a Ghost sequence can be represented as:

1. Move to EMP range.
2. Cast EMP at the selected position.
3. Move to a retreat position.
4. If damage evidence indicates incoming fire and the area is not detected, activate cloak on self.
5. Move to a friendly Medivac.

The runtime supplies sequencing, not the tactical predicates. The complete Ghost policy still needs reliable damage-over-time evidence, detector classification/range, cloak-energy checks, and Medivac selection. Those are not claimed as implemented by the generic sequence engine.

## 3. Structure lifecycle events

Every visible friendly unit whose SC2 game data carries the Structure attribute can receive a lifecycle context. The runtime retains stable match-local identity and emits:

- `Operational` when construction completes;
- `Threatened` when the threat FSM enters a nearby-enemy state;
- `Damaged` when observed health decreases;
- `Destroyed` when SC2 reports the structure's dead tag.

`BuildingBehaviorRuntime.EventRaised` is the subscription point for callbacks. The existing event queue remains available to the bot's ordered action-processing loop. A structure can therefore trigger production, worker reassignment, repairs, evacuation or other behavior without embedding those policies inside its own FSM.

When a Barracks becomes operational, the Terran production ledger receives an idempotent, high-priority Orbital Command demand if no Orbital exists and no morph is underway. The Orbital controller is gated by the outstanding demand. A recovery check also restores the demand if a completed Barracks later has no Orbital and no morph in progress.

## 4. Worker arrival and the Supply Depot timing FSM

The worker travel estimator uses the selected worker's authoritative SC2 movement speed:

[
T_{travel} = \frac{D_{euclidean}}{v_{SCV}}
]

[
L_{travel} = \lceil T_{travel} \times 22.4 \rceil
]

For a cargo-bearing worker, the first-pass estimate includes a trip to the nearest friendly town hall and then onward to the construction point, plus a configurable deposit overhead. The result is a lower bound: it does not account for pathing obstacles, congestion, acceleration or collision avoidance.

The desired arrival frame is derived from the later of prerequisite completion and predicted resource affordability. The dispatch frame is:

[
L_{dispatch} = \max(L_{now}, L_{desired-arrival} - L_{travel})
]

The estimator is now used when ranking and staging the first Barracks builder. The Supply Depot also owns a dedicated construction-timing FSM with states for schedule, dispatch window, worker en route and target completion. Its runtime API accepts a selected worker estimate and target point; the FSM emits a dispatch event at the calculated frame.

The timing FSM is attached and tested independently. The opening Barracks controller still owns its existing movement/result FSM; consolidating that controller onto the Depot timing FSM is the next integration step. This avoids having two competing command owners during the migration.

## 5. Calibration and evidence

The estimator exposes nearby calibration offsets of -8, -4, 0, +4 and +8 game loops. Those are candidate samples around the calculated dispatch frame, not tuned constants. A match trace should record:

- worker tag and initial position;
- target point and selected worker movement speed;
- cargo state and any return-to-town-hall detour;
- estimated travel loops and dispatch frame;
- actual arrival frame;
- prerequisite-completion and resource-affordability frames;
- first accepted Build command and its action result.

The best offset is the one that minimizes the gap between prerequisite/resource readiness and worker arrival without producing repeated late dispatches. Unit tests verify the estimator and FSM transitions; only match traces can validate real travel time and the final build-command frame.
