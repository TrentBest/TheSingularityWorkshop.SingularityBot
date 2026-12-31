using SC2APIProtocol;
using SingularityBot.Behavior;
using SingularityBot.Observation;
using Xunit;

namespace SingularityBot.Tests;

public sealed class Sc2BarracksProductionControllerTests
{
    [Fact]
    public void TrainsMarineFromSecondaryBarracksAndCreatesAnFsmOwnedJob()
    {
        var controller = new Sc2BarracksProductionController();
        var jobs = new BuildJobRuntime();
        var action = controller.TryCreateMarineTrainingAction(Snapshot(50, 10, 15,
            Fact(100, "Barracks"), Fact(200, "Barracks")), GameData(), jobs);

        Assert.NotNull(action);
        Assert.Equal(560, action.ActionRaw.UnitCommand.AbilityId);
        Assert.Equal(new[] { 200UL }, action.ActionRaw.UnitCommand.UnitTags);
        Assert.Equal(200UL, controller.PendingProducerTag);
        var job = Assert.Single(jobs.Jobs);
        Assert.Equal("Queued", job.CurrentState);

        jobs.Update();
        Assert.Equal("Assigned", job.CurrentState);
        jobs.Clear();
    }

    [Fact]
    public void ExcludesCoordinatorOwnedSecondaryBarracksWithoutBlockingOtherProducers()
    {
        var controller = new Sc2BarracksProductionController();
        var jobs = new BuildJobRuntime();
        var action = controller.TryCreateMarineTrainingAction(
            Snapshot(50, 10, 15, Fact(100, "Barracks"), Fact(200, "Barracks"), Fact(300, "Barracks")),
            GameData(), jobs, excludedProducerTags: new HashSet<ulong> { 200 });

        Assert.NotNull(action);
        Assert.Equal(new[] { 300UL }, action.ActionRaw.UnitCommand.UnitTags);
        Assert.Equal(300UL, controller.PendingProducerTag);
        Assert.Equal(300UL, Assert.Single(jobs.Jobs).ProducerTag);
        jobs.Clear();
    }

    [Fact]
    public void ReturnsNoLegacyActionWhenEverySecondaryBarracksIsExcluded()
    {
        var controller = new Sc2BarracksProductionController();
        var jobs = new BuildJobRuntime();
        var action = controller.TryCreateMarineTrainingAction(
            Snapshot(50, 10, 15, Fact(100, "Barracks"), Fact(200, "Barracks"), Fact(300, "Barracks")),
            GameData(), jobs, excludedProducerTags: new HashSet<ulong> { 200, 300 });

        Assert.Null(action);
        Assert.Null(controller.PendingProducerTag);
        Assert.Empty(jobs.Jobs);
        jobs.Clear();
    }

    [Fact]
    public void CoordinatorOwnedMarineLaneSuppressesAllLegacySubmissions()
    {
        var controller = new Sc2BarracksProductionController();
        var jobs = new BuildJobRuntime();

        var action = controller.TryCreateMarineTrainingAction(
            Snapshot(150, 10, 15,
                Fact(100, "Barracks"), Fact(200, "Barracks"), Fact(300, "Barracks")),
            GameData(), jobs,
            suppressNewMarineSubmission: true);

        Assert.Null(action);
        Assert.Null(controller.PendingProducerTag);
        Assert.Empty(jobs.Jobs);
        jobs.Clear();
    }

    [Fact]
    public void CoordinatorLaneSuppressionStillReconcilesAnExistingLegacyJob()
    {
        var controller = new Sc2BarracksProductionController();
        var jobs = new BuildJobRuntime();
        Assert.NotNull(controller.TryCreateMarineTrainingAction(
            Snapshot(50, 10, 15, Fact(100, "Barracks"), Fact(200, "Barracks"), Fact(300, "Barracks")),
            GameData(), jobs));
        jobs.Update();

        var executingProducer = Fact(200, "Barracks") with
        {
            HasOrders = true,
            Orders = new[] { new UnitOrderObservationFacts(560, null, null, null) }
        };
        var action = controller.TryCreateMarineTrainingAction(
            SnapshotAt(101, 100, 10, 15,
                Fact(100, "Barracks"), executingProducer, Fact(300, "Barracks")),
            GameData(), jobs,
            suppressNewMarineSubmission: true);

        Assert.Null(action);
        Assert.Null(controller.PendingProducerTag);
        Assert.Single(jobs.Jobs);
        Assert.True(Assert.Single(jobs.Jobs).HasExecutionEvidence);
        jobs.Update();
        Assert.True(Assert.Single(jobs.Jobs).IsExecuting);
        jobs.Clear();
    }

