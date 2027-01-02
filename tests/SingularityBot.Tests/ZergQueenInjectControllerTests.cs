using SingularityBot.Behavior;
using SingularityBot.Observation;
using Xunit;

namespace SingularityBot.Tests;

public sealed class ZergQueenInjectControllerTests
{
    [Fact]
    public void Advance_SubmitsInjectToCompletedTownHallWithAvailableQueen()
    {
        var controller = new ZergQueenInjectController(251, 5);
        var actions = controller.Advance(Observation(
            Queen(10, energy: 50),
            TownHall(20, "Hatchery")));

        var command = Assert.Single(actions).ActionRaw.UnitCommand;
        Assert.Equal(251, command.AbilityId);
        Assert.Equal(new ulong[] { 10 }, command.UnitTags);
        Assert.Equal((ulong)20, command.TargetUnitTag);
        Assert.Equal("InjectSubmitted", controller.State);
        Assert.True(controller.HasPendingAction);
    }

    [Fact]
    public void Advance_WaitsForObservedInjectBuffAfterAcceptedAction()
    {
        var controller = new ZergQueenInjectController(251, 5);
        controller.Advance(Observation(Queen(10, 50), TownHall(20, "Hatchery")));
        controller.OnActionResult(SC2APIProtocol.ActionResult.Success, 100);

        Assert.Empty(controller.Advance(Observation(Queen(10, 25), TownHall(20, "Hatchery"), loop: 110)));
        Assert.True(controller.HasPendingAction);
        Assert.Equal("AwaitingInjectBuff", controller.State);

        Assert.Empty(controller.Advance(Observation(
            Queen(10, 25), TownHall(20, "Hatchery", buffIds: new uint[] { 5 }), loop: 120)));
        Assert.False(controller.HasPendingAction);
        Assert.Equal("InjectObserved", controller.State);
    }

    [Fact]
    public void Advance_DoesNotInjectTownHallAlreadyCarryingInjectBuff()
    {
        var controller = new ZergQueenInjectController(251, 5);

        var actions = controller.Advance(Observation(
            Queen(10, 50),
            TownHall(20, "Hatchery", buffIds: new uint[] { 5 })));

        Assert.Empty(actions);
        Assert.Equal("AllCompletedTownHallsInjected", controller.State);
    }

    [Fact]
    public void Advance_RequiresCapturedEnergyAndAnAvailableQueen()
    {
        var controller = new ZergQueenInjectController(251, 5);

        Assert.Empty(controller.Advance(Observation(
            Queen(10, 24), TownHall(20, "Hatchery"))));
        Assert.Equal("WaitingForQueenEnergyOrAvailability", controller.State);

        Assert.Empty(controller.Advance(Observation(
            Queen(10, 50, hasOrders: true), TownHall(20, "Hatchery"), loop: 1)));
        Assert.Equal("WaitingForQueenEnergyOrAvailability", controller.State);
    }

    private static NormalizedObservation Observation(
        params UnitObservationFacts[] units) => Observation(units, 0);

    private static NormalizedObservation Observation(
        UnitObservationFacts[] units, uint loop) =>
        new(loop, 1, units, new HashSet<ulong>());

    private static UnitObservationFacts Queen(ulong tag, float energy, bool hasOrders = false) =>
        new(tag, 1, "Queen", 1, UnitAlliance.Self, UnitVisibility.Visible,
            175, 175, 0, 0, 1, 10, 10, true, false, hasOrders,
            false, false, false, 0)
        {
            Energy = energy,
            Orders = hasOrders
                ? new[] { new UnitOrderObservationFacts(16, null, null, null) }
                : Array.Empty<UnitOrderObservationFacts>()
        };

    private static UnitObservationFacts TownHall(
        ulong tag, string kind, uint[]? buffIds = null) =>
        new(tag, 86, kind, 1, UnitAlliance.Self, UnitVisibility.Visible,
            1500, 1500, 0, 0, 1, 12, 12, true,
            false, false, false, false, false, 0)
        {
            BuffIds = (buffIds ?? Array.Empty<uint>()).ToHashSet()
        };
}
