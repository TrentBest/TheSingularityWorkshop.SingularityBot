# Architecture

## Purpose

SingularityBot is a StarCraft II player. Its primary product is a reliable decision-and-action runtime that can complete a real opening. Authoring, visualization, replay analysis and learning support that runtime; they are not alternate execution paths.

## Civilization command model

Civilization identity is a strategic/domain layer, not a translation table for game mechanics. The shared strategic vocabulary describes responsibilities such as Economy, Military, Intelligence, Technology, Expansion, Defense and Logistics. Each civilization organizes those responsibilities through its own campaign-inspired authority model:

| Civilization | Supreme authority | Subordinate authority |
|---|---|---|
| Terran | Admiral | Commanders |
| Zerg | Overmind | Cerebrates |
| Protoss | Conclave | Judicators |

These names are represented by `CivilizationLeadershipCatalog` and `CivilizationLeadership`. They carry identity and organizational vocabulary only. They do not contain unit names, abilities, costs, prerequisites, production rules or action code.

The intended composition is:

```text
Shared strategic intent and domains
    |
Civilization leadership model
    +-- Terran: Admiral -> Commanders
    +-- Zerg: Overmind -> Cerebrates
    +-- Protoss: Conclave -> Judicators
    |
Race-specific Commander/advisor implementations
    |
Existing shared runtime, intent arbitration and validated action pipeline
```

The local and ladder runner now requests `Race.Random` from SC2. This is a race-selection setting, not evidence that all three execution adapters are complete. The currently compiled strategy and macro/action implementation remain Terran-specific. Until race detection, dispatch and non-Terran adapters are implemented and tested, a Random-selected Zerg or Protoss match is not considered supported or match-verified. Do not infer race from the configured selection; use authoritative match/player information and observed facts before dispatching. Unsupported race execution must fail closed rather than issuing Terran actions.

## Four-layer executive control

Every active observation is processed through one ordered control cycle, enforced by `ExecutiveController`:

1. **Executive Reaction — Chief:** consumes the normalized match state and updates the executive picture of the match. The existing `GameStateContext` and spatial-intelligence update are the first implementation of this responsibility.
2. **Subcontrollers — Commanders:** apply configured domain policy and publish strategic jobs/intents. The first Terran owner now groups Economy, Intelligence and Scouting advisors under `TerranCommander`; opening/build/production, broader macro, tactical and compiled-strategy policy remain in shared controllers and are the next extraction targets.
3. **Executive Review — Chief:** reviews proposed strategic jobs, arbitrates/reserves work through the strategic planner, and decides which proposals may proceed. The existing planner is the first review implementation.
4. **Unit AI:** updates per-unit FSM behavior after executive review. The existing `UnitBehaviorRuntime` and FSM_API processing groups are the current implementation of this layer.

The enforced order is:

```text
Executive Reaction (Chief)
        |
Subcontrollers (Terran Commanders / Zerg Cerebrates / Protoss Judicators)
        |
Executive Review (Chief)
        |
Unit AI (individual unit behavior)
        |
Existing intent validation and SC2 action pipeline
```

The refactor deliberately captures current Terran behavior rather than redesigning its tactics. `TerranCommander` now owns the advisor roster and phase propagation, while the legacy opening/build/production controllers remain shared engine services. The next extraction moves one bounded controller policy at a time behind Commander-owned contracts while preserving observed decisions and the single action pipeline. The Chief owns situation assessment, desired direction, and review; Commanders own the configurable methods for achieving assigned goals; Unit AI owns local execution choices. None of these layers submits protocol actions directly.

The current integration enforces stage ordering in the live `OnFrame` path. The first executable race-specific Commander owner now exists: `SingularityTerran` composes a `TerranCommander`, and the live bot accesses its policy through that owner. `TerranCommander` owns Economy, Intelligence and Scouting advisors, including phase scheduling; Scouting participates in the Intelligence work domain. The older `ITerran` advisor properties remain compatibility views over the same instances. This is a real first extraction, not a completed strategy hierarchy: opening/build/production controllers, most macro decisions, tactical policy and the compiled strategy remain in the shared bot runtime. The existing strategic planner remains Chief-side review. The next extraction should move one bounded policy surface at a time behind the Commander, preserve decisions with regression tests, and only then generalize the contract for Zerg Cerebrates and Protoss Judicators.

