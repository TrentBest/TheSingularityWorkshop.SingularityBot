[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$ReportPath
)

# Best-effort, non-destructive source updater for the exact MSBuild graph.
# A failed or unsafe update never blocks compilation of the local checkout.
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if (-not (Test-Path -LiteralPath $ReportPath -PathType Leaf)) {
    throw "Dependency graph report is missing: $ReportPath"
}
$report = Get-Content -LiteralPath $ReportPath -Raw | ConvertFrom-Json
if ($report.mode -ne 'read-only' -or @($report.repositories).Count -eq 0) {
    throw 'The dependency graph is invalid or contains no Git repositories.'
}

$updated = 0
$skipped = 0
foreach ($repository in @($report.repositories)) {
    $root = [string]$repository.root
    if ([string]::IsNullOrWhiteSpace($root) -or -not (Test-Path -LiteralPath $root -PathType Container)) {
        Write-Warning "Skipping source update for missing/unreadable worktree: $root"
        $skipped++
        continue
    }

    $origin = & git -C $root remote get-url origin 2>$null
    if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace(($origin | Out-String).Trim())) {
        Write-Warning "$root has no origin remote; compiling its existing local checkout."
        $skipped++
        continue
    }

    Write-Host "[Source update] Fetching origin/development: $root"
    & git -C $root fetch origin 'refs/heads/development:refs/remotes/origin/development'
    if ($LASTEXITCODE -ne 0) {
        Write-Warning "Fetch failed for $root; compiling its existing local checkout."
        $skipped++
        continue
    }

    $branch = (& git -C $root branch --show-current 2>$null | Out-String).Trim()
    if ($LASTEXITCODE -ne 0 -or $branch -ne 'development') {
        Write-Warning "$root is on '$branch', not development; branch is preserved and its current source will be compiled."
        $skipped++
        continue
    }

    & git -C $root diff --quiet HEAD --
    if ($LASTEXITCODE -ne 0) {
        Write-Warning "$root has tracked local edits; preserving them and compiling the current working tree."
        $skipped++
        continue
    }

    $head = (& git -C $root rev-parse HEAD 2>$null | Out-String).Trim()
    $remoteHead = (& git -C $root rev-parse refs/remotes/origin/development 2>$null | Out-String).Trim()
    if ($LASTEXITCODE -ne 0 -or -not $head -or -not $remoteHead) {
        Write-Warning "Could not resolve both development commits for $root; compiling its current checkout."
        $skipped++
        continue
    }

    & git -C $root merge-base --is-ancestor $head $remoteHead 2>$null
    $localIsAncestor = ($LASTEXITCODE -eq 0)
    & git -C $root merge-base --is-ancestor $remoteHead $head 2>$null
    $remoteIsAncestor = ($LASTEXITCODE -eq 0)

    if ($localIsAncestor -and $remoteIsAncestor) {
        Write-Host "[Source update] Already current: $root"
        continue
    }
    if (-not $localIsAncestor) {
        Write-Warning "$root is ahead of or diverged from origin/development; no ref is moved and local source will be compiled."
        $skipped++
        continue
    }

    & git -C $root merge --ff-only origin/development
    if ($LASTEXITCODE -ne 0) {
        Write-Warning "Fast-forward failed for $root; no destructive recovery was attempted. Compile the resulting local checkout."
        $skipped++
        continue
    }
    Write-Host "[Source update] Fast-forwarded: $root"
    $updated++
}

Write-Host "[Source update complete] Fast-forwarded: $updated; preserved/skipped: $skipped."
Write-Host 'No checkout, reset, clean, stash, commit, push, master update, or package publish was performed.'
exit 0
