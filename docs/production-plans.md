# Production plans and FSM execution

## The user-authored contract

A production plan is versioned data. It names production goals (target unit or structure, producer, desired count, earliest game loop, priority) and dependency edges between steps. It does not contain SC2 ability IDs, protocol messages, C# callbacks, or executable code. Game facts must be resolved from the active SC2 `ResponseData` catalog before an action can be submitted.

The first contract is deliberately small but composable. A cheese attack can prioritize an early structure and a concentrated unit count. A slow push can stage production through a Barracks, Factory, and Starport while independently accumulating its infantry, siege, and support components. `dependsOn` expresses hard step dependencies; independent steps may progress in parallel. Cycles, duplicate IDs, and unknown dependency IDs are rejected.

## FSM lifecycle

Each production step follows this graph:

```mermaid
stateDiagram-v2
    [*] --> Waiting
    Waiting --> Issuing: resources + producer + prerequisites + time gate
    Issuing --> AwaitingEvidence
    AwaitingEvidence --> Completed: desired count observed
    AwaitingEvidence --> Waiting: another unit may be requested
    Completed --> Waiting: desired count no longer met
```

The `Issuing` entry action emits a semantic `ProductionIntent`. It does not submit an SC2 command. The host action pipeline remains responsible for resolving the target and producer against authoritative game data, checking resources/supply/producer availability, translating to a protocol command, and reporting submission outcomes back to the context.

The context distinguishes currently completed units from in-progress production. Both the race-profile progress reconciler and the standalone production-plan observation adapter count matching training orders on their producer (for example, a Marine order on a Barracks) and Zerg morph orders on Eggs, while avoiding double-counting a visible incomplete target unit. The adapter also reconciles active build-job evidence against visible result tags. This prevents a queued unit from being treated as completed or blindly issuing duplicates. A submission latch is held until the host observes the order or rejects the command. Dependency completion is supplied as an observation-derived context fact; the FSM does not infer that a building exists merely because an earlier action was requested.

## User-authored examples

- [Cheese attack example](../strategies/cheese-attack.example.json): Depot → Barracks → Marine commitment.
- [Slow push example](../strategies/slow-push.example.json): staged Barracks/Factory/Starport infrastructure with parallel unit composition.

These examples demonstrate production-plan shape, not a claim that the current runtime can execute every step. The reusable production FSM graph, JSON parser, structural validator, and dependency-cycle checks are implemented. Binding every goal to SC2 game data, evaluating all prerequisites, translating arbitrary structures/units into validated actions, and live match validation remain separate gates.

## Runtime demand and doctrine reactions

The live strategic request is a set of independently owned contributions, not a stream of build commands:

```csharp
production.SetSource("composition:main", marineFacts, 20, priority: 60);
production.AddSourceOnce("doctrine:large-enemy-force", "contact-42",
    marineFacts, 10, priority: 85);
production.SetSource("infrastructure:macro", barracksFacts, 2, priority: 40);
```

`ProductionDemandLedger` keys entries by the authoritative SC2 `UnitTypeId` resolved from the match's `ResponseData`. Each source owns an absolute contribution; independent contributions are summed into the projected desired total, and the aggregate priority is the highest contributing priority. A source can remove only its own contribution and replay markers with `RemoveSource`. Event requests are idempotent within their source, so unrelated owners may reuse a local correlation ID without colliding. The original `Set`, `Add`, and `AddOnce` APIs remain as a compatibility contribution under the `legacy` source. Demand remains bounded and reset between matches.

Doctrine reinforcement requests now use a dedicated doctrine source, while Orbital recovery and building-triggered Orbital requests use an infrastructure source. This prevents a later absolute update from one subsystem from silently overwriting another subsystem's demand. The ledger still does not issue actions; each live submission must pass through the coordinator boundary for its explicitly transferred lane.

The nervous system emits `observation.enemy-force-concern` when the first complete observation already contains more than four currently visible live enemy units, or when the visible count later crosses above four. The trusted `production.respond-to-large-enemy-force.v1` BotMethod reads that event's `enemy.count` and adds ten Marines to the desired total. A doctrine must explicitly bind that event to that method. This is an example response, not a hard-coded universal strategy.

The active `CompositionGoalDefinition` now has a match-data projection boundary. `CompositionGoalDemandProjector` resolves each authored unit name through `Sc2GameDataCatalog.TryGetUniqueUnit` after `OnStart` receives the current match's `ResponseData`; unknown or ambiguous names fail closed. The goal is published as one `composition:active` source using `ProductionDemandLedger.ReplaceSource`, which validates the complete replacement before changing any entry and preserves other owners' contributions. Reconfiguring or clearing the active goal replaces or removes only that source. A rejected replacement leaves its previous contribution intact. This is still a demand projection, not an authorization to submit commands.

