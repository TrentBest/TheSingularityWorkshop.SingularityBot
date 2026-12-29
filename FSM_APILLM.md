# FSM_API LLM Handoff — SingularityBot

**Mandatory first read:** [FSM State Authority Charter](docs/fsm-state-authority-charter.md). It records the project owner's governing decision: FSM_API is the default state authority across the bot and participating Workshop components; when the choice is close, choose FSM_API. This handoff explains how to apply that rule in this repository.

Read this file together with the canonical [FSM_API LLM usage reference](https://github.com/TrentBest/FSM_API/blob/development/FSM_API_LLM_USAGE.md) and [FSM_API maintenance contract](https://github.com/TrentBest/FSM_API/blob/development/FSM_APILLM.md) before changing stateful behavior.

## Authority and source provenance

- FSM_API repository truth is authoritative for API signatures and lifecycle semantics: current `development` source, then tests, then maintained documentation. Never substitute remembered APIs or generic FSM conventions.
- Inspected FSM_API `development` head during this continuation: `0a020348353c1d471093deb8b6013132b902a520`. Re-verify the branch head and the exact integer-backed source signatures before implementation.
- SingularityBot's source dependency prefers the sibling FSM_API source ProjectReference; inspect the current project file and checkout fallback before changing dependency wiring. Development verification must use FSM_API `development` source, not rely only on a NuGet snapshot.
- Follow the repository's root `AGENTS.md` package-aware branch policy. Work on `development`; do not publish NuGet, change protected refs, merge, deploy, force-push, or delete branches without the required explicit owner authorization.

## Ownership boundaries

**Implementation ownership is strict: SingularityBot is an FSM_API consumer, not an FSM_API implementation repository.**

- SingularityBot authors only its game-specific FSM definitions and contexts by calling the public FSM_API API. The definition's states and guards describe StarCraft II behavior; they are application configuration/usage, not a reimplementation of the library.
- FSM_API owns the reusable builder implementation, definition registry, integer-backed runtime, handles, transition evaluation, processing-group execution, and supported lifecycle operations.
- SingularityBot may retain a thin adapter that translates game-readable names/IDs and delegates to FSM_API. It must not recreate or extend the FSM engine, builder semantics, handle lifecycle, transition dispatcher, or scheduler.
- If a required reusable capability is absent, do not implement a substitute in SingularityBot. Record the exact consumer requirement and send the implementation work to `TrentBest/FSM_API`; SingularityBot may proceed only with capabilities that actually exist in its referenced FSM_API development source.
- The bot owns the SC2 host cadence and calls FSM_API's update API once per processing group per frame. This is host integration, not a second FSM scheduler.


- SingularityBot owns SC2 observations, game-data facts, domain contexts, action-result correlation, reservations, protocol validation/translation, and the host update cadence.
- SingularityBot authors game-specific definitions through the public builder API; FSM_API owns the definition registry, reusable builder/runtime implementation, handles, authoritative transition evaluation, and processing-group execution.
- FSM_Execution owns Hub workflow orchestration/outcomes; FSM_COS owns MicroBundle composition. Neither replaces the live SC2 frame owner.
- A submitted SC2 action is not completion. Only correlated action results or authoritative observations resolve action facts.
- Missing visibility is not evidence of death, safety, or completion.
- Keep one authoritative state owner per behavioral lifecycle. Derive status and diagnostic projections from the FSM handle; do not keep a parallel enum/string state machine.

## Verified existing FSM_API integration

`src/SingularityBot/Behavior/BotFsmApi.cs` is a narrow naming adapter over the actual integer-backed API, not a second FSM engine. It maps readable FSM/state/processing-group names to integer identities at the consumer boundary and delegates definition building, registration, instance creation, update, and destruction to `TheSingularityWorkshop.FSM_API.IntegerBacked.FsmApi`.

Previously verified underlying operations on FSM_API development:

- `IntegerBacked.FsmApi.Create.CreateFiniteStateMachine(int, int, int)`
- `IntegerBacked.FsmApi.Create.RegisterDefinition(FSM)`
- `IntegerBacked.FsmApi.Create.CreateInstance(int, IStateContext)`
- `IntegerBacked.FsmApi.Interaction.Update(int)`
- `IntegerBacked.FsmApi.Interaction.DestroyInstance(FSMHandleInt)`
- `IntegerBacked.FsmApi.Interaction.GetDefinition(int)`

The adapter's dictionaries are name/identity translation only. Its mapping lock is not a claim that the FSM runtime is thread-safe. Verify current signatures before relying on this historical snapshot.

Existing integrations include unit behavior, build jobs, building behavior, opening production/build controllers, refinery runtime, production plan runtime, and squad behavior. Preserve these genuine integrations and use them as patterns; do not replace them with another abstraction.

## Scheduler ownership

`SingularityBot.OnFrame` is the live SC2 frame owner. It advances declared processing groups through FSM_API. Do not add another scheduler or tick the same group twice.

The current live host path iterates `ProcessGroupsThisFrame` once and calls `FsmApi.Interaction.Update(pg)` once for each entry. `UnitBehaviorCatalog.ProcessGroupsThisFrame` declares seven distinct groups, including `SingularityBot.Production`. The inspected host path does not call the alternate `UnitBehaviorRuntime.Update()`, `UpdateGroup()`, or `UpdateRepair()` helpers, `BuildingBehaviorRuntime.UpdateLifecycle()`, `UpdateActivityAndAccess()`, or `Update()`, nor `BotFsmApi.Interaction.UpdateAll()`. These manual tick seams are now internal to the bot assembly (and remain available to the friend test assembly); they are not public runtime surface for downstream consumers. Keep them out of production frame paths. The host call path and the public-surface restriction are both covered by the current source/tests; neither implies live SC2 acceptance.

Runtime helper methods that can advance shared groups are not permission to add alternate live ticking paths. Check all call sites before changing scheduler ownership. If an opener lifecycle is migrated, integrate exactly one deterministic FSM_API update into its existing host path or an explicitly owned processing group.

## Confirmed migration targets

These are confirmed audit findings, not a claim that the entire repository has been exhaustively audited. Issue #39 tracks enforcement of the charter across the bot; issues #18, #28, and #29 contain related migration/coordinator/Zerg work.

1. **Zergling opening runtime — migrated on 2026-12-28:** `ZerglingOpeningRuntime` now derives its lifecycle from the integer-backed `SingularityBot.ZerglingOpening` FSM handle. The private `OpeningState` and direct lifecycle mutation are removed. Selected worker/placement, query state, action-result evidence, consumed Drone, Pool/Egg/Larva observations, reservations, and production baselines remain consumer-owned facts in its `IStateContext`. See the verification record below.
2. **Protoss Zealot opening runtime — migrated on 2026-12-28:** `ProtossZealotOpeningRuntime` now derives its lifecycle from the integer-backed `SingularityBot.ProtossZealotOpening` FSM handle. The private `Stage` enum and direct stage mutation are removed. Pylon/Gateway placement and action evidence, power facts, producer reservations, and Zealot observations remain consumer-owned context facts. See the verification record below.
3. **Production action batches:** `ProductionActionCoordinator` is a SingularityBot domain consumer of FSM_API. Express the game-specific batch lifecycle through FSM_API's public definition/handle API; retain immutable intent, producer/resource/food reservations, per-producer evidence, action correlation, and observed/rejected facts in the application context. Derive diagnostic status from the FSM handle. Do not implement reusable batch/FSM runtime machinery in SingularityBot; any missing reusable FSM_API capability belongs in `TrentBest/FSM_API`.
4. **Barracks and expansion controllers — migrated on 2026-12-28:** `Sc2SecondBarracksController` and `Sc2ExpansionCommandCenterController` now derive lifecycle from integer-backed FSM_API handles in the existing production group. Action callback correlation, query facts, SC2 observations, worker reservations, and cooldown evidence remain context-owned. See the verification record below.
5. **Opening rally — migrated on 2026-12-28:** `Sc2OpeningRallyController` now derives its persistent phase from the integer-backed `SingularityBot.OpeningRallyRestoration` FSM handle. The pending-action enum and parallel accepted boolean are removed; submission/result facts remain in the controller's `IStateContext`.
6. **Opening Spray control proof — migrated on 2026-12-28:** `Sc2OpeningSprayController` now derives the query/Spray/Smart/terminal lifecycle from integer-backed `SingularityBot.OpeningSprayControlProof` on the existing production group. The private `Stage` enum is removed; worker assignment, ability/query evidence, command submission, and correlated result facts remain in context.
7. **Scheduler:** verify every call site of alternate update helpers and prove one update per declared processing group per frame/observation.


## Zerg opener migration verification (2026-12-28)

- **Definition:** `SingularityBot.ZerglingOpening`, registered through the existing `BotFsmApi` integer-backed adapter.
- **Processing:** `UnitBehaviorCatalog.ProductionProcessingGroup` (`SingularityBot.Production`) with `processRate: -1`, so the definition is evaluated on every existing production-group update.
- **Authoritative states:** `NeedPlacement`, `PlacementReady`, `BuildSubmitted`, `AwaitingPool`, `Producing`, and `Complete`. Transition guards consume context facts for placement approval, worker invalidation, command submission, correlated build acceptance/rejection, completed Pool observation, and target production completion.
- **Context ownership:** SC2 observations, query/action evidence, consumed-Drone and replacement-Egg reconciliation, selected placement/worker, producer reservations, and production baselines remain in `ZerglingOpeningRuntime`'s caller-owned `IStateContext`. `State`, `IsReady`, and `IsComplete` are projections of the retained FSM handle; there is no parallel lifecycle enum.
- **Host cadence:** `SingularityBot.OnFrame` still owns the once-per-frame group loop. The runtime does not call `Update`, manually evaluate transitions, or introduce a second scheduler. The Zerg test harness advances the same production group once per simulated frame. Runtime test instances explicitly destroy their handles through `IDisposable`.
- **Files changed:** `src/SingularityBot/Behavior/ZerglingOpeningRuntime.cs`, `src/SingularityBot/Behavior/IOpener.cs`, and `tests/SingularityBot.Tests/ZerglingOpeningRuntimeTests.cs`.
- **Exact-commit validation:** development commit `7abb564ff67e5715f08653e15ff9f2346aa6bedb`; Build workflow #3426 passed (Debug build, Release build, local-host build, and full test step); Sith Policy workflow #3884 passed. Both workflows ran against that exact head.
- **Not established:** no controlled/live StarCraft II match or replay was produced by these checks. Runtime match behavior remains unverified.
- **Issue #36 scope:** both Zerg and Protoss opener migrations and their FSM/API regression coverage are complete. Follow-on production-batch lifecycle migration is tracked in issue #37. Controlled live-match verification remains unverified and separate from these unit/build checks.


## Protoss opener migration verification (2026-12-28)

- **Definition:** `SingularityBot.ProtossZealotOpening`, registered through the existing integer-backed `BotFsmApi` adapter.
- **Processing:** `UnitBehaviorCatalog.ProductionProcessingGroup` (`SingularityBot.Production`) with `processRate: -1`; the opener runtime never ticks the group.
- **Authoritative states:** `NeedPylonPlacement`, `PylonPlacementReady`, `PylonSubmitted`, `AwaitingPylon`, `NeedGatewayPlacement`, `GatewayPlacementReady`, `GatewaySubmitted`, `AwaitingGateway`, `Producing`, and `Complete`.
- **Context ownership:** placement approval/rejection, Probe eligibility, build submission/result evidence, completed Pylon/Gateway observations, captured positive power facts, producer reservations, production callback/order evidence, and completed Zealot observation remain in the consumer-owned `IStateContext` or runtime adapter. `State` and `IsComplete` are derived from the FSM handle.
- **Safety behavior:** completed structure observations can supersede missing build callbacks; action rejection returns to the appropriate placement state; Zealot production remains fail-closed without captured positive Gateway power evidence.
- **Host cadence and lifetime:** the existing `SingularityBot.OnFrame` scheduler advances the shared production group once per frame. Both opener runtimes implement `IDisposable`, and `IOpener.Initialize` disposes a prior runtime handle before reinitializing.
- **Files changed:** `src/SingularityBot/Behavior/ProtossZealotOpeningRuntime.cs`, `src/SingularityBot/Behavior/IOpener.cs`, and `tests/SingularityBot.Tests/ProtossZealotOpeningRuntimeTests.cs`.
- **Exact-commit validation:** development commit `639b530958c819709d26fab9d824e526ac3576bd`; Build workflow #3434 passed (Debug, Release, local-host build, and full test step); Sith Policy workflow #3893 passed. Both ran against that exact head.
- **Not established:** no controlled/live StarCraft II match or replay was produced by these checks. Runtime match behavior remains unverified.
- **Issue #36:** both opener lifecycle migrations and their regression coverage are complete. Controlled match verification remains separate from this FSM ownership task.


## Production batch lifecycle migration verification (2026-12-28)

- **Definition:** `SingularityBot.ProductionActionBatch`, registered through `BotFsmApi` and instantiated once per accepted active batch.
- **Processing:** existing `UnitBehaviorCatalog.ProductionProcessingGroup` (`SingularityBot.Production`) with `processRate: -1`; the coordinator does not call `Update` or add a scheduler.
- **Authoritative states:** `Reserved`, `Submitted`, `PartiallyResolved`, `AwaitingObservation`, `Observed`, and `Rejected`. The public `ProductionActionBatchStatus` enum remains only as a snapshot projection. `PendingBatch.Status` has been removed.
- **Context facts:** per-producer result disposition, observed-order evidence, submission handoff, resource shares, producer reservations, and diagnostic text remain application-owned facts. Transition guards derive from these facts; unknown results do not resolve an action.
- **Blocked preflight:** `Blocked` remains a diagnostic-only status and creates no FSM instance.
- **Terminal/lifetime cleanup:** entering `Observed` or `Rejected` snapshots the handle-derived status, releases the batch reservation, removes the active entry, and destroys the handle. The integer runtime defers that removal safely while its update is in progress. `Clear` and `Dispose` destroy every remaining handle and release reservations.
- **Tests:** existing multi-producer contention and reservation tests now tick the existing production group; added handle-count assertions cover blocked preflight, terminal retirement, `Clear`, and `Dispose`. Coverage includes partial result order, unknown results, observation-first resolution, rejection, idempotency, and accepted-but-unobserved reservations.
- **Files changed:** `src/SingularityBot/Behavior/ProductionActionCoordinator.cs` and `tests/SingularityBot.Tests/ProductionActionCoordinatorTests.cs`.
- **Exact-commit validation:** development commit `708cc323d0a1f3171de78fcc4ae18687146d0292`; Build workflow #3440 and Sith Policy #3901 passed. Build #3440 includes Debug, Release, local-host build, and the full test step.
- **Late-evidence/result-order follow-up (2026-12-28):** added `RejectedAction_IgnoresLateObservationAndRetiresTerminalHandle` and `PartialBatch_RejectThenAcceptRetainsOnlyUnresolvedReservation`. These cover rejection followed by late observation/duplicate callbacks, terminal handle retirement after FSM_API's deferred update boundary, and the reverse ordering of partial results. Exact development head `8afc963cc4823dbb2920e4e0f3c627a88f7a5ae0` passed Build workflow #3466 (Debug, Release, local-host build, 883/883 tests) and Sith Policy #3930. FSM_API development dependency: `cee81bdc095edd940334d6e229f01e145a63d905`.
- **Not established:** the coordinator remains the preparation/resolution boundary; these checks do not claim a live SC2 match or a host integration that does not exist.
- **Issue #37:** migration and test acceptance criteria are complete.

## Barracks and expansion lifecycle migration verification (2026-12-28)

- **Definitions:** `SingularityBot.SecondBarracksConstruction` and `SingularityBot.ExpansionCommandCenter`, both registered through the existing integer-backed `BotFsmApi` adapter.
- **Processing:** both definitions use `UnitBehaviorCatalog.ProductionProcessingGroup` (`SingularityBot.Production`) with `processRate: -1`. The live `SingularityBot.OnFrame` group loop remains the sole production-group scheduler; neither controller calls `Update`, creates a scheduler, or ticks the group itself.
- **Barracks lifecycle:** FSM_API owns `SelectingBuilder`, `AwaitingPlacementQuery`, `PlacementReady`, `MoveSubmitted`, `MoveAccepted`, `BuildSubmitted`, `BuildAccepted`, `BuildingObserved`, and `Complete`. The controller advances the target from Barracks two through four, and `IsBuildSubmitted`/`IsComplete` are projections of the handle. New-target selection clears the prior target completion/observation evidence so a previous milestone cannot advance the next one.
- **Expansion lifecycle:** FSM_API owns the same query, move, build, observation, retry, recovery, and terminal phases. `IsStarted` and `IsComplete` derive from the handle. Each completed Command Center cycle destroys its terminal handle and creates a fresh instance for the next expansion; completed-site history and no-site polling history remain intact across cycles.
- **Context ownership:** SC2 observations, placement-query pending/approval facts, worker identity and reservations, action-result correlation, cooldown game loops, build-job identity, Barracks target count and supply-depot gate, preferred builder, pre-existing Command Center tags, and completed expansion-site history remain application-owned facts. The small `ActionCorrelation` enums only associate host callbacks with Move/Build submissions; they are not lifecycle authorities.
- **Tests:** Barracks controller coverage includes query retry, move/build acceptance and rejection, builder loss/replacement, sequential construction, and the terminal four-Barracks milestone. Expansion coverage includes query retry, move/build rejection and retry, builder loss/replacement, completion, and repeated cycles with preserved completed-site history. Test helpers advance the same shared production group once per simulated frame; controller instances destroy their handles through `IDisposable`.
- **Files changed:** `src/SingularityBot/Behavior/Sc2SecondBarracksController.cs`, `src/SingularityBot/Behavior/Sc2ExpansionCommandCenterController.cs`, `tests/SingularityBot.Tests/Sc2SecondBarracksControllerTests.cs`, and `tests/SingularityBot.Tests/Sc2ExpansionCommandCenterControllerTests.cs`.
- **Exact code-head validation:** development commit `cd6c188b050131312db150ba2b533722abe90259`; Build workflow #3459 passed Debug, Release, local-host build, and all 881 tests; Sith Policy workflow #3921 passed; Studio Windows Build workflow #919 passed. The source dependency was FSM_API development `cee81bdc095edd940334d6e229f01e145a63d905`.
- **Not established:** these checks do not claim a controlled/live SC2 match or replay. Runtime match behavior remains a separate verification gate.
- **Issue #38:** controller lifecycle migration and test acceptance criteria are complete.
## Opening rally lifecycle migration verification (2026-12-28)

- **Definition:** `SingularityBot.OpeningRallyRestoration`, registered through `BotFsmApi` in the existing `UnitBehaviorCatalog.ProductionProcessingGroup` (`SingularityBot.Production`, `processRate: -1`).
- **Authoritative states:** `AwaitingDispatch`, `RestoreSubmitted`, and `RestoreAccepted`. `IsRestoreAccepted` is derived from the FSM handle. The former `PendingAction` enum, `_restoreAccepted` boolean, and unused host submission latch are removed.
- **Context facts:** same-frame submission request, correlated action-result receipt, and action-result success remain context-owned evidence. The one-time configuration-failure flag is diagnostic only, not lifecycle authority.
- **Host lifetime/cadence:** `SingularityBot.OnStart` resets the controller handle for a new match; `OnEnd` disposes it. The controller does not tick its own group; the existing `OnFrame` scheduler advances the production group once.
- **Tests:** builder-dispatch gating, one-command-at-a-time behavior, rejected-result retry, successful no-repeat, action result arriving before the first FSM update, and per-match reset. Test helpers advance the shared production group explicitly once per simulated frame.
- **Exact code validation:** Build #3473 passed Debug, Release, local-host build, and 884/884 tests on development head `772ffef1008e66e1408649b8fc66702a6513c2cc` (the opening-rally implementation source is `ab1174f1056cf189c5cc558d47f9caedbe897083`). Sith Policy #3937 and Studio Windows Build #924 passed on the exact implementation source head. FSM_API development dependency: `cee81bdc095edd940334d6e229f01e145a63d905`.
- **Not established:** no controlled/live SC2 match or replay is claimed; action-result acceptance is not presented as a verified match outcome.

## Opening Spray control-proof lifecycle migration verification (2026-12-28)

- **Definition:** `SingularityBot.OpeningSprayControlProof`, registered through `BotFsmApi` in the existing `UnitBehaviorCatalog.ProductionProcessingGroup` (`SingularityBot.Production`, `processRate: -1`).
- **Authoritative states:** `NotStarted`, `AwaitingAbilityQuery`, `SprayReady`, `SpraySubmitted`, `SmartReady`, `SmartSubmitted`, `Complete`, and `Unavailable`. `IsComplete` is derived from the FSM handle; the former `Stage` enum is removed.
- **Context facts:** worker tag and original mineral assignment, authoritative Spray/Smart ability IDs, query request/result/availability, point-target requirement, worker invalidation, Spray/Smart submission requests, and phase-specific correlated result evidence remain context-owned. The host routes Spray and Smart callbacks to distinct handlers, so a late callback cannot be consumed as the next command's result.
- **Host lifetime/cadence:** `SingularityBot.OnStart` resets the controller; `OnEnd` disposes it. The controller does not tick its own group. The existing host scheduler remains the only production-group update path.
- **Tests:** successful ability query → Spray → Smart → assignment restoration; missing/ambiguous ability metadata; rejected Spray; rejected Smart; per-match reset; and early action-result delivery before the FSM has advanced into the submitted state. Test helpers advance the shared group explicitly.
- **Exact-commit validation:** development commit `189333de8d57c1e10c9c3019e550dd54896b3376`; Build #3483 passed Debug, Release, local-host build, and 887/887 tests. Sith Policy #3950 passed. FSM_API development dependency: `cee81bdc095edd940334d6e229f01e145a63d905`.
- **Not established:** no controlled/live SC2 match or replay is claimed; successful action results are not presented as a verified match outcome.

## Required implementation discipline

1. Read the charter, this handoff, root `AGENTS.md`, the refactor plan, and the current FSM_API development source before stateful edits.
2. Inspect target source, tests, exact API signatures, all callers, and existing contexts/handles/groups before proposing a design.
3. Reuse the existing integer-backed adapter and definitions where semantics fit. Do not create another wrapper, FSM engine, event bus, scheduler, or hand-written transition dispatcher.
4. Keep observations and SC2 command translation in the consumer; use FSM_API for persistent behavioral lifecycle.
5. Derive public state projections from the handle. Do not maintain a parallel authoritative enum/string/status state.
6. Preserve deterministic update ordering and exactly-once group advancement.
7. Add transition, guard, action-result/observation reconciliation, rejection/late-evidence, duplicate-tick, and behavioral parity tests as appropriate.
8. Run focused tests, relevant full tests, build, and exact-commit CI. Report commands, outcomes, commit SHA, and FSM_API dependency SHA.
9. Report every residual non-FSM state exception with its narrow scope and measured/defensible performance rationale. If the choice is close, use FSM_API.
10. A green build is not a successful StarCraft match. Report live-match/replay evidence separately and never invent it.
11. Never publish NuGet or modify protected refs without explicit owner authorization.

## Completion report

Every implementation handoff must list exact files changed, FSM definitions/handles/contexts/groups used, state removed or made derived, residual exceptions and rationale, tests and exact-commit CI, runtime evidence, remaining risks, and follow-up work.

## Opener migration cadence verification (2026-12-27)

- Re-read the canonical FSM_API contract and usage reference on FSM_API `development` before touching opener behavior.
- Verified the native integer runtime implementation: `FSMRuntime.ShouldProcess` returns false for `ProcessRate == 0`, true for every update when `ProcessRate < 0`, and uses a counter for positive rates. Therefore opener definitions intended to evaluate every game frame must use `processRate: -1`; zero is disabled, not every-frame.
- Verified `FSMHandleInt` inherits `FSMHandle`, whose `CurrentState` is initialized from the definition and whose initial `OnEnter` runs on its first scheduled update. A normal transition changes state during the tick; target-state entry follows the handle lifecycle documented in the source.
- Verified the consumer already owns the once-per-frame update boundary: `SingularityBot.OnFrame` advances `IOpener.Advance(normalized)`, then iterates `UnitBehaviorRuntime.ProcessGroupsThisFrame` and calls `BotFsmApi.Interaction.Update(pg)` once per group. `SingularityBot.Production` is already in that list and is advanced once per frame. Opener FSMs should join this existing group rather than add a second tick or a parallel scheduler.
- Verified the existing regression suites are `tests/SingularityBot.Tests/ZerglingOpeningRuntimeTests.cs` and `tests/SingularityBot.Tests/ProtossZealotOpeningRuntimeTests.cs`. They cover placement-query approval/rejection, build/action callback latching, observed structure completion, consumed-Drone evidence, replacement-Egg reconciliation, cargo/order eligibility, and fail-closed behavior. A migration must update test driving to advance the same existing processing group explicitly; production code must not tick from the opener runtime.
- The first implementation slice now uses the verified cadence: opener facts are captured during `IOpener.Advance`, then the existing host scheduler advances `SingularityBot.Production` once later in the same frame. The opener runtime itself never ticks the group. The Zerg regression harness mirrors this order with one explicit group update per simulated frame.
