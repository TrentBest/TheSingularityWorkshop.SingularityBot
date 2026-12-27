using SC2APIProtocol;
using SingularityBot.Observation;
using SingularityBot.Spatial;

namespace SingularityBot.Behavior;

/// <summary>
/// Runs one evidence-gated Queen creep-tumor cycle at a time:
/// query legal creep placement, move a non-injector Queen to the frontier,
/// cast, confirm the observed tumor, then keep that Queen forward. A per-Queen
/// cooldown prevents an immediate recast while other mobile Queens can advance.
/// SC2 placement-query results are the authority
/// for creep and footprint legality; missing evidence never becomes a blind cast.
/// </summary>
public sealed class ZergQueenTumorController
{
    public const float TumorEnergyCost = 25f;
    private const float ArrivalRadius = 2.5f;
    private const uint RetryDelayGameLoops = 224;

    private enum Phase
    {
        WaitingForQueen,
        QueryingPlacement,
        MovingToFrontier,
        AwaitingTumor
    }

    private enum PendingAction
    {
        None,
        MoveToFrontier,
        CastTumor
    }

    private readonly uint _moveAbilityId;
    private readonly uint _tumorAbilityId;
    private readonly List<(MapPoint Target, MapPoint Source)> _candidates = new();
    private Phase _phase;
    private PendingAction _pendingAction;
    private bool _queryPending;
    private bool _queryInFlight;
    private bool _frontierMoveAccepted;
    private readonly Dictionary<ulong, uint> _queenCooldownUntil = new();
    private ulong _queenTag;
    private MapPoint? _target;
    private MapPoint? _staging;
    private uint _lastGameLoop;
    private uint _retryAfterGameLoop;
    private float _queenEnergyBeforeCast;

    public ZergQueenTumorController(uint moveAbilityId, uint tumorAbilityId)
    {
        if (moveAbilityId == 0)
            throw new ArgumentOutOfRangeException(nameof(moveAbilityId));
        if (tumorAbilityId == 0)
            throw new ArgumentOutOfRangeException(nameof(tumorAbilityId));
        _moveAbilityId = moveAbilityId;
        _tumorAbilityId = tumorAbilityId;
        _phase = Phase.WaitingForQueen;
    }

    public string State { get; private set; } = "WaitingForMobileQueen";
    public ulong? AssignedQueenTag => _queenTag == 0 ? null : _queenTag;
    public MapPoint? TumorTarget => _target;
    public MapPoint? FrontierStagingPoint => _staging;
    public bool HasPendingPlacementQuery => _queryInFlight;
    public bool HasPendingAction => _pendingAction != PendingAction.None;

