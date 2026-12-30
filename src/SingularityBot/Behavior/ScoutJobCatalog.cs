using SingularityBot.Spatial;

namespace SingularityBot.Behavior;

public enum ScoutJobSide { Bot, Opponent, Neutral, Unknown }
public enum ScoutJobScope { EntireMap, BotSide, OpponentsSide, StartQuadrant }
[Flags]
public enum ScoutUnitCapability { None = 0, Ground = 1, Flyer = 2, Overseer = 4 }
public enum ScoutJobState { Available, Reserved, InProgress, Suspended, Completed, Invalidated }

/// <summary>
/// A durable map-intelligence objective. Opening time and identity survive
/// assignment, deferral, completion, and later re-verification.
/// </summary>
public sealed record ScoutJob(
    string Id,
    string Kind,
    MapPoint Target,
    ScoutJobSide Side,
    string QuadrantId,
    uint OpenedAtGameLoop,
    int Priority,
    ScoutUnitCapability RequiredCapabilities,
    ScoutJobState State,
    ulong? AssignedUnitTag,
    ulong QueueOrder,
    uint? LastVerifiedGameLoop);

public sealed record ScoutUnitProfile(
    ulong UnitTag,
    MapPoint Position,
    ScoutUnitCapability Capabilities,
    string StartQuadrantId);

/// <summary>Central priority policy owned by the scout-job system, not by unit dispatchers.</summary>
public static class ScoutJobPriorityPolicy
{
    public static int ForKind(string kind) => kind switch
    {
        "OpeningTransit" => 150,
        "OpeningSectorSweep" => 140,
        "OpponentStart" => 130,
        "ObservedExpansion" => 110,
        "NaturalSearch" => 90,
        "SectorSweep" => 100,
        _ => 50
    };
}

/// <summary>
/// Match-local persistent scout-job catalog. Jobs are never removed by normal
/// lifecycle transitions: deferral moves them to the back, completion records
/// evidence, and re-verification can reopen the same identity without resetting
/// its original game-loop timestamp.
/// </summary>
public sealed class ScoutJobCatalog
{
    private readonly Dictionary<string, ScoutJob> _jobs = new(StringComparer.Ordinal);
    private ulong _nextQueueOrder;
    private ScoutJob[] _orderedJobs = Array.Empty<ScoutJob>();
    private ScoutJob[] _availableByPriority = Array.Empty<ScoutJob>();
    private bool _jobIndexesDirty = true;

    public IReadOnlyCollection<ScoutJob> Jobs
    {
        get
        {
            RefreshIndexes();
            return _orderedJobs;
        }
    }

    public ScoutJob Open(
        string id, string kind, MapPoint target, ScoutJobSide side,
        string quadrantId, uint gameLoop,
        ScoutUnitCapability requiredCapabilities = ScoutUnitCapability.None)
    {
        var priority = ScoutJobPriorityPolicy.ForKind(kind);
        if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("A stable scout-job ID is required.", nameof(id));
        if (string.IsNullOrWhiteSpace(kind)) throw new ArgumentException("A scout-job kind is required.", nameof(kind));
        if (!float.IsFinite(target.X) || !float.IsFinite(target.Y)) throw new ArgumentOutOfRangeException(nameof(target));
        if (string.IsNullOrWhiteSpace(quadrantId)) throw new ArgumentException("A quadrant ID is required.", nameof(quadrantId));

        if (_jobs.TryGetValue(id, out var existing))
        {
            if (!string.Equals(existing.Kind, kind, StringComparison.Ordinal) ||
                existing.Target != target || existing.Side != side ||
                !string.Equals(existing.QuadrantId, quadrantId, StringComparison.Ordinal))
                throw new InvalidOperationException($"Scout job '{id}' was reopened with conflicting identity or geometry.");
            return existing;
        }

        var job = new ScoutJob(id, kind, target, side, quadrantId, gameLoop,
            priority, requiredCapabilities, ScoutJobState.Available, null,
            _nextQueueOrder++, null);
        _jobs.Add(id, job);
        _jobIndexesDirty = true;
        return job;
    }

    public bool Reserve(string id, ulong unitTag)
    {
        if (!_jobs.TryGetValue(id, out var job) ||
            job.State is ScoutJobState.Completed or ScoutJobState.Invalidated)
            return false;

        // A reservation is an exclusive claim. Repeating the same claim is
        // idempotent, but another scout must not steal Reserved or InProgress
        // work simply by calling Reserve again.
        if (job.State == ScoutJobState.Reserved)
            return job.AssignedUnitTag == unitTag;
        if (job.State != ScoutJobState.Available)
            return false;

        _jobs[id] = job with { State = ScoutJobState.Reserved, AssignedUnitTag = unitTag };
        _jobIndexesDirty = true;
        return true;
    }

