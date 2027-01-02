# SingularityBot launcher failure

- Run: 20270102T041136165Z-zerg
- Requested trainer: Zerg
- Failed stage: Compile LocalHost
- Source branch: development
- Source commit: 462ed5b3e6dba7dc1107fef434d0cb32b7dd114b
- Intended bot arguments: 
- Effective bot arguments: 
- Working-tree entries captured: 0
- Started (UTC): 2027-01-02T04:11:36.1719622Z
- Failed (UTC): 2027-01-02T04:13:39.9957789Z
- Exception type: System.Management.Automation.RuntimeException

## Launch provenance



## Error

LocalHost compilation/build failed (exit code 1). This is the only launcher-stage failure that prevents a match. Full output: <LOCAL_PATH>\SingularityBot\Runs\20270102T041136165Z-zerg\dotnet-build-localhost.log

## PowerShell error record

LocalHost compilation/build failed (exit code 1). This is the only launcher-stage failure that prevents a match. Full output: <LOCAL_PATH>\SingularityBot\Runs\20270102T041136165Z-zerg\dotnet-build-localhost.log

## Script stack trace

at Invoke-NativeBuild, <LOCAL_PATH>\tools\Run-LocalMatch.ps1: line 93
at <ScriptBlock>, <LOCAL_PATH>\tools\Run-LocalMatch.ps1: line 135
