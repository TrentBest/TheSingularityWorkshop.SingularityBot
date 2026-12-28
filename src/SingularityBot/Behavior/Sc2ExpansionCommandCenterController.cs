using SC2APIProtocol;
using SingularityBot.Observation;
using SingularityBot.Spatial;
using TheSingularityWorkshop.FSM_API;

namespace SingularityBot.Behavior;

/// <summary>
/// Starts one additional Command Center at the nearest observed friendly-side
/// mineral expansion. The selected expansion coordinate is retained for the
/// later Orbital flight/landing controller.
/// </summary>
public sealed class Sc2ExpansionCommandCenterController : IStateContext, IDisposable
{
    private const string FsmName = "SingularityBot.ExpansionCommandCenter";
    private const string SelectingBuilder = "SelectingBuilder";
    private const string AwaitingPlacementQuery = "AwaitingPlacementQuery";
    private const string PlacementReady = "PlacementReady";
    private const string MoveSubmitted = "MoveSubmitted";
    private const string MoveAccepted = "MoveAccepted";
    private const string BuildSubmitted = "BuildSubmitted";
    private const string BuildAccepted = "BuildAccepted";
    private const string BuildingObserved = "BuildingObserved";
    private const string Complete = "Complete";
    private static readonly object DefinitionSync = new();
    private static bool _definitionRegistered;
    // Correlates the host's result callback only; FSM_API owns lifecycle progression.
    private enum ActionCorrelation { None, Move, Build }
    public string Name { get; set; } = "ExpansionCommandCenter";
    public bool IsValid { get; set; } = true;
    private BotFsmHandle _fsmHandle;
    private bool _placementApproved;
    private bool _moveCommandSubmitted;
    private bool _moveAccepted;
    private bool _moveRejected;
    private bool _buildCommandSubmitted;
    private bool _buildAccepted;
    private bool _buildRejected;
    private bool _buildRetryDue;
    private bool _buildingObserved;
    private bool _buildingLost;
    private bool _targetCompletedObserved;
    private bool _builderLost;
    private ulong? _builderTag;
    private IReadOnlyList<MapPoint> _candidates = Array.Empty<MapPoint>();
    private MapPoint? _site;
    private bool _queryPending;
    // Submission latches and game-loop cooldowns are SC2 evidence, not lifecycle state.
    private bool _moveSubmitted;
    private uint _moveLoop;
    private bool _buildSubmitted;
    private uint _buildLoop;
    private ActionCorrelation _pending;
    private BuildJobContext _job;
    private readonly HashSet<ulong> _preexistingCommandCenterTags = new();
    private readonly List<MapPoint> _completedExpansionSites = new();
    private uint _lastNoSiteGameLoop;

    public ulong? BuilderTag => _builderTag;
    public MapPoint? ExpansionLocation => _site ??
        (_completedExpansionSites.Count == 0 ? null : _completedExpansionSites[^1]);
    public IReadOnlyList<MapPoint> CompletedExpansionSites => _completedExpansionSites.ToArray();
    public bool IsPlacementQueryPending => _queryPending;
    public string State => _fsmHandle.CurrentState;
    public bool IsStarted => State is BuildingObserved or Complete;
    public bool IsComplete => State == Complete;

    public Sc2ExpansionCommandCenterController()
    {
        RegisterDefinition();
        _fsmHandle = BotFsmApi.Create.CreateInstance(
            FsmName, this, UnitBehaviorCatalog.ProductionProcessingGroup);
    }

