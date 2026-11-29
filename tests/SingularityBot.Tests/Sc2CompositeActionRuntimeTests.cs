using SingularityBot.Behavior;
using SingularityBot.Observation;
using Xunit;

namespace SingularityBot.Tests;

public sealed class Sc2CompositeActionRuntimeTests
{
    [Fact]
    public void SequenceAdvancesOnlyWhenEachStepIsObservedComplete()
    {
        const ulong ghostTag = 10;
        var moveToEmpRange = new Sc2CompositeActionStep(
            "Approach",
            observation => Unit(observation, ghostTag) is { } unit &&
                DistanceSquared(unit, 10, 0) <= 2.25f,
            _ => new Sc2AtomicActionIntent(ghostTag, Sc2AtomicActionKind.Move,
                TargetX: 10, TargetY: 0));
        var castEmp = new Sc2CompositeActionStep(
            "CastEmp",
            observation => Unit(observation, ghostTag)?.Orders.Any(order =>
                order.AbilityId == 999) == true,
            _ => new Sc2AtomicActionIntent(ghostTag, Sc2AtomicActionKind.CastAtPosition,
                AbilityId: 999, TargetX: 12, TargetY: 0));
        var retreat = new Sc2CompositeActionStep(
            "Retreat",
            observation => Unit(observation, ghostTag) is { } unit &&
                DistanceSquared(unit, -10, 0) <= 2.25f,
            _ => new Sc2AtomicActionIntent(ghostTag, Sc2AtomicActionKind.Move,
                TargetX: -10, TargetY: 0));

        var runtime = new Sc2CompositeActionRuntime("GhostEmpAndRetreat",
            new[] { moveToEmpRange, castEmp, retreat });

        var move = runtime.TryCreateNextIntent(Snapshot(100, Fact(ghostTag, 0, 0)));
        Assert.Equal(Sc2AtomicActionKind.Move, move?.Kind);
        Assert.Equal("Approach", runtime.CurrentStepName);

        runtime.OnActionResult(accepted: true);
        Assert.Null(runtime.TryCreateNextIntent(Snapshot(101, Fact(ghostTag, 0, 0))));

        var cast = runtime.TryCreateNextIntent(Snapshot(122, Fact(ghostTag, 10, 0)));
        Assert.Equal(Sc2AtomicActionKind.CastAtPosition, cast?.Kind);
        Assert.Equal(999u, cast?.AbilityId);
        Assert.Equal("CastEmp", runtime.CurrentStepName);

        runtime.OnActionResult(accepted: true);
        var empObserved = Fact(ghostTag, 10, 0) with
        {
            HasOrders = true,
            Orders = new[] { new UnitOrderObservationFacts(999, null, 12, 0) }
        };
        var retreatIntent = runtime.TryCreateNextIntent(Snapshot(123, empObserved));
        Assert.Equal(Sc2AtomicActionKind.Move, retreatIntent?.Kind);
        Assert.Equal(-10f, retreatIntent?.TargetX);
        Assert.Equal("Retreat", runtime.CurrentStepName);

        Assert.Null(runtime.TryCreateNextIntent(Snapshot(124, Fact(ghostTag, -10, 0))));
        Assert.True(runtime.IsComplete);
        Assert.Equal("Complete", runtime.CurrentStepName);
        Assert.Null(runtime.TryCreateNextIntent(Snapshot(125, Fact(ghostTag, -10, 0))));
    }

    [Fact]
    public void RejectedActionCanRetryImmediatelyAndIneligibleStepPauses()
    {
        var step = new Sc2CompositeActionStep(
            "WaitForDetection",
            _ => false,
            _ => new Sc2AtomicActionIntent(10, Sc2AtomicActionKind.Stop),
            CanExecute: observation => observation.GameLoop >= 20);
        var runtime = new Sc2CompositeActionRuntime("ConditionalStop", new[] { step });

        Assert.Null(runtime.TryCreateNextIntent(Snapshot(19, Fact(10, 0, 0))));
        Assert.NotNull(runtime.TryCreateNextIntent(Snapshot(20, Fact(10, 0, 0))));
        runtime.OnActionResult(accepted: false);
        Assert.NotNull(runtime.TryCreateNextIntent(Snapshot(20, Fact(10, 0, 0))));
    }

    private static UnitObservationFacts? Unit(NormalizedObservation observation, ulong tag) =>
        observation.Units.SingleOrDefault(unit => unit.Tag == tag);

    private static float DistanceSquared(UnitObservationFacts unit, float x, float y)
    {
        var dx = unit.PositionX - x;
        var dy = unit.PositionY - y;
        return dx * dx + dy * dy;
    }

    private static NormalizedObservation Snapshot(uint loop, params UnitObservationFacts[] units) =>
        new(loop, 1, units, new HashSet<ulong>());

    private static UnitObservationFacts Fact(ulong tag, float x, float y) =>
        new(tag, 1, "Ghost", 1, UnitAlliance.Self, UnitVisibility.Visible,
            100, 100, 0, 0, 1, x, y, true, false, false, false, false, false, 100);
}
