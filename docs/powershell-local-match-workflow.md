# PowerShell local match and evidence workflow

**Purpose:** document the separate Windows operator tasks of updating source checkouts, launching one private local SC2 match through a .NET 10 development host, and optionally reviewing/syncing evidence to `development`. The double-click updater scans every direct Workshop checkout under the shared `Source` folder plus nested Git checkouts under each repo's `dependencies` folder. It fetches `origin/development` and makes each checked-out local `development` worktree match the remote by default. The match launcher runs this workspace synchronization before a non-incremental LocalHost build and direct execution of the resulting assembly; after the match it syncs only that run's diagnostics.

This is a local development workflow, not a deployment to Battle.net, ladder, tournament, or a hosted server. The LocalHost's no-argument mode launches its local bot-vs-built-in-computer path. Do not add ladder arguments.

For the one-click operator path, use the race launcher documented in [Local match launchers](local-match-launchers.md). It updates safe development checkouts automatically, preserves dirty or divergent local source, performs a non-incremental build, and executes the exact resulting LocalHost assembly. The manual steps below remain available for deliberate source updates, recovery, inspection, and optional evidence publication.

## Ground rules

- Run these commands in Windows PowerShell from the SingularityBot checkout.
- Use only the `development` branch. The repository's long-lived branch set is `development` and `master`.
- Remote `origin/development` is authoritative. The updater intentionally overwrites tracked edits, staged changes, divergent local commits, and untracked non-ignored files in a checked-out `development` worktree. Do not keep local source changes there; commit development work remotely. The updater does not use `git clean -x`, so ignored build caches remain. Nested Git repositories under `dependencies` are discovered and updated independently.
- Local diagnostics are enabled by default. This workflow also sets `SINGULARITYBOT_DIAGNOSTICS_DIR` explicitly so the output location is predictable.
- A match run is not considered a win or proof of a behavior merely because the process starts or exits successfully.
- Review evidence for personal paths or other sensitive local details before pushing. Do not commit credentials, tokens, or unrelated files.

## 1. Known Windows checkout layout

The operator's confirmed checkout for this run is:

~~~text
C:\Users\TheSi\OneDrive\Desktop\Workshop02\Source\SingularityBot
~~~

This is the SingularityBot repository root (the directory containing its .git, src, tests, and project files). The local source dependency observed beneath it is:

~~~text
C:\Users\TheSi\OneDrive\Desktop\Workshop02\Source\SingularityBot\dependencies\DataWarehouse
~~~

dependencies\DataWarehouse is its own Git checkout, on development, tracking origin/development. Its reported working tree was clean. It is not a Git submodule in the parent SingularityBot repository. Consequently, the parent repository reports the containing directory as ?? dependencies/ even though DataWarehouse itself is a valid, clean checkout. Do not stage dependencies/ in the SingularityBot repository and do not delete, move, reset, or stash the nested checkout.

The path above is the confirmed machine-specific path, not a universal clone location. For another machine, set $repo to that machine's actual SingularityBot checkout.

## 2. Update all local Workshop development checkouts

Double-click `launchers\\Update-Workshop-Development.cmd` from the SingularityBot checkout. The script resolves the shared `Source` directory automatically, scans sibling Workshop repositories and nested `dependencies` Git worktrees, and fetches only `origin/development`.

For every checkout currently on `development`, the updater runs `git reset --hard origin/development` followed by `git clean -fd`. This is intentional: remote development is authoritative and local tracked edits, staged changes, local-only commits, and untracked non-ignored files are discarded. Ignored files (including normal `bin/` and `obj/` caches) are retained. Nested Git repositories are not force-deleted; they are discovered and synchronized as independent checkouts.

If another branch is checked out, the updater moves only the local `development` ref to the fetched remote commit and leaves the checked-out branch and worktree alone. In particular, it never checks out, resets, or cleans `master`. It never pushes source, creates commits, publishes NuGet packages, or deploys Pages.

To run it from PowerShell:

```powershell
$repo = (Get-Location).Path
& (Join-Path $repo 'tools\\Update-WorkshopDevelopmentBranches.ps1') -SourceRoot (Split-Path -Parent $repo)
```

The same synchronizer runs automatically at the beginning of every double-click match launcher. Local match evidence is stored separately under `%LOCALAPPDATA%\\SingularityBot\\Runs`; publish a selected run with `tools\\Sync-LocalMatchResults.ps1` before an update if you want to ensure a pending run is pushed first.

