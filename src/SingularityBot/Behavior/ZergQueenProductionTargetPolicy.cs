using SingularityBot.Observation;

namespace SingularityBot.Behavior;

/// <summary>
/// Experimental mass-Queen coverage target: eight Queens per completed
/// Hatchery/Lair/Hive. The target is recalculated from each observation so
/// expansion increases demand without creating a second production scheduler.
/// </summary>
public static class ZergQueenProductionTargetPolicy
{
    public const int QueensPerCompletedBase = 8;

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
        if (completedBases == 0)
            return 0;

        // Opening sequence: one Queen at the main, three total once the natural
        // is complete, then the fourth after the first Lair morph. Later bases
        // add two more Queens each; creep coverage will own the long-term target.
        if (completedBases == 1)
            return 1;

        var lairCompleted = observation.Units.Any(unit =>
            unit.Alliance == UnitAlliance.Self &&
            unit.IsLiveVisible &&
            !observation.DeadUnitTags.Contains(unit.Tag) &&
            unit.BuildProgress >= 1f &&
            (unit.UnitKind.Equals("Lair", StringComparison.OrdinalIgnoreCase) ||
             unit.UnitKind.Equals("Hive", StringComparison.OrdinalIgnoreCase)));
        return checked(3 + (lairCompleted ? 1 : 0) + (completedBases - 2) * 2);
    }
}
