using SC2APIProtocol;
using SingularityBot.Behavior;
using SingularityBot.Observation;
using SingularityBot.Spatial;
using Xunit;

namespace SingularityBot.Tests;

public sealed class ZergHatcheryExpansionControllerTests
{
    [Fact]
    public void Advance_QueriesNaturalPlacementBuildsWithDroneAndWaitsForObservedCompletion()
    {
        var controller = CreateController();
        var opening = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Mineral(100, 34, 19), Mineral(101, 35, 19),
            Mineral(102, 36, 19), Mineral(103, 37, 19),
            Unit(7, "Drone", 12, 12, 40, 40));

        Assert.Empty(controller.Advance(opening, Map()));
        Assert.True(controller.HasPendingPlacementQuery);
        Assert.True(controller.HasPlacementQueryRequest);
        var query = controller.TakeQueryRequest();
        Assert.NotNull(query);
        Assert.True(controller.HasPendingPlacementQuery);
        Assert.False(controller.HasPlacementQueryRequest);
        Assert.Equal(33, query.Placements.Count);
        Assert.All(query.Placements, placement =>
        {
            Assert.Equal(1152, placement.AbilityId);
            Assert.Equal(7ul, placement.PlacingUnitTag);
        });

        var approved = new ResponseQuery();
        approved.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.Success });
        for (var index = 1; index < query.Placements.Count; index++)
            approved.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.CantBuildLocationInvalid });
        controller.OnQueryResult(approved);
        Assert.True(controller.HasReservedBuilder);

        var move = Assert.Single(controller.Advance(opening, Map()));
        Assert.Equal(16, move.ActionRaw.UnitCommand.AbilityId);
        Assert.Equal(7ul, Assert.Single(move.ActionRaw.UnitCommand.UnitTags));
        Assert.Equal(controller.ExpansionSite!.Value.X, move.ActionRaw.UnitCommand.TargetWorldSpacePos.X);
        Assert.Equal(controller.ExpansionSite!.Value.Y, move.ActionRaw.UnitCommand.TargetWorldSpacePos.Y);

        var accepted = new ResponseAction();
        accepted.Result.Add(ActionResult.Success);
        controller.OnActionResult(accepted);

        var stillMoving = Unit(7, "Drone", controller.ExpansionSite!.Value.X,
            controller.ExpansionSite!.Value.Y, 40, 40) with
        {
            HasOrders = true,
            Orders = new[] { new UnitOrderObservationFacts(16, null,
                controller.ExpansionSite!.Value.X, controller.ExpansionSite!.Value.Y) }
        };
        Assert.Empty(controller.Advance(Observation(stillMoving), Map()));
        Assert.Equal("PrepositioningExpansionDrone", controller.State);

        var atSiteBefore350 = ObservationAt(349,
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Unit(7, "Drone", controller.ExpansionSite!.Value.X,
                controller.ExpansionSite!.Value.Y, 40, 40));
        Assert.Empty(controller.Advance(atSiteBefore350, Map()));
        Assert.Equal("ExpansionDroneAtSiteAwaiting350", controller.State);
        Assert.False(controller.IsStarted);

        var atSiteAt350 = ObservationAt(350,
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Unit(7, "Drone", controller.ExpansionSite!.Value.X,
                controller.ExpansionSite!.Value.Y, 40, 40));
        var build = Assert.Single(controller.Advance(atSiteAt350, Map()));
        Assert.Equal(1152, build.ActionRaw.UnitCommand.AbilityId);
        Assert.Equal(7ul, Assert.Single(build.ActionRaw.UnitCommand.UnitTags));
        Assert.Equal(controller.ExpansionSite!.Value.X, build.ActionRaw.UnitCommand.TargetWorldSpacePos.X);
        Assert.Equal(controller.ExpansionSite!.Value.Y, build.ActionRaw.UnitCommand.TargetWorldSpacePos.Y);

        controller.OnActionResult(accepted);
        Assert.True(controller.IsStarted);
        Assert.False(controller.IsComplete);
        Assert.False(controller.HasReservedBuilder);

        var constructing = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Unit(7, "Hatchery", controller.ExpansionSite!.Value.X,
                controller.ExpansionSite!.Value.Y, 300, 1500, buildProgress: 0.2f));
        Assert.Empty(controller.Advance(constructing, Map()));
        Assert.True(controller.IsStarted);
        Assert.False(controller.IsComplete);

        var completed = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Unit(7, "Hatchery", controller.ExpansionSite!.Value.X,
                controller.ExpansionSite!.Value.Y, 1500, 1500, buildProgress: 1f));
        Assert.Empty(controller.Advance(completed, Map()));
        Assert.True(controller.IsComplete);
        Assert.Equal("HatcheryCompleted", controller.State);
    }


    [Fact]
    public void OnActionResult_WhenMoveResultIsMissing_KeepsBuilderReservedAndWaits()
    {
        var controller = CreateController();
        var opening = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Mineral(100, 34, 19), Mineral(101, 35, 19),
            Mineral(102, 36, 19), Mineral(103, 37, 19),
            Unit(7, "Drone", 12, 12, 40, 40));

        Assert.Empty(controller.Advance(opening, Map()));
        var query = Assert.IsType<RequestQuery>(controller.TakeQueryRequest());
        var approved = new ResponseQuery();
        approved.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.Success });
        foreach (var _ in query.Placements.Skip(1))
            approved.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.CantBuildLocationInvalid });
        controller.OnQueryResult(approved);

        Assert.Single(controller.Advance(opening, Map()));
        controller.OnActionResult(null);

        Assert.True(controller.HasReservedBuilder);
        Assert.Equal(7ul, controller.BuilderTag!.Value);
        Assert.Equal("ExpansionDroneMoveSubmitted", controller.State);
        Assert.Empty(controller.Advance(opening, Map()));
        Assert.Equal("PrepositioningExpansionDrone", controller.State);
    }

    [Fact]
    public void Advance_WhenMoveResultNeverArrives_RetainsReservationThenRetriesAfterObservationTimeout()
    {
        var controller = CreateController();
        var opening = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Mineral(100, 34, 19), Mineral(101, 35, 19),
            Mineral(102, 36, 19), Mineral(103, 37, 19),
            Unit(7, "Drone", 12, 12, 40, 40));

        Assert.Empty(controller.Advance(opening, Map()));
        var query = Assert.IsType<RequestQuery>(controller.TakeQueryRequest());
        var approved = new ResponseQuery();
        approved.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.Success });
        foreach (var _ in query.Placements.Skip(1))
            approved.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.CantBuildLocationInvalid });
        controller.OnQueryResult(approved);
        Assert.Single(controller.Advance(opening, Map()));
        controller.OnActionResult(null);

        var timedOut = new NormalizedObservation(
            324, 1, opening.Units, new HashSet<ulong>())
        {
            Minerals = 600,
            Vespene = 0
        };
        Assert.Empty(controller.Advance(timedOut, Map()));
        Assert.True(controller.HasReservedBuilder);
        Assert.Equal(7ul, controller.BuilderTag!.Value);
        Assert.Equal("ExpansionDroneMoveUnresolvedRetryDeferred", controller.State);

        var retry = new NormalizedObservation(
            356, 1, opening.Units, new HashSet<ulong>())
        {
            Minerals = 600,
            Vespene = 0
        };
        Assert.Single(controller.Advance(retry, Map()));
        Assert.Equal("ExpansionDroneMoveSubmitted", controller.State);
        Assert.True(controller.HasReservedBuilder);
        Assert.Equal(7ul, controller.BuilderTag!.Value);
    }

    [Fact]
    public void OnQueryResult_WhenPlacementSweepIsRejected_ReleasesBuilderAndDefersRetry()
    {
        var controller = CreateController();
        var opening = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Mineral(100, 34, 19), Mineral(101, 35, 19),
            Mineral(102, 36, 19), Mineral(103, 37, 19),
            Unit(7, "Drone", 12, 12, 40, 40));

        Assert.Empty(controller.Advance(opening, Map()));
        Assert.Equal(7ul, controller.BuilderTag!.Value);
        Assert.True(controller.HasReservedBuilder);
        Assert.NotNull(controller.TakeQueryRequest());

        var rejected = new ResponseQuery();
        controller.OnQueryResult(rejected);

        Assert.False(controller.HasPendingPlacementQuery);
        Assert.False(controller.HasReservedBuilder);
        Assert.Null(controller.BuilderTag);
        Assert.Null(controller.ExpansionSite);
        Assert.Equal("HatcheryPlacementRejected", controller.State);
        Assert.Empty(controller.Advance(opening, Map()));
        Assert.Equal("WaitingForPlacementRetry", controller.State);
    }

    [Fact]
    public void Advance_SkipsDroneAlreadyClaimedBySameFrameWorkerCommands()
    {
        var controller = CreateController();
        var opening = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Mineral(100, 34, 19), Mineral(101, 35, 19),
            Mineral(102, 36, 19), Mineral(103, 37, 19),
            Unit(7, "Drone", 12, 12, 40, 40),
            Unit(8, "Drone", 13, 12, 40, 40));

        Assert.Empty(controller.Advance(opening, Map(), new HashSet<ulong> { 7 }));
        var query = Assert.IsType<RequestQuery>(controller.TakeQueryRequest());
        Assert.All(query.Placements, placement => Assert.Equal(8ul, placement.PlacingUnitTag));
        Assert.Equal(8ul, controller.BuilderTag!.Value);
    }

    [Fact]
    public void Advance_QueriesNaturalWhenEnemyStartIsUnresolved()
    {
        var controller = CreateController();
        var opening = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Mineral(100, 34, 19), Mineral(101, 35, 19),
            Mineral(102, 36, 19), Mineral(103, 37, 19),
            Unit(7, "Drone", 12, 12, 40, 40));
        var unresolvedMap = new SpatialMap(
            new MapBounds(0, 0, 100, 100),
            new MapSpawnState(new MapPoint(10, 10),
                new[] { new StartLocationCandidate("start-b", new MapPoint(90, 90)) }));

        Assert.Empty(controller.Advance(opening, unresolvedMap));
        Assert.NotNull(controller.TakeQueryRequest());
        Assert.Equal("QueryingFirstExpansionPlacement", controller.State);
    }

    [Fact]
    public void Advance_DoesNotSubmitBuildUntilSc2ApprovesPlacement()
    {
        var controller = CreateController();
        var opening = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Mineral(100, 34, 19), Mineral(101, 35, 19),
            Mineral(102, 36, 19), Mineral(103, 37, 19),
            Unit(7, "Drone", 12, 12, 40, 40));

        Assert.Empty(controller.Advance(opening, Map()));
        var query = controller.TakeQueryRequest();
        var rejected = new ResponseQuery();
        foreach (var _ in query.Placements)
            rejected.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.CantBuildLocationInvalid });
        controller.OnQueryResult(rejected);

        Assert.Empty(controller.Advance(opening, Map()));
        Assert.False(controller.IsStarted);
        Assert.Null(controller.ExpansionSite);
        Assert.Equal("WaitingForPlacementRetry", controller.State);

        var retryObservation = new NormalizedObservation(
            132, 1, opening.Units, new HashSet<ulong>())
        {
            Minerals = 600,
            Vespene = 0
        };
        Assert.Empty(controller.Advance(retryObservation, Map()));
        Assert.Equal("QueryingFirstExpansionPlacement", controller.State);
        Assert.NotNull(controller.TakeQueryRequest());
    }

    private static ZergHatcheryExpansionController CreateController() =>
        new(
            new Sc2UnitFacts(104, "Drone", 0, 50, 0, 1, 0),
            new Sc2UnitFacts(86, "Hatchery", 1152, 300, 0, 0, 0),
            new Sc2AbilityFacts(1152, "Build_Hatchery", 0, "BuildHatchery",
                "Build Hatchery", 0, true, default, true, false, 2.5f, 0),
            16,
            new HashSet<uint> { 777 });

    private static SpatialMap Map() =>
        new(new MapBounds(0, 0, 100, 100), new MapPoint(10, 10), new MapPoint(90, 90));

    private static NormalizedObservation Observation(params UnitObservationFacts[] units) =>
        ObservationAt(600, units);

    private static NormalizedObservation ObservationAt(uint minerals, params UnitObservationFacts[] units) =>
        new(100, 1, units, new HashSet<ulong>()) { Minerals = minerals, Vespene = 0 };

    private static UnitObservationFacts Mineral(ulong tag, float x, float y) =>
        Unit(tag, "MineralField750", x, y, 0, 0, UnitAlliance.Neutral);

    private static UnitObservationFacts Unit(
        ulong tag, string kind, float x, float y, float health, float healthMax,
        UnitAlliance alliance = UnitAlliance.Self, float buildProgress = 1f) =>
        new(tag, 1, kind, 1, alliance, UnitVisibility.Visible,
            health, healthMax, 0, 0, buildProgress, x, y, true,
            false, false, false, false, false, 100);
}
