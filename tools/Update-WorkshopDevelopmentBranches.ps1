[CmdletBinding()]
param(
    [Parameter()][string]$SourceRoot
)

# Resolve the script location explicitly. $PSScriptRoot can be empty when this
# file is dot-sourced or invoked through a host that does not populate it.
if ([string]::IsNullOrWhiteSpace($SourceRoot)) {
    $scriptPath = $PSCommandPath
    if ([string]::IsNullOrWhiteSpace($scriptPath)) {
        $scriptPath = $MyInvocation.MyCommand.Path
    }
    if ([string]::IsNullOrWhiteSpace($scriptPath)) {
        throw 'Cannot determine the updater script path. Run launchers\\Update-Workshop-Development.cmd or pass -SourceRoot explicitly.'
    }
    $scriptDirectory = Split-Path -Parent $scriptPath
    $repositoryRoot = Split-Path -Parent $scriptDirectory
    $SourceRoot = Split-Path -Parent $repositoryRoot
}

# Workshop-wide development synchronizer:
# - discovers direct Workshop repositories under Source plus nested dependencies checkouts
# - fetches only origin/development
# - when development is checked out, makes the local worktree exactly match origin/development
# - when another branch is checked out, updates only the local development ref without checkout
# - never checks out or modifies master, creates commits, pushes, publishes packages, or deploys
# All local development worktrees are disposable: tracked edits, staged changes, untracked files,
# ignored files, nested repositories, and divergent local development commits may be destroyed.
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$SourceRoot = (Resolve-Path -LiteralPath $SourceRoot).Path
$updated = 0
$alreadyCurrent = 0
$skipped = 0
$failed = 0
$failedRepositories = New-Object 'System.Collections.Generic.List[string]'
$runLogRoot = Join-Path $env:LOCALAPPDATA 'Workshop\\UpdateLogs'
New-Item -ItemType Directory -Force -Path $runLogRoot | Out-Null
$runLogPath = Join-Path $runLogRoot ('development-sync-' + [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ') + '.log')
try { Start-Transcript -Path $runLogPath -Force | Out-Null } catch { Write-Warning ('Could not start transcript: ' + $_.Exception.Message) }

function ConvertTo-NativeArgument {
    param([Parameter(Mandatory = $true)][string]$Value)
    # Windows command-line quoting compatible with Windows PowerShell 5.1.
    $escaped = $Value -replace '(\\*)"', '$1$1\\"'
    $escaped = $escaped -replace '(\\+)$', '$1$1'
    return '"' + $escaped + '"'
}

function Invoke-Git {
    param([string]$Repo, [string[]]$Arguments)

    # Process APIs keep native stderr out of PowerShell's error stream. Git's
    # expected progress and diagnostic output is captured as text; only the
    # process exit code determines success or failure.
    $startInfo = New-Object System.Diagnostics.ProcessStartInfo
    $gitExecutable = (Get-Command git.exe -ErrorAction Stop).Source
    $startInfo.FileName = $gitExecutable
    $allArguments = @('-C', $Repo) + @($Arguments)
    $startInfo.Arguments = (($allArguments | ForEach-Object { ConvertTo-NativeArgument -Value ([string]$_) }) -join ' ')
    # Git receives the repository path through -C. Do not also set the
    # process WorkingDirectory: stale/mounted worktree paths can make
    # Process.Start throw Win32Exception before Git can report a useful error.
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true

    $process = New-Object System.Diagnostics.Process
    $process.StartInfo = $startInfo
    try {
        [void]$process.Start()
        $stdoutTask = $process.StandardOutput.ReadToEndAsync()
        $stderrTask = $process.StandardError.ReadToEndAsync()
        $process.WaitForExit()
        $stdout = $stdoutTask.Result
        $stderr = $stderrTask.Result
        $combined = @($stdout.Trim(), $stderr.Trim()) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }
        return [pscustomobject]@{
            Code = $process.ExitCode
            Output = ($combined -join [Environment]::NewLine)
        }
    }
    finally {
        $process.Dispose()
    }
}

Write-Host ''
Write-Host '============================================================'
Write-Host ' WORKSHOP DEVELOPMENT BRANCH SYNCHRONIZER'
Write-Host '============================================================'
Write-Host "Source root: $SourceRoot"
Write-Host 'Discovery: direct Workshop checkouts plus nested dependencies Git worktrees.'
Write-Host 'OVERWRITE MODE: all local content on checked-out development is disposable, including nested repositories.'
Write-Host "Run log: $runLogPath"
Write-Host 'Policy: origin/development only; master and NuGet remain untouched.'
Write-Host ''

# Required source-only dependencies that were deliberately removed from the
# local Source workspace are provisioned here before repository synchronization.
# The three previously blocking repositories are CommandAi, FSM_COS, and
# FSM_Serialization. FSM_API is included because the latest LocalHost build
# failed on its missing project reference. All are cloned from development;
# no NuGet substitution or master checkout is permitted.
$requiredSourceRepositories = @(
    @{ Name = 'CommandAi'; Url = 'https://github.com/TrentBest/TheSingularityWorkshop.CommandAi.git'; Project = 'TheSingularityWorkshop.CommandAi.csproj' },
    @{ Name = 'TheSingularityWorkshop.FSM_COS'; Url = 'https://github.com/TrentBest/TheSingularityWorkshop.FSM_COS.git'; Project = 'src/FSM_COS/FSM_COS.csproj' },
    @{ Name = 'TheSingularityWorkshop.FSM_Serialization'; Url = 'https://github.com/TrentBest/TheSingularityWorkshop.FSM_Serialization.git'; Project = 'TheSingularityWorkshop.FSM_Serialization.csproj' },
    @{ Name = 'FSM_API'; Url = 'https://github.com/TrentBest/FSM_API.git'; Project = 'FSM_API/FSM_API.csproj' }
)

foreach ($dependency in $requiredSourceRepositories) {
    $checkout = Join-Path $SourceRoot $dependency.Name
    $projectFile = Join-Path $checkout ($dependency.Project -replace '/', [IO.Path]::DirectorySeparatorChar)

    if (-not (Test-Path -LiteralPath $checkout)) {
        Write-Host ("[{0}] Missing required source checkout; cloning origin/development." -f $dependency.Name)
        # Do not invoke git.exe through PowerShell's native-command pipeline:
        # Windows PowerShell can promote Git's normal stderr progress line
        # ("Cloning into ...") to NativeCommandError when ErrorActionPreference
        # is Stop. Invoke-Git captures both streams and trusts the exit code.
        $clone = Invoke-Git -Repo $SourceRoot -Arguments @('clone', '--branch', 'development', '--single-branch', $dependency.Url, $checkout)
        if ($clone.Code -ne 0) {
            Write-Host ("  ERROR: clone failed (exit {0}): {1}" -f $clone.Code, $clone.Output)
            $failedRepositories.Add($dependency.Name) | Out-Null
            $failed++
            continue
        }
        Write-Host ("  RESTORED: {0} from origin/development." -f $dependency.Name)
        if (-not [string]::IsNullOrWhiteSpace($clone.Output)) { Write-Host $clone.Output }
    }
    elseif (-not (Test-Path -LiteralPath (Join-Path $checkout '.git'))) {
        Write-Host ("[{0}] ERROR: expected checkout path exists but is not a Git worktree: {1}" -f $dependency.Name, $checkout)
        $failedRepositories.Add($dependency.Name) | Out-Null
        $failed++
        continue
    }

    if (-not (Test-Path -LiteralPath (Join-Path $checkout '.git'))) {
        Write-Host ("[{0}] ERROR: clone completed but checkout is not a Git worktree: {1}" -f $dependency.Name, $checkout)
        $failedRepositories.Add($dependency.Name) | Out-Null
        $failed++
        continue
    }
    if (-not (Test-Path -LiteralPath $projectFile)) {
        Write-Host ("[{0}] ERROR: checkout exists but required project file is missing: {1}" -f $dependency.Name, $projectFile)
        $failedRepositories.Add($dependency.Name) | Out-Null
        $failed++
    }
}

$repositoryPaths = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
foreach ($directory in Get-ChildItem -LiteralPath $SourceRoot -Directory -Force) {
    if (Test-Path -LiteralPath (Join-Path $directory.FullName '.git')) {
        [void]$repositoryPaths.Add($directory.FullName)
        $nestedDependencies = Join-Path $directory.FullName 'dependencies'
        if (Test-Path -LiteralPath $nestedDependencies -PathType Container) {
            Get-ChildItem -LiteralPath $nestedDependencies -Directory -Recurse -Force -ErrorAction SilentlyContinue |
                Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName '.git') } |
                ForEach-Object { [void]$repositoryPaths.Add($_.FullName) }
        }
    }
}

