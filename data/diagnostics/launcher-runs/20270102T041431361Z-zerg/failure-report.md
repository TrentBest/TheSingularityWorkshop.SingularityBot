# SingularityBot launcher failure

- Run: 20270102T041431361Z-zerg
- Requested trainer: Zerg
- Failed stage: Compile LocalHost
- Source branch: development
- Source commit: 9fa215dc2dc711bd3e6239cbaae4587947b718c2
- Intended bot arguments: 
- Effective bot arguments: 
- Working-tree entries captured: 0
- Started (UTC): 2027-01-02T04:14:31.3749663Z
- Failed (UTC): 2027-01-02T04:16:17.0513778Z
- Exception type: System.Management.Automation.RuntimeException

## Launch provenance



## Error

LocalHost compilation/build failed (exit code 1). This is the only launcher-stage failure that prevents a match. Full output: <LOCAL_PATH>\SingularityBot\Runs\20270102T041431361Z-zerg\dotnet-build-localhost.log

## PowerShell error record

LocalHost compilation/build failed (exit code 1). This is the only launcher-stage failure that prevents a match. Full output: <LOCAL_PATH>\SingularityBot\Runs\20270102T041431361Z-zerg\dotnet-build-localhost.log

## Script stack trace

at Invoke-NativeBuild, <LOCAL_PATH>\tools\Run-LocalMatch.ps1: line 93
at <ScriptBlock>, <LOCAL_PATH>\tools\Run-LocalMatch.ps1: line 135
