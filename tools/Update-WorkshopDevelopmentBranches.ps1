[CmdletBinding()]
param(
    [Parameter()][string]$SourceRoot
)

# Resolve the script location explicitly. $PSScriptRoot can be empty when this
# file is dot-sourced or invoked through a host that does not populate it.
if ([string]::IsNullOrWhiteSpace($SourceRoot)) {
    $scriptPath = $PSCommandPath
    if ([string]::IsNullOrWhiteSpace($scriptPath)) {
        $scriptPath = $MyInvocation.MyCommand.Path
    }
    if ([string]::IsNullOrWhiteSpace($scriptPath)) {
        throw 'Cannot determine the updater script path. Run launchers\\Update-Workshop-Development.cmd or pass -SourceRoot explicitly.'
    }
    $scriptDirectory = Split-Path -Parent $scriptPath
    $repositoryRoot = Split-Path -Parent $scriptDirectory
    $SourceRoot = Split-Path -Parent $repositoryRoot
}

# Workshop-wide safe updater:
# - discovers direct Workshop repositories under Source plus nested dependencies checkouts
# - fetches only origin/development and fast-forwards local development only when safe
# - ignores untracked build output but preserves tracked edits, divergent history and non-development worktrees
# - never checks out branches, changes master, resets, stashes, commits, pushes, or deploys
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$SourceRoot = (Resolve-Path -LiteralPath $SourceRoot).Path
$updated = 0
$alreadyCurrent = 0
$skipped = 0
$failed = 0

function ConvertTo-NativeArgument {
    param([Parameter(Mandatory = $true)][string]$Value)
    # Windows command-line quoting compatible with Windows PowerShell 5.1.
    $escaped = $Value -replace '(\\*)"', '$1$1\"'
    $escaped = $escaped -replace '(\\+)$', '$1$1'
    return '"' + $escaped + '"'
}

function Invoke-Git {
    param([string]$Repo, [string[]]$Arguments)

    # Process APIs keep native stderr out of PowerShell's error stream. Git's
    # expected "no such remote branch" response is therefore a normal report,
    # not a wall of NativeCommandError records.
    $startInfo = New-Object System.Diagnostics.ProcessStartInfo
    $gitExecutable = (Get-Command git.exe -ErrorAction Stop).Source
    $startInfo.FileName = $gitExecutable
    $allArguments = @('-C', $Repo) + @($Arguments)
    $startInfo.Arguments = (($allArguments | ForEach-Object { ConvertTo-NativeArgument -Value ([string]$_) }) -join ' ')
    $startInfo.WorkingDirectory = $Repo
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true

    $process = New-Object System.Diagnostics.Process
    $process.StartInfo = $startInfo
    try {
        [void]$process.Start()
        $stdoutTask = $process.StandardOutput.ReadToEndAsync()
        $stderrTask = $process.StandardError.ReadToEndAsync()
        $process.WaitForExit()
        $stdout = $stdoutTask.Result
        $stderr = $stderrTask.Result
        $combined = @($stdout.Trim(), $stderr.Trim()) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }
        return [pscustomobject]@{
            Code = $process.ExitCode
            Output = ($combined -join [Environment]::NewLine)
        }
    }
    finally {
        $process.Dispose()
    }
}

Write-Host ''
Write-Host '============================================================'
Write-Host ' WORKSHOP DEVELOPMENT BRANCH SYNCHRONIZER'
Write-Host '============================================================'
Write-Host "Source root: $SourceRoot"
Write-Host 'Discovery: direct Workshop checkouts plus nested dependencies Git worktrees.'
Write-Host 'Policy: origin/development only; master and NuGet remain untouched.'
Write-Host ''

$repositoryPaths = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
foreach ($directory in Get-ChildItem -LiteralPath $SourceRoot -Directory -Force) {
    if (Test-Path -LiteralPath (Join-Path $directory.FullName '.git')) {
        [void]$repositoryPaths.Add($directory.FullName)
        $nestedDependencies = Join-Path $directory.FullName 'dependencies'
        if (Test-Path -LiteralPath $nestedDependencies -PathType Container) {
            Get-ChildItem -LiteralPath $nestedDependencies -Directory -Recurse -Force -ErrorAction SilentlyContinue |
                Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName '.git') } |
                ForEach-Object { [void]$repositoryPaths.Add($_.FullName) }
        }
    }
}

