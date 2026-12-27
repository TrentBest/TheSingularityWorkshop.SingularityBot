using SC2APIProtocol;
using SingularityBot.Observation;
using SingularityBot.Spatial;

namespace SingularityBot.Behavior;

/// <summary>
/// The immutable match-start dependencies supplied to an opener. Openers resolve
/// their own race-specific requirements from the authoritative SC2 game data.
/// </summary>
public sealed record OpeningContext(
    Race ActualRace,
    BotModeDescriptor Mode,
    Sc2GameDataCatalog GameData,
    Sc2RaceProductionProfile ProductionProfile);

/// <summary>
/// A mode-specific early-game controller. Initialization happens once from the
/// bot's OnStart callback; frame advancement and asynchronous SC2 callbacks are
/// then routed to the same instance for the lifetime of the match.
/// </summary>
public interface IOpener
{
    string ModeId { get; }
    string State { get; }
    bool IsComplete { get; }

    bool Initialize(OpeningContext context, out string error);
    IReadOnlyList<SC2APIProtocol.Action> Advance(NormalizedObservation observation);
    RequestQuery TakeQueryRequest();
    void OnQueryResult(ResponseQuery response);
    void OnActionResult(ResponseAction response);
}

/// <summary>
/// Zergling opener adapter. The existing runtime remains responsible for the
/// detailed build/production state machine; this adapter gives it the shared
/// IOpener lifecycle without changing its proven query/result semantics.
/// </summary>
public sealed class ZerglingOpener : IOpener
{
    public const string Id = "zerg.zergling.v1";
    private ZerglingOpeningRuntime _runtime;

    public string ModeId => Id;
    public string State => _runtime?.State ?? "Uninitialized";
    public bool IsComplete => _runtime?.IsComplete ?? false;

    public bool Initialize(OpeningContext context, out string error)
    {
        _runtime = null;
        if (context is null || context.Mode is null || context.GameData is null)
        {
            error = "Opening context, selected mode and authoritative game data are required.";
            return false;
        }
        if (context.ActualRace != Race.Zerg || context.Mode.Race != Race.Zerg ||
            !string.Equals(context.Mode.Id, Id, StringComparison.Ordinal))
        {
            error = $"Zergling opener requires mode '{Id}' and actual race Zerg.";
            return false;
        }
        if (context.ProductionProfile is null)
        {
            error = "Resolved Zergling production profile is unavailable.";
            return false;
        }
        if (!context.GameData.TryGetUniqueUnit("Drone", out var drone) ||
            !context.GameData.TryGetUniqueUnit("SpawningPool", out var pool) ||
            !context.GameData.TryGetUniqueUnit("Zergling", out var zergling) ||
            !context.GameData.TryGetUniqueUnit("Larva", out var larva) ||
            !context.GameData.TryGetAbility(pool.AbilityId, out var buildAbility) ||
            !buildAbility.IsBuilding)
        {
            error = "Required Drone, SpawningPool, Zergling, Larva or building ability game data is unavailable.";
            return false;
        }

        var gatherAbilityIds = context.GameData.AbilitiesById.Values
            .Where(ability =>
                ability.LinkName.Contains("Harvest", StringComparison.OrdinalIgnoreCase) ||
                ability.LinkName.Contains("Gather", StringComparison.OrdinalIgnoreCase))
            .Select(ability => ability.AbilityId)
            .Where(id => id > 0)
            .ToHashSet();

        try
        {
            _runtime = new ZerglingOpeningRuntime(
                drone, pool, buildAbility, context.ProductionProfile,
                zergling, larva, gatherAbilityIds);
        }
        catch (ArgumentException exception)
        {
            error = exception.Message;
            _runtime = null;
            return false;
        }

        error = string.Empty;
        return true;
    }

    public IReadOnlyList<SC2APIProtocol.Action> Advance(NormalizedObservation observation) =>
        _runtime?.OnFrame(observation) ?? Array.Empty<SC2APIProtocol.Action>();

    public RequestQuery TakeQueryRequest() => _runtime?.TakeQueryRequest();

    public void OnQueryResult(ResponseQuery response) => _runtime?.OnQueryResult(response);

    public void OnActionResult(ResponseAction response) => _runtime?.OnActionResult(response);
}

 
/// <summary>
/// Zerg progression opener: reuse the proven Spawning Pool/Zergling slice, then
/// train one Queen from any observed Hatchery, Lair, or Hive. Queen submission
/// remains latched until authoritative production or unit evidence is observed.
/// </summary>
public sealed class ZergQueenOpener : IOpener
{
    public const string Id = "zerg.queen.v1";
    private ZerglingOpeningRuntime _zerglingRuntime;
    private ZergEconomyProductionController _economyProduction;
    private Sc2RaceProductionProfile _queenProfile;
    private Sc2UnitFacts _queen;
    private Sc2UnitFacts _hatchery;
    private uint _lairMorphAbilityId;
    private uint _lairMineralCost;
    private uint _lairVespeneCost;
    private bool _lairMorphSubmitted;
    private bool _lairMorphAcceptedAwaitingObservation;
    private bool _queenSubmitted;
    private bool _queenAcceptedAwaitingObservation;
    private int _queenCompletedBaseline;
    private string _lastEconomyDecision;
    private string _lastQueenBlockReason;
    private bool _complete;
    private bool _mimicWorkerMode;
    private ZergExpansionScoutController _expansionScout;
    private ZergHatcheryExpansionController _hatcheryExpansion;
    private ZergExtractorController _extractor;
    private ZergQueenInjectController _queenInject;
    private ZergQueenTumorController _queenTumor;
    private ZergOverlordCreepScreenController _overlordCreepScreen;
    private bool _overlordCreepScreenActionSubmitted;
    private bool _queenInjectActionSubmitted;
    private bool _queenTumorActionSubmitted;
    private bool _poolPhaseEconomyActionSubmitted;
    private bool _extractorActionSubmitted;
    private bool _initialScoutActionSubmitted;
    private bool _expansionBuildActionSubmitted;
    private string _state = "Uninitialized";

