using SC2APIProtocol;
using SingularityBot.Behavior;
using SingularityBot.Observation;
using SingularityBot.Spatial;
using Xunit;

namespace SingularityBot.Tests;

public sealed class Sc2ExpansionCommandCenterControllerTests
{
    [Fact]
    public void FindsNearestUnoccupiedFriendlyMineralExpansion()
    {
        var map = Map();
        var observation = Snapshot(0,
            Fact(1, "CommandCenter", 10, 10),
            Mineral(100, 16, 8), Mineral(101, 17, 8), Mineral(102, 18, 8), Mineral(103, 19, 8),
            Mineral(200, 34, 19), Mineral(201, 35, 19), Mineral(202, 36, 19), Mineral(203, 37, 19),
            Mineral(400, 55, 25), Mineral(401, 56, 25), Mineral(402, 57, 25), Mineral(403, 58, 25),
            Fact(300, "VespeneGeyser", 35, 25, alliance: UnitAlliance.Neutral));

        var candidates = ExpansionSitePlanner.FindCommandCenterCandidates(observation, map);

        Assert.NotEmpty(candidates);
        Assert.True(candidates.Count >= 18, "The planner must retain fallback candidates from more than one friendly mineral expansion.");
        Assert.All(candidates, point => Assert.True(map.Bounds.Contains(point)));
        Assert.True(candidates[0].DistanceTo(new MapPoint(35.5f, 19f)) < 12f);
        Assert.Equal(MapSide.Friendly, map.Side.Assess(candidates[0]));

        var excludingFirstSite = ExpansionSitePlanner.FindCommandCenterCandidates(
            observation, map, new MapPoint(35.5f, 19f), 8f);
        Assert.NotEmpty(excludingFirstSite);
        Assert.All(excludingFirstSite,
            point => Assert.True(point.DistanceSquaredTo(new MapPoint(35.5f, 19f)) > 64f));
    }

    [Fact]
    public void FallsBackToAnUnreservedScvWhenConstructionCrewAssignmentIsMissing()
    {
        using var controller = new Sc2ExpansionCommandCenterController();
        var assignments = new WorkerResourceAssignmentPlanner();
        var map = Map();
        var data = GameData();
        var observation = Snapshot(400,
            Fact(1, "CommandCenter", 10, 10),
            Fact(20, "SCV", 10, 10),
            Fact(21, "SCV", 15, 15),
            Mineral(200, 34, 19), Mineral(201, 35, 19),
            Mineral(202, 36, 19), Mineral(203, 37, 19));

        var action = Act(controller,observation, map, data,
            assignments, new HashSet<ulong>());

        Assert.Null(action);
        Assert.NotNull(controller.BuilderTag);
        Assert.True(assignments.IsReserved(controller.BuilderTag.Value));
        Assert.NotNull(controller.TakePlacementQuery(data));
    }

