# SingularityBot launcher failure

- Run: 20261227T005903166Z-zerg
- Requested trainer: Zerg
- Failed stage: Launch local match
- Source branch: development
- Source commit: bf89f218f2a7ace0b37609f8d970fae19f385c1e
- Started (UTC): 2026-12-27T00:59:03.1759354Z
- Failed (UTC): 2026-12-27T01:02:51.2981971Z
- Exception type: System.Management.Automation.RemoteException

## Error

[LaunchDiagnostics] SC2 host loop failed: System.InvalidOperationException: Scout job 'expansion:122:134' was reopened with conflicting identity or geometry.

## PowerShell error record

[LaunchDiagnostics] SC2 host loop failed: System.InvalidOperationException: Scout job 'expansion:122:134' was reopened with conflicting identity or geometry.

## Script stack trace

at <ScriptBlock>, <LOCAL_PATH>\tools\Run-LocalMatch.ps1: line 213

## Interpretation

This report records the launcher failure only. A failure during mode selection or host initialization is not evidence that a StarCraft II match started.
