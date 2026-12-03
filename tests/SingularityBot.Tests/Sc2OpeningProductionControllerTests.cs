using SC2APIProtocol;
using SingularityBot.Behavior;
using SingularityBot.Observation;
using Xunit;

namespace SingularityBot.Tests;

public sealed class Sc2OpeningProductionControllerTests
{
    [Fact]
    public void FirstEligibleFrameRequestsScvFromCommandCenter()
    {
        var controller = new Sc2OpeningProductionController();
        var action = controller.TryCreateScvTrainingAction(
            Snapshot(50, 12, 15, Fact(100, "CommandCenter")),
            GameData());

        var command = Assert.IsType<ActionRawUnitCommand>(action.ActionRaw.UnitCommand);
        Assert.Equal(524, command.AbilityId);
        Assert.Equal(new[] { 100UL }, command.UnitTags);
        Assert.Equal(ActionRawUnitCommand.TargetOneofCase.None, command.TargetCase);
    }

    [Fact]
    public void DoesNotRefillCommandCenterReservedForOrbitalMorph()
    {
        var controller = new Sc2OpeningProductionController();
        var action = controller.TryCreateScvTrainingAction(
            Snapshot(500, 12, 15, Fact(100, "CommandCenter")),
            GameData(), reservedCommandCenterTag: 100);

        Assert.Null(action);
    }

    [Fact]
    public void PreservesReservedMineralsForTheOpeningSupplyDepot()
    {
        var controller = new Sc2OpeningProductionController();
        Assert.Null(controller.TryCreateScvTrainingAction(
            Snapshot(100, 12, 15, Fact(100, "CommandCenter")),
            GameData(), reservedMinerals: 100));

        Assert.NotNull(controller.TryCreateScvTrainingAction(
            Snapshot(150, 12, 15, Fact(100, "CommandCenter")),
            GameData(), reservedMinerals: 100));
    }

    [Theory]
    [InlineData(149, false)]
    [InlineData(199, false)]
    [InlineData(200, true)]
    [InlineData(225, true)]
    public void PreservesOrbitalMineralCostBeforeRefillingScvQueue(uint minerals, bool expected)
    {
        var controller = new Sc2OpeningProductionController();
        var action = controller.TryCreateScvTrainingAction(
            Snapshot(minerals, 12, 15, Fact(100, "CommandCenter")),
            GameData(), reservedMinerals: 150);

        Assert.Equal(expected, action is not null);
    }

    [Theory]
    [InlineData(274, false)]
    [InlineData(275, true)]
    public void PreservesBothOrbitalAndFirstRefineryCostsBeforeScvRefill(uint minerals, bool expected)
    {
        var controller = new Sc2OpeningProductionController();
        var action = controller.TryCreateScvTrainingAction(
            Snapshot(minerals, 12, 15, Fact(100, "CommandCenter")),
            GameData(), reservedMinerals: 225);

        Assert.Equal(expected, action is not null);
    }

    [Fact]
    public void CanHoldAllFurtherScvProductionUntilTheFirstDepotCompletes()
    {
        var controller = new Sc2OpeningProductionController();
        Assert.Null(controller.TryCreateScvTrainingAction(
            Snapshot(500, 12, 15, Fact(100, "CommandCenter")),
            GameData(), reservedMinerals: uint.MaxValue));
    }

    [Theory]
    [InlineData(20u, true)]
    [InlineData(12u, false)]
    [InlineData(0u, false)]
    public void TrainsScvOnlyWhenItCanFinishBeforeFirstBarracks(uint barracksRemainingSeconds, bool expected)
    {
        var controller = new Sc2OpeningProductionController();
        var currentLoop = 100u;
        var completionLoop = currentLoop + (uint)Math.Ceiling(
            barracksRemainingSeconds * OpeningConstructionSchedule.GameLoopsPerSecond);
        var action = controller.TryCreateScvTrainingAction(
            Snapshot(200, 12, 15, Fact(100, "CommandCenter"), currentLoop),
            GameData(),
            reservedMinerals: 150,
            barracksCommitted: true,
            barracksCompletionGameLoop: completionLoop,
            scvBuildTimeGameLoops: OpeningConstructionSchedule.EstimateRemainingBuildGameLoops(272f, 0f),
            productionHandoffBufferGameLoops: (uint)Math.Ceiling(
                0.5d * OpeningConstructionSchedule.GameLoopsPerSecond));

        Assert.Equal(expected, action is not null);
        if (!expected)
            Assert.Contains("deadline conflict", controller.LastScheduleBlockReason);
    }

