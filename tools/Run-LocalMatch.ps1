[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('Assistant', 'Terran', 'Zerg', 'Mimic', 'Protoss', 'Random')]
    [string]$Mode
)

# Operator launch contract:
#   1. Best-effort update of safe Workshop development checkouts.
#   2. Restore best-effort, then compile the actual LocalHost project.
#   3. If compilation succeeds, launch the requested local match.
# Git hygiene, diagnostics, tests, and optional preflight tools never gate a match.
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$hostProject = Join-Path $repoRoot 'src\SingularityBot.LocalHost\SingularityBot.LocalHost.csproj'
$localRunRoot = Join-Path $env:LOCALAPPDATA 'SingularityBot\Runs'
$stamp = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$runId = "$stamp-$($Mode.ToLowerInvariant())"
$runDirectory = Join-Path $localRunRoot $runId
$consoleLog = Join-Path $runDirectory "powershell-match-$runId.log"
$buildLog = Join-Path $runDirectory 'dotnet-build-localhost.log'
$startedAtUtc = [DateTime]::UtcNow
$sourceCommit = $null
$sourceBranch = $null
$localHostExitCode = $null
$launchArguments = @()
$runArguments = @()
$fileHashes = @()
$workingTree = @()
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
        launchArguments = @($launchArguments)
        effectiveArguments = @($runArguments)
        workingTreeStatus = @($workingTree)
        provenanceFiles = @($fileHashes)
        launchProvenancePath = (Join-Path $runDirectory 'launch-provenance.json')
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