    public IReadOnlyList<SC2APIProtocol.Action> Advance(
        NormalizedObservation observation,
        SpatialMap spatialMap,
        ulong? injectorQueenTag,
        ulong? mainHatcheryTag)
    {
        ArgumentNullException.ThrowIfNull(observation);
        _lastGameLoop = observation.GameLoop;

        if (_queenTag != 0 && FindQueen(observation, _queenTag) is null)
        {
            ResetCycle("AssignedQueenNoLongerVisible");
            return Array.Empty<SC2APIProtocol.Action>();
        }

        if (_phase is Phase.MovingToFrontier or Phase.AwaitingTumor &&
            _target is MapPoint observedTarget && HasObservedTumor(observation, observedTarget))
        {
            _queenCooldownUntil[_queenTag] = checked(observation.GameLoop + RetryDelayGameLoops);
            Console.WriteLine($"[ZergQueenTumor] Creep tumor observed near ({observedTarget.X:F1},{observedTarget.Y:F1}); Queen {_queenTag} remains forward and is cooling down.");
            ResetCycle("TumorObservedQueenHoldingForward");
        }

        if (_phase == Phase.WaitingForQueen)
        {
            if (observation.GameLoop < _retryAfterGameLoop)
                return Array.Empty<SC2APIProtocol.Action>();
            if (spatialMap is null)
            {
                State = "WaitingForPlayableMapGeometry";
                return Array.Empty<SC2APIProtocol.Action>();
            }

            var bases = GetCompletedBases(observation);
            var queen = SelectMobileQueen(observation, bases, injectorQueenTag, mainHatcheryTag);
            if (queen is null)
            {
                State = "WaitingForNonInjectorQueenWithEnergy";
                return Array.Empty<SC2APIProtocol.Action>();
            }

            var home = ResolveHomeBase(observation, bases, queen, mainHatcheryTag);
            if (home is null)
            {
                State = "WaitingForVisibleHomeTownHall";
                return Array.Empty<SC2APIProtocol.Action>();
            }

            _queenTag = queen.Tag;
            BuildCandidates(observation, spatialMap, home);
            if (_candidates.Count == 0)
            {
                ResetCycle("WaitingForCreepFrontierEvidence");
                return Array.Empty<SC2APIProtocol.Action>();
            }

            _queryPending = true;
            _phase = Phase.QueryingPlacement;
            State = "QueryingCreepFrontierPlacement";
            Console.WriteLine($"[ZergQueenTumor] Queen {_queenTag} selected separately from injector {injectorQueenTag?.ToString() ?? "none"}; querying {_candidates.Count} candidate frontier placements.");
            return Array.Empty<SC2APIProtocol.Action>();
        }

        if (_phase == Phase.QueryingPlacement)
            return Array.Empty<SC2APIProtocol.Action>();

        var assignedQueen = FindQueen(observation, _queenTag);
        if (assignedQueen is null)
        {
            ResetCycle("AssignedQueenNoLongerVisible");
            return Array.Empty<SC2APIProtocol.Action>();
        }

        if (_phase == Phase.MovingToFrontier)
        {
            if (_target is not MapPoint target || _staging is not MapPoint staging)
                return Array.Empty<SC2APIProtocol.Action>();

            if (_pendingAction == PendingAction.MoveToFrontier && HasMoveOrderNear(assignedQueen, staging))
            {
                _pendingAction = PendingAction.None;
                _frontierMoveAccepted = true;
                State = "FrontierMoveObservedAwaitingArrival";
            }
            if (_pendingAction == PendingAction.CastTumor &&
                assignedQueen.Energy <= _queenEnergyBeforeCast - TumorEnergyCost + 0.5f)
            {
                _pendingAction = PendingAction.None;
                _phase = Phase.AwaitingTumor;
                State = "TumorEnergySpendObservedAwaitingStructure";
            }

            if (_phase == Phase.AwaitingTumor)
                return Array.Empty<SC2APIProtocol.Action>();

            if (DistanceSquared(assignedQueen.PositionX, assignedQueen.PositionY, staging.X, staging.Y) <=
                ArrivalRadius * ArrivalRadius)
            {
                if (assignedQueen.Energy + 0.01f < TumorEnergyCost)
                {
                    State = "FrontierQueenAwaitingTumorEnergy";
                    return Array.Empty<SC2APIProtocol.Action>();
                }
                if (_pendingAction != PendingAction.None)
                    return Array.Empty<SC2APIProtocol.Action>();

                _queenEnergyBeforeCast = assignedQueen.Energy;
                _pendingAction = PendingAction.CastTumor;
                State = "TumorCastSubmitted";
                Console.WriteLine($"[ZergQueenTumor] Queen {_queenTag} submitting tumor at ({target.X:F1},{target.Y:F1}); energy={assignedQueen.Energy:F0}.");
                return new[] { CreateTumor(_queenTag, target) };
            }

            if (HasMoveOrderNear(assignedQueen, staging))
            {
                State = "QueenMovingToCreepFrontier";
                return Array.Empty<SC2APIProtocol.Action>();
            }
            if (_frontierMoveAccepted || _pendingAction != PendingAction.None)
            {
                State = "AwaitingFrontierMoveObservation";
                return Array.Empty<SC2APIProtocol.Action>();
            }

            _pendingAction = PendingAction.MoveToFrontier;
            State = "QueenMoveToCreepFrontierSubmitted";
            return new[] { Move(_queenTag, staging) };
        }

        if (_phase == Phase.AwaitingTumor)
        {
            State = "AwaitingObservedCreepTumor";
            return Array.Empty<SC2APIProtocol.Action>();
        }

        return Array.Empty<SC2APIProtocol.Action>();
    }