    public string ModeId => Id;
    public string State => _state;
    public bool IsComplete => _complete;

    public bool Initialize(OpeningContext context, out string error)
    {
        _zerglingRuntime = null;
        _economyProduction = null;
        _queenProfile = null;
        _expansionScout = null;
        _hatcheryExpansion = null;
        _extractor = null;
        _queenInject = null;
        _queenTumor = null;
        _overlordCreepScreen = null;
        _overlordCreepScreenActionSubmitted = false;
        _queenInjectActionSubmitted = false;
        _queenTumorActionSubmitted = false;
        _poolPhaseEconomyActionSubmitted = false;
        _extractorActionSubmitted = false;
        _initialScoutActionSubmitted = false;
        _expansionBuildActionSubmitted = false;
        _queen = null;
        _hatchery = null;
        _lairMorphAbilityId = 0;
        _lairMineralCost = 0;
        _lairVespeneCost = 0;
        _lairMorphSubmitted = false;
        _lairMorphAcceptedAwaitingObservation = false;
        _queenSubmitted = false;
        _queenAcceptedAwaitingObservation = false;
        _queenCompletedBaseline = 0;
        _lastEconomyDecision = null;
        _lastQueenBlockReason = null;
        _complete = false;
        _mimicWorkerMode = false;
        _state = "Uninitialized";

        if (context is null || context.Mode is null || context.GameData is null ||
            context.ActualRace != Race.Zerg || context.Mode.Race != Race.Zerg ||
            !string.Equals(context.Mode.Id, Id, StringComparison.Ordinal) ||
            context.ProductionProfile is null ||
            !string.Equals(context.ProductionProfile.ModeId, Id, StringComparison.Ordinal))
        {
            error = $"Zerg Queen opener requires mode '{Id}', actual race Zerg, and its resolved Queen production profile.";
            return false;
        }

        var profiles = Sc2RaceProductionProfileCatalog.CreateDefault();
        if (!profiles.TryResolveGameData(
            "zerg.zergling.v1", Race.Zerg, context.GameData,
            out var zerglingProfile, out var zergling, out var larva, out var profileError))
        {
            error = "Zergling foundation is unavailable: " + profileError;
            return false;
        }
        if (!context.GameData.TryGetUniqueUnit("Drone", out var drone) ||
            !context.GameData.TryGetUniqueUnit("SpawningPool", out var pool) ||
            !context.GameData.TryGetAbility(pool.AbilityId, out var poolBuildAbility) ||
            !poolBuildAbility.IsBuilding ||
            !context.GameData.TryGetUniqueUnit("Queen", out var queen) ||
            !context.GameData.TryGetUniqueUnit("Overlord", out var overlord) ||
            !context.GameData.TryGetUniqueUnit("Hatchery", out var hatchery) ||
            !context.GameData.TryGetAbility(hatchery.AbilityId, out var hatcheryBuildAbility) ||
            !hatcheryBuildAbility.IsBuilding ||
            !context.GameData.TryGetUniqueUnit("Extractor", out var extractor) ||
            !context.GameData.TryGetAbility(extractor.AbilityId, out var extractorBuildAbility) ||
            !extractorBuildAbility.IsBuilding ||
            !context.GameData.TryGetUniqueUnit("Lair", out var lair) ||
            !context.GameData.TryGetAbility(lair.AbilityId, out var lairMorphAbility) ||
            !string.Equals(lairMorphAbility.LinkName, "UpgradeToLair", StringComparison.OrdinalIgnoreCase) ||
            lair.MineralCost <= hatchery.MineralCost ||
            lair.VespeneCost < hatchery.VespeneCost)
        {
            error = "Required Drone, SpawningPool, Queen, Hatchery, or authoritative Pool build ability data is unavailable.";
            return false;
        }

        var gatherAbilityIds = context.GameData.AbilitiesById.Values
            .Where(ability =>
                ability.LinkName.Contains("Harvest", StringComparison.OrdinalIgnoreCase) ||
                ability.LinkName.Contains("Gather", StringComparison.OrdinalIgnoreCase))
            .Select(ability => ability.AbilityId)
            .Where(id => id > 0)
            .ToHashSet();
        if (context.GameData.SmartAbilityId is uint smartGatherAbilityId && smartGatherAbilityId > 0)
            gatherAbilityIds.Add(smartGatherAbilityId);

        try
        {
            _zerglingRuntime = new ZerglingOpeningRuntime(
                drone, pool, poolBuildAbility, zerglingProfile,
                zergling, larva, gatherAbilityIds);
        }
        catch (ArgumentException exception)
        {
            error = exception.Message;
            return false;
        }

        try
        {
            _economyProduction = new ZergEconomyProductionController(drone, overlord, queen, larva);
        }
        catch (ArgumentException exception)
        {
            error = "Zerg economy production could not initialize: " + exception.Message;
            return false;
        }

        var injectAbilityId = context.GameData.ResolveUniquePrimaryAbilityId("Effect_InjectLarva", "QueenSpawnLarva");
        if (injectAbilityId is null)
            Console.WriteLine("[ZergInject] Disabled: authoritative Effect_InjectLarva ability was not uniquely resolved.");
        var tumorAbilityId = context.GameData.ResolveUniquePrimaryAbilityId("Build_CreepTumor_Queen");
        if (tumorAbilityId is not uint resolvedTumorAbility ||
            !context.GameData.TryGetAbility(resolvedTumorAbility, out var tumorAbility) ||
            !tumorAbility.IsBuilding)
        {
            tumorAbilityId = null;
            Console.WriteLine("[ZergQueenTumor] Disabled: authoritative Build_CreepTumor_Queen ability was not uniquely resolved as a building ability.");
        }

        try
        {
            if (context.GameData.MoveAbilityId is not uint requiredExpansionMoveAbilityId || requiredExpansionMoveAbilityId == 0)
            {
                error = "Authoritative Move ability is required to preposition the natural-expansion Drone.";
                return false;
            }
            _hatcheryExpansion = new ZergHatcheryExpansionController(
                drone, hatchery, hatcheryBuildAbility, requiredExpansionMoveAbilityId, gatherAbilityIds);
            _extractor = new ZergExtractorController(
                drone, extractor, extractorBuildAbility, gatherAbilityIds);
            _queenInject = injectAbilityId is uint resolvedInjectAbilityId
                ? new ZergQueenInjectController(resolvedInjectAbilityId)
                : null;
            _queenTumor = tumorAbilityId is uint resolvedTumorAbilityId &&
                context.GameData.MoveAbilityId is uint resolvedMoveAbilityId
                    ? new ZergQueenTumorController(resolvedMoveAbilityId, resolvedTumorAbilityId)
                    : null;
            _overlordCreepScreen = context.GameData.MoveAbilityId is uint creepMoveAbilityId &&
                context.GameData.GenerateCreepAbilityId is uint generateCreepAbilityId
                    ? new ZergOverlordCreepScreenController(creepMoveAbilityId, generateCreepAbilityId)
                    : null;
        }
        catch (ArgumentException exception)
        {
            error = "Zerg expansion/Extractor construction could not initialize: " + exception.Message;
            return false;
        }

        _queenProfile = context.ProductionProfile;
        _queen = queen;
        _hatchery = hatchery;
        _lairMorphAbilityId = lairMorphAbility.AbilityId;
        _lairMineralCost = lair.MineralCost - hatchery.MineralCost;
        _lairVespeneCost = lair.VespeneCost - hatchery.VespeneCost;
        _expansionScout = context.GameData.MoveAbilityId is uint expansionMoveAbilityId
            ? new ZergExpansionScoutController(expansionMoveAbilityId)
            : null;
        if (_expansionScout is null)
            Console.WriteLine("[ZergExpansionScout] Disabled: authoritative Move ability data was not resolved.");
        if (_queenTumor is null && tumorAbilityId is not null)
            Console.WriteLine("[ZergQueenTumor] Disabled: authoritative Move ability data was not uniquely resolved.");
        if (_overlordCreepScreen is null)
            Console.WriteLine("[ZergOverlordCreep] Disabled: authoritative GenerateCreep or Move ability data was not uniquely resolved.");
        _state = "BuildingPool";
        error = string.Empty;
        return true;
    }

