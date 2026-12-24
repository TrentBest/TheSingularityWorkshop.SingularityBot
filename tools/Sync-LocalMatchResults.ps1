[CmdletBinding()]
param(
    [Parameter()][string]$RunId,
    [Parameter()][switch]$NonInteractive
)

# Packages one selected local run. Only the selected evidence directory is committed.
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$runRoot = Join-Path $env:LOCALAPPDATA 'SingularityBot\Runs'
$destinationRoot = Join-Path $repoRoot 'data\diagnostics\launcher-runs'
$stage = 'initialization'

function Invoke-GitChecked {
    param([string[]]$Arguments, [string]$FailureMessage)
    & git -C $repoRoot @Arguments
    $code = $LASTEXITCODE
    if ($code -ne 0) { throw "$FailureMessage (git exit code $code)" }
}
function Get-GitText {
    param([string[]]$Arguments)
    $value = & git -C $repoRoot @Arguments
    $code = $LASTEXITCODE
    if ($code -ne 0) { throw "Git command failed: git $($Arguments -join ' ') (exit code $code)" }
    return (($value | Out-String).Trim())
}
function Protect-TextEvidence {
    param([string]$Content)
    $roots = @($repoRoot, $env:USERPROFILE, $env:LOCALAPPDATA, $env:APPDATA,
        $env:OneDrive, $env:OneDriveCommercial, $env:OneDriveConsumer) |
        Where-Object { -not [string]::IsNullOrWhiteSpace($_) } |
        Sort-Object Length -Descending -Unique
    foreach ($root in $roots) {
        $Content = [regex]::Replace($Content, [regex]::Escape($root), '<LOCAL_PATH>', [System.Text.RegularExpressions.RegexOptions]::IgnoreCase)
        $escapedRoot = $root.Replace('\', '\\')
        if ($escapedRoot -ne $root) { $Content = $Content.Replace($escapedRoot, '<LOCAL_PATH>') }
    }
    return $Content
}

try {
    $stage = 'repository preflight'
    if (-not (Test-Path -LiteralPath (Join-Path $repoRoot '.git'))) { throw "Not a Git repository: $repoRoot" }
    if ((Get-GitText -Arguments @('branch', '--show-current')) -ne 'development') { throw 'Sync is restricted to the checked-out development branch.' }
    if ([string]::IsNullOrWhiteSpace((Get-GitText -Arguments @('remote', 'get-url', 'origin')))) { throw 'Git remote origin is not configured.' }
    if ([string]::IsNullOrWhiteSpace((Get-GitText -Arguments @('config', 'user.name')))) { throw 'Git user.name is not configured.' }
    if ([string]::IsNullOrWhiteSpace((Get-GitText -Arguments @('config', 'user.email')))) { throw 'Git user.email is not configured.' }
    if (-not (Test-Path -LiteralPath $runRoot -PathType Container)) { throw "No local match-run folder exists: $runRoot" }

    $stage = 'remote synchronization'
    Write-Host '[Git] Fetching only origin/development.'
    Invoke-GitChecked -Arguments @('fetch', 'origin', '+refs/heads/development:refs/remotes/origin/development') -FailureMessage 'Could not fetch origin/development.'
    $localHead = Get-GitText -Arguments @('rev-parse', 'HEAD')
    $remoteHead = Get-GitText -Arguments @('rev-parse', 'refs/remotes/origin/development')
    & git -C $repoRoot merge-base --is-ancestor $remoteHead $localHead
    if ($LASTEXITCODE -ne 0) {
        & git -C $repoRoot merge-base --is-ancestor $localHead $remoteHead
        if ($LASTEXITCODE -ne 0) { throw 'Local and remote development have diverged. Nothing was overwritten.' }
        & git -C $repoRoot diff --quiet
        if ($LASTEXITCODE -ne 0) { throw 'Tracked local changes prevent safe fast-forward.' }
        & git -C $repoRoot diff --cached --quiet
        if ($LASTEXITCODE -ne 0) { throw 'Staged changes prevent safe fast-forward.' }
        Invoke-GitChecked -Arguments @('merge', '--ff-only', 'origin/development') -FailureMessage 'Safe fast-forward failed.'
    }

    $stage = 'run selection'
    $runs = @(Get-ChildItem -LiteralPath $runRoot -Directory | Sort-Object LastWriteTime -Descending)
    if ($runs.Count -eq 0) { throw "No run folders found under $runRoot" }
    if ([string]::IsNullOrWhiteSpace($RunId)) {
        if ($NonInteractive) { $selectedRun = $runs[0] }
        else {
            Write-Host ''
            Write-Host 'Available runs (newest first):'
            for ($i = 0; $i -lt $runs.Count; $i++) { Write-Host ("  {0}. {1}" -f ($i + 1), $runs[$i].Name) }
            $selection = Read-Host 'Run number (Enter = newest)'
            if ([string]::IsNullOrWhiteSpace($selection)) { $selection = '1' }
            $number = 0
            if (-not [int]::TryParse($selection, [ref]$number) -or $number -lt 1 -or $number -gt $runs.Count) { throw "Invalid run selection: $selection" }
            $selectedRun = $runs[$number - 1]
        }
    }
    else {
        if ($RunId -notmatch '^[A-Za-z0-9._-]+$') { throw 'RunId contains unsupported path characters.' }
        $selectedRun = Get-Item -LiteralPath (Join-Path $runRoot $RunId) -ErrorAction Stop
        if (-not $selectedRun.PSIsContainer) { throw "Not a run directory: $RunId" }
    }

    $runId = $selectedRun.Name
    if ($runId -notmatch '^[A-Za-z0-9._-]+    $runRecordPath = Join-Path $selectedRun.FullName 'launcher-run.json'
    if (Test-Path -LiteralPath $runRecordPath -PathType Leaf) {
        try { $runRecord = Get-Content -LiteralPath $runRecordPath -Raw | ConvertFrom-Json }
        catch { Write-Host '[Evidence] Run record unreadable; raw captures will still be packaged.' }
    }

    $recordMode = $null; $recordOutcome = $null; $recordStage = $null; $recordSourceCommit = $null; $recordSourceBranch = $null
    if ($null -ne $runRecord) {
        foreach ($property in @('mode', 'outcome', 'stage', 'sourceCommit', 'sourceBranch')) {
            if ($null -ne $runRecord.PSObject.Properties[$property]) {
                switch ($property) {
                    'mode' { $recordMode = $runRecord.mode }
                    'outcome' { $recordOutcome = $runRecord.outcome }
                    'stage' { $recordStage = $runRecord.stage }
                    'sourceCommit' { $recordSourceCommit = $runRecord.sourceCommit }
                    'sourceBranch' { $recordSourceBranch = $runRecord.sourceBranch }
                }
            }
        }
    }

    $relativeDestination = "data/diagnostics/launcher-runs/$runId"
    $destination = Join-Path $destinationRoot $runId
    $stage = 'evidence packaging'
    if (-not (Test-Path -LiteralPath (Join-Path $destination 'sync-manifest.json') -PathType Leaf)) {
        if (Test-Path -LiteralPath $destination) { throw "An incomplete destination already exists; inspect it manually: $destination" }
        $allowed = @('.json', '.csv', '.bin', '.log', '.txt', '.md', '.patch')
        $excluded = @('ExecuteInfo.txt', '.env')
        $files = @(Get-ChildItem -LiteralPath $selectedRun.FullName -File -Recurse | Where-Object {
            $allowed -contains $_.Extension.ToLowerInvariant() -and
            $excluded -notcontains $_.Name -and
            $_.Name -notmatch '\.(pfx|p12|pem|key|dmp|zip|user|config)$'
        })
        if ($files.Count -eq 0) { throw "No supported evidence files found in $($selectedRun.FullName)" }
        $oversized = @($files | Where-Object { $_.Length -gt 100MB })
        if ($oversized.Count -gt 0) { throw 'One or more evidence files exceed the 100 MB safety limit.' }

        New-Item -ItemType Directory -Force -Path $destinationRoot | Out-Null
        $temporary = Join-Path $destinationRoot (".$runId.partial-$([guid]::NewGuid().ToString('N'))")
        New-Item -ItemType Directory -Path $temporary | Out-Null
        try {
            $copied = New-Object 'System.Collections.Generic.List[string]'
            $utf8 = New-Object System.Text.UTF8Encoding($false)
            foreach ($file in $files) {
                $relative = $file.FullName.Substring($selectedRun.FullName.Length).TrimStart([char]92)
                $target = Join-Path $temporary $relative
                $targetDirectory = Split-Path -Parent $target
                New-Item -ItemType Directory -Force -Path $targetDirectory | Out-Null
                $extension = $file.Extension.ToLowerInvariant()
                if ($extension -in @('.json', '.csv', '.log', '.txt', '.md', '.patch')) {
                    $body = [System.IO.File]::ReadAllText($file.FullName)
                    $body = Protect-TextEvidence -Content $body
                    [System.IO.File]::WriteAllText($target, $body, $utf8)
                } else { Copy-Item -LiteralPath $file.FullName -Destination $target }
                $copied.Add(($relative.Replace('\', '/')))
            }

            if (-not $NonInteractive) {
                Write-Host ''
                Write-Host 'Optional operator notes; enter .done on its own line to finish.'
                $noteLines = New-Object 'System.Collections.Generic.List[string]'
                while ($true) {
                    $line = Read-Host
                    if ($line -eq '.done') { break }
                    $noteLines.Add($line)
                }
                if (@($noteLines | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }).Count -gt 0) {
                    $notes = Protect-TextEvidence -Content ($noteLines -join [Environment]::NewLine)
                    [System.IO.File]::WriteAllText((Join-Path $temporary 'operator-notes.md'), $notes, $utf8)
                    $copied.Add('operator-notes.md')
                }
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
            $manifest | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $temporary 'sync-manifest.json') -Encoding UTF8
            Move-Item -LiteralPath $temporary -Destination $destination
        }
        catch {
            # Keep the temporary package for recovery; never delete evidence automatically.
            throw
        }
        Write-Host "[Evidence] Packaged run $runId."
    }
    else { Write-Host "[Evidence] Existing complete package found: $relativeDestination" }

    # Build an evidence-only commit directly on the fetched remote head. A normal
    # branch push of local HEAD could accidentally publish unrelated local commits.
    $stage = 'create isolated evidence commit'
    $remoteLine = Get-GitText -Arguments @('ls-remote', 'origin', 'refs/heads/development')
    $remoteHead = ($remoteLine -split '\s+')[0]
    if ([string]::IsNullOrWhiteSpace($remoteHead) -or $remoteHead -notmatch '^[0-9a-f]{40,64}$') {
        throw 'Could not resolve the live origin/development commit.'
    }

    $indexPath = Join-Path $env:TEMP ("singularitybot-evidence-index-$([guid]::NewGuid().ToString('N'))")
    $previousIndex = $env:GIT_INDEX_FILE
    try {
        $env:GIT_INDEX_FILE = $indexPath
        Invoke-GitChecked -Arguments @('read-tree', $remoteHead) -FailureMessage 'Could not initialize isolated evidence index.'
        Invoke-GitChecked -Arguments @('add', '-f', '--', $relativeDestination) -FailureMessage 'Could not stage selected evidence in isolated index.'
        $tree = Get-GitText -Arguments @('write-tree')
        $commit = Get-GitText -Arguments @('commit-tree', $tree, '-p', $remoteHead, '-m', "Capture local SC2 match $runId")
    }
    finally {
        if ($null -eq $previousIndex) { Remove-Item Env:GIT_INDEX_FILE -ErrorAction SilentlyContinue }
        else { $env:GIT_INDEX_FILE = $previousIndex }
        if (Test-Path -LiteralPath $indexPath) { Remove-Item -LiteralPath $indexPath -Force }
        if (Test-Path -LiteralPath ($indexPath + '.lock')) { Remove-Item -LiteralPath ($indexPath + '.lock') -Force }
    }

    $stage = 'push isolated evidence commit'
    Invoke-GitChecked -Arguments @('push', 'origin', ($commit + ':refs/heads/development')) -FailureMessage 'Evidence-only push failed (the remote may have advanced). No unrelated local commits were pushed.'

    # Keep a clean checkout aligned when it was exactly at the remote parent.
    # read-tree updates only the index; update-ref is an expected-parent fast-forward.
    $localHead = Get-GitText -Arguments @('rev-parse', 'HEAD')
    if ($localHead -eq $remoteHead) {
        & git -C $repoRoot diff --quiet
        $worktreeClean = $LASTEXITCODE -eq 0
        & git -C $repoRoot diff --cached --quiet
        $indexClean = $LASTEXITCODE -eq 0
        if ($worktreeClean -and $indexClean) {
            Invoke-GitChecked -Arguments @('update-ref', 'refs/heads/development', $commit, $remoteHead) -FailureMessage 'Evidence was pushed, but local development could not be advanced safely.'
            Invoke-GitChecked -Arguments @('read-tree', $commit) -FailureMessage 'Evidence was pushed and branch advanced; local index refresh needs manual attention.'
        }
        else { Write-Host '[Git] Evidence was pushed from the remote parent; local tracked work was left untouched.' }
    }
    else { Write-Host '[Git] Evidence-only commit was pushed; local development has unrelated commits and was deliberately left untouched.' }
    Write-Host ''
    Write-Host '[SYNC COMPLETE] Evidence pushed to origin/development.'
    Write-Host "Run: $runId"
    Write-Host "Commit: $commit"
    Write-Host "Path: $relativeDestination"
    exit 0
}
catch {
    Write-Host ''
    Write-Host '[SYNC STOPPED] Evidence was not fully synchronized.'
    Write-Host "Stage: $stage"
    Write-Host $_.Exception.Message
    Write-Host 'Copied evidence and local commits are preserved. Nothing was reset, stashed, discarded, or deleted.'
    exit 1
}
) { throw "Run folder name is not safe to publish: $runId" }

    # Capture only the small set of source files that determine mode selection.
    # This is read-only with respect to the working tree and makes preserved local
    # edits reviewable when a launch behaves differently from committed development.
    $modeSourcePaths = @(
        'src/SingularityBot/Behavior/BotMatchConfiguration.cs',
        'src/SingularityBot/Behavior/BotDefinitionCatalog.cs',
        'src/SingularityBot/Program.cs',
        'src/SingularityBot.LocalHost/Program.cs',
        'tools/Run-LocalMatch.ps1'
    )
    $sourceStatus = & git -C $repoRoot status --short -- $modeSourcePaths 2>&1
    if ($LASTEXITCODE -eq 0 -and @($sourceStatus).Count -gt 0) {
        $statusText = Protect-TextEvidence -Content (($sourceStatus | Out-String).Trim())
        [System.IO.File]::WriteAllText((Join-Path $selectedRun.FullName 'local-mode-source-status.txt'), $statusText, (New-Object System.Text.UTF8Encoding($false)))
        $sourceDiff = & git -C $repoRoot diff HEAD -- $modeSourcePaths 2>&1
        if ($LASTEXITCODE -eq 0 -and @($sourceDiff).Count -gt 0) {
            $diffText = Protect-TextEvidence -Content ($sourceDiff | Out-String)
            [System.IO.File]::WriteAllText((Join-Path $selectedRun.FullName 'local-mode-source-diff.patch'), $diffText, (New-Object System.Text.UTF8Encoding($false)))
        }
    }
    $runRecord = $null
    $runRecordPath = Join-Path $selectedRun.FullName 'launcher-run.json'
    if (Test-Path -LiteralPath $runRecordPath -PathType Leaf) {
        try { $runRecord = Get-Content -LiteralPath $runRecordPath -Raw | ConvertFrom-Json }
        catch { Write-Host '[Evidence] Run record unreadable; raw captures will still be packaged.' }
    }

    $recordMode = $null; $recordOutcome = $null; $recordStage = $null; $recordSourceCommit = $null; $recordSourceBranch = $null
    if ($null -ne $runRecord) {
        foreach ($property in @('mode', 'outcome', 'stage', 'sourceCommit', 'sourceBranch')) {
            if ($null -ne $runRecord.PSObject.Properties[$property]) {
                switch ($property) {
                    'mode' { $recordMode = $runRecord.mode }
                    'outcome' { $recordOutcome = $runRecord.outcome }
                    'stage' { $recordStage = $runRecord.stage }
                    'sourceCommit' { $recordSourceCommit = $runRecord.sourceCommit }
                    'sourceBranch' { $recordSourceBranch = $runRecord.sourceBranch }
                }
            }
        }
    }

    $relativeDestination = "data/diagnostics/launcher-runs/$runId"
    $destination = Join-Path $destinationRoot $runId
    $stage = 'evidence packaging'
    if (-not (Test-Path -LiteralPath (Join-Path $destination 'sync-manifest.json') -PathType Leaf)) {
        if (Test-Path -LiteralPath $destination) { throw "An incomplete destination already exists; inspect it manually: $destination" }
        $allowed = @('.json', '.csv', '.bin', '.log', '.txt', '.md')
        $excluded = @('ExecuteInfo.txt', '.env')
        $files = @(Get-ChildItem -LiteralPath $selectedRun.FullName -File -Recurse | Where-Object {
            $allowed -contains $_.Extension.ToLowerInvariant() -and
            $excluded -notcontains $_.Name -and
            $_.Name -notmatch '\.(pfx|p12|pem|key|dmp|zip|user|config)$'
        })
        if ($files.Count -eq 0) { throw "No supported evidence files found in $($selectedRun.FullName)" }
        $oversized = @($files | Where-Object { $_.Length -gt 100MB })
        if ($oversized.Count -gt 0) { throw 'One or more evidence files exceed the 100 MB safety limit.' }

        New-Item -ItemType Directory -Force -Path $destinationRoot | Out-Null
        $temporary = Join-Path $destinationRoot (".$runId.partial-$([guid]::NewGuid().ToString('N'))")
        New-Item -ItemType Directory -Path $temporary | Out-Null
        try {
            $copied = New-Object 'System.Collections.Generic.List[string]'
            $utf8 = New-Object System.Text.UTF8Encoding($false)
            foreach ($file in $files) {
                $relative = $file.FullName.Substring($selectedRun.FullName.Length).TrimStart([char]92)
                $target = Join-Path $temporary $relative
                $targetDirectory = Split-Path -Parent $target
                New-Item -ItemType Directory -Force -Path $targetDirectory | Out-Null
                $extension = $file.Extension.ToLowerInvariant()
                if ($extension -in @('.json', '.csv', '.log', '.txt', '.md')) {
                    $body = [System.IO.File]::ReadAllText($file.FullName)
                    $body = Protect-TextEvidence -Content $body
                    [System.IO.File]::WriteAllText($target, $body, $utf8)
                } else { Copy-Item -LiteralPath $file.FullName -Destination $target }
                $copied.Add(($relative.Replace('\', '/')))
            }

            if (-not $NonInteractive) {
                Write-Host ''
                Write-Host 'Optional operator notes; enter .done on its own line to finish.'
                $noteLines = New-Object 'System.Collections.Generic.List[string]'
                while ($true) {
                    $line = Read-Host
                    if ($line -eq '.done') { break }
                    $noteLines.Add($line)
                }
                if (@($noteLines | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }).Count -gt 0) {
                    $notes = Protect-TextEvidence -Content ($noteLines -join [Environment]::NewLine)
                    [System.IO.File]::WriteAllText((Join-Path $temporary 'operator-notes.md'), $notes, $utf8)
                    $copied.Add('operator-notes.md')
                }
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
            $manifest | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $temporary 'sync-manifest.json') -Encoding UTF8
            Move-Item -LiteralPath $temporary -Destination $destination
        }
        catch {
            # Keep the temporary package for recovery; never delete evidence automatically.
            throw
        }
        Write-Host "[Evidence] Packaged run $runId."
    }
    else { Write-Host "[Evidence] Existing complete package found: $relativeDestination" }

    # Build an evidence-only commit directly on the fetched remote head. A normal
    # branch push of local HEAD could accidentally publish unrelated local commits.
    $stage = 'create isolated evidence commit'
    $remoteLine = Get-GitText -Arguments @('ls-remote', 'origin', 'refs/heads/development')
    $remoteHead = ($remoteLine -split '\s+')[0]
    if ([string]::IsNullOrWhiteSpace($remoteHead) -or $remoteHead -notmatch '^[0-9a-f]{40,64}$') {
        throw 'Could not resolve the live origin/development commit.'
    }

    $indexPath = Join-Path $env:TEMP ("singularitybot-evidence-index-$([guid]::NewGuid().ToString('N'))")
    $previousIndex = $env:GIT_INDEX_FILE
    try {
        $env:GIT_INDEX_FILE = $indexPath
        Invoke-GitChecked -Arguments @('read-tree', $remoteHead) -FailureMessage 'Could not initialize isolated evidence index.'
        Invoke-GitChecked -Arguments @('add', '-f', '--', $relativeDestination) -FailureMessage 'Could not stage selected evidence in isolated index.'
        $tree = Get-GitText -Arguments @('write-tree')
        $commit = Get-GitText -Arguments @('commit-tree', $tree, '-p', $remoteHead, '-m', "Capture local SC2 match $runId")
    }
    finally {
        if ($null -eq $previousIndex) { Remove-Item Env:GIT_INDEX_FILE -ErrorAction SilentlyContinue }
        else { $env:GIT_INDEX_FILE = $previousIndex }
        if (Test-Path -LiteralPath $indexPath) { Remove-Item -LiteralPath $indexPath -Force }
        if (Test-Path -LiteralPath ($indexPath + '.lock')) { Remove-Item -LiteralPath ($indexPath + '.lock') -Force }
    }

    $stage = 'push isolated evidence commit'
    Invoke-GitChecked -Arguments @('push', 'origin', ($commit + ':refs/heads/development')) -FailureMessage 'Evidence-only push failed (the remote may have advanced). No unrelated local commits were pushed.'

    # Keep a clean checkout aligned when it was exactly at the remote parent.
    # read-tree updates only the index; update-ref is an expected-parent fast-forward.
    $localHead = Get-GitText -Arguments @('rev-parse', 'HEAD')
    if ($localHead -eq $remoteHead) {
        & git -C $repoRoot diff --quiet
        $worktreeClean = $LASTEXITCODE -eq 0
        & git -C $repoRoot diff --cached --quiet
        $indexClean = $LASTEXITCODE -eq 0
        if ($worktreeClean -and $indexClean) {
            Invoke-GitChecked -Arguments @('update-ref', 'refs/heads/development', $commit, $remoteHead) -FailureMessage 'Evidence was pushed, but local development could not be advanced safely.'
            Invoke-GitChecked -Arguments @('read-tree', $commit) -FailureMessage 'Evidence was pushed and branch advanced; local index refresh needs manual attention.'
        }
        else { Write-Host '[Git] Evidence was pushed from the remote parent; local tracked work was left untouched.' }
    }
    else { Write-Host '[Git] Evidence-only commit was pushed; local development has unrelated commits and was deliberately left untouched.' }
    Write-Host ''
    Write-Host '[SYNC COMPLETE] Evidence pushed to origin/development.'
    Write-Host "Run: $runId"
    Write-Host "Commit: $commit"
    Write-Host "Path: $relativeDestination"
    exit 0
}
catch {
    Write-Host ''
    Write-Host '[SYNC STOPPED] Evidence was not fully synchronized.'
    Write-Host "Stage: $stage"
    Write-Host $_.Exception.Message
    Write-Host 'Copied evidence and local commits are preserved. Nothing was reset, stashed, discarded, or deleted.'
    exit 1
}
) { throw 'RunId contains unsupported path characters.' }
    $runRecord = $null
    $runRecordPath = Join-Path $selectedRun.FullName 'launcher-run.json'
    if (Test-Path -LiteralPath $runRecordPath -PathType Leaf) {
        try { $runRecord = Get-Content -LiteralPath $runRecordPath -Raw | ConvertFrom-Json }
        catch { Write-Host '[Evidence] Run record unreadable; raw captures will still be packaged.' }
    }

    $recordMode = $null; $recordOutcome = $null; $recordStage = $null; $recordSourceCommit = $null; $recordSourceBranch = $null
    if ($null -ne $runRecord) {
        foreach ($property in @('mode', 'outcome', 'stage', 'sourceCommit', 'sourceBranch')) {
            if ($null -ne $runRecord.PSObject.Properties[$property]) {
                switch ($property) {
                    'mode' { $recordMode = $runRecord.mode }
                    'outcome' { $recordOutcome = $runRecord.outcome }
                    'stage' { $recordStage = $runRecord.stage }
                    'sourceCommit' { $recordSourceCommit = $runRecord.sourceCommit }
                    'sourceBranch' { $recordSourceBranch = $runRecord.sourceBranch }
                }
            }
        }
    }

    $relativeDestination = "data/diagnostics/launcher-runs/$runId"
    $destination = Join-Path $destinationRoot $runId
    $stage = 'evidence packaging'
    if (-not (Test-Path -LiteralPath (Join-Path $destination 'sync-manifest.json') -PathType Leaf)) {
        if (Test-Path -LiteralPath $destination) { throw "An incomplete destination already exists; inspect it manually: $destination" }
        $allowed = @('.json', '.csv', '.bin', '.log', '.txt', '.md', '.patch')
        $excluded = @('ExecuteInfo.txt', '.env')
        $files = @(Get-ChildItem -LiteralPath $selectedRun.FullName -File -Recurse | Where-Object {
            $allowed -contains $_.Extension.ToLowerInvariant() -and
            $excluded -notcontains $_.Name -and
            $_.Name -notmatch '\.(pfx|p12|pem|key|dmp|zip|user|config)$'
        })
        if ($files.Count -eq 0) { throw "No supported evidence files found in $($selectedRun.FullName)" }
        $oversized = @($files | Where-Object { $_.Length -gt 100MB })
        if ($oversized.Count -gt 0) { throw 'One or more evidence files exceed the 100 MB safety limit.' }

        New-Item -ItemType Directory -Force -Path $destinationRoot | Out-Null
        $temporary = Join-Path $destinationRoot (".$runId.partial-$([guid]::NewGuid().ToString('N'))")
        New-Item -ItemType Directory -Path $temporary | Out-Null
        try {
            $copied = New-Object 'System.Collections.Generic.List[string]'
            $utf8 = New-Object System.Text.UTF8Encoding($false)
            foreach ($file in $files) {
                $relative = $file.FullName.Substring($selectedRun.FullName.Length).TrimStart([char]92)
                $target = Join-Path $temporary $relative
                $targetDirectory = Split-Path -Parent $target
                New-Item -ItemType Directory -Force -Path $targetDirectory | Out-Null
                $extension = $file.Extension.ToLowerInvariant()
                if ($extension -in @('.json', '.csv', '.log', '.txt', '.md', '.patch')) {
                    $body = [System.IO.File]::ReadAllText($file.FullName)
                    $body = Protect-TextEvidence -Content $body
                    [System.IO.File]::WriteAllText($target, $body, $utf8)
                } else { Copy-Item -LiteralPath $file.FullName -Destination $target }
                $copied.Add(($relative.Replace('\', '/')))
            }

            if (-not $NonInteractive) {
                Write-Host ''
                Write-Host 'Optional operator notes; enter .done on its own line to finish.'
                $noteLines = New-Object 'System.Collections.Generic.List[string]'
                while ($true) {
                    $line = Read-Host
                    if ($line -eq '.done') { break }
                    $noteLines.Add($line)
                }
                if (@($noteLines | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }).Count -gt 0) {
                    $notes = Protect-TextEvidence -Content ($noteLines -join [Environment]::NewLine)
                    [System.IO.File]::WriteAllText((Join-Path $temporary 'operator-notes.md'), $notes, $utf8)
                    $copied.Add('operator-notes.md')
                }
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
            $manifest | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $temporary 'sync-manifest.json') -Encoding UTF8
            Move-Item -LiteralPath $temporary -Destination $destination
        }
        catch {
            # Keep the temporary package for recovery; never delete evidence automatically.
            throw
        }
        Write-Host "[Evidence] Packaged run $runId."
    }
    else { Write-Host "[Evidence] Existing complete package found: $relativeDestination" }

    # Build an evidence-only commit directly on the fetched remote head. A normal
    # branch push of local HEAD could accidentally publish unrelated local commits.
    $stage = 'create isolated evidence commit'
    $remoteLine = Get-GitText -Arguments @('ls-remote', 'origin', 'refs/heads/development')
    $remoteHead = ($remoteLine -split '\s+')[0]
    if ([string]::IsNullOrWhiteSpace($remoteHead) -or $remoteHead -notmatch '^[0-9a-f]{40,64}$') {
        throw 'Could not resolve the live origin/development commit.'
    }

    $indexPath = Join-Path $env:TEMP ("singularitybot-evidence-index-$([guid]::NewGuid().ToString('N'))")
    $previousIndex = $env:GIT_INDEX_FILE
    try {
        $env:GIT_INDEX_FILE = $indexPath
        Invoke-GitChecked -Arguments @('read-tree', $remoteHead) -FailureMessage 'Could not initialize isolated evidence index.'
        Invoke-GitChecked -Arguments @('add', '-f', '--', $relativeDestination) -FailureMessage 'Could not stage selected evidence in isolated index.'
        $tree = Get-GitText -Arguments @('write-tree')
        $commit = Get-GitText -Arguments @('commit-tree', $tree, '-p', $remoteHead, '-m', "Capture local SC2 match $runId")
    }
    finally {
        if ($null -eq $previousIndex) { Remove-Item Env:GIT_INDEX_FILE -ErrorAction SilentlyContinue }
        else { $env:GIT_INDEX_FILE = $previousIndex }
        if (Test-Path -LiteralPath $indexPath) { Remove-Item -LiteralPath $indexPath -Force }
        if (Test-Path -LiteralPath ($indexPath + '.lock')) { Remove-Item -LiteralPath ($indexPath + '.lock') -Force }
    }

    $stage = 'push isolated evidence commit'
    Invoke-GitChecked -Arguments @('push', 'origin', ($commit + ':refs/heads/development')) -FailureMessage 'Evidence-only push failed (the remote may have advanced). No unrelated local commits were pushed.'

    # Keep a clean checkout aligned when it was exactly at the remote parent.
    # read-tree updates only the index; update-ref is an expected-parent fast-forward.
    $localHead = Get-GitText -Arguments @('rev-parse', 'HEAD')
    if ($localHead -eq $remoteHead) {
        & git -C $repoRoot diff --quiet
        $worktreeClean = $LASTEXITCODE -eq 0
        & git -C $repoRoot diff --cached --quiet
        $indexClean = $LASTEXITCODE -eq 0
        if ($worktreeClean -and $indexClean) {
            Invoke-GitChecked -Arguments @('update-ref', 'refs/heads/development', $commit, $remoteHead) -FailureMessage 'Evidence was pushed, but local development could not be advanced safely.'
            Invoke-GitChecked -Arguments @('read-tree', $commit) -FailureMessage 'Evidence was pushed and branch advanced; local index refresh needs manual attention.'
        }
        else { Write-Host '[Git] Evidence was pushed from the remote parent; local tracked work was left untouched.' }
    }
    else { Write-Host '[Git] Evidence-only commit was pushed; local development has unrelated commits and was deliberately left untouched.' }
    Write-Host ''
    Write-Host '[SYNC COMPLETE] Evidence pushed to origin/development.'
    Write-Host "Run: $runId"
    Write-Host "Commit: $commit"
    Write-Host "Path: $relativeDestination"
    exit 0
}
catch {
    Write-Host ''
    Write-Host '[SYNC STOPPED] Evidence was not fully synchronized.'
    Write-Host "Stage: $stage"
    Write-Host $_.Exception.Message
    Write-Host 'Copied evidence and local commits are preserved. Nothing was reset, stashed, discarded, or deleted.'
    exit 1
}
) { throw "Run folder name is not safe to publish: $runId" }

    # Capture only the small set of source files that determine mode selection.
    # This is read-only with respect to the working tree and makes preserved local
    # edits reviewable when a launch behaves differently from committed development.
    $modeSourcePaths = @(
        'src/SingularityBot/Behavior/BotMatchConfiguration.cs',
        'src/SingularityBot/Behavior/BotDefinitionCatalog.cs',
        'src/SingularityBot/Program.cs',
        'src/SingularityBot.LocalHost/Program.cs',
        'tools/Run-LocalMatch.ps1'
    )
    $sourceStatus = & git -C $repoRoot status --short -- $modeSourcePaths 2>&1
    if ($LASTEXITCODE -eq 0 -and @($sourceStatus).Count -gt 0) {
        $statusText = Protect-TextEvidence -Content (($sourceStatus | Out-String).Trim())
        [System.IO.File]::WriteAllText((Join-Path $selectedRun.FullName 'local-mode-source-status.txt'), $statusText, (New-Object System.Text.UTF8Encoding($false)))
        $sourceDiff = & git -C $repoRoot diff HEAD -- $modeSourcePaths 2>&1
        if ($LASTEXITCODE -eq 0 -and @($sourceDiff).Count -gt 0) {
            $diffText = Protect-TextEvidence -Content ($sourceDiff | Out-String)
            [System.IO.File]::WriteAllText((Join-Path $selectedRun.FullName 'local-mode-source-diff.patch'), $diffText, (New-Object System.Text.UTF8Encoding($false)))
        }
    }
    $runRecord = $null
    $runRecordPath = Join-Path $selectedRun.FullName 'launcher-run.json'
    if (Test-Path -LiteralPath $runRecordPath -PathType Leaf) {
        try { $runRecord = Get-Content -LiteralPath $runRecordPath -Raw | ConvertFrom-Json }
        catch { Write-Host '[Evidence] Run record unreadable; raw captures will still be packaged.' }
    }

    $recordMode = $null; $recordOutcome = $null; $recordStage = $null; $recordSourceCommit = $null; $recordSourceBranch = $null
    if ($null -ne $runRecord) {
        foreach ($property in @('mode', 'outcome', 'stage', 'sourceCommit', 'sourceBranch')) {
            if ($null -ne $runRecord.PSObject.Properties[$property]) {
                switch ($property) {
                    'mode' { $recordMode = $runRecord.mode }
                    'outcome' { $recordOutcome = $runRecord.outcome }
                    'stage' { $recordStage = $runRecord.stage }
                    'sourceCommit' { $recordSourceCommit = $runRecord.sourceCommit }
                    'sourceBranch' { $recordSourceBranch = $runRecord.sourceBranch }
                }
            }
        }
    }

    $relativeDestination = "data/diagnostics/launcher-runs/$runId"
    $destination = Join-Path $destinationRoot $runId
    $stage = 'evidence packaging'
    if (-not (Test-Path -LiteralPath (Join-Path $destination 'sync-manifest.json') -PathType Leaf)) {
        if (Test-Path -LiteralPath $destination) { throw "An incomplete destination already exists; inspect it manually: $destination" }
        $allowed = @('.json', '.csv', '.bin', '.log', '.txt', '.md')
        $excluded = @('ExecuteInfo.txt', '.env')
        $files = @(Get-ChildItem -LiteralPath $selectedRun.FullName -File -Recurse | Where-Object {
            $allowed -contains $_.Extension.ToLowerInvariant() -and
            $excluded -notcontains $_.Name -and
            $_.Name -notmatch '\.(pfx|p12|pem|key|dmp|zip|user|config)$'
        })
        if ($files.Count -eq 0) { throw "No supported evidence files found in $($selectedRun.FullName)" }
        $oversized = @($files | Where-Object { $_.Length -gt 100MB })
        if ($oversized.Count -gt 0) { throw 'One or more evidence files exceed the 100 MB safety limit.' }

        New-Item -ItemType Directory -Force -Path $destinationRoot | Out-Null
        $temporary = Join-Path $destinationRoot (".$runId.partial-$([guid]::NewGuid().ToString('N'))")
        New-Item -ItemType Directory -Path $temporary | Out-Null
        try {
            $copied = New-Object 'System.Collections.Generic.List[string]'
            $utf8 = New-Object System.Text.UTF8Encoding($false)
            foreach ($file in $files) {
                $relative = $file.FullName.Substring($selectedRun.FullName.Length).TrimStart([char]92)
                $target = Join-Path $temporary $relative
                $targetDirectory = Split-Path -Parent $target
                New-Item -ItemType Directory -Force -Path $targetDirectory | Out-Null
                $extension = $file.Extension.ToLowerInvariant()
                if ($extension -in @('.json', '.csv', '.log', '.txt', '.md')) {
                    $body = [System.IO.File]::ReadAllText($file.FullName)
                    $body = Protect-TextEvidence -Content $body
                    [System.IO.File]::WriteAllText($target, $body, $utf8)
                } else { Copy-Item -LiteralPath $file.FullName -Destination $target }
                $copied.Add(($relative.Replace('\', '/')))
            }

            if (-not $NonInteractive) {
                Write-Host ''
                Write-Host 'Optional operator notes; enter .done on its own line to finish.'
                $noteLines = New-Object 'System.Collections.Generic.List[string]'
                while ($true) {
                    $line = Read-Host
                    if ($line -eq '.done') { break }
                    $noteLines.Add($line)
                }
                if (@($noteLines | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }).Count -gt 0) {
                    $notes = Protect-TextEvidence -Content ($noteLines -join [Environment]::NewLine)
                    [System.IO.File]::WriteAllText((Join-Path $temporary 'operator-notes.md'), $notes, $utf8)
                    $copied.Add('operator-notes.md')
                }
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
            $manifest | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $temporary 'sync-manifest.json') -Encoding UTF8
            Move-Item -LiteralPath $temporary -Destination $destination
        }
        catch {
            # Keep the temporary package for recovery; never delete evidence automatically.
            throw
        }
        Write-Host "[Evidence] Packaged run $runId."
    }
    else { Write-Host "[Evidence] Existing complete package found: $relativeDestination" }

    # Build an evidence-only commit directly on the fetched remote head. A normal
    # branch push of local HEAD could accidentally publish unrelated local commits.
    $stage = 'create isolated evidence commit'
    $remoteLine = Get-GitText -Arguments @('ls-remote', 'origin', 'refs/heads/development')
    $remoteHead = ($remoteLine -split '\s+')[0]
    if ([string]::IsNullOrWhiteSpace($remoteHead) -or $remoteHead -notmatch '^[0-9a-f]{40,64}$') {
        throw 'Could not resolve the live origin/development commit.'
    }

    $indexPath = Join-Path $env:TEMP ("singularitybot-evidence-index-$([guid]::NewGuid().ToString('N'))")
    $previousIndex = $env:GIT_INDEX_FILE
    try {
        $env:GIT_INDEX_FILE = $indexPath
        Invoke-GitChecked -Arguments @('read-tree', $remoteHead) -FailureMessage 'Could not initialize isolated evidence index.'
        Invoke-GitChecked -Arguments @('add', '-f', '--', $relativeDestination) -FailureMessage 'Could not stage selected evidence in isolated index.'
        $tree = Get-GitText -Arguments @('write-tree')
        $commit = Get-GitText -Arguments @('commit-tree', $tree, '-p', $remoteHead, '-m', "Capture local SC2 match $runId")
    }
    finally {
        if ($null -eq $previousIndex) { Remove-Item Env:GIT_INDEX_FILE -ErrorAction SilentlyContinue }
        else { $env:GIT_INDEX_FILE = $previousIndex }
        if (Test-Path -LiteralPath $indexPath) { Remove-Item -LiteralPath $indexPath -Force }
        if (Test-Path -LiteralPath ($indexPath + '.lock')) { Remove-Item -LiteralPath ($indexPath + '.lock') -Force }
    }

    $stage = 'push isolated evidence commit'
    Invoke-GitChecked -Arguments @('push', 'origin', ($commit + ':refs/heads/development')) -FailureMessage 'Evidence-only push failed (the remote may have advanced). No unrelated local commits were pushed.'

    # Keep a clean checkout aligned when it was exactly at the remote parent.
    # read-tree updates only the index; update-ref is an expected-parent fast-forward.
    $localHead = Get-GitText -Arguments @('rev-parse', 'HEAD')
    if ($localHead -eq $remoteHead) {
        & git -C $repoRoot diff --quiet
        $worktreeClean = $LASTEXITCODE -eq 0
        & git -C $repoRoot diff --cached --quiet
        $indexClean = $LASTEXITCODE -eq 0
        if ($worktreeClean -and $indexClean) {
            Invoke-GitChecked -Arguments @('update-ref', 'refs/heads/development', $commit, $remoteHead) -FailureMessage 'Evidence was pushed, but local development could not be advanced safely.'
            Invoke-GitChecked -Arguments @('read-tree', $commit) -FailureMessage 'Evidence was pushed and branch advanced; local index refresh needs manual attention.'
        }
        else { Write-Host '[Git] Evidence was pushed from the remote parent; local tracked work was left untouched.' }
    }
    else { Write-Host '[Git] Evidence-only commit was pushed; local development has unrelated commits and was deliberately left untouched.' }
    Write-Host ''
    Write-Host '[SYNC COMPLETE] Evidence pushed to origin/development.'
    Write-Host "Run: $runId"
    Write-Host "Commit: $commit"
    Write-Host "Path: $relativeDestination"
    exit 0
}
catch {
    Write-Host ''
    Write-Host '[SYNC STOPPED] Evidence was not fully synchronized.'
    Write-Host "Stage: $stage"
    Write-Host $_.Exception.Message
    Write-Host 'Copied evidence and local commits are preserved. Nothing was reset, stashed, discarded, or deleted.'
    exit 1
}
) { throw 'Selected run directory name contains unsupported path characters.' }
    $runRecordPath = Join-Path $selectedRun.FullName 'launcher-run.json'
    if (Test-Path -LiteralPath $runRecordPath -PathType Leaf) {
        try { $runRecord = Get-Content -LiteralPath $runRecordPath -Raw | ConvertFrom-Json }
        catch { Write-Host '[Evidence] Run record unreadable; raw captures will still be packaged.' }
    }

    $recordMode = $null; $recordOutcome = $null; $recordStage = $null; $recordSourceCommit = $null; $recordSourceBranch = $null
    if ($null -ne $runRecord) {
        foreach ($property in @('mode', 'outcome', 'stage', 'sourceCommit', 'sourceBranch')) {
            if ($null -ne $runRecord.PSObject.Properties[$property]) {
                switch ($property) {
                    'mode' { $recordMode = $runRecord.mode }
                    'outcome' { $recordOutcome = $runRecord.outcome }
                    'stage' { $recordStage = $runRecord.stage }
                    'sourceCommit' { $recordSourceCommit = $runRecord.sourceCommit }
                    'sourceBranch' { $recordSourceBranch = $runRecord.sourceBranch }
                }
            }
        }
    }

    $relativeDestination = "data/diagnostics/launcher-runs/$runId"
    $destination = Join-Path $destinationRoot $runId
    $stage = 'evidence packaging'
    if (-not (Test-Path -LiteralPath (Join-Path $destination 'sync-manifest.json') -PathType Leaf)) {
        if (Test-Path -LiteralPath $destination) { throw "An incomplete destination already exists; inspect it manually: $destination" }
        $allowed = @('.json', '.csv', '.bin', '.log', '.txt', '.md', '.patch')
        $excluded = @('ExecuteInfo.txt', '.env')
        $files = @(Get-ChildItem -LiteralPath $selectedRun.FullName -File -Recurse | Where-Object {
            $allowed -contains $_.Extension.ToLowerInvariant() -and
            $excluded -notcontains $_.Name -and
            $_.Name -notmatch '\.(pfx|p12|pem|key|dmp|zip|user|config)$'
        })
        if ($files.Count -eq 0) { throw "No supported evidence files found in $($selectedRun.FullName)" }
        $oversized = @($files | Where-Object { $_.Length -gt 100MB })
        if ($oversized.Count -gt 0) { throw 'One or more evidence files exceed the 100 MB safety limit.' }

        New-Item -ItemType Directory -Force -Path $destinationRoot | Out-Null
        $temporary = Join-Path $destinationRoot (".$runId.partial-$([guid]::NewGuid().ToString('N'))")
        New-Item -ItemType Directory -Path $temporary | Out-Null
        try {
            $copied = New-Object 'System.Collections.Generic.List[string]'
            $utf8 = New-Object System.Text.UTF8Encoding($false)
            foreach ($file in $files) {
                $relative = $file.FullName.Substring($selectedRun.FullName.Length).TrimStart([char]92)
                $target = Join-Path $temporary $relative
                $targetDirectory = Split-Path -Parent $target
                New-Item -ItemType Directory -Force -Path $targetDirectory | Out-Null
                $extension = $file.Extension.ToLowerInvariant()
                if ($extension -in @('.json', '.csv', '.log', '.txt', '.md', '.patch')) {
                    $body = [System.IO.File]::ReadAllText($file.FullName)
                    $body = Protect-TextEvidence -Content $body
                    [System.IO.File]::WriteAllText($target, $body, $utf8)
                } else { Copy-Item -LiteralPath $file.FullName -Destination $target }
                $copied.Add(($relative.Replace('\', '/')))
            }

            if (-not $NonInteractive) {
                Write-Host ''
                Write-Host 'Optional operator notes; enter .done on its own line to finish.'
                $noteLines = New-Object 'System.Collections.Generic.List[string]'
                while ($true) {
                    $line = Read-Host
                    if ($line -eq '.done') { break }
                    $noteLines.Add($line)
                }
                if (@($noteLines | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }).Count -gt 0) {
                    $notes = Protect-TextEvidence -Content ($noteLines -join [Environment]::NewLine)
                    [System.IO.File]::WriteAllText((Join-Path $temporary 'operator-notes.md'), $notes, $utf8)
                    $copied.Add('operator-notes.md')
                }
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
            $manifest | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $temporary 'sync-manifest.json') -Encoding UTF8
            Move-Item -LiteralPath $temporary -Destination $destination
        }
        catch {
            # Keep the temporary package for recovery; never delete evidence automatically.
            throw
        }
        Write-Host "[Evidence] Packaged run $runId."
    }
    else { Write-Host "[Evidence] Existing complete package found: $relativeDestination" }

    # Build an evidence-only commit directly on the fetched remote head. A normal
    # branch push of local HEAD could accidentally publish unrelated local commits.
    $stage = 'create isolated evidence commit'
    $remoteLine = Get-GitText -Arguments @('ls-remote', 'origin', 'refs/heads/development')
    $remoteHead = ($remoteLine -split '\s+')[0]
    if ([string]::IsNullOrWhiteSpace($remoteHead) -or $remoteHead -notmatch '^[0-9a-f]{40,64}$') {
        throw 'Could not resolve the live origin/development commit.'
    }

    $indexPath = Join-Path $env:TEMP ("singularitybot-evidence-index-$([guid]::NewGuid().ToString('N'))")
    $previousIndex = $env:GIT_INDEX_FILE
    try {
        $env:GIT_INDEX_FILE = $indexPath
        Invoke-GitChecked -Arguments @('read-tree', $remoteHead) -FailureMessage 'Could not initialize isolated evidence index.'
        Invoke-GitChecked -Arguments @('add', '-f', '--', $relativeDestination) -FailureMessage 'Could not stage selected evidence in isolated index.'
        $tree = Get-GitText -Arguments @('write-tree')
        $commit = Get-GitText -Arguments @('commit-tree', $tree, '-p', $remoteHead, '-m', "Capture local SC2 match $runId")
    }
    finally {
        if ($null -eq $previousIndex) { Remove-Item Env:GIT_INDEX_FILE -ErrorAction SilentlyContinue }
        else { $env:GIT_INDEX_FILE = $previousIndex }
        if (Test-Path -LiteralPath $indexPath) { Remove-Item -LiteralPath $indexPath -Force }
        if (Test-Path -LiteralPath ($indexPath + '.lock')) { Remove-Item -LiteralPath ($indexPath + '.lock') -Force }
    }

    $stage = 'push isolated evidence commit'
    Invoke-GitChecked -Arguments @('push', 'origin', ($commit + ':refs/heads/development')) -FailureMessage 'Evidence-only push failed (the remote may have advanced). No unrelated local commits were pushed.'

    # Keep a clean checkout aligned when it was exactly at the remote parent.
    # read-tree updates only the index; update-ref is an expected-parent fast-forward.
    $localHead = Get-GitText -Arguments @('rev-parse', 'HEAD')
    if ($localHead -eq $remoteHead) {
        & git -C $repoRoot diff --quiet
        $worktreeClean = $LASTEXITCODE -eq 0
        & git -C $repoRoot diff --cached --quiet
        $indexClean = $LASTEXITCODE -eq 0
        if ($worktreeClean -and $indexClean) {
            Invoke-GitChecked -Arguments @('update-ref', 'refs/heads/development', $commit, $remoteHead) -FailureMessage 'Evidence was pushed, but local development could not be advanced safely.'
            Invoke-GitChecked -Arguments @('read-tree', $commit) -FailureMessage 'Evidence was pushed and branch advanced; local index refresh needs manual attention.'
        }
        else { Write-Host '[Git] Evidence was pushed from the remote parent; local tracked work was left untouched.' }
    }
    else { Write-Host '[Git] Evidence-only commit was pushed; local development has unrelated commits and was deliberately left untouched.' }
    Write-Host ''
    Write-Host '[SYNC COMPLETE] Evidence pushed to origin/development.'
    Write-Host "Run: $runId"
    Write-Host "Commit: $commit"
    Write-Host "Path: $relativeDestination"
    exit 0
}
catch {
    Write-Host ''
    Write-Host '[SYNC STOPPED] Evidence was not fully synchronized.'
    Write-Host "Stage: $stage"
    Write-Host $_.Exception.Message
    Write-Host 'Copied evidence and local commits are preserved. Nothing was reset, stashed, discarded, or deleted.'
    exit 1
}
) { throw "Run folder name is not safe to publish: $runId" }

    # Capture only the small set of source files that determine mode selection.
    # This is read-only with respect to the working tree and makes preserved local
    # edits reviewable when a launch behaves differently from committed development.
    $modeSourcePaths = @(
        'src/SingularityBot/Behavior/BotMatchConfiguration.cs',
        'src/SingularityBot/Behavior/BotDefinitionCatalog.cs',
        'src/SingularityBot/Program.cs',
        'src/SingularityBot.LocalHost/Program.cs',
        'tools/Run-LocalMatch.ps1'
    )
    $sourceStatus = & git -C $repoRoot status --short -- $modeSourcePaths 2>&1
    if ($LASTEXITCODE -eq 0 -and @($sourceStatus).Count -gt 0) {
        $statusText = Protect-TextEvidence -Content (($sourceStatus | Out-String).Trim())
        [System.IO.File]::WriteAllText((Join-Path $selectedRun.FullName 'local-mode-source-status.txt'), $statusText, (New-Object System.Text.UTF8Encoding($false)))
        $sourceDiff = & git -C $repoRoot diff HEAD -- $modeSourcePaths 2>&1
        if ($LASTEXITCODE -eq 0 -and @($sourceDiff).Count -gt 0) {
            $diffText = Protect-TextEvidence -Content ($sourceDiff | Out-String)
            [System.IO.File]::WriteAllText((Join-Path $selectedRun.FullName 'local-mode-source-diff.patch'), $diffText, (New-Object System.Text.UTF8Encoding($false)))
        }
    }
    $runRecord = $null
    $runRecordPath = Join-Path $selectedRun.FullName 'launcher-run.json'
    if (Test-Path -LiteralPath $runRecordPath -PathType Leaf) {
        try { $runRecord = Get-Content -LiteralPath $runRecordPath -Raw | ConvertFrom-Json }
        catch { Write-Host '[Evidence] Run record unreadable; raw captures will still be packaged.' }
    }

    $recordMode = $null; $recordOutcome = $null; $recordStage = $null; $recordSourceCommit = $null; $recordSourceBranch = $null
    if ($null -ne $runRecord) {
        foreach ($property in @('mode', 'outcome', 'stage', 'sourceCommit', 'sourceBranch')) {
            if ($null -ne $runRecord.PSObject.Properties[$property]) {
                switch ($property) {
                    'mode' { $recordMode = $runRecord.mode }
                    'outcome' { $recordOutcome = $runRecord.outcome }
                    'stage' { $recordStage = $runRecord.stage }
                    'sourceCommit' { $recordSourceCommit = $runRecord.sourceCommit }
                    'sourceBranch' { $recordSourceBranch = $runRecord.sourceBranch }
                }
            }
        }
    }

    $relativeDestination = "data/diagnostics/launcher-runs/$runId"
    $destination = Join-Path $destinationRoot $runId
    $stage = 'evidence packaging'
    if (-not (Test-Path -LiteralPath (Join-Path $destination 'sync-manifest.json') -PathType Leaf)) {
        if (Test-Path -LiteralPath $destination) { throw "An incomplete destination already exists; inspect it manually: $destination" }
        $allowed = @('.json', '.csv', '.bin', '.log', '.txt', '.md')
        $excluded = @('ExecuteInfo.txt', '.env')
        $files = @(Get-ChildItem -LiteralPath $selectedRun.FullName -File -Recurse | Where-Object {
            $allowed -contains $_.Extension.ToLowerInvariant() -and
            $excluded -notcontains $_.Name -and
            $_.Name -notmatch '\.(pfx|p12|pem|key|dmp|zip|user|config)$'
        })
        if ($files.Count -eq 0) { throw "No supported evidence files found in $($selectedRun.FullName)" }
        $oversized = @($files | Where-Object { $_.Length -gt 100MB })
        if ($oversized.Count -gt 0) { throw 'One or more evidence files exceed the 100 MB safety limit.' }

        New-Item -ItemType Directory -Force -Path $destinationRoot | Out-Null
        $temporary = Join-Path $destinationRoot (".$runId.partial-$([guid]::NewGuid().ToString('N'))")
        New-Item -ItemType Directory -Path $temporary | Out-Null
        try {
            $copied = New-Object 'System.Collections.Generic.List[string]'
            $utf8 = New-Object System.Text.UTF8Encoding($false)
            foreach ($file in $files) {
                $relative = $file.FullName.Substring($selectedRun.FullName.Length).TrimStart([char]92)
                $target = Join-Path $temporary $relative
                $targetDirectory = Split-Path -Parent $target
                New-Item -ItemType Directory -Force -Path $targetDirectory | Out-Null
                $extension = $file.Extension.ToLowerInvariant()
                if ($extension -in @('.json', '.csv', '.log', '.txt', '.md')) {
                    $body = [System.IO.File]::ReadAllText($file.FullName)
                    $body = Protect-TextEvidence -Content $body
                    [System.IO.File]::WriteAllText($target, $body, $utf8)
                } else { Copy-Item -LiteralPath $file.FullName -Destination $target }
                $copied.Add(($relative.Replace('\', '/')))
            }

            if (-not $NonInteractive) {
                Write-Host ''
                Write-Host 'Optional operator notes; enter .done on its own line to finish.'
                $noteLines = New-Object 'System.Collections.Generic.List[string]'
                while ($true) {
                    $line = Read-Host
                    if ($line -eq '.done') { break }
                    $noteLines.Add($line)
                }
                if (@($noteLines | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }).Count -gt 0) {
                    $notes = Protect-TextEvidence -Content ($noteLines -join [Environment]::NewLine)
                    [System.IO.File]::WriteAllText((Join-Path $temporary 'operator-notes.md'), $notes, $utf8)
                    $copied.Add('operator-notes.md')
                }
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
            $manifest | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $temporary 'sync-manifest.json') -Encoding UTF8
            Move-Item -LiteralPath $temporary -Destination $destination
        }
        catch {
            # Keep the temporary package for recovery; never delete evidence automatically.
            throw
        }
        Write-Host "[Evidence] Packaged run $runId."
    }
    else { Write-Host "[Evidence] Existing complete package found: $relativeDestination" }

    # Build an evidence-only commit directly on the fetched remote head. A normal
    # branch push of local HEAD could accidentally publish unrelated local commits.
    $stage = 'create isolated evidence commit'
    $remoteLine = Get-GitText -Arguments @('ls-remote', 'origin', 'refs/heads/development')
    $remoteHead = ($remoteLine -split '\s+')[0]
    if ([string]::IsNullOrWhiteSpace($remoteHead) -or $remoteHead -notmatch '^[0-9a-f]{40,64}$') {
        throw 'Could not resolve the live origin/development commit.'
    }

    $indexPath = Join-Path $env:TEMP ("singularitybot-evidence-index-$([guid]::NewGuid().ToString('N'))")
    $previousIndex = $env:GIT_INDEX_FILE
    try {
        $env:GIT_INDEX_FILE = $indexPath
        Invoke-GitChecked -Arguments @('read-tree', $remoteHead) -FailureMessage 'Could not initialize isolated evidence index.'
        Invoke-GitChecked -Arguments @('add', '-f', '--', $relativeDestination) -FailureMessage 'Could not stage selected evidence in isolated index.'
        $tree = Get-GitText -Arguments @('write-tree')
        $commit = Get-GitText -Arguments @('commit-tree', $tree, '-p', $remoteHead, '-m', "Capture local SC2 match $runId")
    }
    finally {
        if ($null -eq $previousIndex) { Remove-Item Env:GIT_INDEX_FILE -ErrorAction SilentlyContinue }
        else { $env:GIT_INDEX_FILE = $previousIndex }
        if (Test-Path -LiteralPath $indexPath) { Remove-Item -LiteralPath $indexPath -Force }
        if (Test-Path -LiteralPath ($indexPath + '.lock')) { Remove-Item -LiteralPath ($indexPath + '.lock') -Force }
    }

    $stage = 'push isolated evidence commit'
    Invoke-GitChecked -Arguments @('push', 'origin', ($commit + ':refs/heads/development')) -FailureMessage 'Evidence-only push failed (the remote may have advanced). No unrelated local commits were pushed.'

    # Keep a clean checkout aligned when it was exactly at the remote parent.
    # read-tree updates only the index; update-ref is an expected-parent fast-forward.
    $localHead = Get-GitText -Arguments @('rev-parse', 'HEAD')
    if ($localHead -eq $remoteHead) {
        & git -C $repoRoot diff --quiet
        $worktreeClean = $LASTEXITCODE -eq 0
        & git -C $repoRoot diff --cached --quiet
        $indexClean = $LASTEXITCODE -eq 0
        if ($worktreeClean -and $indexClean) {
            Invoke-GitChecked -Arguments @('update-ref', 'refs/heads/development', $commit, $remoteHead) -FailureMessage 'Evidence was pushed, but local development could not be advanced safely.'
            Invoke-GitChecked -Arguments @('read-tree', $commit) -FailureMessage 'Evidence was pushed and branch advanced; local index refresh needs manual attention.'
        }
        else { Write-Host '[Git] Evidence was pushed from the remote parent; local tracked work was left untouched.' }
    }
    else { Write-Host '[Git] Evidence-only commit was pushed; local development has unrelated commits and was deliberately left untouched.' }
    Write-Host ''
    Write-Host '[SYNC COMPLETE] Evidence pushed to origin/development.'
    Write-Host "Run: $runId"
    Write-Host "Commit: $commit"
    Write-Host "Path: $relativeDestination"
    exit 0
}
catch {
    Write-Host ''
    Write-Host '[SYNC STOPPED] Evidence was not fully synchronized.'
    Write-Host "Stage: $stage"
    Write-Host $_.Exception.Message
    Write-Host 'Copied evidence and local commits are preserved. Nothing was reset, stashed, discarded, or deleted.'
    exit 1
}
) { throw 'RunId contains unsupported path characters.' }
    $runRecord = $null
    $runRecordPath = Join-Path $selectedRun.FullName 'launcher-run.json'
    if (Test-Path -LiteralPath $runRecordPath -PathType Leaf) {
        try { $runRecord = Get-Content -LiteralPath $runRecordPath -Raw | ConvertFrom-Json }
        catch { Write-Host '[Evidence] Run record unreadable; raw captures will still be packaged.' }
    }

    $recordMode = $null; $recordOutcome = $null; $recordStage = $null; $recordSourceCommit = $null; $recordSourceBranch = $null
    if ($null -ne $runRecord) {
        foreach ($property in @('mode', 'outcome', 'stage', 'sourceCommit', 'sourceBranch')) {
            if ($null -ne $runRecord.PSObject.Properties[$property]) {
                switch ($property) {
                    'mode' { $recordMode = $runRecord.mode }
                    'outcome' { $recordOutcome = $runRecord.outcome }
                    'stage' { $recordStage = $runRecord.stage }
                    'sourceCommit' { $recordSourceCommit = $runRecord.sourceCommit }
                    'sourceBranch' { $recordSourceBranch = $runRecord.sourceBranch }
                }
            }
        }
    }

    $relativeDestination = "data/diagnostics/launcher-runs/$runId"
    $destination = Join-Path $destinationRoot $runId
    $stage = 'evidence packaging'
    if (-not (Test-Path -LiteralPath (Join-Path $destination 'sync-manifest.json') -PathType Leaf)) {
        if (Test-Path -LiteralPath $destination) { throw "An incomplete destination already exists; inspect it manually: $destination" }
        $allowed = @('.json', '.csv', '.bin', '.log', '.txt', '.md', '.patch')
        $excluded = @('ExecuteInfo.txt', '.env')
        $files = @(Get-ChildItem -LiteralPath $selectedRun.FullName -File -Recurse | Where-Object {
            $allowed -contains $_.Extension.ToLowerInvariant() -and
            $excluded -notcontains $_.Name -and
            $_.Name -notmatch '\.(pfx|p12|pem|key|dmp|zip|user|config)$'
        })
        if ($files.Count -eq 0) { throw "No supported evidence files found in $($selectedRun.FullName)" }
        $oversized = @($files | Where-Object { $_.Length -gt 100MB })
        if ($oversized.Count -gt 0) { throw 'One or more evidence files exceed the 100 MB safety limit.' }

        New-Item -ItemType Directory -Force -Path $destinationRoot | Out-Null
        $temporary = Join-Path $destinationRoot (".$runId.partial-$([guid]::NewGuid().ToString('N'))")
        New-Item -ItemType Directory -Path $temporary | Out-Null
        try {
            $copied = New-Object 'System.Collections.Generic.List[string]'
            $utf8 = New-Object System.Text.UTF8Encoding($false)
            foreach ($file in $files) {
                $relative = $file.FullName.Substring($selectedRun.FullName.Length).TrimStart([char]92)
                $target = Join-Path $temporary $relative
                $targetDirectory = Split-Path -Parent $target
                New-Item -ItemType Directory -Force -Path $targetDirectory | Out-Null
                $extension = $file.Extension.ToLowerInvariant()
                if ($extension -in @('.json', '.csv', '.log', '.txt', '.md', '.patch')) {
                    $body = [System.IO.File]::ReadAllText($file.FullName)
                    $body = Protect-TextEvidence -Content $body
                    [System.IO.File]::WriteAllText($target, $body, $utf8)
                } else { Copy-Item -LiteralPath $file.FullName -Destination $target }
                $copied.Add(($relative.Replace('\', '/')))
            }

            if (-not $NonInteractive) {
                Write-Host ''
                Write-Host 'Optional operator notes; enter .done on its own line to finish.'
                $noteLines = New-Object 'System.Collections.Generic.List[string]'
                while ($true) {
                    $line = Read-Host
                    if ($line -eq '.done') { break }
                    $noteLines.Add($line)
                }
                if (@($noteLines | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }).Count -gt 0) {
                    $notes = Protect-TextEvidence -Content ($noteLines -join [Environment]::NewLine)
                    [System.IO.File]::WriteAllText((Join-Path $temporary 'operator-notes.md'), $notes, $utf8)
                    $copied.Add('operator-notes.md')
                }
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
            $manifest | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $temporary 'sync-manifest.json') -Encoding UTF8
            Move-Item -LiteralPath $temporary -Destination $destination
        }
        catch {
            # Keep the temporary package for recovery; never delete evidence automatically.
            throw
        }
        Write-Host "[Evidence] Packaged run $runId."
    }
    else { Write-Host "[Evidence] Existing complete package found: $relativeDestination" }

    # Build an evidence-only commit directly on the fetched remote head. A normal
    # branch push of local HEAD could accidentally publish unrelated local commits.
    $stage = 'create isolated evidence commit'
    $remoteLine = Get-GitText -Arguments @('ls-remote', 'origin', 'refs/heads/development')
    $remoteHead = ($remoteLine -split '\s+')[0]
    if ([string]::IsNullOrWhiteSpace($remoteHead) -or $remoteHead -notmatch '^[0-9a-f]{40,64}$') {
        throw 'Could not resolve the live origin/development commit.'
    }

    $indexPath = Join-Path $env:TEMP ("singularitybot-evidence-index-$([guid]::NewGuid().ToString('N'))")
    $previousIndex = $env:GIT_INDEX_FILE
    try {
        $env:GIT_INDEX_FILE = $indexPath
        Invoke-GitChecked -Arguments @('read-tree', $remoteHead) -FailureMessage 'Could not initialize isolated evidence index.'
        Invoke-GitChecked -Arguments @('add', '-f', '--', $relativeDestination) -FailureMessage 'Could not stage selected evidence in isolated index.'
        $tree = Get-GitText -Arguments @('write-tree')
        $commit = Get-GitText -Arguments @('commit-tree', $tree, '-p', $remoteHead, '-m', "Capture local SC2 match $runId")
    }
    finally {
        if ($null -eq $previousIndex) { Remove-Item Env:GIT_INDEX_FILE -ErrorAction SilentlyContinue }
        else { $env:GIT_INDEX_FILE = $previousIndex }
        if (Test-Path -LiteralPath $indexPath) { Remove-Item -LiteralPath $indexPath -Force }
        if (Test-Path -LiteralPath ($indexPath + '.lock')) { Remove-Item -LiteralPath ($indexPath + '.lock') -Force }
    }

    $stage = 'push isolated evidence commit'
    Invoke-GitChecked -Arguments @('push', 'origin', ($commit + ':refs/heads/development')) -FailureMessage 'Evidence-only push failed (the remote may have advanced). No unrelated local commits were pushed.'

    # Keep a clean checkout aligned when it was exactly at the remote parent.
    # read-tree updates only the index; update-ref is an expected-parent fast-forward.
    $localHead = Get-GitText -Arguments @('rev-parse', 'HEAD')
    if ($localHead -eq $remoteHead) {
        & git -C $repoRoot diff --quiet
        $worktreeClean = $LASTEXITCODE -eq 0
        & git -C $repoRoot diff --cached --quiet
        $indexClean = $LASTEXITCODE -eq 0
        if ($worktreeClean -and $indexClean) {
            Invoke-GitChecked -Arguments @('update-ref', 'refs/heads/development', $commit, $remoteHead) -FailureMessage 'Evidence was pushed, but local development could not be advanced safely.'
            Invoke-GitChecked -Arguments @('read-tree', $commit) -FailureMessage 'Evidence was pushed and branch advanced; local index refresh needs manual attention.'
        }
        else { Write-Host '[Git] Evidence was pushed from the remote parent; local tracked work was left untouched.' }
    }
    else { Write-Host '[Git] Evidence-only commit was pushed; local development has unrelated commits and was deliberately left untouched.' }
    Write-Host ''
    Write-Host '[SYNC COMPLETE] Evidence pushed to origin/development.'
    Write-Host "Run: $runId"
    Write-Host "Commit: $commit"
    Write-Host "Path: $relativeDestination"
    exit 0
}
catch {
    Write-Host ''
    Write-Host '[SYNC STOPPED] Evidence was not fully synchronized.'
    Write-Host "Stage: $stage"
    Write-Host $_.Exception.Message
    Write-Host 'Copied evidence and local commits are preserved. Nothing was reset, stashed, discarded, or deleted.'
    exit 1
}
) { throw "Run folder name is not safe to publish: $runId" }

    # Capture only the small set of source files that determine mode selection.
    # This is read-only with respect to the working tree and makes preserved local
    # edits reviewable when a launch behaves differently from committed development.
    $modeSourcePaths = @(
        'src/SingularityBot/Behavior/BotMatchConfiguration.cs',
        'src/SingularityBot/Behavior/BotDefinitionCatalog.cs',
        'src/SingularityBot/Program.cs',
        'src/SingularityBot.LocalHost/Program.cs',
        'tools/Run-LocalMatch.ps1'
    )
    $sourceStatus = & git -C $repoRoot status --short -- $modeSourcePaths 2>&1
    if ($LASTEXITCODE -eq 0 -and @($sourceStatus).Count -gt 0) {
        $statusText = Protect-TextEvidence -Content (($sourceStatus | Out-String).Trim())
        [System.IO.File]::WriteAllText((Join-Path $selectedRun.FullName 'local-mode-source-status.txt'), $statusText, (New-Object System.Text.UTF8Encoding($false)))
        $sourceDiff = & git -C $repoRoot diff HEAD -- $modeSourcePaths 2>&1
        if ($LASTEXITCODE -eq 0 -and @($sourceDiff).Count -gt 0) {
            $diffText = Protect-TextEvidence -Content ($sourceDiff | Out-String)
            [System.IO.File]::WriteAllText((Join-Path $selectedRun.FullName 'local-mode-source-diff.patch'), $diffText, (New-Object System.Text.UTF8Encoding($false)))
        }
    }
    $runRecord = $null
    $runRecordPath = Join-Path $selectedRun.FullName 'launcher-run.json'
    if (Test-Path -LiteralPath $runRecordPath -PathType Leaf) {
        try { $runRecord = Get-Content -LiteralPath $runRecordPath -Raw | ConvertFrom-Json }
        catch { Write-Host '[Evidence] Run record unreadable; raw captures will still be packaged.' }
    }

    $recordMode = $null; $recordOutcome = $null; $recordStage = $null; $recordSourceCommit = $null; $recordSourceBranch = $null
    if ($null -ne $runRecord) {
        foreach ($property in @('mode', 'outcome', 'stage', 'sourceCommit', 'sourceBranch')) {
            if ($null -ne $runRecord.PSObject.Properties[$property]) {
                switch ($property) {
                    'mode' { $recordMode = $runRecord.mode }
                    'outcome' { $recordOutcome = $runRecord.outcome }
                    'stage' { $recordStage = $runRecord.stage }
                    'sourceCommit' { $recordSourceCommit = $runRecord.sourceCommit }
                    'sourceBranch' { $recordSourceBranch = $runRecord.sourceBranch }
                }
            }
        }
    }

    $relativeDestination = "data/diagnostics/launcher-runs/$runId"
    $destination = Join-Path $destinationRoot $runId
    $stage = 'evidence packaging'
    if (-not (Test-Path -LiteralPath (Join-Path $destination 'sync-manifest.json') -PathType Leaf)) {
        if (Test-Path -LiteralPath $destination) { throw "An incomplete destination already exists; inspect it manually: $destination" }
        $allowed = @('.json', '.csv', '.bin', '.log', '.txt', '.md')
        $excluded = @('ExecuteInfo.txt', '.env')
        $files = @(Get-ChildItem -LiteralPath $selectedRun.FullName -File -Recurse | Where-Object {
            $allowed -contains $_.Extension.ToLowerInvariant() -and
            $excluded -notcontains $_.Name -and
            $_.Name -notmatch '\.(pfx|p12|pem|key|dmp|zip|user|config)$'
        })
        if ($files.Count -eq 0) { throw "No supported evidence files found in $($selectedRun.FullName)" }
        $oversized = @($files | Where-Object { $_.Length -gt 100MB })
        if ($oversized.Count -gt 0) { throw 'One or more evidence files exceed the 100 MB safety limit.' }

        New-Item -ItemType Directory -Force -Path $destinationRoot | Out-Null
        $temporary = Join-Path $destinationRoot (".$runId.partial-$([guid]::NewGuid().ToString('N'))")
        New-Item -ItemType Directory -Path $temporary | Out-Null
        try {
            $copied = New-Object 'System.Collections.Generic.List[string]'
            $utf8 = New-Object System.Text.UTF8Encoding($false)
            foreach ($file in $files) {
                $relative = $file.FullName.Substring($selectedRun.FullName.Length).TrimStart([char]92)
                $target = Join-Path $temporary $relative
                $targetDirectory = Split-Path -Parent $target
                New-Item -ItemType Directory -Force -Path $targetDirectory | Out-Null
                $extension = $file.Extension.ToLowerInvariant()
                if ($extension -in @('.json', '.csv', '.log', '.txt', '.md')) {
                    $body = [System.IO.File]::ReadAllText($file.FullName)
                    $body = Protect-TextEvidence -Content $body
                    [System.IO.File]::WriteAllText($target, $body, $utf8)
                } else { Copy-Item -LiteralPath $file.FullName -Destination $target }
                $copied.Add(($relative.Replace('\', '/')))
            }

            if (-not $NonInteractive) {
                Write-Host ''
                Write-Host 'Optional operator notes; enter .done on its own line to finish.'
                $noteLines = New-Object 'System.Collections.Generic.List[string]'
                while ($true) {
                    $line = Read-Host
                    if ($line -eq '.done') { break }
                    $noteLines.Add($line)
                }
                if (@($noteLines | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }).Count -gt 0) {
                    $notes = Protect-TextEvidence -Content ($noteLines -join [Environment]::NewLine)
                    [System.IO.File]::WriteAllText((Join-Path $temporary 'operator-notes.md'), $notes, $utf8)
                    $copied.Add('operator-notes.md')
                }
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
            $manifest | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $temporary 'sync-manifest.json') -Encoding UTF8
            Move-Item -LiteralPath $temporary -Destination $destination
        }
        catch {
            # Keep the temporary package for recovery; never delete evidence automatically.
            throw
        }
        Write-Host "[Evidence] Packaged run $runId."
    }
    else { Write-Host "[Evidence] Existing complete package found: $relativeDestination" }

    # Build an evidence-only commit directly on the fetched remote head. A normal
    # branch push of local HEAD could accidentally publish unrelated local commits.
    $stage = 'create isolated evidence commit'
    $remoteLine = Get-GitText -Arguments @('ls-remote', 'origin', 'refs/heads/development')
    $remoteHead = ($remoteLine -split '\s+')[0]
    if ([string]::IsNullOrWhiteSpace($remoteHead) -or $remoteHead -notmatch '^[0-9a-f]{40,64}$') {
        throw 'Could not resolve the live origin/development commit.'
    }

    $indexPath = Join-Path $env:TEMP ("singularitybot-evidence-index-$([guid]::NewGuid().ToString('N'))")
    $previousIndex = $env:GIT_INDEX_FILE
    try {
        $env:GIT_INDEX_FILE = $indexPath
        Invoke-GitChecked -Arguments @('read-tree', $remoteHead) -FailureMessage 'Could not initialize isolated evidence index.'
        Invoke-GitChecked -Arguments @('add', '-f', '--', $relativeDestination) -FailureMessage 'Could not stage selected evidence in isolated index.'
        $tree = Get-GitText -Arguments @('write-tree')
        $commit = Get-GitText -Arguments @('commit-tree', $tree, '-p', $remoteHead, '-m', "Capture local SC2 match $runId")
    }
    finally {
        if ($null -eq $previousIndex) { Remove-Item Env:GIT_INDEX_FILE -ErrorAction SilentlyContinue }
        else { $env:GIT_INDEX_FILE = $previousIndex }
        if (Test-Path -LiteralPath $indexPath) { Remove-Item -LiteralPath $indexPath -Force }
        if (Test-Path -LiteralPath ($indexPath + '.lock')) { Remove-Item -LiteralPath ($indexPath + '.lock') -Force }
    }

    $stage = 'push isolated evidence commit'
    Invoke-GitChecked -Arguments @('push', 'origin', ($commit + ':refs/heads/development')) -FailureMessage 'Evidence-only push failed (the remote may have advanced). No unrelated local commits were pushed.'

    # Keep a clean checkout aligned when it was exactly at the remote parent.
    # read-tree updates only the index; update-ref is an expected-parent fast-forward.
    $localHead = Get-GitText -Arguments @('rev-parse', 'HEAD')
    if ($localHead -eq $remoteHead) {
        & git -C $repoRoot diff --quiet
        $worktreeClean = $LASTEXITCODE -eq 0
        & git -C $repoRoot diff --cached --quiet
        $indexClean = $LASTEXITCODE -eq 0
        if ($worktreeClean -and $indexClean) {
            Invoke-GitChecked -Arguments @('update-ref', 'refs/heads/development', $commit, $remoteHead) -FailureMessage 'Evidence was pushed, but local development could not be advanced safely.'
            Invoke-GitChecked -Arguments @('read-tree', $commit) -FailureMessage 'Evidence was pushed and branch advanced; local index refresh needs manual attention.'
        }
        else { Write-Host '[Git] Evidence was pushed from the remote parent; local tracked work was left untouched.' }
    }
    else { Write-Host '[Git] Evidence-only commit was pushed; local development has unrelated commits and was deliberately left untouched.' }
    Write-Host ''
    Write-Host '[SYNC COMPLETE] Evidence pushed to origin/development.'
    Write-Host "Run: $runId"
    Write-Host "Commit: $commit"
    Write-Host "Path: $relativeDestination"
    exit 0
}
catch {
    Write-Host ''
    Write-Host '[SYNC STOPPED] Evidence was not fully synchronized.'
    Write-Host "Stage: $stage"
    Write-Host $_.Exception.Message
    Write-Host 'Copied evidence and local commits are preserved. Nothing was reset, stashed, discarded, or deleted.'
    exit 1
}
