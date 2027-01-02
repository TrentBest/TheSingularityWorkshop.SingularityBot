# Windows Development Setup and Local Terran Testing

**Target:** local, private StarCraft II bot-vs-computer development on Windows  
**Current status:** the local Terran bot has a four-Barracks Marine-production path, observation-driven construction/production job tracking, and a Marine combat planner with focus fire, cooldown repositioning and withdrawal. The latest operator-run AcolyteLE session reached loop 2815 and produced a Marine, then failed when rally logic assumed the enemy start was resolved. A fail-closed guard and regression test are committed; Build #2853 passed 813 tests and validated 71 stamped HTML pages at source revision `0fc8a3c78b5dc4bf6a9734d4703594da0173aa28`; Studio Windows Build #567 passed including Windows PowerShell validation of the final local runner and five wrappers. A controlled local rerun is pending; no win or terminal result is claimed.

## 1. Install the development prerequisites

1. Finish installing StarCraft II through the official Battle.net client.
2. Install the **.NET 10 SDK** (not only the runtime). The bot and `SingularityBot.LocalHost` target `.NET 10`; Studio targets `.NET 10 for Windows`. The protected upstream `SingularityBot.Runner` remains at its original .NET 8 target and is not used or modified by this development workflow.
3. Install Git for Windows.
4. Visual Studio Community 2026 with the **.NET desktop development** workload.

Open a new PowerShell window after installing the SDK and verify:

```powershell
dotnet --info
git --version
```

The SDK list should include a `10.0.x` SDK.

## 2. Initialize the StarCraft II local API files

1. Let Battle.net finish the game installation and any updates.
2. Launch StarCraft II normally at least once, allow it to reach the main menu, then exit the game.
3. Confirm that `StarCraft II\ExecuteInfo.txt` exists under your active Windows Documents known folder. If Documents is redirected by OneDrive Known Folder Move, that may be under your OneDrive directory rather than directly under `%USERPROFILE%`. The local launcher asks Windows for the configured Documents location first, then checks conventional profile and OneDrive fallbacks. It reports all checked paths if the file is not found.

The current local launcher reads the executable path from this file. It does not assume a fixed StarCraft II install directory.

The local launcher starts the executable with `-listen 127.0.0.1` and a local API port, then connects over the local WebSocket. It creates a local game with the bot as one participant and the built-in computer as the opponent. This is not ladder mode.

## 3. Clone and select the active branch

In PowerShell:

```powershell
cd $HOME\source
git clone https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot.git
cd TheSingularityWorkshop.SingularityBot
git switch development
git pull
```

If you already cloned the repository, use the existing working copy and run only:

```powershell
git switch development
git pull
```

The repository's intended branch set is exactly `master` and `development`. Do not create a feature branch for this work unless we explicitly decide to change that policy.

## 4. Initialize Workshop development-source dependencies

SingularityBot development builds use the active `development` branch of each Workshop dependency as a local project reference. **Do not use published Workshop NuGet packages for this development build.** The repository-level `Directory.Build.props` enables `WorkshopUseRepositorySources=true`, including for FSM_COS and its own dependencies.

The automatic launcher updater now restores missing sibling checkouts for the three previously blocking repositories — `TheSingularityWorkshop.CommandAi`, `TheSingularityWorkshop.FSM_COS`, and `TheSingularityWorkshop.FSM_Serialization` — plus `FSM_API`, all from `origin/development`. It verifies each expected project file before synchronizing the rest of the workspace. The manual initialization below remains the complete reference for the other dependencies.

From the SingularityBot repository root, initialize the required source checkouts:

