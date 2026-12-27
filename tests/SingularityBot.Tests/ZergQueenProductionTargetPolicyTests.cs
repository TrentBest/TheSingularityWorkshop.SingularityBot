using SingularityBot.Behavior;
using SingularityBot.Observation;
using Xunit;

namespace SingularityBot.Tests;

public sealed class ZergQueenProductionTargetPolicyTests
{
    [Fact]
    public void DesiredQueenCount_ScalesByCompletedBases()
    {
        var observation = new NormalizedObservation(1, 1, new[]
        {
            Unit(1, "Hatchery", 1f),
            Unit(2, "Lair", 1f),
            Unit(3, "Hive", 1f),
            Unit(4, "Hatchery", 0.5f),
            Unit(5, "Hatchery", 1f, UnitVisibility.Snapshot)
        }, new HashSet<ulong>());

        Assert.Equal(6, ZergQueenProductionTargetPolicy.GetDesiredQueenCount(observation));
    }


    [Fact]
    public void DesiredQueenCount_OpensWithOneQueenAtTheMain()
    {
        var observation = new NormalizedObservation(1, 1, new[]
        {
            Unit(1, "Hatchery", 1f)
        }, new HashSet<ulong>());

        Assert.Equal(1, ZergQueenProductionTargetPolicy.GetDesiredQueenCount(observation));
    }

    [Fact]
    public void DesiredQueenCount_ProducesThreeQueensAcrossMainAndNatural()
    {
        var observation = new NormalizedObservation(1, 1, new[]
        {
            Unit(1, "Hatchery", 1f),
            Unit(2, "Hatchery", 1f)
        }, new HashSet<ulong>());

        Assert.Equal(3, ZergQueenProductionTargetPolicy.GetDesiredQueenCount(observation));
    }

    [Fact]
    public void DesiredQueenCount_AddsTheFourthQueenAfterLairCompletes()
    {
        var observation = new NormalizedObservation(1, 1, new[]
        {
            Unit(1, "Lair", 1f),
            Unit(2, "Hatchery", 1f)
        }, new HashSet<ulong>());

        Assert.Equal(4, ZergQueenProductionTargetPolicy.GetDesiredQueenCount(observation));
    }

    [Fact]
    public void DesiredQueenCount_CapsStrategicCoverageAtSixteenQueens()
    {
        var observation = new NormalizedObservation(1, 1,
            Enumerable.Range(1, 10).Select(index => Unit((ulong)index, "Hatchery", 1f))
                .ToArray(), new HashSet<ulong>());

        Assert.Equal(16, ZergQueenProductionTargetPolicy.GetDesiredQueenCount(observation));
    }

    [Fact]
    public void DesiredQueenCount_IsZeroWithoutCompletedVisibleBases()
    {
        var observation = new NormalizedObservation(1, 1, new[]
        {
            Unit(1, "Hatchery", 0.5f),
            Unit(2, "Hatchery", 1f, UnitVisibility.Hidden)
        }, new HashSet<ulong>());

        Assert.Equal(0, ZergQueenProductionTargetPolicy.GetDesiredQueenCount(observation));
    }

    private static UnitObservationFacts Unit(
        ulong tag, string kind, float progress,
        UnitVisibility visibility = UnitVisibility.Visible) =>
        new(tag, 1, kind, 1, UnitAlliance.Self, visibility,
            100, 100, 0, 0, progress, 10, 10, true, false, false,
            false, false, false, 1);
}
