using SC2APIProtocol;
using SingularityBot.Observation;
using SingularityBot.Spatial;

namespace SingularityBot.Behavior;

/// <summary>
/// Live dispatcher for the match-local scout-job catalog. Map-derived and
/// observed objectives are opened once, retained for the match, and assigned
/// to capability-appropriate scouts. Overlords cover the friendly side and
/// expand into opponent-side sectors only when a completed friendly town hall
/// establishes ownership of a sector across the map divider. Overseers own
/// unrestricted opponent-side reconnaissance.
/// </summary>
public sealed class ZergExpansionScoutController
{
    public const float RetreatHealthFraction = 0.25f;
    public const float ZerglingRetreatHealthFraction = 0.50f;
    private const float ArrivalRadius = 2.5f;
    private readonly uint _moveAbilityId;
    private readonly ScoutJobCatalog _catalog = new();
    private readonly Dictionary<ulong, string> _assignments = new();
    private readonly Dictionary<ulong, uint> _orderMissingSince = new();
    private string _pendingJobId;
    private ulong? _pendingUnitTag;
    private bool _missingMapSideLogged;
    private bool _missingScoutLogged;
    private bool _preempted;
    private ulong? _openingScoutTag;
    private string _openingSectorJobId;
    private MapPoint? _openingSectorTarget;
    private readonly List<(string Id, string Kind, MapPoint Target, ScoutJobSide Side, ScoutUnitCapability Capabilities)> _seedQueue = new();
    private bool _seedQueueInitialized;
    private int _seedQueueCursor;
    private uint _lastExpansionRefreshGameLoop;

    public ZergExpansionScoutController(uint moveAbilityId)
    {
        if (moveAbilityId == 0)
            throw new ArgumentOutOfRangeException(nameof(moveAbilityId));
        _moveAbilityId = moveAbilityId;
    }

    public ScoutJobCatalog Catalog => _catalog;

