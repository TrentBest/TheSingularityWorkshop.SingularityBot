using SC2APIProtocol;
using SingularityBot.Behavior;
using SingularityBot.Observation;
using SingularityBot.Spatial;
using Xunit;

namespace SingularityBot.Tests;

public sealed class Sc2OpeningRallyControllerTests
{
    [Fact]
    public void LeavesNativeMineralRallyUntouchedUntilBuilderIsDispatched()
    {
        using var controller = new Sc2OpeningRallyController();
        var assignment = Assignment();
        var assignments = new Dictionary<ulong, WorkerResourceAssignment> { [10] = assignment };
        var observation = Snapshot(
            Fact(1, "CommandCenter", 10, 10, UnitAlliance.Self),
            Fact(200, "MineralField750", 6, 12, UnitAlliance.Neutral));
        var gameData = GameData();

        Assert.Null(controller.TryCreateAction(observation, Map(), gameData, assignments, builderDispatched: false));
        Assert.False(controller.IsRestoreAccepted);

        var restore = controller.TryCreateAction(observation, Map(), gameData, assignments, builderDispatched: true);
        Assert.NotNull(restore);
        Assert.Equal(3690, restore.ActionRaw.UnitCommand.AbilityId);
        Assert.Equal(1UL, restore.ActionRaw.UnitCommand.UnitTags[0]);
        Assert.Equal(200UL, restore.ActionRaw.UnitCommand.TargetUnitTag);
        AdvanceProductionGroup(controller);
        Assert.Null(controller.TryCreateAction(observation, Map(), gameData, assignments, builderDispatched: true));
    }

    [Fact]
    public void RejectedMineralRallyRestorationRetriesWithoutMarkingItComplete()
    {
        using var controller = new Sc2OpeningRallyController();
        var assignments = new Dictionary<ulong, WorkerResourceAssignment> { [10] = Assignment() };
        var observation = Snapshot(
            Fact(1, "CommandCenter", 10, 10, UnitAlliance.Self),
            Fact(200, "MineralField750", 6, 12, UnitAlliance.Neutral));
        var gameData = GameData();

        Assert.Null(controller.TryCreateAction(observation, Map(), gameData, assignments, builderDispatched: false));
        Assert.NotNull(controller.TryCreateAction(observation, Map(), gameData, assignments, builderDispatched: true));
        AdvanceProductionGroup(controller);
        Assert.Null(controller.TryCreateAction(observation, Map(), gameData, assignments, builderDispatched: true));

        controller.OnActionResult((ActionResult)2);
        AdvanceProductionGroup(controller);

        Assert.False(controller.IsRestoreAccepted);
        var retry = controller.TryCreateAction(observation, Map(), gameData, assignments, builderDispatched: true);
        Assert.NotNull(retry);
        AdvanceProductionGroup(controller);
        controller.OnActionResult(ActionResult.Success);
        AdvanceProductionGroup(controller);
        Assert.True(controller.IsRestoreAccepted);
        Assert.Null(controller.TryCreateAction(observation, Map(), gameData, assignments, builderDispatched: true));
    }

    [Fact]
    public void SuccessfulMineralRallyRestorationIsNotRepeated()
    {
        using var controller = new Sc2OpeningRallyController();
        var assignments = new Dictionary<ulong, WorkerResourceAssignment> { [10] = Assignment() };
        var observation = Snapshot(
            Fact(1, "CommandCenter", 10, 10, UnitAlliance.Self),
            Fact(200, "MineralField750", 6, 12, UnitAlliance.Neutral));
        var gameData = GameData();

        Assert.Null(controller.TryCreateAction(observation, Map(), gameData, assignments, builderDispatched: false));
        Assert.NotNull(controller.TryCreateAction(observation, Map(), gameData, assignments, builderDispatched: true));
        // The result may arrive before the first scheduled FSM update. It is
        // latched as evidence; the FSM still advances through Submitted first.
        controller.OnActionResult(ActionResult.Success);
        AdvanceProductionGroup(controller);
        Assert.False(controller.IsRestoreAccepted);
        AdvanceProductionGroup(controller);

        Assert.True(controller.IsRestoreAccepted);
        Assert.Null(controller.TryCreateAction(observation, Map(), gameData, assignments, builderDispatched: true));
    }

