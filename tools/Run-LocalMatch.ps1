[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('Assistant', 'Terran', 'Zerg', 'Mimic', 'Protoss', 'Random')]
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
$testRestoreLog = Join-Path $runDirectory 'dotnet-restore-tests.log'
$hostRestoreLog = Join-Path $runDirectory 'dotnet-restore-localhost.log'
$regressionLog = Join-Path $runDirectory 'dotnet-regression-tests.log'
$buildLog = Join-Path $runDirectory 'dotnet-build-localhost.log'
$startedAtUtc = [DateTime]::UtcNow
$localHostExitCode = $null
$testRestoreExitCode = $null
$regressionExitCode = $null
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
        testRestoreExitCode = $testRestoreExitCode
        regressionExitCode = $regressionExitCode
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

function Invoke-NativeBestEffort {
    param(
        [Parameter(Mandatory = $true)][string]$Executable,
        [Parameter(Mandatory = $true)][string[]]$Arguments,
        [Parameter(Mandatory = $true)][string]$LogPath
    )
    # Tests are diagnostic in the operator launch path. Preserve their complete
    # output and exit code, but never let a test failure suppress a playable build.
    & $Executable @Arguments 2>&1 | Tee-Object -FilePath $LogPath | Out-Host
    return $LASTEXITCODE
}

