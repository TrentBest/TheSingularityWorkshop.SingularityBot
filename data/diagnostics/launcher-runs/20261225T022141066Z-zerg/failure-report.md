# SingularityBot launcher failure

- Run: 20261225T022141066Z-zerg
- Requested trainer: Zerg
- Failed stage: Regression tests
- Source branch: development
- Source commit: 365dc09f6a2885d5628266ebe424ea59f1a05c72
- Started (UTC): 2026-12-25T02:21:41.0820737Z
- Failed (UTC): 2026-12-25T02:23:49.8473167Z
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