# Process both direct repositories and nested dependency checkouts. The prior
# implementation populated this set but accidentally iterated direct children only.
$repositories = @($repositoryPaths | Sort-Object)
foreach ($repo in $repositories) {
    $repoName = Split-Path -Leaf $repo
    Write-Host ("[{0}]" -f $repoName)

    $top = Invoke-Git -Repo $repo -Arguments @('rev-parse', '--show-toplevel')
    if ($top.Code -ne 0) { Write-Host ("  SKIP: Git could not inspect this worktree (exit {0}): {1}" -f $top.Code, $top.Output); $skipped++; continue }

    $origin = Invoke-Git -Repo $repo -Arguments @('remote', 'get-url', 'origin')
    if ($origin.Code -ne 0 -or [string]::IsNullOrWhiteSpace($origin.Output)) {
        Write-Host '  SKIP: origin remote is not configured.'; $skipped++; continue
    }

    $fetch = Invoke-Git -Repo $repo -Arguments @('fetch', 'origin', '+refs/heads/development:refs/remotes/origin/development')
    if ($fetch.Code -ne 0) {
        if ($fetch.Output -match "couldn't find remote ref.*refs/heads/development|couldn't find remote ref.*development") {
            Write-Host '  SKIP: origin has no development branch.'
            $skipped++
        }
        else {
            Write-Host "  SKIP: fetch failed: $($fetch.Output)"
            $failed++
        }
        continue
    }

    $remote = Invoke-Git -Repo $repo -Arguments @('rev-parse', '--verify', 'refs/remotes/origin/development')
    if ($remote.Code -ne 0) {
        Write-Host '  SKIP: origin has no development branch.'; $skipped++; continue
    }

    # A branch can be at the exact remote commit while tracked files have been
    # deleted from its working tree. Treating that state as CURRENT leaves
    # launchers missing forever. Restore only tracked deletions on the checked-
    # out development worktree; never overwrite modified files or untracked data.
    $current = Invoke-Git -Repo $repo -Arguments @('branch', '--show-current')
    if ($current.Code -eq 0 -and $current.Output -eq 'development') {
        $deleted = Invoke-Git -Repo $repo -Arguments @('diff', '--name-only', '--diff-filter=D', 'HEAD', '--')
        if ($deleted.Code -eq 0 -and -not [string]::IsNullOrWhiteSpace($deleted.Output)) {
            foreach ($deletedPath in ($deleted.Output -split "`r?`n" | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })) {
                $remotePath = Invoke-Git -Repo $repo -Arguments @('cat-file', '-e', "origin/development:$deletedPath")
                if ($remotePath.Code -eq 0) {
                    $restoreSource = 'origin/development'
                }
                else {
                    $localPath = Invoke-Git -Repo $repo -Arguments @('cat-file', '-e', "HEAD:$deletedPath")
                    if ($localPath.Code -ne 0) { continue }
                    $restoreSource = 'HEAD'
                }
                $restore = Invoke-Git -Repo $repo -Arguments @('restore', "--source=$restoreSource", '--staged', '--worktree', '--', $deletedPath)
                if ($restore.Code -eq 0) {
                    Write-Host ("  RESTORED tracked deletion: {0} (source: {1})" -f $deletedPath, $restoreSource)
                }
                else {
                    Write-Host ("  WARNING: could not restore tracked deletion {0}: {1}" -f $deletedPath, $restore.Output)
                    $failed++
                }
            }
        }
    }
    $local = Invoke-Git -Repo $repo -Arguments @('rev-parse', '--verify', 'refs/heads/development')
    if ($local.Code -ne 0) {
        $create = Invoke-Git -Repo $repo -Arguments @('branch', 'development', 'origin/development')
        if ($create.Code -eq 0) { Write-Host '  CREATED local development tracking branch (without checkout).'; $updated++ }
        else { Write-Host "  SKIP: could not create local development: $($create.Output)"; $failed++ }
        continue
    }

    if ($local.Output -eq $remote.Output) {
        $trackedChanges = Invoke-Git -Repo $repo -Arguments @('diff', '--quiet', 'HEAD', '--')
        if ($trackedChanges.Code -eq 0) {
            Write-Host '  CURRENT (tracked files match origin/development).'
        }
        else {
            Write-Host '  COMMIT CURRENT; tracked local edits are present and preserved.'
        }
        $alreadyCurrent++
        continue
    }

    $remoteIsAncestor = Invoke-Git -Repo $repo -Arguments @('merge-base', '--is-ancestor', $remote.Output, $local.Output)
    if ($remoteIsAncestor.Code -eq 0) {
        Write-Host '  LOCAL development is ahead of origin; preserving local commits (no push).'
        $skipped++
        continue
    }

    $localIsAncestor = Invoke-Git -Repo $repo -Arguments @('merge-base', '--is-ancestor', $local.Output, $remote.Output)
    if ($localIsAncestor.Code -ne 0) {
        Write-Host '  SKIP: local and remote development diverged; manual reconciliation required.'
        $skipped++
        continue
    }

    $current = Invoke-Git -Repo $repo -Arguments @('branch', '--show-current')
    if ($current.Code -eq 0 -and $current.Output -eq 'development') {
        $trackedChanges = Invoke-Git -Repo $repo -Arguments @('diff', '--quiet', 'HEAD', '--')
        if ($trackedChanges.Code -ne 0) {
            # The local match launcher is the bootstrap into a clean remote build.
            # Update this one file only when it is independently clean relative to
            # HEAD; never overwrite a locally edited launcher or any other source.
            $launcherPath = 'tools/Run-LocalMatch.ps1'
            $launcherDirty = Invoke-Git -Repo $repo -Arguments @('diff', '--quiet', 'HEAD', '--', $launcherPath)
            if ($launcherDirty.Code -eq 0) {
                $launcherRestore = Invoke-Git -Repo $repo -Arguments @('restore', '--source=origin/development', '--worktree', '--', $launcherPath)
                if ($launcherRestore.Code -eq 0) {
                    Write-Host '  UPDATED clean launcher orchestrator from origin/development; all other local edits remain untouched.'
                }
                else {
                    Write-Host "  WARNING: could not update clean launcher orchestrator: $($launcherRestore.Output)"
                    $failed++
                }
            }
            else {
                Write-Host '  PRESERVED locally edited launcher orchestrator; no file was overwritten.'
            }
            Write-Host '  SKIP repository fast-forward: tracked local edits remain preserved.'
            $skipped++
            continue
        }
        $merge = Invoke-Git -Repo $repo -Arguments @('merge', '--ff-only', 'origin/development')
        if ($merge.Code -eq 0) { Write-Host '  FAST-FORWARDED checked-out development.'; $updated++ }
        else { Write-Host "  SKIP: fast-forward failed: $($merge.Output)"; $failed++ }
    }
    else {
        $ref = Invoke-Git -Repo $repo -Arguments @('update-ref', 'refs/heads/development', $remote.Output, $local.Output)
        if ($ref.Code -eq 0) { Write-Host '  FAST-FORWARDED local development ref (no checkout or worktree changes).'; $updated++ }
        else { Write-Host "  SKIP: branch changed concurrently; retry later. $($ref.Output)"; $failed++ }
    }
}

Write-Host ''
Write-Host '============================================================'
Write-Host ("Updated: {0} | Current: {1} | Preserved/skipped: {2} | Errors: {3}" -f $updated, $alreadyCurrent, $skipped, $failed)
Write-Host 'No master branch, package, commit, push, or Pages deployment was changed.'
Write-Host '============================================================'
if ($failed -gt 0) {
    Write-Host 'ERROR: one or more fetch/restore/fast-forward operations failed.'
    exit 2
}
exit 0
