# SingularityBot launcher failure

- Run: 20261227T004703845Z-zerg
- Requested trainer: Zerg
- Failed stage: Launch local match
- Source branch: development
- Source commit: b097fa72194d978664aefbd6c198d93a92f69042
- Started (UTC): 2026-12-27T00:47:03.8615669Z
- Failed (UTC): 2026-12-27T00:49:59.0207787Z
- Exception type: System.Management.Automation.RemoteException

## Error

[LaunchDiagnostics] SC2 host loop failed: System.InvalidOperationException: Scout job 'expansion:46:50' was reopened with conflicting identity or geometry.

## PowerShell error record

[LaunchDiagnostics] SC2 host loop failed: System.InvalidOperationException: Scout job 'expansion:46:50' was reopened with conflicting identity or geometry.

## Script stack trace

at <ScriptBlock>, <LOCAL_PATH>\tools\Run-LocalMatch.ps1: line 213

## Interpretation

This report records the launcher failure only. A failure during mode selection or host initialization is not evidence that a StarCraft II match started.
