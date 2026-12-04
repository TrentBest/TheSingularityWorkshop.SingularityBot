using SingularityBot.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SingularityBot.Spatial.Reasoning;

/// <summary>
/// Selects among destinations already supplied by a pathability-aware caller.
/// This class scores tactical evidence; it does not invent routes or claim
/// that an arbitrary point is traversable.
/// </summary>
public readonly record struct RetreatDestinationAssessment(
    SpatialPoint Destination,
    float NearestEnemyDistance,
    float NearestFriendlyDistance,
    float TravelDistance);

public static class RetreatDestinationPlanner
{
    /// <summary>
    /// Builds retreat candidates from the pathing region containing the unit,
    /// then ranks only cells in that same four-connected region.
    /// </summary>
    public static RetreatDestinationAssessment? Select(
        SpatialPoint current,
        SpatialTopology topology,
        IReadOnlyList<SpatialPoint> observedFriendlies,
        IReadOnlyList<SpatialPoint> observedEnemies,
        MapBounds playableBounds)
    {
        ArgumentNullException.ThrowIfNull(topology);
        var mapPoint = new MapPoint(current.X, current.Y);
        if (!topology.TryGetRegionId(mapPoint, out var regionId))
            return null;

        var candidates = topology.GetRegionCellCenters(regionId);
        var points = new SpatialPoint[candidates.Count];
        for (var i = 0; i < candidates.Count; i++)
            points[i] = new SpatialPoint(candidates[i].X, candidates[i].Y);

        return Select(current, points, observedFriendlies, observedEnemies, playableBounds);
    }

    /// <summary>
    /// Builds candidates in the current connected region and rejects any
    /// destination whose observed circular unit footprint intersects blocked
    /// pathing cells. The radius must come from live observation evidence.
    /// </summary>
    public static RetreatDestinationAssessment? Select(
        SpatialPoint current,
        float observedCollisionRadius,
        SpatialTopology topology,
        IReadOnlyList<SpatialPoint> observedFriendlies,
        IReadOnlyList<SpatialPoint> observedEnemies,
        MapBounds playableBounds)
    {
        ArgumentNullException.ThrowIfNull(topology);
        ArgumentNullException.ThrowIfNull(observedFriendlies);
        ArgumentNullException.ThrowIfNull(observedEnemies);
        if (!float.IsFinite(observedCollisionRadius) || observedCollisionRadius < 0)
            return null;

        var mapPoint = new MapPoint(current.X, current.Y);
        var reachable = topology.GetFootprintReachableCells(mapPoint, observedCollisionRadius);
        if (reachable.Count == 0)
            return null;

        if (!playableBounds.IsValid || !IsFinite(current) ||
            !playableBounds.Contains(current) || observedEnemies.Count == 0)
            return null;

        RetreatDestinationAssessment? best = null;
        foreach (var cell in reachable)
        {
            var candidate = new SpatialPoint(cell.Center.X, cell.Center.Y);
            if (!IsFinite(candidate) || !playableBounds.Contains(candidate) ||
                cell.TravelDistance <= 1e-4f)
                continue;

            var nearestEnemy = NearestDistance(candidate, observedEnemies);
            var nearestFriendly = NearestDistance(candidate, observedFriendlies);
            if (!float.IsFinite(nearestEnemy))
                continue;

            var assessment = new RetreatDestinationAssessment(
                candidate, nearestEnemy, nearestFriendly, cell.TravelDistance);
            if (best is null || IsBetter(assessment, best.Value))
                best = assessment;
        }

        return best;
    }

    /// <summary>
    /// Prefer the candidate with greatest separation from observed enemies,
    /// then the closest friendly support, then the least travel. Candidate
    /// generation and pathability remain the caller's responsibility.
    /// </summary>
    public static RetreatDestinationAssessment? Select(
        SpatialPoint current,
        IReadOnlyList<SpatialPoint> pathableCandidates,
        IReadOnlyList<SpatialPoint> observedFriendlies,
        IReadOnlyList<SpatialPoint> observedEnemies,
        MapBounds playableBounds)
    {
        ArgumentNullException.ThrowIfNull(pathableCandidates);
        ArgumentNullException.ThrowIfNull(observedFriendlies);
        ArgumentNullException.ThrowIfNull(observedEnemies);
        if (!playableBounds.IsValid)
            throw new ArgumentException("Playable bounds must be valid.", nameof(playableBounds));
        if (!IsFinite(current) || !playableBounds.Contains(current) || observedEnemies.Count == 0)
            return null;

        RetreatDestinationAssessment? best = null;
        foreach (var candidate in pathableCandidates)
        {
            if (!IsFinite(candidate) || !playableBounds.Contains(candidate) ||
                candidate.DistanceTo(current) <= 1e-4f)
                continue;

            var nearestEnemy = NearestDistance(candidate, observedEnemies);
            var nearestFriendly = NearestDistance(candidate, observedFriendlies);
            if (!float.IsFinite(nearestEnemy))
                continue;

            var assessment = new RetreatDestinationAssessment(
                candidate, nearestEnemy, nearestFriendly, candidate.DistanceTo(current));
            if (best is null || IsBetter(assessment, best.Value))
                best = assessment;
        }

        return best;
    }

    private static bool IsBetter(
        RetreatDestinationAssessment candidate,
        RetreatDestinationAssessment incumbent)
    {
        const float tolerance = 1e-4f;
        if (candidate.NearestEnemyDistance > incumbent.NearestEnemyDistance + tolerance) return true;
        if (candidate.NearestEnemyDistance < incumbent.NearestEnemyDistance - tolerance) return false;
        if (candidate.NearestFriendlyDistance < incumbent.NearestFriendlyDistance - tolerance) return true;
        if (candidate.NearestFriendlyDistance > incumbent.NearestFriendlyDistance + tolerance) return false;
        return candidate.TravelDistance < incumbent.TravelDistance - tolerance;
    }

    private static float NearestDistance(SpatialPoint point, IReadOnlyList<SpatialPoint> positions)
    {
        var nearest = float.PositiveInfinity;
        foreach (var position in positions)
        {
            if (!IsFinite(position)) continue;
            nearest = MathF.Min(nearest, point.DistanceTo(position));
        }
        return nearest;
    }

    private static bool IsFinite(SpatialPoint point) =>
        float.IsFinite(point.X) && float.IsFinite(point.Y);
}
