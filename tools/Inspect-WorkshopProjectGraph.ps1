[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$TargetProject,
    [Parameter()][string]$OutputPath
)

# Read-only diagnostic. Evaluates the exact ProjectReference items MSBuild sees,
# recursively follows existing projects, and reports the owning Git worktree.
# It never fetches, checks out, edits, stages, commits, or pushes anything.
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Invoke-GitText {
    param([string]$Directory, [string[]]$Arguments)
    $value = & git -C $Directory @Arguments 2>$null
    if ($LASTEXITCODE -ne 0) { return $null }
    return (($value | Out-String).Trim())
}

function Get-WorktreeStatus {
    param([string]$ProjectDirectory)
    $root = Invoke-GitText -Directory $ProjectDirectory -Arguments @('rev-parse', '--show-toplevel')
    if ([string]::IsNullOrWhiteSpace($root)) {
        return [ordered]@{ root = $null; branch = $null; head = $null; remoteDevelopment = $null; relation = 'not-a-git-worktree'; dirty = $null; status = @() }
    }

    $branch = Invoke-GitText -Directory $root -Arguments @('branch', '--show-current')
    $head = Invoke-GitText -Directory $root -Arguments @('rev-parse', 'HEAD')
    $remote = Invoke-GitText -Directory $root -Arguments @('rev-parse', '--verify', 'refs/remotes/origin/development')
    $statusLines = @(& git -C $root status --porcelain=v1 --untracked-files=normal 2>$null)
    $statusCode = $LASTEXITCODE
    if ($statusCode -ne 0) { $statusLines = @('git status unavailable') }
    $relation = 'remote-development-not-fetched-or-missing'
    if ($remote) {
        & git -C $root merge-base --is-ancestor $head $remote 2>$null
        $headBehind = ($LASTEXITCODE -eq 0)
        & git -C $root merge-base --is-ancestor $remote $head 2>$null
        $headAhead = ($LASTEXITCODE -eq 0)
        if ($headBehind -and $headAhead) { $relation = 'same' }
        elseif ($headBehind) { $relation = 'behind' }
        elseif ($headAhead) { $relation = 'ahead' }
        else { $relation = 'diverged' }
    }

    return [ordered]@{
        root = $root
        branch = $branch
        head = $head
        remoteDevelopment = $remote
        relation = $relation
        dirty = ($statusLines.Count -gt 0)
        status = @($statusLines)
    }
}

function Get-EvaluatedReferences {
    param([string]$ProjectPath)
    $raw = & dotnet msbuild $ProjectPath '-getItem:ProjectReference' '-nologo' 2>&1
    $code = $LASTEXITCODE
    if ($code -ne 0) {
        throw "MSBuild evaluation failed for '$ProjectPath': $($raw -join [Environment]::NewLine)"
    }
    $jsonText = ($raw | Out-String).Trim()
    if ([string]::IsNullOrWhiteSpace($jsonText)) { return @() }
    try { $document = $jsonText | ConvertFrom-Json }
    catch { throw "MSBuild did not return parseable -getItem JSON for '$ProjectPath': $jsonText" }

    $items = $document.Items.ProjectReference
    if ($null -eq $items) { return @() }
    $references = @()
    foreach ($item in @($items)) {
        $fullPath = $null
        if ($item.PSObject.Properties['FullPath']) { $fullPath = [string]$item.FullPath }
        if ([string]::IsNullOrWhiteSpace($fullPath)) {
            $include = [string]$item.Identity
            if ([string]::IsNullOrWhiteSpace($include)) { continue }
            $fullPath = [IO.Path]::GetFullPath((Join-Path (Split-Path -Parent $ProjectPath) $include))
        }
        $references += [IO.Path]::GetFullPath($fullPath)
    }
    return @($references | Sort-Object -Unique)
}

$target = [IO.Path]::GetFullPath($TargetProject)
if (-not (Test-Path -LiteralPath $target -PathType Leaf)) { throw "Target project does not exist: $target" }
$queue = New-Object 'System.Collections.Generic.Queue[string]'
$queue.Enqueue($target)
$visited = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
$projects = New-Object 'System.Collections.ArrayList'
$repositories = @{}

while ($queue.Count -gt 0) {
    $project = $queue.Dequeue()
    if (-not $visited.Add($project)) { continue }
    $exists = Test-Path -LiteralPath $project -PathType Leaf
    $entry = [ordered]@{ project = $project; exists = $exists; references = @(); repository = $null }
    if ($exists) {
        $directory = Split-Path -Parent $project
        $entry.repository = Get-WorktreeStatus -ProjectDirectory $directory
        $key = $entry.repository.root
        if ($key) { $repositories[$key] = $entry.repository }
        $references = @(Get-EvaluatedReferences -ProjectPath $project)
        $entry.references = $references
        foreach ($reference in $references) {
            if (-not (Test-Path -LiteralPath $reference -PathType Leaf)) {
                $missing = [ordered]@{ project = $reference; exists = $false; references = @(); repository = $null }
                [void]$projects.Add($missing)
                continue
            }
            $queue.Enqueue($reference)
        }
    }
    [void]$projects.Add($entry)
}

$report = [ordered]@{
    generatedAtUtc = [DateTime]::UtcNow.ToString('o')
    targetProject = $target
    mode = 'read-only'
    projects = $projects.ToArray()
    repositories = @($repositories.Values | ForEach-Object { $_ })
    safety = 'No fetch, checkout, file modification, staging, commit, or push was performed.'
}
$json = $report | ConvertTo-Json -Depth 12
if (-not [string]::IsNullOrWhiteSpace($OutputPath)) {
    $parent = Split-Path -Parent ([IO.Path]::GetFullPath($OutputPath))
    if (-not (Test-Path -LiteralPath $parent)) { New-Item -ItemType Directory -Force -Path $parent | Out-Null }
    [IO.File]::WriteAllText([IO.Path]::GetFullPath($OutputPath), $json, (New-Object System.Text.UTF8Encoding($false)))
}
Write-Host 'Evaluated MSBuild dependency graph (read-only):'
foreach ($item in $projects) {
    $state = if ($item.exists) { 'FOUND' } else { 'MISSING' }
    Write-Host ("  [{0}] {1}" -f $state, $item.project)
    if ($item.repository) {
        Write-Host ("         Git: {0} | branch={1} | origin/development={2} | dirty={3}" -f $item.repository.root, $item.repository.branch, $item.repository.relation, $item.repository.dirty)
    }
}
if ($OutputPath) { Write-Host "Report: $OutputPath" }
Write-Host 'Diagnostic only: no repository or working-tree state was changed.'
