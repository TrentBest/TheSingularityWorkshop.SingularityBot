using SC2APIProtocol;
using SingularityBot.Observation;
using SingularityBot.Spatial;
using TheSingularityWorkshop.FSM_API;

namespace SingularityBot.Behavior;

/// <summary>
/// First playable Zergling opening slice. It asks SC2 to validate Spawning Pool
/// placement, builds with a live Drone, waits for observed structure completion,
/// then trains Zerglings from Larva. One command is emitted per frame; uncertain
/// submissions remain latched rather than being blindly retried.
/// </summary>
public sealed class ZerglingOpeningRuntime : IDisposable
{
    private const string FsmName = "SingularityBot.ZerglingOpening";
    private const string NeedPlacement = "NeedPlacement";
    private const string PlacementReady = "PlacementReady";
    private const string BuildSubmitted = "BuildSubmitted";
    private const string AwaitingPool = "AwaitingPool";
    private const string Producing = "Producing";
    private const string Complete = "Complete";
    private static readonly object DefinitionSync = new();
    private static bool _definitionRegistered;
    private sealed class OpeningFsmContext : IStateContext
    {
        public string Name { get; set; } = "ZerglingOpening";
        public bool IsValid { get; set; } = true;
        public bool PlacementApproved { get; set; }
        public bool WorkerInvalidated { get; set; }
        public bool BuildCommandSubmitted { get; set; }
        public bool BuildAccepted { get; set; }
        public bool BuildRejected { get; set; }
        public bool PoolCompletedObserved { get; set; }
        public bool ProductionTargetReached { get; set; }
    }
    private readonly Sc2UnitFacts _drone;
    private readonly Sc2UnitFacts _pool;
    private readonly Sc2AbilityFacts _poolBuildAbility;
    private readonly Sc2RaceProductionProfile _profile;
    private readonly Sc2UnitFacts _zergling;
    private readonly Sc2UnitFacts _larva;
    private readonly IReadOnlySet<uint> _interruptibleGatherAbilityIds;
    private readonly int _desiredZerglings;
    private readonly HashSet<ulong> _reservedWorkers = new();
    private readonly HashSet<ulong> _pendingLarvaTags = new();
    private int _pendingEggBaseline;
    private readonly List<Point2D> _candidatePoints = new();
    private readonly OpeningFsmContext _fsmContext;
    private readonly BotFsmHandle _fsmHandle;
    private ulong _builderTag;
    private ulong _submittedBuilderTag;
    private ulong _consumedBuilderTag;
    private ulong _replacementLarvaTag;
    private bool _replacementResultPending;
    private bool _replacementAwaitingEgg;
    private bool _replacementEggObserved;
    private Point2D _selectedPlacement;
    private bool _queryPending;
    private bool _buildResultPending;
    private bool _productionResultPending;
    private bool _placementQueryInFlight;
    private int _placementAttempts;
    private bool _failureLogged;

    public ZerglingOpeningRuntime(
        Sc2UnitFacts drone,
        Sc2UnitFacts spawningPool,
        Sc2AbilityFacts poolBuildAbility,
        Sc2RaceProductionProfile profile,
        Sc2UnitFacts zergling,
        Sc2UnitFacts larva,
        IReadOnlySet<uint> interruptibleGatherAbilityIds,
        int desiredZerglings = 2)
    {
        _drone = drone ?? throw new ArgumentNullException(nameof(drone));
        _pool = spawningPool ?? throw new ArgumentNullException(nameof(spawningPool));
        _poolBuildAbility = poolBuildAbility ?? throw new ArgumentNullException(nameof(poolBuildAbility));
        _profile = profile ?? throw new ArgumentNullException(nameof(profile));
        _zergling = zergling ?? throw new ArgumentNullException(nameof(zergling));
        _larva = larva ?? throw new ArgumentNullException(nameof(larva));
        _interruptibleGatherAbilityIds = interruptibleGatherAbilityIds ?? throw new ArgumentNullException(nameof(interruptibleGatherAbilityIds));
        if (desiredZerglings < 2 || desiredZerglings % 2 != 0)
            throw new ArgumentOutOfRangeException(nameof(desiredZerglings), "Zergling targets must be positive pairs.");
        _desiredZerglings = desiredZerglings;
        RegisterDefinition();
        _fsmContext = new OpeningFsmContext();
        _fsmHandle = BotFsmApi.Create.CreateInstance(FsmName, _fsmContext, UnitBehaviorCatalog.ProductionProcessingGroup);
        if (_drone.AbilityId == 0 || _pool.AbilityId == 0 || _poolBuildAbility.AbilityId != _pool.AbilityId ||
            !_poolBuildAbility.IsBuilding || _zergling.AbilityId == 0 ||
            !_profile.TargetUnit.Equals(_zergling.Name, StringComparison.OrdinalIgnoreCase) ||
            !_profile.ProducerUnit.Equals(_larva.Name, StringComparison.OrdinalIgnoreCase) ||
            _profile.UnitsPerOrder != 2)
            throw new ArgumentException("Resolved Zerg production game data is inconsistent.");
    }

