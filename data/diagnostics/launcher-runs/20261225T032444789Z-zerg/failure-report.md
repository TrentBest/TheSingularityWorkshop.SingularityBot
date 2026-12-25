# SingularityBot launcher failure

- Run: 20261225T032444789Z-zerg
- Requested trainer: Zerg
- Failed stage: Regression tests
- Source branch: development
- Source commit: aac3d85a19bf7da773fe3ae0d722f81c18a533c9
- Started (UTC): 2026-12-25T03:24:44.7967034Z
- Failed (UTC): 2026-12-25T03:27:25.1428701Z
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
