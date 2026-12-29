from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]


def require(condition: bool, message: str) -> None:
    if not condition:
        raise SystemExit(message)


def main() -> None:
    launcher = (ROOT / "tools/Run-LocalMatch.ps1").read_text(encoding="utf-8")
    sync = (ROOT / "tools/Sync-LocalMatchResults.ps1").read_text(encoding="utf-8")
    host = (ROOT / "src/SingularityBot/Program.cs").read_text(encoding="utf-8")
    bot = (ROOT / "src/SingularityBot/SingularityBot.cs").read_text(encoding="utf-8")

    opener_start = bot.index("        if (openerEnabled)")
    opener_return = bot.index("            return raceActions;", opener_start)
    opener_path = bot[opener_start:opener_return]
    require(
        "FsmApi.Interaction.Update(UnitBehaviorCatalog.ProductionProcessingGroup);" in opener_path,
        "The early-return opener path must tick its ProductionProcessingGroup exactly once per frame.",
    )

    require(
        "'Zerg'      { $launchArguments = @('--race=Zerg', '--mode=zerg.zergling.v1') }" in launcher,
        "The Zerg launcher must pin the registered zerg.zergling.v1 mode.",
    )
    require(
        launcher.index('$runArguments = $launchArguments + @("--diagnostics-dir=$runDirectory")')
        < launcher.index("$provenance | ConvertTo-Json"),
        "Effective host arguments must be frozen before launch provenance is written.",
    )
    for field in ("hostAssemblySha256", "intendedArguments", "effectiveArguments", "workingTreeStatus"):
        require(field in launcher, f"Launch provenance is missing {field}.")
    for path in (
        "$PSCommandPath",
        "$wrapperPath",
        "src\\SingularityBot.LocalHost\\Program.cs",
        "src\\SingularityBot.LocalHost\\SingularityBot.LocalHost.csproj",
        "src\\SingularityBot\\Program.cs",
        "src\\SingularityBot\\Behavior\\BotDefinitionCatalog.cs",
        "src\\SingularityBot\\Behavior\\BotMatchConfiguration.cs",
        "$hostAssembly",
    ):
        require(path in launcher, f"Launch provenance does not include {path}.")

    require(
        "Required launch-provenance.json is missing" in sync
        and "Refusing to publish evidence" in sync,
        "Evidence sync must fail closed when launch-provenance.json is absent after host launch.",
    )
    require(
        "launchWasReached = [string]$runRecord.stage -eq 'Launch local match'" in sync
        and "not-applicable-before-host-launch" in sync,
        "Pre-launch build failures must retain evidence with an explicit not-applicable provenance status.",
    )
    for field in ("launchArguments", "effectiveArguments", "workingTreeStatus", "provenanceFiles"):
        require(field in sync, f"Evidence sync does not validate launcher-run field {field}.")
    for field in ("hostAssemblySha256", "intendedArguments", "effectiveArguments", "sourceCommit", "sourceBranch"):
        require(field in sync, f"Evidence sync does not validate launch-provenance field {field}.")
    require(
        "local-mode-source-diff.patch" in sync
        and "tools/Run-QueenFromCleanDevelopment.ps1" in sync,
        "Evidence sync must retain mode-source status/diff and detect the alternate Queen launcher.",
    )

    require(
        "Rejected Zerg mode mismatch before host connection" in host
        and "Expected mode: zerg.zergling.v1" in host
        and "Received arguments:" in host
        and "Loaded assembly:" in host,
        "The host must reject a mismatched Zerg mode with assembly and argument provenance.",
    )

    print("Local match launch and evidence contract checks passed.")


if __name__ == "__main__":
    main()
