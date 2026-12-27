using SC2APIProtocol;
using SingularityBot.Behavior;
using SingularityBot.Observation;
using Xunit;

namespace SingularityBot.Tests;

public sealed class ZergEconomyProductionControllerTests
{
    [Fact]
    public void Controller_ProducesOverlordWhenSupplyReserveIsBelowFour()
    {
        var controller = CreateController();
        var opening = Observation(300, 13, 14, Units(12).Concat(new[]
        {
            Unit(100, "Hatchery"), Unit(101, "Larva")
        }).ToArray());

        var drone = controller.TryCreateAction(opening);
        Assert.NotNull(drone);
        Assert.Equal(1346, drone!.ActionRaw.UnitCommand.AbilityId);
        Assert.Equal(101ul, Assert.Single(drone.ActionRaw.UnitCommand.UnitTags));
        Assert.Equal("Overlord-supply-submitted", controller.LastDecision);
    }

    [Fact]
    public void Controller_ProducesOverlordBeforeSupplyBufferFallsBelowFour()
    {
        var controller = CreateController();
        var ready = Observation(200, 17, 20, Units(17).Concat(new[]
        {
            Unit(100, "Hatchery"), Unit(101, "Larva")
        }).ToArray());

        var overlord = controller.TryCreateAction(ready);

        Assert.NotNull(overlord);
        Assert.Equal(1346, overlord!.ActionRaw.UnitCommand.AbilityId);
        Assert.Equal(101ul, Assert.Single(overlord.ActionRaw.UnitCommand.UnitTags));
        Assert.Equal("Overlord-supply-submitted", controller.LastDecision);
    }

    [Fact]
    public void Controller_KeepsFourSupplyBufferBeforeReturningToDroneProduction()
    {
        var controller = CreateController();
        var ready = Observation(225, 16, 20, Units(16).Concat(new[]
        {
            Unit(100, "Hatchery"), Unit(101, "Larva")
        }).ToArray());

        var drone = controller.TryCreateAction(ready);

        Assert.NotNull(drone);
        Assert.Equal(1345, drone!.ActionRaw.UnitCommand.AbilityId);
        Assert.Equal("Drone-economy-submitted", controller.LastDecision);
    }

    [Fact]
    public void Controller_WaitsForOverlordEggBeforeUsingRemainingSupplyForDrones()
    {
        var controller = CreateController();
        var opening = Observation(100, 14, 14, Units(12).Concat(new[]
        {
            Unit(100, "Hatchery"), Unit(101, "Larva")
        }).ToArray());
        Assert.NotNull(controller.TryCreateAction(opening));
        var accepted = new ResponseAction();
        accepted.Result.Add(ActionResult.Success);
        controller.OnActionResult(accepted);

        var egg = Unit(102, "Egg") with
        {
            HasOrders = true,
            Orders = new[] { new UnitOrderObservationFacts(1346, null, null, null) }
        };
        var morphing = Observation(50, 14, 14, Units(12).Concat(new[]
        {
            Unit(100, "Hatchery"), egg, Unit(103, "Larva")
        }).ToArray());

        Assert.Null(controller.TryCreateAction(morphing));
        Assert.False(controller.HasPendingAction);
        Assert.Equal("Overlord-order-observed", controller.LastDecision);
        Assert.Null(controller.TryCreateAction(morphing));
        Assert.Equal("awaiting-overlord-supply", controller.LastDecision);
    }

    [Fact]
    public void Controller_ResumesDroneProductionAfterOverlordCompletes()
    {
        var controller = CreateController();
        var ready = Observation(250, 13, 22, Units(12).Concat(new[]
        {
            Unit(100, "Hatchery"), Unit(101, "Overlord"), Unit(102, "Larva")
        }).ToArray());

        var drone = controller.TryCreateAction(ready);
        Assert.NotNull(drone);
        Assert.Equal(1345, drone!.ActionRaw.UnitCommand.AbilityId);
        Assert.Equal(102ul, Assert.Single(drone.ActionRaw.UnitCommand.UnitTags));
        Assert.Equal("Drone-economy-submitted", controller.LastDecision);
    }

    [Fact]
    public void Controller_DoesNotRetryAnAcceptedDroneWithoutEggOrUnitEvidence()
    {
        var controller = CreateController();
        var ready = Observation(250, 10, 22, Units(12).Concat(new[]
        {
            Unit(100, "Hatchery"), Unit(101, "Overlord"), Unit(102, "Larva")
        }).ToArray());
        Assert.NotNull(controller.TryCreateAction(ready));
        var accepted = new ResponseAction();
        accepted.Result.Add(ActionResult.Success);
        controller.OnActionResult(accepted);

        Assert.Null(controller.TryCreateAction(ready));
        Assert.Null(controller.TryCreateAction(ready));
        Assert.True(controller.HasPendingAction);
    }

    [Fact]
    public void Controller_StopsWorkerExpansionAtTheOpeningTarget()
    {
        var controller = CreateController();
        var ready = Observation(250, 30, 44, Units(18).Concat(new[]
        {
            Unit(100, "Hatchery"), Unit(101, "Overlord"), Unit(102, "Larva")
        }).ToArray());

        Assert.Null(controller.TryCreateAction(ready));
        Assert.Equal("base-worker-target-reached", controller.LastDecision);
    }


    [Fact]
    public void Controller_PreservesResolvedQueenCostBeforeAddingAnotherDrone()
    {
        var controller = CreateController();
        var ready = Observation(224, 17, 30, Units(17).Concat(new[]
        {
            Unit(100, "Hatchery"), Unit(101, "Overlord"), Unit(102, "Larva")
        }).ToArray());

        Assert.Null(controller.TryCreateAction(ready));
        Assert.Equal("preserving-queen-mineral-reserve", controller.LastDecision);
    }

