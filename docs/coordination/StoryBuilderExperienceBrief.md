# StoryBuilder experience brief — SingularityBot Operations Cockpit

**Status:** candidate experience brief; source implementation and local operator workflow are advancing, with controlled live-match rerun pending  
**Owner:** SingularityBot owns strategy/runtime truth and this repository's scene implementation  
**Narrative coordination:** [StoryBuilder issue #21](https://github.com/TrentBest/StoryBuilder/issues/21)  
**Shared experience contract:** [Cinematic Pages Experience Contract](https://github.com/TrentBest/StoryBuilder/blob/development/docs/CINEMATIC_PAGES_EXPERIENCE_CONTRACT.md)  
**Related runtime boundary:** [ServerSC2 integration checklist](../server-sc2-integration-todo.md)

## One-sentence role in the Workshop

SingularityBot is the adaptive StarCraft II competitor: it turns authoritative match observations into strategic decisions, coordinated unit behavior, and evidence-gated action requests; it does not own match hosting or process supervision.

## Destination identity

- **Proposed destination:** SingularityBot Operations Cockpit
- **Place:** Match Strategy Operations Deck
- **StoryBuilder destination ID:** `singularitybot.operations-cockpit` — registered on StoryBuilder `development` in [the destination register](https://github.com/TrentBest/StoryBuilder/blob/development/site/destinations.json)
- **Primary interaction mode:** domain-specific cockpit / instrument panel, with an inspectable map-and-match decision timeline
- **Canonical public route:** `null` — no deployment or public-route observation is claimed
- **Source revision represented:** stamped per artifact by the Pages build; use the immutable SHA in that artifact's provenance rather than a mutable branch name
- **Readiness:** candidate Operations Cockpit source is implemented. Build #2853 passed on exact source revision `0fc8a3c78b5dc4bf6a9734d4703594da0173aa28` with 813 tests and 71 HTML pages stamped; Sith Policy #3195 and Studio Windows Build #567 passed. The Studio workflow parsed the final PowerShell runner and checked all five wrapper modes. The cockpit source links pin the runner to `eb9bc956` and the page to its immutable source commit. An operator-supplied local match reached game loop 2815 and produced a Marine, then failed because rally logic dereferenced unresolved enemy-start geometry; the fail-closed guard now emits `MarineScout` status `SpawnUnresolved`, with regression coverage. A controlled rerun is pending.

The cockpit is a better fit than forcing a generic FPS or RPG controller onto a competitive agent runtime. Visitors should be able to inspect the decision system as an instrument: select an observation frame, follow the executive control cycle, inspect proposed jobs and reservations, and see why an action is accepted, rejected, or held pending authoritative evidence.

## Pages artifact and shared visual contract

The repository-owned destination is `docs/experience/` and is staged at `/experience/`. It implements the five-beat silent-first opening, skip/replay/pause/manual-step controls, an illustrative battlefield projection, an inspectable decision timeline, and a source-backed evidence ledger. The build stamps the exact source revision into the declaration and page metadata, then rewrites evidence links to that immutable revision.

The shared StoryBuilder JAZZ HANDS signature is injected into every generated HTML page, links back to StoryBuilder, and disables decorative motion under `prefers-reduced-motion`. The main Build workflow assembles and validates the Jekyll artifact without deployment. The Pages workflow also runs on qualifying pushes to `development`, then delegates deployment to the pinned CiAi reusable workflow; manual dispatch remains available. A successful artifact build is not itself proof that the deployment completed or that the cockpit is connected to a live SC2 match.

## Implementation truth for the experience

The default Runner currently selects a compiled `BotDefinition` and the bot wraps it in `DefinitionBackedBotStrategy`. The separate `AdaptiveMarineStrategy` class is not selected by the default Runner. The live `ICompiledBotStrategy` surface is narrow (initial goal plan, goal-policy application, and Marine advance decision); it does not yet own the full race personality, opening, macro, or tactical policy. The Operations Cockpit must present this as an active extraction boundary, not as a completed plug-in strategy architecture.

The executive cycle is enforced in the live observation path. `SingularityTerran` now composes a concrete `TerranCommander`, and the live bot reads its Economy, Intelligence and Scouting specialists through that owner. The Commander also applies match-phase scheduling to its advisor roster. This is the first executable race-specific owner, but it does not yet own the opening, macro, production or tactical controller surface. The production coordinator's reservation and reconciliation behavior is independently implemented and tested, but it is not the live action submission path. These distinctions should be visible in the visitor's evidence ledger.

## Local operator workflow and current runtime evidence

The Windows operator path now has five double-click launchers: an assistant baseline, explicit Terran, Zerg, Protoss, and Random. A shared PowerShell runner fast-forwards the SingularityBot checkout and any present, clean, correctly identified Workshop source dependencies on development; runs Release tests and builds the .NET 10 LocalHost; launches the selected local race mode; isolates the match diagnostics; redacts machine-specific paths; and commits/pushes only that run's evidence. It never stages the historical diagnostics tree, changes branches, or touches master. Random uses the trusted race-selection acceptance gate; at this checkpoint only Terran is eligible, while Zerg and Protoss remain explicit experimental openers.

The latest operator-supplied AcolyteLE capture is useful but incomplete live evidence: the match reached game loop 2815, a Marine was produced, and its combat FSMs initialized. The host then failed in Sc2MarineRallyController.TryCreateActions because the map factory had correctly left the enemy start unresolved while multiple start candidates remained, but rally logic dereferenced the optional map side. Commit 054173c adds a fail-closed guard and regression coverage. Build #2827 passed with 812 tests and zero failures. The next gate is a controlled local rerun using the Assistant baseline launcher; the expected diagnostic is an explicit `MarineScout` `SpawnUnresolved` event instead of a host crash. No terminal result, win, replay agreement, or ladder readiness is claimed from the earlier capture.

## Visitor opening — five beats

Target a concise 20–45 second silent-first arrival, with immediate Skip / Explore now and Replay controls.

1. **Arrival — The Match Signal.** A map view resolves from fog into the bot's observed battlefield. The visitor is told that the display is an authored/replay fixture unless it is explicitly connected to a verified live match.
2. **Purpose — Command the decision, not the protocol.** Introduce SingularityBot as the participant that owns strategy and runtime decisions, while ServerSC2 owns SC2-specific hosting and match evidence.
3. **Composition — The chain of command.** Reveal the ordered cycle: Chief reaction → Terran Commander-owned Economy/Intelligence/Scouting advisors → Chief review/arbitration → per-unit FSM behavior → the single validated action pipeline. Visually distinguish the implemented advisor ownership from the opening, macro, production and tactical policies that remain in shared controllers.
4. **Proof — Intent under evidence.** Inspect a source-backed production/action example: desired demand becomes a plan intent, the selected race profile resolves against authoritative game data, producer/resource reservations are acquired, and unresolved outcomes remain reserved until rejection or observation. Label the current production coordinator as isolated/preparation-only; it is not connected to live `OnFrame` submission or per-action result routing.
5. **Handoff — Take the operations chair.** Let the visitor inspect the Forge authoring workbench, a deterministic match snapshot, the decision timeline, and the evidence ledger. Provide direct paths to architecture, race support, production plans, and the ServerSC2 handoff.

## What the visitor can actually inspect

- The executive control ordering and ownership boundaries in [Architecture](../architecture.md).
- Current race capability boundaries in [Race support](../race-support.md): Terran Marine is the established regression baseline; Zerg and Protoss openers are experimental and incomplete.
- Production plan lifecycle, demand projection, action coordination, per-action reservations, and the explicit live-host integration gap in [Production plans](../production-plans.md).
- Portable bot authoring and map/match preview in [Forge](../forge/).
- The source and CI evidence for the exact revision represented by this brief.

## Domain and ecosystem ownership

| Concern | Authority |
|---|---|
| Strategy, race/mode selection, executive decisions, unit behavior, intent arbitration, bot runtime | SingularityBot |
| SC2 connection, match process hosting/supervision, participant/observer lifecycle, authoritative match and replay evidence | ServerSC2 |
| Persistent contexts and hierarchical FSM mechanics | FSM_API |
| Ordered host workflows; not per-frame unit execution | FSM_Execution |
| Shared capability composition | FSM_COS |
| Spatial mathematics and path reasoning | Physics |
| Authoring/inspection presentation | GUI, Renderer, Visualize |
| Match-scoped in-process unit working memory | DataWarehouse (`UnitObservationMemoryStore`) |
| Compact binary SC2 diagnostic event records | FSM_Serialization; `Sc2BinaryEventRecord` owns its format |
| Versioned Forge map and match interchange | SingularityBot-owned deterministic JSON v1 codec |
| Authoritative match/replay lifecycle and durable evidence | ServerSC2; Forge's versioned JSON documents are read-only projections |
| Build/test/policy evidence and governed deployment | CiAi and repository workflows |
| Shared narrative, visitor continuity, destination registry | StoryBuilder |

A cross-link, map fixture, static cockpit, or common visual does not establish a runtime dependency or live integration.

## Evidence and claim classification

| Claim | Classification | Boundary |
|---|---|---|
| Executive control cycle is implemented in the runtime | Implemented | See architecture and exact source revision |
| Terran Marine baseline has extensive regression coverage | Implemented / previously verified | Does not prove a complete live opening |
| Zergling and Protoss first-tier openers exist | Implemented, experimental | Not complete race compositions or Random parity |
| Production coordinator reserves producers and per-action resource shares | Implemented, isolated | Does not submit host actions or integrate with live callbacks |
| Forge browser preview and static match fixtures | Implemented, illustrative | Not a live SC2 session |
| Operations Cockpit destination and five-beat opening | Implemented; exact-head artifact validated | Illustrative battlefield/timeline; not a live SC2 session |
| Jazz Hands stamping and per-page provenance validator | Implemented and exact-head validated | Build-only validation does not deploy Pages |
| Exact-head build, Pages artifact validation, Windows Studio build and Sith Policy | Verified | [Build #2853](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/actions/runs/49015082393) passed on exact Pages/build source `0fc8a3c78b5dc4bf6a9734d4703594da0173aa28`, including 813 tests and 71 stamped HTML pages; Sith Policy #3195 and [Studio Windows Build #567](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/actions/runs/49013715811) passed on their respective validated checkpoints |
| Complete opening, terminal result, replay agreement, ladder readiness | Planned / unverified | Requires controlled live SC2 evidence |
| Public Pages deployment and route | Not deployed / unverified | Workflow is manual-only; no deployment is authorized here |

## Accessibility and trust

- Skip / Explore now is immediately available; Replay remains available after entry.
- Respect reduced motion; provide a static/instant-entry path.
- No audible autoplay; any future audio is optional, user-initiated, attributed, and rights-declared.
- Keep controls keyboard reachable and provide a visible pause/return path.
- Mark fixture, conceptual, source-derived, CI-verified, and live-observed content distinctly.
- Never present a successful build as a deployed page, a synthetic snapshot as a live match, or a submitted intent as an accepted SC2 action.

## Next handoff

StoryBuilder owns the shared destination register, narrative continuity, and return-to-Archive semantics. SingularityBot owns this cockpit, its technical claims, its scene assets, and its exact evidence. The cockpit remains a build-only, source-stamped candidate; the Pages publication workflow is manual-only and no deployment or public route is claimed. The next gameplay gate is still a controlled local rerun followed by a pushed, redacted evidence commit. The latest build-only artifact validation does not substitute for that live SC2 observation. No merge, release, package publication, Pages deployment, branch deletion, or `master` update is part of this brief.
