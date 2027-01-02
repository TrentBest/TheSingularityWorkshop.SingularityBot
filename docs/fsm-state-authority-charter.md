# FSM State Authority Charter

**Status:** Governing architecture policy  
**Applies to:** SingularityBot and every Workshop component participating in its decision-making, behavior, orchestration, coordination, or lifecycle management  
**Authority:** Project owner direction, recorded here for implementation agents and future maintainers

## 1. Governing decision

The Workshop's FSM_API is the default and preferred authority for application state wherever state has meaningful lifecycle, behavioral, workflow, orchestration, or decision semantics.

When the choice is genuinely close, choose FSM_API. An implementation agent must not introduce a private state machine merely because it is easier to write, familiar, locally convenient, or already present in a neighboring file.

**Repository ownership boundary:** SingularityBot authors StarCraft II-specific FSM definitions and contexts by consuming FSM_API's public API. FSM_API owns the reusable builder implementation, definition registry, integer-backed runtime, handles, transition evaluation, and processing-group execution. SingularityBot must not implement missing library capabilities or recreate those mechanisms locally. If the public API lacks a required reusable capability, document the exact consumer requirement and route implementation to `TrentBest/FSM_API`; do not build a substitute in this repository. A thin game-domain adapter is permitted only when it delegates to the real FSM_API implementation.

This is an architectural requirement, not a suggestion.

## 2. What belongs in an FSM

Use FSM_API for state that represents one or more of the following:

- A lifecycle with meaningful stages, transitions, completion, rejection, cancellation, retry, or recovery.
- Unit, squad, building, construction, production, research, scouting, expansion, combat, or tactical behavior.
- A pending operation whose progress changes as commands are submitted and observations arrive.
- Coordination among actors, jobs, tasks, plans, reservations, or distributed processing groups.
- A decision process whose current phase changes which actions are legal.
- Any persistent or replay-relevant behavior that must be deterministic and inspectable.

Do not hide a lifecycle in enums, booleans, nested conditionals, ad hoc queues, or duplicated status fields while an FSM handle exists elsewhere. A collection of flags that jointly encodes phases is still a state machine, even if it is not named one.

## 3. What remains context or data

FSM adoption does not mean turning every datum into a state machine.

Keep facts and evidence in the owning context/model, including:

- SC2 observations and game facts.
- Entity identifiers, positions, health, resources, and timestamps.
- Command payloads, action-result correlation identifiers, and protocol responses.
- Reservations, budgets, counters, measurements, and immutable intent identity.
- Evidence that an event occurred or that a prerequisite is satisfied.

The FSM owns the authoritative lifecycle state and transition rules. Context supplies the facts against which guards are evaluated. A derived diagnostic label may be exposed, but it must be derived from the FSM handle rather than maintained as a competing source of truth.

## 4. Narrow performance exception

Non-FSM state is allowed only when **all** of these conditions are met:

1. The value is a minimal implementation detail, not a lifecycle, behavior, workflow, or decision phase.
2. It is short-lived and has no meaningful transition graph, replay, coordination, or independent scheduling semantics.
3. Using FSM_API would impose a demonstrable performance or allocation cost disproportionate to the value represented.
4. The exception is documented at the declaration or in the relevant architecture record, including why a local value is faster and why it cannot become authoritative lifecycle state.
5. The exception does not create a second scheduler, state authority, or hidden transition system.

If the decision is close, use FSM_API. "Simpler", "faster to code", "the LLM knows this pattern", and "we already have an enum" are not valid performance evidence.

## 5. Required architecture boundaries

- Use the Workshop's integer-backed FSM_API development implementation and supported facade/adapter. Do not substitute a string-backed legacy API, NuGet snapshot, copied implementation, or private FSM engine.
- A bot-side adapter may translate domain identities to integer IDs, but it must delegate graph registration, handles, and processing-group execution to FSM_API. It must not become another FSM runtime.
- Keep external protocol actions behind the existing command/translation boundary. FSM transitions express semantic intent; they do not bypass command validation, action correlation, or observation reconciliation.
- Observations and action results are evidence. Do not treat command submission as proof that the game performed the action.
- Advance each declared processing group through one authoritative scheduler exactly once per observation/frame. Helpers must not independently tick shared groups.
- Preserve deterministic execution and the Workshop's distributed computation model. Do not add agent-local clocks, schedulers, retry loops, or mutable shadow state that can diverge from the authoritative FSM.
- Avoid duplicate lifecycle fields. If a status is derivable from the FSM, derive it.

## 6. Implementation-agent operating contract

Agents working in this repository are implementers, not independent architecture authorities. They must:

