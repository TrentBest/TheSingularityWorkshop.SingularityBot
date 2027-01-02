# Zerg macro runtime contract

**Status — 2027-01-02: implementation contract; not yet live-match verified.**

This document defines the first transition from the bounded `zerg.zergling.v1` opener to a sustained Zerg macro runtime. It is a design/acceptance contract, not a claim that the described behavior is already implemented.

## Core architecture

The Zerg runtime must have one frame-level macro decision authority. Existing specialist controllers remain responsible for translating a permitted intent into a legal SC2 action and reconciling its result, but they must not independently spend the same resource/worker budget.

The macro scheduler consumes one immutable observation snapshot per game loop and produces a prioritized set of non-conflicting intents. It owns:
- mineral and gas reservations;
- Larva allocation;
- Drone/build-worker reservation arbitration;
- Hatchery production-slot arbitration;
- supply and near-term Overlord demand;
- priority, cooldown, and retry policy;
- reason-coded blocked decisions and periodic telemetry.

SC2 observations, action results, unit tags, ability IDs, buff IDs, and game-loop values are evidence/context. Lifecycle state belongs in FSM_API. Controllers must not introduce independent string/boolean state machines for production or role lifecycle.

## Opening handoff

The existing opener must not hold production authority until the first Zergling pair is complete.

1. The existing Spawning Pool placement/build action remains owned by the validated opening/build controller.
2. While the Pool is constructing, the Drone consumed to morph the Pool is reconciled as a consumed builder. The macro scheduler resumes Drone production from available Larva as soon as resources, supply, and Larva permit.
3. The scheduler observes Pool completion from the authoritative unit snapshot. On that same observation/game loop, if the main Hatchery is idle and 150 minerals plus the Queen's 2 supply are available, submit the first Queen training action. This is a same-game-loop decision requirement, not a wall-clock deadline.
4. Queen production is from a Hatchery/Lair/Hive production structure, **not from Larva**. Queen production therefore has a distinct producer-slot lane from Drone and Zergling Larva allocation.
5. After the first Queen order is submitted/reconciled, resume the next Drone demand, then start the first Extractor when its 25-mineral cost, a free geyser, and a safe builder are available. The exact priority is conditional: a higher-priority supply emergency or a lost/blocked Queen producer may alter the order, and every deviation must be logged with its guard.
6. Continue macro production while the first Zergling pair is produced. The first pair must no longer be the gate that enables Queen production, expansion, or Inject.

## Production arbitration

Use authoritative costs, supply, unit availability, producer orders, and game data; do not hard-code unit/ability IDs.

Suggested initial priorities (highest first), with explicit reservations:
1. Immediate supply prevention when a supply block would stop a higher-priority committed production action.
2. First Queen at Pool completion; then maintain Queen production as resources and Hatchery producer slots allow.
3. Drone growth, with an adjustable worker target based on completed bases and available mineral/gas income.
4. Expansion Hatchery, with builder and 300-mineral cost reserved once a viable natural site is selected; do not let a speculative expansion reservation starve the first Queen.
5. Extractor and gas-worker saturation according to current tech and gas demand.
6. Zergling pairs at a configurable Larva cadence and strategic reserve, while protecting Drone growth.
7. Overlords before supply is exhausted, with the required buffer based on current supply, Eggs, and queued units.

The scheduler must understand that Larva are shared between Drones, Zerglings, and Overlords. A Queen does not consume Larva, but it does consume 150 minerals, 2 supply, and an available Hatchery-family production slot. No action is submitted if its cost is already reserved by another intent. A Drone selected for a build is excluded from mineral reassignment and every other builder lane for that frame.

Every blocked or deferred intent emits a stable reason code such as `insufficient-minerals`, `larva-unavailable`, `supply-reserved`, `producer-busy`, `builder-reserved`, `placement-unavailable`, or `awaiting-authoritative-result`.

## Queen role and assignment doctrine

