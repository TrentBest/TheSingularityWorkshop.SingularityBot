# SingularityBot launcher failure

- Run: 20270102T071510929Z-zerg
- Requested trainer: Zerg
- Failed stage: Compile LocalHost
- Source branch: development
- Source commit: 377add6f42d4b43c36d58221b2bc3f518be46519
- Intended bot arguments: 
- Effective bot arguments: 
- Working-tree entries captured: 0
- Started (UTC): 2027-01-02T07:15:10.9332627Z
- Failed (UTC): 2027-01-02T07:17:25.5400399Z
- Exception type: System.Management.Automation.RuntimeException

## Launch provenance



## Error

LocalHost compilation/build failed (exit code 1). This is the only launcher-stage failure that prevents a match. Full output: <LOCAL_PATH>\SingularityBot\Runs\20270102T071510929Z-zerg\dotnet-build-localhost.log

## PowerShell error record

LocalHost compilation/build failed (exit code 1). This is the only launcher-stage failure that prevents a match. Full output: <LOCAL_PATH>\SingularityBot\Runs\20270102T071510929Z-zerg\dotnet-build-localhost.log

## Script stack trace

at Invoke-NativeBuild, <LOCAL_PATH>\tools\Run-LocalMatch.ps1: line 93
at <ScriptBlock>, <LOCAL_PATH>\tools\Run-LocalMatch.ps1: line 135