    public SC2APIProtocol.Action TryCreateAction(
        NormalizedObservation observation,
        SpatialMap map,
        Sc2GameDataCatalog gameData,
        WorkerResourceAssignmentPlanner assignments,
        IReadOnlySet<ulong> constructionCrewTags,
        BuildJobRuntime buildJobs = null,
        ulong? preferredBuilderTag = null,
        MapPoint? excludedConstructionAreaCenter = null,
        float excludedConstructionAreaRadius = 0,
        uint reservedMinerals = 0)
    {
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(gameData);
        ArgumentNullException.ThrowIfNull(assignments);
        ArgumentNullException.ThrowIfNull(constructionCrewTags);

        if (IsComplete)
            ResetForNextCycle();

        if (map is null || gameData.CommandCenterBuildAbilityId is not > 0 ||
            gameData.CommandCenterMineralCost == 0 || gameData.MoveAbilityId is not > 0)
            return null;

        var commandCenters = observation.Units.Where(unit =>
            unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
            !observation.DeadUnitTags.Contains(unit.Tag) &&
            (IsKind(unit, "CommandCenter") || IsKind(unit, "OrbitalCommand") || IsKind(unit, "PlanetaryFortress")))
            .ToArray();

        _buildingObserved = false;
        if (_site is not null)
        {
            var structure = commandCenters
                .Where(unit => unit.HasPosition && !_preexistingCommandCenterTags.Contains(unit.Tag))
                .Select(unit => new { Unit = unit, Distance = DistanceSquared(unit.PositionX, unit.PositionY, _site.Value.X, _site.Value.Y) })
                .Where(item => item.Distance <= 16f)
                .OrderBy(item => item.Distance)
                .FirstOrDefault();
            if (structure is not null)
            {
                _buildingObserved = true;
                _job?.ObserveResult(structure.Unit.Tag, structure.Unit.BuildProgress, observation.GameLoop);
                if (structure.Unit.BuildProgress >= 1f)
                {
                    if (!_targetCompletedObserved)
                    {
                        _targetCompletedObserved = true;
                        _completedExpansionSites.Add(_site.Value);
                        if (_builderTag is ulong finishedBuilder)
                            assignments.Unreserve(finishedBuilder);
                        Console.WriteLine($"[Expansion] Command Center {structure.Unit.Tag} completed at preserved expansion site ({_site.Value.X:F1},{_site.Value.Y:F1}).");
                    }
                    return null;
                }
            }
            else if (State == BuildingObserved)
            {
                _buildingLost = true;
            }
        }

        if (!_buildingObserved && _builderTag is ulong current &&
            (observation.DeadUnitTags.Contains(current) ||
             !observation.Units.Any(unit => unit.Tag == current && IsLiveScv(unit))))
        {
            assignments.Unreserve(current);
            _job?.Fail("Expansion Command Center builder was lost.", observation.GameLoop);
            _builderTag = null;
            _job = null;
            _candidates = Array.Empty<MapPoint>();
            _site = null;
            _queryPending = false;
            _moveSubmitted = false;
            _buildSubmitted = false;
            _pending = ActionCorrelation.None;
            _builderLost = true;
            _buildingLost = false;
        }

        if (_buildingObserved || (IsStarted && !_buildingLost))
            return null;

        if (_builderTag is null)
        {
            // Do not reserve a worker or request placement until the
            // Command Center cost is genuinely available after higher-priority
            // opening commitments. The expansion's own cost is not part of
            // reservedMinerals.
            if (observation.Minerals < gameData.CommandCenterMineralCost ||
                observation.Minerals - gameData.CommandCenterMineralCost < reservedMinerals)
                return null;
            _preexistingCommandCenterTags.Clear();
            foreach (var existing in commandCenters) _preexistingCommandCenterTags.Add(existing.Tag);
            if (observation.GameLoop < _lastNoSiteGameLoop + 22)
                return null;
            _candidates = ExpansionSitePlanner.FindCommandCenterCandidates(
                observation, map, excludedConstructionAreaCenter, excludedConstructionAreaRadius);
            if (_candidates.Count == 0)
            {
                _lastNoSiteGameLoop = observation.GameLoop;
                Console.WriteLine("[Expansion] No unoccupied friendly-side mineral expansion could be derived; Command Center production will retry after a short poll interval.");
                return null;
            }

            var staging = _candidates[0];
            var eligibleWorkers = observation.Units
                .Where(unit => IsLiveScv(unit) && !assignments.IsReserved(unit.Tag))
                .ToArray();
            var builder = eligibleWorkers
                .Where(unit => constructionCrewTags.Contains(unit.Tag) || unit.Tag == preferredBuilderTag)
                .OrderBy(unit => unit.Tag == preferredBuilderTag ? 0 : 1)
                .ThenBy(unit => DistanceSquared(unit.PositionX, unit.PositionY, staging.X, staging.Y))
                .ThenBy(unit => unit.Tag)
                .FirstOrDefault();

            // A missing or stale Construction-capability assignment must not
            // prevent the expansion from starting. Fall back to the nearest
            // unreserved SCV; Reserve() removes its mining assignment atomically.
            builder ??= eligibleWorkers
                .OrderBy(unit => DistanceSquared(unit.PositionX, unit.PositionY, staging.X, staging.Y))
                .ThenBy(unit => unit.Tag)
                .FirstOrDefault();
            if (builder is null)
                return null;

            _builderTag = builder.Tag;
            assignments.Reserve(builder.Tag);
            _queryPending = true;
            Console.WriteLine($"[Expansion] SCV {builder.Tag} reserved for Command Center; minerals={observation.Minerals}, candidateSites={_candidates.Count}.");
            return null;
        }

        if (_queryPending || _site is null)
            return null;

        var worker = observation.Units.FirstOrDefault(unit =>
            unit.Tag == _builderTag.Value && IsLiveScv(unit));
        if (worker is null)
            return null;
        if (_moveRejected || _buildRejected)
            return null;
        var canFundCommandCenterAndNextScv =
            observation.Minerals >= gameData.CommandCenterMineralCost +
                gameData.ScvMineralCost + reservedMinerals;
        if (!worker.HasCargo && IsGatheringMinerals(worker, observation) &&
            !canFundCommandCenterAndNextScv)
            return null;

        if (DistanceSquared(worker.PositionX, worker.PositionY, _site.Value.X, _site.Value.Y) > 2.25f)
        {
            if (_moveSubmitted && observation.GameLoop <= _moveLoop + 22)
                return null;
            _moveSubmitted = true;
            _moveLoop = observation.GameLoop;
            _pending = ActionCorrelation.Move;
            _moveCommandSubmitted = true;
            _moveAccepted = false;
            _moveRejected = false;
            return PositionCommand(worker.Tag, checked((int)gameData.MoveAbilityId.Value), _site.Value);
        }

        _buildRetryDue = _buildSubmitted && observation.GameLoop > _buildLoop + 8;
        if (observation.Minerals < gameData.CommandCenterMineralCost ||
            observation.Minerals - gameData.CommandCenterMineralCost < reservedMinerals ||
            (_buildSubmitted && !_buildRetryDue))
            return null;

        _moveCommandSubmitted = false;
        _buildSubmitted = true;
        _buildLoop = observation.GameLoop;
        _pending = ActionCorrelation.Build;
        _buildCommandSubmitted = true;
        _buildAccepted = false;
        _buildRejected = false;
        _buildRetryDue = false;
        _job ??= buildJobs?.Create("CommandCenter", observation.GameLoop, workerTag: worker.Tag);
        Console.WriteLine($"[Expansion] Starting Command Center: SCV={worker.Tag}, minerals={observation.Minerals}, site=({_site.Value.X:F1},{_site.Value.Y:F1}).");
        return PositionCommand(worker.Tag, checked((int)gameData.CommandCenterBuildAbilityId.Value), _site.Value);
    }

