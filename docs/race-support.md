# Race support status

> **Current status (2026-12-28): Queen mode has been removed from the executable runtime.** There is no `zerg.queen.v1` mode, compiled Queen definition, Queen opener registration, or Queen-specific production/Inject/tumor controller in the supported launch path. The only selectable Zerg opener is `zerg.zergling.v1`, which is a bounded first-Zergling-pair experiment—not complete Zerg race support. Historical entries below record prior experiments and failures; they are not current capability claims. Mimic is worker-assignment/gas-saturation assistance only; the human owns construction and production.

## Identity: Terran by default, with explicit race selection

SingularityBot is one reusable, race-configurable StarCraft II participant. The default Runner request is Terran to preserve a deterministic, established Marine baseline. The runtime still resolves authoritative in-game `RaceActual` against a trusted race/mode catalogue; a requested race is never treated as proof of the race actually assigned by the match. Authored Random selection is restricted to races that have passed the stronger race-selection acceptance gate. Explicit race/mode selection can expose bounded experimental openers without claiming full race support.

Race configuration is a property of the bot/match composition. It must select the race-specific economy, worker construction rules, production profile, unit capabilities, and strategy mode. The shared decision system—observation reconciliation, persistent contexts, scouting, threat assessment, task arbitration, spatial reasoning, and evidence-gated action submission—is intended to be reused wherever the domain contracts genuinely match. The current default Terran definition is not a universal definition that can be run unchanged under any Random result.

**Important capability distinction (current source state):**

| Race / mode | Current status | What this means |
|---|---|---|
| Terran / Marine Mode | Implemented baseline; regression-tested | The existing worker/economy, construction, Marine production, scouting, and tactical foundations are Terran-specific. A live match/replay is still required to prove the complete opening. |
| Zerg / Queen progression | Removed from runtime; not selectable | Historical Queen-mode experiments are retained below as history only. The current Zerg runtime exposes only the bounded Zergling opener. |
| Protoss / first Zealot | Experimental selectable path | The bounded Pylon/Gateway/first-Zealot opener can issue race-specific actions; a sustainable economy, follow-on production, scouting and combat composition remain incomplete. |
| Other registered modes | Selection metadata only unless explicitly marked executable | A name in the catalogue is not proof of a working strategy. |

## 2026-12-24 Queen launcher failure and correction

The failed run `20261224T222712990Z-zerg` requested `zerg.queen.v1` and stopped at launch with an exception listing only the older Terran, Zergling, and Protoss modes. Its captured project graph showed the operator checkout at `e542b31c` with a dirty worktree; both `BotMatchConfiguration.cs` and `BotDefinitionCatalog.cs` were staged modifications. The committed development versions of those files register `zerg.queen.v1`. The launcher builds the local working tree, so the failure was a committed-source/local-staged-source mismatch—not evidence that the committed Queen mode was absent. The exact staged patch was not present in that run package, so the precise stale line is not asserted.

The Zerg double-click launchers now use `Run-QueenFromCleanDevelopment.ps1`. It clones only the remote `development` branch into a temporary sibling checkout, runs the standard tested launcher there, and removes the temporary checkout afterward. It does not reset, stash, overwrite, or commit the operator's existing worktree. The result-sync script has also been rebuilt with complete RunId validation and now captures any local mode-selection source diff in future diagnostic packages.

**Acceptance remains open:** this corrects the source-selection path; it does not prove that a Queen match has started or that Queens have been produced. The next controlled run must show `zerg.queen.v1`, `RaceActual=Zerg`, the Spawning Pool lifecycle, and observed Queen production in its action/economy evidence.

## Shared opening worker allocation

The opening mineral-line allocator is race-neutral. It recognizes SCVs, Probes, and Drones, and pairs starting workers to mineral slots with a deterministic global minimum-cost assignment. When SC2 pathing results are available, those measured routes are used instead of treating every worker's first default gather order as authoritative. The allocator first covers distinct mineral patches, then fills the second saturation slots; the shared action translator emits the corresponding gather commands for all three worker types.

Terran's normal gameplay path continues to use its worker FSMs and assignment lifecycle. Experimental Zerg and Protoss opener paths must not return before worker economy dispatch: they invoke the same assignment planner and translate approved mineral intents before returning their race-specific production/construction actions. Worker reservation and construction ownership remain separate from mineral allocation, so an opener must not steal a worker already committed to a race-specific task.

Regression coverage now exercises the same 12-worker first-frame distribution and gather-command emission for SCV/Command Center, Probe/Nexus, and Drone/Hatchery combinations. This is code/test coverage, not yet a claim of three-race live-match parity. A new controlled Zerg trainer run is still required to confirm that the Drones visibly spread immediately and that the action timeline records the expected mineral targets.

The default Terran request must not silently fall through to another race's strategy if SC2 reports a different `RaceActual`. The current default BotDefinition is Terran Marine; selecting a different race requires a matching definition/mode and an executable opener. Random definitions intersect their declared allow-list with `RaceSelectionEligibleRaces`, not the broader experimental-opener catalogue. Match startup must resolve actual race and a compatible executable composition; if none exists, it must fail closed without issuing cross-race commands. Forge v1 currently keeps its visual race selector disabled and Terran-only, even though the runtime schema/catalogue contain additional race identities. Until that authoring path and the chosen race's end-to-end behavior are verified, do not describe Random as three-race gameplay parity.

## Deterministic local baseline run

The runner now accepts an explicit Terran baseline mode so the first controlled match does not depend on SC2's Random race assignment:

```powershell
dotnet run --project src/SingularityBot -- --mode=terran.marine.v1
```

This requests Terran and uses the existing Adaptive Marine strategy on the configured local map/opponent settings. Omitting `--mode` intentionally retains the default Terran request; if authoritative match data reports a non-Terran actual race, the Terran composition must fail closed. The bounded Zergling opener remains selectable with --mode=zerg.zergling.v1; the progression path is --mode=zerg.queen.v1; it has a dedicated compiled definition and runner configuration, reuses the Spawning Pool/Zergling foundation, and follows one Queen at the main, three total after the natural, and four after Lair before its later tech/creep stages. Neither mode represents full Zerg support.

## First controlled Zerg run

Use the dedicated Windows launcher from the SingularityBot checkout:

```powershell
.\launchers\Run-SingularityBot-Zerg.cmd
```

The launcher now creates a temporary, clean clone of `origin/development` beside the operator checkout, then runs `tools/Run-LocalMatch.ps1 -Mode Zerg` from that clean source tree. This avoids compiling stale staged source while preserving the operator's existing staged, unstaged, and untracked work. The standard launcher checks the source dependency graph, restores and tests the .NET 10 LocalHost, then passes `--race=Zerg --mode=zerg.queen.v1`. Confirm the startup log reports the Queen definition/mode and authoritative `RaceActual=Zerg`; if either is missing or mismatched, treat the run as invalid and rely on the fail-closed behavior. The runner configuration and compiled definition are now registered, but a local run is still required to prove the launch reaches SC2. Let the local match run long enough to observe the Pool/Drone lifecycle and first Zergling pair, then close SC2 normally. The launcher captures a run-scoped diagnostic package and attempts to sync only that run to `development`; it does not make a successful process exit equivalent to a win.