    /// <summary>
    /// Mimic mode delegates construction, production, army and tactical choices
    /// to the human while maintaining a 30-Drone economy and Overlord supply.
    /// </summary>
    public IReadOnlyList<SC2APIProtocol.Action> AdvanceMimicWorkers(NormalizedObservation observation)
    {
        ArgumentNullException.ThrowIfNull(observation);
        _mimicWorkerMode = true;
        if (_economyProduction is null)
            return Array.Empty<SC2APIProtocol.Action>();

        var action = _economyProduction.TryCreateAction(
            observation,
            ZergEconomyProductionController.StrategicDroneTarget,
            reserveQueenMinerals: false);
        _state = "MimicWorkers:" + _economyProduction.LastDecision;
        return action is null
            ? Array.Empty<SC2APIProtocol.Action>()
            : new[] { action };
    }

    public IReadOnlyList<SC2APIProtocol.Action> Advance(NormalizedObservation observation) =>
        Advance(observation, null);

    public IReadOnlyList<SC2APIProtocol.Action> Advance(
        NormalizedObservation observation,
        SpatialMap spatialMap)
    {
        if (_zerglingRuntime is null || _queenProfile is null || _queen is null || _hatchery is null)
            return Array.Empty<SC2APIProtocol.Action>();

        // Military opening actions own the command channel until the
        // Zergling runtime completes. Suspended scout jobs remain in the catalog
        // and resume at the queue tail instead of competing with combat control.
        if (!_zerglingRuntime.IsComplete)
            _expansionScout?.SuspendForPreemption();
        else
            _expansionScout?.ResumeAfterPreemption();

        // Keep the persistent scout-job dispatcher alive throughout the opener.
        // It reserves one objective at a time and reconciles observed orders;
        // it is not a one-shot first-natural command. Do not let another opener
        // action overtake its pending result callback.
        if (_initialScoutActionSubmitted)
        {
            _state = "ExpansionScout:AwaitingActionResult";
            return Array.Empty<SC2APIProtocol.Action>();
        }
        if (_expansionScout is not null)
        {
            var initialScoutAction = _expansionScout.Advance(observation, spatialMap);
            if (initialScoutAction.Count > 0)
            {
                _initialScoutActionSubmitted = true;
                _state = "ExpansionScout:FirstNatural";
                return initialScoutAction;
            }
        }

        if (!_zerglingRuntime.IsComplete)
        {
            var zerglingActions = _zerglingRuntime.OnFrame(observation);
            if (zerglingActions.Count > 0)
            {
                _state = "Zergling:" + _zerglingRuntime.State;
                return zerglingActions;
            }

            // The construction Drone has now been authoritatively replaced.
            // Use the Pool's construction window to restore one or two workers
            // before the first Zergling pair, without competing with the builder,
            // replacement Egg, or an unresolved production submission.
            if (_zerglingRuntime.CanProduceWorkersWhilePoolConstructs &&
                _economyProduction is not null)
            {
                var earlyDroneAction = _economyProduction.TryCreateAction(observation, 14);
                LogEconomyDecision(observation);
                if (earlyDroneAction is not null)
                {
                    _poolPhaseEconomyActionSubmitted = true;
                    _state = "PoolConstruction:" + _economyProduction.LastDecision;
                    return new[] { earlyDroneAction };
                }
                if (_economyProduction.HasPendingAction)
                {
                    _state = "PoolConstruction:" + _economyProduction.LastDecision;
                    return Array.Empty<SC2APIProtocol.Action>();
                }
            }

            _state = "Zergling:" + _zerglingRuntime.State;
            return Array.Empty<SC2APIProtocol.Action>();
        }

        // The old Zerg slice stopped after its first pair and left no macro
        // producer behind. Match Terran's one-order/evidence-gated discipline:
        // restore supply, grow the Drone line, then resume Queen coverage.
        // The Pool-construction window may first restore the worker line to
        // fourteen after its builder replacement is observed. Once the Pool is
        // complete, hold the staged macro target at thirteen until the expansion,
        // three-Queen natural assignment, Extractor and first Lair have landed;
        // then resume the normal per-base worker target.
        var desiredQueens = ZergQueenProductionTargetPolicy.GetDesiredQueenCount(observation);
        var progress = Sc2RaceProductionProgressReconciler.Reconcile(_queenProfile, _queen, observation);
        var lairCompleteForEconomy = observation.Units.Any(unit =>
            unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
            !observation.DeadUnitTags.Contains(unit.Tag) && unit.BuildProgress >= 1f &&
            (unit.UnitKind.Equals("Lair", StringComparison.OrdinalIgnoreCase) ||
             unit.UnitKind.Equals("Hive", StringComparison.OrdinalIgnoreCase)));
        var techMilestoneComplete = _hatcheryExpansion?.IsComplete == true &&
            _extractor?.IsComplete == true && lairCompleteForEconomy &&
            progress.AccountedUnits >= desiredQueens;
        var desiredWorkerCount = techMilestoneComplete ? (int?)null : 13;

        // First let the economy controller reconcile any outstanding order and
        // restore urgent Overlord supply. Temporarily suppress only a *new Drone*
        // order so the expansion can reserve and dispatch its builder before the
        // mineral bank reaches the Hatchery's 350-mineral cost.
        var supplyOrPendingAction = _economyProduction?.TryCreateAction(
            observation, desiredWorkerCount, allowDroneProduction: false);
        LogEconomyDecision(observation);
        if (supplyOrPendingAction is not null)
        {
            _state = "Economy:" + _economyProduction!.LastDecision;
            return new[] { supplyOrPendingAction };
        }
        if (_economyProduction?.HasPendingAction == true ||
            _economyProduction?.LastDecision.EndsWith("-order-observed", StringComparison.Ordinal) == true)
        {
            _state = "Economy:" + _economyProduction.LastDecision;
            return Array.Empty<SC2APIProtocol.Action>();
        }

        // Once the staged worker target is met, or as soon as the bank is within
        // 50 minerals of the Hatchery cost, preposition the natural builder.
        var liveDroneCount = observation.Units.Count(unit =>
            unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
            !observation.DeadUnitTags.Contains(unit.Tag) &&
            unit.UnitKind.Equals("Drone", StringComparison.OrdinalIgnoreCase));
        var expansionPreparationThreshold = _hatchery.MineralCost > 50
            ? _hatchery.MineralCost - 50
            : _hatchery.MineralCost;
        var expansionPreparationReady = observation.Minerals >= expansionPreparationThreshold ||
            liveDroneCount >= 13 || _hatcheryExpansion?.IsStarted == true;
        var expansionActions = expansionPreparationReady
            ? _hatcheryExpansion?.Advance(observation, spatialMap) ?? Array.Empty<SC2APIProtocol.Action>()
            : Array.Empty<SC2APIProtocol.Action>();
        if (expansionActions.Count > 0)
        {
            _expansionBuildActionSubmitted = true;
            _state = "Expansion:DronePrepositionOrHatcheryBuild";
            return expansionActions;
        }

        if (_hatcheryExpansion?.HasReservedBuilder == true)
        {
            // Do not spend the final Hatchery bank on another Drone while the
            // reserved builder is validating, travelling, or waiting at the site.
            _state = "Expansion:" + _hatcheryExpansion.State;
            return Array.Empty<SC2APIProtocol.Action>();
        }

        // Once Queen one is complete and the natural Hatchery is observed
        // constructing, begin the main Extractor before spending on optional
        // worker growth. This is the gas prerequisite for the immediate Lair.
        if (_hatcheryExpansion?.IsStarted == true && progress.CompletedUnits >= 1 &&
            _extractor is not null && !_extractor.IsComplete)
        {
            var extractorAction = _extractor.Advance(observation, _hatcheryExpansion.MainHatcheryTag);
            if (extractorAction.Count > 0)
            {
                _extractorActionSubmitted = true;
                _state = "Extractor:BuildSubmitted";
                return extractorAction;
            }
        }

        // The first completed Queen plus a completed Extractor unlocks the
        // primary Lair. Keep the Drone queue from consuming its mineral reserve
        // while the required 150/100 bank accumulates.
        var lairAction = AdvancePrimaryLairMorph(observation, progress);
        if (lairAction.Count > 0)
            return lairAction;
        if (string.Equals(_state, "AwaitingLairResources", StringComparison.Ordinal))
            return Array.Empty<SC2APIProtocol.Action>();

        // If no builder could be reserved or placement was rejected, let normal
        // worker production continue while the next expansion attempt is prepared.
        var economyAction = _economyProduction?.TryCreateAction(observation, desiredWorkerCount);
        LogEconomyDecision(observation);
        if (economyAction is not null)
        {
            _state = "Economy:" + _economyProduction!.LastDecision;
            return new[] { economyAction };
        }
        if (_economyProduction?.HasPendingAction == true ||
            _economyProduction?.LastDecision.EndsWith("-order-observed", StringComparison.Ordinal) == true)
        {
            _state = "Economy:" + _economyProduction.LastDecision;
            return Array.Empty<SC2APIProtocol.Action>();
        }

        if (progress.AccountedUnits >= 1 && _queenInject is not null)
        {
            var injectAction = _queenInject.Advance(observation, _hatcheryExpansion?.MainHatcheryTag);
            if (_queenInjectActionSubmitted && !_queenInject.HasPendingAction)
                _queenInjectActionSubmitted = false;
            if (injectAction.Count > 0)
            {
                _queenInjectActionSubmitted = true;
                _state = "Queen:MainInjectSubmitted";
                return injectAction;
            }
        }

        // Queen one belongs to the main. The natural raises the target to three;
        // the first completed Lair raises it to four.
        if (progress.CompletedUnits > _queenCompletedBaseline ||
            progress.InProgressOrders > 0 || progress.InProgressUnits > 0)
        {
            _queenSubmitted = false;
            _queenAcceptedAwaitingObservation = false;
        }

        var remaining = desiredQueens - progress.AccountedUnits;
        if (remaining <= 0 && progress.InProgressOrders == 0 && progress.InProgressUnits == 0)
        {
            _queenSubmitted = false;
            _queenAcceptedAwaitingObservation = false;
            if (_hatcheryExpansion?.IsComplete != true)
            {
                _complete = false;
                _state = "AwaitingNaturalHatcheryCompletion";
                return Array.Empty<SC2APIProtocol.Action>();
            }
            _complete = true;
            _state = "QueenMilestoneSatisfied";
            return CreepScreenOnly(observation, spatialMap);
        }

        _complete = false;
        if (progress.InProgressOrders > 0 || progress.InProgressUnits > 0)
        {
            _queenSubmitted = false;
            _queenAcceptedAwaitingObservation = false;
            _state = "GrowingQueenCoverage";
            return Array.Empty<SC2APIProtocol.Action>();
        }
        if (_queenSubmitted || _queenAcceptedAwaitingObservation)
        {
            _state = "AwaitingQueenObservation";
            return Array.Empty<SC2APIProtocol.Action>();
        }

        IReadOnlySet<ulong> unavailableQueenProducers = null;
        if (desiredQueens == 3 &&
            _hatcheryExpansion?.MainHatcheryTag is ulong mainHatcheryTag &&
            _hatcheryExpansion.ExpansionHatcheryTag is not null)
            unavailableQueenProducers = new HashSet<ulong> { mainHatcheryTag };

        var translation = Sc2RaceProductionActionTranslator.Translate(
            _queenProfile, _queen, _hatchery, observation, remaining,
            unavailableProducerTags: unavailableQueenProducers);
        if (translation.IsBlocked)
        {
            var blockReason = translation.BlockReason ?? "unspecified";
            if (!string.Equals(_lastQueenBlockReason, blockReason, StringComparison.Ordinal))
            {
                Console.WriteLine($"[ZergQueen] Production blocked: {blockReason}; minerals={observation.Minerals}, gas={observation.Vespene}, supply={observation.FoodUsed}/{observation.FoodCap}, desired={desiredQueens}, accounted={progress.AccountedUnits}.");
                _lastQueenBlockReason = blockReason;
            }
            _state = "AwaitingQueenResourcesOrProducer";
            return Array.Empty<SC2APIProtocol.Action>();
        }

        _lastQueenBlockReason = null;
        _queenCompletedBaseline = progress.CompletedUnits;
        _queenSubmitted = true;
        _state = "QueenSubmitted";
        Console.WriteLine($"[ZergQueen] Submitting Queen order from town-hall producer tags [{string.Join(",", translation.ProducerTags)}] (Hatchery/Lair/Hive); authoritative Queen cost={_queen.MineralCost} minerals/{_queen.VespeneCost} gas, bank={observation.Minerals}/{observation.Vespene}, supply={observation.FoodUsed}/{observation.FoodCap}, accounted={progress.AccountedUnits}/{desiredQueens}.");
        return new[] { translation.Actions[0] };
    }

