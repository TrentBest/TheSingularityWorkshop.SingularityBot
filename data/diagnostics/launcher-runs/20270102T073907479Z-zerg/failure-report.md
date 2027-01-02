# SingularityBot launcher failure

- Run: 20270102T073907479Z-zerg
- Requested trainer: Zerg
- Failed stage: Compile LocalHost
- Source branch: development
- Source commit: 750b05efb0bbf75d20c04772156116f1e8beb706
- Intended bot arguments: 
- Effective bot arguments: 
- Working-tree entries captured: 0
- Started (UTC): 2027-01-02T07:39:07.4792017Z
- Failed (UTC): 2027-01-02T07:41:22.9652841Z
- Exception type: System.Management.Automation.RuntimeException

## Launch provenance



## Error

LocalHost compilation/build failed (exit code 1). This is the only launcher-stage failure that prevents a match. Full output: <LOCAL_PATH>\SingularityBot\Runs\20270102T073907479Z-zerg\dotnet-build-localhost.log

## PowerShell error record

LocalHost compilation/build failed (exit code 1). This is the only launcher-stage failure that prevents a match. Full output: <LOCAL_PATH>\SingularityBot\Runs\20270102T073907479Z-zerg\dotnet-build-localhost.log

## Script stack trace

at Invoke-NativeBuild, <LOCAL_PATH>\tools\Run-LocalMatch.ps1: line 93
at <ScriptBlock>, <LOCAL_PATH>\tools\Run-LocalMatch.ps1: line 135