    private static void RegisterDefinition()
    {
        lock (DefinitionSync)
        {
            if (_definitionRegistered) return;
            BotFsmApi.Create.CreateProcessingGroup(UnitBehaviorCatalog.ProductionProcessingGroup);
            BotFsmApi.Create.CreateFiniteStateMachine(
                    FsmName, processRate: -1,
                    processingGroup: UnitBehaviorCatalog.ProductionProcessingGroup)
                .State(SelectingBuilder, onEnter: context =>
                {
                    var controller = (Sc2ExpansionCommandCenterController)context;
                    controller._builderLost = false;
                    controller._placementApproved = false;
                    controller._moveCommandSubmitted = false;
                    controller._moveAccepted = false;
                    controller._moveRejected = false;
                    controller._buildCommandSubmitted = false;
                    controller._buildAccepted = false;
                    controller._buildRejected = false;
                    controller._buildRetryDue = false;
                    controller._buildingObserved = false;
                    controller._buildingLost = false;
                    controller._targetCompletedObserved = false;
                })
                .State(AwaitingPlacementQuery)
                .State(PlacementReady, onEnter: context =>
                {
                    var controller = (Sc2ExpansionCommandCenterController)context;
                    controller._moveCommandSubmitted = false;
                    controller._moveRejected = false;
                    controller._buildCommandSubmitted = false;
                    controller._buildRejected = false;
                    controller._buildRetryDue = false;
                })
                .State(MoveSubmitted, onEnter: context =>
                {
                    ((Sc2ExpansionCommandCenterController)context)._moveCommandSubmitted = false;
                })
                .State(MoveAccepted)
                .State(BuildSubmitted, onEnter: context =>
                {
                    ((Sc2ExpansionCommandCenterController)context)._buildCommandSubmitted = false;
                })
                .State(BuildAccepted, onEnter: context =>
                {
                    ((Sc2ExpansionCommandCenterController)context)._buildingLost = false;
                })
                .State(BuildingObserved)
                .State(Complete)
                .WithInitialState(SelectingBuilder)
                .Transition(SelectingBuilder, Complete,
                    x => ((Sc2ExpansionCommandCenterController)x)._targetCompletedObserved)
                .Transition(SelectingBuilder, AwaitingPlacementQuery,
                    x => ((Sc2ExpansionCommandCenterController)x)._builderTag is not null &&
                         ((Sc2ExpansionCommandCenterController)x)._queryPending)
                .Transition(AwaitingPlacementQuery, SelectingBuilder,
                    x => ((Sc2ExpansionCommandCenterController)x)._builderLost)
                .Transition(AwaitingPlacementQuery, Complete,
                    x => ((Sc2ExpansionCommandCenterController)x)._targetCompletedObserved)
                .Transition(AwaitingPlacementQuery, BuildingObserved,
                    x => ((Sc2ExpansionCommandCenterController)x)._buildingObserved)
                .Transition(AwaitingPlacementQuery, MoveSubmitted,
                    x => ((Sc2ExpansionCommandCenterController)x)._moveCommandSubmitted)
                .Transition(AwaitingPlacementQuery, BuildSubmitted,
                    x => ((Sc2ExpansionCommandCenterController)x)._buildCommandSubmitted)
                .Transition(AwaitingPlacementQuery, PlacementReady,
                    x => ((Sc2ExpansionCommandCenterController)x)._placementApproved)
                .Transition(PlacementReady, SelectingBuilder,
                    x => ((Sc2ExpansionCommandCenterController)x)._builderLost)
                .Transition(PlacementReady, Complete,
                    x => ((Sc2ExpansionCommandCenterController)x)._targetCompletedObserved)
                .Transition(PlacementReady, BuildingObserved,
                    x => ((Sc2ExpansionCommandCenterController)x)._buildingObserved)
                .Transition(PlacementReady, MoveSubmitted,
                    x => ((Sc2ExpansionCommandCenterController)x)._moveCommandSubmitted)
                .Transition(PlacementReady, BuildSubmitted,
                    x => ((Sc2ExpansionCommandCenterController)x)._buildCommandSubmitted)
                .Transition(MoveSubmitted, SelectingBuilder,
                    x => ((Sc2ExpansionCommandCenterController)x)._builderLost)
                .Transition(MoveSubmitted, Complete,
                    x => ((Sc2ExpansionCommandCenterController)x)._targetCompletedObserved)
                .Transition(MoveSubmitted, BuildingObserved,
                    x => ((Sc2ExpansionCommandCenterController)x)._buildingObserved)
                .Transition(MoveSubmitted, PlacementReady,
                    x => ((Sc2ExpansionCommandCenterController)x)._moveRejected)
                .Transition(MoveSubmitted, MoveAccepted,
                    x => ((Sc2ExpansionCommandCenterController)x)._moveAccepted)
                .Transition(MoveSubmitted, BuildSubmitted,
                    x => ((Sc2ExpansionCommandCenterController)x)._buildCommandSubmitted)
                .Transition(MoveAccepted, SelectingBuilder,
                    x => ((Sc2ExpansionCommandCenterController)x)._builderLost)
                .Transition(MoveAccepted, Complete,
                    x => ((Sc2ExpansionCommandCenterController)x)._targetCompletedObserved)
                .Transition(MoveAccepted, BuildingObserved,
                    x => ((Sc2ExpansionCommandCenterController)x)._buildingObserved)
                .Transition(MoveAccepted, MoveSubmitted,
                    x => ((Sc2ExpansionCommandCenterController)x)._moveCommandSubmitted)
                .Transition(MoveAccepted, PlacementReady,
                    x => ((Sc2ExpansionCommandCenterController)x)._moveRejected ||
                         ((Sc2ExpansionCommandCenterController)x)._buildRejected)
                .Transition(MoveAccepted, BuildSubmitted,
                    x => ((Sc2ExpansionCommandCenterController)x)._buildCommandSubmitted)
                .Transition(BuildSubmitted, SelectingBuilder,
                    x => ((Sc2ExpansionCommandCenterController)x)._builderLost)
                .Transition(BuildSubmitted, Complete,
                    x => ((Sc2ExpansionCommandCenterController)x)._targetCompletedObserved)
                .Transition(BuildSubmitted, BuildingObserved,
                    x => ((Sc2ExpansionCommandCenterController)x)._buildingObserved)
                .Transition(BuildSubmitted, BuildAccepted,
                    x => ((Sc2ExpansionCommandCenterController)x)._buildAccepted)
                .Transition(BuildSubmitted, PlacementReady,
                    x => ((Sc2ExpansionCommandCenterController)x)._buildRejected ||
                         ((Sc2ExpansionCommandCenterController)x)._buildRetryDue)
                .Transition(BuildAccepted, SelectingBuilder,
                    x => ((Sc2ExpansionCommandCenterController)x)._builderLost)
                .Transition(BuildAccepted, Complete,
                    x => ((Sc2ExpansionCommandCenterController)x)._targetCompletedObserved)
                .Transition(BuildAccepted, BuildingObserved,
                    x => ((Sc2ExpansionCommandCenterController)x)._buildingObserved)
                .Transition(BuildAccepted, MoveSubmitted,
                    x => ((Sc2ExpansionCommandCenterController)x)._moveCommandSubmitted)
                .Transition(BuildAccepted, BuildSubmitted,
                    x => ((Sc2ExpansionCommandCenterController)x)._buildCommandSubmitted)
                .Transition(BuildAccepted, PlacementReady,
                    x => ((Sc2ExpansionCommandCenterController)x)._buildRetryDue)
                .Transition(BuildingObserved, Complete,
                    x => ((Sc2ExpansionCommandCenterController)x)._targetCompletedObserved)
                .Transition(BuildingObserved, SelectingBuilder,
                    x => ((Sc2ExpansionCommandCenterController)x)._builderLost)
                .Transition(BuildingObserved, BuildAccepted,
                    x => ((Sc2ExpansionCommandCenterController)x)._buildingLost)
                .BuildDefinition();
            _definitionRegistered = true;
        }
    }

