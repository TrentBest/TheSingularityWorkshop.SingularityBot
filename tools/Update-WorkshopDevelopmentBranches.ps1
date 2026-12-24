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
$ErrorActionPreference = 'Continue'
$SourceRoot = (Resolve-Path -LiteralPath $SourceRoot).Path
$updated = 0
$alreadyCurrent = 0
$skipped = 0
$failed = 0

function Invoke-Git {
    param([string]$Repo, [string[]]$Arguments)
    $output = & git -C $Repo @Arguments 2>&1
    $code = $LASTEXITCODE
    return [pscustomobject]@{ Code = $code; Output = (($output | Out-String).Trim()) }
}

Write-Host ''
Write-Host '============================================================'
Write-Host ' WORKSHOP DEVELOPMENT BRANCH SYNCHRONIZER'
Write-Host '============================================================'
Write-Host "Source root: $SourceRoot"
Write-Host "Discovery: direct Workshop checkouts plus nested dependencies Git worktrees."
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
$repositories = @(Get-ChildItem -LiteralPath $SourceRoot -Directory -Force | Where-Object {
    (Test-Path -LiteralPath (Join-Path $_.FullName '.git'))
})
foreach ($directory in $repositories) {
    $repo = $directory.FullName
    Write-Host ("[{0}]" -f $directory.Name)

    $top = Invoke-Git -Repo $repo -Arguments @('rev-parse', '--show-toplevel')
    if ($top.Code -ne 0) { Write-Host '  SKIP: not a readable Git worktree.'; $skipped++; continue }

    $origin = Invoke-Git -Repo $repo -Arguments @('remote', 'get-url', 'origin')
    if ($origin.Code -ne 0 -or [string]::IsNullOrWhiteSpace($origin.Output)) {
        Write-Host '  SKIP: origin remote is not configured.'; $skipped++; continue
    }

    $fetch = Invoke-Git -Repo $repo -Arguments @('fetch', 'origin', '+refs/heads/development:refs/remotes/origin/development')
    if ($fetch.Code -ne 0) {
        Write-Host "  SKIP: fetch failed: $($fetch.Output)"; $failed++; continue
    }

    $remote = Invoke-Git -Repo $repo -Arguments @('rev-parse', '--verify', 'refs/remotes/origin/development')
    if ($remote.Code -ne 0) {
        Write-Host '  SKIP: origin has no development branch.'; $skipped++; continue
    }
    $local = Invoke-Git -Repo $repo -Arguments @('rev-parse', '--verify', 'refs/heads/development')
    if ($local.Code -ne 0) {
        $create = Invoke-Git -Repo $repo -Arguments @('branch', 'development', 'origin/development')
        if ($create.Code -eq 0) { Write-Host '  CREATED local development tracking branch (without checkout).'; $updated++ }
        else { Write-Host "  SKIP: could not create local development: $($create.Output)"; $failed++ }
        continue
    }

    if ($local.Output -eq $remote.Output) { Write-Host '  CURRENT'; $alreadyCurrent++; continue }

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
            Write-Host '  SKIP: development has tracked local edits; untracked build output is ignored and all files are preserved.'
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
if ($failed -gt 0) { Write-Host 'WARNING: one or more fetch/fast-forward operations failed; preserved local checkouts will still be used by the match launcher.' }
exit 0
