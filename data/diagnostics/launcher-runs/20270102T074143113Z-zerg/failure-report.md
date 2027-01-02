# SingularityBot launcher failure

- Run: 20270102T074143113Z-zerg
- Requested trainer: Zerg
- Failed stage: Compile LocalHost
- Source branch: development
- Source commit: b0d1282cc09bc27cadd8ba6d0cb60483d8e6e0db
- Intended bot arguments: 
- Effective bot arguments: 
- Working-tree entries captured: 0
- Started (UTC): 2027-01-02T07:41:43.1133780Z
- Failed (UTC): 2027-01-02T07:44:01.6038082Z
- Exception type: System.Management.Automation.RuntimeException

## Launch provenance



## Error

LocalHost compilation/build failed (exit code 1). This is the only launcher-stage failure that prevents a match. Full output: <LOCAL_PATH>\SingularityBot\Runs\20270102T074143113Z-zerg\dotnet-build-localhost.log

## PowerShell error record

LocalHost compilation/build failed (exit code 1). This is the only launcher-stage failure that prevents a match. Full output: <LOCAL_PATH>\SingularityBot\Runs\20270102T074143113Z-zerg\dotnet-build-localhost.log

## Script stack trace

at Invoke-NativeBuild, <LOCAL_PATH>\tools\Run-LocalMatch.ps1: line 93
at <ScriptBlock>, <LOCAL_PATH>\tools\Run-LocalMatch.ps1: line 135
