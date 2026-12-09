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
public sealed class ScoutingAdvisor : IStrategicAdvisor
{
    public AdvisorDomain Domain => AdvisorDomain.Intelligence;
    public GamePhase CurrentPhase { get; set; } = GamePhase.Early;
    public int ComputeWeight => AdvisorWorkScheduler.GetWeights(CurrentPhase)[Domain];
    private const float ArrivalRadius = 4f;
    private readonly Dictionary<ulong, MapPoint> _assignments = new();
    private readonly HashSet<string> _visitedObjectives = new(StringComparer.Ordinal);
    private readonly HashSet<string> _publishedPostingIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _remoteEnemyStructureObjectives = new(StringComparer.Ordinal);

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
        _remoteEnemyStructureObjectives.Clear();
    }

    public IReadOnlyDictionary<ulong, MapPoint> Plan(
        NormalizedObservation observation,
        SpatialMap map,
        IReadOnlyDictionary<uint, CombatWeaponProfile> weaponsByUnitType,
        SpatialGridSnapshot? visibilityGrid = null,
        IReadOnlySet<uint>? structureUnitTypeIds = null)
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
            // A waypoint is complete as soon as current vision reveals it,
            // even when another friendly unit supplied that vision. Requiring
            // the assigned scout to physically arrive would keep already-known
            // information at the front of the queue and waste scout travel.
            var objectiveRevealed = visibilityGrid is not null
                ? IsObjectiveVisible(target, visibilityGrid)
                : DistanceSquared(unit.PositionX, unit.PositionY, target.X, target.Y) <=
                  ArrivalRadius * ArrivalRadius;
            if (objectiveRevealed)
            {
                _visitedObjectives.Add(PointKey(target));
                _assignments.Remove(unit.Tag);
            }
        }

        // Work one sector at a time, beginning near our starting location and
        // progressing along the friendly-to-enemy axis. A sector is not left
        // until every observation sample in it has been visibly confirmed.
        var allObjectives = BuildObjectives(observation, map, structureUnitTypeIds);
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
                .OrderBy(point => _remoteEnemyStructureObjectives.Contains(PointKey(point)) ? 0 : 1)
                .ThenBy(point => DistanceSquared(unit.PositionX, unit.PositionY, point.X, point.Y))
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
        SpatialGridSnapshot? visibilityGrid = null,
        IReadOnlySet<uint>? structureUnitTypeIds = null)
    {
        ArgumentNullException.ThrowIfNull(board);
        var assignments = Plan(observation, map, weaponsByUnitType, visibilityGrid, structureUnitTypeIds);
        var currentIds = new HashSet<string>(StringComparer.Ordinal);
        var postings = new List<StrategicJobPosting>(assignments.Count);
        foreach (var (unitTag, point) in assignments.OrderBy(item => item.Key))
        {
            var id = $"scout:unit:{unitTag}";
            currentIds.Add(id);
            var isRemoteStructure = _remoteEnemyStructureObjectives.Contains(PointKey(point));
            postings.Add(board.Upsert(
                AdvisorDomain.Intelligence, id, StrategicJobKind.Scout,
                $"{point.X.ToString(System.Globalization.CultureInfo.InvariantCulture)},{point.Y.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
                1, isRemoteStructure ? priority + 40 : priority, observation.GameLoop,
                constraints: new Dictionary<string, string>
                {
                    ["unitTag"] = unitTag.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    ["objectiveType"] = isRemoteStructure ? "remote-enemy-structure-investigation" : "sector-observation"
                }));
        }

        foreach (var staleId in _publishedPostingIds.Except(currentIds, StringComparer.Ordinal).ToArray())
            board.Withdraw(AdvisorDomain.Intelligence, staleId);
        _publishedPostingIds.Clear();
        _publishedPostingIds.UnionWith(currentIds);
        return postings;
    }

    private IReadOnlyList<MapPoint> BuildObjectives(
        NormalizedObservation observation,
        SpatialMap map,
        IReadOnlySet<uint>? structureUnitTypeIds)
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

        _remoteEnemyStructureObjectives.Clear();
        if (structureUnitTypeIds is not null)
        {
            foreach (var enemyStructure in observation.Units.Where(unit =>
                unit.Alliance == UnitAlliance.Enemy && unit.IsLiveVisible &&
                unit.HasPosition && !observation.DeadUnitTags.Contains(unit.Tag) &&
                structureUnitTypeIds.Contains(unit.UnitTypeId)))
            {
                var point = new MapPoint(enemyStructure.PositionX, enemyStructure.PositionY);
                // Exclude the known enemy starting-base footprint. Remote structures
                // are investigation leads (possibly proxies), never proof of a proxy.
                if (map.Bounds.Contains(point) &&
                    (map.SpawnState.ResolvedEnemyStart is not MapPoint enemyStart ||
                     point.DistanceSquaredTo(enemyStart) > 12f * 12f))
                    _remoteEnemyStructureObjectives.Add(PointKey(point));
            }
        }

        var remoteStructurePoints = _remoteEnemyStructureObjectives
            .Select(ParsePointKey)
            .Where(point => point is not null)
            .Select(point => point!.Value)
            .ToArray();
        var objectives = new List<MapPoint>();
        if (map.SpawnState.ResolvedEnemyStart is null)
            objectives.AddRange(map.SpawnState.OpponentCandidates.Select(candidate => candidate.Position));

        foreach (var sector in OrderSectorsForSweep(map, remoteStructurePoints))
        {
            objectives.AddRange(remoteStructurePoints
                .Where(point => map.GetSector(point).Id == sector.Id)
                .OrderBy(point => point.DistanceSquaredTo(sector.Center)));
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

    private static IEnumerable<Sector> OrderSectorsForSweep(
        SpatialMap map,
        IReadOnlyList<MapPoint> remoteStructurePoints)
    {
        var remoteSectors = remoteStructurePoints.Select(point => map.GetSector(point).Id).ToHashSet();
        var friendlyStart = map.SpawnState.FriendlyStart;
        var directionVector = map.SpawnState.ResolvedEnemyStart is MapPoint enemyStart
            ? enemyStart - friendlyStart
            : map.Center - friendlyStart;
        if (directionVector.LengthSquared <= float.Epsilon)
            directionVector = new MapPoint(1, 0);
        var direction = directionVector.Normalize();
        var lateral = new MapPoint(-direction.Y, direction.X);
        return map.Sectors
            .OrderByDescending(sector => remoteSectors.Contains(sector.Id))
            .ThenBy(sector => MapPoint.Dot(sector.Center - friendlyStart, direction))
            .ThenBy(sector => MathF.Abs(MapPoint.Dot(
                sector.Center - friendlyStart, lateral)))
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

    private static MapPoint? ParsePointKey(string key)
    {
        var parts = key.Split(':');
        return parts.Length == 2 &&
            float.TryParse(parts[0], System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var x) &&
            float.TryParse(parts[1], System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var y)
                ? new MapPoint(x, y)
                : null;
    }

    private static float DistanceSquared(float x1, float y1, float x2, float y2)
    {
        var dx = x1 - x2;
        var dy = y1 - y2;
        return dx * dx + dy * dy;
    }
}
