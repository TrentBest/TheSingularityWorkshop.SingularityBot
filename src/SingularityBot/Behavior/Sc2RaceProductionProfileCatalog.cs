using SC2APIProtocol;

namespace SingularityBot.Behavior;

/// <summary>
/// Race/mode-specific production intent. Names are semantic lookups into the
/// match's authoritative ResponseData; this catalogue contains no SC2 numeric IDs.
/// </summary>
public sealed record Sc2RaceProductionProfile(
    string ModeId,
    Race Race,
    string TargetUnit,
    string ProducerUnit,
    IReadOnlyList<string> RequiredCompletedUnits,
    bool RequiresPoweredProducer,
    string Status)
{
    /// <summary>Units created by one accepted producer order (Zerglings are produced in pairs).</summary>
    public int UnitsPerOrder { get; init; } = 1;

    /// <summary>Additional equivalent producer structures for a unit's production.</summary>
    public IReadOnlyList<string> AdditionalProducerUnits { get; init; } = Array.Empty<string>();

    public IReadOnlyList<string> ProducerUnitNames => new[] { ProducerUnit }.Concat(AdditionalProducerUnits).ToArray();
}

/// <summary>
/// Trusted production profile catalogue for the first-unit milestones. A profile
/// is actionable only when every unit/ability fact resolves uniquely from game data.
/// </summary>
public sealed class Sc2RaceProductionProfileCatalog
{
    private readonly IReadOnlyDictionary<string, Sc2RaceProductionProfile> _profiles;

    public Sc2RaceProductionProfileCatalog(IEnumerable<Sc2RaceProductionProfile> profiles)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        var profileList = profiles.ToArray();
        if (profileList.Any(profile => profile is null))
            throw new ArgumentException("Production profiles cannot contain null entries.", nameof(profiles));

