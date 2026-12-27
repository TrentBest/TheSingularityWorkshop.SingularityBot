using SingularityBot.Behavior;
using SingularityBot.Observation;
using Xunit;

namespace SingularityBot.Tests;

public sealed class ZergGasWorkerAssignmentControllerTests
{
    [Fact]
    public void Advance_AssignsThreeMineralWorkersToCompletedExtractor()
    {
        var planner = new WorkerResourceAssignmentPlanner();
        var controller = new ZergGasWorkerAssignmentController();
        var opening = Observation(100,
            Unit(1, 86, "Hatchery", UnitAlliance.Self, 20, 20, 1),
            Unit(10, 341, "MineralField", UnitAlliance.Neutral, 27, 20, 1),
            Unit(11, 341, "MineralField", UnitAlliance.Neutral, 27, 22, 1),
            Unit(12, 341, "MineralField", UnitAlliance.Neutral, 27, 24, 1),
            Unit(20, 104, "Drone", UnitAlliance.Self, 22, 20, 1),
            Unit(21, 104, "Drone", UnitAlliance.Self, 22, 21, 1),
            Unit(22, 104, "Drone", UnitAlliance.Self, 22, 22, 1),
            Unit(23, 104, "Drone", UnitAlliance.Self, 22, 23, 1),
            Unit(30, 88, "Extractor", UnitAlliance.Self, 16, 20, 1));
        var mineralAssignments = planner.Reconcile(opening);

        var actions = controller.Advance(opening, mineralAssignments, planner, 1);

        Assert.Equal(3, actions.Count);
        Assert.All(actions, action =>
        {
            Assert.Equal(1, action.ActionRaw.UnitCommand.AbilityId);
            Assert.Equal(30ul, action.ActionRaw.UnitCommand.TargetUnitTag);
        });
        Assert.Equal(3, controller.ManagedWorkerTags.Count);
        Assert.Equal(1, planner.Count);
    }

    [Fact]
    public void Advance_RespectsManualOrdersAndReleasesOverriddenGasWorkers()
    {
        var planner = new WorkerResourceAssignmentPlanner();
        var controller = new ZergGasWorkerAssignmentController();
        var opening = Observation(100,
            Unit(1, 86, "Hatchery", UnitAlliance.Self, 20, 20, 1),
            Unit(10, 341, "MineralField", UnitAlliance.Neutral, 27, 20, 1),
            Unit(11, 341, "MineralField", UnitAlliance.Neutral, 27, 22, 1),
            Unit(12, 341, "MineralField", UnitAlliance.Neutral, 27, 24, 1),
            Unit(20, 104, "Drone", UnitAlliance.Self, 22, 20, 1),
            Unit(21, 104, "Drone", UnitAlliance.Self, 22, 21, 1),
            Unit(22, 104, "Drone", UnitAlliance.Self, 22, 22, 1),
            Unit(23, 104, "Drone", UnitAlliance.Self, 22, 23, 1),
            Unit(30, 88, "Extractor", UnitAlliance.Self, 16, 20, 1));
        var assignments = planner.Reconcile(opening);
        controller.Advance(opening, assignments, planner, 1);

        var gasObservation = Observation(110,
            Unit(1, 86, "Hatchery", UnitAlliance.Self, 20, 20, 1),
            Unit(10, 341, "MineralField", UnitAlliance.Neutral, 27, 20, 1),
            Unit(11, 341, "MineralField", UnitAlliance.Neutral, 27, 22, 1),
            Unit(12, 341, "MineralField", UnitAlliance.Neutral, 27, 24, 1),
            Unit(20, 104, "Drone", UnitAlliance.Self, 22, 20, 1) with
            {
                HasOrders = true,
                Orders = new[] { new UnitOrderObservationFacts(1, 30, null, null) }
            },
            Unit(21, 104, "Drone", UnitAlliance.Self, 22, 21, 1) with
            {
                HasOrders = true,
                Orders = new[] { new UnitOrderObservationFacts(1, 30, null, null) }
            },
            Unit(22, 104, "Drone", UnitAlliance.Self, 22, 22, 1) with
            {
                HasOrders = true,
                Orders = new[] { new UnitOrderObservationFacts(1, 30, null, null) }
            },
            Unit(23, 104, "Drone", UnitAlliance.Self, 22, 23, 1),
            Unit(30, 88, "Extractor", UnitAlliance.Self, 16, 20, 1));
        assignments = planner.Reconcile(gasObservation);
        Assert.Empty(controller.Advance(gasObservation, assignments, planner, 1));
        Assert.Equal(3, controller.ManagedWorkerTags.Count);

        var returning = gasObservation.Units.Select(unit => unit.Tag == 20
            ? unit with
            {
                HasCargo = true,
                Orders = new[] { new UnitOrderObservationFacts(3667, 1, null, null) }
            }
            : unit).ToArray();
        var returnObservation = Observation(115, returning);
        assignments = planner.Reconcile(returnObservation);
        Assert.Empty(controller.Advance(returnObservation, assignments, planner, 1));
        Assert.Equal(3, controller.ManagedWorkerTags.Count);

        var overridden = gasObservation.Units.Select(unit => unit.Tag == 20
            ? unit with
            {
                Orders = new[] { new UnitOrderObservationFacts(16, null, 40, 40) }
            }
            : unit).ToArray();
        var overrideObservation = Observation(120, overridden);
        assignments = planner.Reconcile(overrideObservation);
        Assert.Empty(controller.Advance(overrideObservation, assignments, planner, 1));
        Assert.Equal(2, controller.ManagedWorkerTags.Count);
        Assert.True(planner.TryGet(20, out _));

        // A deliberate pullback suppresses automatic replacement on later frames.
        var stillOverridden = Observation(125, overridden);
        assignments = planner.Reconcile(stillOverridden);
        Assert.Empty(controller.Advance(stillOverridden, assignments, planner, 1));
        Assert.Equal(2, controller.ManagedWorkerTags.Count);

        // The player can resume gas saturation by manually assigning another Drone.
        var manuallyRestored = overridden.Select(unit => unit.Tag == 23
            ? unit with
            {
                HasOrders = true,
                Orders = new[] { new UnitOrderObservationFacts(1, 30, null, null) }
            }
            : unit).ToArray();
        var restoredObservation = Observation(130, manuallyRestored);
        assignments = planner.Reconcile(restoredObservation);
        Assert.Empty(controller.Advance(restoredObservation, assignments, planner, 1));
        Assert.Equal(2, controller.ManagedWorkerTags.Count);
    }

    private static NormalizedObservation Observation(uint loop, params UnitObservationFacts[] units) =>
        new(loop, 1, units, new HashSet<ulong>());

    private static UnitObservationFacts Unit(
        ulong tag, uint typeId, string kind, UnitAlliance alliance,
        float x, float y, float progress) =>
        new(tag, typeId, kind, 1, alliance, UnitVisibility.Visible,
            100, 100, 0, 0, progress, x, y, true,
            false, false, false, false, false, 100);
}