    private IReadOnlyList<SC2APIProtocol.Action> AdvancePrimaryLairMorph(
        NormalizedObservation observation,
        Sc2RaceProductionProgress progress)
    {
        if (progress.CompletedUnits < 1 || _extractor?.IsComplete != true ||
            _lairMorphSubmitted || _lairMorphAcceptedAwaitingObservation)
            return Array.Empty<SC2APIProtocol.Action>();

        if (observation.Units.Any(unit =>
            unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
            !observation.DeadUnitTags.Contains(unit.Tag) &&
            (unit.UnitKind.Equals("Lair", StringComparison.OrdinalIgnoreCase) ||
             unit.UnitKind.Equals("Hive", StringComparison.OrdinalIgnoreCase))))
        {
            _lairMorphAcceptedAwaitingObservation = true;
            _state = "LairMorphObserved";
            return Array.Empty<SC2APIProtocol.Action>();
        }

        var mainHatcheryTag = _hatcheryExpansion?.MainHatcheryTag;
        var hatchery = observation.Units.FirstOrDefault(unit =>
            unit.Tag == mainHatcheryTag && unit.Alliance == UnitAlliance.Self &&
            unit.IsLiveVisible && !observation.DeadUnitTags.Contains(unit.Tag) &&
            unit.BuildProgress >= 1f &&
            unit.UnitKind.Equals("Hatchery", StringComparison.OrdinalIgnoreCase));
        if (hatchery is null)
            return Array.Empty<SC2APIProtocol.Action>();

        if (hatchery.Orders.Any(order => order.AbilityId == _lairMorphAbilityId))
        {
            _lairMorphAcceptedAwaitingObservation = true;
            _state = "LairMorphObserved";
            return Array.Empty<SC2APIProtocol.Action>();
        }
        if (observation.Minerals < _lairMineralCost ||
            observation.Vespene < _lairVespeneCost)
        {
            _state = "AwaitingLairResources";
            return Array.Empty<SC2APIProtocol.Action>();
        }

        _lairMorphSubmitted = true;
        _state = "LairMorphSubmitted";
        Console.WriteLine($"[ZergTech] First Queen complete and main Extractor online; submitting Lair morph from primary Hatchery {hatchery.Tag}; cost={_lairMineralCost} minerals/{_lairVespeneCost} gas.");
        return new[]
        {
            new SC2APIProtocol.Action
            {
                ActionRaw = new ActionRaw
                {
                    UnitCommand = new ActionRawUnitCommand
                    {
                        AbilityId = checked((int)_lairMorphAbilityId),
                        UnitTags = { hatchery.Tag },
                        QueueCommand = false
                    }
                }
            }
        };
    }

