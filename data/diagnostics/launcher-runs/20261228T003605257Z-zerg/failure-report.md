# SingularityBot launcher failure

- Run: 20261228T003605257Z-zerg
- Requested trainer: Zerg
- Failed stage: Launch local match
- Source branch: development
- Source commit: 9e2017b74e39fa6946370f4755c90063976620b4
- Started (UTC): 2026-12-28T00:36:05.2732370Z
- Failed (UTC): 2026-12-28T00:38:02.6499742Z
- Exception type: System.Management.Automation.RemoteException

## Error

Unhandled exception. System.ArgumentException: No compiled bot definition is registered for mode 'zerg.queen.v1'. (Parameter 'modeId')

## PowerShell error record

Unhandled exception. System.ArgumentException: No compiled bot definition is registered for mode 'zerg.queen.v1'. (Parameter 'modeId')

## Script stack trace

at <ScriptBlock>, <LOCAL_PATH>\tools\Run-LocalMatch.ps1: line 247

## Interpretation

This report records the launcher failure only. A failure during mode selection or host initialization is not evidence that a StarCraft II match started.