## Captured scenarios and decision rehearsal

Captured observations, screen-derived map annotations, and prestaged scenarios should become versioned decision fixtures. A fixture records the exact observation/state at a game loop, relevant unit statistics and visible context, the selected policy version, the decision alternatives, and the observed result. The editor can present these fixtures as reusable rehearsals: enable a scenario set, choose an accepted/rejected decision, and compare downstream outcomes and metrics.

Screen capture is an annotation and reconstruction aid, not an authority that silently replaces SC2 observations. A screenshot-derived fixture must retain provenance and uncertainty for facts that cannot be recovered exactly. Deterministic normalized-observation replay remains the preferred source when available. Rehearsal runs must not issue live game actions or create a second execution engine. Scenario settings belong to the Commander/Unit AI policy that consumes them, while the Chief may use scenario results as evidence when reviewing policy.

## Composition and execution boundary

The bot is a self-contained compiled DLL. The Runner currently selects a compiled `BotDefinition` from `BotDefinitionCatalog` and passes it to `SingularityBot`; the constructor wraps that definition in `DefinitionBackedBotStrategy`. The statically linked `AdaptiveMarineStrategy` also implements `ICompiledBotStrategy`, but the default Runner does not currently select that class. The interface supplies only the definition, initial goal plan, goal-assignment policy and Marine advance-to-enemy-start decision. The live engine consumes these hooks while retaining one shared runtime and action pipeline; `GoalActionPlanner` remains shared. This is a narrow interface seam, not yet a replaceable race-personality implementation in the default host path. The legacy Terran macro/opening/tactical controllers and most race-specific policy still reside in the shared bot runtime. `BotDefinitionCatalog` is compiled typed data, not the strategy class itself. Runtime JSON files, reflection-based discovery and dynamic assembly loading are not used.

The SC2 Runner is the host/execution driver: it owns the SC2 connection, callbacks, frame lifecycle and protocol action submission. It invokes the bot; it does not supply a separate strategy engine. SingularityBot owns its runtime lifecycle, state, decisions, intent arbitration and action translation. A replaceable compiled personality is the intended user-specific portion of the DLL; the default Runner path has not yet switched from the definition-backed compatibility adapter to a selected race-specific strategy implementation.

FSM_COS currently composes a BotDefinition microbundle and the CommandAi vocabulary microbundle at startup, and verifies that they load. This is startup composition, not execution of the bot's strategy; it does not own the match loop or become a second execution model. FSM_API supplies persistent contexts and hierarchical behavior mechanics; the bot decides how those mechanics are used. The existing action pipeline remains the only authority for validating and submitting SC2 commands.

FSM_Execution is not part of live SC2 execution. Its workflow-executor contract may be useful later for bounded external scenario/replay evaluation, but it must not be inserted between the Runner's frame callbacks and the bot's decisions or unit actions.

## Runtime boundary

```text
SC2 Runner (host)
    |  connection / callbacks / frame lifecycle
    v
SingularityBot.dll
    |  owns match runtime and execution decisions
    +---- ICompiledBotStrategy seam (narrow / compatibility path)
    |         Runner currently supplies DefinitionBackedBotStrategy
    |         AdaptiveMarineStrategy exists but is not Runner-selected
    |
    +---- compiled BotDefinition data
    |         selected from BotDefinitionCatalog at startup
    |         authoring data, not the strategy implementation
    |
    +---- FSM_COS startup composition
    |         BotDefinition + CommandAi vocabulary microbundles
    |
    +---- FSM_API contexts and hierarchical behavior mechanics
    |
    v
Intent arbitration -> legality validation -> SC2 action adapter
    |
    +---- decision/event trace -> replay and evaluation
    |
    +---- compiled definition + capability metadata -> Forge GUI

FSM_Execution: not part of the live SC2 execution path.
```

The adapter owns protocol DTOs and protocol-specific details. The rest of the bot consumes stable domain facts and emits domain intents. An intent is a request, not authorization to issue an action.

## Ownership

