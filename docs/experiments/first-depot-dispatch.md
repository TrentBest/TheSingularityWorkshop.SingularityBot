# First Supply Depot dispatch experiment

## Purpose

The current production controller uses a predictive, observation-driven dispatch rule. It estimates when the Supply Depot will become affordable, estimates the selected SCV's travel time, and reserves the worker when the two windows converge. The live mineral bank, accepted placement, worker state, prerequisites and SC2 action result remain authoritative.

A recent local match produced a first Supply Depot worker pull at approximately **11 seconds**. This is the initial measured candidate for comparison, not a fixed target, invariant or hard-coded delay. Preserve that run as the baseline and test earlier and later candidates. The planner must be allowed to conclude that another policy is better.

This is a controlled measurement exercise, not a prescribed build order. The goal is to optimize the complete opening rather than the Depot timestamp in isolation.

## Current implementation baseline

The current implementation in `Sc2OpeningBuilderController` and `OpeningConstructionSchedule` behaves as follows:

- The first observation establishes a wall-clock timestamp for diagnostics. Elapsed wall-clock time is not the dispatch gate.
- Mineral-bank observations feed a conservative income-rate estimator. Positive bank deltas update a smoothed rate; flat or negative deltas decay the estimate rather than being misclassified as income.
- The controller estimates the first loop at which the Depot cost plus explicit reserved minerals should be affordable.
- It estimates SCV travel loops from the selected worker's distance to the current staging candidate and the SCV movement speed in game data. The current distance calculation is straight-line distance: it is a proxy, not an SC2 pathing-distance or route-time measurement.
- Dispatch is considered when estimated arrival can converge with predicted affordability. The selected worker is reserved, but a cargo-bearing worker is allowed to finish its return and unload before receiving the construction move.
- SC2's placement response is authoritative. The staging candidate used for the forecast is not proof that the final placement is accepted.
- The actual Build command remains gated by the observed mineral bank, accepted placement, worker arrival and current game data.

The current helper uses a documented 22.4 game-loops-per-second conversion. Keep game loops as the primary coordinate in traces. If match speed metadata becomes available to this path, make the conversion explicit and sourced from the match rather than silently mixing wall-clock seconds and game loops.

The current worker ranking preserves an explicitly preferred handoff worker, then construction-crew membership, then empty-handed workers, then shorter straight-line distance and stable tag order. This is the baseline policy to measure, not a claim that the nearest or empty-handed worker is always optimal.

## Experimental controls

Change one independent variable per comparison. Keep map, opponent, race, game speed, starting conditions, bot commit, dependency commits and all other policy settings fixed. Record unavoidable match-to-match differences.

Do not change worker selection, dispatch timing, travel estimation, income forecasting and SCV production policy in the same run. That would not identify the cause of an improvement.

Preserve the exact policy/configuration version and observation trace for every run, including failed and slower candidates. Use paired runs and compare distributions rather than selecting the best single result.

## Candidate experiments

### A. Depot dispatch and arrival window

Treat the observed approximately 11-second pull as the control run. Sweep earlier and later dispatch/arrival windows around it. Keep worker ranking, travel estimator and production policy fixed during this sweep.

Record both the dispatch loop and site-arrival loop. Do not call the dispatch timestamp an arrival timestamp.

### B. Worker selection

Hold dispatch and estimation policies fixed. Compare one selection policy at a time:

1. Current production ranking.
2. Prefer an empty-handed eligible SCV.
3. Prefer a returning SCV, dispatching only after its cargo is unloaded.
4. Prefer the eligible SCV with the lowest SC2 pathing cost to the accepted Depot site.
5. Prefer the eligible SCV with the lowest predicted total opportunity cost, including travel and the mining cycle interrupted.

Do not assume the nearest worker is best. A cargo-bearing worker may need to unload; an empty-handed worker may be farther away but arrive sooner. Record the complete candidate set and rejection reasons.

### C. Travel-time estimator

Hold worker selection and dispatch policy fixed. Compare:

1. Straight-line distance divided by a measured/declared SCV movement-speed estimate (current proxy).
2. SC2 pathing distance divided by the same speed estimate.
3. An empirical route-time estimate derived from prior observed SCV movement on the same map and route class.

Record estimator inputs, confidence, prediction loop, actual arrival loop, query latency and stale/missing pathing results. Pathing distance is not itself travel time.

### D. Resource-arrival estimator

Hold worker policy and travel estimator fixed. Compare:

1. Current observed-bank/income-rate forecast.
2. Forecast affordability from a recent observed mineral-income rate with alternate smoothing/decay parameters.
3. Forecast affordability from per-worker route/service-cycle estimates, including cargo already in transit.

A forecast schedules a dispatch; it never authorizes construction. The actual observed bank and authoritative game-data cost remain the construction gate.

### E. Barracks worker handoff and SCV production