function Invoke-NativeBuild {
    param(
        [Parameter(Mandatory = $true)][string]$Executable,
        [Parameter(Mandatory = $true)][string[]]$Arguments,
        [Parameter(Mandatory = $true)][string]$LogPath
    )
    & $Executable @Arguments 2>&1 | Tee-Object -FilePath $LogPath | Out-Host
    $code = $LASTEXITCODE
    if ($code -ne 0) {
        throw "LocalHost compilation/build failed (exit code $code). This is the only launcher-stage failure that prevents a match. Full output: $LogPath"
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

    Write-Stage 'Update Workshop development checkouts (best effort)'
    $updateScript = Join-Path $repoRoot 'tools\Update-WorkshopDevelopmentBranches.ps1'
    if (Test-Path -LiteralPath $updateScript -PathType Leaf) {
        & powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File $updateScript -SourceRoot (Split-Path -Parent $repoRoot)
        $updateExitCode = $LASTEXITCODE
        if ($updateExitCode -ne 0) {
            Write-Host "[Source] WARNING: updater exited with code $updateExitCode. Continuing with the available local source."
        }
    }
    else {
        Write-Host "[Source] WARNING: updater is missing: $updateScript. Continuing with the available local source."
    }

    # Revision metadata is informational only. A Git failure never blocks launch.
    try {
        $candidateCommit = (& git -C $repoRoot rev-parse HEAD 2>$null | Out-String).Trim()
        if ($LASTEXITCODE -eq 0 -and $candidateCommit) { $sourceCommit = $candidateCommit }
        $candidateBranch = (& git -C $repoRoot branch --show-current 2>$null | Out-String).Trim()
        if ($LASTEXITCODE -eq 0 -and $candidateBranch) { $sourceBranch = $candidateBranch }
    }
    catch {
        Write-Host '[Source] Git metadata unavailable; continuing.'
    }
    if ($sourceCommit) { Write-Host "[Source] Building checkout commit $sourceCommit ($sourceBranch)." }

    Write-Stage 'Compile LocalHost'
    Invoke-NativeBuild -Executable 'dotnet' -Arguments @('build', $hostProject, '--configuration', 'Release', '--no-incremental') -LogPath $buildLog
    $hostAssembly = Join-Path $repoRoot 'src\SingularityBot.LocalHost\bin\Release\net10.0\SingularityBot.LocalHost.dll'
    if (-not (Test-Path -LiteralPath $hostAssembly -PathType Leaf)) {
        throw "LocalHost build reported success but did not produce the expected executable assembly: $hostAssembly"
    }

    $launchArguments = @()
    switch ($Mode) {
        'Assistant' { $launchArguments = @() }
        'Terran'    { $launchArguments = @('--race=Terran') }
        # Pin the standard Zerg launcher to the compiled Zergling opener.
        'Zerg'      { $launchArguments = @('--race=Zerg', '--mode=zerg.zergling.v1') }
        'Mimic'     { $launchArguments = @('--race=Zerg', '--mode=zerg.zergling.v1', '--mimic-workers-only') }
        'Protoss'   { $launchArguments = @('--race=Protoss') }
        'Random'    {
            $definition = Join-Path $repoRoot 'examples\bot-definitions\random-race-selection.v1.json'
            if (Test-Path -LiteralPath $definition -PathType Leaf) {
                $launchArguments = @("--definition=$definition")
            }
            else {
                Write-Host "[Mode] WARNING: Random-race definition is missing: $definition. Falling back to the compiled default."
            }
        }
    }

    # Freeze the exact arguments before writing provenance or invoking the host.
    $runArguments = $launchArguments + @("--diagnostics-dir=$runDirectory")

    # Preserve the exact local inputs to this run. HEAD alone does not reveal
    # tracked edits that the safe updater intentionally leaves untouched.
    $wrapperPath = Join-Path $repoRoot "launchers\Run-SingularityBot-$Mode.cmd"
    $provenanceFiles = @(
        $PSCommandPath,
        $wrapperPath,
        (Join-Path $repoRoot 'src\SingularityBot.LocalHost\Program.cs'),
        (Join-Path $repoRoot 'src\SingularityBot.LocalHost\SingularityBot.LocalHost.csproj'),
        (Join-Path $repoRoot 'src\SingularityBot\Program.cs'),
        (Join-Path $repoRoot 'src\SingularityBot\Behavior\BotDefinitionCatalog.cs'),
        (Join-Path $repoRoot 'src\SingularityBot\Behavior\BotMatchConfiguration.cs'),
        $hostAssembly
    )
    $fileHashes = foreach ($file in $provenanceFiles) {
        if (Test-Path -LiteralPath $file -PathType Leaf) {
            $hash = Get-FileHash -LiteralPath $file -Algorithm SHA256
            $relativePath = $file.Substring($repoRoot.Length).TrimStart([char[]]@('\', '/')).Replace('\', '/')
            [ordered]@{ path = $relativePath; sha256 = $hash.Hash }
        }
    }
    $workingTree = @(& git -C $repoRoot status --porcelain 2>$null)
    $provenance = [ordered]@{
        sourceCommit = $sourceCommit
        sourceBranch = $sourceBranch
        workingTreeStatus = $workingTree
        files = @($fileHashes)
        hostAssembly = $hostAssembly
        hostAssemblySha256 = (Get-FileHash -LiteralPath $hostAssembly -Algorithm SHA256).Hash
        hostAssemblyLastWriteUtc = (Get-Item -LiteralPath $hostAssembly).LastWriteTimeUtc.ToString('o')
        intendedArguments = @($launchArguments)
        effectiveArguments = @($runArguments)
    }
    $provenancePath = Join-Path $runDirectory 'launch-provenance.json'
    $provenance | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $provenancePath -Encoding UTF8
    Write-Host "[LaunchDiagnostics] Provenance: $provenancePath"
    Write-Host "[LaunchDiagnostics] Working-tree tracked edits: $(@($workingTree | Where-Object { $_ -notmatch '^\?\?' }).Count)"
    Write-Host "[LaunchDiagnostics] Script SHA256: $((Get-FileHash -LiteralPath $PSCommandPath -Algorithm SHA256).Hash)"


    if ($Mode -eq 'Assistant') {
        Write-Host '[Mode] Compiled default strategy.'
    }
    elseif ($Mode -eq 'Random') {
        Write-Host '[Mode] Random selection uses the available authored definition when present.'
    }
    elseif ($Mode -eq 'Mimic') {
        Write-Host '[Mode] Human-led Zerg match: SingularityBot manages mineral-worker assignments only.'
    }
    else {
        Write-Host "[Mode] Requested race: $Mode."
    }

    Write-Stage 'Launch local match'
    Write-Host "[Match] Executing freshly built assembly: $hostAssembly"
    Write-Host "[Match] Effective bot arguments: $($runArguments -join ' ')"

    Write-Host '[Match] Starting the local bot-vs-computer session.'
    Write-Host '[Match] Close StarCraft II normally when the session is complete.'
    Write-Host "[Match] Console log: $consoleLog"
    & dotnet $hostAssembly @runArguments 2>&1 | Tee-Object -FilePath $consoleLog
    $localHostExitCode = $LASTEXITCODE
    if ($localHostExitCode -ne 0) {
        throw "LocalHost exited with code $localHostExitCode. The launcher did start the host; inspect the runtime logs and diagnostics."
    }

    Write-RunRecord -Outcome 'LocalHostExitedSuccessfully' -Detail 'LocalHost exited with code 0. This is not proof of a match win.'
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
    Write-Host '[STOP] SingularityBot launcher encountered a failure.'
    Write-Host "Stage: $stage"
    Write-Host $detail
    if (Test-Path -LiteralPath $runDirectory) {
        $failureReport = @(
            '# SingularityBot launcher failure',
            '',
            "- Run: $runId",
            "- Requested trainer: $Mode",
            "- Failed stage: $stage",
            "- Source branch: $sourceBranch",
            "- Source commit: $sourceCommit",
            "- Intended bot arguments: $($launchArguments -join ' ')",
            "- Effective bot arguments: $($runArguments -join ' ')",
            "- Working-tree entries captured: $(@($workingTree).Count)",
            "- Started (UTC): $($startedAtUtc.ToString('o'))",
            "- Failed (UTC): $([DateTime]::UtcNow.ToString('o'))",
            "- Exception type: $($errorRecord.Exception.GetType().FullName)",
            '',
            '## Launch provenance',
            '',
            (($fileHashes | ConvertTo-Json -Depth 6) -join [Environment]::NewLine),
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
            $(if ([string]::IsNullOrWhiteSpace($errorRecord.ScriptStackTrace)) { '(not available)' } else { $errorRecord.ScriptStackTrace })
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
        Write-Host "Captured diagnostics remain at: $runDirectory"
    }
    Write-Host 'The launcher did not reset, clean, stash, overwrite, commit, or push source files.'
    exit 1
}
