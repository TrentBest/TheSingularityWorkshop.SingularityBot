# SingularityBot launcher failure

- Run: 20261227T013701504Z-zerg
- Requested trainer: Zerg
- Failed stage: Regression tests
- Source branch: development
- Source commit: 0fa6836228e676c6cc313d4b2a751f0c3ad285aa
- Started (UTC): 2026-12-27T01:37:01.5104542Z
- Failed (UTC): 2026-12-27T01:40:07.4963430Z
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
