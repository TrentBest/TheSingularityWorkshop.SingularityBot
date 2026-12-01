using SingularityBot.Behavior;
using Xunit;

namespace SingularityBot.Tests;

public sealed class WorkerRoleAssignmentPlannerTests
{
    private static readonly IReadOnlySet<string> RegisteredRoles =
        new HashSet<string>(StringComparer.Ordinal)
        {
            "role.forward-operations",
            "role.local-mining",
            "role.scout"
        };

    [Fact]
    public void AssignsReservationsByPriorityAndWorkerTagDeterministically()
    {
        var planner = new WorkerRoleAssignmentPlanner();
        var plan = new WorkerAllocationPlanDefinition
        {
            Reservations =
            [
                new WorkerRoleReservationDefinition("reserve-mining", "role.local-mining", 2, 10),
                new WorkerRoleReservationDefinition("reserve-forward", "role.forward-operations", 2, 50)
            ]
        };

        var assignments = planner.Reconcile(plan, [40UL, 10UL, 30UL, 20UL], [], RegisteredRoles, 100);

        Assert.Equal("role.forward-operations", assignments[10].RoleId);
        Assert.Equal("role.forward-operations", assignments[20].RoleId);
        Assert.Equal("role.local-mining", assignments[30].RoleId);
        Assert.Equal("role.local-mining", assignments[40].RoleId);
    }

    [Fact]
    public void RetainsExistingOwnershipAcrossObservationsAndFillsOnlyVacancies()
    {
        var planner = new WorkerRoleAssignmentPlanner();
        var plan = new WorkerAllocationPlanDefinition
        {
            Reservations =
            [
                new WorkerRoleReservationDefinition("reserve-scout", "role.scout", 2, 100)
            ]
        };

        var first = planner.Reconcile(plan, [10UL, 20UL, 30UL], [], RegisteredRoles, 100);
        var second = planner.Reconcile(plan, [10UL, 20UL, 30UL, 40UL], [], RegisteredRoles, 200);

        Assert.Equal(first[10].Generation, second[10].Generation);
        Assert.Equal(first[20].Generation, second[20].Generation);
        Assert.Equal(first[10].AssignedAtGameLoop, second[10].AssignedAtGameLoop);
        Assert.Equal(first[20].AssignedAtGameLoop, second[20].AssignedAtGameLoop);
        Assert.DoesNotContain(30UL, second.Keys);
        Assert.DoesNotContain(40UL, second.Keys);
    }

    [Fact]
    public void ReassignsWorkerSlotAfterExplicitWorkerDeath()
    {
        var planner = new WorkerRoleAssignmentPlanner();
        var plan = new WorkerAllocationPlanDefinition
        {
            Reservations =
            [
                new WorkerRoleReservationDefinition("reserve-forward", "role.forward-operations", 2, 50)
            ]
        };

        var first = planner.Reconcile(plan, [10UL, 20UL], [], RegisteredRoles, 100);
        var second = planner.Reconcile(plan, [10UL, 20UL, 30UL], [10UL], RegisteredRoles, 200);

        Assert.DoesNotContain(10UL, second.Keys);
        Assert.Contains(20UL, second.Keys);
        Assert.Contains(30UL, second.Keys);
        Assert.NotEqual(first[10].Generation, second[30].Generation);
    }

    [Fact]
    public void RejectsRoleIdsWithoutTrustedRuntimeRegistration()
    {
        var planner = new WorkerRoleAssignmentPlanner();
        var plan = new WorkerAllocationPlanDefinition
        {
            Reservations =
            [
                new WorkerRoleReservationDefinition("reserve-unknown", "role.execute-arbitrary-code", 1)
            ]
        };

        var error = Assert.Throws<InvalidOperationException>(() =>
            planner.Reconcile(plan, [10UL], [], RegisteredRoles, 100));

        Assert.Contains("not registered by a trusted runtime executor", error.Message);
        Assert.Empty(planner.Reconcile(
            new WorkerAllocationPlanDefinition(), [10UL], [], RegisteredRoles, 100));
    }

    [Fact]
    public void RebalancesWhenReservationCapacityIsReducedWithoutDuplicatingWorkers()
    {
        var planner = new WorkerRoleAssignmentPlanner();
        var initial = new WorkerAllocationPlanDefinition
        {
            Reservations =
            [
                new WorkerRoleReservationDefinition("reserve-forward", "role.forward-operations", 3, 50)
            ]
        };
        var reduced = new WorkerAllocationPlanDefinition
        {
            Reservations =
            [
                new WorkerRoleReservationDefinition("reserve-forward", "role.forward-operations", 1, 50)
            ]
        };

        planner.Reconcile(initial, [10UL, 20UL, 30UL], [], RegisteredRoles, 100);
        var assignments = planner.Reconcile(reduced, [10UL, 20UL, 30UL], [], RegisteredRoles, 200);

        Assert.Single(assignments);
        Assert.Equal("role.forward-operations", assignments[10].RoleId);
    }
}