    public bool IsReady => State is Producing or Complete;
    public bool IsComplete => State == Complete;
    public string State => _fsmHandle.CurrentState;
    public int PlacementAttempts => _placementAttempts;
    public bool CanProduceWorkersWhilePoolConstructs =>
        State == AwaitingPool &&
        _consumedBuilderTag != 0 && _replacementEggObserved &&
        !_replacementResultPending && !_replacementAwaitingEgg && !_buildResultPending;


    public IReadOnlyList<SC2APIProtocol.Action> OnFrame(NormalizedObservation observation)
    {
        ArgumentNullException.ThrowIfNull(observation);
        var poolObserved = observation.Units.Any(unit =>
            unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
            !observation.DeadUnitTags.Contains(unit.Tag) &&
            unit.UnitKind.Equals(_pool.Name, StringComparison.OrdinalIgnoreCase) &&
            unit.BuildProgress >= 1f);
        if (poolObserved && State is not Producing and not Complete)
        {
            _fsmContext.PoolCompletedObserved = true;
            _buildResultPending = false; // completed structure observation supersedes a missing callback
            _builderTag = 0;
            _reservedWorkers.Clear();
            Console.WriteLine("[ZergOpening] Completed Spawning Pool observed; enabling Larva production.");
        }

        // A Zerg Drone is consumed by construction. SC2 can report the worker tag
        // as dead, or preserve that tag on the newly morphed structure. Neither
        // command acceptance nor temporary visibility loss is sufficient evidence.
        var builderMorphObserved = _submittedBuilderTag != 0 && observation.Units.Any(unit =>
            unit.Tag == _submittedBuilderTag && unit.Alliance == UnitAlliance.Self &&
            unit.IsLiveVisible && unit.UnitKind.Equals(_pool.Name, StringComparison.OrdinalIgnoreCase));
        if (_submittedBuilderTag != 0 && _consumedBuilderTag == 0 &&
            (observation.DeadUnitTags.Contains(_submittedBuilderTag) || builderMorphObserved))
        {
            _consumedBuilderTag = _submittedBuilderTag;
            _reservedWorkers.Remove(_submittedBuilderTag);
            Console.WriteLine($"[ZergOpening] SC2 confirmed construction Drone {_consumedBuilderTag} consumed.");
        }

        if (_consumedBuilderTag != 0 && !_replacementEggObserved)
        {
            var replacementEggObserved = observation.Units.Any(unit =>
                unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                !observation.DeadUnitTags.Contains(unit.Tag) &&
                unit.UnitKind.Equals("Egg", StringComparison.OrdinalIgnoreCase) &&
                unit.Orders.Any(order => order.AbilityId == _drone.AbilityId));
            if (replacementEggObserved)
            {
                _replacementEggObserved = true;
                _replacementResultPending = false;
                _replacementAwaitingEgg = false;
                _replacementLarvaTag = 0;
                Console.WriteLine("[ZergOpening] Replacement Drone Egg observed; replacement accounted exactly once.");
            }
            else if (_buildResultPending)
            {
                // The consumed tag can arrive before the build action callback.
                // Let the callback or completed-structure observation settle first.
                return Array.Empty<SC2APIProtocol.Action>();
            }
            else if (_replacementResultPending || _replacementAwaitingEgg)
            {
                return Array.Empty<SC2APIProtocol.Action>();
            }
            else
            {
                var replacementProfile = new Sc2RaceProductionProfile(
                    "zerg.drone.replacement.v1", SC2APIProtocol.Race.Zerg,
                    "Drone", "Larva", Array.Empty<string>(), false,
                    "One replacement Drone for the explicitly observed consumed construction Drone.");
                var replacement = Sc2RaceProductionActionTranslator.Translate(
                    replacementProfile, _drone, _larva, observation, 1);
                if (replacement.IsBlocked)
                    return Array.Empty<SC2APIProtocol.Action>();
                _replacementLarvaTag = replacement.ProducerTags[0];
                _replacementResultPending = true;
                Console.WriteLine($"[ZergOpening] Submitting one replacement Drone order from Larva {_replacementLarvaTag}.");
                return new[] { replacement.Actions[0] };
            }
        }


        if (State is NeedPlacement or PlacementReady)
        {
            if (State == NeedPlacement)
                PreparePlacementCandidates(observation);
            if (State == PlacementReady)
            {
                if (observation.Minerals < _pool.MineralCost || observation.Vespene < _pool.VespeneCost)
                    return Array.Empty<SC2APIProtocol.Action>();
                var worker = observation.Units.FirstOrDefault(unit =>
                    unit.Tag == _builderTag && unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                    !observation.DeadUnitTags.Contains(unit.Tag) &&
                    unit.UnitKind.Equals(_drone.Name, StringComparison.OrdinalIgnoreCase) &&
                    !unit.HasCargo && HasOnlyInterruptibleGatherOrders(unit) && !_reservedWorkers.Contains(unit.Tag));
                if (worker is null)
                {
                    // The Drone may have picked up resources while placement was being
                    // queried. Never dispatch it with cargo; discard the stale site/worker
                    // pairing and choose a fresh eligible Drone on the next observation.
                    _builderTag = 0;
                    _selectedPlacement = null;
                    _fsmContext.WorkerInvalidated = true;
                    return Array.Empty<SC2APIProtocol.Action>();
                }
                var translated = Sc2RaceBuildingActionTranslator.Translate(
                    _pool, _drone, _poolBuildAbility, observation, worker.Tag,
                    _selectedPlacement.X, _selectedPlacement.Y, _reservedWorkers, _interruptibleGatherAbilityIds);
                if (translated.IsBlocked)
                {
                    LogOnce("Spawning Pool build blocked: " + translated.BlockReason);
                    return Array.Empty<SC2APIProtocol.Action>();
                }
                _builderTag = translated.WorkerTag;
                _submittedBuilderTag = _builderTag;
                _reservedWorkers.Add(_builderTag);
                _buildResultPending = true;
                _fsmContext.BuildCommandSubmitted = true;
                Console.WriteLine($"[ZergOpening] Submitting Spawning Pool with Drone {_builderTag} at ({_selectedPlacement.X:F1},{_selectedPlacement.Y:F1}).");
                return translated.Actions;
            }
        }

        if (State == BuildSubmitted || State == AwaitingPool)
            return Array.Empty<SC2APIProtocol.Action>();

        if (State == Producing)
        {
            var progress = Sc2RaceProductionProgressReconciler.Reconcile(_profile, _zergling, observation);
            if (_pendingLarvaTags.Count > 0 && progress.InProgressOrders > _pendingEggBaseline)
            {
                _pendingLarvaTags.Clear();
                _productionResultPending = false;
            }
            foreach (var deadTag in observation.DeadUnitTags)
                _pendingLarvaTags.Remove(deadTag);
            if (_pendingLarvaTags.Count == 0 && observation.DeadUnitTags.Count > 0)
                _productionResultPending = false;
            // Do not issue another Larva order until the prior order is resolved
            // by its action result and/or observed Egg/death evidence.
            if (_pendingLarvaTags.Count > 0 || _productionResultPending)
                return Array.Empty<SC2APIProtocol.Action>();
            var remaining = _desiredZerglings - progress.AccountedUnits;
            if (remaining <= 0)
            {
                _fsmContext.ProductionTargetReached = true;
                Console.WriteLine($"[ZergOpening] Target reached: completed={progress.CompletedUnits}, inProgress={progress.InProgressUnits}.");
                return Array.Empty<SC2APIProtocol.Action>();
            }
            var translated = Sc2RaceProductionActionTranslator.Translate(
                _profile, _zergling, _larva, observation, remaining, _pendingLarvaTags);
            if (translated.IsBlocked)
                return Array.Empty<SC2APIProtocol.Action>();
            _productionResultPending = true;
            var producerTag = translated.ProducerTags[0];
            _pendingLarvaTags.Add(producerTag);
            _pendingEggBaseline = progress.InProgressOrders;
            Console.WriteLine($"[ZergOpening] Submitting one Larva order from producer {producerTag}; expected output={_profile.UnitsPerOrder}.");
            return new[] { translated.Actions[0] };
        }

        return Array.Empty<SC2APIProtocol.Action>();
    }

