[CmdletBinding()]
param(
    [Parameter()]
    [string]$RunId
)

# Results handoff only. This script never changes sibling repositories, resets,
# stashes, discards, or commits anything outside the selected run evidence folder.
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$runRoot = Join-Path $env:LOCALAPPDATA 'SingularityBot\Runs'
$destinationRoot = Join-Path $repoRoot 'data\diagnostics\launcher-runs'
$stage = 'initialization'

function Invoke-GitChecked {
    param(
        [Parameter(Mandatory = $true)][string[]]$Arguments,
        [Parameter(Mandatory = $true)][string]$FailureMessage
    )
    & git -C $repoRoot @Arguments
    $code = $LASTEXITCODE
    if ($code -ne 0) { throw "$FailureMessage (git exit code $code)" }
}

function Get-GitText {
    param([Parameter(Mandatory = $true)][string[]]$Arguments)
    $value = & git -C $repoRoot @Arguments
    $code = $LASTEXITCODE
    if ($code -ne 0) { throw "Git command failed: git $($Arguments -join ' ') (exit code $code)" }
    return (($value | Out-String).Trim())
}

function Protect-TextEvidence {
    param([Parameter(Mandatory = $true)][string]$Content)
    $roots = @(
        $repoRoot,
        $env:USERPROFILE,
        $env:LOCALAPPDATA,
        $env:APPDATA,
        $env:OneDrive,
        $env:OneDriveCommercial,
        $env:OneDriveConsumer
    ) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } |
        Sort-Object Length -Descending -Unique

    foreach ($root in $roots) {
        $Content = [regex]::Replace($Content, [regex]::Escape($root), '<LOCAL_PATH>', [System.Text.RegularExpressions.RegexOptions]::IgnoreCase)
        $escapedRoot = $root.Replace('\', '\\')
        if ($escapedRoot -ne $root) {
            $Content = $Content.Replace($escapedRoot, '<LOCAL_PATH>')
        }
    }
    return $Content
}

