# Tactical spatial reasoning: spacing and platforms

The spatial foundation now includes reusable terrain topology, formation-spacing measurements and doctrine-weighted platform scoring. These services return facts and scores; they do not issue SC2 commands or choose strategic intent.

## Pathing regions and boundaries

`SpatialTopology.Build` extracts four-connected walkable regions from the cached SC2 pathing grid. Diagonal-only contact does not create a connection. Each region includes a cell count, optional raw terrain-height range, and ordered directed grid-edge contours in world coordinates. Contours are oriented with walkable space on the left; enclosed blocked areas are represented by inner contours.

These are actual pathing-cell boundaries, not the rectangular sector perimeter. They are suitable as geometric source data for later edge-following and platform analysis. They are not yet calibrated cliff edges or platform boundaries: a connected pathing region may contain multiple elevations joined by a ramp, and no transition or platform segmentation is inferred yet. Raw height bytes remain encoded values; do not treat their difference as world-unit elevation without a verified conversion.

## Formation spacing against area damage

`FormationSpacing.Evaluate` treats each friendly unit as a possible impact center and reports the worst-case number of friendly units within a supplied splash radius. A formation is single-hit-only when every unit is farther than that radius from every other unit. The radius comes from the weapon/effect data selected by the caller; the service does not hard-code Siege Tank splash values.

`FindMostSeparatedPosition` chooses the candidate location farthest from the nearest other formation member. The caller must first filter candidates for pathability, map bounds, collision, threat, and movement feasibility. A tactical controller can use the score to spread a group, let a struck unit withdraw, and later rejoin when conditions allow.

## Retreat destination selection

`RetreatDestinationPlanner.Select` ranks a caller-supplied set of candidate points using same-observation friendly and enemy positions. It first maximizes distance to the nearest observed enemy, then minimizes distance to the nearest friendly unit, then minimizes travel distance. It requires observed enemy evidence but permits an empty friendly-support set; in that case enemy separation is still scored and friendly distance remains positive infinity. Invalid current positions, out-of-bounds candidates, non-finite points, and a candidate identical to the current position are rejected.

The planner has two entry paths. The candidate-list overload ranks caller-supplied pathable points. The topology overload locates the unit's current four-connected pathing region and derives candidates from that region's pathing-cell centers before applying the same ranking. It therefore excludes disconnected regions and blocked cells represented in the pathing raster.

This is a stronger geometric constraint, not a complete movement guarantee. Cell-center connectivity does not account for unit footprint, terrain-cost preference, dynamic blockers, threat exposure along the route, or mobility-specific pathing. Callers must ensure observations are current and that the selected destination is valid for the moving unit.

## Platform assessment

`PlatformProfile` accepts measured:
- number of distinct access routes;
- elevation advantage;
- open-area fraction;
- tightest choke width;
- directness of the enemy approach.

Continuous features are normalized to [0,1]. `PlatformReasoning.Assess` combines them using caller-supplied doctrine weights. The included defensive Terran weights are an initial policy, not a claim that one weighting is universally optimal.

Direct approach is a weighted prior, not a guaranteed opponent behavior. The service does not discover routes, measure terrain, infer elevation, or identify choke points itself. SC2 pathing, placement, and terrain-height grids are cached as `SpatialTerrain`; `SpatialTopology` now provides connected pathing regions and contours as an initial derived layer. Route connectivity between platforms, choke extraction, calibrated elevation comparisons, and platform cataloguing are still unimplemented.

## Bridge doctrine and seven-layer composition

A doctrine can use platform assessments to select likely approach routes and defensive platforms. It can then assign observation/fallback roles to small scouts and prepare the main force's engagement geometry. The platform and spacing services remain reusable: neither knows what a bridge, Siege Tank, Marine, Thor, scouting group, or defensive doctrine is.

Damage distribution and target selection are separate combat concerns. Spacing reduces the number of friendly units exposed to one area strike; Siege Tank target assignment should separately avoid redundant overkill and distribute shots across valuable targets. Thor weapon selection and target priority likewise belong in combat evaluation backed by game data.

## Boundaries

The retreat path is now partially integrated into the live behavior-intent pipeline. Before the mobile action adapter runs, `SingularityBot` resolves `RetreatToSafety` and `MoveAwayFromTarget` intents using the current frame's visible friendly/enemy contexts, cached pathing topology, and playable bounds. Successful selections populate the explicit tactical destination carried into action translation. Missing topology, missing visible evidence, invalid positions, or an unpathable current cell clear the destination so the adapter fails closed. Flank destination planning, unit-footprint path validation, dynamic obstacle handling, route threat scoring, and full in-game replay validation remain outstanding.