    public RequestQuery TakeQueryRequest()
    {
        if (!_queryPending || _queenTag == 0 || _candidates.Count == 0)
            return null;

        _queryPending = false;
        _queryInFlight = true;
        var query = new RequestQuery { IgnoreResourceRequirements = true };
        foreach (var candidate in _candidates)
            query.Placements.Add(new RequestQueryBuildingPlacement
            {
                AbilityId = checked((int)_tumorAbilityId),
                TargetPos = new Point2D { X = candidate.Target.X, Y = candidate.Target.Y },
                PlacingUnitTag = _queenTag
            });
        return query;
    }

    public void OnQueryResult(ResponseQuery response)
    {
        if (!_queryInFlight)
            return;

        _queryInFlight = false;
        var count = Math.Min(response?.Placements.Count ?? 0, _candidates.Count);
        for (var index = 0; index < count; index++)
        {
            if (response.Placements[index].Result != ActionResult.Success)
                continue;

            _target = _candidates[index].Target;
            var towardSource = _candidates[index].Source - _target.Value;
            var direction = towardSource.LengthSquared > 0.001f
                ? towardSource.Normalize()
                : new MapPoint(0, 0);
            _staging = _target.Value + direction * 2f;
            _phase = Phase.MovingToFrontier;
            State = "CreepFrontierPlacementApproved";
            Console.WriteLine($"[ZergQueenTumor] SC2 approved creep tumor placement ({_target.Value.X:F1},{_target.Value.Y:F1}); Queen {_queenTag} will move to staging.");
            return;
        }

        ResetCycle("NoLegalCreepFrontierPlacement");
        _retryAfterGameLoop = checked(_lastGameLoop + RetryDelayGameLoops);
        Console.WriteLine($"[ZergQueenTumor] SC2 rejected all {count} tumor placements; waiting for new creep/visibility evidence before retrying.");
    }

    public void OnActionResult(ResponseAction response)
    {
        if (_pendingAction == PendingAction.None || response?.Result is not { Count: > 0 })
            return;

        var submitted = _pendingAction;
        _pendingAction = PendingAction.None;
        if (response.Result[0] != ActionResult.Success)
        {
            Console.WriteLine($"[ZergQueenTumor] {submitted} rejected: {response.Result[0]}.");
            ResetCycle("TumorActionRejected:" + response.Result[0]);
            _retryAfterGameLoop = checked(_lastGameLoop + RetryDelayGameLoops);
            return;
        }

        switch (submitted)
        {
            case PendingAction.MoveToFrontier:
                _frontierMoveAccepted = true;
                State = "FrontierMoveAcceptedAwaitingArrival";
                break;
            case PendingAction.CastTumor:
                _phase = Phase.AwaitingTumor;
                State = "TumorCastAcceptedAwaitingObservedStructure";
                break;
        }
    }

