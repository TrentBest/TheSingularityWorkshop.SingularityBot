namespace SingularityBot.Behavior;

/// <summary>
/// Aggregates independently owned production intents by authoritative SC2
/// UnitTypeId. Each source owns its own contribution; no source can overwrite
/// another source's target. This ledger records strategic intent only and
/// never emits an SC2 action.
/// </summary>
public sealed class ProductionDemandLedger
{
    public const int MaximumUnitTypes = 512;
    public const int MaximumDesiredCount = 10000;
    public const int MaximumAppliedRequests = 4096;
    public const int MaximumSourcesPerUnit = 256;
    public const int MaximumSourceIdLength = 128;
    private const string LegacySourceId = "legacy";

    private readonly object _gate = new();
    private readonly Dictionary<uint, UnitDemandSources> _demands = new();
    private readonly HashSet<SourceRequestKey> _appliedRequests = new();

    /// <summary>Dictionary-style desired total, backed by the legacy contribution.</summary>
    public int this[Sc2UnitFacts unit]
    {
        get
        {
            ArgumentNullException.ThrowIfNull(unit);
            return TryGet(unit.UnitId, out var demand) ? demand.DesiredCount : 0;
        }
        set
        {
            if (!Set(unit, value))
                throw new ArgumentOutOfRangeException(nameof(value),
                    "The unit identity or desired production count is invalid.");
        }
    }

    /// <summary>Sets the legacy source's absolute contribution.</summary>
    public bool Set(Sc2UnitFacts unit, int desiredCount, int priority = 50) =>
        SetSource(LegacySourceId, unit, desiredCount, priority);

    /// <summary>Adds a signed delta to the legacy source's contribution.</summary>
    public bool Add(Sc2UnitFacts unit, int delta, int priority = 50)
    {
        if (!IsValidUnit(unit) || priority is < 0 or > 100)
            return false;

        lock (_gate)
        {
            var current = GetSourceCountLocked(LegacySourceId, unit.UnitId);
            var next = (long)current + delta;
            return next is >= 0 and <= MaximumDesiredCount &&
                SetSourceLocked(LegacySourceId, unit, (int)next, priority);
        }
    }

    /// <summary>
    /// Applies an additive legacy contribution once for the supplied request ID.
    /// </summary>
    public bool AddOnce(string requestId, Sc2UnitFacts unit, int delta, int priority = 50) =>
        AddSourceOnce(LegacySourceId, requestId, unit, delta, priority);

    /// <summary>
    /// Sets one owner's absolute contribution. Contributions from different
    /// owners are summed when producing the aggregate desired count.
    /// </summary>
    public bool SetSource(string sourceId, Sc2UnitFacts unit, int desiredCount, int priority = 50)
    {
        if (!IsValidSource(sourceId) || !IsValid(unit, desiredCount, priority))
            return false;

        lock (_gate)
            return SetSourceLocked(sourceId, unit, desiredCount, priority);
    }

    /// <summary>
    /// Adds a source-owned delta once. Request IDs are unique within a source,
    /// so independent owners may use the same local correlation ID safely.
    /// </summary>
    public bool AddSourceOnce(
        string sourceId,
        string requestId,
        Sc2UnitFacts unit,
        int delta,
        int priority = 50)
    {
        if (!IsValidSource(sourceId) || string.IsNullOrWhiteSpace(requestId) ||
            requestId.Length > 192 || !IsValidUnit(unit) || priority is < 0 or > 100)
            return false;

        lock (_gate)
        {
            var key = new SourceRequestKey(sourceId, requestId);
            if (_appliedRequests.Contains(key) || _appliedRequests.Count >= MaximumAppliedRequests)
                return false;

            var current = GetSourceCountLocked(sourceId, unit.UnitId);
            var next = (long)current + delta;
            if (next is < 0 or > MaximumDesiredCount ||
                !SetSourceLocked(sourceId, unit, (int)next, priority))
                return false;

            _appliedRequests.Add(key);
            return true;
        }
    }