1. Read this charter, the FSM_API refactor plan, and the current FSM_API development source before changing state architecture.
2. Search for existing enums, booleans, status properties, queues, and conditionals that encode the same lifecycle before adding anything new.
3. Reuse existing FSM definitions, contexts, adapters, handles, and processing groups where their semantics fit.
4. Propose a narrowly documented exception before introducing non-FSM lifecycle state. Do not silently ship it.
5. Preserve existing game behavior and protocol boundaries during migration.
6. Add transition, guard, duplicate-tick, action-correlation, observation-reconciliation, and regression tests appropriate to the behavior.
7. Update this repository's documentation to match the implementation. Do not claim migration is complete based only on compilation.
8. Report exact files changed, FSM_API types and groups used, remaining non-FSM state and its justification, tests executed, and any unverified runtime behavior.

When instructions conflict, this charter governs local implementation choices unless the project owner explicitly changes it.

## 7. SingularityBot migration priorities

The following are known audit findings and migration targets, not a claim that the entire repository has been exhaustively audited:

| Area | Required direction |
|---|---|
| Zerg Queen Inject controller | **Next lifecycle migration target.** `ZergQueenInjectController` still owns a string `State` plus `_pendingQueenTag`, `_pendingHatcheryTag`, `_submittedGameLoop`, `_retryAfterGameLoop`, and `_actionAccepted`; together these encode Submitted, Accepted/AwaitingBuff, observed-order, rejected, timeout, and retry phases outside FSM_API. Move the lifecycle phases into an integer-backed handle in `ProductionProcessingGroup`. Keep Queen/Hatchery tags, game-loop timestamps, action-result correlation, and observed buff/order evidence in an `IStateContext`; preserve one-inject-at-a-time behavior, the 224-game-loop resolution bound, 32-game-loop retry delay, and the host-owned group tick. Existing tests cover basic submit, accepted/buff reconciliation, contradictory duplicate result, rejection retry, timeout, serialization, buff exclusion, and energy/order guards; add target-loss, observed-order-before-result, late/duplicate callbacks, and exactly-once group-tick coverage during migration. |
| Zergling opening runtime | **Lifecycle already uses integer-backed FSM_API in the current source.** `ZerglingOpeningRuntime` registers `NeedPlacement`, `PlacementReady`, `BuildSubmitted`, `AwaitingPool`, `Producing`, and `Complete` through `BotFsmApi`; the adapter delegates definitions, handles, and updates to FSM_API's integer runtime. `OpeningFsmContext` retains SC2 evidence and reservations rather than a competing phase enum. `ZerglingOpeningRuntimeTests` exercise placement, submission, observation reconciliation, and terminal transitions. Continue auditing pending-operation flags and preserve the single frame scheduler. |
| Protoss Zealot opening runtime | **Lifecycle already uses integer-backed FSM_API in the current source.** `ProtossZealotOpeningRuntime` registers Pylon, Gateway, production, and completion phases through `BotFsmApi`; SC2 query/action/observation evidence remains in its context. `ProtossZealotOpeningRuntimeTests.Runtime_UsesFsmApiForPylonGatewayAndPoweredZealotLifecycle` verifies the lifecycle and fail-closed progression. Continue auditing pending-operation flags and preserve the single frame scheduler. |
| Production action coordinator | **Batch lifecycle already uses integer-backed FSM_API.** `ProductionActionCoordinator` owns a handle per `PendingBatch` and derives snapshot status from `Handle.CurrentState`; intent identity, producer/resource reservations, per-action correlation, and observation evidence remain context data. `ProductionActionCoordinatorTests` cover lifecycle transitions, handle retirement, and reservation release. The first live `OnFrame` handoff is now implemented for the non-opening Terran Marine production lane. The host explicitly transfers that lane to `CoordinatorExclusive`, prepares the intent through `ProductionActionCoordinator`, registers the prepared batch with `SubmissionRouter`, emits only coordinator-translated actions for the selected producers, and marks the batch submitted at the host action boundary. Per-action results route back through `OnActionResult`; accepted results retain reservations until the matching producer order is authoritatively observed. `SingularityBotProductionCoordinatorHostTests.NonOpeningTerranHost_SubmitsCoordinatorOnlyAndReconcilesObservedOrders` exercises the actual `OnStart`/`OnFrame` host path, checks coordinator-only submission for the covered intent and protects the reserved opening Barracks. This is a narrow Terran Marine proof, not a general production-lane migration: other unit/building lanes and broader race modes remain separately owned or fail-closed. Continue proving controller/coordinator mutual exclusion per lane, partial/missing/late/duplicate result handling, and exactly-once processing-group advancement. Copied-action fallback still requires a unique complete unit-command identity; ambiguous matches remain unresolved. Coordinator result and observation callbacks are authorized by the host submission handoff rather than a potentially stale FSM `Reserved` label, preserving evidence that arrives before the next processing-group tick. |
| Second Barracks controller | Migrated on 2026-12-28: integer-backed FSM_API lifecycle for selecting, query, move/build, observed construction, sequential targets, and terminal four-Barracks completion; SC2 facts and callback correlation remain in context. |
| Expansion Command Center controller | Migrated on 2026-12-28: integer-backed FSM_API lifecycle with a fresh handle per completed expansion cycle; query/action facts and completed-site history remain in context. |
| Opening rally controller | Migrated on 2026-12-28: `SingularityBot.OpeningRallyRestoration` owns AwaitingDispatch, RestoreSubmitted, and RestoreAccepted; correlated result evidence remains context-owned, and the handle is reset/disposed with match lifetime. |
| Opening Spray controller | Migrated on 2026-12-28: `SingularityBot.OpeningSprayControlProof` owns the ability-query, Spray, Smart, and terminal phases; worker/assignment and phase-specific action-result evidence remain context-owned, and the handle is reset/disposed with match lifetime. |
| Scheduling | Keep one frame/observation owner. Prove that alternate update helpers cannot double-tick shared groups. |

