<!-- The Singularity Workshop animated moniker -->
<p align="center">
  <a href="https://github.com/TrentBest">
    <img src="https://raw.githubusercontent.com/TrentBest/TheSingularityWorkshop.Visualize/development/docs/assets/moniker.svg" alt="The Singularity Workshop — animated workshop moniker" width="720" />
  </a>
</p>

# SingularityBot

> **[ENTER THE OPERATIONS DECK →](experience/)** — take the command chair for a silent-first, five-beat tour of the bot's decision architecture, evidence boundaries, and source-backed capabilities. The battlefield projection and decision timeline are illustrative; no live SC2 session is connected.

**A living, evidence-driven StarCraft II decision-and-action runtime built on The Singularity Workshop.**

SingularityBot is not a fixed build-order script. It receives SC2 observations, normalizes the visible world, maintains persistent entity contexts, coordinates strategic intent, arbitrates competing work, updates unit behavior FSMs, validates actions against current facts, and submits commands through the SC2 protocol adapter.

The default match configuration is **Terran**, preserving the established Marine-oriented baseline. Explicit race and mode selections are bounded capabilities, not proof that every race has a complete, sustainable, ladder-ready composition. The runtime must use authoritative in-game race data and fail closed when a matching executable composition is unavailable. See [Race support and first-tier pressure](race-support.md) for the current capability matrix and acceptance gates.

> **Engineering rule:** describe what the source does, prove what tests exercise, identify what CI verifies, and reserve claims of successful play for observed matches and replays.

## See the machine at work

```mermaid
flowchart LR
    A[SC2 observation] --> B[Normalized world]
    B --> C[Persistent contexts]
    C --> D[Executive + advisors]
    D --> E[Intent review + arbitration]
    E --> F[Unit behavior FSMs]
    F --> G[Validated SC2 actions]
    G --> H[Next observation]
    H --> B
```

The loop above describes the runtime boundary. It is not a live telemetry display. The local Bot Studio snapshot and event journal provide a read-only inspection foundation; the optional bridge is loopback-only and is not a public browser endpoint.

**Want to make one?** [Open Forge](forge/) to edit a portable BotDefinition, inspect its JSON, run browser-side checks, and import or export the artifact. The trusted Runner and runtime remain authoritative for validation and execution. The Test Arena remains disabled until ServerSC2's hosted match, observer, media, completion and replay contracts are proven end to end.

**Want the cinematic visitor experience?** [Enter the Operations Deck](experience/) or review its [StoryBuilder experience brief](coordination/StoryBuilderExperienceBrief.md). The Pages workflow publishes qualifying documentation and experience changes pushed to `development`; the cockpit remains an illustrative, source-backed tour rather than a live match console.

**Want to watch it play?** The long-term Workshop experience is a hosted SC2 game view, followed by an evidence-backed match report and replay. That experience is not enabled yet: ServerSC2's independent observer topology, browser media delivery, remote input, authoritative completion and replay capture still require integration and live proof.

## Project state

| Area | Current understanding |
|---|---|
| Runtime foundation | Observation normalization, persistent entity contexts, intent buffering, action validation and SC2 protocol integration are implemented. |
| Terran opening | Worker allocation, construction scheduling, production gates and Marine rendezvous behavior have regression coverage. Full opening success is not yet established by a live match. |
| Strategy boundary | The default Runner selects a compiled BotDefinition and uses DefinitionBackedBotStrategy. TerranCommander now owns the live Economy/Intelligence/Scouting advisor roster; opening, macro, production and tactical policy remain shared. The separate AdaptiveMarineStrategy is not selected by the default Runner. |
| Civilization support | Terran remains the established runtime; Zerg and Protoss have bounded experimental openers but are not Random/Custom selection-eligible. |
| ServerSC2 | Runner primitives and a host evidence contract exist. Three-client live topology, authoritative completion, replay validation and production cleanup still need live proof. |
| Pages experience | Operations Cockpit source is built and validated by the Pages workflow; qualifying pushes to `development` automatically build and deploy the documentation site. Deployment success is tracked separately from live-match evidence. |
| Release readiness | Not ladder-ready. No release or deployment is implied by a green build. |

The [roadmap](roadmap.md) is the authoritative checklist. The [CiAi evidence guide](ciai-evidence.md) defines the evidence levels and acceptance boundaries. Both must be read before interpreting a status claim.

## Start here