| Area | Owns | Must not own |
|---|---|---|
| SC2 Runner / adapter | Connection lifecycle, callbacks, frame delivery, protocol conversion, game-data lookup, action submission/results | Strategy decisions |
| Observation model | Stable tags, ownership, visibility, orders, cargo, resources, structures, game-loop time, destruction evidence | Protocol transport or policy |
| Game ontology | Unit/structure/ability identities, race, costs, prerequisites, capabilities | Match-specific mutable state |
| SingularityBot runtime | Match/player/entity contexts, bot lifecycle, shared decisions, intent arbitration and execution cadence; consumes `ICompiledBotStrategy` | SC2 protocol transport details |
| Economy controller | Global worker assignments, reservations, build/production priorities | Per-frame duplicate assignment decisions |
| Unit/route FSMs | Execute assigned work, track local phase, report facts and outcomes | Reassigning other workers or overriding economy constraints |
| Building FSMs | Persistent building identity, construction lifecycle, production/research activity, structure-specific capabilities | Construction-job identity or protocol command submission |
| Action pipeline | Intent arbitration, current-frame validation, translation and submission | Guessing missing abilities or targets |
| Physics | Reusable distance, path and spatial calculations | A bot-specific parallel math library |
| GUI | Edit/version definitions; inspect states, facts, intents, maps and diagnostics | A second runtime or direct game authority |
| Evaluation | Tests, recorded-observation replay, metrics and controlled match experiments | Unverified claims of competitive strength |

## Strategic advisor layer

A match-level Game State FSM classifies Early, Mid and Late game from observed milestones. Economy, Military, Science, Base Engineering and Intelligence advisors own their respective policy domains and receive phase-weighted processing opportunities. Advisors produce assessments and proposed jobs; the Task Master arbitrates assignments and reservations. Advisors do not issue protocol commands or bypass action validation. See [strategic advisors and game-phase scheduling](strategic-advisors-and-game-phases.md) for current phase evidence, compute weights and implementation boundaries.

## One observation cycle

1. Receive the latest SC2 observation and game data.
2. Normalize it into deterministic, protocol-independent facts.
3. Reconcile entity contexts. Fog or temporary absence is not proof of death.
4. Update the match/economy FSM and eligible entity FSMs using current facts.
5. Collect intents without submitting actions from inside behavior callbacks.
6. Resolve conflicts and validate ownership, visibility, current orders, ability availability, target, range, affordability, prerequisites and placement as applicable.
7. Translate accepted intents to protocol actions; reject uncertain or stale commands.
8. Record facts, decisions, rejections, submissions and outcomes against the game-loop identity.

The same normalized observation sequence and versioned policy must produce the same decisions and reason codes.

## Context and lifecycle rules

- Unit tags are stable runtime keys within a match.
- A persistent context is refreshed from each authoritative observation.
- A unit hidden by fog is unknown/not visible, not destroyed.
- Explicit death/destruction or authoritative match end retires a context.
- A unit morph that changes its behavior profile must replace or reconfigure the profile deliberately; a stale worker FSM must not continue controlling a combat unit.
- Time is measured in authoritative game loops. Predicted deadlines schedule reevaluation; they never prove that an event occurred.
- Cached route geometry is keyed by map, worker movement profile, town hall and resource identity, and is invalidated when its assumptions change.

## Building identity and lifecycle

Every observed friendly structure receives a persistent building context keyed by its SC2 unit tag and a match-local display identity such as `SupplyDepot 3`. The identity survives Supply Depot raised/lowered morphs and Command Center to Orbital/Planetary morphs; destroyed tags retire their contexts. Numbering is assigned as structures are first reconciled from observations, with SC2 tags providing deterministic ordering when multiple structures first appear together.

Each building owns independent FSM_API capabilities:

- **Lifecycle:** `UnderConstruction -> Operational`. Entering `Operational` emits a one-time event. When the associated construction job identifies its SCV, the match loop releases that worker back to economy tasking.
- **Activity:** `Idle`, `Producing`, or `Researching`, derived from observed orders and the match's ability catalog. The lifecycle FSM remains independent of activity.
- **Supply Depot access:** `Assess`, `Raised`, and `Lowered`. A visible enemy within 10 game units requests a raised Depot. An explicit passage request takes precedence and requests lowering even while enemies remain nearby. The action adapter resolves Raise/Lower abilities from SC2 game data and emits no command when resolution is ambiguous or unavailable.

A build job continues to represent the attempt and its evidence; it does not become the durable identity of the resulting building.

Town Halls own two independent strategic FSMs:

- **Orbital upgrade:** `WaitingForPrerequisites -> UpgradeReady -> Upgrading -> Orbital`. Readiness requires a landed Command Center, a completed Barracks and Supply Depot, no active SCV training order, and a position outside the configured designated Command Center construction area. The match loop invokes the Orbital action adapter only when this FSM is in `UpgradeReady`; mineral reservation is also derived from that FSM state. The exclusion area is a circle configured by center and radius through the bot API or runner argument `--cc-area=centerX,centerY,radius`. The expansion-site planner filters every candidate inside that circle; the bot does not guess the zone. Until configured, no area is excluded.
- **Expansion production:** `Waiting -> StreamingCommandCenters`. A landed Command Center inside the configured designated construction area enters the streaming state when the first Barracks is operational. That FSM state gates the expansion controller, which cycles through available friendly-side expansion sites and continues requesting Command Centers until no legal site is available. The controller backs off between empty-site polls rather than flooding the log.

The generic activity FSM reports whether each building is `Idle`, `Producing`, or `Researching`. Existing SCV production and MULE call-down controllers remain in place. Orbital Scan is now an explicit request FSM: an Orbital with at least 50 energy emits a Scanner Sweep request, the adapter validates the ability and map target, and the FSM waits for the observed energy decrease before completing or retrying. Scan-requested Orbitals are excluded from MULE energy spending.

Supply Depot passage is an explicit event request through the bot API. Movement/attack planners can raise or clear that request as they determine that a friendly route needs to cross the Depot.

## Workshop integration

- **SC2 Runner** is the live host and frame driver for this bot; no separate FSM_Execution layer is needed.
- **FSM_API** supplies reusable context/handle lifecycle and hierarchical behavior mechanics.
- **FSM_COS** composes the compiled BotDefinition and CommandAi vocabulary at startup; this is startup composition, not strategy execution and not the live match loop.
- **ICompiledBotStrategy** is consumed by the live bot for initial goal-plan creation, goal-policy application and the Marine advance decision. The Runner currently passes a `BotDefinition`, causing the constructor to use `DefinitionBackedBotStrategy`; the separate `AdaptiveMarineStrategy` implementation is not selected by the default host. The seam does not yet own the full opening, macro, race-Commander or tactical policy surface.
- **ProductionActionCoordinator** is an isolated, tested preparation/reservation/reconciliation subsystem. It is not wired into the live `OnFrame` submission path or the existing per-action result routes; the legacy opener and controllers remain authoritative.
- **Race modules** expose the Terran legacy runtime and bounded experimental Zerg/Protoss openers. The non-Terran openers are not complete race implementations or eligible Random/Custom selections.
- **Physics** is the intended shared owner for spatial mathematics and path reasoning; the current bot still contains its existing spatial implementation.
- **GrammarAi / ProtocolAi** may provide canonical vocabulary and protocol knowledge; neither replaces the SC2 adapter.
- **CommandAi** may decompose high-level orders into goals; deterministic FSMs and validators remain authoritative.
- **GUI / Renderer / Visualize** provide authoring, inspection and visual presentation over the same runtime contracts.
- **DataWarehouse** provides the bot's match-scoped, in-process working memory for compact normalized unit records through `UnitObservationMemoryStore`. It is not durable storage, a serializer, or an object database. The store is synchronized from normalized frames and retires records only on authoritative dead-unit evidence.
- **FSM_Serialization** provides explicit domain-owned binary pack/unpack contracts and stream adapters. SingularityBot already uses it for `Sc2BinaryEventRecord` in the compact SC2 diagnostic event trace. The record owns its field order, widths, UTF-8 detail encoding and byte order. This is distinct from Forge's deterministic JSON `MapDocument` and `MatchSnapshot` v1 interchange, which does not use the binary package. FSM_Serialization is not a general object-graph serializer or a persistence framework.
- **ServerSC2** owns authoritative match/replay lifecycle and durable match evidence; bot-local diagnostics and JSON fixtures remain distinct from that authority.
- **CiAi / HeadlessAi** build, test, replay and evaluate the bot.

The headless bot requires its declared runtime dependencies, including DataWarehouse for match-scoped unit working memory. GUI and neural-network packages are not required to run the headless bot.

## Non-negotiable safety

Missing facts fail closed. Never fabricate an ability ID, target, placement, resource count or legal-action result. Do not issue duplicate conflicting commands in one frame. Every accepted action must be traceable to its source intent, evidence, validation result and game-loop identity.
