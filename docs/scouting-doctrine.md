# Scouting jobs and progressive map control

## Intent

Scouting is work assigned to units, not a fixed rally point. The Intelligence advisor publishes Scout jobs; the strategic planner reserves a live friendly unit and a world-space objective; the validated executor translates accepted work into movement. A Marine should advance toward an assigned observation objective, complete it, and receive the next unvisited objective.

The opening force must not wait at the Barracks to form a decorative group before contributing information. Marines are individually useful sensors. As their numbers grow, they should spread across distinct objectives and progressively extend the observed area toward the opponent.

## Current implementation

The current vertical slice:

1. \`ScoutingAdvisor\` considers every live, visible Marine with a usable weapon profile. SCVs are not eligible.
2. It retains each Marine's current objective until arrival, records completed objectives as visited, and assigns distinct unvisited objectives.
3. Objectives include visible neutral intelligence objects, remote visible enemy structures outside a 12-world-unit radius of the known enemy start (tagged as investigation leads, not confirmed proxies), and a 3x3 pattern of nine interior observation waypoints in each map sector, including the friendly side. Sectors containing remote enemy structures are prioritized so Marines investigate newly discovered forward buildings before resuming the ordinary sweep. Sectors are swept one at a time from the starting area toward the enemy side; a waypoint is completed only after arrival and, when the SC2 visibility layer is available, current visible-state confirmation.
4. The advisor publishes one Intelligence-owned \`StrategicJobKind.Scout\` posting per assigned Marine.
5. \`StrategicPlanner\` reserves the unit and parses the target. \`StrategicScoutActionExecutor\` checks the assignment against map bounds, terrain and connected pathing before emitting a Move action.
6. The same accepted reservations are excluded from the old Marine rendezvous/patrol movement path, preventing two controllers from issuing competing movement orders.

The old four-Marine rendezvous is no longer the intended scouting behavior. A Marine assigned to a Scout job should move to its objective instead of waiting for a group to assemble.

## Proxy-denial doctrine

The first strategic reconnaissance objective is to discover and report enemy proxy construction before it can become a surprise attack or hidden production base.

The intended sweep is:

1. Secure the friendly side and the routes leaving the starting area.
2. Advance through adjacent sectors toward the enemy side, assigning separate Marines to distinct sectors or observation points.
3. Inspect likely proxy locations, concealed build pockets, alternate approaches and forward production areas. Do not assume the opponent's main base is the only place where structures can exist.
4. Preserve the observation evidence: unit/structure identity, owner, type, location, first-seen game loop, visibility provenance and last-seen state.
5. When an enemy structure or builder is discovered outside the expected base footprint, raise a proxy investigation/response job. Do not silently treat an unclassified structure as harmless.
6. Continue expanding map control while maintaining enough coverage to detect new construction and enemy movement.

Proxy detection is an evidence problem, not merely a movement destination. A Marine reaching a waypoint does not prove every tile in that sector was inspected. The 3x3 waypoint pattern is a coarse coverage scaffold, not a tile-complete guarantee. The next reconnaissance increment must add persistent per-cell coverage evidence, enemy structure classification relative to known base locations, and a durable proxy alert/job lifecycle. Until those pieces are implemented and tested, the bot must not claim that a sector is fully cleared of proxies.

## Safety and arbitration

- Only live, visible, friendly units may receive movement jobs.
- A unit receives at most one accepted strategic reservation in a frame.
- Invalid, disconnected or unpathable destinations fail closed; the executor does not replace them with an unvalidated direct attack order.
- Scout jobs are owned by the Intelligence advisor. Other advisors cannot overwrite or withdraw them.
- Job submission is not proof of movement completion. Arrival is reconciled from a later observation.
- Local combat gets first refusal: a scout pauses its sector movement when the combat planner identifies a local threat or a concrete combat response. Distant visible contacts do not automatically pull scouts off their route. The scout remains reserved from legacy rally movement while combat owns that frame.

## Acceptance tests still required

- Every eligible Marine receives a distinct Scout job while SCVs and dead/invisible units do not.
- A Marine retains its objective until observed arrival, then receives a different unvisited objective.
- Multiple Marines advance without a shared rendezvous order or conflicting movement commands.
- Disconnected and unpathable objectives are withheld and cause a safe reassignment rather than a permanent stuck job.
- Enemy structures outside known base footprints create proxy evidence and an actionable investigation job.
- Sector progression waits for all nine observation waypoints in that sector to be visibly confirmed; it still does not claim every tile is clear.
- A recorded-observation replay demonstrates a proxy discovered before the opponent's main-base approach.

A passing unit test or successful build proves only the exercised software contract. Proxy denial and progressive map control require recorded-observation and live-match evidence.
