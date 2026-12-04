# PowerShell local match and evidence workflow

**Purpose:** make a repeatable Windows operator path for updating the checkout, running one private local SC2 match with diagnostic logging, and syncing the resulting evidence to `development` for review.

This is a local development workflow, not a deployment to Battle.net, ladder, tournament, or a hosted server. The Runner's no-argument mode launches its local bot-vs-built-in-computer path. Do not add ladder arguments.

## Ground rules

- Run these commands in Windows PowerShell from the SingularityBot checkout.
- Use only the `development` branch. The repository's long-lived branch set is `development` and `master`.
- The checkout must be clean before updating. Do not stash, reset, discard, or overwrite local work to make the commands pass.
- Local diagnostics are enabled by default. This workflow also sets `SINGULARITYBOT_DIAGNOSTICS_DIR` explicitly so the output location is predictable.
- A match run is not considered a win or proof of a behavior merely because the process starts or exits successfully.
- Review evidence for personal paths or other sensitive local details before pushing. Do not commit credentials, tokens, or unrelated files.

## 1. Pull the latest development source

Open PowerShell and run:

```powershell
$ErrorActionPreference = 'Stop'
$repo = Join-Path $HOME 'source\TheSingularityWorkshop.SingularityBot'
Set-Location $repo

if (-not (Test-Path (Join-Path $repo '.git'))) {
    throw "Not a Git checkout: $repo"
}

$branch = git branch --show-current
if ($LASTEXITCODE -ne 0) { throw 'Could not determine the current branch.' }
if ($branch -ne 'development') {
    throw "Expected branch 'development', found '$branch'. Switch deliberately after inspecting your work."
}

$changes = git status --porcelain
if ($LASTEXITCODE -ne 0) { throw 'Could not inspect Git working tree.' }
if ($changes) {
    git status --short
    throw 'Working tree is not clean. Review or safely preserve these changes before pulling.'
}

git fetch origin
if ($LASTEXITCODE -ne 0) { throw 'git fetch failed.' }

git pull --ff-only origin development
if ($LASTEXITCODE -ne 0) { throw 'Fast-forward pull failed; stop and inspect the branch history.' }

git log -1 --format='Pulled commit: %H%nSubject: %s'
```

If your checkout is somewhere other than `$HOME\source\TheSingularityWorkshop.SingularityBot`, change only the `$repo` assignment. Do not run this against a dirty checkout.

The runner uses Workshop source dependencies. If this is a fresh checkout or its dependency checkouts are not initialized, follow [Windows development setup](windows-development-setup.md), section 4, before proceeding. That setup intentionally checks out dependency repositories from their own `development` branches.

## 2. Run one local match and capture logs

Confirm StarCraft II has been installed and launched at least once through Battle.net, and that `%USERPROFILE%\Documents\StarCraft II\ExecuteInfo.txt` exists. Confirm the configured local map is installed (currently `AcolyteLE.SC2Map`).

Run from the repository root:

```powershell
$ErrorActionPreference = 'Stop'
$repo = (Get-Location).Path
$diagnosticsDir = Join-Path $repo 'data\diagnostics'
New-Item -ItemType Directory -Force $diagnosticsDir | Out-Null

$stamp = (Get-Date).ToUniversalTime().ToString('yyyyMMddTHHmmssZ')
$consoleLog = Join-Path $diagnosticsDir "powershell-match-$stamp.log"

$previousDiagnosticsDir = $env:SINGULARITYBOT_DIAGNOSTICS_DIR
try {
    $env:SINGULARITYBOT_DIAGNOSTICS_DIR = $diagnosticsDir
    Write-Host "Structured diagnostics: $diagnosticsDir"
    Write-Host "PowerShell console log: $consoleLog"

    & dotnet run --project .\src\SingularityBot.Runner\SingularityBot.Runner.csproj --configuration Release 2>&1 |
        Tee-Object -FilePath $consoleLog

    if ($LASTEXITCODE -ne 0) {
        throw "The local Runner exited with code $LASTEXITCODE. Preserve the logs and report the failure; do not describe this as a completed match."
    }
}
finally {
    if ($null -eq $previousDiagnosticsDir) {
        Remove-Item Env:SINGULARITYBOT_DIAGNOSTICS_DIR -ErrorAction SilentlyContinue
    }
    else {
        $env:SINGULARITYBOT_DIAGNOSTICS_DIR = $previousDiagnosticsDir
    }
}
```