If the existing local checkout is dirty and the Workshop updater deliberately preserves it, the updated launcher may not yet be present in that checkout. From a PowerShell window opened at the local SingularityBot repository root, the clean launcher can be fetched and run without changing the worktree:

```powershell
$repoRoot = (Get-Location).Path
$launcherScript = Join-Path $env:TEMP 'Run-QueenFromCleanDevelopment.ps1'
Invoke-WebRequest 'https://raw.githubusercontent.com/TrentBest/TheSingularityWorkshop.SingularityBot/development/tools/Run-QueenFromCleanDevelopment.ps1' -OutFile $launcherScript
& powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File $launcherScript -OperatorRoot $repoRoot
```

The first run is a baseline, not a claim of sustainable Zerg play. Inspect the race/economy snapshots and action timeline for Drone count, minerals/gas, supply, Pool placement and completion, construction Drone consumption/replacement, Larva/Egg orders, completed Zerglings, action results, and movement/scouting. The previously synced `assistant` run is Terran (SCV counts) and must not be used as Zerg evidence. Do not tune the opener until a correctly classified Zerg capture exists.

## Zerg Queen and creep defensive network (planned behavior)

Queens are intended to become the Zerg base's mobile defensive backbone, while creep tumors form an expanding early-warning and reinforcement network. This is the target doctrine, not a claim that the current one-Queen opener already performs these tasks.

### Implemented Queen production slice

The Queen opener now uses an expansion-first target: **one Queen at the main, three total after the natural, and four after the first Lair**. The target is recalculated from each normalized observation. Production remains one submitted order at a time through the shared race production translator and progress reconciler; resource, supply, prerequisite, producer-readiness, and action-result safeguards remain in force. The submission latch is released only by newly observed Queen output or an observed in-progress Queen order. This is an opening milestone, not the final dynamic frontier/threat-based target.

This slice does **not** yet implement Inject, tumor placement, creep-grid/creep-vision reasoning, Queen movement, mineral-line threat response, or multi-Queen combat coordination. Those remain separate acceptance gates below. No controlled-match success is claimed.

### Queen task priorities

1. **Protect workers first.** Detect fresh enemy contacts and credible incoming threats near each mineral line. Assign the nearest safe Queen group to the threatened base, move Queens onto defensible positions around the workers, and use their range/anti-air capability to deter or engage attackers. Do not pull every Queen away from another threatened base or abandon all town halls at once.
2. **Reinforce as a group.** Queens stationed elsewhere should respond to the same threat event, choose a path that respects creep, terrain, and current enemy contacts, and converge on the threatened mineral line. Preserve a local screen while reinforcements travel; avoid sending Queens one by one into a superior enemy force.
3. **Extend creep deliberately.** When a Queen has sufficient energy and a safe legal placement is observed, deploy a tumor toward an uncovered, strategically useful frontier. Prefer connected tumor chains that extend vision along likely attack routes and between bases. Never assume a tumor exists because a cast was accepted: reconcile the observed tumor and its creep/vision footprint before selecting the next placement.
4. **Use creep as warning, not omniscience.** Visible enemy contacts on creep and at tumor vision edges should raise a timely alert. Remembered contacts remain stale evidence, not live positions. A missing contact is not proof that a route is safe.
5. **Arbitrate energy and duties.** Inject, tumor deployment, transfusion, and defense compete for Queen energy and availability. A Queen assigned to a live defense response must not be simultaneously dispatched for a low-priority tumor. A Queen with an urgent safe tumor opportunity must still yield to a mineral-line emergency. Add more Queens as the number of bases, desired creep frontiers, and defensive coverage demand; do not cap the doctrine at one Queen.

### Acceptance gates before calling this operational

- Resolve tumor abilities and legal targets from the match's authoritative ResponseData; fail closed on missing or ambiguous ability facts.
- Use current creep/visibility/pathing evidence to choose legal tumor placements and avoid blind casts or duplicate retries.
- Confirm each placement from observed tumor state before extending that chain.
- Classify threats by freshness, distance to workers/town halls, air/ground capability, and friendly Queen response capacity.
- Keep a minimum home defense while selecting and routing reinforcements; regroup before engaging when isolated Queens would be outnumbered.
- Record Queen assignments, energy before/after, cast result, observed tumor, threat contact, route, arrival, engagement, and retreat in diagnostics.
- Add deterministic tests for threat-to-mineral-line assignment, multi-Queen reinforcement, task/energy arbitration, legal placement rejection, and observation-confirmed tumor chains; then demonstrate the loop in a controlled Zerg match/replay.

The shared spatial intelligence and action-validation path should supply the facts and safeguards. Zerg owns the Queen/creep policy and priorities; this must not become a parallel scheduler or bypass the authoritative SC2 action pipeline.
## Strategic objective: fast first-tier pressure, intelligently

The first shared strategic objective is to establish the fastest sustainable first-tier combat force that the selected race can support, then project pressure toward the opponent without blind movement.

This is not a fixed build order shared across races. Each race has different workers, supply mechanics, producers, construction semantics, unit costs, prerequisites, and production cadence. The race profile supplies those facts; the shared planner reasons over them.

The intended decision loop is:

1. **Establish economy and production.** Keep worker production and resource collection healthy while opening the earliest legal first-tier production path. Avoid starving the economy or blocking supply.
2. **Maximize useful throughput.** Produce the strongest feasible first-tier force from current resources, production capacity, prerequisites, and map timing. Do not queue units that cannot complete or spend resources reserved for essential infrastructure.
3. **Scout before committing.** Assign low-cost/appropriate units to observe enemy approaches, likely proxy locations, expansions, and the opponent's exposed or defended routes. Preserve a safe route and report contacts with last-seen time and confidence.
4. **Classify the contact.** Distinguish visible enemies, remembered contacts, inferred threats, and unknown territory. Never treat stale sightings as current positions.
5. **Choose a capability-aware route and objective.** Consider unit speed, range, attack/armor attributes, air/ground capability, detection, transport needs, terrain, pathability, chokepoints, and enemy threat coverage. Fast units may screen or flank; fragile or short-ranged units should not be sent through a route that their capabilities cannot survive.
6. **Commit only when evidence supports it.** Attack, contain, harass, defend, or continue scouting based on observed force balance and objective value. Revalidate target visibility, range, legal ability, and friendly force state before every action.
7. **Reassess continuously.** Update the plan as new scouting information arrives, units are produced or lost, resources change, or an enemy response invalidates the route.

The goal is **rapid, informed pressure**, not maximum unit count at any cost. A force that arrives piecemeal into a prepared defense is not a successful rush.

## Newly wired opening-pressure behavior

The current Terran Marine path now connects the reserved Intelligence scout to the terrain-aware ramp-scout controller instead of sending a second, competing movement command through the generic Scout executor. With valid terrain and pathing layers, the first Marine approaches a connected low-ground observation point at the enemy ramp and reports ramp visibility and enemy town-hall visibility. Nearby threats can trigger a retreat to a connected friendly waypoint. When the required terrain evidence is unavailable, the controller retains its conservative fallback behavior; it does not invent a ramp location.

The combat group now ranks an observed enemy worker constructing an unfinished production structure above other visible targets. Builder identification requires an observed order whose ability is marked as a building ability in the match's authoritative SC2 game data, plus proximity to the unfinished structure. If no such builder is observed, a visible Probe is prioritized; otherwise the existing weapon, threat, range, and kill-time ranking remains in effect. The dedicated scout remains excluded from combat targeting.

