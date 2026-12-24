[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('Assistant', 'Terran', 'Zerg', 'Protoss', 'Random')]
    [string]$Mode
)

# Operator launch path: builds the exact local source tree and preserves all operator work.
# On exit, only this run's diagnostic evidence is automatically synced to development.
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$localRunRoot = Join-Path $env:LOCALAPPDATA 'SingularityBot\Runs'
$stamp = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$runId = "$stamp-$($Mode.ToLowerInvariant())"
$runDirectory = Join-Path $localRunRoot $runId
$consoleLog = Join-Path $runDirectory "powershell-match-$runId.log"
$testProject = Join-Path $repoRoot 'tests\SingularityBot.Tests\SingularityBot.Tests.csproj'
$hostProject = Join-Path $repoRoot 'src\SingularityBot.LocalHost\SingularityBot.LocalHost.csproj'
$startedAtUtc = [DateTime]::UtcNow
$localHostExitCode = $null
$sourceCommit = $null
$sourceBranch = $null
$stage = 'initialization'

function Write-Stage {
    param([Parameter(Mandatory = $true)][string]$Message)
    $script:stage = $Message
    Write-Host ''
    Write-Host "[$Message]"
}

function Write-RunRecord {
    param([string]$Outcome, [string]$Detail)
    $record = [ordered]@{
        runId = $runId
        mode = $Mode
        outcome = $Outcome
        stage = $stage
        detail = $Detail
        repository = $repoRoot
        sourceCommit = $sourceCommit
        sourceBranch = $sourceBranch
        startedAtUtc = $startedAtUtc.ToString('o')
        finishedAtUtc = [DateTime]::UtcNow.ToString('o')
        localHostExitCode = $localHostExitCode
    }
    try {
        $record | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $runDirectory 'launcher-run.json') -Encoding UTF8
    }
    catch {
        Write-Host "[Evidence] Could not write launcher-run.json: $($_.Exception.Message)"
    }
}

function Invoke-ResultSync {
    Write-Host ''
    Write-Host '[Evidence] Automatically syncing this run to origin/development.'
    $syncScript = Join-Path $repoRoot 'tools\Sync-LocalMatchResults.ps1'
    if (-not (Test-Path -LiteralPath $syncScript -PathType Leaf)) {
        Write-Host "[Evidence] Sync script is missing: $syncScript"
        return
    }
    & powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File $syncScript -RunId $runId -NonInteractive
    $syncExit = $LASTEXITCODE
    if ($syncExit -ne 0) {
        Write-Host "[Evidence] Automatic sync did not complete (exit code $syncExit). Run launchers\Sync-SingularityBot-Results.cmd to retry."
    }
}

function Invoke-NativeChecked {
    param(
        [Parameter(Mandatory = $true)][string]$Executable,
        [Parameter(Mandatory = $true)][string[]]$Arguments,
        [Parameter(Mandatory = $true)][string]$FailureMessage
    )
    & $Executable @Arguments
    $code = $LASTEXITCODE
    if ($code -ne 0) {
        throw "$FailureMessage Exit code: $code"
    }
}