    [Fact]
    public void BuildsAndTracksExpansionCommandCenterAtPreservedSite()
    {
        using var controller = new Sc2ExpansionCommandCenterController();
        var assignments = new WorkerResourceAssignmentPlanner();
        var map = Map();
        var data = GameData();
        var minerals = new[]
        {
            Mineral(200, 34, 19), Mineral(201, 35, 19),
            Mineral(202, 36, 19), Mineral(203, 37, 19)
        };

        Assert.Null(Act(controller,Snapshot(400,
            new[] { Fact(1, "CommandCenter", 10, 10), Fact(20, "SCV", 10, 10) }.Concat(minerals).ToArray()),
            map, data, assignments, new HashSet<ulong> { 20 }));
        Assert.Equal(20UL, controller.BuilderTag);
        Assert.True(assignments.IsReserved(20));

        var query = controller.TakePlacementQuery(data);
        Assert.NotNull(query);
        Assert.NotEmpty(query.Placements);
        var response = new ResponseQuery();
        response.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.Success });
        controller.OnPlacementQueryResult(response);
        var site = controller.ExpansionLocation;
        Assert.NotNull(site);

        var move = Act(controller,Snapshot(400,
            new[] { Fact(1, "CommandCenter", 10, 10), Fact(20, "SCV", 10, 10) }.Concat(minerals).ToArray()),
            map, data, assignments, new HashSet<ulong> { 20 });
        Assert.NotNull(move);
        Assert.Equal(16, move.ActionRaw.UnitCommand.AbilityId);
        controller.OnActionResult(ActionResult.Success, 100);

        var build = Act(controller,Snapshot(400,
            new[] { Fact(1, "CommandCenter", 10, 10), Fact(20, "SCV", site.Value.X, site.Value.Y) }.Concat(minerals).ToArray()),
            map, data, assignments, new HashSet<ulong> { 20 });
        Assert.NotNull(build);
        Assert.Equal(318, build.ActionRaw.UnitCommand.AbilityId);
        controller.OnActionResult(ActionResult.Success, 101);

        Assert.Null(Act(controller,Snapshot(0,
            new[] { Fact(1, "CommandCenter", 10, 10), Fact(20, "SCV", site.Value.X, site.Value.Y),
                Fact(400, "CommandCenter", site.Value.X, site.Value.Y, 0.5f) }.Concat(minerals).ToArray()),
            map, data, assignments, new HashSet<ulong> { 20 }));
        Assert.True(controller.IsStarted);
        Assert.False(controller.IsComplete);

        Assert.Null(Act(controller,Snapshot(0,
            new[] { Fact(1, "CommandCenter", 10, 10), Fact(20, "SCV", site.Value.X, site.Value.Y),
                Fact(400, "CommandCenter", site.Value.X, site.Value.Y, 1f) }.Concat(minerals).ToArray()),
            map, data, assignments, new HashSet<ulong> { 20 }));
        Assert.True(controller.IsComplete);
        Assert.False(assignments.IsReserved(20));
        Assert.Equal(site, controller.ExpansionLocation);
    }

    [Fact]
    public void ContinuesStreamingCommandCentersAfterThePreviousOneBecomesOperational()
    {
        using var controller = new Sc2ExpansionCommandCenterController();
        var assignments = new WorkerResourceAssignmentPlanner();
        var map = Map();
        var data = GameData();
        var firstMinerals = new[]
        {
            Mineral(200, 34, 19), Mineral(201, 35, 19),
            Mineral(202, 36, 19), Mineral(203, 37, 19)
        };

        Assert.Null(Act(controller,Snapshot(400,
            new[] { Fact(1, "CommandCenter", 10, 10), Fact(20, "SCV", 10, 10) }.Concat(firstMinerals).ToArray()),
            map, data, assignments, new HashSet<ulong> { 20 }));
        var firstQuery = controller.TakePlacementQuery(data);
        Assert.NotNull(firstQuery);
        var firstPlacement = new ResponseQuery();
        firstPlacement.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.Success });
        controller.OnPlacementQueryResult(firstPlacement);
        var firstSite = controller.ExpansionLocation!.Value;

        var move = Act(controller,Snapshot(400,
            new[] { Fact(1, "CommandCenter", 10, 10), Fact(20, "SCV", 10, 10) }.Concat(firstMinerals).ToArray()),
            map, data, assignments, new HashSet<ulong> { 20 });
        Assert.NotNull(move);
        controller.OnActionResult(ActionResult.Success, 100);
        var build = Act(controller,Snapshot(400,
            new[] { Fact(1, "CommandCenter", 10, 10), Fact(20, "SCV", firstSite.X, firstSite.Y) }.Concat(firstMinerals).ToArray()),
            map, data, assignments, new HashSet<ulong> { 20 });
        Assert.NotNull(build);
        controller.OnActionResult(ActionResult.Success, 101);

        Assert.Null(Act(controller,Snapshot(0,
            new[] { Fact(1, "CommandCenter", 10, 10), Fact(20, "SCV", firstSite.X, firstSite.Y),
                Fact(400, "CommandCenter", firstSite.X, firstSite.Y, 1f) }.Concat(firstMinerals).ToArray()),
            map, data, assignments, new HashSet<ulong> { 20 }));
        Assert.True(controller.IsComplete);
        Assert.Single(controller.CompletedExpansionSites);

        var secondMinerals = new[]
        {
            Mineral(500, 55, 25), Mineral(501, 56, 25),
            Mineral(502, 57, 25), Mineral(503, 58, 25)
        };
        Assert.Null(Act(controller,Snapshot(400,
            new[] { Fact(1, "CommandCenter", 10, 10), Fact(20, "SCV", firstSite.X, firstSite.Y),
                Fact(400, "CommandCenter", firstSite.X, firstSite.Y, 1f) }
                .Concat(firstMinerals).Concat(secondMinerals).ToArray()),
            map, data, assignments, new HashSet<ulong> { 20 }));

        Assert.False(controller.IsComplete);
        Assert.Equal(20UL, controller.BuilderTag);
        Assert.True(assignments.IsReserved(20));
        var secondQuery = controller.TakePlacementQuery(data);
        Assert.NotNull(secondQuery);
        Assert.NotEmpty(secondQuery.Placements);
        Assert.Single(controller.CompletedExpansionSites);
    }

    [Fact]
    public void PreservesReservedMineralsBeforeIssuingTheNextCommandCenterBuild()
    {
        using var controller = new Sc2ExpansionCommandCenterController();
        var assignments = new WorkerResourceAssignmentPlanner();
        var map = Map();
        var data = GameData();
        var minerals = new[]
        {
            Mineral(200, 34, 19), Mineral(201, 35, 19),
            Mineral(202, 36, 19), Mineral(203, 37, 19)
        };

        Assert.Null(Act(controller,Snapshot(400,
            new[] { Fact(1, "CommandCenter", 10, 10), Fact(20, "SCV", 10, 10) }.Concat(minerals).ToArray()),
            map, data, assignments, new HashSet<ulong> { 20 }, reservedMinerals: 100));
        Assert.Null(controller.BuilderTag);
        Assert.False(assignments.IsReserved(20));
        Assert.Null(controller.TakePlacementQuery(data));

        // The builder is not reserved until 400 minerals are available above
        // the 100-mineral higher-priority commitment.
        Assert.Null(Act(controller,Snapshot(500,
            new[] { Fact(1, "CommandCenter", 10, 10), Fact(20, "SCV", 10, 10) }.Concat(minerals).ToArray()),
            map, data, assignments, new HashSet<ulong> { 20 }, reservedMinerals: 100));
        Assert.Equal(20UL, controller.BuilderTag);
        Assert.True(assignments.IsReserved(20));

        var query = controller.TakePlacementQuery(data);
        Assert.NotNull(query);
        var placement = new ResponseQuery();
        placement.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.Success });
        controller.OnPlacementQueryResult(placement);
        var site = controller.ExpansionLocation!.Value;

        var move = Act(controller,Snapshot(500,
            new[] { Fact(1, "CommandCenter", 10, 10), Fact(20, "SCV", 10, 10) }.Concat(minerals).ToArray()),
            map, data, assignments, new HashSet<ulong> { 20 }, reservedMinerals: 100);
        Assert.NotNull(move);
        controller.OnActionResult(ActionResult.Success, 100);

        Assert.Null(Act(controller,Snapshot(450,
            new[] { Fact(1, "CommandCenter", 10, 10), Fact(20, "SCV", site.X, site.Y) }.Concat(minerals).ToArray()),
            map, data, assignments, new HashSet<ulong> { 20 }, reservedMinerals: 100));

        var build = Act(controller,Snapshot(500,
            new[] { Fact(1, "CommandCenter", 10, 10), Fact(20, "SCV", site.X, site.Y) }.Concat(minerals).ToArray()),
            map, data, assignments, new HashSet<ulong> { 20 }, reservedMinerals: 100);
        Assert.NotNull(build);
        Assert.Equal(318, build.ActionRaw.UnitCommand.AbilityId);
    }

    [Fact]
    public void RejectedMoveAndBuildResultsReturnToRetryableFsmStates()
    {
        using var controller = new Sc2ExpansionCommandCenterController();
        var assignments = new WorkerResourceAssignmentPlanner();
        var map = Map();
        var data = GameData();
        var minerals = new[]
        {
            Mineral(200, 34, 19), Mineral(201, 35, 19),
            Mineral(202, 36, 19), Mineral(203, 37, 19)
        };
        var far = Snapshot(400,
            new[] { Fact(1, "CommandCenter", 10, 10), Fact(20, "SCV", 10, 10) }
                .Concat(minerals).ToArray());

        Assert.Null(Act(controller, far, map, data, assignments, new HashSet<ulong> { 20 }));
        var query = controller.TakePlacementQuery(data);
        Assert.NotNull(query);
        controller.OnPlacementQueryResult(new ResponseQuery());
        Assert.NotNull(controller.TakePlacementQuery(data));
        var approved = new ResponseQuery();
        approved.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.Success });
        controller.OnPlacementQueryResult(approved);
        var site = controller.ExpansionLocation!.Value;

        var move = Act(controller, far, map, data, assignments, new HashSet<ulong> { 20 });
        Assert.NotNull(move);
        Assert.Equal("MoveSubmitted", controller.State);
        controller.OnActionResult(ActionResult.Error, 100);
        Assert.Null(Act(controller, far, map, data, assignments, new HashSet<ulong> { 20 }));
        Assert.Equal("PlacementReady", controller.State);
        Assert.Null(Act(controller, far, map, data, assignments, new HashSet<ulong> { 20 }));

        var retryMove = Act(controller, far, map, data, assignments, new HashSet<ulong> { 20 });
        Assert.NotNull(retryMove);
        controller.OnActionResult(ActionResult.Success, 101);

        var atSite = Snapshot(500,
            new[] { Fact(1, "CommandCenter", 10, 10), Fact(20, "SCV", site.X, site.Y) }
                .Concat(minerals).ToArray());
        var build = Act(controller, atSite, map, data, assignments, new HashSet<ulong> { 20 });
        Assert.NotNull(build);
        controller.OnActionResult(ActionResult.Error, 102);
        Assert.Null(Act(controller, atSite, map, data, assignments, new HashSet<ulong> { 20 }));
        Assert.Equal("PlacementReady", controller.State);
        Assert.Null(Act(controller, atSite, map, data, assignments, new HashSet<ulong> { 20 }));

        var retryBuild = Act(controller, atSite, map, data, assignments, new HashSet<ulong> { 20 });
        Assert.NotNull(retryBuild);
        controller.OnActionResult(ActionResult.Success, 103);
        Assert.Null(Act(controller, atSite, map, data, assignments, new HashSet<ulong> { 20 }));
        Assert.Equal("BuildAccepted", controller.State);
    }

    [Fact]
    public void BuilderLossReleasesReservationAndReturnsToSelection()
    {
        using var controller = new Sc2ExpansionCommandCenterController();
        var assignments = new WorkerResourceAssignmentPlanner();
        var map = Map();
        var data = GameData();
        var minerals = new[]
        {
            Mineral(200, 34, 19), Mineral(201, 35, 19),
            Mineral(202, 36, 19), Mineral(203, 37, 19)
        };

        Assert.Null(Act(controller, Snapshot(500,
            new[] { Fact(1, "CommandCenter", 10, 10), Fact(20, "SCV", 10, 10),
                Fact(21, "SCV", 15, 15) }.Concat(minerals).ToArray()),
            map, data, assignments, new HashSet<ulong> { 20 }));
        Assert.Equal(20UL, controller.BuilderTag);
        Assert.True(assignments.IsReserved(20));

        Assert.Null(Act(controller, Snapshot(500,
            new[] { Fact(1, "CommandCenter", 10, 10), Fact(21, "SCV", 15, 15) }
                .Concat(minerals).ToArray()),
            map, data, assignments, new HashSet<ulong> { 20 }));
        Assert.Equal(21UL, controller.BuilderTag);
        Assert.False(assignments.IsReserved(20));
        Assert.True(assignments.IsReserved(21));
        Assert.Equal("SelectingBuilder", controller.State);

        Assert.Null(Act(controller, Snapshot(500,
            new[] { Fact(1, "CommandCenter", 10, 10), Fact(21, "SCV", 15, 15) }
                .Concat(minerals).ToArray()),
            map, data, assignments, new HashSet<ulong> { 20 }));
        Assert.Equal("AwaitingPlacementQuery", controller.State);
        Assert.NotNull(controller.TakePlacementQuery(data));
    }

    private static SC2APIProtocol.Action Act(
        Sc2ExpansionCommandCenterController controller,
        NormalizedObservation observation,
        SpatialMap map,
        Sc2GameDataCatalog gameData,
        WorkerResourceAssignmentPlanner assignments,
        IReadOnlySet<ulong> constructionCrewTags,
        BuildJobRuntime buildJobs = null,
        ulong? preferredBuilderTag = null,
        MapPoint? excludedConstructionAreaCenter = null,
        float excludedConstructionAreaRadius = 0,
        uint reservedMinerals = 0)
    {
        var action = controller.TryCreateAction(
            observation, map, gameData, assignments, constructionCrewTags,
            buildJobs, preferredBuilderTag, excludedConstructionAreaCenter,
            excludedConstructionAreaRadius, reservedMinerals);
        BotFsmApi.Interaction.Update(UnitBehaviorCatalog.ProductionProcessingGroup);
        return action;
    }

    private static SpatialMap Map() => new(
        new MapBounds(0, 0, 100, 100),
        new MapPoint(10, 10),
        new MapPoint(90, 90));

    private static Sc2GameDataCatalog GameData()
    {
        var data = new ResponseData();
        data.Units.Add(new UnitTypeData { UnitId = 18, Name = "CommandCenter", AbilityId = 318, MineralCost = 400 });
        data.Units.Add(new UnitTypeData { UnitId = 45, Name = "SCV", AbilityId = 524, MineralCost = 50, FoodRequired = 1 });
        data.Abilities.Add(new AbilityData { AbilityId = 16, LinkName = "Move", LinkIndex = 0 });
        return Sc2GameDataCatalog.Create(data);
    }

    private static NormalizedObservation Snapshot(uint minerals, params UnitObservationFacts[] units) =>
        new(100, 1, units, new HashSet<ulong>()) { Minerals = minerals };

    private static UnitObservationFacts Mineral(ulong tag, float x, float y) =>
        Fact(tag, "MineralField750", x, y, alliance: UnitAlliance.Neutral);

    private static UnitObservationFacts Fact(
        ulong tag, string kind, float x = 10, float y = 10, float progress = 1,
        UnitAlliance alliance = UnitAlliance.Self) =>
        new(tag, 1, kind, 1, alliance, UnitVisibility.Visible,
            1500, 1500, 0, 0, progress, x, y, true, false, false,
            false, false, false, 100);
}