The Runner's default no-argument mode is the local single-player bot-vs-computer path. Let the match reach its useful end state, then close the game normally. The command captures Runner stdout/stderr in a timestamped PowerShell log; the Runner also writes its own timestamped `singularitybot-session-*.log` and structured diagnostic files.

Expected evidence under `data\diagnostics\` includes:

- `on-start-*.json` — match-start protocol inputs and initial observation.
- `opening-trace-*.csv` — timestamped per-frame opening/economy/action trace.
- `opening-trace-latest.csv` — stable tracked CSV snapshot for convenient comparison.
- `sc2-events-*.bin` — compact append-only event timeline.
- Other timestamped worker, economy, unit, terrain and route captures when emitted by the current build.

The terrain-calibration JSON/CSV may be written under `extracted\` by the spatial capture path. Preserve those files too when they are produced.

After the match, inspect the newest files:

```powershell
Get-ChildItem .\data\diagnostics -Force -File |
    Sort-Object LastWriteTime -Descending |
    Select-Object -First 30 LastWriteTime, Length, Name

git status --short
```

If the runner failed or the match did not reach the intended observation period, keep the failure logs; they are still useful evidence. Do not fabricate missing captures or label an incomplete run as a completed match.

## 3. Review, commit and sync the evidence

Run this only after the match and after reviewing the files. It stages only the known match-evidence locations, not the whole repository:

```powershell
$ErrorActionPreference = 'Stop'
$branch = git branch --show-current
if ($branch -ne 'development') { throw "Expected development, found '$branch'." }

git status --short

$evidencePaths = @()
if (Test-Path '.\data\diagnostics') { $evidencePaths += '.\data\diagnostics' }
if (Test-Path '.\extracted') { $evidencePaths += '.\extracted' }

if ($evidencePaths.Count -eq 0) {
    throw 'No evidence directories were found. Nothing was staged.'
}

git add -- $evidencePaths
if ($LASTEXITCODE -ne 0) { throw 'Could not stage the evidence paths.' }

Write-Host 'Staged evidence summary:'
git diff --cached --stat
Write-Host 'Staged paths:'
git diff --cached --name-only

# Inspect the staged patch and filenames before continuing.
git diff --cached
```

Check the staged filenames and contents. Remove any unrelated or sensitive item from the index before committing (for example, `git restore --staged -- path\to\file`; this does not delete the working file). Then commit and push:

```powershell
git commit -m "Capture local SC2 match diagnostics"
if ($LASTEXITCODE -ne 0) { throw 'Commit failed; inspect the staged changes and Git output.' }

git push origin development
if ($LASTEXITCODE -ne 0) { throw 'Push failed; preserve the commit and inspect the remote state before retrying.' }

git log -1 --format='Evidence commit: %H%nSubject: %s'
git status --short
```

A successful push makes the evidence available for review from the exact commit on `development`. Send the commit SHA (the command prints it) in the conversation. Do not merge to `master`, publish packages, deploy, or delete branches as part of this workflow.

## 4. What to send for analysis

Send the pushed commit SHA and, if the capture is small enough, attach the key files or point to their repository paths. At minimum, include:

1. `on-start-*.json`
2. `opening-trace-*.csv` and `opening-trace-latest.csv`
3. `sc2-events-*.bin`
4. Any terrain-calibration JSON/CSV produced
5. The timestamped `singularitybot-session-*.log` and `powershell-match-*.log` if there were startup, protocol, or diagnostic-writer problems

For a normal successful run, the commit SHA plus the committed captures is the handoff. I will analyze the observations and event timeline against the implemented behavior and test expectations. CI success and local runtime evidence remain separate proof categories.

## LLM/operator instruction

When continuing work on SingularityBot, treat this document and [Development Diagnostics](diagnostics.md) as the authoritative local-match procedure. The operator uses **Windows PowerShell** to update the checkout, launch the local Runner with diagnostic capture, inspect the generated files, and commit/push evidence to `development`. Do not substitute an assumed Bash workflow, claim to have run the user's local SC2 client, or infer match success from CI. After the operator supplies the pushed evidence commit, inspect the actual files before proposing behavior changes.
