using SC2APIProtocol;
using SingularityBot.Behavior;
using SingularityBot.Observation;
using SingularityBot.Spatial;
using Xunit;

namespace SingularityBot.Tests;

public sealed class ZergQueenTumorControllerTests
{
    [Fact]
    public void Advance_QueriesCreepPlacementMovesCastsConfirmsTumorAndKeepsQueenForward()
    {
        var controller = new ZergQueenTumorController(16, 900);
        var map = Map();
        var opening = Observation(
            Unit(1, "Hatchery", 10, 10),
            Queen(2, 11, 10, 100),
            Queen(3, 12, 10, 75),
            Mineral(100, 14, 20),
            Mineral(101, 16, 20));

        Assert.Empty(controller.Advance(opening, map, injectorQueenTag: 2, mainHatcheryTag: 1));
        Assert.Equal("QueryingCreepFrontierPlacement", controller.State);
        var query = controller.TakeQueryRequest();
        Assert.NotNull(query);
        Assert.NotEmpty(query.Placements);
        Assert.All(query.Placements, placement =>
        {
            Assert.Equal(900, placement.AbilityId);
            Assert.Equal(3ul, placement.PlacingUnitTag);
        });

        var approved = new ResponseQuery();
        approved.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.Success });
        controller.OnQueryResult(approved);

        var moveToFrontier = Assert.Single(controller.Advance(
            opening, map, injectorQueenTag: 2, mainHatcheryTag: 1)).ActionRaw.UnitCommand;
        Assert.Equal(16, moveToFrontier.AbilityId);
        Assert.Equal(3ul, Assert.Single(moveToFrontier.UnitTags));
        Assert.NotNull(controller.FrontierStagingPoint);

        var accepted = new ResponseAction();
        accepted.Result.Add(ActionResult.Success);
        controller.OnActionResult(accepted);

        var staging = controller.FrontierStagingPoint!.Value;
        var atFrontier = Observation(
            Unit(1, "Hatchery", 10, 10),
            Queen(2, 11, 10, 100),
            Queen(3, staging.X, staging.Y, 75),
            Mineral(100, 14, 20),
            Mineral(101, 16, 20));
        var cast = Assert.Single(controller.Advance(
            atFrontier, map, injectorQueenTag: 2, mainHatcheryTag: 1)).ActionRaw.UnitCommand;
        Assert.Equal(900, cast.AbilityId);
        Assert.Equal(3ul, Assert.Single(cast.UnitTags));
        Assert.Equal(controller.TumorTarget!.Value.X, cast.TargetWorldSpacePos.X);
        Assert.Equal(controller.TumorTarget!.Value.Y, cast.TargetWorldSpacePos.Y);

        controller.OnActionResult(accepted);
        var target = controller.TumorTarget!.Value;
        var tumorObserved = Observation(
            Unit(1, "Hatchery", 10, 10),
            Queen(2, 11, 10, 100),
            Queen(3, staging.X, staging.Y, 50),
            Unit(4, "CreepTumor", target.X, target.Y),
            Mineral(100, 14, 20),
            Mineral(101, 16, 20));
        Assert.Empty(controller.Advance(tumorObserved, map, injectorQueenTag: 2, mainHatcheryTag: 1));
        Assert.Equal("WaitingForNonInjectorQueenWithEnergy", controller.State);
        Assert.Null(controller.AssignedQueenTag);
    }

    [Fact]
    public void Advance_ReconcilesMoveAndCastFromObservationWithoutActionCallbacks()
    {
        var controller = new ZergQueenTumorController(16, 900);
        var map = Map();
        var opening = Observation(
            Unit(1, "Hatchery", 10, 10),
            Queen(2, 12, 10, 75));

        Assert.Empty(controller.Advance(opening, map, injectorQueenTag: null, mainHatcheryTag: 1));
        var query = controller.TakeQueryRequest();
        var approved = new ResponseQuery();
        approved.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.Success });
        controller.OnQueryResult(approved);

        Assert.Single(controller.Advance(opening, map, null, 1));
        var staging = controller.FrontierStagingPoint!.Value;
        var moving = Observation(
            Unit(1, "Hatchery", 10, 10),
            Queen(2, 12, 10, 75) with
            {
                HasOrders = true,
                Orders = new[] { new UnitOrderObservationFacts(16, null, staging.X, staging.Y) }
            });
        Assert.Empty(controller.Advance(moving, map, null, 1));
        Assert.False(controller.HasPendingAction);

        var atFrontier = Observation(
            Unit(1, "Hatchery", 10, 10),
            Queen(2, staging.X, staging.Y, 75));
        Assert.Equal(900, Assert.Single(controller.Advance(atFrontier, map, null, 1)).ActionRaw.UnitCommand.AbilityId);
        Assert.True(controller.HasPendingAction);

        var energySpent = Observation(
            Unit(1, "Hatchery", 10, 10),
            Queen(2, staging.X, staging.Y, 50));
        Assert.Empty(controller.Advance(energySpent, map, null, 1));
        Assert.False(controller.HasPendingAction);

        var target = controller.TumorTarget!.Value;
        var tumorObserved = Observation(
            Unit(1, "Hatchery", 10, 10),
            Queen(2, staging.X, staging.Y, 50),
            Unit(3, "CreepTumor", target.X, target.Y));
        Assert.Empty(controller.Advance(tumorObserved, map, null, 1));
        Assert.Null(controller.AssignedQueenTag);
    }

    [Fact]
    public void Advance_NeverSelectsTheStationaryInjectQueen()
    {
        var controller = new ZergQueenTumorController(16, 900);
        var opening = Observation(
            Unit(1, "Hatchery", 10, 10),
            Queen(2, 11, 10, 100),
            Mineral(100, 14, 20));

        Assert.Empty(controller.Advance(opening, Map(), injectorQueenTag: 2, mainHatcheryTag: 1));
        Assert.Equal("WaitingForNonInjectorQueenWithEnergy", controller.State);
        Assert.Null(controller.TakeQueryRequest());
    }

    [Fact]
    public void Advance_ReservesTheNearestQueenAtEveryTownHallForInject()
    {
        var controller = new ZergQueenTumorController(16, 900);
        var opening = Observation(
            Unit(1, "Hatchery", 10, 10),
            Unit(4, "Hatchery", 50, 50),
            Unit(6, "Hatchery", 80, 80),
            Queen(2, 11, 10, 100),
            Queen(3, 49, 50, 100),
            Queen(7, 79, 80, 100),
            Queen(5, 30, 30, 75),
            Mineral(100, 14, 20));

        Assert.Empty(controller.Advance(opening, Map(), injectorQueenTag: 2, mainHatcheryTag: 1));
        var query = controller.TakeQueryRequest();
        Assert.NotNull(query);
        Assert.All(query.Placements, placement => Assert.Equal(5ul, placement.PlacingUnitTag));
    }

    [Fact]
    public void Advance_MovesIdleQueenToTheFrontierBeforeSheHasTumorEnergy()
    {
        var controller = new ZergQueenTumorController(16, 900);
        var map = Map();
        var opening = Observation(
            Unit(1, "Hatchery", 10, 10),
            Queen(2, 11, 10, 0),
            Mineral(100, 14, 20));

        Assert.Empty(controller.Advance(opening, map, injectorQueenTag: null, mainHatcheryTag: 1));
        var query = controller.TakeQueryRequest();
        Assert.NotNull(query);
        var approved = new ResponseQuery();
        approved.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.Success });
        controller.OnQueryResult(approved);

        var move = Assert.Single(controller.Advance(opening, map, null, 1)).ActionRaw.UnitCommand;
        Assert.Equal(16, move.AbilityId);
        Assert.Equal(2ul, Assert.Single(move.UnitTags));

        var staging = controller.FrontierStagingPoint!.Value;
        var accepted = new ResponseAction();
        accepted.Result.Add(ActionResult.Success);
        controller.OnActionResult(accepted);
        var atFrontier = Observation(
            Unit(1, "Hatchery", 10, 10),
            Queen(2, staging.X, staging.Y, 0),
            Mineral(100, 14, 20));

        Assert.Empty(controller.Advance(atFrontier, map, null, 1));
        Assert.Equal("FrontierQueenAwaitingTumorEnergy", controller.State);
    }

    [Fact]
    public void OnQueryResult_DoesNotCastWhenEveryCreepPlacementIsRejected()
    {
        var controller = new ZergQueenTumorController(16, 900);
        var opening = Observation(
            Unit(1, "Hatchery", 10, 10),
            Queen(2, 11, 10, 75),
            Mineral(100, 14, 20));

        Assert.Empty(controller.Advance(opening, Map(), injectorQueenTag: null, mainHatcheryTag: 1));
        var query = controller.TakeQueryRequest();
        Assert.NotNull(query);
        var rejected = new ResponseQuery();
        foreach (var _ in query.Placements)
            rejected.Placements.Add(new ResponseQueryBuildingPlacement
            {
                Result = ActionResult.CantBuildLocationInvalid
            });

        controller.OnQueryResult(rejected);

        Assert.Equal("NoLegalCreepFrontierPlacement", controller.State);
        Assert.Null(controller.TumorTarget);
        Assert.Empty(controller.Advance(opening, Map(), injectorQueenTag: null, mainHatcheryTag: 1));
    }

    [Fact]
    public void Advance_KeepsTumorQueenForwardWithoutNeedingMineralLineEvidence()
    {
        var controller = new ZergQueenTumorController(16, 900);
        var map = Map();
        var opening = Observation(Unit(1, "Hatchery", 10, 10), Queen(2, 12, 10, 75));

        Assert.Empty(controller.Advance(opening, map, injectorQueenTag: null, mainHatcheryTag: 1));
        var query = controller.TakeQueryRequest();
        var approved = new ResponseQuery();
        approved.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.Success });
        controller.OnQueryResult(approved);
        Assert.Single(controller.Advance(opening, map, null, 1));
        var staging = controller.FrontierStagingPoint!.Value;
        var accepted = new ResponseAction();
        accepted.Result.Add(ActionResult.Success);
        controller.OnActionResult(accepted);
        var atFrontier = Observation(
            Unit(1, "Hatchery", 10, 10),
            Queen(2, staging.X, staging.Y, 75));
        Assert.Equal(900, Assert.Single(controller.Advance(atFrontier, map, null, 1)).ActionRaw.UnitCommand.AbilityId);
        controller.OnActionResult(accepted);

        var target = controller.TumorTarget!.Value;
        var observedWithoutMinerals = Observation(
            Unit(1, "Hatchery", 10, 10),
            Queen(2, staging.X, staging.Y, 50),
            Unit(3, "CreepTumor", target.X, target.Y));
        Assert.Empty(controller.Advance(observedWithoutMinerals, map, null, 1));
        Assert.Equal("WaitingForNonInjectorQueenWithEnergy", controller.State);
        Assert.Null(controller.AssignedQueenTag);
    }

    [Fact]
    public void Advance_UsesNearestTownHallForForwardTumorChainAndKeepsQueenThere()
    {
        var controller = new ZergQueenTumorController(16, 900);
        var map = Map();
        var opening = Observation(
            Unit(1, "Hatchery", 10, 10),
            Unit(5, "Hatchery", 40, 40),
            Queen(2, 12, 10, 100),
            Queen(3, 42, 40, 75),
            Queen(4, 40, 40, 100),
            Mineral(100, 14, 20),
            Mineral(101, 16, 20),
            Mineral(102, 44, 50),
            Mineral(103, 46, 50));

        Assert.Empty(controller.Advance(opening, map, injectorQueenTag: 2, mainHatcheryTag: 1));
        var query = controller.TakeQueryRequest();
        Assert.NotNull(query);
        var approved = new ResponseQuery();
        approved.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.Success });
        controller.OnQueryResult(approved);

        var staging = controller.FrontierStagingPoint!.Value;
        Assert.True(staging.DistanceSquaredTo(new MapPoint(40, 40)) < 225f);
        var accepted = new ResponseAction();
        accepted.Result.Add(ActionResult.Success);
        Assert.Single(controller.Advance(opening, map, 2, 1));
        controller.OnActionResult(accepted);

        var atFrontier = Observation(
            Unit(1, "Hatchery", 10, 10),
            Unit(5, "Hatchery", 40, 40),
            Queen(2, 12, 10, 100),
            Queen(3, staging.X, staging.Y, 75),
            Queen(4, 40, 40, 100),
            Mineral(100, 14, 20),
            Mineral(101, 16, 20),
            Mineral(102, 44, 50),
            Mineral(103, 46, 50));
        Assert.Single(controller.Advance(atFrontier, map, 2, 1));
        controller.OnActionResult(accepted);

        var target = controller.TumorTarget!.Value;
        var withTumor = Observation(
            Unit(1, "Hatchery", 10, 10),
            Unit(5, "Hatchery", 40, 40),
            Queen(2, 12, 10, 100),
            Queen(3, staging.X, staging.Y, 50),
            Queen(4, 40, 40, 100),
            Unit(6, "CreepTumor", target.X, target.Y),
            Mineral(100, 14, 20),
            Mineral(101, 16, 20),
            Mineral(102, 44, 50),
            Mineral(103, 46, 50));
        Assert.Empty(controller.Advance(withTumor, map, 2, 1));
        Assert.Equal("WaitingForNonInjectorQueenWithEnergy", controller.State);
        Assert.Null(controller.AssignedQueenTag);

        var afterCooldown = ObservationAt(324,
            Unit(1, "Hatchery", 10, 10),
            Queen(3, staging.X, staging.Y, 50),
            Unit(4, "CreepTumor", target.X, target.Y),
            Mineral(100, 14, 20),
            Mineral(101, 16, 20));
        Assert.Empty(controller.Advance(afterCooldown, map, injectorQueenTag: null, mainHatcheryTag: 1));
        Assert.Equal("QueryingCreepFrontierPlacement", controller.State);
        Assert.NotNull(controller.TakeQueryRequest());
    }

    private static SpatialMap Map() =>
        new(new MapBounds(0, 0, 100, 100), new MapPoint(10, 10), new MapPoint(90, 90));

    private static NormalizedObservation Observation(params UnitObservationFacts[] units) =>
        ObservationAt(100, units);

    private static NormalizedObservation ObservationAt(uint gameLoop, params UnitObservationFacts[] units) =>
        new(gameLoop, 1, units, new HashSet<ulong>());

    private static UnitObservationFacts Queen(ulong tag, float x, float y, float energy) =>
        Unit(tag, "Queen", x, y) with { Energy = energy };

    private static UnitObservationFacts Mineral(ulong tag, float x, float y) =>
        Unit(tag, "MineralField750", x, y, UnitAlliance.Neutral);

    private static UnitObservationFacts Unit(
        ulong tag,
        string kind,
        float x,
        float y,
        UnitAlliance alliance = UnitAlliance.Self) =>
        new(tag, 1, kind, 1, alliance, UnitVisibility.Visible,
            175, 175, 0, 0, 1, x, y, true,
            false, false, false, false, false, 100);
}
