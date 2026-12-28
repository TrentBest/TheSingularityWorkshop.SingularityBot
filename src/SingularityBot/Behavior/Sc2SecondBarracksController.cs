using SC2APIProtocol;
using SingularityBot.Observation;
using SingularityBot.Spatial;
using TheSingularityWorkshop.FSM_API;

namespace SingularityBot.Behavior;

/// <summary>Scales the production line from one to four Barracks without stealing reserved opening workers.</summary>
public sealed class Sc2SecondBarracksController : IStateContext, IDisposable
{
    private const string FsmName = "SingularityBot.SecondBarracksConstruction";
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
    public string Name { get; set; } = "SecondBarracksConstruction";
    public bool IsValid { get; set; } = true;
    private readonly BotFsmHandle _fsmHandle;
    private bool _placementApproved;
    private bool _moveCommandSubmitted;
    private bool _moveAccepted;
    private bool _moveRejected;
    private bool _buildCommandSubmitted;
    private bool _buildAccepted;
    private bool _buildRejected;
    private bool _buildRetryDue;
    private bool _buildingObserved;
    private bool _targetCompletedObserved;
    private bool _finalTargetReached;
    private bool _builderLost;
    private readonly List<MapPoint> _candidates = new();
    private ulong? _builderTag;
    private MapPoint? _site;
    private bool _queryPending;
    // Submission latches and game-loop cooldowns are SC2 evidence, not lifecycle state.
    private bool _moveSubmitted;
    private uint _moveLoop;
    private bool _buildSubmitted;
    private uint _buildLoop;
    private ActionCorrelation _pending;
    private int _targetBarracksCount = 2;
    private long? _buildJobId;
    private ulong? _preferredBuilderTag;
    private bool _supplyDepotGateSatisfied;
    public ulong? PreferredBuilderTag => _preferredBuilderTag;
    public bool RequiresSupplyDepot { get; private set; }
    // Retained for the orchestration boundary; production no longer waits on town-hall expansion.
    public bool RequiresCommandCenter => false;

    public void NotifyCommandCenterStarted() { }

    public ulong? BuilderTag => _builderTag;
    public string State => _fsmHandle.CurrentState;
    public bool IsComplete => State == Complete;
    public int CandidateCount => _candidates.Count;
    public int TargetBarracksCount => _targetBarracksCount;
    public MapPoint? Site => _site;
    public bool IsBuildSubmitted => State is BuildSubmitted or BuildAccepted;