try {
    $stage = 'repository preflight'
    if (-not (Test-Path -LiteralPath (Join-Path $repoRoot '.git'))) {
        throw "The launcher checkout is not a Git repository: $repoRoot"
    }
    $branch = Get-GitText -Arguments @('branch', '--show-current')
    if ($branch -ne 'development') {
        throw "Expected the development branch, found '$branch'. Nothing was staged or committed."
    }
    if (-not (Get-GitText -Arguments @('remote', 'get-url', 'origin'))) {
        throw 'Git remote origin is not configured.'
    }
    if (-not (Get-GitText -Arguments @('config', 'user.name'))) {
        throw 'Git commit identity is missing. Configure user.name before syncing results.'
    }
    if (-not (Get-GitText -Arguments @('config', 'user.email'))) {
        throw 'Git commit email is missing. Configure user.email before syncing results.'
    }
    if (-not (Test-Path -LiteralPath $runRoot -PathType Container)) {
        throw "No local match-run folder exists yet: $runRoot"
    }

    $stage = 'remote synchronization'
    Write-Host '[Git] Checking origin/development. No other repository is touched.'
    Invoke-GitChecked -Arguments @('fetch', 'origin', '+refs/heads/development:refs/remotes/origin/development') -FailureMessage 'Could not fetch origin/development.'
    $localHead = Get-GitText -Arguments @('rev-parse', 'HEAD')
    $remoteHead = Get-GitText -Arguments @('rev-parse', 'refs/remotes/origin/development')

    & git -C $repoRoot merge-base --is-ancestor $remoteHead $localHead
    $remoteIsAncestor = ($LASTEXITCODE -eq 0)
    if (-not $remoteIsAncestor) {
        & git -C $repoRoot merge-base --is-ancestor $localHead $remoteHead
        $localIsAncestor = ($LASTEXITCODE -eq 0)
        if (-not $localIsAncestor) {
            throw 'Local development and origin/development have diverged. No files were staged; preserve the checkout and reconcile the branch deliberately.'
        }
        & git -C $repoRoot diff --quiet
        if ($LASTEXITCODE -ne 0) {
            throw 'Tracked working-tree changes prevent a safe fast-forward. No files were staged or overwritten.'
        }
        & git -C $repoRoot diff --cached --quiet
        if ($LASTEXITCODE -ne 0) {
            throw 'Staged source changes prevent a safe fast-forward. No files were staged or overwritten.'
        }
        Write-Host '[Git] Fast-forwarding this SingularityBot checkout only.'
        Invoke-GitChecked -Arguments @('merge', '--ff-only', 'origin/development') -FailureMessage 'Safe fast-forward failed. Local work was not reset.'
    }

    $stage = 'run selection'
    $availableRuns = @(Get-ChildItem -LiteralPath $runRoot -Directory | Sort-Object LastWriteTime -Descending)
    if ($availableRuns.Count -eq 0) { throw "No run folders found under $runRoot" }

    if ([string]::IsNullOrWhiteSpace($RunId)) {
        Write-Host ''
        Write-Host 'Available local runs (newest first):'
        for ($i = 0; $i -lt $availableRuns.Count; $i++) {
            $recordPath = Join-Path $availableRuns[$i].FullName 'launcher-run.json'
            $modeLabel = 'mode/status unavailable'
            if (Test-Path -LiteralPath $recordPath -PathType Leaf) {
                try {
                    $record = Get-Content -LiteralPath $recordPath -Raw | ConvertFrom-Json
                    $modeLabel = "$($record.mode) / $($record.outcome)"
                }
                catch { $modeLabel = 'run record unreadable; raw files can still be synced' }
            }
            Write-Host ("  {0}. {1}  [{2}]" -f ($i + 1), $availableRuns[$i].Name, $modeLabel)
        }
        $selection = Read-Host 'Enter a run number, or press Enter for the newest run'
        if ([string]::IsNullOrWhiteSpace($selection)) { $selection = '1' }
        $number = 0
        if (-not [int]::TryParse($selection, [ref]$number) -or $number -lt 1 -or $number -gt $availableRuns.Count) {
            throw "Invalid run selection: $selection"
        }
        $selectedRun = $availableRuns[$number - 1]
    }
    else {
        if ($RunId -notmatch '^[A-Za-z0-9._-]+$') { throw 'RunId contains unsupported path characters.' }
        $selectedRun = Get-Item -LiteralPath (Join-Path $runRoot $RunId) -ErrorAction Stop
        if (-not $selectedRun.PSIsContainer) { throw "Not a run directory: $RunId" }
    }

    $runId = $selectedRun.Name
    if ($runId -notmatch '^[A-Za-z0-9._-]+    $relativeDestination = "data/diagnostics/launcher-runs/$runId"
    $destination = Join-Path $destinationRoot $runId

    $stage = 'evidence packaging'
    if (Test-Path -LiteralPath $destination) {
        if (-not (Test-Path -LiteralPath (Join-Path $destination 'sync-manifest.json'))) {
            throw "Destination already exists without a sync manifest: $destination. Inspect it; the sync command will not overwrite it."
        }
        Write-Host "[Evidence] Existing package found; retrying its commit/push without overwriting: $relativeDestination"
    }
    else {
        $allowedExtensions = @('.json', '.csv', '.bin', '.log', '.txt', '.md')
        $excludedNames = @('ExecuteInfo.txt', '.env')
        $files = @(Get-ChildItem -LiteralPath $selectedRun.FullName -File -Recurse | Where-Object {
            $allowedExtensions -contains $_.Extension.ToLowerInvariant() -and
            $excludedNames -notcontains $_.Name -and
            $_.Name -notmatch '\.(pfx|p12|pem|key|dmp|zip|user)$'
        })
        if ($files.Count -eq 0) { throw "No supported diagnostic files were found in $($selectedRun.FullName)" }

        $oversized = @($files | Where-Object { $_.Length -gt 100MB })
        if ($oversized.Count -gt 0) {
            throw ('Evidence file(s) exceed the 100 MB safety limit: ' + (($oversized | ForEach-Object { $_.FullName }) -join '; '))
        }

        New-Item -ItemType Directory -Force -Path $destination | Out-Null
        $copied = [System.Collections.Generic.List[string]]::new()
        $utf8 = New-Object System.Text.UTF8Encoding($false)
        foreach ($file in $files) {
            $relative = $file.FullName.Substring($selectedRun.FullName.Length).TrimStart('\')
            $target = Join-Path $destination $relative
            $targetDirectory = Split-Path -Parent $target
            New-Item -ItemType Directory -Force -Path $targetDirectory | Out-Null
            $extension = $file.Extension.ToLowerInvariant()
            if ($extension -in @('.json', '.csv', '.log', '.txt', '.md')) {
                $content = [System.IO.File]::ReadAllText($file.FullName)
                $content = Protect-TextEvidence -Content $content
                [System.IO.File]::WriteAllText($target, $content, $utf8)
            }
            else {
                Copy-Item -LiteralPath $file.FullName -Destination $target
            }
            $copied.Add(($relative -replace '\\', '/'))
        }

        Write-Host ''
        Write-Host 'Optional operator notes: paste observations one line at a time.'
        Write-Host 'Enter .done on its own line when finished; press Enter then .done to skip.'
        $noteLines = [System.Collections.Generic.List[string]]::new()
        while ($true) {
            $line = Read-Host
            if ($line -eq '.done') { break }
            $noteLines.Add($line)
        }
        if ($noteLines.Count -gt 0 -and ($noteLines | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }).Count -gt 0) {
            $notes = Protect-TextEvidence -Content ($noteLines -join [Environment]::NewLine)
            [System.IO.File]::WriteAllText((Join-Path $destination 'operator-notes.md'), $notes, $utf8)
            $copied.Add('operator-notes.md')
        }

        $recordMode = $null
        $recordOutcome = $null
        $recordStage = $null
        $recordSourceCommit = $null
        $recordSourceBranch = $null
        if ($null -ne $runRecord) {
            $recordMode = $runRecord.mode
            $recordOutcome = $runRecord.outcome
            $recordStage = $runRecord.stage
            $recordSourceCommit = $runRecord.sourceCommit
            $recordSourceBranch = $runRecord.sourceBranch
        }
        $manifest = [ordered]@{
            runId = $runId
            mode = $recordMode
            outcome = $recordOutcome
            launcherStage = $recordStage
            sourceCommit = $recordSourceCommit
            sourceBranch = $recordSourceBranch
            sourceRunFolder = '<LOCAL_RUN_FOLDER>'
            syncedAtUtc = [DateTime]::UtcNow.ToString('o')
            fileCount = $copied.Count + 1
            files = @($copied)
            localPathsRedacted = $true
            binaryCapturesCopiedWithoutModification = $true
        }
        $manifest | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $destination 'sync-manifest.json') -Encoding UTF8
        Write-Host "[Evidence] Packaged $($copied.Count) files."
    }

    $stage = 'stage selected evidence'
    Invoke-GitChecked -Arguments @('add', '-f', '--', $relativeDestination) -FailureMessage 'Could not stage the selected run evidence.'
    & git -C $repoRoot diff --cached --quiet -- $relativeDestination
    $hasStagedEvidence = ($LASTEXITCODE -ne 0)
    if ($hasStagedEvidence) {
        $stage = 'commit selected evidence'
        Write-Host ''
        Write-Host '[Git] Staged paths (only this run will be committed):'
        & git -C $repoRoot diff --cached --name-only -- $relativeDestination
        Invoke-GitChecked -Arguments @('commit', '--only', '-m', "Capture local SC2 match $runId", '--', $relativeDestination) -FailureMessage 'Could not commit the selected run evidence.'
    }
    else {
        Write-Host '[Git] This run already has a commit; no duplicate evidence commit is needed.'
    }

    $stage = 'push evidence'
    Invoke-GitChecked -Arguments @('push', 'origin', 'development') -FailureMessage 'Evidence is committed locally, but push failed. Preserve the commit and retry this sync command after resolving connectivity/authentication.'
    $commit = Get-GitText -Arguments @('rev-parse', 'HEAD')
    Write-Host ''
    Write-Host '============================================================'
    Write-Host '[SYNC COMPLETE] Selected match evidence is on origin/development.'
    Write-Host "Run: $runId"
    Write-Host "Commit: $commit"
    Write-Host "Repository path: $relativeDestination"
    Write-Host 'Only this run folder was included in the evidence commit.'
    Write-Host 'No source files, sibling repositories, master branch, NuGet package, or Pages deployment were changed.'
    exit 0
}
catch {
    Write-Host ''
    Write-Host '============================================================'
    Write-Host '[SYNC STOPPED] Match evidence was not fully synchronized.'
    Write-Host "Stage: $stage"
    Write-Host $_.Exception.Message
    Write-Host 'Any copied evidence and local commits are preserved. Nothing was reset, stashed, discarded, or deleted.'
    exit 1
}
) { throw "Run folder name is not safe to publish: $runId" }
    $runRecord = $null
    $runRecordPath = Join-Path $selectedRun.FullName 'launcher-run.json'
    if (Test-Path -LiteralPath $runRecordPath -PathType Leaf) {
        try { $runRecord = Get-Content -LiteralPath $runRecordPath -Raw | ConvertFrom-Json }
        catch { Write-Host '[Evidence] Launcher run record is unreadable; raw captures will still be packaged.' }
    }
    $relativeDestination = "data/diagnostics/launcher-runs/$runId"
    $destination = Join-Path $destinationRoot $runId

    $stage = 'evidence packaging'
    if (Test-Path -LiteralPath $destination) {
        if (-not (Test-Path -LiteralPath (Join-Path $destination 'sync-manifest.json'))) {
            throw "Destination already exists without a sync manifest: $destination. Inspect it; the sync command will not overwrite it."
        }
        Write-Host "[Evidence] Existing package found; retrying its commit/push without overwriting: $relativeDestination"
    }
    else {
        $allowedExtensions = @('.json', '.csv', '.bin', '.log', '.txt', '.md')
        $excludedNames = @('ExecuteInfo.txt', '.env')
        $files = @(Get-ChildItem -LiteralPath $selectedRun.FullName -File -Recurse | Where-Object {
            $allowedExtensions -contains $_.Extension.ToLowerInvariant() -and
            $excludedNames -notcontains $_.Name -and
            $_.Name -notmatch '\.(pfx|p12|pem|key|dmp|zip|user)$'
        })
        if ($files.Count -eq 0) { throw "No supported diagnostic files were found in $($selectedRun.FullName)" }

        $oversized = @($files | Where-Object { $_.Length -gt 100MB })
        if ($oversized.Count -gt 0) {
            throw ('Evidence file(s) exceed the 100 MB safety limit: ' + (($oversized | ForEach-Object { $_.FullName }) -join '; '))
        }

        New-Item -ItemType Directory -Force -Path $destination | Out-Null
        $copied = [System.Collections.Generic.List[string]]::new()
        $utf8 = New-Object System.Text.UTF8Encoding($false)
        foreach ($file in $files) {
            $relative = $file.FullName.Substring($selectedRun.FullName.Length).TrimStart('\')
            $target = Join-Path $destination $relative
            $targetDirectory = Split-Path -Parent $target
            New-Item -ItemType Directory -Force -Path $targetDirectory | Out-Null
            $extension = $file.Extension.ToLowerInvariant()
            if ($extension -in @('.json', '.csv', '.log', '.txt', '.md')) {
                $content = [System.IO.File]::ReadAllText($file.FullName)
                $content = Protect-TextEvidence -Content $content
                [System.IO.File]::WriteAllText($target, $content, $utf8)
            }
            else {
                Copy-Item -LiteralPath $file.FullName -Destination $target
            }
            $copied.Add(($relative -replace '\\', '/'))
        }

        Write-Host ''
        Write-Host 'Optional operator notes: paste observations one line at a time.'
        Write-Host 'Enter .done on its own line when finished; press Enter then .done to skip.'
        $noteLines = [System.Collections.Generic.List[string]]::new()
        while ($true) {
            $line = Read-Host
            if ($line -eq '.done') { break }
            $noteLines.Add($line)
        }
        if ($noteLines.Count -gt 0 -and ($noteLines | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }).Count -gt 0) {
            $notes = Protect-TextEvidence -Content ($noteLines -join [Environment]::NewLine)
            [System.IO.File]::WriteAllText((Join-Path $destination 'operator-notes.md'), $notes, $utf8)
            $copied.Add('operator-notes.md')
        }

        $manifest = [ordered]@{
            runId = $runId
            sourceRunFolder = '<LOCAL_RUN_FOLDER>'
            syncedAtUtc = [DateTime]::UtcNow.ToString('o')
            fileCount = $copied.Count + 1
            files = @($copied)
            localPathsRedacted = $true
            binaryCapturesCopiedWithoutModification = $true
        }
        $manifest | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $destination 'sync-manifest.json') -Encoding UTF8
        Write-Host "[Evidence] Packaged $($copied.Count) files."
    }

    $stage = 'stage selected evidence'
    Invoke-GitChecked -Arguments @('add', '-f', '--', $relativeDestination) -FailureMessage 'Could not stage the selected run evidence.'
    & git -C $repoRoot diff --cached --quiet -- $relativeDestination
    $hasStagedEvidence = ($LASTEXITCODE -ne 0)
    if ($hasStagedEvidence) {
        $stage = 'commit selected evidence'
        Write-Host ''
        Write-Host '[Git] Staged paths (only this run will be committed):'
        & git -C $repoRoot diff --cached --name-only -- $relativeDestination
        Invoke-GitChecked -Arguments @('commit', '--only', '-m', "Capture local SC2 match $runId", '--', $relativeDestination) -FailureMessage 'Could not commit the selected run evidence.'
    }
    else {
        Write-Host '[Git] This run already has a commit; no duplicate evidence commit is needed.'
    }

    $stage = 'push evidence'
    Invoke-GitChecked -Arguments @('push', 'origin', 'development') -FailureMessage 'Evidence is committed locally, but push failed. Preserve the commit and retry this sync command after resolving connectivity/authentication.'
    $commit = Get-GitText -Arguments @('rev-parse', 'HEAD')
    Write-Host ''
    Write-Host '============================================================'
    Write-Host '[SYNC COMPLETE] Selected match evidence is on origin/development.'
    Write-Host "Run: $runId"
    Write-Host "Commit: $commit"
    Write-Host "Repository path: $relativeDestination"
    Write-Host 'Only this run folder was included in the evidence commit.'
    Write-Host 'No source files, sibling repositories, master branch, NuGet package, or Pages deployment were changed.'
    exit 0
}
catch {
    Write-Host ''
    Write-Host '============================================================'
    Write-Host '[SYNC STOPPED] Match evidence was not fully synchronized.'
    Write-Host "Stage: $stage"
    Write-Host $_.Exception.Message
    Write-Host 'Any copied evidence and local commits are preserved. Nothing was reset, stashed, discarded, or deleted.'
    exit 1
}
