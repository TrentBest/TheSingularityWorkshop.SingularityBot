using SC2APIProtocol;

namespace SingularityBot.Behavior;

/// <summary>Describes which race-specific gameplay path is currently executable.</summary>
public enum RaceModuleExecutionMode
{
    LegacyTerranRuntime,
    ExperimentalOpener,
    LoggingOnly
}

/// <summary>Race-specific capability boundary selected from authoritative
/// RaceActual at match initialization.</summary>
public sealed record RaceModuleDescriptor(
    Race Race,
    string Id,
    RaceModuleExecutionMode ExecutionMode,
    IReadOnlyList<string> Capabilities,
    string Status)
{
    /// <summary>True only after the race opener passes deterministic and controlled-match acceptance.</summary>
    public bool IsRaceSelectionEligible { get; init; }

    public bool CanIssueGameplayActions =>
        ExecutionMode is RaceModuleExecutionMode.LegacyTerranRuntime or RaceModuleExecutionMode.ExperimentalOpener;

    /// <summary>
    /// True only when this race has a complete shared-host implementation.
    /// Experimental opener modules are executable only through their bounded opener.
    /// </summary>
    public bool CanEnterSharedHostPath =>
        ExecutionMode == RaceModuleExecutionMode.LegacyTerranRuntime;
}

/// <summary>
/// Trusted in-process catalogue. Only races with a live gameplay path are
/// exposed as executable candidates; diagnostic scaffolds remain unavailable.
/// </summary>
public sealed class RaceModuleCatalog
{
    private readonly IReadOnlyDictionary<Race, RaceModuleDescriptor> _modules;

    private RaceModuleCatalog(IEnumerable<RaceModuleDescriptor> modules)
    {
        var indexed = modules.ToDictionary(module => module.Race);
        _modules = new System.Collections.ObjectModel.ReadOnlyDictionary<Race, RaceModuleDescriptor>(indexed);
    }

    public IReadOnlyCollection<RaceModuleDescriptor> Modules => _modules.Values.ToArray();

    /// <summary>Race adapters that can currently issue at least one audited gameplay action.</summary>
    public IReadOnlyList<Race> ExecutableRaces => Modules
        .Where(module => module.CanIssueGameplayActions)
        .Select(module => module.Race)
        .OrderBy(race => race)
        .ToArray();

    /// <summary>Race adapters that have passed the stronger gate for Random/Custom selection.</summary>
    public IReadOnlyList<Race> RaceSelectionEligibleRaces => Modules
        .Where(module => module.IsRaceSelectionEligible && module.CanIssueGameplayActions)
        .Select(module => module.Race)
        .OrderBy(race => race)
        .ToArray();

    public bool TryResolve(Race actualRace, out RaceModuleDescriptor module) =>
        _modules.TryGetValue(actualRace, out module);

    public static RaceModuleCatalog CreateDefault() => new(new[]
    {
        new RaceModuleDescriptor(
            Race.Terran,
            "sc2.race.terran.v1",
            RaceModuleExecutionMode.LegacyTerranRuntime,
            new[] { "units.terran", "structures.terran", "production.terran", "abilities.terran" },
            "Existing Terran runtime; migration behind the race-module boundary is in progress.")
        { IsRaceSelectionEligible = true },
        new RaceModuleDescriptor(
            Race.Protoss,
            "sc2.race.protoss.zealot-opener.v1",
            RaceModuleExecutionMode.ExperimentalOpener,
            new[] { "units.protoss", "structures.protoss", "production.protoss", "abilities.protoss" },
            "Bounded Protoss opener: Probe builds Pylon and Gateway, then a positively powered Gateway trains the first Zealot; sustainable economy and follow-on composition remain pending.")
        { IsRaceSelectionEligible = false },
        new RaceModuleDescriptor(
            Race.Zerg,
            "sc2.race.zerg.experimental-opener.v1",
            RaceModuleExecutionMode.ExperimentalOpener,
            new[] { "units.zergling", "production.zergling", "opening.zergling-pair", "queen.inject" },
            "Bounded Spawning Pool → first Zergling-pair opener only; sustainable economy, expansion, scouting, and follow-on composition remain pending. One buff-reconciled Queen Inject lane is now integrated after the opener; sustained Queen production, Inject distribution across the full base network, creep-tumor placement, and broader macro remain pending.")
        { IsRaceSelectionEligible = false }
    });
}