    private void LogEconomyDecision(NormalizedObservation observation)
    {
        var decision = _economyProduction?.LastDecision ?? "unavailable";
        if (string.Equals(_lastEconomyDecision, decision, StringComparison.Ordinal))
            return;

        _lastEconomyDecision = decision;
        var drones = observation.Units.Count(unit =>
            unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
            !observation.DeadUnitTags.Contains(unit.Tag) &&
            unit.UnitKind.Equals("Drone", StringComparison.OrdinalIgnoreCase));
        var bases = observation.Units.Count(unit =>
            unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
            !observation.DeadUnitTags.Contains(unit.Tag) && unit.BuildProgress >= 1f &&
            (unit.UnitKind.Equals("Hatchery", StringComparison.OrdinalIgnoreCase) ||
             unit.UnitKind.Equals("Lair", StringComparison.OrdinalIgnoreCase) ||
             unit.UnitKind.Equals("Hive", StringComparison.OrdinalIgnoreCase)));
        Console.WriteLine($"[ZergEconomy] decision={decision}; Drones={drones}, completedBases={bases}, minerals={observation.Minerals}, gas={observation.Vespene}, supply={observation.FoodUsed}/{observation.FoodCap}.");
    }

    private IReadOnlyList<SC2APIProtocol.Action> AdvanceQueenTumor(
        NormalizedObservation observation,
        SpatialMap spatialMap)
    {
        if (_queenTumor is null)
            return Array.Empty<SC2APIProtocol.Action>();

        var tumorAction = _queenTumor.Advance(
            observation, spatialMap, _queenInject?.InjectorQueenTag,
            _hatcheryExpansion?.MainHatcheryTag);
        if (_queenTumorActionSubmitted && !_queenTumor.HasPendingAction)
            _queenTumorActionSubmitted = false;
        if (tumorAction.Count > 0)
        {
            _queenTumorActionSubmitted = true;
            _state = "QueenTumor:" + _queenTumor.State;
            return tumorAction;
        }

        _state = "QueenTumor:" + _queenTumor.State;
        return Array.Empty<SC2APIProtocol.Action>();
    }

