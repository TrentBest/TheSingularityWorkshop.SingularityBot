using SingularityBot.Behavior;
using SingularityBot.Observation;
using SingularityBot.Spatial;
using Xunit;

namespace SingularityBot.Tests;

public sealed class WorkerScoutCoordinatorTests
{
    [Fact]
    public void ScoutUsesOnlySupplementalWorkerAndVisitsEveryOpponentSpawnCandidate()
    {
        var workerAssignments = new WorkerResourceAssignmentPlanner();
        var board = new AdvisorJobBoard();
        var coordinator = new WorkerScoutCoordinator();
        var map = new SpatialMap(
            new MapBounds(0, 0, 100, 100),
            new MapSpawnState(
                new MapPoint(10, 10),
                new[]
                {
                    new StartLocationCandidate("friendly", new MapPoint(10, 10)),
                    new StartLocationCandidate("opponent-a", new MapPoint(80, 10)),
                    new StartLocationCandidate("opponent-b", new MapPoint(80, 80))
                },
                friendlyCandidateId: "friendly"));

        var firstObservation = Snapshot(100,
            Fact(1, "CommandCenter", UnitAlliance.Self, 10, 10),
            Fact(10, "SCV", UnitAlliance.Self, 12, 10),
            Fact(11, "SCV", UnitAlliance.Self, 13, 10),
            Fact(20, "MineralField750", UnitAlliance.Neutral, 16, 10));
        var assignments = workerAssignments.Reconcile(firstObservation);
        var supplementalTag = Assert.Single(assignments.Values.Where(item => item.IsSupplementalWorker)).WorkerTag;

        coordinator.Reconcile(firstObservation, map, assignments, workerAssignments, board);

        Assert.Equal(supplementalTag, coordinator.WorkerTag);
        Assert.Equal("Searching", coordinator.Status);
        Assert.Equal(1, coordinator.TargetIndex);
        Assert.Equal(2, coordinator.TargetCount);
        Assert.Equal(new MapPoint(80, 10), coordinator.CurrentTarget);
        Assert.True(workerAssignments.IsReserved(supplementalTag));
        var firstPosting = Assert.Single(board.GetActive(100));
        Assert.Equal(WorkerScoutCoordinator.JobId, firstPosting.Id);
        Assert.Equal("80,10", firstPosting.Target);
        Assert.Equal(supplementalTag.ToString(), firstPosting.Constraints!["unitTag"]);
        Assert.Equal("true", firstPosting.Constraints["requiresEmptyCargo"]);

        var atFirstCandidate = Snapshot(110,
            Fact(1, "CommandCenter", UnitAlliance.Self, 10, 10),
            Fact(10, "SCV", UnitAlliance.Self, 12, 10),
            Fact(11, "SCV", UnitAlliance.Self, 80, 10),
            Fact(20, "MineralField750", UnitAlliance.Neutral, 16, 10));
        assignments = workerAssignments.Reconcile(atFirstCandidate);
        coordinator.Reconcile(atFirstCandidate, map, assignments, workerAssignments, board);

        Assert.Equal("80,80", Assert.Single(board.GetActive(110)).Target);
        Assert.Equal(2, coordinator.TargetIndex);
        Assert.Equal(new MapPoint(80, 80), coordinator.CurrentTarget);
        Assert.True(workerAssignments.IsReserved(supplementalTag));

        var atSecondCandidate = Snapshot(120,
            Fact(1, "CommandCenter", UnitAlliance.Self, 10, 10),
            Fact(10, "SCV", UnitAlliance.Self, 12, 10),
            Fact(11, "SCV", UnitAlliance.Self, 80, 80),
            Fact(20, "MineralField750", UnitAlliance.Neutral, 16, 10));
        assignments = workerAssignments.Reconcile(atSecondCandidate);
        coordinator.Reconcile(atSecondCandidate, map, assignments, workerAssignments, board);

        Assert.False(coordinator.IsAssigned);
        Assert.Equal("Idle", coordinator.Status);
        Assert.Equal(0, coordinator.TargetIndex);
        Assert.Null(coordinator.CurrentTarget);
        Assert.False(workerAssignments.IsReserved(supplementalTag));
        Assert.True(workerAssignments.TryGet(supplementalTag, out _));
        Assert.Empty(board.GetActive(120));
    }

    [Fact]
    public void ScoutWaitsUntilReservedWorkerHasReturnedCarriedResources()
    {
        var map = new SpatialMap(
            new MapBounds(0, 0, 100, 100),
            new MapSpawnState(
                new MapPoint(10, 10),
                new[]
                {
                    new StartLocationCandidate("friendly", new MapPoint(10, 10)),
                    new StartLocationCandidate("opponent-a", new MapPoint(80, 10)),
                    new StartLocationCandidate("opponent-b", new MapPoint(80, 80))
                },
                friendlyCandidateId: "friendly"));
        var board = new AdvisorJobBoard();
        board.Upsert(AdvisorDomain.Intelligence, WorkerScoutCoordinator.JobId,
            StrategicJobKind.Scout, "80,10", 1, 75, 100,
            constraints: new Dictionary<string, string>
            {
                ["unitTag"] = "11",
                ["requiresEmptyCargo"] = "true"
            });
        var observation = Snapshot(100,
            Fact(11, "SCV", UnitAlliance.Self, 20, 20, hasCargo: true));
        
        var decision = Assert.Single(new StrategicPlanner().Evaluate(board, 100, observation, map));

        Assert.False(decision.IsAccepted);
        Assert.Contains("still carrying resources", decision.Reason);
    }

    private static NormalizedObservation Snapshot(uint loop, params UnitObservationFacts[] units) =>
        new(loop, 1, units, new HashSet<ulong>());

    private static UnitObservationFacts Fact(
        ulong tag, string kind, UnitAlliance alliance, float x, float y, bool hasCargo = false) =>
        new(tag, 1, kind, alliance == UnitAlliance.Self ? 1 : 0, alliance,
            UnitVisibility.Visible, 45, 45, 0, 0, 1, x, y,
            true, hasCargo, false, false, false, false, 100);
}