    private static void RegisterDefinition()
    {
        lock (DefinitionSync)
        {
            if (_definitionRegistered) return;
            BotFsmApi.Create.CreateProcessingGroup(UnitBehaviorCatalog.ProductionProcessingGroup);
            BotFsmApi.Create.CreateFiniteStateMachine(FsmName, processRate: -1, processingGroup: UnitBehaviorCatalog.ProductionProcessingGroup)
                .State(NeedPlacement, onExit: context => ((OpeningFsmContext)context).PlacementApproved = false)
                .State(PlacementReady, onExit: context =>
                {
                    var facts = (OpeningFsmContext)context;
                    facts.WorkerInvalidated = false;
                    facts.BuildCommandSubmitted = false;
                })
                .State(BuildSubmitted, onExit: context =>
                {
                    var facts = (OpeningFsmContext)context;
                    facts.BuildAccepted = false;
                    facts.BuildRejected = false;
                })
                .State(AwaitingPool)
                .State(Producing, onEnter: context => ((OpeningFsmContext)context).PoolCompletedObserved = false,
                    onExit: context => ((OpeningFsmContext)context).ProductionTargetReached = false)
                .State(Complete)
                .WithInitialState(NeedPlacement)
                .Transition(NeedPlacement, PlacementReady, context => ((OpeningFsmContext)context).PlacementApproved)
                .Transition(PlacementReady, NeedPlacement, context => ((OpeningFsmContext)context).WorkerInvalidated)
                .Transition(PlacementReady, BuildSubmitted, context => ((OpeningFsmContext)context).BuildCommandSubmitted)
                .Transition(BuildSubmitted, Producing, context => ((OpeningFsmContext)context).PoolCompletedObserved)
                .Transition(BuildSubmitted, AwaitingPool, context => ((OpeningFsmContext)context).BuildAccepted)
                .Transition(BuildSubmitted, NeedPlacement, context => ((OpeningFsmContext)context).BuildRejected)
                .Transition(AwaitingPool, Producing, context => ((OpeningFsmContext)context).PoolCompletedObserved)
                .Transition(Producing, Complete, context => ((OpeningFsmContext)context).ProductionTargetReached)
                .BuildDefinition();
            _definitionRegistered = true;
        }
    }

