#nullable enable annotations
using SingularityBot.Observation;
using SingularityBot.Spatial;

namespace SingularityBot.Behavior;

/// <summary>
/// Assigns individual non-worker combat units to distinct strategic scouting
/// points. Assignments remain stable until a unit reaches its current objective.
/// The advisor only reasons from observed map geometry and visible neutral
/// intelligence objects; it does not issue commands itself.
/// </summary>
public sealed class ScoutingAdvisor
{
    private const float ArrivalRadius = 4f;
    private readonly Dictionary<ulong, MapPoint> _assignments = new();
    private readonly HashSet<string> _visitedObjectives = new(StringComparer.Ordinal);
    private readonly HashSet<string> _publishedPostingIds = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<ulong, MapPoint> Assignments => _assignments;

    /// <summary>Clears match-local scouting state and withdraws this advisor's jobs.</summary>
    public void Reset(AdvisorJobBoard board)
    {
        ArgumentNullException.ThrowIfNull(board);
        foreach (var postingId in _publishedPostingIds)
            board.Withdraw(AdvisorDomain.Intelligence, postingId);
        _publishedPostingIds.Clear();
        _assignments.Clear();
        _visitedObjectives.Clear();
    }

    public IReadOnlyDictionary<ulong, MapPoint> Plan(
        NormalizedObservation observation,
        SpatialMap map,
        IReadOnlyDictionary<uint, CombatWeaponProfile> weaponsByUnitType,
        SpatialGridSnapshot? visibilityGrid = null)
    {
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(weaponsByUnitType);

        // Every eligible Marine receives an independent sector/objective assignment.
        // The strategic planner reserves each unit once, and the runtime excludes
        // these same reservations from combat and legacy rally movement.
        var combatUnits = observation.Units
            .Where(unit => unit.Alliance == UnitAlliance.Self &&
                unit.IsLiveVisible && unit.HasPosition &&
                !observation.DeadUnitTags.Contains(unit.Tag) &&
                unit.UnitKind.Equals("Marine", StringComparison.OrdinalIgnoreCase) &&
                weaponsByUnitType.TryGetValue(unit.UnitTypeId, out var weapon) &&
                weapon.IsUsable)
            .OrderBy(unit => unit.Tag)
            .ToArray();

        var liveTags = combatUnits.Select(unit => unit.Tag).ToHashSet();
        foreach (var stale in _assignments.Keys.Where(tag => !liveTags.Contains(tag)).ToArray())
            _assignments.Remove(stale);

        foreach (var unit in combatUnits)
        {
            if (!_assignments.TryGetValue(unit.Tag, out var target))
                continue;
            if (DistanceSquared(unit.PositionX, unit.PositionY, target.X, target.Y) <= ArrivalRadius * ArrivalRadius &&
                IsObjectiveVisible(target, visibilityGrid))
            {
                _visitedObjectives.Add(PointKey(target));
                _assignments.Remove(unit.Tag);
            }
        }

        // Work one sector at a time, beginning near our starting location and
        // progressing along the friendly-to-enemy axis. A sector is not left
        // until every observation sample in it has been visibly confirmed.
        var allObjectives = BuildObjectives(observation, map);
        var activeSector = allObjectives
            .Where(point => !_visitedObjectives.Contains(PointKey(point)))
            .Select(point => map.GetSector(point).Id)
            .Select(id => (SectorId?)id)
            .FirstOrDefault();
        var objectives = activeSector is SectorId sectorId
            ? allObjectives.Where(point => map.GetSector(point).Id == sectorId &&
                !_visitedObjectives.Contains(PointKey(point))).ToArray()
            : Array.Empty<MapPoint>();
        var reserved = _assignments.Values
            .Select(PointKey)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var unit in combatUnits)
        {
            if (_assignments.ContainsKey(unit.Tag))
                continue;

            var target = objectives
                .Where(point => !reserved.Contains(PointKey(point)))
                .OrderBy(point => DistanceSquared(unit.PositionX, unit.PositionY, point.X, point.Y))
                .ThenBy(point => point.X)
                .ThenBy(point => point.Y)
                .Select(point => (MapPoint?)point)
                .FirstOrDefault();

            if (target is not MapPoint objective)
                continue;

            _assignments[unit.Tag] = objective;
            reserved.Add(PointKey(objective));
        }