## 3. Legacy manual single-repository update reference (not the normal workflow)

Open Windows PowerShell and run this version for the confirmed checkout. It validates the nested DataWarehouse repository separately, permits only the known parent-level ?? dependencies/ status, and still stops for any other parent changes. If the dependency folder contains additional entries, stop and inspect them rather than broadening the allow-list blindly.

~~~powershell
$ErrorActionPreference = 'Stop'
$repo = 'C:\Users\TheSi\OneDrive\Desktop\Workshop02\Source\SingularityBot'
Set-Location -LiteralPath $repo

if (-not (Test-Path (Join-Path $repo '.git'))) {
    throw "Not a Git checkout: $repo"
}

$branch = git branch --show-current
if ($LASTEXITCODE -ne 0) { throw 'Could not determine the current branch.' }
if ($branch -ne 'development') {
    throw "Expected branch 'development', found '$branch'. Switch deliberately after inspecting your work."
}

$dependencyRoot = Join-Path $repo 'dependencies'
$dataWarehouse = Join-Path $dependencyRoot 'DataWarehouse'
if (-not (Test-Path (Join-Path $dataWarehouse '.git'))) {
    throw "Expected the separate DataWarehouse Git checkout at $dataWarehouse"
}
$dependencyEntries = @(Get-ChildItem -LiteralPath $dependencyRoot -Force)
if ($dependencyEntries.Count -ne 1 -or $dependencyEntries[0].Name -ne 'DataWarehouse') {
    $dependencyEntries | Select-Object Mode, Name
    throw 'Unexpected contents under dependencies. Inspect every entry before allowing the parent untracked directory.'
}

$dataWarehouseBranch = git -C $dataWarehouse branch --show-current
if ($LASTEXITCODE -ne 0) { throw 'Could not read DataWarehouse branch.' }
if ($dataWarehouseBranch -ne 'development') {
    throw "Expected DataWarehouse development branch, found '$dataWarehouseBranch'."
}
$dataWarehouseChanges = git -C $dataWarehouse status --porcelain
if ($LASTEXITCODE -ne 0) { throw 'Could not inspect DataWarehouse working tree.' }
if ($dataWarehouseChanges) {
    git -C $dataWarehouse status --short
    throw 'DataWarehouse has local changes. Preserve and inspect them before proceeding.'
}

$changes = @(git status --porcelain)
if ($LASTEXITCODE -ne 0) { throw 'Could not inspect SingularityBot working tree.' }
$unexpectedChanges = @($changes | Where-Object { $_ -ne '?? dependencies/' })
if ($unexpectedChanges.Count -gt 0) {
    git status --short
    throw 'SingularityBot has changes beyond the validated DataWarehouse checkout. Preserve or resolve them before pulling.'
}

Write-Host 'Validated expected nested checkout: dependencies\DataWarehouse (development, clean).'
Write-Host 'Parent status is limited to the expected untracked dependencies directory.'

git fetch origin
if ($LASTEXITCODE -ne 0) { throw 'git fetch failed.' }

git pull --ff-only origin development
if ($LASTEXITCODE -ne 0) { throw 'Fast-forward pull failed; stop and inspect the branch history.' }

git log -1 --format='Pulled commit: %H%nSubject: %s'
~~~

If this is a fresh checkout or other required dependency checkouts are not initialized, follow [Windows development setup](windows-development-setup.md), section 4. That setup describes all source dependencies and their development branches. This recorded operator layout confirms only the nested DataWarehouse checkout; do not infer that the other dependency checkouts are present.

The bot project uses Workshop source dependencies. A nested dependency is its own repository with its own branch and working tree; updating the parent repository does not update that dependency. Update dependencies only through their documented safe procedure, after inspecting each checkout. The protected `src/SingularityBot.Runner` project remains unchanged; its original .NET 8 target is incompatible with the bot's .NET 10 target, so use the separate `src/SingularityBot.LocalHost` project for local development runs.

## 4. Run one local match and capture logs

