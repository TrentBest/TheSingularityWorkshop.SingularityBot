namespace SingularityBot.Behavior;

/// <summary>
/// Match-local, deterministic ownership of production producers by stable plan
/// step id. This ledger reserves identities only; it never submits SC2 actions.
/// </summary>
public sealed class ProductionProducerReservationLedger
{
    private readonly Dictionary<string, ulong> _producerByStep = new(StringComparer.Ordinal);
    private readonly Dictionary<ulong, string> _stepByProducer = new();

    /// <summary>
    /// Reserves a producer for a step. Repeating the same reservation is
    /// idempotent. A conflicting reservation is rejected without disturbing
    /// either the existing owner or the caller's previous reservation.
    /// </summary>
    public bool TryReserve(string stepId, ulong producerTag)
    {
        if (string.IsNullOrWhiteSpace(stepId))
            throw new ArgumentException("A stable production step id is required.", nameof(stepId));
        if (producerTag == 0)
            throw new ArgumentOutOfRangeException(nameof(producerTag), "A producer tag must be nonzero.");

        if (_stepByProducer.TryGetValue(producerTag, out var currentOwner) &&
            !string.Equals(currentOwner, stepId, StringComparison.Ordinal))
            return false;

        if (_producerByStep.TryGetValue(stepId, out var previousTag) && previousTag != producerTag)
            _stepByProducer.Remove(previousTag);

        _producerByStep[stepId] = producerTag;
        _stepByProducer[producerTag] = stepId;
        return true;
    }

    public bool TryGetProducer(string stepId, out ulong producerTag)
    {
        if (_producerByStep.TryGetValue(stepId, out producerTag))
            return true;

        producerTag = 0;
        return false;
    }

    public bool IsReserved(ulong producerTag) =>
        producerTag != 0 && _stepByProducer.ContainsKey(producerTag);

    /// <summary>
    /// Releases a step's current producer, if any.
    /// </summary>
    public bool Release(string stepId)
    {
        if (!_producerByStep.Remove(stepId, out var producerTag))
            return false;

        _stepByProducer.Remove(producerTag);
        return true;
    }

    /// <summary>
    /// Releases only when the supplied producer still belongs to the step.
    /// This prevents a delayed completion/rejection for an old producer from
    /// clearing a newer reservation made by the same step.
    /// </summary>
    public bool Release(string stepId, ulong producerTag)
    {
        if (!_producerByStep.TryGetValue(stepId, out var currentTag) ||
            currentTag != producerTag ||
            !_stepByProducer.TryGetValue(producerTag, out var currentOwner) ||
            !string.Equals(currentOwner, stepId, StringComparison.Ordinal))
            return false;

        _producerByStep.Remove(stepId);
        _stepByProducer.Remove(producerTag);
        return true;
    }

    /// <summary>Returns a detached snapshot suitable for observation filtering.</summary>
    public IReadOnlySet<ulong> SnapshotReservedProducerTags() =>
        _stepByProducer.Keys.ToHashSet();
}
