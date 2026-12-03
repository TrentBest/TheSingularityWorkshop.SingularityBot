# Terran kitchen-sink progression

This document records the first executable slice of the Terran kitchen-sink effort. It is intentionally explicit about what is implemented versus what still needs to be connected and verified in a live match.

## Implemented in the current development slice

- Terran combat-unit expertise and FSM capability registrations now include Marine, Marauder, Reaper, Ghost, Hellion, Hellbat, Widow Mine, Siege Tank modes, Cyclone, Thor, Viking modes, Medivac, Liberator modes, Raven, Banshee, and Battlecruiser.
- A sequential tech-structure controller admits Factory, a third Barracks after the existing second Barracks completes, Engineering Bay, Bunker, Starport, Armory, Ghost Academy, Fusion Core, Missile Turret, and Sensor Tower.
- Structure construction is gated by observed completed prerequisites, observed resource affordability after infrastructure reservations, an available SCV, and SC2 placement-query acceptance. One construction worker is owned at a time.
- A Medivac production controller requests up to two Medivacs only after a completed Factory and Starport are observed.
- Medivac support keeps transports near injured biological units for native automatic healing and escorts slower valuable ground units.
- Critically injured, transportable ground units under visible enemy pressure are selected for evacuation. The Medivac approaches, attempts afterburners near pickup range, attempts the load, and then routes observed passengers to a town hall outside the visible enemy threat envelope before attempting an unload.
- Training, transport, and support decisions are logged. A submitted command is not treated as proof of acceptance; live observations remain the authority for production orders, passenger state, and structure completion.

## Deliberate boundaries

This slice does **not** yet claim that every Terran unit or upgrade is being produced/researched. Unit registration is not production. The next implementation steps are:

1. Build and attach the correct Tech Labs and Reactors to Barracks, Factory, and Starport.
2. Add a general roster-production scheduler for Factory and Starport units, preserving the Marine production priority and the desired three-Barracks line.
3. Add an upgrade/research scheduler with observed completion evidence, including infantry weapons before infantry armor, Combat Shield, Stim, and the remaining Terran upgrades.
4. Add the missing mode/ability controllers for Siege Tanks, Hellbats, Vikings, and Liberators, plus Banshee and Cyclone tactical roles.
5. Validate Medivac pickup, afterburner timing, passenger tracking, safe drop, healing range, and transport action acceptance in ServerSC2 before tuning policy.
6. Expand bunker/turret/tank coverage from the starting base to the forward sectors and mobile Command Center network.

## Live-match acceptance criteria

A match is not considered to have the kitchen sink online until diagnostics show:

- The requested tech structures are observed complete, not merely requested.
- At least one unit from each enabled production family is observed produced.
- Upgrade orders are observed and their completion is confirmed from match data.
- Medivac train orders, passenger tags, load/unload outcomes, and afterburner attempts are correlated with SC2 action results and subsequent observations.
- No production controller repeatedly submits the same order while waiting for evidence.
- The army remains capable of continuing Marine production while support units and upgrades are added.
