using SC2APIProtocol;
using SingularityBot.Observation;
using SingularityBot.Spatial;

namespace SingularityBot.Behavior;

/// <summary>
/// Builds the first Zerg expansion Hatchery from a mineral-line-derived site.
/// The Drone is reserved through placement and build submission; completion is
/// accepted only after a new Hatchery is observed at the selected site.
/// </summary>
public sealed class ZergHatcheryExpansionController
{
    private const uint ExpansionMineralBuffer = 50;
    private const uint UnknownMoveResolutionTimeoutGameLoops = 224;
    private const uint UnknownMoveRetryDelayGameLoops = 32;

    private readonly Sc2UnitFacts _drone;
    private readonly Sc2UnitFacts _hatchery;
    private readonly Sc2AbilityFacts _buildAbility;
    private readonly uint _moveAbilityId;
    private readonly IReadOnlySet<uint> _interruptibleGatherAbilityIds;
    private readonly HashSet<ulong> _reservedWorkerTags = new();
    private readonly HashSet<ulong> _preexistingHatcheryTags = new();
    private IReadOnlyList<MapPoint> _candidates = Array.Empty<MapPoint>();
    private ulong _builderTag;
    private MapPoint? _site;
    private bool _baselineCaptured;
    private bool _queryPending;
    private bool _queryInFlight;
    private bool _buildActionPending;
    private bool _buildAccepted;
    private bool _moveActionPending;
    private bool _moveAccepted;
    private uint _lastNoSiteLogLoop;
    private uint _lastObservedGameLoop;
    private uint _retryAfterGameLoop;
    private uint _moveSubmittedGameLoop;

    public ZergHatcheryExpansionController(
        Sc2UnitFacts drone,
        Sc2UnitFacts hatchery,
        Sc2AbilityFacts buildAbility,
        uint moveAbilityId,
        IReadOnlySet<uint> interruptibleGatherAbilityIds)
    {
        _drone = drone ?? throw new ArgumentNullException(nameof(drone));
        _hatchery = hatchery ?? throw new ArgumentNullException(nameof(hatchery));
        _buildAbility = buildAbility ?? throw new ArgumentNullException(nameof(buildAbility));
        _moveAbilityId = moveAbilityId;
        _interruptibleGatherAbilityIds = interruptibleGatherAbilityIds
            ?? throw new ArgumentNullException(nameof(interruptibleGatherAbilityIds));
        if (!_drone.Name.Equals("Drone", StringComparison.OrdinalIgnoreCase) ||
            !_hatchery.Name.Equals("Hatchery", StringComparison.OrdinalIgnoreCase) ||
            _hatchery.AbilityId == 0 || _buildAbility.AbilityId != _hatchery.AbilityId ||
            !_buildAbility.IsBuilding || _hatchery.MineralCost == 0 || _moveAbilityId == 0)
            throw new ArgumentException("Authoritative Drone, Hatchery and Hatchery build ability data are inconsistent.");
    }

    public bool IsStarted { get; private set; }
    public bool IsComplete { get; private set; }
    public string State { get; private set; } = "WaitingForExpansionSite";
    public ulong? BuilderTag => _builderTag == 0 ? null : _builderTag;
    public bool HasReservedBuilder => !IsStarted && !_buildAccepted && _builderTag != 0;
    public ulong? MainHatcheryTag => _preexistingHatcheryTags.Count == 0
        ? null
        : _preexistingHatcheryTags.OrderBy(tag => tag).First();
    public ulong? ExpansionHatcheryTag { get; private set; }
    public MapPoint? ExpansionSite => _site;
    public bool HasPendingPlacementQuery => _queryPending || _queryInFlight;
    public bool HasPlacementQueryRequest => _queryPending;
    public bool HasPendingBuildAction => _buildActionPending;