After the Depot is underway, predict its completion loop and schedule a Barracks worker's departure so arrival aligns with a valid placement opportunity. Include observed travel and placement uncertainty, and retain the live 150-mineral affordability gate.

Treat each SCV training order as a scheduled commitment. Test whether its completion would delay the Barracks worker, collide with the construction handoff, or prevent the Command Center from being free with the required minerals for the first eligible Orbital action. Record the exact constraint that blocks a training order and the counterfactual schedule without that constraint.

### F. Orbital and MULE economics

Compare the earliest feasible Orbital start with delayed alternatives. Earlier access to Orbital energy is a hypothesis, not proof of a better opening.

For MULE harvesting, model remaining lifetime in game loops. Do not issue a new mining trip unless the remaining lifetime covers the expected mining/return cycle plus a configurable safety buffer. Compare predicted and actual minerals delivered before expiry. Measure the economic value against the worker, production and resource commitments displaced.

## Fixed observation checkpoint: 20 seconds

At 20.0 seconds of match game time, emit or capture a read-only checkpoint containing:

- game loop and the conversion used to derive elapsed game seconds;
- mineral/vespene bank, used/cap supply, and current income/worker counts;
- every live SCV's tag, position, cargo, observed orders/target, assignment, reservation and worker-FSM state;
- candidate builder identity, candidate ranking and selection reason;
- candidate Depot placement, placement-query status, pathing result and travel estimate;
- predicted affordability loop, predicted arrival loop and their uncertainty/source;
- actual builder travel elapsed so far, if dispatched;
- first Depot dispatch, site arrival, affordability, build-command and observed completion loops when available;
- active construction/resource reservations and any action rejection;
- SCV training commitments, Barracks handoff forecast and Orbital eligibility/block reasons.

The checkpoint is a snapshot, not a command. It must not change the bot's decisions. If a milestone has not occurred by 20 seconds, record it as pending rather than filling in an estimate as an observed fact.

## Measurements

Report at minimum:

- builder candidate set, selected worker, selection loop, dispatch loop and site-arrival loop;
- first affordable loop, build-command loop and observed completion loop;
- predicted versus actual travel time and forecast error;
- resource forecast error and time waiting at site for affordability;
- mineral income and bank at the 20-second checkpoint;
- SCV time in mining, carrying, returning, unloading, travelling, building, idle and reserved states;
- minerals delivered or estimated opportunity cost, with derived quantities clearly labeled;
- supply-block duration, first Depot completion, first Barracks start/completion, SCV production continuity and downstream Marine production uptime;
- Orbital eligibility/start loop, energy, MULE cast loop, MULE trip duration and actual minerals delivered before expiry;
- rejected/stale commands, reassignment churn and reservation conflicts.

A faster Depot is not a win if it causes a longer resource drought, delays SCV production, increases idle builder time, starves Barracks/Marine production or delays the Orbital enough to reduce total economic output. Evaluate the complete opening.

## Determinism and evidence

Given the same normalized observation, policy version and configuration, the pure planning stage should produce the same candidate actions, scores, deadlines and reason codes. Keep side effects in the execution boundary. Hard feasibility constraints must not be overridden by desirability scores.

For each run retain:

- run ID, map, opponent/bot configuration, match speed and setup;
- exact bot and dependency commit SHAs;
- policy/configuration version and experiment variable;
- raw observation/diagnostic bundle and the 20-second checkpoint;
- worker assignment, reservation, order, position, cargo and route-phase history;
- resource bank, commitments, candidate action, score, hard constraints and block reasons;
- build progress, travel ETA/actual arrival, Orbital eligibility and action results;
- MULE lifetime, target patch, estimated cycle and actual delivered minerals;
- production/economic milestones and match outcome.

Use game loops as the primary time coordinate and seconds only as a display conversion. Preserve raw traces unchanged. Distinguish observed facts from predictions and derived values.

## Run sequence

1. Capture an unchanged baseline run with diagnostics enabled.
2. Preserve the complete raw diagnostic bundle and exact bot/dependency SHAs.
3. Capture the 20-second checkpoint.
4. Change exactly one experiment dimension and repeat under the same conditions.
5. Repeat enough paired runs to expose variance; do not declare a winner from one match.
6. Compare event loops and worker-cycle classifications using the same analysis version.
7. Only after evidence identifies a useful policy should it become the production default, with deterministic regression tests for the selected behavior.

## Evidence boundary

A successful build, unit test, successful launch or predicted checkpoint is not live-match proof. Only recorded local SC2 observations/replays can establish that workers arrived, structures completed, MULEs spawned, resources were delivered and the complete opening achieved its intended outcome.

The operator should provide the complete diagnostic bundle for each requested run, not screenshots alone: console output, opening trace, worker CSV, economy CSV/timeline and run metadata. Redact personal filesystem paths if needed, but do not remove game-loop values, unit tags, event names or policy settings.
