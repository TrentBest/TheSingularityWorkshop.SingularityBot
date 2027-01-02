#nullable enable annotations
 
using System.Collections.Generic;
using Google.Protobuf;
using System.Text.Json;
using System.Text.Json.Nodes;
using SC2APIProtocol;
using SingularityBot.Behavior;
using SingularityBot.Observation;
using SingularityBot.Spatial;
using SingularityBot.Spatial.Reasoning;
using ReasoningMapBounds = global::SingularityBot.Spatial.Reasoning.MapBounds;
using TheSingularityWorkshop.FSM_API;
using FsmApi = SingularityBot.Behavior.BotFsmApi;

namespace SingularityBot;

/// <summary>
/// Protocol-facing bot shell. Strategic decisions belong to FSM behavior
/// definitions; this class owns the game-loop boundary.
/// </summary>
public sealed class SingularityBot : SC2API_CSharp.Bot, SC2API_CSharp.IActionResultBot, SC2API_CSharp.IQueryTransportBot
{
    private readonly BotManifest _manifest;
    private readonly BotDefinition _definition;
    private ITerran Terran => _raceRuntime as ITerran ?? throw new InvalidOperationException($"Terran-only policy was requested while active race runtime is {_raceRuntime.Race}.");
    public IRace RaceRuntime => _raceRuntime;
    private readonly BotRuntimeComposition _runtimeComposition;
    private readonly UnitBehaviorRuntime _unitBehaviors = new();
    private readonly UnitObservationMemoryStore _unitObservationMemory = new();
    private readonly BuildingBehaviorRuntime _buildings = new();
    private readonly ICompiledBotStrategy _compiledStrategy;
    private readonly BotDoctrineDefinition _doctrineDefinition;
    private readonly BotDoctrineRuntimeCatalog _doctrineCatalog;
    private BotDoctrineRuntimePlan _doctrineRuntimePlan;
    private BotDoctrineEventDispatcher _doctrineEventDispatcher;
    private readonly HashSet<ulong> _doctrineVisibleEnemyTags = new();
    private readonly HashSet<ulong> _doctrineVisibleFriendlyTags = new();
    private bool _doctrineObservationBaselineEstablished;
    private bool _doctrineEnemyForceConcernActive;
    private readonly ProductionDemandLedger _productionDemands = new();
    private ProductionPlanSession? _productionPlanSession;
    private readonly StrategyEvidenceCollector _strategyEvidenceCollector = new();
    private readonly ConstructionSiteSafety _constructionSiteSafety = new();
    private IReadOnlyList<StrategyEvidence> _currentStrategyEvidence = Array.Empty<StrategyEvidence>();
    private GoalActionPlanDefinition _goalActionPlan;
    private readonly IRace _raceRuntime;
    private readonly RaceModuleCatalog _raceModules = RaceModuleCatalog.CreateDefault();
    private IReadOnlySet<uint> _constructionAbilityIds = new HashSet<uint>();
    private readonly BotModeCatalog _botModes = BotModeCatalog.CreateDefault();
    private readonly Sc2RaceProductionProfileCatalog _raceProductionProfiles = Sc2RaceProductionProfileCatalog.CreateDefault();
    private Sc2RaceProductionProfile _activeProductionProfile;
    private readonly OpeningCatalog _openingCatalog = OpeningCatalog.CreateDefault();
    private IOpener _activeOpener;
    private IReadOnlyList<SC2APIProtocol.Action> _activeOpenerSubmittedActions = Array.Empty<SC2APIProtocol.Action>();
    private RaceModuleDescriptor _activeRaceModule;
    private BotModeDescriptor _activeMode;
    private readonly AdvisorJobBoard _advisorJobBoard = new();
    private readonly StrategicPlanner _strategicPlanner = new();
    private CompositionGoalDefinition? _compositionGoal;
    private int _compositionGoalPriority = 50;
    private readonly GameStateContext _gameState = new();
    private readonly bool _passiveBaseline;
    private readonly bool _writeDiagnostics;
    private readonly bool _mimicWorkersOnly;
    private bool _mimicModeAnnounced;
    private readonly Sc2PassiveBaselineRecorder _baselineRecorder = new();
    private readonly Sc2OpeningTraceRecorder _openingTrace = new();
    private readonly WorkerRouteTraceRecorder _workerRouteTrace = new();
    private readonly Sc2BinaryEventRecorder _binaryTrace = new();
    private uint _lastGameLoop;
    private uint _observedIdleWorkerCount;
    private bool _hasObservedIdleWorkerCount;
    private uint _lastUnitSnapshotGameLoop;
    private long _studioSnapshotSequence;
    private BotStudioSnapshot _latestStudioSnapshot;
    private readonly BotStudioEventJournal _studioEvents = new();
    private readonly MimicObservationRecorder _mimicObservationRecorder = new();
    private string _studioMapName = string.Empty;

    public SingularityBot(
        bool passiveBaseline = false,
        bool writeDiagnostics = false,
        BotDefinition botDefinition = null,
        ICompiledBotStrategy compiledStrategy = null,
        BotDoctrineDefinition doctrineDefinition = null,
        BotDoctrineRuntimeCatalog doctrineCatalog = null,
        bool mimicWorkersOnly = false)
    {
        _mimicWorkersOnly = mimicWorkersOnly;
        if (mimicWorkersOnly && botDefinition?.Race != "Zerg")
            throw new ArgumentException("Mimic worker-management mode currently requires a Zerg definition.", nameof(mimicWorkersOnly));

        if ((doctrineDefinition is null) != (doctrineCatalog is null))
            throw new ArgumentException("A doctrine definition and trusted runtime catalog must be supplied together.");

        _doctrineDefinition = doctrineDefinition;
        _doctrineCatalog = doctrineCatalog?.Clone();
        if (_doctrineCatalog is not null &&
            !_doctrineCatalog.TryGetMethod(BotProductionMethods.LargeEnemyForceMarineResponse, out _))
        {
            BotProductionMethods.RegisterLargeEnemyForceMarineResponse(
                _doctrineCatalog, _productionDemands, () => _gameData);
        }

        if (botDefinition is not null && compiledStrategy is not null)
            throw new ArgumentException("Supply either a compiled strategy or a definition, not both.");

        if (botDefinition is null && compiledStrategy is null)
            throw new ArgumentException("The host must select a race-specific bot definition before constructing SingularityBot.", nameof(botDefinition));

        var selectedStrategy = compiledStrategy ?? new DefinitionBackedBotStrategy(botDefinition);
        var selectedDefinition = selectedStrategy.Definition
            ?? throw new ArgumentException("The compiled strategy must supply a definition.", nameof(compiledStrategy));
        _compiledStrategy = selectedStrategy;
        _runtimeComposition = BotRuntimeComposer.Compose(selectedDefinition);
        _definition = _runtimeComposition.Definition;
        _raceRuntime = RaceRuntimeFactory.Create(_definition.Race);
        _manifest = _definition.Runtime;
        _goalActionPlan = selectedStrategy.CreateInitialGoalPlan()
            ?? throw new ArgumentException("The compiled strategy must supply an initial goal plan.", nameof(compiledStrategy));
        var goalErrors = _goalActionPlan.Validate();
        if (goalErrors.Count != 0)
            throw new ArgumentException("The compiled strategy returned an invalid goal plan: " + string.Join(" ", goalErrors), nameof(compiledStrategy));
        _desiredMarineCount = _definition.Opening.Steps
            .Where(step => step is not null &&
                step.Target.Equals("Marine", StringComparison.OrdinalIgnoreCase))
            .Select(step => step.DesiredCount)
            .DefaultIfEmpty(60)
            .Max();
        _passiveBaseline = passiveBaseline;
        _writeDiagnostics = writeDiagnostics;
    }
    private readonly WorkerResourceAssignmentPlanner _workerAssignments = new();
    private readonly ZergGasWorkerAssignmentController _zergGasWorkers = new();
    private ZergExpansionScoutController _zergExpansionScout;
    private ZergOverlordCreepScreenController _zergOverlordCreepScreen;
    private ZergExtractorController _zergExtractor;
    private ZergHatcheryExpansionController _zergHatcheryExpansion;
    private ZergQueenInjectController? _zergQueenInject;
    private bool _zergExpansionQueryInFlight;
    private ulong _zergExpansionReservedBuilderTag;
    private string _lastZergExpansionState;
    private ulong _zergExtractorReservedBuilderTag;
    private ZergTownHallFootprintReservations? _zergTownHallReservations;
    private readonly WorkerScoutCoordinator _workerScoutCoordinator = new();
    private readonly Sc2WorkerProgressWatchdog _workerProgressWatchdog = new();
    private Sc2GameDataCatalog _gameData;
    private IReadOnlyDictionary<uint, CombatWeaponProfile> _combatWeapons = new Dictionary<uint, CombatWeaponProfile>();
    private uint _playerId;
    private Race _actualRace = Race.Random;
    private bool _unsupportedRaceLogged;
    private bool _behaviorCatalogRegistered;
    private bool _spatialDiagnosticsReported;
    private readonly Sc2OpeningProductionController _openingProduction = new();
    private readonly Sc2OpeningRallyController _openingRally = new();
    private bool _openingProductionActionSubmitted;
    private bool _scvTrainingOrderObserved;
    private bool _initialScvProductionObserved;
    private bool _openingBuilderActionSubmitted;
    private RequestQuery _pendingQuery;
    private readonly Sc2OpeningBuilderController _openingBuilder = new();
    private readonly Sc2OpeningMarineController _openingMarine = new();
    private readonly Sc2MarineRallyController _marineRally = new();
    private readonly Sc2SecondBarracksController _secondBarracks = new();
    private readonly Sc2ExpansionCommandCenterController _expansionCommandCenter = new();
    private bool _expansionCommandCenterActionSubmitted;
    private int _expansionCommandCenterPlacementCount;
    private readonly Sc2OpeningBuilderController _supplyDepotExpansion = new();
    private bool _supplyDepotExpansionActionSubmitted;
    private int _supplyDepotExpansionPlacementCount;
    private readonly Sc2OpeningBuilderController _thirdSupplyDepot = new();
    private bool _thirdSupplyDepotActionSubmitted;
    private int _thirdSupplyDepotPlacementCount;
    private readonly BuildJobRuntime _buildJobs = new();
    private readonly Sc2BarracksProductionController _barracksProduction = new();
    private readonly int _desiredMarineCount;
    private bool _barracksProductionActionSubmitted;
    private int _openingBuilderPlacementCount;
    private int _openingMarinePlacementCount;
    private int _secondBarracksPlacementCount;
    private bool _secondBarracksActionSubmitted;
    private bool _openingMarineActionSubmitted;
    private readonly Sc2OpeningSprayController _openingSpray = new();
    private readonly Sc2OrbitalSupportController _orbitalSupport = new();
    private readonly Sc2MuleLifetimeManager _muleLifetime = new();
    private readonly Sc2MedivacSupportController _medivacSupport = new();
    private readonly Sc2TerranTechStructureController _techStructures = new();
    private readonly Sc2TerranAddonController _terranAddons = new();
    private readonly Sc2TerranRosterProductionController _terranRosterProduction = new();
    private readonly Sc2TerranUpgradeResearchController _terranUpgrades = new();
    private readonly Sc2TerranModeController _terranModes = new();
    private int _techStructurePlacementCount;
    private readonly Sc2RefineryRuntime _refineries = new();
    private bool _orbitalSupportActionSubmitted;
    private SC2APIProtocol.Action _submittedOrbitalSupportAction;
    private readonly List<(SC2APIProtocol.Action Action, System.Action<ActionResult?> Resolve)> _actionResultRoutes = new();
    private string _lastOrbitalDiagnostic;
    private string _lastOrbitalControllerDiagnostic;
    private string _lastStartingTownHallKind;
    private readonly Dictionary<ulong, uint> _currentWorkerAssignmentGenerations = new();
    private MilitaryPlanDefinition _militaryPlan;
    private MilitaryPlanRuntime _militaryPlanRuntime = new();
    private readonly Sc2MilitaryOperationActionTranslator _militaryTranslator = new();
    private readonly Dictionary<string, ulong[]> _militaryAssignments = new(StringComparer.Ordinal);
    // The reverse index is the single authoritative owner for military unit assignment.
    private readonly Dictionary<ulong, string> _militaryUnitOwners = new();
    private readonly Dictionary<string, string> _militaryOperationDiagnostics = new(StringComparer.Ordinal);
    private readonly List<(string OperationId, int ActionIndex)> _militaryActionResultMappings = new();


    /// <summary>Immutable map geometry cached for the lifetime of this match.</summary>
    public BotManifest Manifest => _manifest;
    /// <summary>The validated authoring artifact selected for this match, when supplied by the host.</summary>
    public BotDefinition Definition => _definition;
    public TheSingularityWorkshop.FSM_COS.RuntimeAssembly ComposedRuntime => _runtimeComposition.Assembly;
    public IReadOnlyList<BotCommandVocabulary.ActionDefinition> AvailableActions => _runtimeComposition.Actions;
    /// <summary>Configured maximum observed Marine force size; defaults to the runtime's 60-Marine policy.</summary>
    public int DesiredMarineCount => _desiredMarineCount;
    /// <summary>The opening plan carried by the selected definition. Its live production adapter is host-owned.</summary>
    public ProductionPlanDefinition OpeningPlan => _definition?.Opening;
    /// <summary>The active user-authored goal policy consumed by GoalActionPlanner.</summary>
    public GoalActionPlanDefinition GoalActionPlan => _goalActionPlan;
    public SpatialMap SpatialMap { get; private set; }
    /// <summary>Shared, SC2-footprint-backed own-townhall and expansion reservations for Zerg placement systems.</summary>
    public ZergTownHallFootprintReservations? ZergTownHallReservations => _zergTownHallReservations;
    public SpatialIntelligence SpatialIntelligence { get; private set; }
    /// <summary>Immutable pathing, placement and elevation layers cached from SC2 OnStart data.</summary>
    public SpatialTerrain SpatialTerrain { get; private set; }
    /// <summary>
    /// Enables query transport supplied by a companion host patch. Defaults to
    /// false so the submitted bot remains compatible with the immutable ladder adapter.
    /// </summary>
    public bool UseHostQueryTransport { get; set; }
    /// <summary>Enables action-result callbacks only for hosts that explicitly opt in.</summary>
    public bool UseHostActionResultTransport { get; set; }
    public SpatialTopology PathingTopology { get; private set; }
    public IReadOnlyList<string> ProcessGroupsThisFrame => _unitBehaviors.ProcessGroupsThisFrame;
    public GamePhase CurrentGamePhase => _gameState.Phase;
    /// <summary>Latest immutable read-only snapshot published for the optional local Bot Studio bridge.</summary>
    public BotStudioSnapshot LatestStudioSnapshot => Volatile.Read(ref _latestStudioSnapshot);
    /// <summary>Bounded structured event history for the optional local Bot Studio bridge.</summary>
    public BotStudioEventJournal StudioEvents => _studioEvents;
    /// <summary>The authoritative in-game race resolved from this player's SC2 game-info entry.</summary>
    public Race ActualRace => _actualRace;
    /// <summary>The exact matchup doctrine resolved at match start, when doctrine activation was requested.</summary>
    public BotDoctrineRuntimePlan DoctrineRuntimePlan => _doctrineRuntimePlan;
    /// <summary>Current desired production totals, keyed by authoritative SC2 UnitTypeId.</summary>
    public IReadOnlyDictionary<uint, ProductionDemand> ProductionDemands => _productionDemands.Snapshot();
    /// <summary>Trusted strategy-facing desired production dictionary; it does not submit game actions.</summary>
    public ProductionDemandLedger Production => _productionDemands;

    /// <summary>
    /// Dispatches an event through the trusted methods selected for this match.
    /// Callers cannot add handlers or change the active matchup through this surface.
    /// </summary>
    public ValueTask<int> DispatchDoctrineEventAsync(
        BotDoctrineEvent botEvent,
        CancellationToken cancellationToken = default)
    {
        if (_doctrineEventDispatcher is null)
            throw new InvalidOperationException("No doctrine has been activated for the current match.");
        return _doctrineEventDispatcher.DispatchAsync(botEvent, cancellationToken);
    }
    /// <summary>The map-selected mode after validation against authoritative RaceActual.</summary>
    public BotModeDescriptor ActiveMode => _activeMode;
    /// <summary>Race/mode-specific first-unit production profile resolved from authoritative match game data.</summary>
    public Sc2RaceProductionProfile ActiveProductionProfile => _activeProductionProfile;
    /// <summary>Retained direct-observation evidence available to transition policy evaluation.</summary>
    public IReadOnlyList<StrategyEvidence> CurrentStrategyEvidence => _currentStrategyEvidence;
    public IReadOnlyDictionary<AdvisorDomain, int> AdvisorComputeWeights => AdvisorWorkScheduler.GetWeights(_gameState.Phase);
    public IReadOnlyList<StrategicJobPosting> CurrentStrategicPlan => _strategicPlanner.GetPlan(_advisorJobBoard, _lastGameLoop);

    /// <summary>Current FSM_API states for every capability attached to one observed unit.</summary>
    public IReadOnlyDictionary<string, string> GetUnitFsmStates(ulong unitTag) =>
        _unitBehaviors.GetStates(unitTag);

    /// <summary>Live build and production jobs, including their authoritative FSM_API states and evidence.</summary>
    public IReadOnlyCollection<BuildJobContext> CurrentBuildJobs => _buildJobs.Jobs;
    /// <summary>Visible friendly workers whose captured raw observation reports no orders.</summary>
    public IReadOnlyList<UnitBehaviorContext> IdleWorkerCandidates => _unitBehaviors.IdleWorkerCandidates;
    /// <summary>SC2 PlayerCommon aggregate count; consult HasObservedIdleWorkerCount before treating zero as authoritative.</summary>
    public uint ObservedIdleWorkerCount => _observedIdleWorkerCount;
    public bool HasObservedIdleWorkerCount => _hasObservedIdleWorkerCount;

    /// <summary>Current SCV production request state.</summary>
    public string OpeningScvProductionState => _openingProduction.CurrentState;
    public string OpeningDepotBuildJobState => _openingBuilder.BuildJobState;
    public string OpeningDepotBuildFailureReason => _openingBuilder.BuildJobFailureReason;
    public string OpeningDepotMovementState => _openingBuilder.MovementState;
    public bool OpeningDepotMoveRetryReady => _openingBuilder.IsMoveRetryReady;
    public string OpeningBarracksBuildJobState => _openingMarine.BarracksBuildJobState;
    public string OpeningMarineProductionJobState => _openingMarine.MarineProductionJobState;
    public IReadOnlyCollection<BuildingBehaviorContext> Buildings => _buildings.Buildings;

    public IReadOnlyDictionary<string, string> GetBuildingFsmStates(ulong buildingTag) =>
        _buildings.TryGet(buildingTag, out var building) && building is not null
            ? building.CurrentStates
            : new Dictionary<string, string>();

    /// <summary>Publishes an explicit passage request; this overrides nearby-enemy Depot closure.</summary>
    public bool RequestSupplyDepotPassage(ulong buildingTag, bool requested = true) =>
        _buildings.RequestDepotPassage(buildingTag, requested);

    /// <summary>Queues a Scanner Sweep request on an Orbital Command at the supplied map position.</summary>
    public bool RequestOrbitalScan(ulong orbitalTag, float targetX, float targetY) =>
        _buildings.RequestOrbitalScan(orbitalTag, targetX, targetY);

    /// <summary>Defines the exclusion zone in which a landed Command Center must not morph to Orbital.</summary>
    public void ConfigureDesignatedCommandCenterConstructionArea(float centerX, float centerY, float radius) =>
        _buildings.ConfigureDesignatedCommandCenterConstructionArea(centerX, centerY, radius);

    public void ClearDesignatedCommandCenterConstructionArea() =>
        _buildings.ClearDesignatedCommandCenterConstructionArea();

    /// <summary>Sets the user-authored goal plan before or during a match.</summary>
    public IReadOnlyList<string> ConfigureGoalActionPlanJson(string json)
    {
        var plan = GoalActionPlanDefinition.Parse(json);
        var errors = plan.Validate();
        if (errors.Count == 0) _goalActionPlan = plan;
        return errors;
    }

    /// <summary>Current named military operations and their observed lifecycle evidence.</summary>
    public IReadOnlyCollection<MilitaryOperationContext> MilitaryOperations => _militaryPlanRuntime.Operations;

    /// <summary>Loads a validated named-location, route and operation plan.</summary>
    public IReadOnlyList<string> ConfigureMilitaryPlanJson(string json)
    {
        MilitaryPlanDefinition plan;
        try
        {
            plan = MilitaryPlanDefinition.Parse(json);
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException)
        {
            return new[] { "$: invalid military plan: " + exception.Message };
        }

        var runtime = new MilitaryPlanRuntime();
        var errors = runtime.AddPlan(plan);
        if (errors.Count != 0)
            return errors;

        foreach (var operation in _militaryPlanRuntime.Operations)
            _militaryTranslator.Reset(operation.Definition.Id);
        _militaryPlan = plan;
        _militaryPlanRuntime = runtime;
        _militaryAssignments.Clear();
        _militaryUnitOwners.Clear();
        _militaryOperationDiagnostics.Clear();
        _militaryActionResultMappings.Clear();
        return Array.Empty<string>();
    }

    /// <summary>Assigns visible friendly unit tags to a named military operation.</summary>
    public IReadOnlyList<string> AssignMilitaryOperationUnits(
        string operationId,
        IReadOnlyCollection<ulong> unitTags)
    {
        if (!_militaryPlanRuntime.TryGetOperation(operationId, out _))
            return new[] { "$.operationId: unknown military operation." };
        if (unitTags is null)
            return new[] { "$.unitTags: an assignment collection is required." };
        if (unitTags.Any(tag => tag == 0))
            return new[] { "$.unitTags: unit tags must be non-zero." };
        if (unitTags.Distinct().Count() != unitTags.Count)
            return new[] { "$.unitTags: duplicate unit tags are not allowed." };

        // Validate the complete replacement before mutating either index.
        foreach (var tag in unitTags)
            if (_militaryUnitOwners.TryGetValue(tag, out var owner) &&
                !string.Equals(owner, operationId, StringComparison.Ordinal))
                return new[] { $"$.unitTags: unit {tag} is already assigned to military operation '{owner}'." };

        if (_militaryAssignments.TryGetValue(operationId, out var previous))
            foreach (var tag in previous)
                if (_militaryUnitOwners.TryGetValue(tag, out var owner) &&
                    string.Equals(owner, operationId, StringComparison.Ordinal))
                    _militaryUnitOwners.Remove(tag);

        var ordered = unitTags.OrderBy(tag => tag).ToArray();
        _militaryAssignments[operationId] = ordered;
        foreach (var tag in ordered)
            _militaryUnitOwners[tag] = operationId;

        _militaryTranslator.Reset(operationId);
        return Array.Empty<string>();
    }

    /// <summary>Releases all unit reservations held by one military operation.</summary>
    public bool ReleaseMilitaryOperationUnits(string operationId)
    {
        if (!_militaryAssignments.Remove(operationId, out var assignedTags))
            return false;

        foreach (var tag in assignedTags)
            if (_militaryUnitOwners.TryGetValue(tag, out var owner) &&
                string.Equals(owner, operationId, StringComparison.Ordinal))
                _militaryUnitOwners.Remove(tag);

        _militaryTranslator.Reset(operationId);
        return true;
    }

    /// <summary>Returns the authoritative military operation owner for a unit, if assigned.</summary>
    public bool TryGetMilitaryUnitAssignment(ulong unitTag, out string operationId) =>
        _militaryUnitOwners.TryGetValue(unitTag, out operationId);

    /// <summary>
    /// Supplies host-observed completion evidence for conditions such as target
    /// neutralization that cannot be inferred from arrival at a map location.
    /// </summary>
    public bool ObserveMilitaryOperationCompletion(string operationId, bool conditionObserved) =>
        _militaryPlanRuntime.ObserveCompletion(operationId, conditionObserved, _lastGameLoop);