    public void Dispose()
    {
        _fsmContext.IsValid = false;
        BotFsmApi.Interaction.DestroyInstance(_fsmHandle);
    }

    private void PreparePlacementCandidates(NormalizedObservation observation)    {
        if (_queryPending || _placementQueryInFlight || _selectedPlacement is not null || _placementAttempts >= 3)
            return;
        var townHalls = observation.Units.Where(unit =>
            unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
            !observation.DeadUnitTags.Contains(unit.Tag) &&
            (unit.UnitKind is "Hatchery" or "Lair" or "Hive") && unit.HasPosition).ToArray();
        var eligibleDrones = observation.Units.Where(unit =>
            unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
            !observation.DeadUnitTags.Contains(unit.Tag) &&
            unit.UnitKind.Equals(_drone.Name, StringComparison.OrdinalIgnoreCase) &&
            unit.HasPosition && !unit.HasCargo &&
            HasOnlyInterruptibleGatherOrders(unit) && !_reservedWorkers.Contains(unit.Tag)).ToArray();
        if (townHalls.Length == 0 || eligibleDrones.Length == 0)
            return;

        // Select the globally closest eligible Drone-to-town-hall pair. This is
        // independent of observation ordering and includes Hatchery, Lair, and Hive.
        var nearestPair = (from candidateDrone in eligibleDrones
                           from townHall in townHalls
                           let dx = candidateDrone.PositionX - townHall.PositionX
                           let dy = candidateDrone.PositionY - townHall.PositionY
                           orderby (dx * dx) + (dy * dy), candidateDrone.Tag, townHall.Tag
                           select (Drone: candidateDrone, TownHall: townHall)).First();
        var drone = nearestPair.Drone;
        var hatchery = nearestPair.TownHall;
        _builderTag = drone.Tag;
        _candidatePoints.Clear();
        // Candidate generation is intentionally broad; SC2 placement queries,
        // not geometry heuristics, are authoritative for legal sites.
        for (var ring = 0; ring < 3; ring++)
        {
            var radius = 5.5f + ring * 1.5f;
            for (var i = 0; i < 16; i++)
            {
                var angle = (float)(Math.PI * 2 * i / 16.0);
                _candidatePoints.Add(new Point2D
                {
                    X = hatchery.PositionX + MathF.Cos(angle) * radius,
                    Y = hatchery.PositionY + MathF.Sin(angle) * radius
                });
            }
        }

        // Prefer a Pool site at the mineral-line edge beside its nearest geyser.
        // The point is deliberately biased into the corridor between that geyser
        // and the Hatchery: a legal 3x3 Pool there can act as a first defensive
        // obstruction instead of being dropped at an arbitrary radial location.
        // SC2's placement query remains authoritative for footprint legality.
        var mineralFields = observation.Units.Where(unit =>
            unit.Alliance == UnitAlliance.Neutral && unit.IsLiveVisible && unit.HasPosition &&
            !observation.DeadUnitTags.Contains(unit.Tag) &&
            unit.UnitKind.Contains("MineralField", StringComparison.OrdinalIgnoreCase)).ToArray();
        var geysers = observation.Units.Where(unit =>
            unit.Alliance == UnitAlliance.Neutral && unit.IsLiveVisible && unit.HasPosition &&
            !observation.DeadUnitTags.Contains(unit.Tag) &&
            unit.UnitKind.Contains("Geyser", StringComparison.OrdinalIgnoreCase) &&
            unit.VespeneContents > 0).ToArray();

        if (mineralFields.Length > 0 && geysers.Length > 0)
        {
            var mainMineralLine = mineralFields
                .OrderBy(unit => DistanceSquared(
                    unit.PositionX, unit.PositionY,
                    hatchery.PositionX, hatchery.PositionY))
                .ThenBy(unit => unit.Tag)
                .Take(8)
                .ToArray();
            var mineralLineCenter = new MapPoint(
                mainMineralLine.Average(unit => unit.PositionX),
                mainMineralLine.Average(unit => unit.PositionY));
            var selectedGeyser = geysers
                .OrderBy(unit => DistanceSquared(
                    unit.PositionX, unit.PositionY,
                    mineralLineCenter.X, mineralLineCenter.Y))
                .ThenBy(unit => unit.Tag)
                .First();
            var geyserPoint = new MapPoint(selectedGeyser.PositionX, selectedGeyser.PositionY);
            var hatcheryPoint = new MapPoint(hatchery.PositionX, hatchery.PositionY);
            var towardHatchery = hatcheryPoint - geyserPoint;
            if (towardHatchery.LengthSquared > 0.0001f)
            {
                var preferredSite = geyserPoint + towardHatchery.Normalize() * 1.5f;
                var ordered = _candidatePoints
                    .OrderBy(point => DistanceSquared(
                        point.X, point.Y, preferredSite.X, preferredSite.Y))
                    .ThenBy(point => DistanceSquared(
                        point.X, point.Y, geyserPoint.X, geyserPoint.Y))
                    .ThenBy(point => point.X)
                    .ThenBy(point => point.Y)
                    .ToArray();
                _candidatePoints.Clear();
                _candidatePoints.AddRange(ordered);
                Console.WriteLine($"[ZergOpening] Pool placement preference: mineral-line geyser {selectedGeyser.Tag}; preferred edge site=({preferredSite.X:F1},{preferredSite.Y:F1}).");
            }
        }
        else
        {
            Console.WriteLine("[ZergOpening] Pool placement fallback: no visible mineral-line geyser evidence; using map-relative radial candidates.");
        }

        _queryPending = true;
    }

