# Mimic — human-led Zerg match capture

Mimic is the human-led training path for SingularityBot. The player makes the
construction, production, army, and tactical decisions in a real-time SC2 match;
SingularityBot's first bounded responsibility is maintaining mineral-worker
assignments.

## First playable slice

Launch `launchers/Run-SingularityBot-Mimic.cmd` from the development checkout.
The launcher:

- restores, tests, and builds the normal LocalHost;
- starts the existing local Zerg Queen-mode match on the selected map;
- enables SC2 real-time mode so the player can interact with the game;
- does **not** advance the Queen opener or issue automatic construction, army,
  or tactical actions;
- automatically produces Drones toward the 30-worker strategic target and
  Overlords when supply needs them, without reserving minerals for Queens;
- keeps the shared worker-to-mineral assignment planner active for Drones;
- assigns up to three Drones to each completed Extractor, counting gas workers
  you assigned manually toward the same saturation target; if you deliberately
  pull a managed gas worker away, automatic replacement pauses for that Extractor
  until you manually assign a Drone back to gas;
- writes the ordinary run evidence and binary event timeline.

The worker manager owns Drone/Overlord production, mineral reservations, and gas
assignments. A Drone with a non-mineral order is not overwritten, so player-issued
construction, movement, and other orders remain in control. Gas assignments are
released if you issue a different order or the Extractor disappears. Queens,
Zerglings, upgrades, buildings, and army tactics remain under human control.

## Captured evidence

The Mimic observation recorder adds event records when it first sees a friendly
structure, when a structure crosses a progress quartile, or when a friendly
unit's observed order changes. The existing binary unit snapshots also retain
unit type, tag, position, health, build progress, energy, and observed order
ability/target information.

This is deliberately observation-based. It records what SC2 confirms happened,
not an unverified claim about the player's intended action. A later strategy
authoring pass can interpret the event sequence into higher-level intent:

- establish or relocate a base;
- place a structure relative to a ramp, mineral line, geyser, or choke;
- reserve and dispatch a worker;
- choose production and upgrade priorities;
- stage or deploy an army;
- establish creep, transport, or Nydus infrastructure.

## Learning pipeline

1. **Capture:** play a match naturally; retain the source commit, map, game-loop
   timeline, resource snapshots, observed orders, and structure placements.
2. **Interpret:** cluster low-level observations into intent records with
   prerequisites, resource conditions, map-relative geometry, and outcomes.
3. **Replay:** run the interpreted strategy in a controlled match and compare
   observed milestones against the human recording.
4. **Optimize:** adjust worker dispatch timing, travel routes, resource reserves,
   placement candidates, and production windows while preserving the strategy's
   intent.
5. **Share:** export the resulting strategy as a versioned, editable definition
   so other players can teach the bot their own preferred style.

## Current boundaries

- The first launcher is Zerg-only and local-match-only.
- SC2 real-time mode is enabled for human interaction; it is not the accelerated
  non-realtime trainer.
- The first local acceptance run must verify that mouse/keyboard orders from the
  visible SC2 client are accepted while the API participant is connected. CI can
  validate compilation and launcher wiring, but cannot prove interactive input
  on the operator's desktop.
- The bot's autonomous authority is limited to Drone/Overlord production and
  worker resource assignments.
- Explicit human-input provenance, high-level intent extraction, strategy replay,
  and optimization are future increments.
- A clean launcher exit is not proof of a won match. Use the captured run evidence
  to assess whether the player and worker manager completed the intended session.

The long-term target is not a macro script that blindly copies timestamps. It is
a strategy model that can preserve a player's goals while improving execution.
