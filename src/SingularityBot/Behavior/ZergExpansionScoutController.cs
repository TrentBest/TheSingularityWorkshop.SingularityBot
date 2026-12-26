using SC2APIProtocol;
using SingularityBot.Observation;
using SingularityBot.Spatial;

namespace SingularityBot.Behavior;

/// <summary>
/// Assigns distinct healthy Overlords to ranked, observed expansion footprints.
/// This remains a scouting-only capability: it does not place or build Hatcheries.
/// </summary>
public sealed class ZergExpansionScoutController
{
    public const float RetreatHealthFraction = 0.25f;
    private const float ArrivalRadius = 2.5f;
    private const int MaximumExpansionScouts = 2;
    private readonly uint _moveAbilityId;
    private bool _missingMapSideLogged;
    private bool _missingOverlordLogged;
    private bool _missingCandidateLogged;

    public ZergExpansionScoutController(uint moveAbilityId)
    {
        if (moveAbilityId == 0)
            throw new ArgumentOutOfRangeException(nameof(moveAbilityId));
        _moveAbilityId = moveAbilityId;
    }

    public IReadOnlyList<SC2APIProtocol.Action> Advance(NormalizedObservation observation, SpatialMap spatialMap)
    {
        ArgumentNullException.ThrowIfNull(observation);
        if (spatialMap is null)
        {
            if (!_missingMapSideLogged)
            {
                Console.WriteLine("[ZergExpansionScout] Waiting for playable map geometry and a friendly start before selecting the first natural.");
                _missingMapSideLogged = true;
            }
            return Array.Empty<SC2APIProtocol.Action>();
        }

        var friendlies = observation.Units
            .Where(unit => unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                unit.HasPosition && !observation.DeadUnitTags.Contains(unit.Tag))
            .ToArray();
        var overlords = friendlies
            .Where(unit => unit.UnitKind.Equals("Overlord", StringComparison.OrdinalIgnoreCase))
            .OrderBy(unit => unit.Tag).ToArray();
        if (overlords.Length == 0)
        {
            if (!_missingOverlordLogged)
            {
                Console.WriteLine("[ZergExpansionScout] No live visible starting Overlord is available to receive the first-natural move.");
                _missingOverlordLogged = true;
            }
            return Array.Empty<SC2APIProtocol.Action>();
        }

        var bases = friendlies
            .Where(unit => unit.BuildProgress >= 1f && IsBase(unit.UnitKind)).ToArray();
        var home = bases.OrderBy(baseUnit => baseUnit.Tag).FirstOrDefault();

        // Retreat damaged scouts before assigning new scouting work.
        foreach (var overlord in overlords)
        {
            if (overlord.HealthMax <= 0 ||
                overlord.Health / overlord.HealthMax > RetreatHealthFraction)
                continue;
            var nearestHome = bases.OrderBy(baseUnit => DistanceSquared(overlord.PositionX,
                overlord.PositionY, baseUnit.PositionX, baseUnit.PositionY)).ThenBy(baseUnit => baseUnit.Tag)
                .FirstOrDefault();
            if (nearestHome is null ||
                DistanceSquared(overlord.PositionX, overlord.PositionY, nearestHome.PositionX,
                    nearestHome.PositionY) <= ArrivalRadius * ArrivalRadius ||
                HasMoveOrderNear(overlord, nearestHome.PositionX, nearestHome.PositionY))
                continue;
            Console.WriteLine($"[ZergExpansionScout] Damaged Overlord {overlord.Tag} retreating to base {nearestHome.Tag}.");
            return new[] { Move(overlord.Tag, nearestHome.PositionX, nearestHome.PositionY) };
        }

        if (bases.Length == 0)
            return Array.Empty<SC2APIProtocol.Action>();
        var observedExpansionCandidates =
            ExpansionSitePlanner.FindTownHallCandidates(observation, spatialMap);
        var hasObservedExpansionEvidence = observedExpansionCandidates.Count > 0;
        var candidates = hasObservedExpansionEvidence
            ? GetDistinctSiteTargets(observedExpansionCandidates)
            : ExpansionSitePlanner.FindNaturalSearchCandidates(spatialMap);
        if (candidates.Count == 0)
        {
            if (!_missingCandidateLogged)
            {
                Console.WriteLine("[ZergExpansionScout] No map-derived first-natural search corridor is available; retaining scout rather than guessing a map coordinate.");
                _missingCandidateLogged = true;
            }
            return Array.Empty<SC2APIProtocol.Action>();
        }
        if (!hasObservedExpansionEvidence && !_missingCandidateLogged)
        {
            Console.WriteLine($"[ZergExpansionScout] Mineral line is not yet visible; dispatching map-derived first-natural search waypoints from friendly start ({spatialMap.SpawnState.FriendlyStart.X:F1},{spatialMap.SpawnState.FriendlyStart.Y:F1}).");
            _missingCandidateLogged = true;
        }

        // Existing movement orders and scouts already at a site reserve that
        // candidate. Assign the next free Overlord to the next distinct site.
        var claimed = new HashSet<int>();
        foreach (var overlord in overlords)
        {
            foreach (var order in overlord.Orders.Where(order =>
                order.AbilityId == _moveAbilityId && order.TargetPositionX.HasValue &&
                order.TargetPositionY.HasValue))
            {
                var index = FindNearestCandidate(candidates, order.TargetPositionX.Value,
                    order.TargetPositionY.Value);
                if (index >= 0 && DistanceSquared(order.TargetPositionX.Value, order.TargetPositionY.Value,
                    candidates[index].X, candidates[index].Y) <= 9f)
                    claimed.Add(index);
            }
            for (var i = 0; i < candidates.Count; i++)
            {
                if (DistanceSquared(overlord.PositionX, overlord.PositionY,
                    candidates[i].X, candidates[i].Y) <= ArrivalRadius * ArrivalRadius)
                    claimed.Add(i);
            }
        }

        var assignedCount = Math.Min(claimed.Count, MaximumExpansionScouts);
        if (assignedCount >= MaximumExpansionScouts)
            return Array.Empty<SC2APIProtocol.Action>();

        foreach (var overlord in overlords)
        {
            if (overlord.HealthMax > 0 &&
                overlord.Health / overlord.HealthMax <= RetreatHealthFraction)
                continue;
            var alreadyAssigned = overlord.Orders.Any(order => order.AbilityId == _moveAbilityId &&
                order.TargetPositionX.HasValue && order.TargetPositionY.HasValue &&
                candidates.Any(candidate => DistanceSquared(order.TargetPositionX.Value,
                    order.TargetPositionY.Value, candidate.X, candidate.Y) <= 9f));
            if (alreadyAssigned || candidates.Any(candidate =>
                DistanceSquared(overlord.PositionX, overlord.PositionY, candidate.X, candidate.Y) <=
                ArrivalRadius * ArrivalRadius))
                continue;

            var targetIndex = Enumerable.Range(0, candidates.Count).FirstOrDefault(index => !claimed.Contains(index), -1);
            if (targetIndex < 0)
                return Array.Empty<SC2APIProtocol.Action>();
            var target = candidates[targetIndex];
            Console.WriteLine($"[ZergExpansionScout] Overlord {overlord.Tag} assigned {(hasObservedExpansionEvidence ? "confirmed expansion" : "map-derived first-natural search")} objective {assignedCount + 1}/{MaximumExpansionScouts} at ({target.X:F1},{target.Y:F1}).");
            return new[] { Move(overlord.Tag, target.X, target.Y) };
        }

        return Array.Empty<SC2APIProtocol.Action>();
    }

