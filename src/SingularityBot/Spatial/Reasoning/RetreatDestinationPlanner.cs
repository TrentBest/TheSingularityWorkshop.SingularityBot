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
    float TravelDistance)
{
    public float NearestThreatClearance { get; init; } = float.PositiveInfinity;
    public float ThreatExposureDps { get; init; }
    public float RouteThreatExposureDpsDistance { get; init; }
}

/// <summary>
/// One currently visible enemy weapon envelope, derived from authoritative
/// SC2 ResponseData and the enemy's live observation. Unknown weapons are omitted.
/// </summary>
public readonly record struct RetreatThreatEnvelope(
    SpatialPoint Position,
    float WeaponRange,
    float DamagePerSecond,
    float CollisionRadius);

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
        MapBounds playableBounds) =>
        Select(current, observedCollisionRadius, topology, observedFriendlies,
            observedEnemies, Array.Empty<RetreatThreatEnvelope>(), playableBounds);

    /// <summary>
    /// Builds footprint-clear routes and ranks their destinations against the
    /// known weapon envelopes of currently visible enemies. Threat evidence is
    /// optional; missing enemy weapon data never receives an invented range.
    /// </summary>
    public static RetreatDestinationAssessment? Select(
        SpatialPoint current,
        float observedCollisionRadius,
        SpatialTopology topology,
        IReadOnlyList<SpatialPoint> observedFriendlies,
        IReadOnlyList<SpatialPoint> observedEnemies,
        IReadOnlyList<RetreatThreatEnvelope> observedThreats,
        MapBounds playableBounds)
    {
        ArgumentNullException.ThrowIfNull(topology);
        ArgumentNullException.ThrowIfNull(observedFriendlies);
        ArgumentNullException.ThrowIfNull(observedEnemies);
        ArgumentNullException.ThrowIfNull(observedThreats);
        if (!float.IsFinite(observedCollisionRadius) || observedCollisionRadius < 0)
            return null;

        var mapPoint = new MapPoint(current.X, current.Y);
        var routeThreats = observedThreats.Select(threat => new SpatialRouteThreat(
            new MapPoint(threat.Position.X, threat.Position.Y), threat.WeaponRange,
            threat.DamagePerSecond, threat.CollisionRadius)).ToArray();
        var reachable = topology.GetFootprintReachableCells(mapPoint, observedCollisionRadius, routeThreats);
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

            var threat = AssessThreat(candidate, observedCollisionRadius, observedThreats);
            var assessment = new RetreatDestinationAssessment(
                candidate, nearestEnemy, nearestFriendly, cell.TravelDistance)
            {
                NearestThreatClearance = threat.Clearance,
                ThreatExposureDps = threat.ExposureDps,
                RouteThreatExposureDpsDistance = cell.ThreatExposureDpsDistance
            };
            if (best is null || IsBetter(assessment, best.Value))
                best = assessment;
        }

        return best;
    }

    /// <summary>
    /// Candidate-list variant for deterministic tactical tests and callers that
    /// already own pathability. Production retreat planning uses the topology overload.
    /// </summary>
    public static RetreatDestinationAssessment? Select(
        SpatialPoint current,
        IReadOnlyList<SpatialPoint> pathableCandidates,
        IReadOnlyList<SpatialPoint> observedFriendlies,
        IReadOnlyList<SpatialPoint> observedEnemies,
        IReadOnlyList<RetreatThreatEnvelope> observedThreats,
        float observedCollisionRadius,
        MapBounds playableBounds)
    {
        ArgumentNullException.ThrowIfNull(pathableCandidates);
        ArgumentNullException.ThrowIfNull(observedFriendlies);
        ArgumentNullException.ThrowIfNull(observedEnemies);
        ArgumentNullException.ThrowIfNull(observedThreats);
        if (!float.IsFinite(observedCollisionRadius) || observedCollisionRadius < 0 ||
            !playableBounds.IsValid || !IsFinite(current) ||
            !playableBounds.Contains(current) || observedEnemies.Count == 0)
            return null;

        RetreatDestinationAssessment? best = null;
        foreach (var candidate in pathableCandidates)
        {
            if (!IsFinite(candidate) || !playableBounds.Contains(candidate) ||
                candidate.DistanceTo(current) <= 1e-4f)
                continue;

            var nearestEnemy = NearestDistance(candidate, observedEnemies);
            if (!float.IsFinite(nearestEnemy))
                continue;
            var threat = AssessThreat(candidate, observedCollisionRadius, observedThreats);
            var assessment = new RetreatDestinationAssessment(
                candidate, nearestEnemy, NearestDistance(candidate, observedFriendlies),
                candidate.DistanceTo(current))
            {
                NearestThreatClearance = threat.Clearance,
                ThreatExposureDps = threat.ExposureDps
            };
            if (best is null || IsBetter(assessment, best.Value))
                best = assessment;
        }

        return best;
    }

    /// <summary>
    /// Prefer the lowest known weapon exposure accumulated along the selected route, then greatest weapon-envelope
    /// clearance, then enemy separation, friendly support, and least travel.
    /// Candidate generation and pathability remain the caller's responsibility.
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
        if (candidate.RouteThreatExposureDpsDistance < incumbent.RouteThreatExposureDpsDistance - tolerance) return true;
        if (candidate.RouteThreatExposureDpsDistance > incumbent.RouteThreatExposureDpsDistance + tolerance) return false;
        if (candidate.ThreatExposureDps < incumbent.ThreatExposureDps - tolerance) return true;
        if (candidate.ThreatExposureDps > incumbent.ThreatExposureDps + tolerance) return false;
        if (candidate.NearestThreatClearance > incumbent.NearestThreatClearance + tolerance) return true;
        if (candidate.NearestThreatClearance < incumbent.NearestThreatClearance - tolerance) return false;
        if (candidate.NearestEnemyDistance > incumbent.NearestEnemyDistance + tolerance) return true;
        if (candidate.NearestEnemyDistance < incumbent.NearestEnemyDistance - tolerance) return false;
        if (candidate.NearestFriendlyDistance < incumbent.NearestFriendlyDistance - tolerance) return true;
        if (candidate.NearestFriendlyDistance > incumbent.NearestFriendlyDistance + tolerance) return false;
        return candidate.TravelDistance < incumbent.TravelDistance - tolerance;
    }

    private static (float Clearance, float ExposureDps) AssessThreat(
        SpatialPoint candidate,
        float unitRadius,
        IReadOnlyList<RetreatThreatEnvelope> threats)
    {
        var nearestClearance = float.PositiveInfinity;
        var exposureDps = 0f;
        foreach (var threat in threats)
        {
            if (!IsFinite(threat.Position) ||
                !float.IsFinite(threat.WeaponRange) || threat.WeaponRange <= 0 ||
                !float.IsFinite(threat.DamagePerSecond) || threat.DamagePerSecond <= 0 ||
                !float.IsFinite(threat.CollisionRadius) || threat.CollisionRadius < 0)
                continue;

            var clearance = candidate.DistanceTo(threat.Position) -
                threat.WeaponRange - unitRadius - threat.CollisionRadius;
            nearestClearance = MathF.Min(nearestClearance, clearance);
            if (clearance <= 0)
                exposureDps += threat.DamagePerSecond;
        }

        return (nearestClearance, exposureDps);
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
