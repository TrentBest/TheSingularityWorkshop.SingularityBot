using SC2APIProtocol;
using SingularityBot.Behavior;
using SingularityBot.Observation;
using Xunit;

namespace SingularityBot.Tests;

public sealed class ZergQueenInjectControllerTests
{
    [Fact]
    public void Advance_AssignsOneStationaryInjectorAndTargetsTheMainHatchery()
    {
        var controller = new ZergQueenInjectController(251);
        var opening = Observation(
            Unit(1, "Hatchery", 10, 10),
            Queen(2, 12, 10, 25));

        var command = Assert.Single(controller.Advance(opening, 1)).ActionRaw.UnitCommand;

        Assert.Equal(251, command.AbilityId);
        Assert.Equal(2ul, Assert.Single(command.UnitTags));
        Assert.Equal(1ul, command.TargetUnitTag);
        Assert.Equal(2ul, controller.InjectorQueenTag);
        Assert.Equal("InjectSubmitted", controller.State);
    }

    [Fact]
    public void Advance_InjectsAgainAsSoonAsTheQueenReachesTwentyFiveEnergy()
    {
        var controller = new ZergQueenInjectController(251);
        var ready = Observation(Unit(1, "Hatchery", 10, 10), Queen(2, 12, 10, 75));
        Assert.Single(controller.Advance(ready, 1));

        var accepted = new ResponseAction();
        accepted.Result.Add(ActionResult.Success);
        controller.OnActionResult(accepted);

        var spent = Observation(Unit(1, "Hatchery", 10, 10), Queen(2, 12, 10, 50));
        Assert.Empty(controller.Advance(spent, 1));
        Assert.Equal("InjectEnergySpentAwaitingRecharge", controller.State);

        Assert.Empty(controller.Advance(
            Observation(Unit(1, "Hatchery", 10, 10), Queen(2, 12, 10, 24)), 1));

        var recharged = Observation(Unit(1, "Hatchery", 10, 10), Queen(2, 12, 10, 25));
        var next = Assert.Single(controller.Advance(recharged, 1)).ActionRaw.UnitCommand;
        Assert.Equal(2ul, Assert.Single(next.UnitTags));
        Assert.Equal(1ul, next.TargetUnitTag);
    }

    [Fact]
    public void Advance_AssignsAndInjectsASeparateQueenAtEveryCompletedTownHall()
    {
        var controller = new ZergQueenInjectController(251);
        var opening = Observation(
            Unit(1, "Hatchery", 10, 10),
            Unit(4, "Hatchery", 50, 50),
            Queen(2, 11, 10, 25),
            Queen(3, 49, 50, 25),
            Queen(5, 30, 30, 75));

        var mainInject = Assert.Single(controller.Advance(opening, 1)).ActionRaw.UnitCommand;
        Assert.Equal(2ul, Assert.Single(mainInject.UnitTags));
        Assert.Equal(1ul, mainInject.TargetUnitTag);

        var accepted = new ResponseAction();
        accepted.Result.Add(ActionResult.Success);
        controller.OnActionResult(accepted);

        var naturalInject = Assert.Single(controller.Advance(
            Observation(
                Unit(1, "Hatchery", 10, 10),
                Unit(4, "Hatchery", 50, 50),
                Queen(2, 11, 10, 0),
                Queen(3, 49, 50, 25),
                Queen(5, 30, 30, 75)),
            1)).ActionRaw.UnitCommand;

        Assert.Equal(3ul, Assert.Single(naturalInject.UnitTags));
        Assert.Equal(4ul, naturalInject.TargetUnitTag);
        Assert.Contains(2ul, controller.InjectorQueenTags);
        Assert.Contains(3ul, controller.InjectorQueenTags);
        Assert.Equal(2ul, controller.InjectorQueenTag);
    }

    [Fact]
    public void Advance_DoesNotInjectUntilTheQueenHasTwentyFiveEnergy()
    {
        var controller = new ZergQueenInjectController(251);
        var lowEnergy = Observation(Unit(1, "Hatchery", 10, 10), Queen(2, 12, 10, 24));

        Assert.Empty(controller.Advance(lowEnergy, 1));
        Assert.Equal("InjectQueenRecharging", controller.State);
    }

    [Fact]
    public void Advance_KeepsTheFirstAssignedQueenAsTheOnlyInjector()
    {
        var controller = new ZergQueenInjectController(251);
        var opening = Observation(
            Unit(1, "Hatchery", 10, 10),
            Queen(2, 12, 10, 25),
            Queen(3, 30, 20, 100));

        var first = Assert.Single(controller.Advance(opening, 1)).ActionRaw.UnitCommand;
        Assert.Equal(2ul, Assert.Single(first.UnitTags));

        var accepted = new ResponseAction();
        accepted.Result.Add(ActionResult.Success);
        controller.OnActionResult(accepted);

        var later = Observation(
            Unit(1, "Hatchery", 10, 10),
            Queen(2, 12, 10, 0),
            Queen(3, 30, 20, 100));
        Assert.Empty(controller.Advance(later, 1));
        Assert.Equal(2ul, controller.InjectorQueenTag);
    }


    [Fact]
    public void Advance_ReassignsInjectionImmediatelyWhenTheAssignedQueenDies()
    {
        var controller = new ZergQueenInjectController(251);
        var opening = Observation(
            Unit(1, "Hatchery", 10, 10),
            Queen(2, 12, 10, 25),
            Queen(3, 14, 10, 50));

        Assert.Single(controller.Advance(opening, 1));
        Assert.Equal(2ul, controller.InjectorQueenTag);

        var replacement = new NormalizedObservation(
            100, 1,
            new[]
            {
                Unit(1, "Hatchery", 10, 10),
                Queen(3, 14, 10, 50)
            },
            new HashSet<ulong> { 2 });
        var command = Assert.Single(controller.Advance(replacement, 1)).ActionRaw.UnitCommand;

        Assert.Equal(3ul, Assert.Single(command.UnitTags));
        Assert.Equal(1ul, command.TargetUnitTag);
        Assert.Equal(3ul, controller.InjectorQueenTag);
    }

    private static NormalizedObservation Observation(params UnitObservationFacts[] units) =>
        new(100, 1, units, new HashSet<ulong>());

    private static UnitObservationFacts Unit(ulong tag, string kind, float x, float y) =>
        new(tag, 1, kind, 1, UnitAlliance.Self, UnitVisibility.Visible,
            1000, 1000, 0, 0, 1, x, y, true,
            false, false, false, false, false, 100);

    private static UnitObservationFacts Queen(ulong tag, float x, float y, float energy) =>
        new(tag, 1, "Queen", 1, UnitAlliance.Self, UnitVisibility.Visible,
            175, 175, 0, 0, 1, x, y, true,
            false, false, false, false, false, 100)
        {
            Energy = energy
        };
}