    private static float DistanceSquared(float x1, float y1, float x2, float y2)
    {
        var dx = x1 - x2;
        var dy = y1 - y2;
        return dx * dx + dy * dy;
    }

    private bool HasOnlyInterruptibleGatherOrders(UnitObservationFacts unit) =>
        !unit.HasOrders || (unit.Orders.Count > 0 && unit.Orders.All(order =>
            _interruptibleGatherAbilityIds.Contains(order.AbilityId)));

    public RequestQuery TakeQueryRequest()
    {
        if (!_queryPending || _builderTag == 0 || _candidatePoints.Count == 0)
            return null;
        _queryPending = false;
        _placementQueryInFlight = true;
        _placementAttempts++;
        var query = new RequestQuery { IgnoreResourceRequirements = true };
        foreach (var point in _candidatePoints)
            query.Placements.Add(new RequestQueryBuildingPlacement
            {
                AbilityId = checked((int)_poolBuildAbility.AbilityId),
                TargetPos = point,
                PlacingUnitTag = _builderTag
            });
        return query;
    }

    public void OnQueryResult(ResponseQuery response)
    {
        _placementQueryInFlight = false;
        if (State != NeedPlacement || _builderTag == 0)
            return;
        var count = Math.Min(response?.Placements.Count ?? 0, _candidatePoints.Count);
        for (var i = 0; i < count; i++)
        {
            if (response.Placements[i].Result != ActionResult.Success)
                continue;
            _selectedPlacement = _candidatePoints[i];
            _fsmContext.PlacementApproved = true;
            Console.WriteLine($"[ZergOpening] SC2 approved Spawning Pool placement ({_selectedPlacement.X:F1},{_selectedPlacement.Y:F1}).");
            return;
        }
        _builderTag = 0;
        _fsmContext.BuildRejected = true;
        if (_placementAttempts < 3)
            _queryPending = false; // a fresh observation selects a fresh Drone/site set
        else
            LogOnce("SC2 rejected all Spawning Pool placement candidates after three queries; remaining fail-closed.");
    }

