[CmdletBinding()]
param(
    [string]$AnyAppRoot = (Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) 'AnyApp'),
    [string]$WorkshopSourceRoot = (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)),
    [string]$PublishDirectory = (Join-Path $env:LOCALAPPDATA 'SingularityWorkshop\AnyApp\Forge'),
    [string]$ForgeUrl = 'https://trentbest.github.io/TheSingularityWorkshop.SingularityBot/forge/',
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [switch]$SkipBrowser
)

# Resolve defaults after parameter binding. Some Windows PowerShell hosts leave
# automatic script-path variables empty while evaluating param() defaults.
$scriptPath = $PSCommandPath
if ([string]::IsNullOrWhiteSpace($scriptPath)) {
    $scriptPath = $MyInvocation.MyCommand.Path
}
if ([string]::IsNullOrWhiteSpace($scriptPath)) {
    throw 'Cannot determine the launcher script path. Run this file with -File or pass both -AnyAppRoot and -WorkshopSourceRoot.'
}
$scriptDirectory = Split-Path -Parent $scriptPath
$repositoryRoot = Split-Path -Parent $scriptDirectory
if ([string]::IsNullOrWhiteSpace($WorkshopSourceRoot)) {
    $WorkshopSourceRoot = Split-Path -Parent $repositoryRoot
}
if ([string]::IsNullOrWhiteSpace($AnyAppRoot)) {
    $AnyAppRoot = Join-Path $WorkshopSourceRoot 'AnyApp'
}

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$project = Join-Path $AnyAppRoot 'AnyApp.csproj'
$manifestPath = Join-Path $AnyAppRoot 'experiences\forge\1.0.0\manifest.json'

foreach ($requiredPath in @($project, $manifestPath)) {
    if (-not (Test-Path -LiteralPath $requiredPath -PathType Leaf)) {
        throw "Required AnyApp input was not found: $requiredPath. Pass -AnyAppRoot if the checkout is not a sibling of SingularityBot."
    }
}

if (-not (Test-Path -LiteralPath $WorkshopSourceRoot -PathType Container)) {
    throw "Workshop source root was not found: $WorkshopSourceRoot. Pass -WorkshopSourceRoot to the parent directory containing the Workshop checkouts."
}

$manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
$forgeBundle = @($manifest.bundles | Where-Object { [uint64]$_.bundleId -eq 3201 })
if ($forgeBundle.Count -ne 1) {
    throw "The AnyApp Forge manifest must contain exactly one Forge MicroBundle request (bundleId 3201)."
}

$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
if ($null -eq $dotnet) {
    throw '.NET SDK is required. Install the .NET 10 SDK and retry.'
}

New-Item -ItemType Directory -Force -Path $PublishDirectory | Out-Null

Write-Host ''
Write-Host '============================================================'
Write-Host ' SINGULARITYBOT FORGE — ANYAPP EXPERIENCE'
Write-Host '============================================================'
Write-Host "AnyApp source:       $AnyAppRoot"
Write-Host "Workshop sources:    $WorkshopSourceRoot"
Write-Host "Experience manifest: $manifestPath"
Write-Host "Publish directory:   $PublishDirectory"
Write-Host ''

$publishArguments = @(
    'publish',
    $project,
    '--configuration', $Configuration,
    '--runtime', 'win-x64',
    '--self-contained', 'false',
    '--output', $PublishDirectory,
    '-p:WorkshopUseRepositorySources=true',
    "-p:WorkshopSourceRoot=$WorkshopSourceRoot"
)

Write-Host '[1/3] Building the native AnyApp host from the local Workshop development sources...'
& dotnet @publishArguments
if ($LASTEXITCODE -ne 0) {
    throw "AnyApp publish failed with exit code $LASTEXITCODE."
}

$appExecutable = Join-Path $PublishDirectory 'AnyApp.exe'
if (-not (Test-Path -LiteralPath $appExecutable -PathType Leaf)) {
    throw "AnyApp publish completed without the expected Windows executable: $appExecutable"
}

Write-Host '[2/3] Launching the manifest-composed Forge Experience...'
$appArguments = @("--experience-file=$manifestPath")
$hostProcess = Start-Process -FilePath $appExecutable -ArgumentList $appArguments -WorkingDirectory $AnyAppRoot -PassThru
Write-Host "AnyApp process started (PID $($hostProcess.Id))."

if (-not $SkipBrowser) {
    Write-Host '[3/3] Opening the browser-based SingularityBot Forge editor...'
    try {
        $response = Invoke-WebRequest -Uri $ForgeUrl -Method Head -MaximumRedirection 5 -TimeoutSec 12
        if ($response.StatusCode -lt 200 -or $response.StatusCode -ge 400) {
            Write-Warning "Forge returned HTTP $($response.StatusCode). Opening the URL anyway."
        }
    }
    catch {
        Write-Warning "Could not verify the Pages deployment yet: $($_.Exception.Message)"
        Write-Warning 'The Pages workflow may still be deploying. The local AnyApp Forge host is already running.'
    }

    Start-Process -FilePath $ForgeUrl
}
else {
    Write-Host '[3/3] Browser launch skipped by request.'
}

Write-Host ''
Write-Host '[READY] AnyApp Forge is running.'
Write-Host 'The native AnyApp window hosts the Forge MicroBundle; the full BotDefinition authoring workbench opens in the browser.'
Write-Host 'The browser editor currently exports portable BotDefinition JSON. ServerSC2 match launch remains host-gated.'