    /// <summary>Sets user-authored economy policy before or during a match.</summary>
    public IReadOnlyList<string> ConfigureEconomyAdvisorJson(string json) =>
        Terran.Commander.Economy.ConfigureJson(json);

    /// <summary>Current economy policy exposed to the development GUI.</summary>
    public EconomyAdvisorSettings EconomySettings => Terran.Commander.Economy.Settings;

    /// <summary>Sets user-authored intelligence policy before or during a match.</summary>
    public IReadOnlyList<string> ConfigureIntelligenceAdvisorJson(string json) =>
        Terran.Commander.Intelligence.ConfigureJson(json);

    /// <summary>Current intelligence policy exposed to the development GUI.</summary>
    public IntelligenceAdvisorSettings IntelligenceSettings => Terran.Commander.Intelligence.Settings;

    /// <summary>Publish or replace an advisor-owned job posting.</summary>
    public StrategicJobPosting PublishAdvisorJob(
        AdvisorDomain owner, string id, StrategicJobKind kind, string target,
        int quantity, int priority, uint? expiresAtGameLoop = null,
        IReadOnlyDictionary<string, string>? constraints = null) =>
        _advisorJobBoard.Upsert(owner, id, kind, target, quantity, priority,
            _lastGameLoop, expiresAtGameLoop, constraints);

    /// <summary>Withdraw one job posting owned by the specified advisor.</summary>
    public bool WithdrawAdvisorJob(AdvisorDomain owner, string id) =>
        _advisorJobBoard.Withdraw(owner, id);

    /// <summary>
    /// Compile a declarative force target into standing unit, producer, add-on
    /// and prerequisite postings. Recipe metadata must be supplied explicitly.
    /// </summary>
    public CompositionPlanResult ConfigureCompositionGoal(
        CompositionGoalDefinition goal,
        IReadOnlyDictionary<string, ProductionRecipe> recipes,
        int priority = 50) =>
        ConfigureCompositionGoalCore(goal, recipes, priority);

    private CompositionPlanResult ConfigureCompositionGoalCore(
        CompositionGoalDefinition goal,
        IReadOnlyDictionary<string, ProductionRecipe> recipes,
        int priority)
    {
        if (priority is < 0 or > 100)
            return new CompositionPlanResult(
                Array.Empty<StrategicJobPosting>(),
                new[] { "Composition production priority must be between 0 and 100." });

        var previousGoal = _compositionGoal;
        var previousPriority = _compositionGoalPriority;
        var projectionErrors = _gameData is null
            ? Array.Empty<string>()
            : CompositionGoalDemandProjector.Apply(
                goal, _gameData, _productionDemands, priority).ToArray();
        if (projectionErrors.Length > 0)
            return new CompositionPlanResult(Array.Empty<StrategicJobPosting>(), projectionErrors);

        var result = CompositionGoalCompiler.Compile(
            goal, recipes, _advisorJobBoard, _lastGameLoop, priority);
        if (result.Errors.Count > 0)
        {
            if (_gameData is not null)
            {
                if (previousGoal is null)
                    _productionDemands.ReplaceSource(
                        CompositionGoalDemandProjector.SourceId,
                        Array.Empty<(Sc2UnitFacts Unit, int DesiredCount, int Priority)>());
                else
                    CompositionGoalDemandProjector.Apply(
                        previousGoal, _gameData, _productionDemands, previousPriority);
            }
            return result;
        }

        if (previousGoal is not null &&
            !string.Equals(previousGoal.GoalId, goal.GoalId, StringComparison.Ordinal))
            _advisorJobBoard.WithdrawComposition(previousGoal.GoalId);
        _compositionGoal = goal;
        _compositionGoalPriority = priority;
        return result;
    }

    /// <summary>Current declarative composition target, if configured.</summary>
    public CompositionGoalDefinition? CompositionGoal => _compositionGoal;

    /// <summary>
    /// JSON authoring surface for the development GUI. Recipe metadata is
    /// explicit input until the normalized game-data tech graph is complete.
    /// </summary>
    public CompositionPlanResult ConfigureCompositionGoalJson(
        string goalJson,
        string recipesJson,
        int priority = 50)
    {
        try
        {
            var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            var goal = JsonSerializer.Deserialize<CompositionGoalDefinition>(goalJson, options)
                ?? throw new JsonException("Composition goal JSON was empty.");
            var recipes = JsonSerializer.Deserialize<Dictionary<string, ProductionRecipe>>(recipesJson, options)
                ?? throw new JsonException("Production recipe JSON was empty.");
            return ConfigureCompositionGoalCore(goal, recipes, priority);
        }
        catch (JsonException exception)
        {
            return new CompositionPlanResult(Array.Empty<StrategicJobPosting>(),
                new[] { "$: invalid composition configuration: " + exception.Message });
        }
    }

    /// <summary>Withdraw every posting currently owned by the configured goal.</summary>
    public int ClearCompositionGoal()
    {
        if (_compositionGoal is null) return 0;
        var removed = _advisorJobBoard.WithdrawComposition(_compositionGoal.GoalId);
        _productionDemands.ReplaceSource(
            CompositionGoalDemandProjector.SourceId,
            Array.Empty<(Sc2UnitFacts Unit, int DesiredCount, int Priority)>());
        _compositionGoal = null;
        _compositionGoalPriority = 50;
        return removed;
    }

    public void OnStart(
        ResponseGameInfo gameInfo,
        ResponseData data,
        ResponsePing pingResponse,
        ResponseObservation observation,
        uint playerId,
        string opponentId)
    {
        // A bot instance may be reused by a host. Retire every callback route and
        // query assembled for the previous match before accepting the new match's
        // action-result stream.
        _actionResultRoutes.Clear();
        ResetProductionPlanSession();
        _pendingQuery = null;
        _openingRally.Reset();
        _openingSpray.Reset();
        _barracksProduction.Reset();
        _muleLifetime.Reset();
        _medivacSupport.Reset();
        _techStructures.Reset();
        _terranAddons.Reset();
        _terranRosterProduction.Reset();
        _terranUpgrades.Reset();
        _terranModes.Reset();
        _techStructurePlacementCount = 0;
        _zergGasWorkers.Reset(_workerAssignments);
        _workerAssignments.Clear();
        _currentWorkerAssignmentGenerations.Clear();
        if (_writeDiagnostics)
        {
            WriteOnStartSnapshot(gameInfo, data, pingResponse, observation, playerId, opponentId);
            Sc2Diagnostics.WriteTerrainCalibration(gameInfo);
        }
        if (_passiveBaseline || _writeDiagnostics)
            _baselineRecorder.Start();
        _constructionSiteSafety.Reset();
        _playerId = playerId;
        _studioMapName = gameInfo?.MapName ?? string.Empty;
        var playerInfo = gameInfo?.PlayerInfo?.FirstOrDefault(player => player.PlayerId == playerId);
        _actualRace = playerInfo?.RaceActual ?? Race.Random;
        _doctrineRuntimePlan = null;
        _doctrineEventDispatcher = null;
        _doctrineObservationBaselineEstablished = false;
        _doctrineEnemyForceConcernActive = false;
        _doctrineVisibleEnemyTags.Clear();
        _doctrineVisibleFriendlyTags.Clear();
        _productionDemands.Clear();
        if (_doctrineDefinition is not null)
        {
            var opponentRaces = gameInfo?.PlayerInfo?
                .Where(player => player.PlayerId != playerId)
                .Select(player => player.RaceActual)
                .ToArray() ?? Array.Empty<Race>();
            var opponentRace = BotDoctrineMatchIdentity.ResolveSingleOpponentRace(opponentRaces);
            _doctrineRuntimePlan = BotDoctrineRuntimeResolver.Resolve(
                _doctrineDefinition, _actualRace, opponentRace, _doctrineCatalog);
            _doctrineEventDispatcher = new BotDoctrineEventDispatcher(_doctrineRuntimePlan);
            Console.WriteLine(
                $"[Doctrine] Activated {_doctrineDefinition.Id}; matchup={_actualRace}-vs-{opponentRace}; " +
                $"controllers={_doctrineRuntimePlan.Controllers.Count}; methods={_doctrineRuntimePlan.Methods.Count}.");
        }
        _openingBuilder.StartMatchClock();
        _studioEvents.Publish("lifecycle", "match.started", "info", observation?.Observation?.GameLoop ?? 0,
            $"map={_studioMapName};actualRace={_actualRace};configuredMode={_definition.ModeId}");
        _lastUnitSnapshotGameLoop = 0;
        if (_writeDiagnostics)
        {
            Console.WriteLine($"[Diagnostics] Capture directory: {Sc2Diagnostics.OutputDirectory} (override with SINGULARITYBOT_DIAGNOSTICS_DIR).");
            if (_actualRace == Race.Terran)
            {
                _openingTrace.Start(Sc2Diagnostics.OutputDirectory);
                _workerRouteTrace.Start(Sc2Diagnostics.OutputDirectory, _studioMapName,
                    _definition.Id, _definition.ModeId);
            }
            _binaryTrace.Start(Sc2Diagnostics.OutputDirectory);
        }
        _unsupportedRaceLogged = false;
        _activeRaceModule = _raceModules.TryResolve(_actualRace, out var selectedRaceModule)
            ? selectedRaceModule
            : null;
        _activeMode = _botModes.TryResolveForMatch(
            new BotModeSelection(_definition.ModeId), _actualRace, out var selectedMode, out var modeError)
            ? selectedMode
            : null;
        Console.WriteLine($"[RaceComposition] Player {playerId}: requested={playerInfo?.RaceRequested.ToString() ?? "unknown"}, actual={_actualRace}.");
        if (_activeRaceModule is null)
            Console.WriteLine($"[RaceComposition] FAIL-CLOSED: no registered module for actual race {_actualRace}.");
        else
            Console.WriteLine($"[RaceComposition] Selected {_activeRaceModule.Id}; mode={_activeRaceModule.ExecutionMode}; capabilities={string.Join(",", _activeRaceModule.Capabilities)}. {_activeRaceModule.Status}");
        if (_activeMode is null)
            Console.WriteLine($"[BotMode] FAIL-CLOSED: configured mode '{_definition.ModeId}' is invalid for actual race {_actualRace}: {modeError}");
        else
            Console.WriteLine($"[BotMode] Selected {_activeMode.Name} ({_activeMode.Id}); primary={_activeMode.PrimaryUnit}; executable={_activeMode.CanIssueGameplayActions}. {_activeMode.Status}");
        if (_actualRace == Race.Terran)
        {
            Terran.Commander.Scouting.Reset(_advisorJobBoard);
            _marineRally.Reset();
        }
        _gameData = Sc2GameDataCatalog.Create(data);
        _zergExpansionScout = _actualRace == Race.Zerg && _gameData.MoveAbilityId is > 0
            ? new ZergExpansionScoutController(_gameData.MoveAbilityId.Value)
            : null;
        _zergOverlordCreepScreen = _actualRace == Race.Zerg &&
            _gameData.MoveAbilityId is > 0 && _gameData.GenerateCreepAbilityId is > 0
                ? new ZergOverlordCreepScreenController(
                    _gameData.MoveAbilityId.Value, _gameData.GenerateCreepAbilityId.Value)
                : null;
        _zergExtractor = null;
        _zergHatcheryExpansion = null;
        ResetQueenInjectController();
        var injectAbilityId = _gameData.QueenInjectAbilityId;
        var injectBuffId = _gameData.QueenInjectBuffId;
        if (_actualRace == Race.Zerg &&
            _gameData.TryGetUniqueUnit("Queen", out _) &&
            injectAbilityId is > 0 && injectBuffId is > 0 &&
            _gameData.AbilitiesById.TryGetValue(injectAbilityId.Value, out var injectFacts) &&
            injectFacts.Target == AbilityData.Types.Target.Unit)
        {
            _zergQueenInject = new ZergQueenInjectController(
                injectAbilityId.Value, injectBuffId.Value);
            Console.WriteLine("[ZergQueenInject] Enabled: authoritative Inject command and timer buff resolved.");
        }
        else if (_actualRace == Race.Zerg)
        {
            Console.WriteLine("[ZergQueenInject] FAIL-CLOSED: Queen unit, unique Inject ability, target metadata, or Inject buff is unavailable.");
        }
        _zergTownHallReservations = _actualRace == Race.Zerg
            ? new ZergTownHallFootprintReservations()
            : null;
        _zergExpansionQueryInFlight = false;
        _zergExpansionReservedBuilderTag = 0;
        _lastZergExpansionState = null;
        _zergExtractorReservedBuilderTag = 0;
        if (_actualRace == Race.Zerg &&
            _gameData.TryGetUniqueUnit("Drone", out var extractorDroneFacts) &&
            _gameData.TryGetUniqueUnit("Extractor", out var extractorFacts) &&
            _gameData.TryGetAbility(extractorFacts.AbilityId, out var extractorBuildAbility) &&
            extractorBuildAbility.IsBuilding)
        {
            var interruptibleGatherAbilityIds = _gameData.FindAbilities("Harvest_Gather")
                .Concat(_gameData.FindAbilities("Harvest_Return"))
                .Where(ability => ability.LinkIndex == 0)
                .Select(ability => ability.AbilityId)
                .Where(abilityId => abilityId > 0)
                .ToHashSet();
            _zergExtractor = new ZergExtractorController(
                extractorDroneFacts, extractorFacts, extractorBuildAbility,
                interruptibleGatherAbilityIds);
        }
        else if (_actualRace == Race.Zerg)
        {
            Console.WriteLine("[ZergExtractor] FAIL-CLOSED: authoritative Drone, Extractor, or Extractor build ability data is unavailable.");
        }
        if (_actualRace == Race.Zerg &&
            _gameData.MoveAbilityId is > 0 &&
            _gameData.TryGetUniqueUnit("Drone", out var expansionDroneFacts) &&
            _gameData.TryGetUniqueUnit("Hatchery", out var expansionHatcheryFacts) &&
            _gameData.TryGetAbility(expansionHatcheryFacts.AbilityId, out var expansionBuildAbility) &&
            expansionBuildAbility.IsBuilding)
        {
            var expansionInterruptibleGatherAbilityIds = _gameData.FindAbilities("Harvest_Gather")
                .Concat(_gameData.FindAbilities("Harvest_Return"))
                .Where(ability => ability.LinkIndex == 0)
                .Select(ability => ability.AbilityId)
                .Where(abilityId => abilityId > 0)
                .ToHashSet();
            _zergHatcheryExpansion = new ZergHatcheryExpansionController(
                expansionDroneFacts, expansionHatcheryFacts, expansionBuildAbility,
                _gameData.MoveAbilityId.Value, expansionInterruptibleGatherAbilityIds);
        }
        else if (_actualRace == Race.Zerg)
        {
            Console.WriteLine("[ZergExpansion] FAIL-CLOSED: authoritative Drone, Hatchery, build ability, or Move ability data is unavailable.");
        }
        if (_compositionGoal is not null)
        {
            var compositionErrors = CompositionGoalDemandProjector.Apply(
                _compositionGoal, _gameData, _productionDemands, _compositionGoalPriority);
            if (compositionErrors.Count > 0)
                Console.WriteLine($"[CompositionGoal] Production demand projection rejected: {string.Join(" ", compositionErrors)}");
        }
        if (_actualRace == Race.Terran)
            _terranUpgrades.Initialize(data);
        _constructionAbilityIds = _gameData.AbilitiesById.Values
            .Where(ability => ability.IsBuilding)
            .Select(ability => ability.AbilityId)
            .ToHashSet();
        _activeProductionProfile = null;
        _activeOpener = null;
        _activeOpenerSubmittedActions = Array.Empty<SC2APIProtocol.Action>();
        if (_activeMode is not null && _raceProductionProfiles.TryResolveGameData(
            _activeMode.Id, _actualRace, _gameData,
            out var productionProfile, out var targetFacts, out var producerFacts, out var productionError))
        {
            _activeProductionProfile = productionProfile;
            Console.WriteLine($"[RaceProduction] Resolved mode={productionProfile.ModeId}; target={targetFacts.Name} ability={targetFacts.AbilityId} mineral={targetFacts.MineralCost} gas={targetFacts.VespeneCost} food={targetFacts.FoodRequired}; producer={producerFacts.Name}; prerequisites={string.Join(",", productionProfile.RequiredCompletedUnits)}; poweredProducerRequired={productionProfile.RequiresPoweredProducer}. {productionProfile.Status}");
        }
        else if (_activeMode is not null && _raceProductionProfiles.TryResolve(_activeMode.Id, out _))
        {
            _raceProductionProfiles.TryResolveGameData(
                _activeMode.Id, _actualRace, _gameData,
                out _, out _, out _, out var profileError);
            Console.WriteLine($"[RaceProduction] FAIL-CLOSED: mode={_activeMode.Id}; {profileError}");
        }
        if (_activeMode is not null && _openingCatalog.TryCreate(_activeMode.Id, out var opener))
        {
            var openingContext = new OpeningContext(
                _actualRace, _activeMode, _gameData, _activeProductionProfile);
            if (opener.Initialize(openingContext, out var openingError))
            {
                _activeOpener = opener;
                Console.WriteLine($"[Opening] Initialized opener={opener.ModeId}; state={opener.State}.");
            }
            else
            {
                Console.WriteLine($"[Opening] FAIL-CLOSED: opener={opener.ModeId}; {openingError}");
            }
        }
        if (_militaryPlan is not null)
        {
            var militaryRuntime = new MilitaryPlanRuntime();
            var militaryErrors = militaryRuntime.AddPlan(_militaryPlan);
            if (militaryErrors.Count == 0)
                _militaryPlanRuntime = militaryRuntime;
            else
                Console.WriteLine("[Military] Configured plan could not be restored: " + string.Join(" ", militaryErrors));
            foreach (var operation in _militaryPlan.Operations)
                _militaryTranslator.Reset(operation.Id);
            _militaryOperationDiagnostics.Clear();
            _militaryActionResultMappings.Clear();
        }
        _combatWeapons = CombatWeaponProfile.FromCatalog(_gameData);

        if (Sc2SpatialTerrainFactory.TryCreate(gameInfo, out var spatialTerrain))
        {
            SpatialTerrain = spatialTerrain;
            Console.WriteLine($"[Spatial] Terrain layers: pathing={spatialTerrain.Pathing != null}, placement={spatialTerrain.Placement != null}, height={spatialTerrain.TerrainHeight != null}.");
        }
        else
        {
            SpatialTerrain = null;
            Console.WriteLine("[Spatial] SC2 terrain image layers unavailable or invalid; terrain-dependent reasoning remains disabled.");
        }

        PathingTopology = SpatialTerrain?.Pathing is not null
            ? SpatialTopology.Build(SpatialTerrain)
            : null;
        if (PathingTopology is not null)
        {
            Console.WriteLine($"[Spatial] Pathing topology: {PathingTopology.Regions.Count} connected walkable regions.");
            var heightTransitions = PathingTopology.GetHeightTransitions();
            Console.WriteLine($"[Spatial] Traversable height transitions (adjacent pathable cells, delta >= 2): {heightTransitions.Count}.");
            foreach (var transition in heightTransitions.Take(8))
                Console.WriteLine($"[Spatial] Height step {transition.FirstHeight}->{transition.SecondHeight} at ({transition.Midpoint.X:F1},{transition.Midpoint.Y:F1}); delta={transition.HeightDelta}.");
        }

        if (SpatialMapFactory.TryCreate(gameInfo, observation, out var spatialMap))
        {
            SpatialMap = spatialMap;
            SpatialIntelligence = new SpatialIntelligence(spatialMap);
            Console.WriteLine($"[Spatial] {gameInfo.MapName}: bounds=({spatialMap.Bounds.MinX},{spatialMap.Bounds.MinY})-({spatialMap.Bounds.MaxX},{spatialMap.Bounds.MaxY}), center=({spatialMap.Center.X:F1},{spatialMap.Center.Y:F1}), sectors={spatialMap.Sectors.Count}.");
            var spawn = spatialMap.SpawnState;
            var enemyStartText = spawn.ResolvedEnemyStart is MapPoint enemyStart
                ? $"({enemyStart.X:F1},{enemyStart.Y:F1})"
                : $"unresolved ({spawn.OpponentCandidates.Count} candidate(s))";
            Console.WriteLine($"[Spatial] Friendly start=({spawn.FriendlyStart.X:F1},{spawn.FriendlyStart.Y:F1}); enemy start={enemyStartText}; SC2 start candidates={spawn.Candidates.Count}.");
        }
        else
        {
            SpatialMap = null;
            SpatialIntelligence = null;
            Console.WriteLine($"[Spatial] Map geometry unresolved for {gameInfo?.MapName ?? "unknown map"}; the bot needs valid playable bounds, a visible starting town hall, and one or two start locations.");
        }

        if (!_behaviorCatalogRegistered)
        {
            UnitBehaviorCatalog.Register();
            BuildingBehaviorRuntime.RegisterDefinitions();
            FsmApi.Create.CreateInstance("SingularityBot.GameState", _gameState, UnitBehaviorCatalog.StrategyProcessingGroup);
            _behaviorCatalogRegistered = true;
        }

        // Rebuild match-scoped production composition after the shared FSM
        // definitions are registered. The live coordinator handoff is deliberately
        // limited to the non-opening Terran Marine lane; other lanes retain legacy ownership.
        _productionPlanSession = new ProductionPlanSession(_raceProductionProfiles);

        Console.WriteLine($"[Runtime] SC2 game data: units={_gameData.UnitNames.Count}, buffs={_gameData.BuffNames.Count}, smart={_gameData.SmartAbilityId?.ToString() ?? "unavailable"}, spray={_gameData.SprayAbilityId?.ToString() ?? "unavailable"}, generate-creep={_gameData.GenerateCreepAbilityId?.ToString() ?? "unavailable"}, rally-workers={_gameData.RallyWorkersAbilityId?.ToString() ?? "unavailable"}, train-SCV={_gameData.ScvTrainAbilityId?.ToString() ?? "unavailable"} (minerals={_gameData.ScvMineralCost}, supply={_gameData.ScvFoodRequired}), move={_gameData.MoveAbilityId?.ToString() ?? "unavailable"}, build-Depot={_gameData.SupplyDepotBuildAbilityId?.ToString() ?? "unavailable"} (minerals={_gameData.SupplyDepotMineralCost}), build-Barracks={_gameData.BarracksBuildAbilityId?.ToString() ?? "unavailable"} (minerals={_gameData.BarracksMineralCost}), train-Marine={_gameData.MarineTrainAbilityId?.ToString() ?? "unavailable"} (minerals={_gameData.MarineMineralCost}, supply={_gameData.MarineFoodRequired}).");
    }

    /// <summary>
    /// Persists the complete protocol payload supplied to OnStart so map and
    /// game-data assumptions can be checked against the authoritative inputs.
    /// </summary>
    private static void WriteOnStartSnapshot(
        ResponseGameInfo gameInfo,
        ResponseData data,
        ResponsePing pingResponse,
        ResponseObservation observation,
        uint playerId,
        string opponentId)
    {
        try
        {
            var snapshot = new JsonObject
            {
                ["capturedAtUtc"] = DateTime.UtcNow.ToString("O"),
                ["playerId"] = playerId,
                ["opponentId"] = opponentId,
                ["gameInfo"] = SerializeProtocolMessage(gameInfo),
                ["data"] = SerializeProtocolMessage(data),
                ["pingResponse"] = SerializeProtocolMessage(pingResponse),
                ["initialObservation"] = SerializeProtocolMessage(observation)
            };

            var diagnosticsDirectory = Sc2Diagnostics.OutputDirectory;
            Directory.CreateDirectory(diagnosticsDirectory);

            var fileName = $"on-start-{DateTime.UtcNow:yyyyMMddTHHmmssfffZ}.json";
            var path = Path.Combine(diagnosticsDirectory, fileName);
            File.WriteAllText(path, snapshot.ToJsonString(new JsonSerializerOptions
            {
                WriteIndented = true
            }));

            Console.WriteLine($"[Diagnostics] Complete OnStart protocol snapshot: {path}.");
        }
        catch (Exception exception)
        {
            // Diagnostics must never prevent the bot from entering the match.
            Console.WriteLine($"[Diagnostics] Could not serialize OnStart protocol inputs: {exception.Message}");
        }
    }

