 
using SC2APIProtocol;
using SingularityBot.Observation;
using TheSingularityWorkshop.FSM_API;
using FsmApi = SingularityBot.Behavior.BotFsmApi;
using FSMHandle = SingularityBot.Behavior.BotFsmHandle;

namespace SingularityBot.Behavior;

/// <summary>
/// Keeps SCV production running from every available Command Center.
/// FSM_API owns the request lifecycle; observations and action results are facts
/// supplied by the SC2 adapter.
/// </summary>
public sealed class Sc2OpeningProductionController : IDisposable
{
    public const string FsmName = "SingularityBot.OpeningScvProduction";
    public const string ProcessingGroup = "SingularityBot.OpeningProduction";
    private const string Ready = "Ready";
    private const string AwaitingEvidence = "AwaitingEvidence";

    private readonly OpeningProductionContext _context = new();
    private readonly FSMHandle _handle;

    public Sc2OpeningProductionController()
    {
        EnsureDefinition();
        _handle = FsmApi.Create.CreateInstance(FsmName, _context, ProcessingGroup);
    }

    /// <summary>The authoritative FSM_API state for this production request lifecycle.</summary>
    public string CurrentState => _handle.CurrentState;
    public bool IsAwaitingObservedOrder => _handle.CurrentState == AwaitingEvidence;
    public bool HasObservedTrainingOrder => _context.HasObservedTrainingOrder;
    public string LastScheduleBlockReason { get; private set; } = string.Empty;
    public OpeningProductionScheduleDecision? LastScheduleDecision { get; private set; }

    public SC2APIProtocol.Action TryCreateScvTrainingAction(
        NormalizedObservation observation,
        Sc2GameDataCatalog gameData,
        uint reservedMinerals = 0,
        ulong? reservedCommandCenterTag = null,
        bool barracksCommitted = false,
        uint? barracksCompletionGameLoop = null,
        uint scvBuildTimeGameLoops = 0,
        uint productionHandoffBufferGameLoops = 0)
    {
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(gameData);

        var commandCenters = observation.Units
            .Where(unit => unit.Alliance == UnitAlliance.Self &&
                           unit.IsLiveVisible &&
                           unit.HasPosition &&
                           !observation.DeadUnitTags.Contains(unit.Tag) &&
                           (unit.UnitKind.Equals("CommandCenter", StringComparison.OrdinalIgnoreCase) ||
                            unit.UnitKind.Equals("OrbitalCommand", StringComparison.OrdinalIgnoreCase)))
            .OrderBy(unit => unit.Tag)
            .ToArray();

        _context.ApplyObservation(
            observation.GameLoop,
            gameData.ScvTrainAbilityId is > 0 &&
            commandCenters.Any(center => center.Orders.Any(order =>
                order.AbilityId == gameData.ScvTrainAbilityId.Value)));
        FsmApi.Interaction.Update(ProcessingGroup);

        if (_handle.CurrentState != Ready ||
            gameData.ScvTrainAbilityId is not > 0 ||
            gameData.ScvMineralCost == 0 ||
            commandCenters.Length == 0)
            return null;

        var schedule = Sc2OpeningProductionSchedulePlanner.Evaluate(
            observation.GameLoop,
            barracksCommitted,
            barracksCompletionGameLoop,
            scvBuildTimeGameLoops,
            productionHandoffBufferGameLoops);
        LastScheduleDecision = schedule;
        if (!schedule.IsEligible)
        {
            var reason = schedule.Reason switch
            {
                "barracks-completion-loop-unavailable" =>
                    "Barracks completion loop is unavailable; holding production until the Orbital handoff.",
                "scv-build-duration-unavailable" =>
                    "SCV build duration is unavailable; holding production until the Orbital handoff.",
                _ => $"SCV deadline conflict ({schedule.Reason})."
            };
            if (!string.Equals(LastScheduleBlockReason, reason, StringComparison.Ordinal))
                Console.WriteLine("[Production] HOLD SCV: " + reason);
            LastScheduleBlockReason = reason;
            return null;
        }
        LastScheduleBlockReason = string.Empty;

        if (observation.Minerals < gameData.ScvMineralCost ||
            observation.Minerals - gameData.ScvMineralCost < reservedMinerals ||
            observation.FoodCap < observation.FoodUsed ||
            observation.FoodCap - observation.FoodUsed < gameData.ScvFoodRequired)
            return null;

        var idleCommandCenter = commandCenters.FirstOrDefault(center =>
            !center.HasOrders && center.Tag != reservedCommandCenterTag);
        if (idleCommandCenter is null)
            return null;

        var action = new SC2APIProtocol.Action
        {
            ActionRaw = new ActionRaw
            {
                UnitCommand = new ActionRawUnitCommand
                {
                    AbilityId = checked((int)gameData.ScvTrainAbilityId.Value),
                    UnitTags = { idleCommandCenter.Tag },
                    QueueCommand = false
                }
            }
        };

        _context.MarkSubmitted(observation.GameLoop);
        FsmApi.Interaction.Update(ProcessingGroup);
        return action;
    }

    public void OnActionResult(ActionResult? result)
    {
        if (result is null || result != ActionResult.Success)
        {
            _context.MarkRejected();
            FsmApi.Interaction.Update(ProcessingGroup);
            _context.ClearRejection();
        }
    }

    public void Dispose()
    {
        _context.IsValid = false;
        FsmApi.Interaction.DestroyInstance(_handle);
    }

    private static void EnsureDefinition()
    {
        if (FsmApi.Interaction.Exists(FsmName, ProcessingGroup))
            return;

        FsmApi.Create.CreateFiniteStateMachine(
                FsmName,
                processRate: -1,
                processingGroup: ProcessingGroup)
            .State(Ready, null, null, null)
            .State(AwaitingEvidence, null, null, null)
            .WithInitialState(Ready)
            .Transition(Ready, AwaitingEvidence, HasSubmissionRequest)
            .Transition(AwaitingEvidence, Ready, HasResolutionEvidence)
            .BuildDefinition();
    }

    // Named condition functions keep the transition contract inspectable and testable.
    private static bool HasSubmissionRequest(IStateContext context) =>
        context is OpeningProductionContext production && production.SubmissionRequested;

    private static bool HasResolutionEvidence(IStateContext context) =>
        context is OpeningProductionContext production &&
        (production.HasObservedTrainingOrder ||
         production.ActionRejected ||
         production.GameLoop > production.RequestGameLoop);

    private sealed class OpeningProductionContext : IStateContext
    {
        public string Name { get; set; } = "Opening SCV production";
        public bool IsValid { get; set; } = true;
        public uint GameLoop { get; private set; }
        public uint RequestGameLoop { get; private set; }
        public bool SubmissionRequested { get; private set; }
        public bool HasObservedTrainingOrder { get; private set; }
        public bool ActionRejected { get; private set; }

        public int Context_ID => throw new NotImplementedException();

        public void ApplyObservation(uint gameLoop, bool hasObservedTrainingOrder)
        {
            GameLoop = gameLoop;
            HasObservedTrainingOrder = hasObservedTrainingOrder;
            SubmissionRequested = false;
            ActionRejected = false;
        }

        public void MarkSubmitted(uint gameLoop)
        {
            RequestGameLoop = gameLoop;
            SubmissionRequested = true;
        }

        public void MarkRejected() => ActionRejected = true;
        public void ClearRejection() => ActionRejected = false;
    }
}
