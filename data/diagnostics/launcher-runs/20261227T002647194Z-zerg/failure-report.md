# SingularityBot launcher failure

- Run: 20261227T002647194Z-zerg
- Requested trainer: Zerg
- Failed stage: Regression tests
- Source branch: development
- Source commit: b91a96fb9d484066226ada906f905ec89aca5232
- Started (UTC): 2026-12-27T00:26:47.2076118Z
- Failed (UTC): 2026-12-27T00:29:11.9757331Z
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
