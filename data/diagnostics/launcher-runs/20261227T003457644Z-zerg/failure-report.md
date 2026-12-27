# SingularityBot launcher failure

- Run: 20261227T003457644Z-zerg
- Requested trainer: Zerg
- Failed stage: Regression tests
- Source branch: development
- Source commit: d8620b3a51764aeb49df88aa4e686123c28bb754
- Started (UTC): 2026-12-27T00:34:57.6447578Z
- Failed (UTC): 2026-12-27T00:37:19.6054955Z
- Exception type: System.Management.Automation.RuntimeException

## Error

Regression tests failed; LocalHost was not launched. Exit code: 1

## PowerShell error record

Regression tests failed; LocalHost was not launched. Exit code: 1

## Script stack trace

at Invoke-NativeChecked, <LOCAL_PATH>\tools\Run-LocalMatch.ps1: line 81
at <ScriptBlock>, <LOCAL_PATH>\tools\Run-LocalMatch.ps1: line 176

## Interpretation

This report records the launcher failure only. A failure during mode selection or host initialization is not evidence that a StarCraft II match started.
