# SingularityBot launcher failure

- Run: `20261224T070102628Z-zerg`
- Requested trainer: Zerg
- Failed stage: Launch local match
- Source branch: `development`
- Source commit: `920631ad53ecbf8e5a18f21e43f4223cf6946be6`
- Outcome: `StoppedOrFailed`

## Error

`System.ArgumentException: Unsupported runner mode 'zerg.queen.v1'. Currently selectable: terran.marine.v1, zerg.zergling.v1, protoss.zealot.v1. (Parameter 'modeId')`

## Diagnosis

The Zerg trainer launcher explicitly requests `--mode=zerg.queen.v1`. The mode appears in `BotModeCatalog`, but the runner's compiled mode configuration and definition factory do not register it:

- `BotMatchConfiguration.ForMode()` accepts `zerg.zergling.v1`, not `zerg.queen.v1`.
- `BotDefinitionCatalog.CreateForMode()` accepts `zerg.zergling.v1`, not `zerg.queen.v1`.

The host rejects the mode while constructing the selected match configuration/definition. This happens before the SC2 match loop starts. It is a mode-registration integration defect, not an in-match Zerg strategy failure.

## Validation evidence

- Regression tests: 834 passed, 0 failed.
- LocalHost build: succeeded.
- SC2 match: not started; no gameplay result can be inferred.
- The PowerShell launcher captured this failure in `launcher-run.json`; this report makes the diagnosis directly readable without parsing a long console transcript.

## Corrective direction

Register a genuine compiled Queen-mode definition and matching match configuration, with tests covering catalog → configuration → definition selection. Do not silently redirect Queen mode to the Zergling opener; that would hide the mismatch and run the wrong strategy.