    /// <summary>Removes all contributions and replay markers owned by one source.</summary>
    public bool RemoveSource(string sourceId)
    {
        if (!IsValidSource(sourceId) || string.Equals(sourceId, LegacySourceId, StringComparison.Ordinal))
            return false;

        lock (_gate)
        {
            var removed = false;
            foreach (var entry in _demands.Values)
                removed |= entry.Sources.Remove(sourceId);
            _appliedRequests.RemoveWhere(request => string.Equals(
                request.SourceId, sourceId, StringComparison.Ordinal));
            RemoveEmptyUnitsLocked();
            return removed;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _demands.Clear();
            _appliedRequests.Clear();
        }
    }

    public bool TryGet(uint unitTypeId, out ProductionDemand demand)
    {
        lock (_gate)
        {
            if (_demands.TryGetValue(unitTypeId, out var sources))
            {
                demand = Aggregate(unitTypeId, sources);
                return true;
            }

            demand = default!;
            return false;
        }
    }

    public IReadOnlyDictionary<uint, ProductionDemand> Snapshot()
    {
        lock (_gate)
        {
            var snapshot = _demands.ToDictionary(
                pair => pair.Key,
                pair => Aggregate(pair.Key, pair.Value));
            return new System.Collections.ObjectModel.ReadOnlyDictionary<uint, ProductionDemand>(snapshot);
        }
    }

    private bool SetSourceLocked(string sourceId, Sc2UnitFacts unit, int desiredCount, int priority)
    {
        if (!_demands.TryGetValue(unit.UnitId, out var entry))
        {
            if (_demands.Count >= MaximumUnitTypes)
                return false;
            entry = new UnitDemandSources(unit.Name);
            _demands.Add(unit.UnitId, entry);
        }
        else if (!string.Equals(entry.UnitTypeName, unit.Name, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!entry.Sources.ContainsKey(sourceId) && entry.Sources.Count >= MaximumSourcesPerUnit)
            return false;

        var aggregate = entry.Sources
            .Where(pair => !string.Equals(pair.Key, sourceId, StringComparison.Ordinal))
            .Sum(pair => (long)pair.Value.DesiredCount) + desiredCount;
        if (aggregate > MaximumDesiredCount)
            return false;

        entry.Sources[sourceId] = new SourceDemand(desiredCount, priority);
        return true;
    }

    private int GetSourceCountLocked(string sourceId, uint unitTypeId) =>
        _demands.TryGetValue(unitTypeId, out var entry) &&
        entry.Sources.TryGetValue(sourceId, out var demand)
            ? demand.DesiredCount
            : 0;

    private void RemoveEmptyUnitsLocked()
    {
        foreach (var key in _demands.Where(pair => pair.Value.Sources.Count == 0)
                     .Select(pair => pair.Key).ToArray())
            _demands.Remove(key);
    }

    private static ProductionDemand Aggregate(uint unitTypeId, UnitDemandSources sources) =>
        new(
            unitTypeId,
            sources.UnitTypeName,
            sources.Sources.Values.Sum(source => source.DesiredCount),
            sources.Sources.Count == 0 ? 0 : sources.Sources.Values.Max(source => source.Priority));

    private static bool IsValid(Sc2UnitFacts unit, int desiredCount, int priority) =>
        IsValidUnit(unit) && desiredCount is >= 0 and <= MaximumDesiredCount &&
        priority is >= 0 and <= 100;

    private static bool IsValidUnit(Sc2UnitFacts unit) =>
        unit is not null && unit.UnitId != 0 && !string.IsNullOrWhiteSpace(unit.Name);

    private static bool IsValidSource(string sourceId) =>
        !string.IsNullOrWhiteSpace(sourceId) && sourceId.Length <= MaximumSourceIdLength;

    private sealed class UnitDemandSources(string unitTypeName)
    {
        public string UnitTypeName { get; } = unitTypeName;
        public Dictionary<string, SourceDemand> Sources { get; } = new(StringComparer.Ordinal);
    }

    private sealed record SourceDemand(int DesiredCount, int Priority);
    private readonly record struct SourceRequestKey(string SourceId, string RequestId);
}

/// <summary>A combined desired total for one authoritative SC2 unit type.</summary>
public sealed record ProductionDemand(
    uint UnitTypeId,
    string UnitTypeName,
    int DesiredCount,
    int Priority);
