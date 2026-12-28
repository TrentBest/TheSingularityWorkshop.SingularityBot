# SingularityBot launcher failure

- Run: 20261228T061758322Z-zerg
- Requested trainer: Zerg
- Failed stage: Launch local match
- Source branch: development
- Source commit: 54a72fe2d2f42687223c6754a14f8350e5e676a1
- Started (UTC): 2026-12-28T06:17:58.3368821Z
- Failed (UTC): 2026-12-28T06:20:09.7511408Z
- Exception type: System.Management.Automation.RemoteException

## Error

Unhandled exception. System.ArgumentException: No compiled bot definition is registered for mode 'zerg.queen.v1'. (Parameter 'modeId')

## PowerShell error record

Unhandled exception. System.ArgumentException: No compiled bot definition is registered for mode 'zerg.queen.v1'. (Parameter 'modeId')

## Script stack trace

at <ScriptBlock>, <LOCAL_PATH>\tools\Run-LocalMatch.ps1: line 247

## Interpretation

This report records the launcher failure only. A failure during mode selection or host initialization is not evidence that a StarCraft II match started.
