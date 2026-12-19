# One-click Windows local match launchers

Five shortcuts live in the `launchers` folder. Double-click the one you want; it opens a PowerShell window and keeps it open so startup output and any error remain visible.

| Launcher | Bot race | Purpose |
|---|---|---|
| Run-SingularityBot-ForAssistant.cmd | Compiled default (currently Terran) | Recommended baseline run |
| Run-SingularityBot-Terran.cmd | Terran | Explicit Terran run |
| Run-SingularityBot-Zerg.cmd | Zerg | Experimental Zergling opener |
| Run-SingularityBot-Protoss.cmd | Protoss | Experimental Protoss Zealot opener |
| Run-SingularityBot-Random.cmd | Random accepted race | Uses the host's race-selection acceptance gate |

## What the launcher does

1. Locates the repository relative to the clicked `.cmd` file. It does not depend on the current PowerShell directory.
2. Checks the .NET 10 SDK and StarCraft II's local `ExecuteInfo.txt`; the LocalHost resolves the executable and configured map using the game installation data.
3. Restores the test and LocalHost projects from the source checkouts already present on this machine.
4. Runs the Release regression suite.
5. Builds `SingularityBot.LocalHost` in Release.
6. Starts the local bot-vs-computer session with the selected race.
7. Saves console output, LocalHost diagnostics, and a launcher result record under `%LOCALAPPDATA%\SingularityBot\Runs\<run-id>`.

**Most important reliability change:** this is now a launch workflow, not a Git maintenance workflow. It does not fetch, pull, switch branches, require clean working trees, or update sibling dependencies. It builds the exact local source tree that MSBuild resolves. A local change or untracked folder in `FSM_API` (including `SingularityWarehouse\`) is not, by itself, a reason to block startup. If that source is actually incompatible, restore/build will report the real compiler or project-reference error.

It never resets, stashes, discards, stages, commits, or pushes any source or diagnostic files. It does not touch `master`, publish packages, run ladder mode, or deploy Pages. Updating source checkouts and reviewing/pushing match evidence are deliberately separate operator actions; neither is allowed to prevent a local match from starting.

## Race-selection truth

- Assistant baseline launches the compiled default without a race override (currently the Terran Marine strategy); explicit Terran passes `--race=Terran`.
- Zerg and Protoss are explicit experimental opener modes, not complete sustainable race strategies.
- Random loads the authored BotDefinition and intersects its declared race list with the host's race-selection acceptance catalogue. At this checkpoint, Terran is the only accepted race, so Random currently resolves to Terran.

## Requirements and recovery

- Windows PowerShell, .NET 10 SDK, and StarCraft II installed through Battle.net. Git is not required by the launch path.
- Launch StarCraft II through Battle.net once, reach the main menu, and exit so `StarCraft II\ExecuteInfo.txt` exists. The launcher checks the Windows Documents known folder (including OneDrive redirection), then conventional profile/OneDrive fallbacks.
- Ensure `AcolyteLE.SC2Map` exists somewhere under `%ProgramFiles(x86)%\StarCraft II\Maps`. Season subfolders are supported.
- Run the launcher from the repository's `launchers` folder or copy the shortcut; each wrapper resolves the repository relative to its own location.
- If startup stops, the PowerShell window identifies the failed stage (preflight, restore, tests, build, or match launch). Keep the entire output.
- Original logs and structured diagnostics remain under `%LOCALAPPDATA%\SingularityBot\Runs`. A failure record is written there whenever the run directory was created.
- A restore/build error is a real source/dependency issue; the launcher does not hide it by switching to NuGet packages or changing project references.
- A successful LocalHost exit is not proof of a match win. Review game outcome, replay agreement, and strategy behavior separately.

The Windows Studio Build parses `Run-LocalMatch.ps1` with Windows PowerShell and verifies all five wrapper-to-mode mappings. This validates syntax and wrapper wiring, not an end-to-end local SC2 run. A live operator run is still required to verify this machine's SC2 installation, API configuration, and map.