    public bool Begin(string id, ulong unitTag)
    {
        if (!_jobs.TryGetValue(id, out var job) || job.State != ScoutJobState.Reserved ||
            job.AssignedUnitTag != unitTag)
            return false;
        _jobs[id] = job with { State = ScoutJobState.InProgress };
        _jobIndexesDirty = true;
        return true;
    }

    public bool Defer(string id)
    {
        if (!_jobs.TryGetValue(id, out var job) || job.State is ScoutJobState.Completed or ScoutJobState.Invalidated)
            return false;
        _jobs[id] = job with
        {
            State = ScoutJobState.Available,
            AssignedUnitTag = null,
            QueueOrder = _nextQueueOrder++
        };
        _jobIndexesDirty = true;
        return true;
    }

    public bool Suspend(string id)
    {
        if (!_jobs.TryGetValue(id, out var job) || job.State is ScoutJobState.Completed or ScoutJobState.Invalidated)
            return false;
        _jobs[id] = job with { State = ScoutJobState.Suspended, AssignedUnitTag = null };
        _jobIndexesDirty = true;
        return true;
    }

    public bool Resume(string id)
    {
        if (!_jobs.TryGetValue(id, out var job) || job.State != ScoutJobState.Suspended)
            return false;
        _jobs[id] = job with
        {
            State = ScoutJobState.Available,
            QueueOrder = _nextQueueOrder++
        };
        _jobIndexesDirty = true;
        return true;
    }

    public bool Complete(string id, uint verifiedAtGameLoop)
    {
        if (!_jobs.TryGetValue(id, out var job)) return false;
        _jobs[id] = job with
        {
            State = ScoutJobState.Completed,
            AssignedUnitTag = null,
            LastVerifiedGameLoop = verifiedAtGameLoop
        };
        _jobIndexesDirty = true;
        return true;
    }

    public bool ReopenForVerification(string id, uint gameLoop)
    {
        if (!_jobs.TryGetValue(id, out var job) || job.State != ScoutJobState.Completed)
            return false;
        _jobs[id] = job with
        {
            State = ScoutJobState.Available,
            QueueOrder = _nextQueueOrder++,
            LastVerifiedGameLoop = gameLoop
        };
        _jobIndexesDirty = true;
        return true;
    }

    public IReadOnlyList<ScoutJob> HighestPriority(
        ScoutJobScope scope, ScoutUnitProfile scout, int maximum = 1)
    {
        ArgumentNullException.ThrowIfNull(scout);
        if (maximum <= 0) return Array.Empty<ScoutJob>();

        RefreshIndexes();
        return _availableByPriority
            .Where(job => scope switch
            {
                ScoutJobScope.BotSide => job.Side == ScoutJobSide.Bot,
                ScoutJobScope.OpponentsSide => job.Side == ScoutJobSide.Opponent,
                ScoutJobScope.StartQuadrant => string.Equals(job.QuadrantId, scout.StartQuadrantId, StringComparison.Ordinal),
                _ => true
            })
            .Where(job => IsEligibleForScout(job.RequiredCapabilities, scout.Capabilities))
            .Take(maximum)
            .ToArray();
    }

    private static bool IsEligibleForScout(
        ScoutUnitCapability required, ScoutUnitCapability available)
    {
        // Ground and Flyer are alternative movement classes for shared map
        // intelligence. Any other requested capability (for example Overseer)
        // remains an additional requirement and must be present.
        const ScoutUnitCapability movement = ScoutUnitCapability.Ground | ScoutUnitCapability.Flyer;
        var requiredMovement = required & movement;
        var requiredSpecialized = required & ~movement;
        var movementSatisfied = requiredMovement == ScoutUnitCapability.None ||
            (available & requiredMovement) != ScoutUnitCapability.None;
        var specializedSatisfied = (available & requiredSpecialized) == requiredSpecialized;
        return movementSatisfied && specializedSatisfied;
    }

    private void RefreshIndexes()
    {
        if (!_jobIndexesDirty)
            return;

        _orderedJobs = _jobs.Values
            .OrderBy(job => job.QueueOrder)
            .ToArray();
        _availableByPriority = _jobs.Values
            .Where(job => job.State == ScoutJobState.Available)
            .OrderByDescending(job => job.Priority)
            .ThenBy(job => job.QueueOrder)
            .ToArray();
        _jobIndexesDirty = false;
    }
}
