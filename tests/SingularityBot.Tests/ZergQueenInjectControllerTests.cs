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

        Assert.Empty(controller.Advance(Observation(110, Queen(10, 25), TownHall(20, "Hatchery"))));
        Assert.True(controller.HasPendingAction);
        Assert.Equal("AwaitingInjectBuff", controller.State);

        Assert.Empty(controller.Advance(Observation(120, Queen(10, 25), TownHall(20, "Hatchery", buffIds: new uint[] { 5 }))));
        Assert.False(controller.HasPendingAction);
        Assert.Equal("InjectObserved", controller.State);
    }

    [Fact]
    public void DuplicateContradictoryResult_CannotRevokeAcceptedInject()
    {
        var controller = new ZergQueenInjectController(251, 5);
        controller.Advance(Observation(Queen(10, 50), TownHall(20, "Hatchery")));
        controller.OnActionResult(SC2APIProtocol.ActionResult.Success, 100);

        controller.OnActionResult(SC2APIProtocol.ActionResult.NotEnoughEnergy, 101);

        Assert.True(controller.HasPendingAction);
        Assert.Equal("InjectAcceptedAwaitingBuff", controller.State);
        Assert.Empty(controller.Advance(Observation(132, Queen(10, 25), TownHall(20, "Hatchery"))));
        Assert.True(controller.HasPendingAction);
    }

    [Fact]
    public void MissingPendingTarget_ClearsInjectWithoutSubmittingAnotherCommand()
    {
        var controller = new ZergQueenInjectController(251, 5);
        Assert.Single(controller.Advance(Observation(100, Queen(10, 50), TownHall(20, "Hatchery"))));

        Assert.Empty(controller.Advance(Observation(110)));

        Assert.False(controller.HasPendingAction);
        Assert.Equal("PendingInjectTargetLost", controller.State);
    }

    [Fact]
    public void ObservedInjectOrderSupersedesLaterContradictoryActionResult()
    {
        var controller = new ZergQueenInjectController(251, 5);
        Assert.Single(controller.Advance(Observation(100, Queen(10, 50), TownHall(20, "Hatchery"))));
        var actionId = controller.PendingActionId;

        Assert.Empty(controller.Advance(Observation(110,
            Queen(10, 25, hasOrders: true, orderAbilityId: 251, targetUnitTag: 20),
            TownHall(20, "Hatchery"))));
        Assert.Equal("InjectOrderObserved", controller.State);

        controller.OnActionResult(SC2APIProtocol.ActionResult.NotEnoughEnergy, 111, actionId);

        Assert.True(controller.HasPendingAction);
        Assert.Equal("InjectOrderObserved", controller.State);
    }

    [Fact]
    public void LateResultFromTimedOutInject_CannotRejectNewSubmission()
    {
        var controller = new ZergQueenInjectController(251, 5);
        Assert.Single(controller.Advance(Observation(100, Queen(10, 50), TownHall(20, "Hatchery"))));
        var staleActionId = controller.PendingActionId;

        Assert.Empty(controller.Advance(Observation(324, Queen(10, 50), TownHall(20, "Hatchery"))));
        Assert.Single(controller.Advance(Observation(356, Queen(10, 50), TownHall(20, "Hatchery"))));
        var currentActionId = controller.PendingActionId;

        Assert.NotEqual(staleActionId, currentActionId);
        controller.OnActionResult(SC2APIProtocol.ActionResult.NotEnoughEnergy, 357, staleActionId);

        Assert.True(controller.HasPendingAction);
        Assert.Equal("InjectSubmitted", controller.State);
        controller.OnActionResult(SC2APIProtocol.ActionResult.Success, 358, currentActionId);
        Assert.Equal("InjectAcceptedAwaitingBuff", controller.State);
    }

    [Fact]
    public void RejectedInject_UsesShortRetryDelayAndDoesNotResubmitImmediately()
    {
        var controller = new ZergQueenInjectController(251, 5);
        controller.Advance(Observation(Queen(10, 50), TownHall(20, "Hatchery")));
        controller.OnActionResult(SC2APIProtocol.ActionResult.NotEnoughEnergy, 100);

        Assert.False(controller.HasPendingAction);
        Assert.Empty(controller.Advance(Observation(131, Queen(10, 50), TownHall(20, "Hatchery"))));
        Assert.Single(controller.Advance(Observation(132, Queen(10, 50), TownHall(20, "Hatchery"))));
    }

    [Fact]
    public void MissingActionResult_HoldsOneInjectUntilObservationTimeout()
    {
        var controller = new ZergQueenInjectController(251, 5);
        Assert.Single(controller.Advance(Observation(100, Queen(10, 50), TownHall(20, "Hatchery"))));

        Assert.Empty(controller.Advance(Observation(324, Queen(10, 50), TownHall(20, "Hatchery"))));
        Assert.False(controller.HasPendingAction);
        Assert.Equal("InjectResolutionTimedOut", controller.State);

        Assert.Empty(controller.Advance(Observation(355, Queen(10, 50), TownHall(20, "Hatchery"))));
        Assert.Single(controller.Advance(Observation(356, Queen(10, 50), TownHall(20, "Hatchery"))));
    }

    [Fact]
    public void Advance_SerializesInjectsAcrossMultipleTownHalls()
    {
        var controller = new ZergQueenInjectController(251, 5);
        var first = controller.Advance(Observation(
            Queen(10, 75), TownHall(20, "Hatchery"), TownHall(30, "Lair")));

        Assert.Single(first);
        Assert.Equal((ulong)20, first[0].ActionRaw.UnitCommand.TargetUnitTag);

        controller.OnActionResult(SC2APIProtocol.ActionResult.Success, 100);
        Assert.Empty(controller.Advance(Observation(110,
            Queen(10, 50), TownHall(20, "Hatchery"), TownHall(30, "Lair"))));
        Assert.True(controller.HasPendingAction);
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

        Assert.Empty(controller.Advance(Observation(1, Queen(10, 50, hasOrders: true), TownHall(20, "Hatchery"))));
        Assert.Equal("WaitingForQueenEnergyOrAvailability", controller.State);
    }

    [Fact]
    public void Dispose_PreventsFurtherCommandsAndIgnoresLateActionResults()
    {
        var controller = new ZergQueenInjectController(251, 5);
        Assert.Single(controller.Advance(Observation(Queen(10, 50), TownHall(20, "Hatchery"))));
        var actionId = controller.PendingActionId;

        controller.Dispose();
        controller.OnActionResult(SC2APIProtocol.ActionResult.Success, 101, actionId);

        Assert.Empty(controller.Advance(Observation(102, Queen(10, 50), TownHall(20, "Hatchery"))));
        Assert.False(controller.HasPendingAction);
        Assert.Equal("Disposed", controller.State);
        controller.Dispose(); // teardown is deliberately idempotent
    }

    private static NormalizedObservation Observation(
        params UnitObservationFacts[] units) => Observation(0, units);

    private static NormalizedObservation Observation(
        uint loop, params UnitObservationFacts[] units) =>
        new(loop, 1, units, new HashSet<ulong>());

    private static UnitObservationFacts Queen(ulong tag, float energy, bool hasOrders = false,
        uint orderAbilityId = 16, ulong? targetUnitTag = null) =>
        new(tag, 1, "Queen", 1, UnitAlliance.Self, UnitVisibility.Visible,
            175, 175, 0, 0, 1, 10, 10, true, false, hasOrders,
            false, false, false, 0)
        {
            Energy = energy,
            Orders = hasOrders
                ? new[] { new UnitOrderObservationFacts(orderAbilityId, targetUnitTag, null, null) }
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