        return new Dictionary<ulong, MapPoint>(_assignments);
    }

    /// <summary>
    /// Publishes current scout assignments as Intelligence-owned strategic jobs.
    /// The board is the handoff to the planner; this method never issues SC2 actions.
    /// </summary>
    public IReadOnlyList<StrategicJobPosting> PublishJobs(
        NormalizedObservation observation,
        SpatialMap map,
        IReadOnlyDictionary<uint, CombatWeaponProfile> weaponsByUnitType,
        AdvisorJobBoard board,
        int priority = 60,
        SpatialGridSnapshot? visibilityGrid = null)
    {
        ArgumentNullException.ThrowIfNull(board);
        var assignments = Plan(observation, map, weaponsByUnitType, visibilityGrid);
        var currentIds = new HashSet<string>(StringComparer.Ordinal);
        var postings = new List<StrategicJobPosting>(assignments.Count);
        foreach (var (unitTag, point) in assignments.OrderBy(item => item.Key))
        {
            var id = $"scout:unit:{unitTag}";
            currentIds.Add(id);
            postings.Add(board.Upsert(
                AdvisorDomain.Intelligence, id, StrategicJobKind.Scout,
                $"{point.X.ToString(System.Globalization.CultureInfo.InvariantCulture)},{point.Y.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
                1, priority, observation.GameLoop,
                constraints: new Dictionary<string, string>
                {
                    ["unitTag"] = unitTag.ToString(System.Globalization.CultureInfo.InvariantCulture)
                }));
        }

        foreach (var staleId in _publishedPostingIds.Except(currentIds, StringComparer.Ordinal).ToArray())
            board.Withdraw(AdvisorDomain.Intelligence, staleId);
        _publishedPostingIds.Clear();
        _publishedPostingIds.UnionWith(currentIds);
        return postings;
    }

    private static IReadOnlyList<MapPoint> BuildObjectives(
        NormalizedObservation observation,
        SpatialMap map)
    {
        var neutralObjectives = observation.Units
            .Where(unit => unit.Alliance == UnitAlliance.Neutral && unit.IsLiveVisible &&
                unit.HasPosition && !observation.DeadUnitTags.Contains(unit.Tag))
            .Where(unit =>
                unit.UnitKind.Contains("Watchtower", StringComparison.OrdinalIgnoreCase) ||
                unit.UnitKind.Contains("XelNaga", StringComparison.OrdinalIgnoreCase) ||
                unit.UnitKind.Contains("Destructible", StringComparison.OrdinalIgnoreCase) ||
                unit.UnitKind.Contains("Debris", StringComparison.OrdinalIgnoreCase) ||
                unit.UnitKind.Contains("Rock", StringComparison.OrdinalIgnoreCase) ||
                unit.UnitKind.Contains("Blocker", StringComparison.OrdinalIgnoreCase))
            .Select(unit => new MapPoint(unit.PositionX, unit.PositionY))
            .Where(map.Bounds.Contains)
            .ToArray();

        var objectives = new List<MapPoint>();
        foreach (var sector in OrderSectorsForSweep(map))
        {
            objectives.AddRange(neutralObjectives
                .Where(point => map.GetSector(point).Id == sector.Id)
                .OrderBy(point => point.X)
                .ThenBy(point => point.Y));

            // Nine interior samples form a 3x3 observation pattern. They are
            // waypoints, not proof that every tile or hidden pocket is clear.
            for (var row = 0; row < 3; row++)
            for (var column = 0; column < 3; column++)
            {
                var point = new MapPoint(
                    sector.Bounds.MinX + sector.Bounds.Width * ((column + 0.5f) / 3f),
                    sector.Bounds.MinY + sector.Bounds.Height * ((row + 0.5f) / 3f));
                if (map.Bounds.Contains(point))
                    objectives.Add(point);
            }
        }

        return objectives.Distinct().ToArray();
    }

    private static IEnumerable<Sector> OrderSectorsForSweep(SpatialMap map)
    {
        var direction = (map.Side.EnemyStart - map.Side.FriendlyStart).Normalize();
        var lateral = new MapPoint(-direction.Y, direction.X);
        return map.Sectors
            .OrderBy(sector => MapPoint.Dot(sector.Center - map.Side.FriendlyStart, direction))
            .ThenBy(sector => MathF.Abs(MapPoint.Dot(
                sector.Center - map.Side.FriendlyStart, lateral)))
            .ThenBy(sector => sector.Id.Row)
            .ThenBy(sector => sector.Id.Column);
    }

    private static bool IsObjectiveVisible(MapPoint point, SpatialGridSnapshot? visibilityGrid)
    {
        // SC2 visibility image values: 0 = hidden, 1 = fogged, 2 = visible.
        // If the optional layer is unavailable, retain the legacy arrival
        // contract; when supplied, only current Visible evidence completes a sample.
        return visibilityGrid is null ||
            visibilityGrid.TryGetValue(point, out var value) && value == 2;
    }

    private static string PointKey(MapPoint point) =>
        $"{point.X:R}:{point.Y:R}";

    private static float DistanceSquared(float x1, float y1, float x2, float y2)
    {
        var dx = x1 - x2;
        var dy = y1 - y2;
        return dx * dx + dy * dy;
    }
}
