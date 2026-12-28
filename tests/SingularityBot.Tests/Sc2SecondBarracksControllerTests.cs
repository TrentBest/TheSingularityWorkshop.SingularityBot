using SC2APIProtocol;
using SingularityBot.Behavior;
using SingularityBot.Observation;
using SingularityBot.Spatial;
using Xunit;

namespace SingularityBot.Tests;

public sealed class Sc2SecondBarracksControllerTests
{
    [Fact]
    public void BuildsSecondBarracksAndReleasesBuilderForContinuedScaling()
    {
        using var controller = new Sc2SecondBarracksController();
        var assignments = new WorkerResourceAssignmentPlanner();
        assignments.Reserve(10);
        var map = new SpatialMap(new MapBounds(0, 0, 64, 64),
            new MapPoint(10, 10), new MapPoint(54, 54));
        var data = GameData();
        var crew = new HashSet<ulong> { 10, 11 };

        Assert.Null(Act(controller,Snapshot(150,
            Fact(10, "SCV", 10, 10), Fact(11, "SCV", 11, 10),
            Fact(1, "CommandCenter", 10, 10), Fact(200, "Barracks", 15, 15)),
            map, data, assignments, crew));
        Assert.Equal(11UL, controller.BuilderTag);
        Assert.True(assignments.IsReserved(11));
        Assert.True(assignments.IsReserved(10));

        var query = controller.TakePlacementQuery(data);
        Assert.NotNull(query);
        var result = new ResponseQuery();
        result.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.Success });
        controller.OnPlacementQueryResult(result);
        var site = new MapPoint(query.Placements[0].TargetPos.X, query.Placements[0].TargetPos.Y);

        var move = Act(controller,Snapshot(150,
            Fact(10, "SCV", 10, 10), Fact(11, "SCV", 11, 10),
            Fact(1, "CommandCenter", 10, 10), Fact(200, "Barracks", 15, 15)),
            map, data, assignments, crew);
        Assert.NotNull(move);
        Assert.Equal(16, move.ActionRaw.UnitCommand.AbilityId);
        Assert.Equal(11UL, move.ActionRaw.UnitCommand.UnitTags[0]);
        controller.OnActionResult(ActionResult.Success);

        Assert.Null(Act(controller,Snapshot(149,
            Fact(10, "SCV", 10, 10), Fact(11, "SCV", site.X, site.Y),
            Fact(1, "CommandCenter", 10, 10), Fact(200, "Barracks", 15, 15)),
            map, data, assignments, crew));

        var build = Act(controller,Snapshot(150,
            Fact(10, "SCV", 10, 10), Fact(11, "SCV", site.X, site.Y),
            Fact(1, "CommandCenter", 10, 10), Fact(200, "Barracks", 15, 15)),
            map, data, assignments, crew);
        Assert.NotNull(build);
        Assert.Equal(321, build.ActionRaw.UnitCommand.AbilityId);
        Assert.Equal(11UL, build.ActionRaw.UnitCommand.UnitTags[0]);
        controller.OnActionResult(ActionResult.Success);

        Assert.Null(Act(controller,Snapshot(0,
            Fact(10, "SCV", 10, 10), Fact(11, "SCV", site.X, site.Y),
            Fact(1, "CommandCenter", 10, 10), Fact(200, "Barracks", 15, 15),
            Fact(201, "Barracks", site.X, site.Y, 0.5f)),
            map, data, assignments, crew));
        Assert.False(controller.IsComplete);

        Assert.Null(Act(controller,Snapshot(0,
            Fact(10, "SCV", 10, 10), Fact(11, "SCV", site.X, site.Y),
            Fact(1, "CommandCenter", 10, 10), Fact(200, "Barracks", 15, 15),
            Fact(201, "Barracks", site.X, site.Y)),
            map, data, assignments, crew));
        Assert.False(controller.IsComplete);
        Assert.False(assignments.IsReserved(11));
        Assert.True(assignments.IsReserved(10));
    }

    [Fact]
    public void StartsSecondBarracksWhileTheFirstBarracksIsStillBuilding()
    {
        using var controller = new Sc2SecondBarracksController();
        var assignments = new WorkerResourceAssignmentPlanner();
        var map = new SpatialMap(new MapBounds(0, 0, 64, 64),
            new MapPoint(10, 10), new MapPoint(54, 54));
        var crew = new HashSet<ulong> { 10, 11 };

        Assert.Null(Act(controller,Snapshot(150,
            Fact(10, "SCV", 10, 10), Fact(11, "SCV", 11, 10),
            Fact(1, "CommandCenter", 10, 10),
            Fact(200, "Barracks", 15, 15, 0.4f)),
            map, GameData(), assignments, crew));

        Assert.Equal(2, controller.TargetBarracksCount);
        Assert.Equal(11UL, controller.BuilderTag);
        Assert.True(assignments.IsReserved(11));
        Assert.NotNull(controller.TakePlacementQuery(GameData()));
    }

    [Fact]
    public void StartsSecondDepotWhileBarracksTwoIsStillBuilding()
    {
        using var controller = new Sc2SecondBarracksController();
        var assignments = new WorkerResourceAssignmentPlanner();
        assignments.Reserve(10);
        var map = new SpatialMap(new MapBounds(0, 0, 64, 64),
            new MapPoint(10, 10), new MapPoint(54, 54));
        var data = GameData();
        var crew = new HashSet<ulong> { 10, 11 };

        Assert.Null(Act(controller,Snapshot(150,
            Fact(10, "SCV", 10, 10), Fact(11, "SCV", 11, 10),
            Fact(1, "CommandCenter", 10, 10), Fact(200, "Barracks", 15, 15)),
            map, data, assignments, crew));
        Assert.Equal(11UL, controller.BuilderTag);
        Assert.True(assignments.IsReserved(11));

        // SC2 now reports Barracks two as an in-progress structure. The
        // second builder remains assigned to it while the follow-up Depot
        // is authorized for the first-Barracks builder.
        Assert.Null(Act(controller,Snapshot(250,
            Fact(10, "SCV", 10, 10), Fact(11, "SCV", 18, 18),
            Fact(12, "SCV", 12, 10),
            Fact(1, "CommandCenter", 10, 10),
            Fact(200, "Barracks", 15, 15),
            Fact(201, "Barracks", 20, 20, 0.35f)),
            map, data, assignments, crew));
        Assert.True(controller.RequiresSupplyDepot);
        Assert.Equal(11UL, controller.BuilderTag);
        Assert.True(assignments.IsReserved(11));

        controller.NotifySupplyDepotCompleted(12);
        Assert.False(controller.RequiresSupplyDepot);

        // Barracks two is still progressing, so the Depot can finish independently.
        Assert.Null(Act(controller,Snapshot(0,
            Fact(10, "SCV", 10, 10), Fact(11, "SCV", 18, 18),
            Fact(12, "SCV", 12, 10),
            Fact(1, "CommandCenter", 10, 10),
            Fact(200, "Barracks", 15, 15),
            Fact(201, "Barracks", 20, 20, 0.65f)),
            map, data, assignments, crew));
        Assert.False(controller.RequiresSupplyDepot);
        Assert.Equal(11UL, controller.BuilderTag);

        // Once Barracks two finishes, its builder returns to the worker pool. The
        // next Barracks builder is selected from the now-available workers.
        Assert.Null(Act(controller,Snapshot(0,
            Fact(10, "SCV", 10, 10), Fact(11, "SCV", 18, 18),
            Fact(12, "SCV", 12, 10),
            Fact(1, "CommandCenter", 10, 10),
            Fact(200, "Barracks", 15, 15), Fact(201, "Barracks", 20, 20)),
            map, data, assignments, crew));
        Assert.False(assignments.IsReserved(11));
        Assert.Null(controller.BuilderTag);

        Assert.Null(Act(controller,Snapshot(150,
            Fact(10, "SCV", 10, 10), Fact(11, "SCV", 18, 18),
            Fact(12, "SCV", 12, 10),
            Fact(1, "CommandCenter", 10, 10),
            Fact(200, "Barracks", 15, 15), Fact(201, "Barracks", 20, 20)),
            map, data, assignments, crew));
        // Barracks three does not wait for a 400-mineral expansion Command Center.
        Assert.Equal(11UL, controller.BuilderTag);
        Assert.Null(Act(controller,Snapshot(150,
            Fact(10, "SCV", 10, 10), Fact(11, "SCV", 18, 18),
            Fact(12, "SCV", 12, 10),
            Fact(1, "CommandCenter", 10, 10),
            Fact(200, "Barracks", 15, 15), Fact(201, "Barracks", 20, 20)),
            map, data, assignments, crew));
        Assert.Equal(11UL, controller.BuilderTag);
        Assert.True(assignments.IsReserved(11));
    }

    [Fact]
    public void HoldsThirdBarracksUntilBothFollowupDepotsAreObservedCompleteAndFinishesAtFour()
    {
        using var controller = new Sc2SecondBarracksController();
        var assignments = new WorkerResourceAssignmentPlanner();
        var map = new SpatialMap(new MapBounds(0, 0, 64, 64),
            new MapPoint(10, 10), new MapPoint(54, 54));
        var data = GameData();
        var crew = new HashSet<ulong> { 11, 12 };

        // Barracks two is under construction, so the follow-up Depot becomes
        // an independent pending job.
        Assert.Null(Act(controller,Snapshot(300,
            Fact(11, "SCV", 10, 10), Fact(12, "SCV", 11, 10),
            Fact(1, "CommandCenter", 10, 10),
            Fact(200, "Barracks", 15, 15), Fact(201, "Barracks", 20, 20, 0.5f)),
            map, data, assignments, crew));
        Assert.True(controller.RequiresSupplyDepot);

        // Barracks two completes. Barracks three becomes the next target, but
        // the follow-up Depot is deliberately still pending.
        Assert.Null(Act(controller,Snapshot(300,
            Fact(11, "SCV", 10, 10), Fact(12, "SCV", 11, 10),
            Fact(1, "CommandCenter", 10, 10),
            Fact(200, "Barracks", 15, 15), Fact(201, "Barracks", 20, 20)),
            map, data, assignments, crew));
        Assert.True(controller.RequiresSupplyDepot);

        // Do not reserve another worker or begin Barracks three while either
        // follow-up Depot is still pending.
        Assert.Null(Act(controller,Snapshot(300,
            Fact(11, "SCV", 10, 10), Fact(12, "SCV", 11, 10),
            Fact(1, "CommandCenter", 10, 10),
            Fact(200, "Barracks", 15, 15), Fact(201, "Barracks", 20, 20)),
            map, data, assignments, crew));
        Assert.True(controller.RequiresSupplyDepot);
        Assert.Null(controller.BuilderTag);
        Assert.False(assignments.IsReserved(12));

        // The orchestration layer calls this only after Depot two AND Depot
        // three have both been observed complete.
        controller.NotifySupplyDepotCompleted(12);
        Assert.False(controller.RequiresSupplyDepot);
        Assert.Null(Act(controller,Snapshot(300,
            Fact(11, "SCV", 10, 10), Fact(12, "SCV", 11, 10),
            Fact(1, "CommandCenter", 10, 10),
            Fact(200, "Barracks", 15, 15), Fact(201, "Barracks", 20, 20)),
            map, data, assignments, crew));
        Assert.Equal(12UL, controller.BuilderTag);
        Assert.True(assignments.IsReserved(12));

        var query = controller.TakePlacementQuery(data);
        Assert.NotNull(query);
        var placementResult = new ResponseQuery();
        placementResult.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.Success });
        controller.OnPlacementQueryResult(placementResult);
        var site = new MapPoint(query.Placements[0].TargetPos.X, query.Placements[0].TargetPos.Y);

        var build = Act(controller,Snapshot(150,
            Fact(11, "SCV", 10, 10), Fact(12, "SCV", site.X, site.Y),
            Fact(1, "CommandCenter", 10, 10),
            Fact(200, "Barracks", 15, 15), Fact(201, "Barracks", 20, 20)),
            map, data, assignments, crew);

        Assert.NotNull(build);
        Assert.Equal(321, build.ActionRaw.UnitCommand.AbilityId);
        Assert.Equal(12UL, build.ActionRaw.UnitCommand.UnitTags[0]);
        Assert.False(controller.RequiresSupplyDepot);
        controller.OnActionResult(ActionResult.Success);

        // Barracks three is observed under construction and then complete.
        Assert.Null(Act(controller,Snapshot(0,
            Fact(11, "SCV", site.X, site.Y), Fact(12, "SCV", site.X, site.Y),
            Fact(1, "CommandCenter", 10, 10),
            Fact(200, "Barracks", 15, 15), Fact(201, "Barracks", 20, 20),
            Fact(202, "Barracks", site.X, site.Y, 0.5f)),
            map, data, assignments, crew));
        Assert.Equal("BuildingObserved", controller.State);
        Assert.Null(Act(controller,Snapshot(0,
            Fact(11, "SCV", site.X, site.Y), Fact(12, "SCV", site.X, site.Y),
            Fact(1, "CommandCenter", 10, 10),
            Fact(200, "Barracks", 15, 15), Fact(201, "Barracks", 20, 20),
            Fact(202, "Barracks", site.X, site.Y)),
            map, data, assignments, crew));
        Assert.Equal("SelectingBuilder", controller.State);
        Assert.False(controller.IsComplete);

        // The fourth target uses a new placement and reaches the FSM terminal state.
        Assert.Null(Act(controller,Snapshot(300,
            Fact(11, "SCV", 10, 10), Fact(12, "SCV", 11, 10),
            Fact(1, "CommandCenter", 10, 10),
            Fact(200, "Barracks", 15, 15), Fact(201, "Barracks", 20, 20),
            Fact(202, "Barracks", site.X, site.Y)),
            map, data, assignments, crew));
        var fourthQuery = controller.TakePlacementQuery(data);
        Assert.NotNull(fourthQuery);
        var fourthPlacement = new ResponseQuery();
        fourthPlacement.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.Success });
        controller.OnPlacementQueryResult(fourthPlacement);
        var fourthSite = new MapPoint(fourthQuery.Placements[0].TargetPos.X,
            fourthQuery.Placements[0].TargetPos.Y);
        var fourthBuild = Act(controller,Snapshot(300,
            Fact(11, "SCV", fourthSite.X, fourthSite.Y), Fact(12, "SCV", fourthSite.X, fourthSite.Y),
            Fact(1, "CommandCenter", 10, 10),
            Fact(200, "Barracks", 15, 15), Fact(201, "Barracks", 20, 20),
            Fact(202, "Barracks", site.X, site.Y)),
            map, data, assignments, crew);
        Assert.NotNull(fourthBuild);
        controller.OnActionResult(ActionResult.Success);

        Assert.Null(Act(controller,Snapshot(0,
            Fact(11, "SCV", fourthSite.X, fourthSite.Y), Fact(12, "SCV", fourthSite.X, fourthSite.Y),
            Fact(1, "CommandCenter", 10, 10),
            Fact(200, "Barracks", 15, 15), Fact(201, "Barracks", 20, 20),
            Fact(202, "Barracks", site.X, site.Y), Fact(203, "Barracks", fourthSite.X, fourthSite.Y, 0.5f)),
            map, data, assignments, crew));
        Assert.Equal("BuildingObserved", controller.State);
        Assert.Null(Act(controller,Snapshot(0,
            Fact(11, "SCV", fourthSite.X, fourthSite.Y), Fact(12, "SCV", fourthSite.X, fourthSite.Y),
            Fact(1, "CommandCenter", 10, 10),
            Fact(200, "Barracks", 15, 15), Fact(201, "Barracks", 20, 20),
            Fact(202, "Barracks", site.X, site.Y), Fact(203, "Barracks", fourthSite.X, fourthSite.Y)),
            map, data, assignments, crew));
        Assert.True(controller.IsComplete);
        Assert.Equal("Complete", controller.State);
    }

    [Fact]
    public void KeepsBarracksBuilderMiningUntilBuildCostIsAvailableAfterOrbitalReserve()
    {
        using var controller = new Sc2SecondBarracksController();
        var assignments = new WorkerResourceAssignmentPlanner();
        var map = new SpatialMap(new MapBounds(0, 0, 64, 64),
            new MapPoint(10, 10), new MapPoint(54, 54));
        var crew = new HashSet<ulong>();
        var data = GameData();

        // 150 minerals are committed to the Orbital. Pulling an SCV now
        // would send it to the Barracks site before the 150-mineral build
        // can be paid, creating exactly the idle-builder interval to avoid.
        Assert.Null(Act(controller,Snapshot(150,
            Fact(10, "SCV", 10, 10), Fact(11, "SCV", 11, 10),
            Fact(1, "CommandCenter", 10, 10), Fact(200, "Barracks", 15, 15)),
            map, data, assignments, crew, reservedMinerals: 150));
        Assert.Null(controller.BuilderTag);
        Assert.False(assignments.IsReserved(10));
        Assert.False(assignments.IsReserved(11));

        // At 300 minerals, the 150-mineral Barracks is affordable without
        // touching the 150-mineral Orbital commitment, so dispatch is justified.
        Assert.Null(Act(controller,Snapshot(300,
            Fact(10, "SCV", 10, 10), Fact(11, "SCV", 11, 10),
            Fact(1, "CommandCenter", 10, 10), Fact(200, "Barracks", 15, 15)),
            map, data, assignments, crew, reservedMinerals: 150));
        Assert.NotNull(controller.BuilderTag);
        Assert.True(assignments.IsReserved(controller.BuilderTag!.Value));
    }

    [Fact]
    public void DoesNotStealCargoCarryingOrAlreadyReservedWorkers()
    {
        using var controller = new Sc2SecondBarracksController();
        var assignments = new WorkerResourceAssignmentPlanner();
        assignments.Reserve(10);
        var map = new SpatialMap(new MapBounds(0, 0, 64, 64),
            new MapPoint(10, 10), new MapPoint(54, 54));
        var crew = new HashSet<ulong> { 10, 11 };

        Assert.Null(Act(controller,Snapshot(150,
            Fact(10, "SCV", 10, 10), Fact(11, "SCV", 11, 10) with { HasCargo = true },
            Fact(1, "CommandCenter", 10, 10), Fact(200, "Barracks", 15, 15)),
            map, GameData(), assignments, crew));
        Assert.Null(controller.BuilderTag);
    }


    [Fact]
    public void StartsSecondBarracksBeforeFirstMarineProductionStarts()
    {
        using var controller = new Sc2SecondBarracksController();
        var assignments = new WorkerResourceAssignmentPlanner();
        var map = new SpatialMap(new MapBounds(0, 0, 64, 64),
            new MapPoint(10, 10), new MapPoint(54, 54));
        var crew = new HashSet<ulong> { 10, 11 };

        Assert.Null(Act(controller,Snapshot(300,
            Fact(10, "SCV", 10, 10), Fact(11, "SCV", 11, 10),
            Fact(1, "CommandCenter", 10, 10),
            Fact(200, "Barracks", 15, 15, 0.4f)),
            map, GameData(), assignments, crew));

        Assert.NotNull(controller.BuilderTag);
        Assert.True(assignments.IsReserved(controller.BuilderTag!.Value));

        Assert.Null(Act(controller,Snapshot(300,
            Fact(10, "SCV", 10, 10), Fact(11, "SCV", 11, 10),
            Fact(1, "CommandCenter", 10, 10),
            Fact(200, "Barracks", 15, 15, 0.4f)),
            map, GameData(), assignments, crew));

        Assert.NotNull(controller.BuilderTag);
        Assert.True(assignments.IsReserved(controller.BuilderTag!.Value));
    }

    [Fact]
    public void SelectsTheWorkerNearestTheBarracksPlacementCluster()
    {
        using var controller = new Sc2SecondBarracksController();
        var assignments = new WorkerResourceAssignmentPlanner();
        var map = new SpatialMap(new MapBounds(0, 0, 64, 64),
            new MapPoint(10, 10), new MapPoint(54, 54));
        var crew = new HashSet<ulong> { 10 };

        Assert.Null(Act(controller,Snapshot(150,
            Fact(10, "SCV", 2, 2), Fact(11, "SCV", 17, 17),
            Fact(1, "CommandCenter", 10, 10), Fact(200, "Barracks", 15, 15)),
            map, GameData(), assignments, crew));

        Assert.Equal(11UL, controller.BuilderTag);
        Assert.True(assignments.IsReserved(11));
        Assert.False(assignments.IsReserved(10));
    }

    [Fact]
    public void PreservesReservedOrbitalMineralsWhenStartingSecondBarracks()
    {
        using var controller = new Sc2SecondBarracksController();
        var assignments = new WorkerResourceAssignmentPlanner();
        assignments.Reserve(10);
        var map = new SpatialMap(new MapBounds(0, 0, 64, 64),
            new MapPoint(10, 10), new MapPoint(54, 54));
        var data = GameData();
        var crew = new HashSet<ulong> { 10, 11 };

        Assert.Null(Act(controller,Snapshot(300,
            Fact(10, "SCV", 10, 10), Fact(11, "SCV", 11, 10),
            Fact(1, "CommandCenter", 10, 10), Fact(200, "Barracks", 15, 15)),
            map, data, assignments, crew, reservedMinerals: 150));
        Assert.Equal(11UL, controller.BuilderTag);

        var query = controller.TakePlacementQuery(data);
        Assert.NotNull(query);
        var result = new ResponseQuery();
        result.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.Success });
        controller.OnPlacementQueryResult(result);
        var site = new MapPoint(query.Placements[0].TargetPos.X, query.Placements[0].TargetPos.Y);

        var move = Act(controller,Snapshot(300,
            Fact(10, "SCV", 10, 10), Fact(11, "SCV", 11, 10),
            Fact(1, "CommandCenter", 10, 10), Fact(200, "Barracks", 15, 15)),
            map, data, assignments, crew, reservedMinerals: 150);
        Assert.NotNull(move);
        Assert.Equal(16, move.ActionRaw.UnitCommand.AbilityId);
        controller.OnActionResult(ActionResult.Success);

        Assert.Null(Act(controller,Snapshot(299,
            Fact(10, "SCV", 10, 10), Fact(11, "SCV", site.X, site.Y),
            Fact(1, "CommandCenter", 10, 10), Fact(200, "Barracks", 15, 15)),
            map, data, assignments, crew, reservedMinerals: 150));

        var build = Act(controller,Snapshot(300,
            Fact(10, "SCV", 10, 10), Fact(11, "SCV", site.X, site.Y),
            Fact(1, "CommandCenter", 10, 10), Fact(200, "Barracks", 15, 15)),
            map, data, assignments, crew, reservedMinerals: 150);
        Assert.NotNull(build);
        Assert.Equal(321, build.ActionRaw.UnitCommand.AbilityId);
    }

    [Fact]
    public void ReconcilesPlacementMoveAndBuildRejectionsThroughTheFsm()
    {
        using var controller = new Sc2SecondBarracksController();
        var assignments = new WorkerResourceAssignmentPlanner();
        var map = new SpatialMap(new MapBounds(0, 0, 64, 64),
            new MapPoint(10, 10), new MapPoint(54, 54));
        var data = GameData();
        var crew = new HashSet<ulong> { 10, 11 };
        var far = Snapshot(300,
            Fact(10, "SCV", 10, 10), Fact(11, "SCV", 11, 10),
            Fact(1, "CommandCenter", 10, 10), Fact(200, "Barracks", 15, 15));

        Assert.Null(Act(controller, far, map, data, assignments, crew));
        var rejectedQuery = controller.TakePlacementQuery(data);
        Assert.NotNull(rejectedQuery);
        controller.OnPlacementQueryResult(new ResponseQuery());
        Assert.NotNull(controller.TakePlacementQuery(data));

        var approved = new ResponseQuery();
        approved.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.Success });
        controller.OnPlacementQueryResult(approved);
        var site = controller.Site!.Value;

        var move = Act(controller, far, map, data, assignments, crew);
        Assert.NotNull(move);
        Assert.Equal("MoveSubmitted", controller.State);
        controller.OnActionResult(ActionResult.Error);
        Assert.Null(Act(controller, far, map, data, assignments, crew));
        Assert.Equal("PlacementReady", controller.State);
        Assert.Null(Act(controller, far, map, data, assignments, crew));

        var retryMove = Act(controller, far, map, data, assignments, crew);
        Assert.NotNull(retryMove);
        Assert.Equal("MoveSubmitted", controller.State);
        controller.OnActionResult(ActionResult.Success);

        var atSite = Snapshot(300,
            Fact(10, "SCV", 10, 10), Fact(11, "SCV", site.X, site.Y),
            Fact(1, "CommandCenter", 10, 10), Fact(200, "Barracks", 15, 15));
        var rejectedBuild = Act(controller, atSite, map, data, assignments, crew);
        Assert.NotNull(rejectedBuild);
        controller.OnActionResult(ActionResult.Error);
        Assert.Null(Act(controller, atSite, map, data, assignments, crew));
        Assert.Equal("PlacementReady", controller.State);
        Assert.Null(Act(controller, atSite, map, data, assignments, crew));

        var retryBuild = Act(controller, atSite, map, data, assignments, crew);
        Assert.NotNull(retryBuild);
        Assert.Equal(321, retryBuild.ActionRaw.UnitCommand.AbilityId);
        controller.OnActionResult(ActionResult.Success);
        Assert.Null(Act(controller, atSite, map, data, assignments, crew));
        Assert.Equal("BuildAccepted", controller.State);

        var underConstruction = Snapshot(0,
            Fact(10, "SCV", 10, 10), Fact(11, "SCV", site.X, site.Y),
            Fact(1, "CommandCenter", 10, 10), Fact(200, "Barracks", 15, 15),
            Fact(201, "Barracks", site.X, site.Y, 0.4f));
        Assert.Null(Act(controller, underConstruction, map, data, assignments, crew));
        Assert.Equal("BuildingObserved", controller.State);
    }

    [Fact]
    public void BuilderLossReturnsLifecycleToSelectionAndReservesReplacement()
    {
        using var controller = new Sc2SecondBarracksController();
        var assignments = new WorkerResourceAssignmentPlanner();
        var map = new SpatialMap(new MapBounds(0, 0, 64, 64),
            new MapPoint(10, 10), new MapPoint(54, 54));
        var data = GameData();
        var crew = new HashSet<ulong> { 10, 11, 12 };

        Assert.Null(Act(controller, Snapshot(150,
            Fact(10, "SCV", 10, 10), Fact(11, "SCV", 11, 10),
            Fact(1, "CommandCenter", 10, 10), Fact(200, "Barracks", 15, 15)),
            map, data, assignments, crew));
        Assert.Equal(11UL, controller.BuilderTag);

        Assert.Null(Act(controller, Snapshot(150,
            Fact(10, "SCV", 10, 10), Fact(12, "SCV", 12, 10),
            Fact(1, "CommandCenter", 10, 10), Fact(200, "Barracks", 15, 15)),
            map, data, assignments, crew));
        Assert.Equal(12UL, controller.BuilderTag);
        Assert.False(assignments.IsReserved(11));
        Assert.True(assignments.IsReserved(12));
        Assert.Equal("SelectingBuilder", controller.State);

        Assert.Null(Act(controller, Snapshot(150,
            Fact(10, "SCV", 10, 10), Fact(12, "SCV", 12, 10),
            Fact(1, "CommandCenter", 10, 10), Fact(200, "Barracks", 15, 15)),
            map, data, assignments, crew));
        Assert.Equal("AwaitingPlacementQuery", controller.State);
        Assert.NotNull(controller.TakePlacementQuery(data));
    }

    private static SC2APIProtocol.Action Act(
        Sc2SecondBarracksController controller,
        NormalizedObservation observation,
        SpatialMap map,
        Sc2GameDataCatalog gameData,
        WorkerResourceAssignmentPlanner assignments,
        IReadOnlySet<ulong> constructionCrewTags,
        BuildJobRuntime buildJobs = null,
        uint reservedMinerals = 0)
    {
        var action = controller.TryCreateAction(
            observation, map, gameData, assignments, constructionCrewTags,
            buildJobs, reservedMinerals);
        BotFsmApi.Interaction.Update(UnitBehaviorCatalog.ProductionProcessingGroup);
        return action;
    }

    private static Sc2GameDataCatalog GameData()
    {
        var data = new ResponseData();
        data.Units.Add(new UnitTypeData { UnitId = 21, Name = "Barracks", AbilityId = 321, MineralCost = 150 });
        data.Abilities.Add(new AbilityData { AbilityId = 16, LinkName = "Move" });
        return Sc2GameDataCatalog.Create(data);
    }

    private static NormalizedObservation Snapshot(uint minerals, params UnitObservationFacts[] units) =>
        new(100, 1, units, new HashSet<ulong>()) { Minerals = minerals };

    private static UnitObservationFacts Fact(ulong tag, string kind, float x = 10, float y = 10, float progress = 1) =>
        new(tag, 1, kind, 1, UnitAlliance.Self, UnitVisibility.Visible,
            1500, 1500, 0, 0, progress, x, y, true, false, false,
            false, false, false, 100);
}