The first ledger-to-plan projection boundary is now implemented in `ProductionDemandPlanAdapter`. It derives stable objective IDs from authoritative `UnitTypeId` values, verifies that the ledger's unit name matches match-specific game data, requires exactly one trusted race-specific production profile, and resolves target/producer facts from `ResponseData`. Existing objectives are updated in place (including zero-target disable and later reactivation); objectives created by the adapter are disabled if their ledger entries disappear. Unsupported races, ambiguous profiles, mismatched identities, and targets without a trusted profile are rejected. The adapter deliberately excludes building demands until the construction lane has complete placement, worker-reservation, and build-job reconciliation. This remains a demand-projection layer rather than command authority. The non-opening Terran Marine/Barracks lane now consumes its previously emitted intent through the coordinator handoff described below; other production targets are not yet connected to the live SC2 action path. The race-profile action translator accepts explicit mineral, vespene, and food reservations and subtracts them before calculating affordable orders; invalid food reservations fail closed. Opening controllers remain unchanged, while the legacy secondary-Barracks adapter accepts narrow producer exclusions and accounts for coordinator-held minerals. The affordability preview in `Sc2ProductionBudgetSimulator` delegates recipe/inventory accounting to the `TheSingularityWorkshop.Economy` source project. It creates a fresh, process-local `ProductionInventory` for each candidate batch; this is a bounded preview only, not persistent game state, a producer/resource reservation, or SC2 command authority. Its inputs still come from the current observation and race profile, and the live action path remains separately gated as described below.

## Live host integration boundary

The current development source has a **narrow live coordinator handoff** on the non-opening Terran Marine lane. It is not yet a general production executor:

- `SingularityBot` creates a match-scoped `ProductionPlanSession` after authoritative match game data is available. On the non-opening frame path, it synchronizes `ProductionDemandLedger` contributions into stable FSM_API plan objectives and selects the highest-priority previously emitted, positive `Marine` / `Barracks` unit intent for coordinator preparation. Selection is lane-filtered, so a higher-priority intent for a lane not yet transferred cannot starve the Marine handoff; that unsupported intent remains buffered and unsubmitted.
- The host resolves that intent against the race-profile catalogue and requires exactly one matching Terran Marine profile. It reserves the first completed Barracks for the opening controller and any producer already pending in the legacy Barracks adapter before calling `ProductionActionCoordinator.TryPrepare`.
- The translated coordinator batch is registered with `ProductionActionSubmissionRouter` by stable step ID and producer tag. Its actions are appended to the outgoing frame list, then the router marks the batch submitted and the intent latch is marked submitted. A pre-submission registration/marking failure rolls back only the newly prepared batch and its routes.
- When a positive coordinator Marine intent is ready, the host transfers that frame's Marine lane to the coordinator and tells the legacy Barracks adapter to suppress all new Marine submissions, whether coordinator preparation succeeds or fails. A blocked/invalid preparation therefore fails closed instead of falling back to an unrelated legacy Marine action; the buffered intent remains available for retry. The adapter still reconciles any pre-existing legacy BuildJob before suppressing emission. When no coordinator Marine intent is ready, the legacy adapter may continue using eligible secondary Barracks. Its affordability check also includes coordinator mineral reservations. The combined legacy-plus-coordinator mineral budget uses a saturating `ulong` sum capped at `uint.MaxValue`, so an opening controller's fail-closed `uint.MaxValue` reservation cannot overflow when coordinator reservations are present. The opening controller and unrelated production lanes remain under their existing owners.
- The host's general non-opening `OnActionResult` path calls the session router before resolving existing controller routes. The router correlates each result to the exact submitted action identity and stable producer route. Missing results remain unresolved; accepted actions retain reservations until a matching friendly producer order with the intended target ability is observed; explicit rejection releases only that producer's share.
- The same frame path applies normalized observations to production objectives and reconciles submitted producer orders before the processing-group pass. The session's production-step and action-batch FSM instances use `UnitBehaviorCatalog.ProductionProcessingGroup`. `SingularityBot.OnFrame` advances the declared processing groups through its existing single ordered loop; the session does not own or independently tick a scheduler.
- After that shared-group pass, the host asks the session to retire terminal coordinator intent latches. The session only resolves intents whose coordinator batch has reached an FSM_API terminal state.
- The active-opener branch of `OnFrame` remains owned by its opener-specific controllers and returns through its separate result lifecycle. Coordinator preparation is deliberately excluded from that branch.
- This handoff does **not** yet transfer Reaper/specialist roster production, Medivac production, upgrades, addons, Orbital support, or construction to the coordinator. Those lanes retain their existing owners. The Terran specialist roster controller's producer-exclusion seam remains available for a later explicit transfer, but is not evidence of host-wide arbitration today.
- Building objectives remain excluded until placement, worker reservation, construction-job identity, and completion reconciliation are owned by one complete construction path.