# Process both direct repositories and nested dependency checkouts. The prior
# implementation populated this set but accidentally iterated direct children only.
$repositories = @($repositoryPaths | Sort-Object)
foreach ($repo in $repositories) {
    $repoName = Split-Path -Leaf $repo
    Write-Host ("[{0}] {1}" -f $repoName, $repo)

    $top = Invoke-Git -Repo $repo -Arguments @('rev-parse', '--show-toplevel')
    if ($top.Code -ne 0) { Write-Host ("  SKIP: Git could not inspect this worktree (exit {0}): {1}" -f $top.Code, $top.Output); $skipped++; continue }

    $origin = Invoke-Git -Repo $repo -Arguments @('remote', 'get-url', 'origin')
    if ($origin.Code -ne 0 -or [string]::IsNullOrWhiteSpace($origin.Output)) {
        Write-Host '  SKIP: origin remote is not configured.'; $skipped++; continue
    }

    $fetch = Invoke-Git -Repo $repo -Arguments @('fetch', 'origin', '+refs/heads/development:refs/remotes/origin/development')
    if ($fetch.Code -ne 0) {
        if ($fetch.Output -match "couldn't find remote ref.*refs/heads/development|couldn't find remote ref.*development") {
            Write-Host '  SKIP: origin has no development branch.'
            $skipped++
        }
        else {
            Write-Host "  SKIP: fetch failed: $($fetch.Output)"
            $failedRepositories.Add($repoName) | Out-Null; $failed++
        }
        continue
    }

    $remote = Invoke-Git -Repo $repo -Arguments @('rev-parse', '--verify', 'refs/remotes/origin/development')
    if ($remote.Code -ne 0) {
        Write-Host '  SKIP: origin has no development branch.'; $skipped++; continue
    }

    $local = Invoke-Git -Repo $repo -Arguments @('rev-parse', '--verify', 'refs/heads/development')
    if ($local.Code -ne 0) {
        $create = Invoke-Git -Repo $repo -Arguments @('branch', 'development', 'origin/development')
        if ($create.Code -eq 0) { Write-Host '  CREATED local development tracking branch (without checkout).'; $updated++ }
        else { Write-Host "  ERROR: could not create local development: $($create.Output)"; $failedRepositories.Add($repoName) | Out-Null; $failed++ }
        continue
    }

    $current = Invoke-Git -Repo $repo -Arguments @('branch', '--show-current')
    if ($current.Code -ne 0) {
        Write-Host "  ERROR: could not determine checked-out branch: $($current.Output)"
        $failedRepositories.Add($repoName) | Out-Null; $failed++
        continue
    }

    if ($current.Output -eq 'development') {
        # The user explicitly confirmed that local checkouts are disposable and all
        # authoritative work is remote. Remove ignored files and nested Git
        # repositories too; -ff is required for nested repository directories.
        $reset = Invoke-Git -Repo $repo -Arguments @('reset', '--hard', 'origin/development')
        if ($reset.Code -ne 0) {
            Write-Host "  ERROR: could not reset development to origin: $($reset.Output)"
            $failedRepositories.Add($repoName) | Out-Null; $failed++
            continue
        }
        # OneDrive, antivirus scanners, and build processes can briefly hold files
        # open. Retry destructive cleanup; the user has authorized full removal.
        $clean = $null
        for ($cleanAttempt = 1; $cleanAttempt -le 3; $cleanAttempt++) {
            $clean = Invoke-Git -Repo $repo -Arguments @('clean', '-ffdx')
            if ($clean.Code -eq 0) { break }
            if ($cleanAttempt -lt 3) {
                Write-Host ("  RETRY: untracked cleanup attempt {0}/3 failed; waiting for transient file locks to clear." -f $cleanAttempt)
                Start-Sleep -Seconds 2
            }
        }
        if ($clean.Code -ne 0) {
            $status = Invoke-Git -Repo $repo -Arguments @('status', '--short', '--untracked-files=all')
            Write-Host "  ERROR: development reset succeeded, but untracked cleanup remained blocked after 3 attempts: $($clean.Output)"
            if ($clean.Output -match 'Permission denied|Access is denied|being used by another process') {
                Write-Host '  ACTION: close Visual Studio (including background devenv/MSBuild processes), editors, test runners, and terminals using this repository; then rerun the updater. The tracked development files have already been reset to origin/development.'
            }
            if (-not [string]::IsNullOrWhiteSpace($status.Output)) {
                Write-Host "  REMAINING WORKTREE ITEMS:"
                Write-Host $status.Output
            }
            $failedRepositories.Add($repoName) | Out-Null; $failed++
            continue
        }
        if ($local.Output -eq $remote.Output) {
            Write-Host '  RECONCILED: checked-out development now exactly matches origin/development; all local-only content removed.'
            $alreadyCurrent++
        }
        else {
            Write-Host '  OVERWROTE: checked-out development now exactly matches origin/development; local commits, ignored output, and nested repositories removed.'
            $updated++
        }

        # Several Workshop repositories (notably CiAi) pin source dependencies
        # as Git submodules. Fetching the parent development branch does not
        # populate those directories. Initialize the exact recorded pins after
        # the parent worktree is reconciled; never float submodules to a branch.
        $submodules = Invoke-Git -Repo $repo -Arguments @('submodule', 'update', '--init', '--recursive')
        if ($submodules.Code -ne 0) {
            Write-Host "  ERROR: development is synchronized, but pinned submodule initialization failed: $($submodules.Output)"
            $failedRepositories.Add($repoName) | Out-Null; $failed++
        }
        elseif (-not [string]::IsNullOrWhiteSpace($submodules.Output)) {
            Write-Host '  INITIALIZED: pinned nested source submodules are present.'
        }
    }
    else {
        # Do not disturb a checked-out branch such as master. Only move the
        # local development pointer to the fetched remote commit.
        $ref = Invoke-Git -Repo $repo -Arguments @('update-ref', 'refs/heads/development', $remote.Output, $local.Output)
        if ($ref.Code -eq 0) {
            Write-Host ("  UPDATED development ref only; checked-out branch '{0}' and worktree untouched." -f $current.Output)
            $updated++
        }
        else {
            Write-Host "  ERROR: could not update local development ref: $($ref.Output)"
            $failedRepositories.Add($repoName) | Out-Null; $failed++
        }
    }
}

Write-Host ''
Write-Host '============================================================'
Write-Host ("Updated: {0} | Current: {1} | Skipped: {2} | Errors: {3}" -f $updated, $alreadyCurrent, $skipped, $failed)
Write-Host 'Master worktrees, packages, commits, pushes, and Pages deployments were not changed.'
Write-Host 'Local development checkout contents were treated as disposable and replaced from origin/development.'
if ($failedRepositories.Count -gt 0) {
    Write-Host ''
    Write-Host 'FAILED REPOSITORIES (review the per-repository error above):'
    foreach ($name in ($failedRepositories | Sort-Object -Unique)) { Write-Host ("  - {0}" -f $name) }
}
Write-Host ''
Write-Host 'FINAL RESULT:'
if ($failed -gt 0) { Write-Host ("  INCOMPLETE: {0} repository operation(s) failed. Fix the listed repositories, then rerun the updater." -f $failed) }
else { Write-Host '  SUCCESS: all eligible development checkouts were reconciled.' }
Write-Host ("  Detailed run log: {0}" -f $runLogPath)
Write-Host '============================================================'
try { Stop-Transcript | Out-Null } catch {}
if ($failed -gt 0) { exit 2 }
exit 0