    private static JsonNode SerializeProtocolMessage(IMessage message)
    {
        return message == null ? null : JsonNode.Parse(JsonFormatter.Default.Format(message));
    }

    public IEnumerable<SC2APIProtocol.Action> OnFrame(ResponseObservation observation)
    {
        if (_passiveBaseline)
        {
            var baselineObservation = Sc2ObservationNormalizer.Normalize(
                observation,
                _playerId,
                _gameData.UnitNames,
                _gameData.BuffNames);
            _unitObservationMemory.Synchronize(baselineObservation);
            _baselineRecorder.Record(baselineObservation);
            PublishStudioSnapshot(baselineObservation, "running");
            return Array.Empty<SC2APIProtocol.Action>();
        }

        // An initialized opener is an explicit executable capability. Experimental
        // opener modules own only that bounded path: once observation proves completion,
        // they return to fail-closed mode rather than entering the Terran legacy host.
        // The shared host path is currently executable only for the audited Terran module.
        // The existing FSM group loop remains the sole tick owner in either path.
        // The opener owns construction/production only until its bounded target is reached.
        // Keep the Zerg host lane alive afterward so the independently routed worker,
        // extractor, scouting and creep controllers continue to reconcile observations.
        // The opener itself remains complete and emits no further opening commands.
        var openerEnabled = _activeOpener is not null &&
            string.Equals(_activeOpener.ModeId, _activeMode?.Id, StringComparison.Ordinal);
        if (!openerEnabled &&
            (_activeRaceModule is null ||
             !_activeRaceModule.CanEnterSharedHostPath ||
             !_activeRaceModule.CanIssueGameplayActions ||
             _activeMode is null || !_activeMode.CanIssueGameplayActions))
        {
            if (!_unsupportedRaceLogged)
            {
                var moduleId = _activeRaceModule?.Id ?? "unregistered";
                Console.WriteLine($"[RaceComposition] FAIL-CLOSED: race={_actualRace}, module={moduleId}, botMode={_activeMode?.Id ?? _definition.ModeId}, modeExecutable={_activeMode?.CanIssueGameplayActions.ToString() ?? "false"}; no gameplay actions will be issued.");
                _unsupportedRaceLogged = true;
            }
            if (_writeDiagnostics)
                RecordFailClosedRaceFrame(observation);
            else
            {
                var unsupportedObservation = Sc2ObservationNormalizer.Normalize(
                    observation, _playerId, _gameData.UnitNames, _gameData.BuffNames);
                _unitObservationMemory.Synchronize(unsupportedObservation);
                _lastGameLoop = unsupportedObservation.GameLoop;
                RecordIdleWorkerEvidence(unsupportedObservation);
                PublishStudioSnapshot(unsupportedObservation, "running");
            }
            return Array.Empty<SC2APIProtocol.Action>();
        }

        // DataSync starts immediately after normalization. Every later decision
        // consumes the same persistent entity registry and frame facts.
        // The Zergling opener has a smaller, audited consumer contract. The
        // composed gameplay path keeps every field required by its FSM and
        // sub-controller consumers. Diagnostic recording deliberately opts
        // back into full capture until its schema can declare its own needs.
        var observationRequirements = _writeDiagnostics
            ? ObservationRequirements.All
            : openerEnabled
                ? ObservationRequirements.Opening
                : ObservationRequirements.Gameplay;
        var normalized = Sc2ObservationNormalizer.Normalize(
            observation,
            _playerId,
            _gameData.UnitNames,
            _gameData.BuffNames,
            observationRequirements);
        _unitObservationMemory.Synchronize(normalized);
        _lastGameLoop = normalized.GameLoop;
        if (_doctrineEventDispatcher is not null)
        {
            var visible = normalized.Units
                .Where(unit => unit.IsLiveVisible && !normalized.DeadUnitTags.Contains(unit.Tag))
                .ToArray();
            var currentEnemies = visible
                .Where(unit => unit.Alliance == UnitAlliance.Enemy)
                .Select(unit => unit.Tag)
                .ToHashSet();
            var currentFriendlies = visible
                .Where(unit => unit.Alliance == UnitAlliance.Self)
                .Select(unit => unit.Tag)
                .ToHashSet();
    
            // The first complete observation establishes a baseline. Emitting every
            // already-visible unit as "new" would create false contact events at start.
            if (!_doctrineObservationBaselineEstablished)
            {
                _doctrineVisibleEnemyTags.UnionWith(currentEnemies);
                _doctrineVisibleFriendlyTags.UnionWith(currentFriendlies);
                _doctrineObservationBaselineEstablished = true;
                _doctrineEnemyForceConcernActive = currentEnemies.Count > BotProductionMethods.EnemyForceConcernThreshold;
                if (_doctrineEnemyForceConcernActive)
                {
                    _doctrineEventDispatcher.DispatchOnGameLoop(new BotDoctrineEvent(
                        "observation.enemy-force-concern",
                        $"enemy-force:{normalized.GameLoop}",
                        normalized.GameLoop,
                        new Dictionary<string, string>(StringComparer.Ordinal)
                        {
                            ["enemy.count"] = currentEnemies.Count.ToString(),
                            ["enemy.threshold"] = BotProductionMethods.EnemyForceConcernThreshold.ToString()
                        }));
                }
            }
            else
            {
                var enemyCount = currentEnemies.Count;
                if (enemyCount > BotProductionMethods.EnemyForceConcernThreshold && !_doctrineEnemyForceConcernActive)
                {
                    _doctrineEventDispatcher.DispatchOnGameLoop(new BotDoctrineEvent(
                        "observation.enemy-force-concern",
                        $"enemy-force:{normalized.GameLoop}",
                        normalized.GameLoop,
                        new Dictionary<string, string>(StringComparer.Ordinal)
                        {
                            ["enemy.count"] = enemyCount.ToString(),
                            ["enemy.threshold"] = BotProductionMethods.EnemyForceConcernThreshold.ToString()
                        }));
                }
                _doctrineEnemyForceConcernActive = enemyCount > BotProductionMethods.EnemyForceConcernThreshold;


            }
    
            foreach (var unit in visible
                .Where(unit => unit.Alliance == UnitAlliance.Enemy &&
                    !_doctrineVisibleEnemyTags.Contains(unit.Tag))
                .OrderBy(unit => unit.Tag))
            {
                _doctrineEventDispatcher.DispatchOnGameLoop(new BotDoctrineEvent(
                    "observation.enemy-spotted",
                    $"enemy:{unit.Tag}:{normalized.GameLoop}",
                    normalized.GameLoop,
                    new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["unit.tag"] = unit.Tag.ToString(),
                        ["unit.kind"] = unit.UnitKind ?? string.Empty,
                        ["unit.alliance"] = "Enemy"
                    }));
            }
    
            foreach (var unit in visible
                .Where(unit => unit.Alliance == UnitAlliance.Self &&
                    !_doctrineVisibleFriendlyTags.Contains(unit.Tag))
                .OrderBy(unit => unit.Tag))
            {
                _doctrineEventDispatcher.DispatchOnGameLoop(new BotDoctrineEvent(
                    "observation.friendly-unit-observed",
                    $"friendly:{unit.Tag}:{normalized.GameLoop}",
                    normalized.GameLoop,
                    new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["unit.tag"] = unit.Tag.ToString(),
                        ["unit.kind"] = unit.UnitKind ?? string.Empty,
                        ["unit.alliance"] = "Self"
                    }));
            }
    
