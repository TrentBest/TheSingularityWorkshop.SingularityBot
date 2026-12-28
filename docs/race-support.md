# Race support status

**Current runtime status — 2026-12-28**

Queen mode has been removed from the executable runtime. There is no `zerg.queen.v1` mode, compiled Queen definition, Queen opener, Queen production profile, or Queen-specific Inject/tumor controller. The Queen-only source files and their tests have been deleted. The old Queen implementation is not available to launch.

## Current executable slices

| Race | Selectable mode | Actual scope |
|---|---|---|
| Terran | `terran.marine.v1` | Existing Marine baseline. |
| Zerg | `zerg.zergling.v1` | Bounded Spawning Pool → first Zergling pair. Not a sustainable economy or complete Zerg strategy. |
| Protoss | `protoss.zealot.v1` | Bounded Pylon → Gateway → first Zealot. Not a sustainable economy or complete Protoss strategy. |

Other catalogue entries that are marked non-executable remain unavailable as gameplay strategies. A registered mode is not proof of a complete race implementation.

## Zerg launch contract

- `Run-SingularityBot-Zerg.cmd` and `Run-SingularityBot-ZergTrainer.cmd` use `--race=Zerg --mode=zerg.zergling.v1`.
- Mimic also selects `zerg.zergling.v1`, with `--mimic-workers-only`. The human controls construction, production, army, and tactics; the bot handles worker assignments and gas saturation.
- No launcher, profile, opener registry, or compiled-definition path may select `zerg.queen.v1`.
- Tests explicitly verify that Queen mode cannot be resolved or compiled.

## Verification boundary

A successful build or test run proves source correctness only. It does not prove that StarCraft II launched, that the Zergling opener executed, or that a match was won. The next live acceptance must inspect the actual LocalHost arguments, selected compiled definition, authoritative race, accepted Spawning Pool action, observed Pool completion, and observed Zergling pair.

The current Zerg capability remains experimental until the live match evidence supports broader claims. Expansion, sustained Drone/Overlord production, gas economy, scouting, static defense, army composition, and combat progression remain future work.