    public IReadOnlyList<SC2APIProtocol.Action> Advance(
        NormalizedObservation observation,
        SpatialMap spatialMap,
        IReadOnlySet<ulong>? excludedDroneTags = null)
    {
        ArgumentNullException.ThrowIfNull(observation);
        _lastObservedGameLoop = observation.GameLoop;
        if (!_baselineCaptured)
        {
            foreach (var unit in observation.Units.Where(unit =>
                unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                unit.UnitKind.Equals("Hatchery", StringComparison.OrdinalIgnoreCase)))
                _preexistingHatcheryTags.Add(unit.Tag);
            _baselineCaptured = true;
        }

        ObserveExpansion(observation);
        if (IsComplete || IsStarted || _buildAccepted || _buildActionPending || _queryInFlight || _queryPending)
            return Array.Empty<SC2APIProtocol.Action>();
        if (observation.GameLoop < _retryAfterGameLoop)
        {
            State = "WaitingForPlacementRetry";
            return Array.Empty<SC2APIProtocol.Action>();
        }

        if (_site is not null && _builderTag != 0)
        {
            var worker = observation.Units.FirstOrDefault(unit =>
                unit.Tag == _builderTag && unit.Alliance == UnitAlliance.Self &&
                unit.IsLiveVisible && unit.HasPosition &&
                !observation.DeadUnitTags.Contains(unit.Tag) &&
                unit.UnitKind.Equals(_drone.Name, StringComparison.OrdinalIgnoreCase));
            if (worker is null || worker.HasCargo ||
                (worker.HasOrders && (worker.Orders.Count == 0 ||
                    worker.Orders.Any(order =>
                        !_interruptibleGatherAbilityIds.Contains(order.AbilityId) &&
                        !(_moveAccepted && order.AbilityId == _moveAbilityId)))))
            {
                _reservedWorkerTags.Remove(_builderTag);
                _builderTag = 0;
                _site = null;
                _moveAccepted = false;
                State = "ReacquiringBuilder";
                return Array.Empty<SC2APIProtocol.Action>();
            }

            // Pull the reserved Drone off its mineral line as soon as the
            // placement is approved. The travel time overlaps resource banking;
            // the Hatchery command is issued only once the Drone has arrived and
            // the 350-mineral opening threshold (300 cost plus a 50-mineral buffer)
            // is available.
            if (!_moveAccepted)
            {
                if (_moveActionPending)
                {
                    // A missing action result is ambiguous. Keep the Drone
                    // reserved while waiting for either an observed move order
                    // or a bounded timeout; never infer rejection from silence.
                    var moveObserved = worker.Orders.Any(order =>
                        order.AbilityId == _moveAbilityId &&
                        order.TargetPositionX.HasValue && order.TargetPositionY.HasValue &&
                        DistanceSquared(order.TargetPositionX.Value, order.TargetPositionY.Value,
                            _site.Value.X, _site.Value.Y) <= 9f);
                    if (moveObserved)
                    {
                        _moveActionPending = false;
                        _moveAccepted = true;
                        State = "ExpansionDroneMovingToSite";
                    }
                    else if (observation.GameLoop >=
                        _moveSubmittedGameLoop + UnknownMoveResolutionTimeoutGameLoops)
                    {
                        _moveActionPending = false;
                        _retryAfterGameLoop = checked(observation.GameLoop + UnknownMoveRetryDelayGameLoops);
                        State = "ExpansionDroneMoveUnresolvedRetryDeferred";
                        Console.WriteLine($"[ZergExpansion] No move result or matching observed order for Drone {worker.Tag}; reservation retained and retry deferred until game loop {_retryAfterGameLoop}.");
                        return Array.Empty<SC2APIProtocol.Action>();
                    }
                    else
                    {
                        State = "PrepositioningExpansionDrone";
                        return Array.Empty<SC2APIProtocol.Action>();
                    }
                }
                _moveActionPending = true;
                _moveSubmittedGameLoop = observation.GameLoop;
                State = "ExpansionDroneMoveSubmitted";
                Console.WriteLine($"[ZergExpansion] Prepositioning reserved Drone {worker.Tag} at approved Hatchery site ({_site.Value.X:F1},{_site.Value.Y:F1}) while minerals bank.");
                return new[]
                {
                    new SC2APIProtocol.Action
                    {
                        ActionRaw = new ActionRaw
                        {
                            UnitCommand = new ActionRawUnitCommand
                            {
                                AbilityId = checked((int)_moveAbilityId),
                                UnitTags = { worker.Tag },
                                TargetWorldSpacePos = new Point2D { X = _site.Value.X, Y = _site.Value.Y },
                                QueueCommand = false
                            }
                        }
                    }
                };
            }

            if (DistanceSquared(worker.PositionX, worker.PositionY, _site.Value.X, _site.Value.Y) > 2.25f ||
                worker.Orders.Any(order => order.AbilityId == _moveAbilityId))
            {
                State = "PrepositioningExpansionDrone";
                return Array.Empty<SC2APIProtocol.Action>();
            }

            if (observation.Minerals < checked(_hatchery.MineralCost + ExpansionMineralBuffer) ||
                observation.Vespene < _hatchery.VespeneCost)
            {
                State = "ExpansionDroneAtSiteAwaiting350";
                return Array.Empty<SC2APIProtocol.Action>();
            }

            var translated = Sc2RaceBuildingActionTranslator.Translate(
                _hatchery, _drone, _buildAbility, observation, worker.Tag,
                _site.Value.X, _site.Value.Y, _reservedWorkerTags,
                _interruptibleGatherAbilityIds);
            if (translated.IsBlocked)
            {
                if (translated.BlockReason.Contains("worker", StringComparison.OrdinalIgnoreCase) ||
                    translated.BlockReason.Contains("cargo", StringComparison.OrdinalIgnoreCase) ||
                    translated.BlockReason.Contains("reserved", StringComparison.OrdinalIgnoreCase))
                {
                    _reservedWorkerTags.Remove(_builderTag);
                    _builderTag = 0;
                    _site = null;
                    _moveAccepted = false;
                    State = "ReacquiringBuilder";
                }
                else
                    State = "HatcheryBuildBlocked:" + translated.BlockReason;
                return Array.Empty<SC2APIProtocol.Action>();
            }

            _reservedWorkerTags.Add(worker.Tag);
            _buildActionPending = true;
            State = "HatcheryBuildSubmitted";
            Console.WriteLine($"[ZergExpansion] Submitting Hatchery with Drone {worker.Tag} at ({_site.Value.X:F1},{_site.Value.Y:F1}); minerals={observation.Minerals}.");
            return translated.Actions;
        }

        if (spatialMap is null)
        {
            State = "WaitingForMapGeometry";
            return Array.Empty<SC2APIProtocol.Action>();
        }

        _candidates = ExpansionSitePlanner.FindTownHallCandidates(observation, spatialMap);
        if (_candidates.Count == 0)
        {
            State = "WaitingForVisibleNaturalMineralLine";
            if (observation.GameLoop >= _lastNoSiteLogLoop + 224)
            {
                _lastNoSiteLogLoop = observation.GameLoop;
                Console.WriteLine("[ZergExpansion] Waiting for a visible, friendly-side mineral-line cluster before querying Hatchery placement.");
            }
            return Array.Empty<SC2APIProtocol.Action>();
        }

        var eligibleDrones = observation.Units.Where(unit =>
            unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible && unit.HasPosition &&
            !observation.DeadUnitTags.Contains(unit.Tag) &&
            unit.UnitKind.Equals(_drone.Name, StringComparison.OrdinalIgnoreCase) &&
            !unit.HasCargo &&
            (!unit.HasOrders || (unit.Orders.Count > 0 &&
                unit.Orders.All(order => _interruptibleGatherAbilityIds.Contains(order.AbilityId)))) &&
            !_reservedWorkerTags.Contains(unit.Tag) &&
            !(excludedDroneTags?.Contains(unit.Tag) ?? false)).ToArray();
        if (eligibleDrones.Length == 0)
        {
            State = "WaitingForAvailableDrone";
            return Array.Empty<SC2APIProtocol.Action>();
        }

        var firstSite = _candidates[0];
        var builder = eligibleDrones
            .OrderBy(unit => DistanceSquared(unit.PositionX, unit.PositionY, firstSite.X, firstSite.Y))
            .ThenBy(unit => unit.Tag)
            .First();
        _builderTag = builder.Tag;
        _queryPending = true;
        State = "QueryingFirstExpansionPlacement";
        Console.WriteLine($"[ZergExpansion] First natural selected at ({firstSite.X:F1},{firstSite.Y:F1}); Drone {builder.Tag} reserved for SC2 placement validation.");
        return Array.Empty<SC2APIProtocol.Action>();
    }