    private IReadOnlyList<SC2APIProtocol.Action> CreepScreenOnly(
        NormalizedObservation observation,
        SpatialMap spatialMap)
    {
        // The IOpener callback currently resolves one submitted action at a time.
        // Do not mix creep commands into a frame while a Queen result is pending.
        if (_queenSubmitted || _queenAcceptedAwaitingObservation ||
            _queenInjectActionSubmitted || _queenTumorActionSubmitted)
            return Array.Empty<SC2APIProtocol.Action>();

        var completedLairTech = observation.Units.Any(unit =>
            unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
            !observation.DeadUnitTags.Contains(unit.Tag) && unit.BuildProgress >= 1f &&
            (unit.UnitKind.Equals("Lair", StringComparison.OrdinalIgnoreCase) ||
             unit.UnitKind.Equals("Hive", StringComparison.OrdinalIgnoreCase)));
        if (!completedLairTech)
        {
            var morphingLair = observation.Units.Any(unit =>
                unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                !observation.DeadUnitTags.Contains(unit.Tag) &&
                unit.UnitKind.Equals("Lair", StringComparison.OrdinalIgnoreCase));
            if (morphingLair || _lairMorphSubmitted || _lairMorphAcceptedAwaitingObservation)
                return Array.Empty<SC2APIProtocol.Action>();

            if (_extractor?.IsComplete != true)
            {
                var extractorAction = _extractor?.Advance(observation, _hatcheryExpansion?.MainHatcheryTag)
                    ?? Array.Empty<SC2APIProtocol.Action>();
                if (extractorAction.Count > 0)
                {
                    _extractorActionSubmitted = true;
                    _state = "Extractor:BuildSubmitted";
                    return extractorAction;
                }
                _state = "AwaitingExtractorBeforeLair";
                return Array.Empty<SC2APIProtocol.Action>();
            }

            var mainHatcheryTag = _hatcheryExpansion?.MainHatcheryTag;
            var hatchery = observation.Units.FirstOrDefault(unit =>
                unit.Tag == mainHatcheryTag && unit.Alliance == UnitAlliance.Self &&
                unit.IsLiveVisible && !observation.DeadUnitTags.Contains(unit.Tag) &&
                unit.BuildProgress >= 1f &&
                unit.UnitKind.Equals("Hatchery", StringComparison.OrdinalIgnoreCase));
            if (hatchery is null)
                return AdvanceQueenTumor(observation, spatialMap);
            if (observation.Minerals < _lairMineralCost ||
                observation.Vespene < _lairVespeneCost)
                return AdvanceQueenTumor(observation, spatialMap);

            if (hatchery.Orders.Any(order => order.AbilityId == _lairMorphAbilityId))
            {
                _lairMorphAcceptedAwaitingObservation = true;
                return Array.Empty<SC2APIProtocol.Action>();
            }

            _lairMorphSubmitted = true;
            _state = "LairMorphSubmitted";
            Console.WriteLine($"[ZergTech] Submitting Lair morph from Hatchery {hatchery.Tag}; cost={_lairMineralCost} minerals/{_lairVespeneCost} gas.");
            return new[]
            {
                new SC2APIProtocol.Action
                {
                    ActionRaw = new ActionRaw
                    {
                        UnitCommand = new ActionRawUnitCommand
                        {
                            AbilityId = checked((int)_lairMorphAbilityId),
                            UnitTags = { hatchery.Tag },
                            QueueCommand = false
                        }
                    }
                }
            };
        }

        _lairMorphSubmitted = false;
        _lairMorphAcceptedAwaitingObservation = false;
        // Queen tumors establish the connected frontier first. When the Queen
        // controller has no command/query in flight, a verified Overlord can
        // extend the screen behind the visible force without being mistaken for
        // a Queen-laid tumor.
        var tumorActions = AdvanceQueenTumor(observation, spatialMap);
        if (tumorActions.Count > 0 || _queenTumor?.HasPendingPlacementQuery == true ||
            _queenTumorActionSubmitted)
            return tumorActions;

        var creepActions = _overlordCreepScreen?.Advance(observation) ?? Array.Empty<SC2APIProtocol.Action>();
        if (_overlordCreepScreenActionSubmitted && _overlordCreepScreen?.HasPendingAction != true)
            _overlordCreepScreenActionSubmitted = false;
        if (creepActions.Count > 0)
        {
            _overlordCreepScreenActionSubmitted = true;
            _state = "OverlordCreepScreen:CommandSubmitted";
            return creepActions;
        }
        return Array.Empty<SC2APIProtocol.Action>();
    }