- **Understand the system:** [Architecture](architecture.md) · [Behavior and FSM model](behavior-model.md) · [Race support and first-tier pressure](race-support.md) · [Terran FSM catalog](terran-fsm-catalog.md)
- **Run and inspect it:** [Windows development setup](windows-development-setup.md) · [Five one-click local match launchers](local-match-launchers.md) · [PowerShell local match, logging, and evidence sync](powershell-local-match-workflow.md) · [Local game sessions](local-game-sessions.md) · [Diagnostics and trace format](diagnostics.md)
- **Understand the bot's decisions:** [Opening economy and logistics](opening-economy-logistics.md) · [Production advisor and Marine Mode](production-advisor-and-marine-mode.md) · [Production plans and FSM execution](production-plans.md) · [Atomic actions and construction timing](atomic-actions-and-construction-timing.md) · [Orbital and MULE lifetime economics](mule-lifetime-economics.md) · [First Depot dispatch experiment protocol](experiments/first-depot-dispatch.md) · [Scouting jobs and proxy-denial doctrine](scouting-doctrine.md) · [Zerg map-wide scouting architecture](zerg-map-wide-scouting-architecture.md) · [Military organization and game phases](military-organization-and-game-phases.md) · [Engagement allocation](engagement-allocation.md) · [Movement doctrine](movement-doctrine.md)
- **Create a bot in Forge:** [Open the browser workbench](forge/) · [Three-tier command authority](command-authority-three-tier.md) · [BotDefinition v1](bot-definition-v1.md) · [Map and match serialization v1](serialization-contract-v1.md) · [Compiled strategy and visual authoring](composable-command-layers-and-visual-authoring.md) · [Command-layer setting schemas](command-layer-setting-schemas.md) · [CommandAi integration](commandai-integration-v1.md) · [GrammarAi optional authoring boundary](https://github.com/TrentBest/TheSingularityWorkshop.GrammarAi/blob/development/docs/INTEGRATION_SINGULARITYBOT.md)
- **Verify the boundaries:** [CiAi evidence](ciai-evidence.md) · [ServerSC2 runner contract](server-sc2-runner-contract-v1.md) · [ServerSC2 integration To Do](server-sc2-integration-todo.md) · [Roadmap and acceptance gates](roadmap.md)
- **Understand provenance:** [Lineage and licensing](lineage.md) · [Source migration audit](migration-audit.md)

## Architecture at a glance

| Layer | Responsibility |
|---|---|
| SC2 Runner / protocol adapter | Owns the SC2 connection, callbacks, frame lifecycle and protocol action submission. |
| SingularityBot runtime | Owns match state, decisions, intent arbitration and action translation. |
| FSM_API | Supplies reusable finite-state-machine and persistent-context mechanics. |
| FSM_COS | Composes startup dependencies and compiled runtime configuration; it is not a second live match loop. |
| CommandAi | Supplies the bot-owned command vocabulary and validation boundary. |
| ServerSC2 | Owns hosted process/session orchestration and host-authoritative match evidence. |
| CiAi | Observes CI evidence; it does not replace GitHub Actions or authorize releases. |

The live match loop remains singular. FSM_Execution is not inserted into unit-action execution. Renderer, Visualization and GUI are supporting authoring/inspection surfaces, not alternate strategy engines.

## Development and evidence policy

- Work on `development`; keep exactly `master` and `development` as the long-lived branches.
- Keep changes small, source-backed and regression-tested.
- Fail closed when observations, abilities, targets, prerequisites or action legality are uncertain.
- Never treat a unit-test pass, successful build, runner log or diagnostic marker as a match result.
- Require exact-head required-workflow evidence before calling a commit CI-verified.
- Require local match/replay evidence before calling behavior match-verified.
- Qualifying documentation and experience changes on `development` are published by the configured Pages workflow; preserve exact artifact provenance and verify the deployment run.
- Keep merge-to-master and NuGet release behind explicit owner authorization.

## Documentation map

The [documentation index](index.md) is also the site home. The [research archive](research/README.md) records evaluated directions and should be read as research, not as a description of shipped runtime behavior. The [Acolyte LE postmortem](match-postmortem-20261111.md) is a dated experiment record; newer evidence belongs in a new dated record rather than silently rewriting history.

---

<p align="center">
  <img src="https://raw.githubusercontent.com/TrentBest/FSM_API/master/Documentation/Branding/TheSingularityWorkshop.png" alt="The Singularity Workshop" width="112" /><br />
  <strong>The Singularity Workshop</strong><br />
  <em>If a picture is worth a thousand words, what is a living picture worth?</em><br />
  <a href="https://github.com/TrentBest">GitHub</a> · <a href="https://www.patreon.com/TheSingularityWorkshop">Support the Workshop</a>
</p>
