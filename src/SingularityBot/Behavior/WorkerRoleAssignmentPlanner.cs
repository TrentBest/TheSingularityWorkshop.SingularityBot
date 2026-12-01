namespace SingularityBot.Behavior;

/// <summary>
/// Deterministic match-local ownership for authored worker-role reservations.
/// This planner allocates tags only; it deliberately does not suppress mining
/// or issue commands until a registered role executor consumes the assignments.
/// </summary>
public sealed class WorkerRoleAssignmentPlanner
{
    private readonly Dictionary<ulong, WorkerRoleAssignment> _assignments = new();
    private uint _nextGeneration;

    public int Count => _assignments.Count;

    /// <summary>
    /// Reconciles authored reservations against the current complete set of eligible
    /// friendly workers. Higher priorities allocate first; ties use reservation id.
    /// Existing valid ownership is retained before unassigned workers are selected.
    /// </summary>
    public IReadOnlyDictionary<ulong, WorkerRoleAssignment> Reconcile(
        WorkerAllocationPlanDefinition plan,
        IEnumerable<ulong> eligibleWorkerTags,
        IEnumerable<ulong> deadWorkerTags,
        IReadOnlySet<string> registeredRoleIds,
        uint gameLoop)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(eligibleWorkerTags);
        ArgumentNullException.ThrowIfNull(deadWorkerTags);
        ArgumentNullException.ThrowIfNull(registeredRoleIds);

        var errors = WorkerAllocationPlanValidator.Validate(plan).ToList();
        foreach (var reservation in plan.Reservations ?? Array.Empty<WorkerRoleReservationDefinition>())
        {
            if (reservation is not null &&
                WorkerAllocationPlanValidator.Validate(new WorkerAllocationPlanDefinition
                {
                    Reservations = [reservation]
                }).Count == 0 &&
                !registeredRoleIds.Contains(reservation.RoleId))
            {
                errors.Add($"$.reservations: role '{reservation.RoleId}' is not registered by a trusted runtime executor.");
            }
        }

        if (errors.Count != 0)
            throw new InvalidOperationException("Worker allocation plan cannot be compiled: " + string.Join(" ", errors));

        var dead = deadWorkerTags.Where(tag => tag != 0).ToHashSet();
        var eligible = eligibleWorkerTags
            .Where(tag => tag != 0 && !dead.Contains(tag))
            .Distinct()
            .OrderBy(tag => tag)
            .ToArray();
        var eligibleSet = eligible.ToHashSet();

        var reservations = (plan.Reservations ?? Array.Empty<WorkerRoleReservationDefinition>())
            .OrderByDescending(reservation => reservation.Priority)
            .ThenBy(reservation => reservation.Id, StringComparer.Ordinal)
            .ToArray();

        var next = new Dictionary<ulong, WorkerRoleAssignment>();
        var claimed = new HashSet<ulong>();

        // Preserve ownership for every still-valid reservation before filling
        // vacancies. A worker can belong to at most one role reservation.
        foreach (var reservation in reservations)
        {
            var retained = _assignments.Values
                .Where(assignment =>
                    assignment.ReservationId == reservation.Id &&
                    assignment.RoleId == reservation.RoleId &&
                    eligibleSet.Contains(assignment.WorkerTag) &&
                    !claimed.Contains(assignment.WorkerTag))
                .OrderBy(assignment => assignment.WorkerTag)
                .Take(reservation.Count)
                .ToArray();

            foreach (var assignment in retained)
            {
                claimed.Add(assignment.WorkerTag);
                next.Add(assignment.WorkerTag, assignment with
                {
                    Priority = reservation.Priority,
                    LastReconciledGameLoop = gameLoop
                });
            }
        }

        foreach (var reservation in reservations)
        {
            var owned = next.Values.Count(assignment => assignment.ReservationId == reservation.Id);
            var vacancies = reservation.Count - owned;
            if (vacancies <= 0)
                continue;

            foreach (var workerTag in eligible)
            {
                if (vacancies == 0)
                    break;
                if (!claimed.Add(workerTag))
                    continue;

                next.Add(workerTag, new WorkerRoleAssignment(
                    workerTag,
                    reservation.Id,
                    reservation.RoleId,
                    reservation.Priority,
                    NextGeneration(),
                    gameLoop,
                    gameLoop));
                vacancies--;
            }
        }

        _assignments.Clear();
        foreach (var pair in next)
            _assignments.Add(pair.Key, pair.Value);

        return new Dictionary<ulong, WorkerRoleAssignment>(_assignments);
    }

    public bool TryGet(ulong workerTag, out WorkerRoleAssignment assignment) =>
        _assignments.TryGetValue(workerTag, out assignment!);

    public void Clear()
    {
        _assignments.Clear();
        _nextGeneration = 0;
    }

    private uint NextGeneration()
    {
        unchecked { _nextGeneration++; }
        if (_nextGeneration == 0)
            _nextGeneration = 1;
        return _nextGeneration;
    }
}

/// <summary>One worker's persistent ownership of a trusted authored role reservation.</summary>
public sealed record WorkerRoleAssignment(
    ulong WorkerTag,
    string ReservationId,
    string RoleId,
    int Priority,
    uint Generation,
    uint AssignedAtGameLoop,
    uint LastReconciledGameLoop);
