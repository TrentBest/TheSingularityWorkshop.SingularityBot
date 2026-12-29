# Zergling capability FSM

## Status

This is the first concrete military-unit behavior contract for the FSM_API refactor. It is a design/implementation specification, not a claim that all transitions already emit verified live SC2 commands. The current production profile `zerg.zergling.v1` remains separate from this capability graph.

## Design principles

- Every mobile military unit is eligible for scouting work unless assigned a higher-priority military job. Siege Tanks are the explicit exception: they are artillery anchors and hold assigned positions rather than taking ordinary scout jobs.
- A unit owns its capability FSM handles; the map-wide scout-job catalog owns objectives; SubStrategy owns squad/formation coordination; ActionResolution alone translates accepted intents into SC2 actions.
- Zerglings are individually dispersed scouts. Do not make a blob or squad follow one shared waypoint.
- All decisions use current observations, retained contact evidence, map geometry, and authoritative game data. Unknown ability IDs or unsupported target classes fail closed.
- Health thresholds and burrow dwell time are authoring parameters, not constants embedded in transition predicates.

## Zergling FSM

FSM identity: `SingularityBot.Zergling`

Processing: routine movement/scouting in `LowDPS`; urgent threat and survival transitions in `HighDPS`; all commands still pass through `ActionResolution`.

| State | Entry/continuous intent | Exit conditions |
|---|---|---|
| `Idle` | Assess military job board first; otherwise claim an available scout job. Idle is an assessment state, not a stationary order. | Assigned military job -> `MilitaryAssignment`; scout job -> `SectorTransit`; hostile contact -> `ContactResponse`; survival guard -> `Survival`. |
| `SectorTransit` | Move toward the approximate center of the assigned sector. Select an individual offset destination to maximize separation from other Zerglings while staying within the sector/pathing region. | On arrival -> `ExpansionSweep`; new military assignment -> `MilitaryAssignment`; contact -> `ContactResponse`; survival -> `Survival`. |
| `ExpansionSweep` | Search every plausible expansion/resource cluster in the sector, verify what is visible, and record evidence. Do not treat an unobserved resource cluster as confirmed. | Sector objectives exhausted -> `FrontierAdvance`; new contact or military assignment preempts. |
| `FrontierAdvance` | Progress sector-by-sector toward the front/opponent side, choosing the next uncovered sector and a dispersed waypoint. Keep moving; avoid duplicate destinations. | New sector -> `SectorTransit`; contact -> `ContactResponse`; survival -> `Survival`. |
| `ContactResponse` | Publish/update contact evidence and converge the available Zerglings toward the contact's last-known position. Assign distinct approach points around the contact, outside current enemy vision where terrain/visibility evidence permits. | No active contact -> `Disperse`; contact invalidated/repositioned -> re-evaluate; survival -> `Survival`. |
| `BiteAndRun` | Attack one currently legal viable target, including enemy or neutral targets that SC2 permits the Zergling to attack. Use short attack commitment; after the attack order/weapon interaction, move to a different offset so the next Zergling can take its turn. Never camp on a target merely because it remains attackable. | Attack interaction resolved or target invalid -> `Disperse` or `ContactResponse`; survival -> `Survival`. |
| `Disperse` | When a target is destroyed and no other contact remains, fan out in different directions to maximize map visibility and reduce overlap. Creep movement speed is an observed/game-data advantage, not a reason to collapse spacing. | New scout objective -> `SectorTransit`; new contact -> `ContactResponse`; military assignment -> `MilitaryAssignment`; survival -> `Survival`. |
| `Survival` | If health fraction is below configurable `RetreatHealthFraction` (default authoring target: 0.50), retreat to a safe friendly position. If burrow is researched and no enemy detector is present, burrow instead, start a configurable `BurrowHideGameLoops` timer, then unburrow and resume the interrupted objective. | Health recovered / safe retreat reached, or hide timer elapsed -> `Idle` (objective is re-queried, not blindly resumed). |
| `MilitaryAssignment` | Execute higher-priority military job through shared operation/formation ownership. | Assignment ends -> `Idle`; survival can preempt. |

### Configurable parameters

- `RetreatHealthFraction`: default 0.50; editor-visible fraction in [0, 1].
- `BurrowHideGameLoops`: configurable positive frame/game-loop duration.
- `DispersionRadius`: desired minimum separation, constrained by reachable pathing and sector bounds.
- `ContactStandoffDistance`: approach offset around a contact, constrained by enemy vision/range and terrain.
- `SectorArrivalRadius`: completion tolerance for sector-center transit.
- `ExpansionSearchRadius`: evidence/search envelope around candidate resource clusters.

