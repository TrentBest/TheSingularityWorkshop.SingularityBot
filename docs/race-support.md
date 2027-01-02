# Race support status

**Current runtime status — 2027-01-01**

Queen mode remains unavailable as a selectable opener: there is no selectable `zerg.queen.v1` mode, compiled Queen definition, or Queen opener. A data-driven Queen production profile now exists as a translation primitive, but it is not yet wired into the live Zerg macro scheduler. However, the current Zerg runtime now includes a bounded, standalone Queen Inject action lane after the Zergling opener completes. Do not describe Queen-specific runtime behavior as entirely absent.

## Current executable slices

| Race | Selectable mode | Actual scope |
|---|---|---|
| Terran | `terran.marine.v1` | Existing Marine baseline. |
| Zerg | `zerg.zergling.v1` | Bounded Spawning Pool → first Zergling pair, followed by a standalone Queen Inject lane when authoritative Queen, ability, target metadata, and buff identities resolve. Not a sustainable economy or complete Zerg strategy. |
| Protoss | `protoss.zealot.v1` | Bounded Pylon → Gateway → first Zealot. Not a sustainable economy or complete Protoss strategy. |

Other catalogue entries marked non-executable remain unavailable as gameplay strategies. A registered mode is not proof of a complete race implementation.

## Zerg launch and Inject contract

- `Run-SingularityBot-Zerg.cmd` and `Run-SingularityBot-ZergTrainer.cmd` use `--race=Zerg --mode=zerg.zergling.v1`.
- Mimic also selects `zerg.zergling.v1`, with `--mimic-workers-only`. The human controls construction, production, army, and tactics; the bot handles worker assignments and gas saturation.
- No launcher, profile, opener registry, or compiled-definition path may select `zerg.queen.v1`.
- After the bounded opener completes, the host may enable `ZergQueenInjectController` only when the Queen unit, unique Inject ability, unit-target metadata, and Inject buff are resolved from game data.
- The Inject lane issues at most one pending command, waits for the authoritative Hatchery buff to confirm completion, and applies a bounded retry delay after rejection or timeout. Missing or ambiguous game data fails closed.
- **Architecture debt:** `ZergQueenInjectController` currently keeps its lifecycle in local string/boolean/tag fields. It is not yet an FSM_API-backed lifecycle and must be migrated under the FSM State Authority Charter before this lane is considered architecture-complete. Keep SC2 observations, tags, ability/buff identities, and action-result correlation as context/evidence; FSM_API must own the lifecycle.
- The Queen production profile resolves Queen training from an idle Hatchery/Lair/Hive producer and requires a completed Spawning Pool; it uses authoritative unit ability, mineral, and supply facts. It is not yet connected to the live Zerg runtime, does not arbitrate same-loop resources against other controllers, and does not prove a Queen is trained.
- The Inject lane is not a Queen production engine, creep/tumor strategy, or general Zerg economy.

## Verification boundary

A successful build or test run proves source correctness only. It does not prove that StarCraft II launched, that the Zergling opener executed, that an Inject buff appeared in a live match, or that a match was won. Live acceptance must inspect the actual LocalHost arguments, selected compiled definition, authoritative race, accepted Spawning Pool action, observed Pool completion, observed Zergling pair, and (when enabled) the Queen Inject action result and observed Hatchery buff.

The Zerg capability remains experimental until controlled live-match evidence supports broader claims. Sustainable Drone/Overlord production, gas economy, scouting, creep expansion, Nydus operations, static defense, army composition, and combat progression remain future work.