    [Fact]
    public void HoldsScvProductionWhenBarracksDeadlineIsKnownButScvBuildTimeIsUnavailable()
    {
        var controller = new Sc2OpeningProductionController();
        var action = controller.TryCreateScvTrainingAction(
            Snapshot(500, 12, 15, Fact(100, "CommandCenter")),
            GameData(),
            barracksCommitted: true,
            barracksCompletionGameLoop: 1000,
            scvBuildTimeGameLoops: 0);

        Assert.Null(action);
        Assert.Contains("SCV build duration is unavailable", controller.LastScheduleBlockReason);
    }

    [Fact]
    public void HoldsScvProductionWhenBarracksIsCommittedButCompletionLoopIsUnknown()
    {
        var controller = new Sc2OpeningProductionController();
        var action = controller.TryCreateScvTrainingAction(
            Snapshot(500, 12, 15, Fact(100, "CommandCenter")),
            GameData(),
            barracksCommitted: true,
            barracksCompletionGameLoop: null,
            scvBuildTimeGameLoops: 269);

        Assert.Null(action);
        Assert.Contains("completion loop is unavailable", controller.LastScheduleBlockReason);
    }

    [Fact]
    public void DoesNotTrainWithoutMineralsOrFreeSupply()
    {
        var controller = new Sc2OpeningProductionController();
        Assert.Null(controller.TryCreateScvTrainingAction(
            Snapshot(49, 12, 15, Fact(100, "CommandCenter")), GameData()));
        Assert.Null(controller.TryCreateScvTrainingAction(
            Snapshot(50, 15, 15, Fact(100, "CommandCenter")), GameData()));
    }

    [Fact]
    public void DoesNotDuplicateAnObservedScvTrainingOrder()
    {
        var controller = new Sc2OpeningProductionController();
        var commandCenter = Fact(100, "CommandCenter") with
        {
            HasOrders = true,
            Orders = new[] { new UnitOrderObservationFacts(524, null, null, null) }
        };

        Assert.Null(controller.TryCreateScvTrainingAction(
            Snapshot(100, 12, 15, commandCenter), GameData()));
    }


    [Fact]
    public void StartsAnotherScvWhenThePreviousTrainingOrderCompletes()
    {
        var controller = new Sc2OpeningProductionController();
        var commandCenter = Fact(100, "CommandCenter") with
        {
            HasOrders = true,
            Orders = new[] { new UnitOrderObservationFacts(524, null, null, null) }
        };

        Assert.Null(controller.TryCreateScvTrainingAction(
            Snapshot(100, 12, 15, commandCenter), GameData()));

        var next = controller.TryCreateScvTrainingAction(
            Snapshot(100, 12, 15, Fact(100, "CommandCenter"), gameLoop: 200), GameData());
        Assert.NotNull(next);
        Assert.Equal(524, next.ActionRaw.UnitCommand.AbilityId);
    }

    [Fact]
    public void HoldsRequestUntilNextObservationAndRetriesWhenOrderNeverAppears()
    {
        var controller = new Sc2OpeningProductionController();
        Assert.NotNull(controller.TryCreateScvTrainingAction(
            Snapshot(50, 12, 15, Fact(100, "CommandCenter"), gameLoop: 10), GameData()));
        Assert.Null(controller.TryCreateScvTrainingAction(
            Snapshot(50, 12, 15, Fact(100, "CommandCenter"), gameLoop: 10), GameData()));
        Assert.NotNull(controller.TryCreateScvTrainingAction(
            Snapshot(50, 12, 15, Fact(100, "CommandCenter"), gameLoop: 11), GameData()));
    }