The FSM must reject invalid parameter values during definition validation. The editor should expose labels, descriptions, units, defaults, and valid ranges from the same parameter metadata used by runtime validation.

### Target and attack policy

"Viable target" is not "anything with a tag". ActionResolution must validate current visibility/targetability, alliance, target type, weapon compatibility, range, and protocol rules. Neutral destructibles or hostile neutral entities may be attacked only when the current game data and action legality permit it. The Zergling then disengages/repositions rather than entering an indefinite attack loop.

### Scouting and dispersion policy

The scout-job board supplies sector/expansion objectives; Zergling FSMs do not create private competing maps. The assignment layer must:
1. prefer uncovered/stale sectors;
2. route toward sector centers before expansion sub-objectives;
3. assign distinct expansion checks within the sector;
4. reserve separate per-unit destinations using dispersion constraints;
5. advance toward the front after the current sector's checks are complete;
6. preserve military preemption and requeue/resume semantics.

When a contact appears, available Zerglings converge on the contact area but are allocated different approach vectors/offsets. "Gathering out of vision in all directions" is an intent constrained by known enemy sight, terrain, and current visibility; the bot must not claim it knows an unseen enemy vision boundary exactly.

## Cross-unit policy established by this prototype

- **Marine:** same shared military/scouting job eligibility, but a more capable infantry FSM: formation-aware advance, range/weapon-aware firing, stutter-step/kiting, focus-fire, and retreat. It must not inherit the Zergling's mandatory bite-and-run loop.
- **Reaper:** scouting/harassment/mobility capability; production profile alone is not its unit FSM.
- **Siege Tank:** never dispatched to ordinary scout jobs. It claims/holds an artillery position, sieges when the position and threat conditions permit, and repositions only through artillery strategy.
- **Other mobile units:** default eligible for scout jobs subject to movement class, detection, risk, and capability. Higher-priority military assignments preempt scouting.

## Follow-on Zerg capability definitions

### Baneling

- Maintain a distinct ambush FSM, not a Zergling attack policy.
- Select ramp/chokepoint ambush locations using map pathing and terrain.
- Burrow only when burrow is researched, the position is valid, and the ability is available.
- Trigger the ambush only when a sufficient enemy force enters the validated engagement region. "Sufficient" is a configurable, composition/health-weighted threshold, not a raw unexamined unit count.
- Unburrow/reposition when the threat window closes or the position is compromised.

### Roach

- At or below configurable `BurrowHealthFraction` (initial authoring target: 0.30), burrow when researched and safe.
- Select a safer reachable position while underground; remain burrowed to regenerate using the game's actual regeneration rules.
- Unburrow when the configured recovery threshold is met or the position becomes unsafe.
- If burrow is unavailable, use a validated retreat path.

### Queen

- Assign one Queen to one Hatchery/Lair/Hive for continuous Inject maintenance; assignment is persistent and exclusive.
- Queens without a town-hall assignment become creep-expansion Queens.
- Creep expansion follows three map-relative paths: center, left, and right of the line from the player's actual start location toward the opponent start/center axis.
- Each path advances toward the farthest safe, reachable position that is still connected to existing creep; place tumors only when the authoritative ability and target placement validate.
- Prefer frontier tumors that extend coverage; avoid repeatedly selecting nearby already-covered points.
- Tumor cooldown, energy/ability availability, creep connectivity, path safety, and observed tumor creation are reconciled from evidence. Do not issue a new tumor command merely because a prior command was accepted.

## Implementation sequence

1. Implement and test Zergling parameter metadata and pure transition/decision predicates.
2. Register `SingularityBot.Zergling` with FSM_API and attach it only to Zergling entity contexts.
3. Connect it to the existing match-local scout-job catalog and military assignment/preemption model.
4. Add an action translator for Zergling move/attack/burrow/unburrow intents with authoritative game-data resolution and exact action-result/observation reconciliation.
5. Add deterministic tests for dispersion, sector/expansion sequencing, contact convergence offsets, bite-and-run, target destruction/dispersal, health threshold boundaries, detector-aware burrow, and timed unburrow.
6. Only then retire overlapping legacy Zergling command emitters and verify in controlled SC2 matches.
7. Reuse the shared scouting/job contract for Marines and other mobile units; keep Tanks on artillery-position FSMs.

## Explicit non-claims

This document does not claim the Zergling capability FSM, Baneling ambush, Roach survival, or Queen assignment/creep paths are implemented. It records the target behavior and acceptance criteria so code and tests can be built against one contract.