        var indexed = profileList.ToDictionary(profile => profile.ModeId, StringComparer.Ordinal);
        if (indexed.Values.Any(profile =>
            string.IsNullOrWhiteSpace(profile.ModeId) ||
            string.IsNullOrWhiteSpace(profile.TargetUnit) ||
            string.IsNullOrWhiteSpace(profile.ProducerUnit) ||
            string.IsNullOrWhiteSpace(profile.Status) ||
            profile.UnitsPerOrder <= 0 ||
            profile.RequiredCompletedUnits is null ||
            profile.RequiredCompletedUnits.Any(string.IsNullOrWhiteSpace) ||
            profile.RequiredCompletedUnits.Distinct(StringComparer.OrdinalIgnoreCase).Count() != profile.RequiredCompletedUnits.Count ||
            profile.AdditionalProducerUnits is null ||
            profile.AdditionalProducerUnits.Any(string.IsNullOrWhiteSpace) ||
            profile.ProducerUnitNames.Distinct(StringComparer.OrdinalIgnoreCase).Count() != profile.ProducerUnitNames.Count))
            throw new ArgumentException("Production profile identities and unit requirements are required.", nameof(profiles));
        _profiles = new System.Collections.ObjectModel.ReadOnlyDictionary<string, Sc2RaceProductionProfile>(indexed);
    }

    public IReadOnlyCollection<Sc2RaceProductionProfile> Profiles => _profiles.Values
        .OrderBy(profile => profile.Race).ThenBy(profile => profile.ModeId, StringComparer.Ordinal).ToArray();

    public bool TryResolve(string modeId, out Sc2RaceProductionProfile profile) =>
        _profiles.TryGetValue(modeId ?? string.Empty, out profile);

    /// <summary>
    /// Checks that all required unit types and the target's training ability are
    /// uniquely present in the authoritative match data. It does not issue actions.
    /// </summary>
    public bool TryResolveGameData(
        string modeId,
        Race actualRace,
        Sc2GameDataCatalog gameData,
        out Sc2RaceProductionProfile profile,
        out Sc2UnitFacts target,
        out Sc2UnitFacts producer,
        out string error)
    {
        profile = null;
        target = null;
        producer = null;
        ArgumentNullException.ThrowIfNull(gameData);

        if (!TryResolve(modeId, out var selected))
        {
            error = $"No production profile is registered for mode '{modeId}'.";
            return false;
        }
        if (selected.Race != actualRace)
        {
            error = $"Production profile '{modeId}' requires race {selected.Race}, not {actualRace}.";
            return false;
        }
        if (!gameData.TryGetUniqueUnit(selected.TargetUnit, out target) ||
            target.AbilityId == 0 || target.MineralCost == 0)
        {
            error = $"Target unit '{selected.TargetUnit}' or its training ability/cost is missing or ambiguous in match game data.";
            target = null;
            return false;
        }
        // Any declared producer variant may satisfy this profile. Prefer the
        // primary producer when it resolves uniquely; otherwise use the first
        // uniquely resolved alternative. The translator still validates that
        // observed producer units belong to the complete profile allow-list.
        foreach (var producerName in selected.ProducerUnitNames)
        {
            if (gameData.TryGetUniqueUnit(producerName, out producer))
                break;
        }
        if (producer is null)
        {
            error = $"None of the declared producer units ({string.Join(", ", selected.ProducerUnitNames)}) resolve uniquely in match game data.";
            target = null;
            return false;
        }
        foreach (var prerequisite in selected.RequiredCompletedUnits)
        {
            if (!gameData.TryGetUniqueUnit(prerequisite, out _))
            {
                error = $"Required prerequisite '{prerequisite}' is missing or ambiguous in match game data.";
                target = null;
                producer = null;
                return false;
            }
        }

        profile = selected;
        error = string.Empty;
        return true;
    }

    /// <summary>
    /// Builds the target-unit output multiplier for one explicitly selected
    /// race/mode profile. Callers must not use the cross-race compatibility
    /// defaults when reconciling live production orders.
    /// </summary>
    public bool TryGetUnitsPerOrderByTarget(
        string modeId,
        Race actualRace,
        out IReadOnlyDictionary<string, int> unitsPerOrderByTarget,
        out string error)
    {
        unitsPerOrderByTarget = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (!TryResolve(modeId, out var profile))
        {
            error = $"No production profile is registered for mode '{modeId}'.";
            return false;
        }
        if (profile.Race != actualRace)
        {
            error = $"Production profile '{modeId}' requires race {profile.Race}, not {actualRace}.";
            return false;
        }

        unitsPerOrderByTarget = new System.Collections.ObjectModel.ReadOnlyDictionary<string, int>(
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                [profile.TargetUnit] = profile.UnitsPerOrder
            });
        error = string.Empty;
        return true;
    }

    public static Sc2RaceProductionProfileCatalog CreateDefault() => new(new[]
    {
        new Sc2RaceProductionProfile(
            "terran.marine.v1", Race.Terran, "Marine", "Barracks",
            new[] { "Barracks" }, false,
            "Terran Marine production requires a completed Barracks and an available producer."),
        new Sc2RaceProductionProfile(
            "terran.reaper.v1", Race.Terran, "Reaper", "Barracks",
            new[] { "Barracks" }, false,
            "Terran Reaper production requires a completed Barracks and an available producer."),
        new Sc2RaceProductionProfile(
            "terran.hellion.v1", Race.Terran, "Hellion", "Factory",
            new[] { "Factory" }, false,
            "Terran Hellion production requires a completed Factory and an available producer."),
        new Sc2RaceProductionProfile(
            "terran.widow-mine.v1", Race.Terran, "WidowMine", "Factory",
            new[] { "Factory" }, false,
            "Terran Widow Mine production requires a completed Factory and an available producer."),
        new Sc2RaceProductionProfile(
            "terran.medivac.v1", Race.Terran, "Medivac", "Starport",
            new[] { "Starport" }, false,
            "Terran Medivac production requires a completed Starport and an available producer."),
        new Sc2RaceProductionProfile(
            "terran.viking-fighter.v1", Race.Terran, "VikingFighter", "Starport",
            new[] { "Starport" }, false,
            "Terran Viking production requires a completed Starport and an available producer."),
        new Sc2RaceProductionProfile(
            "terran.liberator.v1", Race.Terran, "Liberator", "Starport",
            new[] { "Starport" }, false,
            "Terran Liberator production requires a completed Starport and an available producer."),
        new Sc2RaceProductionProfile(
            "zerg.zergling.v1", Race.Zerg, "Zergling", "Larva",
            new[] { "SpawningPool" }, false,
            "Zergling production requires a completed Spawning Pool and an available Larva.")
            { UnitsPerOrder = 2 },
        new Sc2RaceProductionProfile(
            "zerg.queen.v1", Race.Zerg, "Queen", "Hatchery",
            new[] { "SpawningPool" }, false,
            "Queen production requires a completed Spawning Pool and an idle Hatchery-family producer.")
            { AdditionalProducerUnits = new[] { "Lair", "Hive" } },
        new Sc2RaceProductionProfile(
            "protoss.zealot.v1", Race.Protoss, "Zealot", "Gateway",
            new[] { "Pylon" }, true,
            "First Protoss production path; Gateway power must be positively confirmed before issuing."),
        new Sc2RaceProductionProfile(
            "protoss.stalker.v1", Race.Protoss, "Stalker", "Gateway",
            new[] { "Pylon", "CyberneticsCore" }, true,
            "Stalker production requires a completed Cybernetics Core and powered Gateway.")
    });
}
