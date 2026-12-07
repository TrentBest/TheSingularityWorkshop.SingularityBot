namespace SingularityBot.Behavior;

/// <summary>
/// Match-local, deterministic ownership of production producers by stable plan
/// step id. A step may reserve a batch of producers for one multi-action intent.
/// This ledger reserves identities only; it never submits SC2 actions.
/// </summary>
public sealed class ProductionProducerReservationLedger
{
    private readonly Dictionary<string, HashSet<ulong>> _producersByStep = new(StringComparer.Ordinal);
    private readonly Dictionary<ulong, string> _stepByProducer = new();

    /// <summary>
    /// Reserves one producer for a step. This preserves the single-producer
    /// replacement behavior of the original API; use TryReserveMany for a batch.
    /// </summary>
    public bool TryReserve(string stepId, ulong producerTag) =>
        TryReserveMany(stepId, new[] { producerTag });

    /// <summary>
    /// Atomically replaces a step's producer reservation with the supplied
    /// non-empty batch. No existing reservation is changed if any requested
    /// producer belongs to another step. Repeating the same batch is idempotent.
    /// </summary>
    public bool TryReserveMany(string stepId, IEnumerable<ulong> producerTags)
    {
        if (string.IsNullOrWhiteSpace(stepId))
            throw new ArgumentException("A stable production step id is required.", nameof(stepId));
        ArgumentNullException.ThrowIfNull(producerTags);

        var requested = producerTags.Distinct().OrderBy(tag => tag).ToArray();
        if (requested.Length == 0)
            throw new ArgumentException("At least one producer tag is required.", nameof(producerTags));
        if (requested.Any(tag => tag == 0))
            throw new ArgumentOutOfRangeException(nameof(producerTags), "Producer tags must be nonzero.");

        // Validate the complete batch before releasing or acquiring anything.
        foreach (var producerTag in requested)
        {
            if (_stepByProducer.TryGetValue(producerTag, out var currentOwner) &&
                !string.Equals(currentOwner, stepId, StringComparison.Ordinal))
                return false;
        }

        if (_producersByStep.TryGetValue(stepId, out var previousTags))
        {
            foreach (var previousTag in previousTags)
                _stepByProducer.Remove(previousTag);
        }

        var nextTags = requested.ToHashSet();
        _producersByStep[stepId] = nextTags;
        foreach (var producerTag in nextTags)
            _stepByProducer[producerTag] = stepId;
        return true;
    }

    /// <summary>
    /// Returns the lowest-tag producer for compatibility with single-producer
    /// callers. Batch-aware callers should use TryGetProducers.
    /// </summary>
    public bool TryGetProducer(string stepId, out ulong producerTag)
    {
        if (_producersByStep.TryGetValue(stepId, out var producers) && producers.Count > 0)
        {
            producerTag = producers.Min();
            return true;
        }

        producerTag = 0;
        return false;
    }

    /// <summary>Returns a detached, deterministically ordered producer batch.</summary>
    public bool TryGetProducers(string stepId, out IReadOnlyList<ulong> producerTags)
    {
        if (_producersByStep.TryGetValue(stepId, out var producers) && producers.Count > 0)
        {
            producerTags = producers.OrderBy(tag => tag).ToArray();
            return true;
        }

        producerTags = Array.Empty<ulong>();
        return false;
    }

    public bool IsReserved(ulong producerTag) =>
        producerTag != 0 && _stepByProducer.ContainsKey(producerTag);

    /// <summary>Releases every producer currently owned by a step.</summary>
    public bool Release(string stepId)
    {
        if (!_producersByStep.Remove(stepId, out var producerTags))
            return false;

        foreach (var producerTag in producerTags)
            _stepByProducer.Remove(producerTag);
        return true;
    }

    /// <summary>
    /// Releases only the supplied producer when it still belongs to the step.
    /// Other producers in the same batch remain reserved.
    /// </summary>
    public bool Release(string stepId, ulong producerTag)
    {
        if (!_producersByStep.TryGetValue(stepId, out var producerTags) ||
            !producerTags.Contains(producerTag) ||
            !_stepByProducer.TryGetValue(producerTag, out var currentOwner) ||
            !string.Equals(currentOwner, stepId, StringComparison.Ordinal))
            return false;

        producerTags.Remove(producerTag);
        _stepByProducer.Remove(producerTag);
        if (producerTags.Count == 0)
            _producersByStep.Remove(stepId);
        return true;
    }

    /// <summary>Returns a detached snapshot suitable for observation filtering.</summary>
    public IReadOnlySet<ulong> SnapshotReservedProducerTags() =>
        _stepByProducer.Keys.ToHashSet();
}