function Invoke-NativeChecked {
    param(
        [Parameter(Mandatory = $true)][string]$Executable,
        [Parameter(Mandatory = $true)][string[]]$Arguments,
        [Parameter(Mandatory = $true)][string]$FailureMessage,
        [Parameter()][string]$LogPath
    )
    if ([string]::IsNullOrWhiteSpace($LogPath)) {
        & $Executable @Arguments
    }
    else {
        # Preserve the complete native output, including xUnit failure names and
        # assertion details, while still displaying it in the launch window.
        & $Executable @Arguments 2>&1 | Tee-Object -FilePath $LogPath
    }
    $code = $LASTEXITCODE
    if ($code -ne 0) {
        throw "$FailureMessage Exit code: $code. Full command output: $LogPath"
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

    Write-Stage 'Update Workshop development checkouts'
    $updateScript = Join-Path $repoRoot 'tools\Update-WorkshopDevelopmentBranches.ps1'
    if (Test-Path -LiteralPath $updateScript -PathType Leaf) {
        Write-Host '[Source] Updating safe local development checkouts before dependency inspection and build.'
        Write-Host '[Source] The updater fetches only origin/development and preserves dirty, divergent, ahead, and non-development worktrees.'
        & powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File $updateScript -SourceRoot (Split-Path -Parent $repoRoot)
        $updateExitCode = $LASTEXITCODE
        if ($updateExitCode -ne 0) {
            Write-Host "[Source] WARNING: Workshop updater exited with code $updateExitCode. Continuing with the available local checkouts."
        }
    }
    else {
        Write-Host "[Source] WARNING: Workshop updater is missing: $updateScript. Continuing with available local checkouts."
    }

    Write-Stage 'Preflight'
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

    Write-Host '[Source] Workshop development update pass completed; source revision below reflects the local checkout after that pass.'
    Write-Host '[Source] Dirty tracked work, untracked files, non-development checkouts and divergent commits remain untouched.'

    Write-Stage 'Regression tests (non-blocking diagnostics)'
    if (Test-Path -LiteralPath $testProject -PathType Leaf) {
        $testRestoreExitCode = Invoke-NativeBestEffort -Executable 'dotnet' -Arguments @('restore', $testProject) -LogPath $testRestoreLog
        if ($testRestoreExitCode -eq 0) {
            $regressionExitCode = Invoke-NativeBestEffort -Executable 'dotnet' -Arguments @('test', $testProject, '--configuration', 'Release', '--no-restore') -LogPath $regressionLog
            if ($regressionExitCode -eq 0) {
                Write-Host '[Tests] Regression suite passed.'
            }
            else {
                Write-Host "[Tests] WARNING: Regression suite failed with exit code $regressionExitCode. This is recorded evidence, not a launch gate."
            }
        }
        else {
            Write-Host "[Tests] WARNING: Test-project restore failed with exit code $testRestoreExitCode. Skipping tests and continuing to the LocalHost build."
        }
    }
    else {
        Write-Host "[Tests] WARNING: Test project is missing: $testProject. Skipping tests and continuing to the LocalHost build."
    }

    Write-Stage 'Restore and build LocalHost'
    Invoke-NativeChecked -Executable 'dotnet' -Arguments @('restore', $hostProject) -FailureMessage 'LocalHost restore failed; the player cannot be built.' -LogPath $hostRestoreLog

    Write-Stage 'Build LocalHost'
    Invoke-NativeChecked -Executable 'dotnet' -Arguments @('build', $hostProject, '--configuration', 'Release', '--no-restore') -FailureMessage 'LocalHost build failed; no match was launched.' -LogPath $buildLog

    $launchArguments = @()
    switch ($Mode) {
        'Assistant' { $launchArguments = @() }
        'Terran'    { $launchArguments = @('--race=Terran') }
        'Zerg'      { $launchArguments = @('--race=Zerg', '--mode=zerg.queen.v1') }
        'Mimic'     { $launchArguments = @('--race=Zerg', '--mode=zerg.queen.v1', '--mimic-workers-only') }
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
    elseif ($Mode -eq 'Mimic') {
        Write-Host '[Mode] Human-led Zerg match: SingularityBot manages mineral-worker assignments only.'
        Write-Host '[Mode] Match runs in real time so you can control construction, production, army and tactics.'
        Write-Host '[Mode] Structure positions and observed unit orders are captured in the binary match timeline.'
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

    $testSummary = "testRestoreExitCode=$testRestoreExitCode; regressionExitCode=$regressionExitCode"
    Write-RunRecord -Outcome 'LocalHostExitedSuccessfully' -Detail "$testSummary. Process exited with code 0. This is not proof of a match win."
    Invoke-ResultSync
    Write-Host ''
    Write-Host '[COMPLETE] LocalHost exited successfully.'
    Write-Host "[Evidence] $runDirectory"
    Write-Host '[Important] A successful process exit is not, by itself, proof of a match win.'
    exit 0
}
catch {
    $errorRecord = $_
    $detail = $errorRecord.Exception.Message
    Write-Host ''
    Write-Host '============================================================'
    Write-Host '[STOP] SingularityBot could not complete this launch.'
    Write-Host "Stage: $stage"
    Write-Host $detail
    if (Test-Path -LiteralPath $runDirectory) {
        # Keep a human-readable, self-contained failure explanation in the run
        # folder. The evidence sync packages Markdown automatically, so the
        # operator never needs to copy a long console transcript into chat.
        $failureReport = @(
            '# SingularityBot launcher failure',
            '',
            "- Run: $runId",
            "- Requested trainer: $Mode",
            "- Failed stage: $stage",
            "- Source branch: $sourceBranch",
            "- Source commit: $sourceCommit",
            "- Started (UTC): $($startedAtUtc.ToString('o'))",
            "- Failed (UTC): $([DateTime]::UtcNow.ToString('o'))",
            "- Exception type: $($errorRecord.Exception.GetType().FullName)",
            '',
            '## Error',
            '',
            $detail,
            '',
            '## PowerShell error record',
            '',
            ($errorRecord.ToString()),
            '',
            '## Script stack trace',
            '',
            $(if ([string]::IsNullOrWhiteSpace($errorRecord.ScriptStackTrace)) { '(not available)' } else { $errorRecord.ScriptStackTrace }),
            '',
            '## Interpretation',
            '',
            'This report records the launcher failure only. A failure during mode selection or host initialization is not evidence that a StarCraft II match started.'
        ) -join [Environment]::NewLine
        try {
            Set-Content -LiteralPath (Join-Path $runDirectory 'failure-report.md') -Value $failureReport -Encoding UTF8
            Write-Host "[Evidence] Detailed failure report: $(Join-Path $runDirectory 'failure-report.md')"
        }
        catch {
            Write-Host "[Evidence] Could not write failure-report.md: $($_.Exception.Message)"
        }
        Write-RunRecord -Outcome 'StoppedOrFailed' -Detail $detail
        Invoke-ResultSync
        Write-Host "All captured diagnostics remain at: $runDirectory"
    }
    Write-Host 'No local source files were reset, stashed, overwritten, committed, or pushed. Evidence sync is separate and scoped to this run.'
    exit 1
}
