[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$runRoot = Join-Path $env:LOCALAPPDATA 'SingularityBot\Runs'
$syncScript = Join-Path $PSScriptRoot 'Sync-LocalMatchResults.ps1'
$logRoot = Join-Path $env:LOCALAPPDATA 'SingularityBot\SyncLogs'
New-Item -ItemType Directory -Force -Path $logRoot | Out-Null
$stamp = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$logPath = Join-Path $logRoot "sync-$stamp.log"

try {
    if (-not (Test-Path -LiteralPath $syncScript -PathType Leaf)) { throw "Sync script is missing: $syncScript" }
    if (-not (Test-Path -LiteralPath $runRoot -PathType Container)) { throw "No local match-run folder exists: $runRoot" }
    $latest = Get-ChildItem -LiteralPath $runRoot -Directory | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($null -eq $latest) { throw "No local match runs were found under $runRoot" }

    Write-Host "[Sync] Repository: $repoRoot"
    Write-Host "[Sync] Selected newest run: $($latest.Name)"
    Write-Host "[Sync] Full output log: $logPath"
    Write-Host "[Sync] Running evidence-only publisher..."

    $output = & powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File $syncScript -RunId $latest.Name -NonInteractive 2>&1
    $syncExit = $LASTEXITCODE
    $output | Tee-Object -FilePath $logPath
    if ($syncExit -ne 0) {
        Write-Host "[Sync] FAILED with exit code $syncExit. Log preserved: $logPath"
        exit $syncExit
    }
    Write-Host "[Sync] SUCCESS. Log preserved: $logPath"
    exit 0
}
catch {
    $_ | Out-String | Tee-Object -FilePath $logPath -Append | Write-Host
    Write-Host "[Sync] FAILED. Log preserved: $logPath"
    exit 1
}