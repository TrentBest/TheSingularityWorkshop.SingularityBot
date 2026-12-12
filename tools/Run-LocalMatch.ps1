[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('Assistant', 'Terran', 'Zerg', 'Protoss', 'Random')]
    [string]$Mode
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$diagnosticsRoot = Join-Path $repoRoot 'data\diagnostics'
$localRunRoot = Join-Path $env:LOCALAPPDATA 'SingularityBot\Runs'
$stamp = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssZ')
$runId = "$stamp-$($Mode.ToLowerInvariant())"
$tempRunDirectory = Join-Path $localRunRoot $runId
$repositoryRunDirectory = Join-Path $diagnosticsRoot (Join-Path 'launcher-runs' $runId)
$consoleLog = Join-Path $tempRunDirectory "powershell-match-$runId.log"
$matchExitCode = 1
$matchStartedAtUtc = [DateTime]::UtcNow
$sourceCommit = $null

function Invoke-GitChecked {
    param(
        [Parameter(Mandatory = $true)]
        [string[]]$GitArguments,
        [Parameter(Mandatory = $true)]
        [string]$FailureMessage
    )

    & git -C $repoRoot @GitArguments
    if ($LASTEXITCODE -ne 0) {
        throw $FailureMessage
    }
}

try {
    New-Item -ItemType Directory -Force -Path $localRunRoot | Out-Null
    New-Item -ItemType Directory -Force -Path $tempRunDirectory | Out-Null
    Set-Location -LiteralPath $repoRoot

    Write-Host ''
    Write-Host '============================================================'
    Write-Host " SingularityBot local match — $Mode"
    Write-Host '============================================================'
    Write-Host "Repository: $repoRoot"
    Write-Host "Local evidence staging: $tempRunDirectory"
    Write-Host ''

    if (-not (Test-Path (Join-Path $repoRoot '.git'))) {
        throw "Not a Git checkout: $repoRoot"
    }

    $branch = (& git -C $repoRoot branch --show-current | Out-String).Trim()
    if ($LASTEXITCODE -ne 0) { throw 'Could not determine the current Git branch.' }
    if ($branch -ne 'development') {
        throw "Expected branch 'development'; found '$branch'. No branch was changed."
    }

    $stagedPaths = @(& git -C $repoRoot diff --cached --name-only)
    if ($LASTEXITCODE -ne 0) { throw 'Could not inspect the Git index.' }
    if ($stagedPaths.Count -gt 0) {
        $stagedPaths | ForEach-Object { Write-Host "Already staged: $_" }
        throw 'The index already contains staged work. Commit or unstage it deliberately before using a launcher.'
    }

    $workingChanges = @(& git -C $repoRoot status --porcelain --untracked-files=all)
    if ($LASTEXITCODE -ne 0) { throw 'Could not inspect the working tree.' }
    foreach ($entry in $workingChanges) {
        if ($entry.Length -lt 4) { continue }
        $relativePath = $entry.Substring(3).Trim('"')
        if ($relativePath -match '^(data[\\/]+diagnostics[\\/]+|dependencies[\\/]+|extracted[\\/]+)') {
            continue
        }
        Write-Host "Unresolved local change: $entry"
        throw 'Source or unrelated working-tree changes are present. Preserve/review them before syncing; nothing was reset or stashed.'
    }

    $sdkList = @(& dotnet --list-sdks)
    if ($LASTEXITCODE -ne 0 -or -not ($sdkList | Where-Object { $_ -match '^\s*10\.' })) {
        throw 'The .NET 10 SDK is required. Install it and retry.'
    }

    $executeInfo = Join-Path $env:USERPROFILE 'Documents\StarCraft II\ExecuteInfo.txt'
    if (-not (Test-Path -LiteralPath $executeInfo)) {
        throw "StarCraft II has not initialized its local API files. Launch it through Battle.net once; expected: $executeInfo"
    }

    Write-Host '[Sync] Fetching and fast-forwarding SingularityBot development...'
    Invoke-GitChecked -GitArguments @('fetch', 'origin') -FailureMessage 'Git fetch failed.'
    Invoke-GitChecked -GitArguments @('pull', '--ff-only', 'origin', 'development') -FailureMessage 'Fast-forward sync failed. Local changes and history were preserved; inspect Git status.'
    $sourceCommit = (& git -C $repoRoot rev-parse HEAD).Trim()
    if ($LASTEXITCODE -ne 0) { throw 'Could not record the synchronized source commit.' }
    Write-Host "[Sync] Source revision: $sourceCommit"

    $testProject = Join-Path $repoRoot 'tests\SingularityBot.Tests\SingularityBot.Tests.csproj'
    $hostProject = Join-Path $repoRoot 'src\SingularityBot.LocalHost\SingularityBot.LocalHost.csproj'
    Write-Host '[Build] Running Release regression tests...'
    & dotnet test $testProject --configuration Release
    if ($LASTEXITCODE -ne 0) {
        throw 'Regression tests failed. The match was not launched; inspect the test output.'
    }

    Write-Host '[Build] Building the .NET 10 LocalHost...'
    & dotnet build $hostProject --configuration Release
    if ($LASTEXITCODE -ne 0) {
        throw 'LocalHost build failed. The match was not launched; inspect the first build error.'
    }

    $launchArguments = switch ($Mode) {
        'Assistant' { @('--race=Terran') }
        'Terran'    { @('--race=Terran') }
        'Zerg'      { @('--race=Zerg') }
        'Protoss'   { @('--race=Protoss') }
        'Random'    {
            $definition = Join-Path $repoRoot 'examples\bot-definitions\random-race-selection.v1.json'
            if (-not (Test-Path -LiteralPath $definition)) {
                throw "Random-race definition is missing: $definition"
            }
            @("--definition=$definition")
        }
    }

    if ($Mode -eq 'Assistant') {
        Write-Host '[Mode] Assistant baseline: the currently accepted Terran strategy.'
    }
    elseif ($Mode -eq 'Random') {
        Write-Host '[Mode] Random uses the host race-selection acceptance gate.'
        Write-Host '[Mode] Current eligible pool is Terran only; Zerg and Protoss remain explicit experimental modes.'
    }
    elseif ($Mode -in @('Zerg', 'Protoss')) {
        Write-Host "[Mode] $Mode is an explicit experimental opener, not a claim of a complete race-wide strategy."
    }

    $runArguments = @(
        'run',
        '--project', $hostProject,
        '--configuration', 'Release',
        '--no-build',
        '--'
    ) + $launchArguments + @("--diagnostics-dir=$tempRunDirectory")

    $matchStartedAtUtc = [DateTime]::UtcNow
    Write-Host ''
    Write-Host '[Match] Starting local StarCraft II session. Close the game normally when finished.'
    Write-Host "[Match] Console capture: $consoleLog"
    & dotnet @runArguments 2>&1 | Tee-Object -FilePath $consoleLog
    $matchExitCode = $LASTEXITCODE
    Write-Host "[Match] LocalHost exit code: $matchExitCode"

    $metadata = [ordered]@{
        runId = $runId
        mode = $Mode
        sourceCommit = $sourceCommit
        startedAtUtc = $matchStartedAtUtc.ToString('o')
        finishedAtUtc = [DateTime]::UtcNow.ToString('o')
        localHostExitCode = $matchExitCode
        evidenceKind = 'local-sc2-diagnostics'
        note = if ($matchExitCode -eq 0) { 'LocalHost exited successfully; this is not by itself proof of a match win.' } else { 'LocalHost failed or exited non-zero; preserve this run as failure evidence.' }
    }
    $metadata | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $tempRunDirectory 'launcher-run.json') -Encoding UTF8

    # Redact machine-specific paths in text evidence before it enters the repository.
    $redactions = @(
        [pscustomobject]@{ Value = $repoRoot; Replacement = '<REPO_ROOT>' },
        [pscustomobject]@{ Value = $tempRunDirectory; Replacement = '<RUN_DIAGNOSTICS>' },
        [pscustomobject]@{ Value = $env:USERPROFILE; Replacement = '<USER_HOME>' }
    )
    Get-ChildItem -LiteralPath $tempRunDirectory -File -Recurse | Where-Object {
        $_.Extension -in @('.log', '.csv', '.json', '.txt')
    } | ForEach-Object {
        $content = [System.IO.File]::ReadAllText($_.FullName)
        foreach ($redaction in $redactions) {
            if (-not [string]::IsNullOrWhiteSpace($redaction.Value)) {
                $content = $content.Replace($redaction.Value, $redaction.Replacement)
            }
        }
        [System.IO.File]::WriteAllText($_.FullName, $content, [System.Text.UTF8Encoding]::new($false))
    }

    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $repositoryRunDirectory) | Out-Null
    if (Test-Path -LiteralPath $repositoryRunDirectory) {
        throw "Evidence destination already exists; refusing to overwrite: $repositoryRunDirectory"
    }
    New-Item -ItemType Directory -Path $repositoryRunDirectory | Out-Null
    Get-ChildItem -LiteralPath $tempRunDirectory -Force | Copy-Item -Destination $repositoryRunDirectory -Recurse

    $relativeEvidencePath = "data/diagnostics/launcher-runs/$runId"
    Write-Host ''
    Write-Host "[Evidence] Preserved this run at $repositoryRunDirectory"
    Write-Host '[Sync] Refreshing development before committing this run...'
    Invoke-GitChecked -GitArguments @('fetch', 'origin') -FailureMessage 'Post-match Git fetch failed. Evidence remains in the repository working tree.'
    Invoke-GitChecked -GitArguments @('pull', '--ff-only', 'origin', 'development') -FailureMessage 'Post-match fast-forward failed. Evidence remains local and was not committed.'

    Invoke-GitChecked -GitArguments @('add', '-f', '--', $relativeEvidencePath) -FailureMessage 'Could not stage this run evidence.'
    $stagedEvidence = @(& git -C $repoRoot diff --cached --name-only)
    if ($LASTEXITCODE -ne 0) { throw 'Could not verify staged evidence.' }
    $unexpectedStaged = @($stagedEvidence | Where-Object { $_ -notlike "$relativeEvidencePath/*" })
    if ($unexpectedStaged.Count -gt 0) {
        $unexpectedStaged | ForEach-Object { Write-Host "Unexpected staged path: $_" }
        throw 'The index contains paths outside this run. Nothing was committed.'
    }

    Invoke-GitChecked -GitArguments @('diff', '--cached', '--check') -FailureMessage 'Staged evidence failed whitespace validation.'
    Write-Host '[Evidence] Exact staged file list:'
    $stagedEvidence | ForEach-Object { Write-Host "  $_" }
    Write-Host '[Evidence] Staged size summary:'
    & git -C $repoRoot diff --cached --stat
    if ($LASTEXITCODE -ne 0) { throw 'Could not summarize staged evidence.' }

    Invoke-GitChecked -GitArguments @('commit', '-m', "Capture $Mode local SC2 diagnostics ($stamp)") -FailureMessage 'Evidence commit failed. The staged evidence remains available for review.'
    Invoke-GitChecked -GitArguments @('push', 'origin', 'development') -FailureMessage 'Evidence push failed. The local commit and diagnostic files are preserved; inspect remote development before retrying.'
    $evidenceCommit = (& git -C $repoRoot rev-parse HEAD).Trim()
    if ($LASTEXITCODE -ne 0) { throw 'Evidence was pushed, but its commit SHA could not be read.' }

    Write-Host ''
    Write-Host '[Complete] Evidence synchronized to origin/development.'
    Write-Host "Evidence commit: $evidenceCommit"
    Write-Host "Evidence path: $relativeEvidencePath"
    if ($matchExitCode -ne 0) {
        Write-Host '[Result] The match process failed. Its failure evidence was still committed and pushed.'
        exit 1
    }

    Write-Host '[Result] LocalHost exited successfully. Match outcome still requires evidence review.'
    exit 0
}
catch {
    Write-Host ''
    Write-Host '[STOP] Launcher did not complete successfully.'
    Write-Host $_.Exception.Message
    if (Test-Path -LiteralPath $tempRunDirectory) {
        Write-Host "Local diagnostic staging remains at: $tempRunDirectory"
    }
    if (Test-Path -LiteralPath $repositoryRunDirectory) {
        Write-Host "Repository evidence remains at: $repositoryRunDirectory"
    }
    exit 1
}
