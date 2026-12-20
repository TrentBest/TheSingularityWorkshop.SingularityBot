[CmdletBinding()]
param()
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$inspector = Join-Path $repoRoot 'tools/Inspect-WorkshopProjectGraph.ps1'
$readiness = Join-Path $repoRoot 'tools/Assert-WorkshopProjectGraphReady.ps1'
if (-not (Test-Path -LiteralPath $inspector -PathType Leaf)) { throw "Inspector missing: $inspector" }
if (-not (Test-Path -LiteralPath $readiness -PathType Leaf)) { throw "Readiness gate missing: $readiness" }
$temp = Join-Path ([IO.Path]::GetTempPath()) ("workshop-graph-test-" + [guid]::NewGuid().ToString('N'))
$targetRepo = Join-Path $temp 'Target'
$dependencyRepo = Join-Path $targetRepo 'Sibling/Dependency'
$targetProject = Join-Path $targetRepo 'App/App.csproj'
$dependencyProject = Join-Path $dependencyRepo 'Dependency.csproj'
New-Item -ItemType Directory -Force -Path (Split-Path -Parent $targetProject), $dependencyRepo | Out-Null
function Invoke-Git {
    param([string]$Directory, [string[]]$Arguments)
    & git -C $Directory @Arguments
    if ($LASTEXITCODE -ne 0) { throw "git $($Arguments -join ' ') failed in $Directory" }
}
function Initialize-TestRepo {
    param([string]$Directory)
    New-Item -ItemType Directory -Force -Path $Directory | Out-Null
    & git init -b development $Directory | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "git init failed: $Directory" }
    Invoke-Git $Directory @('config','user.name','Workshop Graph Test')
    Invoke-Git $Directory @('config','user.email','workshop-graph-test@example.invalid')
    Set-Content -LiteralPath (Join-Path $Directory 'seed.txt') -Value 'fixture'
    Invoke-Git $Directory @('add','seed.txt')
    Invoke-Git $Directory @('commit','-m','fixture baseline')
    $head = (& git -C $Directory rev-parse HEAD).Trim()
    Invoke-Git $Directory @('update-ref','refs/remotes/origin/development',$head)
}
try {
    Initialize-TestRepo $targetRepo
    Initialize-TestRepo $dependencyRepo
    @'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
  <ItemGroup><ProjectReference Include="../Sibling/Dependency/Dependency.csproj" /></ItemGroup>
</Project>
'@ | Set-Content -LiteralPath $targetProject
    @'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
</Project>
'@ | Set-Content -LiteralPath $dependencyProject
    Set-Content -LiteralPath (Join-Path $targetRepo '.gitignore') -Value 'Sibling/'
    Invoke-Git $targetRepo @('add','App/App.csproj','.gitignore')
    Invoke-Git $targetRepo @('commit','-m','add target project fixture')
    Invoke-Git $dependencyRepo @('add','Dependency.csproj')
    Invoke-Git $dependencyRepo @('commit','-m','add dependency project fixture')
    # Model a fetched origin/development after all fixture setup commits.
    foreach ($directory in @($targetRepo, $dependencyRepo)) {
        $head = (& git -C $directory rev-parse HEAD).Trim()
        Invoke-Git $directory @('update-ref','refs/remotes/origin/development',$head)
        $bareRemote = "$directory-origin.git"
        & git init --bare $bareRemote | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "Could not initialize fixture origin: $bareRemote" }
        Invoke-Git $directory @('remote','add','origin',$bareRemote)
        Invoke-Git $directory @('push','origin','development')
    }
    $reportPath = Join-Path $temp 'graph.json'
    & powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File $inspector -TargetProject $targetProject -OutputPath $reportPath
    if ($LASTEXITCODE -ne 0) { throw "Inspector exited with code $LASTEXITCODE" }
    $report = Get-Content -LiteralPath $reportPath -Raw | ConvertFrom-Json
    if ($report.mode -ne 'read-only') { throw 'Inspector did not identify read-only mode.' }
    if ($report.projects.Count -ne 2) { throw "Expected target plus one dependency; got $($report.projects.Count)." }
    if (@($report.projects | Where-Object { -not $_.exists }).Count -ne 0) { throw 'A valid project reference was reported missing.' }
    if (@($report.repositories | Where-Object { $_.branch -ne 'development' -or $_.relation -ne 'same' -or $_.dirty }).Count -ne 0) {
        throw 'Clean development fixture repositories were not reported as current.'
    }
    & powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File $readiness -ReportPath $reportPath
    if ($LASTEXITCODE -ne 0) { throw 'Readiness gate rejected clean/current dependency fixtures.' }

    # A missing transitive project must block even if the repository statuses are clean.
    $missingProjectReport = Join-Path $temp 'missing-project.json'
    $missingProject = $report | ConvertTo-Json -Depth 12 | ConvertFrom-Json
    $missingProject.projects[1].exists = $false
    $missingProject.projects[1].project = Join-Path $dependencyRepo 'Missing.csproj'
    $missingProject | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $missingProjectReport
    & powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File $readiness -ReportPath $missingProjectReport
    if ($LASTEXITCODE -eq 0) { throw 'Readiness gate accepted a missing referenced project.' }
    Set-Content -LiteralPath (Join-Path $dependencyRepo 'untracked.fixture') -Value 'preserve me'
    & powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File $inspector -TargetProject $targetProject -OutputPath $reportPath
    if ($LASTEXITCODE -ne 0) { throw "Inspector failed on dirty fixture with code $LASTEXITCODE" }
    $dirtyReport = Get-Content -LiteralPath $reportPath -Raw | ConvertFrom-Json
    $dependencyStates = @($dirtyReport.repositories | Where-Object {
        [IO.Path]::GetFullPath([string]$_.root) -ieq [IO.Path]::GetFullPath($dependencyRepo)
    })
    if ($dependencyStates.Count -ne 1) {
        throw "Expected exactly one dependency worktree report for '$dependencyRepo'; found $($dependencyStates.Count)."
    }
    $dependencyState = $dependencyStates[0]
    if (-not $dependencyState.dirty -or -not ($dependencyState.status -match 'untracked.fixture')) { throw 'Untracked dependency file was not reported.' }
    if (-not (Test-Path -LiteralPath (Join-Path $dependencyRepo 'untracked.fixture'))) { throw 'Inspector unexpectedly removed the untracked fixture.' }
    & powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File $readiness -ReportPath $reportPath
    if ($LASTEXITCODE -eq 0) { throw 'Readiness gate accepted an untracked dirty dependency.' }
    # The nonzero exit is the expected assertion result, not the test process result.
    $global:LASTEXITCODE = 0
    Write-Host 'PASS: recursive ProjectReference resolution, nested Git worktree ownership, clean/current readiness, missing-project rejection, and untracked-file preservation/rejection.'
}
finally {
    if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Recurse -Force }
}
