using SingularityBot.Observation;

namespace SingularityBot.Behavior;

/// <summary>
/// Conservative first-pass Queen coverage target: three Queens per completed
/// Hatchery/Lair/Hive. The target is recalculated from each observation so
/// expansion increases demand without creating a second production scheduler.
/// </summary>
public static class ZergQueenProductionTargetPolicy
{
    public const int QueensPerCompletedBase = 3;

    public static int GetDesiredQueenCount(NormalizedObservation observation)
    {
        ArgumentNullException.ThrowIfNull(observation);
        var completedBases = observation.Units.Count(unit =>
            unit.Alliance == UnitAlliance.Self &&
            unit.IsLiveVisible &&
            !observation.DeadUnitTags.Contains(unit.Tag) &&
            unit.BuildProgress >= 1f &&
            (unit.UnitKind.Equals("Hatchery", StringComparison.OrdinalIgnoreCase) ||
             unit.UnitKind.Equals("Lair", StringComparison.OrdinalIgnoreCase) ||
             unit.UnitKind.Equals("Hive", StringComparison.OrdinalIgnoreCase)));
        return checked(completedBases * QueensPerCompletedBase);
    }
}