```powershell
New-Item -ItemType Directory -Force .\\dependencies | Out-Null

$repositories = @(
    @{ Name = "CommandAi"; Url = "https://github.com/TrentBest/TheSingularityWorkshop.CommandAi.git"; Project = ".\\dependencies\\CommandAi\\TheSingularityWorkshop.CommandAi.csproj" },
    @{ Name = "DataWarehouse"; Url = "https://github.com/TrentBest/TheSingularityWorkshop.DataWarehouse.git"; Project = ".\\dependencies\\DataWarehouse\\src\\TheSingularityWorkshop.DataWarehouse\\TheSingularityWorkshop.DataWarehouse.csproj" },
    @{ Name = "Economy"; Url = "https://github.com/TrentBest/TheSingularityWorkshop.Economy.git"; Project = ".\\dependencies\\Economy\\TheSingularityWorkshop.Economy.csproj" },
    @{ Name = "FSM_API"; Url = "https://github.com/TrentBest/FSM_API.git"; Project = ".\\dependencies\\FSM_API\\FSM_API\\FSM_API.csproj" },
    @{ Name = "FSM_COS"; Url = "https://github.com/TrentBest/TheSingularityWorkshop.FSM_COS.git"; Project = ".\\dependencies\\FSM_COS\\src\\FSM_COS\\FSM_COS.csproj" },
    @{ Name = "FSM_UserIO"; Url = "https://github.com/TrentBest/FSM_UserIO.git"; Project = ".\\dependencies\\FSM_UserIO\\TheSingularityWorkshop.FSM_UserIO.csproj" },
    @{ Name = "FSM_Serialization"; Url = "https://github.com/TrentBest/TheSingularityWorkshop.FSM_Serialization.git"; Project = ".\\dependencies\\FSM_Serialization\\TheSingularityWorkshop.FSM_Serialization.csproj" },
    @{ Name = "HeadlessAi"; Url = "https://github.com/TrentBest/TheSingularityWorkshop.HeadlessAi.git"; Project = ".\\dependencies\\HeadlessAi\\src\\TheSingularityWorkshop.HeadlessAi\\TheSingularityWorkshop.HeadlessAi.csproj" },
    @{ Name = "TheSingularityWorkshop.MicroBundleDomain"; Url = "https://github.com/TrentBest/TheSingularityWorkshop.MicroBundleDomain.git"; Project = ".\\dependencies\\TheSingularityWorkshop.MicroBundleDomain\\TheSingularityWorkshop.MicroBundleDomain.csproj" }
)

foreach ($repository in $repositories) {
    $directory = ".\\dependencies\\$($repository.Name)"
    if (-not (Test-Path $repository.Project)) {
        if (Test-Path $directory) {
            throw "Dependency folder exists but its expected project is missing: $directory. Inspect its contents and git status before changing it."
        }
        git clone --branch development $repository.Url $directory
        if ($LASTEXITCODE -ne 0) { throw "Clone failed: $($repository.Name)" }
    }
    git -C $directory switch development
    if ($LASTEXITCODE -ne 0) { throw "Could not select development branch: $($repository.Name)" }
    git -C $directory pull --ff-only origin development
    if ($LASTEXITCODE -ne 0) { throw "Could not fast-forward development: $($repository.Name)" }
}
```

This checks out the following repositories from `development`: CommandAi, DataWarehouse, Economy, FSM_API, FSM_COS, FSM_UserIO, FSM_Serialization, HeadlessAi, and TheSingularityWorkshop.MicroBundleDomain. Existing checkouts are switched to `development` and fast-forwarded; inspect local changes first if Git refuses.

Verify all project files:

```powershell
$repositories | ForEach-Object { "{0}: {1}" -f $_.Name, (Test-Path $_.Project) }
```

Every entry should report `True`. Then restore and build from source:

```powershell
dotnet restore .\\src\\SingularityBot.LocalHost\\SingularityBot.LocalHost.csproj
dotnet build .\\src\\SingularityBot.LocalHost\\SingularityBot.LocalHost.csproj --configuration Release --no-restore
```

If any project is still missing, stop and report the exact path rather than substituting a NuGet package. CI performs the same development-branch checkouts.

### Sibling source checkouts take precedence

The project files prefer sibling source checkouts whenever those project files exist; only otherwise do they use the copies under `dependencies`. A dependency clone under `dependencies` does not override an existing sibling checkout. Every selected Workshop source checkout must be on `development`.

SingularityBot can resolve these sibling repositories:

- `..\\FSM_API`
- `..\\TheSingularityWorkshop.FSM_COS`
- `..\\TheSingularityWorkshop.DataWarehouse`
- `..\\TheSingularityWorkshop.Economy`
- `..\\FSM_UserIO`
- `..\\TheSingularityWorkshop.MicroBundleDomain`
- `..\\TheSingularityWorkshop.CommandAi`
- `..\\TheSingularityWorkshop.HeadlessAi`
- `..\\TheSingularityWorkshop.FSM_Serialization`
- `..\\TheSingularityWorkshop.GUI` (Studio only)