    public void Dispose()
    {
        IsValid = false;
        BotFsmApi.Interaction.DestroyInstance(_fsmHandle);
    }

    private void ResetForNextCycle()
    {
        // A completed expansion is terminal. Start the next cycle with a fresh FSM_API handle;
        // do not force-transition or reuse a terminal instance.
        BotFsmApi.Interaction.DestroyInstance(_fsmHandle);
        _builderTag = null;
        _candidates = Array.Empty<MapPoint>();
        _site = null;
        _queryPending = false;
        _moveSubmitted = false;
        _moveLoop = 0;
        _buildSubmitted = false;
        _buildLoop = 0;
        _pending = ActionCorrelation.None;
        _job = null;
        _preexistingCommandCenterTags.Clear();
        _placementApproved = false;
        _moveCommandSubmitted = false;
        _moveAccepted = false;
        _moveRejected = false;
        _buildCommandSubmitted = false;
        _buildAccepted = false;
        _buildRejected = false;
        _buildRetryDue = false;
        _buildingObserved = false;
        _buildingLost = false;
        _targetCompletedObserved = false;
        _builderLost = false;
        _fsmHandle = BotFsmApi.Create.CreateInstance(
            FsmName, this, UnitBehaviorCatalog.ProductionProcessingGroup);
    }

