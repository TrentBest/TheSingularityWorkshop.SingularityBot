using SingularityBot.Behavior;
using SingularityBot.Observation;
using Xunit;

namespace SingularityBot.Tests;

public sealed class ZergOverlordCreepScreenControllerTests
{
    [Fact]
    public void Advance_DoesNotAttemptCreepGenerationBeforeLairTech()
    {
        var controller = new ZergOverlordCreepScreenController(16, 1692);
        var observation = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Unit(2, "Zergling", 30, 30, 35, 35),
            Unit(3, "Overlord", 27.5f, 27.5f, 200, 200));

        Assert.Empty(controller.Advance(observation));
    }

    [Fact]
    public void Advance_MovesOverlordBehindVisibleZerglingForce()
    {
        var controller = new ZergOverlordCreepScreenController(16, 1692);
        var observation = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Unit(4, "Lair", 10, 10, 1500, 1500),
            Unit(2, "Zergling", 30, 30, 35, 35),
            Unit(3, "Overlord", 20, 20, 200, 200));

        var action = Assert.Single(controller.Advance(observation)).ActionRaw.UnitCommand;

        Assert.Equal(16, action.AbilityId);
        Assert.Equal(3ul, Assert.Single(action.UnitTags));
        Assert.True(action.TargetWorldSpacePos.X < 30);
        Assert.True(action.TargetWorldSpacePos.Y < 30);
    }

    [Fact]
    public void Advance_ActivatesCreepWhenOverlordReachesTheScreenPosition()
    {
        var controller = new ZergOverlordCreepScreenController(16, 1692);
        var observation = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Unit(4, "Lair", 10, 10, 1500, 1500),
            Unit(2, "Zergling", 30, 30, 35, 35),
            Unit(3, "Overlord", 27.5f, 27.5f, 200, 200));

        var action = Assert.Single(controller.Advance(observation)).ActionRaw.UnitCommand;

        Assert.Equal(1692, action.AbilityId);
        Assert.Equal(3ul, Assert.Single(action.UnitTags));
    }

    [Fact]
    public void Advance_RetreatsDamagedOverlordToNearestCompletedBase()
    {
        var controller = new ZergOverlordCreepScreenController(16, 1692);
        var observation = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Unit(4, "Lair", 10, 10, 1500, 1500),
            Unit(2, "Zergling", 30, 30, 35, 35),
            Unit(3, "Overlord", 40, 40, 90, 200));

        var action = Assert.Single(controller.Advance(observation)).ActionRaw.UnitCommand;

        Assert.Equal(16, action.AbilityId);
        Assert.Equal(3ul, Assert.Single(action.UnitTags));
        Assert.Equal(10, action.TargetWorldSpacePos.X);
        Assert.Equal(10, action.TargetWorldSpacePos.Y);
    }

    [Fact]
    public void Advance_LatchesRejectedCommandsAndRetriesOnlyAfterBackoff()
    {
        var controller = new ZergOverlordCreepScreenController(16, 1692);
        var units = new[]
        {
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Unit(4, "Lair", 10, 10, 1500, 1500),
            Unit(2, "Zergling", 30, 30, 35, 35),
            Unit(3, "Overlord", 20, 20, 200, 200)
        };
        var opening = ObservationAt(100, units);

        Assert.Single(controller.Advance(opening));
        Assert.Empty(controller.Advance(opening));

        var rejected = new SC2APIProtocol.ResponseAction();
        rejected.Result.Add(SC2APIProtocol.ActionResult.CantBuildLocationInvalid);
        controller.OnActionResult(rejected);
        Assert.Empty(controller.Advance(opening));

        Assert.Single(controller.Advance(ObservationAt(324, units)));
    }

    [Fact]
    public void Advance_DoesNotRetreatOverlordAtExactlyHalfHealth()
    {
        var controller = new ZergOverlordCreepScreenController(16, 1692);
        var observation = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Unit(4, "Lair", 10, 10, 1500, 1500),
            Unit(2, "Zergling", 30, 30, 35, 35),
            Unit(3, "Overlord", 20, 20, 100, 200));

        var action = Assert.Single(controller.Advance(observation)).ActionRaw.UnitCommand;

        Assert.Equal(16, action.AbilityId);
        Assert.True(action.TargetWorldSpacePos.X > 20);
        Assert.True(action.TargetWorldSpacePos.Y > 20);
    }

    [Fact]
    public void Advance_DoesNotToggleAnOverlordAlreadyGeneratingCreep()
    {
        var controller = new ZergOverlordCreepScreenController(16, 1692);
        var overlord = Unit(3, "Overlord", 27.5f, 27.5f, 200, 200) with
        {
            HasOrders = true,
            Orders = new[] { new UnitOrderObservationFacts(1692, null, null, null) }
        };
        var observation = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Unit(4, "Lair", 10, 10, 1500, 1500),
            Unit(2, "Zergling", 30, 30, 35, 35),
            overlord);

        Assert.Empty(controller.Advance(observation));
    }

    [Fact]
    public void Advance_DoesNotCommandeeringOverlordWithExternalOrders()
    {
        var controller = new ZergOverlordCreepScreenController(16, 1692);
        var scoutingOverlord = Unit(3, "Overlord", 20, 20, 200, 200) with
        {
            HasOrders = true,
            Orders = new[] { new UnitOrderObservationFacts(1, null, 80, 80) }
        };
        var observation = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Unit(4, "Lair", 10, 10, 1500, 1500),
            Unit(2, "Zergling", 30, 30, 35, 35),
            scoutingOverlord);

        Assert.Empty(controller.Advance(observation));
    }

    [Fact]
    public void Advance_DoesNotStackAnotherOverlordOnAnExistingCreepScreen()
    {
        var controller = new ZergOverlordCreepScreenController(16, 1692);
        var activeOverlord = Unit(3, "Overlord", 27.5f, 27.5f, 200, 200) with
        {
            HasOrders = true,
            Orders = new[] { new UnitOrderObservationFacts(1692, null, null, null) }
        };
        var observation = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Unit(4, "Lair", 10, 10, 1500, 1500),
            Unit(2, "Zergling", 30, 30, 35, 35),
            activeOverlord,
            Unit(5, "Overlord", 20, 20, 200, 200));

        Assert.Empty(controller.Advance(observation));
    }

    [Fact]
    public void Advance_SkipsOverlordClaimedByScoutDispatcherInSameFrame()
    {
        var controller = new ZergOverlordCreepScreenController(16, 1692);
        var observation = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Unit(4, "Lair", 10, 10, 1500, 1500),
            Unit(2, "Zergling", 30, 30, 35, 35),
            Unit(3, "Overlord", 20, 20, 200, 200),
            Unit(5, "Overlord", 27.5f, 27.5f, 200, 200));

        var action = Assert.Single(controller.Advance(observation, new HashSet<ulong> { 3 }))
            .ActionRaw.UnitCommand;

        Assert.Equal(5ul, Assert.Single(action.UnitTags));
    }

    private static NormalizedObservation Observation(params UnitObservationFacts[] units) =>
        ObservationAt(100, units);

    private static NormalizedObservation ObservationAt(uint gameLoop, params UnitObservationFacts[] units) =>
        new(gameLoop, 1, units, new HashSet<ulong>());

    private static UnitObservationFacts Unit(
        ulong tag, string kind, float x, float y, float health, float healthMax) =>
        new(tag, 1, kind, 1, UnitAlliance.Self, UnitVisibility.Visible,
            health, healthMax, 0, 0, 1, x, y, true, false, false,
            false, false, false, 100);
}
