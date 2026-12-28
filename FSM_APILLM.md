# FSM_API LLM Handoff — SingularityBot

**Mandatory first read:** [FSM State Authority Charter](docs/fsm-state-authority-charter.md). It records the project owner's governing decision: FSM_API is the default state authority across the bot and participating Workshop components; when the choice is close, choose FSM_API. This handoff explains how to apply that rule in this repository.

Read this file together with the canonical [FSM_API LLM usage reference](https://github.com/TrentBest/FSM_API/blob/development/FSM_API_LLM_USAGE.md) and [FSM_API maintenance contract](https://github.com/TrentBest/FSM_API/blob/development/FSM_APILLM.md) before changing stateful behavior.

## Authority and source provenance

- FSM_API repository truth is authoritative for API signatures and lifecycle semantics: current `development` source, then tests, then maintained documentation. Never substitute remembered APIs or generic FSM conventions.
- Inspected FSM_API source head: `cee81bdc095edd940334d6e229f01e145a63d905`. Re-verify the current head before implementation.
- SingularityBot's source dependency prefers the sibling FSM_API source ProjectReference; inspect the current project file and checkout fallback before changing dependency wiring. Development verification must use FSM_API `development` source, not rely only on a NuGet snapshot.
- Follow the repository's root `AGENTS.md` package-aware branch policy. Work on `development`; do not publish NuGet, change protected refs, merge, deploy, force-push, or delete branches without the required explicit owner authorization.

## Ownership boundaries

- SingularityBot owns SC2 observations, game-data facts, domain contexts, action-result correlation, reservations, protocol validation/translation, and the host update cadence.
- FSM_API owns registered FSM definitions, handles, authoritative state transitions, and processing-group execution.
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

Runtime helper methods that can advance shared groups are not permission to add alternate live ticking paths. Check all call sites before changing scheduler ownership. If an opener lifecycle is migrated, integrate exactly one deterministic FSM_API update into its existing host path or an explicitly owned processing group.

## Confirmed migration targets

These are confirmed audit findings, not a claim that the entire repository has been exhaustively audited. Issue #39 tracks enforcement of the charter across the bot; issues #18, #28, and #29 contain related migration/coordinator/Zerg work.

1. **Zergling opening runtime:** `ZerglingOpeningRuntime` uses a private `OpeningState` and direct state mutation for placement, build submission, Pool observation, production, and completion. Move authoritative lifecycle state to integer-backed FSM_API; retain selected worker/placement, query state, action correlation, consumed Drone, Pool/Egg/Larva evidence, reservations, and production baselines in context.
2. **Protoss Zealot opening runtime:** `ProtossZealotOpeningRuntime` uses a private `Stage` and direct stage mutation. Move authoritative lifecycle state to FSM_API and preserve Protoss-specific observation and action evidence in context.
3. **Production action batches:** `ProductionActionCoordinator` has a batch lifecycle status model. Move batch lifecycle authority into FSM_API; retain immutable intent, producer/resource/food reservations, per-producer evidence, action correlation, and observed/rejected facts in context. Derive diagnostic status from the FSM handle.
4. **Barracks and expansion pending actions:** inspect `Sc2SecondBarracksController` and `Sc2ExpansionCommandCenterController` pending states and related flags. Model meaningful multi-step lifecycle in FSM_API; do not mechanically convert raw query/submission evidence flags.
5. **Opening rally:** inspect the pending-action enum and migrate it if it represents an authoritative multi-step lifecycle.
6. **Scheduler:** verify every call site of alternate update helpers and prove one update per declared processing group per frame/observation.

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