            _doctrineVisibleEnemyTags.Clear();
            _doctrineVisibleEnemyTags.UnionWith(currentEnemies);
            _doctrineVisibleFriendlyTags.Clear();
            _doctrineVisibleFriendlyTags.UnionWith(currentFriendlies);
        }
        if (openerEnabled)
        {
            if (_mimicWorkersOnly && !_mimicModeAnnounced)
            {
                _mimicModeAnnounced = true;
                if (_writeDiagnostics)
                    _binaryTrace.RecordDecision(normalized.GameLoop, "MimicModeStarted",
                        "human-controls=construction,army,tactics;bot-controls=drone-overlord-production,mineral-and-gas-worker-assignments");
                Console.WriteLine("[Mimic] Human controls construction, production, army and tactics; SingularityBot manages worker assignments and gas saturation.");
            }
            // Experimental race openers remain the only construction/production
            // authority for their bounded capability, but they must not bypass
            // the shared worker economy. Allocate the opening mineral line in
            // the same planner used by Terran and Protoss, then translate those
            // reservations into immediate race-neutral gather commands.
            if (_mimicWorkersOnly && _writeDiagnostics)
            {
                foreach (var mimicEvent in _mimicObservationRecorder.Observe(
                    normalized, _gameData.StructureUnitTypeIds))
                {
                    _binaryTrace.RecordDecision(
                        normalized.GameLoop,
                        mimicEvent.Name,
                        $"unit={mimicEvent.UnitTag};{mimicEvent.Details}");
                }
            }

            var raceActions = _mimicWorkersOnly
                ? new List<SC2APIProtocol.Action>()
                : _activeOpener.Advance(normalized).ToList();
            _activeOpenerSubmittedActions = raceActions.ToArray();

            // Mimic leaves construction, production, army control and tactical
            // choices to the human. The shared worker allocator remains active;
            // its commands are limited to Drones it currently owns for mining.
            if (!_mimicWorkersOnly)
            {
                Sc2OpenerQueryDispatcher.TryDispatch(
                    _activeOpener,
                    UseHostQueryTransport,
                    query => Sc2QueryFallback.Resolve(query, _gameData, SpatialTerrain, normalized),
                    (query, response) =>
                    {
                        if (_writeDiagnostics)
                        {
                            _binaryTrace.RecordDecision(
                                normalized.GameLoop,
                                "OpenerQueryResolved",
                                $"mode={_activeOpener.ModeId};placements={query.Placements.Count};" +
                                $"success={response.Placements.Count(item => item.Result == ActionResult.Success)};" +
                                $"results={string.Join("|", response.Placements.Select(item => item.Result))}");
                        }
                    });
            }

            var openerWorkerPathingQuery = _workerAssignments.PrepareInitialPathingQuery(normalized);
            if (openerWorkerPathingQuery is not null)
            {
                var pathingResponse = Sc2QueryFallback.Resolve(
                    openerWorkerPathingQuery, _gameData, SpatialTerrain, normalized);
                _workerAssignments.OnInitialPathingQueryResult(pathingResponse);
            }

            var workerAssignments = _workerAssignments.Reconcile(normalized);
            if (_mimicWorkersOnly)
            {
                var gasWorkerActions = _zergGasWorkers.Advance(
                    normalized, workerAssignments, _workerAssignments, _gameData.SmartAbilityId);
                raceActions.AddRange(gasWorkerActions);
            }
            var raceCommandedWorkerTags = raceActions
                .Where(action => action.ActionRaw?.UnitCommand is not null)
                .SelectMany(action => action.ActionRaw.UnitCommand.UnitTags)
                .ToHashSet();
            var mineralTags = normalized.Units
                .Where(unit => unit.Alliance == UnitAlliance.Neutral &&
                    unit.IsLiveVisible && unit.HasPosition &&
                    unit.UnitKind.Contains("MineralField", StringComparison.OrdinalIgnoreCase) &&
                    !normalized.DeadUnitTags.Contains(unit.Tag))
                .Select(unit => unit.Tag)
                .ToHashSet();
            var workerIntents = workerAssignments.Values
                .Where(assignment => !raceCommandedWorkerTags.Contains(assignment.WorkerTag))
                .Where(assignment => normalized.Units.Any(worker =>
                    worker.Tag == assignment.WorkerTag &&
                    worker.Alliance == UnitAlliance.Self &&
                    worker.IsLiveVisible &&
                    (worker.UnitKind.Equals("SCV", StringComparison.OrdinalIgnoreCase) ||
                     worker.UnitKind.Equals("Probe", StringComparison.OrdinalIgnoreCase) ||
                     worker.UnitKind.Equals("Drone", StringComparison.OrdinalIgnoreCase)) &&
                    !normalized.DeadUnitTags.Contains(worker.Tag) &&
                    (!worker.HasOrders ||
                     worker.Orders.FirstOrDefault()?.TargetUnitTag is ulong targetTag &&
                     mineralTags.Contains(targetTag)) &&
                    worker.Orders.FirstOrDefault()?.TargetUnitTag != assignment.MineralTag))
                .OrderBy(assignment => assignment.WorkerTag)
                .Select(assignment => new KeyValuePair<ulong, BehaviorCommand>(
                    assignment.WorkerTag, BehaviorCommand.AssignWorkerToMinerals))
                .ToArray();
            var workerActions = Sc2ActionTranslator.Translate(
                workerIntents, normalized, _gameData.SmartAbilityId, workerAssignments);
            raceActions.AddRange(workerActions);

            // Reserve the selected Drone only after this frame's opener and
            // mineral commands have been assembled. This prevents two commands
            // from claiming the same worker in one submission batch.
            var extractorExcludedDroneTags = raceCommandedWorkerTags
                .Concat(workerActions
                    .Where(action => action.ActionRaw?.UnitCommand is not null)
                    .SelectMany(action => action.ActionRaw.UnitCommand.UnitTags))
                .Concat(normalized.Units
                    .Where(unit => unit.Alliance == UnitAlliance.Self &&
                        unit.UnitKind.Equals("Drone", StringComparison.OrdinalIgnoreCase) &&
                        _workerAssignments.IsReserved(unit.Tag))
                    .Select(unit => unit.Tag))
                .ToHashSet();
            var zergExtractorActions = !_mimicWorkersOnly
                ? _zergExtractor?.Advance(normalized, preferredBaseTag: null, excludedDroneTags: extractorExcludedDroneTags)
                    ?? Array.Empty<SC2APIProtocol.Action>()
                : Array.Empty<SC2APIProtocol.Action>();
            foreach (var extractorAction in zergExtractorActions)
            {
                var builderTag = _zergExtractor?.BuilderTag;
                if (builderTag is not ulong reservedBuilderTag)
                    continue;

                _workerAssignments.Reserve(reservedBuilderTag);
                _zergExtractorReservedBuilderTag = reservedBuilderTag;
                RegisterActionResultRoute(
                    extractorAction,
                    result =>
                    {
                        if (!result.HasValue)
                        {
                            _zergExtractor?.OnActionResult(null);
                            _workerAssignments.Unreserve(reservedBuilderTag);
                            if (_zergExtractorReservedBuilderTag == reservedBuilderTag)
                                _zergExtractorReservedBuilderTag = 0;
                            return;
                        }

                        var extractorResponse = new ResponseAction();
                        extractorResponse.Result.Add(result.Value);
                        _zergExtractor?.OnActionResult(extractorResponse);
                        if (result.Value != ActionResult.Success)
                        {
                            _workerAssignments.Unreserve(reservedBuilderTag);
                            if (_zergExtractorReservedBuilderTag == reservedBuilderTag)
                                _zergExtractorReservedBuilderTag = 0;
                        }
                    });
            }
            raceActions.AddRange(zergExtractorActions);
            if (_zergExtractorReservedBuilderTag != 0 &&
                (_zergExtractor?.BuilderTag is null || _zergExtractor.ExtractorTag is not null))
            {
                if (_zergExtractor?.ExtractorTag is not null)
                    _workerAssignments.RetireReservation(_zergExtractorReservedBuilderTag);
                // A missing/dead/morphed builder has already been retired by
                // Reconcile; do not restore a mineral route for a consumed Drone.
                _zergExtractorReservedBuilderTag = 0;
            }

            // Zerg map-intelligence owns only its scout movement lane. Its
            // action result is correlated by the exact submitted action below,
            // independently of the opener's production-result latch.
            var zergScoutActions = !_mimicWorkersOnly
                ? _zergExpansionScout?.Advance(normalized, SpatialMap)
                    ?? Array.Empty<SC2APIProtocol.Action>()
                : Array.Empty<SC2APIProtocol.Action>();
            foreach (var scoutAction in zergScoutActions)
            {
                RegisterActionResultRoute(
                    scoutAction,
                    result =>
                    {
                        if (!result.HasValue)
                        {
                            _zergExpansionScout?.OnActionResult(null);
                            return;
                        }

                        var scoutResponse = new ResponseAction();
                        scoutResponse.Result.Add(result.Value);
                        _zergExpansionScout?.OnActionResult(scoutResponse);
                    });
            }
            raceActions.AddRange(zergScoutActions);

            // Do not let the creep-screen controller issue a second command to
            // an Overlord that the scout dispatcher claimed earlier this frame.
            // Previously observed scout orders are independently respected by
            // the controller's order checks.
            var scoutClaimedUnitTags = zergScoutActions
                .Where(action => action.ActionRaw?.UnitCommand is not null)
                .SelectMany(action => action.ActionRaw.UnitCommand.UnitTags)
                .ToHashSet();
            var zergCreepScreenActions = !_mimicWorkersOnly
                ? _zergOverlordCreepScreen?.Advance(normalized, scoutClaimedUnitTags)
                    ?? Array.Empty<SC2APIProtocol.Action>()
                : Array.Empty<SC2APIProtocol.Action>();
            foreach (var creepAction in zergCreepScreenActions)
            {
                RegisterActionResultRoute(
                    creepAction,
                    result =>
                    {
                        if (!result.HasValue)
                        {
                            _zergOverlordCreepScreen?.OnActionResult(null);
                            return;
                        }

                        var creepResponse = new ResponseAction();
                        creepResponse.Result.Add(result.Value);
                        _zergOverlordCreepScreen?.OnActionResult(creepResponse);
                    });
            }
            raceActions.AddRange(zergCreepScreenActions);

            // Refresh the shared own-townhall footprint authority from live,
            // visible SC2 units before any future Queen/tumor placement consumer.
            _zergTownHallReservations?.RefreshObservedTownHalls(normalized, _gameData, SpatialTerrain?.Placement);

            // Hatchery expansion is a separate, bounded construction lane. It
            // starts only after the first-pair opener has completed, and its
            // placement response has an explicit owner so it cannot be consumed
            // as an opener or worker-pathing result.
            if (!_mimicWorkersOnly && _activeOpener.IsComplete &&
                _zergHatcheryExpansion is not null && SpatialMap is not null)
            {
                var expansionExcludedDroneTags = raceCommandedWorkerTags
                    .Concat(workerActions
                        .Where(action => action.ActionRaw?.UnitCommand is not null)
                        .SelectMany(action => action.ActionRaw.UnitCommand.UnitTags))
                    .ToHashSet();
                var expansionActions = _zergHatcheryExpansion.Advance(
                    normalized, SpatialMap, expansionExcludedDroneTags);
                var pendingExpansionSite = _zergHatcheryExpansion.ExpansionHatcheryTag is not null
                    ? null
                    : _zergHatcheryExpansion.ExpansionSite;
                Sc2AbilityFacts? reservationHatcheryBuildAbility = null;
                var hasAuthoritativeHatcheryFootprint =
                    _gameData.TryGetUniqueUnit("Hatchery", out var reservationHatcheryFacts) &&
                    _gameData.TryGetAbility(reservationHatcheryFacts.AbilityId, out reservationHatcheryBuildAbility);
                _zergTownHallReservations?.SetPendingExpansion(
                    pendingExpansionSite,
                    hasAuthoritativeHatcheryFootprint ? reservationHatcheryBuildAbility : null,
                    SpatialTerrain?.Placement);
                if (_writeDiagnostics &&
                    !string.Equals(_lastZergExpansionState, _zergHatcheryExpansion.State, StringComparison.Ordinal))
                {
                    _binaryTrace.RecordDecision(
                        normalized.GameLoop, "ZergExpansionState",
                        $"state={_zergHatcheryExpansion.State};builder={_zergHatcheryExpansion.BuilderTag?.ToString() ?? "none"};site={(_zergHatcheryExpansion.ExpansionSite is { } site ? $"{site.X:F1},{site.Y:F1}" : "none")};minerals={normalized.Minerals};gas={normalized.Vespene};workers={normalized.Units.Count(unit => unit.Alliance == UnitAlliance.Self && unit.UnitKind.Equals("Drone", StringComparison.OrdinalIgnoreCase) && unit.IsLiveVisible)}");
                    _lastZergExpansionState = _zergHatcheryExpansion.State;
                }
                var selectedBuilderTag = _zergHatcheryExpansion.HasReservedBuilder
                    ? _zergHatcheryExpansion.BuilderTag
                    : null;
                if (_zergExpansionReservedBuilderTag != 0 &&
                    _zergExpansionReservedBuilderTag != selectedBuilderTag)
                {
                    if (_zergHatcheryExpansion.IsStarted ||
                        _zergHatcheryExpansion.ExpansionHatcheryTag is not null)
                        _workerAssignments.RetireReservation(_zergExpansionReservedBuilderTag);
                    else
                        _workerAssignments.Unreserve(_zergExpansionReservedBuilderTag);
                    _zergExpansionReservedBuilderTag = 0;
                }
                if (selectedBuilderTag is ulong newlySelectedBuilderTag)
                {
                    _workerAssignments.Reserve(newlySelectedBuilderTag);
                    _zergExpansionReservedBuilderTag = newlySelectedBuilderTag;
                }
                foreach (var expansionAction in expansionActions)
                {
                    var builderTag = _zergHatcheryExpansion.BuilderTag;
                    if (builderTag is not ulong reservedBuilderTag)
                        continue;

                    RegisterActionResultRoute(
                        expansionAction,
                        result =>
                        {
                            var expansionResponse = new ResponseAction();
                            if (result.HasValue)
                                expansionResponse.Result.Add(result.Value);
                            _zergHatcheryExpansion?.OnActionResult(
                                result.HasValue ? expansionResponse : null);
                            if (result.HasValue && result.Value != ActionResult.Success)
                            {
                                _workerAssignments.Unreserve(reservedBuilderTag);
                                if (_zergExpansionReservedBuilderTag == reservedBuilderTag)
                                    _zergExpansionReservedBuilderTag = 0;
                            }
                            else if (!result.HasValue && _writeDiagnostics)
                            {
                                _binaryTrace.RecordDecision(
                                    _lastGameLoop, "ZergExpansionActionResultMissing",
                                    $"builder={reservedBuilderTag};state={_zergHatcheryExpansion?.State ?? "unavailable"};reservation=retained");
                            }
                        });
                }
                raceActions.AddRange(expansionActions);

                if (!UseHostQueryTransport && _zergHatcheryExpansion.HasPlacementQueryRequest)
                {
                    var expansionQuery = _zergHatcheryExpansion.TakeQueryRequest();
                    if (expansionQuery is not null)
                    {
                        if (UseHostQueryTransport)
                        {
                            // TakeQueryRequest() on the host boundary will own
                            // dispatch and set the response route below.
                            _zergExpansionQueryInFlight = false;
                        }
                        else
                        {
                            var expansionResponse = Sc2QueryFallback.Resolve(
                                expansionQuery, _gameData, SpatialTerrain, normalized);
                            _zergHatcheryExpansion.OnQueryResult(expansionResponse);
                        }
                    }
                }

                if (_zergExpansionReservedBuilderTag != 0 &&
                    (!_zergHatcheryExpansion.HasReservedBuilder ||
                     _zergHatcheryExpansion.ExpansionHatcheryTag is not null))
                {
                    if (_zergHatcheryExpansion.IsStarted ||
                        _zergHatcheryExpansion.ExpansionHatcheryTag is not null)
                        _workerAssignments.RetireReservation(_zergExpansionReservedBuilderTag);
                    else
                        _workerAssignments.Unreserve(_zergExpansionReservedBuilderTag);
                    _zergExpansionReservedBuilderTag = 0;
                }
            }

            // Queen Inject is an independent, buff-reconciled action lane.
            // It remains inactive until the bounded opening has completed and
            // never submits a second Inject while the prior Hatchery buff is pending.
            if (!_mimicWorkersOnly && _activeOpener.IsComplete && _zergQueenInject is not null)
            {
                // Bind callbacks to this match's controller instance as well as
                // this submission identity. A delayed result from an ended match
                // must never be delivered to a replacement controller.
                var queenInjectController = _zergQueenInject;
                var queenInjectActions = queenInjectController.Advance(normalized);
                foreach (var injectAction in queenInjectActions)
                {
                    var pendingInjectId = queenInjectController.PendingActionId;
                    RegisterActionResultRoute(injectAction, result =>
                        queenInjectController.OnActionResult(result, normalized.GameLoop, pendingInjectId));
                }
                raceActions.AddRange(queenInjectActions);
            }

            // The opener branch returns before the shared scheduler below. Its FSM
            // still belongs to ProductionProcessingGroup, so advance that group
            // exactly once here after this frame's opener observations and query
            // callbacks have updated the FSM context. Without this tick the opener
            // remains in NeedPlacement forever and never submits the approved Pool.
            FsmApi.Interaction.Update(UnitBehaviorCatalog.ProductionProcessingGroup);

            if (_writeDiagnostics)
            {
                _binaryTrace.RecordFrame(
                    normalized.GameLoop, normalized.Minerals,
                    normalized.FoodUsed, normalized.FoodCap,
                    normalized.Units.Count, raceActions.Count);
                _binaryTrace.RecordEconomySnapshot(normalized, activeBuildJobs: 0);
                _binaryTrace.RecordRaceSnapshot(
                    normalized, _actualRace, _activeMode.Id,
                    _activeOpener.State, raceActions.Count);
                if (_lastUnitSnapshotGameLoop == 0 ||
                    normalized.GameLoop >= _lastUnitSnapshotGameLoop + 8)
                {
                    _binaryTrace.RecordUnitSnapshots(normalized);
                    _lastUnitSnapshotGameLoop = normalized.GameLoop;
                }
                foreach (var action in raceActions)
                    _binaryTrace.RecordAction(normalized.GameLoop, action);
            }
            PublishStudioSnapshot(normalized, "running");
            return raceActions;
        }
        // Keep demand projection live on the shared non-opening path. FSM_API
        // owns plan lifecycles; the coordinator owns only explicitly transferred
        // lanes, while every other lane remains with its existing controller.
        _productionPlanSession?.SyncDemands(_productionDemands, _gameData, _actualRace);

        // Consume only a previously emitted, positive Marine intent at this
        // frame boundary. The opener retains the first Barracks; the legacy
        // adapter retains any already-pending producer. All other lanes remain
        // under their existing owners.
        Sc2RaceProductionTranslation coordinatorMarineTranslation = null;
        string coordinatorMarineStepId = null;
        var coordinatorMarineProducerTags = new HashSet<ulong>();
        var coordinatorMarineLaneOwnsFrame = false;
        if (_productionPlanSession is { } marineProductionSession &&
            marineProductionSession.IntentBuffer.TryPeek(
                intent => intent.Lane == ProductionLane.Units &&
                    intent.DesiredRemainingUnits > 0 &&
                    string.Equals(intent.Target, "Marine", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(intent.Producer, "Barracks", StringComparison.OrdinalIgnoreCase),
                out var marineIntent))
        {
            // A ready intent transfers this frame's Marine lane to the
            // coordinator even when preparation fails; failure stays fail-closed
            // and the buffered intent is retried on a later frame.
            coordinatorMarineLaneOwnsFrame = true;
            var matchingMarineProfiles = _raceProductionProfiles.Profiles
                .Where(profile => profile.Race == _actualRace &&
                    string.Equals(profile.TargetUnit, marineIntent.Target, StringComparison.OrdinalIgnoreCase) &&
                    profile.ProducerUnitNames.Contains(marineIntent.Producer, StringComparer.OrdinalIgnoreCase))
                .ToArray();
            var unavailableMarineProducers = new HashSet<ulong>();
            var firstBarracksTag = normalized.Units
                .Where(unit => unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                    unit.BuildProgress >= 1f &&
                    unit.UnitKind.Equals("Barracks", StringComparison.OrdinalIgnoreCase) &&
                    !normalized.DeadUnitTags.Contains(unit.Tag))
                .OrderBy(unit => unit.Tag)
                .Select(unit => (ulong?)unit.Tag)
                .FirstOrDefault();
            if (firstBarracksTag is ulong openingBarracksTag)
                unavailableMarineProducers.Add(openingBarracksTag);
            if (_barracksProduction.PendingProducerTag is ulong pendingMarineProducer)
                unavailableMarineProducers.Add(pendingMarineProducer);

            if (matchingMarineProfiles.Length == 1 &&
                marineProductionSession.ActionCoordinator.TryPrepare(
                    marineIntent,
                    matchingMarineProfiles[0].ModeId,
                    _actualRace,
                    _gameData,
                    normalized,
                    unavailableMarineProducers,
                    ProductionActionOwnership.CoordinatorExclusive,
                    hasPositivePowerEvidence: null,
                    out var preparedMarineTranslation,
                    out _))
            {
                if (marineProductionSession.SubmissionRouter.RegisterPreparedBatch(
                        marineIntent.StepId, preparedMarineTranslation))
                {
                    coordinatorMarineTranslation = preparedMarineTranslation;
                    coordinatorMarineStepId = marineIntent.StepId;
                    coordinatorMarineProducerTags.UnionWith(preparedMarineTranslation.ProducerTags);
                }
                else
                {
                    marineProductionSession.ActionCoordinator.CancelPreparedBatch(marineIntent.StepId);
                }
            }
        }

        using var executive = new ExecutiveController(normalized.GameLoop);
        RecordIdleWorkerEvidence(normalized);
        _currentStrategyEvidence = _strategyEvidenceCollector.Apply(normalized);
        var intents = new BehaviorIntentBuffer();
        KeyValuePair<ulong, BehaviorCommand>[] frameIntents = Array.Empty<KeyValuePair<ulong, BehaviorCommand>>();
        BehaviorIntent[] frameBehaviorIntents = Array.Empty<BehaviorIntent>();
        _unitBehaviors.Reconcile(normalized, intents.Add);
        executive.Advance(ExecutiveStage.ExecutiveReaction);
        _gameState.Apply(normalized);
        UpdateSpatialIntelligence(observation);
        executive.Advance(ExecutiveStage.SubControllers);
        SpatialGridSnapshot scoutingVisibilityGrid = null;
        if (SpatialMap is not null)
        {
            Sc2SpatialVisionFactory.TryCreate(observation, SpatialMap, out scoutingVisibilityGrid);
            Terran.Commander.Scouting.PublishJobs(
                normalized, SpatialMap, _combatWeapons, _advisorJobBoard,
                visibilityGrid: scoutingVisibilityGrid,
                structureUnitTypeIds: _gameData.StructureUnitTypeIds);
        }
        Sc2SpatialTerrainFactory.TryCreateVisibilityGrid(
            observation, SpatialTerrain, out var constructionVisibilityGrid);
        _constructionSiteSafety.Update(normalized, constructionVisibilityGrid, SpatialIntelligence);
        if (SpatialMap is not null)
            _compiledStrategy.ApplyGoalPolicy(_goalActionPlan, _unitBehaviors, SpatialMap);

        if (_writeDiagnostics)
            _baselineRecorder.Record(normalized);

        foreach (var actionError in observation.ActionErrors)
        {
            Console.WriteLine($"[SC2 API] Action error: unit={actionError.UnitTag}, ability={actionError.AbilityId}, result={actionError.Result}.");
            _studioEvents.Publish("diagnostic", "action.error", "warning", normalized.GameLoop,
                $"unit={actionError.UnitTag};ability={actionError.AbilityId};result={actionError.Result}");
            if (_writeDiagnostics)
            {
                _openingTrace.RecordEvent("ActionError", normalized.GameLoop,
                    $"unitTag={actionError.UnitTag};ability={actionError.AbilityId};result={actionError.Result}");
                _binaryTrace.RecordActionResult(
                    normalized.GameLoop,
                    -1,
                    unchecked((uint)actionError.AbilityId),
                    actionError.Result.ToString());
            }

            // The immutable ladder adapter does not call Bot.OnActionResult.
            // Correlate observation-level errors with the prior frame's actions
            // before the route list is cleared later in this frame.
            if (Sc2ActionErrorCorrelator.TryResolve(
                    _actionResultRoutes,
                    actionError.UnitTag,
                    actionError.AbilityId,
                    actionError.Result))
            {
                _studioEvents.Publish(
                    "action",
                    "action.error-correlated",
                    "warning",
                    normalized.GameLoop,
                    $"unitTag={actionError.UnitTag};ability={actionError.AbilityId};result={actionError.Result}");
            }
        }

        var scvTrainingOrderObserved = _gameData.ScvTrainAbilityId is > 0 && normalized.Units.Any(unit =>
            unit.Alliance == UnitAlliance.Self &&
            unit.IsLiveVisible &&
            (unit.UnitKind.Equals("CommandCenter", StringComparison.OrdinalIgnoreCase) ||
             unit.UnitKind.Equals("OrbitalCommand", StringComparison.OrdinalIgnoreCase)) &&
            unit.Orders.Any(order => order.AbilityId == _gameData.ScvTrainAbilityId.Value));
        var startingTownHall = normalized.Units
            .Where(unit => unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                !normalized.DeadUnitTags.Contains(unit.Tag) &&
                (unit.UnitKind.Equals("CommandCenter", StringComparison.OrdinalIgnoreCase) ||
                 unit.UnitKind.Equals("OrbitalCommand", StringComparison.OrdinalIgnoreCase) ||
                 unit.UnitKind.Equals("PlanetaryFortress", StringComparison.OrdinalIgnoreCase)))
            .OrderBy(unit => unit.Tag)
            .FirstOrDefault();
        var startingTownHallKind = startingTownHall?.UnitKind ?? "missing";
        if (!string.Equals(_lastStartingTownHallKind, startingTownHallKind, StringComparison.Ordinal))
        {
            Console.WriteLine($"[Orbital] OBSERVED starting town hall: tag={startingTownHall?.Tag.ToString() ?? "none"}, kind={startingTownHallKind}, loop={normalized.GameLoop}.");
            _lastStartingTownHallKind = startingTownHallKind;
        }
        if (scvTrainingOrderObserved && !_scvTrainingOrderObserved)
            Console.WriteLine("[Opening] OBSERVED: Command Center has an SCV training order.");
        _scvTrainingOrderObserved = scvTrainingOrderObserved;
        _initialScvProductionObserved |= scvTrainingOrderObserved;

        var initialWorkerPathingQuery = _workerAssignments.PrepareInitialPathingQuery(normalized);
        var assignments = _workerAssignments.Reconcile(
            normalized, Terran.Commander.Economy.Settings.MineralSaturation);
        _workerScoutCoordinator.Reconcile(
            normalized, SpatialMap, assignments, _workerAssignments, _advisorJobBoard);
        // Refresh immediately after a scout reservation so the suspended worker's
        // previous mineral assignment cannot be reapplied later in this frame.
        assignments = _workerAssignments.Reconcile(
            normalized, Terran.Commander.Economy.Settings.MineralSaturation);
        var actions = new List<SC2APIProtocol.Action>();
        _actionResultRoutes.Clear();
        IReadOnlyList<StrategicJobDecision> scoutDecisions = Array.Empty<StrategicJobDecision>();
        var plannerReservedScoutTags = new HashSet<ulong>();
        var combatExcludedScoutTags = new HashSet<ulong>();
        IReadOnlySet<ulong> combatOverrideScoutTags = new HashSet<ulong>();
        ulong? plannerReservedScoutTag = null;
        var usePlannerScoutReservation = SpatialMap is not null;
        executive.Advance(ExecutiveStage.ExecutiveReview);
        if (SpatialMap is not null)
        {
            scoutDecisions = _strategicPlanner.Evaluate(
                _advisorJobBoard, normalized.GameLoop, normalized, SpatialMap);
            plannerReservedScoutTags = scoutDecisions
                .Where(decision => decision.IsAccepted && decision.Posting.Kind == StrategicJobKind.Scout)
                .Select(decision => decision.Reservation?.UnitTag)
                .Where(tag => tag.HasValue)
                .Select(tag => tag.Value)
                .ToHashSet();
            // Preview combat decisions before committing scout movement. A scout
            // yields its movement slot when an enemy can threaten it locally or
            // the combat planner has a concrete response; distant contacts do
            // not pull the entire scouting line away from its sector sweep.
            var combatPreview = MarineCombatPlanner.Plan(
                normalized, _combatWeapons, constructionAbilityIds: _constructionAbilityIds);
            combatOverrideScoutTags = StrategicScoutCombatArbitrator.FindCombatOverrides(
                scoutDecisions, combatPreview);
            combatExcludedScoutTags.UnionWith(plannerReservedScoutTags);
            combatExcludedScoutTags.ExceptWith(combatOverrideScoutTags);

            if (combatOverrideScoutTags.Count > 0)
                scoutDecisions = scoutDecisions.Where(decision =>
                    decision.Reservation?.UnitTag is not ulong tag ||
                    !combatOverrideScoutTags.Contains(tag)).ToArray();

            plannerReservedScoutTag = plannerReservedScoutTags
                .OrderBy(tag => tag)
                .Select(tag => (ulong?)tag)
                .FirstOrDefault();

            // The strategic Scout-job executor owns movement for every reserved
            // Marine not temporarily yielded to local combat. No unit is
            // delegated to the legacy single-ramp-scout path.
            var scoutExecution = StrategicScoutActionExecutor.Execute(
                scoutDecisions, normalized, SpatialMap, _gameData, SpatialTerrain, PathingTopology);
            actions.AddRange(scoutExecution.Actions);
            if (_writeDiagnostics)
                foreach (var rejected in scoutExecution.Decisions.Where(decision => !decision.IsAccepted))
                    _openingTrace.RecordEvent("StrategicJobRejected", normalized.GameLoop,
                        $"job={rejected.Posting.Id};reason={rejected.Reason}");
        }
        var buildingAccessActions = new List<SC2APIProtocol.Action>();
        SC2APIProtocol.Action sprayAction = null;
        SC2APIProtocol.Action builderAction = null;
        SC2APIProtocol.Action marineAction = null;
        SC2APIProtocol.Action orbitalSupportAction = null;
        SC2APIProtocol.Action muleReturnAction = null;
        SC2APIProtocol.Action techStructureAction = null;
        SC2APIProtocol.Action terranAddonAction = null;
        SC2APIProtocol.Action medivacProductionAction = null;
        SC2APIProtocol.Action rosterProductionAction = null;
        SC2APIProtocol.Action upgradeResearchAction = null;
        IReadOnlyList<SC2APIProtocol.Action> terranModeActions = Array.Empty<SC2APIProtocol.Action>();
        IReadOnlyList<SC2APIProtocol.Action> medivacSupportActions = Array.Empty<SC2APIProtocol.Action>();
        SC2APIProtocol.Action secondBarracksAction = null;
        SC2APIProtocol.Action supplyDepotExpansionAction = null;
        SC2APIProtocol.Action thirdSupplyDepotPendingAction = null;
        SC2APIProtocol.Action expansionCommandCenterAction = null;
        SC2APIProtocol.Action barracksProductionAction = null;
        IReadOnlyList<SC2APIProtocol.Action> refineryActions = Array.Empty<SC2APIProtocol.Action>();
        RequestQuery sprayQuery = null;
        var allowWorkerActions = true;
        var reservedInfrastructureMinerals = 0u;
        uint reservedProductionMinerals = 0;
        // Opening production and mineral routing are independent commands: the
        // first SCV request must not suppress the starting workers' first-frame spread.
        var allowWorkerBehaviorActions = true;
        // Compute this once per frame at the enclosing scope: the Orbital morph
        // observation gates infrastructure below and must be visible outside
        // the optional worker-action block.
        var orbitalAbility = _gameData.OrbitalUpgradeAbilityId;
        var observedOrbitalCount = normalized.Units.Count(unit =>
            unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
            !normalized.DeadUnitTags.Contains(unit.Tag) &&
            (unit.UnitKind.Equals("OrbitalCommand", StringComparison.OrdinalIgnoreCase) ||
             unit.UnitKind.Equals("OrbitalCommandFlying", StringComparison.OrdinalIgnoreCase)));
        var orbitalMorphingObserved = startingTownHall is not null &&
            (startingTownHallKind.Equals("OrbitalCommand", StringComparison.OrdinalIgnoreCase) ||
             orbitalAbility is > 0 && startingTownHall.Orders.Any(order => order.AbilityId == orbitalAbility.Value));

        // Existing opening controllers are being migrated into FSM capabilities.
        // Until that migration is complete, their gates suppress competing actions,
        // but never suppress the frame's ordered FSM processing groups.
        var rallyAction = _openingRally.TryCreateAction(
            normalized,
            SpatialMap,
            _gameData,
            assignments,
            _openingBuilder.IsDispatched);
        if (rallyAction is not null) RegisterActionResultRoute(rallyAction, result => _openingRally.OnActionResult(result));
        if (rallyAction is not null)
        {
            actions.Add(rallyAction);
            // Rallying the Command Center does not conflict with explicit
            // starting-worker mineral assignments; keep first-frame routing live.
            _pendingQuery = null;
        }
        var orbitalBarracksReady = normalized.Units.Any(unit => unit.Alliance == UnitAlliance.Self &&
            unit.IsLiveVisible && unit.UnitKind.Equals("Barracks", StringComparison.OrdinalIgnoreCase) &&
            unit.BuildProgress >= 1f);
        var orbitalDepotReady = normalized.Units.Any(unit => unit.Alliance == UnitAlliance.Self &&
            unit.IsLiveVisible &&
            (unit.UnitKind.Equals("SupplyDepot", StringComparison.OrdinalIgnoreCase) ||
             unit.UnitKind.Equals("SupplyDepotLowered", StringComparison.OrdinalIgnoreCase)) &&
            unit.BuildProgress >= 1f);
        uint orbitalMineralReservation = 0;
        ulong? orbitalReservedCommandCenter = null;
        uint reservedStrategicMinerals = 0;
        uint reservedExpansionMinerals = 0;
        uint depotTwoReservedMinerals = 0;
        uint depotThreeReservedMinerals = 0;

        // Worker rally is an optimization, not a production prerequisite. If
        // the optional rally ability is unavailable or rejected, the opening
        // must still produce its first SCV and continue toward construction.
        if (allowWorkerActions)
        {
            var observedBarracks = normalized.Units.Where(unit =>
                unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                unit.UnitKind.Equals("Barracks", StringComparison.OrdinalIgnoreCase) &&
                !normalized.DeadUnitTags.Contains(unit.Tag)).ToArray();
            var secondBarracksUnderConstruction = observedBarracks.Length >= 2 &&
                observedBarracks.Any(unit => unit.BuildProgress < 1f);
            var observedDepotCount = normalized.Units.Count(unit =>
                unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                (unit.UnitKind.Equals("SupplyDepot", StringComparison.OrdinalIgnoreCase) ||
                 unit.UnitKind.Equals("SupplyDepotLowered", StringComparison.OrdinalIgnoreCase)) &&
                !normalized.DeadUnitTags.Contains(unit.Tag));
            var secondBarracksComplete = observedBarracks.Length >= 2 &&
                observedBarracks.All(unit => unit.BuildProgress >= 1f);
            var designatedAreaStreaming = _buildings.HasDesignatedCommandCenterConstructionArea &&
                _buildings.Buildings.Any(building =>
                    building.TownHallExpansionState == "StreamingCommandCenters");
            var expansionProductionEnabledForBudget = _buildings.HasDesignatedCommandCenterConstructionArea
                ? designatedAreaStreaming
                : orbitalMorphingObserved && normalized.Units.Count(unit =>
                    unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                    unit.UnitKind.Equals("Barracks", StringComparison.OrdinalIgnoreCase) &&
                    !normalized.DeadUnitTags.Contains(unit.Tag)) >= 2;
            // Reserve for each next expansion while the designated Town Hall is
            // in streaming mode. A completed cycle immediately becomes eligible
            // for the next one rather than imposing a two-town-hall ceiling.
            var expansionCommandCenterPending = expansionProductionEnabledForBudget &&
                (!_expansionCommandCenter.IsStarted || _expansionCommandCenter.IsComplete);

            var economyAdvisorFrame = new EconomyAdvisorFrame(
                expansionCommandCenterPending,
                _secondBarracks.RequiresSupplyDepot || secondBarracksUnderConstruction,
                !_openingBuilder.IsCompleted && _openingBuilder.BuilderTag is null,
                _openingBuilder.IsBuildSubmitted && !_openingMarine.IsBuildSubmitted,
                _openingMarine.BarracksComplete && normalized.Units.Any(unit =>
                    unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                    unit.UnitKind.Equals("Barracks", StringComparison.OrdinalIgnoreCase) &&
                    !unit.HasOrders && !normalized.DeadUnitTags.Contains(unit.Tag)),
                !_openingBuilder.IsBuildSubmitted && !_openingBuilder.IsCompleted);
            var economyAdvisorCosts = new EconomyAdvisorCosts(
                _gameData.CommandCenterMineralCost,
                _gameData.SupplyDepotMineralCost,
                _gameData.ScvMineralCost,
                _gameData.BarracksMineralCost,
                _gameData.MarineMineralCost);

            reservedProductionMinerals = Terran.Commander.Economy.GetReservedMinerals(
                economyAdvisorFrame, economyAdvisorCosts);

            // The expansion's own 400-mineral commitment must not be included
            // in its remaining-reserve calculation. Re-evaluate the same
            // observed opening facts with only that self-reservation removed,
            // so higher-priority Depot/SCV/Barracks commitments remain protected.
            reservedExpansionMinerals = Terran.Commander.Economy.GetReservedMinerals(
                economyAdvisorFrame with { ExpansionCommandCenterPending = false },
                economyAdvisorCosts);

            // Keep the active follow-up Depot affordable before refilling SCVs
            // or optional Marine queues. The third Depot is not represented by
            // the older advisor frame, so reserve its cost explicitly as soon
            // as Depot two is complete and until Depot three is observed complete.
            var followupDepotPending = _secondBarracks.RequiresSupplyDepot && !_thirdSupplyDepot.IsCompleted;
            if (followupDepotPending)
            {
                reservedProductionMinerals = Math.Max(
                    reservedProductionMinerals, _gameData.SupplyDepotMineralCost);
                reservedExpansionMinerals = Math.Max(
                    reservedExpansionMinerals, _gameData.SupplyDepotMineralCost);
            }

            // The Orbital and the first Refinery are strategic commitments, not
            // optional spending capacity. Include both before any follow-on build
            // or Marine controller receives its mineral budget.
            // The Orbital is the first post-Barracks mineral commitment. Do not let
            // optional Marine or follow-on infrastructure reservations starve it.
            // Reserve the Orbital from the first Barracks commitment. The
            // Command Center queue remains available only while a new SCV can
            // finish before the observed/estimated Barracks completion window.
            var townHallUpgradeReady = startingTownHall is not null &&
                _buildings.Buildings.Any(building =>
                    building.UnitTag == startingTownHall.Tag &&
                    building.TownHallUpgradeState == "UpgradeReady");
            var firstBarracks = observedBarracks.FirstOrDefault();
            var barracksFactsMatches = _gameData.FindUnits("Barracks");
            var barracksBuildMetadataLoops = barracksFactsMatches.Count == 1
                ? barracksFactsMatches[0].BuildTimeGameLoops
                : 0f;
            var scvFactsMatches = _gameData.FindUnits("SCV");
            var scvBuildMetadataLoops = scvFactsMatches.Count == 1
                ? scvFactsMatches[0].BuildTimeGameLoops
                : 0f;
            uint? barracksCompletionGameLoop = null;
            if (firstBarracks is not null && barracksBuildMetadataLoops > 0)
            {
                var remainingBuildLoops = OpeningConstructionSchedule.EstimateRemainingBuildGameLoops(
                    barracksBuildMetadataLoops, firstBarracks.BuildProgress);
                var completionLoop = (ulong)normalized.GameLoop + remainingBuildLoops;
                if (completionLoop <= uint.MaxValue)
                    barracksCompletionGameLoop = (uint)completionLoop;
            }
            else if (_openingMarine.BarracksBuildRequestGameLoop is uint barracksRequestLoop &&
                     barracksBuildMetadataLoops > 0)
            {
                // Until the structure first appears, estimate its completion
                // from the accepted request loop in the same integer game-loop domain.
                var totalBuildLoops = OpeningConstructionSchedule.EstimateRemainingBuildGameLoops(
                    barracksBuildMetadataLoops, 0f);
                var completionLoop = (ulong)barracksRequestLoop + totalBuildLoops;
                if (completionLoop <= uint.MaxValue)
                    barracksCompletionGameLoop = (uint)completionLoop;
            }

            var scvBuildTimeGameLoops = OpeningConstructionSchedule.EstimateRemainingBuildGameLoops(
                scvBuildMetadataLoops, 0f);
            // The Barracks deadline governs only the first Command Center's
            // initial Orbital handoff. Once an Orbital is observed, SCV production
            // must resume from the Orbital and any additional Command Centers.
            var firstBarracksCommitted = observedOrbitalCount == 0 &&
                (_openingMarine.IsBuildSubmitted || orbitalBarracksReady);
            var scvSchedule = Sc2OpeningProductionSchedulePlanner.Evaluate(
                normalized.GameLoop,
                firstBarracksCommitted,
                barracksCompletionGameLoop,
                scvBuildTimeGameLoops,
                (uint)Math.Ceiling(0.5d * OpeningConstructionSchedule.GameLoopsPerSecond));
            var scvQueueMustDrainForOrbital =
                Sc2OrbitalSupportController.ShouldDrainScvQueueForOrbital(
                    firstBarracksCommitted,
                    orbitalBarracksReady,
                    townHallUpgradeReady,
                    scvSchedule.IsEligible);
            orbitalReservedCommandCenter = scvQueueMustDrainForOrbital &&
                startingTownHall is not null &&
                startingTownHallKind.Equals("CommandCenter", StringComparison.OrdinalIgnoreCase)
                    ? startingTownHall.Tag
                    : null;
            var orbitalUpgradeCost = _gameData.OrbitalUpgradeMineralCost;
            // Save the Orbital's 150 minerals as soon as the Barracks build is
            // committed, but keep the Command Center producing SCVs while each
            // SCV can finish before the Barracks. Close the queue only at the
            // calculated handoff window so Orbital can start on the completion frame.
            // Preserve the Orbital's mineral cost independently of the optional
            // MULE toggle; the opening morph is mandatory after Barracks commitment.
            orbitalMineralReservation =
                firstBarracksCommitted && orbitalAbility is > 0 && orbitalUpgradeCost > 0
                    ? orbitalUpgradeCost
                    : 0u;
            var orbitalReservationReason = !firstBarracksCommitted ? "first-barracks-not-committed" :
                orbitalReservedCommandCenter is null ? "scv-production-window-open" :
                !townHallUpgradeReady ? "draining-command-center-for-orbital-handoff" :
                orbitalAbility is not > 0 ? "orbital-ability-unavailable-or-ambiguous" :
                orbitalUpgradeCost == 0 ? "orbital-cost-unavailable" :
                normalized.Minerals < orbitalUpgradeCost ? "accumulating-orbital-minerals" :
                "orbital-priority-reserved";
            var firstRefineryPending = orbitalMorphingObserved &&
                _gameData.RefineryMineralCost > 0 &&
                !normalized.Units.Any(unit => unit.Alliance == UnitAlliance.Self &&
                    unit.IsLiveVisible && unit.UnitKind.Equals("Refinery", StringComparison.OrdinalIgnoreCase) &&
                    !normalized.DeadUnitTags.Contains(unit.Tag)) &&
                normalized.Units.Any(unit => unit.Alliance == UnitAlliance.Neutral &&
                    unit.IsLiveVisible && unit.UnitKind.Contains("Geyser", StringComparison.OrdinalIgnoreCase) &&
                    !normalized.DeadUnitTags.Contains(unit.Tag));
            var firstRefineryMineralReservation = firstRefineryPending
                ? _gameData.RefineryMineralCost
                : 0u;
            reservedStrategicMinerals = (uint)Math.Min(
                uint.MaxValue,
                (ulong)orbitalMineralReservation + firstRefineryMineralReservation);
            reservedExpansionMinerals = (uint)Math.Min(
                uint.MaxValue,
                (ulong)reservedExpansionMinerals + reservedStrategicMinerals);
            reservedInfrastructureMinerals = (uint)Math.Min(
                uint.MaxValue,
                (ulong)reservedProductionMinerals + reservedStrategicMinerals);
            var reservedScvMinerals = reservedInfrastructureMinerals;

            // While building Depot two, preserve the next Depot's cost as well.
            // Once Depot two is observed complete, its own cost is released and
            // the same reserve protects Depot three instead.
            var remainingFollowupReserve = reservedProductionMinerals > _gameData.SupplyDepotMineralCost
                ? reservedProductionMinerals - _gameData.SupplyDepotMineralCost
                : 0u;
            depotTwoReservedMinerals = (uint)Math.Min(
                uint.MaxValue,
                (ulong)reservedStrategicMinerals + remainingFollowupReserve + _gameData.SupplyDepotMineralCost);
            depotThreeReservedMinerals = (uint)Math.Min(
                uint.MaxValue,
                (ulong)reservedStrategicMinerals + remainingFollowupReserve);
            var orbitalDiagnostic = $"reservation={orbitalReservedCommandCenter?.ToString() ?? "none"};reason={orbitalReservationReason};firstTag={startingTownHall?.Tag.ToString() ?? "none"};firstKind={startingTownHallKind};depot={orbitalDepotReady};barracks={orbitalBarracksReady};ability={orbitalAbility?.ToString() ?? "none"};cost={orbitalUpgradeCost};minerals={normalized.Minerals};reserved={reservedProductionMinerals};refineryReserve={firstRefineryMineralReservation};scvReserve={reservedScvMinerals};scvDeadline={barracksCompletionGameLoop?.ToString() ?? "none"};barracksFacts={barracksFactsMatches.Count};barracksBuildMetadataLoops={barracksBuildMetadataLoops:F3};scvFacts={scvFactsMatches.Count};scvBuildMetadataLoops={scvBuildMetadataLoops:F3};scvBuildLoops={scvBuildTimeGameLoops};scvHandoffLoops={(uint)Math.Ceiling(0.5d * OpeningConstructionSchedule.GameLoopsPerSecond)};scvSchedule={scvSchedule.Reason};scvLatestStart={scvSchedule.LatestSafeStartGameLoop?.ToString() ?? "none"};loop={normalized.GameLoop}";
            if (!string.Equals(_lastOrbitalDiagnostic, orbitalDiagnostic, StringComparison.Ordinal))
            {
                Console.WriteLine("[Orbital] " + orbitalDiagnostic + ".");
                _lastOrbitalDiagnostic = orbitalDiagnostic;
            }
            var productionAction = _openingProduction.TryCreateScvTrainingAction(
                normalized, _gameData, reservedScvMinerals, orbitalReservedCommandCenter,
                barracksCommitted: firstBarracksCommitted,
                barracksCompletionGameLoop: barracksCompletionGameLoop,
                scvBuildTimeGameLoops: scvBuildTimeGameLoops,
                productionHandoffBufferGameLoops: (uint)Math.Ceiling(
                    0.5d * OpeningConstructionSchedule.GameLoopsPerSecond));
            _openingProductionActionSubmitted = productionAction is not null;
            if (productionAction is not null) RegisterActionResultRoute(productionAction, result => _openingProduction.OnActionResult(result));
            var submittedScvCommand = productionAction?.ActionRaw?.UnitCommand;
            _openingTrace.RecordProductionDecision(
                normalized.GameLoop,
                normalized.Minerals,
                reservedScvMinerals,
                orbitalMineralReservation,
                orbitalReservedCommandCenter,
                firstBarracksCommitted,
                barracksCompletionGameLoop,
                scvBuildTimeGameLoops,
                (uint)Math.Ceiling(0.5d * OpeningConstructionSchedule.GameLoopsPerSecond),
                _openingProduction.LastScheduleDecision,
                productionAction is not null,
                submittedScvCommand?.UnitTags.FirstOrDefault(),
                _scvTrainingOrderObserved,
                _openingProduction.CurrentState,
                _openingProduction.LastScheduleBlockReason,
                orbitalReservationReason);
            if (productionAction is not null)
            {
                var command = productionAction.ActionRaw.UnitCommand;
                Console.WriteLine($"[Opening] Requesting first SCV: Command Center={command.UnitTags[0]}, ability={command.AbilityId}, minerals={normalized.Minerals}, supply={normalized.FoodUsed}/{normalized.FoodCap}.");
                actions.Add(productionAction);
                _pendingQuery = null;
                // SCV production uses the Command Center; construction, gas,
                // and Orbital controllers use separate units. Do not let one
                // production request suppress the rest of the opening schedule.
            }
        }
        else
        {
            _openingProductionActionSubmitted = false;
        }

        if (allowWorkerActions)
        {
            sprayQuery = _openingSpray.PrepareAbilityQuery(
                normalized,
                assignments,
                _gameData,
                _initialScvProductionObserved,
                _workerAssignments);
            sprayAction = _openingSpray.TryCreateAction(normalized, _gameData, _workerAssignments);
            if (sprayAction is not null)
            {
                if (_openingSpray.IsSmartSubmissionRequested)
                    RegisterActionResultRoute(sprayAction, result => _openingSpray.OnSmartActionResult(result, _workerAssignments));
                else
                    RegisterActionResultRoute(sprayAction, result => _openingSpray.OnSprayActionResult(result, _workerAssignments));
            }

            var supplementalWorkerTags = assignments.Values
                .Where(assignment => assignment.IsSupplementalWorker)
                .Select(assignment => assignment.WorkerTag)
                .ToHashSet();
            var constructionCrewTags = _unitBehaviors.Contexts
                .Where(context => context.IsWorker &&
                                  context.Capabilities.Contains(UnitBehaviorCatalog.ConstructionFsm) &&
                                  supplementalWorkerTags.Contains(context.UnitTag))
                .Select(context => context.UnitTag)
                .ToHashSet();

            // If the opening has not yet produced any supplemental mineral slots,
            // retain a bootstrap crew rather than blocking the first construction.
            if (constructionCrewTags.Count == 0)
            {
                constructionCrewTags = _unitBehaviors.Contexts
                    .Where(context => context.IsWorker &&
                                      context.Capabilities.Contains(UnitBehaviorCatalog.ConstructionFsm))
                    .Select(context => context.UnitTag)
                    .ToHashSet();
            }

            builderAction = _openingBuilder.TryCreateAction(
                normalized,
                SpatialMap,
                _gameData,
                _workerAssignments,
                constructionCrewTags,
                _buildJobs);
            _openingBuilderActionSubmitted = builderAction is not null;
            if (builderAction is not null) RegisterActionResultRoute(builderAction, result => _openingBuilder.OnActionResult(result, _buildJobs));
            if (builderAction is not null)
            {
                var command = builderAction.ActionRaw.UnitCommand;
                var target = command.TargetWorldSpacePos is null
                    ? "none"
                    : $"({command.TargetWorldSpacePos.X:F1},{command.TargetWorldSpacePos.Y:F1})";
                Console.WriteLine($"[Opening] Builder SCV {_openingBuilder.BuilderTag}: ability={command.AbilityId}, target={target}.");
            }

            // Refresh after a builder reservation so this frame cannot emit a
            // stale gather intent for the worker now committed to construction.
            assignments = _workerAssignments.Reconcile(normalized, allowLongDistanceMining: Terran.Commander.Economy.Settings.AllowLongDistanceMining);
            if (_openingBuilder.IsBuildSubmitted || _openingBuilder.IsCompleted)
            {
                // Stage a second SCV as soon as the Depot build is submitted.
                // It travels while the Depot completes and minerals accumulate;
                // the Barracks command itself remains gated on Depot completion
                // and the full 150-mineral cost after strategic reservations.
                // The first Marine is not allowed to consume minerals already committed to
                // the starting Command Center's Orbital morph (or higher-priority
                // infrastructure). Releasing this reserve here can spend the exact
                // 150 minerals before the independent Orbital action is submitted.
                // The advisor reserves the first Barracks as soon as the
                // Depot build starts until the Barracks order is submitted, so SCV production cannot consume its 150 minerals.
                // The reservation includes the Barracks' own cost. The controller separately
                // checks that cost before submitting the build, so exclude that
                // self-reservation while preserving the Orbital commitment.
                var firstBarracksBuildPending = _openingBuilder.IsBuildSubmitted && !_openingMarine.IsBuildSubmitted;
                var barracksActionReservedMinerals = firstBarracksBuildPending
                    ? reservedInfrastructureMinerals > _gameData.BarracksMineralCost
                        ? reservedInfrastructureMinerals - _gameData.BarracksMineralCost
                        : 0u
                    : reservedInfrastructureMinerals;
                var marineReservedMinerals = Terran.Commander.Economy.GetMarineActionReservedMinerals(
                    barracksActionReservedMinerals,
                    firstMarineReady: _openingMarine.BarracksComplete && !_openingMarine.MarineTrainingStarted,
                    firstMarineObserved: _openingMarine.MarineObserved,
                    marineMineralCost: _gameData.MarineMineralCost);
                var observedMarineCount = normalized.Units.Count(unit =>
                    unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                    unit.UnitKind.Equals("Marine", StringComparison.OrdinalIgnoreCase) &&
                    !normalized.DeadUnitTags.Contains(unit.Tag));
                uint? depotDesiredArrivalLoop = null;
                var firstDepot = _openingBuilder.Placement is MapPoint depotSite
                    ? normalized.Units
                        .Where(unit => unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                            (unit.UnitKind.Equals("SupplyDepot", StringComparison.OrdinalIgnoreCase) ||
                             unit.UnitKind.Equals("SupplyDepotLowered", StringComparison.OrdinalIgnoreCase)) &&
                            !normalized.DeadUnitTags.Contains(unit.Tag))
                        .OrderBy(unit => Math.Pow(unit.PositionX - depotSite.X, 2) + Math.Pow(unit.PositionY - depotSite.Y, 2))
                        .FirstOrDefault()
                    : null;
                if (_openingBuilder.IsCompleted)
                {
                    depotDesiredArrivalLoop = normalized.GameLoop;
                }
                else if (firstDepot is not null &&
                         _gameData.TryGetUniqueUnit("SupplyDepot", out var depotFacts) &&
                         depotFacts.BuildTimeGameLoops > 0)
                {
                    depotDesiredArrivalLoop = normalized.GameLoop +
                        OpeningConstructionSchedule.EstimateRemainingBuildGameLoops(
                            depotFacts.BuildTimeGameLoops, firstDepot.BuildProgress);
                }

                marineAction = observedMarineCount < _desiredMarineCount
                    ? _openingMarine.TryCreateAction(
                        normalized, SpatialMap, _gameData, _workerAssignments,
                        preferredBuilderTag: null,
                        buildJobs: _buildJobs,
                        reservedMinerals: marineReservedMinerals,
                        excludedBuilderTag: _openingBuilder.BuilderTag,
                        allowConstruction: _openingBuilder.IsCompleted,
                        allowBuilderStaging: depotDesiredArrivalLoop.HasValue,
                        allowMarineTraining: orbitalMorphingObserved,
                        desiredBuilderArrivalGameLoop: depotDesiredArrivalLoop,
                        mineralIncomePerGameLoop: _openingBuilder.MineralIncomePerGameLoop)
                    : null;
                _openingMarineActionSubmitted = marineAction is not null;
                if (marineAction is not null) RegisterActionResultRoute(marineAction, result => _openingMarine.OnActionResult(result));
            }
            else
            {
                _openingMarineActionSubmitted = false;
            }

            // Do not leave the original Depot SCV reserved while another worker
            // constructs the first Barracks. Recycle it immediately when it is not
            // the Barracks builder; if it is the same worker, release after handoff.
            _openingBuilder.ReleaseBuilderIfNotAssignedToBarracks(
                _workerAssignments, _openingMarine.BuilderTag);
            if (_openingMarine.BarracksComplete)
                _openingBuilder.ReleaseBuilderAfterBarracksHandoff(_workerAssignments);

            var firstBarracksObserved = normalized.Units.Any(unit =>
                unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                unit.UnitKind.Equals("Barracks", StringComparison.OrdinalIgnoreCase) &&
                !normalized.DeadUnitTags.Contains(unit.Tag));

            if (firstBarracksObserved)
            {
                // The Barracks controller itself is the timing gate: it keeps
                // every SCV mining until the next 150 minerals are available
                // after strategic reservations, then selects the nearest legal
                // worker and starts the placement trip. A fixed post-Barracks
                // delay only wastes mineral income and delays the second facility.
                secondBarracksAction = _secondBarracks.TryCreateAction(
                    normalized, SpatialMap, _gameData, _workerAssignments, constructionCrewTags, _buildJobs,
                    reservedMinerals: reservedInfrastructureMinerals);
                _secondBarracksActionSubmitted = secondBarracksAction is not null;
                if (secondBarracksAction is not null) RegisterActionResultRoute(secondBarracksAction, result => _secondBarracks.OnActionResult(result));
                assignments = _workerAssignments.Reconcile(normalized, allowLongDistanceMining: Terran.Commander.Economy.Settings.AllowLongDistanceMining);

                // Start Depot two as soon as Barracks two is observed under
                // construction, then start Depot three only after Depot two is
                // observed complete. Both builders preserve the strategic reserve.
                if (_secondBarracks.RequiresSupplyDepot && !_supplyDepotExpansion.IsCompleted)
                {
                    supplyDepotExpansionAction = _supplyDepotExpansion.TryCreateAction(
                        normalized, SpatialMap, _gameData, _workerAssignments, constructionCrewTags,
                        _buildJobs, _openingMarine.ReleasedBuilderTag, releaseBuilderOnCompletion: true,
                        reservedMinerals: depotTwoReservedMinerals);
                    _supplyDepotExpansionActionSubmitted = supplyDepotExpansionAction is not null;
                    if (supplyDepotExpansionAction is not null) RegisterActionResultRoute(supplyDepotExpansionAction, result => _supplyDepotExpansion.OnActionResult(result, _buildJobs));
                    // Keep Barracks three gated until both sequential follow-up Depots are observed complete.
                    _thirdSupplyDepotActionSubmitted = false;
                    assignments = _workerAssignments.Reconcile(normalized, allowLongDistanceMining: Terran.Commander.Economy.Settings.AllowLongDistanceMining);
                }
                else if (_secondBarracks.RequiresSupplyDepot && _supplyDepotExpansion.IsCompleted && !_thirdSupplyDepot.IsCompleted)
                {
                    // Depot two is the post-Orbital expansion Depot. Build Depot
                    // three next, reusing the released Depot-two worker when possible;
                    // the second Refinery remains gated on Depot three completing.
                    supplyDepotExpansionAction = null;
                    _thirdSupplyDepotActionSubmitted = false;
                    var thirdDepotAction = _thirdSupplyDepot.TryCreateAction(
                        normalized, SpatialMap, _gameData, _workerAssignments, constructionCrewTags,
                        _buildJobs, _supplyDepotExpansion.BuilderTag, releaseBuilderOnCompletion: true,
                        reservedMinerals: depotThreeReservedMinerals);
                    _thirdSupplyDepotActionSubmitted = thirdDepotAction is not null;
                    if (thirdDepotAction is not null) RegisterActionResultRoute(thirdDepotAction, result => _thirdSupplyDepot.OnActionResult(result, _buildJobs));
                    thirdSupplyDepotPendingAction = thirdDepotAction;
                    if (_thirdSupplyDepot.IsCompleted)
                        _secondBarracks.NotifySupplyDepotCompleted(_thirdSupplyDepot.BuilderTag);
                    assignments = _workerAssignments.Reconcile(normalized, allowLongDistanceMining: Terran.Commander.Economy.Settings.AllowLongDistanceMining);
                }
                else
                {
                    _supplyDepotExpansionActionSubmitted = false;
                    _thirdSupplyDepotActionSubmitted = false;
                }

                // The second Command Center may begin as soon as Barracks two is
                // observed under construction. Do not serialize it behind the
                // entire Barracks production-line milestone: the 400-mineral
                // expansion window is deliberately concurrent with that build.
                // The starting Orbital morph remains the hard economic gate.
                // Do not spend on the four-Barracks expansion or a second town hall
                // until SC2 has observed the starting Command Center's Orbital morph
                // order. This keeps the 150-mineral upgrade ahead of optional builds.
                var designatedAreaStreaming = _buildings.HasDesignatedCommandCenterConstructionArea &&
                    _buildings.Buildings.Any(building =>
                        building.TownHallExpansionState == "StreamingCommandCenters");
                var expansionProductionEnabled = _buildings.HasDesignatedCommandCenterConstructionArea
                    ? designatedAreaStreaming
                    : orbitalMorphingObserved && normalized.Units.Count(unit =>
                    unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                    unit.UnitKind.Equals("Barracks", StringComparison.OrdinalIgnoreCase) &&
                    !normalized.DeadUnitTags.Contains(unit.Tag)) >= 2;
                if (expansionProductionEnabled)
                {
                    expansionCommandCenterAction = _expansionCommandCenter.TryCreateAction(
                        normalized, SpatialMap, _gameData, _workerAssignments, constructionCrewTags,
                        _buildJobs, _secondBarracks.PreferredBuilderTag,
                        _buildings.DesignatedCommandCenterConstructionAreaCenter,
                        _buildings.DesignatedCommandCenterConstructionAreaRadius,
                        reservedExpansionMinerals);
                    _expansionCommandCenterActionSubmitted = expansionCommandCenterAction is not null;
                    if (expansionCommandCenterAction is not null) RegisterActionResultRoute(expansionCommandCenterAction, result => _expansionCommandCenter.OnActionResult(result, _lastGameLoop));
                    if (_expansionCommandCenter.IsStarted)
                        _secondBarracks.NotifyCommandCenterStarted();
                    assignments = _workerAssignments.Reconcile(normalized, allowLongDistanceMining: Terran.Commander.Economy.Settings.AllowLongDistanceMining);
                }
                else
                {
                    _expansionCommandCenterActionSubmitted = false;
                }
            }
            else
            {
                _secondBarracksActionSubmitted = false;
                _supplyDepotExpansionActionSubmitted = false;
                _thirdSupplyDepotActionSubmitted = false;
            }

            // The Command Center FSM is authoritative: exactly one completed
            // Barracks, a completed Depot, no SCV training order, and no expansion-area
            // conflict. Marine production is deliberately not an Orbital prerequisite.
            var orbitalCoordinatorBlockers = string.Join(",",
                new[] {
                    builderAction is not null ? "builder" : null
                }.Where(value => value is not null));
            // The Orbital morph is an independent Command Center action. Do not
            // suppress it because an SCV is moving/building elsewhere: doing so
            // allowed the construction worker's repeated commands to starve the
            // one-time 150-mineral upgrade indefinitely. The controller still
            // verifies the observed Depot/Barracks prerequisites and SCV queue.
            var orbitalUnitFactsAvailable = _gameData.TryGetUniqueUnit("OrbitalCommand", out var orbitalDemandFacts);
            var orbitalMorphAlreadyStarted = _gameData.OrbitalUpgradeAbilityId is uint orbitalMorphAbility &&
                normalized.Units.Any(unit => unit.Alliance == UnitAlliance.Self &&
                    unit.IsLiveVisible && unit.Orders.Any(order => order.AbilityId == orbitalMorphAbility));
            var completedBarracksForOrbital = normalized.Units.Any(unit =>
                unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                !normalized.DeadUnitTags.Contains(unit.Tag) &&
                unit.UnitKind.Equals("Barracks", StringComparison.OrdinalIgnoreCase) &&
                unit.BuildProgress >= 1f);
            var hasOrbitalDemand = orbitalUnitFactsAvailable &&
                _productionDemands.TryGet(orbitalDemandFacts.UnitId, out var existingOrbitalDemand) &&
                existingOrbitalDemand.DesiredCount > 0;
            if (_actualRace == Race.Terran && completedBarracksForOrbital &&
                observedOrbitalCount == 0 && !orbitalMorphAlreadyStarted &&
                orbitalUnitFactsAvailable && !hasOrbitalDemand &&
                _productionDemands.AddSourceOnce(
                    "infrastructure:orbital-command-recovery",
                    "completed-barracks-recovery",
                    orbitalDemandFacts, 1, priority: 95))
            {
                Console.WriteLine(
                    $"[ProductionDemand] Completed Barracks has no Orbital Command; recovery demand added " +
                    $"(unitType={orbitalDemandFacts.UnitId}, priority=95, loop={normalized.GameLoop}).");
            }

            var orbitalDemandOutstanding = orbitalUnitFactsAvailable &&
                _productionDemands.TryGet(orbitalDemandFacts.UnitId, out var orbitalDemand) &&
                orbitalDemand.DesiredCount > observedOrbitalCount;
            orbitalSupportAction = _orbitalSupport.TryCreateAction(
                normalized, _gameData,
                // The first starting-base Orbital is mandatory once demand exists;
                // do not couple its morph to the optional MULE economy setting.
                // The reservation is the scheduler's explicit signal that the
                // SCV queue must drain. Do not race an otherwise-eligible SCV
                // submission against the Orbital morph on the same Command Center.
                allowOrbitalUpgrade: Sc2OrbitalSupportController.IsUpgradeAdmitted(
                    orbitalDemandOutstanding,
                    startingTownHall?.Tag,
                    orbitalReservedCommandCenter),
                permittedCommandCenterTag: startingTownHall?.Tag,
                // MULE deployment is an explicit opening invariant: never reserve
                // Orbital energy for scans or let a configurable economy toggle
                // suppress a Call Down once 50 energy is available.
                reservedOrbitalTags: null,
                reservedEnergyForScan: 0,
                allowMules: true);
            _orbitalSupportActionSubmitted = orbitalSupportAction is not null;
            _submittedOrbitalSupportAction = orbitalSupportAction;
            if (orbitalSupportAction is not null) RegisterActionResultRoute(orbitalSupportAction, result => _orbitalSupport.OnActionResult(result));
            var orbitalControllerDiagnostic =
                $"demand={orbitalDemandOutstanding};morph={_orbitalSupport.LastOrbitalUpgradeDecision};" +
                $"mule={_orbitalSupport.LastMuleDecision};loop={normalized.GameLoop}";
            if (!string.Equals(_lastOrbitalControllerDiagnostic, orbitalControllerDiagnostic, StringComparison.Ordinal))
            {
                Console.WriteLine("[Orbital] controller=" + orbitalControllerDiagnostic + ".");
                _lastOrbitalControllerDiagnostic = orbitalControllerDiagnostic;
            }
            if (orbitalSupportAction is not null)
            {
                var command = orbitalSupportAction.ActionRaw.UnitCommand;
                if (_gameData.OrbitalUpgradeAbilityId is uint orbitalId &&
                    command.AbilityId == checked((int)orbitalId))
                {
                    Console.WriteLine($"[Orbital] MORPH SUBMIT: unit={string.Join(",", command.UnitTags)}, minerals={normalized.Minerals}, reserved={reservedInfrastructureMinerals}, loop={normalized.GameLoop}.");
                }
                else if (_gameData.MuleCallDownAbilityId is uint muleId &&
                    command.AbilityId == checked((int)muleId))
                {
                    Console.WriteLine($"[MULE] CALLDOWN SUBMIT: orbital={string.Join(",", command.UnitTags)}, mineralTarget={command.TargetUnitTag}, energyAvailable={normalized.Units.FirstOrDefault(unit => unit.Tag == command.UnitTags[0])?.Energy}, loop={normalized.GameLoop}.");
                }
                else
                {
                    Console.WriteLine($"[Orbital] UNKNOWN ACTION SUBMIT: unit={string.Join(",", command.UnitTags)}, ability={command.AbilityId}, loop={normalized.GameLoop}.");
                }
            }

            // Temporary MULEs are redirected before their observed lifetime
            // becomes shorter than the estimated return trip plus safety margin.
            muleReturnAction = _muleLifetime.TryCreateAction(normalized, _gameData);
            if (muleReturnAction is not null)
            {
                var command = muleReturnAction.ActionRaw.UnitCommand;
                Console.WriteLine($"[MULE] RETURN: {_muleLifetime.LastReturnDiagnostic};loop={normalized.GameLoop}.");
            }

            // Gas infrastructure starts only after the starting Orbital morph
            // order is observed. Each geyser owns an independent FSM; construction
            // targets the geyser unit tag and completed Refineries receive up to three SCVs.
            var friendlyTownHallCount = normalized.Units.Count(unit =>
                unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                !normalized.DeadUnitTags.Contains(unit.Tag) &&
                unit.BuildProgress >= 1f &&
                (unit.UnitKind.Equals("CommandCenter", StringComparison.OrdinalIgnoreCase) ||
                 unit.UnitKind.Equals("OrbitalCommand", StringComparison.OrdinalIgnoreCase) ||
                 unit.UnitKind.Equals("PlanetaryFortress", StringComparison.OrdinalIgnoreCase)));
            var completedRefineryCount = normalized.Units.Count(unit =>
                unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                !normalized.DeadUnitTags.Contains(unit.Tag) &&
                unit.UnitKind.Equals("Refinery", StringComparison.OrdinalIgnoreCase));
            var refineryUnderConstruction = normalized.Units.Any(unit =>
                unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                unit.UnitKind.Equals("Refinery", StringComparison.OrdinalIgnoreCase) &&
                unit.BuildProgress < 1f && !normalized.DeadUnitTags.Contains(unit.Tag));
            // Refineries are unlocked only after SC2 exposes the starting
            // Command Center's Orbital morph order. The third Supply Depot must
            // be complete before the second geyser is taken.
            var refineryConstructionAllowed = Sc2RefineryProgressionPolicy.ShouldConstruct(
                orbitalBarracksReady,
                orbitalMorphingObserved,
                completedRefineryCount,
                _thirdSupplyDepot.IsCompleted,
                refineryUnderConstruction);
            refineryActions = _refineries.ReconcileAndCreateActions(
                normalized, _gameData, _workerAssignments, constructionCrewTags,
                allowConstruction: refineryConstructionAllowed,
                reservedMinerals: orbitalMineralReservation);
            assignments = _workerAssignments.Reconcile(normalized, allowLongDistanceMining: Terran.Commander.Economy.Settings.AllowLongDistanceMining);

            // Secondary Barracks remain idle until the starting Orbital morph is
            // observed; the opening objective is early Orbital energy, not Marines.
            if (orbitalSupportAction is null && secondBarracksAction is null &&
                expansionCommandCenterAction is null && builderAction is null &&
                marineAction is null && sprayAction is null)
            {
                barracksProductionAction = _barracksProduction.TryCreateMarineTrainingAction(
                    normalized, _gameData, _buildJobs,
                    (uint)Math.Min(
                        uint.MaxValue,
                        (ulong)reservedInfrastructureMinerals +
                        (_productionPlanSession?.ActionCoordinator.ReservedMinerals ?? 0UL)),
                    desiredMarineCount: _desiredMarineCount,
                    excludedProducerTags: coordinatorMarineProducerTags,
                    suppressNewMarineSubmission: coordinatorMarineLaneOwnsFrame);
                _barracksProductionActionSubmitted = barracksProductionAction is not null;
                if (barracksProductionAction is not null) RegisterActionResultRoute(barracksProductionAction, result => _barracksProduction.OnActionResult(result, _buildJobs));
            }
            else
            {
                _barracksProductionActionSubmitted = false;
            }

            var techConstructionAllowed = _actualRace == Race.Terran && orbitalMorphingObserved &&
                builderAction is null && marineAction is null && secondBarracksAction is null &&
                supplyDepotExpansionAction is null && thirdSupplyDepotPendingAction is null &&
                expansionCommandCenterAction is null && refineryActions.Count == 0 &&
                barracksProductionAction is null && orbitalSupportAction is null && muleReturnAction is null;
            techStructureAction = _techStructures.TryCreateAction(
                normalized, SpatialMap, _gameData, _workerAssignments,
                reservedMinerals: reservedInfrastructureMinerals,
                allowConstruction: techConstructionAllowed,
                allowThirdBarracks: _secondBarracks.IsComplete);
            if (techStructureAction is not null)
                RegisterActionResultRoute(techStructureAction,
                    result => _techStructures.OnActionResult(techStructureAction, result));
            var techStructurePlacementQuery = _techStructures.TakePlacementQuery();
            if (techStructureAction is null && barracksProductionAction is null &&
                marineAction is null && orbitalSupportAction is null && muleReturnAction is null &&
                builderAction is null && secondBarracksAction is null &&
                supplyDepotExpansionAction is null && thirdSupplyDepotPendingAction is null &&
                expansionCommandCenterAction is null && refineryActions.Count == 0)
            {
                terranAddonAction = _terranAddons.TryCreateAction(
                    normalized, observation, _gameData, reservedMinerals: reservedInfrastructureMinerals);
                if (terranAddonAction is not null)
                    RegisterActionResultRoute(terranAddonAction,
                        result => _terranAddons.OnActionResult(terranAddonAction, result));
                if (terranAddonAction is not null)
                    Console.WriteLine($"[TerranAddon] {_terranAddons.LastDecision};loop={normalized.GameLoop}.");
            }

            var placementQuery = _openingBuilder.TakePlacementQuery(_gameData);
            var marinePlacementQuery = _openingBuilder.IsBuildSubmitted || _openingBuilder.IsCompleted
                ? _openingMarine.TakePlacementQuery(_gameData, _constructionSiteSafety, normalized.GameLoop)
                : null;
            var secondBarracksPlacementQuery = _secondBarracks.TakePlacementQuery(_gameData);
            var supplyDepotExpansionPlacementQuery = _secondBarracks.RequiresSupplyDepot && !_supplyDepotExpansion.IsCompleted
                ? _supplyDepotExpansion.TakePlacementQuery(_gameData)
                : null;
            var thirdSupplyDepotPlacementQuery = _secondBarracks.RequiresSupplyDepot && _supplyDepotExpansion.IsCompleted && !_thirdSupplyDepot.IsCompleted
                ? _thirdSupplyDepot.TakePlacementQuery(_gameData)
                : null;
            var expansionCommandCenterPlacementQuery = _secondBarracks.IsComplete && !_expansionCommandCenter.IsComplete
                ? _expansionCommandCenter.TakePlacementQuery(_gameData)
                : null;
            _openingBuilderPlacementCount = placementQuery?.Placements.Count ?? 0;
            _openingMarinePlacementCount = marinePlacementQuery?.Placements.Count ?? 0;
            _secondBarracksPlacementCount = secondBarracksPlacementQuery?.Placements.Count ?? 0;
            _supplyDepotExpansionPlacementCount = supplyDepotExpansionPlacementQuery?.Placements.Count ?? 0;
            _thirdSupplyDepotPlacementCount = thirdSupplyDepotPlacementQuery?.Placements.Count ?? 0;
            _expansionCommandCenterPlacementCount = expansionCommandCenterPlacementQuery?.Placements.Count ?? 0;
            _techStructurePlacementCount = techStructurePlacementQuery?.Placements.Count ?? 0;
            if (sprayQuery is not null || placementQuery is not null || marinePlacementQuery is not null || secondBarracksPlacementQuery is not null || supplyDepotExpansionPlacementQuery is not null || thirdSupplyDepotPlacementQuery is not null || expansionCommandCenterPlacementQuery is not null || techStructurePlacementQuery is not null)
            {
                _pendingQuery = new RequestQuery();
                if (sprayQuery is not null)
                    _pendingQuery.Abilities.Add(sprayQuery.Abilities);
                if (placementQuery is not null)
                    _pendingQuery.Placements.Add(placementQuery.Placements);
                if (marinePlacementQuery is not null)
                    _pendingQuery.Placements.Add(marinePlacementQuery.Placements);
                if (secondBarracksPlacementQuery is not null)
                    _pendingQuery.Placements.Add(secondBarracksPlacementQuery.Placements);
                if (supplyDepotExpansionPlacementQuery is not null)
                    _pendingQuery.Placements.Add(supplyDepotExpansionPlacementQuery.Placements);
                if (thirdSupplyDepotPlacementQuery is not null)
                    _pendingQuery.Placements.Add(thirdSupplyDepotPlacementQuery.Placements);
                if (expansionCommandCenterPlacementQuery is not null)
                    _pendingQuery.Placements.Add(expansionCommandCenterPlacementQuery.Placements);
                if (techStructurePlacementQuery is not null)
                    _pendingQuery.Placements.Add(techStructurePlacementQuery.Placements);
            }
            else
            {
                _pendingQuery = null;
            }
        }
        else
        {
            _openingBuilderActionSubmitted = false;
            _openingMarineActionSubmitted = false;
            _secondBarracksActionSubmitted = false;
            _supplyDepotExpansionActionSubmitted = false;
            _thirdSupplyDepotActionSubmitted = false;
            _expansionCommandCenterActionSubmitted = false;
            _orbitalSupportActionSubmitted = false;
            _submittedOrbitalSupportAction = null;
            _barracksProductionActionSubmitted = false;
        }

        // Air support is independent of SCV/macro action gating. Once the
        // Factory and Starport are actually observed, request a small Medivac
        // wing and let the transport controller run every frame.
        if (_actualRace == Race.Terran)
        {
            if (techStructureAction is null && terranAddonAction is null && upgradeResearchAction is null && barracksProductionAction is null &&
                marineAction is null && orbitalSupportAction is null)
                medivacProductionAction = _medivacSupport.TryCreateTrainingAction(
                    normalized, _gameData, reservedMinerals: reservedInfrastructureMinerals, desiredCount: 2);
            medivacSupportActions = _medivacSupport.TryCreateSupportActions(
                normalized, observation, _gameData);
            terranModeActions = _terranModes.TryCreateActions(normalized, _gameData);
            foreach (var modeAction in terranModeActions)
                RegisterActionResultRoute(modeAction,
                    result => _terranModes.OnActionResult(modeAction, result));
            if (terranModeActions.Count > 0)
                Console.WriteLine($"[TerranMode] {_terranModes.LastDecision};loop={normalized.GameLoop}.");
            if (techStructureAction is null && terranAddonAction is null &&
                barracksProductionAction is null && marineAction is null &&
                orbitalSupportAction is null && muleReturnAction is null &&
                builderAction is null && secondBarracksAction is null &&
                supplyDepotExpansionAction is null && thirdSupplyDepotPendingAction is null &&
                expansionCommandCenterAction is null && refineryActions.Count == 0)
            {
                upgradeResearchAction = _terranUpgrades.TryCreateAction(
                    normalized, observation, _gameData, reservedMinerals: reservedInfrastructureMinerals);
                if (upgradeResearchAction is not null)
                    RegisterActionResultRoute(upgradeResearchAction,
                        result => _terranUpgrades.OnActionResult(upgradeResearchAction, result));
            }
            if (techStructureAction is null && terranAddonAction is null && upgradeResearchAction is null &&
                barracksProductionAction is null && marineAction is null &&
                medivacProductionAction is null && orbitalSupportAction is null &&
                builderAction is null && secondBarracksAction is null &&
                supplyDepotExpansionAction is null && thirdSupplyDepotPendingAction is null &&
                expansionCommandCenterAction is null && refineryActions.Count == 0)
            {
                rosterProductionAction = _terranRosterProduction.TryCreateAction(
                    normalized, observation, _gameData, reservedMinerals: reservedInfrastructureMinerals);
                if (rosterProductionAction is not null)
                    RegisterActionResultRoute(rosterProductionAction,
                        result => _terranRosterProduction.OnActionResult(rosterProductionAction, result));
                if (rosterProductionAction is not null)
                    Console.WriteLine($"[TerranRoster] {_terranRosterProduction.LastDecision};loop={normalized.GameLoop}.");
            }
            if (medivacProductionAction is not null)
                RegisterActionResultRoute(medivacProductionAction,
                    result => _medivacSupport.OnActionResult(medivacProductionAction, result));
            foreach (var medivacAction in medivacSupportActions)
                RegisterActionResultRoute(medivacAction,
                    result => _medivacSupport.OnActionResult(medivacAction, result));
            if (medivacProductionAction is not null)
                Console.WriteLine($"[Medivac] TRAIN SUBMIT: {_medivacSupport.LastProductionDecision};loop={normalized.GameLoop}.");
            if (medivacSupportActions.Count > 0)
                Console.WriteLine($"[Medivac] {_medivacSupport.LastDecision};loop={normalized.GameLoop}.");
        }

        if (initialWorkerPathingQuery is not null)
        {
            _pendingQuery ??= new RequestQuery();
            _pendingQuery.Pathing.Add(initialWorkerPathingQuery.Pathing);
        }

        if (!UseHostQueryTransport)
        {
            if (_activeOpener is not null && !_activeOpener.IsComplete)
            {
                var openerQuery = _activeOpener.TakeQueryRequest();
                if (openerQuery is not null)
                {
                    var openerResponse = Sc2QueryFallback.Resolve(
                        openerQuery, _gameData, SpatialTerrain, normalized);
                    if (_writeDiagnostics)
                    {
                        _openingTrace.RecordEvent(
                            "QueryFallback",
                            normalized.GameLoop,
                            $"source=bot-local;consumer=active-opener;pathing={openerQuery.Pathing.Count};abilities={openerQuery.Abilities.Count};placements={openerQuery.Placements.Count};placementSuccess={openerResponse.Placements.Count(item => item.Result == ActionResult.Success)}");
                    }
                    OnQueryResult(openerResponse);
                }
            }

            if (_pendingQuery is not null)
            {
                var localQuery = _pendingQuery;
                _pendingQuery = null;
                var localResponse = Sc2QueryFallback.Resolve(
                    localQuery, _gameData, SpatialTerrain, normalized);
                if (_writeDiagnostics)
                {
                    _openingTrace.RecordEvent(
                        "QueryFallback",
                        normalized.GameLoop,
                        $"source=bot-local;consumer=main-loop;pathing={localQuery.Pathing.Count};abilities={localQuery.Abilities.Count};placements={localQuery.Placements.Count};placementSuccess={localResponse.Placements.Count(item => item.Result == ActionResult.Success)}");
                }

                if (_activeOpener is null || _activeOpener.IsComplete)
                    OnQueryResult(localResponse);
                else
                    _workerAssignments.OnInitialPathingQueryResult(localResponse);
            }
        }

        var currentWorkerAssignments = assignments.Values
            .OrderBy(item => item.WorkerTag)
            .ToDictionary(item => item.WorkerTag, item => item.Generation);

        foreach (var previous in _currentWorkerAssignmentGenerations.OrderBy(item => item.Key))
        {
            if (currentWorkerAssignments.TryGetValue(previous.Key, out var currentGeneration) &&
                currentGeneration == previous.Value)
                continue;

            var releaseReason = _workerAssignments.IsReserved(previous.Key)
                ? "reserved"
                : normalized.DeadUnitTags.Contains(previous.Key)
                    ? "dead"
                    : "assignment-removed-or-replaced";
            _openingTrace.RecordEvent("WorkerAssignmentReleased", normalized.GameLoop,
                $"worker={previous.Key};generation={previous.Value};reason={releaseReason}");
        }

        foreach (var assignment in assignments.Values.OrderBy(item => item.WorkerTag))
        {
            if (_currentWorkerAssignmentGenerations.TryGetValue(assignment.WorkerTag, out var previousGeneration) &&
                previousGeneration == assignment.Generation)
                continue;

            Console.WriteLine($"[Economy] SCV {assignment.WorkerTag} -> mineral {assignment.MineralTag}; town hall {assignment.TownHallTag}; generation {assignment.Generation}.");
            _openingTrace.RecordEvent("WorkerAssignment", normalized.GameLoop,
                $"worker={assignment.WorkerTag};mineral={assignment.MineralTag};townHall={assignment.TownHallTag};generation={assignment.Generation};supplemental={assignment.IsSupplementalWorker}");
        }

        _currentWorkerAssignmentGenerations.Clear();
        foreach (var assignment in currentWorkerAssignments)
            _currentWorkerAssignmentGenerations.Add(assignment.Key, assignment.Value);

        _unitBehaviors.ApplyWorkerAssignments(assignments, normalized.GameLoop);
        if (_writeDiagnostics && _actualRace == Race.Terran)
            _workerRouteTrace.RecordFrame(normalized, _unitBehaviors.Contexts, _workerAssignments);
        // Associate observed structures with their construction jobs after all
        // construction controllers have reconciled this frame's result evidence.
        _buildings.Reconcile(normalized, _buildJobs.Jobs, IsResearchAbility,
            _gameData.ScvTrainAbilityId, _gameData.OrbitalUpgradeAbilityId,
            _gameData.StructureUnitTypeIds);

        // Reconcile the match's authoritative observation into FSM_API
        // production objectives and submitted coordinator batches before the
        // single shared-group tick. Coordinator-owned Marine actions are routed
        // by exact step/producer identity; other lanes retain their existing owners.
        _productionPlanSession?.ApplyObservation(
            normalized, _gameData, _actualRace, _buildJobs, new HashSet<ulong>());
        if (_productionPlanSession is { } productionSession)
            productionSession.SubmissionRouter.ReconcileObservedOrders(
                normalized, productionSession.ActionCoordinator);

        // The scheduler advances every registered group in declared order even
        // when an opening gate suppresses outgoing actions for this frame.
        try
        {
            executive.Advance(ExecutiveStage.UnitAi);
            foreach (var pg in ProcessGroupsThisFrame)
            {
                FsmApi.Interaction.Update(pg);
                if (pg == UnitBehaviorCatalog.StrategyProcessingGroup)
                {
                    Terran.Commander.SetPhase(_gameState.Phase);
                    AdvisorWorkScheduler.Advance(_gameState.Phase);
                }
            }
            // A coordinator batch becomes terminal only through its FSM_API
            // processing group. Release the corresponding host intent latch after
            // that single ordered group pass, never from the result callback.
            _productionPlanSession?.ReconcileTerminalCoordinatorIntents();

            foreach (var buildingEvent in _buildings.DrainEvents())
            {
                if (buildingEvent.Kind == BuildingEventKind.Operational &&
                    _actualRace == Race.Terran &&
                    buildingEvent.BuildingId.StartsWith("Barracks ", StringComparison.Ordinal) &&
                    _gameData.TryGetUniqueUnit("OrbitalCommand", out var orbitalDemandUnit))
                {
                    var orbitalAlreadyExists = normalized.Units.Any(unit =>
                        unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                        !normalized.DeadUnitTags.Contains(unit.Tag) &&
                        (unit.UnitKind.Equals("OrbitalCommand", StringComparison.OrdinalIgnoreCase) ||
                         unit.UnitKind.Equals("OrbitalCommandFlying", StringComparison.OrdinalIgnoreCase)));
                    var orbitalMorphAlreadyStarted = _gameData.OrbitalUpgradeAbilityId is uint orbitalAbilityId &&
                        normalized.Units.Any(unit => unit.Alliance == UnitAlliance.Self &&
                            unit.IsLiveVisible && unit.Orders.Any(order => order.AbilityId == orbitalAbilityId));
                    var orbitalDemandAlreadyExists =
                        _productionDemands.TryGet(orbitalDemandUnit.UnitId, out var existingOrbitalDemand) &&
                        existingOrbitalDemand.DesiredCount > 0;
                    if (!orbitalAlreadyExists && !orbitalMorphAlreadyStarted &&
                        !orbitalDemandAlreadyExists &&
                        _productionDemands.AddSourceOnce(
                            "infrastructure:orbital-command",
                            $"building:{buildingEvent.BuildingTag}:orbital-command",
                            orbitalDemandUnit, 1, priority: 95))
                    {
                        Console.WriteLine(
                            $"[ProductionDemand] Barracks operational; Orbital Command demand added " +
                            $"(unitType={orbitalDemandUnit.UnitId}, priority=95, source={buildingEvent.BuildingId}).");
                    }
                }

                if (buildingEvent.Kind == BuildingEventKind.Operational &&
                    buildingEvent.BuilderWorkerTag is ulong builderTag)
                {
                    // The building lifecycle owns the handoff boundary. Return the
                    // actual worker FSM to Assess so it chooses its next task from
                    // current observations rather than inheriting a stale mining state.
                    if (_unitBehaviors.TryGetHandle(builderTag, UnitBehaviorCatalog.WorkerFsm, out var workerHandle))
                        workerHandle.TransitionTo("Assess");
                    _workerAssignments.Unreserve(builderTag);
                    Console.WriteLine($"[Building] {buildingEvent.BuildingId} is operational; SCV {builderTag} returned to worker assessment.");
                }
                if (buildingEvent.Kind is BuildingEventKind.RaiseSupplyDepot or BuildingEventKind.LowerSupplyDepot)
                {
                    var accessAction = CreateDepotAccessAction(buildingEvent);
                    if (accessAction is not null)
                        buildingAccessActions.Add(accessAction);
                }
                else if (buildingEvent.Kind == BuildingEventKind.ScanRequested)
                {
                    var scanAction = CreateOrbitalScanAction(buildingEvent);
                    if (scanAction is not null && _buildings.MarkScanSubmitted(buildingEvent.BuildingTag, normalized.GameLoop))
                        buildingAccessActions.Add(scanAction);
                }
                else if (buildingEvent.Kind == BuildingEventKind.ConstructionDispatchReady &&
                    buildingEvent.BuilderWorkerTag is ulong workerTag &&
                    buildingEvent.TargetX is float targetX && buildingEvent.TargetY is float targetY)
                {
                    var moveAction = Sc2AtomicActionTranslator.Translate(
                        new[] { new Sc2AtomicActionIntent(
                            workerTag, Sc2AtomicActionKind.Move, TargetX: targetX, TargetY: targetY) },
                        normalized,
                        Sc2AtomicAbilitySet.From(_gameData));
                    if (moveAction.Count > 0 &&
                        _buildings.MarkConstructionWorkerDispatched(buildingEvent.BuildingTag))
                    {
                        buildingAccessActions.AddRange(moveAction);
                        Console.WriteLine(
                            $"[ConstructionTiming] depot={buildingEvent.BuildingTag};worker={workerTag};" +
                            $"target=({targetX:F1},{targetY:F1});dispatchLoop={normalized.GameLoop}.");
                    }
                    else
                    {
                        _buildings.RetryConstructionDispatch(buildingEvent.BuildingTag);
                    }
                }
            }
            if (_writeDiagnostics)
                foreach (var job in _buildJobs.Jobs)
                    _binaryTrace.RecordBuildJob(job, normalized.GameLoop);
            _buildJobs.RetireTerminalJobs();
        }
        finally
        {
            _unitBehaviors.EndFrame();
        }
        executive.Complete();

        if (sprayAction is not null)
            actions.Add(sprayAction);
        if (builderAction is not null)
            actions.Add(builderAction);
        if (marineAction is not null)
            actions.Add(marineAction);
        if (supplyDepotExpansionAction is not null)
            actions.Add(supplyDepotExpansionAction);
        if (thirdSupplyDepotPendingAction is not null)
            actions.Add(thirdSupplyDepotPendingAction);
        if (secondBarracksAction is not null)
            actions.Add(secondBarracksAction);
        if (expansionCommandCenterAction is not null)
            actions.Add(expansionCommandCenterAction);
        if (barracksProductionAction is not null)
            actions.Add(barracksProductionAction);
        if (coordinatorMarineTranslation is not null &&
            coordinatorMarineStepId is not null &&
            _productionPlanSession is { } submittedMarineSession)
        {
            foreach (var coordinatorAction in coordinatorMarineTranslation.Actions)
                actions.Add(coordinatorAction);

            if (submittedMarineSession.SubmissionRouter.MarkSubmitted(
                    coordinatorMarineStepId, submittedMarineSession.ActionCoordinator))
            {
                submittedMarineSession.IntentBuffer.MarkSubmitted(coordinatorMarineStepId);
            }
            else
            {
                foreach (var coordinatorAction in coordinatorMarineTranslation.Actions)
                    actions.Remove(coordinatorAction);
                submittedMarineSession.SubmissionRouter.UnregisterPreparedBatch(coordinatorMarineStepId);
                submittedMarineSession.ActionCoordinator.CancelPreparedBatch(coordinatorMarineStepId);
                coordinatorMarineProducerTags.Clear();
            }
        }
        if (orbitalSupportAction is not null)
            actions.Add(orbitalSupportAction);
        if (muleReturnAction is not null)
            actions.Add(muleReturnAction);
        if (techStructureAction is not null)
            actions.Add(techStructureAction);
        if (terranAddonAction is not null)
            actions.Add(terranAddonAction);
        if (medivacProductionAction is not null)
            actions.Add(medivacProductionAction);
        if (rosterProductionAction is not null)
            actions.Add(rosterProductionAction);
        if (upgradeResearchAction is not null)
            actions.Add(upgradeResearchAction);
        actions.AddRange(medivacSupportActions);
        actions.AddRange(terranModeActions);
        actions.AddRange(refineryActions);

        if (allowWorkerBehaviorActions)
        {
            frameBehaviorIntents = intents.DrainDetailed(_unitBehaviors)
                .Where(intent => !_workerAssignments.ShouldSuppressIntent(intent.UnitTag, intent.Command))
                .ToArray();
            frameBehaviorIntents = PlanRetreatDestinations(frameBehaviorIntents);
            // Legacy worker/Marine adapters still consume the compact command
            // tuple. Keep the richer intent alongside it for the general mobile
            // adapter so target and destination facts are not thrown away.
            frameIntents = frameBehaviorIntents
                .Select(intent => new KeyValuePair<ulong, BehaviorCommand>(intent.UnitTag, intent.Command))
                .ToArray();
            actions.AddRange(Sc2ActionTranslator.Translate(
                frameIntents,
                normalized,
                _gameData.SmartAbilityId,
                assignments));
            actions.AddRange(Sc2MarineFsmActionTranslator.Translate(
                frameIntents, _unitBehaviors.Contexts, normalized, _gameData));
        }

        // The first live Marine is assigned a dedicated scout role before
        // combat planning. It may observe the enemy ramp but is never given an
        // attack target; the remaining Marines share the combat focus and patrol.
        if (_openingMarine.MarineDeployed)
        {
            var scoutTag = _marineRally.GetScoutTag(
                normalized, _combatWeapons, plannerReservedScoutTag, usePlannerScoutReservation);
            var excludedScoutTags = plannerReservedScoutTags.Count > 0
                ? combatExcludedScoutTags
                : scoutTag is ulong dedicatedScoutTag
                    ? new HashSet<ulong> { dedicatedScoutTag }
                    : null;
            var combatDecisions = MarineCombatPlanner.Plan(
                normalized, _combatWeapons,
                excludedUnitTags: excludedScoutTags,
                constructionAbilityIds: _constructionAbilityIds);
            actions.AddRange(Sc2MarineCombatActionTranslator.Translate(
                combatDecisions, normalized, _gameData, _combatWeapons));
            var liveMarineCount = normalized.Units.Count(unit =>
                unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                unit.UnitKind.Equals("Marine", StringComparison.OrdinalIgnoreCase) &&
                !normalized.DeadUnitTags.Contains(unit.Tag));
            var fourthMarineInProduction = liveMarineCount >= 3 &&
                _gameData.MarineTrainAbilityId is > 0 &&
                normalized.Units.Any(unit =>
                    unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                    unit.UnitKind.Equals("Barracks", StringComparison.OrdinalIgnoreCase) &&
                    unit.Orders.Any(order => order.AbilityId == _gameData.MarineTrainAbilityId.Value));
            SpatialGridSnapshot visibilityGrid = null;
            if (SpatialMap is not null)
                Sc2SpatialVisionFactory.TryCreate(observation, SpatialMap, out visibilityGrid);
            var marineRallyActions = _marineRally.TryCreateActions(
                normalized, SpatialMap, combatDecisions, _gameData, fourthMarineInProduction,
                SpatialTerrain, PathingTopology, visibilityGrid,
                advanceToEnemyStart: _compiledStrategy.ShouldAdvanceToEnemyStart(_goalActionPlan),
                executeDedicatedScout: false,
                weaponsByUnitType: _combatWeapons,
                plannerReservedScoutTag: plannerReservedScoutTag,
                usePlannerReservation: usePlannerScoutReservation,
                plannerReservedScoutTags: plannerReservedScoutTags);
            actions.AddRange(marineRallyActions);
            if (_writeDiagnostics &&
                _marineRally.TryTakeScoutStatusChange(out var scoutStatus, out var scoutDetails))
                _openingTrace.RecordEvent("MarineScout", normalized.GameLoop,
                    $"status={scoutStatus};{scoutDetails}");
            if (_writeDiagnostics)
                foreach (var decision in combatDecisions)
                    _binaryTrace.RecordMarineDecision(normalized.GameLoop, decision.MarineTag,
                        decision.TargetTag ?? 0, decision.Action.ToString());
            if (_writeDiagnostics && combatDecisions.Count > 0)
            {
                var firing = combatDecisions.Count(item => item.Action == MarineTacticalAction.Fire);
                var repositioning = combatDecisions.Count(item =>
                    item.Action == MarineTacticalAction.RepositionDuringCooldown);
                var withdrawing = combatDecisions.Count(item => item.Action == MarineTacticalAction.Withdraw);
                _openingTrace.RecordEvent("MarineCombat", normalized.GameLoop,
                    $"marines={combatDecisions.Count};fire={firing};reposition={repositioning};withdraw={withdrawing};rally={marineRallyActions.Count}");
                foreach (var decision in combatDecisions)
                    _openingTrace.RecordEvent("MarineDecision", normalized.GameLoop,
                        $"marine={decision.MarineTag};target={decision.TargetTag?.ToString() ?? "none"};action={decision.Action};friendlyDps={decision.FriendlyDps:F2};threatDps={decision.ThreatDps:F2};reason={decision.Reason}");
            }
        }

        // Verify that live SCVs are physically progressing toward their current
        // Move destinations. Do not issue a second command for a worker already
        // commanded by another controller this frame.
        var commandedUnitTags = actions
            .Where(action => action.ActionRaw?.UnitCommand is not null)
            .SelectMany(action => action.ActionRaw.UnitCommand.UnitTags)
            .ToHashSet();
        foreach (var reservedWorker in normalized.Units.Where(unit =>
                     unit.Alliance == UnitAlliance.Self &&
                     unit.UnitKind.Equals("SCV", StringComparison.OrdinalIgnoreCase) &&
                     _workerAssignments.IsReserved(unit.Tag)))
            commandedUnitTags.Add(reservedWorker.Tag);
        actions.AddRange(_workerProgressWatchdog.TryCreateActions(
            normalized, _gameData.MoveAbilityId, commandedUnitTags));

        // Append building access actions after the existing controller action
        // sequence so per-action result correlation for opening controllers stays stable.
        actions.AddRange(buildingAccessActions);
        AdvanceMilitaryOperations(normalized, actions);

        // Existing controllers own the first command slot. Only unclaimed
        // non-worker, non-Marine units receive the audited mobile FSM subset.
        var mobileCommandedUnitTags = actions
            .Where(action => action.ActionRaw?.UnitCommand is not null)
            .SelectMany(action => action.ActionRaw.UnitCommand.UnitTags)
            .ToHashSet();
        actions.AddRange(Sc2MobileFsmActionTranslator.Translate(
            frameBehaviorIntents, _unitBehaviors.Contexts, normalized, _gameData,
            mobileCommandedUnitTags));

        if (_writeDiagnostics)
        {
            _openingTrace.RecordFrame(normalized, _openingBuilder, builderAction,
                marineAction is not null, SpatialMap is not null, _buildJobs.ActiveCount, _expansionCommandCenter,
                _openingMarine, _secondBarracks, _supplyDepotExpansion, _thirdSupplyDepot);
            _binaryTrace.RecordFrame(normalized.GameLoop, normalized.Minerals,
                normalized.FoodUsed, normalized.FoodCap, normalized.Units.Count, actions.Count);
            _binaryTrace.RecordEconomySnapshot(normalized, _buildJobs.ActiveCount);
            if (_lastUnitSnapshotGameLoop == 0 || normalized.GameLoop >= _lastUnitSnapshotGameLoop + 8)
            {
                _binaryTrace.RecordUnitSnapshots(normalized);
                _lastUnitSnapshotGameLoop = normalized.GameLoop;
            }
            foreach (var action in actions)
                _binaryTrace.RecordAction(normalized.GameLoop, action);
        }

        PublishStudioSnapshot(normalized, "running");
        return actions;
    }

    public void OnActionResult(IReadOnlyList<SC2APIProtocol.Action> submittedActions, ResponseAction response)
    {
        if (response?.Result is { Count: > 0 })
        {
            for (var eventIndex = 0; eventIndex < response.Result.Count; eventIndex++)
            {
                var command = eventIndex < (submittedActions?.Count ?? 0)
                    ? submittedActions[eventIndex].ActionRaw?.UnitCommand : null;
                _studioEvents.Publish("action", "action.result", string.Equals(response.Result[eventIndex].ToString(), "Success", StringComparison.OrdinalIgnoreCase) ? "info" : "warning",
                    _lastGameLoop, $"index={eventIndex};ability={command?.AbilityId.ToString() ?? "unknown"};result={response.Result[eventIndex]}");
            }
        }
        else
        {
            _studioEvents.Publish("action", "action.result.missing", "warning", _lastGameLoop,
                "SC2 returned no per-action result; acceptance is unknown.");
        }
        if (_activeOpener is not null &&
            string.Equals(_activeOpener.ModeId, _activeMode?.Id, StringComparison.Ordinal))
        {
            if (_writeDiagnostics)
            {
                if (response?.Result is { Count: > 0 })
                {
                    for (var index = 0; index < response.Result.Count; index++)
                    {
                        var command = index < (submittedActions?.Count ?? 0)
                            ? submittedActions[index].ActionRaw?.UnitCommand
                            : null;
                        _binaryTrace.RecordActionResult(
                            _lastGameLoop, index,
                            unchecked((uint)(command?.AbilityId ?? 0)),
                            response.Result[index].ToString());
                    }
                }
                else
                {
                    _binaryTrace.RecordDecision(
                        _lastGameLoop, "ActionResult",
                        "SC2 returned no per-action result; opener submission latch retained.");
                }
            }

            // The opener owns only its race-specific commands. Worker-mining
            // actions are appended after them, so never let a worker's Smart
            // result resolve a pending race-opener submission.
            var openerActions = _activeOpenerSubmittedActions;
            _activeOpenerSubmittedActions = Array.Empty<SC2APIProtocol.Action>();
            if (openerActions.Count > 0)
            {
                var openerResponse = new ResponseAction();
                if (response?.Result is { Count: > 0 })
                {
                    foreach (var openerAction in openerActions)
                    {
                        var actionIndex = Sc2SubmittedActionCorrelator.FindSubmittedActionIndex(
                            submittedActions, openerAction);
                        if (actionIndex >= 0 && actionIndex < response.Result.Count)
                            openerResponse.Result.Add(response.Result[actionIndex]);
                    }
                }
                _activeOpener.OnActionResult(
                    openerResponse.Result.Count > 0 ? openerResponse : null);
            }

            // The opener's early return must not swallow results for separately
            // routed Zerg scout movement submitted in the same action batch.
            foreach (var route in _actionResultRoutes)
            {
                var actionIndex = Sc2SubmittedActionCorrelator.FindSubmittedActionIndex(
                    submittedActions, route.Action);
                ActionResult? actionResult = actionIndex >= 0 && actionIndex < (response?.Result?.Count ?? 0)
                    ? response.Result[actionIndex]
                    : null;
                route.Resolve(actionResult);
            }
            _actionResultRoutes.Clear();
            return;
        }
        if (_productionPlanSession is { } productionSession)
            productionSession.SubmissionRouter.ResolveActionResults(
                submittedActions, response, productionSession.ActionCoordinator);

        if (response is null || response.Result.Count == 0)
        {
            Console.WriteLine("[SC2 API] Action request returned no per-action result.");
            foreach (var route in _actionResultRoutes)
                route.Resolve(null);
            _actionResultRoutes.Clear();
            _submittedOrbitalSupportAction = null;
            _openingProductionActionSubmitted = false;
            _openingBuilderActionSubmitted = false;
            _openingMarineActionSubmitted = false;
            _secondBarracksActionSubmitted = false;
            _supplyDepotExpansionActionSubmitted = false;
            _thirdSupplyDepotActionSubmitted = false;
            _expansionCommandCenterActionSubmitted = false;
            _barracksProductionActionSubmitted = false;
            _orbitalSupportActionSubmitted = false;
            foreach (var operationId in _militaryActionResultMappings.Select(item => item.OperationId).Distinct())
                _militaryPlanRuntime.ResolveSubmission(operationId);
            _militaryActionResultMappings.Clear();
            return;
        }

        for (var index = 0; index < response.Result.Count; index++)
        {
            var result = response.Result[index];
            var command = index < submittedActions.Count ? submittedActions[index].ActionRaw?.UnitCommand : null;
            var unitTags = command is null ? string.Empty : string.Join(",", command.UnitTags);
            Console.WriteLine($"[SC2 API] Action {index}: ability={command?.AbilityId.ToString() ?? "unknown"}, units=[{unitTags}], result={result}.");
            if (_writeDiagnostics)
                _openingTrace.RecordEvent("ActionResult", _lastGameLoop, $"index={index};ability={command?.AbilityId};units={unitTags};result={result}");
                _binaryTrace.RecordActionResult(_lastGameLoop, index, unchecked((uint)(command?.AbilityId ?? 0)), result.ToString());
        }
        foreach (var operationGroup in _militaryActionResultMappings.GroupBy(item => item.OperationId))
        {
            var anyAccepted = operationGroup.Any(item =>
                item.ActionIndex < response.Result.Count &&
                string.Equals(response.Result[item.ActionIndex].ToString(), "Success", StringComparison.OrdinalIgnoreCase));
            if (!anyAccepted)
                _militaryPlanRuntime.ResolveSubmission(operationGroup.Key);
        }
        _militaryActionResultMappings.Clear();

        foreach (var route in _actionResultRoutes)
        {
            var actionIndex = Sc2SubmittedActionCorrelator.FindSubmittedActionIndex(submittedActions, route.Action);
            ActionResult? actionResult = actionIndex >= 0 && actionIndex < response.Result.Count
                ? response.Result[actionIndex]
                : null;
            var command = route.Action.ActionRaw?.UnitCommand;
            Console.WriteLine(
                $"[ActionCorrelation] index={actionIndex};ability={command?.AbilityId.ToString() ?? "unknown"};" +
                $"result={actionResult?.ToString() ?? "missing"};loop={_lastGameLoop}.");
            route.Resolve(actionResult);
        }
        _actionResultRoutes.Clear();
        _submittedOrbitalSupportAction = null;
        _openingProductionActionSubmitted = false;
        _openingBuilderActionSubmitted = false;
        _openingMarineActionSubmitted = false;
        _secondBarracksActionSubmitted = false;
        _supplyDepotExpansionActionSubmitted = false;
        _thirdSupplyDepotActionSubmitted = false;
        _expansionCommandCenterActionSubmitted = false;
        _barracksProductionActionSubmitted = false;
        _orbitalSupportActionSubmitted = false;
    }

    private void RegisterActionResultRoute(
        SC2APIProtocol.Action action,
        System.Action<ActionResult?> resolve)
    {
        if (action is not null && resolve is not null)
            _actionResultRoutes.Add((action, resolve));
    }

    public RequestQuery TakeQueryRequest()
    {
        if (_activeOpener is not null && !_activeOpener.IsComplete)
            return _activeOpener.TakeQueryRequest();
        if (_zergHatcheryExpansion?.HasPlacementQueryRequest == true)
        {
            var expansionQuery = _zergHatcheryExpansion.TakeQueryRequest();
            _zergExpansionQueryInFlight = expansionQuery is not null;
            return expansionQuery;
        }
        var query = _pendingQuery;
        _pendingQuery = null;
        return query;
    }

    public void OnQueryResult(ResponseQuery response)
    {
        if (_activeOpener is not null && !_activeOpener.IsComplete)
        {
            if (_writeDiagnostics)
                _binaryTrace.RecordDecision(
                    _lastGameLoop, "PlacementQueryResult",
                    response is null
                        ? "response=null"
                        : $"placements={response.Placements.Count};results={string.Join("|", response.Placements.Select(item => item.Result))}");
            _activeOpener.OnQueryResult(response);
            return;
        }
        if (_zergExpansionQueryInFlight)
        {
            _zergExpansionQueryInFlight = false;
            if (_writeDiagnostics)
                _binaryTrace.RecordDecision(
                    _lastGameLoop, "ZergExpansionPlacementQueryResult",
                    response is null
                        ? "response=null"
                        : $"placements={response.Placements.Count};results={string.Join("|", response.Placements.Select(item => item.Result))}");
            _zergHatcheryExpansion?.OnQueryResult(response);
            return;
        }
        var validPathingDistances = response?.Pathing
            .Select(item => item.Distance)
            .Where(distance => float.IsFinite(distance) && distance > 0)
            .ToArray() ?? Array.Empty<float>();
        if (_writeDiagnostics)
            _openingTrace.RecordEvent("QueryResult", _lastGameLoop,
                response is null
                    ? "response=null"
                    : $"pathingCount={response.Pathing.Count};pathingValidCount={validPathingDistances.Length};pathingMin={validPathingDistances.DefaultIfEmpty().Min():F2};pathingMax={validPathingDistances.DefaultIfEmpty().Max():F2};abilityCount={response.Abilities.Count};placementCount={response.Placements.Count};results={string.Join("|", response.Placements.Select(item => item.Result))}");
        _workerAssignments.OnInitialPathingQueryResult(response);
        var placementOffset = 0;
        if (_openingBuilderPlacementCount > 0)
        {
            _openingBuilder.OnPlacementQueryResult(SlicePlacementResults(response, placementOffset, _openingBuilderPlacementCount));
            placementOffset += _openingBuilderPlacementCount;
        }
        if (_openingMarinePlacementCount > 0)
        {
            _openingMarine.OnPlacementQueryResult(SlicePlacementResults(response, placementOffset, _openingMarinePlacementCount));
            placementOffset += _openingMarinePlacementCount;
        }
        if (_secondBarracksPlacementCount > 0)
        {
            _secondBarracks.OnPlacementQueryResult(SlicePlacementResults(response, placementOffset, _secondBarracksPlacementCount));
            placementOffset += _secondBarracksPlacementCount;
        }
        if (_supplyDepotExpansionPlacementCount > 0)
        {
            _supplyDepotExpansion.OnPlacementQueryResult(SlicePlacementResults(response, placementOffset, _supplyDepotExpansionPlacementCount));
            placementOffset += _supplyDepotExpansionPlacementCount;
        }
        if (_thirdSupplyDepotPlacementCount > 0)
        {
            _thirdSupplyDepot.OnPlacementQueryResult(SlicePlacementResults(response, placementOffset, _thirdSupplyDepotPlacementCount));
            placementOffset += _thirdSupplyDepotPlacementCount;
        }
        if (_expansionCommandCenterPlacementCount > 0)
        {
            _expansionCommandCenter.OnPlacementQueryResult(SlicePlacementResults(response, placementOffset, _expansionCommandCenterPlacementCount));
            placementOffset += _expansionCommandCenterPlacementCount;
        }
        if (_techStructurePlacementCount > 0)
        {
            _techStructures.OnPlacementQueryResult(SlicePlacementResults(response, placementOffset, _techStructurePlacementCount));
            placementOffset += _techStructurePlacementCount;
        }
        _openingBuilderPlacementCount = 0;
        _openingMarinePlacementCount = 0;
        _secondBarracksPlacementCount = 0;
        _supplyDepotExpansionPlacementCount = 0;
        _thirdSupplyDepotPlacementCount = 0;
        _expansionCommandCenterPlacementCount = 0;
        _techStructurePlacementCount = 0;
        _openingSpray.OnQueryResult(response, _workerAssignments);
    }

    private static ResponseQuery SlicePlacementResults(ResponseQuery response, int offset, int count)
    {
        var slice = new ResponseQuery();
        if (response is null || offset < 0 || count <= 0 || offset >= response.Placements.Count)
            return slice;
        slice.Placements.Add(response.Placements.Skip(offset).Take(count));
        return slice;
    }

    private static bool IsResearchAbility(uint abilityId, Sc2GameDataCatalog gameData)
    {
        if (!gameData.TryGetAbility(abilityId, out var ability))
            return false;
        return ability.LinkName.Contains("Research", StringComparison.OrdinalIgnoreCase) ||
               ability.LinkName.Contains("Upgrade", StringComparison.OrdinalIgnoreCase);
    }

    private bool IsResearchAbility(uint abilityId) => IsResearchAbility(abilityId, _gameData);

    private SC2APIProtocol.Action? CreateOrbitalScanAction(BuildingEvent buildingEvent)
    {
        if (buildingEvent.TargetX is not float x || buildingEvent.TargetY is not float y ||
            SpatialMap is null || !SpatialMap.Bounds.Contains(new MapPoint(x, y)))
            return null;

        var abilityIds = _gameData.AbilitiesById.Values
            .Where(ability => ability.LinkName.Contains("ScannerSweep", StringComparison.OrdinalIgnoreCase))
            .Select(ability => ability.AbilityId)
            .Distinct()
            .ToArray();
        if (abilityIds.Length != 1)
            return null;

        var command = new ActionRawUnitCommand
        {
            AbilityId = checked((int)abilityIds[0]),
            TargetWorldSpacePos = new Point2D { X = x, Y = y },
            QueueCommand = false
        };
        command.UnitTags.Add(buildingEvent.BuildingTag);
        return new SC2APIProtocol.Action { ActionRaw = new ActionRaw { UnitCommand = command } };
    }

    private SC2APIProtocol.Action? CreateDepotAccessAction(BuildingEvent buildingEvent)
    {
        var linkName = buildingEvent.Kind == BuildingEventKind.RaiseSupplyDepot
            ? "RaiseSupplyDepot"
            : "LowerSupplyDepot";
        var abilityIds = _gameData.AbilitiesById.Values
            .Where(ability => ability.LinkName.Contains(linkName, StringComparison.OrdinalIgnoreCase))
            .Select(ability => ability.AbilityId)
            .Distinct()
            .ToArray();
        if (abilityIds.Length != 1)
        {
            Console.WriteLine($"[Building] {buildingEvent.BuildingId}: {linkName} ability unavailable or ambiguous; no command emitted.");
            return null;
        }

        var command = new ActionRawUnitCommand
        {
            AbilityId = checked((int)abilityIds[0]),
            QueueCommand = false
        };
        command.UnitTags.Add(buildingEvent.BuildingTag);
        return new SC2APIProtocol.Action { ActionRaw = new ActionRaw { UnitCommand = command } };
    }

    private void AdvanceMilitaryOperations(
        NormalizedObservation observation,
        List<SC2APIProtocol.Action> actions)
    {
        if (_militaryPlan is null || _gameData is null)
            return;

        var visibleSelf = observation.Units.Where(unit =>
            unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible && unit.HasPosition &&
            !observation.DeadUnitTags.Contains(unit.Tag)).ToDictionary(unit => unit.Tag);

        foreach (var operation in _militaryPlanRuntime.Operations)
        {
            var definition = operation.Definition;
            if (!_militaryAssignments.TryGetValue(definition.Id, out var assignedTags))
                continue;

            if (operation.RequestPending &&
                operation.SubmittedAtGameLoop is uint submittedAt &&
                observation.GameLoop > submittedAt + 44)
                _militaryPlanRuntime.ResolveSubmission(definition.Id);

            var assigned = assignedTags.Where(visibleSelf.ContainsKey)
                .Select(tag => visibleSelf[tag]).ToArray();
            if (assigned.Length < definition.RequiredUnitCount)
                continue;

            uint? executionAbility = _gameData.MoveAbilityId;
            float targetX = 0;
            float targetY = 0;
            var targetRadius = 1.5f;
            if (_militaryPlan.Locations.FirstOrDefault(item =>
                    item.Id == definition.ObjectiveLocationId) is { } objective)
            {
                targetX = objective.X;
                targetY = objective.Y;
                if (objective.Radius > 0) targetRadius = objective.Radius;
            }

            if (!string.IsNullOrWhiteSpace(definition.RequiredAbility))
            {
                var abilityMatches = _gameData.FindAbilities(definition.RequiredAbility);
                executionAbility = abilityMatches.Count == 1 ? abilityMatches[0].AbilityId : null;
            }

            var route = _militaryPlan.Routes.FirstOrDefault(item => item.Id == definition.RouteId);
            var executionAbilityIds = new HashSet<uint>();
            if (executionAbility is uint abilityId)
            {
                executionAbilityIds.Add(abilityId);
                if (_gameData.TryGetAbility(abilityId, out var ability) && ability.RemapsToAbilityId > 0)
                    executionAbilityIds.Add(ability.RemapsToAbilityId);
            }
            var routeMoveAbilityIds = new HashSet<uint>();
            if (definition.RequiredAbility is not null && _gameData.MoveAbilityId is uint moveAbilityId)
            {
                routeMoveAbilityIds.Add(moveAbilityId);
                if (_gameData.TryGetAbility(moveAbilityId, out var moveAbility) && moveAbility.RemapsToAbilityId > 0)
                    routeMoveAbilityIds.Add(moveAbility.RemapsToAbilityId);
            }
            var hasObservedOrder = assigned.Any(unit => unit.Orders.Any(order =>
                order.TargetPositionX.HasValue && order.TargetPositionY.HasValue &&
                ((definition.RequiredAbility is not null &&
                  executionAbilityIds.Contains(order.AbilityId) &&
                  DistanceSquared(order.TargetPositionX.Value, order.TargetPositionY.Value,
                      targetX, targetY) <= 2.25f) ||
                 route is not null && (definition.RequiredAbility is null
                      ? executionAbilityIds.Contains(order.AbilityId)
                      : routeMoveAbilityIds.Contains(order.AbilityId)) &&
                  route.Waypoints.Any(point =>
                      DistanceSquared(order.TargetPositionX.Value, order.TargetPositionY.Value,
                          point.X, point.Y) <= 2.25f))));
            if (operation.RequestPending && hasObservedOrder)
                _militaryPlanRuntime.ObserveStarted(definition.Id, observation.GameLoop);

            var allAtObjective = assigned.Length >= definition.RequiredUnitCount &&
                assigned.All(unit => DistanceSquared(
                    unit.PositionX, unit.PositionY, targetX, targetY) <= targetRadius * targetRadius);
            if (allAtObjective && !operation.IsStarted &&
                definition.Completion is MilitaryCompletionCondition.AtObjective or
                    MilitaryCompletionCondition.AllAssignedUnitsArrived)
                _militaryPlanRuntime.ObserveStarted(definition.Id, observation.GameLoop);
            if (allAtObjective && operation.IsStarted &&
                definition.Completion is MilitaryCompletionCondition.AtObjective or
                    MilitaryCompletionCondition.AllAssignedUnitsArrived)
                _militaryPlanRuntime.ObserveCompletion(definition.Id, true, observation.GameLoop);
        }

        foreach (var operation in _militaryPlanRuntime.ReadyOperations)
        {
            var definition = operation.Definition;
            if (!_militaryAssignments.TryGetValue(definition.Id, out var assignedTags) ||
                !_militaryPlanRuntime.TryGetIntent(definition.Id, out var intent))
                continue;

            var translation = _militaryTranslator.Translate(
                intent, _militaryPlan, assignedTags, observation, _gameData, SpatialTerrain, PathingTopology);
            if (translation.IsBlocked)
            {
                if (!_militaryOperationDiagnostics.TryGetValue(definition.Id, out var prior) ||
                    !string.Equals(prior, translation.Reason, StringComparison.Ordinal))
                {
                    Console.WriteLine($"[Military] {definition.Id} blocked: {translation.Reason}");
                    _militaryOperationDiagnostics[definition.Id] = translation.Reason;
                }
                continue;
            }

            _militaryOperationDiagnostics.Remove(definition.Id);
            if (translation.Actions.Count == 0 ||
                !_militaryPlanRuntime.MarkSubmitted(definition.Id, observation.GameLoop))
                continue;

            var firstActionIndex = actions.Count;
            actions.AddRange(translation.Actions);
            for (var index = 0; index < translation.Actions.Count; index++)
                _militaryActionResultMappings.Add((definition.Id, firstActionIndex + index));
        }
    }

    private static float DistanceSquared(float x1, float y1, float x2, float y2)
    {
        var dx = x1 - x2;
        var dy = y1 - y2;
        return dx * dx + dy * dy;
    }

    /// <summary>
    /// Resolves retreat and separation intents against this frame's visible
    /// unit evidence and the match's cached pathing topology. Failed planning
    /// clears stale destinations and leaves the intent fail-closed.
    /// </summary>
    private BehaviorIntent[] PlanRetreatDestinations(IReadOnlyList<BehaviorIntent> intents)
    {
        if (intents is null || intents.Count == 0)
            return Array.Empty<BehaviorIntent>();

        var retreatIntents = intents
            .Where(intent => intent.Command is BehaviorCommand.RetreatToSafety or BehaviorCommand.MoveAwayFromTarget)
            .ToArray();
        if (retreatIntents.Length == 0)
            return intents.ToArray();

        var contexts = _unitBehaviors.Contexts
            .Where(context => context.IsValid && context.IsCurrentlyVisible && context.HasPosition)
            .ToArray();
        var friendlies = contexts
            .Where(context => context.Alliance is UnitAlliance.Self or UnitAlliance.Ally)
            .Select(context => new SpatialPoint(context.PositionX, context.PositionY))
            .Where(point => float.IsFinite(point.X) && float.IsFinite(point.Y))
            .ToArray();
        var enemies = contexts
            .Where(context => context.Alliance == UnitAlliance.Enemy)
            .Select(context => new SpatialPoint(context.PositionX, context.PositionY))
            .Where(point => float.IsFinite(point.X) && float.IsFinite(point.Y))
            .ToArray();

        var contextByTag = contexts.ToDictionary(context => context.UnitTag);
        var bounds = SpatialMap is null
            ? default
            : new ReasoningMapBounds(
                SpatialMap.Bounds.MinX, SpatialMap.Bounds.MinY,
                SpatialMap.Bounds.MaxX, SpatialMap.Bounds.MaxY);
        var results = intents.ToArray();

        for (var index = 0; index < results.Length; index++)
        {
            var intent = results[index];
            if (intent.Command is not (BehaviorCommand.RetreatToSafety or BehaviorCommand.MoveAwayFromTarget))
                continue;

            if (contextByTag.TryGetValue(intent.UnitTag, out var context))
            {
                context.TacticalDestinationX = null;
                context.TacticalDestinationY = null;
            }

            if (PathingTopology is null || SpatialMap is null ||
                !bounds.IsValid || !contextByTag.TryGetValue(intent.UnitTag, out context) ||
                !context.HasCollisionRadiusEvidence)
            {
                results[index] = intent with { DestinationX = null, DestinationY = null };
                continue;
            }

            var current = new SpatialPoint(context.PositionX, context.PositionY);
            // Exclude this exact unit by tag, not by position: two friendly units
            // may legitimately occupy the same or nearly identical coordinates.
            var supportingFriendlies = contexts
                .Where(candidate => candidate.UnitTag != intent.UnitTag &&
                    candidate.Alliance is UnitAlliance.Self or UnitAlliance.Ally)
                .Select(candidate => new SpatialPoint(candidate.PositionX, candidate.PositionY))
                .Where(point => float.IsFinite(point.X) && float.IsFinite(point.Y))
                .ToArray();
            // Only live-visible enemies with authoritative weapon data contribute
            // a threat envelope. Enemy weapon capability is checked against this
            // retreating unit's movement domain (ground/air); unknown profiles
            // are omitted rather than assigned guessed ranges.
            var observedThreats = contexts
                .Where(candidate => candidate.Alliance == UnitAlliance.Enemy && !candidate.IsHallucination)
                .Select(candidate =>
                {
                    if (!_combatWeapons.TryGetValue(candidate.UnitTypeId, out var weapon) ||
                        !weapon.IsUsable || !weapon.CanHit(context.IsFlying))
                        return (RetreatThreatEnvelope?)null;

                    var range = weapon.GetRange(context.IsFlying);
                    var damagePerSecond = weapon.GetDamagePerSecond(context.IsFlying);
                    if (!float.IsFinite(range) || range <= 0 ||
                        !float.IsFinite(damagePerSecond) || damagePerSecond <= 0)
                        return null;

                    return new RetreatThreatEnvelope(
                        new SpatialPoint(candidate.PositionX, candidate.PositionY),
                        range,
                        damagePerSecond,
                        candidate.HasCollisionRadiusEvidence ? candidate.CollisionRadius : 0);
                })
                .Where(threat => threat.HasValue)
                .Select(threat => threat!.Value)
                .ToArray();

            var assessment = RetreatDestinationPlanner.Select(
                current, context.CollisionRadius, PathingTopology,
                supportingFriendlies, enemies, observedThreats, bounds);
            if (assessment is not RetreatDestinationAssessment selected)
            {
                results[index] = intent with { DestinationX = null, DestinationY = null };
                continue;
            }

            context.TacticalDestinationX = selected.Destination.X;
            context.TacticalDestinationY = selected.Destination.Y;
            results[index] = intent with
            {
                DestinationX = selected.Destination.X,
                DestinationY = selected.Destination.Y
            };
        }

        return results;
    }

    private void UpdateSpatialIntelligence(ResponseObservation response)
    {
        var intelligence = SpatialIntelligence;
        var raw = response?.Observation?.RawData;
        if (intelligence == null || raw == null)
            return;

        var visibleContacts = new List<SpatialContact>();
        foreach (var unit in raw.Units)
        {
            if (unit.DisplayType != DisplayType.Visible || unit.Pos == null)
                continue;

            SpatialAlliance alliance;
            switch (unit.Alliance)
            {
                case Alliance.Self:
                case Alliance.Ally:
                    alliance = SpatialAlliance.Friendly;
                    break;
                case Alliance.Enemy:
                    alliance = SpatialAlliance.Enemy;
                    break;
                case Alliance.Neutral:
                    alliance = SpatialAlliance.Neutral;
                    break;
                default:
                    continue;
            }

            var position = new MapPoint(unit.Pos.X, unit.Pos.Y);
            if (!SpatialMap.Bounds.Contains(position))
                continue;

            visibleContacts.Add(new SpatialContact(
                unit.Tag,
                unit.UnitType,
                position,
                alliance,
                ContactVisibility.Visible,
                response.Observation.GameLoop));
        }

        intelligence.Update(
            response.Observation.GameLoop,
            visibleContacts,
            raw.Event?.DeadUnits);

        if (!_spatialDiagnosticsReported)
        {
            Console.WriteLine($"[Spatial] First index: friendly={intelligence.VisibleFriendlyCount}, enemy={intelligence.VisibleEnemyCount}, remembered-enemy={intelligence.RememberedEnemyCount}, known={intelligence.KnownContactCount}.");
            _spatialDiagnosticsReported = true;
        }
    }

    private void RecordFailClosedRaceFrame(ResponseObservation observation)
    {
        var normalized = Sc2ObservationNormalizer.Normalize(
            observation, _playerId, _gameData.UnitNames, _gameData.BuffNames);
        _lastGameLoop = normalized.GameLoop;
        RecordIdleWorkerEvidence(normalized);
        PublishStudioSnapshot(normalized, "running");
        var moduleId = _activeRaceModule?.Id ?? "unregistered";
        var modeId = _activeMode?.Id ?? _definition.ModeId;
        var controllerState = $"FailClosed:{moduleId}:{_activeRaceModule?.ExecutionMode.ToString() ?? "NoModule"}";

        _binaryTrace.RecordFrame(
            normalized.GameLoop, normalized.Minerals,
            normalized.FoodUsed, normalized.FoodCap,
            normalized.Units.Count, actionCount: 0);
        _binaryTrace.RecordEconomySnapshot(normalized, activeBuildJobs: 0);
        _binaryTrace.RecordRaceSnapshot(
            normalized, _actualRace, modeId, controllerState, proposedActionCount: 0);
        _binaryTrace.RecordDecision(
            normalized.GameLoop, "GameplayFailClosed",
            $"race={_actualRace};module={moduleId};mode={modeId};reason=NoExecutableRaceAdapter");
        if (observation is not null)
        {
            foreach (var error in observation.ActionErrors)
                _binaryTrace.RecordDecision(
                    normalized.GameLoop, "ActionError",
                    $"unit={error.UnitTag};ability={error.AbilityId};result={error.Result}");
        }

        if (_lastUnitSnapshotGameLoop == 0 ||
            normalized.GameLoop >= _lastUnitSnapshotGameLoop + 8)
        {
            _binaryTrace.RecordUnitSnapshots(normalized);
            _lastUnitSnapshotGameLoop = normalized.GameLoop;
        }
    }


    private void RecordIdleWorkerEvidence(NormalizedObservation observation)
    {
        _hasObservedIdleWorkerCount = observation.HasIdleWorkerCountEvidence;
        _observedIdleWorkerCount = observation.IdleWorkerCount;
    }

    private void PublishStudioSnapshot(NormalizedObservation observation, string lifecycle)
    {
        if (observation is null)
            return;

        var units = observation.Units;
        var visible = units.Where(unit => unit.IsLiveVisible && !observation.DeadUnitTags.Contains(unit.Tag)).ToArray();
        var self = visible.Where(unit => unit.Alliance == UnitAlliance.Self).ToArray();
        var enemy = visible.Count(unit => unit.Alliance == UnitAlliance.Enemy);
        var workers = self.Count(unit =>
            string.Equals(unit.UnitKind, "SCV", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(unit.UnitKind, "Drone", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(unit.UnitKind, "Probe", StringComparison.OrdinalIgnoreCase));

        var snapshot = new BotStudioSnapshot(
            Sequence: Interlocked.Increment(ref _studioSnapshotSequence),
            CapturedAtUtc: DateTimeOffset.UtcNow,
            Lifecycle: lifecycle,
            MapName: _studioMapName,
            GameLoop: observation.GameLoop,
            ActualRace: _actualRace.ToString(),
            ActiveModeId: _activeMode?.Id ?? string.Empty,
            GamePhase: _gameState.Phase.ToString(),
            Minerals: observation.Minerals,
            Vespene: observation.Vespene,
            FoodUsed: observation.FoodUsed,
            FoodCap: observation.FoodCap,
            VisibleFriendlyUnits: self.Length,
            VisibleEnemyUnits: enemy,
            VisibleWorkers: workers,
            BuildJobCount: _buildJobs.Jobs.Count,
            StrategicJobCount: CurrentStrategicPlan.Count)
        {
            WorkerScoutStatus = _workerScoutCoordinator.Status,
            WorkerScoutWorkerTag = _workerScoutCoordinator.WorkerTag,
            WorkerScoutTargetIndex = _workerScoutCoordinator.TargetIndex,
            WorkerScoutTargetCount = _workerScoutCoordinator.TargetCount,
            WorkerScoutTargetX = _workerScoutCoordinator.CurrentTarget?.X,
            WorkerScoutTargetY = _workerScoutCoordinator.CurrentTarget?.Y
        };

        Volatile.Write(ref _latestStudioSnapshot, snapshot);
    }

    public void RecordHostFailure(Exception exception)
    {
        if (exception is null)
            return;

        var details = $"exceptionType={exception.GetType().FullName};message={exception.Message}";
        _studioEvents.Publish("lifecycle", "match.host-failed", "error", _lastGameLoop, details);
        ResetProductionPlanSession();
        ResetQueenInjectController();
        _unitObservationMemory.Dispose();
        if (!_writeDiagnostics)
            return;

        _binaryTrace.RecordDecision(_lastGameLoop, "HostFailure", details);
        _openingTrace.RecordEvent("HostFailure", _lastGameLoop, details);
        _baselineRecorder.Write(
            Sc2Diagnostics.OutputDirectory,
            _passiveBaseline ? "passive-baseline" : "active-run");
        _openingTrace.Dispose();
        _workerRouteTrace.Dispose();
        _binaryTrace.Dispose();
    }

    private void ResetProductionPlanSession()
    {
        _productionPlanSession?.Dispose();
        _productionPlanSession = null;
    }

    private void ResetQueenInjectController()
    {
        _zergQueenInject?.Dispose();
        _zergQueenInject = null;
    }

    public void OnEnd(ResponseObservation observation, Result result)
    {
        if (observation is not null && _playerId > 0)
        {
            try
            {
                var resolvedResult = Sc2PlayerResultResolver.GetRequiredResult(observation, _playerId);
                if (resolvedResult != result)
                {
                    _studioEvents.Publish(
                        "lifecycle",
                        "match.result-corrected",
                        "warning",
                        _lastGameLoop,
                        $"playerId={_playerId};adapterResult={result};playerResult={resolvedResult}");
                    result = resolvedResult;
                }
            }
            catch (InvalidOperationException exception)
            {
                _studioEvents.Publish(
                    "lifecycle",
                    "match.result-unresolved",
                    "warning",
                    _lastGameLoop,
                    $"playerId={_playerId};adapterResult={result};reason={exception.Message}");
            }
        }

        if (_writeDiagnostics)
            _binaryTrace.RecordDecision(_lastGameLoop, "MatchEnded",
                $"result={result};observationPresent={observation is not null};observationGameLoop={observation?.Observation?.GameLoop ?? 0};playerResultCount={observation?.PlayerResult?.Count ?? 0}");
        _studioEvents.Publish("lifecycle", "match.ended", "info", _lastGameLoop, $"result={result}");
        var previous = LatestStudioSnapshot;
        if (previous is not null)
            Volatile.Write(ref _latestStudioSnapshot, previous with { Sequence = Interlocked.Increment(ref _studioSnapshotSequence), Lifecycle = "ended", CapturedAtUtc = DateTimeOffset.UtcNow });
        if (_writeDiagnostics)
            _baselineRecorder.Write(
                Sc2Diagnostics.OutputDirectory,
                _passiveBaseline ? "passive-baseline" : "active-run");
        ResetProductionPlanSession();
        ResetQueenInjectController();
        _unitObservationMemory.Dispose();
        _unitBehaviors.RemoveAll();
        _strategyEvidenceCollector.Reset();
        _constructionSiteSafety.Reset();
        if (_raceRuntime is ITerran terranRuntime)
            terranRuntime.Scouting.Reset(_advisorJobBoard);
        _currentStrategyEvidence = Array.Empty<StrategyEvidence>();
        _buildings.Clear();
        _openingProduction.Dispose();
        _openingRally.Dispose();
        _openingSpray.Dispose();
        _openingBuilder.Dispose();
        _supplyDepotExpansion.Dispose();
        _thirdSupplyDepot.Dispose();
        _barracksProduction.Reset();
        _buildJobs.Clear();
        _pendingQuery = null;
        _activeOpenerSubmittedActions = Array.Empty<SC2APIProtocol.Action>();
        _workerAssignments.Clear();
        _currentWorkerAssignmentGenerations.Clear();
        _marineRally.Reset();
        _militaryAssignments.Clear();
        _militaryUnitOwners.Clear();
        _militaryOperationDiagnostics.Clear();
        _militaryActionResultMappings.Clear();
        if (_militaryPlan is not null)
            foreach (var operation in _militaryPlan.Operations)
                _militaryTranslator.Reset(operation.Id);
        PathingTopology = null;
        _openingTrace.Dispose();
        _workerRouteTrace.Dispose();
        _binaryTrace.Dispose();
    }
}