    [Fact]
    public void ResetStartsANewRallyLifecycleForTheNextMatch()
    {
        using var controller = new Sc2OpeningRallyController();
        var assignments = new Dictionary<ulong, WorkerResourceAssignment> { [10] = Assignment() };
        var observation = Snapshot(
            Fact(1, "CommandCenter", 10, 10, UnitAlliance.Self),
            Fact(200, "MineralField750", 6, 12, UnitAlliance.Neutral));
        var gameData = GameData();

        Assert.NotNull(controller.TryCreateAction(observation, Map(), gameData, assignments, builderDispatched: true));
        AdvanceProductionGroup(controller);
        controller.OnActionResult(ActionResult.Success);
        AdvanceProductionGroup(controller);
        Assert.True(controller.IsRestoreAccepted);

        controller.Reset();
        Assert.False(controller.IsRestoreAccepted);
        Assert.NotNull(controller.TryCreateAction(observation, Map(), gameData, assignments, builderDispatched: true));
    }

    [Fact]
    public void DuplicateAndPriorMatchActionResultsCannotChangeTheCurrentLifecycle()
    {
        using var controller = new Sc2OpeningRallyController();
        var assignments = new Dictionary<ulong, WorkerResourceAssignment> { [10] = Assignment() };
        var observation = Snapshot(
            Fact(1, "CommandCenter", 10, 10, UnitAlliance.Self),
            Fact(200, "MineralField750", 6, 12, UnitAlliance.Neutral));
        var gameData = GameData();

        Assert.NotNull(controller.TryCreateAction(observation, Map(), gameData, assignments, builderDispatched: true));
        AdvanceProductionGroup(controller);
        controller.OnActionResult(ActionResult.Success);
        // A contradictory duplicate result must not reverse the accepted FSM state.
        controller.OnActionResult(ActionResult.NotSupported);
        AdvanceProductionGroup(controller);
        Assert.True(controller.IsRestoreAccepted);

        controller.Reset();
        // A delayed callback from the prior match has no submitted action to resolve.
        controller.OnActionResult(ActionResult.NotSupported);
        AdvanceProductionGroup(controller);

        Assert.False(controller.IsRestoreAccepted);
        Assert.NotNull(controller.TryCreateAction(observation, Map(), gameData, assignments, builderDispatched: true));
    }

    private static void AdvanceProductionGroup(Sc2OpeningRallyController controller) =>
        BotFsmApi.Interaction.Update(UnitBehaviorCatalog.ProductionProcessingGroup);

    private static WorkerResourceAssignment Assignment() =>
        new(10, 200, 1, 1, 1, 8, 8, 6, 12, 10, 10);

    private static Sc2GameDataCatalog GameData()
    {
        var data = new ResponseData();
        data.Abilities.Add(new AbilityData { AbilityId = 16, LinkName = "Move" });
        data.Abilities.Add(new AbilityData { AbilityId = 3690, LinkName = "Rally_Workers" });
        return Sc2GameDataCatalog.Create(data);
    }

    private static SpatialMap Map() =>
        new(new MapBounds(0, 0, 64, 64), new MapPoint(10, 10), new MapPoint(54, 54));

    private static NormalizedObservation Snapshot(params UnitObservationFacts[] units) =>
        new(100, 1, units, new HashSet<ulong>());

    private static UnitObservationFacts Fact(
        ulong tag, string kind, float x, float y, UnitAlliance alliance) =>
        new(tag, 1, kind, 1, alliance, UnitVisibility.Visible,
            45, 45, 0, 0, 1, x, y, true,
            false, false, false, false, false, 100);
}
