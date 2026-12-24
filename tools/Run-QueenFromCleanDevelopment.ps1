[CmdletBinding()]
param()

# Run the Queen opener from a fresh development checkout so preserved staged
# source edits in the operator's worktree cannot silently select an older mode.
# The scratch checkout is a sibling of the operator's repo so relative Workshop
# project references resolve to the same sibling source repositories.
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$operatorRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$runId = ([DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ') + '-queen-clean')
$scratchRoot = Join-Path (Split-Path $operatorRoot -Parent) ('.SingularityBot-Queen-' + $runId)
$exitCode = 1

try {
    $branch = (& git -C $operatorRoot branch --show-current 2>&1 | Out-String).Trim()
    if ($LASTEXITCODE -ne 0 -or $branch -ne 'development') {
        throw 'Queen clean-launch is restricted to the operator checkout on development.'
    }

    $origin = (& git -C $operatorRoot remote get-url origin 2>&1 | Out-String).Trim()
    if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($origin)) {
        throw 'The operator checkout has no readable origin remote.'
    }

    Write-Host '[Queen] Creating an isolated checkout of origin/development.'
    Write-Host '[Queen] Existing staged, unstaged, and untracked operator work will not be touched.'
    & git clone --single-branch --branch development --no-tags $origin $scratchRoot
    if ($LASTEXITCODE -ne 0) {
        throw 'Could not clone origin/development into the temporary Queen build checkout.'
    }

    foreach ($setting in @('user.name', 'user.email')) {
        $value = (& git -C $operatorRoot config $setting 2>$null | Out-String).Trim()
        if (-not [string]::IsNullOrWhiteSpace($value)) {
            & git -C $scratchRoot config $setting $value
            if ($LASTEXITCODE -ne 0) { throw "Could not copy Git setting $setting into the temporary checkout." }
        }
    }

    $sourceCommit = (& git -C $scratchRoot rev-parse HEAD 2>&1 | Out-String).Trim()
    if ($LASTEXITCODE -ne 0 -or $sourceCommit -notmatch '^[0-9a-f]{40}$') {
        throw 'Could not identify the clean Queen source commit.'
    }
    Write-Host "[Queen] Clean source commit: $sourceCommit"
    Write-Host '[Queen] Starting the standard Zerg launcher from that clean source tree.'

    $launcher = Join-Path $scratchRoot 'tools\Run-LocalMatch.ps1'
    if (-not (Test-Path -LiteralPath $launcher -PathType Leaf)) {
        throw "Clean development launcher is missing: $launcher"
    }

    & powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File $launcher -Mode Zerg
    $exitCode = $LASTEXITCODE
    if ($exitCode -ne 0) {
        Write-Host "[Queen] Clean-source launcher returned exit code $exitCode."
    }
    else {
        Write-Host '[Queen] Clean-source launcher completed. Check the synced run evidence for match-level acceptance.'
    }
}
catch {
    Write-Host ''
    Write-Host '[QUEEN CLEAN LAUNCH STOPPED]'
    Write-Host $_.Exception.Message
    $exitCode = 1
}
finally {
    if (Test-Path -LiteralPath $scratchRoot -PathType Container) {
        try {
            Remove-Item -LiteralPath $scratchRoot -Recurse -Force
            Write-Host '[Queen] Temporary source checkout removed; operator worktree was not changed.'
        }
        catch {
            Write-Host "[Queen] Could not remove temporary checkout; it remains at $scratchRoot"
        }
    }
}

exit $exitCode