try {
    New-Item -ItemType Directory -Force -Path $localRunRoot | Out-Null
    New-Item -ItemType Directory -Force -Path $runDirectory | Out-Null
    Set-Location -LiteralPath $repoRoot

    Write-Host ''
    Write-Host '============================================================'
    Write-Host " SINGULARITYBOT ONE-CLICK LOCAL MATCH - $Mode"
    Write-Host '============================================================'
    Write-Host "Repository: $repoRoot"
    Write-Host "Run evidence: $runDirectory"
    Write-Host 'Local source changes are preserved. Only this run evidence is eligible for automatic sync.'

    Write-Stage 'Preflight'
    if (-not (Test-Path -LiteralPath $testProject -PathType Leaf)) {
        throw "Test project is missing: $testProject"
    }
    if (-not (Test-Path -LiteralPath $hostProject -PathType Leaf)) {
        throw "LocalHost project is missing: $hostProject"
    }

    $sdkList = @(& dotnet --list-sdks)
    if ($LASTEXITCODE -ne 0 -or -not ($sdkList | Where-Object { $_ -match '^\s*10\.' })) {
        throw '.NET 10 SDK is required. Install the SDK, open a new terminal, and retry.'
    }
    Write-Host '[OK] .NET 10 SDK found.'

    Write-Stage 'Dependency graph (read-only)'
    $graphScript = Join-Path $repoRoot 'tools\Inspect-WorkshopProjectGraph.ps1'
    $graphReport = Join-Path $runDirectory 'workshop-project-graph.json'
    if (-not (Test-Path -LiteralPath $graphScript -PathType Leaf)) {
        throw "Dependency graph inspector is missing: $graphScript"
    }
    & powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File $graphScript -TargetProject $hostProject -OutputPath $graphReport
    if ($LASTEXITCODE -ne 0) {
        throw 'Dependency graph evaluation failed; restore/test/build/launch were not started.'
    }
    # Bring every referenced development checkout forward when safe. Dirty or
    # divergent source is preserved and compiled as-is; compiler/test failures
    # are the authority on whether that source can launch.
    $sourceUpdateScript = Join-Path $repoRoot 'tools\\Update-WorkshopProjectGraph.ps1'
    if (-not (Test-Path -LiteralPath $sourceUpdateScript -PathType Leaf)) {
        throw "Source update script is missing: $sourceUpdateScript"
    }
    & powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File $sourceUpdateScript -ReportPath $graphReport
    if ($LASTEXITCODE -ne 0) {
        throw 'Source update orchestration failed before restore. Local source was preserved; inspect the report.'
    }

    # Re-evaluate MSBuild after safe fast-forwards so restore/tests/build use the
    # exact source graph that will be compiled.
    & powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File $graphScript -TargetProject $hostProject -OutputPath $graphReport
    if ($LASTEXITCODE -ne 0) {
        throw 'Dependency graph could not be re-evaluated after source updates; restore/test/build/launch were not started.'
    }

    # Windows Known Folder lookup supports Documents redirected into OneDrive.
    $executeInfoCandidates = @()
    $documentsDirectory = [Environment]::GetFolderPath([Environment+SpecialFolder]::MyDocuments)
    if (-not [string]::IsNullOrWhiteSpace($documentsDirectory)) {
        $executeInfoCandidates += Join-Path $documentsDirectory 'StarCraft II\ExecuteInfo.txt'
    }
    $executeInfoCandidates += Join-Path $env:USERPROFILE 'Documents\StarCraft II\ExecuteInfo.txt'
    foreach ($oneDriveRoot in @($env:OneDrive, $env:OneDriveCommercial, $env:OneDriveConsumer)) {
        if (-not [string]::IsNullOrWhiteSpace($oneDriveRoot)) {
            $executeInfoCandidates += Join-Path $oneDriveRoot 'Documents\StarCraft II\ExecuteInfo.txt'
        }
    }
    $executeInfoCandidates = @($executeInfoCandidates | Select-Object -Unique)
    $executeInfo = $executeInfoCandidates |
        Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } |
        Select-Object -First 1
    if ([string]::IsNullOrWhiteSpace($executeInfo)) {
        throw ("StarCraft II has not initialized its local API files. Launch StarCraft II through Battle.net once, reach the main menu, exit, then retry. Checked:" + [Environment]::NewLine + ($executeInfoCandidates -join [Environment]::NewLine))
    }
    Write-Host "[OK] StarCraft II local API configuration: $executeInfo"

    # Map and executable resolution belong to the SC2 host, which reads ExecuteInfo.txt.
    # Avoid a launcher-side assumption about the installation directory or map subfolder.
    Write-Host '[OK] StarCraft II API configuration found; LocalHost will resolve its executable and map.'

    # Record the exact local source revision when Git is available; this is optional and never blocks launch.
    try {
        $candidateCommit = (& git -C $repoRoot rev-parse HEAD 2>$null | Out-String).Trim()
        if ($LASTEXITCODE -eq 0 -and $candidateCommit) { $sourceCommit = $candidateCommit }
        $candidateBranch = (& git -C $repoRoot branch --show-current 2>$null | Out-String).Trim()
        if ($LASTEXITCODE -eq 0 -and $candidateBranch) { $sourceBranch = $candidateBranch }
    }
    catch { Write-Host '[Source] Git revision metadata unavailable; continuing without it.' }
    if ($sourceCommit) { Write-Host "[Source] Local source commit: $sourceCommit ($sourceBranch)" }

    Write-Host '[Source] No dependency checkout is fetched, pulled, switched, stashed, reset, or overwritten.'
    Write-Host '[Source] Existing sibling and dependencies project references are resolved by MSBuild.'

    Write-Stage 'Restore'
    Invoke-NativeChecked -Executable 'dotnet' -Arguments @('restore', $testProject) -FailureMessage 'Test-project restore failed.'
    Invoke-NativeChecked -Executable 'dotnet' -Arguments @('restore', $hostProject) -FailureMessage 'LocalHost restore failed.'

    Write-Stage 'Regression tests'
    Invoke-NativeChecked -Executable 'dotnet' -Arguments @('test', $testProject, '--configuration', 'Release', '--no-restore') -FailureMessage 'Regression tests failed; LocalHost was not launched.'

    Write-Stage 'Build LocalHost'
    Invoke-NativeChecked -Executable 'dotnet' -Arguments @('build', $hostProject, '--configuration', 'Release', '--no-restore') -FailureMessage 'LocalHost build failed; no match was launched.'

    $launchArguments = @()
    switch ($Mode) {
        'Assistant' { $launchArguments = @() }
        'Terran'    { $launchArguments = @('--race=Terran') }
        'Zerg'      { $launchArguments = @('--race=Zerg') }
        'Protoss'   { $launchArguments = @('--race=Protoss') }
        'Random'    {
            $definition = Join-Path $repoRoot 'examples\bot-definitions\random-race-selection.v1.json'
            if (-not (Test-Path -LiteralPath $definition -PathType Leaf)) {
                throw "Random-race definition is missing: $definition"
            }
            $launchArguments = @("--definition=$definition")
        }
    }

    if ($Mode -eq 'Assistant') {
        Write-Host '[Mode] Compiled default strategy (currently Terran).'
    }
    elseif ($Mode -eq 'Random') {
        Write-Host '[Mode] Random selection uses the host acceptance gate; the currently accepted pool is Terran.'
    }
    elseif ($Mode -in @('Zerg', 'Protoss')) {
        Write-Host "[Mode] $Mode is an experimental opener, not a complete race-wide strategy."
    }

    Write-Stage 'Launch local match'
    $runArguments = @('run', '--project', $hostProject, '--configuration', 'Release', '--no-build', '--no-restore', '--') +
        $launchArguments + @("--diagnostics-dir=$runDirectory")

    Write-Host '[Match] Starting the local bot-vs-computer session.'
    Write-Host '[Match] Close StarCraft II normally when the session is complete.'
    Write-Host "[Match] Console log: $consoleLog"
    & dotnet @runArguments 2>&1 | Tee-Object -FilePath $consoleLog
    $localHostExitCode = $LASTEXITCODE
    if ($localHostExitCode -ne 0) {
        throw "LocalHost exited with code $localHostExitCode. Logs and diagnostics are preserved."
    }

    Write-RunRecord -Outcome 'LocalHostExitedSuccessfully' -Detail 'Process exited with code 0. This is not proof of a match win.'
    Invoke-ResultSync
    Write-Host ''
    Write-Host '[COMPLETE] LocalHost exited successfully.'
    Write-Host "[Evidence] $runDirectory"
    Write-Host '[Important] A successful process exit is not, by itself, proof of a match win.'
    exit 0
}
catch {
    $detail = $_.Exception.Message
    Write-Host ''
    Write-Host '============================================================'
    Write-Host '[STOP] SingularityBot could not complete this launch.'
    Write-Host "Stage: $stage"
    Write-Host $detail
    if (Test-Path -LiteralPath $runDirectory) {
        Write-RunRecord -Outcome 'StoppedOrFailed' -Detail $detail
        Invoke-ResultSync
        Write-Host "All captured diagnostics remain at: $runDirectory"
    }
    Write-Host 'No local source files were reset, stashed, overwritten, committed, or pushed. Evidence sync is separate and scoped to this run.'
    exit 1
}