    public Sc2SecondBarracksController()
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
        uint reservedMinerals = 0)
    {
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(gameData);
        ArgumentNullException.ThrowIfNull(assignments);
        ArgumentNullException.ThrowIfNull(constructionCrewTags);
        buildJobs?.ReconcileBarracks(observation);

        if (IsComplete || _finalTargetReached || map is null || gameData.BarracksBuildAbilityId is not > 0 ||
            gameData.BarracksMineralCost == 0 || gameData.MoveAbilityId is not > 0)
            return null;

        var barracks = observation.Units.Where(unit =>
            unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
            unit.UnitKind.Equals("Barracks", StringComparison.OrdinalIgnoreCase) &&
            !observation.DeadUnitTags.Contains(unit.Tag)).ToArray();
        var completedCount = barracks.Count(unit => unit.BuildProgress >= 1f);
        if (barracks.Length >= _targetBarracksCount)
            _buildingObserved = true;
        if (completedCount >= _targetBarracksCount)
        {
            ReleaseBuilder(assignments);
            ResetPlacement();
            _buildJobId = null;
            _targetCompletedObserved = true;
            if (_targetBarracksCount >= 4)
            {
                _finalTargetReached = true;
                Console.WriteLine("[Opening] OBSERVED: four-Barracks production milestone completed.");
                return null;
            }

            _targetBarracksCount++;
            _supplyDepotGateSatisfied = false;
            Console.WriteLine($"[Opening] OBSERVED: {_targetBarracksCount - 1} Barracks completed; preparing Barracks {_targetBarracksCount}.");
            return null;
        }

        // Keep reconciling the in-progress Barracks while the Depot controller
        // runs. The Depot and next Barracks use separate reserved SCVs and may
        // progress concurrently; supply capacity is handled by the repeatable
        // Depot job rather than serializing production-facility construction.
        if (RequiresCommandCenter)
            return null;

        // As soon as Barracks two is observed under construction, start the
        // follow-up Depot sequence. Barracks three must wait until BOTH Depots
        // have been observed complete; otherwise the extra production capacity
        // can recreate the supply stall the sequence is intended to prevent.
        if (_targetBarracksCount == 2 && !_supplyDepotGateSatisfied &&
            barracks.Length >= 2 && completedCount < 2)
        {
            RequiresSupplyDepot = true;
            Console.WriteLine("[Opening] OBSERVED: Barracks two is under construction; starting the second-then-third Supply Depot sequence before Barracks three.");
            return null;
        }

        if (_targetBarracksCount >= 3 && RequiresSupplyDepot)
            return null;

        // The first Barracks is owned by the opening controller; this controller
        // grows the production line sequentially to the four-Barracks milestone.
        if (barracks.Length >= _targetBarracksCount || barracks.Length == 0)
            return null;

        if (_builderTag is ulong current &&
            (observation.DeadUnitTags.Contains(current) ||
             !observation.Units.Any(unit => unit.Tag == current && IsLiveScv(unit))))
        {
            if (_buildJobId is long failedJob && buildJobs is not null && buildJobs.TryGet(failedJob, out var failed))
                failed.Fail("Assigned SCV died or was lost from live observation.", observation.GameLoop);
            _buildJobId = null;
            ReleaseBuilder(assignments);
            ResetPlacement();
            _builderLost = true;
        }

        // Do not pull a construction SCV merely because the first Barracks
        // exists. A worker dispatched before the Barracks cost is actually
        // available (after strategic reservations) can reach the site and idle
        // there while the economy is still funding the build. Keep that worker
        // mining until the command is affordable; then the pull distance becomes
        // the lead time that gets it to the site just before construction.
        if (_builderTag is null &&
            (observation.Minerals < gameData.BarracksMineralCost ||
             observation.Minerals - gameData.BarracksMineralCost < reservedMinerals))
            return null;

        if (_builderTag is null)
        {
            var townHall = observation.Units.FirstOrDefault(unit =>
                unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible && unit.HasPosition &&
                IsTownHall(unit.UnitKind));
            if (townHall is null)
                return null;

            // Build-site candidates are known before selecting the worker. Pick
            // the unreserved SCV with the shortest trip to the candidate cluster,
            // rather than selecting by tag or pulling a distant construction-role
            // worker while a closer mineral-line worker is available.
            _candidates.AddRange(CreateCandidates(townHall, map, _targetBarracksCount));
            if (_candidates.Count == 0)
                return null;

            var eligibleWorkers = observation.Units
                .Where(IsLiveScv)
                .Where(unit => !unit.HasCargo && !assignments.IsReserved(unit.Tag))
                .ToArray();
            var builder = eligibleWorkers
                .Select(worker => new
                {
                    Worker = worker,
                    SiteDistanceSquared = _candidates.Count == 0
                        ? float.MaxValue
                        : _candidates.Min(point => DistanceSquared(
                            worker.PositionX, worker.PositionY, point.X, point.Y)),
                    IsConstructionCrew = constructionCrewTags.Contains(worker.Tag),
                    IsPreferred = worker.Tag == _preferredBuilderTag
                })
                .OrderBy(candidate => candidate.SiteDistanceSquared)
                .ThenBy(candidate => candidate.IsPreferred ? 0 : 1)
                .ThenBy(candidate => candidate.IsConstructionCrew ? 0 : 1)
                .ThenBy(candidate => candidate.Worker.Tag)
                .FirstOrDefault()?.Worker;
            if (builder is null)
                return null;

            _builderTag = builder.Tag;
            // A new target begins a fresh observed-construction lifecycle. This also
            // handles the case where a prior target completed while already selecting.
            _buildingObserved = false;
            _targetCompletedObserved = false;
            assignments.Reserve(builder.Tag);
            _buildJobId = buildJobs?.CreateBarracksConstruction(observation.GameLoop, builder.Tag, barracks.Select(unit => unit.Tag)).Id;
            _queryPending = _candidates.Count > 0;
            Console.WriteLine($"[Opening] SCV {_builderTag} reserved for Barracks {_targetBarracksCount}.");
            return null;
        }

        if (_queryPending || _site is null)
            return null;

        var worker = observation.Units.FirstOrDefault(unit =>
            unit.Tag == _builderTag.Value && IsLiveScv(unit) && !unit.HasCargo);
        if (worker is null)
            return null;
        if (_moveRejected || _buildRejected)
            return null;

        // SC2's Build command pathfinds the SCV to the site. Use a wider
        // arrival envelope so a worker a couple of tiles away starts the job
        // instead of oscillating around an arbitrary Move threshold.
        if (DistanceSquared(worker.PositionX, worker.PositionY, _site.Value.X, _site.Value.Y) > 9f)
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
        if (observation.Minerals < gameData.BarracksMineralCost ||
            observation.Minerals - gameData.BarracksMineralCost < reservedMinerals ||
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
        Console.WriteLine($"[Opening] Requesting Barracks {_targetBarracksCount}: SCV={worker.Tag}, minerals={observation.Minerals}, site=({_site.Value.X:F1},{_site.Value.Y:F1}).");
        return PositionCommand(worker.Tag, checked((int)gameData.BarracksBuildAbilityId.Value), _site.Value);
    }

    public RequestQuery TakePlacementQuery(Sc2GameDataCatalog gameData)
    {
        if (!_queryPending || _builderTag is null || gameData.BarracksBuildAbilityId is not > 0)
            return null;
        _queryPending = false;
        var query = new RequestQuery { IgnoreResourceRequirements = true };
        foreach (var point in _candidates)
            query.Placements.Add(new RequestQueryBuildingPlacement
            {
                AbilityId = checked((int)gameData.BarracksBuildAbilityId.Value),
                TargetPos = new Point2D { X = point.X, Y = point.Y },
                PlacingUnitTag = _builderTag.Value
            });
        return query;
    }


    public void NotifySupplyDepotCompleted(ulong? recycledBuilderTag)
    {
        if (!RequiresSupplyDepot) return;
        _preferredBuilderTag = recycledBuilderTag;
        _supplyDepotGateSatisfied = true;
        RequiresSupplyDepot = false;
        Console.WriteLine($"[Opening] Supply expansion confirmed; Barracks three may proceed, preferred recycled SCV={_preferredBuilderTag?.ToString() ?? "none"}.");
    }

    public void OnPlacementQueryResult(ResponseQuery response)
    {
        if (_builderTag is null || _candidates.Count == 0 || _site is not null)
            return;
        var count = Math.Min(response?.Placements.Count ?? 0, _candidates.Count);
        for (var index = 0; index < count; index++)
        {
            if (response.Placements[index].Result != ActionResult.Success)
                continue;
            _site = _candidates[index];
            _placementApproved = true;
            return;
        }
        _queryPending = true;
    }

    public void OnActionResult(ActionResult? result)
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
            if (_pending == ActionCorrelation.Build)
            {
                _buildSubmitted = false;
                _buildRejected = true;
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
                    var controller = (Sc2SecondBarracksController)context;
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
                    controller._targetCompletedObserved = false;
                })
                .State(AwaitingPlacementQuery)
                .State(PlacementReady, onEnter: context =>
                {
                    var controller = (Sc2SecondBarracksController)context;
                    controller._moveCommandSubmitted = false;
                    controller._moveRejected = false;
                    controller._buildCommandSubmitted = false;
                    controller._buildRejected = false;
                    controller._buildRetryDue = false;
                })
                .State(MoveSubmitted, onEnter: context =>
                {
                    ((Sc2SecondBarracksController)context)._moveCommandSubmitted = false;
                })
                .State(MoveAccepted)
                .State(BuildSubmitted, onEnter: context =>
                {
                    ((Sc2SecondBarracksController)context)._buildCommandSubmitted = false;
                })
                .State(BuildAccepted)
                .State(BuildingObserved)
                .State(Complete)
                .WithInitialState(SelectingBuilder)
                .Transition(SelectingBuilder, AwaitingPlacementQuery,
                    x => ((Sc2SecondBarracksController)x)._builderTag is not null &&
                         ((Sc2SecondBarracksController)x)._queryPending)
                .Transition(AwaitingPlacementQuery, SelectingBuilder,
                    x => ((Sc2SecondBarracksController)x)._builderLost)
                .Transition(AwaitingPlacementQuery, BuildingObserved,
                    x => ((Sc2SecondBarracksController)x)._buildingObserved)
                .Transition(AwaitingPlacementQuery, MoveSubmitted,
                    x => ((Sc2SecondBarracksController)x)._moveCommandSubmitted)
                .Transition(AwaitingPlacementQuery, BuildSubmitted,
                    x => ((Sc2SecondBarracksController)x)._buildCommandSubmitted)
                .Transition(AwaitingPlacementQuery, PlacementReady,
                    x => ((Sc2SecondBarracksController)x)._placementApproved)
                .Transition(PlacementReady, SelectingBuilder,
                    x => ((Sc2SecondBarracksController)x)._builderLost)
                .Transition(PlacementReady, BuildingObserved,
                    x => ((Sc2SecondBarracksController)x)._buildingObserved)
                .Transition(PlacementReady, MoveSubmitted,
                    x => ((Sc2SecondBarracksController)x)._moveCommandSubmitted)
                .Transition(PlacementReady, BuildSubmitted,
                    x => ((Sc2SecondBarracksController)x)._buildCommandSubmitted)
                .Transition(MoveSubmitted, SelectingBuilder,
                    x => ((Sc2SecondBarracksController)x)._builderLost)
                .Transition(MoveSubmitted, BuildingObserved,
                    x => ((Sc2SecondBarracksController)x)._buildingObserved)
                .Transition(MoveSubmitted, PlacementReady,
                    x => ((Sc2SecondBarracksController)x)._moveRejected)
                .Transition(MoveSubmitted, MoveAccepted,
                    x => ((Sc2SecondBarracksController)x)._moveAccepted)
                .Transition(MoveSubmitted, BuildSubmitted,
                    x => ((Sc2SecondBarracksController)x)._buildCommandSubmitted)
                .Transition(MoveAccepted, SelectingBuilder,
                    x => ((Sc2SecondBarracksController)x)._builderLost)
                .Transition(MoveAccepted, BuildingObserved,
                    x => ((Sc2SecondBarracksController)x)._buildingObserved)
                .Transition(MoveAccepted, MoveSubmitted,
                    x => ((Sc2SecondBarracksController)x)._moveCommandSubmitted)
                .Transition(MoveAccepted, PlacementReady,
                    x => ((Sc2SecondBarracksController)x)._buildRejected)
                .Transition(MoveAccepted, BuildSubmitted,
                    x => ((Sc2SecondBarracksController)x)._buildCommandSubmitted)
                .Transition(BuildSubmitted, SelectingBuilder,
                    x => ((Sc2SecondBarracksController)x)._builderLost)
                .Transition(BuildSubmitted, BuildingObserved,
                    x => ((Sc2SecondBarracksController)x)._buildingObserved)
                .Transition(BuildSubmitted, BuildAccepted,
                    x => ((Sc2SecondBarracksController)x)._buildAccepted)
                .Transition(BuildSubmitted, PlacementReady,
                    x => ((Sc2SecondBarracksController)x)._buildRejected ||
                         ((Sc2SecondBarracksController)x)._buildRetryDue)
                .Transition(BuildAccepted, SelectingBuilder,
                    x => ((Sc2SecondBarracksController)x)._builderLost)
                .Transition(BuildAccepted, BuildingObserved,
                    x => ((Sc2SecondBarracksController)x)._buildingObserved)
                .Transition(BuildAccepted, BuildSubmitted,
                    x => ((Sc2SecondBarracksController)x)._buildCommandSubmitted)
                .Transition(BuildAccepted, PlacementReady,
                    x => ((Sc2SecondBarracksController)x)._buildRetryDue)
                .Transition(BuildingObserved, Complete,
                    x => ((Sc2SecondBarracksController)x)._finalTargetReached)
                .Transition(BuildingObserved, SelectingBuilder,
                    x => ((Sc2SecondBarracksController)x)._targetCompletedObserved)
                .BuildDefinition();
            _definitionRegistered = true;
        }
    }

    public void Dispose()
    {
        IsValid = false;
        BotFsmApi.Interaction.DestroyInstance(_fsmHandle);
    }

    private void ReleaseBuilder(WorkerResourceAssignmentPlanner assignments)
    {
        if (_builderTag is ulong tag)
            assignments.Unreserve(tag);
        _builderTag = null;
    }

    private void ResetPlacement()
    {
        _candidates.Clear();
        _site = null;
        _queryPending = false;
        _moveSubmitted = false;
        _buildSubmitted = false;
        _pending = ActionCorrelation.None;
        _moveCommandSubmitted = false;
        _buildCommandSubmitted = false;
    }

    private static bool IsLiveScv(UnitObservationFacts unit) =>
        unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
        unit.UnitKind.Equals("SCV", StringComparison.OrdinalIgnoreCase);

    private static bool IsTownHall(string kind) =>
        kind.Equals("CommandCenter", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("OrbitalCommand", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("PlanetaryFortress", StringComparison.OrdinalIgnoreCase);

    private static IReadOnlyList<MapPoint> CreateCandidates(UnitObservationFacts townHall, SpatialMap map, int targetBarracksCount)
    {
        var origin = new MapPoint(townHall.PositionX, townHall.PositionY);
        var forward = (map.Center - origin).Normalize();
        var lateral = new MapPoint(-forward.Y, forward.X);
        var ring = Math.Max(0, targetBarracksCount - 2);
        // Keep successive Barracks close to the production line. A 12-tile jump
        // made Barracks three much farther away than necessary and could leave
        // too few legal placement candidates near the base.
        var start = 9f + ring * 3f;
        var offsets = new (float Forward, float Lateral)[]
        {
            (start, 0), (start, 3), (start, -3),
            (start + 3, 0), (start + 3, 3), (start + 3, -3),
            (start + 6, 0), (start + 6, 3), (start + 6, -3),
            (start + 9, 0), (start + 9, 3), (start + 9, -3)
        };
        return offsets.Select(offset => origin + forward * offset.Forward + lateral * offset.Lateral)
            .Where(map.Bounds.Contains).ToArray();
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

    private static float DistanceSquared(float x1, float y1, float x2, float y2)
    {
        var dx = x1 - x2;
        var dy = y1 - y2;
        return dx * dx + dy * dy;
    }
}
