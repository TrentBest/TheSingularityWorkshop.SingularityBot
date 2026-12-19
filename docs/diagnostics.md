# Development Diagnostics

Local development matches capture diagnostics by default. The intent is to preserve a causal timeline while the strategy is still changing; do not optimize away observability before we can explain both wins and losses.

For the normal Windows workflow, double-click a match launcher to run locally, then double-click `launchers/Sync-SingularityBot-Results.cmd` to package, redact, commit, and push one selected run's evidence. See [Local match launchers](local-match-launchers.md) for the complete two-command handoff. The match launcher never performs Git operations; the sync launcher never changes sibling repositories or commits unrelated source changes. This is a local development procedure, not a ladder or hosted deployment.

The manual [PowerShell local match and evidence workflow](powershell-local-match-workflow.md) remains available for deliberate source updates and manual evidence inspection. It is not required for the normal double-click path.
## Output

Files are written beneath `Sc2Diagnostics.OutputDirectory`. Set `SINGULARITYBOT_DIAGNOSTICS_DIR` or pass `--diagnostics-dir=<path>` to select an explicit writable directory. If neither is set, the bot walks upward from the current working directory and executable directory to find the SingularityBot repository root (preferentially by its solution/project markers, then by its `.git` entry) and writes to that checkout's `data/diagnostics/` directory. If no checkout is found, output-directory resolution fails with an explicit error; it does not silently choose an unrelated directory. At startup, the session log prints both the absolute session-log filename and `[Diagnostics] Structured capture directory: <absolute-path>`. Use that printed path as the authoritative location, especially when launching from Visual Studio or another working directory.

For the standard checkout layout, the default path is `<SingularityBot checkout>\\data\\diagnostics`. From the repository root, inspect the newest files with:

```powershell
Get-ChildItem .\\data\\diagnostics -Force -File |
    Sort-Object LastWriteTime -Descending |
    Select-Object LastWriteTime, Length, Name
```

The timestamped `singularitybot-session-*.log` mirrors LocalHost stdout/stderr. It is useful for recovering the exact diagnostics path and any writer errors. Match traces are timestamped and written into the diagnostics directory.

- `on-start-*.json` preserves the protocol inputs supplied at match start: game info, game data, ping response, and initial observation.
- `terrain-calibration-*` preserves raw terrain-height data and a separate candidate conversion for analysis.
- `opening-trace-*.csv` preserves timestamped per-match traces; `opening-trace-latest.csv` is overwritten alongside them as a convenience snapshot. Both contain the same per-frame rows and named events. The match launcher writes each run into an isolated directory under `%LOCALAPPDATA%\\SingularityBot\\Runs\\<run-id>`. The separate results-sync command copies the selected run—including its own latest snapshot—into `data/diagnostics/launcher-runs/<run-id>`, redacts known machine-specific paths in text files, and commits/pushes only that run directory. The root latest snapshots are not overwritten. The first Depot SCV trigger is measured with a monotonic wall-clock timer from the first match observation; SC2 game-loop counts are diagnostic only for this trigger.
- `sc2-events-*.bin` is the compact, append-only event timeline written through `FSM_Serialization`.
- Existing passive-baseline output remains separate.

## Binary timeline format

The file begins with an eight-byte header: ASCII `SC2T`, little-endian UInt16 format version (`1`), and two reserved zero bytes. It is followed by sequential records. Each record contains, in order, UInt64 sequence, Int64 UTC ticks, UInt32 SC2 game loop, UInt16 event type, UInt64 entity tag, Int64 value A, Int64 value B, UInt32 UTF-8 detail length, and the UTF-8 detail bytes. All numeric fields are little-endian. Detail payloads are capped at 1 MiB. Readers must reject unknown versions, truncated fields, oversized detail lengths, and invalid UTF-8.

Current event types:

| ID | Event | Meaning |
|---:|---|---|
| 1 | Frame summary | Minerals, used/cap supply, visible unit count and submitted action count |
| 2 | Build-job snapshot | Job ID, buildable kind, lifecycle status, worker/producer/result identity, progress and failure reason |
| 3 | Marine decision | Marine identity, selected target, and tactical decision |
| 4 | Submitted action | Ability, unit identity/count, target identity or position |
| 5 | Action result | Action index, ability and SC2 response result |
| 6 | Unit snapshot | Visible unit type, alliance, position, health, build progress, energy, cooldown, flight state and current orders; sampled every 8 game loops |
| 7 | Economy snapshot | Minerals, vespene, supply, worker/Marine/base/Orbital/refinery/Engineering Bay/Barracks/Depot counts and active build-job count |
| 8 | Controller decision / external event | Race-neutral named event. The detail string begins with `event=<name>` and carries event-specific key/value details. `MatchEnded` records the normal bot end callback; `HostFailure` records an exception escaping the protected SC2 host loop, including exception type and message. Blank event names are rejected. |
| 9 | Race snapshot | Authoritative race value in `ValueA`, proposed action count in `ValueB`, and a self-unit/structure census in details. The Zerg census includes Drones, Overlords and transport Overlords, Overseers, Queens, Larva/Eggs, Zerglings and other combat units, Hatchery/Lair/Hive, Spawning Pools, tech structures, Nydus structures, static defense, and creep tumors. Protoss and Terran census fields remain present. Also records mode and controller state. |

The Marine rally controller also writes a `MarineScout` CSV event with `status=SpawnUnresolved` when the enemy start is not yet resolved. Rally and patrol actions are deferred safely in that state; a later `SpawnResolved` status records when map-side geometry becomes available.