    public RequestQuery TakePlacementQuery(Sc2GameDataCatalog gameData)
    {
        if (!_queryPending || _builderTag is null || gameData.CommandCenterBuildAbilityId is not > 0)
            return null;
        _queryPending = false;
        var query = new RequestQuery { IgnoreResourceRequirements = true };
        foreach (var point in _candidates)
            query.Placements.Add(new RequestQueryBuildingPlacement
            {
                AbilityId = checked((int)gameData.CommandCenterBuildAbilityId.Value),
                TargetPos = new Point2D { X = point.X, Y = point.Y },
                PlacingUnitTag = _builderTag.Value
            });
        return query;
    }

    public void OnPlacementQueryResult(ResponseQuery response)
    {
        if (_builderTag is null || _site is not null || _candidates.Count == 0)
            return;
        var count = Math.Min(response?.Placements.Count ?? 0, _candidates.Count);
        for (var index = 0; index < count; index++)
        {
            if (response.Placements[index].Result != ActionResult.Success)
                continue;
            _site = _candidates[index];
            _placementApproved = true;
            Console.WriteLine($"[Expansion] SC2 accepted Command Center site ({_site.Value.X:F1},{_site.Value.Y:F1}); location retained for future Orbital routing.");
            return;
        }
        _queryPending = true;
        Console.WriteLine($"[Expansion] SC2 rejected all {_candidates.Count} Command Center sites; placement will be queried again.");
    }

