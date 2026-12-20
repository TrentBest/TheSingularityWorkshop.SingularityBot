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
    $SourceRoot = Split-Path -Parent $scriptDirectory
}

# Workshop-wide safe updater:
# - fetches only origin/development in each immediate child repository
# - fast-forwards local development only when it is an ancestor of origin/development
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
Write-Host 'Policy: origin/development only; master and NuGet remain untouched.'
Write-Host ''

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
        $status = Invoke-Git -Repo $repo -Arguments @('status', '--porcelain', '--untracked-files=normal')
        if ($status.Code -ne 0 -or -not [string]::IsNullOrWhiteSpace($status.Output)) {
            Write-Host '  SKIP: development is checked out with local changes; nothing was overwritten.'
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
if ($failed -gt 0) { exit 1 }
exit 0