Event types 8 and 9 extend the version-1 record vocabulary without changing the record layout. Event 8 provides a common envelope for decisions and external results that should not be encoded as Terran-only events. Event 9 samples the active race, mode and controller state alongside the visible own-unit/structure census, making non-Terran runtime behavior diagnosable. The census counts only live, visible units whose alliance is Self; it is not a full hidden-state or opponent census. Event 7 now includes race-neutral worker/resource/supply fields plus Terran tech/defense and Zerg economy/tech/defense counts, including Queen, Overlord transport, Overseer, Nydus, and creep-tumor counts. Event 6 continues to sample visible unit energy, position, health, build progress, and current ability-ID orders every 8 game loops, supporting analysis of Queen energy, Inject/Creep Tumor activity, and Overseer ability usage. Readers should preserve unknown event IDs rather than interpreting them as one of the earlier event types.

The opening CSV's `QueryFallback` event records bot-local query resolution when the immutable ladder adapter does not expose query callbacks. Placement responses are derived conservatively from SC2's `StartRaw.PlacementGrid`, ability footprint metadata and visible-unit occupancy; unknown pathing distances remain zero so worker assignment falls back to geometric estimates. The optional `UseHostQueryTransport` switch is reserved for a companion-patched local host; it defaults off for ladder compatibility. The bot also correlates `ResponseObservation.ActionErrors` against the prior frame's submitted commands, dispatches matching failures to their controller routes, and records them as `ActionError` CSV events plus binary action-result records with index `-1`; this preserves rejection handling when the immutable adapter does not call `Bot.OnActionResult`.

When diagnostics capture is enabled, Protoss and other fail-closed race modes still emit frame, economy, race-census, unit-snapshot and explicit `GameplayFailClosed` events. The Terran-only opening CSV is created only for Terran matches.

The binary timeline is diagnostic evidence, not a save-game or deterministic replay format. It does not claim to capture every hidden game state or guarantee that a match can be resumed. The CSV remains available for quick inspection and now tracks minerals, vespene, supply, worker and Marine counts, town halls, Orbitals, refineries, Engineering Bays, Barracks, Depots, visible enemy composition, active build jobs, opening-builder state, and the preserved expansion Command Center coordinates/lifecycle. Binary unit snapshots are sampled every 8 game loops and include current orders, positions, health, energy, cooldowns and construction progress. These observations are intended to support economy throughput and production-idle analysis, not just debugging.

## Dependency development

The build workflow checks out `TrentBest/TheSingularityWorkshop.FSM_Serialization` from its `development` branch into `dependencies/FSM_Serialization` and builds the project source directly. For a local source build, place a checkout of that repository at the same relative path. If it is absent, the project file falls back to the published 1.0.0 package so a normal standalone clone remains buildable.

No NuGet publication or ladder release is part of this integration. The serialization package and bot can continue evolving on their development branches until release approval.

## Disable or enable capture

Local runs capture diagnostics by default. Pass `--no-diagnostics` to opt out for a specific local run.

Ladder runs do not capture local files by default. Pass `--diagnostics` to explicitly opt in for a ladder run. The ladder host must permit writes to the configured diagnostics directory, and the files must be collected from that host before it is recycled. Set `SINGULARITYBOT_DIAGNOSTICS_DIR` to a known writable/persistent location when the host supports one. The bot prints the resolved path and any writer failure to its console output. An explicit opt-in does not guarantee that the ladder environment preserves files.

The opening trace now includes independent state for the first Supply Depot, first Barracks, second Barracks, follow-up Supply Depot, and expansion Command Center controllers. It records the assigned/recycled SCV tags, placement coordinates, construction gates, and completion flags so worker reuse and overlapping construction can be measured directly.

## Worker and opening experiment measurements

The active-run worker CSV records one row per visible SCV per observation frame: game loop, worker tag and position, resource-cargo state, first observed order ability, target unit tag and position, distance to that target, and the observed town-hall position. The worker-route CSV records one row per visible SCV per observation frame and now includes `phaseReason`, `hasResourceAssignment`, `isReserved`, and `observedOrderCount` alongside the route phase and phase age. These fields distinguish a worker deliberately reserved for construction from one with no resource assignment, a missing behavior context, a cargo return, or an order that does not target its assigned mineral. `phaseReason` describes the recorder's deterministic interpretation of the current observation; it is not an inferred intent or an idle-worker verdict. `Assigned` or `Unassigned` alone must never trigger a worker command. The active-run economy CSV and opening trace preserve the mineral bank, supply, SCV/Marine/structure counts and construction milestones. The binary economy timeline records resource/supply snapshots each frame; binary unit snapshots are sampled every 8 game loops and include unit type, position, orders, cargo, energy and build progress. This supports sub-second structure, Orbital and MULE appearance timing, worker-cycle reconstruction, and resource-bank comparisons.

The opening CSV also writes structured comment events for worker assignment lifecycle:
- `WorkerAssignment`: worker tag, mineral tag, town-hall tag, assignment generation and supplemental-worker status.
- `WorkerAssignmentReleased`: worker tag, prior generation and whether release was caused by reservation, death or another assignment removal/replacement.

Use assignment generations to count reassignment churn rather than guessing from movement alone. Worker phase durations (idle, travel to mineral, gathering, return with cargo, construction/reservation) are reconstructed from successive worker rows, observed order targets, cargo and assignment events. Treat those as derived measurements with an explicit classifier/version. The mineral bank is authoritative for the player's available resources, but it is not by itself exact worker-delivered income: spending, MULE income and other sources must be accounted for separately. Do not report inferred per-worker mineral delivery as exact telemetry.