    [Fact]
    public void SuccessfulSubmissionRemainsLatchedUntilTrainingOrderIsObserved()
    {
        var controller = new Sc2OpeningProductionController();
        Assert.NotNull(controller.TryCreateScvTrainingAction(
            Snapshot(50, 12, 15, Fact(100, "CommandCenter"), gameLoop: 10), GameData()));

        controller.OnActionResult(ActionResult.Success);

        Assert.Null(controller.TryCreateScvTrainingAction(
            Snapshot(50, 12, 15, Fact(100, "CommandCenter"), gameLoop: 10), GameData()));
    }

    [Fact]
    public void RejectedActionReleasesPendingRequestImmediately()
    {
        var controller = new Sc2OpeningProductionController();
        Assert.NotNull(controller.TryCreateScvTrainingAction(
            Snapshot(50, 12, 15, Fact(100, "CommandCenter")), GameData()));

        controller.OnActionResult(ActionResult.NotEnoughMinerals);

        Assert.NotNull(controller.TryCreateScvTrainingAction(
            Snapshot(50, 12, 15, Fact(100, "CommandCenter"), gameLoop: 101), GameData()));
    }


    [Fact]
    public void RequestLifecycleIsOwnedByTheOpeningProductionFsm()
    {
        var controller = new Sc2OpeningProductionController();
        Assert.Equal("Ready", controller.CurrentState);

        var first = controller.TryCreateScvTrainingAction(
            Snapshot(50, 12, 15, Fact(100, "CommandCenter"), gameLoop: 10), GameData());

        Assert.NotNull(first);
        Assert.Equal("AwaitingEvidence", controller.CurrentState);

        controller.OnActionResult(ActionResult.Success);
        Assert.Null(controller.TryCreateScvTrainingAction(
            Snapshot(50, 12, 15, Fact(100, "CommandCenter"), gameLoop: 10), GameData()));
        Assert.Equal("AwaitingEvidence", controller.CurrentState);

        var retry = controller.TryCreateScvTrainingAction(
            Snapshot(50, 12, 15, Fact(100, "CommandCenter"), gameLoop: 11), GameData());
        Assert.NotNull(retry);
        Assert.Equal("AwaitingEvidence", controller.CurrentState);
    }

    [Fact]
    public void RejectedRequestTransitionsTheFsmBackToReady()
    {
        var controller = new Sc2OpeningProductionController();
        Assert.NotNull(controller.TryCreateScvTrainingAction(
            Snapshot(50, 12, 15, Fact(100, "CommandCenter"), gameLoop: 10), GameData()));
        Assert.Equal("AwaitingEvidence", controller.CurrentState);

        controller.OnActionResult(ActionResult.NotEnoughMinerals);

        Assert.Equal("Ready", controller.CurrentState);
    }

    private static Sc2GameDataCatalog GameData()
    {
        var data = new ResponseData();
        data.Units.Add(new UnitTypeData
        {
            UnitId = 45,
            Name = "SCV",
            AbilityId = 524,
            MineralCost = 50,
            FoodRequired = 1,
            BuildTime = 272f
        });
        return Sc2GameDataCatalog.Create(data);
    }

    private static NormalizedObservation Snapshot(
        uint minerals,
        uint foodUsed,
        uint foodCap,
        UnitObservationFacts unit) =>
        Snapshot(minerals, foodUsed, foodCap, unit, 100);

    private static NormalizedObservation Snapshot(
        uint minerals,
        uint foodUsed,
        uint foodCap,
        UnitObservationFacts unit,
        uint gameLoop) =>
        new(gameLoop, 1, new[] { unit }, new HashSet<ulong>())
        {
            Minerals = minerals,
            FoodUsed = foodUsed,
            FoodCap = foodCap
        };

    private static UnitObservationFacts Fact(ulong tag, string kind) =>
        new(tag, 18, kind, 1, UnitAlliance.Self, UnitVisibility.Visible,
            1500, 1500, 0, 0, 1, 20, 20, true,
            false, false, false, false, false, 100);
}