    [Fact]
    public void Controller_AllowsDroneWhenBankCoversDroneAndResolvedQueenCost()
    {
        var controller = CreateController();
        var ready = Observation(225, 17, 30, Units(17).Concat(new[]
        {
            Unit(100, "Hatchery"), Unit(101, "Overlord"), Unit(102, "Larva")
        }).ToArray());

        var drone = controller.TryCreateAction(ready);
        Assert.NotNull(drone);
        Assert.Equal(1345, drone!.ActionRaw.UnitCommand.AbilityId);
    }

    [Fact]
    public void Controller_CanYieldOneDroneOrderForExpansionPrepositioning()
    {
        var controller = CreateController();
        var ready = Observation(300, 13, 30, Units(12).Concat(new[]
        {
            Unit(100, "Hatchery"), Unit(101, "Overlord"), Unit(102, "Larva")
        }).ToArray());

        var yielded = controller.TryCreateAction(
            ready, desiredDroneCount: 14, allowDroneProduction: false);

        Assert.Null(yielded);
        Assert.False(controller.HasPendingAction);
        Assert.Equal("yielding-worker-order-for-expansion-preposition", controller.LastDecision);

        var drone = controller.TryCreateAction(ready, desiredDroneCount: 14);
        Assert.NotNull(drone);
        Assert.Equal(1345, drone!.ActionRaw.UnitCommand.AbilityId);
    }

    [Fact]
    public void Controller_MimicWorkerEconomyDoesNotReserveMineralsForQueens()
    {
        var controller = CreateController();
        var waiting = Observation(49, 13, 30, Units(12).Concat(new[]
        {
            Unit(100, "Hatchery"), Unit(101, "Overlord"), Unit(102, "Larva")
        }).ToArray());
        Assert.Null(controller.TryCreateAction(
            waiting, desiredDroneCount: 30, reserveQueenMinerals: false));
        Assert.Equal("awaiting-drone-minerals", controller.LastDecision);

        var ready = Observation(50, 13, 30, Units(12).Concat(new[]
        {
            Unit(100, "Hatchery"), Unit(101, "Overlord"), Unit(102, "Larva")
        }).ToArray());

        var drone = controller.TryCreateAction(
            ready, desiredDroneCount: 30, reserveQueenMinerals: false);

        Assert.NotNull(drone);
        Assert.Equal(1345, drone!.ActionRaw.UnitCommand.AbilityId);
        Assert.Equal("Drone-economy-submitted", controller.LastDecision);
    }

    [Fact]
    public void Controller_UsesLowerQueenCostWhenAuthoritativeGameDataReports150()
    {
        var controller = CreateController(150);
        var ready = Observation(200, 17, 30, Units(17).Concat(new[]
        {
            Unit(100, "Hatchery"), Unit(101, "Overlord"), Unit(102, "Larva")
        }).ToArray());

        var drone = controller.TryCreateAction(ready);
        Assert.NotNull(drone);
        Assert.Equal(1345, drone!.ActionRaw.UnitCommand.AbilityId);
    }

    [Fact]
    public void Controller_ScalesDroneTargetWithCompletedTownHalls()
    {
        var controller = CreateController();
        var ready = Observation(250, 30, 44, Units(18).Concat(new[]
        {
            Unit(100, "Hatchery"), Unit(101, "Hatchery"),
            Unit(102, "Overlord"), Unit(103, "Larva")
        }).ToArray());

        var drone = controller.TryCreateAction(ready);
        Assert.NotNull(drone);
        Assert.Equal(1345, drone!.ActionRaw.UnitCommand.AbilityId);
    }

    [Fact]
    public void Controller_CapsGlobalDroneTargetAtThirtyAcrossMultipleBases()
    {
        var controller = CreateController();
        var atTwentyNine = Observation(300, 29, 200, Units(29).Concat(new[]
        {
            Unit(100, "Hatchery"), Unit(101, "Hatchery"), Unit(102, "Larva")
        }).ToArray());

        var finalDrone = controller.TryCreateAction(atTwentyNine);
        Assert.NotNull(finalDrone);
        Assert.Equal(1345, finalDrone!.ActionRaw.UnitCommand.AbilityId);

        var atThirty = Observation(300, 30, 200, Units(30).Concat(new[]
        {
            Unit(100, "Hatchery"), Unit(101, "Hatchery"), Unit(102, "Larva")
        }).ToArray());
        Assert.Null(CreateController().TryCreateAction(atThirty));
    }

    private static ZergEconomyProductionController CreateController(uint queenMineralCost = 175) =>
        new(
            new Sc2UnitFacts(104, "Drone", 1345, 50, 0, 1, 0),
            new Sc2UnitFacts(106, "Overlord", 1346, 100, 0, 0, 0),
            new Sc2UnitFacts(126, "Queen", 1632, queenMineralCost, 0, 2, 0),
            new Sc2UnitFacts(151, "Larva", 0, 0, 0, 0, 0));

    private static NormalizedObservation Observation(
        uint minerals, uint foodUsed, uint foodCap,
        params UnitObservationFacts[] units) =>
        new(100, 1, units, new HashSet<ulong>())
        {
            Minerals = minerals,
            FoodUsed = foodUsed,
            FoodCap = foodCap
        };

    private static UnitObservationFacts[] Units(int count) =>
        Enumerable.Range(1, count).Select(index => Unit((ulong)index, "Drone")).ToArray();

    private static UnitObservationFacts Unit(ulong tag, string kind) =>
        new(tag, 1, kind, 1, UnitAlliance.Self, UnitVisibility.Visible,
            100, 100, 0, 0, 1, 20, 20, true,
            false, false, false, false, false, 100);
}
