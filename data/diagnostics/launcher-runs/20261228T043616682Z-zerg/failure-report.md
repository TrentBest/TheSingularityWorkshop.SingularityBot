# SingularityBot launcher failure

- Run: 20261228T043616682Z-zerg
- Requested trainer: Zerg
- Failed stage: Launch local match
- Source branch: development
- Source commit: 0f95fb98b57b248822595fe7980488f9f2820d5f
- Started (UTC): 2026-12-28T04:36:16.6917675Z
- Failed (UTC): 2026-12-28T04:38:20.2515547Z
- Exception type: System.Management.Automation.RemoteException

## Error

Unhandled exception. System.ArgumentException: No compiled bot definition is registered for mode 'zerg.queen.v1'. (Parameter 'modeId')

## PowerShell error record

Unhandled exception. System.ArgumentException: No compiled bot definition is registered for mode 'zerg.queen.v1'. (Parameter 'modeId')

## Script stack trace

at <ScriptBlock>, <LOCAL_PATH>\tools\Run-LocalMatch.ps1: line 247

## Interpretation

This report records the launcher failure only. A failure during mode selection or host initialization is not evidence that a StarCraft II match started.