Existing genuine FSM_API integrations—including unit behavior, build jobs, building behavior, opening production/build controllers, refinery runtime, and production plan runtime—should be preserved and used as patterns. The bot-side adapter is acceptable when it remains a thin adapter over integer-backed FSM_API.

- 2026-12-27: Audited current `development` source and corrected the migration inventory: Zergling and Protoss opening lifecycle graphs already run through the integer-backed `BotFsmApi` adapter; `ProductionActionCoordinator` also owns its batch lifecycle through FSM_API. Remaining integration and proof boundaries are stated explicitly rather than treating source presence as live-match acceptance.

## 8. Required proof before declaring completion

A migration is complete only when all applicable items are demonstrated:

- There is one authoritative FSM definition/handle for each migrated lifecycle.
- No parallel enum/boolean/status field independently controls the same lifecycle.
- Context guards are based on explicit facts and evidence.
- Commands are emitted only through the established action boundary.
- Action results and subsequent observations reconcile the lifecycle correctly, including rejection, timeout, duplicate, and late evidence cases where applicable.
- Each processing group is advanced exactly once per frame/observation.
- Regression tests establish behavioral parity with the pre-migration behavior.
- Build and relevant tests pass on the development branch.
- Documentation and agent handoff notes reflect the actual implementation.
- Live-match claims are supported by runtime evidence; a successful build alone is not proof of match behavior.

## 9. Scope beyond this repository

This charter establishes the SingularityBot requirement and a reusable Workshop-wide policy. Repositories that provide stateful services to the bot—especially FSM_API, FSM_Execution, ProtocolAi, DataWarehouse, Economy, and relevant orchestration/runtime components—must be assessed against the same governing principle. Their own repository documentation and integration contracts should explicitly reference the canonical FSM_API authority rather than inventing parallel lifecycle systems.

This charter does not authorize changing immutable release branches, publishing packages, or bypassing repository-specific safety and branch policies. Implementation work belongs on the designated development source.

## 10. Change history

- 2027-01-02: Audited `ZergQueenInjectController` against the state-authority charter. Its pending-action flags and string status still encode a meaningful Inject lifecycle; migration to the existing integer-backed production group is the next targeted FSM_API task. Action correlation, Queen/Hatchery identity, game-loop bounds, and SC2 observation evidence remain context data. No local FSM substitute or extra scheduler is authorized.

- 2026-12-27: Recorded the project owner's explicit direction that FSM_API is the default state authority across SingularityBot and participating Workshop components; close decisions favor FSM_API, with only narrowly justified minimal-performance exceptions.
- 2026-12-28: Recorded completion of the second Barracks and expansion Command Center lifecycle migrations into the existing integer-backed FSM_API integration; callback correlation and SC2 evidence remain context-owned.
- 2026-12-28: Recorded completion of the opening rally restoration FSM_API migration. Its accepted/retry lifecycle is handle-owned; same-frame submission and correlated action-result facts remain context-owned.
- 2026-12-28: Recorded completion of the opening Spray control-proof FSM_API migration. Ability-query, Spray, Smart, and terminal lifecycle phases are handle-owned; worker assignment and phase-specific result evidence remain context-owned.
- 2026-12-28: Added the first explicit opener-to-host ownership handoff: an opener's FSM_API completion state releases opener-specific frame, query, and action-result routing. Coordinator live submission remains a separate uncompleted integration gate.
- 2026-12-29: Hardened copied SC2 action correlation: exact action references remain preferred, complete-value fallback must be unique, and ambiguous duplicate commands stay unresolved. Fixed a coordinator evidence race: host result/observation callbacks may arrive after submission but before the next FSM_API group tick, so submission handoff—not the lagging `Reserved` state label—authorizes reconciliation. Added regression coverage for both early result and early observation paths. Coordinator live integration remains gated on an exclusive production owner and a real unit-demand source.
