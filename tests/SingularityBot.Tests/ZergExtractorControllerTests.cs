using SC2APIProtocol;
using SingularityBot.Behavior;
using SingularityBot.Observation;
using Xunit;

namespace SingularityBot.Tests;

public sealed class ZergExtractorControllerTests
{
    [Fact]
    public void Advance_BuildsOnObservedFreeGeyserAndWaitsForExtractorEvidence()
    {
        var controller = CreateController();
        var opening = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Unit(7, "Drone", 12, 12, 40, 40),
            Unit(100, "VespeneGeyser", 14, 14, 2250, 2250, UnitAlliance.Neutral));

        var action = Assert.Single(controller.Advance(opening, 1));
        Assert.Equal(1154, action.ActionRaw.UnitCommand.AbilityId);
        Assert.Equal(7ul, Assert.Single(action.ActionRaw.UnitCommand.UnitTags));
        Assert.Equal(100ul, action.ActionRaw.UnitCommand.TargetUnitTag);
        Assert.Equal("ExtractorBuildSubmitted", controller.State);
        Assert.Equal(7ul, controller.BuilderTag);

        var accepted = new ResponseAction();
        accepted.Result.Add(ActionResult.Success);
        controller.OnActionResult(accepted);
        Assert.True(controller.IsStarted);
        Assert.False(controller.IsComplete);

        var constructing = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Unit(8, "Extractor", 14, 14, 200, 500, buildProgress: 0.2f));
        Assert.Empty(controller.Advance(constructing, 1));
        Assert.Equal(8ul, controller.ExtractorTag);
        Assert.False(controller.IsComplete);

        var completed = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Unit(8, "Extractor", 14, 14, 500, 500));
        Assert.Empty(controller.Advance(completed, 1));
        Assert.True(controller.IsComplete);
        Assert.Equal("ExtractorCompleted", controller.State);
    }

    [Fact]
    public void Advance_SkipsDroneReservedByAnotherController()
    {
        var controller = CreateController();
        var observation = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Unit(7, "Drone", 12, 12, 40, 40),
            Unit(8, "Drone", 13, 13, 40, 40),
            Unit(100, "VespeneGeyser", 14, 14, 2250, 2250, UnitAlliance.Neutral));

        var action = Assert.Single(controller.Advance(observation, 1, new HashSet<ulong> { 7 }));
        Assert.Equal(8ul, Assert.Single(action.ActionRaw.UnitCommand.UnitTags));
    }

    [Fact]
    public void OnActionResult_RejectionReleasesBuilderAndAllowsRetry()
    {
        var controller = CreateController();
        var observation = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Unit(7, "Drone", 12, 12, 40, 40),
            Unit(100, "VespeneGeyser", 14, 14, 2250, 2250, UnitAlliance.Neutral));

        Assert.Single(controller.Advance(observation, 1));
        var rejected = new ResponseAction();
        rejected.Result.Add(ActionResult.NotEnoughMinerals);
        controller.OnActionResult(rejected);

        Assert.Null(controller.BuilderTag);
        Assert.False(controller.HasPendingBuildAction);
        Assert.False(controller.IsStarted);
        Assert.Single(controller.Advance(observation, 1));
    }

    [Fact]
    public void OnActionResult_MissingResultReleasesBuilderAndAllowsRetry()
    {
        var controller = CreateController();
        var observation = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Unit(7, "Drone", 12, 12, 40, 40),
            Unit(100, "VespeneGeyser", 14, 14, 2250, 2250, UnitAlliance.Neutral));

        Assert.Single(controller.Advance(observation, 1));
        controller.OnActionResult(null);

        Assert.Null(controller.BuilderTag);
        Assert.False(controller.HasPendingBuildAction);
        Assert.Single(controller.Advance(observation, 1));
    }

    [Fact]
    public void Advance_DeadAcceptedBuilderReleasesReservationAndRetries()
    {
        var controller = CreateController();
        var opening = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Unit(7, "Drone", 12, 12, 40, 40),
            Unit(100, "VespeneGeyser", 14, 14, 2250, 2250, UnitAlliance.Neutral));
        Assert.Single(controller.Advance(opening, 1));
        var accepted = new ResponseAction();
        accepted.Result.Add(ActionResult.Success);
        controller.OnActionResult(accepted);

        var deadBuilder = new NormalizedObservation(
            101, 1,
            new[]
            {
                Unit(1, "Hatchery", 10, 10, 1500, 1500),
                Unit(8, "Drone", 13, 13, 40, 40),
                Unit(100, "VespeneGeyser", 14, 14, 2250, 2250, UnitAlliance.Neutral)
            },
            new HashSet<ulong> { 7 })
        { Minerals = 100, Vespene = 0 };

        Assert.Single(controller.Advance(deadBuilder, 1));
        Assert.Equal(8ul, controller.BuilderTag);
        Assert.False(controller.IsStarted);
    }

    [Fact]
    public void Advance_ObservedExtractorMorphRetiresBuilderIdentity()
    {
        var controller = CreateController();
        var opening = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Unit(7, "Drone", 12, 12, 40, 40),
            Unit(100, "VespeneGeyser", 14, 14, 2250, 2250, UnitAlliance.Neutral));
        Assert.Single(controller.Advance(opening, 1));
        var accepted = new ResponseAction();
        accepted.Result.Add(ActionResult.Success);
        controller.OnActionResult(accepted);

        var morph = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Unit(7, "Extractor", 14, 14, 200, 500, buildProgress: 0.2f));
        Assert.Empty(controller.Advance(morph, 1));
        Assert.Null(controller.BuilderTag);
        Assert.Equal(7ul, controller.ExtractorTag);
        Assert.True(controller.IsStarted);
    }

    [Fact]
    public void Advance_DoesNotIssueExtractorWhenNoFreeGeyserIsVisible()
    {
        var controller = CreateController();
        var observation = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Unit(7, "Drone", 12, 12, 40, 40));

        Assert.Empty(controller.Advance(observation, 1));
        Assert.False(controller.IsStarted);
        Assert.Equal("WaitingForFreeMainGeyser", controller.State);
    }

    private static ZergExtractorController CreateController() =>
        new(
            new Sc2UnitFacts(104, "Drone", 1345, 50, 0, 1, 0),
            new Sc2UnitFacts(88, "Extractor", 1154, 25, 0, 0, 0),
            new Sc2AbilityFacts(1154, "Build_Extractor", 0, "BuildExtractor",
                "Build Extractor", 0, true, default, true, false, 1.5f, 0),
            new HashSet<uint> { 777 });

    private static NormalizedObservation Observation(params UnitObservationFacts[] units) =>
        new(100, 1, units, new HashSet<ulong>()) { Minerals = 100, Vespene = 0 };

    private static UnitObservationFacts Unit(
        ulong tag, string kind, float x, float y, float health, float healthMax,
        UnitAlliance alliance = UnitAlliance.Self, float buildProgress = 1f) =>
        new(tag, 1, kind, 1, alliance, UnitVisibility.Visible,
            health, healthMax, 0, 0, buildProgress, x, y, true,
            false, false, false, false, false, 100);
}