    [Fact]
    public void DoesNotTrainWithoutMarineResourcesOrSupply()
    {
        var controller = new Sc2BarracksProductionController();
        var jobs = new BuildJobRuntime();
        Assert.Null(controller.TryCreateMarineTrainingAction(Snapshot(49, 10, 15,
            Fact(100, "Barracks"), Fact(200, "Barracks")), GameData(), jobs));
        Assert.Null(controller.TryCreateMarineTrainingAction(Snapshot(50, 15, 15,
            Fact(100, "Barracks"), Fact(200, "Barracks")), GameData(), jobs));
        Assert.Empty(jobs.Jobs);
        jobs.Clear();
    }

    [Fact]
    public void DoesNotDuplicatePendingOrObservedTrainingOrder()
    {
        var controller = new Sc2BarracksProductionController();
        var jobs = new BuildJobRuntime();
        Assert.NotNull(controller.TryCreateMarineTrainingAction(Snapshot(50, 10, 15,
            Fact(100, "Barracks"), Fact(200, "Barracks")), GameData(), jobs));
        jobs.Update();

        Assert.Null(controller.TryCreateMarineTrainingAction(Snapshot(50, 10, 15,
            Fact(100, "Barracks"), Fact(200, "Barracks")), GameData(), jobs));
        var training = Fact(200, "Barracks") with { HasOrders = true,
            Orders = new[] { new UnitOrderObservationFacts(560, null, null, null) } };
        Assert.Null(controller.TryCreateMarineTrainingAction(Snapshot(50, 10, 15,
            Fact(100, "Barracks"), training), GameData(), jobs));
        Assert.Null(controller.PendingProducerTag);

        jobs.Update();
        Assert.Equal("Executing", Assert.Single(jobs.Jobs).CurrentState);
        jobs.Clear();
    }

    [Fact]
    public void HoldsSuccessfulRequestAcrossObservationLatencyThenRetries()
    {
        var controller = new Sc2BarracksProductionController();
        var jobs = new BuildJobRuntime();
        Assert.NotNull(controller.TryCreateMarineTrainingAction(Snapshot(50, 10, 15,
            Fact(100, "Barracks"), Fact(200, "Barracks")), GameData(), jobs));
        jobs.Update();

        Assert.Null(controller.TryCreateMarineTrainingAction(SnapshotAt(101, 50, 10, 15,
            Fact(100, "Barracks"), Fact(200, "Barracks")), GameData(), jobs));
        Assert.NotNull(controller.TryCreateMarineTrainingAction(SnapshotAt(109, 50, 10, 15,
            Fact(100, "Barracks"), Fact(200, "Barracks")), GameData(), jobs));

        jobs.Update();
        Assert.Contains(jobs.Jobs, job => job.IsFailed);
        Assert.Contains(jobs.Jobs, job => job.IsAssigned && !job.IsFailed);
        jobs.Clear();
    }

    [Fact]
    public void AdvancesToAnotherBarracksAfterTrainingOrderIsObserved()
    {
        var controller = new Sc2BarracksProductionController();
        var jobs = new BuildJobRuntime();
        Assert.NotNull(controller.TryCreateMarineTrainingAction(Snapshot(50, 10, 15,
            Fact(100, "Barracks"), Fact(200, "Barracks"), Fact(300, "Barracks")), GameData(), jobs));
        jobs.Update();

        var training = Fact(200, "Barracks") with { HasOrders = true,
            Orders = new[] { new UnitOrderObservationFacts(560, null, null, null) } };
        var next = controller.TryCreateMarineTrainingAction(SnapshotAt(101, 50, 10, 15,
            Fact(100, "Barracks"), training, Fact(300, "Barracks")), GameData(), jobs);

        Assert.NotNull(next);
        Assert.Equal(new[] { 300UL }, next.ActionRaw.UnitCommand.UnitTags);
        Assert.Equal(300UL, controller.PendingProducerTag);
        jobs.Update();
        Assert.Contains(jobs.Jobs, job => job.ProducerTag == 200 && job.IsExecuting);
        Assert.Contains(jobs.Jobs, job => job.ProducerTag == 300 && job.IsAssigned);
        jobs.Clear();
    }