    private void BuildCandidates(
        NormalizedObservation observation,
        SpatialMap spatialMap,
        UnitObservationFacts home)
    {
        _candidates.Clear();
        var homePoint = new MapPoint(home.PositionX, home.PositionY);
        var towardCenter = spatialMap.Center - homePoint;
        if (towardCenter.LengthSquared <= 0.001f)
            towardCenter = new MapPoint(1, 0);
        else
            towardCenter = towardCenter.Normalize();

        var sourcePoints = observation.Units.Where(unit =>
                unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible && unit.HasPosition &&
                !observation.DeadUnitTags.Contains(unit.Tag) && unit.BuildProgress >= 1f &&
                (IsBase(unit.UnitKind) || IsCreepTumor(unit.UnitKind)))
            .Select(unit => new MapPoint(unit.PositionX, unit.PositionY))
            .Distinct()
            .ToArray();

        // Follow only the connected local creep-source chain. This prevents a
        // Queen stationed at the natural from selecting the other base's frontier.
        var connectedSources = new HashSet<MapPoint> { homePoint };
        var frontier = new Queue<MapPoint>();
        frontier.Enqueue(homePoint);
        while (frontier.Count > 0)
        {
            var current = frontier.Dequeue();
            foreach (var source in sourcePoints)
            {
                if (connectedSources.Contains(source) ||
                    current.DistanceSquaredTo(source) > 196f)
                    continue;
                connectedSources.Add(source);
                frontier.Enqueue(source);
            }
        }

        var sources = connectedSources
            .OrderByDescending(point => point.DistanceSquaredTo(homePoint))
            .ThenBy(point => point.X)
            .ThenBy(point => point.Y)
            .ToArray();

        foreach (var source in sources)
        {
            var direction = source - homePoint;
            if (direction.LengthSquared <= 0.001f)
                direction = towardCenter;
            else
                direction = direction.Normalize();

            var lateral = new MapPoint(-direction.Y, direction.X);
            foreach (var radius in new[] { 11f, 9f, 7f })
            foreach (var offset in new[] { -2f, 0f, 2f })
            {
                var point = source + direction * radius + lateral * offset;
                if (!spatialMap.Bounds.Contains(point))
                    continue;
                if (_candidates.Any(candidate => candidate.Target.DistanceSquaredTo(point) < 4f))
                    continue;
                _candidates.Add((point, source));
            }
        }
    }

    private static UnitObservationFacts[] GetCompletedBases(NormalizedObservation observation) =>
        observation.Units.Where(unit =>
            unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible && unit.HasPosition &&
            !observation.DeadUnitTags.Contains(unit.Tag) && unit.BuildProgress >= 1f &&
            IsBase(unit.UnitKind)).ToArray();

    private UnitObservationFacts SelectMobileQueen(
        NormalizedObservation observation,
        IReadOnlyList<UnitObservationFacts> bases,
        ulong? injectorQueenTag,
        ulong? mainHatcheryTag)
    {
        var reservedInjectorTags = new HashSet<ulong>();
        if (injectorQueenTag is ulong mainInjectorTag)
        {
            reservedInjectorTags.Add(mainInjectorTag);

            // Reserve the nearest Queen to every completed town hall as its
            // local injector. This prevents the tumor planner from stealing a
            // secondary-base injector while the opener's injector controller
            // maintains the per-town-hall assignments.
            var unassignedQueens = observation.Units.Where(unit =>
                    unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible && unit.HasPosition &&
                    !observation.DeadUnitTags.Contains(unit.Tag) && unit.BuildProgress >= 1f &&
                    unit.UnitKind.Equals("Queen", StringComparison.OrdinalIgnoreCase) &&
                    unit.Tag != mainInjectorTag)
                .ToList();
            foreach (var townHall in bases
                         .OrderBy(unit => unit.Tag == mainHatcheryTag ? 0 : 1)
                         .ThenBy(unit => unit.Tag))
            {
                var localInjector = unassignedQueens
                    .OrderBy(unit => DistanceSquared(unit.PositionX, unit.PositionY,
                        townHall.PositionX, townHall.PositionY))
                    .ThenBy(unit => unit.Tag)
                    .FirstOrDefault();
                if (localInjector is null)
                    continue;

                reservedInjectorTags.Add(localInjector.Tag);
                unassignedQueens.Remove(localInjector);
            }
        }

        var completedQueens = observation.Units.Where(unit =>
            unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible && unit.HasPosition &&
            !observation.DeadUnitTags.Contains(unit.Tag) && unit.BuildProgress >= 1f &&
            unit.UnitKind.Equals("Queen", StringComparison.OrdinalIgnoreCase) &&
            !reservedInjectorTags.Contains(unit.Tag) &&
            (!_queenCooldownUntil.TryGetValue(unit.Tag, out var cooldownUntil) || observation.GameLoop >= cooldownUntil) &&
            !unit.HasOrders && unit.Orders.Count == 0).ToArray();
        if (completedQueens.Length == 0)
            return null;

        if (bases.Count == 0)
            return completedQueens.OrderBy(unit => unit.Tag).First();

        return completedQueens
            .OrderBy(queen => bases.Min(baseUnit =>
                DistanceSquared(queen.PositionX, queen.PositionY, baseUnit.PositionX, baseUnit.PositionY)))
            .ThenBy(queen => queen.Tag)
            .First();
    }

