# One-click Windows local match launchers

The match launchers in `launchers` reconcile Workshop development checkouts to remote `origin/development`, initialize pinned Git submodules, compile the LocalHost project, and start the selected local match. Remote `development` is authoritative: local edits and local-only commits on checked-out `development` branches are intentionally overwritten. A source build failure is the launch gate. Git update warnings, optional diagnostics, test status, and missing auxiliary inspection tools do not suppress a match attempt.

| Launcher | Bot race | Purpose |
|---|---|---|
| Run-SingularityBot-ForAssistant.cmd | Compiled default | Recommended baseline run |
| Run-SingularityBot-Terran.cmd | Terran | Explicit Terran run |
| Run-SingularityBot-TerranTrainer.cmd | Terran | Terran trainer launcher |
| Run-SingularityBot-Zerg.cmd | Zerg | Uses the host's registered default Zerg opener |
| Run-SingularityBot-ZergTrainer.cmd | Zerg | Same Zerg launch path as Run-SingularityBot-Zerg.cmd |
| Run-SingularityBot-Protoss.cmd | Protoss | Experimental Protoss opener |
| Run-SingularityBot-Random.cmd | Authored selection when available | Uses the authored race-selection definition; otherwise starts the compiled default |
| Run-SingularityBot-Mimic.cmd | Zerg | Human-led Zerg match; bot manages mineral-worker assignments only |
| Sync-SingularityBot-Results.cmd | N/A | Manually retries/packages a selected local run when automatic sync could not complete |
| Update-Workshop-Development.cmd | N/A | Fetches and safely fast-forwards local `development` branches for immediate child repositories under the shared `Source` folder |

## What the launcher does

1. Locates the repository relative to the clicked `.cmd` file. It does not depend on the current PowerShell directory.
2. Runs `tools/Update-WorkshopDevelopmentBranches.ps1` against the shared `Source` directory. For each checkout currently on `development`, it fetches `origin/development`, hard-resets the checked-out worktree to that remote commit, removes untracked non-ignored files (retrying cleanup up to three times for transient Windows file locks and listing remaining worktree items if cleanup stays blocked), then initializes pinned submodules recursively. This intentionally discards local tracked edits, staged changes, local-only commits, and untracked non-ignored files. If another branch is checked out, only the local `development` ref is advanced; the checked-out branch and worktree are left alone. An updater warning is reported, but it does not block the match attempt.
3. Builds `src/SingularityBot.LocalHost/SingularityBot.LocalHost.csproj` in Release with `--no-incremental`, so the build does not reuse stale incremental outputs. Restore is part of this build operation.
4. Verifies that the expected `src/SingularityBot.LocalHost/bin/Release/net10.0/SingularityBot.LocalHost.dll` exists, then executes that exact assembly with `dotnet`. It does not ask `dotnet run --no-build` to resolve an output a second time.
5. Starts LocalHost with the requested race/mode. No regression suite, dependency-graph inspector, or optional preflight script sits between a successful build and match launch.
6. Saves console output, LocalHost diagnostics, a launcher result record, and `launch-provenance.json` under the run folder. The provenance file records source HEAD, working-tree status, SHA-256 hashes of the launcher and mode-selection sources, the built host assembly, and the exact intended arguments.
7. Attempts to sync this run's evidence to `origin/development` when LocalHost exits. A sync failure is reported and does not change the match result.

**Launch contract:** update safe local Workshop checkouts, build the actual LocalHost project, then run. Do not require a clean Git tree. Do not turn updater, restore, test, dependency-inspection, diagnostics, or evidence-sync failures into launch gates. Only a failed LocalHost build prevents the run attempt; runtime failures are reported after LocalHost has been started.

The Zerg and ZergTrainer wrappers both call `Run-LocalMatch.ps1 -Mode Zerg`. That mode explicitly passes `--race=Zerg --mode=zerg.zergling.v1`. The separate Mimic launcher also uses the compiled Zergling mode and adds worker-only control; there is no Queen mode.

## Automatic evidence handoff and manual recovery

The normal match launcher attempts to sync its own run automatically after both a successful LocalHost exit and a launcher/build failure. If automatic sync fails, or you want to submit an earlier run, double-click `launchers\Sync-SingularityBot-Results.cmd`. The recovery sync program:

1. Lists local run folders under `%LOCALAPPDATA%\SingularityBot\Runs`, newest first; press Enter to choose the newest or enter another run number.
2. Copies supported JSON, CSV, binary timeline, text, and log files into `data/diagnostics/launcher-runs/<run-id>`.
3. Redacts known machine-specific repository/profile/OneDrive paths from text evidence. Binary SC2 timeline files are copied unchanged.
4. Lets you paste multi-line operator notes; finish with `.done` on its own line. These notes are stored with the selected run.
5. Fetches `origin/development`, stages the selected run folder in a temporary isolated Git index, creates an evidence-only commit on the fetched remote head, and pushes that commit to `development`. It never stages the real local index or advances the local branch after the push.
6. Prints the evidence commit SHA and repository path. Send that SHA in the conversation so the exact capture can be inspected.

It does not stage or commit unrelated changes, even if other files are already staged. The packaged evidence folder remains on disk after sync; the local branch, real index, and working tree are left as they were. If a push fails, the copied evidence remains intact; rerun the sync command with the same run ID after fixing connectivity/authentication. It never changes sibling repositories, resets/stashes/discards local work, touches `master`, publishes NuGet, or deploys Pages.

## Update all Workshop development checkouts

From any repo containing the launcher, double-click `launchers\Update-Workshop-Development.cmd`. It scans direct Workshop repositories under the shared `Source` folder and nested Git checkouts under each repository's `dependencies` folder. For every checkout currently on `development`, it fetches only `origin/development`, resets the local worktree to that remote commit, removes untracked non-ignored files, and initializes pinned submodules recursively. When another branch is checked out, it updates only the local `development` ref and leaves the current worktree alone. The updater never checks out, resets, or cleans `master`; it does not create commits, push source, publish NuGet, or deploy Pages.

## Race-selection truth

- Assistant baseline launches the compiled default without a race override.
- Explicit Terran passes `--race=Terran`.
- Zerg explicitly passes `--race=Zerg --mode=zerg.zergling.v1`. Queen is not a registered or selectable mode.
- Protoss passes `--race=Protoss` and selects its registered bounded opener.
- Random uses the authored definition when present; otherwise the wrapper falls back to the compiled default rather than stopping before launch.
- Mimic is a separate human-led Zerg worker-control path; it uses the same compiled Zergling mode with worker-only actions enabled.

## Requirements and recovery

- Windows PowerShell, .NET 10 SDK, and StarCraft II installed through Battle.net.
- The launcher does not preflight `ExecuteInfo.txt`, the installed map, or auxiliary tools. LocalHost is started after a successful build and reports any runtime/game-installation problem itself.
- Run the launcher from the repository's `launchers` folder or copy the shortcut; each wrapper resolves the repository relative to its own location.
- A failed LocalHost build is reported with its full log and prevents the match attempt. A LocalHost runtime failure is captured after the process has started.
- Original logs, `launch-provenance.json`, and structured diagnostics remain under the run folder.
- A successful LocalHost exit is not proof of a match win. Review game outcome, replay agreement, and strategy behavior separately.

The Windows Studio Build may validate PowerShell syntax and wrapper wiring, but that is not a substitute for starting the local StarCraft II client and observing a live match.