    public void OnActionResult(ResponseAction response)
    {
        if (_buildResultPending)
        {
            if (response is null || response.Result.Count == 0)
                return; // retain the latch; an absent result is not a rejection
            _buildResultPending = false;
            var result = response.Result[0];
            if (result == ActionResult.Success)
            {
                _fsmContext.BuildAccepted = true;
                Console.WriteLine("[ZergOpening] Spawning Pool build accepted; waiting for authoritative structure observation.");
            }
            else
            {
                _reservedWorkers.Clear();
                _builderTag = 0;
                _selectedPlacement = null;
                _state = OpeningState.NeedPlacement;
                Console.WriteLine($"[ZergOpening] Spawning Pool action rejected/unknown ({result.ToString()}); placement will be reconsidered.");
            }
            return;
        }
        if (_replacementResultPending)
        {
            if (response is null || response.Result.Count == 0)
                return; // keep the one-Larva reservation until authoritative evidence arrives
            _replacementResultPending = false;
            var result = response.Result[0];
            if (result == ActionResult.Success)
            {
                _replacementAwaitingEgg = true;
                Console.WriteLine("[ZergOpening] Replacement Drone order accepted; waiting for its Egg observation.");
            }
            else
            {
                _replacementLarvaTag = 0;
                Console.WriteLine($"[ZergOpening] Replacement Drone order rejected: {result}; will reconsider after a fresh observation.");
            }
            return;
        }
        if (_productionResultPending)
        {
            if (response is null || response.Result.Count == 0)
                return; // keep the producer reservation and stop issuing further orders
            _productionResultPending = false;
            var result = response.Result[0];
            if (result != ActionResult.Success)
            {
                _pendingLarvaTags.Clear();
                Console.WriteLine($"[ZergOpening] Larva production action rejected: {result}; will retry only after a fresh observation.");
            }
        }
    }

    private void LogOnce(string message)
    {
        if (_failureLogged) return;
        _failureLogged = true;
        Console.WriteLine("[ZergOpening] FAIL-CLOSED: " + message);
    }
}