    private static UnitObservationFacts ResolveHomeBase(
        NormalizedObservation observation,
        IReadOnlyList<UnitObservationFacts> bases,
        UnitObservationFacts queen,
        ulong? mainHatcheryTag)
    {
        return bases.OrderBy(unit =>
                DistanceSquared(queen.PositionX, queen.PositionY, unit.PositionX, unit.PositionY))
            .ThenBy(unit => unit.Tag == mainHatcheryTag ? 0 : 1)
            .ThenBy(unit => unit.Tag)
            .FirstOrDefault();
    }

    private static UnitObservationFacts FindQueen(NormalizedObservation observation, ulong tag) =>
        observation.Units.FirstOrDefault(unit =>
            unit.Tag == tag && unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
            !observation.DeadUnitTags.Contains(unit.Tag) &&
            unit.UnitKind.Equals("Queen", StringComparison.OrdinalIgnoreCase));

    private static bool HasObservedTumor(NormalizedObservation observation, MapPoint target) =>
        observation.Units.Any(unit =>
            unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible && unit.HasPosition &&
            !observation.DeadUnitTags.Contains(unit.Tag) && IsCreepTumor(unit.UnitKind) &&
            DistanceSquared(unit.PositionX, unit.PositionY, target.X, target.Y) <= 16f);

    private static bool IsBase(string kind) =>
        kind.Equals("Hatchery", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("Lair", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("Hive", StringComparison.OrdinalIgnoreCase);

    private static bool IsCreepTumor(string kind) =>
        kind.Contains("CreepTumor", StringComparison.OrdinalIgnoreCase);

    private bool HasMoveOrderNear(UnitObservationFacts unit, MapPoint target) =>
        unit.Orders.Any(order => order.AbilityId == _moveAbilityId &&
            order.TargetPositionX.HasValue && order.TargetPositionY.HasValue &&
            DistanceSquared(order.TargetPositionX.Value, order.TargetPositionY.Value, target.X, target.Y) <= 9f);

    private SC2APIProtocol.Action Move(ulong tag, MapPoint target) => new()
    {
        ActionRaw = new ActionRaw
        {
            UnitCommand = new ActionRawUnitCommand
            {
                AbilityId = checked((int)_moveAbilityId),
                UnitTags = { tag },
                TargetWorldSpacePos = new Point2D { X = target.X, Y = target.Y },
                QueueCommand = false
            }
        }
    };

    private SC2APIProtocol.Action CreateTumor(ulong tag, MapPoint target) => new()
    {
        ActionRaw = new ActionRaw
        {
            UnitCommand = new ActionRawUnitCommand
            {
                AbilityId = checked((int)_tumorAbilityId),
                UnitTags = { tag },
                TargetWorldSpacePos = new Point2D { X = target.X, Y = target.Y },
                QueueCommand = false
            }
        }
    };

    private void ResetCycle(string state)
    {
        _phase = Phase.WaitingForQueen;
        _pendingAction = PendingAction.None;
        _queryPending = false;
        _queryInFlight = false;
        _frontierMoveAccepted = false;
        _queenTag = 0;
        _target = null;
        _staging = null;
        _queenEnergyBeforeCast = 0;
        _candidates.Clear();
        State = state;
    }

    private static float DistanceSquared(float x1, float y1, float x2, float y2)
    {
        var dx = x1 - x2;
        var dy = y1 - y2;
        return dx * dx + dy * dy;
    }
}