The double-click match launcher first reconciles the local Workshop development checkouts to `origin/development`, including initialization of pinned Git submodules. It intentionally overwrites local changes on checked-out `development` branches. It then performs a non-incremental Release build of LocalHost and invokes the exact DLL emitted by that build. A failed build prevents launch; a successful build proceeds directly to LocalHost execution. Whether the build succeeds or fails, the runner writes a run record and attempts to synchronize that run's evidence automatically.

To run the tests manually for diagnosis without treating their result as a launch gate:

```powershell
dotnet test .\\tests\\SingularityBot.Tests\\SingularityBot.Tests.csproj --configuration Release
$regressionExitCode = $LASTEXITCODE
if ($regressionExitCode -ne 0) {
    Write-Warning "Regression tests failed with exit code $regressionExitCode; inspect the output, then continue with the local player build."
}
```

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

    & dotnet run --project .\src\SingularityBot.LocalHost\SingularityBot.LocalHost.csproj --configuration Release 2>&1 |
        Tee-Object -FilePath $consoleLog

    if ($LASTEXITCODE -ne 0) {
        throw "The LocalHost exited with code $LASTEXITCODE. Preserve the logs and report the failure; do not describe this as a completed match."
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

The LocalHost's default no-argument mode is the local single-player bot-vs-computer path. Let the match reach its useful end state, then close the game normally. The command captures LocalHost stdout/stderr in a timestamped PowerShell log; the bot also writes its own timestamped `singularitybot-session-*.log` and structured diagnostic files.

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

## 5. Sync one selected match run

The normal evidence publisher reads runs from `%LOCALAPPDATA%\\SingularityBot\\Runs`. It does not stage the repository's whole diagnostics folder, and it does not push unrelated local source commits.

Run from the SingularityBot checkout:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\\tools\\Sync-LocalMatchResults.ps1
```

The script lists available runs newest-first; press Enter to select the newest, or enter a run number. For unattended/newest-run sync:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\\tools\\Sync-LocalMatchResults.ps1 -NonInteractive
```

To select a specific run:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\\tools\\Sync-LocalMatchResults.ps1 -RunId 'YOUR-RUN-ID' -NonInteractive
```

Evidence sync fetches the live `origin/development` head and creates an isolated evidence-only commit on top of it. Dirty or divergent local Git state does not block publication, and the script does not reset, clean, stage, commit, or push the local worktree. It publishes only the selected run folder under `data/diagnostics/launcher-runs/<run-id>`.

The sync validates required launcher metadata and launch provenance, redacts known local filesystem roots from text evidence, copies supported diagnostic files, and enforces the 100 MB per-file limit. Review sensitive evidence before syncing; do not include credentials, tokens, or unrelated personal files. A successful run prints the evidence commit SHA. Send that SHA for analysis.

Because the broad-spectrum updater deliberately cleans untracked files in checked-out `development` repositories, sync pending match evidence before running the updater if you have a run you want published. The source run under `%LOCALAPPDATA%` remains separate from the repository and is not removed by the updater.

## 6. What to send for analysis

Send the pushed commit SHA and, if the capture is small enough, attach the key files or point to their repository paths. At minimum, include:

1. `on-start-*.json`
2. `opening-trace-*.csv` and `opening-trace-latest.csv`
3. `sc2-events-*.bin`
4. Any terrain-calibration JSON/CSV produced
5. The timestamped `singularitybot-session-*.log` and `powershell-match-*.log` if there were startup, protocol, or diagnostic-writer problems

For a normal successful run, the commit SHA plus the committed captures is the handoff. I will analyze the observations and event timeline against the implemented behavior and test expectations. CI success and local runtime evidence remain separate proof categories.

## LLM/operator instruction

When continuing work on SingularityBot, treat this document and [Development Diagnostics](diagnostics.md) as the manual source-update and evidence-inspection procedure. The operator uses the **double-click launcher** for the normal local start path: it updates Workshop checkouts from remote `development`, initializes pinned submodules, builds the actual LocalHost project, and starts the requested match. Local edits on checked-out `development` branches are disposable; `master` is never reset or cleaned. The runner automatically attempts to sync diagnostics after both successful and failed runs. Do not let optional checks, diagnostics, or evidence-sync failures suppress a match attempt; only a failed LocalHost build blocks launch. Do not ask the operator to edit source files, substitute an assumed Bash workflow, claim to have run the local SC2 client, or infer match success from CI. After the operator supplies observations or an evidence commit, inspect the actual files before proposing behavior changes.
