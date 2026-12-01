using System.Globalization;
using SingularityBot.Observation;
using SingularityBot.Spatial;

namespace SingularityBot.Behavior;

/// <summary>
/// Owns the lifecycle of one adaptive worker scout. Only supplemental mineral
/// workers are eligible, so primary mineral coverage and every already-reserved
/// construction, gas, or control worker remain untouched.
/// </summary>
public sealed class WorkerScoutCoordinator
{
    public const string JobId = "scout:worker-spawn-search";
    private const float ArrivalRadiusSquared = 2.25f;
    private ulong? _workerTag;
    private int _targetIndex;
    private int _targetCount;
    private MapPoint? _currentTarget;

    public ulong? WorkerTag => _workerTag;
    public bool IsAssigned => _workerTag.HasValue;
    public string Status => IsAssigned ? "Searching" : "Idle";
    public int TargetIndex => IsAssigned ? _targetIndex + 1 : 0;
    public int TargetCount => IsAssigned ? _targetCount : 0;
    public MapPoint? CurrentTarget => _currentTarget;

    public void Reconcile(
        NormalizedObservation observation,
        SpatialMap map,
        IReadOnlyDictionary<ulong, WorkerResourceAssignment> assignments,
        WorkerResourceAssignmentPlanner workerAssignments,
        AdvisorJobBoard board)
    {
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(assignments);
        ArgumentNullException.ThrowIfNull(workerAssignments);
        ArgumentNullException.ThrowIfNull(board);

        if (map is null || map.SpawnState.FriendlyCandidateId is null ||
            map.SpawnState.ResolvedEnemyStart.HasValue ||
            map.SpawnState.OpponentCandidates.Count == 0)
        {
            Release(workerAssignments, board);
            return;
        }

        var candidates = map.SpawnState.OpponentCandidates;
        _targetCount = candidates.Count;
        if (_workerTag is ulong activeTag)
        {
            if (observation.DeadUnitTags.Contains(activeTag))
            {
                Release(workerAssignments, board);
                return;
            }

            var activeWorker = observation.Units.FirstOrDefault(unit => unit.Tag == activeTag);
            if (activeWorker is not null &&
                activeWorker.IsLiveVisible &&
                !activeWorker.UnitKind.Equals("SCV", StringComparison.OrdinalIgnoreCase))
            {
                Release(workerAssignments, board);
                return;
            }

            if (activeWorker is { IsLiveVisible: true, HasPosition: true })
            {
                var target = candidates[Math.Min(_targetIndex, candidates.Count - 1)].Position;
                var position = new MapPoint(activeWorker.PositionX, activeWorker.PositionY);
                if (position.DistanceSquaredTo(target) <= ArrivalRadiusSquared)
                {
                    _targetIndex++;
                    if (_targetIndex >= candidates.Count)
                    {
                        Release(workerAssignments, board);
                        return;
                    }
                }
            }

            Publish(board, observation.GameLoop, candidates[Math.Min(_targetIndex, candidates.Count - 1)].Position);
            return;
        }

        if (assignments.Count == 0)
        {
            board.Withdraw(AdvisorDomain.Intelligence, JobId);
            return;
        }

        // Only the second-or-later worker on a mineral patch is eligible. All
        // active role reservations have already been removed from this snapshot.
        var eligible = assignments.Values
            .Where(assignment => assignment.IsSupplementalWorker)
            .Select(assignment => observation.Units.FirstOrDefault(unit =>
                unit.Tag == assignment.WorkerTag &&
                unit.Alliance == UnitAlliance.Self &&
                unit.IsLiveVisible &&
                unit.HasPosition &&
                unit.UnitKind.Equals("SCV", StringComparison.OrdinalIgnoreCase) &&
                !unit.HasCargo &&
                !observation.DeadUnitTags.Contains(unit.Tag)))
            .Where(unit => unit is not null)
            .OrderBy(unit => DistanceSquared(
                unit!.PositionX, unit.PositionY,
                candidates[0].Position.X, candidates[0].Position.Y))
            .ThenBy(unit => unit!.Tag)
            .ToArray();

        var primaryMiningWorkers = assignments.Values.Count(assignment => !assignment.IsSupplementalWorker);
        var decision = WorkerScoutPolicy.Evaluate(new WorkerScoutAssessment(
            WorkerScoutMode.WhenInformationIsMissing,
            assignments.Count,
            primaryMiningWorkers,
            OpponentStartKnown: false,
            ThreatInformationNeeded: false,
            MapHasMultipleStartLocations: candidates.Count > 0,
            ScoutAlreadyAssigned: false));

        if (decision != WorkerScoutDecision.AssignScout || eligible.Length == 0)
        {
            board.Withdraw(AdvisorDomain.Intelligence, JobId);
            return;
        }

        _workerTag = eligible[0]!.Tag;
        _targetIndex = 0;
        _currentTarget = candidates[0].Position;
        workerAssignments.Reserve(_workerTag.Value);
        Publish(board, observation.GameLoop, candidates[0].Position);
    }

    private void Publish(AdvisorJobBoard board, uint gameLoop, MapPoint target)
    {
        _currentTarget = target;
        board.Upsert(
            AdvisorDomain.Intelligence,
            JobId,
            StrategicJobKind.Scout,
            string.Concat(
                target.X.ToString("R", CultureInfo.InvariantCulture), ",",
                target.Y.ToString("R", CultureInfo.InvariantCulture)),
            quantity: 1,
            priority: 75,
            gameLoop: gameLoop,
            constraints: new Dictionary<string, string>
            {
                ["unitTag"] = _workerTag!.Value.ToString(CultureInfo.InvariantCulture),
                ["requiresEmptyCargo"] = "true"
            });
    }

    private void Release(WorkerResourceAssignmentPlanner workerAssignments, AdvisorJobBoard board)
    {
        if (_workerTag is ulong tag)
            workerAssignments.Unreserve(tag);
        _workerTag = null;
        _targetIndex = 0;
        _targetCount = 0;
        _currentTarget = null;
        board.Withdraw(AdvisorDomain.Intelligence, JobId);
    }

    private static double DistanceSquared(float x1, float y1, float x2, float y2)
    {
        var dx = x1 - x2;
        var dy = y1 - y2;
        return (double)dx * dx + (double)dy * dy;
    }
}
