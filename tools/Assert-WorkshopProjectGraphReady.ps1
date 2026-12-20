[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$ReportPath
)

# Conservative, read-only launch gate. Synchronization is deliberately a
# separate stage; this gate never changes a checkout or Git reference.
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if (-not (Test-Path -LiteralPath $ReportPath -PathType Leaf)) {
    throw "Dependency graph report is missing: $ReportPath"
}
$report = Get-Content -LiteralPath $ReportPath -Raw | ConvertFrom-Json
if ($report.mode -ne 'read-only') { throw "Unexpected graph report mode: $($report.mode)" }
if (@($report.projects).Count -eq 0) { throw 'Dependency graph contains no evaluated projects.' }

$failures = New-Object 'System.Collections.Generic.List[string]'
foreach ($project in @($report.projects)) {
    if (-not $project.exists) {
        $failures.Add("Missing project file: $($project.project)")
    }
}
foreach ($repository in @($report.repositories)) {
    $root = [string]$repository.root
    if ([string]::IsNullOrWhiteSpace($root)) {
        $failures.Add('A required project is not owned by a readable Git worktree.')
        continue
    }
    if ($repository.branch -ne 'development') {
        $failures.Add("$root is checked out on '$($repository.branch)', not development.")
    }
    if ($repository.relation -ne 'same') {
        $failures.Add("$root development relation is '$($repository.relation)' (expected same as fetched origin/development).")
    }
    $origin = & git -C $root remote get-url origin 2>$null
    if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace(($origin | Out-String).Trim())) {
        $failures.Add("$root has no readable origin remote.")
    } else {
        $remoteLine = @(& git -C $root ls-remote origin refs/heads/development 2>$null)
        $remoteExit = $LASTEXITCODE
        if ($remoteExit -ne 0 -or $remoteLine.Count -eq 0) {
            $failures.Add("$root origin has no readable development branch.")
        } else {
            $remoteSha = ([string]$remoteLine[0] -split '\\s+')[0]
            if ($remoteSha -ne [string]$repository.remoteDevelopment) {
                $failures.Add("$root cached origin/development is stale; expected remote $remoteSha but graph observed $($repository.remoteDevelopment).")
            }
        }
    }
    if ($repository.dirty) {
        $paths = @($repository.status | ForEach-Object { [string]$_ }) -join '; '
        $failures.Add("$root has local changes: $paths")
    }
}

if ($failures.Count -gt 0) {
    Write-Host '[DEPENDENCY PREFLIGHT FAILED] No restore, test, build, or launch may proceed.'
    foreach ($failure in $failures) { Write-Host " - $failure" }
    Write-Host 'Preserve local work. Synchronization or reconciliation must be performed explicitly and safely.'
    exit 1
}

Write-Host '[DEPENDENCY PREFLIGHT PASSED] Every evaluated project exists; each required worktree is clean, checked out on development, and exactly matches fetched origin/development.'
Write-Host 'No repository state was changed.'
exit 0
