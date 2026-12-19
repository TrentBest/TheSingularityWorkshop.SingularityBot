# One-click Windows local match launchers

Five shortcuts live in the launchers folder. Double-click one; each opens a PowerShell window and keeps it open at the end so build, match, and sync output remains visible.

| Launcher | Bot race | Purpose |
|---|---|---|
| Run-SingularityBot-ForAssistant.cmd | Compiled default (currently Terran) | Assistant's recommended baseline run |
| Run-SingularityBot-Terran.cmd | Terran | Explicit user-selected Terran run |
| Run-SingularityBot-Zerg.cmd | Zerg | Explicit experimental Zergling opener |
| Run-SingularityBot-Protoss.cmd | Protoss | Explicit experimental Zealot opener |
| Run-SingularityBot-Random.cmd | Random accepted race | Uses the compiled race-selection policy and its acceptance gate |

## What every launcher does

1. Confirms the checkout is on development; it never switches branches.
2. Refuses to proceed with staged work or source/unrelated working-tree changes. Existing diagnostic/dependency folders are preserved; a Git sync conflict stops safely.
3. Fetches and fast-forwards origin/development, then updates any present documented sibling/fallback Workshop source checkouts on their clean development branches. Dependency revisions are recorded with the run.
4. Requires the .NET 10 SDK and the local StarCraft II ExecuteInfo.txt.
5. Runs the Release test suite and builds SingularityBot.LocalHost.
6. Starts one local bot-vs-computer match with the selected race.
7. Captures console output and structured diagnostics in an isolated local run directory, even when the LocalHost crashes.
8. Redacts the local repository/user paths in text evidence, copies only that run into data/diagnostics/launcher-runs/<run-id>, fast-forwards development again, and stages only that exact run directory.
9. Commits and pushes the run evidence to origin/development. A failed match is still synced as failure evidence; the launcher then exits non-zero.

The launchers update only clean development checkouts and do not reset, stash, discard, switch branches, or overwrite local work. A dirty dependency stops the run before build/match. They do not touch master, publish packages, run ladder mode, or deploy Pages. If the post-match Git sync or push fails, the local evidence and any local commit remain in place for manual recovery.

## Race-selection truth

- Assistant baseline launches the compiled default without a race override (currently the Terran Marine strategy); explicit Terran passes --race=Terran. This keeps the assistant's baseline distinct from an explicit user-selected race.
- Zerg and Protoss are explicit experimental opener modes. They are not represented as complete, sustainable race strategies.
- Random loads a BotDefinition with a random policy and allows the trusted host to intersect its declared race list with the race-selection acceptance catalogue. At present, Terran is the only race that has passed that stronger gate, so Random currently resolves to Terran. The Zerg and Protoss launchers remain available for deliberate experimental runs, but they are not silently promoted into the random pool.

## Requirements and recovery

- Windows PowerShell, Git for Windows, .NET 10 SDK, and StarCraft II installed through Battle.net.
- Launch StarCraft II through Battle.net once so `StarCraft II\ExecuteInfo.txt` exists under your Windows Documents known folder. The launcher resolves the configured Documents location (including OneDrive Known Folder redirection), then checks conventional profile/OneDrive fallbacks.
- Ensure AcolyteLE.SC2Map is directly under %ProgramFiles(x86)%\StarCraft II\Maps\AcolyteLE.SC2Map; a nested season folder alone is not enough for this LocalHost map setting.
- Run launchers from the repository's launchers folder or copy a shortcut; each resolves the repository relative to its own location.
- If a launcher stops before a match, read the error in the PowerShell window.
- If a match crashes, look under %LOCALAPPDATA%\SingularityBot\Runs for the original local capture and data/diagnostics/launcher-runs for the redacted repository copy.
- If the evidence push fails, do not rerun merely to regenerate the capture. Preserve the reported commit and use git status --short / git log -1 to recover the pending sync.

The Windows Studio Build #567 parses Run-LocalMatch.ps1 with Windows PowerShell and verifies all five wrapper-to-mode mappings. This validates syntax and wrapper wiring, not an end-to-end local SC2 run.

The script intentionally reports a successful LocalHost exit separately from a match win. Game outcome, replay agreement, and strategy acceptance still require evidence review.
