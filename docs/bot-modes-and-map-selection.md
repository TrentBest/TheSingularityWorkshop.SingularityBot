# Bot modes and map selection

A map/experience selects a bot mode as its **What**. A portable `BotDefinition` stores the stable `modeId`; the runtime resolves that ID against the authoritative in-game `RaceActual`. Race is not inferred from the mode, and a mismatched or missing selection fails closed. A race with one registered mode still uses an explicit mode ID.

## Registered modes

Only entries in this table are registered in `BotModeCatalog`. A mode's presence in the catalogue does not, by itself, mean its complete strategy is implemented or verified in a live match.

| Race | Mode | Primary unit | Mode ID | Current boundary |
|---|---|---|---|---|
| Terran | Marine Mode | Marine | `terran.marine.v1` | Existing Terran runtime |
| Terran | Marauder Mode | Marauder | `terran.marauder.v1` | Selection metadata; dedicated production/tactics pending |
| Protoss | Zealot Mode | Zealot | `protoss.zealot.v1` | Bounded Pylon → Gateway → first Zealot opener |
| Protoss | Stalker Mode | Stalker | `protoss.stalker.v1` | Selection metadata; production/tactics pending |
| Zerg | Zergling Mode | Zergling | `zerg.zergling.v1` | Bounded Spawning Pool → first Zergling-pair opener; live-match acceptance remains unverified |

**Queen is not a registered mode.** There is no `zerg.queen.v1` entry in `BotModeCatalog`, `Sc2RaceProductionProfileCatalog`, or `OpeningCatalog`. Do not request, load, select, or substitute a Queen configuration. A future Queen mode must be implemented and registered across those catalogues, with tests and a validated production/control path, before any map or configuration can select it.

The primary unit names the central force and strategic identity; it is not an exclusive unit whitelist. Supporting units, workers, production structures, upgrades, and race-specific mechanics remain available only where the selected strategy has implemented and validated them.

## Production profiles

The production profile catalogue currently contains:

- `terran.marine.v1`: Marine from Barracks.
- `zerg.zergling.v1`: Zergling from Larva, gated by a completed Spawning Pool; one accepted Larva order produces a pair.
- `protoss.zealot.v1`: Zealot from Gateway, gated by a Pylon and positive Gateway-power evidence.
- `protoss.stalker.v1`: Stalker from Gateway, gated by a Pylon, Cybernetics Core, and positive Gateway-power evidence.

At `OnStart`, each selected profile resolves its target unit, producer, costs, food requirement, and required prerequisite unit types against the match's authoritative `ResponseData`. Missing or ambiguous data fails closed and is written to diagnostics. Numeric unit and ability IDs are not hard-coded in these profiles. No Queen production profile exists.

## Zergling opener

The `zerg.zergling.v1` mode has a narrowly scoped runtime connected to SC2 frame, action-result, and placement-query callbacks. It resolves Drone, SpawningPool, Zergling, Larva, and the Spawning Pool build ability from match `ResponseData`. It generates candidate sites around the observed Hatchery, asks SC2 to validate them with `RequestQueryBuildingPlacement`, and emits a build command only at an approved site using the same queried Drone. It then waits for a visibly completed self Spawning Pool before issuing a Larva production order. Zergling production is serialized to one Larva command at a time; the pending producer is held until matching Egg evidence is observed or an explicit rejection/death resolves it. The progress reconciler counts one matching Egg order as two Zerglings.

This is an experimental, bounded opener—not a complete Zerg strategy. Sustainable economy, expansion, scouting, defense, supply management, combat control, and Queen progression are outside its current scope. The opener has not yet passed the required fresh local SC2 acceptance run. Do not report it as playable until evidence shows a Spawning Pool build action, completed Pool observation, and Zergling train action.

## Selection and launch rules

- The standard Zerg launcher explicitly passes `--race=Zerg --mode=zerg.zergling.v1`.
- If a host receives `--race=Zerg` without an explicit mode, `BotMatchConfiguration.DefaultModeForRace` resolves it to `zerg.zergling.v1`.
- An explicit unknown mode, including `zerg.queen.v1`, is rejected before host connection; there is no fallback to another race or mode.
- The default no-argument bot remains the compiled Terran Marine mode.
- A portable `BotDefinition` must have a race, mode ID, strategy profile, runtime manifest, and opening whose identities agree.

The selected experience's trusted definition is composed locally from registered components. A web repository is not a runtime MicroBundle source.
