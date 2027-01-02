<!-- The Singularity Workshop animated moniker -->
<p align="center">
  <a href="https://github.com/TrentBest">
    <img src="https://raw.githubusercontent.com/TrentBest/TheSingularityWorkshop.Visualize/development/docs/assets/moniker.svg" alt="The Singularity Workshop — animated workshop moniker" width="720" />
  </a>
</p>

# ✳️ SingularityBot

[![Sith Policy](https://raw.githubusercontent.com/TrentBest/TheSingularityWorkshop.SingularityBot/master/assets/sith-policy.svg)](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/actions/workflows/sith-policy.yml)

**A Terran-by-default, race-configurable StarCraft II agent with explicit race strategy modes, built on The Singularity Workshop.**

SingularityBot observes StarCraft II, maintains persistent entity contexts, evaluates hierarchical finite-state machines, arbitrates intents, validates commands against current observations and game data, and submits actions through the SC2 protocol adapter. The default bot mode requests Terran so the established Marine baseline is deterministic. Explicit `--race` / `--mode` choices expose bounded experimental openers; authored Random selection is restricted to races that pass the stronger race-selection acceptance gate. A selectable opener is not equivalent to a complete, match-verified race composition. See the [race support and first-tier pressure guide](docs/race-support.md) for the verified capability boundary.

## Current objective

Build one reusable decision system with explicit Terran, Protoss, and Zerg compositions. The current Zerg runtime is limited to a bounded Zergling opener; it does not register a Queen mode or claim complete Zerg race support. The next Zerg work must extend the supported opener through verified economy, production, scouting, and combat progression. Preserve the working Terran baseline. See the [current race-support status](docs/race-support.md#zerg-launch-contract), [Zerg doctrine issue #29](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/issues/29), and [the three-race implementation checklist](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/issues/14).

![Terran Marine opening scout and engagement flow](docs/forge/assets/opening-pressure.svg)

The [Forge workbench](docs/forge/) now shows this source-derived opening flow beside its map-and-match authoring preview. It is a visual explanation of implemented code, not live telemetry; visitor-facing changes pushed to `development` are published automatically by the Pages workflow.

The current Terran baseline still needs its complete live-match proof:

1. Reconcile observations into stable player, worker, resource, structure, order, and game-loop facts.
2. Assign workers to persistent mineral routes using deterministic, saturation-aware allocation and SC2 pathing distances where available.
3. Produce SCVs while scheduling and verifying the first Depot/Barracks construction sequence.
4. Expand the opening through follow-up supply, additional Barracks, and a resource-derived friendly expansion.
5. Establish four Barracks and sustain Marine production without gas while protecting worker production and expansion reserves.
6. Keep the first Marine on early-warning duty; assemble the next four Marines at the producing Barracks before dispatching the first pressure squad.
7. Send the first Marine to a terrain/pathing-validated low-ground observation point at the enemy ramp foot; keep it separate from the first four-Marine pressure squad and retreat to connected friendly ground when nearby threats make the observation unsafe.
8. Measure economy, production, movement, combat and outcomes from game-loop diagnostics; replay and compare controlled matches.

The first worker, construction and production stages have progressed beyond the original single-Depot prototype and have controller regression coverage. The four-Marine rendezvous gate, terrain-aware enemy-ramp scout dispatch, threat-aware scout retreat, and first engagement target priorities now have regression coverage. The source checkpoint `8151eec24db4dbc2f030df3ced9cf8f89b6f345c` passed exact-head [Build #1864](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/actions/runs/45009704034) with 527 tests and [Sith Policy #2125](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/actions/runs/45009704037). The follow-up visual/documentation checkpoint `721a92e9fb24722c9f55fa6bc88959e9a9c810cc` passed [Build #1865](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/actions/runs/45009970765) and [Sith Policy #2126](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/actions/runs/45009970757). These are implementation and CI facts—not proof that the opening has succeeded in a live match. No live SC2 match/replay has established full-opening success, authoritative match completion, or ladder readiness. Zerg's current executable slice is the bounded Zergling opener followed by a standalone, game-data-gated Queen Inject lane; Queen production, sustained Drone/Larva macro, tumor-based creep spread, and measured creep coverage are not yet a complete runtime strategy. Gas-worker assignment and expansion controllers exist as bounded components but still require integrated macro scheduling and controlled live-match proof; static defense, Overseer operations, army composition, and combat progression remain incomplete; Protoss still has no executable opener. See the [documentation home](docs/index.md), [roadmap](docs/roadmap.md), and [CiAi evidence workflow](docs/ciai-evidence.md) for the current proof boundaries.

## Architecture at a glance

| Responsibility | Owner |
|---|---|
| SC2 connection, callbacks, frame lifecycle and action submission | Protected SC2 protocol adapter + .NET 10 LocalHost |
| Bot lifecycle, decisions, action translation and runtime authority | SingularityBot.dll |
| Bot identity, opening, goals and advisor settings (current compiled data) | BotDefinitionCatalog / BotDefinition |
| User-specific executable strategy personality | `ICompiledBotStrategy` / statically linked `AdaptiveMarineStrategy` (first slice implemented) |
| Capability composition and dependency resolution | FSM_COS |
| Persistent contexts and hierarchical behavior mechanics | FSM_API |
| Distances, routes and spatial queries | Physics |
| Authoring, inspection and map presentation | GUI / Renderer / Visualize |
| Match-scoped in-process unit working memory | DataWarehouse (`UnitObservationMemoryStore`) |
| Compact binary SC2 diagnostic event records | FSM_Serialization (`IBinarySerializable` / `IBinaryStream`) |
| Versioned Forge map and match interchange | SingularityBot-owned deterministic JSON v1 codec |
| Authoritative match/replay lifecycle and durable evidence | ServerSC2; bot diagnostics and Forge JSON fixtures remain separate |
| Ephemeral production recipe/inventory affordability previews | Economy source project (not SC2 state or action authority) |
| Build, tests, replay evaluation and CI evidence | CiAi / HeadlessAi |

The runtime is authoritative. GUI is an authoring and inspection client; it does not contain a second bot engine. SC2 protocol types stay at the adapter boundary. FSM_API remains game-independent. CiAi observes and verifies CI-provider evidence; GitHub Actions remains the build/test executor. Neither a passing CI run nor an LLM assessment authorizes publication, deployment or release.

## Forge — create your own bot

Open the [Forge browser workbench](docs/forge/) to load the checked-in Terran example, edit a BotDefinition, inspect its JSON, run browser-side core checks, and import/export a portable definition. The browser is an authoring client; SingularityBot remains the validation and execution authority. The Test Arena host panel stays disabled until the ServerSC2 match lifecycle and evidence contract are proven and connected.

## Documentation

Start with the [SingularityBot documentation home](docs/index.md) for current state, architecture, developer paths and evidence boundaries.

- [BotDefinition v1: portable bot DNA and bounded AI strategy consultations](docs/bot-definition-v1.md)
- [ServerSC2 integration To Do — comprehensive implementation and proof checklist](docs/server-sc2-integration-todo.md)
- [Immutable bot-build packaging — trusted ServerSC2 handoff](docs/bot-build-packaging.md)

The live bot is a self-contained compiled DLL. The default Runner selects a compiled `BotDefinition` and the bot wraps it in `DefinitionBackedBotStrategy`; the separate `AdaptiveMarineStrategy` class is not selected by the default Runner. The current `ICompiledBotStrategy` surface is deliberately narrow: it supplies the initial goal plan, goal-policy application, and Marine advance decision. It does not yet own the full race personality, opening, macro, production, or tactical policy. `SingularityTerran` composes a concrete `TerranCommander`, which owns the live Economy, Intelligence, and Scouting advisor roster and applies match-phase scheduling; opening, macro, production, and tactical controller ownership remain in shared bot controllers. The production coordinator now owns the first narrow live `OnFrame` submission slice: a non-opening Terran Marine intent is prepared under exclusive coordinator ownership, submitted through the host action list, correlated through `OnActionResult`, and retired only after matching producer-order observation. The actual host path is covered by `SingularityBotProductionCoordinatorHostTests`. This does not yet replace all race/opening production controllers or cover building-lane construction, general race macro, or a controlled live SC2 match; those remain active integration and evidence boundaries. FSM_COS composes the definition and CommandAi vocabulary at startup. JSON remains an authoring/import/export representation, not a live runtime file. The .NET 10 LocalHost drives the bot lifecycle and frame callbacks through the unchanged upstream SC2 adapter; it is not a second strategy engine, and FSM_Execution is not inserted into live unit-action execution.
- [CommandAi integration v1: bot-owned command vocabulary and validation boundary](docs/commandai-integration-v1.md)
- [GrammarAi optional authoring/interchange boundary](https://github.com/TrentBest/TheSingularityWorkshop.GrammarAi/blob/development/docs/INTEGRATION_SINGULARITYBOT.md)
- [Architecture](docs/architecture.md)
- [Behavior and FSM model](docs/behavior-model.md)
- [Race support and first-tier pressure](docs/race-support.md)
- [Terran FSM catalog and processing pipeline](docs/terran-fsm-catalog.md)
- [Terran opening and worker logistics](docs/opening-economy-logistics.md)
- [PowerShell local match, logging, and evidence sync](docs/powershell-local-match-workflow.md)
- [Development diagnostics and trace format](docs/diagnostics.md)
- [CiAi evidence observation and acceptance boundaries](docs/ciai-evidence.md)
- [Strategy format](docs/strategy-format.md)
- [Engagement service and operational picture](docs/engagement-service.md)
- [Task Master, scouting and military force allocation](docs/task-master-and-force-allocation.md)
- [Economy Advisor and persistent mineral contexts](docs/economy-advisor.md)
- [Strategic advisors and game-phase scheduling](docs/strategic-advisors-and-game-phases.md)
- [Production Advisor and Marine Mode doctrine](docs/production-advisor-and-marine-mode.md)
- [Strategic intent and composition goals](docs/strategic-intent-and-composition-goals.md)
- [Spatial reasoning foundation](docs/spatial-reasoning.md)
- [Tactical spatial reasoning: spacing and platforms](docs/tactical-spatial-reasoning.md)
- [World model, platform doctrine and contingency planning](docs/world-model-and-maneuver-planning.md)
- [Roadmap and acceptance gates](docs/roadmap.md)
- [Windows development and local testing](docs/windows-development-setup.md)
- [Local game sessions](docs/local-game-sessions.md)
- [Lineage and licensing](docs/lineage.md)
- [Source migration audit](docs/migration-audit.md)

## Source dependencies

The bot builds against active ecosystem source branches. CI checks out all seven required source repositories from their `development` branches; no NuGet publication wait is required.

For a Windows local checkout, follow the complete, guarded PowerShell bootstrap in [Windows development setup — section 4](docs/windows-development-setup.md#4-initialize-workshop-development-source-dependencies). It initializes CommandAi, FSM_API, FSM_COS, FSM_UserIO, FSM_Serialization, HeadlessAi, and TheSingularityWorkshop.MicroBundleDomain at the exact project-reference paths, verifies every referenced project file, then restores and builds the bot and `SingularityBot.LocalHost`. The protected upstream Runner project is intentionally not modified or used for this local .NET 10 workflow.

Do not use published Workshop NuGet packages for this development build. Keep dependency integration source-based during active development. When an integration exposes a missing capability, identify and contribute the requirement to the owning repository instead of copying its implementation into SingularityBot.

## Development rules

- Exactly two long-lived branches: `development` and `master`.
- `development` is the sole active integration branch for current source, dependency integration, builds, tests, and documentation; do not create feature branches.
- `master` is the release-aligned branch and preserves the last published/released state; it is not the place for ongoing development work.
- Keep changes small, tested, and continuously integrated into `development`.
- Fail closed when observations, abilities, targets, prerequisites, or action legality are uncertain.
- Distinguish source implementation, automated tests, CI evidence and live-match evidence.
- Do not claim a behavior works until automated tests and a local SC2 match/replay demonstrate it.
- NuGet publication, merge-to-master, external release and deployment require separate explicit authorization.

---

<p align="center">
  <img src="https://raw.githubusercontent.com/TrentBest/FSM_API/master/Documentation/Branding/TheSingularityWorkshop.png" alt="The Singularity Workshop" width="112" /><br />
  <strong>The Singularity Workshop</strong><br />
  <em>If a picture is worth a thousand words, what is a living picture worth?</em><br />
  <a href="https://github.com/TrentBest">GitHub</a> · <a href="https://www.patreon.com/TheSingularityWorkshop">Support the Workshop</a>
</p>