From the SingularityBot repository root, this safe updater skips absent sibling checkouts and refuses to switch or pull any checkout with local changes:

```powershell
$siblingRepositories = @(
    "..\\FSM_API",
    "..\\TheSingularityWorkshop.FSM_COS",
    "..\\TheSingularityWorkshop.DataWarehouse",
    "..\\TheSingularityWorkshop.Economy",
    "..\\FSM_UserIO",
    "..\\TheSingularityWorkshop.MicroBundleDomain",
    "..\\TheSingularityWorkshop.CommandAi",
    "..\\TheSingularityWorkshop.HeadlessAi",
    "..\\TheSingularityWorkshop.FSM_Serialization",
    "..\\TheSingularityWorkshop.GUI"
)

foreach ($directory in $siblingRepositories) {
    if (-not (Test-Path (Join-Path $directory ".git"))) { continue }

    $changes = git -C $directory status --porcelain
    if ($changes) {
        throw "Inspect local changes before updating $directory"
    }

    git -C $directory switch development
    if ($LASTEXITCODE -ne 0) { throw "Could not select development in $directory" }

    git -C $directory pull --ff-only origin development
    if ($LASTEXITCODE -ne 0) { throw "Could not fast-forward development in $directory" }
}
```

If a checkout is dirty or Git refuses the update, stop and inspect it rather than discarding work. In this ecosystem, `development` is Current. `master` is the published/release snapshot and may legitimately lag or be empty until the first publication. Never use `master` as the dependency source for ecosystem development.

### Studio-only GUI source dependency

`SingularityBot.Studio` additionally references the GUI repository. The project file prefers the sibling checkout at `..\\TheSingularityWorkshop.GUI` (the `Source\\TheSingularityWorkshop.GUI` layout) and falls back to `dependencies\\GUI` only when the sibling project files are absent. If you use Studio, ensure the sibling checkout is on `development` and update it:

```powershell
git -C ..\\TheSingularityWorkshop.GUI status --short
git -C ..\\TheSingularityWorkshop.GUI switch development
git -C ..\\TheSingularityWorkshop.GUI pull --ff-only origin development
dotnet restore ..\\TheSingularityWorkshop.GUI\\src\\Core\\TheSingularityWorkshop.GUI.Core.csproj
dotnet restore ..\\TheSingularityWorkshop.GUI\\src\\WPF\\TheSingularityWorkshop.GUI.WPF.csproj
```

If either standalone GUI restore fails, capture its first underlying error; the `NU1105` messages in Studio may be secondary to that project-level restore failure. The command-line LocalHost does not require the GUI repository.

## 5. Open the solution in Visual Studio Community

1. Open the repository folder after cloning and switching to `development`.
2. Double-click `TheSingularityWorkshop.SingularityBot.sln` in the repository root, or use **File → Open → Project/Solution** in Visual Studio.
3. In Solution Explorer, right-click **SingularityBot.LocalHost** and choose **Set as Startup Project**. The bot project is a class library; LocalHost is the .NET 10 executable entry point. The protected upstream Runner and optional patched-only ObserverHost remain in the repository but are intentionally outside the solution.
4. Select **Debug** or **Release** and build the solution. The solution builds the protocol, API adapter, bot, LocalHost, Studio and optional StudioBridge. The protected Runner and optional ObserverHost are outside the solution because they target incompatible or patched-only host contracts.

## 6. Build without launching the game

From the repository root:

```powershell
dotnet restore .\src\SingularityBot.LocalHost\SingularityBot.LocalHost.csproj
dotnet build .\src\SingularityBot.LocalHost\SingularityBot.LocalHost.csproj --configuration Release
```

This builds the .NET 10 LocalHost, bot, protocol adapter and referenced projects. It does not start StarCraft II.

## 7. Check the configured local map

The current local program is configured for:

```text
AcolyteLE.SC2Map
```

The adapter checks the StarCraft II installation's `Maps` directory first, then searches its subfolders for that exact filename. You can keep folders such as `Maps\\Ladder2017Season3\\` intact; do not delete them just to make the map lookup work. If the same filename exists in more than one subfolder, set `MapName` to a relative path (for example, `Ladder2017Season3\\AcolyteLE.SC2Map`) to select the intended copy. The local launcher reports a clear error if no matching map is found.

## 8. Launch a local session

For the recommended double-click workflow, use one of the five shortcuts in the repository's `launchers` folder. See [Local match launchers](local-match-launchers.md) for the exact behavior and race boundaries:

- Run-SingularityBot-ForAssistant.cmd — compiled default baseline (currently Terran)
- Run-SingularityBot-Terran.cmd — explicit Terran
- Run-SingularityBot-Zerg.cmd — experimental Zergling opener
- Run-SingularityBot-Protoss.cmd — experimental Protoss Zealot opener
- Run-SingularityBot-Random.cmd — random selection through the current acceptance gate (Terran only at this checkpoint)

The one-click runner restores the already-present source checkouts, runs Release tests, builds LocalHost, and starts the local match. It does **not** fetch/pull/switch Git repositories or commit/push diagnostics. Dirty or untracked local dependency work is preserved and does not independently block launch; actual missing projects, restore errors, test failures, or compiler errors are reported at the stage where they occur. Diagnostics remain under `%LOCALAPPDATA%\SingularityBot\Runs`. Source updates and evidence review/publishing are separate manual workflows.

From the repository root, the equivalent direct launch command is:

```powershell
dotnet run --project .\src\SingularityBot.LocalHost\SingularityBot.LocalHost.csproj --configuration Release
```

With no arguments, LocalHost selects the local single-player path. Do not pass ladder arguments. Close the game normally when the match ends; if startup fails, preserve the full console exception and the contents of `ExecuteInfo.txt` with personal paths redacted.

## 9. What to verify in the next Terran match

The first test is not about winning. We will record whether the bot:

1. Joins the intended local match as Terran.
2. Observes its Command Center, SCVs, mineral fields and resource/supply state.
3. Keeps each SCV's FSM context tied to its stable unit tag and retires it when the unit disappears.
4. Assigns workers without issuing duplicate or stale commands.
5. Completes the Supply Depot and Barracks construction chain, then expands toward four Barracks.
6. Produces Marines from secondary Barracks without duplicate or rejected training commands.
7. Uses Marine combat decisions to focus fire, reposition during cooldown, and withdraw away from threats when appropriate.
8. Records whether the army survives, reinforces, and converts production into effective engagements.

Run the first match as a systems and behavior smoke test. Compare subsequent matches with the same map, opponent, game speed and initial conditions; a passing unit suite does not establish combat readiness.

## Troubleshooting

| Symptom | First check |
|---|---|
| `dotnet` is not recognized | Install the .NET 10 SDK and open a new PowerShell window |
| `ExecuteInfo.txt` is missing | Launch StarCraft II once through Battle.net, reach the main menu, then exit; the launcher checks the Windows Documents known folder, including OneDrive redirection, and prints every checked path |
| Game executable cannot start | Check that the game installation/update completed and inspect the executable path recorded in `ExecuteInfo.txt` |
| Map not found | Confirm the configured map exists under the installation's `Maps` directory; report the available map names |
| API connection times out | Ensure no stale SC2 process is holding the configured local port; retry after closing the game |
| Build fails | Capture the complete first error and the output of `dotnet --info` |

## FSM_API integration rule

SingularityBot development builds consume the active `development` source checkout of FSM_API through a project reference. They do **not** consume the published NuGet package or the `master` snapshot. Keep the selected sibling/fallback source checkout on `development`.

SingularityBot uses the native integer-backed API in `TheSingularityWorkshop.FSM_API.IntegerBacked`, in preparation for FSM_API 2.0:

- FSM definition IDs, state IDs, processing-group IDs, transitions, handles, and update dispatch are integers in the runtime.
- The bot-side `BotFsmApi` authoring adapter translates readable FSM/state/group labels into compact process-local integer IDs when definitions are authored or instances are created. Those labels are retained for diagnostics; the FSM_API execution path does not perform string-state lookup.
- Build definitions through the integer-backed builder and register them with the integer-backed runtime. Do not add new dependencies on the string-backed `TheSingularityWorkshop.FSM_API.FsmApi` surface.
- Keep SC2 protocol types outside the domain contexts. When an entity disappears, invalidate its caller-owned context and explicitly retire its handle; invalid-context behavior is a safety net, not a substitute for clear ownership.
- Keep one explicit processing-group update pass per game observation. Do not create a second custom FSM scheduler beside FSM_API.

The published 1.x package remains a separate compatibility surface. SingularityBot development is aligned to the integer-backed development source in anticipation of FSM_API 2.0; no package is published by this work.
