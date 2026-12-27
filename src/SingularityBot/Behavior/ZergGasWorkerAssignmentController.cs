using SC2APIProtocol;
using SingularityBot.Observation;

namespace SingularityBot.Behavior;

/// <summary>
/// Maintains up to three Drones on each completed Extractor in Mimic sessions.
/// Existing player orders are respected; only idle or mineral-gathering Drones
/// already owned by the shared worker allocator may be reassigned to gas.
/// </summary>
public sealed class ZergGasWorkerAssignmentController
{
    private sealed record Assignment(ulong ExtractorTag, uint SubmittedAtGameLoop, bool Confirmed);

    private readonly Dictionary<ulong, Assignment> _assignments = new();
    private readonly HashSet<ulong> _managedWorkerTags = new();
    private readonly HashSet<ulong> _manualOverrideExtractorTags = new();

    public IReadOnlySet<ulong> ManagedWorkerTags => _managedWorkerTags;

    public IReadOnlyList<SC2APIProtocol.Action> Advance(
        NormalizedObservation observation,
        IReadOnlyDictionary<ulong, WorkerResourceAssignment> mineralAssignments,
        WorkerResourceAssignmentPlanner workerPlanner,
        uint? smartAbilityId)
    {
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(mineralAssignments);
        ArgumentNullException.ThrowIfNull(workerPlanner);
        _managedWorkerTags.Clear();

        if (smartAbilityId is not uint smart || smart == 0)
            return Array.Empty<SC2APIProtocol.Action>();

        var liveDrones = observation.Units
            .Where(unit => unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                unit.UnitKind.Equals("Drone", StringComparison.OrdinalIgnoreCase) &&
                !observation.DeadUnitTags.Contains(unit.Tag))
            .ToDictionary(unit => unit.Tag);
        var extractors = observation.Units
            .Where(unit => unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                unit.UnitKind.Equals("Extractor", StringComparison.OrdinalIgnoreCase) &&
                unit.BuildProgress >= 1f && !observation.DeadUnitTags.Contains(unit.Tag))
            .OrderBy(unit => unit.Tag)
            .ToArray();
        var extractorTags = extractors.Select(unit => unit.Tag).ToHashSet();

        foreach (var pair in _assignments.ToArray())
        {
            if (!liveDrones.TryGetValue(pair.Key, out var worker) ||
                !extractorTags.Contains(pair.Value.ExtractorTag))
            {
                Release(pair.Key, workerPlanner);
                continue;
            }

            var orderTargetsExtractor = worker.Orders.Any(order =>
                order.TargetUnitTag == pair.Value.ExtractorTag);
            var hasExplicitOverrideOrder = worker.Orders.Any(order =>
                order.TargetPositionX.HasValue ||
                order.TargetUnitTag is ulong targetTag &&
                targetTag != pair.Value.ExtractorTag &&
                !observation.Units.Any(target =>
                    target.Tag == targetTag && target.Alliance == UnitAlliance.Self &&
                    IsTownHall(target.UnitKind)));
            if (orderTargetsExtractor)
            {
                _assignments[pair.Key] = pair.Value with { Confirmed = true };
            }
            else if (pair.Value.Confirmed && hasExplicitOverrideOrder)
            {
                // Keep gas workers through the normal return-to-town-hall cycle.
                // A move/build/mineral/attack order is an explicit human override.
                // Do not immediately replace a worker the player deliberately pulled
                // off gas; resume saturation only after the player assigns a Drone to gas.
                _manualOverrideExtractorTags.Add(pair.Value.ExtractorTag);
                Release(pair.Key, workerPlanner);
            }
            else if (!pair.Value.Confirmed &&
                observation.GameLoop >= pair.Value.SubmittedAtGameLoop + 22)
            {
                // A pending assignment that never appears in observations is
                // released after one game-second.
                Release(pair.Key, workerPlanner);
            }
            else
            {
                _managedWorkerTags.Add(pair.Key);
            }
        }

        var actions = new List<SC2APIProtocol.Action>();
        var mineralTags = observation.Units
            .Where(unit => unit.Alliance == UnitAlliance.Neutral && unit.IsLiveVisible &&
                unit.UnitKind.Contains("MineralField", StringComparison.OrdinalIgnoreCase) &&
                !observation.DeadUnitTags.Contains(unit.Tag))
            .Select(unit => unit.Tag)
            .ToHashSet();

        foreach (var extractor in extractors)
        {
            var manuallyAssignedCount = liveDrones.Values.Count(worker =>
                !_assignments.ContainsKey(worker.Tag) &&
                worker.Orders.Any(order => order.TargetUnitTag == extractor.Tag));
            if (manuallyAssignedCount > 0)
                _manualOverrideExtractorTags.Remove(extractor.Tag);

            var assignedCount = _assignments.Values.Count(item => item.ExtractorTag == extractor.Tag) +
                manuallyAssignedCount;
            if (_manualOverrideExtractorTags.Contains(extractor.Tag))
                continue;

            while (assignedCount < 3)
            {
                var worker = mineralAssignments.Values
                    .Where(assignment => !_assignments.ContainsKey(assignment.WorkerTag) &&
                        liveDrones.TryGetValue(assignment.WorkerTag, out var candidate) &&
                        !candidate.HasCargo &&
                        (!candidate.HasOrders ||
                         candidate.Orders.FirstOrDefault()?.TargetUnitTag is ulong target &&
                         mineralTags.Contains(target)))
                    .Select(assignment => liveDrones[assignment.WorkerTag])
                    .OrderBy(worker => DistanceSquared(worker.PositionX, worker.PositionY,
                        extractor.PositionX, extractor.PositionY))
                    .ThenBy(worker => worker.Tag)
                    .FirstOrDefault();
                if (worker is null)
                    break;

                workerPlanner.Reserve(worker.Tag);
                _assignments[worker.Tag] = new Assignment(extractor.Tag, observation.GameLoop, false);
                _managedWorkerTags.Add(worker.Tag);
                actions.Add(new SC2APIProtocol.Action
                {
                    ActionRaw = new ActionRaw
                    {
                        UnitCommand = new ActionRawUnitCommand
                        {
                            AbilityId = checked((int)smart),
                            UnitTags = { worker.Tag },
                            TargetUnitTag = extractor.Tag,
                            QueueCommand = false
                        }
                    }
                });
                assignedCount++;
            }
        }

        foreach (var tag in _assignments.Keys)
            _managedWorkerTags.Add(tag);
        return actions;
    }

    public void Reset(WorkerResourceAssignmentPlanner workerPlanner)
    {
        ArgumentNullException.ThrowIfNull(workerPlanner);
        foreach (var workerTag in _assignments.Keys.ToArray())
            workerPlanner.Unreserve(workerTag);
        _assignments.Clear();
        _managedWorkerTags.Clear();
        _manualOverrideExtractorTags.Clear();
    }

    private void Release(ulong workerTag, WorkerResourceAssignmentPlanner workerPlanner)
    {
        _assignments.Remove(workerTag);
        _managedWorkerTags.Remove(workerTag);
        workerPlanner.Unreserve(workerTag);
    }

    private static bool IsTownHall(string kind) =>
        kind.Equals("Hatchery", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("Lair", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("Hive", StringComparison.OrdinalIgnoreCase);

    private static float DistanceSquared(float x1, float y1, float x2, float y2)
    {
        var dx = x1 - x2;
        var dy = y1 - y2;
        return dx * dx + dy * dy;
    }
}