    public void OnActionResult(ActionResult? result, uint gameLoop)
    {
        if (_pending == ActionCorrelation.None)
            return;
        if (result is null || result != ActionResult.Success)
        {
            if (_pending == ActionCorrelation.Move)
            {
                _moveSubmitted = false;
                _moveRejected = true;
            }
            else if (_pending == ActionCorrelation.Build)
            {
                _buildSubmitted = false;
                _buildRejected = true;
                _job?.Fail("SC2 rejected the expansion Command Center build command.", gameLoop);
                _job = null;
            }
        }
        else if (_pending == ActionCorrelation.Move)
        {
            _moveAccepted = true;
        }
        else if (_pending == ActionCorrelation.Build)
        {
            _buildAccepted = true;
        }
        _pending = ActionCorrelation.None;
    }

    private static bool IsLiveScv(UnitObservationFacts unit) =>
        unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
        unit.UnitKind.Equals("SCV", StringComparison.OrdinalIgnoreCase);

    private static bool IsKind(UnitObservationFacts unit, string kind) =>
        unit.UnitKind.Equals(kind, StringComparison.OrdinalIgnoreCase);

    private static bool IsGatheringMinerals(UnitObservationFacts worker, NormalizedObservation observation) =>
        worker.Orders.FirstOrDefault()?.TargetUnitTag is ulong tag &&
        observation.Units.Any(unit => unit.Tag == tag && unit.Alliance == UnitAlliance.Neutral &&
            unit.IsLiveVisible && unit.UnitKind.Contains("MineralField", StringComparison.OrdinalIgnoreCase));

    private static float DistanceSquared(float x1, float y1, float x2, float y2)
    {
        var dx = x1 - x2;
        var dy = y1 - y2;
        return dx * dx + dy * dy;
    }

    private static SC2APIProtocol.Action PositionCommand(ulong tag, int abilityId, MapPoint target) =>
        new()
        {
            ActionRaw = new ActionRaw
            {
                UnitCommand = new ActionRawUnitCommand
                {
                    AbilityId = abilityId,
                    UnitTags = { tag },
                    TargetWorldSpacePos = new Point2D { X = target.X, Y = target.Y },
                    QueueCommand = false
                }
            }
        };
}
