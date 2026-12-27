# SingularityBot launcher failure

- Run: 20261227T004107438Z-zerg
- Requested trainer: Zerg
- Failed stage: Launch local match
- Source branch: development
- Source commit: 468ea8058aac6e98a151ab2bc578e7cfbb42de45
- Started (UTC): 2026-12-27T00:41:07.4475286Z
- Failed (UTC): 2026-12-27T00:44:01.5118170Z
- Exception type: System.Management.Automation.RemoteException

## Error

[LaunchDiagnostics] SC2 host loop failed: System.InvalidOperationException: Scout job 'expansion:46:50' was reopened with conflicting identity or geometry.

## PowerShell error record

[LaunchDiagnostics] SC2 host loop failed: System.InvalidOperationException: Scout job 'expansion:46:50' was reopened with conflicting identity or geometry.

## Script stack trace

at <ScriptBlock>, <LOCAL_PATH>\tools\Run-LocalMatch.ps1: line 213

## Interpretation

This report records the launcher failure only. A failure during mode selection or host initialization is not evidence that a StarCraft II match started.
