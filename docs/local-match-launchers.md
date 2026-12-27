# One-click Windows local match launchers

Eight match launchers, a manual results recovery shortcut, and a separate Workshop-wide development updater live in `launchers`. Every match launcher invokes the safe Workshop development updater before dependency inspection, restore, build, and launch. Match launchers automatically sync their run evidence when the local process exits; the manual sync shortcut remains available for recovery.

| Launcher | Bot race | Purpose |
|---|---|---|
| Run-SingularityBot-ForAssistant.cmd | Compiled default (currently Terran) | Recommended baseline run |
| Run-SingularityBot-Terran.cmd | Terran | Explicit Terran run |
| Run-SingularityBot-TerranTrainer.cmd | Terran | Terran trainer launcher |
| Run-SingularityBot-Zerg.cmd | Zerg | Experimental Queen opener through `Run-LocalMatch.ps1 -Mode Zerg` |
| Run-SingularityBot-ZergTrainer.cmd | Zerg | Zerg trainer through `Run-LocalMatch.ps1 -Mode Zerg` |
| Run-SingularityBot-Protoss.cmd | Protoss | Experimental Protoss Zealot opener |
| Run-SingularityBot-Random.cmd | Random accepted race | Uses the host's race-selection acceptance gate |
| Run-SingularityBot-Mimic.cmd | Zerg | Human-led Zerg match; bot manages mineral-worker assignments only |
| Sync-SingularityBot-Results.cmd | N/A | Manually retries/packages a selected local run when automatic sync could not complete |
| Update-Workshop-Development.cmd | N/A | Fetches and safely fast-forwards local `development` branches for immediate child repositories under the shared `Source` folder |

## What the launcher does

1. Locates the repository relative to the clicked `.cmd` file. It does not depend on the current PowerShell directory.
2. Runs `tools/Update-WorkshopDevelopmentBranches.ps1` against the shared `Source` directory. It fetches only `origin/development` and fast-forwards local `development` refs only when safe. Dirty tracked work, local-ahead/diverged history, and non-development checkouts are preserved; no reset, stash, checkout, source commit, source push, or `master` update occurs.
3. Checks the .NET 10 SDK and StarCraft II's local `ExecuteInfo.txt`; the LocalHost resolves the executable and configured map using the game installation data.
4. Evaluates the selected LocalHost project's actual MSBuild `ProjectReference` graph recursively and records repository branch/commit/dirty status in `workshop-project-graph.json`.
5. Runs the Release regression suite as **non-blocking diagnostics**. Test restore or test failures are preserved in their own logs and recorded in `launcher-run.json`; neither prevents the player build or launch.
6. Restores and builds `SingularityBot.LocalHost` in Release. A real restore/compiler/build failure still stops the launch because there is no runnable player to start.
7. Starts the local bot-vs-computer session with the selected race.
8. Saves console output, LocalHost diagnostics, the dependency graph, test exit codes, and a launcher result record under `%LOCALAPPDATA%\\SingularityBot\\Runs\\<run-id>`.

**Launch contract:** update safe local Workshop checkouts, build the player, then launch it. Regression tests report quality; they are not a launch authorization gate. The Zerg and ZergTrainer wrappers both call `Run-LocalMatch.ps1 -Mode Zerg`, selecting `--race=Zerg --mode=zerg.queen.v1` from the local checkout after the safe updater has had its opportunity to fast-forward it. There is no temporary Queen-only clone in this launcher path. A dirty or divergent checkout is deliberately preserved and built as-is; test failures are logged, while actual compile/build failures remain fatal.

When LocalHost exits (successfully or with a failure), the launcher automatically invokes the evidence sync in noninteractive mode. It packages that exact run, redacts text paths, commits only its evidence folder, and pushes `development`. If automatic sync fails, the run remains local and the manual sync shortcut can retry it. The launcher never resets, stashes, discards, or commits unrelated source files. It does not touch `master`, publish packages, run ladder mode, or deploy Pages.

## Automatic evidence handoff and manual recovery

The normal match launcher syncs its own run automatically when LocalHost exits. If automatic sync fails, or you want to submit an earlier run, double-click `launchers\\Sync-SingularityBot-Results.cmd`. The recovery sync program:

1. Lists local run folders under `%LOCALAPPDATA%\\SingularityBot\\Runs`, newest first; press Enter to choose the newest or enter another run number.
2. Copies supported JSON, CSV, binary timeline, text, and log files into `data/diagnostics/launcher-runs/<run-id>`.
3. Redacts known machine-specific repository/profile/OneDrive paths from text evidence. Binary SC2 timeline files are copied unchanged.
4. Lets you paste multi-line operator notes; finish with `.done` on its own line. These notes are stored with the selected run.
5. Fetches `origin/development`; it fast-forwards this SingularityBot checkout only when that is safe, commits only the selected run folder, and pushes `development`.
6. Prints the evidence commit SHA and repository path. Send that SHA in the conversation so the exact capture can be inspected.

It does not stage or commit unrelated changes, even if other files are already staged. It never changes sibling repositories, resets/stashes/discards local work, touches `master`, publishes NuGet, or deploys Pages. If a push fails after the local evidence commit, the commit and copied evidence remain intact; rerun the sync command after fixing connectivity/authentication. An existing package is not overwritten on retry.

The sync command requires Git, an `origin` remote, and configured `user.name` / `user.email`. Git authentication may prompt normally. Review operator notes before syncing; do not paste credentials, tokens, or private personal information.

## Update all Workshop development checkouts

From any repo containing the launcher, double-click `launchers\\Update-Workshop-Development.cmd`. It scans immediate child directories of the shared `Source` folder and fetches only `origin/development` for Git worktrees with an `origin` remote. It fast-forwards an existing local `development` branch only when the remote is strictly ahead and the update is safe. If `development` is checked out, the worktree must be clean; if another branch is checked out, only the local `development` ref is advanced without checkout. Missing branches can be created without checkout.

Diverged branches, locally-ahead branches, dirty checked-out `development` worktrees, missing remotes, and fetch errors are reported and preserved for manual review. The separate updater remains available for a Workshop-wide refresh. The match launcher invokes this same updater automatically before building. Neither path switches branches, resets, cleans, stashes, commits source, pushes source, changes `master`, publishes NuGet, or deploys Pages.

## Race-selection truth

- Assistant baseline launches the compiled default without a race override (currently the Terran Marine strategy); explicit Terran passes `--race=Terran`.
- Zerg launches the experimental `zerg.queen.v1` opener from a temporary clean `origin/development` checkout; it is not a complete sustainable race strategy. Protoss is also an experimental opener, not a complete sustainable race strategy.
- Random loads the authored BotDefinition and intersects its declared race list with the host's race-selection acceptance catalogue. At this checkpoint, Terran is the only accepted race, so Random currently resolves to Terran.

## Requirements and recovery

- Windows PowerShell, .NET 10 SDK, and StarCraft II installed through Battle.net. Git is not required by the launch path.
- Launch StarCraft II through Battle.net once, reach the main menu, and exit so `StarCraft II\ExecuteInfo.txt` exists. The launcher checks the Windows Documents known folder (including OneDrive redirection), then conventional profile/OneDrive fallbacks.
- Ensure `AcolyteLE.SC2Map` exists somewhere under `%ProgramFiles(x86)%\StarCraft II\Maps`. Season subfolders are supported.
- Run the launcher from the repository's `launchers` folder or copy the shortcut; each wrapper resolves the repository relative to its own location.
- Regression test failures are warnings and are retained in `dotnet-regression-tests.log`; they do not stop the launch. If startup stops, the PowerShell window identifies a genuine prerequisite, host restore, build, or match-launch failure. Keep the entire output.
- Original logs and structured diagnostics remain under `%LOCALAPPDATA%\SingularityBot\Runs`. A failure record is written there whenever the run directory was created.
- A restore/build error is a real source/dependency issue; the launcher does not hide it by switching to NuGet packages or changing project references.
- A successful LocalHost exit is not proof of a match win. Review game outcome, replay agreement, and strategy behavior separately.

The Windows Studio Build parses the local-match launcher, read-only dependency inspector, dependency readiness gate, results-sync and updater PowerShell scripts, and verifies the match-wrapper mode mappings—including both Queen clean-source wrappers—plus both double-click utility wrappers. This validates syntax and wrapper wiring, not an end-to-end local SC2 match or authenticated Git push. A live operator run is still required to verify this machine's SC2 installation, API configuration, and map.