    public IReadOnlyList<SC2APIProtocol.Action> Advance(
        NormalizedObservation observation, SpatialMap spatialMap)
    {
        ArgumentNullException.ThrowIfNull(observation);
        if (spatialMap is null)
        {
            if (!_missingMapSideLogged)
            {
                Console.WriteLine("[ZergScoutJobs] Waiting for playable map geometry and friendly start before opening map jobs.");
                _missingMapSideLogged = true;
            }
            return Array.Empty<SC2APIProtocol.Action>();
        }

        SeedJobs(observation, spatialMap);
        if (_preempted)
            return Array.Empty<SC2APIProtocol.Action>();

        var friendlies = observation.Units
            .Where(unit => unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                unit.HasPosition && !observation.DeadUnitTags.Contains(unit.Tag))
            .ToArray();
        var scouts = friendlies
            .Where(unit => IsScout(unit.UnitKind))
            .OrderBy(unit => unit.Tag)
            .ToArray();
        if (scouts.Length == 0)
        {
            if (!_missingScoutLogged)
            {
                Console.WriteLine("[ZergScoutJobs] No live scout is available; opened jobs remain queued.");
                _missingScoutLogged = true;
            }
            return Array.Empty<SC2APIProtocol.Action>();
        }

        var bases = friendlies
            .Where(unit => unit.BuildProgress >= 1f && IsBase(unit.UnitKind))
            .ToArray();

        // Survival preemption suspends no objective permanently: the active
        // job is deferred to the queue tail before the damaged scout retreats.
        foreach (var scout in scouts.Where(unit =>
            unit.UnitKind.Equals("Overlord", StringComparison.OrdinalIgnoreCase) ||
            unit.UnitKind.Equals("Zergling", StringComparison.OrdinalIgnoreCase)))
        {
            var retreatThreshold = scout.UnitKind.Equals("Zergling", StringComparison.OrdinalIgnoreCase)
                ? ZerglingRetreatHealthFraction
                : RetreatHealthFraction;
            if (scout.HealthMax <= 0 || scout.Health / scout.HealthMax > retreatThreshold)
                continue;

            DeferAssignment(scout.Tag);
            var nearestHome = bases
                .OrderBy(baseUnit => DistanceSquared(scout.PositionX, scout.PositionY,
                    baseUnit.PositionX, baseUnit.PositionY))
                .ThenBy(baseUnit => baseUnit.Tag)
                .FirstOrDefault();
            if (nearestHome is null ||
                DistanceSquared(scout.PositionX, scout.PositionY,
                    nearestHome.PositionX, nearestHome.PositionY) <= ArrivalRadius * ArrivalRadius ||
                HasMoveOrderNear(scout, nearestHome.PositionX, nearestHome.PositionY))
                continue;

            Console.WriteLine($"[ZergScoutJobs] Damaged {scout.UnitKind} {scout.Tag} retreating to base {nearestHome.Tag}; its scout job returned to the queue tail.");
            return new[] { Move(scout.Tag, nearestHome.PositionX, nearestHome.PositionY) };
        }

        ReconcileObservedOrders(scouts, observation);
        ReconcileAssignments(scouts, observation);

        // One outstanding action at a time keeps the SC2 action-result callback
        // unambiguous. The reservation itself prevents a second unit taking it.
        if (_pendingJobId is not null)
            return Array.Empty<SC2APIProtocol.Action>();

        foreach (var scout in scouts)
        {
            var isOverlord = scout.UnitKind.Equals("Overlord", StringComparison.OrdinalIgnoreCase);
            var isZergling = scout.UnitKind.Equals("Zergling", StringComparison.OrdinalIgnoreCase);
            if (isOverlord && (scout.HealthMax <= 0 ||
                    scout.Health / scout.HealthMax <= RetreatHealthFraction) ||
                isZergling && (scout.HealthMax <= 0 ||
                    scout.Health / scout.HealthMax <= ZerglingRetreatHealthFraction))
                continue;
            // Never commandeer a scout that already has an observed order.
            // Orders not created by this catalog (opening, transport, retreat,
            // or externally-issued movement) are still authoritative.
            if (_assignments.ContainsKey(scout.Tag) || scout.HasOrders)
                continue;

            var profile = CreateProfile(scout, spatialMap);
            var overlordOrdinal = scout.UnitKind.Equals("Overlord", StringComparison.OrdinalIgnoreCase)
                ? scouts.Where(unit => unit.UnitKind.Equals("Overlord", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(unit => unit.Tag).Select((unit, index) => (unit.Tag, Ordinal: index + 1))
                    .First(item => item.Tag == scout.Tag).Ordinal
                : int.MaxValue;
            // Retrieve the full eligible queue before applying territorial
            // policy. Filtering only the single top candidate can hide a valid
            // lower-priority job behind an ineligible opponent-side objective.
            var isZergling = scout.UnitKind.Equals("Zergling", StringComparison.OrdinalIgnoreCase);
            var candidates = _catalog.HighestPriority(
                isOverlord || isZergling ? ScoutJobScope.EntireMap : ScoutJobScope.OpponentsSide,
                profile, int.MaxValue);
            if (isZergling)
            {
                candidates = candidates.Where(candidate =>
                    candidate.Kind is not ("OpeningTransit" or "OpeningSectorSweep" or "OpponentStart") &&
                    candidate.Side is ScoutJobSide.Bot or ScoutJobSide.Neutral &&
                    !observation.Units.Any(enemy => enemy.Alliance == UnitAlliance.Enemy &&
                        enemy.IsLiveVisible && enemy.HasPosition &&
                        DistanceSquared(candidate.Target.X, candidate.Target.Y,
                            enemy.PositionX, enemy.PositionY) <= 144f))
                    .ToArray();
            }

            if (isOverlord)
            {
                // The first two Overlords establish distinct home/center coverage.
                // The third is deliberately sent across the map divider; an enemy-side
                // Hatchery is not a prerequisite for reconnaissance.
                candidates = candidates.Where(candidate =>
                    (candidate.Kind != "OpeningTransit" || overlordOrdinal <= 2) &&
                    (candidate.Kind != "OpeningSectorSweep" || scout.Tag == _openingScoutTag) &&
                    !(candidate.Kind == "SectorSweep" && _openingSectorTarget is MapPoint openingTarget &&
                        candidate.Target.DistanceSquaredTo(openingTarget) <= 0.01f) &&
                    !(candidate.Kind == "SectorSweep" &&
                        spatialMap.GetSector(candidate.Target).Id == spatialMap.GetSector(spatialMap.SpawnState.FriendlyStart).Id) &&
                    (overlordOrdinal >= 3 || candidate.Side != ScoutJobSide.Opponent))
                    .ToArray();
            }

            var job = isOverlord && overlordOrdinal >= 3
                ? candidates.FirstOrDefault(candidate => candidate.Side == ScoutJobSide.Opponent)
                    ?? candidates.FirstOrDefault()
                : candidates.FirstOrDefault();
            if (job is null)
                continue;
            if (!_catalog.Reserve(job.Id, scout.Tag))
                continue;

            _assignments[scout.Tag] = job.Id;
            if (job.Kind == "OpeningTransit")
                _openingScoutTag = scout.Tag;
            _pendingJobId = job.Id;
            _pendingUnitTag = scout.Tag;
            Console.WriteLine($"[ZergScoutJobs] {scout.UnitKind} {scout.Tag} reserved {job.Kind} job '{job.Id}' (priority={job.Priority}, opened={job.OpenedAtGameLoop}) at ({job.Target.X:F1},{job.Target.Y:F1}).");
            return new[] { Move(scout.Tag, job.Target.X, job.Target.Y) };
        }

        return Array.Empty<SC2APIProtocol.Action>();
    }

    /// <summary>
    /// Pauses new scout dispatch while higher-priority military control owns the
    /// action channel. Assigned jobs are retained and later resumed at queue tail.
    /// </summary>
    public void SuspendForPreemption()
    {
        _preempted = true;
        if (_pendingJobId is not null)
            return;

        foreach (var assignment in _assignments.ToArray())
        {
            _catalog.Suspend(assignment.Value);
            _assignments.Remove(assignment.Key);
            _orderMissingSince.Remove(assignment.Key);
        }
    }

    /// <summary>Releases military preemption and requeues suspended jobs at the tail.</summary>
    public void ResumeAfterPreemption()
    {
        _preempted = false;
        foreach (var job in _catalog.Jobs.Where(job => job.State == ScoutJobState.Suspended))
            _catalog.Resume(job.Id);
    }

    /// <summary>Reconciles the one submitted scout command with SC2's result.</summary>
    public void OnActionResult(ResponseAction response)
    {
        if (_pendingJobId is null || _pendingUnitTag is null ||
            response?.Result is not { Count: > 0 })
            return;

        var jobId = _pendingJobId;
        var unitTag = _pendingUnitTag.Value;
        if (response.Result[0] == ActionResult.Success)
        {
            _catalog.Begin(jobId, unitTag);
            Console.WriteLine($"[ZergScoutJobs] Move accepted for job '{jobId}' by scout {unitTag}; waiting for observed travel/arrival.");
        }
        else
        {
            _catalog.Defer(jobId);
            _assignments.Remove(unitTag);
            Console.WriteLine($"[ZergScoutJobs] Move rejected for job '{jobId}': {response.Result[0]}; job moved to queue tail.");
        }

        _pendingJobId = null;
        _pendingUnitTag = null;
    }

    private void SeedJobs(NormalizedObservation observation, SpatialMap map)
    {
        // The starting Overlord receives a direct, map-relative transit objective
        // before natural/resource discovery. Its next job is the same sector's
        // durable sweep checkpoint.
        if (_openingSectorTarget is null)
        {
            var openingSector = GetOpeningSector(map);
            if (openingSector is not null)
            {
                var target = openingSector.Center;
                _openingSectorTarget = target;
                var side = ToScoutJobSide(AssessScoutSide(map, target));
                OpenJob("opening-transit:overlord-1", "OpeningTransit", target,
                    side, map, observation.GameLoop, ScoutUnitCapability.Flyer | ScoutUnitCapability.Ground);
                _openingSectorJobId = $"opening-sector:{openingSector.Id.Column}:{openingSector.Id.Row}";
                OpenJob(_openingSectorJobId,
                    "OpeningSectorSweep", target, side, map, observation.GameLoop,
                    ScoutUnitCapability.Flyer);
            }
        }

        // Build the static map-derived queue once, then materialize only one
        // objective per observation frame. Dispatch never waits for the queue
        // to finish; the first Overlord can move while the rest is prepared.
        if (!_seedQueueInitialized)
        {
            var naturalSearch = ExpansionSitePlanner.FindNaturalSearchCandidates(map);
            for (var index = 0; index < naturalSearch.Count; index++)
            {
                var target = naturalSearch[index];
                _seedQueue.Add(($"natural-search:{index}", "NaturalSearch", target,
                    ScoutJobSide.Bot, ScoutUnitCapability.Flyer | ScoutUnitCapability.Ground));
            }

            foreach (var sector in map.Sectors)
            {
                var side = ToScoutJobSide(AssessScoutSide(map, sector.Center));
                _seedQueue.Add(($"sector:{sector.Id.Column}:{sector.Id.Row}", "SectorSweep",
                    sector.Center, side, ScoutUnitCapability.Flyer | ScoutUnitCapability.Ground));
            }

            foreach (var candidate in map.SpawnState.OpponentCandidates.Where(candidate =>
                candidate.Position.DistanceSquaredTo(map.SpawnState.FriendlyStart) > 0.0001f))
                _seedQueue.Add(("opponent-start:" + candidate.Id, "OpponentStart",
                    candidate.Position, ScoutJobSide.Opponent,
                    ScoutUnitCapability.Flyer | ScoutUnitCapability.Overseer));

            _seedQueueInitialized = true;
        }

        if (_seedQueueCursor < _seedQueue.Count)
        {
            var pending = _seedQueue[_seedQueueCursor++];
            OpenJob(pending.Id, pending.Kind, pending.Target, pending.Side,
                map, observation.GameLoop, pending.Capabilities);
        }

        // Resource clustering is deliberately lower-frequency work. Once the
        // static map queue is ready, refresh observed expansion intelligence at
        // a bounded cadence rather than reclustering every frame.
        if (_seedQueueCursor >= _seedQueue.Count &&
            (_lastExpansionRefreshGameLoop == 0 ||
             observation.GameLoop - _lastExpansionRefreshGameLoop >= 32))
        {
            _lastExpansionRefreshGameLoop = observation.GameLoop;
            var observedSites = GetDistinctSiteTargets(
                ExpansionSitePlanner.FindTownHallCandidates(observation, map));
            foreach (var target in observedSites)
            {
                var stableTarget = new MapPoint(MathF.Round(target.X), MathF.Round(target.Y));
                var side = ToScoutJobSide(AssessScoutSide(map, stableTarget));
                var id = $"expansion:{stableTarget.X:F0}:{stableTarget.Y:F0}";
                OpenJob(id, "ObservedExpansion", stableTarget, side, map,
                    observation.GameLoop, ScoutUnitCapability.Flyer | ScoutUnitCapability.Ground);
            }
        }
    }

    private static ScoutJobSide ToScoutJobSide(MapSide side) => side switch
    {
        MapSide.Friendly => ScoutJobSide.Bot,
        MapSide.Enemy => ScoutJobSide.Opponent,
        MapSide.Neutral => ScoutJobSide.Neutral,
        _ => ScoutJobSide.Unknown
    };

    private static MapSide AssessScoutSide(SpatialMap map, MapPoint point)
    {
        if (map.Side is not null)
            return map.Side.Assess(point);

        var friendlyStart = map.SpawnState.FriendlyStart;
        var candidate = map.SpawnState.OpponentCandidates
            .Where(item => item.Position.DistanceSquaredTo(friendlyStart) > 0.0001f)
            .OrderBy(item => item.Position.DistanceSquaredTo(map.Center))
            .ThenBy(item => item.Id, StringComparer.Ordinal)
            .FirstOrDefault();
        if (string.IsNullOrEmpty(candidate.Id))
            return MapSide.Unknown;

        var direction = candidate.Position - friendlyStart;
        if (direction.LengthSquared <= 0.0001f)
            return MapSide.Unknown;
        direction = direction.Normalize();
        var midpoint = (candidate.Position + friendlyStart) * 0.5f;
        var signedDistance = MapPoint.Dot(point - midpoint, direction);
        if (MathF.Abs(signedDistance) <= 0.25f)
            return MapSide.Neutral;
        return signedDistance < 0 ? MapSide.Friendly : MapSide.Enemy;
    }

    private static Sector? GetOpeningSector(SpatialMap map)
    {
        var friendlyStart = map.SpawnState.FriendlyStart;
        var enemyStart = map.SpawnState.ResolvedEnemyStart;
        if (enemyStart is null)
        {
            var candidate = map.SpawnState.OpponentCandidates
                .Where(item => item.Position.DistanceSquaredTo(friendlyStart) > 0.0001f)
                .OrderBy(item => item.Position.DistanceSquaredTo(map.Center))
                .ThenBy(item => item.Id, StringComparer.Ordinal)
                .FirstOrDefault();
            if (!string.IsNullOrEmpty(candidate.Id))
                enemyStart = candidate.Position;
        }

        var direction = enemyStart is MapPoint resolved
            ? resolved - friendlyStart
            : map.Center - friendlyStart;
        if (direction.LengthSquared <= 0.0001f)
            direction = new MapPoint(1, 0);
        direction = direction.Normalize();
        var friendlySector = map.GetSector(friendlyStart);

        return map.GetNeighbors(friendlySector.Id)
            .Select(sector =>
            {
                var offset = sector.Center - friendlyStart;
                var projection = MapPoint.Dot(offset, direction);
                var perpendicular = MathF.Abs(offset.X * direction.Y - offset.Y * direction.X);
                return (Sector: sector, Projection: projection, Perpendicular: perpendicular);
            })
            .Where(candidate => candidate.Projection > 0)
            .OrderBy(candidate => candidate.Perpendicular)
            .ThenBy(candidate => candidate.Projection)
            .ThenBy(candidate => candidate.Sector.Id.Row)
            .ThenBy(candidate => candidate.Sector.Id.Column)
            .Select(candidate => candidate.Sector)
            .FirstOrDefault();
    }

    private void OpenJob(
        string id, string kind, MapPoint target, ScoutJobSide side,
        SpatialMap map, uint gameLoop,
        ScoutUnitCapability requiredCapabilities)
    {
        if (!map.Bounds.Contains(target))
            return;
        var quadrant = map.GetQuadrant(target).Kind.ToString();
        _catalog.Open(id, kind, target, side, quadrant, gameLoop,
            requiredCapabilities);
    }

    private void ReconcileObservedOrders(
        IReadOnlyList<UnitObservationFacts> scouts,
        NormalizedObservation observation)
    {
        foreach (var scout in scouts)
        {
            foreach (var order in scout.Orders.Where(order =>
                order.AbilityId == _moveAbilityId &&
                order.TargetPositionX.HasValue && order.TargetPositionY.HasValue))
            {
                var target = new MapPoint(order.TargetPositionX.Value, order.TargetPositionY.Value);
                var matching = _catalog.Jobs
                    .Where(job => job.State == ScoutJobState.Available ||
                        job.State == ScoutJobState.Reserved && job.AssignedUnitTag == scout.Tag)
                    .Where(job => job.Target.DistanceSquaredTo(target) <= 9f)
                    .OrderByDescending(job => job.Priority)
                    .ThenBy(job => job.QueueOrder)
                    .FirstOrDefault();
                if (matching is null)
                    continue;
                if (matching.State == ScoutJobState.Available)
                    _catalog.Reserve(matching.Id, scout.Tag);
                _catalog.Begin(matching.Id, scout.Tag);
                _assignments[scout.Tag] = matching.Id;
                _orderMissingSince.Remove(scout.Tag);
                if (_pendingUnitTag == scout.Tag)
                {
                    _pendingJobId = null;
                    _pendingUnitTag = null;
                }
                break;
            }
        }
    }

    private void ReconcileAssignments(
        IReadOnlyList<UnitObservationFacts> scouts,
        NormalizedObservation observation)
    {
        var byTag = scouts.ToDictionary(unit => unit.Tag);
        foreach (var assignment in _assignments.ToArray())
        {
            var job = _catalog.Jobs.FirstOrDefault(candidate => candidate.Id == assignment.Value);
            if (job is null)
            {
                _assignments.Remove(assignment.Key);
                continue;
            }
            if (!byTag.TryGetValue(assignment.Key, out var scout))
            {
                if (_openingScoutTag == assignment.Key)
                    _openingScoutTag = null;
                _catalog.Defer(job.Id);
                _assignments.Remove(assignment.Key);
                _orderMissingSince.Remove(assignment.Key);
                if (_pendingUnitTag == assignment.Key)
                {
                    _pendingJobId = null;
                    _pendingUnitTag = null;
                }
                continue;
            }

            if (DistanceSquared(scout.PositionX, scout.PositionY, job.Target.X, job.Target.Y) <=
                ArrivalRadius * ArrivalRadius)
            {
                _catalog.Complete(job.Id, observation.GameLoop);
                if (job.Kind == "OpeningTransit" && _openingSectorJobId is not null)
                    _catalog.Complete(_openingSectorJobId, observation.GameLoop);
                _assignments.Remove(assignment.Key);
                _orderMissingSince.Remove(assignment.Key);
                if (_pendingUnitTag == assignment.Key)
                {
                    _pendingJobId = null;
                    _pendingUnitTag = null;
                }
                Console.WriteLine($"[ZergScoutJobs] Scout {scout.Tag} reached '{job.Id}'; job retained as completed evidence.");
                continue;
            }

            var hasTargetOrder = scout.Orders.Any(order =>
                order.AbilityId == _moveAbilityId &&
                order.TargetPositionX.HasValue && order.TargetPositionY.HasValue &&
                DistanceSquared(order.TargetPositionX.Value, order.TargetPositionY.Value,
                    job.Target.X, job.Target.Y) <= 9f);
            if (hasTargetOrder || _pendingUnitTag == scout.Tag)
            {
                _orderMissingSince.Remove(scout.Tag);
                continue;
            }

            // Action acceptance and order visibility are separate observations.
            // Give the SC2 order up to 16 game loops to appear before treating
            // it as preempted/lost and returning the durable job to the queue.
            if (job.State == ScoutJobState.InProgress)
            {
                if (!_orderMissingSince.TryGetValue(scout.Tag, out var missingSince))
                {
                    _orderMissingSince[scout.Tag] = observation.GameLoop;
                    continue;
                }
                if (observation.GameLoop - missingSince >= 16)
                {
                    _catalog.Defer(job.Id);
                    _assignments.Remove(assignment.Key);
                    _orderMissingSince.Remove(scout.Tag);
                }
            }
        }
    }

    private void DeferAssignment(ulong unitTag)
    {
        if (!_assignments.Remove(unitTag, out var jobId))
            return;
        _catalog.Defer(jobId);
        _orderMissingSince.Remove(unitTag);
        if (_pendingUnitTag == unitTag)
        {
            _pendingJobId = null;
            _pendingUnitTag = null;
        }
    }

    private static HashSet<SectorId> GetOwnedOpponentSectors(
        IReadOnlyList<UnitObservationFacts> friendlies, SpatialMap map)
    {
        var owned = new HashSet<SectorId>();
        if (map.Side is null)
            return owned;

        foreach (var townHall in friendlies.Where(unit =>
            unit.BuildProgress >= 1f && IsBase(unit.UnitKind)))
        {
            var position = new MapPoint(townHall.PositionX, townHall.PositionY);
            if (map.Side.Assess(position) == MapSide.Enemy)
                owned.Add(map.GetSector(position).Id);
        }

        return owned;
    }

    private static bool IsAdjacentToOwnedSector(
        MapPoint target, IReadOnlySet<SectorId> ownedOpponentSectors, SpatialMap map)
    {
        if (ownedOpponentSectors.Count == 0 || map.Side?.Assess(target) != MapSide.Enemy)
            return false;

        var targetSector = map.GetSector(target).Id;
        return ownedOpponentSectors.Any(owned =>
            Math.Abs(owned.Column - targetSector.Column) <= 1 &&
            Math.Abs(owned.Row - targetSector.Row) <= 1 &&
            (owned.Column != targetSector.Column || owned.Row != targetSector.Row));
    }

    private static ScoutUnitProfile CreateProfile(UnitObservationFacts scout, SpatialMap map)
    {
        var capabilities = scout.UnitKind.Equals("Zergling", StringComparison.OrdinalIgnoreCase)
            ? ScoutUnitCapability.Ground
            : ScoutUnitCapability.Flyer;
        if (scout.UnitKind.Equals("Overseer", StringComparison.OrdinalIgnoreCase))
            capabilities |= ScoutUnitCapability.Overseer;
        var startQuadrant = map.GetQuadrant(map.SpawnState.FriendlyStart).Kind.ToString();
        return new ScoutUnitProfile(scout.Tag,
            new MapPoint(scout.PositionX, scout.PositionY), capabilities, startQuadrant);
    }

    private static IReadOnlyList<MapPoint> GetDistinctSiteTargets(
        IReadOnlyList<MapPoint> placementCandidates)
    {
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

    private static bool IsScout(string kind) =>
        kind.Equals("Overlord", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("Overseer", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("Zergling", StringComparison.OrdinalIgnoreCase);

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
