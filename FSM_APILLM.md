# FSM_API LLM Handoff — SingularityBot

This file is the consumer-side engineering handoff required by FSM_API's Workshop-wide state-ownership contract. Read it together with the canonical [FSM_API LLM usage reference](https://github.com/TrentBest/FSM_API/blob/development/FSM_API_LLM_USAGE.md) and [FSM_API maintenance contract](https://github.com/TrentBest/FSM_API/blob/development/FSM_APILLM.md) before changing stateful behavior.

## Authority and source provenance

- FSM_API repository truth is authoritative for API signatures and lifecycle semantics: current `development` source, then tests, then maintained documentation. Never substitute remembered APIs or generic FSM conventions.
- Inspected FSM_API source head: `cee81bdc095edd940334d6e229f01e145a63d905`.
- Inspected SingularityBot head: `12d7846ce36b8d5913ddf6ad98863fa95ed85e23`.
- SingularityBot development dependency prefers the sibling source ProjectReference `../../../FSM_API/FSM_API/FSM_API.csproj`; the `dependencies/FSM_API` path is a checkout fallback. Development verification must use FSM_API `development` source, not rely only on a NuGet snapshot. Release/package behavior follows FSM_API's package-aware policy.
- Current branch inventory is exactly `development` and `master`. Work on `development`; do not write `master`, publish NuGet, merge, deploy, force-push, or delete branches without the owner's explicit authorization.

## Ownership boundaries

- SingularityBot owns SC2 observations, game-data facts, domain contexts, action-result correlation, reservations, protocol validation/translation, and the host update cadence.
- FSM_API owns registered FSM definitions, handles, state transitions, and processing-group execution.
- FSM_Execution owns Hub workflow orchestration/outcomes; FSM_COS owns MicroBundle composition. Neither replaces the live SC2 frame owner.
- A submitted SC2 action is not completion. Only correlated action results or authoritative observations resolve action facts.
- Missing visibility is not evidence of death, safety, or completion.
- Keep one authoritative state owner per behavioral lifecycle. Derive status and diagnostic projections from the FSM handle; do not keep a parallel enum/string state machine.

## Verified existing FSM_API integration

`src/SingularityBot/Behavior/BotFsmApi.cs` is a narrow naming adapter over the actual integer-backed API, not a second FSM engine. It maps readable FSM/state/processing-group names to integer identities at the consumer boundary and delegates definition building, registration, instance creation, update, and destruction to `TheSingularityWorkshop.FSM_API.IntegerBacked.FsmApi`.

Verified underlying operations on FSM_API development:

- `IntegerBacked.FsmApi.Create.CreateFiniteStateMachine(int, int, int)`
- `IntegerBacked.FsmApi.Create.RegisterDefinition(FSM)`
- `IntegerBacked.FsmApi.Create.CreateInstance(int, IStateContext)`
- `IntegerBacked.FsmApi.Interaction.Update(int)`
- `IntegerBacked.FsmApi.Interaction.DestroyInstance(FSMHandleInt)`
- `IntegerBacked.FsmApi.Interaction.GetDefinition(int)`

The adapter's dictionaries are name/identity translation only. Its mapping lock is not a claim that the FSM runtime is thread-safe.

Current consumer implementations with direct FSM_API ownership include:

- `UnitBehaviorCatalog` / `UnitBehaviorRuntime`: reusable entity/capability definitions and independently owned handles on persistent unit contexts.
- `ProductionBehaviorCatalog` / `ProductionPlanRuntime`: production-step lifecycle and caller-owned production context.
- `BuildJobRuntime`: queued/assigned/executing/completed/failed build-job lifecycle.
- `Sc2OpeningProductionController`: SCV production-request lifecycle.
- `Sc2OpeningBuilderController`: movement lifecycle for the opening builder.
- `BuildingBehaviorRuntime` and `Sc2RefineryRuntime`: building/refinery behavior handles.
- `SquadBehaviorRuntime`: squad lifecycle handles over caller-owned squad contexts.

Executable evidence includes `CapabilityFsmExecutionTests`, `ProductionPlanFsmTests`, `BuildJobContextTests`, and `Sc2OpeningProductionControllerTests`. Preserve these working integrations and extend them; do not replace them with another abstraction.

The integer-backed API test `Tests/IntegerBacked/IntegerRuntimeSurfaceTests.cs` confirms the actual create/register/instance/update path. Its tests use `processRate: -1` for every explicit update and demonstrate that integer identity remains separate from the string-backed runtime. Verify timing semantics against current source/tests whenever changing cadence.

## Scheduler ownership

`SingularityBot.OnFrame` is the live SC2 frame owner. It advances the declared `ProcessGroupsThisFrame` groups once through `FsmApi.Interaction.Update(group)`. Do not add another scheduler or tick the same group twice.

`UnitBehaviorRuntime.Update()` and `SquadBehaviorRuntime.Update()` can advance shared groups if called directly; they are not permission to add alternate live ticking paths. Check all call sites before changing scheduler ownership. The opener lifecycle currently advances through `IOpener.Advance(observation)`; if its lifecycle is migrated, integrate exactly one deterministic FSM_API update into that existing host path or an explicitly owned processing group.

## Confirmed FSM_API migration candidates

These are behavioral lifecycles, not merely enum-shaped domain values. Keep their facts in application-owned contexts and move authoritative transitions to FSM_API.

1. **Race openers — [issue #36](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/issues/36).**
   - `ZerglingOpeningRuntime` uses private `OpeningState` and direct `_state` mutation for placement, build submission, pool observation, production, and completion.
   - `ProtossZealotOpeningRuntime` uses private `Stage` and direct `_stage` mutation for Pylon/Gateway placement, submission, observation, production, and completion.
   - Both are instantiated by `IOpener.cs` and receive observations plus asynchronous SC2 query/action results. Preserve all fail-closed and pending-evidence behavior.

2. **Production action batches — [issue #37](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/issues/37).**
   - `ProductionActionCoordinator` has an authoritative `ProductionActionBatchStatus` enum and mutable `PendingBatch.Status`.
   - Per-producer result/observation flags and resource shares remain application facts; batch lifecycle belongs to FSM_API. `Blocked` preflight diagnostics need not create live FSM instances.

3. **Barracks and expansion pending actions — [issue #38](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/issues/38).**
   - `Sc2SecondBarracksController` and `Sc2ExpansionCommandCenterController` have `Pending`/`PendingAction` states plus query/submission flags.
   - Inspect callers and tests before migration. Do not mechanically convert correlated evidence flags into states.

The current review baseline and wider audit are recorded in [SingularityBot issue #18](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/issues/18). The architectural sequence is tracked in [docs/fsm-api-refactor-plan.md](docs/fsm-api-refactor-plan.md).

## Required implementation discipline

1. Read this handoff and the canonical FSM_API usage reference before stateful edits.
2. Inspect target source, tests, exact FSM_API development signatures, and all callers.
3. Use the existing integer-backed adapter where its name-to-ID boundary is needed. Do not create another wrapper, FSM engine, event bus, scheduler, or hand-written transition dispatcher.
4. Keep observations and SC2 command translation in the consumer; use FSM_API for persistent behavioral lifecycle.
5. Derive public state projections from the handle. Do not maintain a parallel authoritative enum/string state.
6. Preserve deterministic update ordering and exactly-once group advancement.
7. Add transition/parity tests before replacing behavior; run the relevant tests and exact-head CI.
8. Report commit SHA, dependency SHA, exact checks and outcomes. A green build is not a successful StarCraft match.
9. Never publish NuGet or modify `master` without explicit owner authorization.