    private static IReadOnlyList<MapPoint> GetDistinctSiteTargets(IReadOnlyList<MapPoint> placementCandidates)
    {
        // ExpansionSitePlanner emits several nearby footprint alternatives per
        // mineral line. Collapse those alternatives so two scouts never cover
        // the same resource cluster.
        var remaining = placementCandidates.ToList();
        var sites = new List<MapPoint>();
        while (remaining.Count > 0)
        {
            var representative = remaining[0];
            sites.Add(representative);
            var cluster = new Queue<MapPoint>();
            cluster.Enqueue(representative);
            remaining.RemoveAt(0);
            while (cluster.Count > 0)
            {
                var current = cluster.Dequeue();
                var neighbors = remaining.Where(point =>
                    DistanceSquared(current.X, current.Y, point.X, point.Y) <= 64f).ToArray();
                foreach (var neighbor in neighbors)
                {
                    remaining.Remove(neighbor);
                    cluster.Enqueue(neighbor);
                }
            }
        }
        return sites;
    }

    private int FindNearestCandidate(IReadOnlyList<MapPoint> candidates, float x, float y)
    {
        var bestIndex = -1;
        var bestDistance = float.MaxValue;
        for (var i = 0; i < candidates.Count; i++)
        {
            var distance = DistanceSquared(x, y, candidates[i].X, candidates[i].Y);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                bestIndex = i;
            }
        }
        return bestIndex;
    }

    private bool HasMoveOrderNear(UnitObservationFacts unit, float x, float y) =>
        unit.Orders.Any(order => order.AbilityId == _moveAbilityId &&
            order.TargetPositionX.HasValue && order.TargetPositionY.HasValue &&
            DistanceSquared(order.TargetPositionX.Value, order.TargetPositionY.Value, x, y) <= 9f);

    private SC2APIProtocol.Action Move(ulong tag, float x, float y) => new()
    {
        ActionRaw = new ActionRaw
        {
            UnitCommand = new ActionRawUnitCommand
            {
                AbilityId = checked((int)_moveAbilityId),
                UnitTags = { tag },
                TargetWorldSpacePos = new Point2D { X = x, Y = y },
                QueueCommand = false
            }
        }
    };

    private static bool IsBase(string kind) =>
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