This is a **Terran Marine implementation slice**, not three-race parity. Zerg's executable Queen progression extends beyond the first Zergling pair, but remains experimental and has not yet been demonstrated in a controlled live match. Protoss has a separate bounded executable opener (Pylon → Gateway → powered Gateway → first Zealot), but it does not yet provide a sustainable economy or follow-on composition. Neither experimental opener is eligible for Random selection; both require explicit race/mode selection. The target rules are regression-tested, but no controlled SC2 match or replay has yet verified either experimental opener in live gameplay.

Exact development evidence for this slice:
- [Build #1864 — all build and test steps passed](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/actions/runs/45009704034)
- [Sith Policy #2125 — passed](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/actions/runs/45009704037)
- Candidate SHA: `8151eec24db4dbc2f030df3ced9cf8f89b6f345c`

## Shared and race-specific ownership

| Concern | Shared decision system | Race-specific composition |
|---|---|---|
| World picture | Normalize observations, track visibility and remembered contacts | Interpret race-specific units, structures, and abilities |
| Economy | Resource budgets, reservations, worker assignment goals, saturation signals | Worker lifecycle, resource routes, construction/consumption rules |
| Production | Prerequisite graph, desired counts, queue pressure, completion evidence | Producers, supply, morphing, add-ons, race-specific build mechanics |
| Scouting | Coverage, information value, contact freshness, safe-route selection | Scout unit choice and its movement/vision/detection capabilities |
| Military | Force objectives, threat comparison, route assessment, regroup/retreat policy | Unit stats, weapon/armor mechanics, abilities, composition roles |
| Execution | One validated action pipeline; fail closed on uncertainty | Translate approved intent into legal race-specific SC2 actions |

Do not duplicate the game loop or create a parallel scheduler for each race. Extract reusable policy only where semantics are truly shared; keep worker construction, production mechanics, and unit capabilities explicit in the race composition.

## Zerg priority: construction-tree proof before Protoss expansion

The immediate Zerg milestone is deliberately narrower than the full doctrine below: prove that the bot can build, produce, scout, evolve, and operate a small Zerg force through the Overseer technology tier. Protoss expansion remains behind this acceptance gate.

Implementation order:

1. **Economy and supply:** preserve Drone production, account for the Drone consumed by Zerg construction, maintain Overlord supply, and assign Overlords persistent scouting jobs.
2. **Spawning Pool and Zerglings:** retain the existing placement-query → Drone construction → observed Pool completion → Larva/Egg reconciliation path.
3. **Queens and Inject:** the bounded Queen opener follows the completed Pool/Zergling foundation and trains Queens from completed Hatchery/Lair/Hive producers. A dedicated stationary injector Queen targets the observed main town hall; it submits only when her energy meets the tracked threshold, then waits for the authoritative 25-energy spend before scheduling recharge. The assignment is kept separate from future mobile creep/defense Queens. Live-match proof of the Inject effect and Larva response remains outstanding; never infer success from command acceptance alone.
4. **Lair:** morph an eligible Hatchery only after the Spawning Pool is observed complete and the authoritative ability/resource checks pass. Reconcile the resulting Lair observation.
5. **Overlord speed and Overseer:** research Pneumatized Carapace from the Lair through resolved game data; morph only selected Overlords while preserving supply headroom and scout coverage.
6. **Contamination:** use observed enemy structure facts and authoritative ability legality to select production/research targets; confirm the effect, record the disable window, and preserve the Overseer where possible.

The Queen production profile declares the Spawning Pool prerequisite and recognizes Hatchery/Lair/Hive as equivalent producers. The executable Queen opener reuses the Spawning Pool/Zergling runtime, then maintains its current one-at-main, three-after-natural, four-after-Lair target through one submitted Queen order at a time; it waits for observed production before releasing the submission latch. This is a bounded production slice, not a complete Zerg economy or match win. The stationary main-base Inject controller is implemented with energy-spend/recharge gating, but has not yet been verified in a controlled match. Lair morph, Overlord speed, Overseer morph, and Contamination remain unimplemented.

The first useful end-to-end milestone is a controlled run that reaches Queens and verifies Inject outcomes. The final Zerg gate requires an observed Lair, completed Overlord-speed research, a successfully morphed Overseer, and a verified Contamination effect. Capture resources, supply, Drone/Larva/Egg counts, Queen energy, structure/research progress, scouting contacts, action results, and game-loop timing throughout.

## Zerg strategic doctrine and evidence plan

The current Queen-mode code path is Spawning Pool → first Zergling pair → staged Drone/supply macro → natural Hatchery → one stationary main-base Inject Queen → three total Queens after the natural → Extractor → Lair → fourth Queen. After the natural Extractor completes, the separate mobile Queen tumor controller can run while Lair resources are being accumulated; when the Lair morph is affordable, it takes priority. The old Overlord GenerateCreep screen is not used by this Queen opener. The broader owner-directed Zerg doctrine is tracked in [issue #29 — Zerg doctrine: economy, creep frontier, Nydus expansion, and Overseer operations](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/issues/29), under the three-race acceptance umbrella in [issue #14](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/issues/14).

The target composition is organized around:
- Zerg economy and production: Drone lifecycle, Overlord supply, sustainable Larva/Egg throughput, Inject timing, and Queen energy arbitration (the first bounded Queen order is now implemented).
- Information control: Ling map coverage, fresh enemy contacts, safe scouting routes, and map-frontier awareness.
- Creep and forward infrastructure: Queen tumor chains, transport Overlords, forward Queen/Drone deployment, and Nydus-supported distant expansion.
- Denial and fallback: pressure on opponent-side future income while retaining a viable home-side economy and retreat plan.
- Mobile defense: Spine/Spore crawler placement and safe leapfrog redeployment along the creep edge.
- Overseer operations: detection, target valuation, disable/Contaminate, escape, Queen-assisted recovery where legal, energy recovery, and repeat strikes.

These are staged capabilities, not current shipped behavior. Each experiment must record its economic and tactical cost: pool timing, first Ling/Queen/Inject/tumor, Larva and worker counts, resources/supply, structure completion, creep/vision coverage, transport and Nydus travel, enemy-side income denial, static-defense coverage, Overseer ability results/downtime, and losses. The binary race/economy telemetry now includes a wider Zerg census; unit snapshots retain energy and ability-ID orders. Ability durations and legal targets must be confirmed from game data and observed outcomes, not inferred from the strategic description.

The first controlled Zerg match should establish a baseline before changing the opener. Compare earliest-legal Spawning Pool timing with later alternatives; do not optimize for earliest pool if the worker/Queen/Larva opportunity cost outweighs the early vision and pressure benefit. Add Queen task arbitration before attempting to make every Queen inject, spread creep, heal, and defend simultaneously.

## First-tier pressure acceptance gates

A race is not considered playable merely because it has a mode ID or a valid BotDefinition.

- [ ] Match startup resolves the authoritative `RaceActual` and admits only a compatible executable composition.
- [ ] The selected race's worker/economy lifecycle is correct.
- [ ] The first legal supply and production prerequisites are built or satisfied.
- [ ] First-tier units are produced at the intended rate without invalid commands, avoidable supply blocks, or resource-reservation violations.
- [ ] Scouting tasks run independently of the main assault force and preserve contact freshness.
- [ ] The assault planner uses observed contacts and unit capabilities; it does not blindly attack the enemy start location.
- [ ] Movement, arrival, engagement, regroup, and retreat are observable in diagnostics and replay.
- [ ] No cross-race command leakage occurs under mismatched or missing race data.
- [ ] Required CI passes on the exact candidate SHA.
- [ ] A controlled local match/replay demonstrates the behavior for that race.

A green build is not match evidence. A race should be reported separately as **catalogued**, **composition implemented**, **regression-tested**, **CI-verified**, or **match-verified**.

## Current implementation record

The durable implementation checklist is [issue #14 — Three-race upgrade](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/issues/14). Preserve the working Terran baseline while progressing the Zerg and Protoss compositions. Do not change ServerSC2, promote branches, publish packages, release, deploy, or delete branches as part of this work without explicit authorization.


## Race-owned runtime composition

The runner selects a concrete mode before constructing the bot. Use `--race=terran`, `--race=zerg`, or `--race=protoss`; an explicit `--mode=` may be supplied instead. If both are supplied, the runner rejects a mismatch. The selected mode is resolved through `BotDefinitionCatalog.CreateForMode`, and the resulting definition is passed into `SingularityBot`. The bot shell no longer creates a default Terran strategy when no definition is supplied: the host must select the race.

Race identity and policy ownership are represented by `IRace`, with race-specific contracts `IZerg`, `ITerran`, and `IProtoss`. The current implementations are `SingularityZerg`, `SingularityTerran`, and `SingularityProtoss`. `SingularityTerran` owns the Terran economy, intelligence and scouting advisors. The Zerg and Protoss openers remain bounded mode adapters; their full race economies and composition controllers have not yet been migrated into their race implementations.

The protocol-facing bot receives the race implementation from `RaceRuntimeFactory` using the selected definition. Terran-only policy access is explicit through `ITerran`; it fails rather than silently substituting Terran policy when another race is active. Race-specific openers still receive the authoritative `RaceActual` and fail closed on a mismatch.

## DataWarehouse observation memory

The unit runtime keeps its FSM/entity contexts as managed behavior objects, while the latest compact per-unit observation record is mirrored into a fixed-capacity unmanaged `DataWarehouse` shelf. The shelf currently holds up to 8,192 records and stores unit identity, type, owner, game loop, flags, health/shields, build progress, position, cooldown and energy. A tag-to-generation-checked-handle index resolves records; explicit death frees slots, and match cleanup clears all live slots.

This is an initial high-volume observation-memory integration, not a claim that every bot allocation has moved into DataWarehouse. The tag index and FSM contexts remain managed, and the memory layout still needs workload-specific benchmarks before any latency or allocation improvement is claimed.


The boundary is an incremental refactor, not yet the final extraction: Terran construction, Orbital and Marine controllers are still fields on the protocol-facing `SingularityBot` shell. The next migration step is to move those controllers and their frame orchestration behind `ITerran`, then give `IZerg` and `IProtoss` equivalent race-owned compositions. Until that work is complete, the shell's Terran gameplay path remains guarded by the authoritative active-race/mode gates.


## Trainers and manifest-derived production bots

The three-race implementation now has a dedicated workbench direction: **Terran Trainer, Zerg Trainer, and Protoss Trainer** are experimental environments; **Terran Bot, Zerg Bot, and Protoss Bot** are production instances composed from validated BotDefinitions and manifests. A trainer is not a second runtime or a promise that its race is production-ready.

A trainer may use rough, rapidly changing doctrine to probe mechanics and discover useful behavior. It must still use the one authoritative action pipeline, preserve race identity, record evidence, and label hypotheses separately from observed results. The trainer's output is not automatically promoted. A behavior becomes production policy only after it is expressed through supported typed definitions, validated, tested against deterministic fixtures/replays, and deliberately selected by the production manifest.

The production manifest selects registered compiled capabilities and policy definitions; it does not contain executable code. Each race production bot uses the same race-neutral observation, arbitration, validation, and action infrastructure while composing its own race mechanics. Missing capabilities must be reported as readiness failures, not silently interpreted as an idle strategy or filled in with Terran behavior.

The GUI is the eventual authoring and observation cockpit for these same definitions and trainer telemetry. It is not required to run a headless trainer, and it is not a second source of truth. This also means GUI work can proceed independently: the underlying trainer contract, experiment evidence, and manifest loading must remain usable without the finished GUI.

The architecture and first Zerg Trainer vertical slice are tracked in [issue #32 — Introduce race Trainers and manifest-derived production bots](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/issues/32). The existing bounded Zergling opener remains an experiment until its actual execution and outcomes are evidenced; launching the process alone is not a successful race run.


## Zerg mobile creep-frontier assault doctrine (experimental)

The Zerg Trainer should evaluate the creep frontier as a **moving, layered combat system**, not a static tumor chain. The owner's proposed sequence is forward deployment, persistent infrastructure, pressure on the enemy, then safe withdrawal and redeployment.

### Creep-edge crawler line

- Extend the frontier with Creep Tumors, Spine Crawlers (the current SC2 ground-defense counterpart to the older Sunken terminology), and Spore Crawlers.
- Keep roles explicit: Spines cover ground approaches; Spores provide anti-air coverage and detection.
- Crawler positions are dynamic. Uproot and leapfrog them toward the new creep edge only when the previous position remains covered by another layer and the destination is legal, reachable, and defensible.
- Re-evaluate the line continuously as creep expands and the opponent shifts forces. Do not uproot the only defense protecting a mineral line or expose a long, unsupported crawler chain.
- Measure coverage gaps and root/unroot travel time. A crawler that is moving is not currently providing its rooted attack/detection role.

### Overseer production-denial fleet

Overseers are a dedicated disruption and intelligence fleet. The owner proposes assigning **3–4 Overseers per high-value enemy production structure**. A Terran set of 2–4 Barracks, 1–2 Factories, and 1–2 Starports therefore creates a planning range from a compact eight-Overseer fleet to a 32-Overseer saturation experiment.

The planner must treat that as a testable force-allocation hypothesis, not a guaranteed indefinite lock:

- Resolve Contaminate from current match game data. Do not hard-code its ability ID, energy cost, cast timing, or disable duration.
- Assign targets by observed strategic value: production of units that counter the current Zerg composition, critical research, and reinforcement throughput.
- Track every Overseer's energy, cast acceptance/result, target, observed disable start/end, next affordable cast, health, and survival.
- Schedule casts as non-overlapping windows when possible; do not waste energy refreshing a structure that is already disabled unless the actual ability semantics make that useful.
- The owner's desired disruption window is approximately 21 seconds. Current third-party reference pages are inconsistent about whether that is the cast duration or the structure-disable duration, so the live match's observed effect is the acceptance authority.
- Calculate sustainable uptime from measured energy regeneration and cast cost. Several fully charged Overseers can create a powerful opening burst, but a finite energy pool does not prove indefinite suppression. The planner should report actual uptime and downtime per structure rather than label a target "permanently disabled" from its assigned Overseer count.
- Keep enough Overseers available for detection, scouting, and safe withdrawal. Retarget when the structure is destroyed, already disabled, or no longer strategically important.

- Use an explicit energy-cycle estimate rather than counting units alone. Liquipedia lists passive energy regeneration at 0.7875 energy/second on Faster and 0.5625 on Normal; a 125-energy cast therefore takes about 159 seconds to recharge from zero on Faster (about 222 seconds on Normal). At a 21-second disable window, four Overseers rotate every 84 seconds and regenerate only about 66 energy each; that is a burst, not a sustainable lock. Eight Overseers rotate every 168 seconds and regenerate about 132 energy each, which is only a theoretical minimum with almost no margin. If live observations confirm a 30-second lock instead, recalculate from that measured interval rather than assuming it.
- Overseers start with a finite energy pool; the scheduler must use each unit's observed current energy and never assume every newly morphed Overseer can cast immediately.

### Rolling Overlord creep screen

During an attack, coordinate Overlords with the moving ground force as a mobile creep-deployment screen:

1. Move an Overlord to a useful forward position behind or beside the fighting line, selected from actual enemy anti-air coverage and retreat routes.
2. Stop and activate Generate Creep only when the ability is available and the position is useful. A moving Overlord does not maintain the same generation action.
3. Once a patch has been established, move the Overlord toward the rear of the formation or to the next deployment point. Do not leave it hovering at the front merely to preserve a temporary patch.
4. Reposition the next Overlord to extend the corridor. Prefer patches that can be maintained by a tumor, Nydus source, or other persistent creep source; temporary Overlord creep should not be counted as durable coverage after the Overlord leaves.
5. Withdraw after the owner's proposed threshold of roughly 75% damage (about 25% health remaining), or earlier when projected incoming damage, anti-air threat, or route closure makes survival unlikely. The retreat threshold is a ceiling, not a requirement to absorb damage.

This is a rolling sequence of stationary creep deployments and withdrawals, not a continuous carpet emitted while flying. Its purpose is to keep the advancing ground force connected to usable creep for movement and reinforcement while the Overlords cycle backward.

### Nydus Queen insertion and extraction

- Select a forward Nydus exit using vision, anti-air threat, enemy structure coverage, and a viable extraction route.
- Unload Queens and support units only after the exit and cargo state are confirmed.
- A Queen may place a tumor when the creep, placement radius, energy, and threat checks all pass. Confirm the tumor in a later observation before considering the insertion successful.
- Evaluate Transfusion on eligible damaged friendly units or structures. Healing is opportunistic: compare its value against the Queen's remaining energy, defense duty, and need to extract.
- Once the tumor is confirmed and the local objective is complete, reload and withdraw through the Nydus route when it remains safe. Leave the persistent tumor as the infrastructure gain; do not trade the Queen for an unverified cast.
- Treat Worm exits as exposed tactical deployments. The Network is a logistics asset; each exit still needs its own warning, survival, and extraction evaluation.

### Trainer measurements and promotion gates

For each experiment, record:
- Creep footprint, connected components, persistent-source support, vision gained, and friendly ground travel-time change.
- Overlord Generate Creep start/stop, position, health, retreat trigger, incoming damage, and whether the deployed patch persisted.
- Crawler rooted/unrooted state, ground/air coverage, leapfrog downtime, and any uncovered approach.
- Overseer target assignment, energy timeline, Contaminate result, observed disable interval, per-structure uptime/downtime, and unit survival.
- Queen tumor/Transfusion choices, energy reservation, Nydus cargo lifecycle, extraction result, and losses.

Add deterministic tests for crawler coverage preservation, Overlord deployment/retreat arbitration, Overseer energy scheduling and target reassignment, Queen heal-versus-tumor-versus-extract arbitration, and Nydus load/unload reconciliation. Promote a tactic from Trainer experiment into a production manifest only after legal actions, observed state transitions, controlled-match results, and telemetry support it.

The shared observation, spatial reasoning, action validation, and result reconciliation paths remain authoritative. Zerg owns this doctrine; it must not create a second scheduler or bypass the existing SC2 action pipeline.

### Implemented Trainer slice on development

The Zerg Trainer launcher now explicitly selects `zerg.queen.v1` rather than the minimal Zergling-only opener. After the Spawning Pool/Zergling foundation, the Queen opener maintains its one-at-main, three-after-natural, four-after-Lair target. Once that coverage is observed complete, it morphs a completed Hatchery to Lair using the match-resolved `UpgradeToLair` ability and waits for the completed Lair/Hive observation; Overlord Generate Creep is gated on that tech prerequisite. It then runs a first Overlord creep-screen controller:

- It uses match-resolved Move, Generate Creep, and UpgradeToLair ability IDs; no ability IDs are hard-coded in the controller. Lair morph cost is derived as the difference between authoritative Lair and Hatchery unit costs.
- It follows the visible Zergling/Queen force from behind, moves the Overlord to a deployment point, then activates Generate Creep only after arriving.
- It does not repeatedly toggle an Overlord already observed generating creep.
- At or below 25% observed health, it sends the Overlord toward the nearest completed Hatchery, if one is visible.
- The first slice controls one Overlord per decision and uses a simple visible-force anchor. It does not yet model anti-air threat projections, multi-Overlord rotations, crawler leapfrogging, Overseer scheduling, or Nydus insertion. Those remain Trainer experiments and are not production-manifest tactics.

The launcher change and controller are intended to make the next local Zerg Trainer run exercise more than the first Zergling pair. A clean process exit alone is not a match result: inspect the captured game-loop, action, and economy telemetry before calling the run successful.

Mechanics references: [Blizzard — Zerg Creep](https://news.blizzard.com/en-us/article/5838584/game-guide-zerg-creep), [Blizzard — Queen Tips](https://news.blizzard.com/en-us/article/5967865/game-guide-zerg-queen-tips), and [Liquipedia — Overseer](https://liquipedia.net/starcraft2/Overseer_(Legacy_of_the_Void)).


### Queen duty and redundant town-hall tech policy (next Trainer stage)

The longer-term doctrine is one inject-capable Queen per completed town hall, plus a separate mobile Queen assigned to creep-tumor/frontier duty once inject coverage is satisfied. The current controller implements only a stationary main-Hatchery injector; it does not yet cover every base or arbitrate Inject against defense, Transfusion, transport, and tumor tasks. Those are distinct jobs: a tumor Queen must not be counted as inject coverage, and a Queen committed to defense or transport must be temporarily removed from the available duty pool. Recompute assignments after observed base/Queen loss or completion. Use actual energy, orders, distance, cooldown/ability availability, and threat to decide whether a Queen can safely service its assigned Hatchery; do not infer successful Inject from command submission alone. Spawn Larva costs 25 energy and yields three larvae after its observed effect window, so inject value depends on whether the target can consume the extra larvae without hitting the larva cap or banking unused production. [Liquipedia — Spawn Larva](https://liquipedia.net/starcraft2/Spawn_Larva)

The current Queen opener has a dedicated stationary main-Hatchery Inject controller: it assigns one injector Queen, waits for the 25-energy threshold, and reconciles the observed energy spend before allowing another cast. It does not yet implement one-injector-per-town-hall coverage or a separate tumor Queen. Those remain later task-allocation steps; live-match verification of Inject and Larva response is still required.

### Town-hall tech redundancy: cost, durability, and recovery

Use the match's ResponseData as the source of truth for costs, morph abilities, and unit attributes. Current Legacy of the Void reference values provide a useful planning baseline, but the controller must not hard-code them:

| Transition | Incremental cost | Health change | Strategic value |
|---|---:|---:|---|
| Hatchery → Lair | 150 minerals / 100 gas | 1,500 → 2,000 (+500) | Lair tech: Nydus Network, Spire, Hydralisk Den, Infestation Pit, Ventral Sacs, Overseer morph, and Overlord creep generation |
| Lair → Hive | 200 minerals / 150 gas | 2,000 → 2,500 (+500) | Tier-three access: Ultralisk Cavern, Greater Spire, Viper, and Hive-level upgrades |

At the cited current reference values, each 500 HP increment costs 250 total resources for Lair and 350 for Hive, or roughly 2.0 HP/resource and 1.43 HP/resource respectively. That is only a crude durability ratio: the upgrade also consumes a town hall's morph time, temporarily prevents it from morphing units, and may unlock strategically decisive technology. The Hive's marginal durability is not a reason by itself to Hive every base. Hatchery/Lair/Hive all remain town halls with Larva production; the morph does not create another independent Larva engine. Sources: [Liquipedia — Lair](https://liquipedia.net/starcraft2/Lair), [Liquipedia — Hive](https://liquipedia.net/starcraft2/Hive), and [Liquipedia — Hatchery](https://liquipedia.net/starcraft2/Hatchery_(Legacy_of_the_Void)).

Recommended resilience policy:

1. **One primary Hive** when tier-three technology is needed. Keep other town halls available for economy, Queen production, and Larva rather than paying for Hive upgrades that add no new production queue.
2. **One ready Lair as a Hive replacement candidate** when the economy is strong and the opponent can realistically snipe the primary Hive. With an Infestation Pit alive, this backup can begin its Hive morph after the primary Hive loss is confirmed. Do not pre-morph every base.
3. **A second completed Hive is conditional redundancy**, not the default. Consider it only when the value of preserving tier-three access through a long recovery window exceeds the 200/150 investment and the lost opportunity to spend those resources on army, workers, static defense, or another expansion.
4. **Replace destroyed town halls deliberately.** A lost Hive does not rebuild itself; select a safe expansion site, reserve the Hatchery cost and Drone, and rebuild only when the remaining economy can support it. If a second Lair is available, start its Hive morph after the loss is observed and prerequisites/resources are confirmed.
5. **Use Nydus for logistics, not as a substitute for an expansion.** A Nydus Network/Worm can move Drones and units across the map, but remote mining still requires a surviving or newly established town hall, mineral/gas nodes, creep/build access where required, and workers assigned to those resources. The resilient system is multiple income locations plus rapid unit/worker redeployment—not Nydus alone.

The future tech-resilience evaluator should score each candidate morph against: incremental cost from authoritative game data; health gained; remaining morph time; whether it is the only completed Lair/Hive tech source; whether a second Lair is ready; Infestation Pit survival; town-hall count and income; bank after reserving emergency army/supply/expansion costs; enemy pressure and snipe likelihood; and the replacement travel/build time. On primary-Hive loss, promote the best surviving Lair immediately only if its action is legal and the reserve budget remains healthy; otherwise rebuild/defend first. Log the decision inputs and rejected alternatives so the bot can be tuned from match evidence.

This is a strategic evaluation and implementation target. A bounded stationary main-Hatchery Inject controller and a separate mobile Queen tumor/return controller are now implemented, but neither has controlled-match proof. Redundant Hive/Lair scheduling, per-town-hall Inject coverage, mineral-line defense, and broader Queen duty arbitration remain unimplemented in the Trainer controller.


## Latest validation checkpoint — 2026-12-24

The local Queen-mode launch attempt `20261224T222712990Z-zerg` stopped before StarCraft II gameplay. Its captured exception reports that the executable rejected `zerg.queen.v1` and printed an older selectable-mode list containing only Terran Marine, Zergling, and Protoss Zealot. The committed `development` sources at the recorded source revision `e542b31` already register `zerg.queen.v1` in both `BotMatchConfiguration.ForMode` and `BotDefinitionCatalog.CreateForMode`. This is a source-versus-local-executable mismatch, not evidence that the committed mode registration is absent.

The same run's read-only project-graph capture records staged local modifications to `BotMatchConfiguration.cs`, `BotDefinitionCatalog.cs`, their regression tests, `Run-LocalMatch.ps1`, and `Sync-LocalMatchResults.ps1`, plus untracked diagnostics and the local `dependencies/` tree. Those operator changes are intentionally preserved. The exact staged source diff was not included in the capture, so no further local match should be requested until that diff is inspected; do not overwrite or reset those files to force the launch.

The run also exposed a separate committed tooling defect: `tools/Sync-LocalMatchResults.ps1` had a truncated RunId validation expression that prevented PowerShell parsing. That expression was repaired on `development` in commit `b73ff3b`. The Windows Studio workflow had failed at its parser gate because of this syntax error; the repair still requires a fresh CI result. The Build and Sith Policy workflows passed on the preceding source commit. No live Queen-mode gameplay has yet been demonstrated by this attempt.

Next acceptance gate: verify the parser fix in Windows CI, inspect and reconcile the preserved local staged mode/launcher changes without discarding them, then launch one clean Queen-mode match and inspect its action/economy telemetry. Inject, tumor casting, crawler leapfrogging, Overseer disruption, and Nydus operations remain experimental or unimplemented as described above.


## 2026-12-24 Queen no-control trace and correction

*Historical checkpoint: its listed future work was superseded by the December 25 expansion, Inject, and tumor-controller implementation summarized at the end of this document.*

The clean-source run `20261224T233355211Z-zerg` proved that the Queen mode and SC2 match launch succeeded, but the bot did not execute its opener. The captured binary timeline contains 7,987 game frames (game loops 0–7,986), 7,987 race snapshots, and 52,989 total records. Every race snapshot remained in `Zergling:NeedPlacement`: the observed army stayed at 12 Drones, one Hatchery, three Larvae, zero Spawning Pools, zero Zerglings, and zero Queens. The 19 submitted commands were worker-gather Smart commands (ability 1); no Spawning Pool build or production command was submitted. The operator's note was accurate: the match ran, but the bot had no meaningful control. The empty `active-run` CSVs are not the decisive evidence for this race; the binary race/action timeline is.

**Root cause:** `SingularityBot.OnFrame` has an early-return path for an initialized race opener. It called `_activeOpener.Advance`, then returned its actions before reaching the shared query pump later in the general gameplay path. `ZerglingOpeningRuntime` creates a pending SC2 placement query for its 48 Spawning Pool candidates and waits for `OnQueryResult`; because the opener branch never consumed or resolved that query, it stayed in `NeedPlacement` for the entire match. The mode registration and clean source checkout were correct.

**Corrections on development:**

- Added `Sc2OpenerQueryDispatcher` and invoked it inside the opener branch before the early return for hosts without query transport. The local `Program` now enables the optional `IQueryTransportBot` contract, and `GameConnection` sends pending requests through SC2's real Query API and returns authoritative placement results. External hosts retain `Sc2QueryFallback`; both paths return results to the same opener instance and record placement outcomes in the binary trace.
- Added regression tests for dispatch, host-transport ownership, and the no-pending-query case.
- Found a second host integration gap: `SC2API.CSharp.GameConnection.Run` discarded the `Response.Action` returned by SC2, while `SingularityBot` already had per-action reconciliation logic. Added the optional `IActionResultBot` extension without changing the original `Bot` interface, and wired the local `GameConnection` to forward submitted actions plus their response only when the host explicitly opts in. `Program` opts local matches in; ladder mode leaves the callback path disabled. This lets the local Zerg opener resolve accepted/rejected Pool, Larva, Queen, and Lair actions instead of leaving result latches unresolved. The opener result handler correlates only the race-specific commands from that frame; appended worker-gather Smart commands cannot accidentally resolve a pending Pool, Queen, or Lair result.
- Repaired `Sync-LocalMatchResults.ps1` by removing the malformed duplicate tail after its completed catch block. The Windows parser had correctly exposed the extra orphaned expression at line 266.

**Acceptance remains open.** The new query and action-result paths need Windows CI, then a fresh controlled Queen match. Required evidence: a successful placement-query result, a submitted and accepted Spawning Pool build, observed Pool completion, first Zergling pair, and observed Queen production. The previous run is a confirmed no-control failure, not a gameplay pass. Inject, tumor casting, crawler leapfrogging, Overseer disruption, and Nydus operations remain future Trainer work.


## 2026-12-24 CI verification for the Queen control-path repair

The control-path repair at source revision `8c45328d12024f14a8c1becdfe8a91af6f9f7b4a` passed the repository Build workflow, including Debug/Release builds and the full test step; it also passed the Windows Studio Build, including the three PowerShell parser gates, dependency-graph inspector fixtures, Studio restore, and Studio build. Sith Policy passed on the same revision. These are source/build validations only. The corrected local SC2 query and action-result transport still require a fresh live Queen match to prove Spawning Pool placement/build, Zergling production, and Queen production in observed gameplay.

## 2026-12-25 Zerg supply-first economy progression

The controlled Zerg Queen-mode capture `20261225T000926164Z-zerg` proves that the previous control-path repair now reaches the game: the authoritative race was Zerg, the SC2 placement query approved a Spawning Pool site, the Pool completed, the consumed construction Drone was replaced, and the first Zergling-pair order was accepted. The owner's match report says the bot still lost. The local process exit code is not a win signal.

The next failure was strategic rather than a missing SC2 callback. The Queen opener had no continuing Drone/Overlord production loop after the first Zergling pair. Its Queen target could therefore wait on minerals or supply while the bot remained at a tiny economy and a capped food supply. The captured active-run CSVs were empty because those collectors still filter for SCVs; they are not valid Zerg economy telemetry.

The development implementation now adds `ZergEconomyProductionController`, invoked after the first Zergling pair and before Queen production. It follows the Terran production controllers' conservative submission discipline:

- Produce an Overlord when the remaining supply is at or below two and the cap is below 200. If an Overlord Egg is already observed, wait for its completion rather than spending the remaining supply.
- Grow the first-base Drone line toward 18 workers before prioritizing Queen coverage.
- Issue one Larva order at a time. Keep the producer reservation until SC2 action-result evidence and/or the corresponding Egg or completed-unit observation settles the order; do not blindly retry accepted or ambiguous submissions.
- Use the existing match-resolved unit/ability costs, shared production translator, and production-progress reconciler. No numeric SC2 ability IDs are introduced into the controller.
- Keep the Queen coverage policy after the economy stage; this does not yet add Extractor construction/gas harvesting, a sustainable army composition, Zergling scouting/attack movement, Inject, or Lair tech access.

This is a first playable macro repair, not a claim that Zerg is now competitive. The next match acceptance should verify a second Overlord, a sustained Drone count approaching 18, Queen production after the worker/supply stage, and a visible combat force. Zerg telemetry must be corrected to count Drones and Zerg structures before drawing income or saturation conclusions. Build, Studio Windows, and Sith Policy verification for this checkpoint are tracked by the latest exact-head Actions runs; live-game success remains a separate gate.


## 2026-12-25 Queen-first macro refinement

The next macro pass changes the first-base economy from a hard stop at 18 Drones into a town-hall-scaled worker target: 18 Drones per completed Hatchery/Lair/Hive as an initial conservative saturation estimate. This is a starting heuristic, not a permanent 66-worker cap or a claim that every base needs exactly 18 workers once gas and map geometry are modeled.

The Drone loop reserves the Queen's mineral cost from authoritative match game data. It will spend 50 on another Drone only when the observed bank can cover that Drone and leave the full Queen reserve intact; a game-data cost change therefore adjusts the reserve automatically. When the bank cannot cover both the next Drone and the resolved Queen reserve, it yields the Larva lane so Queen production can take the Hatchery order. Overlord supply remains the first priority. Once a second completed town hall exists, the worker target scales to 36, so expansion naturally creates more worker demand.

The owner's intended sequence is now the strategic acceptance target: Pool; replace the consumed builder; first Zergling pair; continuous Drone/Overlord production without consuming the first Queen reserve; first Queen; establish the natural expansion shortly before or after that first Queen order; then grow Queens and workers together. The actual build timings remain experiment variables.

This was the pre-expansion macro checkpoint and is superseded by the later expansion-first implementation section below. The current source now includes a placement-query/Drone-reservation/Hatchery-build lifecycle, an Extractor construction controller, the one/three/four Queen target policy, and a bounded stationary main-base Inject controller. Gas-worker assignment, Queen tumor casting and return-to-mineral-line behavior, creep-frontier crawler movement, and Sunken/Spore defense remain incomplete. Expansion, Extractor, and Inject behavior still need controlled-match evidence before being called operational.


## 2026-12-24 Zerg natural-expansion Overlord visual probe

After the first Queen production order is visible in authoritative production progress, the Queen opener now sends one healthy Overlord toward the nearest observed, unoccupied friendly-side mineral line. The shared expansion-site planner recognizes Hatchery/Lair/Hive town halls as well as Terran town halls, clusters visible neutral mineral fields, and ranks candidate sites from the friendly starting base. The selected waypoint is the proposed Hatchery footprint just behind the mineral line, not the mineral-line center.

This is deliberately a scouting-only step. It issues a Move order to one Overlord; it does not consume a Drone, reserve 300 minerals, submit a Hatchery placement query, or begin construction. A damaged Overlord retreats to the nearest completed Zerg town hall. The controller fails closed when map geometry or visible mineral-line evidence is unavailable and does not invent map coordinates. SC2 placement validation and the actual Hatchery build lifecycle remain a later implementation gate.

The next acceptance is visual: launch the Queen opener on a known map and inspect whether the Overlord parks at the natural expansion you would choose. If the waypoint is wrong, capture the map and match trace so the clustering/ranking rule can be corrected before enabling construction.


## Current Zerg implementation checkpoint — 2026-12-24

The current `development` source has a new, CI-verified expansion-scouting slice. `ZergExpansionScoutController` now assigns up to two healthy Overlords to two distinct observed mineral-line expansion sites. It groups nearby placement alternatives belonging to the same mineral cluster, treats existing movement orders and scouts already at a site as reservations, and sends critically damaged scouts back toward a completed town hall. The regression test `Advance_AssignsTwoOverlordsToDistinctMineralLineSites` verifies that the two commands target separate resource clusters.

- Source checkpoint: [0d38d3a27ab77a30640d8c00c9bfe337acb7b8a5](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/commit/0d38d3a27ab77a30640d8c00c9bfe337acb7b8a5).
- [Build workflow](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/actions/runs/51710402897) — successful, including Debug, Release, LocalHost build and the complete test suite.
- [Sith Policy workflow](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/actions/runs/51710402909) — successful; `development` and `master` are the only branches.

**This is scouting, not expansion construction.** The controller does not select/reserve a Drone, validate a Hatchery placement, spend minerals, submit a Hatchery command, or reconcile construction/completion. It therefore does not satisfy the requested actual expansion yet. The next implementation gate is a Zerg-specific Drone-to-Hatchery lifecycle, reusing the existing authoritative game-data, placement-query, worker-reservation, and construction-evidence patterns without routing Zerg through the Terran-only Command Center controller.

**Creep remains a separate capability gate.** The Queen tumor controller now resolves `Build_CreepTumor_Queen` from match ResponseData and requires it to be an authoritative building ability. It asks SC2 to validate candidate placement, moves a non-injector Queen to the approved frontier, requires at least 25 energy, reconciles the action result, waits for an observed CreepTumor, then returns the Queen to her local mineral line. Placement-query success is the creep/footprint authority; the normalized observation still does not expose a creep grid, so coverage area and growth rate are not measured yet. A rejected cast waits before retrying; an accepted but unobserved tumor is never blindly recast.

No controlled match has yet demonstrated both expansion construction and Queen tumor spread. Keep Zerg experimental and do not describe it as full race support until those observed behaviors and the broader production/combat roster are proven.


## 2026-12-24 — Expansion-first Zerg opening implementation

The Queen opener now begins with the starting Overlord's first-natural move before Spawning Pool placement or production scheduling. The scout controller emits a one-time first-natural command and logs a specific reason if the map side, Overlord, or mineral-line evidence is unavailable. This is an issued-command capability; a controlled match still needs to verify visible Overlord travel.

The macro sequence is now staged around the expansion rather than filling the first mineral line to eighteen workers before taking a natural:

- Preserve the first-base worker line at thirteen Drones until the natural is complete.
- Spend the last available Drone supply before ordering the next Overlord; produce an Overlord only when another Drone no longer fits.
- Query SC2 for a legal Hatchery site derived from the first friendly-side mineral line, reserve an eligible Drone, submit the Hatchery build command, and wait for the new Hatchery to be observed and completed.
- Produce Queen one at the main. Once the natural is complete, target three Queens total and reserve the main Hatchery so Queens two and three are trained by the natural.
- Build one Extractor on an observed free geyser near the main. Do not morph the main Hatchery until the Extractor is observed complete and the authoritative Lair mineral/gas cost is available.
- After the first Lair completes, raise the opening Queen target to four; Queen four can then use the main Lair. Resume the normal per-base Drone target after this tech/Queen milestone.

These steps use match ResponseData for unit costs and abilities, SC2 placement queries for Hatchery legality, and observed structure progress for completion. They do not treat accepted commands as proof that structures or movement have completed.

**Still pending:** controlled-match verification of the expansion, Inject, tumor placement, and return loop; measured creep-grid coverage/coverage-rate; gas-worker assignment; mineral-line defense; crawler leapfrogging; and broader army composition. The old Overlord GenerateCreep screen is no longer invoked by this Queen opener; it is not a substitute for Queen tumors.


### First-natural scout root cause and correction

The latest Acolyte LE match trace explained the missing Overlord movement: map geometry and the friendly start were available, but the enemy start was unresolved (`1 candidate(s)`), leaving `SpatialMap.Side` null. The scout and expansion controllers had incorrectly treated a resolved enemy start as a prerequisite. That was stricter than the actual task requires.

Both controllers now proceed from the known friendly start and observed mineral-line clusters even when the enemy start is unresolved. `ExpansionSitePlanner` ranks those candidates by distance from the friendly start, so the nearest eligible mineral line is the first natural. Regression tests cover both the immediate Overlord move and Hatchery placement with an unresolved enemy start.


### Main-base Queen Inject milestone

The first completed Queen is now assigned as a stationary injector for the original Hatchery. The controller submits the authoritative Inject ability against that Hatchery, latches accepted submissions until the 25-energy spend is observed, and does not cast again until the Queen has recharged to the pre-cast energy threshold. This avoids duplicate inject commands when callbacks or energy updates are delayed. Regression tests cover assignment, target tag, energy threshold, accepted-action reconciliation, and recharge gating.

The move-to-frontier / return-to-mineral-line state machine is implemented and regression-tested. The next Queen milestone is controlled-match verification plus measured creep-grid coverage and growth rate; the current code does not claim live gameplay proof.


The opening observation contract now explicitly captures Queen energy so the Inject controller sees authoritative energy values in normal (non-diagnostic) matches; the opening contract test was updated to protect that requirement.


## 2026-12-25 Queen tumor controller implementation

The Zerg Queen opener now includes a separate mobile Queen tumor controller, wired after the natural Extractor is observed complete. If the Lair morph is affordable, tech progression takes priority; while the bank is accumulating, tumor duty can proceed. The stationary main-Hatchery Inject Queen is never selected for tumor duty.

Implementation and safety contract:

1. Resolve `Build_CreepTumor_Queen` from the match's authoritative ResponseData and require the ability to be uniquely identified as a building ability. Missing, ambiguous, or non-building ability data disables tumor duty.
2. Select a completed mobile Queen with at least 25 energy, excluding the injector. Select her nearest completed town hall as her home base.
3. Build a local creep-source chain from that base and observed friendly CreepTumor units. Submit candidate sites through SC2's `RequestQueryBuildingPlacement`; only a successful placement result can authorize a target. No locally invented creep grid or guessed placement is treated as evidence.
4. Move the Queen to a staging point beside the approved target. Cast only with the required energy and a serialized action slot. Reconcile the action result, then wait for a friendly CreepTumor to appear at the target.
5. After the tumor is observed, move that same Queen to the mineral-field centroid nearest her home base. If the mineral line is not visible, wait rather than guessing a return point. Rejected actions are delayed before retry; accepted casts without an observed tumor are not repeated blindly.

Regression coverage exercises injector exclusion, energy gating, placement rejection, approved movement/cast, observation-confirmed tumor, return-to-mineral-line, missing mineral evidence, and choosing the mineral line belonging to the Queen's nearest base. The latest exact-head Build checkpoint `c325bbc013d0b57fc1a100473ea42fdf0b5d526c` passed Debug, Release, LocalHost, and 874 tests: [Build #51855954596](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/actions/runs/51855954596).

**Live acceptance remains open.** No controlled match has yet demonstrated this tumor cycle, the natural Hatchery build, or the Inject effect. The placement query is the legality authority; creep coverage area/rate still needs a normalized creep-grid observation path and match telemetry. Do not call this full Zerg support until the match shows the Overlord's first-natural move, the requested Drone/Overlord macro order, natural and Extractor completion, stationary Inject, tumor appearance, and Queen return.