Every observed Queen receives one explicit role in the runtime assignment ledger:
- **Inject anchor:** assigned to one completed Hatchery/Lair/Hive; inject that town hall whenever energy, range, ability, target, buff/cooldown, and action legality allow.
- **Creep frontier:** not assigned to Inject; advances creep from verified tumor placement/vision and safe pathing.
- **Mobile reserve:** held for defense, transfusion, or reassignment when the frontier or base is threatened.

Assignments persist across observations and are reconciled when Queens or town halls die, morph, become unavailable, or are no longer visible. An Inject Queen is not silently borrowed for creep spread. Inject completion is reconciled from authoritative Hatchery buff evidence; duplicate submissions are prevented by an FSM_API-owned pending-action lifecycle.

The first production slice may use one Inject anchor per completed town hall. Creep-frontier roles become active only when the Queen's relevant ability and placement semantics have been resolved from game data and a safe tumor-placement path exists.

## Expansion and scouting

- Select a natural expansion from verified map/mineral-line geometry; reserve its builder and resources only after a candidate is selected.
- Start the Hatchery at the earliest legal, economically safe opportunity. Do not wait for the first Zergling pair merely because the old opener did.
- Zerglings patrol routes that increase enemy/base vision while avoiding pointless repeated paths and preserving a defensive fallback.
- Overlords scout and screen from the bot's half of the map by default. Crossing the map requires an explicit later-game mission or emergency policy; do not expose the early Overlord fleet to needless losses.

## Creep telemetry and frontier optimization

Record a periodic, reproducible snapshot with:
- estimated creep-covered playable-area fraction and the exact sampling method;
- covered sample count / valid playable sample count;
- tumor count and observed tumor tags;
- frontier distance/extent and growth since the previous sample;
- Queen role, energy, assignment, and last action result;
- map/game-loop identity and sampling interval.

Coverage is an estimate from available SC2 visibility/creep evidence, not a claim of pixel-perfect ground truth. Keep the method and sample resolution stable between runs so matches can be compared. Optimize for coverage growth and useful map control, not just raw tumor count.

## Lair, Overseer, and Contaminate doctrine (later phase)

After the economy and Queen loop are reliable:
- schedule Lair/Hive upgrades with explicit tech prerequisites and resource/supply reservations;
- morph Overseers from eligible Overlords only when the upgrade/morph is legal and the home-side scouting/supply plan remains healthy;
- rank enemy structures by strategic value, visibility, approach risk, and expected Contaminate impact;
- send an Overseer on a bounded infiltration route, cast Contaminate only when target/ability/energy legality is authoritative, then withdraw and resume scouting while energy regenerates;
- measure successful casts, disable duration, escape/survival, and repeat-mission value.

Do not implement blind harassment loops or claim Contaminate success without observing authoritative action/target evidence. Mission planning must include retreat and recovery, not just entry.

## First live acceptance gate

A controlled match must demonstrate all of the following from one correlated game-loop trace:

1. Spawning Pool construction is observed and completes.
2. On the first observation where the Pool is complete, with at least 150 unreserved minerals, an idle completed Hatchery-family producer, and 2 available supply, the Queen order is submitted in that same game loop.
3. The Queen training order is observed on the Hatchery; Queen creation is reconciled from the resulting unit.
4. Drone production continues during Pool construction and resumes after the Queen reservation without double-issuing Larva commands.
5. The Extractor is started with a distinct, safely reserved Drone and gas workers are assigned only after completion.
6. Zergling pairs recur at the configured cadence without starving Drone growth or causing a supply block.
7. Expansion is initiated when the site, resources, and builder guards pass; no other controller steals its builder or reserved minerals.
8. Every rejected, unresolved, or deferred action has a reason-coded trace and bounded retry/reconciliation behavior.

Source build/tests prove code correctness only. Live acceptance requires actual LocalHost match evidence. Until that evidence exists, this capability remains experimental.

## Branch and dependency policy

All implementation stays on `development`. Preserve the two-branch policy: do not create branches, change `master`, publish NuGet packages, or unfreeze NuGet. Use the existing Workshop stack and FSM_API for lifecycle authority.