    public RequestQuery TakeQueryRequest()
    {
        if (!_queryPending || _builderTag == 0 || _candidates.Count == 0)
            return null;
        _queryPending = false;
        _queryInFlight = true;
        var query = new RequestQuery { IgnoreResourceRequirements = true };
        foreach (var point in _candidates)
            query.Placements.Add(new RequestQueryBuildingPlacement
            {
                AbilityId = checked((int)_buildAbility.AbilityId),
                TargetPos = new Point2D { X = point.X, Y = point.Y },
                PlacingUnitTag = _builderTag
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
            _site = _candidates[index];
            State = "HatcheryPlacementApproved";
            Console.WriteLine($"[ZergExpansion] SC2 approved Hatchery placement ({_site.Value.X:F1},{_site.Value.Y:F1}).");
            return;
        }

        var outcomes = Enumerable.Range(0, count)
            .Select(index => $"({_candidates[index].X:F1},{_candidates[index].Y:F1})={response.Placements[index].Result}");
        Console.WriteLine($"[ZergExpansion] Hatchery placement sweep rejected {count} candidates: {string.Join(", ", outcomes)}.");
        _builderTag = 0;
        _site = null;
        _retryAfterGameLoop = _lastObservedGameLoop + 32;
        State = "HatcheryPlacementRejected";
        Console.WriteLine($"[ZergExpansion] Placement retry deferred until game loop {_retryAfterGameLoop}; next sweep will reacquire a Drone.");
    }

    public void OnActionResult(ResponseAction response)
    {
        if (response?.Result is not { Count: > 0 })
            return;
        if (_moveActionPending)
        {
            _moveActionPending = false;
            if (response.Result[0] == ActionResult.Success)
            {
                _moveAccepted = true;
                State = "ExpansionDroneMovingToSite";
                return;
            }
            _reservedWorkerTags.Remove(_builderTag);
            _builderTag = 0;
            _site = null;
            _moveAccepted = false;
            State = "ExpansionDroneMoveRejected:" + response.Result[0];
            return;
        }
        if (!_buildActionPending)
            return;
        _buildActionPending = false;
        if (response.Result[0] == ActionResult.Success)
        {
            _buildAccepted = true;
            IsStarted = true;
            State = "AwaitingObservedHatchery";
            Console.WriteLine("[ZergExpansion] Hatchery build command accepted; waiting for the new structure to appear at the approved natural.");
            return;
        }

        _reservedWorkerTags.Remove(_builderTag);
        _builderTag = 0;
        _site = null;
        _moveAccepted = false;
        State = "HatcheryBuildRejected:" + response.Result[0];
        Console.WriteLine($"[ZergExpansion] Hatchery build command rejected: {response.Result[0]}.");
    }

    private void ObserveExpansion(NormalizedObservation observation)
    {
        if (_site is null)
            return;
        var hatchery = observation.Units
            .Where(unit => unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                !observation.DeadUnitTags.Contains(unit.Tag) &&
                unit.UnitKind.Equals("Hatchery", StringComparison.OrdinalIgnoreCase) &&
                !_preexistingHatcheryTags.Contains(unit.Tag))
            .Select(unit => new
            {
                Unit = unit,
                Distance = DistanceSquared(unit.PositionX, unit.PositionY, _site.Value.X, _site.Value.Y)
            })
            .Where(item => item.Distance <= 16f)
            .OrderBy(item => item.Distance)
            .FirstOrDefault();
        if (hatchery is null)
            return;

        IsStarted = true;
        ExpansionHatcheryTag = hatchery.Unit.Tag;
        _buildAccepted = false;
        _buildActionPending = false;
        _reservedWorkerTags.Clear();
        if (hatchery.Unit.BuildProgress >= 1f)
        {
            IsComplete = true;
            State = "HatcheryCompleted";
            Console.WriteLine($"[ZergExpansion] New Hatchery {hatchery.Unit.Tag} completed at ({_site.Value.X:F1},{_site.Value.Y:F1}).");
        }
        else
            State = $"HatcheryConstruction:{hatchery.Unit.BuildProgress:P0}";
    }

    private static float DistanceSquared(float x1, float y1, float x2, float y2)
    {
        var dx = x1 - x2;
        var dy = y1 - y2;
        return dx * dx + dy * dy;
    }
}
