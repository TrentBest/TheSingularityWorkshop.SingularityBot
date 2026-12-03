# Terran kitchen-sink progression

This document records the first executable slice of the Terran kitchen-sink effort. It is intentionally explicit about what is implemented versus what still needs to be connected and verified in a live match.

## Implemented in the current development slice

- Terran combat-unit expertise and FSM capability registrations now include Marine, Marauder, Reaper, Ghost, Hellion, Hellbat, Widow Mine, Siege Tank modes, Cyclone, Thor, Viking modes, Medivac, Liberator modes, Raven, Banshee, and Battlecruiser.
- A sequential tech-structure controller admits Factory, a third Barracks after the existing second Barracks completes, Engineering Bay, Bunker, Starport, Armory, Ghost Academy, Fusion Core, Missile Turret, and Sensor Tower.
- Structure construction is gated by observed completed prerequisites, observed resource affordability after infrastructure reservations, an available SCV, and SC2 placement-query acceptance. One construction worker is owned at a time.
- A Medivac production controller requests up to two Medivacs only after a completed Factory and Starport are observed.
- A specialist production scheduler attempts one of each supported Reaper, Marauder, Ghost, Hellion, Widow Mine, Siege Tank, Cyclone, Thor, Viking, Liberator, Banshee, Raven, and Battlecruiser unit when the required producer, add-on, prerequisite, resources, and supply are observed. Existing Marine production remains the higher priority.
- An upgrade research scheduler discovers upgrade data from the match, confirms completed upgrades through the raw player upgrade-ID list, and prioritizes infantry weapons before infantry armor, then Stimpack, Combat Shield, Concussive Shells, and the remaining upgrades whose research buildings are mapped.
- A mode controller switches Siege Tanks, Hellions/Hellbats, Vikings, and Liberators according to visible ground/air threat context. It waits for mode-transition evidence and logs action acceptance/rejection.
- Medivac support keeps transports near injured biological units for native automatic healing and escorts slower valuable ground units.
- Critically injured or high-value transportable ground units under visible enemy pressure are selected for evacuation; concentrated nearby threats can trigger rescue even before a valuable unit is critically damaged. The Medivac approaches, attempts afterburners near pickup range, attempts the load, and then routes observed passengers to a town hall outside the visible enemy threat envelope before attempting an unload.
- Training, transport, and support decisions are logged. A submitted command is not treated as proof of acceptance; live observations remain the authority for production orders, passenger state, and structure completion.

## Deliberate boundaries

This slice still does **not** claim that every Terran unit, upgrade, or tactical role is fully online. The code now attempts the main production and research paths, but the following require further implementation or match evidence:

1. Validate that every game-data upgrade maps to the correct research building and that all prerequisites, especially add-ons and Armory gates, are honored.
2. Add dedicated tactical roles for Banshees, Cyclones, Ravens, Thors, and Battlecruisers beyond producing and grouping them.
3. Validate Medivac pickup, afterburner timing, passenger tracking, safe drop, healing range, and transport action acceptance in ServerSC2 before tuning policy.
4. Expand bunker/turret/tank coverage from the starting base to forward sectors and the mobile Command Center network.
5. Add explicit army composition and force-allocation policy after the bot proves that it can build, research, and operate the roster.

## Live-match acceptance criteria

A match is not considered to have the kitchen sink online until diagnostics show:

- The requested tech structures are observed complete, not merely requested.
- At least one unit from each enabled production family is observed produced.
- Upgrade orders are observed and their completion is confirmed from match data.
- Medivac train orders, passenger tags, load/unload outcomes, and afterburner attempts are correlated with SC2 action results and subsequent observations.
- No production controller repeatedly submits the same order while waiting for evidence.
- The army remains capable of continuing Marine production while support units and upgrades are added.
