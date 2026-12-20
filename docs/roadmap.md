# Roadmap

The shortest path to a bot that actually completes a local StarCraft II match remains the priority. Do not let editor polish, generalized strategy tooling, neural policy, ladder operations or additional races displace the first playable Terran economy.

## Evidence status (2026-12-20)

The current `development` head is `878835a49fa591e76f381226427491b40dbf7514`. It includes the Windows development-updater root-resolution fix and the preceding documentation/Pages workflow alignment. Exact-head GitHub Actions evidence is green:

- [Build](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/actions/runs/50565672859) — successful.
- [Sith Policy](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/actions/runs/50565672821) — successful.
- [Studio Windows Build](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/actions/runs/50565672861) — successful.

The Pages workflow at `.github/workflows/pages.yml` is push-enabled for qualifying documentation/experience changes on `development`, and also supports manual dispatch. It stages the documentation and Forge/Operations Deck assets, builds the site, stamps and validates Jazz Hands/source provenance, uploads the Pages artifact, and delegates deployment to the pinned CiAi reusable workflow. The last observed successful Pages run before this roadmap refresh was [Publish documentation #181](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/actions/runs/50563785811), for source `bf00f3e4416560e96713cb26762a946d2e948304`. This document update is intended to trigger a fresh push-driven publication; its deployment must be verified from the resulting workflow run rather than assumed.

The local gameplay proof remains the critical next gate. The earlier operator capture reached game loop 2815 and produced a Marine before unresolved enemy-start geometry caused a rally-controller failure. The fail-closed guard and regression coverage have since been added, but a controlled rerun is still required. No terminal match result, win, replay agreement, authoritative hosted completion, or ladder readiness is claimed.

The current race work is staged: Terran remains the established regression baseline; Zerg and Protoss have bounded experimental openers and are not Random/Custom selection-eligible. The race-Trainer and manifest-derived production architecture is tracked in [issue #32](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/issues/32). The latest operator observations on Terran expansion, gas, MULE routing and technology utilization are captured separately in [issue #30](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/issues/30); its evidence-first follow-up must not displace the current staged Zerg work in [issue #29](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/issues/29).

## Evidence levels

1. **Implemented** — source contains the behavior.
2. **Regression-tested** — automated tests exercise the behavior and its failure boundaries.
3. **CI-verified** — the exact candidate SHA has complete, successful required workflow evidence, observable through [CiAi](ciai-evidence.md).
4. **Match-verified** — a local SC2 match/replay demonstrates observed state transitions, action results, movement and arrival, and the intended outcome.
5. **Release-authorized** — the owner explicitly authorizes promotion/publication/release for the exact candidate. CI or model output never supplies this authorization.

## Immediate next steps

1. Run the Windows Assistant baseline launcher against the current `development` source and preserve its exact-run diagnostics/evidence handoff.
2. Inspect the resulting evidence before changing Terran behavior; if the fail-closed `MarineScout: SpawnUnresolved` outcome is confirmed, record it and proceed to the next map/start-resolution gate rather than inventing a spawn.
3. Continue the staged Zerg Trainer/doctrine work while preserving the Terran baseline; keep experimental race selection fail-closed.
4. Use measured match telemetry to prioritize the next production/expansion/MULE change; do not implement the whole Terran tech tree from anecdotal observations alone.
5. Keep the Operations Deck honest about illustrative versus live data and keep its Pages artifact provenance tied to the exact source SHA.

## Publication and branch policy

- Work on `development`; keep exactly `master` and `development` as the long-lived branches.
- Qualifying documentation and experience changes pushed to `development` automatically trigger the configured Pages workflow. Verify the build and deployment run.
- Do not merge to `master`, publish NuGet, or claim ladder readiness without the required owner authorization and evidence.
- Keep changes small, source-backed and regression-tested. Never reset, stash, discard, or overwrite local operator work.
