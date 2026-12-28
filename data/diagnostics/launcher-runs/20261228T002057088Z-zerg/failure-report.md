# SingularityBot launcher failure

- Run: 20261228T002057088Z-zerg
- Requested trainer: Zerg
- Failed stage: Launch local match
- Source branch: development
- Source commit: 8c6963d5438f27caae51219ae210412767998cab
- Started (UTC): 2026-12-28T00:20:57.0957458Z
- Failed (UTC): 2026-12-28T00:22:54.9129433Z
- Exception type: System.Management.Automation.RemoteException

## Error

Unhandled exception. System.ArgumentException: No compiled bot definition is registered for mode 'zerg.queen.v1'. (Parameter 'modeId')

## PowerShell error record

Unhandled exception. System.ArgumentException: No compiled bot definition is registered for mode 'zerg.queen.v1'. (Parameter 'modeId')

## Script stack trace

at <ScriptBlock>, <LOCAL_PATH>\tools\Run-LocalMatch.ps1: line 247

## Interpretation

This report records the launcher failure only. A failure during mode selection or host initialization is not evidence that a StarCraft II match started.