    public RequestQuery TakeQueryRequest()
    {
        if (_zerglingRuntime is not null && !_zerglingRuntime.IsComplete)
            return _zerglingRuntime.TakeQueryRequest();
        var expansionQuery = _hatcheryExpansion?.TakeQueryRequest();
        return expansionQuery ?? _queenTumor?.TakeQueryRequest();
    }

    public void OnQueryResult(ResponseQuery response)
    {
        if (_zerglingRuntime is not null && !_zerglingRuntime.IsComplete)
        {
            _zerglingRuntime.OnQueryResult(response);
            return;
        }
        if (_hatcheryExpansion?.HasPendingPlacementQuery == true)
        {
            _hatcheryExpansion.OnQueryResult(response);
            return;
        }
        if (_queenTumor?.HasPendingPlacementQuery == true)
            _queenTumor.OnQueryResult(response);
    }

    public void OnActionResult(ResponseAction response)
    {
        if (_mimicWorkerMode)
        {
            _economyProduction?.OnActionResult(response);
            return;
        }
        if (_initialScoutActionSubmitted)
        {
            if (response?.Result is not { Count: > 0 })
                return;
            _expansionScout?.OnActionResult(response);
            _initialScoutActionSubmitted = false;
            return;
        }
        if (_poolPhaseEconomyActionSubmitted)
        {
            if (response?.Result is not { Count: > 0 })
                return;
            _economyProduction?.OnActionResult(response);
            _poolPhaseEconomyActionSubmitted = false;
            return;
        }
        if (_zerglingRuntime is not null && !_zerglingRuntime.IsComplete)
        {
            _zerglingRuntime.OnActionResult(response);
            return;
        }
        if (_queenInjectActionSubmitted)
        {
            if (response?.Result is not { Count: > 0 })
                return;
            _queenInject?.OnActionResult(response);
            _queenInjectActionSubmitted = false;
            return;
        }
        if (_queenTumorActionSubmitted)
        {
            if (response?.Result is not { Count: > 0 })
                return;
            _queenTumor?.OnActionResult(response);
            _queenTumorActionSubmitted = false;
            return;
        }
        if (_overlordCreepScreenActionSubmitted)
        {
            if (response?.Result is not { Count: > 0 })
                return;
            _overlordCreepScreen?.OnActionResult(response);
            _overlordCreepScreenActionSubmitted = false;
            return;
        }
        if (_extractorActionSubmitted)
        {
            if (response?.Result is not { Count: > 0 })
                return;
            _extractor?.OnActionResult(response);
            _extractorActionSubmitted = false;
            return;
        }
        if (_expansionBuildActionSubmitted)
        {
            if (response?.Result is not { Count: > 0 })
                return;
            _hatcheryExpansion?.OnActionResult(response);
            _expansionBuildActionSubmitted = false;
            return;
        }
        if (_economyProduction?.HasPendingAction == true)
        {
            _economyProduction.OnActionResult(response);
            return;
        }
        if (_lairMorphSubmitted)
        {
            if (response is null || response.Result.Count == 0)
                return;
            _lairMorphSubmitted = false;
            if (response.Result[0] == ActionResult.Success)
                _lairMorphAcceptedAwaitingObservation = true;
            else
                _state = "LairMorphRejected";
            return;
        }
        if (!_queenSubmitted || response is null || response.Result.Count == 0)
            return;

        _queenSubmitted = false;
        if (response.Result[0] == ActionResult.Success)
        {
            _queenAcceptedAwaitingObservation = true;
            _state = "AwaitingQueenObservation";
            Console.WriteLine("[ZergQueen] Queen order accepted; waiting for authoritative Egg/unit observation.");
        }
        else
        {
            _state = "QueenOrderRejected";
            Console.WriteLine($"[ZergQueen] Queen order rejected: {response.Result[0]}.");
        }
    }
}

