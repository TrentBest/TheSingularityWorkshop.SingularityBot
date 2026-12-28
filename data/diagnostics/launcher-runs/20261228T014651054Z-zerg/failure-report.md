# SingularityBot launcher failure

- Run: 20261228T014651054Z-zerg
- Requested trainer: Zerg
- Failed stage: Launch local match
- Source branch: development
- Source commit: 040ee7fa45d74eb60cba8d52c4d4e3f010baddff
- Started (UTC): 2026-12-28T01:46:51.0540058Z
- Failed (UTC): 2026-12-28T01:49:05.4265405Z
- Exception type: System.Management.Automation.RemoteException

## Error

Unhandled exception. System.ArgumentException: No compiled bot definition is registered for mode 'zerg.queen.v1'. (Parameter 'modeId')

## PowerShell error record

Unhandled exception. System.ArgumentException: No compiled bot definition is registered for mode 'zerg.queen.v1'. (Parameter 'modeId')

## Script stack trace

at <ScriptBlock>, <LOCAL_PATH>\tools\Run-LocalMatch.ps1: line 247

## Interpretation

This report records the launcher failure only. A failure during mode selection or host initialization is not evidence that a StarCraft II match started.