The next host-integration slice must expand ownership deliberately, one lane at a time. For each lane, derive unavailable producer tags from every legacy controller that still owns commands in that frame, prepare intents in deterministic priority/step order, and append only coordinator-owned actions. Register routes before submission and mark the batch submitted only once the complete action batch is in the outgoing request. Unknown or missing action results must retain the submission latch and producer/resource reservations; only a correlated rejection or authoritative matching producer-order observation may release them. A producer may never be issued by both a legacy controller and the coordinator in one frame.

The current production session is therefore a live demand/observation projection plus a narrow end-to-end Marine handoff—not yet a general production executor. The acceptance boundary remains one authoritative FSM_API scheduler, one action-arbitration/resource-reservation boundary per transferred lane, exact per-action result correlation, and observation-backed reconciliation. Building-lane work remains fail-closed.

## Economy-backed affordability preview

The SC2 production translator now uses `TheSingularityWorkshop.Economy.ProductionInventory` for its bounded affordability preview. It maps authoritative match-data costs into typed `sc2.minerals`, `sc2.vespene`, and `sc2.free-food` resources, then simulates the largest affordable batch of the requested unit. Free food is supplied as a consumable capacity snapshot for that preview; the output is the requested SC2 unit type.

This is a second, independent RTS consumer of Economy's production contract. The preview is rebuilt from each observation and is not persistent game inventory, a durable reservation, a production queue, or proof that an SC2 order was accepted. The host still owns producer availability, prerequisite/power evidence, command submission, and observed-progress reconciliation. Economy remains provider-neutral and has no SC2 dependency.

## FSM_API and FSM_Execution have different jobs

- **FSM_API** owns continuously evaluated state machines: production-step lifecycles, unit FSMs, and per-frame processing groups.
- **FSM_Execution** owns ordered named workflows: a doctrine event can select a sequence of trusted BotMethods, validate the complete sequence before side effects, and execute those methods in order. The bot's doctrine dispatcher now uses the `Execution.Workflow` runner for both synchronous game-loop reactions and host-driven asynchronous dispatch.
- A game-loop BotMethod must complete synchronously. The frame adapter rejects incomplete asynchronous work; it must not block waiting for network, model, disk, or other external operations. Longer-running work belongs in a separately bounded host workflow/service and returns data to the game loop.

FSM_Execution does not replace FSM_API's per-frame state machines, and neither engine is allowed to invent SC2 actions. They coordinate trusted behavior; production reconciliation and the host action translator remain the only route from desired intent to submitted commands.

## Why plans compile to FSM_API

The runtime registers one reusable graph and creates independent FSM_API instances for each configured step. The user's plan determines data and composition; the runtime owns observation, context facts, and handle lifecycle. FSM_API owns the state-machine definition and registered instances. No second state-machine engine or user-supplied executable code is introduced.
### Isolated action-coordinator slice

`ProductionActionCoordinator` now exists as an isolated match-local component. A `ProductionIntent` carries the remaining unit deficit and production lane, so translation cannot silently expand one FSM request into more output than the objective still needs. The coordinator:

- rejects active-opener use and all building-lane intents;
- resolves the selected mode/race profile and target/producer/prerequisite facts against the match's `ResponseData` catalog;
- rejects intent/profile identity mismatches and profiles explicitly marked as pending adapter support;
- subtracts all still-held mineral, vespene, and food reservations before translating another intent in the same frame;
- atomically reserves every producer in a translated multi-action batch;
- records one result slot per producer/action, retains unknown and accepted work, and releases only an explicitly rejected action's producer/resource share;
- releases accepted work only after the host supplies authoritative producer-order observation evidence; and
- exposes detached batch diagnostics distinguishing blocked, reserved, submitted, partially resolved, awaiting observation, observed, and rejected states, with a reason recorded for each blocked intent.

The coordinator/result-aggregation component is now used by the non-opening Terran Marine/Barracks host lane described above. `TryPrepare` itself still only prepares and reserves; `SingularityBot` performs the actual append, submission mark, and stable route registration. The host feeds exact action-correlated outcomes and observed producer-order ability IDs back to the coordinator; the coordinator independently verifies the observed ability against the batch's authoritative target ability before releasing a producer reservation. This remains a narrow live integration rather than a general production executor: the active opener remains excluded, other unit-production lanes retain their existing owners, the construction lane remains blocked, and controlled SC2 match validation is still required. Preparation now requires an explicit `ProductionActionOwnership.CoordinatorExclusive` declaration. `ActiveOpener` and `LegacyControllers` both fail closed before producer/resource reservation; a false opener flag alone is no longer treated as proof that the coordinator owns the command lane. The host must establish and test the exclusive handoff before passing the coordinator-exclusive value.