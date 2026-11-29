using SingularityBot.Behavior;
using SingularityBot.Observation;
using Xunit;

namespace SingularityBot.Tests;

public sealed class WorkerTravelTimeEstimatorTests
{
    [Fact]
    public void EstimatesArrivalFromAuthoritativeMovementSpeed()
    {
        var worker = Fact(10, "SCV", 0, 0);
        var observation = Snapshot(worker);
        var estimate = WorkerTravelTimeEstimator.Estimate(
            worker, WorkerType(), observation, 11, 0, gameLoopsPerSecond: 22.4d);

        Assert.NotNull(estimate);
        Assert.Equal(11, estimate.TravelDistance);
        Assert.Equal(2.2f, estimate.TravelSeconds, 3);
        Assert.Equal(50u, estimate.TravelGameLoops);
        Assert.Equal(150u, estimate.EstimatedArrivalGameLoop);
    }

    [Fact]
    public void CargoBearingWorkerEstimatesDepositThenTravel()
    {
        var worker = Fact(10, "SCV", 3, 4) with { HasCargo = true };
        var townHall = Fact(1, "CommandCenter", 0, 0);
        var estimate = WorkerTravelTimeEstimator.Estimate(
            worker, WorkerType(), Snapshot(worker, townHall), 6, 8,
            gameLoopsPerSecond: 22, cargoDepositOverheadSeconds: 1);

        Assert.NotNull(estimate);
        Assert.True(estimate.MustDepositCargoFirst);
        Assert.Equal(15, estimate.TravelDistance);
        Assert.Equal(4f, estimate.TravelSeconds, 3);
    }

    [Fact]
    public void SelectsFastestWorkerAndBreaksTiesByTag()
    {
        var farther = Fact(10, "SCV", 10, 0);
        var nearestHighTag = Fact(12, "SCV", 2, 0);
        var nearestLowTag = Fact(11, "SCV", -2, 0);
        var selected = WorkerTravelTimeEstimator.SelectFastest(
            new[] { farther, nearestHighTag, nearestLowTag },
            WorkerType(), Snapshot(farther, nearestHighTag, nearestLowTag), 0, 0);

        Assert.NotNull(selected);
        Assert.Equal(11UL, selected.WorkerTag);
    }

    [Fact]
    public void DispatchesSoWorkerArrivesAtTargetCompletionWindow()
    {
        var arrival = new WorkerArrivalEstimate(10, 10, 1, 22, 122, false);

        Assert.Equal(278u, WorkerTravelTimeEstimator.CalculateDispatchGameLoop(
            currentGameLoop: 100, targetCompletionGameLoop: 300,
            arrival, arrivalLeadGameLoops: 0));
        Assert.Equal(270u, WorkerTravelTimeEstimator.CalculateDispatchGameLoop(
            currentGameLoop: 100, targetCompletionGameLoop: 300,
            arrival, arrivalLeadGameLoops: 8));
        Assert.Equal(100u, WorkerTravelTimeEstimator.CalculateDispatchGameLoop(
            currentGameLoop: 100, targetCompletionGameLoop: 110,
            arrival, arrivalLeadGameLoops: 0));
    }

    [Fact]
    public void FailsClosedWhenWorkerSpeedOrCargoReturnTargetIsUnavailable()
    {
        var worker = Fact(10, "SCV", 0, 0);
        Assert.Null(WorkerTravelTimeEstimator.Estimate(
            worker, WorkerType() with { MovementSpeed = 0 }, Snapshot(worker), 5, 0));
        Assert.Null(WorkerTravelTimeEstimator.Estimate(
            worker with { HasCargo = true }, WorkerType(),
            Snapshot(worker with { HasCargo = true }), 5, 0));
    }

    private static Sc2UnitFacts WorkerType() =>
        new(45, "SCV", 1, 50, 0, 1, 0) { MovementSpeed = 5 };

    private static NormalizedObservation Snapshot(params UnitObservationFacts[] units) =>
        new(100, 1, units, new HashSet<ulong>());

    private static UnitObservationFacts Fact(ulong tag, string kind, float x, float y) =>
        new(tag, 1, kind, 1, UnitAlliance.Self, UnitVisibility.Visible,
            45, 45, 0, 0, 1, x, y, true, false, false, false, false, false, 100);
}