    [Fact]
    public void RespectsUserAuthoredMarineTargetInsteadOfHardCodedSwarmSize()
    {
        var controller = new Sc2BarracksProductionController();
        var jobs = new BuildJobRuntime();
        var marines = Enumerable.Range(1, 8).Select(index =>
            Fact((ulong)(300 + index), "Marine")).ToArray();

        var action = controller.TryCreateMarineTrainingAction(
            Snapshot(500, 10, 30, marines.Concat(new[] {
                Fact(100, "Barracks"), Fact(200, "Barracks")
            }).ToArray()), GameData(), jobs, desiredMarineCount: 8);

        Assert.Null(action);
        Assert.Empty(jobs.Jobs);
        jobs.Clear();
    }

    [Fact]
    public void KeepsPendingSecondaryProducerWhenOpeningBarracksIsDestroyed()
    {
        var controller = new Sc2BarracksProductionController();
        var jobs = new BuildJobRuntime();
        Assert.NotNull(controller.TryCreateMarineTrainingAction(Snapshot(50, 10, 15,
            Fact(100, "Barracks"), Fact(200, "Barracks")), GameData(), jobs));
        jobs.Update();

        var afterOpeningBarracksLoss = new NormalizedObservation(
            101, 1, new[] { Fact(200, "Barracks") }, new HashSet<ulong> { 100 })
        { Minerals = 50, FoodUsed = 10, FoodCap = 15 };

        Assert.Null(controller.TryCreateMarineTrainingAction(
            afterOpeningBarracksLoss, GameData(), jobs));
        Assert.Equal(200UL, controller.PendingProducerTag);
        Assert.Equal(200UL, Assert.Single(jobs.Jobs).ProducerTag);
        jobs.Clear();
    }

    [Fact]
    public void ResetsPendingProducerCorrelationAcrossMatchLifecycle()
    {
        var controller = new Sc2BarracksProductionController();
        var jobs = new BuildJobRuntime();
        var units = new[] { Fact(100, "Barracks"), Fact(200, "Barracks") };

        Assert.NotNull(controller.TryCreateMarineTrainingAction(
            Snapshot(50, 10, 15, units), GameData(), jobs));
        Assert.Equal(200UL, controller.PendingProducerTag);

        controller.Reset();
        Assert.Null(controller.PendingProducerTag);

        // The owning bot clears match-scoped jobs after resetting the adapter.
        jobs.Clear();
        Assert.NotNull(controller.TryCreateMarineTrainingAction(
            SnapshotAt(5, 50, 10, 15, units), GameData(), jobs));
        Assert.Equal(200UL, controller.PendingProducerTag);
        Assert.Single(jobs.Jobs);
        jobs.Clear();
    }

    private static Sc2GameDataCatalog GameData()
    {
        var data = new ResponseData();
        data.Units.Add(new UnitTypeData { UnitId = 48, Name = "Marine", AbilityId = 560, MineralCost = 50, FoodRequired = 1 });
        return Sc2GameDataCatalog.Create(data);
    }

    private static NormalizedObservation Snapshot(uint minerals, uint used, uint cap, params UnitObservationFacts[] units) =>
        SnapshotAt(100, minerals, used, cap, units);

    private static NormalizedObservation SnapshotAt(uint loop, uint minerals, uint used, uint cap, params UnitObservationFacts[] units) =>
        new(loop, 1, units, new HashSet<ulong>()) { Minerals = minerals, FoodUsed = used, FoodCap = cap };

    private static UnitObservationFacts Fact(ulong tag, string kind) =>
        new(tag, 21, kind, 1, UnitAlliance.Self, UnitVisibility.Visible,
            1000, 1000, 0, 0, 1, 20, 20, true,
            false, false, false, false, false, 0);
}
