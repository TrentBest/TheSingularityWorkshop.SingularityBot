using SingularityBot.Observation;

namespace SingularityBot.Behavior;

/// <summary>
/// Converts observed human-led match changes into compact, replay-analysis
/// events. It records evidence, not assumed intent: later strategy authoring
/// can interpret the sequence into construction, production, movement and
/// tactical goals.
/// </summary>
public sealed class MimicObservationRecorder
{
    private readonly Dictionary<ulong, string> _lastOrders = new();
    private readonly Dictionary<ulong, int> _lastStructureProgressBucket = new();
    private readonly HashSet<ulong> _knownStructures = new();

    public IReadOnlyList<MimicObservationEvent> Observe(
        NormalizedObservation observation,
        IReadOnlySet<uint> structureUnitTypeIds)
    {
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(structureUnitTypeIds);

        var events = new List<MimicObservationEvent>();
        var liveTags = observation.Units
            .Where(unit => unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible)
            .Select(unit => unit.Tag)
            .ToHashSet();

        foreach (var unit in observation.Units
            .Where(unit => unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible)
            .OrderBy(unit => unit.Tag))
        {
            var orderSignature = string.Join("|", unit.Orders.Select(order =>
                $"{order.AbilityId}:{order.TargetUnitTag?.ToString() ?? string.Empty}:" +
                $"{order.TargetPositionX?.ToString("F1") ?? string.Empty}:" +
                $"{order.TargetPositionY?.ToString("F1") ?? string.Empty}"));
            if (!string.Equals(_lastOrders.GetValueOrDefault(unit.Tag), orderSignature, StringComparison.Ordinal))
            {
                _lastOrders[unit.Tag] = orderSignature;
                if (!string.IsNullOrEmpty(orderSignature))
                    events.Add(new MimicObservationEvent(
                        "ObservedUnitOrder",
                        unit.Tag,
                        $"kind={unit.UnitKind};orders={orderSignature}"));
            }

            if (!structureUnitTypeIds.Contains(unit.UnitTypeId))
                continue;

            if (_knownStructures.Add(unit.Tag))
                events.Add(new MimicObservationEvent(
                    "ObservedStructurePlacement",
                    unit.Tag,
                    $"kind={unit.UnitKind};x={unit.PositionX:F2};y={unit.PositionY:F2};buildProgress={unit.BuildProgress:F4}"));

            var progressBucket = Math.Clamp((int)MathF.Floor(unit.BuildProgress * 4f), 0, 4);
            if (!_lastStructureProgressBucket.TryGetValue(unit.Tag, out var previousBucket) ||
                previousBucket != progressBucket)
            {
                _lastStructureProgressBucket[unit.Tag] = progressBucket;
                events.Add(new MimicObservationEvent(
                    "ObservedStructureProgress",
                    unit.Tag,
                    $"kind={unit.UnitKind};x={unit.PositionX:F2};y={unit.PositionY:F2};progressBucket={progressBucket}"));
            }
        }

        foreach (var tag in _lastOrders.Keys.Where(tag => !liveTags.Contains(tag)).ToArray())
            _lastOrders.Remove(tag);
        foreach (var tag in _lastStructureProgressBucket.Keys.Where(tag =>
            observation.DeadUnitTags.Contains(tag)).ToArray())
            _lastStructureProgressBucket.Remove(tag);

        return events;
    }
}

public sealed record MimicObservationEvent(string Name, ulong UnitTag, string Details);