/// <summary>Protoss adapter for the shared Pylon/Gateway/first-unit opening runtime.</summary>
public sealed class ProtossZealotOpener : IOpener
{
    public const string Id = "protoss.zealot.v1";
    private ProtossZealotOpeningRuntime _runtime;
    public string ModeId => Id;
    public string State => _runtime?.State ?? "Uninitialized";
    public bool IsComplete => _runtime?.IsComplete ?? false;

    public bool Initialize(OpeningContext context, out string error)
    {
        _runtime = null;
        if (context is null || context.Mode is null || context.GameData is null ||
            context.ActualRace != Race.Protoss || context.Mode.Race != Race.Protoss ||
            !string.Equals(context.Mode.Id, Id, StringComparison.Ordinal))
        {
            error = $"Protoss Zealot opener requires mode '{Id}' and actual race Protoss.";
            return false;
        }
        if (context.ProductionProfile is null ||
            !context.GameData.TryGetUniqueUnit("Probe", out var probe) ||
            !context.GameData.TryGetUniqueUnit("Pylon", out var pylon) ||
            !context.GameData.TryGetUniqueUnit("Gateway", out var gateway) ||
            !context.GameData.TryGetUniqueUnit("Zealot", out var zealot) ||
            !context.GameData.TryGetAbility(pylon.AbilityId, out var pylonBuild) || !pylonBuild.IsBuilding ||
            !context.GameData.TryGetAbility(gateway.AbilityId, out var gatewayBuild) || !gatewayBuild.IsBuilding)
        {
            error = "Required Probe, Pylon, Gateway, Zealot or authoritative building abilities are unavailable.";
            return false;
        }
        var gatherAbilityIds = context.GameData.AbilitiesById.Values
            .Where(ability =>
                ability.LinkName.Contains("Harvest", StringComparison.OrdinalIgnoreCase) ||
                ability.LinkName.Contains("Gather", StringComparison.OrdinalIgnoreCase))
            .Select(ability => ability.AbilityId)
            .Where(id => id > 0)
            .ToHashSet();
        try
        {
            _runtime = new ProtossZealotOpeningRuntime(
                probe, pylon, gateway, zealot, pylonBuild, gatewayBuild,
                context.ProductionProfile, gatherAbilityIds);
        }
        catch (ArgumentException exception)
        {
            error = exception.Message;
            _runtime = null;
            return false;
        }
        error = string.Empty;
        return true;
    }

    public IReadOnlyList<SC2APIProtocol.Action> Advance(NormalizedObservation observation) =>
        _runtime?.OnFrame(observation) ?? Array.Empty<SC2APIProtocol.Action>();
    public RequestQuery TakeQueryRequest() => _runtime?.TakeQueryRequest();
    public void OnQueryResult(ResponseQuery response) => _runtime?.OnQueryResult(response);
    public void OnActionResult(ResponseAction response) => _runtime?.OnActionResult(response);
}
